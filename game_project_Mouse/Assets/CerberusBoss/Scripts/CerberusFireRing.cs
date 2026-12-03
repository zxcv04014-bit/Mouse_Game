using UnityEngine;
using UnityEngine.Rendering;

namespace CerberusBoss
{
    /// <summary>
    /// Ring of fire that closes the fight area. SetBurning(true) makes it rise over riseSeconds,
    /// lights the glow lights and turns on an invisible wall so nobody (players or boss) can cross it.
    /// Everything is built in Awake; only radius and the additive material are stored in the scene.
    /// </summary>
    public sealed class CerberusFireRing : MonoBehaviour
    {
        [Min(5f)] public float radius = 32f;
        [Min(8)] public int wallSegments = 64;
        [Min(1f)] public float wallHeight = 4f;
        [Min(.1f)] public float riseSeconds = 1.2f;
        [Min(0f)] public float particlesPerSecond = 2600f;
        [Range(0, 24)] public int glowLights = 12;
        [Tooltip("Additive particle material (made by the setup menu). A runtime one is created if empty.")]
        public Material fireMaterial;

        private ParticleSystem fire;
        private Light[] lights;
        private Collider[] walls;
        private Material runtimeMaterial;
        private float level;
        private bool burning, wallsOn;

        public bool Burning => burning;
        public Material FireMaterial => runtimeMaterial;

        public void SetBurning(bool on) => burning = on;

        private void Awake()
        {
            runtimeMaterial = fireMaterial ? new Material(fireMaterial) : CreateAdditiveMaterial();
            runtimeMaterial.SetTexture("_BaseMap", SoftDot());
            BuildParticles();
            BuildLights();
            BuildWalls();
            Apply(0f);
        }

        private void OnDestroy() { if (runtimeMaterial) Destroy(runtimeMaterial); }

        private void Update()
        {
            level = Mathf.MoveTowards(level, burning ? 1f : 0f, Time.deltaTime / riseSeconds);
            Apply(level);
        }

        private void Apply(float l)
        {
            if (fire) { var em = fire.emission; em.rateOverTime = particlesPerSecond * l; }
            if (lights != null)
                for (int i = 0; i < lights.Length; i++)
                    lights[i].intensity = l * (2.6f + Mathf.PerlinNoise(Time.time * 5f, i * 1.7f) * 1.6f);
            bool wantWalls = burning && l > .3f;
            if (wantWalls != wallsOn && walls != null)
            {
                wallsOn = wantWalls;
                foreach (var w in walls) if (w) w.enabled = wallsOn;
            }
        }

        private void BuildParticles()
        {
            var go = new GameObject("Fire particles");
            go.transform.SetParent(transform, false);
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f); // circle shape lies flat on the floor
            fire = go.AddComponent<ParticleSystem>();
            var main = fire.main;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(.55f, 1.15f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(.9f, 2.1f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(1f, .62f, .22f, 1f);
            main.maxParticles = 5000;
            var em = fire.emission; em.rateOverTime = 0f;
            var shape = fire.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = radius; shape.radiusThickness = 0f; shape.arc = 360f;
            var vel = fire.velocityOverLifetime;
            vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-.35f, .35f);
            vel.y = new ParticleSystem.MinMaxCurve(1.6f, 3.8f);
            vel.z = new ParticleSystem.MinMaxCurve(-.35f, .35f);
            var col = fire.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(1f, .9f, .55f), 0f), new GradientColorKey(new Color(1f, .45f, .1f), .35f), new GradientColorKey(new Color(.6f, .08f, .02f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(.9f, .12f), new GradientAlphaKey(.5f, .6f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(g);
            var size = fire.sizeOverLifetime; size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, .3f));
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = runtimeMaterial;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            fire.Play();
        }

        private void BuildLights()
        {
            lights = new Light[glowLights];
            for (int i = 0; i < glowLights; i++)
            {
                float a = i / (float)glowLights * Mathf.PI * 2f;
                var go = new GameObject("Fire glow " + i);
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(Mathf.Cos(a) * radius, 1.5f, Mathf.Sin(a) * radius);
                var l = go.AddComponent<Light>();
                l.type = LightType.Point; l.color = new Color(1f, .5f, .16f); l.range = 14f; l.intensity = 0f;
                l.shadows = LightShadows.None;
                lights[i] = l;
            }
        }

        private void BuildWalls()
        {
            walls = new Collider[wallSegments];
            float chord = 2f * radius * Mathf.Sin(Mathf.PI / wallSegments) + .4f;
            for (int i = 0; i < wallSegments; i++)
            {
                float a = (i + .5f) / wallSegments * Mathf.PI * 2f;
                var go = new GameObject("Fire wall " + i);
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(Mathf.Cos(a) * radius, wallHeight * .5f, Mathf.Sin(a) * radius);
                go.transform.localRotation = Quaternion.LookRotation(new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)));
                var box = go.AddComponent<BoxCollider>();
                box.size = new Vector3(chord, wallHeight, .8f);
                box.enabled = false;
                walls[i] = box;
            }
        }

        public static Material CreateAdditiveMaterial()
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (!shader) shader = Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(shader) { name = "Cerberus fire (additive)" };
            MakeAdditive(m);
            return m;
        }

        public static void MakeAdditive(Material m)
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 2f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.One);
            m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            m.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
            m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            m.renderQueue = (int)RenderQueue.Transparent;
        }

        private static Texture2D softDot;
        public static Texture2D SoftDot()
        {
            if (softDot) return softDot;
            const int n = 64;
            softDot = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "Cerberus soft dot", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + .5f) / n * 2f - 1f, dy = (y + .5f) / n * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    a = a * a * (3f - 2f * a);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }
            softDot.SetPixels32(px); softDot.Apply(false, true);
            return softDot;
        }
    }
}
