using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

/// <summary>C-style party portraits. Health values are supplied by the combat system through SetHearts.</summary>
[ExecuteAlways, DisallowMultipleComponent]
public sealed class MousePartyHud : MonoBehaviour
{
    [SerializeField] private Texture2D artwork;
    [SerializeField] private Vector2 offset = new Vector2(24, -24);
    [SerializeField, Range(1, 8)] private int defaultHeartCount = 4;
    [SerializeField] private bool previewInEditor = true;
    [Header("Equipment controls")]
    [SerializeField] private bool showEquipmentControls = true;
    [SerializeField] private Vector2 equipmentControlsInset = new Vector2(24, 24);
    private RectTransform equipmentControls;
    private enum EquipmentAction { Grab, Sword, Shield, Hammer, Slam, Shoot, Aim, Charge }
    private Text equipmentName, rightKey;
    private RawImage leftActionIcon, rightActionIcon;
    [SerializeField, Range(.5f, 1.4f)] private float healthRowScale = .9f;
    [SerializeField] private Color localHealthBorderColor = new Color(1f, .81f, .28f);
    [SerializeField, HideInInspector] private Canvas hudCanvas;
    [SerializeField, HideInInspector] private RectTransform partyRoot;
    [SerializeField, HideInInspector] private PortraitRow[] rows;
    [Serializable] private sealed class PortraitRow
    {
        public RectTransform root;
        public RawImage scarf;
        public RawImage[] hearts;
        public Text healthText;
        [NonSerialized] public Image stoneTimer;
        [NonSerialized] public Image localBorder;
    }
    private struct HeartState { public int current, maximum; }
    private readonly Dictionary<ulong, HeartState> health = new Dictionary<ulong, HeartState>();
    private readonly List<NetworkMousePlayer> players = new List<NetworkMousePlayer>(3);
    private float nextRefresh;
    private static Sprite stoneTimerSprite;
    private static Sprite healthBorderSprite;
    private static readonly Rect Mouse = new Rect(35, 68, 400, 365);
    private static readonly Rect Frame = new Rect(29, 480, 369, 366);
    private static readonly Rect Panel = new Rect(435, 557, 668, 212);
    private static readonly Rect FullHeart = new Rect(1167, 561, 214, 199);
    private static readonly Rect EmptyHeart = new Rect(1480, 558, 233, 212);
    private static readonly Rect[] Scarves = {
        new Rect(506, 188, 322, 215), new Rect(950, 188, 326, 215), new Rect(1384, 187, 329, 217)
    };

    private void OnEnable() { nextRefresh = 0; }
    private void Awake() { if (Application.isPlaying && !hudCanvas) BuildLayout(); }
    private void OnDisable()
    {
        if (partyRoot) partyRoot.gameObject.SetActive(false);
        if (equipmentControls) equipmentControls.gameObject.SetActive(false);
    }

    private void Update()
    {
        if (!partyRoot || rows == null || !artwork) return;
        if (hudCanvas && Application.isPlaying) hudCanvas.enabled = !CutsceneUi.Hidden;
        partyRoot.anchoredPosition = offset;
        if (Application.isPlaying) RefreshEquipmentControls();
        if (Application.isPlaying && Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + .2f;
        RefreshRoster();
    }

    private void RefreshEquipmentControls()
    {
        var manager = NetworkManager.Singleton;
        var local = manager && manager.IsListening ? manager.LocalClient?.PlayerObject : null;
        bool show = showEquipmentControls && local &&
            local.TryGetComponent(out NetworkMousePlayer player) && player.IsAlive &&
            !player.IsPetrified && !player.IsMedusaIntroLocked &&
            !MouseRoomMenuView.CapturesGameplayInput && !MouseSceneTransition.IsTransitioning;
        if (!show)
        {
            if (equipmentControls) equipmentControls.gameObject.SetActive(false);
            return;
        }

        if (!equipmentControls) BuildEquipmentControls();
        equipmentControls.anchoredPosition = new Vector2(-equipmentControlsInset.x, equipmentControlsInset.y);
        equipmentControls.gameObject.SetActive(true);

        var equipped = local.GetComponent<NetworkMousePlayer>();
        string title = equipped.HasWeapon ? LobbyEquipmentRack.WeaponDisplayName(equipped.WeaponKind) : "맨손";
        EquipmentAction left = EquipmentAction.Grab;
        EquipmentAction? right = null;
        if (equipped.HasBow)
        {
            left = EquipmentAction.Shoot;
            right = EquipmentAction.Aim;
        }
        else if (equipped.HasHammer)
        {
            left = EquipmentAction.Hammer;
            right = equipped.HammerRightClickUsesSecondAttack ? EquipmentAction.Slam : EquipmentAction.Charge;
        }
        else if (equipped.HasWeapon)
        {
            left = EquipmentAction.Sword;
            right = EquipmentAction.Shield;
        }

        equipmentName.text = title;
        leftActionIcon.uvRect = ActionRegion(left);
        rightActionIcon.enabled = right.HasValue;
        rightKey.enabled = right.HasValue;
        if (right.HasValue) rightActionIcon.uvRect = ActionRegion(right.Value);
    }

    private static Rect ActionRegion(EquipmentAction action) => new Rect((int)action / 8f, 0f, 1f / 8f, 1f);

    private void BuildEquipmentControls()
    {
        var background = Picture("Equipment controls", hudCanvas.transform, Panel, Vector2.zero, new Vector2(170f, 116f));
        equipmentControls = background.rectTransform;
        equipmentControls.anchorMin = equipmentControls.anchorMax = Vector2.right;
        equipmentControls.pivot = Vector2.right;
        var cream = new Color(1f, .94f, .80f);
        var gold = new Color(1f, .79f, .45f);
        equipmentName = EquipmentLabel("Equipment name", new Vector2(12, -10), new Vector2(146, 24), 20, cream);
        equipmentName.alignment = TextAnchor.MiddleCenter;
        var icons = Resources.Load<Texture2D>("MouseHud/EquipmentActions");
        leftActionIcon = EquipmentIcon("Left action icon", icons, 26f);
        rightActionIcon = EquipmentIcon("Right action icon", icons, 94f);
        var leftKey = EquipmentLabel("Left button", new Vector2(26, -83), new Vector2(50, 19), 13, gold);
        leftKey.alignment = TextAnchor.MiddleCenter;
        leftKey.text = "LMB";
        rightKey = EquipmentLabel("Right button", new Vector2(94, -83), new Vector2(50, 19), 13, gold);
        rightKey.alignment = TextAnchor.MiddleCenter;
        rightKey.text = "RMB";
    }

    private RawImage EquipmentIcon(string label, Texture2D icons, float x)
    {
        var image = Group(label, equipmentControls, new Vector2(x, -34f), new Vector2(50f, 50f))
            .gameObject.AddComponent<RawImage>();
        image.texture = icons;
        image.raycastTarget = false;
        return image;
    }

    private Text EquipmentLabel(string name, Vector2 position, Vector2 size, int fontSize, Color color)
    {
        var label = Group(name, equipmentControls, position, size).gameObject.AddComponent<Text>();
        label.font = MouseUiFont.Shared;
        label.alignment = TextAnchor.MiddleLeft;
        label.fontStyle = FontStyle.Bold;
        label.fontSize = fontSize;
        label.color = color;
        label.raycastTarget = false;
        return label;
    }

    /// <summary>Presentation only; call with the authoritative health value when it changes.</summary>
    public void SetHearts(ulong clientId, int current, int maximum)
    {
        maximum = Mathf.Clamp(maximum, 1, 8);
        health[clientId] = new HeartState { current = Mathf.Clamp(current, 0, maximum), maximum = maximum };
        nextRefresh = 0;
    }

    private void RefreshRoster()
    {
        bool preview = !Application.isPlaying && previewInEditor;
        var manager = NetworkManager.Singleton;
        bool online = Application.isPlaying && manager && manager.IsListening;
        partyRoot.gameObject.SetActive(preview || online);
        if (!preview && !online) { health.Clear(); return; }
        if (!preview)
        {
            players.Clear();
            foreach (var player in FindObjectsByType<NetworkMousePlayer>(FindObjectsSortMode.None))
                if (player.IsSpawned) players.Add(player);
            players.Sort((a, b) => {
                int local = (b.OwnerClientId == manager.LocalClientId).CompareTo(a.OwnerClientId == manager.LocalClientId);
                return local != 0 ? local : a.OwnerClientId.CompareTo(b.OwnerClientId);
            });
        }
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            bool visible = preview || i < players.Count;
            row.root.gameObject.SetActive(visible);
            if (!visible) continue;
            bool isLocal = preview ? i == 0 : players[i].OwnerClientId == manager.LocalClientId;
            row.root.anchoredPosition = new Vector2(0, -i * 116f * healthRowScale);
            row.root.localScale = Vector3.one * healthRowScale;
            if (isLocal && !row.localBorder) row.localBorder = CreateHealthBorder(row.root);
            if (row.localBorder)
            {
                row.localBorder.enabled = isLocal;
                row.localBorder.color = localHealthBorderColor;
            }
            var capsule = row.root.Find("Heart capsule") as RectTransform;
            if (capsule) capsule.sizeDelta = new Vector2(244, 82);
            if (!row.healthText) row.healthText = HealthLabel(row.root);
            int colorIndex = i;
            var state = new HeartState { current = defaultHeartCount, maximum = defaultHeartCount };
            bool petrified = false;
            bool down = false;
            int seconds = 0;
            float stoneRemaining = 0f;
            if (!preview)
            {
                var player = players[i];
                petrified = player.IsPetrified;
                down = !player.IsAlive;
                seconds = Mathf.CeilToInt(player.PetrifyRemainingSeconds);
                stoneRemaining = player.PetrifyRemainingFraction;
                var scarf = player.GetComponentInChildren<MouseScarf>(true);
                colorIndex = scarf ? scarf.PlayerColorIndex : 0;
                var combatHealth = player.GetComponent<MouseHealth>();
                HeartState supplied;
                if (combatHealth && combatHealth.IsSpawned) state = new HeartState { current = combatHealth.CurrentHearts, maximum = combatHealth.MaximumHearts };
                else if (health.TryGetValue(player.OwnerClientId, out supplied)) state = supplied;
            }
            SetRegion(row.scarf, Scarves[Mathf.Clamp(colorIndex, 0, 2)]);
            row.healthText.text = state.current + " / " + state.maximum;
            var portrait = row.root.Find("Faceless mouse");
            var portraitImage = portrait ? portrait.GetComponent<RawImage>() : null;
            var portraitFrame = row.root.Find("Ivory portrait frame") as RectTransform;
            if (portraitFrame) Place(portraitFrame, new Vector2(8, -26), new Vector2(76, 76));
            if (portraitImage) Place(portraitImage.rectTransform, new Vector2(15, -31), new Vector2(63, 58));
            Place(row.scarf.rectTransform, new Vector2(25, -74), new Vector2(47, 30));
            Color tint = down ? new Color(.53f, .53f, .53f) : petrified ? new Color(.63f, .70f, .78f) : Color.white;
            if (portraitImage) portraitImage.color = tint;
            row.scarf.color = tint;
            row.scarf.enabled = !petrified && !down;
            row.healthText.color = down ? new Color(1f, .55f, .49f) : petrified ? new Color(.76f, .88f, 1f) : new Color(1f, .94f, .80f);
            if (petrified && !down)
            {
                if (!row.stoneTimer) row.stoneTimer = CreateStoneTimer(row.root);
                row.stoneTimer.fillAmount = stoneRemaining;
                row.stoneTimer.enabled = true;
            }
            else if (row.stoneTimer) row.stoneTimer.enabled = false;
            if (down) row.healthText.text = "+  " + row.healthText.text;
            else if (petrified) row.healthText.text = "STONE  " + seconds + "s";
            row.healthText.fontSize = 16;
            // Keep four hearts generous; scale longer health rows to fit the same capsule.
            float spacing = 176f / Mathf.Max(4, state.maximum);
            float width = Mathf.Min(38, spacing - 5);
            for (int h = 0; h < row.hearts.Length; h++)
            {
                var image = row.hearts[h];
                image.gameObject.SetActive(h < state.maximum);
                Place(image.rectTransform, new Vector2(110 + h * spacing, -56), new Vector2(width, 36));
                SetRegion(image, h < state.current ? FullHeart : EmptyHeart);
            }
        }
    }

    [ContextMenu("Rebuild party HUD")]
    public void BuildLayout()
    {
        if (hudCanvas)
        {
            hudCanvas.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(hudCanvas.gameObject); else DestroyImmediate(hudCanvas.gameObject);
        }
        var go = new GameObject("Party HUD Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        go.transform.SetParent(transform, false);
        hudCanvas = go.GetComponent<Canvas>();
        hudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        hudCanvas.sortingOrder = 70;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1600, 900);
        scaler.matchWidthOrHeight = 1;
        partyRoot = Group("Party portraits", go.transform, offset, new Vector2(312, 300));
        rows = new PortraitRow[3];
        for (int i = 0; i < rows.Length; i++)
        {
            float y = i * 116f * healthRowScale;
            var root = Group(i == 0 ? "Local player" : "Teammate " + i, partyRoot, new Vector2(0, -y), new Vector2(312, 108));
            root.localScale = Vector3.one * healthRowScale;
            Picture("Heart capsule", root, Panel, new Vector2(62, -24), new Vector2(244, 82));
            Picture("Ivory portrait frame", root, Frame, Vector2.zero, new Vector2(104, 104));
            Picture("Faceless mouse", root, Mouse, new Vector2(9, -7), new Vector2(86, 79));
            var scarf = Picture("Player scarf", root, Scarves[i], new Vector2(23, -65), new Vector2(64, 42));
            var hearts = new RawImage[8];
            for (int h = 0; h < hearts.Length; h++) hearts[h] = Picture("Heart " + (h + 1), root, FullHeart, new Vector2(110 + h * 44, -56), new Vector2(38, 36));
            rows[i] = new PortraitRow { root = root, scarf = scarf, hearts = hearts, healthText = HealthLabel(root) };
        }
        RefreshRoster();
    }

    private Image CreateHealthBorder(Transform parent)
    {
        if (!healthBorderSprite)
        {
            const int size = 32;
            const float radius = 12f;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                Vector2 corner = new Vector2(
                    Mathf.Max(0f, Mathf.Abs(x + .5f - size * .5f) - (size * .5f - radius)),
                    Mathf.Max(0f, Mathf.Abs(y + .5f - size * .5f) - (size * .5f - radius)));
                float edge = radius - corner.magnitude;
                float alpha = Mathf.Clamp01(edge) * Mathf.Clamp01(4f - edge);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            healthBorderSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f),
                100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
            healthBorderSprite.hideFlags = HideFlags.HideAndDontSave;
        }

        var rect = Group("Local health border", parent, new Vector2(4, -20), new Vector2(306, 90));
        rect.gameObject.hideFlags = HideFlags.DontSave;
        var outline = rect.gameObject.AddComponent<Image>();
        outline.sprite = healthBorderSprite;
        outline.type = Image.Type.Sliced;
        outline.fillCenter = false;
        outline.raycastTarget = false;
        return outline;
    }

    private Image CreateStoneTimer(Transform parent)
    {
        if (!stoneTimerSprite)
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.hideFlags = HideFlags.HideAndDontSave;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float radius = new Vector2(x + .5f - size * .5f, y + .5f - size * .5f).magnitude;
                    float alpha = Mathf.Clamp01(31f - radius) * Mathf.Clamp01(radius - 27f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255));
                }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            stoneTimerSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f),
                100f, 0, SpriteMeshType.FullRect);
            stoneTimerSprite.hideFlags = HideFlags.HideAndDontSave;
        }
        var timer = Group("Petrification countdown", parent, new Vector2(8, -26), new Vector2(76, 76))
            .gameObject.AddComponent<Image>();
        timer.sprite = stoneTimerSprite;
        timer.type = Image.Type.Filled;
        timer.fillMethod = Image.FillMethod.Radial360;
        timer.fillOrigin = (int)Image.Origin360.Top;
        timer.color = new Color(.76f, .88f, 1f);
        timer.raycastTarget = false;
        return timer;
    }

    private Text HealthLabel(Transform parent)
    {
        var rect = Group("Health count", parent, new Vector2(110, -28), new Vector2(176, 24));
        var label = rect.gameObject.AddComponent<Text>();
        label.font = MouseUiFont.Shared;
        label.fontStyle = FontStyle.Bold;
        label.color = new Color(1f, .94f, .80f);
        label.alignment = TextAnchor.MiddleLeft;
        label.raycastTarget = false;
        return label;
    }

    private RectTransform Group(string label, Transform parent, Vector2 position, Vector2 size)
    {
        var go = new GameObject(label, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>();
        Place(rect, position, size);
        return rect;
    }
    private RawImage Picture(string label, Transform parent, Rect region, Vector2 position, Vector2 size)
    {
        var rect = Group(label, parent, position, size);
        var image = rect.gameObject.AddComponent<RawImage>();
        image.raycastTarget = false;
        SetRegion(image, region);
        return image;
    }
    private void SetRegion(RawImage image, Rect topLeftPixels)
    {
        image.texture = artwork;
        if (!artwork) return;
        image.uvRect = new Rect(topLeftPixels.x / 1774f, 1 - topLeftPixels.yMax / 887f,
            topLeftPixels.width / 1774f, topLeftPixels.height / 887f);
    }
    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }
}
