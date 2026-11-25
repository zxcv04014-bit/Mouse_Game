using Unity.Netcode;
using UnityEngine;

// Gaze bridge: a mouse caught in the statue's gaze turns to stone for a while.
// Stone mice cannot move, attack, block or shoot. A teammate's hammer frees them at once;
// otherwise they crack free after a few seconds and are sent back to the bridge's return point.
public sealed partial class NetworkMousePlayer
{
    private readonly NetworkVariable<bool> petrified = new NetworkVariable<bool>();
    private double petrifiedUntil;
    private Vector3 petrifyReturnPosition;
    private Quaternion petrifyReturnRotation;
    private bool petrifyHasReturn, petrifyShown;
    private Renderer[] petrifyRenderers;
    private Animator[] petrifyAnimators;
    private float[] petrifyAnimatorSpeeds;
    private Material[][] petrifyOriginalMaterials;
    private static Material stoneMaterial;

    public bool IsPetrified => IsSpawned && petrified.Value;
    // Server: a freshly freed mouse cannot be turned to stone again until this time.
    public double PetrifyImmuneUntil { get; private set; }

    // Server: turn this mouse to stone. Returns false if it already is, or cannot be.
    public bool ServerPetrify(float seconds, Vector3 returnPosition, Quaternion returnRotation)
    {
        if (!IsSpawned || !IsServer || petrified.Value || !IsAlive) return false;
        ResetComboOnServer(); SetChargePhase(HammerChargePhase.None); CancelSwingRpc();
        blocking = false;
        petrifiedUntil = NetworkManager.ServerTime.Time + Mathf.Max(.5f, seconds);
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

    private void UpdatePetrify()
    {
        if (IsServer && petrified.Value && (!IsAlive || NetworkManager.ServerTime.Time >= petrifiedUntil))
            ServerUnpetrify(IsAlive);
        bool show = petrified.Value;
        if (show == petrifyShown) return;
        petrifyShown = show;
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
