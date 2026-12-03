# -*- coding: utf-8 -*-
"""Minimal GHBridge file-queue client.

No Rhino dependency. The queue directory is supplied by the caller; the client
does not know any project-specific path.
"""
from __future__ import annotations

import json
import os
import time
import uuid
from pathlib import Path
from typing import Any


class BridgeError(RuntimeError):
    def __init__(self, code: str, message: str, response: dict | None = None):
        super().__init__(f"{code}: {message}")
        self.code = code
        self.response = response or {}


class BridgeTimeout(TimeoutError):
    pass


def _pid_alive(pid: int | None) -> bool:
    """Cheap local liveness check; avoids accepting a stale ready marker."""
    if not pid:
        return False
    try:
        if os.name == "nt":
            import ctypes
            handle = ctypes.windll.kernel32.OpenProcess(0x1000, False, int(pid))
            if not handle:
                return False
            try:
                code = ctypes.c_ulong(0)
                ok = ctypes.windll.kernel32.GetExitCodeProcess(handle, ctypes.byref(code))
                return bool(ok) and code.value == 259  # STILL_ACTIVE
            finally:
                ctypes.windll.kernel32.CloseHandle(handle)
        os.kill(int(pid), 0)
        return True
    except OSError:
        return False
    except Exception:
        return True


class BridgeClient:
    def __init__(self, queue_dir: str | os.PathLike[str], *, ready_timeout: float = 120.0,
                 request_timeout: float = 300.0, ping_attempts: int = 3):
        self.queue_dir = Path(queue_dir)
        self.in_dir = self.queue_dir / "in"
        self.out_dir = self.queue_dir / "out"
        self.ready_timeout = ready_timeout
        self.request_timeout = request_timeout
        self.ping_attempts = ping_attempts
        self.in_dir.mkdir(parents=True, exist_ok=True)
        self.out_dir.mkdir(parents=True, exist_ok=True)

    def _read(self, name: str) -> dict | None:
        path = self.out_dir / name
        try:
            if not path.exists():
                return None
            with path.open("r", encoding="utf-8-sig") as f:
                return json.load(f)
        except (OSError, ValueError):
            return None

    def wait_ready(self, timeout: float | None = None, started_after: float | None = None) -> dict:
        """Wait for this bridge session's ready marker.

        A stale `_started.json` from a reused queue must not be accepted while a
        new bridge is starting. The bridge deletes it on Start; we additionally
        require the session to match when `_starting.json` is present. For a
        cold-start test, `started_after` rejects any ready file older than the
        test launch time.
        """
        deadline = time.time() + (self.ready_timeout if timeout is None else timeout)
        started_path = self.out_dir / "_started.json"
        while time.time() < deadline:
            starting = self._read("_starting.json")
            started = self._read("_started.json")
            if started and started.get("status") == "ready":
                if started_after is not None:
                    try:
                        if started_path.stat().st_mtime < started_after - 1.0:
                            started = None
                    except OSError:
                        started = None
                if started is None:
                    time.sleep(0.15)
                    continue
                # A cold-start waiter must first see this launch's
                # `_starting.json`; an old ready marker alone is not evidence.
                if started_after is not None and starting is None:
                    time.sleep(0.15)
                    continue
                # Never accept a ready marker from an older session when a new
                # `_starting.json` exists. With no `_starting.json`, a marker is
                # only valid while its advertised process is still alive.
                if starting is None:
                    if _pid_alive(started.get("pid")):
                        return started
                elif started.get("session") == starting.get("session"):
                    return started
            time.sleep(0.15)
        raise BridgeTimeout(f"GHBridge did not become ready within {self.ready_timeout}s: {self.queue_dir}")

    def request(self, command: str, args: dict | None = None, *, timeout: float | None = None,
                retries: int = 1) -> dict:
        timeout = self.request_timeout if timeout is None else timeout
        last_error: Exception | None = None
        for attempt in range(max(1, retries)):
            rid = str(uuid.uuid4())
            request = {"request_id": rid, "command": command, "args": args or {}}
            src = self.in_dir / f"{rid}.json"
            tmp = src.with_suffix(".json.tmp")
            with tmp.open("w", encoding="utf-8") as f:
                json.dump(request, f, ensure_ascii=False)
            os.replace(tmp, src)
            response_path = self.out_dir / f"{rid}.json"
            deadline = time.time() + timeout
            while time.time() < deadline:
                if response_path.exists():
                    try:
                        with response_path.open("r", encoding="utf-8-sig") as f:
                            response = json.load(f)
                        if response.get("status") == "error":
                            err = response.get("error") or {}
                            raise BridgeError(err.get("code", "ERROR"), err.get("message", "bridge error"), response)
                        return response
                    except BridgeError:
                        raise
                    except (OSError, ValueError):
                        pass
                time.sleep(0.1)
            last_error = BridgeTimeout(f"{command} timed out after {timeout}s")
            if attempt + 1 < max(1, retries):
                time.sleep(0.25)
        raise last_error or BridgeTimeout(f"{command} timed out")

    def ping(self) -> dict:
        return self.request("ping", timeout=min(30.0, self.request_timeout), retries=self.ping_attempts)

    def new_document(self) -> dict:
        return self.request("new_document")

    def open_document(self, path: str | os.PathLike[str]) -> dict:
        return self.request("open_document", {"path": str(path)})

    def inspect(self) -> dict:
        return self.request("inspect_document")

    def patch(self, operations: list[dict], *, snapshot: bool | None = None) -> dict:
        args: dict[str, Any] = {"operations": operations}
        if snapshot is not None:
            args["snapshot"] = snapshot
        return self.request("patch", args)

    def solve(self, *, snapshot: bool | None = None) -> dict:
        args = {} if snapshot is None else {"snapshot": snapshot}
        return self.request("solve", args)

    def bake(self, *, layer: str = "GH_BRIDGE_BAKE", mode: str = "acceptance",
             clear: bool | None = None, session: str | None = None, seq: int | None = None,
             path: str | os.PathLike[str] | None = None) -> dict:
        args: dict[str, Any] = {"layer": layer, "mode": mode}
        if clear is not None:
            args["clear"] = clear
        if session is not None:
            args["session"] = session
        if seq is not None:
            args["seq"] = seq
        if path is not None:
            args["path"] = str(path)
        return self.request("bake", args)

    def export_port(self, out_dir: str | os.PathLike[str], component: str, port: str) -> dict:
        return self.request("export_port", {"out_dir": str(out_dir), "component": component, "port": port})

    def save_copy(self, path: str | os.PathLike[str]) -> dict:
        return self.request("save_document", {"path": str(path)})

    def rollback(self, path: str | os.PathLike[str] | None = None) -> dict:
        return self.request("rollback", {} if path is None else {"path": str(path)})

    def stop(self) -> dict:
        return self.request("stop", timeout=30.0)

    def __enter__(self) -> "BridgeClient":
        return self

    def __exit__(self, exc_type, exc, tb) -> None:
        # Do not stop a shared bridge on normal context exit; the caller owns it.
        return None


if __name__ == "__main__":
    import argparse

    parser = argparse.ArgumentParser(description="GHBridge queue client")
    parser.add_argument("queue_dir")
    parser.add_argument("command", nargs="?", default="ping")
    parser.add_argument("--json", default="{}")
    args = parser.parse_args()
    client = BridgeClient(args.queue_dir)
    client.wait_ready()
    payload = json.loads(args.json)
    print(json.dumps(client.request(args.command, payload), ensure_ascii=False, indent=2))