using UnityEngine;
using UnityEngine.InputSystem;

namespace ForestTemple
{
    /// <summary>
    /// Stone picture sign at the start of a forest temple zone. Standing next to it shows "[E] look"; pressing E shows
    /// the zone's picture large on that player's own screen (nothing is networked), framed like the object it comes from:
    /// a wooden board that pops up from below for signs, a stone slab that rises heavily for the tablet.
    /// E, Esc, a click or walking away puts it away again.
    /// </summary>
    public sealed class ForestZoneSign : MonoBehaviour
    {
        public enum PanelStyle { Wood, Stone }
        [SerializeField] private Texture2D picture;
        [SerializeField, Tooltip("Wood: signs (board pops up from below). Stone: tablets (slab rises heavily).")] private PanelStyle panelStyle = PanelStyle.Wood;
        [SerializeField] private string title = "";
        [SerializeField, Min(.5f)] private float reach = 2.8f;
        [SerializeField] private Key key = Key.E;
        [SerializeField, Tooltip("Where reach is measured from (the board). Defaults to this transform.")] private Transform anchor;

        private NetworkMousePlayer local;
        private float nextScan;
        private bool near, open;
        private float shown;               // 0 = hidden, 1 = fully shown (animated, unscaled time)
        private static Texture2D woodTex, stoneTex, vignetteTex, softTex, dotTex;
        private static GUIStyle innerShadeStyle;
        private static AudioClip woodClack, stoneThud;
        private struct Mote { public Vector2 pos, vel; public float born, life, size, spin, angle; public Color color; }
        private readonly System.Collections.Generic.List<Mote> motes = new System.Collections.Generic.List<Mote>();
        private bool landed;
        private Rect lastPanel;
        private static GUIStyle woodStyle, stoneStyle, titleStyle, closeStyle;
        private float OpenSeconds => panelStyle == PanelStyle.Stone ? .7f : .38f;
        private float CloseSeconds => panelStyle == PanelStyle.Stone ? .35f : .22f;
        private readonly ForestKeyPrompt keyPrompt = new ForestKeyPrompt();
        private readonly ForestKeyPrompt closePrompt = new ForestKeyPrompt();

        private static ForestZoneSign openSign;   // only one picture at a time

        /// <summary>For signs built in code (the zone 1 hint tablet).</summary>
        public void Setup(Texture2D image, string caption, float reachDistance, string verb = null, PanelStyle style = PanelStyle.Wood)
        {
            picture = image; title = caption; reach = reachDistance; panelStyle = style;
            if (!string.IsNullOrEmpty(verb)) promptVerb = verb;
        }
        private string promptVerb = "표지판 보기";

        private void Update()
        {
            if (!local || !local.IsOwner)
            {
                if (Time.unscaledTime < nextScan) { near = false; return; }
                nextScan = Time.unscaledTime + 1f;
                local = null;
                foreach (var p in FindObjectsByType<NetworkMousePlayer>(FindObjectsSortMode.None))
                    if (p.IsSpawned && p.IsOwner) { local = p; break; }
                if (!local) { near = false; Close(); return; }
            }
            Vector3 from = anchor ? anchor.position : transform.position;
            Vector3 d = local.transform.position - from; d.y = 0f;
            near = d.magnitude <= reach && Mathf.Abs(local.transform.position.y - from.y) < 3f;

            var kb = Keyboard.current;
            bool pressed = kb != null && key != Key.None && kb[key].wasPressedThisFrame && !MouseRoomMenuView.CapturesGameplayInput;
            if (open)
            {
                bool dismiss = pressed || (kb != null && kb.escapeKey.wasPressedThisFrame)
                    || (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
                    || d.magnitude > reach + 1.5f;
                if (dismiss) Close();
            }
            else if (near && pressed && (openSign == null || openSign == this) && picture)
            {
                open = true; openSign = this; landed = false;
                PlayPanelSound(true);
            }
        }

        private void LateUpdate()
        {
            shown = Mathf.MoveTowards(shown, open ? 1f : 0f, Time.unscaledDeltaTime / (open ? OpenSeconds : CloseSeconds));
            if (!open && shown <= 0f && openSign == this) openSign = null;
        }

        // Starts hiding the panel; openSign is released once it is closed, so no other sign opens over it.
        private void Close()
        {
            if (open) PlayPanelSound(false);
            open = false;
        }

        private void OnDisable()
        {
            open = false; shown = 0f;
            if (openSign == this) openSign = null;
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            bool showPrompt = near && openSign == null && !open && shown <= 0f && Application.isFocused;
            string prompt = promptVerb + (string.IsNullOrEmpty(title) ? "" : " - " + title);
            if (MouseSceneTransition.IsTransitioning || !Application.isFocused) { keyPrompt.Draw(false, "", ""); return; }
            if (shown > 0f && picture) DrawPanel();
            keyPrompt.Draw(!open && showPrompt && !MouseRoomMenuView.CapturesGameplayInput, key.ToString(), prompt);
        }

        private static void InitPanels()
        {
            if (!woodTex) woodTex = Resources.Load<Texture2D>("ForestPanel_Wood");
            if (!stoneTex) stoneTex = Resources.Load<Texture2D>("ForestPanel_Stone");
            if (!vignetteTex) vignetteTex = MakeTex(256, (x, y) => { float r = Mathf.Sqrt(x * x + y * y) / 1.41f; return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.3f, 1f, r)); });
            if (!softTex) softTex = MakeTex(128, (x, y) => { float d = Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)); return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.45f, 1f, d)); });
            if (!dotTex) dotTex = MakeTex(32, (x, y) => 1f - Mathf.SmoothStep(0f, 1f, Mathf.Sqrt(x * x + y * y)));
            if (innerShadeStyle == null)
            {
                var shade = MakeTex(128, (x, y) => { float d = 1f - Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)); return Mathf.Pow(1f - Mathf.Clamp01(d / .55f), 2.2f); });
                innerShadeStyle = new GUIStyle { border = new RectOffset(40, 40, 40, 40), normal = { background = shade } };
            }
            if (woodStyle == null)
            {
                woodStyle = new GUIStyle { border = new RectOffset(60, 60, 60, 60), normal = { background = woodTex } };
                stoneStyle = new GUIStyle { border = new RectOffset(72, 72, 72, 72), normal = { background = stoneTex } };
                titleStyle = new GUIStyle { font = MouseUiFont.Shared, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                closeStyle = new GUIStyle { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter };
            }
        }

        // Wood: the board pops up from below the screen with a springy overshoot and a little tilt that settles; it drops
        // back down when closed. Stone: the slab rises slowly from a little below, settles with a short heavy shudder,
        // and sinks and fades when closed.
        private void DrawPanel()
        {
            InitPanels();
            bool stone = panelStyle == PanelStyle.Stone;
            float t = shown, ui = Mathf.Clamp(Screen.height / 900f, .75f, 1.6f);
            float offsetY, tilt = 0f, scale = 1f, alpha, shakeX = 0f;
            if (stone)
            {
                float e = open ? 1f - Mathf.Pow(1f - t, 4f) : t * t;
                offsetY = (1f - e) * 90f * ui;
                scale = Mathf.Lerp(1.05f, 1f, e);
                alpha = Mathf.Clamp01(t * 2.2f);
                if (open && t > .72f) shakeX = Mathf.Sin(t * 120f) * (1f - t) * 14f * ui;   // heavy landing
            }
            else
            {
                float c1 = 1.5f, c3 = c1 + 1f;
                float e = open ? 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f) : t * t;
                offsetY = (1f - e) * Screen.height * .75f;
                tilt = (1f - e) * -7f;
                alpha = Mathf.Clamp01(t * 4f);
            }

            // The world stays visible in the middle: a light overall dim plus a strong warm vignette toward the edges.
            float dim = Mathf.Clamp01(t * 1.6f);
            GUI.color = new Color(.05f, .035f, .02f, .38f * dim);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = new Color(.05f, .03f, .015f, .85f * dim);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), vignetteTex);

            float aspect = (float)picture.width / picture.height;
            // The tablet picture is itself a carved face, so the slab hugs it (no title, the close hint sits under the slab).
            float pad = (stone ? 34f : 62f) * ui, titleH = stone || string.IsNullOrEmpty(title) ? 0f : 52f * ui, footH = stone ? 0f : 38f * ui;
            float maxW = Screen.width * .78f - pad * 2f, maxH = Screen.height * .76f - pad * 2f - titleH - footH;
            float picW = Mathf.Min(maxW, maxH * aspect), picH = picW / aspect;
            float panelW = picW + pad * 2f, panelH = picH + pad * 2f + titleH + footH;
            var panel = new Rect((Screen.width - panelW) * .5f + shakeX, (Screen.height - panelH) * .5f + offsetY, panelW, panelH);

            Matrix4x4 old = GUI.matrix;
            Vector2 pivot = panel.center;
            if (tilt != 0f) GUIUtility.RotateAroundPivot(tilt, pivot);
            if (scale != 1f) GUIUtility.ScaleAroundPivot(new Vector2(scale, scale), pivot);

            // Drop shadow, then the board / slab (9-slice keeps the nails and carved corners square).
            float spread = 34f * ui;
            GUI.color = new Color(0f, 0f, 0f, .6f * alpha);
            GUI.DrawTexture(new Rect(panel.x - spread + 8f * ui, panel.y - spread + 18f * ui, panel.width + spread * 2f, panel.height + spread * 2f), softTex);
            GUI.color = new Color(1f, 1f, 1f, alpha);
            var style = stone ? stoneStyle : woodStyle;
            if (style.normal.background) style.Draw(panel, false, false, false, false);
            else { GUI.color = stone ? new Color(.68f, .65f, .57f, alpha) : new Color(.6f, .4f, .22f, alpha); GUI.DrawTexture(panel, Texture2D.whiteTexture); }

            Color fill = stone ? new Color(.93f, .91f, .84f, alpha) : new Color(1f, .93f, .76f, alpha);
            Color line = stone ? new Color(.22f, .2f, .17f, alpha) : new Color(.3f, .16f, .06f, alpha);
            float y = stone ? panel.y + pad : panel.y + pad * .55f;
            if (titleH > 0f)
            {
                titleStyle.fontSize = Mathf.RoundToInt(30 * ui);
                Outlined(new Rect(panel.x, y, panelW, titleH), title, titleStyle, fill, line, 2f * ui);
                y += titleH + 6f * ui;
            }
            var pr = new Rect(panel.x + pad, y, picW, picH);
            // The picture is set into the board / slab: a recessed lip around it, the panel's own grain faintly over it,
            // and a soft inner shadow on its edges, so it reads as painted on / carved into the material.
            var lip = new Rect(pr.x - 7f * ui, pr.y - 7f * ui, pr.width + 14f * ui, pr.height + 14f * ui);
            GUI.color = stone ? new Color(.3f, .29f, .26f, .8f * alpha) : new Color(.22f, .12f, .05f, .8f * alpha);
            if (!stone) GUI.DrawTexture(lip, softTex);
            GUI.color = stone ? new Color(.95f, .95f, .91f, alpha) : new Color(.98f, .93f, .84f, alpha);
            GUI.DrawTexture(pr, picture, ScaleMode.ScaleToFit);
            var grain = stone ? stoneTex : woodTex;
            if (grain)
            {
                GUI.color = new Color(1f, 1f, 1f, (stone ? .16f : .2f) * alpha);
                GUI.DrawTextureWithTexCoords(pr, grain, new Rect(.2f, .2f, .6f, .6f));
            }
            GUI.color = stone ? new Color(.12f, .11f, .1f, .85f * alpha) : new Color(.16f, .08f, .02f, .9f * alpha);
            innerShadeStyle.fixedHeight = 0f;
            innerShadeStyle.border = new RectOffset(40, 40, 40, 40);
            innerShadeStyle.Draw(pr, false, false, false, false);
            closeStyle.fontSize = Mathf.RoundToInt(18 * ui);
            GUI.matrix = old;
            // Close hint: the same bouncing key-cap prompt as the [E] prompts in the world; it pops in once the panel has landed.
            float closeY = stone ? panel.yMax + 30f * ui : pr.yMax + 10f * ui + footH * .5f;
            closePrompt.DrawAt(open && t >= .9f, key.ToString(), "닫기", closeY);
            lastPanel = panel;
            UpdateMotes(stone, panel, t, ui);
            GUI.color = Color.white;
        }

        // Wood: a few leaves and bits of bark fall from the board as it pops up. Stone: dust puffs out from the bottom
        // edge when the slab lands. Drawn in screen space, unscaled time.
        private void UpdateMotes(bool stone, Rect panel, float t, float ui)
        {
            float now = Time.unscaledTime;
            if (open && !landed && t >= (stone ? .92f : .55f))
            {
                landed = true;
                int count = stone ? 26 : 16;
                for (int i = 0; i < count; i++)
                {
                    var m = new Mote { born = now, spin = UnityEngine.Random.Range(-200f, 200f), angle = UnityEngine.Random.Range(0f, 360f) };
                    if (stone)
                    {
                        float side = UnityEngine.Random.value;
                        m.pos = new Vector2(Mathf.Lerp(panel.x, panel.xMax, side), panel.yMax - 6f * ui);
                        m.vel = new Vector2((side - .5f) * 260f + UnityEngine.Random.Range(-40f, 40f), UnityEngine.Random.Range(-120f, -30f)) * ui;
                        m.life = UnityEngine.Random.Range(.7f, 1.3f); m.size = UnityEngine.Random.Range(10f, 26f) * ui;
                        float g = UnityEngine.Random.Range(.62f, .8f);
                        m.color = new Color(g, g * .97f, g * .9f, .55f);
                    }
                    else
                    {
                        m.pos = new Vector2(UnityEngine.Random.Range(panel.x, panel.xMax), panel.y + UnityEngine.Random.Range(0f, 30f) * ui);
                        m.vel = new Vector2(UnityEngine.Random.Range(-60f, 60f), UnityEngine.Random.Range(-160f, -40f)) * ui;
                        m.life = UnityEngine.Random.Range(1.1f, 1.8f); m.size = UnityEngine.Random.Range(9f, 16f) * ui;
                        m.color = UnityEngine.Random.value < .6f ? new Color(.42f, .58f, .22f, .95f) : new Color(.5f, .32f, .15f, .95f);
                    }
                    motes.Add(m);
                }
            }
            float dt = Mathf.Min(Time.unscaledDeltaTime, .05f);
            for (int i = motes.Count - 1; i >= 0; i--)
            {
                var m = motes[i];
                float age = (now - m.born) / m.life;
                if (age >= 1f) { motes.RemoveAt(i); continue; }
                if (stone) { m.vel *= 1f - 2.2f * dt; m.vel.y -= 10f * dt; }
                else { m.vel.y += 320f * dt * ui; m.vel.x += Mathf.Sin(now * 5f + i) * 120f * dt * ui; m.vel *= 1f - .9f * dt; }
                m.pos += m.vel * dt; m.angle += m.spin * dt;
                motes[i] = m;
                float fade = stone ? (1f - age) * Mathf.Clamp01(age * 8f) : 1f - age * age;
                float size = stone ? m.size * (1f + age * 1.6f) : m.size;
                GUI.color = new Color(m.color.r, m.color.g, m.color.b, m.color.a * fade);
                var r = new Rect(m.pos.x - size * .5f, m.pos.y - size * (stone ? .5f : .25f), size, stone ? size : size * .5f);
                if (stone) GUI.DrawTexture(r, dotTex);
                else
                {
                    Matrix4x4 old = GUI.matrix;
                    GUIUtility.RotateAroundPivot(m.angle, m.pos);
                    GUI.DrawTexture(r, dotTex);
                    GUI.matrix = old;
                }
            }
        }

        private void PlayPanelSound(bool opening)
        {
            bool stone = panelStyle == PanelStyle.Stone;
            if (stone) stoneThud ??= MakeThud(true); else woodClack ??= MakeThud(false);
            GameSfx.Play2D(stone ? stoneThud : woodClack, opening ? .55f : .35f, opening ? 1f : 1.25f);
        }

        // Wood: a short hollow knock. Stone: a low, heavy thump with a gritty tail. Made once at runtime.
        private static AudioClip MakeThud(bool stone)
        {
            const int rate = 44100;
            float length = stone ? .6f : .22f;
            var data = new float[(int)(rate * length)];
            var rnd = new System.Random(stone ? 7 : 3);
            double p1 = 0, p2 = 0; float lp = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float t = i / (float)rate;
                float f1 = stone ? Mathf.Lerp(95f, 48f, t / length) : Mathf.Lerp(330f, 240f, t / length);
                float f2 = stone ? 140f : 620f;
                p1 += 2.0 * System.Math.PI * f1 / rate; p2 += 2.0 * System.Math.PI * f2 / rate;
                float noise = (float)(rnd.NextDouble() * 2.0 - 1.0);
                lp += (noise - lp) * (stone ? .08f : .35f);
                float env = Mathf.Min(1f, t / .003f) * Mathf.Exp(-t * (stone ? 7f : 32f));
                float grit = stone ? lp * Mathf.Exp(-t * 4f) * .5f : lp * Mathf.Exp(-t * 60f) * .6f;
                data[i] = env * ((float)System.Math.Sin(p1) * .7f + (float)System.Math.Sin(p2) * (stone ? .2f : .3f)) + grit;
            }
            var clip = AudioClip.Create(stone ? "ForestPanelStone" : "ForestPanelWood", data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // White texture whose alpha is f(x, y), with x and y from -1 to 1.
        private static Texture2D MakeTex(int size, System.Func<float, float, float> alpha)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(alpha((x + .5f) / size * 2f - 1f, (y + .5f) / size * 2f - 1f)) * 255f));
            tex.SetPixels32(px); tex.Apply();
            return tex;
        }

        private static void Outlined(Rect r, string text, GUIStyle style, Color fill, Color outline, float width)
        {
            style.normal.textColor = outline;
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI * .25f;
                GUI.Label(new Rect(r.x + Mathf.Cos(a) * width, r.y + Mathf.Sin(a) * width, r.width, r.height), text, style);
            }
            style.normal.textColor = fill;
            GUI.Label(r, text, style);
        }
    }
}
