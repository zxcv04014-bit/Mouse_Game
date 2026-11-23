using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

public static class VerifyGuardFacing
{
    public static string Run()
    {
        var preview = new PreviewRenderUtility();
        try
        {
            var root = preview.InstantiatePrefabInScene(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
            var player = root.GetComponent<NetworkMousePlayer>();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(NetworkMousePlayer).GetMethod("Awake", flags).Invoke(player, null);
            var animator = root.GetComponentInChildren<Animator>();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.Rebind(); animator.Update(0f);
            var shield = root.GetComponentsInChildren<Transform>(true).First(t => t.name == "BottleCapShield_Crown");
            var feet = root.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("foot.") || t.name.StartsWith("toe.")).ToArray();
            int upper = animator.GetLayerIndex("Shield Block"), full = animator.GetLayerIndex("Shield Block Full Body");
            float before = 0f, after = 0f, footChange = 0f, restoreError = 0f;
            int count = 0;
            foreach (float heading in new[] { 0f, 90f, 180f, 270f })
            foreach (string state in new[] { "Idle", "Walk", "Run" })
            for (int frame = 0; frame < 8; frame++)
            {
                typeof(NetworkMousePlayer).GetMethod("RestoreCombatPose", flags).Invoke(player, null);
                root.transform.rotation = Quaternion.Euler(0f, heading, 0f);
                float phase = frame / 8f, fullWeight = state == "Idle" ? 1f : 0f;
                // Walk and Run are now the two ends of the Locomotion blend tree.
                if (state != "Idle") animator.SetFloat("MoveBlend", state == "Run" ? 1f : 0f);
                animator.Play(state == "Idle" ? "Idle" : "Locomotion", 0, phase);
                animator.Play("Shield Block Idle", upper, phase);
                animator.Play("Shield Block Full Body", full, phase);
                animator.SetLayerWeight(upper, 1f); animator.SetLayerWeight(full, fullWeight); animator.Update(0f);
                var heights = feet.Select(t => t.position.y).ToArray();
                var direction = Vector3.ProjectOnPlane(shield.TransformDirection(Vector3.down), root.transform.up);
                var originalDirection = direction;
                before = Mathf.Max(before, Mathf.Abs(Vector3.SignedAngle(direction, root.transform.forward, root.transform.up)));
                typeof(NetworkMousePlayer).GetMethod("ApplyGuardBodyFacing", flags).Invoke(player, new object[] { 1f, fullWeight });
                direction = Vector3.ProjectOnPlane(shield.TransformDirection(Vector3.down), root.transform.up);
                after = Mathf.Max(after, Mathf.Abs(Vector3.SignedAngle(direction, root.transform.forward, root.transform.up)));
                for (int i = 0; i < feet.Length; i++) footChange = Mathf.Max(footChange, Mathf.Abs(feet[i].position.y - heights[i]));
                typeof(NetworkMousePlayer).GetMethod("RestoreCombatPose", flags).Invoke(player, null);
                var restored = Vector3.ProjectOnPlane(shield.TransformDirection(Vector3.down), root.transform.up);
                restoreError = Mathf.Max(restoreError, Mathf.Abs(Vector3.SignedAngle(originalDirection, restored, root.transform.up)));
                count++;
            }
            return $"{count} poses across idle/walk/run and four headings: max shield yaw before {before:F2}, after {after:F3} degrees; max foot height change {footChange:F6} m; restore error {restoreError:F4} degrees.";
        }
        finally { preview.Cleanup(); }
    }
}
