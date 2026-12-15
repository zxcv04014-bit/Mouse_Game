using System.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 환경설정 window, opened and closed with ESC in every scene (created automatically, survives scene loads).
/// Local only: it never pauses the networked game. While it is open the cursor is free and gameplay input is held
/// (MouseRoomMenuView.CapturesGameplayInput); closing it restores the previous cursor state.
/// Same look as the room menu (MouseRoomMenuView). Rows are stacked from the top, so more settings can be added below.
/// Outside the lobby (where the Tab room menu is hidden) it also has the room actions: room code, 대기실로 돌아가기
/// (host only: brings the whole party back to MouseLobby) and 방 나가기 (MouseRelayRoomUI.StopSession).
/// </summary>
[DefaultExecutionOrder(-60)]
public sealed class GameSettingsWindow : MonoBehaviour
{
    private static GameSettingsWindow instance;
    private static readonly Color Gold = new Color32(247, 197, 110, 255);
    private static readonly Color Cream = new Color32(255, 239, 210, 255);
    private static readonly Color Dark = new Color32(29, 27, 26, 250);
    private const float Width = 560f, Radius = 12f;

    public static bool IsOpen => instance && instance.open;

    /// <summary>Opens the window from a button (the title screen's 설정).</summary>
    public static void Show()
    {
        if (!instance) Create();
        instance.SetOpen(true);
    }

    private bool open;
    private int closeFrame = -1;
    private CursorLockMode previousLock;
    private bool previousVisible;
    private Canvas canvas;
    private Font font;
    private Slider musicSlider, sfxSlider;
    private Text musicValue, sfxValue;
    private GameObject ownEventSystem;
    private float nextRowY;

    // Room section (outside the lobby only)
    private const string LobbyScene = "MouseLobby";
    private RectTransform card, inset, closeRect;
    private GameObject roomGroup;
    private Text roomCodeText, roomHint, lobbyLabel, leaveLabel, copyLabel;
    private Button copyButton, lobbyButton, leaveButton;
    private float soundHeight, roomHeight;
    private string confirming; // "lobby" / "leave" while waiting for the second click
    private float confirmUntil, copiedUntil;
    private bool returningToLobby;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (instance) return;
        var go = new GameObject("Game Settings Window");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<GameSettingsWindow>();
    }

    private void Awake()
    {
        font = MouseUiFont.Shared;
        Build();
        canvas.gameObject.SetActive(false);
    }

    private void Start() => GameAudioSettings.Apply();

    private void Update()
    {
        // Close one frame after the request, so the click on 닫기 does not also reach the game.
        if (closeFrame >= 0 && Time.frameCount >= closeFrame) { closeFrame = -1; SetOpen(false); }
        if (open) { EnsureEventSystem(); RefreshRoom(); }
        var keyboard = Keyboard.current;
        if (keyboard == null || !keyboard.escapeKey.wasPressedThisFrame || TypingInField()) return;
        if (open) SetOpen(false); else SetOpen(true);
    }

    private void OnApplicationQuit() => GameAudioSettings.Save();

    private static bool TypingInField()
    {
        var selected = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
        return selected && selected.TryGetComponent(out InputField field) && field.isFocused;
    }

    private void SetOpen(bool value)
    {
        if (open == value) return;
        open = value;
        if (open)
        {
            previousLock = Cursor.lockState; previousVisible = Cursor.visible;
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            musicSlider.SetValueWithoutNotify(GameAudioSettings.MusicVolume);
            sfxSlider.SetValueWithoutNotify(GameAudioSettings.SfxVolume);
            RefreshLabels();
            confirming = null;
            RefreshRoom();
            EnsureEventSystem();
            canvas.gameObject.SetActive(true);
        }
        else
        {
            canvas.gameObject.SetActive(false);
            if (ownEventSystem) { Destroy(ownEventSystem); ownEventSystem = null; }
            EventSystem.current?.SetSelectedGameObject(null);
            Cursor.lockState = previousLock; Cursor.visible = previousVisible;
            GameAudioSettings.Save();
        }
    }

    // The sliders need a working EventSystem the whole time the window is open. The one a scene or the room menu
    // brought can go away (scene change, its object turned off) after the first drag, which left the sliders dead:
    // keep our own as a fallback for as long as there is no other one.
    private void EnsureEventSystem()
    {
        var current = EventSystem.current;
        if (current && current.isActiveAndEnabled && current.currentInputModule) return;
        if (!ownEventSystem)
        {
            ownEventSystem = new GameObject("Settings EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            ownEventSystem.transform.SetParent(transform, false);
            ownEventSystem.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
        }
        var own = ownEventSystem.GetComponent<EventSystem>();
        if (EventSystem.current != own) EventSystem.current = own;
    }

    private void RefreshLabels()
    {
        musicValue.text = Mathf.RoundToInt(GameAudioSettings.MusicVolume * 100f) + "%";
        sfxValue.text = Mathf.RoundToInt(GameAudioSettings.SfxVolume * 100f) + "%";
    }

    // ---------------------------------------------------------------- layout

    private void Build()
    {
        var root = new GameObject("Settings Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);
        canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200; // above the room menu (80) and the HUD
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1600, 900);
        scaler.matchWidthOrHeight = .5f;

        // Dim backdrop; clicking it does nothing (keeps clicks off the game).
        var dim = Graphic("Backdrop", root.transform, Vector2.zero, Vector2.zero, new Color(0f, 0f, 0f, .45f), 0f);
        dim.anchorMin = Vector2.zero; dim.anchorMax = Vector2.one; dim.offsetMin = dim.offsetMax = Vector2.zero;
        dim.GetComponent<MouseMenuGraphic>().raycastTarget = true;

        const float height = 400f;
        card = Graphic("Settings Card", root.transform, Vector2.zero, new Vector2(Width, height), new Color(Cream.r, Cream.g, Cream.b, .68f), Radius);
        card.anchorMin = card.anchorMax = card.pivot = new Vector2(.5f, .5f);
        card.anchoredPosition = Vector2.zero;
        card.GetComponent<MouseMenuGraphic>().raycastTarget = true;
        inset = Graphic("Inset", card, new Vector2(1, -1), new Vector2(Width - 2, height - 2), Dark, Radius - 1);

        Label("Title", inset, "환경설정", 34, new Vector2(0, -26), new Vector2(Width, 48), Gold, FontStyle.Bold);
        Graphic("Title rule", inset, new Vector2(Width * .5f - 60, -82), new Vector2(120, 3), Gold, 1.5f);

        nextRowY = -108f;
        Section(inset, "소리");
        musicSlider = SliderRow(inset, "배경음악", out musicValue, v => { GameAudioSettings.SetMusicVolume(v); RefreshLabels(); });
        sfxSlider = SliderRow(inset, "효과음", out sfxValue, v => { GameAudioSettings.SetSfxVolume(v); RefreshLabels(); });
        var note = Label("Music note", inset, "배경음악에는 숲·신전 환경음도 포함돼요", 16, new Vector2(40, nextRowY + 6), new Vector2(Width - 80, 24),
            new Color(Cream.r, Cream.g, Cream.b, .6f));
        note.alignment = TextAnchor.MiddleLeft;
        nextRowY -= 30f;
        // Future settings go here (call Section / SliderRow again before the room section).
        soundHeight = -nextRowY + 30f;

        // Room actions, shown outside the lobby only (the lobby has the Tab room menu).
        roomGroup = new GameObject("Room Section", typeof(RectTransform));
        roomGroup.transform.SetParent(inset, false);
        Place(roomGroup.GetComponent<RectTransform>(), Vector2.zero, Vector2.zero);
        var room = roomGroup.GetComponent<RectTransform>();
        nextRowY -= 6f;
        Graphic("Room rule", room, new Vector2(40, nextRowY + 8), new Vector2(Width - 82, 1), new Color(Cream.r, Cream.g, Cream.b, .25f), 0f);
        Section(room, "방");
        roomCodeText = Label("Room code", room, "", 22, new Vector2(40, nextRowY), new Vector2(Width - 240, 40), Cream, FontStyle.Bold);
        roomCodeText.alignment = TextAnchor.MiddleLeft;
        copyButton = Button(room, "코드 복사", new Vector2(Width - 182, nextRowY), new Vector2(140, 40), Dark, Cream, 18, true);
        copyLabel = copyButton.GetComponentInChildren<Text>();
        copyButton.onClick.AddListener(() =>
        {
            var ui = RoomUI();
            if (ui && !string.IsNullOrEmpty(ui.HostedJoinCode)) { GUIUtility.systemCopyBuffer = ui.HostedJoinCode; copiedUntil = Time.unscaledTime + 2f; }
        });
        nextRowY -= 52f;
        float half = (Width - 82 - 12) * .5f;
        lobbyButton = Button(room, "대기실로 돌아가기", new Vector2(40, nextRowY), new Vector2(half, 50), Dark, Cream, 19, true);
        lobbyLabel = lobbyButton.GetComponentInChildren<Text>();
        lobbyButton.onClick.AddListener(() => Confirm("lobby"));
        leaveButton = Button(room, "방 나가기", new Vector2(40 + half + 12, nextRowY), new Vector2(half, 50), Dark, Cream, 19, true);
        leaveLabel = leaveButton.GetComponentInChildren<Text>();
        leaveButton.onClick.AddListener(() => Confirm("leave"));
        nextRowY -= 56f;
        roomHint = Label("Room hint", room, "", 16, new Vector2(40, nextRowY), new Vector2(Width - 80, 24), new Color(Cream.r, Cream.g, Cream.b, .6f));
        nextRowY -= 30f;
        roomHeight = -nextRowY - soundHeight + 30f;

        var close = Button(inset, "닫기   [ESC]", Vector2.zero, new Vector2(Width - 82, 56), Gold, Dark, 22, false);
        closeRect = close.GetComponent<RectTransform>();
        close.onClick.AddListener(() => closeFrame = Time.frameCount + 1);
        foreach (var button in root.GetComponentsInChildren<Button>(true)) button.onClick.AddListener(GameSfx.UIClick);
        Layout(false);
    }

    // Card height: sound section, optional room section, then the close button.
    private const float CodeRowHeight = 52f;
    private void Layout(bool withRoom, bool lobbyCompact = false)
    {
        roomGroup.SetActive(withRoom);
        float content = soundHeight + (withRoom ? roomHeight - (lobbyCompact ? CodeRowHeight : 0f) : 0f);
        float height = content + 100f;
        card.sizeDelta = new Vector2(Width, height);
        inset.sizeDelta = new Vector2(Width - 2, height - 2);
        closeRect.anchoredPosition = new Vector2(40, -content - 10f);
    }

    // ---------------------------------------------------------------- room actions

    private static MouseRelayRoomUI RoomUI() => FindAnyObjectByType<MouseRelayRoomUI>();
    private static bool InLobby => SceneManager.GetActiveScene().name == LobbyScene;

    private void RefreshRoom()
    {
        var nm = NetworkManager.Singleton;
        bool online = nm && nm.IsListening;
        bool show = online; // 방 나가기 is here in every scene; code + 대기실로 돌아가기 only outside the lobby
        bool inLobby = InLobby;
        if (roomGroup.activeSelf != show) Layout(show, inLobby);
        if (!show) return;
        if (roomCodeText.gameObject.activeSelf == inLobby)
        {
            Layout(true, inLobby);
            roomCodeText.gameObject.SetActive(!inLobby);
            lobbyButton.gameObject.SetActive(!inLobby);
            // In the lobby the code row and 대기실로 돌아가기 go away: 방 나가기 takes the full width.
            var leaveRect = leaveButton.GetComponent<RectTransform>();
            var lobbyRect = lobbyButton.GetComponent<RectTransform>();
            // ...and moves up into the code row's place, with the hint under it.
            leaveRect.anchoredPosition = inLobby ? lobbyRect.anchoredPosition + new Vector2(0, CodeRowHeight) : lobbyRect.anchoredPosition + new Vector2(lobbyRect.sizeDelta.x + 12, 0);
            var hintRect = roomHint.rectTransform;
            hintRect.anchoredPosition = new Vector2(hintRect.anchoredPosition.x, lobbyRect.anchoredPosition.y - 56f + (inLobby ? CodeRowHeight : 0f));
            leaveRect.sizeDelta = new Vector2(inLobby ? Width - 82 : lobbyRect.sizeDelta.x, lobbyRect.sizeDelta.y);
            leaveRect.GetChild(0).GetComponent<RectTransform>().sizeDelta = leaveRect.sizeDelta - new Vector2(2, 2);
            leaveLabel.rectTransform.sizeDelta = leaveRect.sizeDelta;
        }
        var ui = RoomUI();
        string code = ui ? ui.HostedJoinCode : "";
        roomCodeText.text = string.IsNullOrEmpty(code) ? (nm.IsHost ? "방 코드  LAN" : "친구의 방에 참가 중") : "방 코드  " + code;
        copyButton.gameObject.SetActive(!inLobby && !string.IsNullOrEmpty(code));
        copyLabel.text = Time.unscaledTime < copiedUntil ? "복사 완료" : "코드 복사";
        if (confirming != null && Time.unscaledTime > confirmUntil) confirming = null;
        lobbyButton.interactable = nm.IsHost && !returningToLobby;
        leaveButton.interactable = !returningToLobby;
        lobbyLabel.text = confirming == "lobby" ? "정말 돌아갈까요? (다시 클릭)" : "대기실로 돌아가기";
        leaveLabel.text = confirming == "leave" ? "정말 나갈까요? (다시 클릭)" : "방 나가기";
        roomHint.text = confirming == "lobby" ? "모든 파티원이 함께 대기실로 돌아가요"
            : confirming == "leave" ? (nm.IsHost ? "방장이 나가면 방이 닫혀요" : "연결을 끊고 대기실로 돌아가요")
            : nm.IsHost || inLobby ? "" : "대기실로 돌아가기는 방장만 할 수 있어요";
    }

    // First click arms the action for a few seconds, the second click does it.
    private void Confirm(string action)
    {
        if (confirming != action) { confirming = action; confirmUntil = Time.unscaledTime + 3f; return; }
        confirming = null;
        if (action == "leave")
        {
            closeFrame = Time.frameCount + 1;
            var ui = RoomUI();
            if (ui) ui.StopSession();
            else
            {
                if (NetworkManager.Singleton && NetworkManager.Singleton.IsListening) NetworkManager.Singleton.Shutdown();
                SceneManager.LoadScene(LobbyScene);
            }
        }
        else if (action == "lobby" && NetworkManager.Singleton && NetworkManager.Singleton.IsHost && !returningToLobby)
        {
            closeFrame = Time.frameCount + 1;
            StartCoroutine(ReturnPartyToLobby());
        }
    }

    // Host: the same networked scene change the Cerberus ending uses (fade on every client, then load MouseLobby).
    private IEnumerator ReturnPartyToLobby()
    {
        returningToLobby = true;
        var nm = NetworkManager.Singleton;
        var session = nm ? nm.GetComponent<MouseNetworkSession>() : null;
        if (session) session.PrepareSceneTransition(); else MouseSceneTransition.Cover();
        float deadline = Time.unscaledTime + MouseSceneTransition.FadeOutSeconds + 1.5f;
        while (!MouseSceneTransition.IsCovered && Time.unscaledTime < deadline && nm && nm.IsListening) yield return null;
        yield return new WaitForEndOfFrame();
        float retryUntil = Time.unscaledTime + 5f;
        while (nm && nm.IsServer && nm.IsListening)
        {
            var result = nm.SceneManager.LoadScene(LobbyScene, LoadSceneMode.Single);
            if (result == SceneEventProgressStatus.Started) break;
            if (result != SceneEventProgressStatus.SceneEventInProgress || Time.unscaledTime >= retryUntil)
            {
                Debug.LogWarning("[GameSettingsWindow] could not load " + LobbyScene + ": " + result, this);
                MouseSceneTransition.Reveal();
                break;
            }
            yield return new WaitForSecondsRealtime(.25f);
        }
        returningToLobby = false;
    }

    private void Section(RectTransform parent, string title)
    {
        var label = Label("Section " + title, parent, title, 20, new Vector2(40, nextRowY), new Vector2(Width - 80, 30), Gold, FontStyle.Bold);
        label.alignment = TextAnchor.MiddleLeft;
        nextRowY -= 40f;
    }

    private Slider SliderRow(RectTransform parent, string title, out Text valueText, UnityEngine.Events.UnityAction<float> changed)
    {
        var name = Label(title, parent, title, 22, new Vector2(40, nextRowY), new Vector2(120, 40), Cream, FontStyle.Bold);
        name.alignment = TextAnchor.MiddleLeft;
        valueText = Label(title + " value", parent, "100%", 20, new Vector2(Width - 110, nextRowY), new Vector2(70, 40), Cream);
        valueText.alignment = TextAnchor.MiddleRight;

        const float trackWidth = Width - 300f;
        var area = new GameObject(title + " Slider", typeof(RectTransform), typeof(Slider));
        area.transform.SetParent(parent, false);
        var areaRect = area.GetComponent<RectTransform>();
        Place(areaRect, new Vector2(170, nextRowY), new Vector2(trackWidth, 40));

        var track = Graphic("Track", areaRect, new Vector2(0, -15), new Vector2(trackWidth, 10), new Color(Cream.r, Cream.g, Cream.b, .25f), 5f);
        track.GetComponent<MouseMenuGraphic>().raycastTarget = true;
        var fillArea = new GameObject("Fill Area", typeof(RectTransform)).GetComponent<RectTransform>();
        fillArea.SetParent(areaRect, false); Place(fillArea, new Vector2(0, -15), new Vector2(trackWidth, 10));
        var fill = Graphic("Fill", fillArea, Vector2.zero, Vector2.zero, Gold, 5f);
        fill.anchorMin = Vector2.zero; fill.anchorMax = Vector2.one; fill.offsetMin = fill.offsetMax = Vector2.zero;
        var handleArea = new GameObject("Handle Area", typeof(RectTransform)).GetComponent<RectTransform>();
        handleArea.SetParent(areaRect, false); Place(handleArea, new Vector2(11, 0), new Vector2(trackWidth - 22, 40));
        var handle = Graphic("Handle", handleArea, Vector2.zero, new Vector2(22, 22), Cream, 11f);
        handle.anchorMin = handle.anchorMax = handle.pivot = new Vector2(.5f, .5f);
        handle.sizeDelta = new Vector2(22, -18); // the slider stretches the handle to the area height (40): 22 tall
        handle.GetComponent<MouseMenuGraphic>().raycastTarget = true;

        var slider = area.GetComponent<Slider>();
        slider.fillRect = fill; slider.handleRect = handle; slider.targetGraphic = handle.GetComponent<MouseMenuGraphic>();
        slider.direction = Slider.Direction.LeftToRight; slider.minValue = 0f; slider.maxValue = 1f;
        var colors = slider.colors; colors.highlightedColor = new Color(1.1f, 1.1f, 1.1f); colors.pressedColor = Gold; slider.colors = colors;
        slider.onValueChanged.AddListener(changed);
        nextRowY -= 52f;
        return slider;
    }

    // Same as MouseRoomMenuView.ButtonAt: a filled button, or a dark one with a cream border.
    private Button Button(RectTransform parent, string text, Vector2 position, Vector2 size, Color background, Color foreground, int fontSize, bool border)
    {
        var rect = Graphic(text, parent, position, size, border ? new Color(Cream.r, Cream.g, Cream.b, .68f) : background, Radius);
        var graphic = rect.GetComponent<MouseMenuGraphic>(); graphic.raycastTarget = true;
        if (border)
        {
            graphic = Graphic("Inset", rect, new Vector2(1, -1), size - new Vector2(2, 2), background, Radius - 1).GetComponent<MouseMenuGraphic>();
            graphic.raycastTarget = true;
        }
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = graphic;
        var colors = button.colors; colors.highlightedColor = new Color(1.1f, 1.1f, 1.1f); colors.pressedColor = new Color(.78f, .78f, .78f);
        colors.disabledColor = new Color(.6f, .6f, .6f, .5f); button.colors = colors;
        Label("Label", rect, text, fontSize, Vector2.zero, size, foreground, FontStyle.Bold);
        return button;
    }

    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = position; rect.sizeDelta = size;
    }

    private static RectTransform Graphic(string name, Transform parent, Vector2 position, Vector2 size, Color tint, float radius)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(MouseMenuGraphic));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>(); Place(rect, position, size);
        var graphic = go.GetComponent<MouseMenuGraphic>();
        graphic.Drawing = MouseMenuGraphic.Shape.RoundedRectangle; graphic.Radius = radius;
        graphic.color = tint; graphic.raycastTarget = false;
        return rect;
    }

    private Text Label(string name, Transform parent, string value, int size, Vector2 position, Vector2 dimensions, Color tint, FontStyle style = FontStyle.Normal)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        Place(go.GetComponent<RectTransform>(), position, dimensions);
        var text = go.GetComponent<Text>();
        text.text = value; text.fontSize = size; text.font = font ? font : MouseUiFont.Shared;
        text.color = tint; text.fontStyle = style; text.alignment = TextAnchor.MiddleCenter; text.raycastTarget = false;
        return text;
    }
}
