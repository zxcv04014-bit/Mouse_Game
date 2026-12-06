#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CerberusApproach;
using UnityEditor;
using UnityEditor.SceneManagement;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace ForestTemple.EditorTools
{
    /// <summary>
    /// Medusa temple, end of the forest temple:
    ///   1. Build Boss Room Scene → Assets/Scenes/MedusaBossRoom.unity (stone hall: floor, walls, pillars, torches,
    ///      spawn points, boss dais, the locked secret exit to CerberusApproach) and adds it to the build scenes.
    ///   2. Enlarge Temple + Door To Boss Room (ForestTemple open) → scales the Medusa temple island 1.5× around the
    ///      point where its walkway meets the battle bridge (so the bridge still lines up), keeps the lake as it was,
    ///      and puts a scene exit at the temple door. ForestGuardianArena arms that door once the plaza fight is won;
    ///      every player then has to step into the doorway to go to the boss room together.
    ///      The old in-temple exit to Cerberus is removed (it now lives in the boss room).
    /// </summary>
    public static class MedusaTempleSetup
    {
        public const string BossScenePath = "Assets/Scenes/MedusaBossRoom.unity";
        const float Scale = 1.5f;
        const string TempleRoot = "ForestTemple_MedusaTemple";
        const string PlazaRoot = "Forest Guardian Plaza";
        const string DoorName = "Medusa Temple Door (to boss room)";
        const string MatDir = "Assets/ForestTemple/Models/Materials";

        // ---------------------------------------------------------------- 2. ForestTemple
        [MenuItem("Tools/Forest Temple/Medusa Temple/2. Enlarge Temple + Door To Boss Room")]
        public static void EnlargeTempleAndDoor()
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.name != "ForestTemple") { Debug.LogError("[MedusaTemple] Open the ForestTemple scene first."); return; }
            var temple = GameObject.Find(TempleRoot);
            var plaza = GameObject.Find(PlazaRoot);
            if (!temple || !plaza) { Debug.LogError("[MedusaTemple] " + TempleRoot + " or " + PlazaRoot + " not found."); return; }
            var arena = plaza.GetComponent<ForestGuardianArena>();

            // Door: the bronze gate of the temple front (rivets), before scaling.
            var gate = temple.GetComponentsInChildren<Renderer>(true).Where(r => r.name.StartsWith("Bronze gate rivet")).ToArray();
            if (gate.Length == 0) { Debug.LogError("[MedusaTemple] Bronze gate not found."); return; }
            Bounds gb = gate[0].bounds; foreach (var r in gate) gb.Encapsulate(r.bounds);

            bool alreadyScaled = Mathf.Abs(temple.transform.localScale.x - 1f) > .01f;
            Vector3 pivot;
            if (!alreadyScaled)
            {
                pivot = FindJunction(plaza.transform, temple.transform, gb.center);
                Undo.RegisterFullObjectHierarchyUndo(temple, "Enlarge Medusa temple");
                // The FBX is authored in world space with an identity root: world = pivot + s * (p - pivot).
                temple.transform.localScale = Vector3.one * Scale;
                temple.transform.position = pivot * (1f - Scale);
                // The lake stays as it was.
                foreach (Transform c in temple.transform)
                {
                    if (!c.name.StartsWith("MED_Water_")) continue;
                    c.localScale = Vector3.one / Scale;
                    c.localPosition = -temple.transform.position / Scale;
                }
                Debug.Log("[MedusaTemple] Temple island scaled ×" + Scale + " around the bridge junction " + pivot.ToString("F2"));
            }
            else pivot = temple.transform.position / (1f - temple.transform.localScale.x);

            // Door centre after scaling (feet level), facing out of the temple towards the bridge.
            float s = temple.transform.localScale.x;
            Vector3 doorCenter = alreadyScaled ? gb.center : pivot + (gb.center - pivot) * s;
            float doorFloor = alreadyScaled ? gb.min.y : pivot.y + (gb.min.y - pivot.y) * s;
            Vector3 outward = Vector3.ProjectOnPlane(pivot - doorCenter, Vector3.up).normalized;
            Vector3 across = Vector3.Cross(Vector3.up, outward);
            float width = Mathf.Max(4f, Vector3.Project(gb.size, across).magnitude * (alreadyScaled ? 1f : s) + 1f);
            // Stand the trigger on the actual doorstep (the gate rivets sit above the floor).
            Physics.SyncTransforms();
            Vector3 probe = doorCenter + outward * .6f;
            if (Physics.Raycast(new Vector3(probe.x, doorCenter.y + 3f, probe.z), Vector3.down, out var step, 10f, ~0, QueryTriggerInteraction.Ignore))
                doorFloor = step.point.y;

            // Old in-temple exit is unreachable now (the temple interior is the boss room scene).
            var oldExit = GameObject.Find("MedusaSecretExit_ToCerberus");
            if (oldExit) Undo.DestroyObjectImmediate(oldExit);

            var door = GameObject.Find(DoorName);
            if (!door) { door = new GameObject(DoorName); Undo.RegisterCreatedObjectUndo(door, "Temple door"); }
            door.transform.SetPositionAndRotation(new Vector3(doorCenter.x, doorFloor, doorCenter.z) + outward * .6f, Quaternion.LookRotation(-outward));
            var box = door.GetComponent<BoxCollider>(); if (!box) box = door.AddComponent<BoxCollider>();
            box.isTrigger = true; box.size = new Vector3(width, 3f, 3f); box.center = new Vector3(0f, 1.2f, 0f);
            var exit = door.GetComponent<CerberusSceneExit>(); if (!exit) exit = door.AddComponent<CerberusSceneExit>();
            var sealedLight = ExitLight(door, "Door_Sealed_Red", new Color(1f, .25f, .15f), 1.6f);
            var openLight = ExitLight(door, "Door_Open_Blue", new Color(.4f, .6f, 1f), 2.6f);
            var es = new SerializedObject(exit);
            es.FindProperty("destinationScene").stringValue = BossScenePath;
            es.FindProperty("requireEveryone").boolValue = true;
            es.FindProperty("holdSeconds").floatValue = 1f;
            es.FindProperty("armed").boolValue = false;                 // ForestGuardianArena arms it when cleared
            es.FindProperty("lockUntilGuardiansDefeated").boolValue = false;
            es.FindProperty("guardianGroup").stringValue = "";
            es.FindProperty("showWhenLocked").arraySize = 0;
            es.FindProperty("showWhenUnlocked").arraySize = 0;
            es.ApplyModifiedProperties();
            sealedLight.SetActive(true); openLight.SetActive(false);

            if (arena)
            {
                var a = new SerializedObject(arena);
                a.FindProperty("templeEntrance").objectReferenceValue = exit;
                SetArray(a.FindProperty("showWhenSealed"), sealedLight);
                SetArray(a.FindProperty("showWhenOpen"), openLight);
                a.ApplyModifiedProperties();
            }
            else Debug.LogWarning("[MedusaTemple] No ForestGuardianArena on the plaza: the door will stay closed.");

            AddToBuild(BossScenePath);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[MedusaTemple] Boss room door at " + door.transform.position.ToString("F2") + " (" + width.ToString("F1") + " m wide). Save the scene.");
        }

        // ---------------------------------------------------------------- 4. Grand door, dark passage, walk in
        const float DoorWidthScale = 2.4f;   // the FBX door (4.1 m) widened to ~9.8 m, filling the three middle bays
        const float PassageEnd = 10f;        // dark passage depth behind the door (door-local z)
        const string GrandRoot = "Grand Door Opening";
        const string CutMeshPath = "Assets/ForestTemple/Models/Generated/COL_MED_Walls_GrandDoor.asset";
        const string TempleFbx = "Assets/ForestTemple/Models/ForestTemple_MedusaTemple.fbx";
        const string DarknessMatPath = "Assets/ForestTemple/Materials/MedusaDoor_Darkness.mat";

        /// <summary>
        /// Turns the temple front door into a grand gate that opens (ForestTempleDoor) onto a dark passage, where the
        /// scene exit takes everyone to the boss room:
        /// - the bronze leaves are widened x2.4 (copies on two hinges; the FBX leaves stay in the prefab, hidden),
        ///   the two middle portico columns and the cella wall in front of the opening are hidden, and the wall
        ///   collider is replaced by a cut copy plus invisible wall blocks on both sides of the opening;
        /// - behind the door a dark stone passage (walls, ceiling, darkened floor, black veils, a faint green glow)
        ///   hides the courtyard, so the boss room scene starts where the darkness ends;
        /// - a barrier blocks the doorway while the door is shut; the scene exit sits a few metres into the passage.
        /// Run after step 2. Running it again rebuilds everything from the FBX.
        /// </summary>
        [MenuItem("Tools/Forest Temple/Medusa Temple/4. Grand Door + Dark Passage")]
        public static void SetupOpeningDoor()
        {
            if (EditorApplication.isPlaying) { Debug.LogError("[MedusaTemple] Stop Play mode first."); return; }
            var scene = SceneManager.GetActiveScene();
            var temple = GameObject.Find(TempleRoot);
            var doorGo = GameObject.Find(DoorName);
            if (!temple || !doorGo) { Debug.LogError("[MedusaTemple] Run step 2 first (temple or door not found)."); return; }
            var door = doorGo.transform;
            var exit = doorGo.GetComponent<CerberusSceneExit>();
            var box = doorGo.GetComponent<BoxCollider>();

            // Re-run: show the FBX parts again (using the previous opening width), then remove what this step built.
            float previousHalf = OpeningHalf(door);
            foreach (var r in temple.GetComponentsInChildren<Renderer>(true))
                if (!r.enabled && (IsLeafPart(r, door) || HiddenKind(r, door, previousHalf) != 0)) { Undo.RecordObject(r, "Door leaves"); r.enabled = true; }
            foreach (var name in new[] { "Door Hinge L", "Door Hinge R", "Door Barrier", GrandRoot })
            {
                var old = door.Find(name);
                if (old) Undo.DestroyObjectImmediate(old.gameObject);
            }

            // Leaf parts: everything on the leaves between the jambs (leaves, bronze moldings, rivets, key border).
            var parts = temple.GetComponentsInChildren<Renderer>(true).Where(r => IsLeafPart(r, door)).ToList();
            var leaves = parts.Where(r => r.name.StartsWith("Medusa entrance door")).ToList();
            if (leaves.Count < 2) { Debug.LogError("[MedusaTemple] Door leaves not found next to " + DoorName + "."); return; }

            // Hinge lines on the outer edges: the leaves meet in the middle, so each is as wide as its centre is far from it, times two.
            float leafHalf = leaves.Max(l => Mathf.Abs(door.InverseTransformPoint(l.bounds.center).x)) * 2f;
            float half = leafHalf * DoorWidthScale;
            float hingeZ = leaves.Average(l => door.InverseTransformPoint(l.bounds.center).z);
            var hingeL = Hinge(door, "Door Hinge L", new Vector3(-half, 0f, hingeZ));
            var hingeR = Hinge(door, "Door Hinge R", new Vector3(half, 0f, hingeZ));
            var stretchL = Hinge(hingeL, "Leaf Stretch", Vector3.zero); stretchL.localScale = new Vector3(DoorWidthScale, 1f, 1f);
            var stretchR = Hinge(hingeR, "Leaf Stretch", Vector3.zero); stretchR.localScale = new Vector3(DoorWidthScale, 1f, 1f);

            int moved = 0;
            foreach (var r in parts)
            {
                var filter = r.GetComponent<MeshFilter>();
                if (!filter || !filter.sharedMesh) continue;
                bool left = door.InverseTransformPoint(r.bounds.center).x < 0f;
                var stretch = left ? stretchL : stretchR;
                // Offset from the original (unwidened) hinge, in door space; the stretch parent widens it.
                Vector3 offset = door.InverseTransformPoint(r.transform.position) - new Vector3(left ? -leafHalf : leafHalf, 0f, hingeZ);
                var copy = new GameObject(r.name);
                copy.transform.SetParent(stretch, false);
                copy.transform.localPosition = offset;
                copy.transform.localRotation = Quaternion.Inverse(door.rotation) * r.transform.rotation;
                Vector3 ls = r.transform.lossyScale, ds = door.lossyScale;
                copy.transform.localScale = new Vector3(ls.x / ds.x, ls.y / ds.y, ls.z / ds.z);
                copy.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                var mr = copy.AddComponent<MeshRenderer>();
                mr.sharedMaterials = r.sharedMaterials;
                mr.shadowCastingMode = r.shadowCastingMode;
                Undo.RecordObject(r, "Door leaves");
                r.enabled = false;
                moved++;
            }

            var grand = new GameObject(GrandRoot).transform;
            Undo.RegisterCreatedObjectUndo(grand.gameObject, "Grand door");
            grand.SetParent(door, false);
            int hidden = BuildOpening(temple, door, grand, half, hingeZ);

            // Barrier while shut (the FBX has no collider on the leaves).
            var barrierGo = new GameObject("Door Barrier");
            Undo.RegisterCreatedObjectUndo(barrierGo, "Door barrier");
            barrierGo.transform.SetParent(door, false);
            barrierGo.transform.localPosition = new Vector3(0f, 3f, hingeZ);
            var barrier = barrierGo.AddComponent<BoxCollider>();
            barrier.size = new Vector3(half * 2f + .2f, 6f, .5f);

            // Scene exit: a few metres into the dark passage.
            Undo.RecordObject(box, "Door exit");
            float width = half * 2f - .4f;
            box.size = new Vector3(width, 3f, 3.5f);
            box.center = new Vector3(0f, 1.2f, 6.25f);
            if (exit)
            {
                var es = new SerializedObject(exit);
                es.FindProperty("holdSeconds").floatValue = .4f;
                es.ApplyModifiedProperties();
            }

            var opener = doorGo.GetComponent<ForestTemple.ForestTempleDoor>();
            if (!opener) opener = Undo.AddComponent<ForestTemple.ForestTempleDoor>(doorGo);
            var so = new SerializedObject(opener);
            so.FindProperty("exit").objectReferenceValue = exit;
            so.FindProperty("leftHinge").objectReferenceValue = hingeL;
            so.FindProperty("rightHinge").objectReferenceValue = hingeR;
            so.FindProperty("barrier").objectReferenceValue = barrier;
            so.FindProperty("openAngle").floatValue = 90f;     // leaves end up flat against the passage walls
            so.FindProperty("openSeconds").floatValue = 3.2f;  // a heavy gate
            so.FindProperty("openDistance").floatValue = 7f;
            so.ApplyModifiedProperties();
            SaveLeavesPrefab(hingeL, hingeR);

            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[MedusaTemple] Grand door: " + moved + " leaf parts on hinges +-" + half.ToString("F2") + " m (" + (half * 2f).ToString("F1") +
                      " m wide), " + hidden + " facade parts hidden, dark passage to z=" + PassageEnd + ", exit " + width.ToString("F1") + " m wide.");
        }

        static float OpeningHalf(Transform door)
        {
            var h = door.Find("Door Hinge R");
            return h ? h.localPosition.x : 2.05f;
        }

        static float HalfWidthAlong(Bounds b, Vector3 axis) =>
            Mathf.Abs(b.extents.x * axis.x) + Mathf.Abs(b.extents.y * axis.y) + Mathf.Abs(b.extents.z * axis.z);

        // 0 keep, 1 middle column, 2 cella wall in the opening, 3 standing inside the passage.
        static int HiddenKind(Renderer r, Transform door, float half)
        {
            if (r.transform.IsChildOf(door) || r is ParticleSystemRenderer) return 0;
            Vector3 c = door.InverseTransformPoint(r.bounds.center);
            string n = r.name;
            if (n.StartsWith("Temple tapered fluted column") || n.StartsWith("Temple layered column capital") || n.StartsWith("Turned column base") || n.StartsWith("Temple column square plinth"))
                return half > 3f && Mathf.Abs(c.x) > 2.3f && Mathf.Abs(c.x) < 3.9f && c.z > -1.6f && c.z < -.2f ? 1 : 0;
            if (n.StartsWith("Compact temple cella front wall"))
                return Mathf.Abs(c.x) - HalfWidthAlong(r.bounds, door.right) < half - .05f && c.z > .6f && c.z < 1.8f ? 2 : 0;
            if (half <= 3f) return 0;
            // Keep the big floor slabs; small things on the floor (kerbs, plants) go too.
            bool floorLike = r.bounds.size.y < .4f && c.y < .2f && Mathf.Max(r.bounds.size.x, r.bounds.size.z) > 2.5f;
            if (!floorLike && !IsLeafPart(r, door) && Mathf.Abs(c.x) < half + .3f && c.z > 1.6f && c.z < PassageEnd && c.y > -.3f && c.y < 6.2f) return 3;
            return 0;
        }

        static int BuildOpening(GameObject temple, Transform door, Transform grand, float half, float hingeZ)
        {
            // Hide facade parts.
            int hidden = 0;
            float wallOuter = half;  // the remaining cella wall starts here
            foreach (var r in temple.GetComponentsInChildren<Renderer>(true))
            {
                int kind = HiddenKind(r, door, half);
                if (kind == 0) continue;
                if (kind == 2)
                    wallOuter = Mathf.Max(wallOuter, Mathf.Abs(door.InverseTransformPoint(r.bounds.center).x) + HalfWidthAlong(r.bounds, door.right));
                if (!r.enabled) continue;
                Undo.RecordObject(r, "Grand door");
                r.enabled = false; hidden++;
            }

            var wallRenderer = temple.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.StartsWith("Compact temple cella front wall"));
            var stone = wallRenderer ? wallRenderer.sharedMaterial : Mat("M_Wall_Stone_Weathered");
            var darkStone = PassageMaterial(Mat("M_Wall_Stone_Dark") ?? stone);
            var bronze = Mat("Aged_Bronze");

            // Jambs from the leaf edge to where the cella wall continues, so the opening has solid sides.
            foreach (float side in new[] { -1f, 1f })
            {
                float inner = half, outer = Mathf.Max(wallOuter, half + .5f);
                DoorBox(grand, "Door Jamb", new Vector3(side * (inner + outer) * .5f, 3f, 1.2f), new Vector3(outer - inner + .05f, 6.2f, .9f), stone, true);
                DoorBox(grand, "Door Jamb Bronze Edge", new Vector3(side * (inner + .06f), 3.05f, hingeZ - .25f), new Vector3(.14f, 6.1f, .14f), bronze, false);
                // Invisible wall from the jamb to the end of the cella front (its collider is cut away below).
                DoorBox(grand, "Wall Block", new Vector3(side * (outer + 8.6f) * .5f, 3f, 1.2f), new Vector3(8.6f - outer, 6f, .7f), null, true);
            }
            DoorBox(grand, "Door Lintel Bronze", new Vector3(0f, 6.17f, hingeZ - .25f), new Vector3(half * 2f + .3f, .12f, .14f), bronze, false);

            // Dark passage behind the door.
            float pw = half + .25f, z0 = 1.6f, z1 = PassageEnd, len = z1 - z0, zc = (z0 + z1) * .5f;
            foreach (float side in new[] { -1f, 1f })
                DoorBox(grand, "Passage Wall", new Vector3(side * (pw + .3f), 3.05f, zc), new Vector3(.6f, 6.3f, len), darkStone, true);
            DoorBox(grand, "Passage Ceiling", new Vector3(0f, 6.15f, zc), new Vector3(pw * 2f + 1.2f, .3f, len), darkStone, false);
            DoorBox(grand, "Passage Floor Shade", new Vector3(0f, .012f, (hingeZ + .2f + z1) * .5f), new Vector3(pw * 2f, .02f, z1 - hingeZ - .2f), darkStone, false);
            DoorBox(grand, "Passage Floor", new Vector3(0f, -.15f, (hingeZ - .8f + z1) * .5f), new Vector3(pw * 2f, .3f, z1 - hingeZ + .8f), null, true);
            DoorBox(grand, "Passage Darkness", new Vector3(0f, 3.05f, z1 - .2f), new Vector3(pw * 2f + .2f, 6.3f, .4f), DarknessMaterial(), true);
            // Darkness thickens with depth: see-through black veils, denser towards the end.
            float[] veils = { .12f, .2f, .3f, .45f, .65f };
            for (int i = 0; i < veils.Length; i++)
            {
                float z = Mathf.Lerp(3.2f, z1 - .8f, i / (veils.Length - 1f));
                var veil = DoorBox(grand, "Passage Veil " + i, new Vector3(0f, 3.05f, z), new Vector3(pw * 2f, 6.3f, .02f), DarknessMaterial(veils[i]), false);
                veil.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            }
            var glow = new GameObject("Passage Glow"); glow.transform.SetParent(grand, false); glow.transform.localPosition = new Vector3(0f, 2.2f, z1 - 2.5f);
            var gl = glow.AddComponent<Light>(); gl.type = LightType.Point; gl.color = new Color(.35f, .95f, .65f); gl.intensity = 1.4f; gl.range = 6f; gl.shadows = LightShadows.None;

            CutWallCollider(temple, door, half);
            return hidden;
        }

        static Transform DoorBox(Transform parent, string name, Vector3 local, Vector3 size, Material mat, bool collider)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local; go.transform.localScale = size;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
            if (mat) go.GetComponent<Renderer>().sharedMaterial = mat;
            else { Object.DestroyImmediate(go.GetComponent<MeshRenderer>()); Object.DestroyImmediate(go.GetComponent<MeshFilter>()); }
            go.isStatic = true;
            return go.transform;
        }

        // Near-black copy of the dark wall stone for the passage, so it reads as deep shadow even under ambient light.
        static Material PassageMaterial(Material source)
        {
            string path = DarknessMatPath.Replace("Darkness", "PassageStone");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat) return mat;
            mat = source ? new Material(source) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            Color c = mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : Color.gray;
            mat.SetColor("_BaseColor", new Color(c.r * .2f, c.g * .2f, c.b * .2f, 1f));
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", .1f);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        static Material DarknessMaterial(float alpha = 1f)
        {
            string path = alpha >= 1f ? DarknessMatPath : DarknessMatPath.Replace(".mat", "_Veil" + Mathf.RoundToInt(alpha * 100f) + ".mat");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat) return mat;
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            mat.SetColor("_BaseColor", new Color(0f, 0f, 0f, alpha));
            if (alpha < 1f)
            {
                mat.SetFloat("_Surface", 1f); mat.SetFloat("_Blend", 0f);
                mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f); mat.SetFloat("_Cull", 0f);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)RenderQueue.Transparent;
            }
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        // The cella front wall, the two middle columns and anything inside the passage lose their collision; the
        // other triangles of COL_MED_Walls stay. The cut mesh is saved as an asset (the FBX is not modified).
        static void CutWallCollider(GameObject temple, Transform door, float half, float passageEnd = PassageEnd, float passageTop = 6.6f, string meshPath = CutMeshPath)
        {
            var col = temple.GetComponentsInChildren<MeshCollider>(true).FirstOrDefault(c => c.name == "COL_MED_Walls");
            if (!col) { Debug.LogWarning("[MedusaTemple] COL_MED_Walls not found; wall collision left as is."); return; }
            var source = AssetDatabase.LoadAllAssetsAtPath(TempleFbx).OfType<Mesh>().FirstOrDefault(m => m.name == "COL_MED_Walls") ?? col.sharedMesh;
            var v = source.vertices; var tris = source.triangles;
            var keep = new List<int>(tris.Length);
            var t = col.transform;
            for (int i = 0; i < tris.Length; i += 3)
            {
                Vector3 c = door.InverseTransformPoint(t.TransformPoint((v[tris[i]] + v[tris[i + 1]] + v[tris[i + 2]]) / 3f));
                bool wall = Mathf.Abs(c.x) < 8.6f && c.z > .5f && c.z < 1.9f && c.y > -.5f && c.y < 6.6f;
                bool column = Mathf.Abs(c.x) > 2.2f && Mathf.Abs(c.x) < 4f && c.z > -1.8f && c.z < 0f && c.y > -.2f && c.y < 6.6f;
                bool passage = Mathf.Abs(c.x) < half + .3f && c.z > 1.6f && c.z < passageEnd && c.y > .3f && c.y < passageTop;
                if (wall || column || passage) continue;
                keep.Add(tris[i]); keep.Add(tris[i + 1]); keep.Add(tris[i + 2]);
            }
            var cut = new Mesh { name = Path.GetFileNameWithoutExtension(meshPath), indexFormat = source.indexFormat };
            cut.vertices = v; cut.SetTriangles(keep, 0); cut.RecalculateBounds();
            Directory.CreateDirectory(Path.GetDirectoryName(meshPath));
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (existing) { EditorUtility.CopySerialized(cut, existing); cut = existing; }
            else AssetDatabase.CreateAsset(cut, meshPath);
            AssetDatabase.SaveAssets();
            Undo.RecordObject(col, "Grand door collider");
            col.sharedMesh = null; col.sharedMesh = cut;
            Debug.Log("[MedusaTemple] COL_MED_Walls cut for the grand door: " + (tris.Length - keep.Count) / 3 + " of " + tris.Length / 3 + " triangles removed.");
        }

        // ---------------------------------------------------------------- 5. Boss room: the same door shuts behind the players
        const string LeavesPrefabPath = "Assets/ForestTemple/Models/Generated/MedusaGrandDoorLeaves.prefab";
        const string BossDoorName = "Grand Entrance Door";

        // Saves the widened leaves (both hinges, in door space) so the boss room can show the same door.
        static void SaveLeavesPrefab(Transform hingeL, Transform hingeR)
        {
            var root = new GameObject("Medusa Grand Door Leaves");
            foreach (var h in new[] { hingeL, hingeR })
            {
                var copy = Object.Instantiate(h.gameObject, root.transform);
                copy.name = h.name;
                copy.transform.localPosition = h.localPosition;
                copy.transform.localRotation = Quaternion.identity;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(LeavesPrefabPath));
            PrefabUtility.SaveAsPrefabAsset(root, LeavesPrefabPath);
            Object.DestroyImmediate(root);
        }

        /// <summary>
        /// In MedusaBossRoom: replaces the small closed entrance door with the forest's grand door, standing open on
        /// darkness behind the players and swinging shut a couple of seconds after they arrive (ForestTempleDoor,
        /// closeOnStart). Spawn points move out of the leaves' swing. Run after step 4 (it provides the leaves).
        /// </summary>
        [MenuItem("Tools/Forest Temple/Medusa Temple/5. Boss Room Entrance Door (shuts behind players)")]
        public static void SetupBossRoomDoor()
        {
            if (EditorApplication.isPlaying) { Debug.LogError("[MedusaTemple] Stop Play mode first."); return; }
            var leavesPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LeavesPrefabPath);
            if (!leavesPrefab) { Debug.LogError("[MedusaTemple] Run step 4 first (" + LeavesPrefabPath + " missing)."); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var boss = SceneManager.GetSceneByPath(BossScenePath);
            bool opened = !boss.isLoaded;
            if (opened) boss = EditorSceneManager.OpenScene(BossScenePath, OpenSceneMode.Additive);
            var room = boss.GetRootGameObjects().FirstOrDefault(g => g.name == "Medusa Boss Room");
            if (!room) { Debug.LogError("[MedusaTemple] 'Medusa Boss Room' not found in " + BossScenePath); if (opened) EditorSceneManager.CloseScene(boss, true); return; }

            // Hall size from its floor (built by step 1: entrance at -z).
            var floor = room.transform.Find("Floor");
            float L = floor ? floor.localScale.z : 44f;
            float southZ = -L / 2f;

            foreach (var name in new[] { "Entrance Door", BossDoorName })
            {
                var old = room.transform.Find(name);
                if (old) Undo.DestroyObjectImmediate(old.gameObject);
            }

            var doorRoot = new GameObject(BossDoorName).transform;
            Undo.RegisterCreatedObjectUndo(doorRoot.gameObject, "Boss room door");
            doorRoot.SetParent(room.transform, false);
            doorRoot.localPosition = new Vector3(0f, 0f, southZ + .45f);
            doorRoot.localRotation = Quaternion.identity; // forward = into the hall

            var leaves = (GameObject)PrefabUtility.InstantiatePrefab(leavesPrefab, boss);
            leaves.transform.SetParent(doorRoot, false);
            leaves.transform.localPosition = Vector3.zero; leaves.transform.localRotation = Quaternion.identity;
            Transform hl = leaves.transform.Find("Door Hinge L"), hr = leaves.transform.Find("Door Hinge R");
            float half = hr ? hr.localPosition.x : 4.9f, hingeZ = hr ? hr.localPosition.z : .9f;

            // Frame, and darkness where the forest passage was.
            var stone = Mat("M_Wall_Stone_Weathered"); var bronze = Mat("Aged_Bronze");
            foreach (float side in new[] { -1f, 1f })
            {
                DoorBox(doorRoot, "Door Jamb", new Vector3(side * (half + .45f), 3.3f, hingeZ - .1f), new Vector3(.9f, 6.6f, 1.2f), stone, true);
                DoorBox(doorRoot, "Door Jamb Bronze Edge", new Vector3(side * (half + .06f), 3.05f, hingeZ + .3f), new Vector3(.14f, 6.1f, .14f), bronze, false);
            }
            DoorBox(doorRoot, "Door Lintel", new Vector3(0f, 6.6f, hingeZ - .1f), new Vector3(half * 2f + 1.8f, .8f, 1.2f), stone, true);
            DoorBox(doorRoot, "Door Lintel Bronze", new Vector3(0f, 6.17f, hingeZ + .3f), new Vector3(half * 2f + .3f, .12f, .14f), bronze, false);
            DoorBox(doorRoot, "Doorway Darkness", new Vector3(0f, 3.05f, hingeZ - .5f), new Vector3(half * 2f + .1f, 6.2f, .1f), DarknessMaterial(), true);

            var door = doorRoot.gameObject.AddComponent<ForestTemple.ForestTempleDoor>();
            var so = new SerializedObject(door);
            so.FindProperty("leftHinge").objectReferenceValue = hl;
            so.FindProperty("rightHinge").objectReferenceValue = hr;
            so.FindProperty("openAngle").floatValue = 90f;
            so.FindProperty("closeOnStart").boolValue = true;
            so.FindProperty("closeDelay").floatValue = 2.2f;
            so.FindProperty("closeSeconds").floatValue = 2.6f;
            so.ApplyModifiedProperties();

            // Spawn points clear of the leaves' swing (they reach half-width into the hall).
            float spawnZ = doorRoot.localPosition.z + hingeZ + half + 1.2f;
            foreach (var root in boss.GetRootGameObjects())
            {
                if (!root.name.StartsWith("Spawn_") || !root.GetComponent<MouseNetworkSpawnPoint>()) continue;
                Undo.RecordObject(root.transform, "Boss room spawn");
                var p = root.transform.position; root.transform.position = new Vector3(p.x, p.y, Mathf.Max(p.z, spawnZ));
            }
            var cam = boss.GetRootGameObjects().FirstOrDefault(g => g.name == "Main Camera");
            if (cam && cam.transform.position.z < spawnZ - 3f)
            {
                Undo.RecordObject(cam.transform, "Boss room camera");
                cam.transform.position = new Vector3(0f, cam.transform.position.y, spawnZ - 3f);
            }

            EditorSceneManager.MarkSceneDirty(boss);
            EditorSceneManager.SaveScene(boss);
            if (opened) EditorSceneManager.CloseScene(boss, true);
            Debug.Log("[MedusaTemple] Boss room: grand entrance door (" + (half * 2f).ToString("F1") + " m) shuts behind the players; spawns moved to z=" + spawnZ.ToString("F1") + ".");
        }

        // ---------------------------------------------------------------- 6. Boss room inside the real temple
        const string InteriorRoot = "Temple Interior";
        const string BossCutMeshPath = "Assets/ForestTemple/Models/Generated/COL_MED_Walls_BossRoom.asset";
        // Courtyard of the (1.5x) temple in door space: x right, z inwards from the front door, y up from the doorstep.
        const float CourtHalfWidth = 10.6f, CourtBack = 32.6f;
        const float DoorSweep = 6.2f;        // the leaves (4.9 m) sweep this far into the courtyard

        /// <summary>
        /// Rebuilds MedusaBossRoom inside the real Medusa temple: the temple model from ForestTemple is placed so its
        /// front door sits at the world origin facing +z, everything outside the building is hidden, and players
        /// start in the courtyard with the grand door (step 4/5 leaves) shutting behind them. The placeholder hall
        /// is switched off (kept in the scene), the Cerberus secret exit moves to the inner sanctum door and the
        /// Medusa boss spot to the snake circle. Invisible walls keep the fight in the courtyard.
        /// Run with ForestTemple open, after step 4.
        /// </summary>
        [MenuItem("Tools/Forest Temple/Medusa Temple/6. Boss Room Inside The Temple")]
        public static void BuildBossRoomInTemple()
        {
            if (EditorApplication.isPlaying) { Debug.LogError("[MedusaTemple] Stop Play mode first."); return; }
            var forest = SceneManager.GetActiveScene();
            var forestTemple = GameObject.Find(TempleRoot);
            var forestDoor = GameObject.Find(DoorName);
            var leavesPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(LeavesPrefabPath);
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(TempleFbx);
            if (forest.name != "ForestTemple" || !forestTemple || !forestDoor) { Debug.LogError("[MedusaTemple] Open ForestTemple (after step 2) first."); return; }
            if (!leavesPrefab || !fbx) { Debug.LogError("[MedusaTemple] Run step 4 first."); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Transform ft = forestTemple.transform, fd = forestDoor.transform;

            var boss = SceneManager.GetSceneByPath(BossScenePath);
            bool opened = !boss.isLoaded;
            if (opened) boss = EditorSceneManager.OpenScene(BossScenePath, OpenSceneMode.Additive);
            GameObject RootOf(string n) => boss.GetRootGameObjects().FirstOrDefault(g => g.name == n);

            // Fresh copy of the temple, placed like in the forest, then the whole thing moved so the door is the origin.
            var old = RootOf(InteriorRoot); if (old) Undo.DestroyObjectImmediate(old);
            var interior = new GameObject(InteriorRoot).transform;
            SceneManager.MoveGameObjectToScene(interior.gameObject, boss);
            Undo.RegisterCreatedObjectUndo(interior.gameObject, "Temple interior");
            var temple = (GameObject)PrefabUtility.InstantiatePrefab(fbx, boss);
            temple.transform.SetParent(interior, false);
            temple.transform.localPosition = ft.position; temple.transform.localRotation = ft.rotation; temple.transform.localScale = ft.lossyScale;
            Quaternion inv = Quaternion.Inverse(fd.rotation);
            interior.rotation = inv; interior.position = -(inv * fd.position);
            Physics.SyncTransforms();
            var frame = new GameObject("Door Frame").transform; frame.SetParent(interior, true); frame.position = Vector3.zero; frame.rotation = Quaternion.identity;

            // Hide the outside world (island, lake, cliffs, plants outside the walls), the FBX door leaves, the cella
            // wall across the grand door and whatever the leaves sweep through.
            float half = 4.89f, hingeZ = .87f;
            var hingeRef = leavesPrefab.transform.Find("Door Hinge R");
            if (hingeRef) { half = hingeRef.localPosition.x; hingeZ = hingeRef.localPosition.z; }
            int hiddenOut = 0, hiddenIn = 0; float wallOuter = half;
            foreach (var r in temple.GetComponentsInChildren<Renderer>(true))
            {
                Vector3 c = r.bounds.center;
                bool outside = Mathf.Abs(c.x) > 26f || c.z < -4f || c.z > 38f || c.y < -1.5f || r.name.StartsWith("MED_Water") || r.name.StartsWith("MED_Bank") || r.name.StartsWith("MED_Cliff");
                bool leaf = IsLeafPart(r, frame);
                int kind = HiddenKind(r, frame, half);
                bool sweep = !leaf && kind != 2 && r.bounds.size.y < 3.5f && Mathf.Abs(c.x) < half + .3f && c.z > 1.6f && c.z < DoorSweep && c.y > -.3f &&
                             !(r.bounds.size.y < .4f && Mathf.Max(r.bounds.size.x, r.bounds.size.z) > 2.5f);
                if (kind == 2) wallOuter = Mathf.Max(wallOuter, Mathf.Abs(c.x) + HalfWidthAlong(r.bounds, Vector3.right));
                if (!(outside || leaf || kind == 1 || kind == 2 || sweep)) continue;
                r.enabled = false;
                if (outside) hiddenOut++; else hiddenIn++;
            }
            CutWallCollider(temple, frame, half, DoorSweep, 3.5f, BossCutMeshPath);

            // Door: frame (jambs), leaves shutting behind the players, darkness behind them, barrier.
            var stone = temple.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.StartsWith("Compact temple cella front wall"))?.sharedMaterial ?? Mat("M_Wall_Stone_Weathered");
            var bronze = Mat("Aged_Bronze");
            var doorRoot = new GameObject(BossDoorName).transform; doorRoot.SetParent(interior, false); doorRoot.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (float side in new[] { -1f, 1f })
            {
                float outer = Mathf.Max(wallOuter, half + .5f);
                DoorBox(doorRoot, "Door Jamb", new Vector3(side * (half + outer) * .5f, 3f, 1.2f), new Vector3(outer - half + .05f, 6.2f, .9f), stone, true);
                DoorBox(doorRoot, "Door Jamb Bronze Edge", new Vector3(side * (half + .06f), 3.05f, hingeZ + .3f), new Vector3(.14f, 6.1f, .14f), bronze, false);
                DoorBox(doorRoot, "Wall Block", new Vector3(side * (outer + 8.6f) * .5f, 3f, 1.2f), new Vector3(8.6f - outer, 6f, .7f), null, true);
            }
            DoorBox(doorRoot, "Door Lintel Bronze", new Vector3(0f, 6.17f, hingeZ + .3f), new Vector3(half * 2f + .3f, .12f, .14f), bronze, false);
            DoorBox(doorRoot, "Doorway Darkness", new Vector3(0f, 3.05f, hingeZ - .45f), new Vector3(half * 2f + .1f, 6.2f, .1f), DarknessMaterial(), true);
            DoorBox(doorRoot, "Door Barrier", new Vector3(0f, 3f, hingeZ + .1f), new Vector3(half * 2f, 6f, .3f), null, true);
            var leaves = (GameObject)PrefabUtility.InstantiatePrefab(leavesPrefab, boss);
            leaves.transform.SetParent(doorRoot, false);
            var door = doorRoot.gameObject.AddComponent<ForestTemple.ForestTempleDoor>();
            var so = new SerializedObject(door);
            so.FindProperty("leftHinge").objectReferenceValue = leaves.transform.Find("Door Hinge L");
            so.FindProperty("rightHinge").objectReferenceValue = leaves.transform.Find("Door Hinge R");
            so.FindProperty("openAngle").floatValue = 90f;
            so.FindProperty("closeOnStart").boolValue = true;
            so.FindProperty("closeDelay").floatValue = 2.2f;
            so.FindProperty("closeSeconds").floatValue = 2.6f;
            so.ApplyModifiedProperties();

            // Keep the fight in the courtyard (side rooms and the inner sanctum stay shut for now).
            var arena = new GameObject("Arena Walls").transform; arena.SetParent(interior, false); arena.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (float side in new[] { -1f, 1f })
                DoorBox(arena, "Arena Wall Side", new Vector3(side * (CourtHalfWidth + .3f), 4f, (CourtBack + 1f) * .5f), new Vector3(.6f, 8f, CourtBack - 1f), null, true);
            DoorBox(arena, "Arena Wall Back", new Vector3(0f, 4f, CourtBack + .3f), new Vector3(CourtHalfWidth * 2f + 1.2f, 8f, .6f), null, true);

            // The placeholder hall goes off; its lights too (the new room is lit by the sky for now).
            foreach (var n in new[] { "Medusa Boss Room", "Lights" })
            {
                var g = RootOf(n); if (!g) continue;
                var stale = g.transform.Find(BossDoorName); if (stale) Undo.DestroyObjectImmediate(stale.gameObject);
                Undo.RecordObject(g, "Placeholder off"); g.SetActive(false);
            }
            // Boss spot on the snake circle, facing the entrance; secret exit at the inner sanctum door.
            var hall = RootOf("Medusa Boss Room");
            var spot = hall ? hall.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Medusa Boss Spot") : null;
            if (spot) { Undo.SetTransformParent(spot, null, "Boss spot"); SceneManager.MoveGameObjectToScene(spot.gameObject, boss); spot.SetPositionAndRotation(new Vector3(0f, .05f, 19.5f), Quaternion.Euler(0f, 180f, 0f)); }
            var secret = RootOf("MedusaSecretExit_ToCerberus");
            if (secret)
            {
                Undo.RecordObject(secret.transform, "Secret exit");
                secret.transform.SetPositionAndRotation(new Vector3(0f, 0f, CourtBack - 2f), Quaternion.identity);
                var arch = secret.transform.Find("Secret Exit Arch"); if (arch) arch.gameObject.SetActive(false);
            }

            // Spawns: a row clear of the leaves' swing, nudged sideways off props.
            var spawns = boss.GetRootGameObjects().Where(g => g.name.StartsWith("Spawn_") && g.GetComponent<MouseNetworkSpawnPoint>()).OrderBy(g => g.name).ToList();
            Physics.SyncTransforms();
            var free = new List<Vector3>();
            for (float z = DoorSweep + 1f; z < DoorSweep + 6f && free.Count < spawns.Count; z += 1f)
                foreach (float x in new[] { 0f, -1.6f, 1.6f, -3.2f, 3.2f, -4.8f, 4.8f })
                {
                    if (free.Count >= spawns.Count) break;
                    Vector3 p = new Vector3(x, 0f, z);
                    // Only this scene's colliders count (ForestTemple is open at the same time).
                    var hits = Physics.RaycastAll(p + Vector3.up * 3f, Vector3.down, 6f, ~(1 << 2), QueryTriggerInteraction.Ignore)
                        .Where(h => h.collider.gameObject.scene == boss).OrderBy(h => h.distance).ToArray();
                    if (hits.Length == 0) continue;
                    p.y = hits[0].point.y;
                    if (Physics.OverlapCapsule(p + Vector3.up * .5f, p + Vector3.up * 1.4f, .45f, ~(1 << 2), QueryTriggerInteraction.Ignore).Any(c => c.gameObject.scene == boss)) continue;
                    if (free.Any(q => (q - p).magnitude < 1.4f)) continue;
                    free.Add(p);
                }
            for (int i = 0; i < spawns.Count && i < free.Count; i++)
            {
                Undo.RecordObject(spawns[i].transform, "Spawn");
                spawns[i].transform.SetPositionAndRotation(free[i] + Vector3.up * .1f, Quaternion.identity);
            }
            var cam = RootOf("Main Camera");
            if (cam) { Undo.RecordObject(cam.transform, "Camera"); cam.transform.SetPositionAndRotation(new Vector3(0f, 5f, DoorSweep - 2f), Quaternion.Euler(20f, 0f, 0f)); }

            Object.DestroyImmediate(frame.gameObject);
            EditorSceneManager.MarkSceneDirty(boss);
            EditorSceneManager.SaveScene(boss);
            if (opened) EditorSceneManager.CloseScene(boss, true);
            Debug.Log("[MedusaTemple] Boss room inside the temple: " + hiddenOut + " outside parts and " + hiddenIn + " door/sweep parts hidden, " +
                      free.Count + "/" + spawns.Count + " spawns placed at z~" + (free.Count > 0 ? free[0].z.ToString("F1") : "?") + ".");
        }

        // ---------------------------------------------------------------- 7. Arena layout for the mirror fight
        const string ArenaRoot = "Medusa Arena";
        static readonly Vector3 ArenaCenter = new Vector3(0f, 0f, 20.1f);   // centre of the round island in the courtyard
        static readonly Vector3 DaisCenter = new Vector3(0f, 0f, 25.2f);    // in front of the serpent gate
        const float MirrorX = 7.3f, MirrorZ = 20f, RoamRadius = 6.2f;
        static readonly Vector3[] Stumps =
        {
            new Vector3(-5.4f, 0f, 15.8f), new Vector3(5.5f, 0f, 16.5f), new Vector3(-4.1f, 0f, 22.9f),
            new Vector3(4.6f, 0f, 23.4f), new Vector3(-9.3f, 0f, 24.9f), new Vector3(9.3f, 0f, 25.4f),
        };
        static readonly string[] ShapeGimmick =
        {
            "Shape lock stone console", "SQUARE ", "TRIANGLE ", "CIRCLE ", "Square blue entrance seal", "Triangle sign", "Circle sign",
        };
        static readonly string[] StumpParts = { "Broken fluted column", "Pillar stepped round base", "Ruined pillar square foot" };

        /// <summary>
        /// Lays out MedusaBossRoom for the mirror fight (run after step 6):
        /// - the three-shapes lock in front of the serpent gate is removed and a round dais stands there (Medusa's
        ///   spot in phases 1 and 3);
        /// - two turning bronze shield mirrors (MedusaMirror, any weapon hit turns them) stand on both sides of the island;
        /// - the six broken columns become breakable cover (MedusaCoverPillar, own colliders);
        /// - Medusa's phase 2 roaming loop and two snake burrows in the back corners are marked (MedusaArenaLayout).
        /// </summary>
        [MenuItem("Tools/Forest Temple/Medusa Temple/7. Boss Arena: Mirrors, Dais, Cover")]
        public static void BuildMirrorArena()
        {
            if (EditorApplication.isPlaying) { Debug.LogError("[MedusaTemple] Stop Play mode first."); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var boss = SceneManager.GetSceneByPath(BossScenePath);
            bool opened = !boss.isLoaded;
            if (opened) boss = EditorSceneManager.OpenScene(BossScenePath, OpenSceneMode.Additive);
            GameObject RootOf(string n) => boss.GetRootGameObjects().FirstOrDefault(g => g.name == n);
            var interior = RootOf(InteriorRoot);
            if (!interior) { Debug.LogError("[MedusaTemple] Run step 6 first."); if (opened) EditorSceneManager.CloseScene(boss, true); return; }
            var templeT = interior.transform.Find(TempleRoot);
            if (!templeT) { Debug.LogError("[MedusaTemple] " + TempleRoot + " not found under " + InteriorRoot + "."); if (opened) EditorSceneManager.CloseScene(boss, true); return; }
            var temple = templeT.gameObject;

            // Rebuild: undo what the last run hid, drop what it made.
            foreach (var n in new[] { ArenaRoot, "Medusa Mirror L", "Medusa Mirror R" }) { var o = RootOf(n); if (o) Undo.DestroyObjectImmediate(o); }
            var renderers = temple.GetComponentsInChildren<Renderer>(true);
            var stumpParts = new List<Renderer>[Stumps.Length];
            int hidden = 0;
            for (int i = 0; i < Stumps.Length; i++) stumpParts[i] = new List<Renderer>();
            foreach (var r in renderers)
            {
                if (ShapeGimmick.Any(p => r.name.StartsWith(p)) && r.enabled) { Undo.RecordObject(r, "Shape lock"); r.enabled = false; hidden++; continue; }
                if (!StumpParts.Any(p => r.name.StartsWith(p))) continue;
                Vector3 c = r.bounds.center;
                for (int i = 0; i < Stumps.Length; i++)
                    if (new Vector2(c.x - Stumps[i].x, c.z - Stumps[i].z).magnitude < 1.3f && c.y < 3.2f) { stumpParts[i].Add(r); if (!r.enabled) { Undo.RecordObject(r, "Stump"); r.enabled = true; } }
            }
            CutBossColliders(temple);

            var stone = Mat("EN14_Sandstone_3") ?? Mat("M_Wall_Stone_Weathered");
            var darkStone = Mat("M_Wall_Stone_Dark");
            var moss = Mat("EN3_Wet_Moss");
            var mirrorMat = MirrorMaterial(Mat("Aged_Bronze"));

            var arena = new GameObject(ArenaRoot).transform;
            SceneManager.MoveGameObjectToScene(arena.gameObject, boss);
            Undo.RegisterCreatedObjectUndo(arena.gameObject, "Medusa arena");
            var layout = arena.gameObject.AddComponent<ForestTemple.MedusaArenaLayout>();

            // Dais where the shape lock was.
            var dais = new GameObject("Medusa Dais").transform; dais.SetParent(arena, false); dais.localPosition = DaisCenter;
            SolidCylinder(dais, "Dais Base", new Vector3(0f, .15f, 0f), 2.6f, .3f, stone);
            SolidCylinder(dais, "Dais Top", new Vector3(0f, .45f, 0f), 2.15f, .3f, stone);
            var top = Cylinder(dais, "Dais Moss", new Vector3(0f, .605f, 0f), new Vector3(3.6f, .01f, 3.6f), moss, false);
            var daisSpot = new GameObject("Dais Spot").transform; daisSpot.SetParent(dais, false);
            daisSpot.localPosition = new Vector3(0f, .6f, .3f); daisSpot.localRotation = Quaternion.Euler(0f, 180f, 0f);

            // Cover pillars on the broken columns.
            var coverRoot = new GameObject("Cover Pillars").transform; coverRoot.SetParent(arena, false);
            var cover = new List<ForestTemple.MedusaCoverPillar>();
            for (int i = 0; i < Stumps.Length; i++)
            {
                var go = new GameObject("Cover Pillar " + (i + 1)); go.transform.SetParent(coverRoot, false); go.transform.localPosition = Stumps[i];
                float h = stumpParts[i].Count > 0 ? stumpParts[i].Max(r => r.bounds.max.y) : 2.6f;
                var cap = go.AddComponent<CapsuleCollider>(); cap.radius = .75f; cap.height = Mathf.Max(1.6f, h); cap.center = new Vector3(0f, cap.height * .5f, 0f);
                var rubble = new GameObject("Rubble"); rubble.transform.SetParent(go.transform, false);
                var rng = new System.Random(17 + i);
                for (int k = 0; k < 5; k++)
                {
                    float s = .35f + (float)rng.NextDouble() * .4f;
                    var piece = Box(rubble.transform, "Rubble " + k, new Vector3((float)rng.NextDouble() * 1.6f - .8f, s * .3f, (float)rng.NextDouble() * 1.6f - .8f), new Vector3(s, s * .6f, s * .8f), stone, false);
                    piece.localRotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 180f, (float)rng.NextDouble() * 20f);
                }
                rubble.SetActive(false);
                var pillar = go.AddComponent<ForestTemple.MedusaCoverPillar>();
                var ps = new SerializedObject(pillar);
                SetObjects(ps.FindProperty("parts"), stumpParts[i].Cast<Object>().ToArray());
                ps.FindProperty("blocker").objectReferenceValue = cap;
                ps.FindProperty("rubble").objectReferenceValue = rubble;
                ps.ApplyModifiedPropertiesWithoutUndo();
                cover.Add(pillar);
            }

            // Turning shield mirrors on the island sides (scene-root network objects). Removed from the fight
            // (2026-12-06): no sides are built any more; add -1f/1f back to bring them back.
            var mirrors = new List<ForestTemple.MedusaMirror>();
            foreach (float side in new float[0])
            {
                var root = new GameObject(side < 0 ? "Medusa Mirror L" : "Medusa Mirror R");
                SceneManager.MoveGameObjectToScene(root, boss);
                Undo.RegisterCreatedObjectUndo(root, "Mirror");
                root.transform.position = new Vector3(side * MirrorX, 0f, MirrorZ);
                root.AddComponent<NetworkObject>();
                SolidCylinder(root.transform, "Mirror Base", new Vector3(0f, .2f, 0f), 1f, .4f, darkStone);
                var pivot = new GameObject("Mirror Pivot").transform; pivot.SetParent(root.transform, false);
                pivot.localPosition = new Vector3(0f, .4f, 0f);
                pivot.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(ArenaCenter - root.transform.position, Vector3.up));
                Cylinder(pivot, "Turntable", new Vector3(0f, .06f, 0f), new Vector3(1.7f, .06f, 1.7f), stone, false);
                foreach (float px in new[] { -1.05f, 1.05f })
                    Box(pivot, "Mirror Post", new Vector3(px, 1.05f, -.12f), new Vector3(.18f, 2.1f, .18f), darkStone, false);
                var disc = Cylinder(pivot, "Shield Mirror", new Vector3(0f, 1.55f, 0f), new Vector3(2.4f, .05f, 2.4f), mirrorMat, false);
                disc.localRotation = Quaternion.Euler(90f, 0f, 0f);
                var rim = Cylinder(pivot, "Shield Rim", new Vector3(0f, 1.55f, -.07f), new Vector3(2.65f, .05f, 2.65f), darkStone, false);
                rim.localRotation = Quaternion.Euler(90f, 0f, 0f);
                var boss1 = Cylinder(pivot, "Shield Boss", new Vector3(0f, 1.55f, -.17f), new Vector3(.5f, .06f, .5f), Mat("Aged_Bronze"), false);
                boss1.localRotation = Quaternion.Euler(90f, 0f, 0f);
                var hitBox = pivot.gameObject.AddComponent<BoxCollider>(); hitBox.center = new Vector3(0f, 1.3f, -.08f); hitBox.size = new Vector3(2.4f, 2.6f, .35f);
                var face = new GameObject("Mirror Face").transform; face.SetParent(pivot, false); face.localPosition = new Vector3(0f, 1.55f, .05f);
                var mirror = root.AddComponent<ForestTemple.MedusaMirror>();
                var ms = new SerializedObject(mirror);
                ms.FindProperty("pivot").objectReferenceValue = pivot;
                ms.FindProperty("face").objectReferenceValue = face;
                ms.ApplyModifiedPropertiesWithoutUndo();
                mirrors.Add(mirror);
            }

            // Phase 2 roaming loop around the island centre, and snake burrows in the back corners.
            var path = new GameObject("Roam Path").transform; path.SetParent(arena, false);
            var roam = new List<Transform>();
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4f;
                var p = new GameObject("Roam " + i).transform; p.SetParent(path, false);
                p.localPosition = ArenaCenter + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * RoamRadius;
                roam.Add(p);
            }
            var burrows = new List<Transform>();
            var dark = DarknessMaterial();
            foreach (float side in new[] { -1f, 1f })
            {
                var b = new GameObject(side < 0 ? "Snake Burrow L" : "Snake Burrow R").transform; b.SetParent(arena, false);
                b.localPosition = new Vector3(side * 8.6f, 0f, 31.25f);
                var hole = Cylinder(b, "Burrow Hole", new Vector3(0f, .55f, 0f), new Vector3(1.5f, .03f, 1.2f), dark, false);
                hole.localRotation = Quaternion.Euler(90f, 0f, 0f);
                for (int k = 0; k < 10; k++)
                {
                    float a = k / 10f * Mathf.PI * 2f;
                    if (Mathf.Sin(a) < -.35f) continue; // open at the bottom
                    var rock = Prim(PrimitiveType.Sphere, b, "Burrow Rock", new Vector3(Mathf.Cos(a) * .85f, .55f + Mathf.Sin(a) * .7f, -.1f), new Vector3(.38f, .3f, .3f), darkStone, false);
                }
                var exit = new GameObject("Burrow Exit").transform; exit.SetParent(b, false); exit.localPosition = new Vector3(0f, 0f, -1.4f);
                exit.localRotation = Quaternion.Euler(0f, 180f, 0f);
                burrows.Add(exit);
            }

            // The three side rooms belonged to the old shape hunt: their doorways are caved in.
            var ashlar = renderers.FirstOrDefault(r => r.name.StartsWith("Compact cella side ashlar"))?.sharedMaterial ?? stone;
            var caveIns = new GameObject("Caved-in Side Doors").transform; caveIns.SetParent(arena, false);
            CaveIn(caveIns, "Cave-in Square Room", new Vector3(-10.7f, 0f, 11.15f), 3.6f, -1f, ashlar, darkStone, 31);
            CaveIn(caveIns, "Cave-in Left Route", new Vector3(-10.7f, 0f, 20.15f), 3.6f, -1f, ashlar, darkStone, 32);
            CaveIn(caveIns, "Cave-in Right Route", new Vector3(10.65f, 0f, 20.15f), 3.6f, 1f, ashlar, darkStone, 33);

            var ls = new SerializedObject(layout);
            ls.FindProperty("daisSpot").objectReferenceValue = daisSpot;
            SetObjects(ls.FindProperty("roamPath"), roam.Cast<Object>().ToArray());
            SetObjects(ls.FindProperty("snakeBurrows"), burrows.Cast<Object>().ToArray());
            SetObjects(ls.FindProperty("mirrors"), mirrors.Cast<Object>().ToArray());
            SetObjects(ls.FindProperty("cover"), cover.Cast<Object>().ToArray());
            ls.ApplyModifiedPropertiesWithoutUndo();

            // The boss spot moves onto the dais.
            var spot = RootOf("Medusa Boss Spot");
            if (spot) { Undo.RecordObject(spot.transform, "Boss spot"); spot.transform.SetPositionAndRotation(daisSpot.position, daisSpot.rotation); }

            EditorSceneManager.MarkSceneDirty(boss);
            EditorSceneManager.SaveScene(boss);
            if (opened) EditorSceneManager.CloseScene(boss, true);
            Debug.Log("[MedusaTemple] Mirror arena: dais, " + mirrors.Count + " mirrors, " + cover.Count + " cover pillars (" + string.Join("/", stumpParts.Select(l => l.Count)) +
                      " parts), roam loop r=" + RoamRadius + ", 2 burrows; shape lock hidden (" + hidden + " parts).");
        }

        // A doorway (opening along z, in a wall at x) filled with fallen blocks up to its lintel, with some spilling
        // into the courtyard. side: -1 left wall, +1 right wall.
        static void CaveIn(Transform parent, string name, Vector3 center, float width, float side, Material stone, Material dark, int seed)
        {
            var root = new GameObject(name).transform; root.SetParent(parent, false); root.localPosition = center;
            var rng = new System.Random(seed);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            // Dark back so gaps between blocks read as a collapsed tunnel, and a solid collider over the doorway.
            var back = Box(root, "Cave-in Back", new Vector3(side * .45f, 1.75f, 0f), new Vector3(.2f, 3.5f, width), dark, false);
            var block = new GameObject("Cave-in Blocker").AddComponent<BoxCollider>();
            block.transform.SetParent(root, false); block.center = new Vector3(0f, 1.75f, 0f); block.size = new Vector3(1f, 3.5f, width);
            // Rows of blocks, bigger at the bottom.
            for (float y = 0f; y < 3.3f;)
            {
                float h = Mathf.Lerp(.9f, .45f, y / 3.3f) * R(.8f, 1.15f);
                for (float z = -width * .5f; z < width * .5f;)
                {
                    float w = Mathf.Min(R(.6f, 1.2f), width * .5f - z + .2f);
                    var b = Box(root, "Fallen Block", new Vector3(R(-.25f, .25f), y + h * .5f, z + w * .5f), new Vector3(R(.7f, 1.1f), h, w), stone, false);
                    b.localRotation = Quaternion.Euler(R(-6f, 6f), R(-12f, 12f), R(-8f, 8f));
                    z += w * R(.85f, 1f);
                }
                y += h * .9f;
            }
            // Spill into the courtyard.
            for (int i = 0; i < 9; i++)
            {
                float s = R(.25f, .7f);
                var b = Box(root, "Fallen Rubble", new Vector3(-side * R(.6f, 2.2f), s * .3f, R(-width * .6f, width * .6f)), new Vector3(s, s * .6f, s * R(.8f, 1.3f)), stone, false);
                b.localRotation = Quaternion.Euler(R(0f, 25f), R(0f, 180f), R(0f, 25f));
            }
        }

        static void SolidCylinder(Transform parent, string name, Vector3 pos, float radius, float height, Material mat)
        {
            var t = Cylinder(parent, name, pos, new Vector3(radius * 2f, height * .5f, radius * 2f), mat, false);
            var mc = t.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = t.GetComponent<MeshFilter>().sharedMesh; mc.convex = true;
        }

        static void SetObjects(SerializedProperty p, Object[] items)
        {
            p.arraySize = items.Length;
            for (int i = 0; i < items.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }

        static Material MirrorMaterial(Material bronze)
        {
            string path = "Assets/ForestTemple/Materials/MedusaMirror_PolishedBronze.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat) return mat;
            mat = bronze ? new Material(bronze) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.SetColor("_BaseColor", new Color(.86f, .66f, .38f, 1f));
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 1f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", .93f);
            if (mat.HasProperty("_MetallicGlossMap")) mat.SetTexture("_MetallicGlossMap", null);
            mat.DisableKeyword("_METALLICSPECGLOSSMAP");
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        // Boss room collider: also drop the shape lock console and the six broken columns (they get their own capsules).
        static void CutBossColliders(GameObject temple)
        {
            var col = temple.GetComponentsInChildren<MeshCollider>(true).FirstOrDefault(c => c.name == "COL_MED_Walls");
            if (!col || !col.sharedMesh) return;
            var mesh = col.sharedMesh;
            if (AssetDatabase.GetAssetPath(mesh) != BossCutMeshPath) { Debug.LogWarning("[MedusaTemple] Boss room wall collider is not the step 6 cut mesh; run step 6 first."); return; }
            var v = mesh.vertices; var tris = mesh.triangles; var keep = new List<int>(tris.Length);
            var t = col.transform;
            for (int i = 0; i < tris.Length; i += 3)
            {
                Vector3 c = t.TransformPoint((v[tris[i]] + v[tris[i + 1]] + v[tris[i + 2]]) / 3f);
                bool console = Mathf.Abs(c.x) < 2.6f && c.z > 27.2f && c.z < 28.8f && c.y > .3f && c.y < 2.4f;
                bool stump = c.y > .35f && c.y < 3.3f && Stumps.Any(s => new Vector2(c.x - s.x, c.z - s.z).magnitude < 1.1f);
                if (console || stump) continue;
                keep.Add(tris[i]); keep.Add(tris[i + 1]); keep.Add(tris[i + 2]);
            }
            if (keep.Count == tris.Length) return;
            mesh.SetTriangles(keep, 0); mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh); AssetDatabase.SaveAssets();
            col.sharedMesh = null; col.sharedMesh = mesh;
        }

        // ---------------------------------------------------------------- 8. Medusa boss model on the dais
        const string MedusaFbx = "Assets/ForestTemple/Models/Medusa/Medusa_Boss.fbx";
        const string MedusaPrefabPath = "Assets/ForestTemple/Models/Medusa/MedusaBoss.prefab";
        const string MedusaAnimDir = "Assets/ForestTemple/Animations/Medusa";
        const string MedusaMatDir = "Assets/ForestTemple/Materials/Medusa";
        const string MedusaTex = "Assets/ForestTemple/Textures/Medusa/Medusa_Boss_BaseColor.jpg";
        const float MedusaScale = 4.6f;   // the Blender model is 0.79 m tall: about 3.6 m in the arena

        /// <summary>
        /// Brings the rigged boss Medusa (ArtEdits/Medusa/Medusa_Boss_Rigged.blend → export_unity.py → Medusa_Boss.fbx)
        /// into MedusaBossRoom: clips (Idle/Move loop, Gaze, Strike, Hit, Death), an Animator controller (Idle↔Move
        /// blended by Speed, the others played by name), URP materials from the painted texture (eyes on their own
        /// material for a later glow effect), a prefab, and one placed on the dais facing the entrance.
        /// No fight logic yet: she just stands there in Idle.
        /// </summary>
        [MenuItem("Tools/Forest Temple/Medusa Temple/8. Medusa Boss Model On The Dais")]
        public static void PlaceMedusaBoss()
        {
            if (EditorApplication.isPlaying) { Debug.LogError("[MedusaTemple] Stop Play mode first."); return; }
            if (!File.Exists(MedusaFbx)) { Debug.LogError("[MedusaTemple] " + MedusaFbx + " missing: export it with ArtEdits/Medusa/export_unity.py."); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            // Clips: clean names, loops.
            var mi = (ModelImporter)AssetImporter.GetAtPath(MedusaFbx);
            var clips = mi.defaultClipAnimations;
            foreach (var c in clips)
            {
                string clean = c.takeName.Contains("|") ? c.takeName.Substring(c.takeName.LastIndexOf('|') + 1) : c.takeName;
                c.name = clean;
                c.loopTime = c.loopPose = clean == "Idle" || clean == "Move";
            }
            if (!mi.clipAnimations.Select(c => c.name + c.loopTime).SequenceEqual(clips.Select(c => c.name + c.loopTime)))
            { mi.clipAnimations = clips; mi.SaveAndReimport(); }
            var anims = AssetDatabase.LoadAllAssetsAtPath(MedusaFbx).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToArray();
            AnimationClip Clip(string n) => anims.FirstOrDefault(a => a.name == n);

            Directory.CreateDirectory(MedusaAnimDir);
            string ctrlPath = MedusaAnimDir + "/MedusaBoss.controller";
            AssetDatabase.DeleteAsset(ctrlPath);
            var ctrl = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            var sm = ctrl.layers[0].stateMachine;
            ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
            var idle = ctrl.CreateBlendTreeInController("Idle", out var locomotion, 0);
            locomotion.blendType = UnityEditor.Animations.BlendTreeType.Simple1D; locomotion.blendParameter = "Speed"; locomotion.useAutomaticThresholds = false;
            if (Clip("Idle")) locomotion.AddChild(Clip("Idle"), 0f);
            if (Clip("Move")) locomotion.AddChild(Clip("Move"), 1f);
            sm.defaultState = idle;
            foreach (var n in new[] { "Gaze", "Strike", "Hit", "Death" })
            {
                if (!Clip(n)) { Debug.LogWarning("[MedusaTemple] Medusa_Boss.fbx has no " + n + " clip."); continue; }
                var st = sm.AddState(n); st.motion = Clip(n);
                if (n == "Death") continue;
                var back = st.AddTransition(idle); back.hasExitTime = true; back.exitTime = .95f; back.duration = .15f;
            }
            AssetDatabase.SaveAssets();

            // Materials: painted body, and the eyes on their own copy (green emission off until she gazes).
            Directory.CreateDirectory(MedusaMatDir);
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(MedusaTex);
            Material MakeMat(string name, bool eyes)
            {
                string p = MedusaMatDir + "/" + name + ".mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(p);
                if (!m) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, p); }
                m.SetTexture("_BaseMap", tex); m.SetColor("_BaseColor", Color.white);
                m.SetFloat("_Metallic", 0f); m.SetFloat("_Smoothness", eyes ? .6f : .25f);
                if (eyes) { m.EnableKeyword("_EMISSION"); m.SetTexture("_EmissionMap", tex); m.SetColor("_EmissionColor", Color.black); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive; }
                EditorUtility.SetDirty(m);
                return m;
            }
            var bodyMat = MakeMat("MedusaBoss_Body", false);
            var eyeMat = MakeMat("MedusaBoss_Eyes", true);

            // Prefab: root (scaled) → model, Animator on the model.
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(MedusaFbx);
            var root = new GameObject("Medusa Boss");
            var model = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
            model.transform.SetParent(root.transform, false);
            model.transform.localScale = Vector3.one * MedusaScale;
            var animator = model.GetComponent<Animator>(); if (!animator) animator = model.AddComponent<Animator>();
            animator.runtimeAnimatorController = ctrl; animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mats = smr.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = mats[i] && mats[i].name.Contains("Eye") ? eyeMat : bodyMat;
                smr.sharedMaterials = mats;
                smr.updateWhenOffscreen = true;
            }
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, MedusaPrefabPath);
            Object.DestroyImmediate(root);

            // Place her on the dais.
            var boss = SceneManager.GetSceneByPath(BossScenePath);
            bool opened = !boss.isLoaded;
            if (opened) boss = EditorSceneManager.OpenScene(BossScenePath, OpenSceneMode.Additive);
            foreach (var old in boss.GetRootGameObjects().Where(g => g.name == "Medusa Boss" || g.name == "MedusaBoss").ToArray()) Undo.DestroyObjectImmediate(old);
            var spot = boss.GetRootGameObjects().FirstOrDefault(g => g.name == "Medusa Boss Spot");
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, boss);
            inst.name = "Medusa Boss";
            if (spot) inst.transform.SetPositionAndRotation(spot.transform.position, spot.transform.rotation);
            Undo.RegisterCreatedObjectUndo(inst, "Medusa");
            EditorSceneManager.MarkSceneDirty(boss);
            EditorSceneManager.SaveScene(boss);
            if (opened) EditorSceneManager.CloseScene(boss, true);
            var b = prefab.GetComponentsInChildren<Renderer>(true).Select(r => r.bounds).Aggregate((x, y) => { x.Encapsulate(y); return x; });
            Debug.Log("[MedusaTemple] Medusa boss placed on the dais: " + anims.Length + " clips (" + string.Join(", ", anims.Select(a => a.name + (a.isLooping ? "(loop)" : ""))) +
                      "), prefab size " + b.size.ToString("F2") + ".");
        }

        // ---------------------------------------------------------------- 9. Snake minions at the burrows
        const string SnakeFbx = "Assets/ForestTemple/Models/SnakeMinion/Snake_Minion.fbx";
        const string SnakePrefabPath = "Assets/ForestTemple/Models/SnakeMinion/SnakeMinion.prefab";
        const string SnakeTex = "Assets/ForestTemple/Textures/SnakeMinion/Snake_Minion_BaseColor.jpg";
        const float SnakeScale = 2f;   // the Blender model is 1 m long: 2 m, head about knee-high to waist-high on a mouse

        /// <summary>
        /// Medusa's burrow snakes (ArtEdits/SnakeMinion/rig_animate.py → Snake_Minion.fbx): clips (Idle/Move loop,
        /// Strike with the bite at 14/30, Hit, Death, Emerge from below the floor), an Animator controller (Idle↔Move by
        /// Speed, others by name), a URP material, a prefab, and one preview snake at each burrow exit (MedusaArenaLayout).
        /// No AI yet: they idle in place.
        /// </summary>
        [MenuItem("Tools/Forest Temple/Medusa Temple/9. Snake Minions At The Burrows")]
        public static void PlaceSnakeMinions()
        {
            if (EditorApplication.isPlaying) { Debug.LogError("[MedusaTemple] Stop Play mode first."); return; }
            if (!File.Exists(SnakeFbx)) { Debug.LogError("[MedusaTemple] " + SnakeFbx + " missing: run ArtEdits/SnakeMinion/rig_animate.py."); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var mi = (ModelImporter)AssetImporter.GetAtPath(SnakeFbx);
            var clips = mi.defaultClipAnimations;
            foreach (var c in clips)
            {
                string clean = c.takeName.Contains("|") ? c.takeName.Substring(c.takeName.LastIndexOf('|') + 1) : c.takeName;
                c.name = clean; c.loopTime = c.loopPose = clean == "Idle" || clean == "Move";
            }
            if (!mi.clipAnimations.Select(c => c.name + c.loopTime).SequenceEqual(clips.Select(c => c.name + c.loopTime)))
            { mi.clipAnimations = clips; mi.SaveAndReimport(); }
            var anims = AssetDatabase.LoadAllAssetsAtPath(SnakeFbx).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToArray();
            AnimationClip Clip(string n) => anims.FirstOrDefault(a => a.name == n);

            Directory.CreateDirectory(MedusaAnimDir);
            string ctrlPath = MedusaAnimDir + "/SnakeMinion.controller";
            AssetDatabase.DeleteAsset(ctrlPath);
            var ctrl = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
            var sm = ctrl.layers[0].stateMachine;
            ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
            var idle = ctrl.CreateBlendTreeInController("Idle", out var locomotion, 0);
            locomotion.blendType = UnityEditor.Animations.BlendTreeType.Simple1D; locomotion.blendParameter = "Speed"; locomotion.useAutomaticThresholds = false;
            if (Clip("Idle")) locomotion.AddChild(Clip("Idle"), 0f);
            if (Clip("Move")) locomotion.AddChild(Clip("Move"), 1f);
            sm.defaultState = idle;
            foreach (var n in new[] { "Emerge", "Strike", "Hit", "Death" })
            {
                if (!Clip(n)) { Debug.LogWarning("[MedusaTemple] Snake_Minion.fbx has no " + n + " clip."); continue; }
                var st = sm.AddState(n); st.motion = Clip(n);
                if (n == "Death") continue;
                var back = st.AddTransition(idle); back.hasExitTime = true; back.exitTime = .95f; back.duration = .1f;
            }
            AssetDatabase.SaveAssets();

            Directory.CreateDirectory(MedusaMatDir);
            string matPath = MedusaMatDir + "/SnakeMinion.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (!mat) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, matPath); }
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(SnakeTex)); mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Metallic", 0f); mat.SetFloat("_Smoothness", .35f);
            EditorUtility.SetDirty(mat);

            var root = new GameObject("Snake Minion");
            var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(SnakeFbx));
            model.transform.SetParent(root.transform, false);
            model.transform.localScale = Vector3.one * SnakeScale;
            var animator = model.GetComponent<Animator>(); if (!animator) animator = model.AddComponent<Animator>();
            animator.runtimeAnimatorController = ctrl; animator.applyRootMotion = false; animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                smr.sharedMaterials = Enumerable.Repeat(mat, smr.sharedMaterials.Length).ToArray();
                smr.updateWhenOffscreen = true;
            }
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, SnakePrefabPath);
            Object.DestroyImmediate(root);

            var boss = SceneManager.GetSceneByPath(BossScenePath);
            bool opened = !boss.isLoaded;
            if (opened) boss = EditorSceneManager.OpenScene(BossScenePath, OpenSceneMode.Additive);
            var arena = boss.GetRootGameObjects().FirstOrDefault(g => g.name == ArenaRoot);
            var layout = arena ? arena.GetComponent<ForestTemple.MedusaArenaLayout>() : null;
            int placed = 0;
            if (layout)
            {
                var group = arena.transform.Find("Snake Minions"); if (group) Undo.DestroyObjectImmediate(group.gameObject);
                group = new GameObject("Snake Minions").transform; group.SetParent(arena.transform, false);
                Undo.RegisterCreatedObjectUndo(group.gameObject, "Snakes");
                foreach (var exit in layout.SnakeBurrows)
                {
                    if (!exit) continue;
                    var s = (GameObject)PrefabUtility.InstantiatePrefab(prefab, boss);
                    s.name = "Snake Minion " + (++placed);
                    s.transform.SetParent(group, true);
                    // The model faces +Z; its head is at the front, the body trails behind towards the burrow.
                    s.transform.SetPositionAndRotation(exit.position + exit.forward * .4f, exit.rotation);
                }
            }
            else Debug.LogWarning("[MedusaTemple] Medusa Arena not found: run step 7 first. The prefab is built but not placed.");
            EditorSceneManager.MarkSceneDirty(boss);
            EditorSceneManager.SaveScene(boss);
            if (opened) EditorSceneManager.CloseScene(boss, true);
            Debug.Log("[MedusaTemple] Snake minions: " + anims.Length + " clips (" + string.Join(", ", anims.Select(a => a.name)) + "), " + placed + " placed at the burrows.");
        }

        static bool IsLeafPart(Renderer r, Transform door)
        {
            string n = r.name;
            if (!(n.StartsWith("Medusa entrance door") || n.StartsWith("Door bronze") || n.StartsWith("Bronze gate rivet") || n.StartsWith("Entrance Greek key border"))) return false;
            Vector3 c = door.InverseTransformPoint(r.bounds.center);
            return Mathf.Abs(c.x) < 2.6f && c.y > -.5f && c.y < 7f && c.z > -.2f && c.z < 1.6f;
        }

        static Transform Hinge(Transform door, string name, Vector3 local)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Door hinge");
            go.transform.SetParent(door, false);
            go.transform.localPosition = local;
            go.transform.localRotation = Quaternion.identity;
            return go.transform;
        }

        /// <summary>
        /// Walks from the plaza towards the temple door and returns the first ground point that belongs to the temple
        /// (where the temple walkway meets the battle bridge).
        /// </summary>
        static Vector3 FindJunction(Transform plaza, Transform temple, Vector3 door)
        {
            Physics.SyncTransforms();
            Vector3 from = plaza.position, to = door;
            Vector3 flat = Vector3.ProjectOnPlane(to - from, Vector3.up);
            int steps = Mathf.CeilToInt(flat.magnitude / .1f);
            Vector3 last = from;
            for (int i = 0; i <= steps; i++)
            {
                Vector3 p = from + flat * (i / (float)steps);
                if (!Physics.Raycast(new Vector3(p.x, from.y + 20f, p.z), Vector3.down, out var hit, 60f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (hit.collider.transform.IsChildOf(temple)) return new Vector3(p.x, hit.point.y, p.z) - flat.normalized * .05f;
                last = hit.point;
            }
            Debug.LogWarning("[MedusaTemple] Junction not found by raycast; scaling around the last bridge point.");
            return last;
        }

        // ---------------------------------------------------------------- 1. Boss room scene
        [MenuItem("Tools/Forest Temple/Medusa Temple/1. Build Boss Room Scene")]
        public static void BuildBossRoom()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var floorMat = Mat("EN14_Sandstone_1"); var wallMat = Mat("M_Wall_Stone_Weathered");
            var darkMat = Mat("M_Wall_Stone_Dark"); var trimMat = Mat("EN14_Sandstone_3");
            var mossMat = Mat("EN3_Wet_Moss"); var bronzeMat = Mat("Aged_Bronze"); var emberMat = Mat("EN15_Torch_Ember");

            // Hall: 26 m wide (x), 44 m long (z). Players enter at -z, the boss dais is at +z.
            const float W = 26f, L = 44f, H = 11f;
            var room = new GameObject("Medusa Boss Room").transform;
            Box(room, "Floor", new Vector3(0f, -.5f, 0f), new Vector3(W, 1f, L), floorMat);
            Box(room, "Floor Inlay", new Vector3(0f, .01f, 4f), new Vector3(9f, .02f, 9f), mossMat, false);
            Box(room, "Wall West", new Vector3(-W / 2f - .5f, H / 2f, 0f), new Vector3(1f, H, L + 2f), wallMat);
            Box(room, "Wall East", new Vector3(W / 2f + .5f, H / 2f, 0f), new Vector3(1f, H, L + 2f), wallMat);
            Box(room, "Wall North", new Vector3(0f, H / 2f, L / 2f + .5f), new Vector3(W + 2f, H, 1f), wallMat);
            Box(room, "Wall South", new Vector3(0f, H / 2f, -L / 2f - .5f), new Vector3(W + 2f, H, 1f), wallMat);
            Box(room, "Ceiling", new Vector3(0f, H + .5f, 0f), new Vector3(W + 2f, 1f, L + 2f), darkMat);
            // Closed entrance doors behind the players.
            Box(room, "Entrance Door", new Vector3(0f, 2.5f, -L / 2f + .05f), new Vector3(4f, 5f, .3f), bronzeMat);
            // Pillars along both sides.
            for (int i = 0; i < 5; i++)
                foreach (float side in new[] { -1f, 1f })
                {
                    float z = -14f + i * 8f;
                    Cylinder(room, "Pillar", new Vector3(side * (W / 2f - 3.5f), H / 2f, z), new Vector3(1.6f, H / 2f, 1.6f), trimMat);
                    Box(room, "Pillar Base", new Vector3(side * (W / 2f - 3.5f), .15f, z), new Vector3(2.1f, .3f, 2.1f), darkMat);
                }
            // Boss dais.
            Cylinder(room, "Boss Dais", new Vector3(0f, .3f, 14f), new Vector3(9f, .3f, 9f), trimMat);
            Cylinder(room, "Boss Dais Top", new Vector3(0f, .65f, 14f), new Vector3(7f, .05f, 7f), mossMat);
            var bossSpot = new GameObject("Medusa Boss Spot").transform;
            bossSpot.SetParent(room, false); bossSpot.localPosition = new Vector3(0f, .7f, 15f); bossSpot.localRotation = Quaternion.Euler(0f, 180f, 0f);

            // Torches: braziers along the walls.
            var lights = new GameObject("Lights").transform;
            for (int i = 0; i < 4; i++)
                foreach (float side in new[] { -1f, 1f })
                {
                    var pos = new Vector3(side * (W / 2f - 1.2f), 0f, -15f + i * 10f);
                    var stand = Cylinder(room, "Brazier", pos + Vector3.up * .6f, new Vector3(.5f, .6f, .5f), darkMat);
                    Cylinder(stand, "Ember", new Vector3(0f, 1.05f, 0f), new Vector3(1.4f, .08f, 1.4f), emberMat, false);
                    PointLight(lights, "Brazier Light", pos + Vector3.up * 2f, new Color(1f, .58f, .28f), 2.2f, 11f);
                }
            PointLight(lights, "Dais Glow", new Vector3(0f, 4f, 14f), new Color(.45f, 1f, .7f), 2.5f, 14f);
            var sun = new GameObject("Moonlight").AddComponent<Light>();
            sun.type = LightType.Directional; sun.color = new Color(.55f, .65f, .85f); sun.intensity = .35f; sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.26f, .28f, .32f);
            RenderSettings.ambientEquatorColor = new Color(.2f, .19f, .17f);
            RenderSettings.ambientGroundColor = new Color(.1f, .09f, .08f);
            RenderSettings.skybox = null;
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(.08f, .09f, .1f); RenderSettings.fogStartDistance = 18f; RenderSettings.fogEndDistance = 70f;

            // Camera (players' cameras bind to Camera.main).
            var cam = new GameObject("Main Camera"); cam.tag = "MainCamera";
            var c = cam.AddComponent<Camera>(); c.clearFlags = CameraClearFlags.SolidColor; c.backgroundColor = new Color(.05f, .05f, .06f);
            cam.AddComponent<AudioListener>();
            cam.transform.SetPositionAndRotation(new Vector3(0f, 6f, -L / 2f + 2f), Quaternion.Euler(20f, 0f, 0f));

            // Spawn points just inside the entrance, facing the dais.
            for (int i = 0; i < 3; i++)
            {
                var sp = new GameObject("Spawn_" + i);
                sp.transform.SetPositionAndRotation(new Vector3((i - 1) * 1.6f, .1f, -L / 2f + 3f), Quaternion.identity);
                sp.AddComponent<MouseNetworkSpawnPoint>();
            }

            // Secret exit to the Cerberus approach behind the dais: stays locked until the Medusa boss
            // (anything tagged CerberusExitGuardian group "Medusa") is defeated.
            var exitGo = new GameObject("MedusaSecretExit_ToCerberus");
            exitGo.transform.SetPositionAndRotation(new Vector3(0f, 0f, L / 2f - 1.6f), Quaternion.identity);
            var ebox = exitGo.AddComponent<BoxCollider>(); ebox.isTrigger = true; ebox.size = new Vector3(4f, 3f, 2.4f); ebox.center = new Vector3(0f, 1.5f, 0f);
            Box(exitGo.transform, "Secret Exit Arch", new Vector3(0f, 2.2f, 1.25f), new Vector3(4.6f, 4.4f, .4f), darkMat, false);
            var exit = exitGo.AddComponent<CerberusSceneExit>();
            var locked = ExitLight(exitGo, "Seal_Locked_Red", new Color(1f, .22f, .15f), 1.4f);
            var open = ExitLight(exitGo, "Exit_Unlocked_Blue", new Color(.35f, .55f, 1f), 2.2f);
            var so = new SerializedObject(exit);
            so.FindProperty("destinationScene").stringValue = "Assets/Scenes/CerberusApproach.unity";
            so.FindProperty("lockUntilGuardiansDefeated").boolValue = true;
            so.FindProperty("guardianGroup").stringValue = "Medusa";
            SetArray(so.FindProperty("showWhenLocked"), locked);
            SetArray(so.FindProperty("showWhenUnlocked"), open);
            so.ApplyModifiedProperties();
            open.SetActive(false); locked.SetActive(true);

            Directory.CreateDirectory(Path.GetDirectoryName(BossScenePath));
            EditorSceneManager.SaveScene(scene, BossScenePath);
            AddToBuild(BossScenePath);
            Debug.Log("[MedusaTemple] Boss room scene saved to " + BossScenePath + " and added to the build scenes.");
        }

        // ---------------------------------------------------------------- helpers
        static Material Mat(string name)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/" + name + ".mat");
            if (!m) Debug.LogWarning("[MedusaTemple] material " + name + " not found");
            return m;
        }

        static Transform Box(Transform parent, string name, Vector3 pos, Vector3 size, Material mat, bool collider = true)
            => Prim(PrimitiveType.Cube, parent, name, pos, size, mat, collider);
        static Transform Cylinder(Transform parent, string name, Vector3 pos, Vector3 size, Material mat, bool collider = true)
            => Prim(PrimitiveType.Cylinder, parent, name, pos, size, mat, collider);

        static Transform Prim(PrimitiveType type, Transform parent, string name, Vector3 pos, Vector3 size, Material mat, bool collider)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos; go.transform.localScale = size;
            if (mat) go.GetComponent<Renderer>().sharedMaterial = mat;
            go.isStatic = true;
            return go.transform;
        }

        static void PointLight(Transform parent, string name, Vector3 pos, Color color, float intensity, float range)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, false); go.transform.position = pos;
            var l = go.AddComponent<Light>(); l.type = LightType.Point; l.color = color; l.intensity = intensity; l.range = range; l.shadows = LightShadows.None;
        }

        static GameObject ExitLight(GameObject parent, string name, Color color, float intensity)
        {
            var t = parent.transform.Find(name);
            var g = t ? t.gameObject : new GameObject(name);
            g.transform.SetParent(parent.transform, false);
            g.transform.localPosition = new Vector3(0f, 2.2f, .4f);
            var l = g.GetComponent<Light>(); if (!l) l = g.AddComponent<Light>();
            l.type = LightType.Point; l.color = color; l.range = 7f; l.intensity = intensity; l.shadows = LightShadows.None;
            return g;
        }

        static void SetArray(SerializedProperty p, GameObject g) { p.arraySize = 1; p.GetArrayElementAtIndex(0).objectReferenceValue = g; }

        static void AddToBuild(string path)
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.Any(s => s.path == path)) return;
            if (!File.Exists(path)) return;
            scenes.Add(new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
#endif
