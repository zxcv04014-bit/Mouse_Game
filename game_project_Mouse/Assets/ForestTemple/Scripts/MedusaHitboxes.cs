using System.Collections.Generic;
using UnityEngine;

namespace ForestTemple
{
    /// <summary>
    /// Medusa's hit shape follows her animated body: capsules along the tail (Tail01..07) and the upright column
    /// (Body1..Neck) plus a sphere on the head, re-placed every frame from the bones. They only answer hit queries
    /// (melee overlaps, arrow casts): excludeLayers = everything, so they never shove players or props. The old single
    /// capsule on the root stays as her solid body.
    /// Added at runtime by MedusaGazeEncounter, so no scene setup is needed.
    /// </summary>
    public sealed class MedusaHitboxes : MonoBehaviour
    {
        private struct Segment
        {
            public Transform from, to;
            public CapsuleCollider capsule;
            public float radius;
        }

        private static readonly string[] Tail = { "Root", "Tail01", "Tail02", "Tail03", "Tail04", "Tail05", "Tail06", "Tail07" };
        private static readonly string[] Column = { "Body1", "Body2", "Hips", "Spine", "Chest", "Neck", "Head" };

        // Radii in metres at the boss's in-game size (~3.9 m tall); the tail tapers to its tip.
        private const float TailRootRadius = .55f, TailTipRadius = .28f, ColumnRadius = .62f, NeckRadius = .4f, HeadRadius = .62f;

        private readonly List<Segment> segments = new List<Segment>();
        private SphereCollider head;
        private Transform headBone;

        private void Awake()
        {
            var bones = new Dictionary<string, Transform>();
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (!bones.ContainsKey(t.name)) bones.Add(t.name, t);

            var root = new GameObject("Medusa Hitboxes").transform;
            root.SetParent(transform, false);
            for (int i = 0; i + 1 < Tail.Length; i++)
                AddSegment(root, bones, Tail[i], Tail[i + 1], Mathf.Lerp(TailRootRadius, TailTipRadius, i / (float)(Tail.Length - 2)));
            for (int i = 0; i + 1 < Column.Length; i++)
                AddSegment(root, bones, Column[i], Column[i + 1], Column[i] == "Neck" ? NeckRadius : ColumnRadius);
            if (bones.TryGetValue("Head", out headBone))
            {
                var go = new GameObject("Head");
                go.transform.SetParent(root, false);
                head = go.AddComponent<SphereCollider>();
                head.radius = HeadRadius;
                head.excludeLayers = ~0;
            }
            if (segments.Count == 0) Debug.LogWarning("[MedusaHitboxes] No Medusa bones found; only the root capsule can be hit.", this);
            LateUpdate();
        }

        private void AddSegment(Transform parent, Dictionary<string, Transform> bones, string a, string b, float radius)
        {
            if (!bones.TryGetValue(a, out var from) || !bones.TryGetValue(b, out var to)) return;
            var go = new GameObject(a + "-" + b);
            go.transform.SetParent(parent, false);
            var capsule = go.AddComponent<CapsuleCollider>();
            capsule.direction = 2; // along local Z, aimed at the next bone
            capsule.excludeLayers = ~0;
            segments.Add(new Segment { from = from, to = to, capsule = capsule, radius = radius });
        }

        private void LateUpdate()
        {
            foreach (var s in segments)
            {
                Vector3 a = s.from.position, b = s.to.position;
                Vector3 delta = b - a;
                float length = delta.magnitude;
                var t = s.capsule.transform;
                t.SetPositionAndRotation((a + b) * .5f, length > .001f ? Quaternion.LookRotation(delta) : Quaternion.identity);
                t.localScale = Vector3.one;
                // Undo any parent scale so radius/height stay in metres.
                Vector3 lossy = t.lossyScale;
                float scale = Mathf.Max(.0001f, (Mathf.Abs(lossy.x) + Mathf.Abs(lossy.y) + Mathf.Abs(lossy.z)) / 3f);
                s.capsule.radius = s.radius / scale;
                s.capsule.height = (length + s.radius * 2f) / scale;
            }
            if (head && headBone)
            {
                head.transform.position = headBone.position + Vector3.up * .25f;
                Vector3 lossy = head.transform.lossyScale;
                head.radius = HeadRadius / Mathf.Max(.0001f, (Mathf.Abs(lossy.x) + Mathf.Abs(lossy.y) + Mathf.Abs(lossy.z)) / 3f);
            }
        }
    }
}
