"""Cuts the chosen ElevenLabs takes and gives each the loudness of the computed sound it replaces.

usage: python master.py <takes folder> <folder with the computed sounds as wav> <out folder>
Which take, and the words it was made with, are in prompts.json. Needs numpy and scipy.
"""
import json, pathlib, sys
import numpy as np
from scipy.io import wavfile
from scipy.signal import lfilter

RATE, PEAK = 48000, 0.89


def read(path):
    rate, x = wavfile.read(path)
    assert rate == RATE and x.dtype == np.int16, path
    x = x / 32768.0
    return x if x.ndim == 2 else np.repeat(x[:, None], 2, 1)


def loudness(x):
    """Loudest 400 ms after the K weighting of ITU-R BS.1770, in dB."""
    y = lfilter([1.53512485958697, -2.69169618940638, 1.19839281085285], [1, -1.69065929318241, 0.73248077421585], x, axis=0)
    y = lfilter([1, -2, 1], [1, -1.99004745483398, 0.99007225036621], y, axis=0)
    n = int(RATE * 0.4)
    total = np.concatenate([[0], np.cumsum((y ** 2).sum(1))])
    return 10 * np.log10(max((total[n:] - total[:-n]).max() / n if len(x) > n else total[-1] / n, 1e-12))


def limit(x):
    """Turns single peaks down smoothly instead of the whole sound."""
    need = np.minimum(1, PEAK / np.maximum(np.abs(x).max(1), 1e-9))
    w = 240
    low = np.lib.stride_tricks.sliding_window_view(np.pad(need, w, mode='edge'), 2 * w + 1).min(1)
    k = np.hanning(w * 2 + 1)
    return x * np.convolve(np.pad(low, w, mode='edge'), k / k.sum(), 'valid')[:, None]


takes, old, out = map(pathlib.Path, sys.argv[1:4])
out.mkdir(parents=True, exist_ok=True)
rng = np.random.default_rng(1)
for name, p in json.loads((pathlib.Path(__file__).parent / 'prompts.json').read_text('utf-8'))['sounds'].items():
    x = read(takes / f"{name}-{p['take']}.wav")
    loud = np.abs(x).max(1)
    start = max(0, int(np.argmax(loud > loud.max() * 0.03)) - 240)
    end = len(x) - int(np.argmax(loud[::-1] > loud.max() * 0.002))
    x = x[start:end].copy()
    x[:96] *= np.linspace(0, 1, 96)[:, None]
    tail = min(len(x) // 3, int(RATE * p.get('fade', 0.08)))
    x[-tail:] *= (np.cos(np.linspace(0, np.pi, tail)) * 0.5 + 0.5)[:, None]
    goal = loudness(read(old / f'{name}.wav'))
    for _ in range(4):
        x = limit(x * 10 ** ((goal - loudness(x)) / 20))
    y = x * 32767 + rng.random(x.shape) - rng.random(x.shape)
    wavfile.write(out / f'{name}.wav', RATE, np.clip(np.round(y), -32768, 32767).astype(np.int16))
    print(f'{name:10} take {p["take"]}  {len(x) / RATE:4.2f} s  goal {goal:6.1f}  now {loudness(x):6.1f} dB  peak {20 * np.log10(np.abs(x).max()):5.1f} dB  mono {loudness(np.repeat(x.mean(1)[:, None], 2, 1)) - loudness(x):5.1f} dB')
