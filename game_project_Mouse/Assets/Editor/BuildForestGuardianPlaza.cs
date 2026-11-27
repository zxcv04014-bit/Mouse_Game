using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ForestTemple;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Battle bridge plaza (ForestTemple): widens the middle of the battle bridge into a round plaza around medallion 2
// and builds the stone guardian fight (ForestGuardianArena + ForestStoneGuardian).
// - Removes the earlier gaze bridge setup from the scene (its scripts and menu stay).
// - Cuts the bridge railings/curbs/torch colliders where the plaza opens out. The FBX is not modified:
//   cut copies of those meshes are saved under ForestTemple/Models/Generated and swapped in.
// Running it again rebuilds everything from the original FBX meshes.
public static class BuildForestGuardianPlaza
{
    const string RootName = "Forest Guardian Plaza";
    const string MaterialFolder = "Assets/ForestTemple/Materials/GuardianPlaza";
    const string MeshFolder = "Assets/ForestTemple/Models/Generated";
    const string BridgeFbx = "Assets/ForestTemple/Models/ForestTemple_BattleBridge.fbx";
    const float Radius = 10f;         // walkable plaza radius (m): 20 m across
    const float OpeningAlong = 9.8f;  // bridge railings are removed within this distance of the centre (along the bridge)
    const float OpeningLateral = 2.2f; // ...and only on the railing sides (|lateral| above this)
    static readonly string[] CutRenderers = { "BR_Rail_Metal", "BR_Rail_Posts", "BR_Rail_Wood", "BR_Curbs" };
    static readonly string[] CutColliders = { "COL_BR_Railings", "COL_BR_Props" };

    static Vector3 center, forward, right;
    static float deckY;

    [MenuItem("Tools/Forest Temple/Build Guardian Plaza (Battle Bridge)")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play mode first.");
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.name != "ForestTemple") throw new InvalidOperationException("Open ForestTemple first.");
        Transform m1 = Find("BR_Medallion_1"), m2 = Find("BR_Medallion_2");
        if (!m1 || !m2) throw new InvalidOperationException("BR_Medallion_1/2 not found.");
        center = m2.position;
        deckY = m2.position.y;
        forward = Vector3.ProjectOnPlane(m2.position - m1.position, Vector3.up).normalized;
        right = Vector3.Cross(Vector3.up, forward);

        // The plaza replaces the gaze bridge.
        var gaze = GameObject.Find("Forest Gaze Bridge");
        if (gaze) Undo.DestroyObjectImmediate(gaze);
        var old = GameObject.Find(RootName);
        if (old) Undo.DestroyObjectImmediate(old);

        var mats = Materials();
        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Guardian plaza");
        root.transform.SetPositionAndRotation(center, Quaternion.LookRotation(forward));
        root.AddComponent<NetworkObject>();
        var arena = root.AddComponent<ForestGuardianArena>();
        var centerMarker = new GameObject("Plaza Centre").transform;
        centerMarker.SetParent(root.transform, false);

        OpenBridgeSides(root.transform);
        BuildFloor(root.transform, mats);
        BuildRing(root.transform, mats);
        var seals = BuildSeals(root.transform, mats);
        BuildCover(root.transform, mats);

        // Guardians: two on the sides (wave 1), the big one on the temple side (wave 2). Angles from the temple direction.
        var waveOne = new[]
        {
            Guardian(root.transform, centerMarker, "Stone Guardian 1", 60f, 7f, 1f, 6, 2, 1, mats),
            Guardian(root.transform, centerMarker, "Stone Guardian 2", -60f, 7f, 1f, 6, 2, 1, mats),
        };
        var waveTwo = new[] { Guardian(root.transform, centerMarker, "Stone Guardian Big", 0f, 6.5f, 1.45f, 12, 3, 3, mats) };

        var so = new SerializedObject(arena);
        so.FindProperty("center").objectReferenceValue = centerMarker;
        so.FindProperty("radius").floatValue = Radius;
        SetArray(so.FindProperty("seals"), seals.Cast<UnityEngine.Object>().ToArray());
        SetArray(so.FindProperty("waveOne"), waveOne.Cast<UnityEngine.Object>().ToArray());
        SetArray(so.FindProperty("waveTwo"), waveTwo.Cast<UnityEngine.Object>().ToArray());
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("Guardian plaza built and scene saved: plaza r=" + Radius + "m around BR_Medallion_2, 2 + 1 stone guardians.");
    }

    // ---------- Bridge sides ----------

    static void OpenBridgeSides(Transform root)
    {
        if (!AssetDatabase.IsValidFolder(MeshFolder)) { Directory.CreateDirectory(MeshFolder); AssetDatabase.Refresh(); }
        var originals = AssetDatabase.LoadAllAssetsAtPath(BridgeFbx).OfType<Mesh>().ToDictionary(m => m.name, m => m);
        foreach (string name in CutRenderers)
        {
            var go = Find(name)?.gameObject;
            var filter = go ? go.GetComponent<MeshFilter>() : null;
            if (!filter) { Debug.LogWarning("Guardian plaza: " + name + " not found."); continue; }
            var source = OriginalMesh(filter.sharedMesh, originals);
            Undo.RecordObject(filter, "Plaza cut");
            filter.sharedMesh = CutMesh(source, go.transform, name);
        }
        foreach (string name in CutColliders)
        {
            var go = Find(name)?.gameObject;
            var col = go ? go.GetComponent<MeshCollider>() : null;
            if (!col) { Debug.LogWarning("Guardian plaza: " + name + " collider not found."); continue; }
            var source = OriginalMesh(col.sharedMesh, originals);
            Undo.RecordObject(col, "Plaza cut");
            col.sharedMesh = CutMesh(source, go.transform, name);
        }
        // Torches and hanging ivy along the removed railings.
        var bridge = Find("ForestTemple_BattleBridge");
        foreach (Transform child in bridge)
        {
            if (!(child.name.StartsWith("BR_Torch") || child.name.StartsWith("BR_Ivy_Hang") || child.name.StartsWith("BR_Ivy_Mat"))) continue;
            var r = child.GetComponentInChildren<Renderer>(true);
            Vector3 p = r ? r.bounds.center : child.position;
            if (InOpening(p, .8f) && child.gameObject.activeSelf)
            {
                Undo.RecordObject(child.gameObject, "Plaza hide");
                child.gameObject.SetActive(false);
            }
        }
    }

    static Mesh OriginalMesh(Mesh current, Dictionary<string, Mesh> originals)
    {
        if (!current) return null;
        string name = current.name.Replace("_PlazaCut", "");
        return originals.TryGetValue(name, out var m) ? m : current;
    }

    static bool InOpening(Vector3 world, float margin = 0f)
    {
        Vector3 d = world - center;
        float along = Vector3.Dot(d, forward), lat = Mathf.Abs(Vector3.Dot(d, right));
        return Mathf.Abs(along) < OpeningAlong + margin && lat > OpeningLateral && lat < Radius + 1f && world.y > deckY - 1.2f;
    }

    static Mesh CutMesh(Mesh source, Transform owner, string label)
    {
        using var data = Mesh.AcquireReadOnlyMeshData(source);
        var md = data[0];
        var vertices = new NativeArray<Vector3>(md.vertexCount, Allocator.Temp);
        md.GetVertices(vertices);
        var normals = new NativeArray<Vector3>(md.vertexCount, Allocator.Temp);
        bool hasNormals = md.HasVertexAttribute(VertexAttribute.Normal);
        if (hasNormals) md.GetNormals(normals);
        var uvs = new NativeArray<Vector2>(md.vertexCount, Allocator.Temp);
        bool hasUv = md.HasVertexAttribute(VertexAttribute.TexCoord0);
        if (hasUv) md.GetUVs(0, uvs);
        var mesh = new Mesh { name = source.name + "_PlazaCut", indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(vertices);
        if (hasNormals) mesh.SetNormals(normals);
        if (hasUv) mesh.SetUVs(0, uvs);
        mesh.subMeshCount = md.subMeshCount;
        int removed = 0;
        for (int s = 0; s < md.subMeshCount; s++)
        {
            var indices = new NativeArray<int>(md.GetSubMesh(s).indexCount, Allocator.Temp);
            md.GetIndices(indices, s);
            var kept = new List<int>(indices.Length);
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                Vector3 c = owner.TransformPoint((vertices[indices[i]] + vertices[indices[i + 1]] + vertices[indices[i + 2]]) / 3f);
                if (InOpening(c)) { removed++; continue; }
                kept.Add(indices[i]); kept.Add(indices[i + 1]); kept.Add(indices[i + 2]);
            }
            mesh.SetTriangles(kept, s);
            indices.Dispose();
        }
        vertices.Dispose(); normals.Dispose(); uvs.Dispose();
        mesh.RecalculateBounds();
        if (!hasNormals) mesh.RecalculateNormals();
        string path = MeshFolder + "/" + mesh.name + ".asset";
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(mesh, path);
        Debug.Log($"Guardian plaza: {label} -> removed {removed} triangles.");
        return mesh;
    }

    // ---------- Plaza ----------

    static void BuildFloor(Transform root, Mats mats)
    {
        // Walkable disc: top a hair below the bridge paving so the paving strip shows through where they overlap.
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        floor.name = "Plaza Floor";
        UnityEngine.Object.DestroyImmediate(floor.GetComponent<Collider>());
        floor.transform.SetParent(root, false);
        floor.transform.position = center + Vector3.down * (.35f + .015f);
        floor.transform.localScale = new Vector3(2f * Radius + .6f, .35f, 2f * Radius + .6f);
        floor.GetComponent<Renderer>().sharedMaterial = mats.floor;
        floor.AddComponent<MeshCollider>().sharedMesh = floor.GetComponent<MeshFilter>().sharedMesh;
        // Inlaid ring and the rim below the floor.
        var inlay = Shape(root, "Plaza Inlay Ring", PrimitiveType.Cylinder, Vector3.zero, Vector3.one, Vector3.zero, mats.inlay);
        inlay.position = center + Vector3.down * .01f;
        inlay.localScale = new Vector3(15.6f, .005f, 15.6f);
        var inlayInner = Shape(root, "Plaza Inlay Inner", PrimitiveType.Cylinder, Vector3.zero, Vector3.one, Vector3.zero, mats.floor);
        inlayInner.position = center + Vector3.down * .005f;
        inlayInner.localScale = new Vector3(15.1f, .006f, 15.1f);
        var rim = Shape(root, "Plaza Rim", PrimitiveType.Cylinder, Vector3.zero, Vector3.one, Vector3.zero, mats.stoneDark);
        rim.position = center + Vector3.down * 1.1f;
        rim.localScale = new Vector3(2f * Radius + 1.2f, .4f, 2f * Radius + 1.2f);
        // Corbels under the rim on the open sides.
        for (int i = 0; i < 14; i++)
        {
            float a = -66f + i * (132f / 13f);
            foreach (float side in new[] { 1f, -1f })
            {
                Vector3 dir = Quaternion.AngleAxis(90f * side + a * .0f + (a), Vector3.up) * forward;
                dir = Quaternion.AngleAxis(side > 0 ? 90f + a : -90f + a, Vector3.up) * forward;
                var corbel = Shape(root, "Plaza Corbel", PrimitiveType.Cube, Vector3.zero, Vector3.one, Vector3.zero, mats.stoneDark);
                corbel.position = center + dir * (Radius - .2f) + Vector3.down * 2.1f;
                corbel.rotation = Quaternion.LookRotation(dir);
                corbel.localScale = new Vector3(.7f, 1.8f, 1.4f);
            }
        }
    }

    static void BuildRing(Transform root, Mats mats)
    {
        var ring = new GameObject("Plaza Railing").transform;
        ring.SetParent(root, false);
        const int segments = 52;
        float wallRadius = Radius + .15f;
        for (int i = 0; i < segments; i++)
        {
            float a = (i + .5f) * 360f / segments;
            Vector3 dir = Quaternion.AngleAxis(a, Vector3.up) * forward;
            Vector3 p = center + dir * wallRadius;
            if (Mathf.Abs(Vector3.Dot(p - center, right)) < 3.9f) continue; // bridge openings
            float length = 2f * Mathf.PI * wallRadius / segments + .05f;
            var wall = Shape(ring, "Plaza Wall " + i, PrimitiveType.Cube, Vector3.zero, Vector3.one, Vector3.zero, mats.stone);
            wall.position = p + Vector3.up * .45f;
            wall.rotation = Quaternion.LookRotation(Vector3.Cross(dir, Vector3.up));
            wall.localScale = new Vector3(.45f, .9f, length);
            var cap = Shape(ring, "Plaza Wall Cap " + i, PrimitiveType.Cube, Vector3.zero, Vector3.one, Vector3.zero, mats.stoneDark);
            cap.position = p + Vector3.up * .95f;
            cap.rotation = wall.rotation;
            cap.localScale = new Vector3(.6f, .12f, length);
            // Invisible tall blocker so mice cannot hop over the low wall into the water.
            var block = new GameObject("Plaza Wall Blocker " + i).transform;
            block.SetParent(ring, false);
            block.SetPositionAndRotation(p + Vector3.up * 1.5f, wall.rotation);
            block.gameObject.AddComponent<BoxCollider>().size = new Vector3(.5f, 3f, length);
            if (i % 3 == 0)
            {
                var post = Shape(ring, "Plaza Post " + i, PrimitiveType.Cube, Vector3.zero, Vector3.one, Vector3.zero, mats.stoneDark);
                post.position = p + Vector3.up * .7f;
                post.rotation = wall.rotation;
                post.localScale = new Vector3(.7f, 1.4f, .7f);
            }
        }
        // Six torches around the ring (copies of a bridge torch).
        var source = Find("ForestTemple_BattleBridge").Cast<Transform>().FirstOrDefault(t => t.name.StartsWith("BR_Torch"));
        if (!source) return;
        Vector3 sourcePivotToBase = Vector3.zero;
        foreach (float a in new[] { 35f, 70f, 110f, 145f, 215f, 250f, 290f, 325f })
        {
            Vector3 dir = Quaternion.AngleAxis(a, Vector3.up) * forward;
            var copy = (GameObject)UnityEngine.Object.Instantiate(source.gameObject);
            copy.name = "Plaza Torch";
            copy.SetActive(true);
            copy.transform.SetParent(ring, true);
            // Torch meshes are modelled in world space around the bridge origin; move by bounds.
            var r = copy.GetComponentInChildren<Renderer>();
            Vector3 baseNow = r ? new Vector3(r.bounds.center.x, r.bounds.min.y, r.bounds.center.z) : copy.transform.position;
            Vector3 target = center + dir * (Radius + .15f);
            target.y = deckY;
            copy.transform.position += target - baseNow;
            foreach (var c in copy.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(c);
        }
    }

    static GameObject[] BuildSeals(Transform root, Mats mats)
    {
        var seals = new List<GameObject>();
        foreach (float side in new[] { -1f, 1f })
        {
            var seal = Shape(root, side < 0 ? "Plaza Seal (zone 4 side)" : "Plaza Seal (temple side)", PrimitiveType.Cube, Vector3.zero, Vector3.one, Vector3.zero, mats.seal);
            seal.position = center + forward * side * 9.6f + Vector3.up * 1.6f;
            seal.rotation = Quaternion.LookRotation(forward);
            seal.localScale = new Vector3(9.4f, 3.2f, .25f);
            seal.gameObject.AddComponent<BoxCollider>();
            seal.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            seal.gameObject.SetActive(false);
            seals.Add(seal.gameObject);
        }
        return seals.ToArray();
    }

    static void BuildCover(Transform root, Mats mats)
    {
        var cover = new GameObject("Plaza Cover").transform;
        cover.SetParent(root, false);
        int n = 0;
        foreach (float a in new[] { 40f, 140f, 220f, 320f, 90f, 270f })
        {
            Vector3 dir = Quaternion.AngleAxis(a, Vector3.up) * forward;
            var c = new GameObject("Broken Pillar " + (++n)).transform;
            c.SetParent(cover, false);
            c.SetPositionAndRotation(center + dir * (a % 180f == 90f ? 7.2f : 5.6f), Quaternion.LookRotation(dir) * Quaternion.Euler(0f, 15f * n, 0f));
            Shape(c, "Base", PrimitiveType.Cube, new Vector3(0f, .15f, 0f), new Vector3(1.3f, .3f, 1.3f), Vector3.zero, mats.stoneDark);
            var shaft = Shape(c, "Shaft", PrimitiveType.Cube, new Vector3(0f, 1f, 0f), new Vector3(1f, 1.8f, 1f), Vector3.zero, mats.stone);
            shaft.gameObject.AddComponent<BoxCollider>();
            Shape(c, "Broken Top", PrimitiveType.Cube, new Vector3(.1f, 2f, 0f), new Vector3(.9f, .35f, .9f), new Vector3(9f, 20f, -16f), mats.stone);
            Shape(c, "Fallen Chunk", PrimitiveType.Cube, new Vector3(.8f, .2f, .5f), new Vector3(.6f, .4f, .5f), new Vector3(0f, 35f, 12f), mats.stone);
        }
    }

    // ---------- Guardians ----------

    static ForestStoneGuardian Guardian(Transform root, Transform centerMarker, string name, float angle, float distance, float scale,
        int hearts, int armorHits, int spitCount, Mats mats)
    {
        Vector3 dir = Quaternion.AngleAxis(angle, Vector3.up) * forward;
        Vector3 home = center + dir * distance;
        // Footprint on the floor.
        var spot = Shape(root, name + " Spot", PrimitiveType.Cylinder, Vector3.zero, Vector3.one, Vector3.zero, mats.inlay);
        spot.position = home + Vector3.up * .002f;
        spot.localScale = new Vector3(1.8f * scale, .004f, 1.8f * scale);

        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        go.transform.SetPositionAndRotation(home, Quaternion.LookRotation(-dir));
        go.transform.localScale = Vector3.one * scale;
        go.AddComponent<NetworkObject>();
        var sync = go.AddComponent<NetworkTransform>();
        sync.SyncScaleX = sync.SyncScaleY = sync.SyncScaleZ = false;
        sync.SyncRotAngleX = sync.SyncRotAngleZ = false;
        var health = go.AddComponent<MouseHealth>();
        var body = go.AddComponent<Rigidbody>();
        body.isKinematic = true; body.useGravity = false;
        var capsule = go.AddComponent<CapsuleCollider>();
        capsule.center = new Vector3(0f, 1.05f, 0f); capsule.height = 2.1f; capsule.radius = .5f;
        var guardian = go.AddComponent<ForestStoneGuardian>();
        var armorProxy = go.AddComponent<ForestGuardianTarget>();

        var visual = new GameObject("Visual").transform;
        visual.SetParent(go.transform, false);
        // Serpent lower body curling behind.
        Vector3[] tail = { new Vector3(0f, .3f, -.1f), new Vector3(.25f, .22f, -.6f), new Vector3(.45f, .18f, -1.05f), new Vector3(.3f, .14f, -1.45f), new Vector3(-.05f, .12f, -1.7f) };
        for (int i = 0; i < tail.Length; i++)
        {
            float s = .75f - i * .12f;
            Shape(visual, "Tail " + (i + 1), PrimitiveType.Sphere, tail[i], new Vector3(s, s * .7f, s * 1.1f), new Vector3(0f, 20f * i, 0f), i % 2 == 0 ? mats.serpent : mats.serpentDark);
        }
        Shape(visual, "Torso", PrimitiveType.Capsule, new Vector3(0f, 1.05f, 0f), new Vector3(.85f, .6f, .65f), Vector3.zero, mats.guardStone);
        Shape(visual, "Waist", PrimitiveType.Sphere, new Vector3(0f, .55f, 0f), new Vector3(.8f, .5f, .7f), Vector3.zero, mats.serpent);
        Shape(visual, "Head", PrimitiveType.Sphere, new Vector3(0f, 1.82f, .02f), new Vector3(.58f, .56f, .6f), Vector3.zero, mats.guardStone);
        Shape(visual, "Jaw", PrimitiveType.Sphere, new Vector3(0f, 1.7f, .2f), new Vector3(.36f, .22f, .36f), Vector3.zero, mats.guardDark);
        var eyes = new List<Renderer>();
        foreach (float side in new[] { -1f, 1f })
        {
            eyes.Add(Shape(visual, "Eye " + (side < 0 ? "L" : "R"), PrimitiveType.Sphere, new Vector3(side * .13f, 1.88f, .27f), new Vector3(.1f, .07f, .06f), Vector3.zero, mats.eye).GetComponent<Renderer>());
            Shape(visual, "Arm " + (side < 0 ? "L" : "R"), PrimitiveType.Capsule, new Vector3(side * .55f, 1.05f, .1f), new Vector3(.22f, .42f, .22f), new Vector3(-25f, 0f, side * 12f), mats.guardStone);
            Shape(visual, "Fist " + (side < 0 ? "L" : "R"), PrimitiveType.Sphere, new Vector3(side * .62f, .68f, .3f), new Vector3(.26f, .26f, .26f), Vector3.zero, mats.guardDark);
        }
        // Snake locks.
        for (int i = 0; i < 6; i++)
        {
            float a = -75f + i * 30f;
            var lockPivot = new GameObject("Lock " + (i + 1)).transform;
            lockPivot.SetParent(visual, false);
            lockPivot.localPosition = new Vector3(0f, 1.9f, -.05f);
            lockPivot.localRotation = Quaternion.Euler(-35f, a, 0f);
            Shape(lockPivot, "Coil", PrimitiveType.Capsule, new Vector3(0f, .28f, -.1f), new Vector3(.1f, .2f, .1f), new Vector3(-30f, 0f, 0f), mats.serpent);
            Shape(lockPivot, "Snake", PrimitiveType.Sphere, new Vector3(0f, .48f, -.02f), new Vector3(.12f, .09f, .15f), Vector3.zero, mats.serpentDark);
        }
        // Stone armour plates (hammer).
        var armor = new List<GameObject>
        {
            Shape(visual, "Armor Chest", PrimitiveType.Cube, new Vector3(0f, 1.12f, .3f), new Vector3(.78f, .62f, .18f), new Vector3(-6f, 0f, 0f), mats.armor).gameObject,
            Shape(visual, "Armor Shoulder L", PrimitiveType.Cube, new Vector3(-.5f, 1.42f, 0f), new Vector3(.42f, .2f, .55f), new Vector3(0f, 0f, 18f), mats.armor).gameObject,
            Shape(visual, "Armor Shoulder R", PrimitiveType.Cube, new Vector3(.5f, 1.42f, 0f), new Vector3(.42f, .2f, .55f), new Vector3(0f, 0f, -18f), mats.armor).gameObject,
        };
        // Eye crystal on the back (bow weak point).
        var core = new GameObject("Back Eye Crystal").transform;
        core.SetParent(go.transform, false);
        core.localPosition = new Vector3(0f, 1.2f, -.4f);
        var coreGem = Shape(core, "Gem", PrimitiveType.Sphere, Vector3.zero, new Vector3(.3f, .38f, .22f), Vector3.zero, mats.core);
        Shape(core, "Pupil", PrimitiveType.Sphere, new Vector3(0f, 0f, -.08f), new Vector3(.06f, .26f, .1f), Vector3.zero, mats.pupil);
        var coreCollider = core.gameObject.AddComponent<SphereCollider>();
        coreCollider.radius = .28f;
        var coreProxy = core.gameObject.AddComponent<ForestGuardianTarget>();
        // Spit comes from the mouth.
        var mouth = new GameObject("Mouth").transform;
        mouth.SetParent(go.transform, false);
        mouth.localPosition = new Vector3(0f, 1.72f, .45f);

        var hs = new SerializedObject(health);
        hs.FindProperty("maximumHearts").intValue = hearts;
        hs.ApplyModifiedPropertiesWithoutUndo();
        foreach (var (proxy, kind) in new[] { (armorProxy, ForestGuardianTarget.TargetKind.Armor), (coreProxy, ForestGuardianTarget.TargetKind.WeakPoint) })
        {
            var ps = new SerializedObject(proxy);
            ps.FindProperty("guardian").objectReferenceValue = guardian;
            ps.FindProperty("kind").enumValueIndex = (int)kind;
            ps.ApplyModifiedPropertiesWithoutUndo();
        }
        var gs = new SerializedObject(guardian);
        gs.FindProperty("visual").objectReferenceValue = visual;
        SetArray(gs.FindProperty("eyes"), eyes.Cast<UnityEngine.Object>().ToArray());
        SetArray(gs.FindProperty("armorPieces"), armor.Cast<UnityEngine.Object>().ToArray());
        gs.FindProperty("weakPoint").objectReferenceValue = coreGem.GetComponent<Renderer>();
        gs.FindProperty("mouth").objectReferenceValue = mouth;
        SetArray(gs.FindProperty("bodyColliders"), new UnityEngine.Object[] { capsule, coreCollider });
        gs.FindProperty("arenaCenter").objectReferenceValue = centerMarker;
        gs.FindProperty("arenaRadius").floatValue = Radius;
        gs.FindProperty("armorHits").intValue = armorHits;
        gs.FindProperty("spitCount").intValue = spitCount;
        gs.FindProperty("spitMaterial").objectReferenceValue = mats.spit;
        if (scale > 1.2f)
        {
            gs.FindProperty("moveSpeed").floatValue = 1.3f;
            gs.FindProperty("meleeRange").floatValue = 2.4f;
            gs.FindProperty("spitInterval").floatValue = 4.4f;
            gs.FindProperty("meleeDamage").intValue = 2;
        }
        gs.ApplyModifiedPropertiesWithoutUndo();
        // Swap the primitive placeholder body for the stone guardian model (when its prefabs have been built).
        ForestTemple.EditorTools.StoneGuardianSetup.ApplyTo(guardian);
        return guardian;
    }

    // ---------- helpers ----------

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

    static void SetArray(SerializedProperty property, UnityEngine.Object[] values)
    {
        property.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }

    static Transform Find(string name) =>
        UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(t => t.name == name);

    struct Mats { public Material floor, inlay, stone, stoneDark, guardStone, guardDark, serpent, serpentDark, armor, eye, core, pupil, seal, spit; }

    static Mats Materials()
    {
        if (!AssetDatabase.IsValidFolder(MaterialFolder)) { Directory.CreateDirectory(MaterialFolder); AssetDatabase.Refresh(); }
        var paving = Find("BR_Paving_Tiles")?.GetComponent<Renderer>()?.sharedMaterials;
        var rings = Find("BR_Arch_Rings")?.GetComponent<Renderer>()?.sharedMaterials;
        Material Named(Material[] list, string n) => list?.FirstOrDefault(m => m && m.name == n);
        return new Mats
        {
            floor = paving?.FirstOrDefault(m => m) ?? Lit("Plaza_Floor", new Color(.78f, .68f, .5f)),
            inlay = Lit("Plaza_Inlay", new Color(.42f, .36f, .27f)),
            stone = Named(rings, "EN14_Sandstone_1") ?? Lit("Plaza_Stone", new Color(.72f, .66f, .55f)),
            stoneDark = Named(rings, "EN14_Sandstone_3") ?? Lit("Plaza_StoneDark", new Color(.55f, .5f, .42f)),
            guardStone = Lit("Guardian_Stone", new Color(.42f, .47f, .5f)),
            guardDark = Lit("Guardian_StoneDark", new Color(.28f, .31f, .34f)),
            serpent = Lit("Guardian_Serpent", new Color(.4f, .48f, .38f)),
            serpentDark = Lit("Guardian_SerpentDark", new Color(.3f, .37f, .29f)),
            armor = Lit("Guardian_Armor", new Color(.36f, .3f, .26f)),
            eye = Lit("Guardian_Eye", new Color(.6f, .06f, .03f), new Color(1f, .2f, .08f)),
            core = Lit("Guardian_Core", new Color(.3f, .85f, .95f), new Color(.25f, .85f, 1f)),
            pupil = Lit("Guardian_Pupil", new Color(.06f, .08f, .1f)),
            seal = Lit("Plaza_Seal", new Color(.35f, .95f, .85f, .35f), new Color(.2f, .9f, .8f) * .8f, true),
            spit = Lit("Guardian_Spit", new Color(.55f, .45f, .3f), new Color(1f, .55f, .2f) * .6f),
        };
    }

    static Material Lit(string name, Color color, Color? emission = null, bool transparent = false)
    {
        string path = MaterialFolder + "/" + name + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!mat) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, path); }
        mat.SetColor("_BaseColor", color);
        mat.SetFloat("_Smoothness", .2f);
        if (emission.HasValue)
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emission.Value);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        if (transparent)
        {
            mat.SetFloat("_Surface", 1f); mat.SetFloat("_Blend", 0f); mat.SetFloat("_Cull", 0f); mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent;
        }
        EditorUtility.SetDirty(mat);
        return mat;
    }
}
