#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ForestTemple.EditorTools
{
    /// <summary>
    /// Invisible walls around the Medusa temple island (and the bridge end that meets it), so mice cannot walk or
    /// jump off the white stone platform into the lake.
    /// It maps the ground with a grid of downward raycasts, flood-fills the walkable floor from the bridge junction,
    /// and puts a tall invisible box on every grid cell next to that floor that is open water or empty air.
    /// The doorway under the bronze gate gets an invisible floor (the temple floor collider has a gap there).
    /// Running it again replaces the old blockers. A top-down map of the result is written to
    /// Temp/MedusaEdgeBlockers.png (green floor, blue water/void, red blockers).
    /// </summary>
    public static class MedusaTempleEdgeBlockers
    {
        const string TempleRoot = "ForestTemple_MedusaTemple";
        const string PlazaRoot = "Forest Guardian Plaza";
        const string BlockerRoot = "Medusa Temple Edge Blockers";
        const string DoorName = "Medusa Temple Door (to boss room)";
        const float Cell = .25f;          // grid resolution (m)
        const float Margin = 4f;          // grid extends this far past the temple island
        const float MaxStep = 1.25f;      // height a mouse can get over between neighbouring cells (jump is 1.2 m)
        const float MinUp = .6f;          // floor normal.y
        const float Headroom = 4.5f;      // surfaces higher than this above the junction (roofs, canopies) are skipped
        const float WallHeight = 3f;      // blocker top above the floor
        const int IgnoreRaycastLayer = 2;

        public static string LastReport = "";

        [MenuItem("Tools/Forest Temple/Medusa Temple/3. Edge Blockers (No Falling Into The Lake)")]
        public static void Build()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.name != "ForestTemple") { Log("Open the ForestTemple scene first.", true); return; }
            var temple = GameObject.Find(TempleRoot);
            var plaza = GameObject.Find(PlazaRoot);
            if (!temple) { Log(TempleRoot + " not found.", true); return; }

            var old = GameObject.Find(BlockerRoot);
            if (old) Undo.DestroyObjectImmediate(old);
            var root = new GameObject(BlockerRoot);
            Undo.RegisterCreatedObjectUndo(root, "Medusa edge blockers");

            // The temple floor collider has a gap under the bronze gate. Fill the doorway with an invisible floor
            // so mice can stand in the door (and it is not mistaken for an edge below).
            var door = GameObject.Find(DoorName);
            var doorBox = door ? door.GetComponent<BoxCollider>() : null;
            if (doorBox)
            {
                var floor = new GameObject("Doorway Floor");
                floor.transform.SetParent(root.transform, false);
                floor.transform.SetPositionAndRotation(door.transform.position + Vector3.down * .1f, door.transform.rotation);
                floor.AddComponent<BoxCollider>().size = new Vector3(doorBox.size.x, .2f, doorBox.size.z + 1f);
                floor.isStatic = true;
            }
            Physics.SyncTransforms();

            // Water level and island extent.
            float waterY = float.NegativeInfinity;
            bool hasBounds = false; Bounds island = default;
            foreach (var r in temple.GetComponentsInChildren<Renderer>(true))
            {
                if (IsWater(r.transform))
                {
                    if (r.name.StartsWith("MED_Water_Surface")) waterY = Mathf.Max(waterY, r.bounds.max.y);
                    continue;
                }
                if (!hasBounds) { island = r.bounds; hasBounds = true; } else island.Encapsulate(r.bounds);
            }
            if (!hasBounds) { Log("Temple has no renderers.", true); return; }

            // Grid frame: aligned with the bridge (plaza forward) so straight platform edges stay straight.
            Vector3 fwd = plaza ? Vector3.ProjectOnPlane(plaza.transform.forward, Vector3.up).normalized : Vector3.forward;
            if (fwd.sqrMagnitude < .5f) fwd = Vector3.forward;
            Vector3 rgt = Vector3.Cross(Vector3.up, fwd);
            Quaternion frame = Quaternion.LookRotation(fwd);

            // Seed: where the temple walkway meets the bridge (the pivot it was scaled around).
            float s = temple.transform.localScale.x;
            Vector3 seed = Mathf.Abs(1f - s) > .01f ? temple.transform.position / (1f - s) : island.center;
            if (float.IsNegativeInfinity(waterY)) waterY = seed.y - 3f;

            // Grid bounds in frame coordinates, from the island's corners.
            float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 c = new Vector3((i & 1) == 0 ? island.min.x : island.max.x, 0f, (i & 2) == 0 ? island.min.z : island.max.z);
                float u = Vector3.Dot(c, rgt), v = Vector3.Dot(c, fwd);
                minU = Mathf.Min(minU, u); maxU = Mathf.Max(maxU, u); minV = Mathf.Min(minV, v); maxV = Mathf.Max(maxV, v);
            }
            // Include the seed with room to spare (the bridge end).
            float su = Vector3.Dot(seed, rgt), sv = Vector3.Dot(seed, fwd);
            minU = Mathf.Min(minU, su) - Margin; maxU = Mathf.Max(maxU, su) + Margin;
            minV = Mathf.Min(minV, sv) - Margin; maxV = Mathf.Max(maxV, sv) + Margin;
            int nu = Mathf.CeilToInt((maxU - minU) / Cell), nv = Mathf.CeilToInt((maxV - minV) / Cell);
            if ((long)nu * nv > 4_000_000) { Log("Grid too large (" + nu + "x" + nv + ").", true); return; }

            Vector3 CellWorld(int iu, int iv, float y) => rgt * (minU + (iu + .5f) * Cell) + fwd * (minV + (iv + .5f) * Cell) + Vector3.up * y;

            // Sample the ground.
            float top = Mathf.Max(island.max.y, seed.y) + 5f;
            float ceiling = seed.y + Headroom;
            var floorY = new float[nu, nv];
            var kind = new byte[nu, nv]; // 0 void/water, 1 floor, 2 something else (wall face, steep, too high)
            int mask = ~(1 << IgnoreRaycastLayer);
            var hits = new RaycastHit[32];
            for (int iu = 0; iu < nu; iu++)
            for (int iv = 0; iv < nv; iv++)
            {
                Vector3 o = CellWorld(iu, iv, top);
                int n = Physics.RaycastNonAlloc(o, Vector3.down, hits, top - waterY + 20f, mask, QueryTriggerInteraction.Ignore);
                float best = float.NegativeInfinity; bool blocked = false;
                for (int h = 0; h < n; h++)
                {
                    var hit = hits[h];
                    if (hit.point.y > ceiling) continue;            // roofs, canopies, lantern tops above head height
                    if (IsWater(hit.collider.transform)) continue;
                    if (hit.point.y <= waterY + .15f) continue;     // lake bed / under water
                    if (hit.normal.y < MinUp) { blocked = true; continue; }
                    if (hit.point.y > best) best = hit.point.y;
                }
                if (!float.IsNegativeInfinity(best)) { kind[iu, iv] = 1; floorY[iu, iv] = best; }
                else kind[iu, iv] = blocked ? (byte)2 : (byte)0;
            }

            // Flood fill the walkable floor from the junction.
            int seedU = Mathf.Clamp(Mathf.FloorToInt((su - minU) / Cell), 0, nu - 1);
            int seedV = Mathf.Clamp(Mathf.FloorToInt((sv - minV) / Cell), 0, nv - 1);
            if (!FindFloorNear(kind, floorY, ref seedU, ref seedV, seed.y)) { Log("No floor found near the bridge junction " + seed.ToString("F2"), true); return; }
            var reach = new bool[nu, nv];
            var queue = new Queue<(int, int)>();
            reach[seedU, seedV] = true; queue.Enqueue((seedU, seedV));
            int reachable = 0;
            while (queue.Count > 0)
            {
                var (u, v) = queue.Dequeue(); reachable++;
                for (int du = -1; du <= 1; du++)
                for (int dv = -1; dv <= 1; dv++)
                {
                    if ((du == 0) == (dv == 0)) continue; // 4-neighbourhood
                    int a = u + du, b = v + dv;
                    if (a < 0 || b < 0 || a >= nu || b >= nv || reach[a, b] || kind[a, b] != 1) continue;
                    if (Mathf.Abs(floorY[a, b] - floorY[u, v]) > MaxStep) continue;
                    reach[a, b] = true; queue.Enqueue((a, b));
                }
            }

            // Plaza has its own ring wall: never block inside it.
            Vector3 plazaC = plaza ? plaza.transform.position : new Vector3(1e6f, 0f, 1e6f);
            float plazaR = 10.6f;
            var arena = plaza ? plaza.GetComponent<ForestGuardianArena>() : null;
            if (arena)
            {
                var p = new SerializedObject(arena).FindProperty("radius");
                if (p != null) plazaR = p.floatValue + .6f;
            }

            // Blocker cells: open water/void touching the reachable floor (8-neighbourhood, so diagonals are closed too).
            var block = new bool[nu, nv];
            var baseY = new float[nu, nv];
            var topY = new float[nu, nv];
            int blockCells = 0;
            for (int u = 0; u < nu; u++)
            for (int v = 0; v < nv; v++)
            {
                if (kind[u, v] != 0) continue;
                float lo = float.MaxValue, hi = float.MinValue;
                for (int du = -1; du <= 1; du++)
                for (int dv = -1; dv <= 1; dv++)
                {
                    int a = u + du, b = v + dv;
                    if (a < 0 || b < 0 || a >= nu || b >= nv || !reach[a, b]) continue;
                    lo = Mathf.Min(lo, floorY[a, b]); hi = Mathf.Max(hi, floorY[a, b]);
                }
                if (lo == float.MaxValue) continue;
                Vector3 w = CellWorld(u, v, 0f);
                if (Vector3.ProjectOnPlane(w - plazaC, Vector3.up).magnitude < plazaR) continue;
                block[u, v] = true; baseY[u, v] = lo - .6f; topY[u, v] = hi + WallHeight; blockCells++;
            }

            // Merge cells into boxes: runs along v, then identical runs in neighbouring u columns.
            var boxes = new List<(int u0, int u1, int v0, int v1, float y0, float y1)>();
            var open = new Dictionary<(int, int, int, int), int>(); // (v0, v1, y0 bucket, y1 bucket) -> box index, for column u-1
            for (int u = 0; u < nu; u++)
            {
                var next = new Dictionary<(int, int, int, int), int>();
                int v = 0;
                while (v < nv)
                {
                    if (!block[u, v]) { v++; continue; }
                    int v0 = v; float y0 = baseY[u, v], y1 = topY[u, v];
                    while (v + 1 < nv && block[u, v + 1] && Mathf.Abs(baseY[u, v + 1] - baseY[u, v0]) < .3f && Mathf.Abs(topY[u, v + 1] - topY[u, v0]) < .3f)
                    { v++; y0 = Mathf.Min(y0, baseY[u, v]); y1 = Mathf.Max(y1, topY[u, v]); }
                    int v1 = v; v++;
                    var key = (v0, v1, Mathf.RoundToInt(y0 / .3f), Mathf.RoundToInt(y1 / .3f));
                    if (open.TryGetValue(key, out int idx))
                    {
                        var bx = boxes[idx]; bx.u1 = u; bx.y0 = Mathf.Min(bx.y0, y0); bx.y1 = Mathf.Max(bx.y1, y1); boxes[idx] = bx;
                        next[key] = idx;
                    }
                    else { boxes.Add((u, u, v0, v1, y0, y1)); next[key] = boxes.Count - 1; }
                }
                open = next;
            }

            // Blockers sit on Ignore Raycast: camera/ground raycasts pass through them, bodies still collide.
            for (int i = 0; i < boxes.Count; i++)
            {
                var bx = boxes[i];
                float cu = minU + (bx.u0 + bx.u1 + 1) * .5f * Cell, cv = minV + (bx.v0 + bx.v1 + 1) * .5f * Cell;
                var go = new GameObject("Edge Blocker " + i) { layer = IgnoreRaycastLayer };
                go.transform.SetParent(root.transform, false);
                go.transform.position = rgt * cu + fwd * cv + Vector3.up * ((bx.y0 + bx.y1) * .5f);
                go.transform.rotation = frame;
                var col = go.AddComponent<BoxCollider>();
                col.size = new Vector3((bx.u1 - bx.u0 + 1) * Cell, bx.y1 - bx.y0, (bx.v1 - bx.v0 + 1) * Cell);
                go.isStatic = true;
            }

            WriteMap(kind, reach, block, nu, nv, seedU, seedV);
            EditorSceneManager.MarkSceneDirty(scene);
            Log("Edge blockers: grid " + nu + "x" + nv + " (" + Cell + " m), water y=" + waterY.ToString("F2") +
                ", junction " + seed.ToString("F2") + ", reachable floor " + (reachable * Cell * Cell).ToString("F0") + " m², " +
                blockCells + " edge cells → " + boxes.Count + " invisible boxes. Save the scene.", false);
        }

        static bool IsWater(Transform t)
        {
            for (; t; t = t.parent) if (t.name.StartsWith("MED_Water")) return true; // surface, bed, waterfalls
            return false;
        }

        static bool FindFloorNear(byte[,] kind, float[,] floorY, ref int su, ref int sv, float y)
        {
            int nu = kind.GetLength(0), nv = kind.GetLength(1);
            for (int r = 0; r < 40; r++)
            for (int du = -r; du <= r; du++)
            for (int dv = -r; dv <= r; dv++)
            {
                if (Mathf.Max(Mathf.Abs(du), Mathf.Abs(dv)) != r) continue;
                int a = su + du, b = sv + dv;
                if (a < 0 || b < 0 || a >= nu || b >= nv || kind[a, b] != 1 || Mathf.Abs(floorY[a, b] - y) > 1f) continue;
                su = a; sv = b; return true;
            }
            return false;
        }

        static void WriteMap(byte[,] kind, bool[,] reach, bool[,] block, int nu, int nv, int seedU, int seedV)
        {
            var tex = new Texture2D(nu, nv, TextureFormat.RGB24, false);
            var px = new Color32[nu * nv];
            for (int u = 0; u < nu; u++)
            for (int v = 0; v < nv; v++)
            {
                Color32 c = block[u, v] ? new Color32(230, 40, 40, 255)
                    : reach[u, v] ? new Color32(90, 200, 90, 255)
                    : kind[u, v] == 1 ? new Color32(120, 120, 120, 255)
                    : kind[u, v] == 2 ? new Color32(60, 60, 60, 255)
                    : new Color32(40, 70, 140, 255);
                if (Mathf.Abs(u - seedU) <= 2 && Mathf.Abs(v - seedV) <= 2) c = new Color32(255, 230, 0, 255);
                px[v * nu + u] = c;
            }
            tex.SetPixels32(px); tex.Apply();
            File.WriteAllBytes(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Temp", "MedusaEdgeBlockers.png"), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        static void Log(string msg, bool error)
        {
            LastReport = msg;
            if (error) Debug.LogError("[MedusaTemple] " + msg); else Debug.Log("[MedusaTemple] " + msg);
        }
    }
}
#endif
