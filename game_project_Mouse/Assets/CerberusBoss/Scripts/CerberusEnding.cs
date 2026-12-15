using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.Video;

namespace CerberusBoss
{
    /// <summary>
    /// Ending of the game (after Cerberus falls), played inside the boss room:
    /// - Before the fight the princess mouse sits in an iron cage on the boss dais, in front of the sealed royal gate.
    /// - After the boss dies a marker shows the cage; when a mouse walks up to it (approachRadius): fade, the mice
    ///   are placed in front of the cage, cutscene camera,
    ///   the cage is hauled up, the princess walks out to the mice, story lines are shown (letterbox subtitles).
    ///   On the last line a group photo is taken (flash + shutter) from the cutscene camera.
    /// - Then the credits scroll next to the photo over a slow orbit shot (hold [Space] to skip). The credits come
    ///   from Resources/CerberusCredits.txt if it exists (so names can be fixed without the scene) and list the
    ///   mice of this game with the title each one earned. A short epilogue follows.
    /// - If Resources/CerberusCreditsVideo (mp4) exists it plays full screen instead of the credits and epilogue;
    ///   without it the scrolling credits above are used.
    /// - The end card stays on screen with the photo, the rescue record (fight time, one card per mouse) and
    ///   two buttons: back to the waiting room (everyone, server loads the lobby) or leave the room.
    /// The server only decides when the ending starts (one NetworkVariable); every client plays the same timeline
    /// from that time, so a late frame or a late join lands on the same moment.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CerberusEnding : NetworkBehaviour
    {
        [SerializeField] private CerberusChainEncounter encounter;

        [Header("Princess")]
        [SerializeField, Tooltip("Princess mouse prefab (feet at the origin, facing +Z, about 1.5 m tall). Empty = Resources/CerberusPrincess (the princess model), or the built-in placeholder if that is missing.")]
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
        [SerializeField, Min(0f), Tooltip("Seconds after the boss dies before the ending can start (death animation 4 s + defeat banner).")]
        private float startDelay = 6.5f;
        [SerializeField, Tooltip("The ending starts when a mouse walks up to the cage (after Start Delay). Off = it starts by itself after Start Delay.")]
        private bool startNearCage = true;
        [SerializeField, Min(2f), Tooltip("How close (flat metres) a mouse has to come to the cage to start the ending.")]
        private float approachRadius = 8f;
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
        [SerializeField, Min(5f), Tooltip("Shortest credits roll. Longer credits scroll at Seconds Per Screen, so they stay readable.")]
        private float creditsSeconds = 26f;
        [SerializeField] private string endTitle = "구하러 왔쥐";
        [SerializeField] private string endSubtitle = "플레이해 주셔서 감사합니다!";
        [SerializeField] private string lobbyScene = "MouseLobby";

        [Header("Credits file, pacing, epilogue")]
        [SerializeField, Tooltip("Resources text file with the credits (same line format as Credits, \"{players}\" = the mice of this game, \"> text\" = small note, \"//\" = comment). Found = used instead of the Credits list.")]
        private string creditsResource = "CerberusCredits";
        [SerializeField, Min(3f), Tooltip("Seconds one screen height of credits takes to scroll past.")] private float secondsPerScreen = 7.5f;
        [SerializeField, Min(.2f), Tooltip("Seconds [Space]/[Enter] must be held to skip (no accidental skips).")] private float holdToSkip = .8f;
        [SerializeField, TextArea(1, 3), Tooltip("Shown one by one after the credits: what happened next.")]
        private string[] epilogueLines =
        {
            "그 후, 공주는 무사히 쥐 왕국으로 돌아갔다.",
            "케르베로스 성의 불길은 잦아들고, 굳게 닫혀 있던 왕실 문이 다시 열렸다.",
            "그리고 목도리를 두른 쥐 구조대의 이야기는 왕국에 오래도록 전해졌다.",
        };
        [SerializeField, Min(1f)] private float epilogueLineSeconds = 2.6f;
        [SerializeField, Tooltip("Take a group photo on the last story line (shown during the credits and on the end card).")]
        private bool takePhoto = true;

        [Header("Sound")]
        [SerializeField] private AudioClip music;
        [SerializeField, Range(0f, 1f)] private float musicVolume = .35f;
        [SerializeField] private AudioClip cageSound;
        [SerializeField, Tooltip("Empty = the shutter of the Cerberus sound set.")] private AudioClip shutterSound;

        // ---- timeline (seconds since the ending started) ----
        private const float TTeleport = .5f, TCamOn = .9f, TCageUp = 2.2f, CageUpLen = 2.2f, CageLift = 6f;
        private const float TWalk = 4.6f, WalkLen = 2.4f, WalkDistance = 3.2f, TLines = 3.2f, TShotB = 11f;
        private const float PlayerDistance = 7.5f;
        private float LinesEnd => TLines + Mathf.Max(1, storyLines.Length) * lineSeconds;
        private float TCover2 => LinesEnd + .3f;
        private float TCredits => TCover2 + 1f;
        private float TPhoto => Mathf.Max(TShotB + 1.5f, TCover2 - 2f);   // last story line, side two-shot
        private float TCreditsEnd => TCredits + CreditsLength;
        private float EpilogueLength => !video && epilogueLines != null && epilogueLines.Length > 0 ? epilogueLines.Length * epilogueLineSeconds + 2.2f : 0f;
        private float TEnd => TCreditsEnd + EpilogueLength;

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
        private readonly bool[] step = new bool[7];
        private float skip; private bool locked;
        private float skipHeld; private bool skipNeedsRelease;
        private RenderTexture photo; private string photoDate = ""; private bool photoPending;
        private List<string> creditLines; private bool creditLinesWithResults;
        private CerberusPlayerRecord[] recordPlayers; private string[] recordTitles, recordReasons;
        private readonly List<Behaviour> pausedCameras = new List<Behaviour>();
        private GUIStyle textStyle;
        private VideoClip video; private VideoPlayer player; private bool videoStarted;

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
            video = Resources.Load<VideoClip>("CerberusCreditsVideo");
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
            if (photoPending) { photoPending = false; TakePhoto(); }   // after the camera has its pose for this frame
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
                if (Time.time - defeatedSeen >= startDelay && (!startNearCage || AnyPlayerNearCage())) endingStart.Value = Now;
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

        private bool AnyPlayerNearCage()
        {
            foreach (var c in NetworkManager.ConnectedClientsList)
            {
                if (!c.PlayerObject) continue;
                Vector3 d = c.PlayerObject.transform.position - cage;
                if (Mathf.Abs(d.y) < 4f && new Vector2(d.x, d.z).magnitude <= approachRadius) return true;
            }
            return false;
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
            if (!step[0]) { step[0] = true; MouseSceneTransition.Cover(); Lock(true); FadeOutSceneMusic(); PrepareVideo(); }
            if (!step[1] && t >= TCamOn) { step[1] = true; SetCamera(true); HidePartyHud(true); MouseSceneTransition.Reveal(); StartMusic(); }
            if (!step[2] && t >= TCageUp) { step[2] = true; if (cageSound) GameSfx.PlayAt(cageSound, cage + Vector3.up * 2f, 1f, .8f); }
            if (!step[3] && t >= TCover2 && t < TCredits) { step[3] = true; MouseSceneTransition.Cover(); }
            if (!step[4] && t >= TCredits) { step[4] = true; step[3] = true; MouseSceneTransition.Reveal(); }
            if (!step[5] && t >= TEnd) { step[5] = true; }
            // The photo uses its own camera pose, so a frame hitch (or a late join) that jumps past the moment still gets one.
            if (!step[6] && t >= TPhoto && t < TEnd)
            {
                step[6] = true;
                if (takePhoto)
                {
                    photoPending = true;
                    var set = CerberusBossSounds.Load();
                    var clip = shutterSound ? shutterSound : set ? set.photoShutter : null;
                    if (clip && t < TCover2) CerberusFeedback.Sound2D(clip, .9f);
                }
            }

            // Ending video: starts with the credits slot (a late join seeks to the same moment), stops with it.
            if (player && !videoStarted && player.isPrepared && t >= TCredits && t < TCreditsEnd)
            {
                videoStarted = true;
                player.time = t - TCredits;
                player.Play();
            }
            if (videoStarted && t >= TCreditsEnd && player.isPlaying) player.Stop();

            KeepLocked();
            // The video has its own soundtrack: the ending music is silent while it plays.
            float target = video && t >= TCredits && t < TCreditsEnd ? 0f : musicVolume;
            if (musicSource)
                musicSource.volume = Mathf.MoveTowards(musicSource.volume, target, Time.unscaledDeltaTime * musicVolume / 2.5f);
            foreach (var s in fadedMusic) if (s) s.volume = Mathf.MoveTowards(s.volume, 0f, Time.unscaledDeltaTime * .5f);

            // Hold to skip: the credits jump to the epilogue, the epilogue to the end card (each needs a new hold).
            if (t >= TCredits && t < TEnd && Keyboard.current != null && Application.isFocused)
            {
                bool held = Keyboard.current.spaceKey.isPressed || Keyboard.current.enterKey.isPressed;
                if (!held) skipNeedsRelease = false;
                skipHeld = held && !skipNeedsRelease ? skipHeld + Time.unscaledDeltaTime : 0f;
                if (skipHeld >= holdToSkip)
                {
                    skipHeld = 0f; skipNeedsRelease = true;
                    skip += (t < TCreditsEnd && EpilogueLength > 0f ? TCreditsEnd : TEnd) - t;
                }
            }
            else skipHeld = 0f;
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
            CutsceneUi.Hide(this, hide);   // every HUD, prompt and marker; the party HUD re-enables itself otherwise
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

        // Prepared when the ending starts, so the video begins without a hitch when the cutscene is over.
        private void PrepareVideo()
        {
            if (!video || player) return;
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false; source.spatialBlend = 0f; source.priority = 0;
            GameAudioSettings.RouteMusic(source);

            player = gameObject.AddComponent<VideoPlayer>();
            player.playOnAwake = false;
            player.renderMode = VideoRenderMode.APIOnly;
            player.audioOutputMode = VideoAudioOutputMode.AudioSource;
            player.controlledAudioTrackCount = 1;
            player.EnableAudioTrack(0, true);
            player.SetTargetAudioSource(0, source);
            player.clip = video;
            player.Prepare();
        }

        private void RestoreLocal()
        {
            if (player) player.Stop();
            HidePartyHud(false);
            Lock(false);
            if (cam) { cam.enabled = false; Destroy(cam.gameObject); cam = null; }
            if (photo) { photo.Release(); Destroy(photo); photo = null; }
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
                GameAudioSettings.RouteMusic(musicSource);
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
                float pose = t - TPhoto;                                       // jumps for the photo: top of the hop at the flash
                if (takePhoto && pose > -.3f && pose < .3f) p.y += Mathf.Cos(pose / .3f * Mathf.PI * .5f) * .28f;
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
            if (textStyle == null) textStyle = new GUIStyle(GUI.skin.label) { font = MouseUiFont.Shared, alignment = TextAnchor.MiddleCenter, wordWrap = true, richText = false };
            if (t < 0f) { DrawCageGuide(); return; }
            if (t < TCamOn || MouseSceneTransition.IsCovered) return;
            float w = Screen.width, h = Screen.height;
            PrepareRecord();

            if (t < TCredits)
            {
                float bar = h * .11f;
                float bars = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TCamOn, TCamOn + .8f, t));
                Fill(new Rect(0, 0, w, bar * bars), Color.black);
                Fill(new Rect(0, h - bar * bars, w, bar * bars), Color.black);
                DrawSubtitle(t, w, h, bar);
                if (takePhoto && t >= TPhoto)
                {
                    // flash, then the fresh print slides in at the top right
                    float flash = 1f - Mathf.Clamp01((t - TPhoto) / .45f);
                    if (photo)
                    {
                        float e = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(TPhoto + .2f, TPhoto + .75f, t));
                        float pw = h * .34f;
                        float x = w - pw * .5f - w * .04f + (1f - e) * pw * 1.5f;
                        DrawPhoto(new Vector2(x, bar + h * .04f + PolaroidHeight(pw) * .5f), pw, 5f, 1f);
                    }
                    if (flash > 0f) Fill(new Rect(0, 0, w, h), new Color(1f, 1f, 1f, flash * .9f));
                }
                return;
            }

            if (t < TCreditsEnd)
            {
                if (video)
                {
                    var screen = new Rect(0, 0, w, h);
                    Fill(screen, Color.black);
                    if (player && player.texture) GUI.DrawTexture(screen, player.texture, ScaleMode.ScaleToFit);
                    DrawSkipHint(w, h);
                    return;
                }
                float a = Mathf.InverseLerp(TCredits, TCredits + 1f, t);
                Fill(new Rect(0, 0, w, h), new Color(0f, 0f, 0f, .58f * a));
                Rect column = new Rect(0, 0, w, h);
                if (photo)
                {
                    float pw = Mathf.Min(w * .3f, h * .62f);
                    DrawPhoto(new Vector2(w * .23f, h * .5f), pw, -4f + Mathf.Sin((t - TCredits) * .35f) * .8f, a);
                    column = new Rect(w * .42f, 0, w * .54f, h);
                }
                DrawCredits(t, column, h);
                DrawSkipHint(w, h);
                return;
            }

            if (t < TEnd)
            {
                DrawEpilogue(t, w, h);
                DrawSkipHint(w, h);
                return;
            }
            DrawEndCard(t, w, h);
        }

        // After the boss falls (and the defeat banner): objective line + a marker over the cage, pinned to the screen
        // edge when the cage is off screen, until a mouse walks up to it and the ending starts.
        private float defeatedLocalAt = -1f;
        private void DrawCageGuide()
        {
            if (!startNearCage || !IsSpawned || !encounter || encounter.Phase != CerberusPhase.Defeated) { defeatedLocalAt = -1f; return; }
            if (defeatedLocalAt < 0f) defeatedLocalAt = Time.time;
            float a = Mathf.Clamp01((Time.time - defeatedLocalAt - Mathf.Min(startDelay, 4.5f)) / .8f);
            if (a <= 0f || MouseSceneTransition.IsCovered) return;
            float w = Screen.width, h = Screen.height;
            Text(new Rect(0, h * .1f, w, h * .05f), "철창에 갇힌 공주에게 가자", h * .032f, new Color(1f, .86f, .5f, a), true);

            var cam = Camera.main;
            if (!cam) return;
            Vector3 s = cam.WorldToScreenPoint(cage + Vector3.up * (cageHeight + 1.4f));
            bool behind = s.z <= 0f;
            if (behind) { s.x = w - s.x; s.y = h - s.y; }
            var pos = new Vector2(s.x, h - s.y);
            float margin = h * .09f;
            bool off = behind || pos.x < margin || pos.x > w - margin || pos.y < margin || pos.y > h - margin;
            if (off)
            {
                var c = new Vector2(w * .5f, h * .5f);
                Vector2 d = pos - c;
                if (d.sqrMagnitude < 1f) d = Vector2.down;
                float k = Mathf.Min((c.x - margin) / Mathf.Max(1f, Mathf.Abs(d.x)), (c.y - margin) / Mathf.Max(1f, Mathf.Abs(d.y)));
                pos = c + d * k;
            }
            pos.y = Mathf.Max(pos.y, h * .2f);
            var me = MouseNetworkSession.LocalPlayer;
            string dist = "";
            if (me)
            {
                Vector3 dd = me.transform.position - cage; dd.y = 0f;
                dist = "  " + Mathf.Max(0, Mathf.RoundToInt(dd.magnitude - approachRadius * .5f)) + "m";
            }
            float bob = off ? 0f : Mathf.Sin(Time.time * 3f) * h * .008f;
            var box = new Rect(pos.x - h * .12f, pos.y - h * .032f + bob, h * .24f, h * .064f);
            Fill(box, new Color(0f, 0f, 0f, .55f * a));
            Fill(new Rect(box.x, box.yMax - 2f, box.width, 2f), new Color(1f, .7f, .8f, .9f * a));
            Text(box, "공주" + dist, h * .026f, new Color(1f, .86f, .92f, a), true);
            if (!off) Text(new Rect(pos.x - h * .05f, box.yMax + bob, h * .1f, h * .04f), "▼", h * .026f, new Color(1f, .7f, .8f, a), false);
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

        private void DrawSkipHint(float w, float h)
        {
            var r = new Rect(w - h * .5f, h * .925f, h * .46f, h * .04f);
            Text(r, "[Space] 길게 눌러 건너뛰기", h * .02f, new Color(1f, 1f, 1f, .55f), false, TextAnchor.MiddleRight);
            if (skipHeld <= 0f) return;
            float k = Mathf.Clamp01(skipHeld / holdToSkip);
            Fill(new Rect(r.xMax - r.width * k, r.yMax, r.width * k, Mathf.Max(2f, h * .004f)), new Color(1f, .82f, .45f, .9f));
        }

        // ---------------- credits ----------------
        // Credits text: Resources/CerberusCredits.txt if present (team can fix names without the scene), else the list in the Inspector.
        private List<string> CreditLines()
        {
            bool results = encounter && encounter.HasResults;
            if (creditLines != null && (creditLinesWithResults == results || Since >= TCredits)) return creditLines;
            creditLinesWithResults = results;
            string[] source = credits;
            var file = string.IsNullOrEmpty(creditsResource) ? null : Resources.Load<TextAsset>(creditsResource);
            if (file) source = file.text.Replace("\r", "").Split('\n');
            creditLines = new List<string>();
            foreach (var raw in source)
            {
                string c = (raw ?? "").TrimEnd();
                if (c.TrimStart().StartsWith("//")) continue;
                if (c.Trim() == "{players}") { AddPlayerCredits(creditLines); continue; }
                creditLines.Add(c);
            }
            return creditLines;
        }

        private void AddPlayerCredits(List<string> list)
        {
            PrepareRecord();
            if (recordPlayers == null || recordPlayers.Length == 0) { list.Add("함께 구하러 온 모든 쥐 구조대"); return; }
            ulong me = NetworkManager ? NetworkManager.LocalClientId : ulong.MaxValue;
            for (int i = 0; i < recordPlayers.Length; i++)
                list.Add(CerberusRunRecord.NameOf(recordPlayers[i]) + (recordPlayers[i].clientId == me ? " (나)" : "") + "|" + recordTitles[i]);
        }

        // Scroll length follows the amount of text (in screen heights, so it is the same on every screen size).
        private float CreditsLength
        {
            get
            {
                if (video) return (float)video.length;
                float total = 0f;
                foreach (var c in CreditLines()) total += CreditHeight(c, 1f);
                return Mathf.Max(creditsSeconds, (1f + total) * secondsPerScreen + 1.5f);
            }
        }

        private void DrawCredits(float t, Rect column, float h)
        {
            var lines = CreditLines();
            float total = 0f;
            foreach (var c in lines) total += CreditHeight(c, h);
            float progress = Mathf.InverseLerp(TCredits, TCreditsEnd - 1.5f, t);
            float y = Mathf.Lerp(h, -total, progress);
            foreach (var c in lines)
            {
                float lh = CreditHeight(c, h);
                if (y + lh > 0f && y < h)
                {
                    // soft fade at the top and bottom edges
                    float edge = Mathf.Clamp01(Mathf.Min(y + lh * .5f, h - y - lh * .5f) / (h * .12f));
                    DrawCredit(c, new Rect(column.x, y, column.width, lh), h, edge);
                }
                y += lh;
            }
        }

        private static float CreditHeight(string c, float h)
        {
            if (string.IsNullOrEmpty(c)) return h * .05f;
            if (c.StartsWith("## ")) return h * .085f;
            if (c.StartsWith("# ")) return h * .12f;
            if (c.StartsWith("> ")) return h * .042f;
            return c.Contains("|") ? h * .085f : h * .05f;
        }

        private void DrawCredit(string c, Rect r, float h, float a)
        {
            if (string.IsNullOrEmpty(c) || a <= 0f) return;
            if (c.StartsWith("# ")) { Text(r, c.Substring(2), h * .07f, new Color(1f, .86f, .5f, a), true); return; }
            if (c.StartsWith("## ")) { Text(new Rect(r.x, r.y + r.height * .3f, r.width, r.height * .7f), c.Substring(3), h * .03f, new Color(1f, .7f, .4f, a), true); return; }
            if (c.StartsWith("> ")) { Text(r, c.Substring(2), h * .022f, new Color(.85f, .82f, .78f, .85f * a), false); return; }
            int split = c.IndexOf('|');
            if (split < 0) { Text(r, c, h * .03f, new Color(1f, 1f, 1f, a), false); return; }
            Text(new Rect(r.x, r.y, r.width, r.height * .55f), c.Substring(0, split), h * .036f, new Color(1f, 1f, 1f, a), true);
            Text(new Rect(r.x, r.y + r.height * .5f, r.width, r.height * .42f), c.Substring(split + 1), h * .024f, new Color(.85f, .82f, .78f, a), false);
        }

        private void DrawEpilogue(float t, float w, float h)
        {
            float local = t - TCreditsEnd;
            Fill(new Rect(0, 0, w, h), new Color(0f, 0f, 0f, .58f + .14f * Mathf.Clamp01(local / 1f)));
            int n = epilogueLines.Length;
            float fadeOut = Mathf.Clamp01((EpilogueLength - local) / .8f);
            float lh = h * .075f, y0 = h * .5f - n * lh * .5f;
            for (int i = 0; i < n; i++)
            {
                float a = Mathf.Clamp01((local - .7f - i * epilogueLineSeconds) / .9f) * fadeOut;
                if (a <= 0f) continue;
                Text(new Rect(w * .08f, y0 + i * lh + (1f - a) * h * .01f, w * .84f, lh), epilogueLines[i] ?? "", h * .032f, new Color(1f, .97f, .92f, a), false);
            }
        }

        // ---------------- end card ----------------
        private void DrawEndCard(float t, float w, float h)
        {
            float local = t - TEnd;
            float a = Mathf.Clamp01(local / 1.2f);
            Fill(new Rect(0, 0, w, h), new Color(0f, 0f, 0f, .62f));
            bool hasPhoto = photo, hasRecord = recordPlayers != null && recordPlayers.Length > 0;
            float by;
            if (!hasPhoto && !hasRecord)
            {
                Text(new Rect(0, h * .26f, w, h * .14f), endTitle, h * .1f, new Color(1f, .86f, .5f, a), true);
                Text(new Rect(0, h * .41f, w, h * .06f), endSubtitle, h * .036f, new Color(1f, .97f, .92f, a), false);
                by = h * .6f;
            }
            else
            {
                Text(new Rect(0, h * .045f, w, h * .11f), endTitle, h * .08f, new Color(1f, .86f, .5f, a), true);
                Text(new Rect(0, h * .15f, w, h * .05f), endSubtitle, h * .03f, new Color(1f, .97f, .92f, a), false);
                float top = h * .25f, bottom = h * .79f;
                if (hasPhoto)
                {
                    float pw = Mathf.Min(hasRecord ? w * .3f : w * .36f, (bottom - top) / PolaroidHeight(1f));
                    DrawPhoto(new Vector2(hasRecord ? w * .27f : w * .5f, (top + bottom) * .5f), pw, -3.5f, a);
                }
                if (hasRecord)
                    DrawRecord(hasPhoto ? new Rect(w * .49f, top, w * .44f, bottom - top) : new Rect(w * .26f, top, w * .48f, bottom - top), h, local);
                by = h * .835f;
            }
            if (a < .6f) return;

            float bw = h * .42f, bh = h * .075f, gap = h * .03f;
            bool waiting = lobbyRequested.Value;
            if (Button(new Rect(w * .5f - bw - gap * .5f, by, bw, bh), waiting ? "대기실로 이동하는 중…" : "대기실로 돌아가기", !waiting, true))
            {
                if (IsServer) ServerReturnToLobby(); else RequestLobbyRpc();
            }
            if (Button(new Rect(w * .5f + gap * .5f, by, bw, bh), "방 나가기", !waiting, false)) LeaveRoom();
            Text(new Rect(0, by + bh + h * .012f, w, h * .04f), "대기실로 돌아가면 모두 함께 이동해요", h * .021f, new Color(1f, 1f, 1f, .6f), false);
        }

        // The rescue record: team line, then one card per mouse (scarf colour, title, numbers), cards coming in one by one.
        private void DrawRecord(Rect p, float h, float local)
        {
            var run = encounter.Results;
            float a0 = Mathf.Clamp01((local - .4f) / .5f);
            if (a0 <= 0f) return;
            var gold = new Color(1f, .82f, .45f);
            Text(new Rect(p.x, p.y, p.width, h * .05f), "구출 작전 기록", h * .032f, Alpha(gold, a0), true, TextAnchor.MiddleLeft);
            string team = "보스전 " + CerberusRunRecord.FormatTime(run.fightSeconds) + "   ·   사슬로 묶은 횟수 " + run.binds + "번   ·   " +
                          (run.wipes > 0 ? "전멸 후 재도전 " + run.wipes + "번" : "재도전 없이 클리어!");
            Text(new Rect(p.x, p.y + h * .05f, p.width, h * .04f), team, h * .021f, new Color(1f, .97f, .92f, .85f * a0), false, TextAnchor.MiddleLeft);

            int n = recordPlayers.Length;
            float y = p.y + h * .11f, gap = h * .012f;
            float cardH = Mathf.Min(h * .12f, (p.yMax - y - gap * (n - 1)) / Mathf.Max(1, n));
            ulong me = NetworkManager ? NetworkManager.LocalClientId : ulong.MaxValue;
            for (int i = 0; i < n; i++, y += cardH + gap)
            {
                float a = Mathf.Clamp01((local - .8f - i * .3f) / .45f);
                if (a <= 0f) continue;
                var pl = recordPlayers[i];
                var r = new Rect(p.x + (1f - a) * h * .04f, y, p.width, cardH);
                bool mine = pl.clientId == me;
                Fill(r, new Color(0f, 0f, 0f, .45f * a));
                Fill(new Rect(r.x, r.y, Mathf.Max(3f, h * .008f), r.height), Alpha(CerberusRunRecord.ColorOf(pl), a));
                if (mine) Fill(new Rect(r.x, r.yMax - 2f, r.width, 2f), Alpha(gold, .7f * a));
                float pad = h * .025f;
                Text(new Rect(r.x + pad, r.y + cardH * .06f, r.width * .5f, cardH * .48f), CerberusRunRecord.NameOf(pl) + (mine ? "  (나)" : ""),
                     h * .026f, new Color(1f, 1f, 1f, a), true, TextAnchor.MiddleLeft);
                Text(new Rect(r.x + r.width * .4f, r.y + cardH * .06f, r.width * .6f - pad, cardH * .48f), recordTitles[i],
                     h * .026f, Alpha(gold, a), true, TextAnchor.MiddleRight);
                string stats = "피해 " + pl.damage.ToString("N0") + "  ·  약점 " + pl.headHits + "  ·  윈치 " + Mathf.RoundToInt(pl.winchSeconds) + "초  ·  쓰러짐 " + pl.faints;
                Text(new Rect(r.x + pad, r.y + cardH * .52f, r.width * .64f, cardH * .4f), stats, h * .019f, new Color(.85f, .82f, .78f, a), false, TextAnchor.MiddleLeft);
                Text(new Rect(r.x + r.width * .6f, r.y + cardH * .52f, r.width * .4f - pad, cardH * .4f), recordReasons[i], h * .018f,
                     new Color(1f, .9f, .7f, .7f * a), false, TextAnchor.MiddleRight);
            }
        }

        private void PrepareRecord()
        {
            if (recordPlayers != null || !encounter || !encounter.HasResults) return;
            recordPlayers = CerberusRunRecord.Sorted(encounter.Results.players);
            CerberusRunRecord.Titles(recordPlayers, out recordTitles, out recordReasons);
        }

        // ---------------- group photo ----------------
        // Renders the cutscene camera once into a texture (URP single-camera request), shown as a polaroid print.
        private void TakePhoto()
        {
            if (!cam || !cam.enabled) return;
            int pw = 1280, ph = Mathf.Clamp(Mathf.RoundToInt(pw * (float)Screen.height / Mathf.Max(1, Screen.width)), 480, 1280);
            if (photo) { photo.Release(); Destroy(photo); }
            photo = new RenderTexture(pw, ph, 24) { name = "Cerberus group photo" };
            photo.Create();
            // Photo pose: a little closer and lower than the side two-shot, princess and mice filling the frame.
            Vector3 oldPos = cam.transform.position; Quaternion oldRot = cam.transform.rotation; float oldFov = cam.fieldOfView;
            Vector3 mid = cage + fwd * ((WalkDistance + PlayerDistance) * .5f);
            Vector3 pos = mid + right * 6.2f + fwd * .4f + Vector3.up * 1.75f, look = mid + Vector3.up * .95f;
            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, Vector3.up));
            cam.fieldOfView = 40f;
            try
            {
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = photo };
                if (UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(cam, request))
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(cam, request);
                else
                {
                    var old = cam.targetTexture;
                    cam.targetTexture = photo; cam.Render(); cam.targetTexture = old;
                }
                photoDate = System.DateTime.Now.ToString("yyyy.MM.dd");
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[CerberusEnding] group photo failed: " + e.Message, this);
                photo.Release(); Destroy(photo); photo = null;
            }
            cam.transform.SetPositionAndRotation(oldPos, oldRot);
            cam.fieldOfView = oldFov;
        }

        private float PhotoAspect => photo ? (float)photo.height / photo.width : .5625f;
        private float PolaroidHeight(float width) => width * (.045f + .91f * PhotoAspect + .16f);

        private void DrawPhoto(Vector2 centre, float width, float angle, float alpha)
        {
            if (!photo || alpha <= 0f) return;
            float height = PolaroidHeight(width), pad = width * .045f;
            var r = new Rect(centre.x - width * .5f, centre.y - height * .5f, width, height);
            var matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(angle, centre);
            Fill(new Rect(r.x + width * .02f, r.y + width * .03f, width, height), new Color(0f, 0f, 0f, .4f * alpha));
            Fill(r, new Color(.96f, .94f, .89f, alpha));
            var image = new Rect(r.x + pad, r.y + pad, width - pad * 2f, (width - pad * 2f) * PhotoAspect);
            var old = GUI.color; GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.DrawTexture(image, photo, ScaleMode.StretchToFill, false);
            GUI.color = old;
            Text(new Rect(r.x, image.yMax, width, r.yMax - image.yMax), endTitle + "  ·  공주 구출 기념  ·  " + photoDate,
                 width * .042f, new Color(.3f, .24f, .22f, alpha), false, TextAnchor.MiddleCenter, false);
            GUI.matrix = matrix;
        }

        private static Color Alpha(Color c, float a) { c.a *= a; return c; }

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

        private void Text(Rect r, string s, float size, Color c, bool bold, TextAnchor anchor = TextAnchor.MiddleCenter, bool shadow = true)
        {
            textStyle.fontSize = Mathf.Max(8, Mathf.RoundToInt(size));
            textStyle.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            textStyle.alignment = anchor;
            if (shadow)
            {
                float o = Mathf.Max(1f, size * .06f);
                textStyle.normal.textColor = new Color(0f, 0f, 0f, c.a * .8f);
                GUI.Label(new Rect(r.x + o, r.y + o, r.width, r.height), s, textStyle);
            }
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

            if (!princessPrefab) princessPrefab = Resources.Load<GameObject>("CerberusPrincess");   // the princess model (Princess/Models)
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
