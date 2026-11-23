using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class ReviewMouseGuard
{
    public static string RunContact()
    {
        var preview = new PreviewRenderUtility();
        try
        {
            var root = preview.InstantiatePrefabInScene(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
            var player = root.GetComponent<NetworkMousePlayer>();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(NetworkMousePlayer);
            type.GetMethod("Awake", flags).Invoke(player, null);
            type.GetField("weaponEquipped", flags).SetValue(player, true);
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == "LeftHandShieldSocket" || t.name == "RightHandWeaponSocket") t.gameObject.SetActive(true);
            var animator = root.GetComponentInChildren<Animator>();
            var controller = (AnimatorController)animator.runtimeAnimatorController;
            var body = root.GetComponentsInChildren<SkinnedMeshRenderer>().OrderByDescending(r => r.sharedMesh.vertexCount).First();
            var cap = root.GetComponentsInChildren<MeshFilter>().First(m => m.name == "BottleCapBody");
            var legBones = body.bones.Select((b, i) => new { b, i }).Where(x => x.b &&
                (x.b.name.StartsWith("thigh.") || x.b.name.StartsWith("shin.") || x.b.name.StartsWith("foot.") || x.b.name.StartsWith("toe."))).Select(x => x.i).ToArray();
            var weights = body.sharedMesh.boneWeights;
            var legVertices = Enumerable.Range(0, weights.Length).Where(i =>
                (legBones.Contains(weights[i].boneIndex0) ? weights[i].weight0 : 0f) +
                (legBones.Contains(weights[i].boneIndex1) ? weights[i].weight1 : 0f) +
                (legBones.Contains(weights[i].boneIndex2) ? weights[i].weight2 : 0f) +
                (legBones.Contains(weights[i].boneIndex3) ? weights[i].weight3 : 0f) > .5f).ToArray();
            var baked = new Mesh();
            var report = new List<string>();
            var destination = Path.GetFullPath("../ArtEdits/ShieldContactReview");
            Directory.CreateDirectory(destination);
            preview.ambientColor = new Color(.35f,.35f,.35f);
            preview.lights[0].intensity = 1.4f; preview.lights[0].transform.rotation = Quaternion.Euler(40,30,0);
            preview.lights[1].intensity = .8f;
            foreach (string state in new [] { "Idle", "Walk", "Run" })
            {
                var clip = state == "Walk" ? AssetDatabase.LoadAssetAtPath<AnimationClip>(SetupMouseLocomotionBlend.WalkClip)
                    : state == "Run" ? AssetDatabase.LoadAssetAtPath<AnimationClip>(SetupMouseLocomotionBlend.RunClip)
                    : (AnimationClip)controller.layers[0].stateMachine.states.First(s => s.state.name == state).state.motion;
                for (int phase = 0; phase < 48; phase++)
                {
                    type.GetMethod("RestoreCombatPose", flags).Invoke(player, null);
                    clip.SampleAnimation(animator.gameObject, clip.length * phase / 48f);
                    type.GetMethod("CaptureShieldBodySurface", flags).Invoke(player, null);
                    bool before = (bool)type.GetMethod("ShieldWouldOverlap", flags).Invoke(player, new object[] { 0f, 0f });
                    type.GetMethod("LateUpdate", flags).Invoke(player, null);
                    bool after = (bool)type.GetMethod("ShieldWouldOverlap", flags).Invoke(player, new object[] { 0f, 0f });
                    body.BakeMesh(baked, true);
                    int contacts = 0;
                    var vertices = baked.vertices;
                    var bounds = cap.sharedMesh.bounds;
                    foreach (int index in legVertices)
                    {
                        Vector3 point = cap.transform.InverseTransformPoint(body.transform.TransformPoint(vertices[index])) - bounds.center;
                        if (point.x * point.x / (bounds.extents.x * bounds.extents.x) + point.z * point.z / (bounds.extents.z * bounds.extents.z) <= 1f
                            && Mathf.Abs(point.y) <= bounds.extents.y) contacts++;
                    }
                    float angle = (float)type.GetField("shieldAvoidanceAngle", flags).GetValue(player);
                    report.Add(state + " " + phase + ": before=" + before + ", after=" + after + ", angle=" + angle.ToString("F2") + ", legContacts=" + contacts);
                    if (phase == 12 || phase == 36)
                        for (int view = 0; view < 2; view++)
                        {
                            var center = body.bounds.center;
                            var direction = view == 0 ? new Vector3(.25f,.1f,1f) : new Vector3(-1f,.1f,.3f);
                            preview.camera.transform.position = center + direction.normalized * body.bounds.size.y * 2f;
                            preview.camera.transform.LookAt(center);
                            preview.camera.orthographic = true; preview.camera.orthographicSize = body.bounds.size.y * .65f;
                            preview.camera.nearClipPlane = .01f; preview.camera.farClipPlane = 100f;
                            preview.camera.clearFlags = CameraClearFlags.Color; preview.camera.backgroundColor = new Color(.2f,.23f,.26f);
                            preview.BeginStaticPreview(new Rect(0,0,900,900)); preview.Render(true);
                            var image = preview.EndStaticPreview();
                            File.WriteAllBytes(Path.Combine(destination, state + phase + (view == 0 ? "Front.png" : "Side.png")), image.EncodeToPNG());
                            Object.DestroyImmediate(image);
                        }
                }
            }
            Object.DestroyImmediate(baked);
            File.WriteAllLines(Path.Combine(destination, "Inspection.txt"), report);
            return string.Join("\n", report);
        }
        finally { preview.Cleanup(); }
    }
    public static string Configure()
    {
        const string path = "Assets/Prefabs/NetworkMouse.prefab";
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var settings = new SerializedObject(root.GetComponent<NetworkMousePlayer>());
            settings.FindProperty("guardHandOffset").vector3Value = new Vector3(.15f, -.25f, .45f);
            settings.FindProperty("guardFrontCorrection").floatValue = 0f;
            settings.FindProperty("guardFacingCorrection").floatValue = 0f;
            settings.FindProperty("guardShoulderProtraction").floatValue = 0f;
            settings.FindProperty("faceForwardWhileBlocking").boolValue = false;
            settings.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root, path);
            return "Original imported guard pose restored; arm, wrist, shoulder and head corrections disabled.";
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }
    public static string Run()
    {
        var preview = new PreviewRenderUtility();
        var report = new List<string>();
        try
        {
            var root = preview.InstantiatePrefabInScene(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
            var player = root.GetComponent<NetworkMousePlayer>();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(NetworkMousePlayer).GetMethod("Awake", flags).Invoke(player, null);
            typeof(NetworkMousePlayer).GetField("weaponEquipped", flags).SetValue(player, true);
            typeof(NetworkMousePlayer).GetField("blocking", flags).SetValue(player, true);
            typeof(NetworkMousePlayer).GetField("guardWeight", flags).SetValue(player, 1f);
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == "LeftHandShieldSocket" || t.name == "RightHandWeaponSocket") t.gameObject.SetActive(true);
            var animator = root.GetComponentInChildren<Animator>();
            var controller = (AnimatorController)animator.runtimeAnimatorController;
            var idle = (AnimationClip)controller.layers[0].stateMachine.states.First(s => s.state.name == "Idle").state.motion;
            var walk = AssetDatabase.LoadAssetAtPath<AnimationClip>(SetupMouseLocomotionBlend.WalkClip);
            var block = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/ShieldBlockIdle_Loop.anim");
            var fullBlock = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/ShieldBlockFullBody_Loop.anim");
            var hips = root.GetComponentsInChildren<Transform>(true).First(t => t.name == "spine");
            var restHips = hips.localPosition;
            var body = root.GetComponentsInChildren<SkinnedMeshRenderer>().OrderByDescending(r => r.sharedMesh.vertexCount).First();
            var shield = root.GetComponentsInChildren<Transform>(true).First(t => t.name == "BottleCapShield_Crown");
            var shieldMesh = shield.GetComponentsInChildren<MeshFilter>().First(f => f.name == "BottleCapBody");
            var colliderGO = new GameObject("TemporaryBodyInspection");
            colliderGO.transform.SetParent(body.transform, false);
            var collider = colliderGO.AddComponent<MeshCollider>();
            var baked = new Mesh();
            preview.ambientColor = new Color(.35f,.35f,.35f);
            preview.lights[0].intensity = 1.4f; preview.lights[0].transform.rotation = Quaternion.Euler(40,30,0);
            preview.lights[1].intensity = .8f;
            var destination = Path.GetFullPath("../ArtEdits/GuardReview"); Directory.CreateDirectory(destination);
            for (int frame = 0; frame < 8; frame++)
            {
                typeof(NetworkMousePlayer).GetMethod("RestoreCombatPose", flags).Invoke(player, null);
                hips.localPosition = restHips;
                var locomotion = frame < 4 ? idle : walk;
                locomotion.SampleAnimation(animator.gameObject, locomotion.length * (frame % 4) / 4f);
                block.SampleAnimation(animator.gameObject, block.length * (frame % 4) / 4f);
                if (frame < 4 && fullBlock) fullBlock.SampleAnimation(animator.gameObject, fullBlock.length * (frame % 4) / 4f);
                typeof(NetworkMousePlayer).GetMethod("ApplyGuardLeftFootPlant", flags).Invoke(player, new object[] { frame < 4 ? 1f : 0f });
                typeof(NetworkMousePlayer).GetMethod("LateUpdate", flags).Invoke(player, null);
                body.BakeMesh(baked, true); collider.sharedMesh = null; collider.sharedMesh = baked; Physics.SyncTransforms();
                int inside = 0, tested = 0;
                var bodyVertices = baked.vertices;
                var triangles = baked.triangles;
                if (frame == 0) report.Add("Geometry check: " + body.name + " baked=" + baked.bounds + " renderer=" + body.bounds + " scale=" + body.transform.lossyScale + " centerInside=" + Inside(body.transform.InverseTransformPoint(body.bounds.center), bodyVertices, triangles));
                var vertices = shieldMesh.sharedMesh.vertices;
                for (int i = 0; i < vertices.Length; i += Mathf.Max(1, vertices.Length / 70))
                {
                    var point = shieldMesh.transform.TransformPoint(vertices[i]);
                    if (!body.bounds.Contains(point)) continue;
                    tested++;
                    var origin = body.transform.InverseTransformPoint(point);
                    if (Inside(origin, bodyVertices, triangles))
                    {
                        inside++;
                        if (frame == 0) report.Add("Contact sample " + root.transform.InverseTransformPoint(point) + " distance from left palm bone=" + Vector3.Distance(point, root.GetComponentsInChildren<Transform>().First(t => t.name == "hand.L").position));
                    }
                }
                report.Add((frame < 4 ? "idle" : "walk") + " phase " + (frame % 4) + ": shield samples inside body=" + inside + ", within body bounds=" + tested);
                if (frame == 0 || frame == 4)
                {
                    var bounds = body.bounds;
                    for (int view = 0; view < 2; view++)
                    {
                        var position = view == 0 ? new Vector3(.25f,.10f,1f) : new Vector3(1f,.1f,.15f);
                        preview.camera.transform.position = bounds.center + position.normalized * bounds.size.y * 2f;
                        preview.camera.transform.LookAt(bounds.center);
                        preview.camera.orthographic = true; preview.camera.orthographicSize = bounds.size.y * .65f;
                        preview.camera.nearClipPlane = .01f; preview.camera.farClipPlane = 100f;
                        preview.camera.clearFlags = CameraClearFlags.Color; preview.camera.backgroundColor = new Color(.2f,.23f,.26f);
                        preview.BeginStaticPreview(new Rect(0,0,900,900)); preview.Render(true);
                        var image = preview.EndStaticPreview();
                        File.WriteAllBytes(Path.Combine(destination, (frame == 0 ? "Idle" : "Walk") + (view == 0 ? "Front.png" : "Side.png")), image.EncodeToPNG());
                        Object.DestroyImmediate(image);
                    }
                }
            }
            Object.DestroyImmediate(baked);
            File.WriteAllLines(Path.Combine(destination,"Inspection.txt"), report);
            return string.Join("\n", report);
        }
        finally { preview.Cleanup(); }
    }
    private static bool Inside(Vector3 origin, Vector3[] vertices, int[] triangles)
    {
        var direction = new Vector3(.9123f,.2341f,.6578f).normalized;
        var hits = new List<float>();
        for (int i = 0; i < triangles.Length; i += 3)
        {
            Vector3 a = vertices[triangles[i]], edge1 = vertices[triangles[i+1]] - a, edge2 = vertices[triangles[i+2]] - a;
            var p = Vector3.Cross(direction, edge2);
            float determinant = Vector3.Dot(edge1,p);
            if (Mathf.Abs(determinant) < .00000001f) continue;
            float inverse = 1f / determinant;
            var offset = origin-a;
            float u = Vector3.Dot(offset,p) * inverse;
            if (u < 0f || u > 1f) continue;
            var q = Vector3.Cross(offset,edge1);
            float v = Vector3.Dot(direction,q) * inverse;
            if (v < 0f || u+v > 1f) continue;
            float distance = Vector3.Dot(edge2,q)*inverse;
            if (distance > .000001f) hits.Add(distance);
        }
        hits.Sort(); int crossings=0; float previous=float.NegativeInfinity;
        foreach (float distance in hits) if (distance-previous > .00001f) { crossings++; previous=distance; }
        return crossings % 2 == 1;
    }
}
