using Unity.Netcode;
using UnityEngine;

// Gaze bridge: a mouse caught in the statue's gaze turns to stone for a while.
// Stone mice cannot move, attack, block or shoot. A teammate's hammer frees them at once;
// otherwise they crack free after a few seconds and are sent back to the bridge's return point.
public sealed partial class NetworkMousePlayer
{
    private readonly NetworkVariable<bool> petrified = new NetworkVariable<bool>();
    private readonly NetworkVariable<double> petrifiedUntil = new NetworkVariable<double>();
    private readonly NetworkVariable<double> medusaBoundUntil = new NetworkVariable<double>();
    private bool IsMedusaBound => IsSpawned && gameObject.scene.name == "MedusaBossRoom" &&
        NetworkManager.ServerTime.Time < medusaBoundUntil.Value;

    public bool ServerApplyMedusaBind(float seconds)
    {
        if (!IsServer || !IsAlive || IsPetrified || IsMedusaBound || gameObject.scene.name != "MedusaBossRoom") return false;
        medusaBoundUntil.Value = NetworkManager.ServerTime.Time + seconds;
        return true;
    }

    public bool IsMedusaBoundNow => IsMedusaBound;

    // Server: a teammate broke Medusa's follow-up claw, so the hair lets go at once.
    public void ServerReleaseMedusaBind()
    {
        if (IsServer && IsMedusaBound) medusaBoundUntil.Value = 0;
    }

    // Medusa's hair drags a bound mouse in front of her. Transforms are owner-authoritative, so the owner moves itself
    // (MouseMovement reads the pull velocity, which keeps walls and the floor solid).
    private Vector3 medusaPullTarget;
    private float medusaPullUntil = -1f;

    public void ServerPullTowards(Vector3 target, float seconds)
    {
        if (IsServer) MedusaPullRpc(target, Mathf.Max(.05f, seconds));
    }

    [Rpc(SendTo.Owner)]
    private void MedusaPullRpc(Vector3 target, float seconds)
    {
        medusaPullTarget = target;
        medusaPullUntil = Time.time + seconds;
    }

    public bool TryGetMedusaPullVelocity(Vector3 from, out Vector3 velocity)
    {
        velocity = Vector3.zero;
        if (medusaPullUntil < 0f) return false;
        Vector3 delta = Vector3.ProjectOnPlane(medusaPullTarget - from, Vector3.up);
        float remaining = medusaPullUntil - Time.time;
        if (remaining <= 0f || delta.sqrMagnitude < .0225f || !IsAlive || IsPetrified)
        {
            medusaPullUntil = -1f;
            return false;
        }
        // Reach the spot right as the pull time runs out, but never faster than a hard yank.
        velocity = delta.normalized * Mathf.Min(delta.magnitude / Mathf.Max(Time.fixedDeltaTime, remaining), 16f);
        return true;
    }
    private Vector3 petrifyReturnPosition;
    private Quaternion petrifyReturnRotation;
    private bool petrifyHasReturn, petrifyShown;
    private Renderer[] petrifyRenderers;
    private Animator[] petrifyAnimators;
    private float[] petrifyAnimatorSpeeds;
    private Material[][] petrifyOriginalMaterials;
    private static Material stoneMaterial;
    [Header("Petrify sounds (every client)")]
    [SerializeField] private AudioClip petrifySound;
    [SerializeField] private AudioClip unpetrifySound;
    [SerializeField, Range(0f, 1f)] private float petrifySoundVolume = .85f;

    public bool IsPetrified => IsSpawned && petrified.Value;
    private readonly NetworkVariable<float> petrifyDuration = new NetworkVariable<float>();
    public float PetrifyRemainingFraction => petrifyDuration.Value > 0f
        ? Mathf.Clamp01(PetrifyRemainingSeconds / petrifyDuration.Value) : 0f;
    public float PetrifyRemainingSeconds => IsPetrified
        ? Mathf.Max(0f, (float)(petrifiedUntil.Value - NetworkManager.ServerTime.Time)) : 0f;
    // Server: a freshly freed mouse cannot be turned to stone again until this time.
    public double PetrifyImmuneUntil { get; private set; }

    // Server: turn this mouse to stone. Returns false if it already is, or cannot be.
    public bool ServerPetrify(float seconds, Vector3 returnPosition, Quaternion returnRotation)
    {
        if (!IsSpawned || !IsServer || petrified.Value || !IsAlive) return false;
        ResetComboOnServer(); SetChargePhase(HammerChargePhase.None); CancelSwingRpc();
        blocking = false;
        petrifyDuration.Value = Mathf.Max(.5f, seconds);
        petrifiedUntil.Value = NetworkManager.ServerTime.Time + petrifyDuration.Value;
        petrifyReturnPosition = returnPosition; petrifyReturnRotation = returnRotation; petrifyHasReturn = true;
        petrified.Value = true;
        return true;
    }

    // Server: free a stone mouse. sendBack moves it to the stored return point (used when nobody helped).
    public bool ServerUnpetrify(bool sendBack)
    {
        if (!IsSpawned || !IsServer || !petrified.Value) return false;
        petrified.Value = false;
        PetrifyImmuneUntil = NetworkManager.ServerTime.Time + 2.5;
        if (sendBack && petrifyHasReturn && TryGetComponent(out MouseOwnerNetworkTransform sync))
            sync.MoveToSceneSpawnRpc(petrifyReturnPosition, petrifyReturnRotation);
        petrifyHasReturn = false;
        return true;
    }

    public bool ServerPetrifyInPlace(float seconds)
    {
        if (!ServerPetrify(seconds, transform.position, transform.rotation)) return false;
        petrifyHasReturn = false;
        return true;
    }

    private bool CanRescueStoneMouse(NetworkMousePlayer target)
    {
        if (!target || target == this || !target.IsPetrified || IsPetrified || !IsAlive || HasWeapon ||
            gameObject.scene.name != "MedusaBossRoom") return false;
        Vector3 chest = transform.position + Vector3.up * .8f;
        Vector3 delta = target.transform.position + Vector3.up * .8f - chest;
        if (delta.sqrMagnitude > 1.75f * 1.75f || Vector3.Angle(transform.forward,
                Vector3.ProjectOnPlane(delta, Vector3.up)) > 70f) return false;
        foreach (var hit in Physics.RaycastAll(chest, delta.normalized, delta.magnitude, ~0, QueryTriggerInteraction.Ignore))
            if (!hit.collider.transform.IsChildOf(transform) && !hit.collider.transform.IsChildOf(target.transform))
                return false;
        return true;
    }

    private void TryGrabStoneMouse()
    {
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (mouse == null || !mouse.leftButton.wasPressedThisFrame || HasWeapon || gameObject.scene.name != "MedusaBossRoom")
            return;
        NetworkMousePlayer nearest = null;
        float best = float.PositiveInfinity;
        foreach (var obj in NetworkManager.SpawnManager.SpawnedObjectsList)
        {
            if (!obj.IsPlayerObject || !obj.TryGetComponent(out NetworkMousePlayer target) || !CanRescueStoneMouse(target)) continue;
            float distance = (target.transform.position - transform.position).sqrMagnitude;
            if (distance < best) { best = distance; nearest = target; }
        }
        if (nearest) GrabStoneMouseRpc(nearest.NetworkObject);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
    private void GrabStoneMouseRpc(NetworkObjectReference reference)
    {
        if (reference.TryGet(out var obj, NetworkManager) && obj.TryGetComponent(out NetworkMousePlayer target) &&
            CanRescueStoneMouse(target)) target.ServerUnpetrify(false);
    }

    private void UpdatePetrify()
    {
        if (IsServer && petrified.Value && (!IsAlive || NetworkManager.ServerTime.Time >= petrifiedUntil.Value))
            ServerUnpetrify(IsAlive);
        bool show = petrified.Value;
        if (show == petrifyShown) return;
        petrifyShown = show;
        GameSfx.PlayAt(show ? petrifySound : unpetrifySound, transform.position + Vector3.up * .6f, petrifySoundVolume,
            Random.Range(.94f, 1.06f), 2f, 30f);
        if (petrifyRenderers == null)
        {
            petrifyRenderers = GetComponentsInChildren<Renderer>(true);
            petrifyAnimators = GetComponentsInChildren<Animator>(true);
            petrifyAnimatorSpeeds = new float[petrifyAnimators.Length];
            petrifyOriginalMaterials = new Material[petrifyRenderers.Length][];
        }
        // Swap every model material for plain grey stone (restored when freed).
        if (show && !stoneMaterial)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader)
            {
                stoneMaterial = new Material(shader) { name = "Petrified Stone (runtime)" };
                stoneMaterial.SetColor("_BaseColor", new Color(.5f, .52f, .5f, 1f));
                stoneMaterial.SetFloat("_Smoothness", .08f);
            }
        }
        for (int i = 0; i < petrifyRenderers.Length; i++)
        {
            var r = petrifyRenderers[i];
            if (!r || r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
            if (show && stoneMaterial)
            {
                petrifyOriginalMaterials[i] = r.sharedMaterials;
                var stone = new Material[petrifyOriginalMaterials[i].Length];
                for (int k = 0; k < stone.Length; k++) stone[k] = stoneMaterial;
                r.sharedMaterials = stone;
            }
            else if (!show && petrifyOriginalMaterials[i] != null)
            {
                r.sharedMaterials = petrifyOriginalMaterials[i];
                petrifyOriginalMaterials[i] = null;
            }
        }
        for (int i = 0; i < petrifyAnimators.Length; i++)
        {
            var a = petrifyAnimators[i];
            if (!a) continue;
            if (show) { petrifyAnimatorSpeeds[i] = a.speed; a.speed = 0f; }
            else a.speed = petrifyAnimatorSpeeds[i] > 0f ? petrifyAnimatorSpeeds[i] : 1f;
        }
    }
}
