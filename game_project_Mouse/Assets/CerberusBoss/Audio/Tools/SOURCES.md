# Cerberus boss fight — sound sources

All sounds are either made by us or CC0 (public domain, https://creativecommons.org/publicdomain/zero/1.0/).
CC0 needs no credit; the authors are listed here anyway.

## Picked/ (CC0 recordings, edited)

| File | Source | Author | Edit |
|---|---|---|---|
| CERB_BossMusic.ogg | "Epic Boss Battle [Seamlessly Looping]" — https://opengameart.org/content/boss-battle-music | Juhani Junkala | WAV → OGG Vorbis 160 kbps (tools/blender_ogg.py) |
| CERB_ChainTaut.wav | "80 CC0 RPG SFX" chain_02 — https://opengameart.org/content/80-cc0-rpg-sfx | rubberduck | mono, trimmed, normalised |
| CERB_FireWhoosh.wav | "80 CC0 RPG SFX" spell_fire_05 — same pack | rubberduck | mono, trimmed, normalised |
| CERB_FireLoop.wav | "Fire Crackling" fire-1.wav — https://opengameart.org/content/fire-crackling | (OpenGameArt, CC0) | mono, 0.45 s crossfade → seamless 2.4 s loop |
| CERB_WinchClick_1/2.wav | "Chain winch sounds" (Marker #8) — https://opengameart.org/content/chain-winch-sounds | bart | two single ratchet clicks cut out, mono |

Edits: `blender_pick.py` / `blender_ogg.py` (run with Blender 5.2 in background, uses its audaspace).

## Synth/ (made by us)

Generated with `synth_cerberus.py` (Python + numpy). Used for every slot that has no file in Picked/.

## Compared and not used (CC0, 12-05)

Creature roars/hurts/deaths (≤1.2 s, too short for the 3.3 s roar and 4 s death animations, and mixing real and
synthesised voices of one boss sounded inconsistent on paper), the single "stomp" (synth has 3 heavier variants),
blade/lock/metal hits (thin, no body for hits on a giant), stones. Kenney packs: their server refuses non-browser downloads.
