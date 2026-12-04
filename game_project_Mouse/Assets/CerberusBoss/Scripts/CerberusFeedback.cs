using CerberusBossRoom;
using UnityEngine;
using UnityEngine.Rendering;

namespace CerberusBoss
{
    /// <summary>
    /// Local "game feel" helpers for the Cerberus fight (each client calls them from RPCs it already receives):
    /// - camera shake: trauma model (shake = trauma^2, decays), applied to whatever game camera is rendering,
    ///   only for the duration of that render (the team's camera scripts never see the offset);
    /// - particle bursts: dust puffs and hit sparks, built in code and destroyed when done;
    /// - 3D one-shots with a little pitch variation, and 2D stings.
    /// </summary>
    public static class CerberusFeedback
    {
        // ------------------------------------------------------------ camera shake
        private const float MaxAngle = 2.4f, MaxOffset = .14f, Decay = 1.5f, Frequency = 22f;
        private static float trauma, lastDecay;
        private static bool hooked;
        private static Camera shaken;
        private static Vector3 savedPosition;
        private static Quaternion savedRotation;

        /// <summary>Add shake (0..1). Big hits ~.5, a step ~.12.</summary>
        public static void Shake(float amount)
        {
            if (amount <= 0f) return;
            Hook();
            Decayed();
            trauma = Mathf.Clamp01(trauma + amount);
        }

        /// <summary>Shake that fades out with the local camera's distance from <paramref name="source"/>.</summary>
        public static void ShakeFrom(Vector3 source, float amount, float radius)
        {
            var cam = Camera.main;
            Vector3 me = CerberusPuzzleUtil.LocalPlayer ? CerberusPuzzleUtil.LocalPlayer.position : cam ? cam.transform.position : source;
            float d = Vector3.Distance(me, source);
            Shake(amount * Mathf.Clamp01(1f - d / Mathf.Max(.1f, radius)));
        }

        private static void Hook()
        {
            if (hooked) return;
            hooked = true;
            RenderPipelineManager.beginCameraRendering += BeginCamera;
            RenderPipelineManager.endCameraRendering += EndCamera;
        }

        private static void Decayed()
        {
            float now = Time.unscaledTime;
            trauma = Mathf.Max(0f, trauma - (now - lastDecay) * Decay);
            lastDecay = now;
        }

        private static void BeginCamera(ScriptableRenderContext context, Camera cam)
        {
            if (shaken || !cam || cam.cameraType != CameraType.Game || cam.targetTexture) return;
            Decayed();
            if (trauma <= 0f) return;
            float s = trauma * trauma, t = Time.unscaledTime * Frequency;
            var tr = cam.transform;
            shaken = cam; savedPosition = tr.position; savedRotation = tr.rotation;
            var angles = new Vector3(Noise(t, 1f), Noise(t, 2f), Noise(t, 3f) * .6f) * (MaxAngle * s);
            var offset = new Vector3(Noise(t, 4f), Noise(t, 5f), 0f) * (MaxOffset * s);
            tr.SetPositionAndRotation(savedPosition + savedRotation * offset, savedRotation * Quaternion.Euler(angles));
        }

        private static void EndCamera(ScriptableRenderContext context, Camera cam)
        {
            if (!shaken || cam != shaken) return;
            if (cam) cam.transform.SetPositionAndRotation(savedPosition, savedRotation);
            shaken = null;
        }

        private static float Noise(float t, float seed) => Mathf.PerlinNoise(t, seed * 7.31f) * 2f - 1f;

        // ------------------------------------------------------------ particles
        private static Material dustMaterial, sparkMaterial;

        /// <summary>Soft brown-grey dust puff on the floor (bites, steps, collapse).</summary>
        public static void Dust(Vector3 position, float radius, int count, float size = 1.3f)
        {
            if (!dustMaterial) dustMaterial = ParticleMaterial(false);
            Burst("Cerberus dust", position, dustMaterial, count, radius, new Vector2(1.2f, 3.2f), new Vector2(size * .6f, size * 1.4f),
                new Vector2(.7f, 1.4f), new Color(.42f, .36f, .31f, .55f), new Color(.30f, .26f, .23f, 0f), -.15f, ParticleSystemShapeType.Circle);
        }

        /// <summary>Bright spray of sparks (head hits, chain lock).</summary>
        public static void Sparks(Vector3 position, Color color, int count, float speed = 7f)
        {
            if (!sparkMaterial) sparkMaterial = ParticleMaterial(true);
            Burst("Cerberus sparks", position, sparkMaterial, count, .15f, new Vector2(speed * .5f, speed), new Vector2(.08f, .22f),
                new Vector2(.18f, .4f), color, new Color(color.r, color.g * .5f, color.b * .3f, 0f), 1.2f, ParticleSystemShapeType.Sphere);
        }

        private static void Burst(string name, Vector3 position, Material material, int count, float radius, Vector2 speed, Vector2 size,
            Vector2 life, Color from, Color to, float gravity, ParticleSystemShapeType shapeType)
        {
            if (!material || count <= 0) return;
            var go = new GameObject(name);
            go.transform.SetPositionAndRotation(position, shapeType == ParticleSystemShapeType.Circle ? Quaternion.Euler(-90f, 0f, 0f) : Quaternion.identity);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false; main.duration = .1f; main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = from;
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 0f; em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
            var shape = ps.shape; shape.shapeType = shapeType; shape.radius = radius;
            if (shapeType == ParticleSystemShapeType.Circle) shape.radiusThickness = 1f;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(from, 0f), new GradientColorKey(to, 1f) },
                      new[] { new GradientAlphaKey(from.a, 0f), new GradientAlphaKey(from.a * .8f, .4f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(g);
            var sizeLife = ps.sizeOverLifetime; sizeLife.enabled = true;
            sizeLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, gravity < 0f ? .6f : 1f, 1f, gravity < 0f ? 1.6f : .3f));
            var limit = ps.limitVelocityOverLifetime; limit.enabled = true; limit.limit = speed.y; limit.dampen = gravity < 0f ? .25f : .05f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            if (gravity > 0f) { r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = .06f; r.lengthScale = 1.5f; }
            ps.Play();
            Object.Destroy(go, life.y + .3f);
        }

        private static Material ParticleMaterial(bool additive)
        {
            var m = CerberusFireRing.CreateAdditiveMaterial();
            if (!m.shader) return null;
            m.name = additive ? "Cerberus sparks (additive)" : "Cerberus dust (alpha)";
            m.SetTexture("_BaseMap", CerberusFireRing.SoftDot());
            if (!additive)
            {
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            }
            return m;
        }

        // ------------------------------------------------------------ sound
        /// <summary>3D one-shot that carries across the arena (the boss is big), with a little pitch variation.</summary>
        public static void Sound(AudioClip clip, Vector3 position, float volume, float pitch = 1f, float jitter = .05f, float maxDistance = 75f)
        {
            if (!clip) return;
            GameSfx.PlayAt(clip, position, volume, pitch * (1f + Random.Range(-jitter, jitter)), 7f, maxDistance);
        }

        /// <summary>2D sound (stings, UI): same loudness wherever the player stands.</summary>
        public static AudioSource Sound2D(AudioClip clip, float volume)
        {
            if (!clip || volume <= 0f) return null;
            var go = new GameObject("SFX 2D (" + clip.name + ")");
            var s = go.AddComponent<AudioSource>();
            s.clip = clip; s.volume = volume; s.spatialBlend = 0f; s.playOnAwake = false; s.priority = 16;
            s.Play();
            Object.Destroy(go, clip.length + .1f);
            return s;
        }
    }
}
