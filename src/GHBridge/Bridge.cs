using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;

using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Grasshopper.Kernel.Types;
using Rhino.DocObjects;
using Rhino.Geometry;
using RhinoCodePluginGH.Components;
using RhinoCodePluginGH.Parameters;
using RhinoCodePlatform.Rhino3D.GH;

namespace GhBridge
{
    /// <summary>
    /// Explicit, environment-driven configuration. No project paths are compiled in.
    /// </summary>
    public static class BridgeConfig
    {
        public static string QueueDirectory
        {
            get { return System.Environment.GetEnvironmentVariable("GHBRIDGE_QUEUE"); }
        }

        public static string[] ProtectedPaths
        {
            get
            {
                var raw = System.Environment.GetEnvironmentVariable("GHBRIDGE_PROTECTED_PATHS");
                if (string.IsNullOrWhiteSpace(raw)) return new string[0];
                return raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(p => p.Trim())
                    .Where(p => p.Length > 0)
                    .ToArray();
            }
        }

        public static string DiagnosticsDirectory
        {
            get
            {
                return Path.Combine(
                    System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
                    "GHBridge", "logs");
            }
        }
    }

    public static class BridgeHost
    {
        private static string _root, _inDir, _outDir, _archiveDir, _snapDir;
        private static System.Windows.Forms.Timer _timer;
        private static bool _running;
        private static GH_Document _doc;
        private static string _currentRequestId;
        private static string _lastSnapshot;
        private static bool _startedWritten;
        private static string _session = Guid.NewGuid().ToString("N").Substring(0, 8);
        private static readonly Dictionary<string, string> _responses = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly object _sync = new object();

        public static string Start(string queueDir)
        {
            if (_running && _timer != null) return _root;
            _root = Path.GetFullPath(queueDir);
            _inDir = Path.Combine(_root, "in");
            _outDir = Path.Combine(_root, "out");
            _archiveDir = Path.Combine(_root, "archive");
            _snapDir = Path.Combine(_root, "snapshots");
            Directory.CreateDirectory(_inDir);
            Directory.CreateDirectory(_outDir);
            Directory.CreateDirectory(_archiveDir);
            Directory.CreateDirectory(_snapDir);
            _running = true;
            _timer = new System.Windows.Forms.Timer { Interval = 250 };
            _timer.Tick += (s, e) => ProcessQueue();
            _timer.Start();
            // A reused queue directory may still contain a ready marker from a
            // previous Rhino process. Remove it before advertising this session;
            // otherwise a client can send the first ping before this bridge is up.
            var staleReady = Path.Combine(_outDir, "_started.json");
            try { if (File.Exists(staleReady)) File.Delete(staleReady); } catch { }
            var started = new Dictionary<string, object>
            {
                { "status", "starting" },
                { "pid", Process.GetCurrentProcess().Id },
                { "session", _session },
                { "queue_dir", _root },
                { "time", DateTime.Now.ToString("o") }
            };
            File.WriteAllText(Path.Combine(_outDir, "_starting.json"),
                JsonSerializer.Serialize(started, new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));
            _startedWritten = false;
            Log("bridge started pid=" + Process.GetCurrentProcess().Id);
            return _root;
        }

        public static void Stop()
        {
            _running = false;
            if (_timer != null) { _timer.Stop(); _timer.Dispose(); _timer = null; }
            Log("bridge stopped");
        }

        private static void ProcessQueue()
        {
            if (!_running) return;
            if (!_startedWritten)
            {
                try
                {
                    var ready = new Dictionary<string, object>
                    {
                        { "status", "ready" },
                        { "pid", Process.GetCurrentProcess().Id },
                        { "session", _session },
                        { "queue_dir", _root },
                        { "time", DateTime.Now.ToString("o") }
                    };
                    File.WriteAllText(Path.Combine(_outDir, "_started.json"),
                        JsonSerializer.Serialize(ready, new JsonSerializerOptions { WriteIndented = true }),
                        new UTF8Encoding(false));
                    _startedWritten = true;
                }
                catch { }
            }
            string[] files;
            try { files = Directory.GetFiles(_inDir, "*.json"); }
            catch (Exception ex) { Log("scan failed: " + ex.Message); return; }
            foreach (var file in files.OrderBy(f => f, StringComparer.Ordinal))
            {
                string text;
                try { text = File.ReadAllText(file, Encoding.UTF8); }
                catch { continue; }
                string requestId = Path.GetFileNameWithoutExtension(file);
                string responseJson;
                lock (_sync)
                {
                    if (_responses.TryGetValue(requestId, out responseJson))
                    {
                        WriteResponse(requestId, responseJson);
                        MoveToArchive(file);
                        continue;
                    }
                }
                Dictionary<string, object> response;
                var sw = Stopwatch.StartNew();
                try
                {
                    using (var jd = JsonDocument.Parse(text))
                    {
                        var root = jd.RootElement;
                        if (root.TryGetProperty("request_id", out var rid) && rid.ValueKind == JsonValueKind.String)
                            requestId = rid.GetString();
                        var command = GetString(root, "command");
                        var args = root.TryGetProperty("args", out var a) ? a : default(JsonElement);
                        response = new Dictionary<string, object>
                        {
                            { "request_id", requestId },
                            { "command", command },
                            { "status", "ok" }
                        };
                        string snapshotPath = null;
                        _currentRequestId = requestId;
                        bool wantsSnapshot = GetBoolOpt(args, "snapshot", true) &&
                            (command == "patch" || command == "solve");
                        if (wantsSnapshot)
                        {
                            snapshotPath = SaveSnapshot(requestId);
                            _lastSnapshot = snapshotPath;
                            response["snapshot"] = snapshotPath;
                        }
                        try
                        {
                            response["result"] = Dispatch(command, args);
                        }
                        catch (BridgeException be)
                        {
                            if (snapshotPath != null)
                            {
                                bool rolled = TryRestore(snapshotPath);
                                response["rolled_back"] = rolled;
                                Log("rolled back " + requestId + " -> " + rolled);
                            }
                            response["status"] = "error";
                            response["error"] = new Dictionary<string, object> { { "code", be.Code }, { "message", be.Message } };
                        }
                        catch (Exception ex)
                        {
                            if (snapshotPath != null)
                            {
                                bool rolled = TryRestore(snapshotPath);
                                response["rolled_back"] = rolled;
                                Log("rolled back " + requestId + " -> " + rolled + " after exception");
                            }
                            response["status"] = "error";
                            response["error"] = new Dictionary<string, object> { { "code", "EXCEPTION" }, { "type", ex.GetType().FullName }, { "message", ex.Message } };
                            Log("command exception " + command + ": " + ex);
                        }
                        finally { _currentRequestId = null; }
                    }
                }
                catch (Exception ex)
                {
                    response = new Dictionary<string, object>
                    {
                        { "request_id", requestId },
                        { "command", "?" },
                        { "status", "error" },
                        { "error", new Dictionary<string, object> { { "code", "BAD_REQUEST" }, { "message", ex.Message } } }
                    };
                }
                response["elapsed_ms"] = sw.ElapsedMilliseconds;
                responseJson = JsonSerializer.Serialize(response, new JsonSerializerOptions { WriteIndented = true });
                lock (_sync) { _responses[requestId] = responseJson; }
                WriteResponse(requestId, responseJson);
                MoveToArchive(file);
                Log("request " + requestId + " " + response["status"] + " " + sw.ElapsedMilliseconds + "ms");
            }
        }

        private static object Dispatch(string command, JsonElement args)
        {
            switch ((command ?? "").ToLowerInvariant())
            {
                case "ping":
                case "status":
                    return new Dictionary<string, object>
                    {
                        { "running", _running },
                        { "document_loaded", _doc != null },
                        { "object_count", _doc == null ? 0 : _doc.ObjectCount },
                        { "queue_dir", _root },
                        { "pid", Process.GetCurrentProcess().Id },
                        { "session", _session }
                    };
                case "new_document":
                    _doc?.Dispose();
                    _doc = new GH_Document { Enabled = true };
                    return Snapshot(_doc);
                case "open_document":
                    return OpenDocument(GetString(args, "path"));
                case "inspect_document":
                    RequireDoc();
                    return Snapshot(_doc);
                case "patch":
                    RequireDoc();
                    return Patch(args);
                case "solve":
                    RequireDoc();
                    return Solve();
                case "bake":
                    RequireDoc();
                    return Bake(args);
                case "export_port":
                    RequireDoc();
                    return ExportPort(args);
                case "save_document":
                    RequireDoc();
                    return SaveDocument(GetString(args, "path"));
                case "rollback":
                    return Rollback(GetStringOpt(args, "path") ?? _lastSnapshot);
                case "stop":
                    Stop();
                    return new Dictionary<string, object> { { "stopped", true } };
                default:
                    throw new BridgeException("UNSUPPORTED", "unknown command: " + command);
            }
        }

        private static Dictionary<string, object> OpenDocument(string path)
        {
            _doc?.Dispose();
            var io = new GH_DocumentIO();
            var sw = Stopwatch.StartNew();
            bool ok = io.Open(path);
            sw.Stop();
            if (!ok || io.Document == null) throw new BridgeException("OPEN_FAILED", "GH_DocumentIO.Open failed: " + path);
            _doc = io.Document;
            _doc.Enabled = true;
            var result = Snapshot(_doc);
            result["elapsed_ms"] = sw.ElapsedMilliseconds;
            result["path"] = path;
            return result;
        }

        private static Dictionary<string, object> SaveDocument(string path)
        {
            var full = Path.GetFullPath(path);
            foreach (var protectedPath in BridgeConfig.ProtectedPaths)
            {
                string fullProtected;
                try { fullProtected = Path.GetFullPath(protectedPath); }
                catch { continue; }
                if (string.Equals(full, fullProtected, StringComparison.OrdinalIgnoreCase))
                    throw new BridgeException("PROTECTED_PATH_BLOCKED", "direct write to a protected path is disabled; save to a copy and use atomic replace");
            }
            var sw = Stopwatch.StartNew();
            var io = new GH_DocumentIO(_doc);
            bool ok = io.SaveQuiet(path);
            sw.Stop();
            if (!ok) throw new BridgeException("SAVE_FAILED", "GH_DocumentIO.SaveQuiet failed: " + path);
            return new Dictionary<string, object>
            {
                { "saved", true },
                { "path", path },
                { "elapsed_ms", sw.ElapsedMilliseconds },
                { "object_count", _doc.ObjectCount }
            };
        }

        private static Dictionary<string, object> Bake(JsonElement args)
        {
            var rh = Rhino.RhinoDoc.ActiveDoc;
            if (rh == null) throw new BridgeException("NO_RHINO_DOC", "no active RhinoDoc");
            string layerName = GetStringOpt(args, "layer") ?? "GH_BRIDGE_BAKE";
            string mode = GetStringOpt(args, "mode") ?? "acceptance";
            bool clear = GetBoolOpt(args, "clear", mode == "acceptance");
            int layerIndex = -1;
            foreach (var l in rh.Layers) if (l.Name == layerName) { layerIndex = l.Index; break; }
            if (layerIndex < 0) layerIndex = rh.Layers.Add(layerName, System.Drawing.Color.Orange);
            if (clear)
            {
                var doomed = rh.Objects.Where(o => o.Attributes.LayerIndex == layerIndex).ToList();
                foreach (var o in doomed) rh.Objects.Delete(o, true);
            }
            var attrs = new ObjectAttributes { LayerIndex = layerIndex };
            var bakeables = new List<IGH_BakeAwareObject>();
            bakeables.AddRange(_doc.Objects.OfType<IGH_BakeAwareObject>());
            foreach (var c in _doc.Objects.OfType<GH_Component>())
                bakeables.AddRange(c.Params.Output.OfType<IGH_BakeAwareObject>());
            bakeables = bakeables.Distinct().Where(o => o.IsBakeCapable).ToList();
            var ids = new List<Guid>();
            var sw = Stopwatch.StartNew();
            foreach (var o in bakeables)
            {
                var guids = new List<Guid>();
                o.BakeGeometry(rh, attrs, guids);
                ids.AddRange(guids);
            }
            sw.Stop();
            string session = GetStringOpt(args, "session") ?? Guid.NewGuid().ToString("N").Substring(0, 8);
            int seq = 1;
            if (args.TryGetProperty("seq", out var seqEl) && seqEl.ValueKind == JsonValueKind.Number) seq = seqEl.GetInt32();
            foreach (var id in ids)
            {
                var ro = rh.Objects.FindId(id);
                if (ro == null) continue;
                try
                {
                    ro.Attributes.Name = "gh_bridge:" + mode + ":" + session + ":" + seq;
                    ro.Attributes.SetUserString("gh_bridge_mode", mode);
                    ro.Attributes.SetUserString("gh_bridge_session", session);
                    ro.Attributes.SetUserString("gh_bridge_seq", seq.ToString());
                    ro.CommitChanges();
                }
                catch { }
            }
            int layerCount = rh.Objects.Count(o => o.Attributes.LayerIndex == layerIndex);
            var bbox = BoundingBox.Empty;
            foreach (var o in rh.Objects) bbox.Union(o.Geometry.GetBoundingBox(true));
            var result = new Dictionary<string, object>
            {
                { "mode", mode }, { "cleared", clear }, { "bakeable", bakeables.Count },
                { "new_ids", ids.Count }, { "layer_objects", layerCount },
                { "rhino_objects_total", rh.Objects.Count }, { "session", session }, { "seq", seq },
                { "bbox", new double[] { bbox.Min.X, bbox.Min.Y, bbox.Min.Z, bbox.Max.X, bbox.Max.Y, bbox.Max.Z } },
                { "elapsed_ms", sw.ElapsedMilliseconds }
            };
            string savePath = GetStringOpt(args, "path");
            if (!string.IsNullOrEmpty(savePath))
            {
                bool saved = rh.SaveAs(savePath, 0);
                result["saved"] = saved;
                result["path"] = savePath;
            }
            return result;
        }

        private static Dictionary<string, object> ExportPort(JsonElement args)
        {
            string outDir = GetString(args, "out_dir");
            Directory.CreateDirectory(outDir);
            string nick = GetString(args, "component");
            string portName = GetString(args, "port");
            var py = _doc.Objects.OfType<Python3Component>().FirstOrDefault(x => x.NickName == nick);
            if (py == null) throw new BridgeException("NOT_FOUND", "component not found: " + nick);
            var port = py.Params.Output.OfType<ScriptVariableParam>().FirstOrDefault(x => x.Name == portName);
            if (port == null) throw new BridgeException("NOT_FOUND", "output port not found: " + portName);
            var rh = Rhino.RhinoDoc.ActiveDoc;
            if (rh == null) throw new BridgeException("NO_RHINO_DOC", "no active RhinoDoc");
            // The isolated Rhino is launched with /notemplate. Refuse to touch a user document.
            if (rh.Objects.Count != 0)
                throw new BridgeException("DOC_NOT_EMPTY", "active RhinoDoc has " + rh.Objects.Count + " objects; export requires an empty /notemplate document");

            var items = new List<object>();
            var paths = new List<string>();
            int index = 0;
            double cadVolumeSum = 0.0;
            var allBbox = BoundingBox.Empty;
            if (port.VolatileData != null)
            {
                foreach (var goo in port.VolatileData.AllData(true))
                {
                    Brep brep = null;
                    Mesh directMesh = null;
                    var gb = goo as GH_Brep;
                    if (gb != null) brep = gb.Value;
                    var gm = goo as GH_Mesh;
                    if (gm != null) directMesh = gm.Value;
                    if (goo is Brep) brep = (Brep)goo;
                    if (goo is Mesh) directMesh = (Mesh)goo;

                    Mesh mesh = null;
                    double cadVolume = 0.0;
                    bool cadSolid = false;
                    BoundingBox bbox = BoundingBox.Empty;
                    if (brep != null)
                    {
                        var parts = Mesh.CreateFromBrep(brep, MeshingParameters.Default);
                        if (parts != null && parts.Length > 0)
                        {
                            mesh = new Mesh();
                            foreach (var one in parts) mesh.Append(one);
                        }
                        try
                        {
                            var vp = VolumeMassProperties.Compute(brep);
                            if (vp != null) { cadVolume = vp.Volume; cadVolumeSum += cadVolume; }
                        }
                        catch { }
                        cadSolid = brep.IsSolid;
                        bbox = brep.GetBoundingBox(true);
                    }
                    else if (directMesh != null)
                    {
                        mesh = directMesh.DuplicateMesh();
                        bbox = directMesh.GetBoundingBox(true);
                    }
                    if (mesh == null || mesh.Faces.Count == 0) continue;

                    index++;
                    string path = Path.Combine(outDir, "part_" + index.ToString("00") + ".stl");
                    var id = rh.Objects.AddMesh(mesh);
                    bool ok;
                    try { ok = Rhino.FileIO.FileStl.Write(path, rh, new Rhino.FileIO.FileStlWriteOptions()); }
                    finally { rh.Objects.Delete(id, true); }
                    if (!ok) throw new BridgeException("STL_WRITE_FAILED", "FileStl.Write failed: " + path);

                    double meshVolume = 0.0;
                    try { var mv = VolumeMassProperties.Compute(mesh); if (mv != null) meshVolume = mv.Volume; } catch { }
                    var bb = bbox.IsValid ? bbox : mesh.GetBoundingBox(true);
                    allBbox.Union(bb);
                    paths.Add(path);
                    items.Add(new Dictionary<string, object>
                    {
                        { "index", index },
                        { "path", path },
                        { "vertices", mesh.Vertices.Count },
                        { "faces", mesh.Faces.Count },
                        { "closed", mesh.IsClosed },
                        { "brep_solid", cadSolid },
                        { "brep_volume", cadVolume },
                        { "mesh_volume", meshVolume },
                        { "bbox", new double[] { bb.Min.X, bb.Min.Y, bb.Min.Z, bb.Max.X, bb.Max.Y, bb.Max.Z } }
                    });
                }
            }
            return new Dictionary<string, object>
            {
                { "component", nick }, { "port", portName }, { "count", items.Count },
                { "items", items }, { "paths", paths },
                { "cad_volume_sum", cadVolumeSum },
                { "bbox", allBbox.IsValid ? new double[] { allBbox.Min.X, allBbox.Min.Y, allBbox.Min.Z, allBbox.Max.X, allBbox.Max.Y, allBbox.Max.Z } : null }
            };
        }

        private static Dictionary<string, object> Solve()
        {
            var sw = Stopwatch.StartNew();
            _doc.Enabled = true;
            _doc.NewSolution(true);
            sw.Stop();
            return new Dictionary<string, object>
            {
                { "elapsed_ms", sw.ElapsedMilliseconds },
                { "object_count", _doc.ObjectCount },
                { "errors", RuntimeMessages(GH_RuntimeMessageLevel.Error) },
                { "warnings", RuntimeMessages(GH_RuntimeMessageLevel.Warning) }
            };
        }

        private static object Patch(JsonElement args)
        {
            if (!args.TryGetProperty("operations", out var ops) || ops.ValueKind != JsonValueKind.Array)
                throw new BridgeException("BAD_ARGS", "patch.operations must be an array");
            var results = new List<object>();
            foreach (var op in ops.EnumerateArray())
            {
                string kind = GetString(op, "op");
                LogReverse(kind, op.GetRawText());
                switch (kind)
                {
                    case "add_component":
                        results.Add(AddComponent(op));
                        break;
                    case "remove_component":
                        results.Add(RemoveComponent(op));
                        break;
                    case "add_port":
                        results.Add(AddPort(op));
                        break;
                    case "remove_port":
                        results.Add(RemovePort(op));
                        break;
                    case "connect":
                        results.Add(Connect(op, true));
                        break;
                    case "disconnect":
                        results.Add(Connect(op, false));
                        break;
                    case "rename":
                        results.Add(Rename(op));
                        break;
                    case "set_slider":
                        results.Add(SetSlider(op));
                        break;
                    case "set_text":
                        results.Add(SetText(op));
                        break;
                    case "set_code":
                        results.Add(SetCode(op));
                        break;
                    case "set_value":
                        results.Add(SetValue(op));
                        break;
                    case "sleep":
                        System.Threading.Thread.Sleep(GetInt(op, "ms"));
                        results.Add(new Dictionary<string, object> { { "slept_ms", GetInt(op, "ms") } });
                        break;
                    default:
                        throw new BridgeException("UNSUPPORTED_OP", "unknown patch op: " + kind);
                }
            }
            return new Dictionary<string, object> { { "operations", results }, { "object_count", _doc.ObjectCount } };
        }

        private static Dictionary<string, object> AddComponent(JsonElement op)
        {
            string type = GetString(op, "type");
            string nickname = GetStringOpt(op, "nickname");
            IGH_DocumentObject obj;
            if (string.Equals(type, "Python3Component", StringComparison.OrdinalIgnoreCase))
                obj = new Python3Component();
            else if (string.Equals(type, "NumberSlider", StringComparison.OrdinalIgnoreCase))
            {
                var s = new GH_NumberSlider();
                if (op.TryGetProperty("value", out var v)) s.SetSliderValue((decimal)v.GetDouble());
                obj = s;
            }
            else throw new BridgeException("UNSUPPORTED_TYPE", "unsupported component type: " + type);
            if (!string.IsNullOrEmpty(nickname)) SetProperty(obj, "NickName", nickname);
            bool added = _doc.AddObject(obj, true, _doc.ObjectCount);
            return new Dictionary<string, object>
            {
                { "added", added },
                { "type", type },
                { "instance_guid", obj.InstanceGuid.ToString() },
                { "nickname", SafeNick(obj) }
            };
        }

        private static Dictionary<string, object> RemoveComponent(JsonElement op)
        {
            var obj = FindComponent(GetString(op, "component"));
            if (obj == null) throw new BridgeException("NOT_FOUND", "component not found");
            bool removed = _doc.RemoveObject(obj, true);
            return new Dictionary<string, object> { { "removed", removed }, { "object_count", _doc.ObjectCount } };
        }

        private static Dictionary<string, object> AddPort(JsonElement op)
        {
            var comp = FindComponent(GetString(op, "component")) as Python3Component;
            if (comp == null) throw new BridgeException("UNSUPPORTED", "add_port requires Python3Component");
            string side = (GetStringOpt(op, "side") ?? "input").ToLowerInvariant();
            string name = GetString(op, "name");
            string nick = GetStringOpt(op, "nickname") ?? name;
            string access = (GetStringOpt(op, "access") ?? "item").ToLowerInvariant();
            bool optional = GetBoolOpt(op, "optional", true);
            var p = comp.CreateParameter(side == "output" ? GH_ParameterSide.Output : GH_ParameterSide.Input,
                                         side == "output" ? comp.Params.Output.Count : comp.Params.Input.Count) as ScriptVariableParam;
            if (p == null) throw new BridgeException("CREATE_FAILED", "CreateParameter returned null");
            p.Name = name;
            p.NickName = nick;
            p.Access = ParseAccess(access);
            p.Optional = optional;
            bool registered = side == "output"
                ? comp.Params.RegisterOutputParam(p, comp.Params.Output.Count)
                : comp.Params.RegisterInputParam(p, comp.Params.Input.Count);
            comp.VariableParameterMaintenance();
            return new Dictionary<string, object>
            {
                { "registered", registered },
                { "side", side },
                { "name", name },
                { "input_names", ParamNames(comp.Params.Input) },
                { "output_names", ParamNames(comp.Params.Output) }
            };
        }

        private static Dictionary<string, object> RemovePort(JsonElement op)
        {
            var comp = FindComponent(GetString(op, "component")) as Python3Component;
            if (comp == null) throw new BridgeException("UNSUPPORTED", "remove_port requires Python3Component");
            string side = (GetStringOpt(op, "side") ?? "input").ToLowerInvariant();
            string name = GetString(op, "name");
            IGH_Param p = side == "output"
                ? comp.Params.Output.FirstOrDefault(x => ParamName(x) == name)
                : comp.Params.Input.FirstOrDefault(x => ParamName(x) == name);
            if (p == null) throw new BridgeException("NOT_FOUND", "port not found: " + name);
            bool removed = side == "output" ? comp.Params.UnregisterOutputParameter(p) : comp.Params.UnregisterInputParameter(p);
            comp.VariableParameterMaintenance();
            return new Dictionary<string, object>
            {
                { "removed", removed },
                { "side", side },
                { "name", name },
                { "input_names", ParamNames(comp.Params.Input) },
                { "output_names", ParamNames(comp.Params.Output) }
            };
        }

        private static Dictionary<string, object> Connect(JsonElement op, bool connect)
        {
            var src = FindEndpoint(op, "source");
            var dst = FindEndpoint(op, "target");
            if (connect) dst.AddSource(src);
            else dst.RemoveSource(src);
            return new Dictionary<string, object>
            {
                { "connected", connect },
                { "source", ParamLabel(src) },
                { "target", ParamLabel(dst) },
                { "target_sources", dst.SourceCount },
                { "source_recipients", src.Recipients == null ? -1 : src.Recipients.Count }
            };
        }

        private static Dictionary<string, object> Rename(JsonElement op)
        {
            var obj = FindComponent(GetString(op, "component"));
            if (obj == null) throw new BridgeException("NOT_FOUND", "component not found");
            string name = GetStringOpt(op, "name");
            string nick = GetStringOpt(op, "nickname");
            if (!string.IsNullOrEmpty(name)) SetProperty(obj, "Name", name);
            if (!string.IsNullOrEmpty(nick)) SetProperty(obj, "NickName", nick);
            return new Dictionary<string, object> { { "name", SafeProperty(obj, "Name") }, { "nickname", SafeNick(obj) } };
        }

        private static Dictionary<string, object> SetSlider(JsonElement op)
        {
            var s = FindComponent(GetString(op, "component")) as GH_NumberSlider;
            if (s == null) throw new BridgeException("UNSUPPORTED", "set_slider requires GH_NumberSlider");
            if (op.TryGetProperty("min", out var min)) s.Slider.Minimum = (decimal)min.GetDouble();
            if (op.TryGetProperty("max", out var max)) s.Slider.Maximum = (decimal)max.GetDouble();
            double value = GetDouble(op, "value");
            s.SetSliderValue((decimal)value);
            return new Dictionary<string, object>
            {
                { "value", s.Slider.Value.ToString() },
                { "min", s.Slider.Minimum.ToString() },
                { "max", s.Slider.Maximum.ToString() }
            };
        }

        private static Dictionary<string, object> SetText(JsonElement op)
        {
            var comp = FindComponent(GetString(op, "component")) as Python3Component;
            if (comp == null) throw new BridgeException("UNSUPPORTED", "set_text requires Python3Component");
            var so = (IScriptObject)comp;
            so.Text = GetString(op, "text");
            so.ParamsApply();
            so.ParamsCollect();
            so.ReBuild();
            return new Dictionary<string, object>
            {
                { "input_names", ParamNames(comp.Params.Input) },
                { "output_names", ParamNames(comp.Params.Output) }
            };
        }

        private static Dictionary<string, object> SetCode(JsonElement op)
        {
            var comp = FindComponent(GetString(op, "component")) as Python3Component;
            if (comp == null) throw new BridgeException("UNSUPPORTED", "set_code requires Python3Component");
            string code = GetStringOpt(op, "code") ?? GetString(op, "text");
            var beforeInputs = ParamNames(comp.Params.Input);
            var beforeOutputs = ParamNames(comp.Params.Output);
            var so = (IScriptObject)comp;
            so.Text = code;
            bool rebuildPorts = GetBoolOpt(op, "rebuild_ports", false);
            if (rebuildPorts)
            {
                // Legacy behavior: recreate ports from the script source. This is
                // intentionally opt-in because it can invalidate typed downstream
                // parameters on a live production graph.
                so.ParamsApply();
                so.ParamsCollect();
                so.ReBuild();
            }
            else
            {
                // Keep the existing typed port set; solve will compile the new
                // text without asking GH to rebuild/convert the port types.
                comp.ExpireSolution(true);
            }
            return new Dictionary<string, object>
            {
                { "rebuild_ports", rebuildPorts },
                { "input_names_before", beforeInputs },
                { "output_names_before", beforeOutputs },
                { "input_names", ParamNames(comp.Params.Input) },
                { "output_names", ParamNames(comp.Params.Output) }
            };
        }

        private static Dictionary<string, object> SetValue(JsonElement op)
        {
            var ep = FindEndpoint(op, "target");
            var sv = ep as ScriptVariableParam;
            if (sv == null) throw new BridgeException("UNSUPPORTED", "set_value requires ScriptVariableParam");
            var persistent = sv as GH_PersistentParam<IGH_Goo>;
            if (persistent == null) throw new BridgeException("UNSUPPORTED", "target is not persistent");
            IGH_Goo goo;
            var v = op.GetProperty("value");
            if (v.ValueKind == JsonValueKind.Number) goo = new GH_Number(v.GetDouble());
            else if (v.ValueKind == JsonValueKind.String) goo = new GH_String(v.GetString());
            else if (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) goo = new GH_Boolean(v.GetBoolean());
            else throw new BridgeException("BAD_ARGS", "unsupported value kind: " + v.ValueKind);
            persistent.SetPersistentData(goo);
            return new Dictionary<string, object> { { "set", true }, { "value", goo.ToString() } };
        }

        private static IGH_Param FindEndpoint(JsonElement op, string key)
        {
            if (!op.TryGetProperty(key, out var ep) || ep.ValueKind != JsonValueKind.Object)
                throw new BridgeException("BAD_ARGS", key + " must be {component,port}");
            var selector = GetString(ep, "component");
            string port = GetStringOpt(ep, "port");
            if (Guid.TryParse(selector, out var gid) && string.IsNullOrEmpty(port))
            {
                var direct = FindParamByGuid(_doc, gid);
                if (direct != null) return direct;
            }
            var comp = FindComponent(selector);
            if (comp == null) throw new BridgeException("NOT_FOUND", key + " component not found");
            if (comp is Python3Component py)
            {
                var p = (port == "output" ? py.Params.Output : py.Params.Input)
                    .FirstOrDefault(x => ParamName(x) == port || SafeNick(x) == port);
                if (p != null) return p;
                var all = py.Params.Input.Concat(py.Params.Output)
                    .FirstOrDefault(x => ParamName(x) == port || SafeNick(x) == port);
                if (all != null) return all;
                throw new BridgeException("NOT_FOUND", "port not found: " + port);
            }
            if (comp is IGH_Param ip) return ip;
            throw new BridgeException("UNSUPPORTED", "component is not a param: " + comp.GetType().Name);
        }

        private static IGH_Param FindParamByGuid(GH_Document doc, Guid gid)
        {
            var top = doc.Objects.OfType<IGH_Param>().FirstOrDefault(p => p.InstanceGuid == gid);
            if (top != null) return top;
            foreach (var c in doc.Objects.OfType<GH_Component>())
            {
                var p = c.Params.Input.Concat(c.Params.Output).FirstOrDefault(x => x.InstanceGuid == gid);
                if (p != null) return p;
            }
            return null;
        }

        private static IGH_DocumentObject FindComponent(string selector)
        {
            if (string.IsNullOrEmpty(selector)) return null;
            if (Guid.TryParse(selector, out var g))
            {
                var byGuid = _doc.Objects.OfType<IGH_DocumentObject>().FirstOrDefault(o => o.InstanceGuid == g);
                if (byGuid != null) return byGuid;
            }
            return _doc.Objects.OfType<IGH_DocumentObject>()
                .FirstOrDefault(o => SafeNick(o) == selector || SafeProperty(o, "Name") == selector || o.GetType().Name == selector);
        }

        private static Dictionary<string, object> Snapshot(GH_Document doc)
        {
            var objs = doc.Objects.ToList();
            var py = objs.OfType<Python3Component>().Select(c => new Dictionary<string, object>
            {
                { "instance_guid", c.InstanceGuid.ToString() },
                { "nickname", SafeNick(c) },
                { "inputs", ParamNames(c.Params.Input) },
                { "outputs", ParamNames(c.Params.Output) },
                { "output_values", c.Params.Output.Select(p => new Dictionary<string, object>
                    {
                        { "name", ParamName(p) },
                        { "values", ParamValues(p) }
                    }).ToList() }
            }).ToList();
            var comps = objs.OfType<GH_Component>().Select(c => new Dictionary<string, object>
            {
                { "instance_guid", c.InstanceGuid.ToString() },
                { "nickname", SafeNick(c) },
                { "type", c.GetType().Name },
                { "inputs", ParamNames(c.Params.Input) },
                { "outputs", ParamNames(c.Params.Output) }
            }).ToList();
            var pars = objs.OfType<IGH_Param>().Select(p => new Dictionary<string, object>
            {
                { "instance_guid", p.InstanceGuid.ToString() },
                { "nickname", SafeNick(p) },
                { "type", p.GetType().Name },
                { "source_count", p.SourceCount },
                { "sources", p.Sources == null ? new List<object>() : p.Sources.Select(s => new Dictionary<string, object>
                    {
                        { "instance_guid", s.InstanceGuid.ToString() },
                        { "nickname", SafeNick(s) },
                        { "name", ParamName(s) }
                    }).ToList() }
            }).ToList();
            return new Dictionary<string, object>
            {
                { "object_count", doc.ObjectCount },
                { "python3_count", objs.OfType<Python3Component>().Count() },
                { "component_count", objs.OfType<GH_Component>().Count() },
                { "param_count", objs.OfType<IGH_Param>().Count() },
                { "total_sources", objs.OfType<IGH_Param>().Sum(p => p.SourceCount) },
                { "python3_components", py },
                { "components", comps },
                { "params", pars },
                { "errors", RuntimeMessages(GH_RuntimeMessageLevel.Error) },
                { "warnings", RuntimeMessages(GH_RuntimeMessageLevel.Warning) }
            };
        }

        private static List<string> ParamValues(IGH_Param p)
        {
            var values = new List<string>();
            try
            {
                if (p.VolatileData != null)
                {
                    foreach (var item in p.VolatileData.AllData(true))
                        values.Add(item == null ? "null" : item.ToString());
                }
            }
            catch (Exception ex) { values.Add("ERROR:" + ex.GetType().Name + ":" + ex.Message); }
            return values;
        }

        private static string SaveSnapshot(string requestId)
        {
            RequireDoc();
            Directory.CreateDirectory(_snapDir);
            var path = Path.Combine(_snapDir, "pre_" + requestId + ".ghx");
            var io = new GH_DocumentIO(_doc);
            if (!io.SaveQuiet(path)) throw new BridgeException("SNAPSHOT_FAILED", "could not save snapshot");
            return path;
        }

        private static bool TryRestore(string snapshotPath)
        {
            try
            {
                if (string.IsNullOrEmpty(snapshotPath) || !File.Exists(snapshotPath)) return false;
                _doc?.Dispose();
                var io = new GH_DocumentIO();
                if (!io.Open(snapshotPath)) return false;
                _doc = io.Document;
                _doc.Enabled = true;
                return true;
            }
            catch { return false; }
        }

        private static Dictionary<string, object> Rollback(string snapshotPath)
        {
            if (string.IsNullOrEmpty(snapshotPath)) throw new BridgeException("NO_SNAPSHOT", "no snapshot path");
            bool ok = TryRestore(snapshotPath);
            if (!ok) throw new BridgeException("ROLLBACK_FAILED", "could not restore: " + snapshotPath);
            _lastSnapshot = snapshotPath;
            return new Dictionary<string, object>
            {
                { "restored", true },
                { "path", snapshotPath },
                { "object_count", _doc == null ? 0 : _doc.ObjectCount }
            };
        }

        private static void LogReverse(string op, string raw)
        {
            try
            {
                Directory.CreateDirectory(_root);
                var line = JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    { "time", DateTime.Now.ToString("o") },
                    { "request_id", _currentRequestId },
                    { "op", op },
                    { "raw", raw }
                });
                File.AppendAllText(Path.Combine(_root, "reverse.log"), line + System.Environment.NewLine, new UTF8Encoding(false));
            }
            catch { }
        }

        private static void RequireDoc()
        {
            if (_doc == null) throw new BridgeException("NO_DOCUMENT", "no document is open");
        }

        private static List<string> ParamNames(IEnumerable<IGH_Param> ps) => ps.Select(ParamName).ToList();

        private static string ParamName(IGH_Param p)
        {
            var sv = p as ScriptVariableParam;
            if (sv != null && !string.IsNullOrEmpty(sv.Name)) return sv.Name;
            return SafeNick(p);
        }

        private static string ParamLabel(IGH_Param p) => ParamName(p) + " [" + p.GetType().Name + "]";

        private static List<string> RuntimeMessages(GH_RuntimeMessageLevel level)
        {
            if (_doc == null) return new List<string>();
            return _doc.Objects.OfType<GH_Component>()
                .SelectMany(c => c.RuntimeMessages(level))
                .Where(s => !string.IsNullOrEmpty(s)).ToList();
        }

        private static GH_ParamAccess ParseAccess(string s)
        {
            switch ((s ?? "item").ToLowerInvariant())
            {
                case "list": return GH_ParamAccess.list;
                case "tree": return GH_ParamAccess.tree;
                default: return GH_ParamAccess.item;
            }
        }

        private static string SafeNick(object o) => SafeProperty(o, "NickName") ?? o.GetType().Name;

        private static string SafeProperty(object o, string name)
        {
            try
            {
                var p = o.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                return p == null ? null : Convert.ToString(p.GetValue(o));
            }
            catch { return null; }
        }

        private static void SetProperty(object o, string name, object value)
        {
            var p = o.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (p == null || !p.CanWrite) throw new BridgeException("UNSUPPORTED", "property not writable: " + name);
            p.SetValue(o, Convert.ChangeType(value, p.PropertyType));
        }

        private static string GetString(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String)
                throw new BridgeException("BAD_ARGS", "missing string: " + name);
            return v.GetString();
        }

        private static string GetStringOpt(JsonElement e, string name)
        {
            return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }

        private static int GetInt(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Number)
                throw new BridgeException("BAD_ARGS", "missing integer: " + name);
            return v.GetInt32();
        }

        private static double GetDouble(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Number)
                throw new BridgeException("BAD_ARGS", "missing number: " + name);
            return v.GetDouble();
        }

        private static bool GetBoolOpt(JsonElement e, string name, bool fallback)
        {
            if (!e.TryGetProperty(name, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.True) return true;
            if (v.ValueKind == JsonValueKind.False) return false;
            return fallback;
        }

        private static void WriteResponse(string requestId, string json)
        {
            var path = Path.Combine(_outDir, requestId + ".json");
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        private static void MoveToArchive(string file)
        {
            try
            {
                var dst = Path.Combine(_archiveDir, Path.GetFileName(file));
                if (File.Exists(dst)) File.Delete(dst);
                File.Move(file, dst);
            }
            catch { }
        }

        private static void Log(string msg)
        {
            try
            {
                Directory.CreateDirectory(_root);
                File.AppendAllText(Path.Combine(_root, "bridge.log"),
                    DateTime.Now.ToString("o") + " " + msg + System.Environment.NewLine, new UTF8Encoding(false));
            }
            catch { }
        }
    }

    public class BridgeException : Exception
    {
        public string Code { get; }
        public BridgeException(string code, string message) : base(message) { Code = code; }
    }
}
