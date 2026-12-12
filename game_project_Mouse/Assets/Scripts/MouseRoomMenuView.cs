using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>Compact native UGUI menu. Networking stays in MouseRelayRoomUI.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(MouseRelayRoomUI))]
[DefaultExecutionOrder(-50)]
public sealed class MouseRoomMenuView : MonoBehaviour
{
    [Header("Minimal room menu — rebuild layout after changing theme")]
    [SerializeField] private Vector2 menuOffset = new Vector2(0, -10);
    [SerializeField, Range(460, 700)] private float menuWidth = 540;
    [SerializeField] private Color gold = new Color32(247, 197, 110, 255);
    [SerializeField] private Color cream = new Color32(255, 239, 210, 255);
    [SerializeField] private Color dark = new Color32(29, 27, 26, 224);
    [SerializeField, Range(0, .85f)] private float backgroundDim = .47f;
    [SerializeField] private bool blurBackground = true;
    [SerializeField, Range(.5f, 1.5f)] private float blurRadius = 1.5f;
    [SerializeField, Range(0, 28)] private float cornerRadius = 12;
    [SerializeField] private bool showMouseDecoration = true;
    [Header("Lobby logo")]
    [SerializeField] private Texture2D roomLogo;
    [SerializeField, Range(200, 650)] private float logoWidth = 460;
    [SerializeField] private Vector2 logoOffset;
    [SerializeField, Min(0)] private float logoButtonGap = 32;
    [Header("Title cinematic")]
    [SerializeField] private bool playTitleCinematic = true;
    [SerializeField] private Texture2D[] titleIllustrations;
    [SerializeField, Min(.2f)] private float titleRevealSeconds = .8f;
    [SerializeField, Min(1f)] private float titleSlideSeconds = 5f;
    [SerializeField, Min(.1f)] private float titleDissolveSeconds = 1.2f;
    [SerializeField, Range(0f, .15f)] private float titleMotion = .045f;
    [SerializeField, Range(0f, .85f)] private float titleBackgroundDim = .16f;
    [Header("Compact menu position")]
    [SerializeField] private Vector2 compactMenuOffset = new Vector2(24, 72);
    [Header("Controls")]
    [SerializeField] private Key menuKey = Key.Tab;
    [SerializeField] private bool allowLanOptions = true;

    [SerializeField, HideInInspector] private Canvas menuCanvas;
    [SerializeField, HideInInspector] private RectTransform card;
    [SerializeField, HideInInspector] private RectTransform offlineControls;
    [SerializeField, HideInInspector] private RawImage logoImage;
    [SerializeField, HideInInspector] private GameObject backdrop, offline, connected, lanPanel, collapsed, mouseDecoration;
    [SerializeField, HideInInspector] private Text statusText, codeText, compactText, roleText, lanToggleText;
    [SerializeField, HideInInspector] private InputField codeInput, addressInput;
    [SerializeField, HideInInspector] private Button createButton, joinButton, copyButton, cancelButton, lanToggle;
    [SerializeField, HideInInspector] private Button leaveButton, foldButton, unfoldButton, lanHostButton, lanJoinButton;
    private MouseRelayRoomUI rooms;
    private bool expanded = true, lanExpanded, wasConnected, initialized;
    private float copiedUntil;
    private Volume menuVolume;
    private VolumeProfile blurProfile;
    private DepthOfField blur;
    private UniversalAdditionalCameraData blurredCamera;
    private bool previousPostProcessing;
    private Texture2D[] titleSlides;
    private RawImage titleCurrent, titleNext;
    private float titleStartedAt;
    private bool titlePlaying;
    private CanvasGroup titleCard;
    private MouseMenuGraphic titleBackdrop;
    private static bool modalInput;
    // Title screen: first only "게임 시작"; pressing it reveals the room controls (방 만들기 / 참가). Remembered for the
    // rest of the session, so coming back to the lobby after leaving a room goes straight to the room controls.
    private static bool titleStarted;
    private GameObject titleStage, controlsPanel;
    private Button startButton, backButton, controlsButton, settingsButton, quitButton, controlsClose;
    private RectTransform startGlow;
    private Text versionText;
    private float LogoHeight => roomLogo ? logoWidth * roomLogo.height / roomLogo.width : 0;
    private float HeaderShift => roomLogo ? LogoHeight + logoButtonGap + Mathf.Max(0, -logoOffset.y) - 80 : 0;
    public static bool CapturesGameplayInput => modalInput || GameSettingsWindow.IsOpen || LobbyIntroVideo.IsPlaying
        || (Cursor.lockState != CursorLockMode.Locked && EventSystem.current && EventSystem.current.IsPointerOverGameObject());

    private void Awake()
    {
        rooms = GetComponent<MouseRelayRoomUI>();
        if (!menuCanvas) BuildMenu();
        BuildTitleStage();
        ApplyFont();
        WireButtons();
        EnsureEventSystem();
        initialized = true;
    }

    private void EnsureEventSystem()
    {
        if (EventSystem.current) return;
        var events = new GameObject("Room menu EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        events.transform.SetParent(menuCanvas.transform, false);
        events.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
    }

    private void ApplyFont()
    {
        foreach (Text text in menuCanvas.GetComponentsInChildren<Text>(true)) text.font = MouseUiFont.Shared;
    }

    private void WireButtons()
    {
        createButton.onClick.AddListener(rooms.CreateRoom);
        joinButton.onClick.AddListener(() => rooms.JoinRoomWithCode(codeInput.text));
        codeInput.onSubmit.AddListener(value => { if (!rooms.IsBusy) rooms.JoinRoomWithCode(value); });
        copyButton.onClick.AddListener(() => { GUIUtility.systemCopyBuffer = rooms.HostedJoinCode; copiedUntil = Time.unscaledTime + 2; });
        leaveButton.onClick.AddListener(rooms.StopSession);
        cancelButton.onClick.AddListener(rooms.StopSession);
        foldButton.onClick.AddListener(() => expanded = false);
        unfoldButton.onClick.AddListener(() => expanded = true);
        lanToggle.onClick.AddListener(() => lanExpanded = !lanExpanded);
        lanHostButton.onClick.AddListener(rooms.StartLanHost);
        lanJoinButton.onClick.AddListener(() => { rooms.LanAddress = addressInput.text; rooms.StartLanClient(); });
        if (startButton) startButton.onClick.AddListener(() => SetTitleStarted(true));
        if (controlsButton) controlsButton.onClick.AddListener(() => controlsPanel.SetActive(true));
        if (controlsClose) controlsClose.onClick.AddListener(() => controlsPanel.SetActive(false));
        if (settingsButton) settingsButton.onClick.AddListener(GameSettingsWindow.Show);
        if (quitButton) quitButton.onClick.AddListener(QuitGame);
        if (backButton) backButton.onClick.AddListener(() => SetTitleStarted(false));
        foreach (var button in menuCanvas.GetComponentsInChildren<Button>(true)) button.onClick.AddListener(GameSfx.UIClick);
        addressInput.text = rooms.LanAddress;
    }

    private void Update()
    {
        if (!rooms || !menuCanvas) return;
        bool online = rooms.IsConnected;
        if (online && !wasConnected) { expanded = false; lanExpanded = false; EventSystem.current?.SetSelectedGameObject(null); }
        if (!online && wasConnected) expanded = true;
        wasConnected = online;
        // Outside the lobby the room menu is hidden; its actions (code, 대기실로 돌아가기, 방 나가기) are in the ESC window.
        bool inLobby = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MouseLobby";
        if (online && !inLobby) expanded = false;
        if (online && inLobby && Application.isFocused && Keyboard.current != null && menuKey != Key.None && Keyboard.current[menuKey].wasPressedThisFrame)
            expanded = !expanded;
        bool menuVisible = expanded || !online;
        modalInput = online && expanded;
        card.gameObject.SetActive(menuVisible);
        backdrop.SetActive(menuVisible);
        bool cinematic = UpdateTitleCinematic(playTitleCinematic && inLobby && !online && !MouseNetworkSession.LocalPlayer);
        UpdateBackground(menuVisible && blurBackground && !cinematic);
        collapsed.SetActive(online && !expanded && inLobby);
        PlaceCompactMenu();
        offline.SetActive(!online);
        connected.SetActive(online);
        // A busy connection (joining / creating) always shows the room controls, so 접속 취소 stays reachable.
        if (!online && rooms.IsBusy) titleStarted = true;
        bool atTitle = !online && !titleStarted;
        bool controlsOpen = controlsPanel && controlsPanel.activeSelf;
        if (atTitle && !controlsOpen && !GameSettingsWindow.IsOpen && Application.isFocused && Keyboard.current != null && !MouseRoomMenuView.CapturesTextInput()
            && (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame))
        {
            GameSfx.UIClick();
            SetTitleStarted(true);
            atTitle = false;
        }
        offlineControls.gameObject.SetActive(!atTitle);
        if (titleStage)
        {
            titleStage.SetActive(atTitle);
            titleStage.GetComponent<RectTransform>().anchoredPosition = new Vector2(0, -HeaderShift);
            if (!atTitle && controlsPanel) controlsPanel.SetActive(false);
            if (atTitle) AnimateStartButton();
        }
        if (versionText) versionText.gameObject.SetActive(!online && menuVisible);
        lanToggle.gameObject.SetActive(!online && !rooms.IsJoining && allowLanOptions && rooms.ShowLanFallback);
        lanPanel.SetActive(!online && !rooms.IsJoining && lanExpanded && allowLanOptions && rooms.ShowLanFallback);
        float shift = HeaderShift;
        card.sizeDelta = new Vector2(menuWidth, online ? 250 : (lanPanel.activeSelf ? 640 : 490) + shift - (roomLogo ? 70 : 0));
        card.anchoredPosition = menuOffset;
        offlineControls.anchoredPosition = new Vector2(0, -shift);
        if (logoImage)
        {
            logoImage.texture = roomLogo;
            logoImage.rectTransform.sizeDelta = new Vector2(logoWidth, LogoHeight);
            logoImage.rectTransform.anchoredPosition = new Vector2((menuWidth - logoWidth) / 2, 0) + logoOffset;
        }
        mouseDecoration.SetActive(showMouseDecoration && !online && !roomLogo);
        mouseDecoration.GetComponent<RectTransform>().anchoredPosition = new Vector2((menuWidth - 144) / 2, lanPanel.activeSelf ? -550 : -400);
        createButton.interactable = joinButton.interactable = lanHostButton.interactable = lanJoinButton.interactable = rooms.CanStartRoom;
        codeInput.interactable = addressInput.interactable = !rooms.IsBusy;
        cancelButton.gameObject.SetActive(rooms.IsJoining);
        string status = rooms.Status;
        statusText.text = status == "방을 만들거나 참가 코드를 입력하세요." ? "" : status;
        statusText.gameObject.SetActive(!atTitle);
        statusText.GetComponent<RectTransform>().anchoredPosition = new Vector2(0, online ? -190 : (lanPanel.activeSelf ? -482 : -336) - shift);
        cancelButton.GetComponent<RectTransform>().anchoredPosition = new Vector2(0, lanPanel.activeSelf ? -435 : -290);
        codeText.text = string.IsNullOrEmpty(rooms.HostedJoinCode) ? (rooms.IsHost ? "LAN" : "참가 완료") : rooms.HostedJoinCode;
        copyButton.gameObject.SetActive(!string.IsNullOrEmpty(rooms.HostedJoinCode));
        copyButton.GetComponentInChildren<Text>().text = Time.unscaledTime < copiedUntil ? "복사 완료" : "코드 복사";
        roleText.text = rooms.IsHost ? "방 코드 · 친구에게 알려주세요" : "친구의 방에 참가했어요";
        foldButton.gameObject.SetActive(false);
        leaveButton.gameObject.SetActive(false);
        compactText.text = (string.IsNullOrEmpty(rooms.HostedJoinCode) ? "치즈 한 조각" : "방 코드  " + rooms.HostedJoinCode) + "    ·    " + menuKey + " 메뉴";
        foldButton.GetComponentInChildren<Text>().text = "대기실로 돌아가기   [" + menuKey + "]";
        lanToggleText.text = lanExpanded ? "−   LAN 연결 접기" : "+   LAN으로 연결";
    }

    private static bool CapturesTextInput()
    {
        var selected = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
        return selected && selected.GetComponent<InputField>();
    }

    private void SetTitleStarted(bool started)
    {
        titleStarted = started;
        lanExpanded = false;
        EventSystem.current?.SetSelectedGameObject(null);
    }

    private static void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // 게임 시작 breathes softly (gold glow behind it) and grows a little under the mouse.
    private void AnimateStartButton()
    {
        if (!startButton) return;
        var rect = (RectTransform)startButton.transform;
        var mouse = Mouse.current;
        bool hovered = mouse != null && RectTransformUtility.RectangleContainsScreenPoint(rect, mouse.position.ReadValue(), null);
        float target = hovered ? 1.06f : 1f;
        float scale = Mathf.MoveTowards(rect.localScale.x, target, Time.unscaledDeltaTime * .8f);
        rect.localScale = new Vector3(scale, scale, 1f);
        if (!startGlow) return;
        float breathe = .5f + .5f * Mathf.Sin(Time.unscaledTime * 2.4f);
        startGlow.localScale = new Vector3(scale, scale, 1f) * (1f + .02f * breathe);
        startGlow.GetComponent<MouseMenuGraphic>().color = new Color(gold.r, gold.g, gold.b, (hovered ? .5f : .18f) + .22f * breathe);
    }

    // Built at runtime (the room menu itself may be saved in the scene), next to the room controls.
    private void BuildTitleStage()
    {
        if (titleStage || !offline || !offlineControls) return;
        titleStage = Group("Title start", offline.transform, new Vector2(0, -HeaderShift));
        Vector2 startSize = new Vector2(menuWidth - 120, 72), startCenter = new Vector2(60 + startSize.x / 2, -80 - startSize.y / 2);
        startGlow = Graphic("Start glow", titleStage.transform, Vector2.zero, startSize + new Vector2(18, 18), new Color(gold.r, gold.g, gold.b, .3f));
        startGlow.pivot = new Vector2(.5f, .5f);
        startGlow.anchoredPosition = startCenter;
        startGlow.GetComponent<MouseMenuGraphic>().Radius = cornerRadius + 8;
        startButton = ButtonAt("Start game", titleStage.transform, "게임 시작", new Vector2(60, -80), startSize, gold, dark, 29);
        var startRect = (RectTransform)startButton.transform;
        startRect.pivot = new Vector2(.5f, .5f);
        startRect.anchoredPosition = startCenter; // scale around the centre
        Vector2 small = new Vector2(menuWidth - 120, 50);
        Color muted = new Color(cream.r, cream.g, cream.b, .9f);
        controlsButton = ButtonAt("Controls", titleStage.transform, "조작법", new Vector2(60, -172), small, dark, muted, 21, true);
        settingsButton = ButtonAt("Settings", titleStage.transform, "설정", new Vector2(60, -234), small, dark, muted, 21, true);
        quitButton = ButtonAt("Quit", titleStage.transform, "게임 종료", new Vector2(60, -296), small, dark, muted, 21, true);

        versionText = Label("Version", menuCanvas.transform, "v" + Application.version, 14, Vector2.zero, new Vector2(200, 24),
            new Color(cream.r, cream.g, cream.b, .45f));
        var versionRect = versionText.rectTransform;
        versionRect.anchorMin = versionRect.anchorMax = versionRect.pivot = new Vector2(1, 0);
        versionRect.anchoredPosition = new Vector2(-18, 12);
        versionText.alignment = TextAnchor.LowerRight;

        BuildControlsPanel();
        backButton = ButtonAt("Back to title", offlineControls, "‹  처음으로", new Vector2(0, -22), new Vector2(130, 30),
            Color.clear, new Color(cream.r, cream.g, cream.b, .75f), 15);
        backButton.GetComponentInChildren<Text>().alignment = TextAnchor.MiddleLeft;
        titleStage.SetActive(false);
    }

    private static readonly string[,] ControlRows =
    {
        { "W A S D", "이동" },
        { "Shift", "달리기" },
        { "Space", "점프" },
        { "마우스", "시점 회전  ·  휠: 확대/축소" },
        { "좌클릭", "공격  ·  맨손일 때 누르고 있으면 물건 잡기" },
        { "우클릭", "검: 방패 막기  ·  망치: 강타  ·  활: 조준 (좌클릭 발사)" },
        { "E", "상호작용 · 무기 거치대에서 장비 들기" },
        { "Q", "무기 꺼내기 / 넣기" },
        { "Tab", "방 코드 보기" },
        { "Esc", "설정 · 방 나가기" },
    };

    private void BuildControlsPanel()
    {
        int rows = ControlRows.GetLength(0);
        float width = 760, rowHeight = 42, height = 120 + rows * rowHeight + 70;
        controlsPanel = new GameObject("Controls panel", typeof(RectTransform));
        controlsPanel.transform.SetParent(menuCanvas.transform, false);
        var dim = Graphic("Dim", controlsPanel.transform, Vector2.zero, Vector2.zero, new Color(0, 0, 0, .55f), MouseMenuGraphic.Shape.Backdrop);
        dim.anchorMin = Vector2.zero; dim.anchorMax = Vector2.one; dim.offsetMin = dim.offsetMax = Vector2.zero;
        dim.GetComponent<MouseMenuGraphic>().raycastTarget = true; // block the title buttons behind it
        var panelRect = (RectTransform)controlsPanel.transform;
        panelRect.anchorMin = Vector2.zero; panelRect.anchorMax = Vector2.one; panelRect.offsetMin = panelRect.offsetMax = Vector2.zero;
        var box = Surface("Controls card", controlsPanel.transform, Vector2.zero, new Vector2(width, height), new Color(dark.r, dark.g, dark.b, .97f), true);
        box.anchorMin = box.anchorMax = new Vector2(.5f, .5f);
        box.anchoredPosition = new Vector2(-width / 2, height / 2);
        Label("Controls title", box, "조작법", 30, new Vector2(0, -26), new Vector2(width, 44), gold, FontStyle.Bold);
        for (int i = 0; i < rows; i++)
        {
            float y = -96 - i * rowHeight;
            var key = Label("Key " + i, box, ControlRows[i, 0], 19, new Vector2(40, y), new Vector2(170, 34), gold, FontStyle.Bold);
            key.alignment = TextAnchor.MiddleRight;
            var action = Label("Action " + i, box, ControlRows[i, 1], 19, new Vector2(240, y), new Vector2(width - 280, 34), cream);
            action.alignment = TextAnchor.MiddleLeft;
        }
        controlsClose = ButtonAt("Close controls", box, "닫기", new Vector2((width - 180) / 2, -(height - 64)), new Vector2(180, 46), gold, dark, 21);
        controlsPanel.SetActive(false);
    }

    private bool UpdateTitleCinematic(bool visible)
    {
        if (!visible)
        {
            if (!titlePlaying) return false;
            titlePlaying = false;
            if (titleCurrent) titleCurrent.gameObject.SetActive(false);
            if (titleNext) titleNext.gameObject.SetActive(false);
            if (titleCard) titleCard.alpha = 1f;
            if (titleBackdrop) titleBackdrop.color = new Color(0f, 0f, 0f, backgroundDim);
            return false;
        }

        titleSlides ??= titleIllustrations == null
            ? System.Array.Empty<Texture2D>()
            : System.Array.FindAll(titleIllustrations, texture => texture);
        if (titleSlides.Length == 0) return false;

        if (!titlePlaying)
        {
            titleStartedAt = Time.unscaledTime;
            titlePlaying = true;
        }
        if (!titleCurrent || titleCurrent.transform.parent != menuCanvas.transform)
        {
            titleCurrent = CreateTitleLayer("Title illustration", 0);
            titleNext = CreateTitleLayer("Title illustration dissolve", 1);
        }
        if (!titleCard || titleCard.transform != card)
        {
            titleCard = card.GetComponent<CanvasGroup>();
            if (!titleCard) titleCard = card.gameObject.AddComponent<CanvasGroup>();
        }
        if (!titleBackdrop || titleBackdrop.gameObject != backdrop)
            titleBackdrop = backdrop.GetComponent<MouseMenuGraphic>();

        float elapsed = Time.unscaledTime - titleStartedAt;
        float reveal = Mathf.SmoothStep(0f, 1f, elapsed / Mathf.Max(.2f, titleRevealSeconds));
        float hold = Mathf.Max(1f, titleSlideSeconds);
        float dissolve = Mathf.Max(.1f, titleDissolveSeconds);
        float segment = hold + dissolve;
        int index = Mathf.FloorToInt(elapsed / segment) % titleSlides.Length;
        int next = (index + 1) % titleSlides.Length;
        float blend = Mathf.SmoothStep(0f, 1f, (elapsed % segment - hold) / dissolve);
        SetTitleLayer(titleCurrent, titleSlides[index], index, elapsed, 1f);
        titleNext.gameObject.SetActive(titleSlides.Length > 1 && blend > 0f);
        if (titleNext.gameObject.activeSelf)
            SetTitleLayer(titleNext, titleSlides[next], next, elapsed, blend);
        titleCard.alpha = reveal;
        if (titleBackdrop)
            titleBackdrop.color = new Color(0f, 0f, 0f, Mathf.Lerp(.86f, titleBackgroundDim, reveal));
        return true;
    }

    private RawImage CreateTitleLayer(string name, int siblingIndex)
    {
        var layer = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage)).GetComponent<RawImage>();
        layer.gameObject.SetActive(false);
        var rect = layer.rectTransform;
        rect.SetParent(menuCanvas.transform, false);
        rect.SetSiblingIndex(siblingIndex);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        layer.raycastTarget = false;
        return layer;
    }

    private void SetTitleLayer(RawImage layer, Texture2D texture, int index, float elapsed, float alpha)
    {
        layer.texture = texture;
        layer.color = new Color(1f, 1f, 1f, alpha);
        float screenAspect = (float)Screen.width / Mathf.Max(1, Screen.height);
        float aspectRatio = screenAspect / ((float)texture.width / texture.height);
        float phase = elapsed * .34f + index * 1.7f;
        float crop = 1f - titleMotion * (.7f + .3f * Mathf.Cos(phase));
        float width = Mathf.Min(1f, aspectRatio) * crop;
        float height = Mathf.Min(1f, 1f / aspectRatio) * crop;
        float x = (1f - width) * (.5f + .22f * Mathf.Sin(phase));
        float y = (1f - height) * (.5f + .12f * Mathf.Cos(phase));
        layer.uvRect = new Rect(x, y, width, height);
        layer.gameObject.SetActive(true);
    }

    private void UpdateBackground(bool visible)
    {
        Camera camera = Camera.main;
        var data = camera ? camera.GetComponent<UniversalAdditionalCameraData>() : null;
        if (visible && camera && !data) data = camera.gameObject.AddComponent<UniversalAdditionalCameraData>();
        if (!visible || data != blurredCamera)
        {
            if (blurredCamera) blurredCamera.renderPostProcessing = previousPostProcessing;
            blurredCamera = null;
        }
        if (visible && data)
        {
            if (!blurredCamera) { blurredCamera = data; previousPostProcessing = data.renderPostProcessing; }
            if (!menuVolume)
            {
                var holder = new GameObject("Room menu background blur", typeof(Volume));
                holder.transform.SetParent(transform, false);
                // Select a layer already included by the camera; never modify its volume mask.
                for (int i = 0; i < 32; i++) if ((data.volumeLayerMask.value & (1 << i)) != 0) { holder.layer = i; break; }
                menuVolume = holder.GetComponent<Volume>(); menuVolume.isGlobal = true; menuVolume.priority = 10000;
                blurProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                blur = blurProfile.Add<DepthOfField>(true);
                blur.mode.Override(DepthOfFieldMode.Gaussian);
                blur.gaussianStart.Override(0); blur.gaussianEnd.Override(.1f);
                blur.highQualitySampling.Override(true);
                menuVolume.sharedProfile = blurProfile;
            }
            blur.gaussianMaxRadius.Override(blurRadius);
            blurredCamera.renderPostProcessing = true;
        }
        if (menuVolume) menuVolume.weight = visible && data ? 1 : 0;
    }

    private void OnDisable() { modalInput = false; UpdateTitleCinematic(false); UpdateBackground(false); }
    private void OnDestroy()
    {
        if (blurProfile)
        {
            foreach (var component in blurProfile.components) if (component) Destroy(component);
            Destroy(blurProfile);
        }
        if (menuVolume) Destroy(menuVolume.gameObject);
    }

    [ContextMenu("Rebuild room menu layout")]
    public void BuildMenu()
    {
        if (menuCanvas)
        {
            menuCanvas.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(menuCanvas.gameObject); else DestroyImmediate(menuCanvas.gameObject);
        }
        var root = new GameObject("Room Menu Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);
        menuCanvas = root.GetComponent<Canvas>();
        menuCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        menuCanvas.sortingOrder = 80;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1600, 900);
        scaler.matchWidthOrHeight = 1;
        backdrop = Graphic("Soft background dim", root.transform, Vector2.zero, Vector2.zero,
            new Color(0, 0, 0, backgroundDim), MouseMenuGraphic.Shape.Backdrop).gameObject;
        var backdropRect = backdrop.GetComponent<RectTransform>();
        backdropRect.anchorMin = Vector2.zero; backdropRect.anchorMax = Vector2.one;
        backdropRect.offsetMin = backdropRect.offsetMax = Vector2.zero;
        backdrop.GetComponent<MouseMenuGraphic>().raycastTarget = true;

        card = Group("Minimal room menu", root.transform, menuOffset).GetComponent<RectTransform>();
        card.anchorMin = card.anchorMax = card.pivot = new Vector2(.5f, .5f);
        card.sizeDelta = new Vector2(menuWidth, 490 + HeaderShift - (roomLogo ? 70 : 0));
        offline = Group("Create or join", card, Vector2.zero);
        logoImage = null;
        if (roomLogo)
        {
            var logo = new GameObject("치즈 한 조각 Logo", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            logo.transform.SetParent(offline.transform, false);
            logoImage = logo.GetComponent<RawImage>(); logoImage.texture = roomLogo; logoImage.raycastTarget = false;
            Place(logoImage.rectTransform, new Vector2((menuWidth - logoWidth) / 2, 0) + logoOffset, new Vector2(logoWidth, LogoHeight));
        }
        else
        {
            Graphic("Cheese emblem", offline.transform, new Vector2((menuWidth - 56) / 2, 0), new Vector2(56, 48), gold, MouseMenuGraphic.Shape.Cheese);
            Ray(offline.transform, new Vector2(menuWidth / 2 - 66, -19), -28);
            Ray(offline.transform, new Vector2(menuWidth / 2 + 48, -19), 28);
        }
        offlineControls = Group("Room controls", offline.transform, new Vector2(0, -HeaderShift)).GetComponent<RectTransform>();
        createButton = ButtonAt("Create room", offlineControls, "방 만들기", new Vector2(60, -80), new Vector2(menuWidth - 120, 72), gold, dark, 29);
        Label("Party size", offlineControls, "친구와 함께  ·  최대 3명", 19, new Vector2(0, -166), new Vector2(menuWidth, 32), cream);
        codeInput = InputAt("Join code", offlineControls, "코드 입력", new Vector2(0, -229), new Vector2(menuWidth - 210, 66));
        codeInput.characterLimit = 12;
        codeInput.characterValidation = InputField.CharacterValidation.Alphanumeric;
        joinButton = ButtonAt("Join room", offlineControls, "참가하기", new Vector2(menuWidth - 194, -229), new Vector2(194, 66), dark, cream, 23, true);
        lanToggle = ButtonAt("LAN options", offlineControls, "+   LAN으로 연결", new Vector2((menuWidth - 220) / 2, -303), new Vector2(220, 28), Color.clear, new Color(cream.r, cream.g, cream.b, .7f), 14);
        lanToggleText = lanToggle.GetComponentInChildren<Text>();
        lanPanel = Group("LAN controls", offlineControls, new Vector2(0, -350));
        addressInput = InputAt("LAN address", lanPanel.transform, "IP 주소", Vector2.zero, new Vector2(menuWidth, 48));
        lanHostButton = ButtonAt("LAN host", lanPanel.transform, "LAN 방 만들기", new Vector2(0, -62), new Vector2((menuWidth - 16) / 2, 48), dark, cream, 18, true);
        lanJoinButton = ButtonAt("LAN join", lanPanel.transform, "LAN 참가", new Vector2((menuWidth + 16) / 2, -62), new Vector2((menuWidth - 16) / 2, 48), dark, cream, 18, true);
        lanPanel.SetActive(false);
        mouseDecoration = Graphic("Three little mice", offlineControls, new Vector2((menuWidth - 144) / 2, -400), new Vector2(144, 68),
            new Color(gold.r, gold.g, gold.b, .85f), MouseMenuGraphic.Shape.Mice).gameObject;
        mouseDecoration.SetActive(showMouseDecoration && !roomLogo);

        connected = Group("Connected room", card, Vector2.zero);
        roleText = Label("Room role", connected.transform, "방 코드 · 친구에게 알려주세요", 20, Vector2.zero, new Vector2(menuWidth, 35), cream);
        codeText = Label("Room code", connected.transform, "ABC123", 48, new Vector2(0, -46), new Vector2(menuWidth, 70), gold, FontStyle.Bold);
        copyButton = ButtonAt("Copy code", connected.transform, "코드 복사", new Vector2((menuWidth - 160) / 2, -130), new Vector2(160, 42), dark, cream, 18, true);
        foldButton = ButtonAt("Return to game", connected.transform, "대기실로 돌아가기   [Tab]", new Vector2(40, -200), new Vector2(menuWidth - 80, 58), gold, dark, 22);
        leaveButton = ButtonAt("Leave room", connected.transform, "방 나가기", new Vector2((menuWidth - 180) / 2, -267), new Vector2(180, 30), Color.clear, cream, 16);
        // Tab only shows the room code; leaving (and closing) the room is in the ESC window (GameSettingsWindow).
        foldButton.gameObject.SetActive(false);
        leaveButton.gameObject.SetActive(false);
        connected.SetActive(false);
        statusText = Label("Connection status", card, "", 16, new Vector2(0, -336 - HeaderShift), new Vector2(menuWidth, 52), cream);
        statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
        cancelButton = ButtonAt("Cancel connection", offlineControls, "접속 취소", new Vector2(0, -290), new Vector2(menuWidth, 34), dark, cream, 17);
        cancelButton.gameObject.SetActive(false);
        collapsed = Group("Compact room bar", root.transform, compactMenuOffset);
        PlaceCompactMenu();
        unfoldButton = ButtonAt("Room menu shortcut", collapsed.transform, "", Vector2.zero, new Vector2(440, 48), dark, cream, 16, true);
        compactText = unfoldButton.GetComponentInChildren<Text>();
        collapsed.SetActive(false);
        if (Application.isPlaying && initialized) { ApplyFont(); WireButtons(); EnsureEventSystem(); }
    }

    private void PlaceCompactMenu()
    {
        var rect = collapsed.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.anchoredPosition = compactMenuOffset;
    }

    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = position; rect.sizeDelta = size;
    }
    private GameObject Group(string name, Transform parent, Vector2 position)
    {
        var go = new GameObject(name, typeof(RectTransform)); go.transform.SetParent(parent, false);
        Place(go.GetComponent<RectTransform>(), position, Vector2.zero); return go;
    }
    private RectTransform Graphic(string name, Transform parent, Vector2 position, Vector2 size, Color tint, MouseMenuGraphic.Shape shape = MouseMenuGraphic.Shape.RoundedRectangle)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(MouseMenuGraphic)); go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>(); Place(rect, position, size);
        var graphic = go.GetComponent<MouseMenuGraphic>(); graphic.Drawing = shape;
        graphic.Radius = cornerRadius; graphic.color = tint; graphic.raycastTarget = false; return rect;
    }
    private void Ray(Transform parent, Vector2 position, float angle)
    {
        var ray = Graphic("Emblem accent", parent, position, new Vector2(18, 3), gold);
        ray.localRotation = Quaternion.Euler(0, 0, angle);
    }
    private Text Label(string name, Transform parent, string value, int size, Vector2 position, Vector2 dimensions, Color tint, FontStyle style = FontStyle.Normal)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text)); go.transform.SetParent(parent, false);
        Place(go.GetComponent<RectTransform>(), position, dimensions);
        var text = go.GetComponent<Text>(); text.text = value; text.fontSize = size;
        text.font = MouseUiFont.Shared;
        text.color = tint; text.fontStyle = style; text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false; return text;
    }
    private RectTransform Surface(string name, Transform parent, Vector2 position, Vector2 size, Color tint, bool border)
    {
        var rect = Graphic(name, parent, position, size, border ? new Color(cream.r, cream.g, cream.b, .68f) : tint);
        rect.GetComponent<MouseMenuGraphic>().raycastTarget = true;
        if (border)
        {
            var inset = Graphic("Inset", rect, new Vector2(1, -1), size - new Vector2(2, 2), tint);
            inset.GetComponent<MouseMenuGraphic>().Radius = Mathf.Max(0, cornerRadius - 1);
        }
        return rect;
    }
    private Button ButtonAt(string name, Transform parent, string value, Vector2 position, Vector2 dimensions, Color background, Color foreground, int size, bool border = false)
    {
        RectTransform rect = Surface(name, parent, position, dimensions, background, border);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = border ? rect.GetChild(0).GetComponent<MouseMenuGraphic>() : rect.GetComponent<MouseMenuGraphic>();
        var colors = button.colors; colors.highlightedColor = new Color(1.1f, 1.1f, 1.1f);
        colors.pressedColor = new Color(.78f, .78f, .78f); colors.disabledColor = new Color(.6f, .6f, .6f, .65f);
        button.colors = colors;
        Label("Label", rect, value, size, Vector2.zero, dimensions, foreground, FontStyle.Bold);
        return button;
    }
    private InputField InputAt(string name, Transform parent, string placeholder, Vector2 position, Vector2 dimensions)
    {
        RectTransform rect = Surface(name, parent, position, dimensions, dark, true);
        var field = rect.gameObject.AddComponent<InputField>();
        field.targetGraphic = rect.GetChild(0).GetComponent<MouseMenuGraphic>();
        field.textComponent = Label("Value", rect, "", 23, new Vector2(20, 0), dimensions - new Vector2(40, 0), cream, FontStyle.Bold);
        field.textComponent.alignment = TextAnchor.MiddleLeft;
        var hint = Label("Placeholder", rect, placeholder, 22, new Vector2(20, 0), dimensions - new Vector2(40, 0), new Color(cream.r, cream.g, cream.b, .55f));
        hint.alignment = TextAnchor.MiddleLeft;
        field.placeholder = hint; field.customCaretColor = true; field.caretColor = gold;
        field.selectionColor = new Color(gold.r, gold.g, gold.b, .3f); return field;
    }
}
