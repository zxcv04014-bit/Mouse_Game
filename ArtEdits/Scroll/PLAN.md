# S-profile torn scroll — 2026-11-03

Goal: modify Assets/Model/Items/scroll.blend to match the approved last concept image, in visible stages.

Reference: ../ScrollReview/reference.png. A single image cannot determine hidden geometry; use the visible S silhouette, diagonal curl lift, irregular missing edge pieces, and plain golden parchment as the constraints.

Approach: rebuild only ScrollSheet's mesh/material, retain its object identity and existing parent transforms, and unlink decorative objects from the active scene. The original file is backed up outside Unity Assets. Keep the active asset path unchanged. Do not commit, push, change unrelated assets, or add dependencies.

- [x] 1. Smooth opposing S curls, plain sheet; render side and three-quarter views.
- [x] 2. Lift the right edge and introduce a mild width-dependent twist; render.
- [x] 3. Add irregular torn boundaries, deeper missing pieces, small splits and fibers; inspect silhouettes and topology.
- [x] 4. Add parchment color/roughness/fiber detail, render against a studio background, save the final asset.
- [x] 5. Reopen saved asset and verify connected finite mesh, UVs, thickness, normals, zero degenerate faces and zero non-manifold edges on evaluated closed paper. Check backup hash and unrelated working-tree changes.

Deliverables: original asset updated, stage .blend files and renders in ScrollReview, reproducible build_scroll.py and verification.json. The temporary floor is removed after rendering; preview lights are removed before the final asset is saved. Original camera and two lights are retained. Unity runtime/import appearance is not covered by Blender verification. The procedural parchment shader needs baking and a Unity material to reproduce its appearance there.

Ruling: execute in the current checkout because the user's already-open Blender is editing this exact asset; no Git refs/commits are changed. The unrelated pre-existing material edit and .vsconfig remain untouched.

Verification: separate Blender 5.3.0 Beta process reopened the saved asset and completed verify_saved.py, exit 0. Evaluated shell: 174146 vertices, 174216 faces, 1 connected component, zero non-manifold edges/degenerate faces/loose vertices/non-finite vertices, positive volume, one UV layer. Both rerun rejection tests passed. Preview floor/lights are absent in the saved game asset. Original backup hash remains unchanged.

Final review: fixed the missing file/unknown-mesh guard and removed preview lights before final save; both were then verified against the reopened file. Unity procedural-material portability remains an explicit limitation, not a verified game result. No visual identity metric or hidden-surface reference exists, so image matching is visual rather than exact.
