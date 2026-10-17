using UnityEngine;

// Runs after combat's torso/guard overlay, but never overrides locomotion or guard.
[DefaultExecutionOrder(-150), DisallowMultipleComponent]
public sealed class MouseAttackFootPlant : MonoBehaviour
{
    [SerializeField] private bool plantStationaryAttacks = true;
    [SerializeField, Range(0f,1f)] private float plantStrength = 1f;
    [Tooltip("Keep baked attack steps and pivots; correct only ankle penetration instead of locking both feet to Idle.")]
    [SerializeField] private bool followAuthoredFootsteps = true;
    private Animator animator;
    private NetworkMousePlayer player;
    private int upperLayer = -1, fullLayer = -1;
    private readonly Transform[] bones = new Transform[8];
    private readonly Quaternion[] animated = new Quaternion[8];
    private readonly Vector3[] anchors = new Vector3[2];
    private readonly Quaternion[] anchorRotations = new Quaternion[2];
    private readonly Quaternion[] toeRotations = new Quaternion[2];
    private readonly Vector3[] poles = new Vector3[2];
    private bool ready, applied;

    private void Awake()
    {
        animator = GetComponentInChildren<Animator>();
        player = GetComponent<NetworkMousePlayer>();
        string[] names = { "thigh.L", "shin.L", "foot.L", "toe.L", "thigh.R", "shin.R", "foot.R", "toe.R" };
        foreach (var bone in GetComponentsInChildren<Transform>(true))
            for (int i = 0; i < names.Length; i++) if (bone.name == names[i]) bones[i] = bone;
        if (animator)
        {
            upperLayer = animator.GetLayerIndex("Sword Attack");
            fullLayer = animator.GetLayerIndex("Sword Attack Full Body");
        }
    }

    private void Restore()
    {
        if (!applied) return;
        for (int i = 0; i < bones.Length; i++) if (bones[i]) bones[i].localRotation = animated[i];
        applied = false;
    }

    private void Update() => Restore();
    private void OnDisable() => Restore();

    private void LateUpdate()
    {
        if (!plantStationaryAttacks || plantStrength <= 0f || !animator || !player
            || player.IsBlocking || upperLayer < 0 || fullLayer < 0) return;
        for (int i = 0; i < bones.Length; i++) if (!bones[i]) return;
        if (!animator.GetBool("IsGrounded") || animator.GetBool("IsWalking") || animator.GetBool("IsRunning")) return;
        if (animator.GetLayerWeight(upperLayer) <= .001f)
        {
            for (int leg = 0; leg < 2; leg++)
            {
                int i = leg * 4;
                anchors[leg] = transform.InverseTransformPoint(bones[i+2].position);
                anchorRotations[leg] = Quaternion.Inverse(transform.rotation) * bones[i+2].rotation;
                toeRotations[leg] = bones[i+3].localRotation;
                Vector3 axis = bones[i+2].position - bones[i].position;
                Vector3 pole = Vector3.ProjectOnPlane(bones[i+1].position - bones[i].position, axis);
                poles[leg] = transform.InverseTransformDirection(pole.sqrMagnitude > .000001f ? pole.normalized : transform.forward);
            }
            ready = true;
            return;
        }
        if (!player.HasWeapon || !ready || animator.GetLayerWeight(fullLayer) <= .001f) return;
        for (int i = 0; i < bones.Length; i++) animated[i] = bones[i].localRotation;
        applied = true;
        for (int leg = 0; leg < 2; leg++)
        {
            int i = leg * 4;
            Vector3 target = Vector3.Lerp(bones[i+2].position, transform.TransformPoint(anchors[leg]), plantStrength);
            Quaternion rotation = Quaternion.Slerp(bones[i+2].rotation, transform.rotation * anchorRotations[leg], plantStrength);
            if (followAuthoredFootsteps)
            {
                target = bones[i+2].position;
                target.y = Mathf.Max(target.y, transform.TransformPoint(anchors[leg]).y);
                rotation = bones[i+2].rotation;
            }
            Solve(bones[i], bones[i+1], bones[i+2], target, rotation, transform.TransformDirection(poles[leg]));
            if (!followAuthoredFootsteps) bones[i+3].localRotation = Quaternion.Slerp(bones[i+3].localRotation, toeRotations[leg], plantStrength);
        }
    }

    private static void Solve(Transform thigh, Transform shin, Transform foot, Vector3 target, Quaternion rotation, Vector3 pole)
    {
        Vector3 hip = thigh.position;
        float a = Vector3.Distance(hip, shin.position), b = Vector3.Distance(shin.position, foot.position);
        Vector3 offset = target - hip;
        if (a < .00001f || b < .00001f || offset.sqrMagnitude < .00000001f) return;
        float distance = Mathf.Clamp(offset.magnitude, Mathf.Abs(a-b)+.00001f, (a+b)*.99999f);
        Vector3 aim = offset.normalized;
        Vector3 bend = Vector3.ProjectOnPlane(pole, aim);
        if (bend.sqrMagnitude < .000001f) bend = Vector3.ProjectOnPlane(Vector3.forward, aim);
        bend.Normalize();
        float along = (a*a-b*b+distance*distance)/(2f*distance);
        Vector3 knee = hip+aim*along+bend*Mathf.Sqrt(Mathf.Max(0f,a*a-along*along));
        thigh.rotation = Quaternion.FromToRotation(shin.position-hip,knee-hip)*thigh.rotation;
        shin.rotation = Quaternion.FromToRotation(foot.position-shin.position,hip+aim*distance-shin.position)*shin.rotation;
        foot.rotation = rotation;
    }
}
