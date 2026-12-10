using UnityEngine;

namespace CerberusBoss
{
    /// <summary>
    /// Ground warning for a boss attack: a glowing outline at full size and a fill that grows until the hit lands,
    /// then a short flash. Shapes: circle (bites, roar, fire), cone (fire breath sweep), lane (charge).
    /// Follows the boss (so a turning bite moves its circle) and stays flat on the floor.
    /// Purely cosmetic; every client draws its own.
    /// </summary>
    public sealed class CerberusTelegraph : MonoBehaviour
    {
        private enum Shape { Circle, Cone, Lane }
        private static Mesh disc, ring, laneFill, laneEdge;
        private Mesh ownFill, ownEdge;   // cone meshes depend on the angle: made per warning
        private Transform fill, edge;
        private Material fillMat, edgeMat;
        private Color color;
        private float started, duration, radius, width, length, yaw;
        private Shape shape;

        public static void Show(Transform follow, Vector3 localOffset, float radius, float duration, Material source, Color color)
            => Make(follow, localOffset).Init(Shape.Circle, radius, 0f, 0f, 0f, duration, source, color);

        /// <summary>A fan of <paramref name="arcDegrees"/> around the follow's forward turned by <paramref name="yawDegrees"/> (world yaw without follow).</summary>
        public static void ShowCone(Transform follow, Vector3 localOffset, float yawDegrees, float radius, float arcDegrees, float duration, Material source, Color color)
            => Make(follow, localOffset).Init(Shape.Cone, radius, arcDegrees, 0f, yawDegrees, duration, source, color);

        /// <summary>A straight lane starting at the offset and running <paramref name="length"/> metres forward (fills from the start).</summary>
        public static void ShowLane(Transform follow, Vector3 localOffset, float yawDegrees, float width, float length, float duration, Material source, Color color)
            => Make(follow, localOffset).Init(Shape.Lane, length, 0f, width, yawDegrees, duration, source, color);

        private static CerberusTelegraph Make(Transform follow, Vector3 localOffset)
        {
            var go = new GameObject("Cerberus attack warning");
            if (follow) { go.transform.SetParent(follow, false); go.transform.localPosition = localOffset; }
            else go.transform.position = localOffset;
            return go.AddComponent<CerberusTelegraph>();
        }

        private void Init(Shape s, float r, float arc, float w, float yawDegrees, float seconds, Material source, Color c)
        {
            shape = s; radius = r; length = r; width = w; yaw = yawDegrees;
            duration = Mathf.Max(.05f, seconds); color = c; started = Time.time;
            fillMat = MakeMaterial(source); edgeMat = MakeMaterial(source);
            Mesh fillMesh, edgeMesh;
            switch (s)
            {
                case Shape.Cone:
                    fillMesh = ownFill = BuildSector(arc, 0f);
                    edgeMesh = ownEdge = BuildSectorOutline(arc);
                    break;
                case Shape.Lane:
                    if (!laneFill) laneFill = BuildLane(false);
                    if (!laneEdge) laneEdge = BuildLane(true);
                    fillMesh = laneFill; edgeMesh = laneEdge;
                    break;
                default:
                    if (!disc) disc = BuildDisc(0f);
                    if (!ring) ring = BuildDisc(.9f);
                    fillMesh = disc; edgeMesh = ring;
                    break;
            }
            fill = Part("Fill", fillMesh, fillMat); edge = Part("Edge", edgeMesh, edgeMat);
            edge.localScale = shape == Shape.Lane ? new Vector3(width, 1f, length) : new Vector3(radius, 1f, radius);
            fill.localScale = Vector3.zero;
            LateUpdate();
            Destroy(gameObject, duration + .4f);
        }

        private Transform Part(string n, Mesh mesh, Material mat)
        {
            var go = new GameObject(n);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            return go.transform;
        }

        private static Material MakeMaterial(Material source)
        {
            var m = source ? new Material(source) : CerberusFireRing.CreateAdditiveMaterial();
            m.SetTexture("_BaseMap", Texture2D.whiteTexture);
            return m;
        }

        private void LateUpdate()
        {
            transform.rotation = Quaternion.Euler(0f, (transform.parent ? transform.parent.eulerAngles.y : 0f) + yaw, 0f);
            float t = (Time.time - started) / duration;
            float f = t < 1f ? Mathf.SmoothStep(0f, 1f, t) : 1f;
            fill.localScale = shape == Shape.Lane ? new Vector3(width, 1f, length * f) : new Vector3(radius * f, 1f, radius * f);
            if (t < 1f)
            {
                SetAlpha(fillMat, .22f + .18f * f);
                SetAlpha(edgeMat, .55f + .35f * Mathf.Abs(Mathf.Sin(Time.time * 9f)));
            }
            else
            {
                float k = 1f - Mathf.Clamp01((t - 1f) * duration / .35f);
                SetAlpha(fillMat, .75f * k); SetAlpha(edgeMat, .9f * k);
            }
        }

        private void SetAlpha(Material m, float a)
        {
            var c = color; c.a = a;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        }

        private void OnDestroy()
        {
            if (fillMat) Destroy(fillMat); if (edgeMat) Destroy(edgeMat);
            if (ownFill) Destroy(ownFill); if (ownEdge) Destroy(ownEdge);
        }

        // Flat disc (inner = 0) or ring (inner > 0) of radius 1 in the XZ plane, facing up.
        private static Mesh BuildDisc(float inner)
        {
            const int seg = 48;
            var v = new Vector3[seg * 2]; var tri = new int[seg * 6];
            for (int i = 0; i < seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                v[i * 2] = d * inner; v[i * 2 + 1] = d;
                int n = (i + 1) % seg, k = i * 6;
                tri[k] = i * 2; tri[k + 1] = n * 2 + 1; tri[k + 2] = i * 2 + 1;
                tri[k + 3] = i * 2; tri[k + 4] = n * 2; tri[k + 5] = n * 2 + 1;
            }
            var mesh = new Mesh { name = inner > 0f ? "Cerberus warning ring" : "Cerberus warning disc", vertices = v, triangles = tri };
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }

        // Fan of radius 1 around +Z, from inner to 1 (inner = 0: filled).
        private static Mesh BuildSector(float arcDegrees, float inner)
        {
            int seg = Mathf.Max(6, Mathf.CeilToInt(arcDegrees / 4f));
            var v = new Vector3[(seg + 1) * 2]; var tri = new int[seg * 6];
            for (int i = 0; i <= seg; i++)
            {
                float a = (-arcDegrees * .5f + arcDegrees * i / seg) * Mathf.Deg2Rad;
                var d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                v[i * 2] = d * inner; v[i * 2 + 1] = d;
                if (i == seg) break;
                int k = i * 6, n = i + 1;
                tri[k] = i * 2; tri[k + 1] = i * 2 + 1; tri[k + 2] = n * 2 + 1;
                tri[k + 3] = i * 2; tri[k + 4] = n * 2 + 1; tri[k + 5] = n * 2;
            }
            var mesh = new Mesh { name = "Cerberus warning fan", vertices = v, triangles = tri };
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }

        // Outline of the fan: the outer arc band plus both straight sides.
        private static Mesh BuildSectorOutline(float arcDegrees)
        {
            var arc = BuildSector(arcDegrees, .92f);
            var v = new System.Collections.Generic.List<Vector3>(arc.vertices);
            var t = new System.Collections.Generic.List<int>(arc.triangles);
            foreach (float side in new[] { -1f, 1f })
            {
                float a = side * arcDegrees * .5f * Mathf.Deg2Rad;
                var d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                var across = Vector3.Cross(Vector3.up, d) * .035f;   // thickness, inwards for both sides
                if (side > 0f) across = -across;
                int s = v.Count;
                v.Add(Vector3.zero); v.Add(d); v.Add(d + across); v.Add(across);
                // both windings: seen from above whichever way the strip turned out
                t.AddRange(new[] { s, s + 1, s + 2, s, s + 2, s + 3, s, s + 2, s + 1, s, s + 3, s + 2 });
            }
            var mesh = new Mesh { name = "Cerberus warning fan edge" };
            mesh.SetVertices(v); mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            Destroy(arc);
            return mesh;
        }

        // Lane 1 wide (x -0.5..0.5) and 1 long (z 0..1); outline = frame of thin strips.
        private static Mesh BuildLane(bool outline)
        {
            var v = new System.Collections.Generic.List<Vector3>(); var t = new System.Collections.Generic.List<int>();
            void Rect(float x0, float x1, float z0, float z1)
            {
                int s = v.Count;
                v.Add(new Vector3(x0, 0f, z0)); v.Add(new Vector3(x0, 0f, z1)); v.Add(new Vector3(x1, 0f, z1)); v.Add(new Vector3(x1, 0f, z0));
                t.AddRange(new[] { s, s + 1, s + 2, s, s + 2, s + 3 });
            }
            if (!outline) Rect(-.5f, .5f, 0f, 1f);
            else
            {
                const float side = .07f, end = .025f;
                Rect(-.5f, -.5f + side, 0f, 1f); Rect(.5f - side, .5f, 0f, 1f); Rect(-.5f, .5f, 1f - end, 1f);
            }
            var mesh = new Mesh { name = outline ? "Cerberus warning lane edge" : "Cerberus warning lane" };
            mesh.SetVertices(v); mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }
    }
}
