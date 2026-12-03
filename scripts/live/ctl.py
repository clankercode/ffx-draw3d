#!/usr/bin/env python3
"""ctl.py <port> <cmd> [args-json] [timeout-s]: one ff33.control request, the response line printed.

draw3d's live checks drive a scratch game instance through ff33's control mod (newline-delimited JSON over TCP on
127.0.0.1; ff33 docs/control/protocol.md). Exit status 0 when the response says ok, 1 when it carries an error,
2 on a connection failure or timeout, 3 when the port is refused.

The port is always given explicitly (no default). Ports of games and servers in live use are refused before any
connection: 27331 (tmc instance 21, the agent playthrough) and 28933, 28937, 28940 (live web servers). A run that
really means one of them must name it in D3_ALLOW_PORT (D3_ALLOW_PORT=27331); nothing in draw3d's checks does.

    python3 -I scripts/live/ctl.py 27337 state
    python3 -I scripts/live/ctl.py 27337 checkpoint.load '{"cp":"CP-draw3d-luca-123"}' 90
"""
import json
import os
import socket
import sys

# Never driven by draw3d's checks: instance 21 (27310 + 21) runs the agent playthrough; the others are live servers.
PROTECTED_PORTS = frozenset({27331, 28933, 28937, 28940})


def refused(port: int, env: dict[str, str]) -> str | None:
    """Why `port` may not be used, or None. A protected port needs D3_ALLOW_PORT naming exactly it."""
    if not 1 <= port <= 65535:
        return f"port {port} is not a TCP port"
    if port in PROTECTED_PORTS and env.get("D3_ALLOW_PORT", "").strip() != str(port):
        return f"port {port} is in live use (instance 21 or a live server); set D3_ALLOW_PORT={port} only if you mean it"
    return None


def main(argv: list[str]) -> int:
    if len(argv) < 3:
        print(__doc__.strip(), file=sys.stderr)
        return 2
    port, cmd = int(argv[1]), argv[2]
    why = refused(port, dict(os.environ))
    if why:
        print(json.dumps({"ok": False, "error": {"code": "refused", "message": why}}))
        return 3
    args = json.loads(argv[3]) if len(argv) > 3 and argv[3] else {}
    timeout = float(argv[4]) if len(argv) > 4 else 10.0
    line = json.dumps({"id": 1, "cmd": cmd, "args": args}, separators=(",", ":")) + "\n"
    try:
        with socket.create_connection(("127.0.0.1", port), timeout=timeout) as s:
            s.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
            s.sendall(line.encode())
            buf = b""
            while not buf.endswith(b"\n"):
                chunk = s.recv(65536)
                if not chunk:
                    break
                buf += chunk
    except OSError as e:
        print(json.dumps({"ok": False, "error": {"code": "connect", "message": str(e)}}))
        return 2
    text = buf.decode("utf-8", "replace").strip()
    print(text)
    try:
        return 0 if json.loads(text).get("ok") else 1
    except ValueError:
        return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
