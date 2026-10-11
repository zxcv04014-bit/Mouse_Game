# Detailed lobby rescue map

- Applied scene: `game_project_Mouse/Assets/Scenes/MouseLobby.unity`
- Texture: `game_project_Mouse/Assets/Model/Environment/MouseLobby/RescueMap/RescueMap_Detailed.png`
- Material and remapped mesh are separate assets alongside the texture. The source FBX and shared atlas were not modified.
- Inspector: `Movable Lobby Props / Rescue map / Slightly curled parchment map`, Mesh Renderer material `Detailed rescue map`.
- Original ink renderers are disabled, not deleted. Original pins, object hierarchy, grabbing components and collision remain unchanged.
- Generation: built-in image generation tool, one image. Not CLI/API fallback.

## Final generation prompt

Use case: stylized-concept. Asset type: landscape 8:5 albedo texture for a parchment rescue-route map lying on a briefing table in a cozy three-mouse co-op fantasy game. Generate ONLY the flat map artwork filling the entire rectangular image edge to edge; orthographic top-down, absolutely no table, camera perspective, pins, 3D objects, shadows or lighting baked in. Warm aged ochre parchment, delicate grain, subtle fold lines, little worn stains near corners, thin double sepia border inset 5 percent. A hand-drawn illustrated adventure map: clustered mountain peaks in upper left and upper middle, small hand-drawn forest clusters, a muted teal pond in lower middle-left, a small bridge and winding trails, a castle with two turrets at upper right as rescue destination. Clear spacious composition, crisp handcrafted pen-and-ink hatching and restrained watercolor accents, matching a cute handmade mouse clubhouse. A red dashed adventure route starts at normalized image position x=.11,y=.80 (y measured down from top), curves through x=.32,y=.53 and x=.59,y=.47, then reaches castle at x=.83,y=.21. Keep these four waypoint positions relatively open for actual physical map pins. Add a modest compass rose lower right away from border and route. More detailed than a simple schematic, but not visually cluttered. No words, letters, labels, numbers, title, watermark or logos. Single coherent map, not an atlas or repeating tiles. Image landscape 8:5.
