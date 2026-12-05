# Synthesizes the Cerberus boss-fight sound set (numpy only). Usage: python synth_cerberus.py <out_dir>
import sys, os, wave
import numpy as np

SR = 44100
rng = np.random.default_rng(7)
OUT = sys.argv[1]
os.makedirs(OUT, exist_ok=True)


def t_axis(sec):
    return np.arange(int(sec * SR)) / SR


def noise(sec):
    return rng.uniform(-1, 1, int(sec * SR))


def env_exp(sec, decay, attack=0.002):
    t = t_axis(sec)
    a = np.clip(t / max(attack, 1e-4), 0, 1)
    return a * np.exp(-t / decay)


def onepole_lp(x, fc):
    a = np.exp(-2 * np.pi * fc / SR)
    y = np.empty_like(x); s = 0.0
    for i in range(len(x)):
        s = (1 - a) * x[i] + a * s
        y[i] = s
    return y


def lp(x, fc, order=2):
    for _ in range(order):
        x = onepole_lp(x, fc)
    return x


def hp(x, fc):
    return x - lp(x, fc, 1)


def svf_bp(x, fc, q=2.0):
    """State-variable band-pass; fc may be a scalar or a per-sample array."""
    fc = np.broadcast_to(np.asarray(fc, dtype=float), x.shape)
    f = 2 * np.sin(np.pi * np.clip(fc, 20, SR / 6) / SR)
    damp = 1.0 / q
    low = band = 0.0
    y = np.empty_like(x)
    for i in range(len(x)):
        low += f[i] * band
        high = x[i] - low - damp * band
        band += f[i] * high
        y[i] = band
    return y


def svf_lp(x, fc, q=0.8):
    fc = np.broadcast_to(np.asarray(fc, dtype=float), x.shape)
    f = 2 * np.sin(np.pi * np.clip(fc, 20, SR / 6) / SR)
    damp = 1.0 / q
    low = band = 0.0
    y = np.empty_like(x)
    for i in range(len(x)):
        low += f[i] * band
        high = x[i] - low - damp * band
        band += f[i] * high
        y[i] = low
    return y


def sweep_sine(sec, f0, f1, curve=2.0):
    t = t_axis(sec)
    k = (t / sec) ** (1 / curve)
    f = f0 + (f1 - f0) * k
    return np.sin(2 * np.pi * np.cumsum(f) / SR)


def saw_from_freq(f):
    ph = np.cumsum(f) / SR
    return 2 * (ph % 1.0) - 1


def place(dst, src, at):
    i = int(at * SR)
    n = min(len(src), len(dst) - i)
    if n > 0:
        dst[i:i + n] += src[:n]


def comb(x, d, g):
    y = x.copy()
    for k in range(d, len(y), d):
        e = min(k + d, len(y))
        y[k:e] += g * y[k - d:e - d]
    return y


def reverb(x, wet=0.25, size=1.0, damp=3500):
    tail = np.concatenate([x, np.zeros(int(SR * 1.8 * size))])
    acc = np.zeros_like(tail)
    for d, g in ((1557, .80), (1617, .79), (1491, .81), (1422, .80), (1277, .78), (1356, .79)):
        acc += comb(tail, int(d * size), g)
    acc = lp(acc / 6, damp, 1)
    out = tail * (1 - wet) + acc * wet * .35
    return out


def metal(sec, freqs, decays, amps=None):
    t = t_axis(sec)
    y = np.zeros_like(t)
    amps = amps or [1] * len(freqs)
    for f, d, a in zip(freqs, decays, amps):
        y += a * np.sin(2 * np.pi * f * t + rng.uniform(0, 6.28)) * np.exp(-t / d)
    return y


def click(sec=0.004, fc=2500):
    return hp(noise(sec) * env_exp(sec, sec / 3, 0.0002), fc)


def mix(*xs):
    n = max(len(x) for x in xs)
    y = np.zeros(n)
    for x in xs: y[:len(x)] += x
    return y


def fade_tail(x, sec=0.03):
    n = min(len(x), int(sec * SR))
    x[-n:] *= np.linspace(1, 0, n)
    return x


def save(name, x, peak_db=-1.0, loop=False):
    x = np.asarray(x, dtype=float)
    x = x - np.mean(x)
    if not loop:
        above = np.nonzero(np.abs(x) > np.max(np.abs(x)) * 10 ** (-46 / 20))[0]
        if len(above): x = x[:min(len(x), above[-1] + int(.05 * SR))]
        x = fade_tail(x, 0.02)
    m = np.max(np.abs(x)) or 1.0
    x = x / m * 10 ** (peak_db / 20)
    data = (np.clip(x, -1, 1) * 32767).astype('<i2')
    with wave.open(os.path.join(OUT, name + '.wav'), 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR)
        w.writeframes(data.tobytes())
    print('wrote', name, round(len(x) / SR, 2), 's')


# ---------------------------------------------------------------- creature voice
def voice(sec, f_contour, f1_contour, f2_contour, fry=32.0, breath=.45, drive=2.5):
    t = t_axis(sec)
    n = len(t)
    f = np.interp(t, np.linspace(0, sec, len(f_contour)), f_contour)
    f = f * (1 + .02 * np.sin(2 * np.pi * 5.3 * t) + .015 * lp(noise(sec), 8, 1) * 8)
    src = saw_from_freq(f) * .7 + saw_from_freq(f * 1.007) * .5
    # vocal fry / growl rattle
    jitter = lp(noise(sec), 6, 1) * 40
    am = .55 + .45 * np.sign(np.sin(2 * np.pi * np.cumsum(fry + jitter) / SR)) * .5 + .225
    src = src * am
    br = noise(sec) * breath
    F1 = np.interp(t, np.linspace(0, sec, len(f1_contour)), f1_contour)
    F2 = np.interp(t, np.linspace(0, sec, len(f2_contour)), f2_contour)
    x = src + br
    y = svf_bp(x, F1, 3.0) * 1.0 + svf_bp(x, F2, 4.0) * .55 + svf_lp(src, 260) * .6
    y = np.tanh(drive * y / (np.max(np.abs(y)) + 1e-9))
    return lp(y, 2600, 2)   # darker, bigger animal


def envelope(sec, points):
    t = t_axis(sec)
    xs, ys = zip(*points)
    return np.interp(t, xs, ys)


def roar():
    sec = 3.2
    out = np.zeros(int(sec * SR))
    for f0, delay, gain in ((58, 0, 1.0), (74, .07, .85), (96, .14, .7)):
        s = sec - delay
        v = voice(s, [f0 * .8, f0 * 1.25, f0 * 1.35, f0 * 1.15, f0 * .85],
                  [300, 620, 700, 560, 380], [900, 1250, 1350, 1100, 850], fry=30 + f0 * .1)
        e = envelope(s, [(0, 0), (.25, .55), (.8, 1), (2.0, .85), (2.7, .35), (s, 0)])
        place(out, v * e * gain, delay)
    rumble = lp(noise(sec), 120) * envelope(sec, [(0, 0), (.5, 1), (2.4, .7), (sec, 0)]) * 3
    out += rumble
    return reverb(out, .3, 1.1, 3000)


def death():
    sec = 4.2
    v1 = voice(.9, [150, 240, 210, 140], [700, 900, 800, 600], [1500, 1900, 1700, 1300], fry=40, breath=.6)
    v1 *= envelope(.9, [(0, 0), (.08, 1), (.6, .8), (.9, 0)])
    v2 = voice(3.2, [120, 95, 70, 52, 45], [600, 520, 420, 330, 280], [1200, 1100, 950, 800, 700], fry=26, breath=.5)
    v2 *= envelope(3.2, [(0, 0), (.2, .9), (1.4, .7), (2.6, .25), (3.2, 0)])
    out = np.zeros(int(sec * SR))
    place(out, v1 * .9, 0)
    place(out, v2, .55)
    place(out, thud(1.2, 48, 28) * .9, 2.9)
    return reverb(out, .3, 1.1, 3000)


def flinch():
    sec = .75
    v = voice(sec, [130, 210, 160, 110], [650, 950, 700, 500], [1400, 2000, 1500, 1100], fry=38, breath=.5)
    v *= envelope(sec, [(0, 0), (.03, 1), (.35, .7), (sec, 0)])
    return reverb(v, .2, .9)


def bite_windup():
    sec = .9
    sn = svf_bp(noise(sec), np.linspace(900, 2200, int(sec * SR)), 2.5)
    gr = voice(sec, [70, 85, 95], [350, 450, 520], [900, 1100, 1250], fry=36, breath=.3, drive=3)
    e = envelope(sec, [(0, 0), (.6, .8), (.85, 1), (sec, 0)])
    return (sn * .5 + gr) * e


def thud(sec, f0, f1, noise_lp=300):
    body = sweep_sine(sec, f0, f1, 1.5) * env_exp(sec, sec * .3, .003)
    nz = lp(noise(sec), noise_lp) * env_exp(sec, sec * .18, .001) * 4
    out = body + nz
    out[:int(.006 * SR)] += lp(click(.006, 400), 2000, 1)[:int(.006 * SR)] * .5
    return out


def debris(sec, count, fc=3500, amp=.15):
    out = np.zeros(int(sec * SR))
    for _ in range(count):
        c = hp(noise(.012) * env_exp(.012, .003), fc) * rng.uniform(.3, 1) * amp
        place(out, c, rng.uniform(0, sec * .7))
    return out


def bite_snap():
    sec = .6
    out = np.zeros(int(sec * SR))
    for at, f in ((0, 2600), (.016, 2100)):
        place(out, mix(click(.006, 1800) * 1.2, metal(.05, [f, f * 1.47], [.012, .008], [.4, .2])), at)
    place(out, sweep_sine(.18, 120, 55) * env_exp(.18, .05) * 1.1, .01)
    place(out, lp(noise(.3), 350) * env_exp(.3, .07) * 5, .03)
    out += debris(sec, 10, 3000, .25)
    return reverb(out, .18, .8)


def step(var):
    sec = .8
    f0 = 52 * (1 + .08 * var)
    out = mix(thud(sec, f0, 30, 220), debris(sec, 5, 2500, .04))
    out = lp(out, 1800, 1)
    return reverb(out, .15, .9)


def hit_sword(var):
    sec = .35
    out = np.zeros(int(sec * SR))
    sl = svf_bp(noise(.09), np.linspace(3200 + 300 * var, 900, int(.09 * SR)), 1.8) * env_exp(.09, .03) * 1.4
    place(out, sl, 0)
    place(out, lp(noise(.08), 900) * env_exp(.08, .02) * 3, .004)
    place(out, sweep_sine(.12, 170 - 15 * var, 90) * env_exp(.12, .035) * .8, .004)
    return out


def hit_heavy():
    sec = .55
    out = np.zeros(int(sec * SR))
    place(out, sweep_sine(.35, 95, 42) * env_exp(.35, .09) * 1.2, 0)
    place(out, lp(noise(.15), 700) * env_exp(.15, .04) * 4, 0)
    place(out, svf_bp(noise(.06), 1500, 2) * env_exp(.06, .015) * 1.5, .002)
    return reverb(out, .12, .8)


def hit_crit():
    sec = .7
    out = np.zeros(int(sec * SR))
    place(out, metal(.6, [1320, 1980, 2970, 3960], [.18, .12, .08, .05], [1, .6, .35, .2]) * .5, 0)
    place(out, svf_bp(noise(.08), 2400, 1.5) * env_exp(.08, .02) * 1.2, 0)
    place(out, sweep_sine(.15, 200, 100) * env_exp(.15, .04) * .7, 0)
    return out


def winch_click(var):
    sec = .09
    f = 1 + .06 * var
    out = metal(sec, [2300 * f, 3700 * f, 5100 * f, 6900 * f], [.02, .014, .01, .007], [1, .7, .45, .3]) * .6
    out[:int(.004 * SR)] += click(.004, 3000)[:int(.004 * SR)] * 1.2
    out += lp(noise(sec), 800) * env_exp(sec, .01) * .8
    return out


def winch_lock():
    sec = 1.0
    out = np.zeros(int(sec * SR))
    place(out, lp(noise(.03), 2200) * env_exp(.03, .008) * 3, 0)
    place(out, metal(.9, [160, 382, 655, 1020, 1530, 2240], [.5, .35, .26, .2, .13, .08], [1, .8, .7, .5, .35, .2]), 0)
    place(out, sweep_sine(.2, 110, 60) * env_exp(.2, .05), 0)
    place(out, mix(metal(.5, [540, 910, 1480], [.15, .1, .07], [.6, .45, .3]) * .5, click(.004, 1500) * .6), .13)
    return reverb(out, .2, .9)


def chain_rattle(sec=.9, count=22, spread=.45):
    out = np.zeros(int(sec * SR))
    for i in range(count):
        at = rng.uniform(0, spread) * (1 + rng.uniform(0, .4))
        f = rng.uniform(2200, 5200)
        c = mix(metal(.08, [f, f * 1.37, f * 2.03], [.03, .02, .012], [1, .5, .3]), click(.002, 3000) * .5)
        place(out, c * rng.uniform(.3, 1) * np.exp(-at / (spread * .8)), at)
    return out


def chain_taut():
    sec = 1.0
    out = chain_rattle(sec, 26, .35)
    place(out, mix(sweep_sine(.3, 140, 80) * env_exp(.3, .08) * .8, lp(noise(.2), 500) * env_exp(.2, .05) * 2), 0)
    return reverb(out, .2, .9)


def shockwave():
    sec = 2.6
    out = np.zeros(int(sec * SR))
    place(out, hp(noise(.01), 500) * env_exp(.01, .003) * 2, 0)
    place(out, sweep_sine(1.6, 70, 26, 1.3) * env_exp(1.6, .45) * 1.3, 0)
    n = noise(2.0)
    place(out, svf_lp(n, np.geomspace(4000, 180, len(n)), .7) * env_exp(2.0, .45, .01) * 1.6, 0)
    out += chain_rattle(sec, 40, .9) * .9
    return reverb(out, .3, 1.2, 2500)


def collapse():
    sec = 2.0
    out = np.zeros(int(sec * SR))
    place(out, thud(1.0, 60, 30, 260), 0)
    place(out, thud(1.2, 48, 26, 220) * 1.1, .28)
    out += debris(sec, 25, 2800, .22)
    place(out, chain_rattle(.8, 14, .5) * .35, .05)
    return reverb(out, .25, 1.1, 2500)


def fire_loop():
    sec, xf = 7.0, 1.0
    n = int(sec * SR)
    rumble = lp(np.cumsum(noise(sec)) * .02, 260)
    rumble = rumble - lp(rumble, 30, 1)
    rumble *= (1 + .35 * np.sin(2 * np.pi * t_axis(sec) * .23) + .2 * lp(noise(sec), 2, 1) * 30)
    hiss = hp(noise(sec), 4000) * .015
    pops = np.zeros(n)
    for _ in range(int(sec * 28)):
        d = rng.uniform(.002, .012)
        c = svf_bp(noise(d + .02), rng.uniform(900, 3500), 1.5) * env_exp(d + .02, d) * rng.uniform(.1, 1) ** 2
        place(pops, c, rng.uniform(0, sec - .05))
    x = rumble / (np.max(np.abs(rumble)) + 1e-9) * .8 + pops * 2.0 + hiss
    # seamless loop: crossfade the extra second into the start
    k = int(xf * SR); L = n - k
    fade = np.linspace(0, 1, k)
    loop = x[:L].copy()
    loop[:k] = x[:k] * fade + x[L:] * (1 - fade)
    return loop


def fire_whoosh():
    sec = 1.6
    n = noise(sec)
    fc = np.interp(t_axis(sec), [0, .5, 1.6], [200, 2200, 700])
    w = svf_bp(n, fc, 1.2) * envelope(sec, [(0, 0), (.45, 1), (1.6, 0)])
    w += lp(noise(sec), 150) * envelope(sec, [(0, 0), (.4, 1), (1.6, 0)]) * 3
    return reverb(w, .2, 1.0)


def chord(sec, notes, cutoff=1200, detune=.006, attack=.02, decay=None):
    t = t_axis(sec)
    y = np.zeros_like(t)
    for f in notes:
        for d in (-detune, 0, detune):
            y += saw_from_freq(np.full_like(t, f * (1 + d)))
    y = svf_lp(y / (3 * len(notes)), cutoff, .9)
    e = np.clip(t / attack, 0, 1)
    if decay: e *= np.exp(-t / decay)
    return y * e


def midi(m):
    return 440 * 2 ** ((m - 69) / 12)


def wipe_sting():
    sec = 4.0
    out = np.zeros(int(sec * SR))
    place(out, chord(3.6, [midi(38), midi(45), midi(50), midi(53)], 900, attack=.05, decay=1.6) * 1.2, 0)
    place(out, chord(2.6, [midi(37), midi(44), midi(49), midi(52)], 700, attack=.3, decay=1.2) * .9, .9)
    place(out, metal(3.5, [110, 263, 421, 587, 811], [1.6, 1.1, .8, .6, .4], [1, .6, .5, .3, .2]) * .6, 0)
    place(out, thud(1.2, 55, 28), 0)
    return reverb(out, .35, 1.3, 2500)


def victory_sting():
    sec = 3.5
    out = np.zeros(int(sec * SR))
    notes = [62, 66, 69, 74]
    for i, m in enumerate(notes):
        place(out, chord(.5 if i < 3 else 2.6, [midi(m), midi(m - 12)], 2600, attack=.01, decay=.35 if i < 3 else 1.2) * (1 if i < 3 else 1.3), i * .14)
    place(out, chord(2.6, [midi(50), midi(57), midi(62), midi(66)], 1800, attack=.02, decay=1.1), .42)
    place(out, metal(2.5, [1175, 1760, 2349], [.8, .5, .3], [.5, .3, .2]) * .4, .42)
    return reverb(out, .3, 1.1, 4000)


def alert_sting():
    sec = 1.0
    out = np.zeros(int(sec * SR))
    place(out, metal(.5, [1568, 2352, 3136], [.18, .1, .06], [1, .5, .25]), 0)
    place(out, metal(.7, [2093, 3140, 4186], [.25, .14, .08], [1, .5, .25]), .12)
    place(out, sweep_sine(.25, 150, 80) * env_exp(.25, .06) * .8, 0)
    return reverb(out, .25, 1.0, 5000)


# ---------------------------------------------------------------- boss music loop
def taiko(big=1.0):
    sec = .6
    y = sweep_sine(sec, 95 * (1.1 - .15 * big), 52, 1.5) * env_exp(sec, .16 * big, .002) * 1.2
    y[:int(.05 * SR)] += lp(noise(.05), 1200) * env_exp(.05, .012) * 2.2
    return y


def anvil():
    return mix(metal(.25, [2650, 3970, 5860], [.05, .03, .02], [1, .5, .3]) * .5, click(.003, 4000) * .4)


def bass_note(f, sec):
    t = t_axis(sec)
    y = saw_from_freq(np.full_like(t, f)) + saw_from_freq(np.full_like(t, f * 1.005))
    y = svf_lp(y, np.interp(t, [0, sec], [1400, 500]), 1.2) * .5
    return y * np.clip(t / .006, 0, 1) * np.exp(-t / (sec * .7))


def boss_music():
    bpm = 132
    beat = 60 / bpm
    bars = 8
    sec = bars * 4 * beat
    total = sec + 2.5
    out = np.zeros(int(total * SR))
    # D minor: Dm Dm Bb A | Dm Dm Gm A
    roots = [38, 38, 34, 33, 38, 38, 31, 33]
    triads = {38: [50, 53, 57], 34: [46, 50, 53], 33: [45, 49, 52], 31: [43, 46, 50]}
    rhythm = [1, 0, 0, 1, 1, 0, 1, 0]
    ost = [0, 0, 12, 0, 3, 0, 7, 5]
    for b in range(bars):
        r = roots[b]
        t0 = b * 4 * beat
        place(out, chord(4 * beat + .6, [midi(n) for n in triads[r]], 650, .004, attack=.4) * .55, t0)
        for e in range(8):
            at = t0 + e * beat / 2
            if rhythm[e]: place(out, taiko(1.0 if e == 0 else .8) * (1.0 if e in (0, 4) else .7), at)
            place(out, bass_note(midi(r + ost[e]), beat / 2 * .95) * .55, at)
            if e % 2 == 1: place(out, anvil() * .25, at)
        if b % 4 == 0:
            place(out, chord(1.2, [midi(n + 12) for n in triads[r]] + [midi(r + 12)], 2200, .008, attack=.03, decay=.5) * .6, t0)
        if b == 7:
            for k in range(4): place(out, taiko(.6) * .6, t0 + 3 * beat + k * beat / 4)
    out = reverb(out, .28, 1.1, 3000)
    L = int(sec * SR)
    loop = out[:L].copy()
    tail = out[L:L + int(2.5 * SR)]
    loop[:len(tail)] += tail          # the reverb tail of the last bar wraps into the first: seamless loop
    return loop


# ---------------------------------------------------------------- chain tension (winding feel)
def make_loop(x, xf=.35):
    """Cross-fade the tail into the head so the clip loops without a click."""
    n = int(xf * SR)
    head, body, tail = x[:n], x[n:-n], x[-n:]
    ramp = np.linspace(0, 1, n)
    return np.concatenate([body, tail * (1 - ramp) + head * ramp])


def chain_drag():
    """Loop: heavy links dragged over stone while the winch reels in the slack (grind + dense small clinks)."""
    sec = 2.4
    n = int(sec * SR)
    grind = svf_bp(noise(sec), 520, 1.1) * .55 + svf_bp(noise(sec), 1400, 2.5) * .18
    wob = 1 + .45 * np.sin(2 * np.pi * 3.1 * t_axis(sec)) * np.sin(2 * np.pi * .7 * t_axis(sec) + 1)
    out = grind * wob
    at = 0.0
    while at < sec - .1:
        f = rng.uniform(1300, 3600)
        c = mix(metal(.06, [f, f * 1.41, f * 2.1], [.018, .012, .008], [1, .45, .25]), click(.002, 2200) * .6)
        place(out, c * rng.uniform(.25, .8), at)
        at += rng.uniform(.025, .09)
    return make_loop(out[:n])


def chain_strain():
    """Loop: a chain under huge load: low metal groan that wavers, with stick-slip creaks."""
    sec = 2.8
    t = t_axis(sec)
    groan = np.zeros_like(t)
    for f, a in ((92, 1), (139, .7), (211, .45), (318, .25)):
        fm = f * (1 + .03 * np.sin(2 * np.pi * .37 * t + f) + .015 * np.sin(2 * np.pi * 1.9 * t))
        groan += a * np.sin(2 * np.pi * np.cumsum(fm) / SR)
    groan *= .55 + .45 * np.sin(2 * np.pi * .45 * t + .5) ** 2
    out = lp(groan, 900) * .7
    for start, length, rate in ((.15, .55, 38), (1.05, .4, 52), (1.7, .7, 31), (2.45, .3, 60)):
        m = int(length * SR)
        tt = np.arange(m) / SR
        pulses = (np.sin(2 * np.pi * rate * tt * (1 + .4 * tt)) > .97).astype(float)
        creak = svf_bp(pulses + noise(length)[:m] * .05, rng.uniform(700, 1100), 6) * np.sin(np.pi * tt / length) ** 2 * 3
        place(out, creak, start)
    out += svf_bp(noise(sec), 2600, 8) * .05
    return make_loop(out, .4)


def chain_catch():
    """One-shot: the chain snaps straight and bites into the collar: sharp clank, deep jolt, rattle tail."""
    sec = 1.4
    out = np.zeros(int(sec * SR))
    place(out, click(.004, 1800) * 2.2, 0)
    place(out, metal(.7, [820, 1290, 1960, 2870, 4100, 5600], [.28, .2, .14, .1, .07, .05], [1, .85, .6, .45, .3, .2]) * 1.1, 0)
    place(out, sweep_sine(.35, 95, 42) * env_exp(.35, .09) * 1.4, 0)
    place(out, lp(noise(.12), 380) * env_exp(.12, .03) * 2.5, 0)
    place(out, chain_rattle(.9, 34, .3) * .7, .03)
    return reverb(out, .22, 1.0)


# ---------------------------------------------------------------- ending: group photo
def photo_shutter():
    """Camera shutter for the group photo in the ending: two mechanical clicks and a short film-advance whir."""
    out = np.zeros(int(.5 * SR))
    place(out, click(.003, 5000) * .9, 0)
    place(out, svf_bp(noise(.05), 3800, 1.5) * env_exp(.05, .012) * 1.4, .002)
    place(out, click(.003, 3500) * .7, .085)
    place(out, svf_bp(noise(.07), 2600, 1.2) * env_exp(.07, .02), .087)
    n = int(.22 * SR)
    whir = svf_bp(noise(.22), np.linspace(1800, 2600, n), 4) * np.sin(np.pi * np.linspace(0, 1, n)) ** 2 * .35
    place(out, whir, .2)
    return out


if __name__ == '__main__':
    only = set(sys.argv[2:])
    def want(n): return not only or n in only
    jobs = [
        ('CERB_Roar', roar), ('CERB_Death', death), ('CERB_Flinch', flinch), ('CERB_BiteWindup', bite_windup),
        ('CERB_BiteSnap', bite_snap), ('CERB_Step_1', lambda: step(0)), ('CERB_Step_2', lambda: step(1)), ('CERB_Step_3', lambda: step(-1)),
        ('CERB_HitSword_1', lambda: hit_sword(0)), ('CERB_HitSword_2', lambda: hit_sword(1)), ('CERB_HitHeavy', hit_heavy), ('CERB_HitCrit', hit_crit),
        ('CERB_WinchClick_1', lambda: winch_click(0)), ('CERB_WinchClick_2', lambda: winch_click(1)), ('CERB_WinchLock', winch_lock),
        ('CERB_ChainTaut', chain_taut), ('CERB_Shockwave', shockwave), ('CERB_Collapse', collapse),
        ('CERB_FireLoop', fire_loop), ('CERB_FireWhoosh', fire_whoosh),
        ('CERB_WipeSting', wipe_sting), ('CERB_VictorySting', victory_sting), ('CERB_AlertSting', alert_sting),
        ('CERB_BossMusic', boss_music),
        ('CERB_PhotoShutter', photo_shutter),
        ('CERB_ChainDrag', chain_drag), ('CERB_ChainStrain', chain_strain), ('CERB_ChainCatch', chain_catch),
    ]
    for name, fn in jobs:
        if want(name):
            is_loop = name in ('CERB_FireLoop', 'CERB_BossMusic', 'CERB_ChainDrag', 'CERB_ChainStrain')
            save(name, fn(), -3.0 if is_loop else -1.0, is_loop)
