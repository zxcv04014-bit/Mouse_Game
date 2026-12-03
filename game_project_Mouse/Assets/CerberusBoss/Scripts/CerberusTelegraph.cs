using UnityEngine;

namespace CerberusBoss
{
    /// <summary>
    /// Ground warning for a boss attack: a glowing ring at full size and a disc that grows until the hit lands,
    /// then a short flash. Follows the boss (so a turning bite moves its circle) and stays flat on the floor.
    /// Purely cosmetic; every client draws its own.
    /// </summary>
    public sealed class CerberusTelegraph : MonoBehaviour
    {
        private static Mesh disc, ring;
        private Transform fill, edge;
        private Material fillMat, edgeMat;
        private Color color;
        private float started, duration, radius;

        public static void Show(Transform follow, Vector3 localOffset, float radius, float duration, Material source, Color color)
        {
            var go = new GameObject("Cerberus attack warning");
            if (follow) { go.transform.SetParent(follow, false); go.transform.localPosition = localOffset; }
            else go.transform.position = localOffset;
            go.AddComponent<CerberusTelegraph>().Init(radius, duration, source, color);
        }

        private void Init(float r, float seconds, Material source, Color c)
        {
            radius = r; duration = Mathf.Max(.05f, seconds); color = c; started = Time.time;
            if (!disc) disc = BuildDisc(0f);
            if (!ring) ring = BuildDisc(.9f);
            fillMat = MakeMaterial(source); edgeMat = MakeMaterial(source);
            fill = Part("Fill", disc, fillMat); edge = Part("Edge", ring, edgeMat);
            edge.localScale = new Vector3(radius, 1f, radius);
            fill.localScale = Vector3.zero;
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
            transform.rotation = Quaternion.Euler(0f, transform.parent ? transform.parent.eulerAngles.y : 0f, 0f);
            float t = (Time.time - started) / duration;
            if (t < 1f)
            {
                float f = Mathf.SmoothStep(0f, 1f, t);
                fill.localScale = new Vector3(radius * f, 1f, radius * f);
                SetAlpha(fillMat, .22f + .18f * f);
                SetAlpha(edgeMat, .55f + .35f * Mathf.Abs(Mathf.Sin(Time.time * 9f)));
            }
            else
            {
                float k = 1f - Mathf.Clamp01((t - 1f) * duration / .35f);
                fill.localScale = new Vector3(radius, 1f, radius);
                SetAlpha(fillMat, .75f * k); SetAlpha(edgeMat, .9f * k);
            }
        }

        private void SetAlpha(Material m, float a)
        {
            var c = color; c.a = a;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        }

        private void OnDestroy() { if (fillMat) Destroy(fillMat); if (edgeMat) Destroy(edgeMat); }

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
    }
}
