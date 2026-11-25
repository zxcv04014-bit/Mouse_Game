using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForestTemple;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Builds the "Medusa gaze bridge" on the battle bridge (zone 4 -> Medusa temple) in ForestTemple.
// Everything goes under one root, "Forest Gaze Bridge"; running it again rebuilds that root.
// Layout is measured along the bridge from medallion 1 (s = 0) toward the temple (s > 0).
public static class BuildForestGazeBridge
{
    const string RootName = "Forest Gaze Bridge";
    const string MaterialFolder = "Assets/ForestTemple/Materials/GazeBridge";

    // Along-bridge positions (m from medallion 1) and lateral offsets (+ = right when facing the temple).
    static readonly Vector2[] CoverSpots = { new Vector2(5f, 1.6f), new Vector2(12.5f, -1.7f), new Vector2(19.5f, 1.6f), new Vector2(26f, -1.5f) };
    static readonly Vector2[] CrystalSpots = { new Vector2(3.5f, -2.75f), new Vector2(10f, 2.75f), new Vector2(17f, -2.75f), new Vector2(23.5f, 2.75f) };
    static readonly float[] RubbleSpots = { 8.5f, 22f };
    const float StatueAlong = 35f, FinishAlong = 33.6f, ReturnAlong = -10f, BeeAlong = 9f;
    const float GazeReach = StatueAlong + 4f; // the gaze ends a few metres behind medallion 1
    const float DeckHalfWidth = 3.2f;

    static Vector3 origin, forward, right;

    [MenuItem("Tools/Forest Temple/Build Gaze Bridge (Battle Bridge)")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play mode first.");
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.name != "ForestTemple") throw new InvalidOperationException("Open ForestTemple first.");
        Transform m1 = Find("BR_Medallion_1"), m2 = Find("BR_Medallion_2");
        if (!m1 || !m2) throw new InvalidOperationException("BR_Medallion_1/2 not found (ForestTemple_BattleBridge missing?).");
        origin = m1.position;
        forward = Vector3.ProjectOnPlane(m2.position - m1.position, Vector3.up).normalized;
        right = Vector3.Cross(Vector3.up, forward);

        var old = GameObject.Find(RootName);
        if (old) Undo.DestroyObjectImmediate(old);
        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Gaze bridge");
        root.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(forward));
        root.AddComponent<NetworkObject>();
        var bridge = root.AddComponent<ForestGazeBridge>();

        var mats = Materials();

        // --- Markers ---
        var start = Marker(root.transform, "Gaze Start (Medallion 1)", At(0f, 0f), forward);
        var finish = Marker(root.transform, "Gaze Finish Line", At(FinishAlong, 0f), forward);
        var back = Marker(root.transform, "Gaze Return Point", At(ReturnAlong, 0f) + Vector3.up * 1f, forward);
        var beeLaunch = Marker(root.transform, "Gaze Bee Launch", At(BeeAlong, 0f) + Vector3.up * 2.4f, -forward);

        // --- Statue: an archway over the end landing with a serpent head on the lintel ---
        var statue = new GameObject("Gaze Statue").transform;
        statue.SetParent(root.transform, false);
        Vector3 statueBase = At(StatueAlong, 0f);
        statue.SetPositionAndRotation(statueBase, Quaternion.LookRotation(-forward)); // statue faces the bridge
        var statueColliders = new List<Collider>();
        foreach (float side in new[] { -1f, 1f })
        {
            var pillar = Block(statue, "Arch Pillar " + (side < 0 ? "L" : "R"), new Vector3(side * 3.35f, 2.4f, 0f), new Vector3(1f, 4.8f, 1f), mats.medusa, true);
            Block(pillar.parent, "Arch Pillar Base " + (side < 0 ? "L" : "R"), new Vector3(side * 3.35f, .2f, 0f), new Vector3(1.3f, .4f, 1.3f), mats.medusaDark, false);
            statueColliders.Add(pillar.GetComponent<Collider>());
        }
        var lintel = Block(statue, "Arch Lintel", new Vector3(0f, 5.2f, 0f), new Vector3(8f, .8f, 1.2f), mats.medusaDark, true);
        statueColliders.Add(lintel.GetComponent<Collider>());
        var head = new GameObject("Serpent Head").transform;
        head.SetParent(statue, false);
        head.localPosition = new Vector3(0f, 6.5f, 0f);
        var skull = Shape(head, "Head", PrimitiveType.Sphere, Vector3.zero, new Vector3(1.9f, 1.6f, 1.8f), Vector3.zero, mats.medusa);
        Shape(head, "Brow", PrimitiveType.Cube, new Vector3(0f, .45f, .6f), new Vector3(1.5f, .25f, .5f), new Vector3(-15f, 0f, 0f), mats.medusaDark);
        Shape(head, "Snout", PrimitiveType.Sphere, new Vector3(0f, -.25f, .85f), new Vector3(1.1f, .7f, .9f), Vector3.zero, mats.medusa);
        // Serpent locks: short curved tubes around the head.
        for (int i = 0; i < 8; i++)
        {
            float a = i * 45f + 22.5f;
            Vector3 dir = Quaternion.Euler(0f, 0f, a) * Vector3.up;
            var lockPivot = new GameObject("Serpent Lock " + (i + 1)).transform;
            lockPivot.SetParent(head, false);
            lockPivot.localPosition = dir * .75f + Vector3.back * .2f;
            lockPivot.localRotation = Quaternion.LookRotation(Vector3.forward, dir);
            Shape(lockPivot, "Coil A", PrimitiveType.Capsule, new Vector3(0f, .35f, 0f), new Vector3(.32f, .45f, .32f), new Vector3(20f, 0f, 0f), mats.serpent);
            Shape(lockPivot, "Coil B", PrimitiveType.Capsule, new Vector3(0f, .78f, .22f), new Vector3(.26f, .32f, .26f), new Vector3(60f, 0f, 0f), mats.serpent);
            Shape(lockPivot, "Snake Head", PrimitiveType.Sphere, new Vector3(0f, .95f, .48f), new Vector3(.3f, .22f, .38f), Vector3.zero, mats.serpent);
        }
        var eyes = new List<Renderer>();
        foreach (float side in new[] { -1f, 1f })
            eyes.Add(Shape(head, "Eye " + (side < 0 ? "L" : "R"), PrimitiveType.Sphere, new Vector3(side * .38f, .12f, .78f), new Vector3(.34f, .16f, .22f), new Vector3(0f, 0f, side * -12f), mats.eye).GetComponent<Renderer>());
        var eye = new GameObject("Gaze Eye").transform;
        eye.SetParent(head, false);
        eye.localPosition = new Vector3(0f, .12f, .95f);
        eye.localRotation = Quaternion.identity; // statue faces -forward, so the eye looks down the bridge
        var lightGo = new GameObject("Eye Light");
        lightGo.transform.SetParent(eye, false);
        lightGo.transform.localPosition = new Vector3(0f, 0f, .4f);
        var eyeLight = lightGo.AddComponent<Light>();
        eyeLight.type = LightType.Point; eyeLight.color = new Color(1f, .3f, .15f); eyeLight.range = 7f; eyeLight.intensity = 0f; eyeLight.shadows = LightShadows.None;

        // Gaze visuals: a band on the deck (constant width, like the gaze check) plus a faint ray from the eyes.
        var beamPivot = new GameObject("Gaze Beam Pivot").transform;
        beamPivot.SetParent(eye, false);
        const float bandLength = GazeReach;
        float deckY = DeckHeight(At(10f, 0f));
        float eyeY = eye.position.y;
        var band = GameObject.CreatePrimitive(PrimitiveType.Quad);
        band.name = "Gaze Band (deck)";
        UnityEngine.Object.DestroyImmediate(band.GetComponent<Collider>());
        band.transform.SetParent(beamPivot, false);
        band.transform.localPosition = new Vector3(0f, deckY + .04f - eyeY, bandLength * .5f);
        band.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        band.transform.localScale = new Vector3(2.2f, bandLength, 1f);
        SetupVisual(band, mats.band);
        // Ray: from the eyes down to the deck at the start of the bridge.
        float rayReach = StatueAlong + 2f;
        float drop = eyeY - (deckY + 1f);
        var ray = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ray.name = "Gaze Ray";
        UnityEngine.Object.DestroyImmediate(ray.GetComponent<Collider>());
        ray.transform.SetParent(beamPivot, false);
        float rayLength = Mathf.Sqrt(rayReach * rayReach + drop * drop);
        ray.transform.localRotation = Quaternion.Euler(Mathf.Atan2(drop, rayReach) * Mathf.Rad2Deg, 0f, 0f);
        ray.transform.localPosition = ray.transform.localRotation * new Vector3(0f, 0f, rayLength * .5f);
        ray.transform.localScale = new Vector3(2.2f, .05f, rayLength);
        SetupVisual(ray, mats.ray);

        // --- Cover pillars ---
        var cover = new GameObject("Gaze Cover").transform;
        cover.SetParent(root.transform, false);
        for (int i = 0; i < CoverSpots.Length; i++)
        {
            var spot = At(CoverSpots[i].x, CoverSpots[i].y);
            var c = new GameObject("Cover Pillar " + (i + 1)).transform;
            c.SetParent(cover, false);
            c.SetPositionAndRotation(spot, Quaternion.LookRotation(forward) * Quaternion.Euler(0f, 12f * (i % 2 == 0 ? 1 : -1), 0f));
            Block(c, "Base", new Vector3(0f, .15f, 0f), new Vector3(1.25f, .3f, 1.25f), mats.stoneDark, false);
            Block(c, "Shaft", new Vector3(0f, 1.15f, 0f), new Vector3(.95f, 2.1f, .95f), mats.stone, true);
            Shape(c, "Broken Top", PrimitiveType.Cube, new Vector3(.1f, 2.3f, 0f), new Vector3(.9f, .35f, .9f), new Vector3(8f, 20f, -14f), mats.stone);
        }

        // --- Eye crystals on stone posts (bow targets) ---
        var crystalRoot = new GameObject("Gaze Eye Crystals").transform;
        crystalRoot.SetParent(root.transform, false);
        var crystalRenderers = new List<Renderer>();
        for (int i = 0; i < CrystalSpots.Length; i++)
        {
            var spot = At(CrystalSpots[i].x, CrystalSpots[i].y);
            var post = new GameObject("Eye Crystal Post " + (i + 1)).transform;
            post.SetParent(crystalRoot, false);
            post.SetPositionAndRotation(spot, Quaternion.LookRotation(forward));
            Block(post, "Post", new Vector3(0f, 1.5f, 0f), new Vector3(.4f, 3f, .4f), mats.stone, true);
            Block(post, "Cup", new Vector3(0f, 3.05f, 0f), new Vector3(.7f, .15f, .7f), mats.stoneDark, false);
            var crystal = new GameObject("Eye Crystal " + (i + 1)).transform;
            crystal.SetParent(post, false);
            crystal.localPosition = new Vector3(0f, 3.55f, 0f);
            var gem = Shape(crystal, "Gem", PrimitiveType.Sphere, Vector3.zero, new Vector3(.5f, .72f, .5f), Vector3.zero, mats.crystal);
            // Slit pupil on the side facing the start of the bridge (the crystal "watches" the players).
            var pupil = Shape(crystal, "Pupil", PrimitiveType.Sphere, new Vector3(0f, 0f, -.2f), new Vector3(.08f, .4f, .14f), Vector3.zero, mats.pupil);
            var hit = crystal.gameObject.AddComponent<SphereCollider>();
            hit.radius = .5f;
            var target = crystal.gameObject.AddComponent<ForestGazeTarget>();
            SetTarget(target, bridge, ForestGazeTarget.TargetKind.Crystal, i);
            crystalRenderers.Add(gem.GetComponent<Renderer>());
        }

        // --- Rubble (hammer) ---
        var rubbleRoot = new GameObject("Gaze Rubble").transform;
        rubbleRoot.SetParent(root.transform, false);
        var rubbleObjects = new List<GameObject>();
        var rockMeshes = RockMeshes();
        var random = new System.Random(4242);
        for (int i = 0; i < RubbleSpots.Length; i++)
        {
            var pile = new GameObject("Rubble Pile " + (i + 1)).transform;
            pile.SetParent(rubbleRoot, false);
            pile.SetPositionAndRotation(At(RubbleSpots[i], 0f), Quaternion.LookRotation(forward));
            for (int k = 0; k < 9; k++)
            {
                float x = -DeckHalfWidth + .4f + (2f * DeckHalfWidth - .8f) * k / 8f + (float)(random.NextDouble() - .5) * .35f;
                float size = 1.15f + (float)random.NextDouble() * .5f;
                var rock = rockMeshes.Length > 0 ? new GameObject("Rock " + (k + 1)) : GameObject.CreatePrimitive(PrimitiveType.Sphere);
                rock.name = "Rock " + (k + 1);
                rock.transform.SetParent(pile, false);
                rock.transform.localPosition = new Vector3(x, size * .45f, (float)(random.NextDouble() - .5) * .5f);
                rock.transform.localRotation = Quaternion.Euler((float)random.NextDouble() * 30f, (float)random.NextDouble() * 360f, (float)random.NextDouble() * 30f);
                if (rockMeshes.Length > 0)
                {
                    var mesh = rockMeshes[k % rockMeshes.Length];
                    float meshSize = Mathf.Max(.01f, mesh.bounds.size.magnitude / 1.732f);
                    rock.transform.localScale = new Vector3(1.1f, 1.25f, 1f) * (size / meshSize);
                    rock.AddComponent<MeshFilter>().sharedMesh = mesh;
                    rock.AddComponent<MeshRenderer>().sharedMaterial = mats.rock;
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(rock.GetComponent<Collider>());
                    rock.transform.localScale = new Vector3(size * 1.2f, size * .8f, size);
                    rock.GetComponent<Renderer>().sharedMaterial = mats.rock;
                }
            }
            // A few small stones on top so the pile reads as a heap.
            for (int k = 0; k < 4; k++)
                Shape(pile, "Pebble " + (k + 1), PrimitiveType.Sphere,
                    new Vector3(-1.8f + k * 1.2f, 1.25f, (float)(random.NextDouble() - .5) * .3f), new Vector3(.6f, .45f, .55f),
                    new Vector3(0f, k * 40f, 10f), mats.rock);
            var blocker = pile.gameObject.AddComponent<BoxCollider>();
            blocker.center = new Vector3(0f, 1.1f, 0f);
            blocker.size = new Vector3(2f * DeckHalfWidth + .9f, 2.2f, 1.3f);
            var target = pile.gameObject.AddComponent<ForestGazeTarget>();
            SetTarget(target, bridge, ForestGazeTarget.TargetKind.Rubble, i);
            rubbleObjects.Add(pile.gameObject);
        }

        // --- Ambush bees: copies of the zone 1 flower bees ---
        var bees = new List<ForestFlowerBee>();
        var sourceBee = UnityEngine.Object.FindObjectsByType<ForestFlowerBee>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(b => !b.transform.IsChildOf(root.transform)).OrderBy(b => b.name).FirstOrDefault();
        if (sourceBee)
        {
            for (int i = 0; i < 3; i++)
            {
                var copy = (GameObject)UnityEngine.Object.Instantiate(sourceBee.gameObject);
                copy.name = "Gaze Bridge Bee " + (i + 1);
                Undo.RegisterCreatedObjectUndo(copy, "Gaze bridge bee");
                copy.transform.SetParent(root.transform, true);
                copy.transform.position = beeLaunch.position + right * (i - 1) * .9f;
                bees.Add(copy.GetComponent<ForestFlowerBee>());
            }
        }
        else Debug.LogWarning("Gaze bridge: no ForestFlowerBee found to copy; the ambush is skipped.");

        // --- Wire the controller ---
        var so = new SerializedObject(bridge);
        so.FindProperty("start").objectReferenceValue = start;
        so.FindProperty("finishLine").objectReferenceValue = finish;
        so.FindProperty("returnPoint").objectReferenceValue = back;
        so.FindProperty("eye").objectReferenceValue = eye;
        so.FindProperty("beamPivot").objectReferenceValue = beamPivot;
        so.FindProperty("beamLength").floatValue = GazeReach;
        SetArray(so.FindProperty("beams"), new UnityEngine.Object[] { band.GetComponent<Renderer>(), ray.GetComponent<Renderer>() });
        SetArray(so.FindProperty("eyeRenderers"), eyes.Cast<UnityEngine.Object>().ToArray());
        so.FindProperty("eyeLight").objectReferenceValue = eyeLight;
        SetArray(so.FindProperty("statueColliders"), statueColliders.Cast<UnityEngine.Object>().ToArray());
        SetArray(so.FindProperty("crystals"), crystalRenderers.Cast<UnityEngine.Object>().ToArray());
        SetArray(so.FindProperty("rubble"), rubbleObjects.Cast<UnityEngine.Object>().ToArray());
        SetArray(so.FindProperty("bees"), bees.Cast<UnityEngine.Object>().ToArray());
        so.FindProperty("beeLaunch").objectReferenceValue = beeLaunch;
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(scene);
        // The bee copies carry the source bee's network id. Save once so they get their own scene ids,
        // then let NetworkObject regenerate the hash and save again.
        if (bees.Count > 0 && EditorSceneManager.SaveScene(scene))
        {
            var validate = typeof(NetworkObject).GetMethod("OnValidate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            foreach (var bee in bees)
            {
                var networkObject = bee.GetComponent<NetworkObject>();
                validate?.Invoke(networkObject, null);
                EditorUtility.SetDirty(networkObject);
            }
            EditorSceneManager.SaveScene(scene);
        }
        Debug.Log($"Gaze bridge built: statue at s={StatueAlong}, {CoverSpots.Length} cover pillars, {CrystalSpots.Length} eye crystals, {RubbleSpots.Length} rubble piles, {bees.Count} bees. Scene saved.");
    }

    // ---------- helpers ----------

    static Vector3 At(float along, float lateral)
    {
        Vector3 p = origin + forward * along + right * lateral;
        p.y = DeckHeight(p);
        return p;
    }

    static float DeckHeight(Vector3 p)
    {
        if (Physics.Raycast(new Vector3(p.x, origin.y + 8f, p.z), Vector3.down, out RaycastHit hit, 20f, ~0, QueryTriggerInteraction.Ignore)
            && hit.collider.name.StartsWith("COL_"))
            return hit.point.y;
        return origin.y;
    }

    static Transform Marker(Transform parent, string name, Vector3 position, Vector3 facing)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.SetPositionAndRotation(position, Quaternion.LookRotation(facing));
        return t;
    }

    static Transform Block(Transform parent, string name, Vector3 localPosition, Vector3 size, Material material, bool collider)
    {
        var t = Shape(parent, name, PrimitiveType.Cube, localPosition, size, Vector3.zero, material);
        if (collider) t.gameObject.AddComponent<BoxCollider>();
        return t;
    }

    static Transform Shape(Transform parent, string name, PrimitiveType type, Vector3 localPosition, Vector3 scale, Vector3 euler, Material material)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localRotation = Quaternion.Euler(euler);
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = material;
        return go.transform;
    }

    static void SetupVisual(GameObject go, Material material)
    {
        var r = go.GetComponent<Renderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.enabled = false;
    }

    static void SetTarget(ForestGazeTarget target, ForestGazeBridge bridge, ForestGazeTarget.TargetKind kind, int index)
    {
        var so = new SerializedObject(target);
        so.FindProperty("bridge").objectReferenceValue = bridge;
        so.FindProperty("kind").enumValueIndex = (int)kind;
        so.FindProperty("index").intValue = index;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void SetArray(SerializedProperty property, UnityEngine.Object[] values)
    {
        property.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }

    static Transform Find(string name) =>
        UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(t => t.name == name);

    static Mesh[] RockMeshes()
    {
        var meshes = new List<Mesh>();
        foreach (var f in UnityEngine.Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var m = f.sharedMesh;
            if (m && m.name.StartsWith("EN14_Authored_Rock") && !meshes.Contains(m)) meshes.Add(m);
            if (meshes.Count >= 6) break;
        }
        return meshes.OrderBy(m => m.name).ToArray();
    }

    struct Mats { public Material stone, stoneDark, medusa, medusaDark, serpent, eye, band, ray, crystal, pupil, rock; }

    static Mats Materials()
    {
        if (!AssetDatabase.IsValidFolder(MaterialFolder))
        {
            Directory.CreateDirectory(MaterialFolder);
            AssetDatabase.Refresh();
        }
        Material Existing(string name) => Find("BR_Arch_Rings")?.GetComponent<Renderer>()?.sharedMaterials.FirstOrDefault(m => m && m.name == name);
        Material rockMat = null;
        foreach (var r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            rockMat = r.sharedMaterials.FirstOrDefault(m => m && m.name == "M_Rock_Stylized");
            if (rockMat) break;
        }
        var mats = new Mats
        {
            stone = Existing("EN14_Sandstone_1") ?? Lit("GazeCover_Stone", new Color(.72f, .66f, .55f)),
            stoneDark = Existing("EN14_Sandstone_3") ?? Lit("GazeCover_StoneDark", new Color(.55f, .5f, .42f)),
            medusa = Lit("GazeStatue_Stone", new Color(.6f, .62f, .58f)),
            medusaDark = Lit("GazeStatue_StoneDark", new Color(.42f, .44f, .41f)),
            serpent = Lit("GazeStatue_Serpent", new Color(.33f, .45f, .32f)),
            eye = Lit("GazeStatue_Eye", new Color(.6f, .05f, .02f), new Color(1f, .15f, .05f) * 1.5f),
            band = Lit("GazeBeam_Band", new Color(1f, .25f, .12f, .38f), new Color(1f, .2f, .08f) * 1.2f, true),
            ray = Lit("GazeBeam_Ray", new Color(1f, .35f, .2f, .16f), new Color(1f, .25f, .1f) * .8f, true),
            crystal = Lit("GazeCrystal_Gem", new Color(.3f, .85f, .95f, 1f), new Color(.2f, .8f, .95f) * 1.2f),
            pupil = Lit("GazeCrystal_Pupil", new Color(.06f, .08f, .1f)),
            rock = rockMat ?? Lit("GazeRubble_Rock", new Color(.5f, .45f, .38f)),
        };
        return mats;
    }

    static Material Lit(string name, Color color, Color? emission = null, bool transparent = false)
    {
        string path = MaterialFolder + "/" + name + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!mat)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetColor("_BaseColor", color);
        mat.SetFloat("_Smoothness", .25f);
        if (emission.HasValue)
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emission.Value);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        if (transparent)
        {
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetFloat("_Cull", 0f);
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent;
        }
        EditorUtility.SetDirty(mat);
        return mat;
    }
}
