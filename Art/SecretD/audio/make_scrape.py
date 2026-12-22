"""Synthesises tunnel_scrape_1..3.wav: a spoon scraping packed earth behind a wall, with now and then a tink on stone.

Self-made (no source recording). Mono, 44.1 kHz, 16 bit, peak -6 dB: it plays as a quiet sound through the cellar wall.
Usage: python make_scrape.py <output folder>
"""
import sys
import wave
from pathlib import Path

import numpy as np

RATE = 44100


def bandpass(x, lo, hi):
    spectrum = np.fft.rfft(x)
    freqs = np.fft.rfftfreq(len(x), 1.0 / RATE)
    gain = np.clip((freqs - lo * 0.7) / (lo * 0.3), 0, 1) * np.clip((hi * 1.4 - freqs) / (hi * 0.4), 0, 1)
    return np.fft.irfft(spectrum * gain, len(x))


def stroke(rng, seconds):
    n = int(seconds * RATE)
    t = np.arange(n) / RATE
    noise = rng.standard_normal(n)
    body = bandpass(noise, 900, 3800)
    # Grit: the spoon's edge catches on grains, a train of short clicks whose rate follows the stroke's speed.
    grit = np.zeros(n)
    speed = np.sin(np.pi * t / seconds) ** 0.6
    pos = 0.0
    while pos < seconds:
        pos += rng.uniform(0.004, 0.018) / max(speed[min(int(pos * RATE), n - 1)], 0.15)
        i = int(pos * RATE)
        if i >= n:
            break
        length = int(rng.uniform(0.0006, 0.0025) * RATE)
        grit[i:i + length] += rng.uniform(0.3, 1.0) * rng.standard_normal(min(length, n - i))
    grit = bandpass(grit, 1800, 7000)
    # A slow wobble of the pressure on the spoon.
    pressure = 0.75 + 0.25 * np.sin(2 * np.pi * rng.uniform(2.0, 4.0) * t + rng.uniform(0, 6.28))
    env = np.minimum(1.0, t / 0.05) * np.minimum(1.0, (seconds - t) / 0.12) * speed
    return (0.55 * body / (np.abs(body).max() + 1e-9) + 0.8 * grit / (np.abs(grit).max() + 1e-9)) * env * pressure


def tink(rng):
    n = int(0.35 * RATE)
    t = np.arange(n) / RATE
    out = np.zeros(n)
    for f, a, d in ((rng.uniform(2900, 3300), 1.0, 0.07), (rng.uniform(5200, 5700), 0.6, 0.05), (rng.uniform(7600, 8200), 0.35, 0.03)):
        out += a * np.sin(2 * np.pi * f * t) * np.exp(-t / d)
    return out * 0.5


def clip(seed):
    rng = np.random.default_rng(seed)
    total = np.zeros(int(7.0 * RATE))
    at = rng.uniform(0.1, 0.3)
    while at < 6.2:
        seconds = rng.uniform(0.35, 0.85)
        s = stroke(rng, seconds) * rng.uniform(0.6, 1.0)
        i = int(at * RATE)
        end = min(len(total), i + len(s))
        total[i:end] += s[:end - i]
        if rng.random() < 0.3:
            k = tink(rng)
            j = int((at + seconds * rng.uniform(0.3, 0.8)) * RATE)
            e = min(len(total), j + len(k))
            total[j:e] += k[:e - j] * rng.uniform(0.25, 0.5)
        at += seconds + rng.uniform(0.15, 0.9)
    # Heard through earth: the top end dulled.
    total = bandpass(total, 120, 5200)
    total *= 10 ** (-6 / 20) / np.abs(total).max()
    fade = int(0.05 * RATE)
    total[-fade:] *= np.linspace(1, 0, fade)
    return total


def write(path, samples):
    data = (np.clip(samples, -1, 1) * 32767).astype("<i2").tobytes()
    with wave.open(str(path), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(RATE)
        w.writeframes(data)
    print("wrote %s (%.2f s)" % (path, len(samples) / RATE))


def main():
    out = Path(sys.argv[1])
    for i in range(1, 4):
        write(out / ("tunnel_scrape_%d.wav" % i), clip(1994 + i))


if __name__ == "__main__":
    main()
