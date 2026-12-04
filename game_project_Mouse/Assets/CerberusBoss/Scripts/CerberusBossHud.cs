using UnityEngine;
using UnityEngine.UI;

namespace CerberusBoss
{
    /// <summary>
    /// Boss health bar in the style of action games (Souls / Monster Hunter family), top center of the screen:
    /// - boss name plate and a long framed bar that fills up when the fight starts,
    /// - red fill with a yellow "recent damage" chip that holds, then drains,
    /// - white flash on every hit, the combo damage number next to the name (fades after a pause),
    /// - a gold notch where the boss collapses (dims once used), low-HP pulse, "enraged" name,
    /// - a large defeat banner when the boss falls, a red one when the team is wiped out,
    /// - the objective line and the team's remaining faints under the bar, and big center callouts
    ///   ("약점 노출!", "쓰러졌다!") that fade by themselves.
    /// Built in code (uGUI), no assets needed. One per client, driven by CerberusChainEncounter.
    /// </summary>
    public sealed class CerberusBossHud : MonoBehaviour
    {
        private const float BarWidth = 860f, BarHeight = 20f, Top = 26f;
        private static readonly Color Red = new Color(.70f, .09f, .06f), RedHi = new Color(.98f, .36f, .22f);
        private static readonly Color Chip = new Color(1f, .78f, .25f), Gold = new Color(.86f, .69f, .38f);

        private Canvas canvas;
        private CanvasGroup group;
        private RectTransform fill, chip, flash, notch;
        private Image fillImage, flashImage, notchImage, frameGlow;
        private Text nameText, comboText, bannerText, bannerSub, objectiveText, faintsText, calloutTitle, calloutSub;
        private CanvasGroup bannerGroup, calloutGroup;
        private float calloutAt = -10f, calloutHold = 2.2f;
        private Font font;

        private float shown, target, chipFraction = 1f, chipHoldUntil, flashUntil, comboUntil, introFill;
        private int combo, lastHealth = -1;
        private bool visible, defeated;
        private float defeatedAt = -1f;

        public static CerberusBossHud Create(Transform parent)
        {
            var go = new GameObject("Cerberus boss HUD");
            go.transform.SetParent(parent, false);
            return go.AddComponent<CerberusBossHud>();
        }

        private void Awake() { Build(); SetVisible(false, true); }

        private void OnDestroy() { if (font) Destroy(font); if (canvas) Destroy(canvas.gameObject); }

        // ---------------------------------------------------------------- API
        public void SetVisible(bool on, bool instant = false)
        {
            if (on && !visible) { introFill = 0f; chipFraction = 0f; shown = 0f; }   // fill-up animation on appear
            visible = on;
            if (instant && group) group.alpha = on ? 1f : 0f;
        }

        /// <param name="collapseFraction">where the collapse notch sits (0..1)</param>
        public void SetState(int health, int maxHealth, bool enraged, float collapseFraction, bool collapseUsed)
        {
            if (maxHealth <= 0) return;
            target = Mathf.Clamp01(health / (float)maxHealth);
            if (lastHealth >= 0 && health < lastHealth)
            {
                int dmg = lastHealth - health;
                combo = Time.unscaledTime < comboUntil ? combo + dmg : dmg;
                comboUntil = Time.unscaledTime + 1.6f;
                chipHoldUntil = Time.unscaledTime + .65f;
                flashUntil = Time.unscaledTime + .09f;
            }
            lastHealth = health;
            nameText.text = enraged ? "분노한 케르베로스" : "케르베로스";
            nameText.color = enraged ? new Color(1f, .55f, .35f) : new Color(.96f, .91f, .80f);
            notch.anchoredPosition = new Vector2(BarWidth * collapseFraction, 0f);
            notchImage.color = collapseUsed ? new Color(1f, 1f, 1f, .18f) : Gold;
        }

        public void ShowDefeat()
        {
            if (defeated) return;
            defeated = true; defeatedAt = Time.unscaledTime;
            bannerText.text = "케르베로스 처치"; bannerText.color = new Color(1f, .86f, .5f);
            bannerSub.text = "지옥문의 파수견이 쓰러졌다";
        }

        /// <summary>The team ran out of faints: red banner (same timing as the defeat banner, a little sooner).</summary>
        public void ShowWipe()
        {
            defeated = true; defeatedAt = Time.unscaledTime - .8f;
            bannerText.text = "전멸"; bannerText.color = new Color(1f, .32f, .25f);
            bannerSub.text = "케르베로스에게 패배했다 — 입구에서 다시 도전하자";
            calloutAt = -10f;
        }

        /// <summary>Objective under the bar ("" hides it). Shown with the bar.</summary>
        public void SetObjective(string text)
        {
            if (objectiveText.text != text) objectiveText.text = text;
        }

        /// <summary>Team faints left out of max (left &lt; 0 or max 0: hidden).</summary>
        public void SetFaints(int left, int max)
        {
            if (left < 0 || max <= 0) { faintsText.text = ""; return; }
            var sb = new System.Text.StringBuilder("남은 기회  ");
            for (int i = 0; i < max; i++) sb.Append(i < left ? "● " : "○ ");
            string t = sb.ToString().TrimEnd();
            if (faintsText.text != t) faintsText.text = t;
            faintsText.color = left <= 1 ? new Color(1f, .45f, .38f) : new Color(.95f, .9f, .82f);
        }

        /// <summary>Big text in the upper middle of the screen that fades in, holds and fades out.</summary>
        public void Callout(string title, string sub, Color color, float delay = 0f)
        {
            calloutTitle.text = title; calloutTitle.color = color;
            calloutSub.text = sub;
            calloutAt = Time.unscaledTime + delay;
            calloutHold = 2.2f + sub.Length * .03f;
        }

        /// <summary>A callout is on screen (markers keep out of its way).</summary>
        public bool CalloutVisible => calloutGroup && calloutGroup.alpha > .01f;

        public void ResetFight() { defeated = false; defeatedAt = -1f; lastHealth = -1; combo = 0; bannerGroup.alpha = 0f; }

        private void UpdateCallout()
        {
            float t = Time.unscaledTime - calloutAt;
            float a = t < 0f ? 0f : t < .25f ? t / .25f : t < calloutHold ? 1f : Mathf.Max(0f, 1f - (t - calloutHold) / .6f);
            calloutGroup.alpha = a;
            float s = 1f + .12f * Mathf.Clamp01(1f - t / .25f);
            calloutTitle.rectTransform.localScale = new Vector3(s, s, 1f);
        }

        // ---------------------------------------------------------------- update
        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            group.alpha = Mathf.MoveTowards(group.alpha, visible ? 1f : 0f, dt * (visible ? 2.5f : 1.2f));
            UpdateCallout();
            if (!visible && group.alpha <= 0f) { UpdateBanner(); return; }

            // appear: the bar sweeps from empty to the current value (like the boss "waking up")
            introFill = Mathf.MoveTowards(introFill, 1f, dt / 1.1f);
            float goal = Mathf.Min(target, Mathf.SmoothStep(0f, 1f, introFill));
            shown = introFill < 1f ? goal : Mathf.MoveTowards(shown, target, dt * 2.5f);
            if (chipFraction < shown || introFill < 1f) chipFraction = shown;
            else if (Time.unscaledTime >= chipHoldUntil) chipFraction = Mathf.MoveTowards(chipFraction, shown, dt * .45f);

            fill.sizeDelta = new Vector2(BarWidth * shown, fill.sizeDelta.y);
            chip.sizeDelta = new Vector2(BarWidth * chipFraction, chip.sizeDelta.y);
            flash.sizeDelta = new Vector2(BarWidth * shown, flash.sizeDelta.y);
            flashImage.color = new Color(1f, 1f, 1f, Time.unscaledTime < flashUntil ? .75f : Mathf.MoveTowards(flashImage.color.a, 0f, dt * 6f));

            // low health: the red pulses brighter
            float low = shown < .25f ? .5f + .5f * Mathf.Sin(Time.unscaledTime * 6f) : 0f;
            fillImage.color = Color.Lerp(Color.white, new Color(1.25f, .85f, .85f), low * .6f);
            frameGlow.color = new Color(1f, .35f, .1f, low * .35f);

            bool comboOn = combo > 0 && Time.unscaledTime < comboUntil;
            comboText.text = combo.ToString();
            comboText.color = new Color(1f, .92f, .7f, comboOn ? Mathf.Clamp01((comboUntil - Time.unscaledTime) / .4f) : 0f);
            UpdateBanner();
        }

        private void UpdateBanner()
        {
            if (!defeated) { bannerGroup.alpha = 0f; return; }
            float t = Time.unscaledTime - defeatedAt;
            bannerGroup.alpha = t < 1.2f ? 0f : t < 2f ? (t - 1.2f) / .8f : t < 6f ? 1f : Mathf.Max(0f, 1f - (t - 6f) / 1.2f);
            float s = 1f + .06f * Mathf.Clamp01(1f - (t - 1.2f) / 2f);
            bannerText.rectTransform.localScale = new Vector3(s, s, 1f);
            if (t > 3f) visible = false;
        }

        // ---------------------------------------------------------------- build
        private void Build()
        {
            font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Arial" }, 32);
            var cgo = new GameObject("Cerberus Boss HUD Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            cgo.transform.SetParent(transform, false);
            canvas = cgo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 75;
            var scaler = cgo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = .5f;
            var root = Rect("Boss bar", canvas.transform, new Vector2(.5f, 1f), new Vector2(.5f, 1f), new Vector2(0f, -Top), new Vector2(BarWidth + 60f, 92f));
            root.pivot = new Vector2(.5f, 1f);
            group = root.gameObject.AddComponent<CanvasGroup>();   // the defeat banner keeps its own fade
            group.interactable = false; group.blocksRaycasts = false;

            // soft dark band behind everything so the bar reads on any background
            var band = Img("Backdrop", root, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Soft(), new Color(0f, 0f, 0f, .55f));
            band.rectTransform.offsetMin = new Vector2(-80f, -14f); band.rectTransform.offsetMax = new Vector2(80f, 10f);

            nameText = Label("Name", root, "케르베로스", 30, TextAnchor.LowerLeft, new Vector2(30f, -6f), new Vector2(600f, 40f));
            comboText = Label("Combo damage", root, "", 26, TextAnchor.LowerRight, new Vector2(-30f, -8f), new Vector2(240f, 38f), right: true);

            // frame (gold hairline + dark iron), then the bar track
            var frame = Rect("Frame", root, new Vector2(.5f, 0f), new Vector2(.5f, 0f), new Vector2(0f, 18f), new Vector2(BarWidth + 10f, BarHeight + 10f));
            frameGlow = Img("Glow", frame, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Rounded(8, 0f), new Color(1f, .35f, .1f, 0f));
            frameGlow.rectTransform.offsetMin = new Vector2(-6f, -6f); frameGlow.rectTransform.offsetMax = new Vector2(6f, 6f);
            Img("Gold", frame, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Rounded(6, 0f), Gold);
            var iron = Img("Iron", frame, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Rounded(5, 0f), new Color(.10f, .08f, .08f));
            iron.rectTransform.offsetMin = new Vector2(2f, 2f); iron.rectTransform.offsetMax = new Vector2(-2f, -2f);

            var track = Rect("Track", frame, new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(BarWidth, BarHeight));
            track.gameObject.AddComponent<RectMask2D>();
            Img("Empty", track, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, null, new Color(.16f, .03f, .03f, .95f));
            chip = Bar("Recent damage", track, Gradient(Chip, new Color(.85f, .45f, .08f)), Color.white);
            fill = Bar("Health", track, Gradient(RedHi, Red), Color.white);
            fillImage = fill.GetComponent<Image>();
            flash = Bar("Hit flash", track, null, new Color(1f, 1f, 1f, 0f));
            flashImage = flash.GetComponent<Image>();
            Img("Shine", track, new Vector2(0f, .55f), Vector2.one, Vector2.zero, Vector2.zero, null, new Color(1f, 1f, 1f, .07f));

            var notchRect = Rect("Collapse notch", track, new Vector2(0f, .5f), new Vector2(0f, .5f), Vector2.zero, new Vector2(3f, BarHeight + 10f));
            notch = notchRect; notchImage = notchRect.gameObject.AddComponent<Image>(); notchImage.color = Gold;
            // small diamond end caps
            Cap(frame, -1f); Cap(frame, 1f);

            // objective line and faints under the bar
            objectiveText = Label("Objective", root, "", 22, TextAnchor.MiddleCenter, new Vector2(0f, -70f), new Vector2(1400f, 30f), center: true);
            objectiveText.color = new Color(1f, .9f, .68f);
            faintsText = Label("Faints", root, "", 17, TextAnchor.MiddleCenter, new Vector2(0f, -98f), new Vector2(600f, 24f), center: true);

            // callout (upper middle of the screen)
            var co = Rect("Callout", canvas.transform, new Vector2(.5f, .5f), new Vector2(.5f, .5f), new Vector2(0f, 250f), new Vector2(1400f, 160f));
            calloutGroup = co.gameObject.AddComponent<CanvasGroup>(); calloutGroup.alpha = 0f;
            calloutGroup.interactable = false; calloutGroup.blocksRaycasts = false;
            var coBand = Img("Band", co, new Vector2(0f, .5f), new Vector2(1f, .5f), Vector2.zero, new Vector2(-300f, 120f), Soft(), new Color(0f, 0f, 0f, .5f));
            coBand.rectTransform.anchoredPosition = new Vector2(0f, -6f);
            calloutTitle = Label("Title", co, "", 54, TextAnchor.MiddleCenter, new Vector2(0f, 16f), new Vector2(1400f, 70f), center: true);
            calloutSub = Label("Sub", co, "", 25, TextAnchor.MiddleCenter, new Vector2(0f, -36f), new Vector2(1400f, 36f), center: true);
            calloutSub.color = new Color(.96f, .92f, .84f);

            // defeat banner (center of screen)
            var b = Rect("Defeat banner", canvas.transform, new Vector2(.5f, .5f), new Vector2(.5f, .5f), new Vector2(0f, 90f), new Vector2(1400f, 220f));
            bannerGroup = b.gameObject.AddComponent<CanvasGroup>(); bannerGroup.alpha = 0f;
            bannerGroup.interactable = false; bannerGroup.blocksRaycasts = false;
            var stripe = Img("Stripe", b, new Vector2(0f, .5f), new Vector2(1f, .5f), Vector2.zero, new Vector2(0f, 130f), Soft(), new Color(0f, 0f, 0f, .6f));
            stripe.rectTransform.anchoredPosition = Vector2.zero;
            bannerText = Label("Title", b, "케르베로스 처치", 76, TextAnchor.MiddleCenter, new Vector2(0f, 14f), new Vector2(1400f, 100f), center: true);
            bannerText.color = new Color(1f, .86f, .5f);
            bannerSub = Label("Sub", b, "지옥문의 파수견이 쓰러졌다", 28, TextAnchor.MiddleCenter, new Vector2(0f, -46f), new Vector2(1400f, 40f), center: true);
            bannerSub.color = new Color(.95f, .9f, .82f);
        }

        private RectTransform Bar(string n, RectTransform parent, Sprite sprite, Color c)
        {
            var img = Img(n, parent, new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(BarWidth, 0f), sprite, c);
            var r = img.rectTransform; r.pivot = new Vector2(0f, .5f); r.anchoredPosition = Vector2.zero;
            return r;
        }

        private void Cap(RectTransform frame, float side)
        {
            var r = Rect(side < 0 ? "Cap L" : "Cap R", frame, new Vector2(side < 0 ? 0f : 1f, .5f), new Vector2(side < 0 ? 0f : 1f, .5f), new Vector2(side * 4f, 0f), new Vector2(18f, 18f));
            r.localRotation = Quaternion.Euler(0f, 0f, 45f);
            var img = r.gameObject.AddComponent<Image>(); img.color = Gold;
            var inner = Img("Inner", r, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, null, new Color(.35f, .07f, .05f));
            inner.rectTransform.offsetMin = new Vector2(4f, 4f); inner.rectTransform.offsetMax = new Vector2(-4f, -4f);
        }

        private static RectTransform Rect(string n, Transform parent, Vector2 aMin, Vector2 aMax, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(n, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var r = (RectTransform)go.transform;
            r.anchorMin = aMin; r.anchorMax = aMax; r.anchoredPosition = pos; r.sizeDelta = size;
            return r;
        }

        private static Image Img(string n, Transform parent, Vector2 aMin, Vector2 aMax, Vector2 pos, Vector2 size, Sprite sprite, Color c)
        {
            var r = Rect(n, parent, aMin, aMax, pos, size);
            var img = r.gameObject.AddComponent<Image>();
            img.sprite = sprite; img.color = c; img.raycastTarget = false;
            if (sprite && sprite.border != Vector4.zero) img.type = Image.Type.Sliced;
            return img;
        }

        private Text Label(string n, Transform parent, string value, int size, TextAnchor align, Vector2 pos, Vector2 dim, bool right = false, bool center = false)
        {
            var r = Rect(n, parent, center ? new Vector2(.5f, .5f) : right ? new Vector2(1f, 1f) : new Vector2(0f, 1f),
                center ? new Vector2(.5f, .5f) : right ? new Vector2(1f, 1f) : new Vector2(0f, 1f), pos, dim);
            r.pivot = center ? new Vector2(.5f, .5f) : right ? new Vector2(1f, 1f) : new Vector2(0f, 1f);
            var t = r.gameObject.AddComponent<Text>();
            t.font = font; t.fontSize = size; t.fontStyle = FontStyle.Bold; t.alignment = align; t.text = value;
            t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow; t.raycastTarget = false;
            var o = r.gameObject.AddComponent<Outline>(); o.effectColor = new Color(0f, 0f, 0f, .85f); o.effectDistance = new Vector2(1.5f, -1.5f);
            var s = r.gameObject.AddComponent<Shadow>(); s.effectColor = new Color(0f, 0f, 0f, .6f); s.effectDistance = new Vector2(0f, -3f);
            return t;
        }

        // ---------------------------------------------------------------- generated sprites
        private static Sprite Rounded(int radius, float _)
        {
            int n = radius * 2 + 4;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Cerberus HUD rounded" };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float cx = Mathf.Clamp(x + .5f, radius, n - radius), cy = Mathf.Clamp(y + .5f, radius, n - radius);
                    float d = Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(cx, cy));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(radius - d + .5f)));
                }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(radius + 1, radius + 1, radius + 1, radius + 1));
        }

        private static Sprite Gradient(Color top, Color bottom)
        {
            var tex = new Texture2D(1, 16, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Cerberus HUD gradient" };
            for (int y = 0; y < 16; y++) tex.SetPixel(0, y, Color.Lerp(bottom, top, Mathf.Pow(y / 15f, .8f)));
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, 1, 16), new Vector2(.5f, .5f));
        }

        // Horizontal soft band: opaque in the middle, fading out at both ends and top/bottom.
        private static Sprite Soft()
        {
            const int w = 64, h = 16;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Cerberus HUD band" };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float ax = 1f - Mathf.Abs((x + .5f) / w * 2f - 1f), ay = 1f - Mathf.Abs((y + .5f) / h * 2f - 1f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, ax * 1.6f) * Mathf.SmoothStep(0f, 1f, ay * 1.4f)));
                }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(.5f, .5f));
        }
    }
}
