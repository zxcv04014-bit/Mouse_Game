using System;
using Unity.Netcode;
using UnityEngine;

// Scene-owned puzzle. Hammer contacts and arrow collisions are already evaluated on the server.
// Zone 1 order puzzle: the server rolls a random colour order each session. The order is carved as a riddle on a stone
// tablet this component builds on the plaza rim: one line per colour ("붉은 해", "푸른 하늘", "노란 꿀", "보랏빛 밤"),
// composed at runtime from Resources/ForestQ1_HintTablet (blank face) and Resources/ForestQ1_HintLines (carved lines).
// Any player's hits count; hammering a different (unsolved) colour mid-sequence resets all progress on every client.
[DisallowMultipleComponent, RequireComponent(typeof(NetworkObject))]
public sealed class ForestFlowerRelay : NetworkBehaviour
{
    [Serializable]
    public sealed class FlowerChannel
    {
        public string colorName;
        public Color color = Color.white;
        public ForestFlowerRelayTarget pad;
        public ForestFlowerRelayTarget flower;
        public Transform padPlunger;
        public Renderer[] padRenderers;
        public Renderer[] flowerRenderers;
        public Renderer centerRenderer;
        public Transform[] petalPivots;
        public Renderer indicator;
        [NonSerialized] public Vector3 padRest;
    }
    [Header("Q1: hammer pad -> open flower -> arrow -> indicator")]
    [SerializeField] private FlowerChannel[] channels = new FlowerChannel[4];
    [SerializeField, Min(.5f)] private float flowerOpenSeconds = 8f;
    [SerializeField, Min(1)] private int hammerHitsToOpen = 1;
    [SerializeField, Min(.1f)] private float padHitCooldown = .35f;
    [SerializeField, Min(.1f)] private float maximumHammerDistance = 3.5f;
    [Header("Colour order puzzle (hint tablet: sun -> sky -> honey -> night)")]
    [SerializeField, Tooltip("Pads must be hammered in Colour Sequence order. A wrong colour mid-sequence resets every colour.")]
    private bool orderedSequence = true;
    [SerializeField, Tooltip("Channel colorName values, in the order of the riddle words in ForestQ1_HintLines (sun, sky, honey, night). "
        + "Also the solve order when Random Order is off.")]
    private string[] colorSequence = { "Red", "Blue", "Yellow", "Purple" };
    [SerializeField, Tooltip("The server picks a new colour order every session; the tablet riddle follows it.")]
    private bool randomOrder = true;
    [SerializeField, Tooltip("Optional. A short synthesized buzz is used when empty.")] private AudioClip wrongOrderSound;
    [SerializeField, Range(0f, 1f)] private float wrongOrderVolume = .8f;
    [SerializeField, Min(.1f)] private float wrongFlashSeconds = 1.4f;
    [Header("Hint tablet (built at runtime on every client; select this object to see its gizmo)")]
    [SerializeField] private bool buildHintTablet = true;
    [SerializeField, Tooltip("Ground point under the tablet. Default: round plaza rim, right of the yellow flower.")]
    private Vector3 hintTabletPosition = new Vector3(105.42f, 5.28f, 105.25f);
    [SerializeField, Tooltip("Y rotation. The carved face looks along the tablet's forward (default: toward the plaza centre).")]
    private float hintTabletYaw = -154.4f;
    [SerializeField, Min(.2f)] private float hintTabletScale = 1f;
    [SerializeField, Tooltip("Resources texture: the tablet face without text, with four gem sockets (readable).")]
    private string hintTabletTexture = "ForestQ1_HintTablet";
    [SerializeField, Tooltip("Resources atlas of carved riddle lines: 2 columns x 8 rows of 880x150, index = slot * 4 + word (readable).")]
    private string hintLinesTexture = "ForestQ1_HintLines";
    [SerializeField] private Color hintTabletStone = new Color(.84f, .79f, .66f);
    [SerializeField, Tooltip("Optional: the bow user must be different from the player who opened the flower.")]
    private bool requireDifferentPlayers;
    [Header("Visual response")]
    [SerializeField, Range(0f, .2f)] private float padPressDepth = .08f;
    [SerializeField, Min(.01f)] private float flowerBloomSeconds = .2f;
    [SerializeField, Range(0f, 85f)] private float closedPetalAngle = 68f;
    [SerializeField, Range(0f, 6f)] private float activeGlow = 2.5f;
    [Header("Exit gate")]
    [SerializeField] private Transform leftDoor, rightDoor;
    [SerializeField, Range(0f, 160f)] private float doorOpenAngle = 95f;
    [SerializeField, Min(.1f)] private float doorOpenSeconds = 1.1f;
    [Header("Sounds (every client)")]
    [SerializeField, Tooltip("Chime when an arrow completes a colour.")] private AudioClip relaySuccessSound;
    [SerializeField, Range(0f, 1f)] private float relaySuccessVolume = .8f;
    [SerializeField, Tooltip("Plays on every client when the gate starts opening.")] private AudioClip gateOpenSound;
    [SerializeField, Range(0f, 1f)] private float gateOpenVolume = .8f;

    private readonly NetworkVariable<int> completed = new NetworkVariable<int>();
    private readonly NetworkVariable<int> openFlower = new NetworkVariable<int>(-1);
    private readonly NetworkVariable<double> openUntil = new NetworkVariable<double>();
    private readonly NetworkVariable<int> currentHits = new NetworkVariable<int>();
    private readonly NetworkVariable<ulong> openedBy = new NetworkVariable<ulong>();
    private readonly NetworkVariable<int> orderCode = new NetworkVariable<int>(-1);   // permutation index, -1 = colorSequence
    private static int lastOrderCode = -1;
    private int[] riddleWord;          // channel -> word index in the line atlas
    private Texture2D tabletFace, tabletBase, tabletLines;
    private GUIStyle wrongStyle;
    [SerializeField] private ForestFlowerBee[] flowerBees;
    [SerializeField, Range(0, 3)] private int beesPerBloom = 3;
    private double nextPadHit;
    private float[] bloom;
    private float doorProgress;
    private ForestGateSwing leftSwing, rightSwing;
    private Quaternion[][] petalClosed;
    private MaterialPropertyBlock block;
    private int[] order;
    private Vector3 zoneCenter;
    private float wrongFlashUntil;
    private Renderer[] tabletGems;
    private static AudioClip synthesizedBuzz;
    private double Now => NetworkManager ? NetworkManager.ServerTime.Time : Time.timeAsDouble;
    public int CompletedMask => completed.Value;
    public int OpenFlowerIndex => openFlower.Value;
    public bool IsComplete => channels.Length > 0 && completed.Value == (1 << channels.Length) - 1;

    /// <summary>Test cheat (server): every flower colour counts as done.</summary>
    public bool ServerDevSolve()
    {
        if (!IsServer || !IsSpawned || channels.Length == 0 || IsComplete) return false;
        completed.Value = (1 << channels.Length) - 1;
        return true;
    }

    private void Awake()
    {
        block = new MaterialPropertyBlock();
        bloom = new float[channels.Length];
        petalClosed = new Quaternion[channels.Length][];
        for (int i = 0; i < channels.Length; i++)
        {
            var channel = channels[i];
            if (channel.padPlunger) channel.padRest = channel.padPlunger.localPosition;
            petalClosed[i] = new Quaternion[channel.petalPivots == null ? 0 : channel.petalPivots.Length];
            for (int k = 0; k < petalClosed[i].Length; k++) petalClosed[i][k] = channel.petalPivots[k].localRotation;
        }
        BuildOrder();
        if (buildHintTablet) BuildHintTablet();
        leftSwing = new ForestGateSwing(leftDoor, rightDoor, gateOpenSound, gateOpenVolume);
        rightSwing = new ForestGateSwing(rightDoor, leftDoor);
    }

    public override void OnNetworkSpawn()
    {
        completed.OnValueChanged += CompletedChanged;
        orderCode.OnValueChanged += OrderChanged;
        if (IsServer && randomOrder && channels.Length > 1)
        {
            int count = Factorial(channels.Length), code;
            do code = UnityEngine.Random.Range(0, count); while (count > 1 && code == lastOrderCode);
            lastOrderCode = code;
            orderCode.Value = code;
        }
        ApplyOrder(orderCode.Value);
    }
    public override void OnNetworkDespawn()
    {
        completed.OnValueChanged -= CompletedChanged;
        orderCode.OnValueChanged -= OrderChanged;
    }

    private void OrderChanged(int previous, int current) => ApplyOrder(current);

    private static int Factorial(int n) { int f = 1; for (int i = 2; i <= n; i++) f *= i; return f; }

    // Permutation index -> solve order (channel indices); -1 keeps the colorSequence order. Recarves the tablet.
    private void ApplyOrder(int code)
    {
        if (code >= 0 && code < Factorial(channels.Length))
        {
            var left = new System.Collections.Generic.List<int>();
            for (int i = 0; i < channels.Length; i++) left.Add(i);
            for (int s = 0; s < order.Length; s++)
            {
                int f = Factorial(channels.Length - 1 - s);
                order[s] = left[code / f]; left.RemoveAt(code / f); code %= f;
            }
        }
        ComposeTablet();
    }

    // Writes the riddle lines for the current order onto the tablet face (one texture shared by the stone and the E view).
    private void ComposeTablet()
    {
        if (!tabletFace || !tabletBase || !tabletLines || riddleWord == null) return;
        try
        {
            tabletFace.SetPixels32(tabletBase.GetPixels32());
            const int stripW = 880, stripH = 150, stripX = 72;
            int[] slotY = { 335, 515, 695, 875 };   // line centres, pixels from the top of the 1024x1500 face
            for (int s = 0; s < order.Length && s < slotY.Length; s++)
            {
                int word = riddleWord[order[s]];
                if (word < 0) continue;
                int index = s * 4 + word;
                int ax = index % 2 * stripW, ay = tabletLines.height - (index / 2 + 1) * stripH;
                var pixels = tabletLines.GetPixels(ax, ay, stripW, stripH);
                tabletFace.SetPixels(stripX, tabletFace.height - (slotY[s] + stripH / 2), stripW, stripH, pixels);
            }
            tabletFace.Apply();
        }
        catch (Exception e) { Debug.LogWarning($"{name}: could not carve the tablet riddle ({e.Message}). Are the hint textures readable?", this); }
    }

    // Runs on every client from the synced mask: chime at the flower whose colour was just completed.
    private void CompletedChanged(int previous, int current)
    {
        int added = current & ~previous;
        if (added == 0 || !relaySuccessSound) return;
        for (int i = 0; i < channels.Length; i++)
        {
            if ((added & (1 << i)) == 0) continue;
            var anchor = channels[i].flower ? channels[i].flower.transform : channels[i].indicator ? channels[i].indicator.transform : transform;
            GameSfx.PlayAt(relaySuccessSound, anchor.position, relaySuccessVolume, 1f, 3f, 30f);
        }
    }

    public bool TryHammer(int index, NetworkMousePlayer player)
    {
        if (!IsSpawned || !IsServer || !player || !player.IsSpawned || !player.IsAlive || !player.HasHammer
            || index < 0 || index >= channels.Length || IsComplete || Now < nextPadHit
            || (completed.Value & (1 << index)) != 0) return false;
        if (!channels[index].pad || Vector3.Distance(player.transform.position, channels[index].pad.transform.position) > maximumHammerDistance) return false;
        nextPadHit = Now + padHitCooldown;
        if (orderedSequence && index != NextColor())
        {
            // Wrong colour: every solved colour and the open flower are lost, and everyone sees/hears it.
            bool hadProgress = completed.Value != 0 || openFlower.Value >= 0;
            completed.Value = 0;
            CloseWindow();
            WrongOrderRpc(index, hadProgress);
            return true; // consumed, so the same swing does not count it twice
        }
        if (openFlower.Value != index) { RecallBees(); currentHits.Value = 0; }
        openFlower.Value = index;
        currentHits.Value++;
        if (currentHits.Value == hammerHitsToOpen) LaunchBees(index);
        openedBy.Value = player.OwnerClientId;
        // The same window also bounds multi-hit pads, so partial progress cannot remain forever.
        openUntil.Value = Now + flowerOpenSeconds;
        return true;
    }

    public bool TryArrow(int index, NetworkMousePlayer player)
    {
        if (!IsSpawned || !IsServer || !player || !player.IsSpawned || !player.IsAlive || !player.HasBow
            || index < 0 || index >= channels.Length || openFlower.Value != index || Now > openUntil.Value
            || currentHits.Value < hammerHitsToOpen || (completed.Value & (1 << index)) != 0
            || requireDifferentPlayers && openedBy.Value == player.OwnerClientId) return false;
        completed.Value |= 1 << index;
        CloseWindow();
        return true;
    }

    private int NextColor()
    {
        foreach (int i in order) if ((completed.Value & (1 << i)) == 0) return i;
        return -1;
    }

    // colorSequence names -> channel indices. Falls back to channel order if the names do not match the channels.
    private void BuildOrder()
    {
        order = null;
        if (colorSequence != null && colorSequence.Length == channels.Length)
        {
            var built = new int[channels.Length];
            int used = 0;
            for (int s = 0; s < colorSequence.Length && built != null; s++)
            {
                int found = -1;
                for (int i = 0; i < channels.Length; i++)
                    if (channels[i] != null && string.Equals(channels[i].colorName?.Trim(), colorSequence[s]?.Trim(), StringComparison.OrdinalIgnoreCase)
                        && (used & (1 << i)) == 0) { found = i; break; }
                if (found < 0) built = null; else { built[s] = found; used |= 1 << found; }
            }
            order = built;
        }
        riddleWord = new int[channels.Length];
        for (int i = 0; i < channels.Length; i++)
        {
            riddleWord[i] = -1;
            if (colorSequence == null || channels[i] == null) continue;
            for (int s = 0; s < colorSequence.Length; s++)
                if (string.Equals(channels[i].colorName?.Trim(), colorSequence[s]?.Trim(), StringComparison.OrdinalIgnoreCase)) { riddleWord[i] = s; break; }
        }
        if (order == null)
        {
            if (orderedSequence) Debug.LogWarning($"{name}: colorSequence does not match the channel colour names; using channel order.", this);
            order = new int[channels.Length];
            for (int i = 0; i < order.Length; i++) order[i] = i;
        }
        Vector3 sum = Vector3.zero; int count = 0;
        foreach (var channel in channels)
        {
            if (channel == null) continue;
            if (channel.pad) { sum += channel.pad.transform.position; count++; }
            if (channel.flower) { sum += channel.flower.transform.position; count++; }
        }
        zoneCenter = count > 0 ? sum / count : transform.position;
    }

    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void WrongOrderRpc(int index, bool hadProgress)
    {
        wrongFlashUntil = Time.time + wrongFlashSeconds;
        Vector3 at = index >= 0 && index < channels.Length && channels[index].pad ? channels[index].pad.transform.position : zoneCenter;
        GameSfx.PlayAt(wrongOrderSound ? wrongOrderSound : WrongBuzz(), at, wrongOrderVolume, 1f, 3f, 30f);
    }

    // Two low descending notes, made once at runtime so the scene needs no new audio asset.
    internal static AudioClip WrongBuzz()
    {
        if (synthesizedBuzz) return synthesizedBuzz;
        const int rate = 44100;
        const float length = .5f;
        var data = new float[(int)(rate * length)];
        double phase = 0;
        for (int i = 0; i < data.Length; i++)
        {
            float t = i / (float)rate;
            bool first = t < .18f, second = t >= .22f;
            if (!first && !second) continue;
            float start = first ? 0f : .22f, end = first ? .18f : length;
            float local = (t - start) / (end - start);
            float freq = first ? 300f : Mathf.Lerp(210f, 180f, local);
            phase += 2.0 * Math.PI * freq / rate;
            float env = Mathf.Min(1f, (t - start) / .01f) * Mathf.Pow(1f - local, 1.4f);
            data[i] = .4f * env * ((float)Math.Sin(phase) + .35f * (float)Math.Sin(phase * 3.0) + .15f * (float)Math.Sin(phase * 5.0));
        }
        synthesizedBuzz = AudioClip.Create("ForestRelayWrongOrder", data.Length, 1, rate, false);
        synthesizedBuzz.SetData(data, 0);
        return synthesizedBuzz;
    }
    private void LaunchBees(int index)
    {
        if (flowerBees == null || !channels[index].flower) return;
        var flower = channels[index].flower.transform;
        for (int i = 0; i < flowerBees.Length; i++)
        {
            if (!flowerBees[i]) continue;
            if (i >= beesPerBloom) { flowerBees[i].Recall(); continue; }
            float offset = (i - (beesPerBloom - 1) * .5f) * .5f;
            flowerBees[i].Launch(flower.position + flower.forward * .85f + flower.right * offset + Vector3.up * .35f, offset);
        }
    }

    private void RecallBees()
    {
        if (flowerBees == null) return;
        foreach (var bee in flowerBees) if (bee) bee.Recall();
    }

    private void CloseWindow()
    {
        RecallBees();
        openFlower.Value = -1; currentHits.Value = 0; openUntil.Value = 0;
    }
    private void Update()
    {
        if (IsSpawned && IsServer && openFlower.Value >= 0 && Now >= openUntil.Value) CloseWindow();
        if (bloom == null) return;
        for (int i = 0; i < channels.Length; i++)
        {
            var channel = channels[i];
            bool solved = (completed.Value & (1 << i)) != 0;
            bool active = IsSpawned && openFlower.Value == i && currentHits.Value >= hammerHitsToOpen && Now < openUntil.Value;
            bloom[i] = Mathf.MoveTowards(bloom[i], active || solved ? 1f : 0f, Time.deltaTime / Mathf.Max(.01f, flowerBloomSeconds));
            float pulse = active ? .8f + .2f * Mathf.Sin(Time.time * 5f) : 0f;
            if (Time.time < wrongFlashUntil)
            {
                // Wrong-order flash: every pad and indicator blinks red until the flash ends.
                float blink = Mathf.Sin(Time.time * 18f) > 0f ? 1f : .15f;
                Color red = new Color(1f, .08f, .05f);
                if (channel.padPlunger)
                    channel.padPlunger.localPosition = Vector3.Lerp(channel.padPlunger.localPosition, channel.padRest, 1f - Mathf.Exp(-Time.deltaTime * 16f));
                TintOriginal(channel.padRenderers, .8f, red * (activeGlow * blink));
                TintOriginal(channel.flowerRenderers, Mathf.Lerp(.5f, 1f, bloom[i]), Color.black);
                for (int k = 0; k < petalClosed[i].Length; k++)
                    channel.petalPivots[k].localRotation = petalClosed[i][k] * Quaternion.Euler(closedPetalAngle * (1f - bloom[i]), 0f, 0f);
                SetColor(channel.centerRenderer, Color.Lerp(new Color(.16f, .18f, .12f), Color.white, bloom[i]), Color.black);
                SetColor(channel.indicator, red, red * (activeGlow * blink));
                continue;
            }
            if (channel.padPlunger)
                channel.padPlunger.localPosition = Vector3.Lerp(channel.padPlunger.localPosition, channel.padRest + Vector3.down * (active || solved ? padPressDepth : 0), 1f - Mathf.Exp(-Time.deltaTime * 16f));
            TintOriginal(channel.padRenderers, active || solved ? 1f : .7f, channel.color * (active ? pulse : solved ? .35f : 0f));
            TintOriginal(channel.flowerRenderers, Mathf.Lerp(.5f, 1f, bloom[i]), Color.black);
            for (int k = 0; k < petalClosed[i].Length; k++)
                channel.petalPivots[k].localRotation = petalClosed[i][k] * Quaternion.Euler(closedPetalAngle * (1f - bloom[i]), 0f, 0f);
            SetColor(channel.centerRenderer, Color.Lerp(new Color(.16f, .18f, .12f), Color.white, bloom[i]), channel.color * (active ? activeGlow * pulse : solved ? .7f : 0f));
            SetColor(channel.indicator, solved ? channel.color : new Color(.1f, .11f, .09f), solved ? channel.color * activeGlow : active ? channel.color * pulse : Color.black);
        }
        UpdateTabletGems(Time.time < wrongFlashUntil);
        doorProgress = Mathf.MoveTowards(doorProgress, IsComplete ? 1f : 0f, Time.deltaTime / Mathf.Max(.1f, doorOpenSeconds));
        float smooth = Mathf.SmoothStep(0f, 1f, doorProgress);
        leftSwing.Apply(doorOpenAngle * smooth);
        rightSwing.Apply(doorOpenAngle * smooth);
    }
    // Stone tablet (비석) with the carved riddle. Gems below the text light up in solve order and flash red on a wrong colour.
    private void BuildHintTablet()
    {
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (!shader) shader = Shader.Find("Standard");
        Material Mat(string matName, Color color, float smooth = .12f)
        {
            var m = new Material(shader) { name = matName };
            m.SetColor("_BaseColor", color); m.SetColor("_Color", color);
            m.SetFloat("_Smoothness", smooth); m.SetFloat("_Glossiness", smooth);
            return m;
        }
        var stone = Mat("Q1 Hint Tablet Stone", hintTabletStone);
        var darkStone = Mat("Q1 Hint Tablet Trim", hintTabletStone * new Color(.78f, .76f, .72f, 1f));
        var moss = Mat("Q1 Hint Tablet Moss", new Color(.33f, .47f, .2f), .05f);
        var bronze = Mat("Q1 Hint Tablet Bronze", new Color(.62f, .45f, .22f), .45f);
        var root = new GameObject("Q1 Hint Tablet (비석)").transform;
        root.SetParent(transform, false);
        root.SetPositionAndRotation(hintTabletPosition, Quaternion.Euler(0f, hintTabletYaw, 0f));
        root.localScale = Vector3.one * hintTabletScale;

        const float slabW = 1.2f, slabH = 1.75f, slabD = .26f, plinthH = .3f;
        // Two-step base with a moulding, so the tablet stands on a little dais.
        Part(PrimitiveType.Cube, root, "Base step", new Vector3(0f, .07f, 0f), Vector3.zero, new Vector3(1.95f, .14f, .98f), darkStone, true);
        Part(PrimitiveType.Cube, root, "Plinth", new Vector3(0f, .14f + (plinthH - .14f) * .5f, 0f), Vector3.zero, new Vector3(1.6f, plinthH - .14f, .75f), stone, true);
        Part(PrimitiveType.Cube, root, "Plinth moulding", new Vector3(0f, plinthH - .02f, 0f), Vector3.zero, new Vector3(1.48f, .05f, .5f), darkStone, false);
        Part(PrimitiveType.Cube, root, "Slab", new Vector3(0f, plinthH + slabH * .5f, 0f), Vector3.zero, new Vector3(slabW, slabH, slabD), stone, true);
        Part(PrimitiveType.Cylinder, root, "Rounded top", new Vector3(0f, plinthH + slabH, 0f), new Vector3(90f, 0f, 0f), new Vector3(slabW, slabD * .5f, slabW * .32f), stone, false);
        // Raised frame around the carved face and a thin arch band over the top.
        float frameZ = slabD * .5f + .012f, faceTop = plinthH + slabH - .03f, faceBottom = plinthH + .03f;
        foreach (float side in new[] { -1f, 1f })
        {
            Part(PrimitiveType.Cube, root, "Frame side", new Vector3(side * (slabW * .5f - .025f), plinthH + slabH * .5f, frameZ), Vector3.zero, new Vector3(.05f, slabH - .02f, .03f), darkStone, false);
            // Side columns with a capital and a foot.
            float colX = side * (slabW * .5f + .09f);
            Part(PrimitiveType.Cylinder, root, "Column", new Vector3(colX, plinthH + slabH * .45f, .02f), Vector3.zero, new Vector3(.13f, slabH * .45f, .13f), stone, false);
            Part(PrimitiveType.Cube, root, "Column foot", new Vector3(colX, plinthH + .05f, .02f), Vector3.zero, new Vector3(.2f, .1f, .2f), darkStone, false);
            Part(PrimitiveType.Cube, root, "Column capital", new Vector3(colX, plinthH + slabH * .9f + .04f, .02f), Vector3.zero, new Vector3(.21f, .08f, .21f), darkStone, false);
            Part(PrimitiveType.Sphere, root, "Column knob", new Vector3(colX, plinthH + slabH * .9f + .13f, .02f), Vector3.zero, new Vector3(.13f, .11f, .13f), bronze, false);
        }
        Part(PrimitiveType.Cube, root, "Frame bottom", new Vector3(0f, faceBottom, frameZ), Vector3.zero, new Vector3(slabW - .02f, .05f, .03f), darkStone, false);
        Part(PrimitiveType.Cube, root, "Frame top", new Vector3(0f, faceTop, frameZ), Vector3.zero, new Vector3(slabW - .02f, .05f, .03f), darkStone, false);
        Part(PrimitiveType.Cylinder, root, "Arch band", new Vector3(0f, plinthH + slabH, .012f), new Vector3(90f, 0f, 0f), new Vector3(slabW + .05f, slabD * .5f - .02f, slabW * .34f), darkStone, false);
        // Bronze flower crest on top: four petals around a gem, the four flowers of this zone.
        Vector3 crest = new Vector3(0f, plinthH + slabH + slabW * .16f + .1f, 0f);
        Part(PrimitiveType.Cylinder, root, "Crest stem", crest - new Vector3(0f, .07f, 0f), Vector3.zero, new Vector3(.08f, .06f, .08f), bronze, false);
        for (int k = 0; k < channels.Length; k++)
        {
            float ang = (k + .5f) * 360f / Mathf.Max(1, channels.Length);
            Vector3 dir = Quaternion.Euler(0f, 0f, ang) * Vector3.up;
            var petalMat = Mat("Q1 Hint Tablet Petal", channels[k] != null ? Color.Lerp(channels[k].color, new Color(.62f, .45f, .22f), .55f) : new Color(.62f, .45f, .22f), .35f);
            Part(PrimitiveType.Sphere, root, "Crest petal", crest + dir * .11f, new Vector3(0f, 0f, ang), new Vector3(.1f, .19f, .06f), petalMat, false);
        }
        Part(PrimitiveType.Sphere, root, "Crest heart", crest + new Vector3(0f, 0f, .02f), Vector3.zero, new Vector3(.09f, .09f, .07f), bronze, false);
        // Moss clumps and a few small flowers in the four colours around the foot.
        (Vector3 pos, Vector3 size)[] mossClumps =
        {
            (new Vector3(-.78f, .15f, .36f), new Vector3(.4f, .12f, .3f)), (new Vector3(.86f, .15f, -.3f), new Vector3(.3f, .1f, .35f)),
            (new Vector3(-.42f, plinthH + slabH + .1f, .02f), new Vector3(.3f, .08f, .2f)), (new Vector3(.62f, plinthH + .05f, .3f), new Vector3(.22f, .07f, .14f)),
            (new Vector3(-.62f, plinthH + .6f, .14f), new Vector3(.05f, .3f, .1f)),
        };
        foreach (var (pos, size) in mossClumps) Part(PrimitiveType.Sphere, root, "Moss", pos, Vector3.zero, size, moss, false);
        for (int k = 0; k < channels.Length; k++)
        {
            if (channels[k] == null) continue;
            float x = -.75f + k * .5f + (k % 2 == 0 ? .06f : -.04f), z = .58f + (k % 2) * .09f;
            Part(PrimitiveType.Cylinder, root, "Flower stem", new Vector3(x, .08f, z), Vector3.zero, new Vector3(.02f, .08f, .02f), moss, false);
            var flowerMat = Mat("Q1 Hint Tablet Flower", channels[k].color, .3f);
            Part(PrimitiveType.Sphere, root, "Little flower", new Vector3(x, .17f, z), Vector3.zero, new Vector3(.11f, .05f, .11f), flowerMat, false);
        }

        tabletBase = string.IsNullOrEmpty(hintTabletTexture) ? null : Resources.Load<Texture2D>(hintTabletTexture);
        tabletLines = string.IsNullOrEmpty(hintLinesTexture) ? null : Resources.Load<Texture2D>(hintLinesTexture);
        if (tabletBase)
        {
            tabletFace = new Texture2D(tabletBase.width, tabletBase.height, TextureFormat.RGBA32, true) { name = "Q1 Hint Tablet Face (carved)", wrapMode = TextureWrapMode.Clamp };
            ComposeTablet();
        }
        Texture2D face = tabletFace && tabletLines ? tabletFace : tabletBase;
        const float faceW = slabW - .1f, faceH = slabH - .12f;
        float faceY = plinthH + slabH * .5f;
        if (face)
        {
            var faceMat = new Material(shader) { name = "Q1 Hint Tablet Face" };
            faceMat.SetTexture("_BaseMap", face); faceMat.SetTexture("_MainTex", face);
            faceMat.SetColor("_BaseColor", Color.white); faceMat.SetColor("_Color", Color.white);
            faceMat.SetFloat("_Smoothness", .1f); faceMat.SetFloat("_Glossiness", .1f);
            // Quads face -Z; turn it so the carving looks out of the tablet's front (+Z).
            Part(PrimitiveType.Quad, root, "Carved hint", new Vector3(0f, faceY, slabD * .5f + .004f), new Vector3(0f, 180f, 0f), new Vector3(faceW, faceH, 1f), faceMat, false);
            root.gameObject.AddComponent<ForestTemple.ForestZoneSign>().Setup(face, "비석", 2.6f * Mathf.Max(1f, hintTabletScale), "비석 보기", ForestTemple.ForestZoneSign.PanelStyle.Stone);
        }
        else Debug.LogWarning($"{name}: hint tablet texture Resources/{hintTabletTexture} not found; the tablet is blank.", this);

        // Gem sockets, matching the circles carved at the bottom of the texture (1024x1500, centres 190px apart at y=1250).
        var gemMat = new Material(shader) { name = "Q1 Hint Tablet Gem" };
        gemMat.EnableKeyword("_EMISSION");
        gemMat.SetFloat("_Smoothness", .8f); gemMat.SetFloat("_Glossiness", .8f);
        tabletGems = new Renderer[order.Length];
        for (int s = 0; s < order.Length; s++)
        {
            float u = (512f + (s - (order.Length - 1) * .5f) * 190f) / 1024f, v = 1250f / 1500f;
            var local = new Vector3(-(u - .5f) * faceW, faceY + (.5f - v) * faceH, slabD * .5f + .02f); // quad is turned 180 degrees, so texture +u is local -x
            Part(PrimitiveType.Cylinder, root, "Gem setting", local - new Vector3(0f, 0f, .012f), new Vector3(90f, 0f, 0f), new Vector3(.15f, .012f, .15f), bronze, false);
            tabletGems[s] = Part(PrimitiveType.Sphere, root, "Order gem " + (s + 1), local, Vector3.zero, new Vector3(.12f, .12f, .07f), gemMat, false);
        }
    }

    // A wrong colour: tell the players where the order is written.
    private void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || Time.time > wrongFlashUntil + 1.6f || !IsSpawned) return;
        var me = MouseNetworkSession.LocalPlayer;
        if (!me || (me.transform.position - zoneCenter).sqrMagnitude > 30f * 30f) return;
        if (MouseSceneTransition.IsTransitioning || MouseRoomMenuView.CapturesGameplayInput) return;
        wrongStyle ??= new GUIStyle { font = MouseUiFont.Shared, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, fontSize = 22 };
        float fade = Mathf.Clamp01((wrongFlashUntil + 1.6f - Time.time) / .5f);
        var r = new Rect(0f, Screen.height * .2f, Screen.width, 34f);
        string text = "순서가 틀렸어요! 비석에 새겨진 글귀 순서대로 꽃을 깨우세요";
        wrongStyle.normal.textColor = new Color(0f, 0f, 0f, .7f * fade);
        GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), text, wrongStyle);
        wrongStyle.normal.textColor = new Color(1f, .55f, .45f, fade);
        GUI.Label(r, text, wrongStyle);
    }

    private static Renderer Part(PrimitiveType type, Transform parent, string partName, Vector3 localPosition, Vector3 euler, Vector3 scale, Material material, bool keepCollider)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = partName;
        if (!keepCollider && go.TryGetComponent<Collider>(out var collider)) Destroy(collider);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.transform.localRotation = Quaternion.Euler(euler);
        go.transform.localScale = scale;
        var renderer = go.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        return renderer;
    }

    private void UpdateTabletGems(bool wrongFlash)
    {
        if (tabletGems == null) return;
        float blink = Mathf.Sin(Time.time * 18f) > 0f ? 1f : .15f;
        Color dark = new Color(.24f, .22f, .19f);
        for (int s = 0; s < tabletGems.Length; s++)
        {
            int channel = order[s];
            bool solved = (completed.Value & (1 << channel)) != 0;
            bool open = IsSpawned && openFlower.Value == channel && currentHits.Value >= hammerHitsToOpen && Now < openUntil.Value;
            Color c = channels[channel].color;
            if (wrongFlash) SetColor(tabletGems[s], new Color(1f, .08f, .05f), new Color(1f, .08f, .05f) * (activeGlow * blink));
            else if (solved) SetColor(tabletGems[s], c, c * activeGlow);
            else if (open) SetColor(tabletGems[s], Color.Lerp(dark, c, .5f), c * (.6f + .4f * Mathf.Sin(Time.time * 5f)));
            else SetColor(tabletGems[s], dark, Color.black);
        }
    }

    private void OnDrawGizmosSelected()
    {
        if (!buildHintTablet) return;
        Gizmos.color = new Color(1f, .85f, .3f, .9f);
        Gizmos.matrix = Matrix4x4.TRS(hintTabletPosition, Quaternion.Euler(0f, hintTabletYaw, 0f), Vector3.one * hintTabletScale);
        Gizmos.DrawWireCube(new Vector3(0f, 1.1f, 0f), new Vector3(1.6f, 2.2f, .75f));
        Gizmos.DrawLine(new Vector3(0f, 1f, 0f), new Vector3(0f, 1f, 1.2f)); // carved face direction
        Gizmos.matrix = Matrix4x4.identity;
    }

    private void TintOriginal(Renderer[] renderers, float brightness, Color emission)
    {
        if (renderers == null) return;
        foreach (var renderer in renderers)
        {
            if (!renderer) continue;
            var materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                var material = materials[i];
                Color original = material && material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor") : Color.white;
                block.Clear(); block.SetColor("_BaseColor", original * brightness); block.SetColor("_EmissionColor", emission); renderer.SetPropertyBlock(block, i);
            }
        }
    }
    private void SetColor(Renderer renderer, Color color, Color emission)
    {
        if (!renderer) return;
        block.Clear(); block.SetColor("_BaseColor", color); block.SetColor("_EmissionColor", emission); renderer.SetPropertyBlock(block);
    }
    [ContextMenu("Debug/Reset puzzle on host")]
    private void ResetOnHost()
    {
        if (!IsSpawned || !IsServer) return;
        completed.Value = 0; nextPadHit = 0; CloseWindow();
    }
}
