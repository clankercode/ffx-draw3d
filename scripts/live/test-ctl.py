#!/usr/bin/env python3
"""test-ctl.py: ctl.py refuses ports in live use before connecting, and needs D3_ALLOW_PORT naming the exact port.

No network: socket.create_connection is replaced by a stub that records the address and fails, so a regression in
the guard is reported here instead of reaching a real game. Run: python3 -I scripts/live/test-ctl.py (CI runs it).
"""
import contextlib
import importlib.util
import io
import json
import os
import sys
from pathlib import Path

CTL = Path(__file__).with_name("ctl.py")


def load():
    spec = importlib.util.spec_from_file_location("ctl", CTL)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def run(ctl, calls: list, port: str, env: dict[str, str]) -> tuple[int, dict]:
    os.environ.pop("D3_ALLOW_PORT", None)
    os.environ.update(env)
    calls.clear()
    out = io.StringIO()
    with contextlib.redirect_stdout(out):
        code = ctl.main(["ctl.py", port, "state"])
    return code, json.loads(out.getvalue())


def main() -> int:
    ctl = load()
    calls: list = []

    def no_network(address, timeout=None):
        calls.append(address)
        raise OSError("test stub: no network")

    ctl.socket.create_connection = no_network
    failures = []

    def expect(name: str, ok: bool) -> None:
        print(("ok   " if ok else "FAIL ") + name)
        if not ok:
            failures.append(name)

    for port in (27331, 28933, 28937, 28940):
        code, reply = run(ctl, calls, str(port), {})
        expect(f"{port} refused without D3_ALLOW_PORT, no connection",
               code == 3 and reply["error"]["code"] == "refused" and not calls)
    code, _ = run(ctl, calls, "27331", {"D3_ALLOW_PORT": "27337"})
    expect("27331 refused when D3_ALLOW_PORT names another port", code == 3 and not calls)
    code, _ = run(ctl, calls, "27331", {"D3_ALLOW_PORT": "27331"})
    expect("27331 allowed only when D3_ALLOW_PORT names it", code == 2 and calls == [("127.0.0.1", 27331)])
    code, _ = run(ctl, calls, "27337", {})
    expect("a scratch port (27337) connects", code == 2 and calls == [("127.0.0.1", 27337)])
    code, _ = run(ctl, calls, "0", {})
    expect("port 0 refused", code == 3 and not calls)
    with contextlib.redirect_stderr(io.StringIO()):
        code = ctl.main(["ctl.py"])
    expect("no port given: usage, no connection", code == 2 and not calls)
    print(f"{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
