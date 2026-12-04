# Run with: blender -b --factory-startup --python blender_pick.py -- <dl_dir> <out_dir>
# Prepares the CC0 sounds picked for the Cerberus fight (decode with Blender's audaspace, edit with numpy):
# peak-normalise, mono, trim, seamless loop (fire), single ratchet clicks cut from the winch recording.
import sys, os
import numpy as np
import aud

args = sys.argv[sys.argv.index('--') + 1:]
DL, OUT = args[0], args[1]
os.makedirs(OUT, exist_ok=True)
SR = 44100


def load(path):
    s = aud.Sound(path).resample(SR, False)
    d = np.asarray(s.data(), dtype=np.float32)  # (samples, channels)
    if d.ndim == 1:
        d = d[:, None]
    return d.mean(axis=1)


def norm(x, peak_db=-1.0):
    m = float(np.max(np.abs(x))) or 1.0
    return x / m * 10 ** (peak_db / 20)


def fades(x, fin=0.002, fout=0.03):
    x = x.copy()
    a, b = int(fin * SR), int(fout * SR)
    if a: x[:a] *= np.linspace(0, 1, a)
    if b: x[-b:] *= np.linspace(1, 0, b)
    return x


def trim(x, thresh_db=-50):
    m = np.max(np.abs(x))
    idx = np.nonzero(np.abs(x) > m * 10 ** (thresh_db / 20))[0]
    if len(idx) == 0:
        return x
    return x[max(0, idx[0] - int(.005 * SR)): min(len(x), idx[-1] + int(.03 * SR))]


def save(name, x):
    x = np.clip(x, -1, 1).astype(np.float32)
    snd = aud.Sound.buffer(x[:, None], SR)
    snd.write(os.path.join(OUT, name + '.wav'), rate=SR, channels=aud.CHANNELS_MONO, format=aud.FORMAT_S16,
              container=aud.CONTAINER_WAV, codec=aud.CODEC_PCM)
    print('SAVED', name, round(len(x) / SR, 2), 's')


# chain pulled taut
save('CERB_ChainTaut', fades(norm(trim(load(os.path.join(DL, 'rpgsfx/x/chain_02.ogg'))))))

# fire flare-up when the ring rises
save('CERB_FireWhoosh', fades(norm(trim(load(os.path.join(DL, 'rpgsfx/x/spell_fire_05.ogg'))), -2.0), 0.002, 0.15))

# fire ring loop: equal-power crossfade of the tail into the head -> seamless
fire = load(os.path.join(DL, 'fire/fire-1.wav'))
fire = fire - np.mean(fire)
xf = int(0.45 * SR)
body = fire[:len(fire) - xf].copy()
t = np.linspace(0, np.pi / 2, xf)
body[:xf] = fire[:xf] * np.sin(t) + fire[len(fire) - xf:] * np.cos(t)
save('CERB_FireLoop', norm(body, -3.0))

# winch ratchet: cut the two strongest isolated clicks from the recording
w = load(os.path.join(DL, 'winch/x/' + sorted(os.listdir(os.path.join(DL, 'winch/x')))[5]))
win = int(.005 * SR)
env = np.sqrt(np.convolve(w ** 2, np.ones(win) / win, mode='same'))
cands = []
step = int(.002 * SR)
for i in range(int(.03 * SR), len(w) - int(.12 * SR), step):
    before = env[i - int(.02 * SR):i - int(.008 * SR)].mean()
    if env[i] > 3.0 * (before + 1e-6):
        cands.append((env[i], i))
cands.sort(reverse=True)
picked = []
for e, i in cands:
    if all(abs(i - j) > int(.12 * SR) for _, j in picked):
        picked.append((e, i))
    if len(picked) == 2:
        break
for k, (_, i) in enumerate(sorted(picked, key=lambda p: p[1]), 1):
    start = i - int(.003 * SR)
    clip = w[start:start + int(.09 * SR)]
    save('CERB_WinchClick_%d' % k, fades(norm(clip), 0.001, 0.04))
print('WINCH_SOURCE', sorted(os.listdir(os.path.join(DL, 'winch/x')))[5], 'clicks at', [round(i / SR, 3) for _, i in picked])
