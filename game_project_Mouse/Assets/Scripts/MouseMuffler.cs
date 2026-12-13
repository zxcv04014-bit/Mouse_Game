using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The knitted muffler (Resources/MufflerModel) a player wears instead of the thin scarf. MouseScarf attaches it to
/// the neck bone (also in Prefab Mode, as an unsaved preview, so its size and position can be fitted there: the
/// settings live on MouseScarf). Its two ends are rigged bone chains: they stream out behind the mouse when it runs
/// and droop and sway when it stands still. Each client animates every mouse from its own movement, so nothing is
/// sent over the network. Tinted with the player's scarf colour (the knit texture is greyscale).
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
public class MouseMuffler : MonoBehaviour
{
    private const string NeckBone = "spine.005";
    // Collar ring measured in spine.005 space (the player mesh is not readable at runtime).
    private static readonly Vector3 RingCenter = new Vector3(0f, -0.000124f, 0.000038f);
    private const float RingRadius = 0.0024f;
    private const float ModelHoleRadius = 0.182f;  // inner radius of the model's loop, model units
    private const float Fit = 0.8f;                 // loop hole vs. neck at size 1

    [SerializeField] private float droop = 0.5f;           // how far the ends fall when standing still
    [SerializeField] private float flutter = 7f;           // degrees
    [SerializeField] private float runSpeed = 4.5f;
    [SerializeField] private float behind = 0.85f;         // ends stay this far behind the neck (× neck radius)
    [SerializeField] private float spread = 1.0f;          // and this close to the spine sideways

    private MouseScarf scarf;
    private Renderer collar;
    private Transform bone, root, model;
    private Renderer[] renderers;
    private Material material;
    private readonly List<Transform[]> chains = new List<Transform[]>();
    private readonly List<Quaternion[]> restRotations = new List<Quaternion[]>();
    private Vector3 lastPosition;
    private float lastYaw, run, turn, phase;
    private int settingsHash;
    private bool ready;

    public static MouseMuffler Attach(MouseScarf scarf)
    {
        var collar = scarf.GetComponent<Renderer>();
        Transform neck = null;
        if (collar is SkinnedMeshRenderer skinned)
            foreach (var b in skinned.bones) if (b && b.name == NeckBone) { neck = b; break; }
        if (!neck || !Resources.Load<GameObject>("MufflerModel")) return null;

        // An edit-mode preview survives script reloads (MouseScarf forgets it): drop it before making a new one.
        for (int i = neck.childCount - 1; i >= 0; i--)
        {
            var old = neck.GetChild(i).GetComponent<MouseMuffler>();
            if (old) Kill(old.gameObject);
        }
        var holder = new GameObject("Muffler");
        if (!Application.isPlaying) holder.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;
        holder.transform.SetParent(neck, false);
        var muffler = holder.AddComponent<MouseMuffler>();
        muffler.scarf = scarf;
        muffler.collar = collar;
        muffler.bone = neck;
        var body = scarf.GetComponentInParent<Rigidbody>();
        muffler.root = body ? body.transform : scarf.transform.root;
        muffler.Build();
        return muffler;
    }

    public void Remove()
    {
        if (collar) collar.forceRenderingOff = false;
        Kill(gameObject);
    }

    private static void Kill(Object o)
    {
        if (!o) return;
        if (Application.isPlaying) { Destroy(o); return; }
#if UNITY_EDITOR
        // Edit mode: this can run while the hierarchy is being disabled, where an immediate destroy is refused.
        UnityEditor.EditorApplication.delayCall += () => { if (o) DestroyImmediate(o); };
#endif
    }

    private int Hash()
    {
        return scarf.MufflerSize.GetHashCode() ^ (scarf.MufflerOffset.GetHashCode() * 7)
            ^ (scarf.MufflerRotation.GetHashCode() * 13) ^ (scarf.MufflerTailLength.GetHashCode() * 23);
    }

    private void Build()
    {
        if (model)
        {
            if (Application.isPlaying) Destroy(model.gameObject); else DestroyImmediate(model.gameObject);
        }
        chains.Clear();
        restRotations.Clear();
        ready = false;
        var prefab = Resources.Load<GameObject>("MufflerModel");
        if (!prefab || !bone || !scarf) return;

        model = Instantiate(prefab, transform).transform;
        model.name = "Muffler Model";
        if (!Application.isPlaying)
            foreach (var t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = hideFlags;
        renderers = model.GetComponentsInChildren<Renderer>();
        if (!material)
        {
            var knit = Resources.Load<Texture2D>("MufflerModel_Knit");
            material = new Material(collar.sharedMaterial) { name = "Muffler (runtime)", hideFlags = HideFlags.DontSave };
            if (knit) { material.SetTexture("_BaseMap", knit); material.SetTexture("_MainTex", knit); }
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.08f);
        }
        foreach (var r in renderers)
        {
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            if (r is SkinnedMeshRenderer s) s.updateWhenOffscreen = true;
        }

        foreach (var side in new[] { "L", "R" })
        {
            var list = new List<Transform>();
            for (int i = 1; ; i++)
            {
                var t = Find(model, "Muffler_" + side + i);
                if (!t) break;
                list.Add(t);
            }
            if (list.Count == 0) continue;
            var end = list[list.Count - 1].childCount > 0 ? list[list.Count - 1].GetChild(0) : null;
            if (end) list.Add(end);
            chains.Add(list.ToArray());
        }
        Place();
        float tailLength = scarf.MufflerTailLength;
        foreach (var c in chains)
        {
            // Pull every joint after the first toward its parent: shorter ends, same width.
            for (int i = 1; i < c.Length; i++) c[i].localPosition *= tailLength;
            var rest = new Quaternion[c.Length];
            for (int i = 0; i < c.Length; i++) rest[i] = c[i].localRotation;
            restRotations.Add(rest);
        }
        collar.forceRenderingOff = true;
        lastPosition = root.position;
        lastYaw = root.eulerAngles.y;
        settingsHash = Hash();
        ready = true;
    }

    private void Place()
    {
        // Model frame from two marker bones exported with the rig: one up the loop's axis, one toward the ends.
        model.localPosition = Vector3.zero;
        model.localRotation = Quaternion.identity;
        model.localScale = Vector3.one;
        Vector3 up = Marker("Muffler_Up", model.up);
        Vector3 back = Vector3.ProjectOnPlane(Marker("Muffler_Back", -model.forward), up).normalized;
        Quaternion modelFrame = Quaternion.LookRotation(back, up);

        Vector3 neckUp = bone.TransformDirection(Vector3.up).normalized;
        Vector3 neckBack = Vector3.ProjectOnPlane(-root.forward, neckUp).normalized;
        Quaternion neckFrame = Quaternion.LookRotation(neckBack, neckUp);
        // Tilt in the mouse's own terms (X nods toward the face, Y turns, Z leans), applied around the neck.
        Vector3 e = scarf.MufflerRotation;
        Quaternion tilt = Quaternion.Euler(-e.x, e.y, -e.z);
        model.rotation = neckFrame * tilt * Quaternion.Inverse(modelFrame) * model.rotation;

        float boneScale = bone.lossyScale.x;
        float neck = RingRadius * boneScale;
        float scale = neck * Fit * scarf.MufflerSize / ModelHoleRadius;
        model.localScale = Vector3.one * (scale / boneScale);
        Vector3 o = scarf.MufflerOffset;
        Vector3 face = -neckBack, right = Vector3.Cross(neckUp, face);
        model.position = bone.TransformPoint(RingCenter) + right * o.x + neckUp * o.y + face * o.z;
    }

    private Vector3 Marker(string name, Vector3 fallback)
    {
        var t = Find(model, name);
        return t && t.childCount > 0 ? (t.GetChild(0).position - t.position).normalized : fallback;
    }

    private static Transform Find(Transform t, string name)
    {
        if (t.name == name) return t;
        foreach (Transform c in t) { var f = Find(c, name); if (f) return f; }
        return null;
    }

    private void LateUpdate()
    {
        if (!scarf || !bone) { Kill(gameObject); return; }
        if (Hash() != settingsHash) Build();
        if (!ready) return;
        bool show = collar.enabled && collar.gameObject.activeInHierarchy;
        foreach (var r in renderers) r.enabled = show;
        if (scarf) material.SetColor("_BaseColor", scarf.CurrentTint);
        if (!show) return;

        float dt = Application.isPlaying ? Mathf.Max(Time.deltaTime, 0.0001f) : 1f / 60f;
        Vector3 v = (root.position - lastPosition) / dt;
        lastPosition = root.position;
        if (v.sqrMagnitude > 400f) v = Vector3.zero;  // teleport
        float yaw = root.eulerAngles.y;
        float yawRate = Mathf.DeltaAngle(lastYaw, yaw) / dt;
        lastYaw = yaw;
        float planar = new Vector3(v.x, 0f, v.z).magnitude;
        run = Mathf.MoveTowards(run, Mathf.Clamp01(planar / runSpeed), dt * (planar > run * runSpeed ? 3f : 1.4f));
        turn = Mathf.Lerp(turn, Mathf.Clamp(yawRate * 0.08f, -30f, 30f), 1f - Mathf.Exp(-6f * dt));
        phase += dt * (2.2f + 6f * run);

        for (int ci = 0; ci < chains.Count; ci++)
        {
            var c = chains[ci];
            var rest = restRotations[ci];
            for (int i = 0; i < c.Length; i++) c[i].localRotation = rest[i];
            for (int i = 0; i < c.Length - 1; i++)
            {
                Vector3 dir = (c[i + 1].position - c[i].position).normalized;
                if (dir.sqrMagnitude < 0.5f) continue;
                // Standing still the ends fall toward the floor; running they hold the windswept rest pose.
                float fall = droop * (1f - run) * (0.55f + 0.15f * i);
                Vector3 target = Vector3.Slerp(dir, Vector3.down, Mathf.Clamp01(fall));
                // Vertical speed: lifted when falling, dragged down when jumping.
                target = Vector3.Slerp(target, -v.normalized, Mathf.Clamp01(Mathf.Abs(v.y) * 0.04f));
                Quaternion q = Quaternion.FromToRotation(dir, target);
                // Lag when turning, then flutter.
                q = Quaternion.AngleAxis(-turn * (i == 0 ? 1f : 0.35f), Vector3.up) * q;
                Vector3 side = Vector3.Cross(target, Vector3.up);
                if (side.sqrMagnitude < 0.001f) side = root.right;
                float wave = Mathf.Sin(phase - i * 0.9f + ci * 1.7f) * flutter * (0.25f + 0.75f * run) * (0.4f + 0.3f * i);
                q = Quaternion.AngleAxis(wave, side.normalized) * Quaternion.AngleAxis(wave * 0.6f, target) * q;
                c[i].rotation = q * c[i].rotation;
            }
            // Hang behind the back, not over the arms: keep every joint behind the shoulders and near the spine.
            Vector3 neck = bone.TransformPoint(RingCenter);
            float r = RingRadius * bone.lossyScale.x;
            Vector3 fwd = Vector3.ProjectOnPlane(root.forward, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            for (int i = 1; i < c.Length; i++)
            {
                Vector3 off = c[i].position - neck;
                float f = Vector3.Dot(off, fwd), x = Vector3.Dot(off, right);
                float maxF = -r * behind, maxX = r * spread;
                if (f <= maxF && Mathf.Abs(x) <= maxX) continue;
                Vector3 want = c[i].position - fwd * Mathf.Max(0f, f - maxF) - right * (x - Mathf.Clamp(x, -maxX, maxX));
                Vector3 a = c[i].position - c[i - 1].position;
                Vector3 b = (want - c[i - 1].position).normalized * a.magnitude;
                c[i - 1].rotation = Quaternion.FromToRotation(a, b) * c[i - 1].rotation;
            }
            // Never through the floor.
            float floor = root.position.y + 0.03f;
            for (int i = 1; i < c.Length; i++)
                if (c[i].position.y < floor)
                {
                    Vector3 a = c[i].position - c[i - 1].position;
                    Vector3 b = a; b.y += floor - c[i].position.y;
                    c[i - 1].rotation = Quaternion.FromToRotation(a, b.normalized * a.magnitude) * c[i - 1].rotation;
                }
        }
    }

    private void OnDestroy()
    {
        if (collar) collar.forceRenderingOff = false;
        if (material) Kill(material);
    }
}
