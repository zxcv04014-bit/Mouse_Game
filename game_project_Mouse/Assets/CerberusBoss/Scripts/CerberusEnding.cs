using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace CerberusBoss
{
    /// <summary>
    /// Ending of the game (after Cerberus falls), played inside the boss room:
    /// - Before the fight the princess mouse sits in an iron cage on the boss dais, in front of the sealed royal gate.
    /// - Some seconds after the boss dies: fade, the mice are placed in front of the cage, cutscene camera,
    ///   the cage is hauled up, the princess walks out to the mice, story lines are shown (letterbox subtitles).
    /// - Then the credits scroll over a slow orbit shot ([Space] skips), and the end card stays on screen with
    ///   two buttons: back to the waiting room (everyone, server loads the lobby) or leave the room.
    /// The server only decides when the ending starts (one NetworkVariable); every client plays the same timeline
    /// from that time, so a late frame or a late join lands on the same moment.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CerberusEnding : NetworkBehaviour
    {
        [SerializeField] private CerberusChainEncounter encounter;

        [Header("Princess")]
        [SerializeField, Tooltip("Princess mouse prefab (feet at the origin, facing +Z, about 1.5 m tall). Empty = built-in placeholder (pink dress + crown).")]
        private GameObject princessPrefab;
        [SerializeField, Min(.05f)] private float princessScale = 1f;
        [SerializeField, Tooltip("Optional Animator states on the princess prefab. A missing state is skipped and a simple procedural motion is used.")]
        private string idleState = "Idle", walkState = "Walk", happyState = "Cheer";

        [Header("Cage (boss dais, in front of the sealed royal gate)")]
        [SerializeField] private Vector3 cagePosition = new Vector3(0f, 1.2f, -50f);
        [SerializeField, Tooltip("0 = the cage door faces +Z (the arena).")] private float cageYaw;
        [SerializeField] private Material ironMaterial;
        [SerializeField, Min(.8f)] private float cageRadius = 1.5f;
        [SerializeField, Min(1.5f)] private float cageHeight = 3f;

        [Header("Flow")]
        [SerializeField, Min(0f), Tooltip("Seconds after the boss dies before the ending starts (death animation 4 s + defeat banner).")]
        private float startDelay = 6.5f;
        [SerializeField, TextArea(1, 3), Tooltip("One subtitle per entry. \"Name|line\" shows the name in gold above the line.")]
        private string[] storyLines =
        {
            "케르베로스가 쓰러지자, 왕실 문 앞을 막고 있던 철창이 마침내 풀려났다.",
            "공주|…정말로, 나를 구하러 와 준 거야?",
            "숲의 신전을 지나고, 메두사의 섬을 건너, 지옥문의 파수견까지.",
            "공주|고마워, 용감한 쥐 구조대!",
            "그렇게, 세 마리 쥐의 구출 작전은 끝이 났다.",
        };
        [SerializeField, Min(1f)] private float lineSeconds = 3.8f;
        [SerializeField, TextArea(1, 2), Tooltip("\"# Title\", \"## Section\", \"Name|Role\", plain text, or empty for a gap.")]
        private string[] credits =
        {
            "# 구하러 왔쥐",
            "",
            "## 만든 사람들",
            "허재형|케르베로스 성 · 케르베로스 보스 · 엔딩",
            "seongin.h|쥐 캐릭터 · 전투 · 멀티플레이 · 숲 신전 · 메두사 · 사운드",
            "김정영|두루마리 · 아이템 모델",
            "",
            "## 사용한 도구",
            "Unity 6 · Netcode for GameObjects · Blender",
            "",
            "## 사용한 에셋",
            "Adjustable Slash VFX Pack · Vefects · Matthew Guz",
            "",
            "## 그리고",
            "끝까지 함께해 준 당신에게",
        };
        [SerializeField, Min(5f)] private float creditsSeconds = 26f;
        [SerializeField] private string endTitle = "구하러 왔쥐";
        [SerializeField] private string endSubtitle = "플레이해 주셔서 감사합니다!";
        [SerializeField] private string lobbyScene = "MouseLobby";

        [Header("Sound")]
        [SerializeField] private AudioClip music;
        [SerializeField, Range(0f, 1f)] private float musicVolume = .35f;
        [SerializeField] private AudioClip cageSound;

        // ---- timeline (seconds since the ending started) ----
        private const float TTeleport = .5f, TCamOn = .9f, TCageUp = 2.2f, CageUpLen = 2.2f, CageLift = 6f;
        private const float TWalk = 4.6f, WalkLen = 2.4f, WalkDistance = 3.2f, TLines = 3.2f, TShotB = 11f;
        private const float PlayerDistance = 7.5f;
        private float LinesEnd => TLines + Mathf.Max(1, storyLines.Length) * lineSeconds;
        private float TCover2 => LinesEnd + .3f;
        private float TCredits => TCover2 + 1f;
        private float TEnd => TCredits + creditsSeconds;

        // ---- synced ----
        private readonly NetworkVariable<double> endingStart = new NetworkVariable<double>(-1d);
        private readonly NetworkVariable<bool> lobbyRequested = new NetworkVariable<bool>();

        // ---- server ----
        private float defeatedSeen = -1f; private bool placedPlayers, loading;

        // ---- client ----
        private Vector3 cage; private Vector3 fwd = Vector3.forward, right = Vector3.right;
        private Transform cageRoot, cageLift, princess, princessPose;
        private Collider cageCollider;
        private Animator princessAnim; private string princessAnimNow;
        private Camera cam; private AudioSource musicSource; private readonly List<AudioSource> fadedMusic = new List<AudioSource>();
        private readonly bool[] step = new bool[6];
        private float skip; private bool locked;
        private readonly List<Behaviour> pausedCameras = new List<Behaviour>();
        private GUIStyle textStyle;

        private double Now => NetworkManager ? NetworkManager.ServerTime.Time : Time.timeAsDouble;
        private bool Started => IsSpawned && endingStart.Value >= 0d;
        private float Since => Started ? (float)(Now - endingStart.Value) + skip : -1f;

        public void Configure(CerberusChainEncounter enc, Vector3 cagePos, float yaw, Material iron, AudioClip bgm, AudioClip sfx)
        {
            encounter = enc; cagePosition = cagePos; cageYaw = yaw; ironMaterial = iron; music = bgm; cageSound = sfx;
        }

        // =====================================================================
        private void Awake()
        {
            if (!encounter) encounter = FindFirstObjectByType<CerberusChainEncounter>();
            fwd = Quaternion.Euler(0f, cageYaw, 0f) * Vector3.forward;
            right = Vector3.Cross(Vector3.up, fwd);
            cage = cagePosition;
        }

        // Start: every scene collider is registered by now, so the floor check is reliable.
        private void Start()
        {
            cage = Ground(cagePosition);   // before the cage has a collider of its own
            BuildCage();
            BuildPrincess();
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer && endingStart.Value < 0d) { defeatedSeen = -1f; placedPlayers = loading = false; }
        }

        public override void OnNetworkDespawn() => RestoreLocal();

        public override void OnDestroy()
        {
            RestoreLocal();
            base.OnDestroy();
        }

        private void Update()
        {
            if (IsSpawned && IsServer) ServerTick();
            float t = Since;
            AnimateCageAndPrincess(t);
            if (t < 0f) return;
            ClientTimeline(t);
        }

        private void LateUpdate()
        {
            float t = Since;
            if (t >= 0f && cam && cam.enabled) MoveCamera(t);
        }

        // =====================================================================
        // Server: start after the boss has been dead for startDelay, then put the mice in front of the cage.
        private void ServerTick()
        {
            if (endingStart.Value < 0d)
            {
                bool dead = encounter && encounter.Phase == CerberusPhase.Defeated;
                if (!dead) { defeatedSeen = -1f; return; }
                if (defeatedSeen < 0f) defeatedSeen = Time.time;
                if (Time.time - defeatedSeen >= startDelay) endingStart.Value = Now;
                return;
            }
            if (!placedPlayers && Now - endingStart.Value >= TTeleport) { placedPlayers = true; PlacePlayers(); }
        }

        private void PlacePlayers()
        {
            var list = new List<MouseOwnerNetworkTransform>();
            foreach (var c in NetworkManager.ConnectedClientsList)
                if (c.PlayerObject && c.PlayerObject.TryGetComponent(out MouseOwnerNetworkTransform m)) list.Add(m);
            int n = Mathf.Max(1, list.Count);
            var facing = Quaternion.LookRotation(-fwd, Vector3.up);
            for (int i = 0; i < list.Count; i++)
                list[i].MoveToSceneSpawnRpc(Slot(i, n) + Vector3.up * .3f, facing);

            // A mouse that is dead right now respawns a few seconds later at a spawn point (MouseHealth: slot =
            // its place in the client list, points sorted by name). Move the points onto the same rescue line so it
            // joins the others in front of the princess instead of waking up alone at the castle entrance.
            var points = FindObjectsByType<MouseNetworkSpawnPoint>(FindObjectsSortMode.None);
            System.Array.Sort(points, (a, b) => string.CompareOrdinal(a.name, b.name));
            for (int i = 0; i < points.Length; i++)
                points[i].transform.SetPositionAndRotation(Slot(Mathf.Min(i, n - 1), n) + Vector3.up * .3f, facing);
        }

        private Vector3 Slot(int i, int n) => Ground(cage + fwd * PlayerDistance + right * ((i - (n - 1) * .5f) * 1.9f));

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestLobbyRpc() => ServerReturnToLobby();

        private void ServerReturnToLobby()
        {
            if (!IsServer || loading) return;
            loading = true; lobbyRequested.Value = true;
            StartCoroutine(LoadLobby());
        }

        private IEnumerator LoadLobby()
        {
            var nm = NetworkManager;
            var session = nm ? nm.GetComponent<MouseNetworkSession>() : null;
            if (session) session.PrepareSceneTransition(); else MouseSceneTransition.Cover();
            float deadline = Time.unscaledTime + MouseSceneTransition.FadeOutSeconds + 1.5f;
            while (!MouseSceneTransition.IsCovered && Time.unscaledTime < deadline && nm && nm.IsListening) yield return null;
            yield return new WaitForEndOfFrame();
            float retryUntil = Time.unscaledTime + 5f;
            while (true)
            {
                if (!nm || !nm.IsServer || !nm.IsListening) { Fail("network stopped"); yield break; }
                var result = nm.SceneManager.LoadScene(lobbyScene, LoadSceneMode.Single);
                if (result == SceneEventProgressStatus.Started) yield break;
                if (result != SceneEventProgressStatus.SceneEventInProgress || Time.unscaledTime >= retryUntil) { Fail(result.ToString()); yield break; }
                yield return new WaitForSecondsRealtime(.25f);
            }

            void Fail(string why)
            {
                loading = false; if (IsSpawned) lobbyRequested.Value = false;
                MouseSceneTransition.Reveal();
                Debug.LogWarning("[CerberusEnding] could not load " + lobbyScene + ": " + why, this);
            }
        }

        private void LeaveRoom()
        {
            var ui = FindAnyObjectByType<MouseRelayRoomUI>();
            if (ui) { ui.StopSession(); return; }
            if (NetworkManager.Singleton && NetworkManager.Singleton.IsListening) NetworkManager.Singleton.Shutdown();
            SceneManager.LoadScene(lobbyScene);
        }

        // =====================================================================
        // Client timeline
        private void ClientTimeline(float t)
        {
            if (!step[0]) { step[0] = true; MouseSceneTransition.Cover(); Lock(true); FadeOutSceneMusic(); }
            if (!step[1] && t >= TCamOn) { step[1] = true; SetCamera(true); HidePartyHud(true); MouseSceneTransition.Reveal(); StartMusic(); }
            if (!step[2] && t >= TCageUp) { step[2] = true; if (cageSound) GameSfx.PlayAt(cageSound, cage + Vector3.up * 2f, 1f, .8f); }
            if (!step[3] && t >= TCover2 && t < TCredits) { step[3] = true; MouseSceneTransition.Cover(); }
            if (!step[4] && t >= TCredits) { step[4] = true; step[3] = true; MouseSceneTransition.Reveal(); }
            if (!step[5] && t >= TEnd) { step[5] = true; }

            KeepLocked();
            if (musicSource && musicSource.volume < musicVolume)
                musicSource.volume = Mathf.MoveTowards(musicSource.volume, musicVolume, Time.unscaledDeltaTime * musicVolume / 2.5f);
            foreach (var s in fadedMusic) if (s) s.volume = Mathf.MoveTowards(s.volume, 0f, Time.unscaledDeltaTime * .5f);

            if (t >= TCredits && t < TEnd && Keyboard.current != null && Application.isFocused
                && (Keyboard.current.spaceKey.wasPressedThisFrame || Keyboard.current.enterKey.wasPressedThisFrame))
                skip += TEnd - t;
            if (t >= TEnd) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
        }

        private void Lock(bool on)
        {
            if (locked == on) return;
            locked = on;
            if (on)
            {
                // The follow camera grabs the mouse cursor every frame; pause it (it releases the cursor when disabled).
                foreach (var c in FindObjectsByType<PlayerFreeCamera>(FindObjectsSortMode.None))
                    if (c.enabled) { c.enabled = false; pausedCameras.Add(c); }
                KeepLocked();
            }
            else
            {
                var me = MouseNetworkSession.LocalPlayer;
                if (me && me.TryGetComponent(out MouseMovement move)) move.enabled = true;
                foreach (var c in pausedCameras) if (c) c.enabled = true;
                pausedCameras.Clear();
            }
        }

        // The teleport re-runs the player's local setup, which turns movement back on; keep it off.
        private void KeepLocked()
        {
            if (!locked) return;
            var me = MouseNetworkSession.LocalPlayer;
            if (!me) return;
            if (me.TryGetComponent(out MouseMovement move) && move.enabled) move.enabled = false;
            if (me.TryGetComponent(out Rigidbody body) && !body.isKinematic)
            { var v = body.linearVelocity; v.x = 0f; v.z = 0f; body.linearVelocity = v; }
        }

        // The team's hearts HUD (MousePartyHud canvas) would sit on top of the letterbox and the credits:
        // switch its canvas off locally for the ending and back on when this scene goes away.
        private readonly List<Canvas> hiddenHud = new List<Canvas>();
        private void HidePartyHud(bool hide)
        {
            if (hide)
            {
                foreach (var hud in FindObjectsByType<MousePartyHud>(FindObjectsSortMode.None))
                    foreach (var c in hud.GetComponentsInChildren<Canvas>(true))
                        if (c.enabled) { c.enabled = false; hiddenHud.Add(c); }
            }
            else
            {
                foreach (var c in hiddenHud) if (c) c.enabled = true;
                hiddenHud.Clear();
            }
        }

        private void RestoreLocal()
        {
            HidePartyHud(false);
            Lock(false);
            if (cam) { cam.enabled = false; Destroy(cam.gameObject); cam = null; }
        }

        private void FadeOutSceneMusic()
        {
            foreach (var m in FindObjectsByType<SceneMusic>(FindObjectsSortMode.None))
            {
                m.enabled = false;   // it would raise the volume again
                if (m.TryGetComponent(out AudioSource s)) fadedMusic.Add(s);
            }
        }

        private void StartMusic()
        {
            if (!music) return;
            if (!musicSource)
            {
                musicSource = gameObject.AddComponent<AudioSource>();
                musicSource.clip = music; musicSource.loop = true; musicSource.spatialBlend = 0f;
                musicSource.playOnAwake = false; musicSource.priority = 0; musicSource.volume = 0f;
            }
            if (!musicSource.isPlaying) musicSource.Play();
        }

        // =====================================================================
        // Camera
        private void SetCamera(bool on)
        {
            if (on && !cam)
            {
                var go = new GameObject("Cerberus ending camera");
                cam = go.AddComponent<Camera>();
                cam.enabled = false;
                var source = GameplayCamera();
                if (source)
                {
                    cam.CopyFrom(source);
                    var from = source.GetUniversalAdditionalCameraData();
                    var to = cam.GetUniversalAdditionalCameraData();
                    if (from && to)
                    {
                        to.renderPostProcessing = from.renderPostProcessing;
                        to.antialiasing = from.antialiasing;
                        to.antialiasingQuality = from.antialiasingQuality;
                        to.volumeLayerMask = from.volumeLayerMask;
                        to.volumeTrigger = null;
                        to.renderShadows = from.renderShadows;
                    }
                }
                cam.depth = (source ? source.depth : 0f) + 60f;
                cam.targetTexture = null;
                cam.nearClipPlane = .1f; cam.farClipPlane = Mathf.Max(cam.farClipPlane, 600f);
            }
            if (!cam) return;
            cam.enabled = on;
            if (on) MoveCamera(Since);
        }

        private Camera GameplayCamera()
        {
            Camera best = null;
            foreach (var c in Camera.allCameras)
                if (c && c != cam && c.enabled && c.targetTexture == null && (!best || c.depth > best.depth)) best = c;
            return best ? best : Camera.main;
        }

        private void MoveCamera(float t)
        {
            Vector3 up = Vector3.up, pos, look; float fov;
            if (t < TShotB)
            {
                // A: from the arena, push in on the cage; follow the princess as she walks out.
                float e = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TCamOn, TShotB, t));
                // ends between the princess (3.2 m) and the mice (7.5 m), so no mouse stands in front of the lens
                pos = Vector3.Lerp(cage + fwd * 15f + right * 5f + up * 2.4f, cage + fwd * 5.4f + right * 2.4f + up * 1.55f, e);
                look = Vector3.Lerp(cage + up * 1.4f, PrincessHead(), Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TWalk, TWalk + WalkLen, t)));
                fov = Mathf.Lerp(50f, 40f, e);
            }
            else if (t < TCredits)
            {
                // B: side two-shot of the princess and the mice, drifting slowly.
                float e = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TShotB, TCover2, t));
                Vector3 mid = cage + fwd * ((WalkDistance + PlayerDistance) * .5f);
                pos = mid + right * Mathf.Lerp(8.5f, 6.8f, e) + fwd * Mathf.Lerp(1.8f, .6f, e) + up * 2.3f;
                look = mid + up * 1f;
                fov = 42f;
            }
            else
            {
                // Credits / end card: slow high orbit around the rescue spot.
                Vector3 centre = cage + fwd * 5f;
                float a = -35f + (t - TCredits) * 2.2f;
                pos = centre + Quaternion.AngleAxis(a, up) * fwd * 15f + up * 6.5f;
                look = centre + up * .8f;
                fov = 46f;
            }
            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, up));
            cam.fieldOfView = fov;
        }

        private Vector3 PrincessHead() => princess ? princess.position + Vector3.up * 1.15f * princessScale : cage + Vector3.up * 1.2f;

        // =====================================================================
        // Cage + princess motion (a pure function of the timeline time, so every client matches).
        private void AnimateCageAndPrincess(float t)
        {
            float now = Time.time;
            if (cageLift)
            {
                float lift = t < 0f ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TCageUp, TCageUp + CageUpLen, t));
                float rattle = t >= TCageUp - .6f && t < TCageUp + .3f ? Mathf.Sin(now * 55f) * .025f : 0f;
                cageLift.localPosition = new Vector3(rattle, lift * CageLift, 0f);
                if (cageCollider) cageCollider.enabled = lift < .5f;
            }
            if (!princess) return;

            float walk = t < 0f ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TWalk, TWalk + WalkLen, t));
            princess.position = cage + fwd * (WalkDistance * walk);
            princess.rotation = Quaternion.LookRotation(fwd, Vector3.up);

            Vector3 p = Vector3.zero; Vector3 r = Vector3.zero; string state;
            bool walking = t >= TWalk && t < TWalk + WalkLen;
            bool happy = t >= TWalk + WalkLen;
            if (walking)
            {
                p.y = Mathf.Abs(Mathf.Sin(now * 9f)) * .07f;
                r.z = Mathf.Sin(now * 9f) * 6f;
                state = walkState;
            }
            else if (happy)
            {
                float since = t - (TWalk + WalkLen);
                float hop = since < 3.6f ? Mathf.Abs(Mathf.Sin(since * Mathf.PI / .45f)) * .22f : Mathf.Abs(Mathf.Sin(now * 2.2f)) * .03f;
                p.y = hop;
                r.z = Mathf.Sin(now * 2.6f) * 5f;
                if (since >= 1f && since < 2f) r.y = (since - 1f) * 360f;   // one happy spin
                state = happyState;
            }
            else
            {
                // worried in the cage: looks left and right, little sighs
                r.y = Mathf.Sin(now * .7f) * 28f;
                p.y = Mathf.Sin(now * 1.6f) * .015f;
                r.x = 6f + Mathf.Sin(now * .9f) * 3f;
                state = idleState;
            }
            if (princessPose)
            {
                princessPose.localPosition = p;
                princessPose.localRotation = princessAnim ? Quaternion.Euler(0f, r.y, 0f) : Quaternion.Euler(r);
            }
            PlayPrincess(state);
        }

        private void PlayPrincess(string state)
        {
            if (!princessAnim || string.IsNullOrEmpty(state) || state == princessAnimNow) return;
            princessAnimNow = state;
            int hash = Animator.StringToHash(state);
            if (princessAnim.HasState(0, hash)) princessAnim.CrossFadeInFixedTime(hash, .25f, 0);
        }

        // =====================================================================
        // UI (IMGUI, like the boss intro overlay)
        private void OnGUI()
        {
            float t = Since;
            if (t < TCamOn || MouseSceneTransition.IsCovered) return;
            if (textStyle == null) textStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, wordWrap = true, richText = false };
            float w = Screen.width, h = Screen.height;

            if (t < TCredits)
            {
                float bar = h * .11f;
                float bars = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TCamOn, TCamOn + .8f, t));
                Fill(new Rect(0, 0, w, bar * bars), Color.black);
                Fill(new Rect(0, h - bar * bars, w, bar * bars), Color.black);
                DrawSubtitle(t, w, h, bar);
                return;
            }

            if (t < TEnd)
            {
                float a = Mathf.InverseLerp(TCredits, TCredits + 1f, t);
                Fill(new Rect(0, 0, w, h), new Color(0f, 0f, 0f, .58f * a));
                DrawCredits(t, w, h);
                Text(new Rect(w - h * .4f, h * .94f, h * .38f, h * .04f), "[Space] 건너뛰기", h * .02f, new Color(1f, 1f, 1f, .55f), false, TextAnchor.MiddleRight);
                return;
            }
            DrawEndCard(t, w, h);
        }

        private void DrawSubtitle(float t, float w, float h, float bar)
        {
            if (t < TLines || storyLines.Length == 0) return;
            int i = Mathf.FloorToInt((t - TLines) / lineSeconds);
            if (i >= storyLines.Length) return;
            float local = t - TLines - i * lineSeconds;
            float a = Mathf.Min(Mathf.Clamp01(local / .35f), Mathf.Clamp01((lineSeconds - local) / .35f));
            string line = storyLines[i] ?? "";
            string speaker = null;
            int split = line.IndexOf('|');
            if (split >= 0) { speaker = line.Substring(0, split); line = line.Substring(split + 1); }
            var box = new Rect(w * .1f, h - bar * 1.02f, w * .8f, bar * .92f);
            if (!string.IsNullOrEmpty(speaker))
                Text(new Rect(box.x, box.y - h * .045f, box.width, h * .04f), speaker, h * .026f, new Color(1f, .82f, .45f, a), true);
            Text(box, line, h * .034f, new Color(1f, .97f, .92f, a), false);
        }

        private void DrawCredits(float t, float w, float h)
        {
            float total = 0f;
            foreach (var c in credits) total += CreditHeight(c, h);
            float progress = Mathf.InverseLerp(TCredits, TEnd - 1.5f, t);
            float y = Mathf.Lerp(h, -total, progress);
            foreach (var c in credits)
            {
                float lh = CreditHeight(c, h);
                if (y + lh > 0f && y < h) DrawCredit(c, new Rect(0, y, w, lh), h);
                y += lh;
            }
        }

        private static float CreditHeight(string c, float h)
        {
            if (string.IsNullOrEmpty(c)) return h * .05f;
            if (c.StartsWith("## ")) return h * .075f;
            if (c.StartsWith("# ")) return h * .12f;
            return c.Contains("|") ? h * .085f : h * .05f;
        }

        private void DrawCredit(string c, Rect r, float h)
        {
            if (string.IsNullOrEmpty(c)) return;
            if (c.StartsWith("# ")) { Text(r, c.Substring(2), h * .07f, new Color(1f, .86f, .5f), true); return; }
            if (c.StartsWith("## ")) { Text(new Rect(r.x, r.y + r.height * .3f, r.width, r.height * .7f), c.Substring(3), h * .03f, new Color(1f, .7f, .4f), true); return; }
            int split = c.IndexOf('|');
            if (split < 0) { Text(r, c, h * .03f, Color.white, false); return; }
            Text(new Rect(r.x, r.y, r.width, r.height * .55f), c.Substring(0, split), h * .036f, Color.white, true);
            Text(new Rect(r.x, r.y + r.height * .5f, r.width, r.height * .42f), c.Substring(split + 1), h * .024f, new Color(.85f, .82f, .78f), false);
        }

        private void DrawEndCard(float t, float w, float h)
        {
            float a = Mathf.Clamp01((t - TEnd) / 1.2f);
            Fill(new Rect(0, 0, w, h), new Color(0f, 0f, 0f, .58f));
            Text(new Rect(0, h * .26f, w, h * .14f), endTitle, h * .1f, new Color(1f, .86f, .5f, a), true);
            Text(new Rect(0, h * .41f, w, h * .06f), endSubtitle, h * .036f, new Color(1f, .97f, .92f, a), false);
            if (a < .6f) return;

            float bw = h * .42f, bh = h * .075f, gap = h * .03f, by = h * .6f;
            bool waiting = lobbyRequested.Value;
            if (Button(new Rect(w * .5f - bw - gap * .5f, by, bw, bh), waiting ? "대기실로 이동하는 중…" : "대기실로 돌아가기", !waiting, true))
            {
                if (IsServer) ServerReturnToLobby(); else RequestLobbyRpc();
            }
            if (Button(new Rect(w * .5f + gap * .5f, by, bw, bh), "방 나가기", !waiting, false)) LeaveRoom();
            Text(new Rect(0, by + bh + h * .02f, w, h * .04f), "대기실로 돌아가면 모두 함께 이동해요", h * .021f, new Color(1f, 1f, 1f, .6f), false);
        }

        private bool Button(Rect r, string label, bool active, bool primary)
        {
            bool hover = active && r.Contains(Event.current.mousePosition);
            Color gold = new Color(1f, .78f, .38f);
            Fill(new Rect(r.x - 2, r.y - 2, r.width + 4, r.height + 4), active ? gold : new Color(.5f, .45f, .4f));
            Fill(r, primary ? (hover ? new Color(.42f, .22f, .1f) : new Color(.3f, .14f, .07f)) : (hover ? new Color(.22f, .2f, .2f) : new Color(.12f, .11f, .11f)));
            Text(r, label, r.height * .38f, active ? Color.white : new Color(1f, 1f, 1f, .6f), true);
            if (!active) return false;
            var e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition)) { e.Use(); return true; }
            return false;
        }

        private void Text(Rect r, string s, float size, Color c, bool bold, TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            textStyle.fontSize = Mathf.Max(8, Mathf.RoundToInt(size));
            textStyle.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            textStyle.alignment = anchor;
            float o = Mathf.Max(1f, size * .06f);
            textStyle.normal.textColor = new Color(0f, 0f, 0f, c.a * .8f);
            GUI.Label(new Rect(r.x + o, r.y + o, r.width, r.height), s, textStyle);
            textStyle.normal.textColor = c;
            GUI.Label(r, s, textStyle);
        }

        private static void Fill(Rect r, Color c)
        {
            var old = GUI.color; GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        // =====================================================================
        // Build (local visuals; same on every client)
        private static Vector3 Ground(Vector3 p)
        {
            if (Physics.Raycast(p + Vector3.up * 4f, Vector3.down, out RaycastHit hit, 14f, ~0, QueryTriggerInteraction.Ignore)) p.y = hit.point.y;
            return p;
        }

        private void BuildCage()
        {
            var iron = ironMaterial ? ironMaterial : Mat(new Color(.16f, .15f, .15f), .8f, .35f);
            var dark = Mat(new Color(.07f, .065f, .065f), .9f, .3f);
            cageRoot = new GameObject("Princess cage").transform;
            cageRoot.SetParent(transform, false);
            cageRoot.SetPositionAndRotation(cage, Quaternion.LookRotation(fwd, Vector3.up));

            float R = cageRadius, H = cageHeight;
            Part(PrimitiveType.Cylinder, cageRoot, "Base", new Vector3(0f, .1f, 0f), Vector3.zero, new Vector3(R * 2f + .3f, .1f, R * 2f + .3f), iron);
            cageLift = new GameObject("Lift").transform;
            cageLift.SetParent(cageRoot, false);
            const int bars = 16;
            for (int i = 0; i < bars; i++)
            {
                float a = i * Mathf.PI * 2f / bars;
                Vector3 at = new Vector3(Mathf.Sin(a) * R, .2f + H * .5f, Mathf.Cos(a) * R);
                Part(PrimitiveType.Cylinder, cageLift, "Bar", at, Vector3.zero, new Vector3(.07f, H * .5f, .07f), iron);
                // two bands of short tangent pieces between the bars
                float mid = a + Mathf.PI / bars, chord = 2f * R * Mathf.Sin(Mathf.PI / bars) * 1.05f;
                foreach (float y in new[] { .5f, .2f + H * .58f })
                    Part(PrimitiveType.Cube, cageLift, "Band", new Vector3(Mathf.Sin(mid) * R * .99f, y, Mathf.Cos(mid) * R * .99f),
                         new Vector3(0f, mid * Mathf.Rad2Deg + 90f, 0f), new Vector3(chord, .08f, .05f), dark);
            }
            Part(PrimitiveType.Cylinder, cageLift, "Top ring", new Vector3(0f, .2f + H, 0f), Vector3.zero, new Vector3(R * 2f + .15f, .06f, R * 2f + .15f), dark);
            Part(PrimitiveType.Sphere, cageLift, "Dome", new Vector3(0f, .2f + H, 0f), Vector3.zero, new Vector3(R * 2f, .9f, R * 2f), iron);
            Part(PrimitiveType.Sphere, cageLift, "Finial", new Vector3(0f, .2f + H + .5f, 0f), Vector3.zero, Vector3.one * .25f, dark);
            Part(PrimitiveType.Cylinder, cageLift, "Chain", new Vector3(0f, .2f + H + 6.5f, 0f), Vector3.zero, new Vector3(.07f, 6f, .07f), dark);

            var col = cageLift.gameObject.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, .2f + H * .5f, 0f); col.radius = R + .1f; col.height = H + .4f; col.direction = 1;
            cageCollider = col;

            var lightGo = new GameObject("Princess light");
            lightGo.transform.SetParent(cageRoot, false);
            lightGo.transform.localPosition = new Vector3(0f, 2.4f, 1.6f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point; light.range = 7f; light.intensity = 2.5f; light.color = new Color(1f, .8f, .62f);
            light.shadows = LightShadows.None;
        }

        private void BuildPrincess()
        {
            princess = new GameObject("Princess mouse").transform;
            princess.SetParent(transform, false);
            princess.SetPositionAndRotation(cage, Quaternion.LookRotation(fwd, Vector3.up));
            princessPose = new GameObject("Pose").transform;
            princessPose.SetParent(princess, false);

            if (princessPrefab)
            {
                var go = Instantiate(princessPrefab, princessPose, false);
                go.transform.localPosition = Vector3.zero; go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = Vector3.one * princessScale;
                foreach (var no in go.GetComponentsInChildren<NetworkObject>(true)) Destroy(no);
                princessAnim = go.GetComponentInChildren<Animator>();
                return;
            }

            // Placeholder until the real princess model arrives: about 1.5 m, pink dress, golden crown.
            Transform root = princessPose;
            var fur = Mat(new Color(.93f, .9f, .88f), 0f, .35f);
            var pink = Mat(new Color(.93f, .47f, .62f), 0f, .45f);
            var pinkSkin = Mat(new Color(.96f, .6f, .66f), 0f, .4f);
            var gold = Mat(new Color(1f, .78f, .3f), 1f, .75f);
            var black = Mat(new Color(.03f, .03f, .03f), 0f, .9f);
            var ruby = Mat(new Color(.85f, .08f, .15f), .2f, .9f);

            var dress = new GameObject("Dress", typeof(MeshFilter), typeof(MeshRenderer));
            dress.transform.SetParent(root, false);
            dress.GetComponent<MeshFilter>().sharedMesh = Cone(20, .44f, .17f, .78f);
            dress.GetComponent<MeshRenderer>().sharedMaterial = pink;
            Part(PrimitiveType.Cylinder, root, "Hem", new Vector3(0f, .025f, 0f), Vector3.zero, new Vector3(.9f, .025f, .9f), gold);
            Part(PrimitiveType.Sphere, root, "Body", new Vector3(0f, .84f, 0f), Vector3.zero, new Vector3(.36f, .42f, .32f), fur);
            Part(PrimitiveType.Sphere, root, "Head", new Vector3(0f, 1.15f, .02f), Vector3.zero, new Vector3(.5f, .45f, .47f), fur);
            Part(PrimitiveType.Sphere, root, "Snout", new Vector3(0f, 1.1f, .22f), Vector3.zero, new Vector3(.22f, .18f, .24f), fur);
            Part(PrimitiveType.Sphere, root, "Nose", new Vector3(0f, 1.12f, .34f), Vector3.zero, Vector3.one * .07f, pinkSkin);
            for (int s = -1; s <= 1; s += 2)
            {
                Part(PrimitiveType.Sphere, root, "Eye", new Vector3(s * .1f, 1.2f, .21f), Vector3.zero, Vector3.one * .07f, black);
                Part(PrimitiveType.Sphere, root, "Ear", new Vector3(s * .21f, 1.42f, -.02f), new Vector3(0f, 0f, s * -20f), new Vector3(.3f, .3f, .07f), fur);
                Part(PrimitiveType.Sphere, root, "Inner ear", new Vector3(s * .21f, 1.42f, .01f), new Vector3(0f, 0f, s * -20f), new Vector3(.2f, .2f, .04f), pinkSkin);
                Part(PrimitiveType.Capsule, root, "Arm", new Vector3(s * .2f, .8f, .05f), new Vector3(0f, 0f, s * 25f), new Vector3(.09f, .16f, .09f), fur);
                Part(PrimitiveType.Sphere, root, "Puff sleeve", new Vector3(s * .19f, .94f, 0f), Vector3.zero, Vector3.one * .16f, pink);
            }
            Part(PrimitiveType.Capsule, root, "Tail", new Vector3(0f, .35f, -.42f), new Vector3(-62f, 0f, 0f), new Vector3(.05f, .35f, .05f), pinkSkin);
            Part(PrimitiveType.Cylinder, root, "Crown band", new Vector3(0f, 1.37f, 0f), Vector3.zero, new Vector3(.24f, .035f, .24f), gold);
            var spike = Cone(8, .035f, 0f, .09f);
            for (int i = 0; i < 5; i++)
            {
                float a = i * Mathf.PI * 2f / 5f;
                var go = new GameObject("Crown point", typeof(MeshFilter), typeof(MeshRenderer));
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(Mathf.Sin(a) * .1f, 1.4f, Mathf.Cos(a) * .1f);
                go.GetComponent<MeshFilter>().sharedMesh = spike;
                go.GetComponent<MeshRenderer>().sharedMaterial = gold;
            }
            Part(PrimitiveType.Sphere, root, "Crown gem", new Vector3(0f, 1.38f, .125f), Vector3.zero, Vector3.one * .045f, ruby);
        }

        private static Transform Part(PrimitiveType type, Transform parent, string name, Vector3 pos, Vector3 euler, Vector3 scale, Material m)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var col = go.GetComponent<Collider>(); if (col) Destroy(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos; go.transform.localEulerAngles = euler; go.transform.localScale = scale;
            var r = go.GetComponent<MeshRenderer>(); r.sharedMaterial = m; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            return go.transform;
        }

        private static Material Mat(Color c, float metal, float smooth)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            var m = new Material(shader);
            m.SetColor("_BaseColor", c); m.color = c;
            m.SetFloat("_Metallic", metal); m.SetFloat("_Smoothness", smooth);
            return m;
        }

        // Truncated cone, base at y = 0 (bottom radius r0, top radius r1, height h), with a bottom cap.
        private static Mesh Cone(int seg, float r0, float r1, float h)
        {
            var v = new List<Vector3>(); var tri = new List<int>();
            for (int i = 0; i <= seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg; float s = Mathf.Sin(a), c = Mathf.Cos(a);
                v.Add(new Vector3(s * r0, 0f, c * r0)); v.Add(new Vector3(s * r1, h, c * r1));
            }
            for (int i = 0; i < seg; i++)
            {
                int b = i * 2;
                tri.AddRange(new[] { b, b + 1, b + 2, b + 1, b + 3, b + 2 });
            }
            int centre = v.Count; v.Add(Vector3.zero);
            int ring = v.Count;
            for (int i = 0; i <= seg; i++) { float a = i * Mathf.PI * 2f / seg; v.Add(new Vector3(Mathf.Sin(a) * r0, 0f, Mathf.Cos(a) * r0)); }
            for (int i = 0; i < seg; i++) tri.AddRange(new[] { centre, ring + i + 1, ring + i });
            var mesh = new Mesh { name = "Cone" };
            mesh.SetVertices(v); mesh.SetTriangles(tri, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }

        // =====================================================================
        /// <summary>Host test: kill the boss if needed and start the ending right away.</summary>
        public bool TestStartEnding()
        {
            if (!IsSpawned || !IsServer) return false;
            if (encounter && encounter.Phase != CerberusPhase.Defeated) encounter.TestDefeat();
            if (endingStart.Value < 0d) endingStart.Value = Now;
            return true;
        }

        [ContextMenu("Test: start ending now (host)")] private void CtxStart() => TestStartEnding();

        private void OnDrawGizmos()
        {
            Vector3 f = Quaternion.Euler(0f, cageYaw, 0f) * Vector3.forward;
            Gizmos.color = new Color(1f, .6f, .8f);
            const int n = 24;
            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.PI * 2f / n, a1 = (i + 1) * Mathf.PI * 2f / n;
                Gizmos.DrawLine(cagePosition + new Vector3(Mathf.Sin(a0), 0f, Mathf.Cos(a0)) * cageRadius, cagePosition + new Vector3(Mathf.Sin(a1), 0f, Mathf.Cos(a1)) * cageRadius);
            }
            Gizmos.DrawLine(cagePosition, cagePosition + Vector3.up * cageHeight);
            Gizmos.DrawLine(cagePosition, cagePosition + f * PlayerDistance);
            Gizmos.DrawWireSphere(cagePosition + f * PlayerDistance, .5f);
        }
    }
}
