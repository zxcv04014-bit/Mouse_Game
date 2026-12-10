using UnityEngine;

namespace CerberusBoss
{
    /// <summary>
    /// A fireball spat by a head: flies in an arc from the jaw to a spot on the floor in a fixed time, trailing fire.
    /// Purely cosmetic (the server lands the hit and sends the explosion); every client flies its own.
    /// </summary>
    public sealed class CerberusFireball : MonoBehaviour
    {
        private Vector3 from, to;
        private float flight, t, arc;
        private ParticleSystem trail, core;
        private Light glow;
        private bool landed;

        public static void Launch(Vector3 from, Vector3 to, float flight, Material mat)
        {
            var go = new GameObject("Cerberus fireball");
            go.transform.position = from;
            var f = go.AddComponent<CerberusFireball>();
            f.from = from; f.to = to; f.flight = Mathf.Max(.1f, flight);
            f.arc = 2.5f + Vector3.Distance(from, to) * .12f;
            f.core = Particles(go.transform, mat, ParticleSystemSimulationSpace.Local, 45f, new Vector2(.18f, .3f), new Vector2(0f, .4f), new Vector2(.9f, 1.4f));
            f.trail = Particles(go.transform, mat, ParticleSystemSimulationSpace.World, 90f, new Vector2(.3f, .5f), new Vector2(.2f, .8f), new Vector2(.45f, .9f));
            var l = new GameObject("Glow").AddComponent<Light>();
            l.transform.SetParent(go.transform, false);
            l.type = LightType.Point; l.color = new Color(1f, .5f, .15f); l.range = 6f; l.intensity = 3f; l.shadows = LightShadows.None;
            f.glow = l;
        }

        private void Update()
        {
            if (landed) return;
            t += Time.deltaTime / flight;
            float k = Mathf.Clamp01(t);
            transform.position = Vector3.Lerp(from, to, k) + Vector3.up * (arc * 4f * k * (1f - k));
            if (glow) glow.intensity = 2.6f + Mathf.PerlinNoise(Time.time * 12f, 0f) * 1.2f;
            if (k < 1f) return;
            landed = true;
            if (core) core.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (trail) trail.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (glow) Destroy(glow.gameObject);
            Destroy(gameObject, .6f);
        }

        private static ParticleSystem Particles(Transform parent, Material mat, ParticleSystemSimulationSpace space, float rate, Vector2 life, Vector2 speed, Vector2 size)
        {
            var go = new GameObject(space == ParticleSystemSimulationSpace.Local ? "Core" : "Trail");
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true; main.playOnAwake = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(life.x, life.y);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, .8f, .35f), new Color(1f, .35f, .06f));
            main.simulationSpace = space;
            var em = ps.emission; em.rateOverTime = rate;
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = .25f;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(new Color(1f, .9f, .6f), 0f), new GradientColorKey(new Color(1f, .35f, .05f), .55f), new GradientColorKey(new Color(.35f, .05f, .02f), 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(.7f, .6f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sz = ps.sizeOverLifetime; sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, .3f));
            if (mat) go.GetComponent<ParticleSystemRenderer>().sharedMaterial = mat;
            ps.Play();
            return ps;
        }
    }
}
