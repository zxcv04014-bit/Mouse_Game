using UnityEngine;

namespace CerberusBossRoom
{
    /// <summary>Visual of one Cerberus key: hidden until its room is solved, then spins, bobs and glows.
    /// Collection is decided by <see cref="CerberusKeyRing"/> on the server.</summary>
    [DisallowMultipleComponent]
    public sealed class CerberusKeyPickup : MonoBehaviour
    {
        [SerializeField] private float spinDegreesPerSecond = 90f;
        [SerializeField] private float bobHeight = .15f;
        [SerializeField] private Color glowColor = new Color(1f, .72f, .3f);
        [SerializeField, Min(0f)] private float glowRange = 7f;

        private Renderer[] renderers;
        private Light glow;
        private Vector3 basePos, baseScale;
        private Quaternion baseRot;
        private bool visible, init;
        private float shownAt;

        private void Init()
        {
            if (init) return; init = true;
            renderers = GetComponentsInChildren<Renderer>(true);
            basePos = transform.position; baseRot = transform.rotation; baseScale = transform.localScale;
            var lg = new GameObject("KeyGlow"); lg.transform.SetParent(transform, false);
            glow = lg.AddComponent<Light>(); glow.type = LightType.Point; glow.color = glowColor;
            glow.range = glowRange; glow.intensity = 2.5f; glow.shadows = LightShadows.None;
        }

        public void SetVisible(bool show, bool instant)
        {
            Init();
            if (show && !visible) shownAt = instant ? -10f : Time.time;
            visible = show;
            foreach (var r in renderers) if (r) r.enabled = show;
            if (glow) glow.enabled = show;
        }

        private void Update()
        {
            if (!init || !visible) return;
            float appear = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Time.time - shownAt) / .8f));
            transform.position = basePos + Vector3.up * (Mathf.Sin(Time.time * 2f) * bobHeight + (1f - appear) * -1.2f);
            transform.rotation = Quaternion.AngleAxis(Time.time * spinDegreesPerSecond, Vector3.up) * baseRot;
            transform.localScale = baseScale * Mathf.Max(.05f, appear);
        }
    }
}
