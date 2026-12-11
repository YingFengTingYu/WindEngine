"""Feed a synthetic tone to an isolated PulseAudio sink, then record its monitor."""
import array
import math
import os
import subprocess
import sys

rate = 48000
tone = array.array("h", (int(9000 * math.sin(math.tau * 440 * i / rate)) for i in range(rate * 8)))
if sys.byteorder != "little":
    tone.byteswap()
sub = subprocess.Popen(["pacat", "--playback", "--raw", "--device=wind_test",
                        "--latency-msec=30", "--rate=48000", "--channels=1", "--format=s16le"],
                       stdin=subprocess.PIPE)
try:
    with sub.stdin:
        # Stream without waiting for this intentionally long input to drain.
        import threading
        def feed():
            try:
                sub.stdin.write(tone.tobytes())
            except (BrokenPipeError, ValueError):
                pass
        thread = threading.Thread(target=feed, daemon=True)
        thread.start()
        subprocess.run(sys.argv[1:] + ["--mic-smoke"], env=dict(os.environ, PULSE_SOURCE="wind_test.monitor"),
                       check=True, timeout=11)
        if sub.poll() is None:
            sub.terminate()
        thread.join(timeout=3)
finally:
    if sub.poll() is None:
        sub.terminate()
    sub.wait(timeout=3)
