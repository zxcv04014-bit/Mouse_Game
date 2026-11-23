using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Adds MouseWeaponHolster to the player prefab and places each weapon on the back.
// Placements are described in character space (x = right, y = up, z = forward) on the idle pose,
// then stored relative to the back bone so they follow the torso while running.
public static class SetupMouseWeaponHolster
{
    const string PrefabPath = "Assets/Prefabs/NetworkMouse.prefab";
    const string IdleClip = "Assets/Animations/MouseIdle_NoStretch.anim";
    const string BackBoneName = "spine.003";

    public struct Placement
    {
        public Vector3 center;    // where the weapon's middle sits
        public Vector3 along;     // grip -> far end (blade tip, hammer head); for the bow, tip to tip
        public Vector3 facing;    // direction the weapon's flat side faces (away from the back)
        public bool keepAngle;    // limit tilting: follow the back's slope only by `bend`
        public float bend;        // with keepAngle: 0 = stay parallel to the back, 1 = follow its slope fully
        public bool boxAxes;      // use the mesh's bounding-box axes (curved bow) instead of principal axes
    }

    // Sword: hilt above the right shoulder, blade across the back down to the left hip, under the shield.
    public static Placement Sword = new Placement { center = new Vector3(-.02f, .8f, -.36f), along = new Vector3(-.85f, -1f, 0f), facing = Vector3.back, keepAngle = true, bend = .6f };
    // Shield: flat on the back over the sword, handle against the body.
    public static Placement Shield = new Placement { center = new Vector3(0f, .76f, -.47f), along = Vector3.up, facing = Vector3.back, keepAngle = true, bend = .6f };
    // Hammer: head up over the left shoulder (the measured far end of this mesh is the handle).
    public static Placement Hammer = new Placement { center = new Vector3(0f, .9f, -.36f), along = new Vector3(.5f, -1f, -.1f), facing = new Vector3(0f, -.15f, -1f) };
    // Bow: crossing the quiver diagonally.
    public static Placement Bow = new Placement { center = new Vector3(.02f, .95f, -.4f), along = new Vector3(-.45f, 1f, .1f), facing = new Vector3(0f, -.15f, -1f), boxAxes = true };

    [MenuItem("Tools/Mouse/Setup Weapon Holster (Back)")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play mode first.");
        var root = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            var player = root.GetComponent<NetworkMousePlayer>();
            var holster = root.GetComponent<MouseWeaponHolster>() ?? root.AddComponent<MouseWeaponHolster>();
            var so = new SerializedObject(holster);
            var playerSo = new SerializedObject(player);
            var bowSo = new SerializedObject(root.GetComponent<MouseBowCombat>());
            Transform back = root.GetComponentsInChildren<Transform>(true).First(t => t.name == BackBoneName);
            Transform swordSource = (Transform)playerSo.FindProperty("weaponSocket").objectReferenceValue;
            Transform shieldSource = (Transform)playerSo.FindProperty("shieldSocket").objectReferenceValue;
            Transform hammerSource = (Transform)playerSo.FindProperty("hammerSocket").objectReferenceValue;
            var bowRenderer = (Component)bowSo.FindProperty("bowVisual").objectReferenceValue;
            so.FindProperty("player").objectReferenceValue = player;
            so.FindProperty("backBone").objectReferenceValue = back;

            // Measure on the idle pose in a throwaway instance so the prefab's bind pose is untouched.
            var preview = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            try
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath), preview);
                AssetDatabase.LoadAssetAtPath<AnimationClip>(IdleClip).SampleAnimation(instance.GetComponentInChildren<Animator>(true).gameObject, 0f);
                Transform Find(Transform t) => t ? instance.GetComponentsInChildren<Transform>(true).First(x => x.name == t.name) : null;
                var character = instance.transform;
                // The sword goes on first and the shield rests on top of it; the bow rests on the quiver.
                var body = new BackSurface(character);
                body.AddBody(instance.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "Mouse_Body"));
                var sword = Write(so.FindProperty("sword"), swordSource, Find(swordSource), character, Find(back), Sword, false, body);
                body.AddRenderers(sword);
                Write(so.FindProperty("shield"), shieldSource, Find(shieldSource), character, Find(back), Shield, true, body);
                var bare = new BackSurface(character);
                bare.AddBody(instance.GetComponentsInChildren<SkinnedMeshRenderer>(true).First(r => r.name == "Mouse_Body"));
                Write(so.FindProperty("hammer"), hammerSource, Find(hammerSource), character, Find(back), Hammer, false, bare);
                var quiver = instance.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "BowQuiver");
                if (quiver) bare.AddRenderers(quiver.gameObject);
                Write(so.FindProperty("bow"), bowRenderer.transform, Find(bowRenderer.transform), character, Find(back), Bow, false, bare);
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(preview); }
            so.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        Debug.Log("Mouse weapon holster: sword+shield, hammer and bow placed on the back.");
    }

    // Gap kept between a holstered weapon and whatever it rests on (meters).
    public static float Clearance = .012f;

    static GameObject Write(SerializedProperty slot, Transform prefabSource, Transform source, Transform character, Transform back, Placement place, bool handleTowardBody, BackSurface surface)
    {
        slot.FindPropertyRelative("source").objectReferenceValue = prefabSource;
        if (!source) return null;
        // Bounds of every visual piece, in the source root's local space.
        var bounds = new Bounds(); bool any = false; Vector3 handle = Vector3.zero;
        var samples = new System.Collections.Generic.List<Vector3>();
        foreach (var r in source.GetComponentsInChildren<Renderer>(true))
        {
            Mesh mesh = r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
            if (!mesh) continue;
            var m = source.worldToLocalMatrix * r.transform.localToWorldMatrix;
            var verts = mesh.vertices;
            for (int i = 0; i < verts.Length; i += Mathf.Max(1, verts.Length / 2000)) samples.Add(m.MultiplyPoint3x4(verts[i]));
            var b = mesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                if (!any) { bounds = new Bounds(corner, Vector3.zero); any = true; } else bounds.Encapsulate(corner);
            }
            if (r.name.Contains("Handle")) handle = m.MultiplyPoint3x4(b.center);
        }
        Vector3 scale = source.lossyScale;
        Vector3 size = Vector3.Scale(bounds.size, scale);
        // Principal axes of the actual geometry: the blade or handle need not follow the mesh's local axes.
        var scaled = samples.Select(p => Vector3.Scale(p, scale)).ToList();
        Vector3 along, face;
        if (place.boxAxes)
        {
            Vector3 box = size;
            int longAxis = box.x >= box.y && box.x >= box.z ? 0 : box.y >= box.z ? 1 : 2;
            int thinAxis = box.x <= box.y && box.x <= box.z ? 0 : box.y <= box.z ? 1 : 2;
            if (thinAxis == longAxis) thinAxis = (longAxis + 1) % 3;
            along = Vector3.zero; along[longAxis] = 1f;
            face = Vector3.zero; face[thinAxis] = 1f;
        }
        else PrincipalAxes(scaled, out along, out face);
        Vector3 mean = scaled.Aggregate(Vector3.zero, (a, b) => a + b) / Mathf.Max(1, scaled.Count);
        // The grip sits at the source origin, so the far end is on the side of the centre.
        if (Vector3.Dot(place.boxAxes ? Vector3.Scale(bounds.center, scale) : mean, along) < 0f) along = -along;
        // A shield's handle side must point toward the body (opposite the facing).
        if (handleTowardBody && Vector3.Dot(Vector3.Scale(handle, scale) - mean, face) > 0f) face = -face;
        along = new Vector3(along.x / scale.x, along.y / scale.y, along.z / scale.z).normalized;
        face = new Vector3(face.x / scale.x, face.y / scale.y, face.z / scale.z).normalized;
        Quaternion local = Quaternion.LookRotation(along, face);
        Quaternion target = Quaternion.LookRotation(place.along.normalized, place.facing.normalized);
        Quaternion worldRotation = character.rotation * target * Quaternion.Inverse(local);
        Vector3 worldCenter = character.TransformPoint(place.center);
        Vector3 worldOrigin = worldCenter - worldRotation * Vector3.Scale(bounds.center, scale);
        // Press the weapon onto the surface behind it: both ends rest at Clearance from the body (or the item below).
        var copy = MouseWeaponHolster.CreateCopy(source, back, Vector3.zero, Vector3.zero);
        copy.transform.SetPositionAndRotation(worldOrigin, worldRotation);
        Vector3 alongWorld = character.TransformDirection(place.along.normalized);
        if (place.keepAngle)
        {
            // Blend between "parallel to the back" and "following the back's slope", then slide it in.
            for (int pass = 0; pass < 6; pass++) surface.Fit(copy, alongWorld, 1f);
            Quaternion follow = copy.transform.rotation;
            copy.transform.SetPositionAndRotation(worldOrigin, worldRotation);
            var pivot = copy.transform.TransformPoint(bounds.center);
            Quaternion blended = Quaternion.Slerp(worldRotation, follow, place.bend);
            copy.transform.SetPositionAndRotation(pivot - blended * Vector3.Scale(bounds.center, scale), blended);
            for (int pass = 0; pass < 6; pass++) surface.Fit(copy, alongWorld, 0f);
        }
        else for (int pass = 0; pass < 6; pass++) surface.Fit(copy, alongWorld, 1f);
        worldOrigin = copy.transform.position;
        worldRotation = copy.transform.rotation;
        Vector3 boneLocal = Vector3.Scale(back.InverseTransformPoint(worldOrigin), back.lossyScale);
        slot.FindPropertyRelative("localPosition").vector3Value = boneLocal;
        slot.FindPropertyRelative("localEuler").vector3Value = (Quaternion.Inverse(back.rotation) * worldRotation).eulerAngles;
        return copy;
    }

    // Largest (along) and smallest (face normal) principal directions of a point cloud.
    static void PrincipalAxes(System.Collections.Generic.List<Vector3> points, out Vector3 major, out Vector3 minor)
    {
        Vector3 mean = points.Aggregate(Vector3.zero, (a, b) => a + b) / Mathf.Max(1, points.Count);
        var c = new float[3, 3];
        foreach (var p in points)
        {
            var d = p - mean;
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) c[i, j] += d[i] * d[j];
        }
        Vector3 Mul(Vector3 v) => new Vector3(c[0, 0] * v.x + c[0, 1] * v.y + c[0, 2] * v.z, c[1, 0] * v.x + c[1, 1] * v.y + c[1, 2] * v.z, c[2, 0] * v.x + c[2, 1] * v.y + c[2, 2] * v.z);
        Vector3 Power(Vector3 v, Func<Vector3, Vector3> op) { for (int k = 0; k < 64; k++) v = op(v).normalized; return v; }
        major = Power(new Vector3(.57f, .58f, .59f), Mul);
        float lambda = Vector3.Dot(major, Mul(major));
        var m1 = major;
        Vector3 second = Power(Vector3.Cross(major, Vector3.up).sqrMagnitude > .01f ? Vector3.Cross(major, Vector3.up) : Vector3.Cross(major, Vector3.right),
            v => { var r = Mul(v) - lambda * Vector3.Dot(m1, v) * m1; return r - Vector3.Dot(r, m1) * m1; });
        minor = Vector3.Cross(major, second).normalized;
    }

    // Height map of the character's back: for each (x, y) cell in character space, the furthest-back z.
    sealed class BackSurface
    {
        const float Cell = .03f;
        readonly Transform character;
        readonly System.Collections.Generic.Dictionary<Vector2Int, float> back = new System.Collections.Generic.Dictionary<Vector2Int, float>();
        public BackSurface(Transform character) { this.character = character; }
        Vector2Int Key(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.y / Cell));
        void Add(Vector3 world)
        {
            var p = character.InverseTransformPoint(world);
            var k = Key(p);
            back[k] = back.TryGetValue(k, out float z) ? Mathf.Min(z, p.z) : p.z;
        }
        public void AddBody(SkinnedMeshRenderer body)
        {
            var mesh = new Mesh();
            body.BakeMesh(mesh, false);
            var weights = body.sharedMesh.boneWeights;
            var bones = body.bones;
            var vertices = mesh.vertices;
            var m = Matrix4x4.TRS(body.transform.position, body.transform.rotation, Vector3.one);
            for (int i = 0; i < vertices.Length; i++)
            {
                // The tail hangs behind the body; weapons must not rest on it.
                if (i < weights.Length && bones[weights[i].boneIndex0] && bones[weights[i].boneIndex0].name.StartsWith("tail")) continue;
                Add(m.MultiplyPoint3x4(vertices[i]));
            }
        }
        public void AddRenderers(GameObject root)
        {
            foreach (var point in Points(root)) Add(point);
        }
        static System.Collections.Generic.IEnumerable<Vector3> Points(GameObject root)
        {
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.sharedMesh) continue;
                var v = filter.sharedMesh.vertices;
                int step = Mathf.Max(1, v.Length / 1500);
                for (int i = 0; i < v.Length; i += step) yield return filter.transform.TransformPoint(v[i]);
            }
        }
        float? Surface(Vector3 p)
        {
            var k = Key(p); float? best = null;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (back.TryGetValue(new Vector2Int(k.x + dx, k.y + dy), out float z)) best = best.HasValue ? Mathf.Min(best.Value, z) : z;
            return best;
        }
        // Moves and tilts the copy so the closest points near each end sit Clearance behind the surface.
        public void Fit(GameObject copy, Vector3 alongWorld, float bend)
        {
            var points = Points(copy).Select(w => character.InverseTransformPoint(w)).ToArray();
            Vector3 along = character.InverseTransformDirection(alongWorld);
            float lo = points.Min(p => Vector3.Dot(p, along)), hi = points.Max(p => Vector3.Dot(p, along));
            float gapA = float.MaxValue, gapB = float.MaxValue;
            Vector3 endA = Vector3.zero, endB = Vector3.zero; int countA = 0, countB = 0;
            foreach (var p in points)
            {
                float t = (Vector3.Dot(p, along) - lo) / Mathf.Max(1e-4f, hi - lo);
                float? s = Surface(p);
                if (t < .4f) { endA += p; countA++; if (s.HasValue) gapA = Mathf.Min(gapA, s.Value - p.z); }
                if (t > .6f) { endB += p; countB++; if (s.HasValue) gapB = Mathf.Min(gapB, s.Value - p.z); }
            }
            if (countA == 0 || countB == 0) return;
            endA /= countA; endB /= countB;
            if (gapA == float.MaxValue) gapA = gapB;
            if (gapB == float.MaxValue) gapB = gapA;
            if (gapA == float.MaxValue) return;
            float closest = Mathf.Min(gapA, gapB);
            gapA = Mathf.Lerp(closest, gapA, bend);
            gapB = Mathf.Lerp(closest, gapB, bend);
            Vector3 moveA = Vector3.forward * (gapA - Clearance), moveB = Vector3.forward * (gapB - Clearance);
            Quaternion turn = Quaternion.FromToRotation(endB - endA, (endB + moveB) - (endA + moveA));
            Vector3 pivot = character.TransformPoint(endA);
            Quaternion worldTurn = character.rotation * turn * Quaternion.Inverse(character.rotation);
            var t2 = copy.transform;
            t2.SetPositionAndRotation(character.TransformPoint(endA + moveA) + worldTurn * (t2.position - pivot), worldTurn * t2.rotation);
        }
    }
}
