using System;
using Unity.Netcode;
using UnityEngine;

// Scene-owned puzzle. Hammer contacts and arrow collisions are already evaluated on the server.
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
    [SerializeField, Tooltip("Enable to require yellow, blue, red, purple. Disabled for the introductory relay.")]
    private bool requireColorOrder;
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

    private readonly NetworkVariable<int> completed = new NetworkVariable<int>();
    private readonly NetworkVariable<int> openFlower = new NetworkVariable<int>(-1);
    private readonly NetworkVariable<double> openUntil = new NetworkVariable<double>();
    private readonly NetworkVariable<int> currentHits = new NetworkVariable<int>();
    private readonly NetworkVariable<ulong> openedBy = new NetworkVariable<ulong>();
    [SerializeField] private ForestFlowerBee[] flowerBees;
    [SerializeField, Range(0, 3)] private int beesPerBloom = 3;
    private double nextPadHit;
    private float[] bloom;
    private float doorProgress;
    private Quaternion leftClosed, rightClosed;
    private Quaternion[][] petalClosed;
    private MaterialPropertyBlock block;
    private double Now => NetworkManager ? NetworkManager.ServerTime.Time : Time.timeAsDouble;
    public int CompletedMask => completed.Value;
    public int OpenFlowerIndex => openFlower.Value;
    public bool IsComplete => channels.Length > 0 && completed.Value == (1 << channels.Length) - 1;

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
        if (leftDoor) leftClosed = leftDoor.localRotation;
        if (rightDoor) rightClosed = rightDoor.localRotation;
    }

    public bool TryHammer(int index, NetworkMousePlayer player)
    {
        if (!IsSpawned || !IsServer || !player || !player.IsSpawned || !player.IsAlive || !player.HasHammer
            || index < 0 || index >= channels.Length || IsComplete || Now < nextPadHit
            || (completed.Value & (1 << index)) != 0) return false;
        if (!channels[index].pad || Vector3.Distance(player.transform.position, channels[index].pad.transform.position) > maximumHammerDistance) return false;
        if (requireColorOrder && index != NextColor()) return false;
        nextPadHit = Now + padHitCooldown;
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
        for (int i = 0; i < channels.Length; i++) if ((completed.Value & (1 << i)) == 0) return i;
        return -1;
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
            if (channel.padPlunger)
                channel.padPlunger.localPosition = Vector3.Lerp(channel.padPlunger.localPosition, channel.padRest + Vector3.down * (active || solved ? padPressDepth : 0), 1f - Mathf.Exp(-Time.deltaTime * 16f));
            TintOriginal(channel.padRenderers, active || solved ? 1f : .7f, channel.color * (active ? pulse : solved ? .35f : 0f));
            TintOriginal(channel.flowerRenderers, Mathf.Lerp(.5f, 1f, bloom[i]), Color.black);
            for (int k = 0; k < petalClosed[i].Length; k++)
                channel.petalPivots[k].localRotation = petalClosed[i][k] * Quaternion.Euler(closedPetalAngle * (1f - bloom[i]), 0f, 0f);
            SetColor(channel.centerRenderer, Color.Lerp(new Color(.16f, .18f, .12f), Color.white, bloom[i]), channel.color * (active ? activeGlow * pulse : solved ? .7f : 0f));
            SetColor(channel.indicator, solved ? channel.color : new Color(.1f, .11f, .09f), solved ? channel.color * activeGlow : active ? channel.color * pulse : Color.black);
        }
        doorProgress = Mathf.MoveTowards(doorProgress, IsComplete ? 1f : 0f, Time.deltaTime / Mathf.Max(.1f, doorOpenSeconds));
        float smooth = Mathf.SmoothStep(0f, 1f, doorProgress);
        if (leftDoor) leftDoor.localRotation = leftClosed * Quaternion.Euler(0f, -doorOpenAngle * smooth, 0f);
        if (rightDoor) rightDoor.localRotation = rightClosed * Quaternion.Euler(0f, doorOpenAngle * smooth, 0f);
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
