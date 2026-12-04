# Run with: blender -b --factory-startup --python blender_ogg.py -- <in> <out.ogg> [mono]
# Encodes audio to OGG Vorbis with Blender's built-in audaspace (aud) + ffmpeg.
import sys
import aud

args = sys.argv[sys.argv.index('--') + 1:]
src, dst = args[0], args[1]
mono = len(args) > 2 and args[2] == 'mono'
snd = aud.Sound(src)
if mono:
    snd = snd.rechannel(1)
snd.write(dst, rate=44100, channels=aud.CHANNELS_MONO if mono else aud.CHANNELS_STEREO, format=aud.FORMAT_S16,
          container=aud.CONTAINER_OGG, codec=aud.CODEC_VORBIS, bitrate=160000 if not mono else 112000, buffersize=8192)
print('WRITE_DONE', dst)
