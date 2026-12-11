"""Play and record through libasound's private file PCM; no physical device or server is needed."""
import array
import math
import os
from pathlib import Path
import subprocess
import sys
import tempfile

def power(samples, rate, hz):
    sin = sum(value * math.sin(i * math.tau * hz / rate) for i, value in enumerate(samples))
    cos = sum(value * math.cos(i * math.tau * hz / rate) for i, value in enumerate(samples))
    return math.hypot(sin, cos) / len(samples)

with tempfile.TemporaryDirectory(prefix="wind-alsa-") as temp:
    folder = Path(temp)
    env = dict(os.environ, PULSE_SERVER=f"unix:{folder}/no-pulse-server")
    config = folder / "alsa.conf"

    def test(file, mode, infile=None):
        with config.open("w") as stream:
            stream.write(f'pcm.!default {{ type file slave.pcm {{ type null }} file "{file}" format raw')
            if infile is not None:
                stream.write(f' infile "{infile}"')
            stream.write(' }\n')
        subprocess.run(sys.argv[1:] + [mode], env=dict(env, ALSA_CONFIG_PATH=str(config)), timeout=20, check=True)

    played = folder / "played.pcm"
    test(played, "--pulse-smoke")
    raw = array.array("h")
    raw.frombytes(played.read_bytes())
    assert len(raw) > 88200, "missing 1 s of stereo PCM"
    center = (len(raw) // 4 - 22050) * 2
    for ch, own, other in ((0, 330, 660), (1, 660, 330)):
        samples = raw[center + ch:center + 88200:2]
        desired = power(samples, 44100, own)
        assert desired > 1000 and power(samples, 44100, other) < desired / 10

    source = folder / "record.pcm"
    values = array.array("h", (int(7900 * math.sin(i * math.tau * 440 / 48000)) for i in range(48000)))
    source.write_bytes(values.tobytes() * 5)
    test("/dev/null", "--mic-smoke", source)
    print("PASS: ALSA fallback kept the two playback buses separate and captured the requested 48 kHz mono signal.")
