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
    [SerializeField, Range(1f, 1.4f)] private float localPlayerScale = 1.12f;
    [SerializeField, Range(.5f, .9f)] private float teammateScale = .68f;
    [SerializeField, HideInInspector] private Canvas hudCanvas;
    [SerializeField, HideInInspector] private RectTransform partyRoot;
    [SerializeField, HideInInspector] private PortraitRow[] rows;
    [Serializable] private sealed class PortraitRow
    {
        public RectTransform root;
        public RawImage scarf;
        public RawImage[] hearts;
        public Text healthText;
    }
    private struct HeartState { public int current, maximum; }
    private readonly Dictionary<ulong, HeartState> health = new Dictionary<ulong, HeartState>();
    private readonly List<NetworkMousePlayer> players = new List<NetworkMousePlayer>(3);
    private float nextRefresh;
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
    private void OnDisable() { if (partyRoot) partyRoot.gameObject.SetActive(false); }
    private void Update()
    {
        if (!partyRoot || rows == null || !artwork) return;
        partyRoot.anchoredPosition = offset;
        if (Application.isPlaying && Time.unscaledTime < nextRefresh) return;
        nextRefresh = Time.unscaledTime + .2f;
        RefreshRoster();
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
            float y = i == 0 ? 0 : 136 + (i - 1) * 80;
            row.root.anchoredPosition = new Vector2(i == 0 ? 0 : 14, -y);
            row.root.localScale = Vector3.one * (isLocal ? localPlayerScale : teammateScale);
            var capsule = row.root.Find("Heart capsule") as RectTransform;
            if (capsule) capsule.sizeDelta = new Vector2(244, 82);
            if (!row.healthText) row.healthText = HealthLabel(row.root);
            int colorIndex = i;
            var state = new HeartState { current = defaultHeartCount, maximum = defaultHeartCount };
            if (!preview)
            {
                var player = players[i];
                var scarf = player.GetComponentInChildren<MouseScarf>(true);
                colorIndex = scarf ? scarf.PlayerColorIndex : 0;
                var combatHealth = player.GetComponent<MouseHealth>();
                HeartState supplied;
                if (combatHealth && combatHealth.IsSpawned) state = new HeartState { current = combatHealth.CurrentHearts, maximum = combatHealth.MaximumHearts };
                else if (health.TryGetValue(player.OwnerClientId, out supplied)) state = supplied;
            }
            SetRegion(row.scarf, Scarves[Mathf.Clamp(colorIndex, 0, 2)]);
            row.healthText.text = (isLocal ? "YOU   " : "") + state.current + " / " + state.maximum;
            row.healthText.fontSize = isLocal ? 17 : 15;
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
            float y = i == 0 ? 0 : 118 + (i - 1) * 96;
            var root = Group(i == 0 ? "Local player" : "Teammate " + i, partyRoot, new Vector2(0, -y), new Vector2(312, 108));
            if (i > 0) root.localScale = Vector3.one * .82f;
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

    private Text HealthLabel(Transform parent)
    {
        var rect = Group("Health count", parent, new Vector2(110, -28), new Vector2(176, 24));
        var label = rect.gameObject.AddComponent<Text>();
        label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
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
