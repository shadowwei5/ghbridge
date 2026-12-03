using System;
using System.Diagnostics;
using System.IO;
using Grasshopper.Kernel;

namespace GhBridge
{
    public class BridgeAssemblyInfo : GH_AssemblyInfo
    {
        public override string Name { get { return "GHBridge"; } }
        public override string Description { get { return "A local JSON file-queue bridge for Grasshopper document editing"; } }
        public override Guid Id { get { return new Guid("29103a25-d733-40c9-bc83-05ad0c3416f7"); } }
        public override string AuthorName { get { return "程唯"; } }
        public override string AuthorContact { get { return ""; } }
    }

    public class BridgePriority : GH_AssemblyPriority
    {
        public override GH_LoadingInstruction PriorityLoad()
        {
            // Explicit opt-in: no queue path is compiled into the plugin.
            // Set GHBRIDGE_QUEUE before Rhino starts to enable auto-start.
            // Rhino.Compute/Grasshopper hosts can also load .gha assemblies and
            // inherit the environment; only the interactive Rhino process should
            // claim a queue (otherwise two processes race the ready marker).
            string processName = Process.GetCurrentProcess().ProcessName;
            if (!string.Equals(processName, "Rhino", StringComparison.OrdinalIgnoreCase))
                return GH_LoadingInstruction.Proceed;

            string queueDir = BridgeConfig.QueueDirectory;
            if (string.IsNullOrWhiteSpace(queueDir))
                return GH_LoadingInstruction.Proceed;

            try
            {
                BridgeHost.Start(queueDir);
            }
            catch (Exception ex)
            {
                try
                {
                    Directory.CreateDirectory(BridgeConfig.DiagnosticsDirectory);
                    File.WriteAllText(
                        Path.Combine(BridgeConfig.DiagnosticsDirectory, "priority_error.txt"),
                        DateTime.Now.ToString("o") + Environment.NewLine + ex);
                }
                catch { }
            }
            return GH_LoadingInstruction.Proceed;
        }
    }
}