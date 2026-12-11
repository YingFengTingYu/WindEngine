"""Test default-output changes with an isolated PulseAudio server and real PCM monitors."""
import array
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time
from contextlib import ExitStack

if len(sys.argv) < 2:
    raise SystemExit("usage: check-pulse-route.py <command> [args...] --pulse-route-smoke")


def wait_for(check, message, timeout=4):
    end = time.monotonic() + timeout
    while time.monotonic() < end:
        value = check()
        if value is not None:
            return value
        time.sleep(.04)
    raise AssertionError(message)


def stop(process):
    if process.poll() is None:
        process.terminate()
        try:
            process.wait(timeout=3)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()


with tempfile.TemporaryDirectory(prefix="wind-pulse-") as root, ExitStack() as cleanup:
    env = os.environ.copy()
    env.pop("PULSE_SINK", None)
    env.pop("PULSE_SOURCE", None)
    # Some CI sandboxes allow loopback TCP but not Unix-domain sockets.
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        port = listener.getsockname()[1]
    cookie = str(Path(root) / "cookie")
    with open(cookie, "wb") as secret:
        secret.write(os.urandom(256))
    env.update(PULSE_SERVER=f"tcp:127.0.0.1:{port}", PULSE_COOKIE=cookie,
               PULSE_RUNTIME_PATH=root, PULSE_STATE_PATH=root, XDG_CONFIG_HOME=root)
    log = cleanup.enter_context(open(Path(root) / "pulse.log", "w+"))
    server = subprocess.Popen(
        ["pulseaudio", "-n", "--daemonize=no", "--use-pid-file=no", "--exit-idle-time=-1",
         "-L", f"module-native-protocol-tcp listen=127.0.0.1 port={port} auth-cookie={cookie}"],
        env=env, stdout=log, stderr=log)
    cleanup.callback(stop, server)

    def ctl(*args):
        return subprocess.check_output(["pactl", *args], env=env, text=True, timeout=4).strip()

    def ready():
        if server.poll() is not None:
            log.seek(0)
            raise RuntimeError(log.read())
        try:
            return subprocess.run(["pactl", "info"], env=env, timeout=2,
                                  stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL).returncode == 0 or None
        except subprocess.TimeoutExpired:
            return None

    wait_for(ready, "isolated PulseAudio never became ready")
    modules = {name: ctl("load-module", "module-null-sink", f"sink_name={name}", "rate=44100")
               for name in ("speaker", "headset", "other")}
    sinks = {item["name"]: item["index"] for item in json.loads(ctl("--format=json", "list", "sinks"))}
    ctl("set-default-sink", "speaker")

    monitors = {}
    for name in ("speaker", "headset"):
        capture = cleanup.enter_context(open(Path(root) / f"{name}.raw", "w+b"))
        proc = subprocess.Popen(
            ["parec", f"--device={name}.monitor", "--raw", "--latency-msec=20",
             "--rate=44100", "--channels=2", "--format=s16le"], env=env, stdout=capture)
        cleanup.callback(stop, proc)
        monitors[name] = capture

    game = subprocess.Popen(sys.argv[1:], env=env, stdin=subprocess.PIPE, text=True)
    cleanup.callback(stop, game)

    def playing_on(name, index=None):
        if game.poll() is not None:
            raise RuntimeError(f"playback test exited early ({game.returncode})")
        return next((item["index"] for item in json.loads(ctl("--format=json", "list", "sink-inputs"))
                     if item["sink"] == sinks[name] and (index is None or item["index"] == index)
                     and item["properties"].get("media.name") == "Game audio"), None)

    def verify_pcm(name):
        fd = monitors[name].fileno()
        start = os.fstat(fd).st_size
        start += -start % 4

        def signal():
            raw = os.pread(fd, 44100 * 4, start)
            samples = array.array("h", raw[:len(raw) // 4 * 4])
            if sys.byteorder != "little":
                samples.byteswap()
            return True if all(sum(abs(x) > 1000 for x in samples[ch::2]) >= 1100 for ch in (0, 1)) else None

        wait_for(signal, f"no PCM from both engine buses appeared on {name}")
        print(f"PASS: both audio buses reached {name}.monitor", flush=True)

    index = wait_for(lambda: playing_on("speaker"), "stream did not start on the default output")
    verify_pcm("speaker")

    # PulseAudio >= 14 may migrate a default stream itself. A manually placed stream
    # on a third sink distinguishes WindEngine's routing from native auto-migration.
    ctl("move-sink-input", str(index), "other")
    wait_for(lambda: playing_on("other", index), "could not establish a non-default stream")
    ctl("set-default-sink", "headset")
    wait_for(lambda: playing_on("headset", index), "engine did not follow new default with the same sink input")
    verify_pcm("headset")

    ctl("unload-module", modules["headset"])
    assert ctl("get-default-sink") == "speaker", "unexpected fallback device"
    wait_for(lambda: playing_on("speaker", index), "engine did not recover its existing stream after removal")
    verify_pcm("speaker")

    game.stdin.write("\n")
    game.stdin.close()
    assert game.wait(timeout=4) == 0, "engine did not close cleanly"
    print(f"PASS: the same PulseAudio stream #{index} survived both output changes")
