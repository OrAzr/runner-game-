#!/usr/bin/env python3
"""Outpost Zero audio generator (procedural synthesis, NumPy/SciPy only; no third-party samples).

Usage:  python3 tools/audio/generate_audio.py [outdir]
Default outdir: unity/OutpostZero/Assets/Audio  (overwrites the same filenames the game already wires).

Why this exists: the previous clips were noise-dominated ("swooshy") with no transient, no low end and no
pitch motion. Everything here is built from layers instead:
  transient (the click/crack that tells the ear *what* happened)
  + body (pitched, with a fast pitch sweep for weight)
  + tail (filtered noise / reverb for space)
then soft-saturated and peak-normalised to -1.2 dBFS (44.1 kHz, 16-bit PCM).
Loops (flame, squad fire, music) are made seamless by wrapping their tails back onto the start.
Deterministic: fixed RNG seeds, so re-running reproduces the same files.
"""
import os
import sys
import wave

import numpy as np
from scipy import signal

SR = 44100
PEAK_DB = -1.2


# ---------------------------------------------------------------- primitives
def T(n):
    return np.arange(n) / SR


def N(sec):
    return int(round(sec * SR))


def rng_for(name):
    return np.random.default_rng(abs(hash_str(name)) % (2 ** 32))


def hash_str(s):
    h = 1469598103934665603
    for c in s.encode():
        h = ((h ^ c) * 1099511628211) % (2 ** 64)
    return h


def noise(n, rng):
    return rng.standard_normal(n)


def bp(x, lo, hi, order=2):
    hi = min(hi, SR / 2 - 100)
    return signal.sosfilt(signal.butter(order, [lo, hi], btype="band", fs=SR, output="sos"), x)


def lp(x, fc, order=2):
    return signal.sosfilt(signal.butter(order, min(fc, SR / 2 - 100), btype="low", fs=SR, output="sos"), x)


def hp(x, fc, order=2):
    return signal.sosfilt(signal.butter(order, fc, btype="high", fs=SR, output="sos"), x)


def exp_env(n, tau, attack=0.0):
    t = T(n)
    e = np.exp(-t / tau)
    if attack > 0:
        e *= np.clip(t / attack, 0, 1)
    return e


def sweep(n, f0, f1, curve=4.0):
    """Sine whose frequency falls/rises exponentially from f0 to f1 over the clip (fast-then-slow)."""
    t = T(n)
    u = t / max(t[-1], 1e-9)
    f = f1 + (f0 - f1) * np.exp(-curve * u)
    return np.sin(2 * np.pi * np.cumsum(f) / SR)


def sat(x, drive=2.0):
    return np.tanh(drive * x) / np.tanh(drive)


def place(buf, clip, start, gain=1.0):
    """Add clip into buf at sample index start (clipped to the buffer)."""
    if start >= len(buf) or start + len(clip) <= 0:
        return buf
    s0 = max(start, 0)
    c0 = s0 - start
    e = min(len(buf), start + len(clip))
    buf[s0:e] += clip[c0:c0 + (e - s0)] * gain
    return buf


def reverb(x, rt60=0.6, wet=0.25, seed=7, damp=5000, predelay=0.008):
    rng = np.random.default_rng(seed)
    n = N(rt60 * 1.1)
    ir = rng.standard_normal(n) * np.exp(-6.91 * T(n) / rt60)
    ir = lp(ir, damp)
    ir[: N(predelay)] = 0
    ir /= np.sqrt(np.sum(ir ** 2)) + 1e-9
    y = signal.fftconvolve(x, ir)[: len(x) + n]
    out = np.zeros(len(y))
    out[: len(x)] += x * (1 - wet)
    out += y * wet * 1.6
    return out


def trim(x, n):
    return x[:n] if len(x) >= n else np.pad(x, (0, n - len(x)))


def fade(x, fin_ms=1.0, fout_ms=8.0):
    x = x.copy()
    a, b = N(fin_ms / 1000), N(fout_ms / 1000)
    if a > 0:
        x[:a] *= np.linspace(0, 1, a)
    if b > 0:
        x[-b:] *= np.linspace(1, 0, b)
    return x


def normalize(x, peak_db=PEAK_DB):
    p = np.max(np.abs(x)) + 1e-12
    return x * (10 ** (peak_db / 20) / p)


def make_loop(x, n):
    """x is longer than n; wrap the overhang onto the start so the loop point is seamless."""
    out = x[:n].copy()
    over = x[n:]
    out[: len(over)] += over[: n]
    return out


def midi(n):
    return 440.0 * 2 ** ((n - 69) / 12)


# ---------------------------------------------------------------- instruments
def bell(freq, dur, rng=None, bright=2.0, decay=0.25):
    n = N(dur)
    t = T(n)
    mod = bright * np.exp(-t / (decay * 0.5)) * np.sin(2 * np.pi * freq * 3.5 * t)
    x = np.sin(2 * np.pi * freq * t + mod) * np.exp(-t / decay)
    x += 0.25 * np.sin(2 * np.pi * freq * 2.0 * t) * np.exp(-t / (decay * 0.5))
    return x * np.clip(t / 0.002, 0, 1)


def saw_stack(freq, dur, detune=0.012, voices=3, brightness=2500, attack=0.02, release=0.08, sustain_tau=None):
    n = N(dur)
    t = T(n)
    x = np.zeros(n)
    for v in range(voices):
        d = (v - (voices - 1) / 2) * detune
        f = freq * (1 + d)
        x += signal.sawtooth(2 * np.pi * f * t + v * 1.7)
    x /= voices
    x = lp(x, brightness)
    env = np.clip(t / max(attack, 1e-4), 0, 1) * np.clip((dur - t) / max(release, 1e-4), 0, 1)
    if sustain_tau:
        env *= np.exp(-t / sustain_tau)
    return x * env


def vowel(src, f_a, f_b, mix, gains=(1.0, 0.6, 0.25), q=6.0):
    """Time-varying formant filter: crossfade between vowel A and B filtered copies."""
    def run(fs):
        out = np.zeros(len(src))
        for f, g in zip(fs, gains):
            bw = f / q
            out += g * bp(src, max(60, f - bw), f + bw, order=2)
        return out
    a, b = run(f_a), run(f_b)
    return a * (1 - mix) + b * mix


def glottal(n, f0_start, f0_end, rng, vib=4.5, vib_depth=0.02, jitter=0.01, growl=0.0, growl_hz=28):
    t = T(n)
    u = t / max(t[-1], 1e-9)
    f0 = f0_start + (f0_end - f0_start) * u
    f0 = f0 * (1 + vib_depth * np.sin(2 * np.pi * vib * t) + jitter * lp(rng.standard_normal(n), 30))
    ph = np.cumsum(f0) / SR
    src = signal.sawtooth(2 * np.pi * ph)
    if growl > 0:
        src *= 1 - growl * (0.5 + 0.5 * np.sin(2 * np.pi * growl_hz * t))
    return src


def shot(rng, power=1.0, tail=0.3, crack_hz=1800, body=(400, 3200)):
    """Gunshot: crack (transient) + body + low thump + room tail."""
    n = N(tail + 0.05)
    crack = hp(noise(n, rng), crack_hz) * exp_env(n, 0.0035)
    bod = bp(noise(n, rng), body[0], body[1]) * exp_env(n, 0.035 * power)
    thump = sweep(n, 210, 52, 5.0) * exp_env(n, 0.05 * power)
    click = np.zeros(n)
    click[:6] = [1.0, -0.8, 0.6, -0.4, 0.2, -0.1]
    x = 2.0 * crack + 1.6 * bod + 0.55 * thump * power + 1.0 * click
    x = sat(x, 2.4)
    tl = lp(noise(n, rng), 1400) * exp_env(n, 0.09 * (tail / 0.25)) * 0.12
    return x + tl


# ---------------------------------------------------------------- sfx builders
def sfx_rifle(rng):
    return fade(shot(rng, 1.0, 0.22)[: N(0.22)], 0.5, 20)


def sfx_shotgun(rng):
    n = N(0.55)
    x = np.zeros(n)
    place(x, shot(rng, 2.2, 0.4, crack_hz=1200, body=(200, 2500)), 0, 1.0)
    place(x, sweep(N(0.5), 130, 36, 4) * exp_env(N(0.5), 0.16), 0, 1.0)
    # pump action: two metallic clacks
    for st, f in ((0.26, 1700), (0.37, 2300)):
        c = N(0.07)
        clack = bp(noise(c, rng), f * 0.6, f * 1.6) * exp_env(c, 0.012)
        clack += 0.5 * np.sin(2 * np.pi * f * 0.5 * T(c)) * exp_env(c, 0.01)
        place(x, clack, N(st), 0.45)
    x = reverb(x, 0.35, 0.18, seed=3)
    return fade(trim(sat(x, 1.6), n), 0.5, 40)


def sfx_squad_fire_loop(rng):
    n = N(2.0)
    pad = N(0.5)
    buf = np.zeros(n + pad)
    shots = [shot(np.random.default_rng(100 + i), 0.9, 0.2)[: N(0.2)] for i in range(6)]
    t = 0.0
    while t < 2.0:
        s = shots[rng.integers(len(shots))]
        # random pitch (resample) + gain for variation
        r = 2 ** rng.uniform(-0.25, 0.25)
        s2 = signal.resample(s, int(len(s) / r))
        place(buf, s2, N(t), rng.uniform(0.25, 0.8))
        t += rng.exponential(1 / 15.0)
    bed = lp(noise(n + pad, rng), 300) * 0.05
    x = make_loop(buf + bed, n)
    return sat(x, 1.8)


def sfx_flamethrower_loop(rng):
    n = N(1.75)
    pad = N(0.25)
    m = n + pad
    t = T(m)
    flutter = 0.65 + 0.35 * lp(noise(m, rng), 9) / (np.std(lp(noise(m, rng), 9)) + 1e-9) * 0.3
    roar = lp(noise(m, rng), 1300, 3) * flutter
    hiss = hp(noise(m, rng), 3500) * 0.18 * flutter
    rumble = lp(noise(m, rng), 110) * 1.2
    crackle = np.zeros(m)
    for _ in range(int(32 * m / SR)):
        p = rng.integers(0, m - 400)
        c = hp(noise(300, rng), 1500) * exp_env(300, rng.uniform(0.001, 0.004))
        crackle[p:p + 300] += c * rng.uniform(0.3, 1.0)
    x = 0.8 * roar + hiss + 0.55 * rumble + 0.9 * crackle
    x = make_loop(x, n)
    return sat(normalize(x, -6), 1.6)


def sfx_gate_good(rng):
    n = N(0.7)
    x = np.zeros(n)
    for i, note in enumerate((76, 79, 84, 88)):
        place(x, bell(midi(note), 0.5, bright=1.6, decay=0.22), N(0.07 * i), 0.8 - 0.05 * i)
    place(x, hp(noise(N(0.12), rng), 6000) * exp_env(N(0.12), 0.03), 0, 0.1)
    return fade(reverb(x, 0.35, 0.2, seed=5)[:n], 0.5, 60)


def sfx_gate_bad(rng):
    n = N(0.55)
    t = T(n)
    thud = sweep(n, 130, 45, 5) * exp_env(n, 0.14)
    buzz = (signal.sawtooth(2 * np.pi * np.cumsum(np.linspace(150, 90, n)) / SR) +
            signal.sawtooth(2 * np.pi * np.cumsum(np.linspace(159, 96, n)) / SR))
    buzz = lp(buzz, 900) * exp_env(n, 0.2) * 0.45
    x = sat(thud * 1.2 + buzz + 0.3 * hp(noise(n, rng), 800) * exp_env(n, 0.012), 2.0)
    return fade(x, 0.5, 40)


def sfx_gate_tick(rng):
    n = N(0.06)
    t = T(n)
    x = np.sin(2 * np.pi * 1500 * t) * exp_env(n, 0.012) + 0.5 * np.sin(2 * np.pi * 3000 * t) * exp_env(n, 0.006)
    x[:3] += [0.8, -0.6, 0.3]
    return fade(x, 0.2, 10)


def groan_core(rng, dur, f0a, f0b, va, vb, growl=0.45, breath=0.12):
    n = N(dur)
    src = glottal(n, f0a, f0b, rng, growl=growl)
    src = src + 0.35 * noise(n, rng)
    x = vowel(src, va, vb, np.linspace(0, 1, n) ** 1.3)
    x += breath * lp(noise(n, rng), 1800) * np.hanning(n)
    env = np.clip(T(n) / 0.08, 0, 1) * np.clip((dur - T(n)) / (dur * 0.5), 0, 1) ** 0.8
    return sat(x * env, 2.5)


def sfx_zombie_groan(rng):
    x = groan_core(rng, 1.15, 102, 66, (700, 1100, 2500), (420, 800, 2300))
    x = reverb(x, 0.4, 0.15, seed=11)
    return fade(trim(x, N(1.15)), 5, 60)


def sfx_zombie_hit(rng):
    n = N(0.12)
    thud = sweep(n, 170, 62, 5) * exp_env(n, 0.045)
    slap = bp(noise(n, rng), 500, 3500) * exp_env(n, 0.022)
    x = sat(0.6 * thud + 1.8 * slap, 2.0)
    x[:4] += [0.6, -0.5, 0.3, -0.2]
    return fade(x, 0.3, 15)


def sfx_zombie_death(rng):
    n = N(0.55)
    g = groan_core(rng, 0.45, 150, 70, (650, 1050, 2400), (400, 760, 2200), growl=0.55)
    splat = lp(noise(n, rng), 2500) * exp_env(n, 0.07)
    splat = lp(splat, 900)
    thud = sweep(n, 140, 48, 5) * exp_env(n, 0.09)
    x = np.zeros(n)
    place(x, g, 0, 0.8)
    place(x, splat, N(0.04), 0.9)
    place(x, thud, 0, 1.0)
    return fade(sat(x, 1.8), 0.5, 50)


def sfx_soldier_lost(rng):
    n = N(0.4)
    g = groan_core(rng, 0.32, 260, 150, (650, 1100, 2600), (480, 850, 2400), growl=0.2, breath=0.05)
    thud = sweep(n, 160, 60, 5) * exp_env(n, 0.06)
    x = np.zeros(n)
    place(x, g, 0, 0.75)
    place(x, thud, 0, 0.9)
    return fade(sat(x, 1.6), 0.5, 40)


def sfx_crate_open(rng):
    n = N(0.5)
    crack = bp(noise(n, rng), 700, 4500) * exp_env(n, 0.02)
    body = sweep(n, 320, 110, 5) * exp_env(n, 0.07)
    x = np.zeros(n)
    place(x, crack, 0, 1.0)
    place(x, body, 0, 0.9)
    click = bp(noise(N(0.03), rng), 2500, 7000) * exp_env(N(0.03), 0.006)
    place(x, click, N(0.07), 0.7)
    for i, note in enumerate((84, 88, 91)):
        place(x, bell(midi(note), 0.3, bright=1.2, decay=0.12), N(0.12 + 0.07 * i), 0.5)
    return fade(sat(x, 1.6), 0.5, 50)


def sfx_boss_roar(rng):
    dur = 1.8
    n = N(dur)
    t = T(n)
    u = t / dur
    f0 = 52 + 26 * np.sin(np.pi * np.clip(u * 1.2, 0, 1)) - 10 * u
    f0 = f0 * (1 + 0.03 * np.sin(2 * np.pi * 6.5 * t))
    src = signal.sawtooth(2 * np.pi * np.cumsum(f0) / SR)
    src *= 1 - 0.55 * (0.5 + 0.5 * np.sin(2 * np.pi * 19 * t))
    src += 0.5 * noise(n, rng)
    x = vowel(src, (560, 900, 2000), (360, 640, 1700), np.clip(u * 1.4, 0, 1), gains=(1.0, 0.8, 0.3), q=4)
    x += 0.8 * lp(src, 140)
    x = sat(x, 5.0)
    env = np.clip(t / 0.06, 0, 1) * np.exp(-np.clip(t - 0.5, 0, None) / 0.9)
    x = reverb(x * env, 1.2, 0.3, seed=21)
    return fade(trim(x, n), 2, 200)


def sfx_boss_death(rng):
    n = N(2.0)
    t = T(n)
    f0 = 74 * np.exp(-1.0 * t / 2.0) - 14
    src = signal.sawtooth(2 * np.pi * np.cumsum(f0) / SR) * (1 - 0.5 * (0.5 + 0.5 * np.sin(2 * np.pi * 14 * t)))
    src += 0.4 * noise(n, rng)
    x = vowel(src, (520, 850, 1900), (300, 520, 1500), np.clip(t / 1.4, 0, 1), gains=(1.0, 0.7, 0.2), q=4)
    x = sat(x * np.exp(-t / 0.9), 4.0)
    boom = sweep(n, 95, 26, 3) * exp_env(n, 0.55) * 1.4
    rumble = lp(noise(n, rng), 120) * exp_env(n, 0.8) * 1.2
    debris = hp(noise(n, rng), 600) * exp_env(n, 0.25) * 0.25
    y = x * 0.8 + boom + rumble + debris
    y = reverb(y, 1.4, 0.3, seed=23)
    return fade(trim(y, n), 0.5, 250)


def sfx_slam_windup(rng):
    n = N(0.85)
    t = T(n)
    u = t / 0.85
    # rising band-limited noise "gathering power" + rising sub tone
    x = np.zeros(n)
    base = noise(n, rng)
    for i, fc in enumerate((180, 420, 950, 2200)):
        band = bp(base, fc * 0.6, fc * 1.5)
        env = np.exp(-((u - (0.25 + 0.2 * i)) ** 2) / 0.05)
        x += band * env * (0.6 + 0.2 * i)
    tone = sweep(n, 45, 200, 0.0) * 0  # placeholder to keep structure simple
    f = 55 + 150 * u ** 2
    tone = np.sin(2 * np.pi * np.cumsum(f) / SR) * (0.3 + 0.7 * u)
    trem = 0.7 + 0.3 * np.sin(2 * np.pi * (6 + 18 * u) * t)
    x = (x * 0.8 + tone * 0.9) * trem * np.clip(u * 3, 0, 1) * np.clip((0.85 - t) / 0.05, 0, 1)
    return sat(x, 1.8)


def sfx_slam_impact(rng):
    n = N(1.15)
    t = T(n)
    boom = sweep(n, 120, 28, 4) * exp_env(n, 0.42) * 1.4
    crack = hp(noise(n, rng), 700) * exp_env(n, 0.018)
    debris = bp(noise(n, rng), 200, 2500) * exp_env(n, 0.35)
    gate = (rng.random(n // 220 + 1) > 0.45).astype(float).repeat(220)[:n]
    debris *= lp(gate, 400)
    rumble = lp(noise(n, rng), 80) * exp_env(n, 0.6) * 1.0
    x = boom + 0.9 * crack + 0.45 * debris + rumble
    x = reverb(sat(x, 2.4), 0.9, 0.25, seed=31)
    return fade(trim(x, n), 0.3, 150)


def sfx_barrel_hit(rng):
    n = N(0.16)
    t = T(n)
    f0 = 430
    x = np.zeros(n)
    for ratio, g, tau in ((1.0, 1.0, 0.07), (2.32, 0.7, 0.05), (4.25, 0.5, 0.035), (6.63, 0.3, 0.02)):
        x += g * np.sin(2 * np.pi * f0 * ratio * t + rng.uniform(0, 6.28)) * np.exp(-t / tau)
    x += 0.8 * bp(noise(n, rng), 1500, 6000) * exp_env(n, 0.004)
    return fade(sat(x * 0.6, 1.6), 0.2, 20)


def sfx_barrel_explode(rng):
    n = N(1.3)
    t = T(n)
    boom = sweep(n, 150, 34, 3.5) * exp_env(n, 0.45) * 1.5
    blast = lp(noise(n, rng), 6000) * exp_env(n, 0.12)
    blast = blast * 0.5 + lp(blast, 900) * 0.8
    crack = hp(noise(n, rng), 900) * exp_env(n, 0.012)
    debris = np.zeros(n)
    for _ in range(46):
        p = N(rng.uniform(0.05, 1.0))
        c = N(0.03)
        if p + c < n:
            debris[p:p + c] += bp(noise(c, rng), 400, 4000) * exp_env(c, rng.uniform(0.004, 0.012)) * rng.uniform(0.15, 0.6) * np.exp(-p / SR / 0.5)
    rumble = lp(noise(n, rng), 90) * exp_env(n, 0.7)
    x = boom + 1.0 * blast + 0.9 * crack + debris + 0.9 * rumble
    x = reverb(sat(x, 2.6), 1.0, 0.28, seed=41)
    return fade(trim(x, n), 0.3, 200)


def sfx_recruit_join(rng):
    n = N(0.38)
    x = np.zeros(n)
    place(x, bell(midi(79), 0.3, bright=1.2, decay=0.12), 0, 0.8)
    place(x, bell(midi(86), 0.3, bright=1.2, decay=0.14), N(0.09), 0.9)
    place(x, hp(noise(N(0.08), rng), 5000) * exp_env(N(0.08), 0.02), N(0.09), 0.08)
    return fade(x, 0.5, 40)


def sfx_radio_bark(rng):
    n = N(0.28)
    chop = (rng.random(n // 400 + 1) > 0.25).astype(float).repeat(400)[:n]
    chop = lp(chop, 800)
    stat = bp(noise(n, rng), 350, 3200) * chop
    env = np.clip(T(n) / 0.005, 0, 1) * np.clip((0.28 - T(n)) / 0.03, 0, 1)
    x = stat * env
    beep = np.sin(2 * np.pi * 1150 * T(N(0.05))) * np.hanning(N(0.05))
    place(x, beep, N(0.02), 0.35)
    place(x, beep * 0.8, N(0.2), 0.3)
    x = np.round(x * 0.6 * 24) / 24  # light bit-crush for walkie-talkie grit
    return fade(sat(x, 1.8), 0.5, 20)


def sfx_ui_click(rng):
    n = N(0.05)
    t = T(n)
    x = np.sin(2 * np.pi * 2100 * t) * exp_env(n, 0.007) + 0.3 * bp(noise(n, rng), 3000, 9000) * exp_env(n, 0.002)
    return fade(x, 0.2, 8)


def sting_victory(rng):
    n = N(1.8)
    x = np.zeros(n)
    for st, notes, dur in ((0.0, (62, 66, 69), 0.22), (0.18, (66, 69, 73), 0.22), (0.36, (69, 73, 76), 0.22),
                           (0.54, (74, 78, 81, 86), 1.2)):
        for nt in notes:
            place(x, saw_stack(midi(nt), dur, brightness=3200, attack=0.015, release=0.1, voices=3), N(st), 0.35)
    for st, g in ((0.0, 0.9), (0.54, 1.0)):
        place(x, sweep(N(0.4), 110, 48, 4) * exp_env(N(0.4), 0.15), N(st), g)
    cym = hp(noise(N(1.2), rng), 5500) * exp_env(N(1.2), 0.5, attack=0.15) * 0.2
    place(x, cym, N(0.54), 1.0)
    x = reverb(x, 0.9, 0.2, seed=51)
    return fade(trim(sat(x, 1.4), n), 0.5, 200)


def sting_defeat(rng):
    n = N(2.1)
    x = np.zeros(n)
    seq = ((0.0, 69), (0.38, 67), (0.76, 65), (1.14, 62))
    for st, nt in seq:
        d = 0.9 if st == 1.14 else 0.5
        for off in (0, -12):
            place(x, saw_stack(midi(nt + off), d, brightness=1500, attack=0.03, release=0.2, voices=3, detune=0.02), N(st), 0.4)
    place(x, sweep(N(1.2), 70, 32, 2) * exp_env(N(1.2), 0.5, attack=0.01), N(1.14), 0.9)
    x = reverb(x, 1.4, 0.3, seed=61)
    return fade(trim(sat(x, 1.5), n), 0.5, 300)


# ---------------------------------------------------------------- music
BPM = 128
BEAT = 60.0 / BPM
BARS = 16
LOOP_N = N(BARS * 4 * BEAT)  # 30.0 s exactly


def st_place(buf, mono, start, gain=1.0, pan=0.0):
    l = gain * np.cos((pan + 1) * np.pi / 4)
    r = gain * np.sin((pan + 1) * np.pi / 4)
    place(buf[0], mono, start, l)
    place(buf[1], mono, start, r)


def kick(rng):
    n = N(0.28)
    x = sweep(n, 160, 44, 7) * exp_env(n, 0.13)
    x[:5] += [0.9, -0.7, 0.4, -0.2, 0.1]
    return sat(x * 1.4, 1.8)


def snare(rng):
    n = N(0.22)
    x = 0.9 * bp(noise(n, rng), 1200, 7500) * exp_env(n, 0.06)
    x += 0.7 * np.sin(2 * np.pi * 190 * T(n)) * exp_env(n, 0.045)
    return sat(x, 1.6)


def clap(rng):
    n = N(0.2)
    x = np.zeros(n)
    for o in (0, 0.012, 0.024):
        c = bp(noise(n, rng), 900, 6000) * exp_env(n, 0.03)
        place(x, c, N(o), 0.7)
    x += 0.5 * bp(noise(n, rng), 1000, 5000) * exp_env(n, 0.09)
    return x


def hat(rng, open_=False):
    n = N(0.18 if open_ else 0.05)
    return hp(noise(n, rng), 7000) * exp_env(n, 0.07 if open_ else 0.012) * 0.7


def tom(freq):
    n = N(0.3)
    return sweep(n, freq * 1.5, freq, 6) * exp_env(n, 0.14)


def bass_note(freq, dur):
    n = N(dur)
    t = T(n)
    x = signal.sawtooth(2 * np.pi * freq * t) * 0.6 + np.sign(np.sin(2 * np.pi * freq * t)) * 0.3
    x += 0.6 * np.sin(2 * np.pi * freq * t)
    x = lp(x, 520)
    env = np.clip(t / 0.004, 0, 1) * np.exp(-t / (dur * 0.8)) * np.clip((dur - t) / 0.02, 0, 1)
    return sat(x * env, 1.8)


def pluck(freq, dur=0.22):
    n = N(dur)
    t = T(n)
    x = np.sign(np.sin(2 * np.pi * freq * t)) * 0.5 + signal.sawtooth(2 * np.pi * freq * 1.003 * t) * 0.5
    cutoff = 400 + 4200 * np.exp(-t / 0.05)
    # cheap time-varying low-pass: blend three static filters by the envelope
    lo, mid, hi = lp(x, 500), lp(x, 1800), lp(x, 6000)
    e = np.exp(-t / 0.05)
    y = lo * (1 - e) + (mid * 0.5 + hi * 0.5) * e
    return y * np.exp(-t / (dur * 0.5)) * np.clip((dur - t) / 0.01, 0, 1)


def stab(notes, dur=0.18):
    n = N(dur)
    x = np.zeros(n)
    for nt in notes:
        x += saw_stack(midi(nt), dur, brightness=3500, attack=0.004, release=0.05, voices=3, detune=0.015)
    return sat(x * 0.45, 2.0) * np.exp(-T(n) / 0.1)


CHORDS = [  # per bar, 4-bar cycle: Dm | Bb | F | C
    dict(root=38, tones=(62, 65, 69), arp=(62, 65, 69, 74)),
    dict(root=34, tones=(58, 62, 65), arp=(58, 62, 65, 70)),
    dict(root=41, tones=(60, 65, 69), arp=(60, 65, 69, 72)),
    dict(root=36, tones=(60, 64, 67), arp=(60, 64, 67, 72)),
]


def pad_chord(tones, dur):
    x = np.zeros(N(dur))
    for nt in tones:
        x += saw_stack(midi(nt - 12), dur, brightness=1100, attack=0.5, release=0.6, voices=4, detune=0.008)
    return x * 0.18


def sidechain(length, kick_times, depth=0.65, rel=0.18):
    env = np.ones(length)
    for kt in kick_times:
        n = N(rel)
        s = kt
        if s >= length:
            continue
        curve = 1 - depth * np.exp(-T(n) / (rel * 0.35))
        e = min(n, length - s)
        env[s:s + e] = np.minimum(env[s:s + e], curve[:e])
    return env


def stereo_delay(buf, time_s, feedback=0.35, mix=0.3):
    d = N(time_s)
    out = [b.copy() for b in buf]
    for ch in (0, 1):
        src = buf[1 - ch]  # ping-pong
        echo = np.zeros(len(src) + d * 4)
        place(echo, src, d, 1.0)
        place(echo, src, d * 2, feedback)
        place(echo, src, d * 3, feedback ** 2)
        wrapped = make_loop(echo, len(src))
        out[ch] = out[ch] + wrapped * mix
    return out


def finish_music(parts, peak_db=-3.0):
    # tails already wrapped; soft limit then normalise (stereo-linked)
    l, r = parts
    pk = max(np.max(np.abs(l)), np.max(np.abs(r))) + 1e-9
    l, r = l / pk, r / pk
    l, r = np.tanh(1.2 * l) / np.tanh(1.2), np.tanh(1.2 * r) / np.tanh(1.2)
    pk = max(np.max(np.abs(l)), np.max(np.abs(r)))
    g = 10 ** (PEAK_DB / 20) / pk
    return np.stack([l * g, r * g], axis=1)


def render_music(boss):
    rng = np.random.default_rng(77 if boss else 55)
    pad_n = N(3.0)
    L = LOOP_N + pad_n
    buf = [np.zeros(L), np.zeros(L)]
    bar = 4 * BEAT
    K, S, C = kick(rng), snare(rng), clap(rng)
    H, HO = hat(rng), hat(rng, True)
    kick_times = []

    def bs(bar_i, beat):  # sample index of a beat position
        return N(bar_i * bar + beat * BEAT)

    for b in range(BARS):
        ch = CHORDS[b % 4]
        phase = b // 4  # 0 intro, 1 build, 2 full, 3 full + fill
        last = b == BARS - 1
        if not boss:
            # drums
            for beat in range(4):
                kick_times.append(bs(b, beat))
                st_place(buf, K, bs(b, beat), 1.0)
            for beat in (1, 3):
                if phase >= 1:
                    st_place(buf, S, bs(b, beat), 0.8)
                    st_place(buf, C, bs(b, beat), 0.35 if phase >= 2 else 0.2)
            for e in range(8):
                g = 0.45 if e % 2 == 0 else 0.8
                if phase >= 0:
                    st_place(buf, H, bs(b, e * 0.5), g * 0.5, pan=0.25 if e % 2 else -0.15)
            if phase >= 2:
                for beat in range(4):
                    st_place(buf, HO, bs(b, beat + 0.5), 0.35, pan=0.3)
            if last:
                for i in range(8):
                    st_place(buf, S, bs(b, 2 + i * 0.25), 0.35 + 0.08 * i)
            # bass: driving 8ths with octave jump
            for e in range(8):
                f = midi(ch["root"]) * (2 if e % 4 == 3 else 1)
                st_place(buf, bass_note(f, BEAT * 0.5), bs(b, e * 0.5), 0.75)
            # pad
            st_place(buf, pad_chord(ch["tones"], bar + 0.6), bs(b, 0), 0.9 if phase < 2 else 1.0, pan=-0.2)
            # arp
            if phase >= 1:
                for s16 in range(16):
                    note = ch["arp"][(s16 % 8 if s16 % 8 < 4 else 7 - s16 % 8)]
                    g = 0.28 if phase == 1 else 0.4
                    st_place(buf, pluck(midi(note + 12), 0.2), bs(b, s16 * 0.25), g, pan=-0.45 + 0.9 * ((s16 % 4) / 3))
        else:
            # boss layer: sits ON TOP of the battle loop (same tempo). Adds weight and urgency, avoids the
            # kick's low end: toms, 16th hats, double-time snare accents, stabs, octave bass pulse, siren-ish riser.
            for s16 in range(16):
                st_place(buf, H, bs(b, s16 * 0.25), 0.45 if s16 % 2 else 0.3, pan=-0.3 + 0.6 * (s16 % 2))
            for beat in (1, 3):
                st_place(buf, S, bs(b, beat), 0.55)
                st_place(buf, S, bs(b, beat + 0.5), 0.3)
            for beat, fq in ((0.5, 90), (1.75, 80), (2.5, 100), (3.25, 70)):
                st_place(buf, tom(fq), bs(b, beat), 0.8, pan=-0.3 if fq > 85 else 0.3)
            for beat in (0.0, 0.75, 1.5, 2.25, 3.0):
                st_place(buf, stab(ch["tones"] + (ch["tones"][0] + 12,), 0.2), bs(b, beat), 0.5, pan=0.15)
            for s16 in range(16):
                f = midi(ch["root"] + (12 if s16 % 4 == 2 else 0))
                st_place(buf, bass_note(f, BEAT * 0.22), bs(b, s16 * 0.25), 0.55)
            for s16 in range(16):
                note = ch["arp"][s16 % 4]
                st_place(buf, pluck(midi(note + 24), 0.14), bs(b, s16 * 0.25), 0.22, pan=0.5 - (s16 % 4) / 3)
            if b % 4 == 3:  # riser into each 4-bar cycle
                rn = N(2 * BEAT)
                rs = hp(noise(rn, rng), 2500) * np.linspace(0, 1, rn) ** 2 * 0.4
                st_place(buf, rs, bs(b, 2), 1.0)
    if not boss:
        sc = sidechain(L, kick_times)
        for c in (0, 1):
            buf[c] = buf[c] * sc
        # re-add kick on top so it isn't ducked by its own sidechain
        for t0 in kick_times:
            st_place(buf, K, t0, 0.5)
    buf = stereo_delay(buf, BEAT * 0.75, 0.3, 0.18)
    buf = [make_loop(b, LOOP_N) for b in buf]
    buf = [reverb(b, 0.8, 0.12, seed=90 + i)[:LOOP_N] for i, b in enumerate(buf)]
    return finish_music(buf)


# ---------------------------------------------------------------- driver
SFX = {
    "sfx_rifle.wav": sfx_rifle,
    "sfx_shotgun.wav": sfx_shotgun,
    "sfx_flamethrower_loop.wav": sfx_flamethrower_loop,
    "sfx_squad_fire_loop.wav": sfx_squad_fire_loop,
    "sfx_gate_good.wav": sfx_gate_good,
    "sfx_gate_bad.wav": sfx_gate_bad,
    "sfx_gate_tick.wav": sfx_gate_tick,
    "sfx_zombie_groan.wav": sfx_zombie_groan,
    "sfx_zombie_hit.wav": sfx_zombie_hit,
    "sfx_zombie_death.wav": sfx_zombie_death,
    "sfx_soldier_lost.wav": sfx_soldier_lost,
    "sfx_crate_open.wav": sfx_crate_open,
    "sfx_boss_roar.wav": sfx_boss_roar,
    "sfx_boss_death.wav": sfx_boss_death,
    "sfx_slam_windup.wav": sfx_slam_windup,
    "sfx_slam_impact.wav": sfx_slam_impact,
    "sfx_barrel_hit.wav": sfx_barrel_hit,
    "sfx_barrel_explode.wav": sfx_barrel_explode,
    "sfx_recruit_join.wav": sfx_recruit_join,
    "sfx_radio_bark.wav": sfx_radio_bark,
    "sfx_ui_click.wav": sfx_ui_click,
    "sting_victory.wav": sting_victory,
    "sting_defeat.wav": sting_defeat,
}


def write_wav(path, x):
    x = np.asarray(x)
    pcm = np.clip(x, -1, 1)
    pcm = (pcm * 32767).astype("<i2")
    with wave.open(path, "wb") as w:
        w.setnchannels(1 if pcm.ndim == 1 else pcm.shape[1])
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.normpath(
        os.path.join(here, "..", "..", "unity", "OutpostZero", "Assets", "Audio"))
    os.makedirs(out, exist_ok=True)
    for name, fn in SFX.items():
        x = fn(rng_for(name))
        write_wav(os.path.join(out, name), normalize(x))
        print("wrote", name)
    write_wav(os.path.join(out, "music_battle_loop.wav"), render_music(False))
    print("wrote music_battle_loop.wav")
    write_wav(os.path.join(out, "music_boss_layer.wav"), render_music(True))
    print("wrote music_boss_layer.wav")


if __name__ == "__main__":
    main()
