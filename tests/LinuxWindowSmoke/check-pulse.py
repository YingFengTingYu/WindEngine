"""Verify left/right bus tones through an isolated PulseAudio null sink."""
import array
import math
import subprocess
import sys
import time
import tempfile

if len(sys.argv) < 3:
    raise SystemExit("usage: check-pulse.py <sink.monitor> <command> [args...]")

with tempfile.TemporaryFile() as output, subprocess.Popen(
    ["parec", "--device=" + sys.argv[1], "--raw", "--latency-msec=20", "--rate=44100", "--channels=2", "--format=s16le"],
    stdout=output,
) as monitor:
    try:
        time.sleep(.25)
        subprocess.run(sys.argv[2:], check=True, timeout=9)
        time.sleep(.25)
    finally:
        monitor.terminate()
        monitor.wait(timeout=3)

    output.seek(0)
    raw = output.read()
data = array.array("h", raw[:len(raw) // 4 * 4])
if sys.byteorder != "little":
    data.byteswap()
left, right = data[::2], data[1::2]
assert len(left) > 44100
for index, (channel, own, other) in enumerate(((left, 330, 660), (right, 660, 330))):
    # Center of the loud section, away from the connection and drain edges.
    first = next(i for i, sample in enumerate(channel) if abs(sample) > 1000)
    part = channel[first + 4410:first + 13230]
    def power(hz):
        a, b = 0, 0
        for i, sample in enumerate(part):
            phase = math.tau * hz * i / 44100
            a += sample * math.cos(phase)
            b += sample * math.sin(phase)
        return math.hypot(a, b) / len(part)
    amplitude, cross = power(own), power(other)
    assert amplitude > 1500 and cross < amplitude / 8, (own, amplitude, cross)
    print(f"{'left' if index == 0 else 'right'} {own} Hz: {amplitude:.0f}, opposite tone: {cross:.0f}")
print("PASS: two independent WindEngine buses reached the real PulseAudio sink monitor")
