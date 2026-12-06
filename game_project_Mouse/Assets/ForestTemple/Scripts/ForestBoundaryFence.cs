using System;
using System.Collections.Generic;
using UnityEngine;

namespace ForestTemple
{
    [DisallowMultipleComponent]
    public sealed class ForestBoundaryFence : MonoBehaviour
    {
        [SerializeField, Min(.25f)] private float cellSize = .5f;
        [SerializeField, Min(.5f)] private float minimumDrop = 1.5f;
        [SerializeField, Min(1f)] private float blockerHeight = 4f;

        private static readonly Vector2Int[] Directions =
        {
            Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down
        };

        private void Start()
        {
            Physics.SyncTransforms();
            var floor = new Dictionary<Vector2Int, float>();
            foreach (var root in gameObject.scene.GetRootGameObjects())
            foreach (var collider in root.GetComponentsInChildren<Collider>())
            {
                string name = collider.name;
                if (!collider.enabled || collider.isTrigger ||
                    !name.StartsWith("COL_", StringComparison.Ordinal) ||
                    !name.Contains("_Walk", StringComparison.Ordinal))
                    continue;

                Bounds bounds = collider.bounds;
                int minX = Mathf.FloorToInt(bounds.min.x / cellSize);
                int maxX = Mathf.FloorToInt(bounds.max.x / cellSize);
                int minZ = Mathf.FloorToInt(bounds.min.z / cellSize);
                int maxZ = Mathf.FloorToInt(bounds.max.z / cellSize);
                for (int x = minX; x <= maxX; x++)
                for (int z = minZ; z <= maxZ; z++)
                {
                    var cell = new Vector2Int(x, z);
                    var ray = new Ray(Center(cell, bounds.max.y + .2f), Vector3.down);
                    if (!collider.Raycast(ray, out var hit, bounds.size.y + .4f) || hit.normal.y < .5f) continue;
                    if (!floor.TryGetValue(cell, out float previous) || hit.point.y > previous)
                        floor[cell] = hit.point.y;
                }
            }

            int groundMask = Physics.DefaultRaycastLayers;
            foreach (var direction in Directions)
            {
                var edges = new Dictionary<Vector2Int, float>();
                foreach (var sample in floor)
                {
                    Vector2Int outside = sample.Key + direction;
                    float y = sample.Value;
                    if (floor.TryGetValue(outside, out float nearby) && nearby >= y - minimumDrop) continue;

                    // Check adjacent terrain and seams between separately imported walk meshes.
                    if (HasLanding(outside, y, groundMask) || HasLanding(outside + direction, y, groundMask)) continue;
                    edges.Add(sample.Key, y);
                }

                Vector2Int along = new Vector2Int(-direction.y, direction.x);
                foreach (var edge in edges)
                {
                    if (edges.TryGetValue(edge.Key - along, out float previous) && HeightBand(previous) == HeightBand(edge.Value))
                        continue;

                    Vector2Int last = edge.Key;
                    while (edges.TryGetValue(last + along, out float next) && HeightBand(next) == HeightBand(edge.Value))
                        last += along;

                    AddBlocker(edge.Key, last, direction, edge.Value);
                }
            }
        }

        private Vector3 Center(Vector2Int cell, float y) =>
            new Vector3((cell.x + .5f) * cellSize, y, (cell.y + .5f) * cellSize);

        private static int HeightBand(float y) => Mathf.FloorToInt(y * 2f);

        private bool HasLanding(Vector2Int cell, float y, int mask) =>
            Physics.Raycast(Center(cell, y + .5f), Vector3.down, out var hit,
                minimumDrop + .5f, mask, QueryTriggerInteraction.Ignore) &&
            hit.normal.y >= .5f && !hit.collider.attachedRigidbody;

        private void AddBlocker(Vector2Int first, Vector2Int last, Vector2Int outward, float y)
        {
            var blocker = new GameObject("Drop edge") { layer = Physics.IgnoreRaycastLayer };
            blocker.transform.SetParent(transform, false);
            Vector3 normal = new Vector3(outward.x, 0f, outward.y);
            blocker.transform.position = (Center(first, y) + Center(last, y)) * .5f
                + normal * (cellSize * .5f) + Vector3.up * (blockerHeight * .5f - .35f);
            float length = (Vector2Int.Distance(first, last) + 1f) * cellSize + .2f;
            blocker.AddComponent<BoxCollider>().size = outward.x == 0
                ? new Vector3(length, blockerHeight + .5f, .22f)
                : new Vector3(.22f, blockerHeight + .5f, length);
        }
    }
}
