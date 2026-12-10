using UnityEngine;

namespace ForestTemple
{
    /// <summary>
    /// Forest "[E] ..." interaction prompt, drawn in OnGUI (Repaint only). When it appears it pops up from a little below
    /// with a small bounce; the key cap then breathes (soft glow pulsing behind it). One instance per prompt owner.
    /// </summary>
    public sealed class ForestKeyPrompt
    {
        private const float PopSeconds = .42f;
        private static Texture2D roundTex, glowTex;
        private static GUIStyle labelStyle, keyStyle;
        private float shownAt = -1f;

        public void Draw(bool visible, string key, string label, float yFraction = .79f)
            => DrawAt(visible, key, label, Screen.height * yFraction);

        /// <summary>Same prompt, centred horizontally at a screen y in pixels.</summary>
        public void DrawAt(bool visible, string key, string label, float centerY)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!visible) { shownAt = -1f; return; }
            float now = Time.unscaledTime;
            if (shownAt < 0f) shownAt = now;
            Init();

            float t = Mathf.Clamp01((now - shownAt) / PopSeconds);
            // Back-out ease: overshoots a little, then settles. Rises from 22 px below and fades in fast.
            float c1 = 1.9f, c3 = c1 + 1f;
            float ease = 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
            float scale = Mathf.LerpUnclamped(.55f, 1f, ease);
            float rise = (1f - ease) * 22f;
            float alpha = Mathf.Clamp01(t / .3f);
            float breathe = .5f + .5f * Mathf.Sin((now - shownAt) * 3.2f - 1.2f);

            float ui = Mathf.Clamp(Screen.height / 900f, .8f, 1.6f);
            labelStyle.fontSize = Mathf.RoundToInt(19 * ui);
            keyStyle.fontSize = Mathf.RoundToInt(19 * ui);
            var content = new GUIContent(label);
            Vector2 labelSize = labelStyle.CalcSize(content);
            float cap = 34f * ui, gap = 10f * ui;
            float width = cap + gap + labelSize.x;
            float cy = centerY + rise;
            float left = (Screen.width - width) * .5f;

            Matrix4x4 old = GUI.matrix;
            Vector2 pivot = new Vector2(Screen.width * .5f, cy);
            GUIUtility.ScaleAroundPivot(new Vector2(scale, scale), pivot);

            // Breathing glow behind the key cap.
            var capRect = new Rect(left, cy - cap * .5f, cap, cap);
            float glow = (8f + 6f * breathe) * ui;
            GUI.color = new Color(1f, .78f, .35f, alpha * (.25f + .4f * breathe));
            GUI.DrawTexture(new Rect(capRect.x - glow, capRect.y - glow, capRect.width + glow * 2f, capRect.height + glow * 2f), glowTex);
            // Key cap: dark stone with a warm rim, slightly brighter on the in-breath.
            GUI.color = new Color(1f, .86f, .55f, alpha);
            GUI.DrawTexture(capRect, roundTex);
            float rim = 2.5f * ui;
            GUI.color = Color.Lerp(new Color(.20f, .14f, .09f, alpha), new Color(.34f, .24f, .13f, alpha), breathe);
            GUI.DrawTexture(new Rect(capRect.x + rim, capRect.y + rim, capRect.width - rim * 2f, capRect.height - rim * 2f), roundTex);
            GUI.color = new Color(1f, .9f, .62f, alpha);
            GUI.Label(capRect, key, keyStyle);

            // Label with a soft shadow.
            var labelRect = new Rect(capRect.xMax + gap, cy - labelSize.y * .5f, labelSize.x + 4f, labelSize.y);
            GUI.color = new Color(0f, 0f, 0f, .65f * alpha);
            GUI.Label(new Rect(labelRect.x + 2f, labelRect.y + 2f, labelRect.width, labelRect.height), content, labelStyle);
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.Label(labelRect, content, labelStyle);

            GUI.color = Color.white;
            GUI.matrix = old;
        }

        private static void Init()
        {
            if (!roundTex) roundTex = MakeRound(64, 14f, 1.5f);
            if (!glowTex) glowTex = MakeRound(64, 30f, 22f);
            labelStyle ??= new GUIStyle { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleLeft, normal = { textColor = new Color(1f, .90f, .68f) } };
            keyStyle ??= new GUIStyle { font = MouseUiFont.Shared, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
        }

        // White rounded square with a soft edge (radius and feather in pixels).
        private static Texture2D MakeRound(int size, float radius, float feather)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color32[size * size];
            float half = size * .5f, inner = half - radius;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(0f, Mathf.Abs(x + .5f - half) - inner), dy = Mathf.Max(0f, Mathf.Abs(y + .5f - half) - inner);
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01((radius - dist) / Mathf.Max(.5f, feather));
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }
    }
}
