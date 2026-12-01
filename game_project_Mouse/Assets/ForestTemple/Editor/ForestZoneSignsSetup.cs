#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace ForestTemple.EditorTools
{
    /// <summary>
    /// Wood-framed picture signs at the start of each forest temple zone (ForestZoneSign: [E] shows the picture full screen
    /// on that player's screen). Each sign stands beside the path a few metres past the zone's entry socket, facing
    /// players as they arrive. Pictures: Assets/ForestTemple/Textures/Signs. Running it again rebuilds them.
    /// </summary>
    public static class ForestZoneSignsSetup
    {
        const string RootName = "Zone Signs";
        const string TexDir = "Assets/ForestTemple/Textures/Signs";
        const string MatDir = "Assets/ForestTemple/Materials/Signs";
        const string StoneMat = "Assets/ForestTemple/Models/Materials/EN14_Sandstone_3.mat";
        const string DarkMat = "Assets/ForestTemple/Models/Materials/M_Wall_Stone_Dark.mat";
        const float BoardW = 2.7f, BoardH = .92f, BoardD = .16f, BoardY = 1.05f;

        struct Zone { public string socket, texture, title, walk; public Zone(string s, string t, string n, string w) { socket = s; texture = t; title = n; walk = w; } }
        static readonly Zone[] Zones =
        {
            new Zone("EN2_SOCKET_NEXT_Q1", "Sign_Q1_FlowerRelay", "1구역 꽃 릴레이", "COL_Q1_Walk"),
            new Zone("Q1_SOCKET_NEXT_Q2", "Sign_Q2_Mural", "2구역 벽화 조각", "COL_Q2_Walk"),
            new Zone("Q2_SOCKET_NEXT_Q3", "Sign_Q3_Levers", "3구역 발판과 레버", "COL_Q3_Walk"),
            new Zone("Q3_SOCKET_NEXT_Q4", "Sign_Q4_OrbChase", "4구역 구슬 찾기", "COL_Q4_Walk"),
            new Zone("Q4_SOCKET_NEXT_BRIDGE", "Sign_Bridge_Guardians", "다리 광장 돌 수호자", "COL_BR_Walk"),
        };

        [MenuItem("Tools/Forest Temple/Zone Signs/Place Signs At Zone Starts")]
        public static void PlaceSigns()
        {
            if (EditorApplication.isPlaying) { Debug.LogError("[ZoneSigns] Stop Play mode first."); return; }
            var scene = SceneManager.GetActiveScene();
            if (scene.name != "ForestTemple") { Debug.LogError("[ZoneSigns] Open ForestTemple first."); return; }
            var old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == RootName);
            if (old) Undo.DestroyObjectImmediate(old);
            Physics.SyncTransforms();

            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, "Zone signs");
            var stone = AssetDatabase.LoadAssetAtPath<Material>(StoneMat);
            var dark = AssetDatabase.LoadAssetAtPath<Material>(DarkMat) ?? stone;
            Directory.CreateDirectory(MatDir);
            var all = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            int placed = 0;
            var report = new System.Text.StringBuilder();
            foreach (var z in Zones)
            {
                var socket = all.FirstOrDefault(t => t.name == z.socket);
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexDir + "/" + z.texture + ".png");
                if (!socket || !tex) { Debug.LogWarning("[ZoneSigns] Skipped " + z.title + " (socket or picture missing)."); continue; }
                if (!FindSpot(socket, z.walk, out var pos, out var rot, out string how)) { Debug.LogWarning("[ZoneSigns] No free spot for " + z.title); continue; }
                Build(root.transform, z, tex, pos, rot, stone, dark);
                report.Append(z.title + " " + how + "; ");
                placed++;
            }
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[ZoneSigns] " + placed + "/" + Zones.Length + " signs placed: " + report);
        }

        // Beside the path a few metres into the zone, on solid ground and clear of props, turned towards arriving players.
        // The sockets are not turned along the path, so the way into the zone is found from its walk collider:
        // the average of the directions around the socket whose ground belongs to the zone.
        static bool FindSpot(Transform socket, string walk, out Vector3 pos, out Quaternion rot, out string how)
        {
            int mask = ~(1 << 2);
            Vector3 f = Vector3.zero;
            for (int i = 0; i < 24; i++)
            {
                Vector3 d = Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward;
                if (Ground(socket.position + d * 3f, socket.position.y, mask, out _, walk)) f += d;
            }
            if (f.sqrMagnitude < .01f) f = Vector3.ProjectOnPlane(socket.forward, Vector3.up);
            f.Normalize();
            Vector3 r = Vector3.Cross(Vector3.up, f);
            foreach (float along in new[] { 3.5f, 5f, 2.5f, 7f, 9f })
            foreach (float lateral in new[] { 2.8f, 3.6f, 2.2f, 4.5f })
            foreach (float side in new[] { 1f, -1f })
            {
                Vector3 p = socket.position + f * along + r * side * lateral;
                if (!Ground(p, socket.position.y, mask, out float y, walk)) continue;
                p.y = y;
                // Face the arriving players, turned a little towards the path.
                Vector3 face = (-f * Mathf.Cos(25f * Mathf.Deg2Rad) - r * side * Mathf.Sin(25f * Mathf.Deg2Rad)).normalized;
                var q = Quaternion.LookRotation(face, Vector3.up);
                Vector3 across = q * Vector3.right;
                if (!Ground(p + across * (BoardW * .5f - .1f), y, mask, out float y1, walk) || !Ground(p - across * (BoardW * .5f - .1f), y, mask, out float y2, walk)) continue;
                if (Mathf.Abs(y1 - y) > .35f || Mathf.Abs(y2 - y) > .35f) continue;
                var hits = Physics.OverlapBox(p + Vector3.up * 1.05f, new Vector3(BoardW * .5f + .15f, .9f, .4f), q, mask, QueryTriggerInteraction.Ignore);
                if (hits.Length > 0) continue;
                pos = p; rot = q; how = "(+" + along + " m, " + (side > 0 ? "right" : "left") + " " + lateral + " m)";
                return true;
            }
            pos = default; rot = default; how = ""; return false;
        }

        static bool Ground(Vector3 p, float refY, int mask, out float y, string walk = null)
        {
            y = 0f;
            if (!Physics.Raycast(new Vector3(p.x, refY + 4f, p.z), Vector3.down, out var hit, 10f, mask, QueryTriggerInteraction.Ignore)) return false;
            if (walk != null && !hit.collider.name.StartsWith(walk)) return false;
            if (hit.normal.y < .8f || Mathf.Abs(hit.point.y - refY) > 1.6f) return false;
            y = hit.point.y; return true;
        }

        static void Build(Transform parent, Zone z, Texture2D tex, Vector3 pos, Quaternion rot, Material stone, Material dark)
        {
            var root = new GameObject("Zone Sign - " + z.title).transform;
            root.SetParent(parent, false); root.SetPositionAndRotation(pos, rot);
            Prim(PrimitiveType.Cube, root, "Sign Base", new Vector3(0f, .06f, 0f), new Vector3(BoardW + .2f, .12f, .55f), Quaternion.identity, dark, true);
            foreach (float x in new[] { -.95f, .95f })
                Prim(PrimitiveType.Cube, root, "Sign Leg", new Vector3(x, .38f, -.02f), new Vector3(.26f, .55f, .24f), Quaternion.identity, stone, true);
            var board = Prim(PrimitiveType.Cube, root, "Sign Board", new Vector3(0f, BoardY, 0f), new Vector3(BoardW, BoardH, BoardD), Quaternion.Euler(-8f, 0f, 0f), stone, true);
            // Picture on the front (+Z) face; a Quad shows its face to -Z, so it is turned round.
            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/" + z.texture + ".mat");
            if (!mat) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, MatDir + "/" + z.texture + ".mat"); }
            mat.SetTexture("_BaseMap", tex); mat.SetColor("_BaseColor", Color.white); mat.SetFloat("_Smoothness", .1f); mat.SetFloat("_Metallic", 0f);
            EditorUtility.SetDirty(mat);
            float pw = BoardW - .08f, ph = pw * tex.height / tex.width;
            var pic = Prim(PrimitiveType.Quad, board, "Sign Picture", new Vector3(0f, 0f, .5f + .02f), new Vector3(pw / BoardW, Mathf.Min(ph, BoardH - .04f) / BoardH, 1f), Quaternion.Euler(0f, 180f, 0f), mat, false);
            pic.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            var sign = root.gameObject.AddComponent<ForestZoneSign>();
            var so = new SerializedObject(sign);
            so.FindProperty("picture").objectReferenceValue = tex;
            so.FindProperty("title").stringValue = z.title;
            so.FindProperty("anchor").objectReferenceValue = board;
            so.ApplyModifiedPropertiesWithoutUndo();
            ApplyWoodStyle(root, board);
        }

        [MenuItem("Tools/Forest Temple/Zone Signs/Restyle Existing Signs")]
        public static void RestyleExistingSigns()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlaying || scene.name != "ForestTemple") return;
            var group = scene.GetRootGameObjects().FirstOrDefault(g => g.name == RootName);
            if (!group) return;
            foreach (Transform sign in group.transform)
            {
                var board = sign.Find("Sign Board");
                if (board) ApplyWoodStyle(sign, board);
            }
            EditorSceneManager.MarkSceneDirty(scene);
        }

        static void ApplyWoodStyle(Transform root, Transform board)
        {
            const string modelMaterials = "Assets/ForestTemple/Models/Materials/";
            var wood = AssetDatabase.LoadAssetAtPath<Material>(modelMaterials + "EN_Rail_Wood.mat");
            var bark = AssetDatabase.LoadAssetAtPath<Material>(modelMaterials + "EN15_Sculpted_Bark.mat") ?? wood;
            var bronze = AssetDatabase.LoadAssetAtPath<Material>(modelMaterials + "Aged_Bronze.mat");
            var rope = AssetDatabase.LoadAssetAtPath<Material>("Assets/CerberusApproach/Models/Materials/M_Rope.mat");
            var cloth = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/SignRibbon.mat");
            if (!cloth)
            {
                cloth = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                cloth.SetColor("_BaseColor", new Color(.57f, .16f, .105f));
                cloth.SetFloat("_Smoothness", .05f);
                AssetDatabase.CreateAsset(cloth, MatDir + "/SignRibbon.mat");
            }

            var old = root.Find("Wooden Sign Details");
            if (old) Undo.DestroyObjectImmediate(old.gameObject);
            var details = new GameObject("Wooden Sign Details").transform;
            Undo.RegisterCreatedObjectUndo(details.gameObject, "Wooden sign");
            details.SetParent(root, false);
            details.gameObject.isStatic = true;

            var baseStone = root.Find("Sign Base");
            if (baseStone) { Undo.RecordObject(baseStone.gameObject, "Hide stone base"); baseStone.gameObject.SetActive(false); }
            Undo.RecordObject(board.GetComponent<Renderer>(), "Wooden sign board");
            board.GetComponent<Renderer>().sharedMaterial = wood;
            var legs = root.Cast<Transform>().Where(t => t.name == "Sign Leg").OrderBy(t => t.localPosition.x).ToArray();
            for (int i = 0; i < legs.Length; i++)
            {
                var leg = legs[i];
                Undo.RecordObjects(new Object[] { leg, leg.GetComponent<Renderer>() }, "Wooden sign posts");
                leg.localPosition = new Vector3(leg.localPosition.x, .84f, -.12f);
                leg.localScale = new Vector3(.25f, 1.75f + .15f * i, .27f);
                leg.localRotation = Quaternion.Euler(0f, 9f * (i == 0 ? -1f : 1f), i == 0 ? -2f : 3f);
                leg.GetComponent<Renderer>().sharedMaterial = bark;
                Prim(PrimitiveType.Cube, details, "Split post top", new Vector3(leg.localPosition.x + .055f, 1.72f + .075f * i, -.13f),
                    new Vector3(.115f, .18f, .185f), Quaternion.Euler(7f, i * 12f, -12f), bark, false);
            }

            for (int side = -1; side <= 1; side += 2)
            {
                // Planks frame the existing puzzle illustration without covering it.
                float y = BoardY + side * BoardH * .5f;
                for (int piece = 0; piece < 3; piece++)
                {
                    float x = (piece - 1) * .9f;
                    Prim(PrimitiveType.Cube, details, "Rough frame plank", new Vector3(x,y + .028f * side,-side * .068f + .11f),
                        new Vector3(.91f,.095f + piece * .014f,.15f), Quaternion.Euler(0f, piece == 1 ? 2f : -3f, (piece - 1) * 3f * side), bark, false);
                }
                foreach (float x in new[] { -1.23f, 1.23f })
                    Prim(PrimitiveType.Sphere, details, "Bronze tack", new Vector3(x, y - .045f * side, .13f - side * .061f),
                        new Vector3(.084f,.084f,.056f), Quaternion.identity, bronze, false);
            }

            foreach (float x in new[] { -.95f, .95f })
                foreach (float y in new[] { .49f, 1.62f })
                {
                    var a = new Vector3(x-.15f,y-.065f,.043f);
                    var b = new Vector3(x+.15f,y+.065f,.043f);
                    Lash(details, a, b, rope);
                    Lash(details, new Vector3(a.x,b.y,.055f), new Vector3(b.x,a.y,.055f), rope);
                    Lash(details, a + Vector3.up * .045f, b + Vector3.up * .045f, rope);
                }

            Prim(PrimitiveType.Sphere, details, "Ribbon knot", new Vector3(1.01f,.49f,.105f),
                new Vector3(.17f,.14f,.11f), Quaternion.Euler(0f,0f,20f), cloth, false);
            Prim(PrimitiveType.Cube, details, "Ribbon long tail", new Vector3(1.135f,.285f,.13f),
                new Vector3(.14f,.46f,.026f), Quaternion.Euler(8f,-12f,18f), cloth, false);
            Prim(PrimitiveType.Cube, details, "Ribbon short tail", new Vector3(1.065f,.317f,.088f),
                new Vector3(.115f,.35f,.024f), Quaternion.Euler(-12f,8f,-7f), cloth, false);
        }

        static void Lash(Transform parent, Vector3 start, Vector3 end, Material rope)
        {
            var delta = end - start;
            Prim(PrimitiveType.Cylinder, parent, "Twine lashing", (start + end) * .5f,
                new Vector3(.042f, delta.magnitude * .5f, .042f), Quaternion.FromToRotation(Vector3.up, delta), rope, false);
        }

        static Transform Prim(PrimitiveType type, Transform parent, string name, Vector3 pos, Vector3 scale, Quaternion rot, Material mat, bool collider)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos; go.transform.localRotation = rot; go.transform.localScale = scale;
            if (mat) go.GetComponent<Renderer>().sharedMaterial = mat;
            go.isStatic = true;
            return go.transform;
        }
    }
}
#endif
