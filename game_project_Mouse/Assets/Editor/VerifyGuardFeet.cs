using System.Linq;
using UnityEditor;
using UnityEngine;

public static class VerifyGuardFeet
{
    public static string Run()
    {
        var preview = new PreviewRenderUtility();
        var baked = new Mesh();
        try
        {
            var root = preview.InstantiatePrefabInScene(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
            var animator = root.GetComponentInChildren<Animator>();
            var player = root.GetComponent<NetworkMousePlayer>();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(NetworkMousePlayer).GetMethod("Awake", flags).Invoke(player, null);
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.Rebind(); animator.Update(0f);
            var body = root.GetComponentsInChildren<SkinnedMeshRenderer>().OrderByDescending(r => r.sharedMesh.vertexCount).First();
            var indices = body.bones.Select((b, i) => new { b, i }).Where(x => x.b &&
                (x.b.name.StartsWith("foot.") || x.b.name.StartsWith("toe."))).Select(x => x.i).ToArray();
            var weights = body.sharedMesh.boneWeights;
            var feet = Enumerable.Range(0, weights.Length).Where(i =>
                (indices.Contains(weights[i].boneIndex0) ? weights[i].weight0 : 0f) +
                (indices.Contains(weights[i].boneIndex1) ? weights[i].weight1 : 0f) +
                (indices.Contains(weights[i].boneIndex2) ? weights[i].weight2 : 0f) +
                (indices.Contains(weights[i].boneIndex3) ? weights[i].weight3 : 0f) > .5f).ToArray();
            int upper = animator.GetLayerIndex("Shield Block");
            int full = animator.GetLayerIndex("Shield Block Full Body");
            animator.SetBool("IsGrounded", true);
            animator.Play("Idle", 0, 0f); animator.SetLayerWeight(upper, 0f); animator.SetLayerWeight(full, 0f); animator.Update(0f);
            float floor = MinimumHeight(body, baked, feet);
            float min = float.PositiveInfinity, max = float.NegativeInfinity, transitionMin = 0f;
            var leftIndices = body.bones.Select((b, i) => new { b, i }).Where(x => x.b &&
                (x.b.name == "foot.L" || x.b.name.StartsWith("toe.L"))).Select(x => x.i).ToArray();
            var leftFeet = feet.Where(i =>
                (leftIndices.Contains(weights[i].boneIndex0) ? weights[i].weight0 : 0f) +
                (leftIndices.Contains(weights[i].boneIndex1) ? weights[i].weight1 : 0f) +
                (leftIndices.Contains(weights[i].boneIndex2) ? weights[i].weight2 : 0f) +
                (leftIndices.Contains(weights[i].boneIndex3) ? weights[i].weight3 : 0f) > .5f).ToArray();
            var rightFeet = feet.Except(leftFeet).ToArray();
            float leftMin = float.PositiveInfinity, leftMax = float.NegativeInfinity;
            float rightMin = float.PositiveInfinity, rightMax = float.NegativeInfinity;
            var thigh = root.GetComponentsInChildren<Transform>(true).First(t => t.name == "thigh.L");
            Quaternion idleThigh = thigh.localRotation;
            float thighChange = 0f;
            for (int frame = 0; frame < 32; frame++)
            {
                float phase = frame / 32f;
                animator.Play("Idle", 0, 0f);
                animator.Play("Shield Block Idle", upper, phase);
                animator.Play("Shield Block Full Body", full, phase);
                animator.SetLayerWeight(upper, 1f); animator.SetLayerWeight(full, 1f); animator.Update(0f);
                typeof(NetworkMousePlayer).GetMethod("ApplyGuardLeftFootPlant", flags).Invoke(player, new object[] { 1f });
                float delta = MinimumHeight(body, baked, feet) - floor;
                float left = MinimumHeight(body, baked, leftFeet) - floor;
                float right = MinimumHeight(body, baked, rightFeet) - floor;
                leftMin = Mathf.Min(leftMin, left); leftMax = Mathf.Max(leftMax, left);
                rightMin = Mathf.Min(rightMin, right); rightMax = Mathf.Max(rightMax, right);
                min = Mathf.Min(min, delta); max = Mathf.Max(max, delta);
                thighChange = Mathf.Max(thighChange, Quaternion.Angle(idleThigh, thigh.localRotation));
                typeof(NetworkMousePlayer).GetMethod("RestoreCombatPose", flags).Invoke(player, null);
                foreach (float weight in new[] { .05f, .1f, .25f, .5f, .75f, .9f, .95f })
                {
                    animator.SetLayerWeight(full, weight); animator.Update(0f);
                    typeof(NetworkMousePlayer).GetMethod("ApplyGuardFootLift", flags).Invoke(player, new object[] { weight });
                    typeof(NetworkMousePlayer).GetMethod("ApplyGuardLeftFootPlant", flags).Invoke(player, new object[] { weight });
                    transitionMin = Mathf.Min(transitionMin, MinimumHeight(body, baked, feet) - floor);
                    typeof(NetworkMousePlayer).GetMethod("RestoreCombatPose", flags).Invoke(player, null);
                }
            }
            animator.SetLayerWeight(full, 0f); animator.SetLayerWeight(upper, 0f);
            animator.Play("Idle", 0, 0f); animator.Update(0f);
            float releaseDelta = MinimumHeight(body, baked, feet) - floor;
            var capsule = root.GetComponent<CapsuleCollider>();
            float capsuleFloor = root.transform.TransformPoint(capsule.center).y - capsule.height * root.transform.lossyScale.y * .5f;
            string result = $"32 guard phases: foot height relative to idle {min:F4}..{max:F4} m; left {leftMin:F4}..{leftMax:F4} m; right {rightMin:F4}..{rightMax:F4} m; blend minimum {transitionMin:F4} m; release {releaseDelta:F4} m; restored thigh rotation {thighChange:F1} degrees; idle sole vs capsule bottom {floor - capsuleFloor:F4} m.";
            Debug.Log(result);
            return result;
        }
        finally { Object.DestroyImmediate(baked); preview.Cleanup(); }
    }
    private static float MinimumHeight(SkinnedMeshRenderer body, Mesh baked, int[] feet)
    {
        body.BakeMesh(baked, true);
        var vertices = baked.vertices;
        return feet.Min(i => body.transform.TransformPoint(vertices[i]).y);
    }
}
