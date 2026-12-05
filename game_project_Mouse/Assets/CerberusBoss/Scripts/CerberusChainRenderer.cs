using UnityEngine;
using UnityEngine.Rendering;

namespace CerberusBoss
{
    /// <summary>
    /// One long iron chain from the boss collar to a winch, drawn as instanced links (no extra GameObjects).
    /// The chain is simulated as a heavy rope (Verlet points + length constraints + floor), so it sways when the
    /// heads move, twangs when it snaps taut and drops with weight when released.
    /// tension 0 = slack (lies on the floor), 1 = taut (almost straight from the collar to the winch).
    /// The chain is always attached, so it never has to "fly" anywhere.
    /// </summary>
    [DefaultExecutionOrder(100)]   // after the encounter has bent the necks towards the winches this frame
    public sealed class CerberusChainRenderer : MonoBehaviour
    {
        [Tooltip("Short chain mesh hanging from the collar in the model; marks where the long chain is fixed.")]
        public Renderer collarChain;
        [Tooltip("Where the chain enters the winch drum.")]
        public Transform anchor;
        public Material material;
        public float floorY;
        [Min(0f), Tooltip("Extra length beyond the starting distance, so the slack chain lies on the floor.")]
        public float slack = 8f;
        [Tooltip("Total chain length (collar to winch). <= 0: start distance + slack.")]
        public float fixedLength = -1f;
        [Min(.05f)] public float linkSpacing = .3f;
        [Range(0f, 1f)] public float tension;
        [Tooltip("Hide the short chain that hangs from the collar in the model; the long chain starts at the collar instead.")]
        public bool hideModelCollarChain = true;

        [Header("Physics feel")]
        [Min(.2f), Tooltip("Distance between simulated points. Smaller = smoother but more work.")] public float nodeSpacing = .5f;
        [Range(4, 60)] public int iterations = 30;
        [Range(.9f, 1f), Tooltip("How long a swing keeps going (1 = never stops).")] public float damping = .985f;
        [Range(0f, 1f), Tooltip("How much the chain slides on the floor (lower = sticks more).")] public float floorFriction = .7f;
        [Range(0f, .02f), Tooltip("Spare length when taut: a little sag and wobble instead of a rigid bar.")] public float tautSlack = .007f;
        [Range(0f, .3f), Tooltip("How hard a taut chain is pulled back to a straight line (stiffness).")] public float tautStiffness = .015f;
        [Min(0f), Tooltip("Gentle wandering sway of the chain parts that are in the air.")] public float wobble = .6f;
        [Min(0f), Tooltip("Sideways kick when the chain snaps taut or is released.")] public float pluckSpeed = 3.5f;
        [Tooltip("Twang by itself when the tension reaches 1 or drops. Off when the encounter plucks it at the right moments.")]
        public bool autoPluck = true;

        [Header("Tension cues (set every frame by the encounter)")]
        [Range(0f, 1f), Tooltip("How hard the chain is straining: the links tremble (fast, small) like a bar under load.")] public float strain;
        [Min(0f), Tooltip("Tremble size in metres at full strain (middle of the chain).")] public float trembleAmount = .045f;
        [Range(0f, 1f), Tooltip("The chain is being dragged over the floor (reeled in): dust puffs where links touch the floor.")] public float scrape;
        [Tooltip(">= 0: the chain is this many metres longer than the straight line (a winch reeling it in). < 0: length from tension.")]
        public float reelSlack = -1f;

        private const float Step = 1f / 60f;
        private static Mesh linkMesh;
        private Vector3[] pos, prev;
        private int count;
        private float restLength = -1f, lastTension, accumulator, seed;
        private Matrix4x4[] matrices = new Matrix4x4[256];
        private Material instanced;
        private bool collarReady;
        private Vector3 collarLocal;   // attachment point on the collar, in the collar chain's own space
        private Vector3 side = Vector3.right;
        private float nextScrapeDust;

        /// <summary>Where the long chain is fixed to the collar (follows the head).</summary>
        public Vector3 CollarPoint
        {
            get
            {
                if (!collarChain) return transform.position;
                if (!collarReady) PrepareCollar();
                return collarChain.transform.TransformPoint(collarLocal);
            }
        }

        /// <summary>Full chain length (collar to winch), known after the first frame; -1 before.</summary>
        public float MaxLength => restLength;

        /// <summary>Kick the chain sideways (e.g. a hit). Strength 1 = the snap-taut twang.</summary>
        public void Pluck(float strength)
        {
            if (pos == null) return;
            float sign = Random.value < .5f ? -1f : 1f;
            Vector3 kick = (side * sign + Vector3.up * .6f) * (pluckSpeed * strength * Step);
            for (int i = 1; i < count - 1; i++)
                prev[i] -= kick * Mathf.Sin(Mathf.PI * i / (count - 1));
        }

        /// <summary>Forget the measured length and re-lay the chain (call after the boss is moved by hand).</summary>
        public void ResetLength() { restLength = -1f; pos = null; }

        // The model's collar chain hangs straight down from the collar ring. Its top is the ring:
        // start the long chain there and hide the hanging piece, so a taut chain runs straight
        // from the neck to the winch (no vertical drop then a sharp bend).
        private void PrepareCollar()
        {
            collarReady = true;
            var b = collarChain.bounds;
            var top = new Vector3(b.center.x, b.max.y - .05f, b.center.z);
            collarLocal = collarChain.transform.InverseTransformPoint(top);
            if (hideModelCollarChain) collarChain.enabled = false;
        }

        private void Awake() { seed = Random.value * 100f; }

        private void OnDestroy() { if (instanced) Destroy(instanced); }

        private void LateUpdate()
        {
            if (!anchor || !material) return;
            if (!instanced) instanced = new Material(material) { enableInstancing = true, name = material.name + " (chain links)" };
            if (!linkMesh) linkMesh = BuildLinkMesh();

            Vector3 a = CollarPoint, b = anchor.position;
            float straight = Vector3.Distance(a, b);
            Vector3 flat = b - a; flat.y = 0f;
            if (flat.sqrMagnitude > .001f) side = Vector3.Cross(Vector3.up, flat.normalized);
            if (pos == null || restLength < 0f) Lay(a, b, straight);

            float t = Mathf.Clamp01(tension);
            float taut = straight * (1f + tautSlack);
            float length = reelSlack >= 0f ? Mathf.Min(restLength, Mathf.Max(taut, straight + reelSlack)) : Mathf.Max(taut, Mathf.Lerp(restLength, taut, t));
            if (autoPluck && t >= .9f && lastTension < .9f) Pluck(1f);           // snapped taut: twang
            else if (autoPluck && t < .4f && lastTension >= .4f) Pluck(.4f);     // let go: small whip as it falls
            lastTension = t;

            accumulator += Mathf.Min(Time.deltaTime, .1f);
            int steps = 0;
            while (accumulator >= Step && steps < 5) { accumulator -= Step; steps++; Simulate(a, b, length / (count - 1), t); }
            if (steps == 5) accumulator = 0f;
            pos[0] = a; pos[count - 1] = b;
            ScrapeDust();
            Draw(a);
        }

        // Links that are dragged over the stone kick up a little dust (a few puffs a second at random floor contacts).
        private void ScrapeDust()
        {
            if (scrape <= .01f || Time.time < nextScrapeDust) return;
            nextScrapeDust = Time.time + Mathf.Lerp(.6f, .16f, scrape);
            float floor = floorY + .1f;
            for (int tries = 0; tries < 6; tries++)
            {
                int i = Random.Range(1, count - 1);
                if (pos[i].y > floor) continue;
                CerberusFeedback.Dust(pos[i] + Vector3.up * .05f, .35f, 4, .55f);
                return;
            }
        }

        // Start lying in a natural slack shape so the chain does not fall from the sky on the first frame.
        private void Lay(Vector3 a, Vector3 b, float straight)
        {
            restLength = fixedLength > 0f ? Mathf.Max(fixedLength, straight + 1f) : straight + slack;
            count = Mathf.Clamp(Mathf.RoundToInt(restLength / nodeSpacing) + 1, 12, 200);
            pos = new Vector3[count]; prev = new Vector3[count];
            float floor = floorY + .08f;
            for (int i = 0; i < count; i++)
            {
                float u = i / (float)(count - 1), bell = 4f * u * (1f - u);
                Vector3 p = Vector3.Lerp(a, b, u);
                p.y -= slack * .9f * bell;
                p += side * (Mathf.Sin(u * Mathf.PI * 3f) * slack * .08f * bell);
                if (p.y < floor) p.y = floor;
                pos[i] = prev[i] = p;
            }
        }

        private void Simulate(Vector3 a, Vector3 b, float segment, float t)
        {
            float floor = floorY + .08f;
            float time = Time.time * .7f;
            int last = count - 1;
            for (int i = 1; i < last; i++)
            {
                Vector3 p = pos[i];
                Vector3 v = (p - prev[i]) * damping;
                bool grounded = p.y <= floor + .02f;
                if (grounded) { v.x *= floorFriction; v.z *= floorFriction; if (v.y < 0f) v.y = 0f; }
                Vector3 acc = new Vector3(0f, -9.81f, 0f);
                if (!grounded && wobble > 0f)
                {
                    float n1 = Mathf.PerlinNoise(seed + i * .13f, time) - .5f;
                    float n2 = Mathf.PerlinNoise(seed + 50f + i * .13f, time) - .5f;
                    acc += (side * n1 + Vector3.up * n2 * .3f) * (2f * wobble);
                }
                prev[i] = p;
                pos[i] = p + v + acc * (Step * Step);
            }
            pos[0] = prev[0] = a; pos[last] = prev[last] = b;

            for (int k = 0; k < iterations; k++)
            {
                bool forward = (k & 1) == 0;   // alternate sweep direction so both ends pull evenly
                for (int s = 0; s < last; s++)
                {
                    int i = forward ? s : last - 1 - s;
                    Vector3 d = pos[i + 1] - pos[i];
                    float len = d.magnitude;
                    if (len <= segment || len < 1e-6f) continue;   // a chain can bunch up, it cannot stretch
                    Vector3 fix = d * ((len - segment) / len);
                    if (i == 0) pos[1] -= fix;
                    else if (i + 1 == last) pos[i] += fix;
                    else { pos[i] += fix * .5f; pos[i + 1] -= fix * .5f; }
                }
                for (int i = 1; i < last; i++) if (pos[i].y < floor) pos[i].y = floor;
            }

            // A heavily pulled chain is nearly a straight bar: pull the points toward the line in proportion
            // to the tension. Acts like a stiff spring, so a plucked taut chain vibrates and settles quickly.
            if (t > .01f && tautStiffness > 0f)
            {
                float k = tautStiffness * t;
                for (int i = 1; i < last; i++)
                {
                    Vector3 line = Vector3.Lerp(a, b, i / (float)last);
                    pos[i] += (line - pos[i]) * k;
                }
            }
        }

        private void Draw(Vector3 a)
        {
            int n = 0;
            float carry = 0f;
            Vector3 min = a, max = a;
            float scale = linkSpacing * 1.5f;
            // A chain under heavy load hums: every link trembles a little, most in the middle, fast.
            float shake = strain > .01f ? strain * trembleAmount : 0f, clock = Time.time * 52f;
            Vector3 upAxis = Vector3.Cross(side, (pos[count - 1] - a).normalized);
            for (int i = 1; i < count; i++)
            {
                Vector3 p0 = pos[i - 1], seg = pos[i] - p0;
                float len = seg.magnitude;
                if (len < 1e-4f) continue;
                Vector3 dir = seg / len;
                Vector3 up = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > .95f ? side : Vector3.up;
                // walk along the chain one link spacing at a time; `carry` is how far into this segment the next link sits
                // (a taut chain has segments shorter than a link, so most segments get no link and only pass the distance on)
                float d = carry;
                for (; d < len; d += linkSpacing)
                {
                    if (n >= matrices.Length) System.Array.Resize(ref matrices, matrices.Length * 2);
                    Vector3 p = p0 + dir * d;
                    if (shake > 0f)
                    {
                        float u = Mathf.Clamp01(n * linkSpacing / Mathf.Max(.01f, Vector3.Distance(a, pos[count - 1]))), bell = Mathf.Sin(Mathf.PI * u);
                        p += (side * Mathf.Sin(clock + n * .9f) + upAxis * Mathf.Sin(clock * 1.37f + n * 1.3f) * .6f) * (shake * bell);
                    }
                    Quaternion rot = Quaternion.LookRotation(dir, up) * Quaternion.AngleAxis((n & 1) * 90f, Vector3.forward);
                    matrices[n++] = Matrix4x4.TRS(p, rot, Vector3.one * scale);
                    min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                }
                carry = d - len;
            }
            if (n == 0) return;
            var rp = new RenderParams(instanced)
            {
                shadowCastingMode = ShadowCastingMode.On,
                receiveShadows = true,
                layer = gameObject.layer,
                worldBounds = new Bounds((min + max) * .5f, (max - min) + Vector3.one)
            };
            Graphics.RenderMeshInstanced(rp, linkMesh, 0, matrices, n);
        }

        // An oval ring, 1 unit long along Z.
        private static Mesh BuildLinkMesh()
        {
            const int major = 16, minor = 6;
            const float rx = .22f, rz = .42f, wire = .075f;
            var verts = new Vector3[major * minor];
            var tris = new int[major * minor * 6];
            for (int i = 0; i < major; i++)
            {
                float t = i / (float)major * Mathf.PI * 2f;
                Vector3 c = new Vector3(Mathf.Cos(t) * rx, 0f, Mathf.Sin(t) * rz);
                Vector3 tangent = new Vector3(-Mathf.Sin(t) * rx, 0f, Mathf.Cos(t) * rz).normalized;
                Vector3 outward = Vector3.Cross(tangent, Vector3.up).normalized;
                for (int j = 0; j < minor; j++)
                {
                    float s = j / (float)minor * Mathf.PI * 2f;
                    verts[i * minor + j] = c + (outward * Mathf.Cos(s) + Vector3.up * Mathf.Sin(s)) * wire;
                }
            }
            int k = 0;
            for (int i = 0; i < major; i++)
                for (int j = 0; j < minor; j++)
                {
                    int a = i * minor + j, b = ((i + 1) % major) * minor + j;
                    int c = ((i + 1) % major) * minor + (j + 1) % minor, d = i * minor + (j + 1) % minor;
                    tris[k++] = a; tris[k++] = d; tris[k++] = b;
                    tris[k++] = b; tris[k++] = d; tris[k++] = c;
                }
            var mesh = new Mesh { name = "Cerberus chain link", vertices = verts, triangles = tris };
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }
    }
}
