import json
import threading
import time
from pathlib import Path

from ghbridge_client import BridgeClient, BridgeTimeout


def _fake_bridge(queue: Path, response: dict, ready: bool = True):
    (queue / "out").mkdir(parents=True, exist_ok=True)
    if ready:
        (queue / "out" / "_starting.json").write_text(
            json.dumps({"status": "starting", "session": "s1", "pid": 1}), encoding="utf-8")
        (queue / "out" / "_started.json").write_text(
            json.dumps({"status": "ready", "session": "s1", "pid": 1}), encoding="utf-8")

    def run():
        in_dir = queue / "in"
        deadline = time.time() + 5
        while time.time() < deadline:
            for p in in_dir.glob("*.json"):
                req = json.loads(p.read_text(encoding="utf-8"))
                out = queue / "out" / (req["request_id"] + ".json")
                out.write_text(json.dumps({
                    "request_id": req["request_id"], "command": req["command"],
                    "status": "ok", "result": response, "elapsed_ms": 1,
                }), encoding="utf-8")
                return
            time.sleep(0.02)
    t = threading.Thread(target=run, daemon=True)
    t.start()
    return t


def test_wait_ready_and_ping(tmp_path):
    _fake_bridge(tmp_path, {"running": True})
    client = BridgeClient(tmp_path, ready_timeout=2, request_timeout=2)
    assert client.wait_ready()["session"] == "s1"
    assert client.ping()["result"]["running"] is True


def test_stale_ready_is_not_accepted_while_new_starting(tmp_path):
    out = tmp_path / "out"
    out.mkdir(parents=True)
    (out / "_started.json").write_text(
        json.dumps({"status": "ready", "session": "old", "pid": 1}), encoding="utf-8")
    (out / "_starting.json").write_text(
        json.dumps({"status": "starting", "session": "new", "pid": 2}), encoding="utf-8")
    client = BridgeClient(tmp_path, ready_timeout=0.4)
    try:
        client.wait_ready()
        raise AssertionError("stale ready marker must not be accepted")
    except BridgeTimeout:
        pass


def test_error_response_raises(tmp_path):
    (tmp_path / "out").mkdir(parents=True)
    (tmp_path / "out" / "_started.json").write_text(
        json.dumps({"status": "ready", "session": "s1"}), encoding="utf-8")

    def run():
        in_dir = tmp_path / "in"
        for _ in range(100):
            for p in in_dir.glob("*.json"):
                req = json.loads(p.read_text(encoding="utf-8"))
                (tmp_path / "out" / (req["request_id"] + ".json")).write_text(json.dumps({
                    "request_id": req["request_id"], "command": req["command"],
                    "status": "error", "error": {"code": "PROTECTED_PATH_BLOCKED", "message": "no"},
                }), encoding="utf-8")
                return
            time.sleep(0.02)
    threading.Thread(target=run, daemon=True).start()
    client = BridgeClient(tmp_path, ready_timeout=1, request_timeout=1)
    try:
        client.save_copy("x.ghx")
        raise AssertionError("expected BridgeError")
    except Exception as e:
        assert getattr(e, "code", None) == "PROTECTED_PATH_BLOCKED"