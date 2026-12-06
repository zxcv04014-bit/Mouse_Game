using UnityEngine;
using UnityEngine.InputSystem;

namespace ForestTemple
{
    /// <summary>
    /// Stone picture sign at the start of a forest temple zone. Standing next to it shows "[E] look"; pressing E shows
    /// the zone's picture large on that player's own screen (nothing is networked). E, Esc, a click or walking away
    /// closes it.
    /// </summary>
    public sealed class ForestZoneSign : MonoBehaviour
    {
        [SerializeField] private Texture2D picture;
        [SerializeField] private string title = "";
        [SerializeField, Min(.5f)] private float reach = 2.8f;
        [SerializeField] private Key key = Key.E;
        [SerializeField, Tooltip("Where reach is measured from (the board). Defaults to this transform.")] private Transform anchor;

        private NetworkMousePlayer local;
        private float nextScan;
        private bool near, open;
        private GUIStyle promptStyle, captionStyle;

        private static ForestZoneSign openSign;   // only one picture at a time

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
                open = true; openSign = this;
            }
        }

        private void Close()
        {
            open = false;
            if (openSign == this) openSign = null;
        }

        private void OnDisable() => Close();

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            bool showPrompt = near && openSign == null && !open && Application.isFocused;
            string prompt = "[" + key + "] 표지판 보기" + (string.IsNullOrEmpty(title) ? "" : " - " + title);
            if (MouseSceneTransition.IsTransitioning || !Application.isFocused) return;
            if (promptStyle == null)
            {
                promptStyle = new GUIStyle(GUI.skin.label) { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter, fontSize = 18, normal = { textColor = new Color(1f, .90f, .68f) } };
                captionStyle = new GUIStyle(GUI.skin.label) { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter, fontSize = 18, normal = { textColor = new Color(1f, .95f, .85f) } };
            }
            if (open && picture)
            {
                GUI.color = new Color(0f, 0f, 0f, .72f);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = Color.white;
                float maxW = Screen.width * .92f, maxH = Screen.height * .8f;
                float aspect = (float)picture.width / picture.height;
                float w = Mathf.Min(maxW, maxH * aspect), h = w / aspect;
                var r = new Rect((Screen.width - w) * .5f, (Screen.height - h) * .5f - 20f, w, h);
                GUI.DrawTexture(r, picture, ScaleMode.ScaleToFit);
                string caption = (string.IsNullOrEmpty(title) ? "" : title + "   ") + "[" + key + "] 닫기";
                GUI.Label(new Rect(0, r.yMax + 12f, Screen.width, 32f), caption, captionStyle);
            }
            else if (showPrompt && !MouseRoomMenuView.CapturesGameplayInput)
            {
                GUI.Label(new Rect(0, Screen.height * .79f, Screen.width, 42f), prompt, promptStyle);
            }
        }
    }
}
