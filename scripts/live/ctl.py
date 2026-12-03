#!/usr/bin/env python3
"""ctl.py <port> <cmd> [args-json] [timeout-s]: one ff33.control request, the response line printed.

draw3d's live checks drive a scratch game instance through ff33's control mod (newline-delimited JSON over TCP on
127.0.0.1; ff33 docs/control/protocol.md). Exit status 0 when the response says ok, 1 when it carries an error,
2 on a connection failure or timeout.

    python3 -I scripts/live/ctl.py 27337 state
    python3 -I scripts/live/ctl.py 27337 checkpoint.load '{"cp":"CP-draw3d-luca-123"}' 90
"""
import json
import socket
import sys


def main(argv: list[str]) -> int:
    if len(argv) < 3:
        print(__doc__.strip(), file=sys.stderr)
        return 2
    port, cmd = int(argv[1]), argv[2]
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
