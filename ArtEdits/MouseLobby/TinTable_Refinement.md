# Tin table refinement

## Detailed sardine illustration

Front label print now uses `game_project_Mouse/Assets/Model/Environment/MouseLobby/TinTable/SardineLabel_Detailed.png` and `DetailedSardineLabel.mat`. Existing torn label mesh is remapped to full artwork. The seven old simple fish/tail/lettering renderers are retained disabled to avoid overlap. Metal, lid, collider, map and portrait are unchanged. Applied and visually checked in Unity edit mode; errors checked.

Image mode: built-in image generation, one image. Reapply helper: `ArtEdits/MouseLobby/apply_detailed_sardine_label.cs` (Unity MCP execute_code).

Final illustration prompt:

Use case: stylized-concept. Asset type: very wide flat vintage sardine tin label albedo texture, width-to-height 4.5:1. Edge-to-edge rectangular label artwork ONLY; no can, no metal, no table, no perspective, no surrounding scene, no shadow or baked lighting. A richly detailed old sardine can paper label in faded deep crimson with warm ivory typography and muted blue-gray/silver engraved fish illustrations, matching a charming salvaged mouse clubhouse game. Exact single headline: "SARDINES" in handsome bold vintage serif lettering, centered across the upper portion, clearly legible at small size. Center/lower portion shows THREE beautifully engraved sardines laid horizontally across the label, each with distinct eyes, gill plates, delicately hatched scales, dorsal and pectoral fins and forked tails. Keep the fish anatomically recognizable, charming rather than grotesque, strong silhouettes and enough contrast for an in-game small label. Fine old-fashioned cream double rules near upper and lower margins, small tasteful maritime wave line flourishes at sides, no brands or extra words. Gentle uneven faded ink, subtle paper fibers, worn speckles and light edge scuffing; aged but still readable, not heavy grunge. Restrained palette of oxblood red, warm cream and desaturated blue silver. Entire artwork evenly illuminated and perfectly front-on. No watermark, no logos. Very wide horizontal composition, 4.5:1, not a square poster.

## Additional surface detail pass

- Added `Tin wear and stamped details` below the editable refinement root.
- Worn tin albedo, opening score, seam oxidation, a flat stamped pull tab and rivet, chipped label silhouette, small peeled corner and worn paper edges. Original label and pull ring renderers retained disabled.
- Dedicated texture: `game_project_Mouse/Assets/Model/Environment/MouseLobby/TinTable/TinWear.png`.
- Built-in image generation used for the metal albedo; geometry edited natively in Unity. No CLI fallback.
- Actual Unity camera capture inspected. Opposed duplicate paper triangles were removed to prevent zero normals; paper uses double-sided material instead. Thin score lines lifted clear of the lid to avoid coplanar flicker.
- No colliders, physics settings, network components, map or portrait transforms changed. Visual edit-mode verification; no full multiplayer test.

Final texture prompt:

Use case: stylized-concept. Asset type: seamless square base-color/albedo game material texture for a salvaged brushed tin sardine can reused as a mouse clubhouse table. Only a flat material swatch filling canvas edge to edge. Dull silvery gray tin with fine horizontal brushing, scattered hairline scratches and small rub marks, subtle blotchy oxidation, a few sparse muted ochre-brown rust freckles and tiny rust patches. Mostly readable clean silver metal (85 percent), softly worn and tactile, not destroyed or rusty scrap. Match a charming handcrafted stylized-realism game environment, medium-scale readable material detail plus restrained fine grain. Perfectly flat neutral uniform illumination, no directional lighting, no highlight, no gradient or vignette, no object silhouette, no borders, no seams or panel divisions, no text, no logo, no watermark. Tileable in both axes. Square 1024 texture.

- Scene: `Assets/Scenes/MouseLobby.unity`.
- Inspector: `Movable Lobby Props / Briefing table / Rounded tin table details`.
- Rounded rectangle can body, recessed lid, upper/lower rolled seams, four side ribs and a pressed lid groove. Nine editable visual parts, two dedicated materials.
- Assets: `Assets/Model/Environment/MouseLobby/TinTable/`.
- Existing sardine label retained. Pull ring moved beside the map. Original box-shaped body/lid/rims and corner rivet renderers hidden, not deleted.
- Original table network identity, grabbing components and collider remain unchanged; no extra colliders were added. Map and princess portrait transforms were not modified.
- Additive editor helper `RefineLobbyTinTable` refuses to overwrite an existing refinement.
- Checked actual Unity camera capture and preserved map clearance above the lid. No full multiplayer physics regression was run for this visual-only change.
