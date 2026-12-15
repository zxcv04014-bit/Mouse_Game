using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

// Only the server changes HP. The same component can be used by players and enemies.
[DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
public sealed class MouseHealth : NetworkBehaviour
{
    [SerializeField, Min(1)] private int maximumHearts = 4;
    [SerializeField, Min(0)] private float hurtInvulnerability = .65f;
    [SerializeField, Min(.1f)] private float respawnSeconds = 3f;
    [Header("Practice target")]
    [SerializeField] private bool practiceTarget;
    [SerializeField, Min(.1f)] private float practiceResetSeconds = 5f;
    private double practiceResetAt = -1;
    [Header("Model hit flash")]
    [SerializeField] private Material hitFlashMaterial;
    [SerializeField, Range(.03f, .5f)] private float hitFlashSeconds = .09f;
    private readonly List<Renderer> flashRenderers = new List<Renderer>();
    private readonly List<Material[]> normalMaterials = new List<Material[]>();
    private readonly List<Material[]> flashMaterials = new List<Material[]>();
    private readonly Dictionary<Material, Material> texturedFlashMaterials = new Dictionary<Material, Material>();
    private bool modelFlashing;
    private float modelFlashUntil;
    private readonly NetworkVariable<int> current = new NetworkVariable<int>(4);
    private readonly NetworkVariable<int> maximum = new NetworkVariable<int>(4);
    private NetworkMousePlayer player;
    private double nextDamageAt, respawnAt;
    private Vector3 home;
    private int checkpointScene = int.MinValue, checkpointSection;
    private Vector3 checkpointPosition;
    private Quaternion checkpointRotation;
    // Forest: where this mouse first walked into each area (index = section), so a death respawns at the start of the
    // area it died in, even after scouting ahead into a later one.
    private const int SectionCount = 7;
    private readonly Vector3[] sectionEntryPositions = new Vector3[SectionCount];
    private readonly Quaternion[] sectionEntryRotations = new Quaternion[SectionCount];
    private int sectionEntered; // bit per section
    private double nextCheckpointCheck;
    private readonly RaycastHit[] checkpointHits = new RaycastHit[24];
    private Quaternion homeRotation;
    private Image damageScreen;
    private Text downLabel;
    // Owner's "쓰러졌어요" screen: dark red veil, title, countdown and a bar that fills until the respawn.
    private CanvasGroup downGroup;
    private Text downCountdown;
    private RectTransform downBarFill;
    private float downSince = -1f;
    private float flashUntil;
    // Server: armoured enemies (forest stone guardians) ignore damage while this is set; hits just clink.
    public bool Invulnerable { get; set; }
    public int CurrentHearts => current.Value;
    public int MaximumHearts => maximum.Value;
    public bool IsDead => IsSpawned && !practiceTarget && current.Value <= 0;
    public bool IsPlayer => player;
    public float LastHitTime { get; private set; } = -100f;
    public bool LastHitBlocked { get; private set; }
    private double Now => NetworkManager.ServerTime.Time;
    private void Awake() => player = GetComponent<NetworkMousePlayer>();
    public override void OnNetworkSpawn()
    {
        checkpointScene = int.MinValue;
        home = transform.position; homeRotation = transform.rotation;
        current.OnValueChanged += OnHealthChanged;
        if (IsServer) { maximum.Value = Mathf.Max(1, maximumHearts); current.Value = maximum.Value; practiceResetAt = -1; }
        if (player) player.ApplyCombatLifeState();
        PublishHud();
    }
    public override void OnNetworkDespawn()
    {
        current.OnValueChanged -= OnHealthChanged;
        EndModelFlash();
        if (damageScreen && damageScreen.canvas) Destroy(damageScreen.canvas.gameObject);
    }
    private void OnHealthChanged(int before, int after)
    {
        if (after < before)
        {
            RegisterHitFeedback();
            // A mouse squeaks when it gets hurt (bosses and monsters have their own hurt sounds).
            // Going down gets a longer, falling squeak instead.
            if (player && after <= 0) GameSfx.Play("SFX_PlayerFaint", transform.position + Vector3.up * .5f, .8f, 1f, 3f, 35f);
            else if (player) GameSfx.Play("SFX_PlayerHurt", transform.position + Vector3.up * .5f, .7f, Random.Range(.95f, 1.12f), 2f, 25f);
            // Monsters, statues and the training dummy: a weapon thud (Medusa has her own hit sounds).
            else if (!GetComponentInParent<ForestTemple.MedusaGazeEncounter>())
                GameSfx.Play("SFX_HitImpact", transform.position + Vector3.up * .5f, .6f, Random.Range(.9f, 1.1f), 2f, 25f);
        }
        else if (after > before) EndModelFlash();
        if (player) player.ApplyCombatLifeState();
        PublishHud();
    }
    private void RegisterHitFeedback()
    {
        LastHitTime = Time.time; LastHitBlocked = false; flashUntil = Time.unscaledTime + .25f;
        BeginModelFlash();
    }
    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void PracticeHitFeedbackRpc() => RegisterHitFeedback();

    private Material TexturedFlash(Material source)
    {
        if (!source) return hitFlashMaterial;
        if (texturedFlashMaterials.TryGetValue(source, out var cached)) return cached;
        var material = new Material(hitFlashMaterial) { name = source.name + " (Hit Flash)", hideFlags = HideFlags.HideAndDontSave };
        string texture = source.HasProperty("_BaseMap") ? "_BaseMap" : source.HasProperty("_MainTex") ? "_MainTex" : null;
        if (texture != null)
        {
            material.SetTexture("_BaseMap", source.GetTexture(texture));
            material.SetTextureScale("_BaseMap", source.GetTextureScale(texture));
            material.SetTextureOffset("_BaseMap", source.GetTextureOffset(texture));
        }
        var color = source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor") : source.HasProperty("_Color") ? source.GetColor("_Color") : Color.white;
        material.SetColor("_BaseColor", color);
        texturedFlashMaterials.Add(source, material);
        return material;
    }
    public override void OnDestroy()
    {
        EndModelFlash();
        foreach (var material in texturedFlashMaterials.Values)
            if (material) { if (Application.isPlaying) Destroy(material); else DestroyImmediate(material); }
        base.OnDestroy();
    }
    private void BeginModelFlash()
    {
        if (!hitFlashMaterial) return;
        if (flashRenderers.Count == 0)
        {
            foreach (var renderer in GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.GetComponentInParent<MouseHealth>() != this) continue;
                var originals = renderer.sharedMaterials;
                if (originals.Length == 0) continue;
                var replacements = new Material[originals.Length];
                for (int i = 0; i < replacements.Length; i++) replacements[i] = TexturedFlash(originals[i]);
                flashRenderers.Add(renderer); normalMaterials.Add(originals); flashMaterials.Add(replacements);
            }
        }
        if (!modelFlashing)
            for (int i = 0; i < flashRenderers.Count; i++)
                if (flashRenderers[i]) flashRenderers[i].sharedMaterials = flashMaterials[i];
        modelFlashing = true;
        modelFlashUntil = Time.unscaledTime + hitFlashSeconds;
    }
    private void EndModelFlash()
    {
        if (!modelFlashing) return;
        for (int i = 0; i < flashRenderers.Count; i++)
            if (flashRenderers[i]) flashRenderers[i].sharedMaterials = normalMaterials[i];
        modelFlashing = false;
    }
    private void LateUpdate()
    { if (modelFlashing && Time.unscaledTime >= modelFlashUntil) EndModelFlash(); }
    private void OnDisable() => EndModelFlash();

    private void PublishHud()
    {
        if (!player) return;
        var hud = FindFirstObjectByType<MousePartyHud>();
        if (hud) hud.SetHearts(OwnerClientId, current.Value, maximum.Value);
    }
    public void ResetForEncounter()
    {
        if (!IsSpawned || !IsServer || player) return;
        nextDamageAt = 0;
        current.Value = maximum.Value;
    }

    /// <summary>Server only: drops straight to zero hearts, ignoring invulnerability (test cheat).</summary>
    public void ServerKill()
    {
        if (!IsSpawned || !IsServer || IsDead) return;
        current.Value = 0;
        respawnAt = Now + respawnSeconds;
    }

    public bool TakeDamage(int amount, Vector3 source)
    {
        if (!IsSpawned || !IsServer || amount <= 0 || IsDead || Now < nextDamageAt) return false;
        if (Invulnerable && !player) { BlockFeedbackRpc(); return false; }
        if (player && player.IsBlocking)
        {
            Vector3 toward = Vector3.ProjectOnPlane(source - transform.position, Vector3.up);
            if (toward.sqrMagnitude > .001f && Vector3.Angle(transform.forward, toward) <= 75f)
            { BlockFeedbackRpc(); return false; }
        }
        // Monsters and bosses: a short window only, so a sword combo's next strike (about 0.4 s later) still lands.
        // Each strike already hits a target once at most (MouseMeleeCombat keeps a struck list).
        nextDamageAt = Now + (player ? hurtInvulnerability : Mathf.Min(hurtInvulnerability, .15f));
        int before = current.Value;
        current.Value = Mathf.Max(0, before - amount);
        if (practiceTarget)
        {
            practiceResetAt = Now + practiceResetSeconds;
            // At zero HP it remains hittable; unchanged NetworkVariables need an explicit cue.
            if (current.Value == before) PracticeHitFeedbackRpc();
        }
        if (IsDead) respawnAt = Now + respawnSeconds;
        return true;
    }
    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void BlockFeedbackRpc()
    {
        LastHitTime = Time.time; LastHitBlocked = true; flashUntil = Time.unscaledTime + .18f;
        // A mouse's shield takes the hit (armoured monsters ignoring damage are not shields).
        if (player) GameSfx.Play("SFX_ShieldBlock", transform.position + Vector3.up * .6f, .8f, Random.Range(.95f, 1.05f), 2f, 25f);
    }
    private void Update()
    {
        if (!IsSpawned) return;
        if (IsServer && practiceTarget && practiceResetAt >= 0 && Now >= practiceResetAt)
        { current.Value = maximum.Value; practiceResetAt = -1; }
        if (IsServer && IsDead && Now >= respawnAt) Respawn();
        if (IsServer && player && !IsDead && Now >= nextCheckpointCheck)
        {
            nextCheckpointCheck = Now + .12;
            TrackCheckpoint();
        }
        if (!player || !IsOwner) return;
        if (!damageScreen && (IsDead || flashUntil > Time.unscaledTime)) BuildFeedback();
        if (!damageScreen) return;
        float alpha = IsDead ? 0f : Mathf.Clamp01((flashUntil - Time.unscaledTime) / .25f) * .22f;
        damageScreen.color = LastHitBlocked ? new Color(1f, .75f, .2f, alpha) : new Color(.75f, .03f, .04f, alpha);
        UpdateDownScreen();
    }

    private void UpdateDownScreen()
    {
        if (!downGroup) return;
        if (IsDead && downSince < 0f) downSince = Time.unscaledTime;
        if (!IsDead) downSince = -1f;
        float target = IsDead ? 1f : 0f;
        // Fades in over ~0.5 s when downed, out a little faster on respawn.
        downGroup.alpha = Mathf.MoveTowards(downGroup.alpha, target, Time.unscaledDeltaTime * (IsDead ? 2f : 3f));
        downGroup.gameObject.SetActive(downGroup.alpha > .001f);
        if (!IsDead) return;
        float elapsed = Time.unscaledTime - downSince;
        float left = Mathf.Max(0f, respawnSeconds - elapsed);
        downCountdown.text = left > .05f ? Mathf.CeilToInt(left) + "초 후 다시 일어나요" : "다시 일어나는 중...";
        if (downBarFill) downBarFill.anchorMax = new Vector2(Mathf.Clamp01(elapsed / respawnSeconds), 1f);
    }
    private void TrackCheckpoint()
    {
        var scene = gameObject.scene;
        if (checkpointScene != scene.handle)
        {
            checkpointScene = scene.handle;
            checkpointSection = 0;
            sectionEntered = 0;
        }
        if (scene.name == "MedusaBossRoom")
        {
            var approach = ForestTemple.MedusaApproach.Active;
            if (!approach || approach.gameObject.scene != scene || !approach.IsInArena(transform.position)) return;
            if (checkpointSection == 0)
            {
                checkpointPosition = transform.position;
                checkpointRotation = transform.rotation;
                checkpointSection = 1;
            }
            return;
        }
        if (scene.name != "ForestTemple") return;

        int count = Physics.RaycastNonAlloc(transform.position + Vector3.up * .4f, Vector3.down,
            checkpointHits, 2.2f, ~0, QueryTriggerInteraction.Ignore);
        int section = 0;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            var hit = checkpointHits[i];
            if (hit.collider.gameObject.scene != scene || hit.normal.y < .55f || hit.distance >= nearest) continue;
            string floor = hit.collider.name;
            // Entry/gate/link strips sit in the doorway between two areas (COL_Q2_Walk_Entry reaches back toward
            // area 1), so they do not move the checkpoint; only an area's own floor does.
            if (floor.EndsWith("_Entry") || floor.EndsWith("_Gate") || floor.EndsWith("_Link")) continue;
            if (floor.StartsWith("COL_Q") && floor.Length > 7 && floor[5] >= '1' && floor[5] <= '4'
                && floor.Substring(6).StartsWith("_Walk"))
                section = floor[5] - '0';
            else if (floor.StartsWith("COL_BR_Walk")) section = 5;
            else if (floor.StartsWith("COL_MED_Walk")) section = 6;
            else continue;
            nearest = hit.distance;
        }
        if (section <= 0) return;
        if ((sectionEntered & (1 << section)) == 0)
        {
            sectionEntered |= 1 << section;
            sectionEntryPositions[section] = transform.position + Vector3.up * .15f;
            sectionEntryRotations[section] = transform.rotation;
        }
        // The area it is in now (not the furthest one reached): dying back in area 1 respawns in area 1.
        checkpointSection = section;
        checkpointPosition = sectionEntryPositions[section];
        checkpointRotation = sectionEntryRotations[section];
    }

    private void Respawn()
    {
        Vector3 position = home; Quaternion rotation = homeRotation;
        if (player)
        {
            var points = System.Array.FindAll(FindObjectsByType<MouseNetworkSpawnPoint>(FindObjectsSortMode.None),
                point => point.gameObject.scene == gameObject.scene);
            System.Array.Sort(points, (a,b) => string.CompareOrdinal(a.name,b.name));
            int slot = 0;
            foreach (ulong id in NetworkManager.ConnectedClientsIds) { if (id == OwnerClientId) break; slot++; }
            if (points.Length > 0) { var point = points[slot % points.Length].transform; position = point.position; rotation = point.rotation; }
            if (checkpointScene == gameObject.scene.handle && checkpointSection > 0)
            {
                position = checkpointPosition;
                rotation = checkpointRotation;
            }
            var approach = ForestTemple.MedusaApproach.Active;
            if (approach && approach.gameObject.scene == gameObject.scene &&
                (approach.IsIntroPlaying || approach.EncounterStarted))
                approach.GetArenaRespawn(slot, out position, out rotation);
            player.ServerUnpetrify(false);
            var sync = GetComponent<MouseOwnerNetworkTransform>();
            if (sync) sync.MoveToSceneSpawnRpc(position, rotation);
        }
        nextDamageAt = Now + 1f;
        current.Value = maximum.Value;
    }
    private void BuildFeedback()
    {
        var root = new GameObject("Combat feedback", typeof(RectTransform), typeof(Canvas));
        root.transform.SetParent(transform, false);
        var canvas = root.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 60;
        var screen = new GameObject("Damage flash", typeof(RectTransform), typeof(Image)); screen.transform.SetParent(root.transform,false);
        var rect = screen.GetComponent<RectTransform>(); rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
        damageScreen = screen.GetComponent<Image>(); damageScreen.raycastTarget = false;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1600, 900);
        scaler.matchWidthOrHeight = 1f;

        var down = new GameObject("Down screen", typeof(RectTransform), typeof(CanvasGroup));
        down.transform.SetParent(root.transform, false);
        Stretch(down.GetComponent<RectTransform>());
        downGroup = down.GetComponent<CanvasGroup>();
        downGroup.alpha = 0f; downGroup.blocksRaycasts = false; downGroup.interactable = false;
        // Veil: dark at the edges, a little lighter in the middle (two stacked layers).
        var veil = UiImage("Veil", down.transform, new Color(.08f, .01f, .02f, .62f)); Stretch(veil.rectTransform);
        var band = UiImage("Centre band", down.transform, new Color(0f, 0f, 0f, .45f));
        band.rectTransform.anchorMin = new Vector2(0f, .5f); band.rectTransform.anchorMax = new Vector2(1f, .5f);
        band.rectTransform.sizeDelta = new Vector2(0f, 230f);

        downLabel = UiText("Title", down.transform, "쓰러졌어요", 64, new Color(1f, .42f, .38f), FontStyle.Bold, new Vector2(0, 38), new Vector2(900, 90));
        downCountdown = UiText("Countdown", down.transform, "", 26, new Color(1f, .94f, .86f), FontStyle.Normal, new Vector2(0, -26), new Vector2(900, 40));

        var barBack = UiImage("Bar", down.transform, new Color(1f, 1f, 1f, .15f));
        barBack.rectTransform.sizeDelta = new Vector2(320f, 6f); barBack.rectTransform.anchoredPosition = new Vector2(0, -66);
        var fill = UiImage("Fill", barBack.transform, new Color(1f, .55f, .45f, .95f));
        downBarFill = fill.rectTransform;
        downBarFill.anchorMin = Vector2.zero; downBarFill.anchorMax = new Vector2(0f, 1f);
        downBarFill.offsetMin = downBarFill.offsetMax = Vector2.zero; downBarFill.pivot = new Vector2(0f, .5f);
        down.SetActive(false);
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static Image UiImage(string name, Transform parent, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<Image>(); image.color = color; image.raycastTarget = false;
        return image;
    }

    private static Text UiText(string name, Transform parent, string value, int size, Color color, FontStyle style, Vector2 position, Vector2 dimensions)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Shadow));
        go.transform.SetParent(parent, false);
        var rect = go.GetComponent<RectTransform>(); rect.sizeDelta = dimensions; rect.anchoredPosition = position;
        var text = go.GetComponent<Text>();
        text.font = MouseUiFont.Shared; text.fontSize = size; text.fontStyle = style; text.color = color;
        text.alignment = TextAnchor.MiddleCenter; text.text = value; text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        var shadow = go.GetComponent<Shadow>(); shadow.effectColor = new Color(0f, 0f, 0f, .7f); shadow.effectDistance = new Vector2(2f, -2f);
        return text;
    }
}
