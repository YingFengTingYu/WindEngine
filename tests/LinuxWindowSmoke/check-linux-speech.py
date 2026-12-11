"""Isolated SSIP peer for the native Linux speech adapter."""
import socket
import subprocess
import sys

with socket.create_server(("127.0.0.1", 0)) as server:
    server.settimeout(10)
    with subprocess.Popen([*sys.argv[1:], "--speech-smoke", str(server.getsockname()[1])]) as app:
        try:
            peer, _ = server.accept()
            with peer, peer.makefile("rb") as rx:
                peer.settimeout(8)
                def line(expected):
                    text = rx.readline().decode("utf-8").rstrip("\r\n")
                    assert text == expected, (text, expected)
                def send(text):
                    peer.sendall(text.replace("\n", "\r\n").encode())
                for cmd in ("CLIENT_NAME player:wind:accessibility", "SSML_MODE off", "PRIORITY MESSAGE",
                            "NOTIFICATION END on", "NOTIFICATION CANCEL on"):
                    line("SET SELF " + cmd)
                    send("200 OK\n")
                line("LIST SYNTHESIS_VOICES")
                send("200-Test Voice\ten\n200 OK\n")
                line("SPEAK")
                send("230 ready\n")
                line("中文")
                line("..leading dot")
                line(".")
                send("225-7\n225 queued\n702-7\n702 ended\n")
                line("SPEAK")
                send("230 ready\n")
                line("cancel this")
                line(".")
                send("225-8\n225 queued\n")
                line("CANCEL SELF")
                send("200 OK\n")
                assert app.wait(timeout=8) == 0
        finally:
            if app.poll() is None:
                app.kill()
