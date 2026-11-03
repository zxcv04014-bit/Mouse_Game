# Torn S scroll

The modified game asset is `game_project_Mouse/Assets/Model/Items/scroll.blend`.
Original: `ArtEdits/ScrollReview/scroll_original_20261103.blend` (SHA256 `deaf4ff13538ed79aa9052ea1d3476edf735ecfecf50054882b0ccff90a9678f`).

## Review

Open `ArtEdits/ScrollReview/stage_01.blend` through `stage_04.blend` to inspect smooth S curls, asymmetric lift, torn edges, then parchment shading. Stage previews are in the same directory. The reference is `reference.png`; the latest final-model renders are `stage_04_beauty.png` and `stage_04_side.png`. Stage 4 also refines the thin remnants along the torn boundary. Earlier preview widths were slightly narrower before the final silhouette adjustment.

## Rebuild in Blender

Open the known scroll asset or its original backup first. In Blender's Python Console:

```python
import runpy
work = runpy.run_path(r'C:\Users\jyktw\OneDrive\문서\GitHub\Mouse_Game\ArtEdits\Scroll\build_scroll.py')
work['build_stage'](4)
work['render'](4, 'beauty', 1200)
work['render'](4, 'side', 950)
work['finalize']()
```

`build_stage` accepts 1–4, replaces only the named sheet geometry/material, and unlinks known original ornaments. It refuses unknown file paths or unexpected meshes. `finalize` writes the original asset path; it does not update the backup. Preview floor/lights are excluded from the final game asset. No dependencies or generated-model service is used.

## Verification and limits

`verification.json` records the actual evaluated closed mesh: finite vertices, connected components, non-manifold edges, degenerate faces, UV presence, dimensions, signed volume, backup and final hashes. `verify_saved.py` checks the reopened asset and the negative cases for the rerun guards. These checks do not prove absence of every possible microscopic self-intersection.

This is a reconstruction of the visible design, not a pixel-identical 3D recovery of an image. Unseen surfaces are inferred. The Blender procedural shader is not a portable Unity shader: bake textures and configure a Unity material before expecting the same shading in-game. Unity import, runtime appearance and performance were not tested. The detailed evaluated shell has approximately 174,000 vertices; no game LOD or decimation was requested.
