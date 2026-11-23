using System;
using System.Collections.Generic;
using UnityEngine;

// Shows the borrowed weapon on the mouse's back while the player is bare-handed (Q).
// Visibility comes only from NetworkMousePlayer's replicated state, so every client agrees.
// The holstered copies are plain meshes cloned from the hand-held visuals at start-up.
[DisallowMultipleComponent]
public sealed class MouseWeaponHolster : MonoBehaviour
{
    [Serializable]
    public sealed class Slot
    {
        [Tooltip("Hand-held visual to copy. Every MeshRenderer/SkinnedMeshRenderer under it is cloned.")]
        public Transform source;
        [Tooltip("Pose of the weapon on the back, relative to the back bone (meters, degrees).")]
        public Vector3 localPosition;
        public Vector3 localEuler;
        [NonSerialized] public GameObject instance;
    }

    [SerializeField] private NetworkMousePlayer player;
    [SerializeField, Tooltip("Bone the holstered weapons follow (upper spine).")]
    private Transform backBone;
    [SerializeField] private Slot sword = new Slot(), shield = new Slot(), hammer = new Slot(), bow = new Slot();

    private bool built;
    private int shownKind = -2;

    public Transform BackBone => backBone;
    public Slot Sword => sword;
    public Slot Shield => shield;
    public Slot Hammer => hammer;
    public Slot Bow => bow;

    private void Awake()
    {
        if (!player) player = GetComponent<NetworkMousePlayer>();
    }

    private void LateUpdate()
    {
        if (!player || !backBone) return;
        // -1 = nothing on the back; otherwise the weapon kind that is holstered.
        int kind = player.IsSpawned && player.IsAlive && player.HasUnlockedEquipment && !player.HasWeapon
            ? (int)player.WeaponKind : -1;
        if (kind == shownKind) return;
        shownKind = kind;
        if (!built) Build();
        Show(sword, kind == (int)MouseWeaponKind.SwordAndShield);
        Show(shield, kind == (int)MouseWeaponKind.SwordAndShield);
        Show(hammer, kind == (int)MouseWeaponKind.Hammer);
        Show(bow, kind == (int)MouseWeaponKind.Bow);
    }

    private void OnDisable()
    {
        shownKind = -2;
        foreach (var slot in Slots()) Show(slot, false);
    }

    private static void Show(Slot slot, bool visible)
    {
        if (slot.instance && slot.instance.activeSelf != visible) slot.instance.SetActive(visible);
    }

    private IEnumerable<Slot> Slots()
    {
        yield return sword; yield return shield; yield return hammer; yield return bow;
    }

    public void Build()
    {
        built = true;
        foreach (var slot in Slots())
        {
            if (slot.instance) Destroy(slot.instance);
            slot.instance = slot.source ? CreateCopy(slot.source, backBone, slot.localPosition, slot.localEuler) : null;
            if (slot.instance) slot.instance.SetActive(false);
        }
    }

    // Builds a static copy of a weapon visual. The copy's root matches the source root's
    // world scale, so it looks exactly like the hand-held weapon.
    public static GameObject CreateCopy(Transform source, Transform bone, Vector3 localPosition, Vector3 localEuler)
    {
        var root = new GameObject("Holstered " + source.name).transform;
        root.SetParent(bone, false);
        root.localPosition = Divide(localPosition, bone.lossyScale);
        root.localRotation = Quaternion.Euler(localEuler);
        root.localScale = Divide(source.lossyScale, bone.lossyScale);
        foreach (var renderer in source.GetComponentsInChildren<Renderer>(true))
        {
            Mesh mesh = null;
            if (renderer is MeshRenderer && renderer.TryGetComponent(out MeshFilter filter)) mesh = filter.sharedMesh;
            else if (renderer is SkinnedMeshRenderer skinned && skinned.sharedMesh) mesh = skinned.sharedMesh;
            if (!mesh) continue;
            var piece = new GameObject(renderer.name).transform;
            piece.SetParent(root, false);
            // Keep the piece's arrangement relative to the weapon root.
            Matrix4x4 relative = source.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            piece.localPosition = relative.GetColumn(3);
            piece.localRotation = relative.rotation;
            piece.localScale = relative.lossyScale;
            piece.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var copy = piece.gameObject.AddComponent<MeshRenderer>();
            copy.sharedMaterials = renderer.sharedMaterials;
            copy.shadowCastingMode = renderer.shadowCastingMode;
        }
        return root.gameObject;
    }

    private static Vector3 Divide(Vector3 a, Vector3 b) =>
        new Vector3(a.x / Mathf.Max(1e-6f, b.x), a.y / Mathf.Max(1e-6f, b.y), a.z / Mathf.Max(1e-6f, b.z));
}
