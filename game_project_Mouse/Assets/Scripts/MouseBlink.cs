using System;
using UnityEngine;

/// <summary>Cosmetic eyelids skinned to the existing mouse rig; independent of locomotion.</summary>
[ExecuteAlways, DisallowMultipleComponent, DefaultExecutionOrder(1000)]
public sealed class MouseBlink : MonoBehaviour
{
    public SkinnedMeshRenderer target;
    public Mesh eyelidMesh;
    public SkinnedMeshRenderer[] importedEyelids = new SkinnedMeshRenderer[0];
    public Material skinMaterial;
    public Material creaseMaterial;
    public bool automaticBlink = true;
    [Range(0f, 1f)] public float closedAmount;
    [Min(.1f)] public float minimumInterval = 2.5f;
    [Min(.1f)] public float maximumInterval = 5.5f;
    [Min(.05f)] public float blinkDuration = .22f;
    public AnimationCurve blinkProfile = new AnimationCurve(
        new Keyframe(0, 0), new Keyframe(.32f, 1),
        new Keyframe(.46f, 1), new Keyframe(1, 0));

    private SkinnedMeshRenderer eyelids;
    private MeshRenderer eyelidView;
    private Mesh bakedEyelids;
    private System.Random random;
    private float wait, elapsed, applied = -1;
    private bool blinking;
    public SkinnedMeshRenderer Eyelids => eyelids;
    private Mesh assignedMesh;
    private Transform assignedRoot;
    private int assignedBoneCount;

    private void OnEnable()
    {
        random = new System.Random(GetInstanceID());
        blinking = false;
        ScheduleNext();
        Apply();
    }

    private void OnValidate()
    {
        minimumInterval = Mathf.Max(.1f, minimumInterval);
        maximumInterval = Mathf.Max(minimumInterval, maximumInterval);
        blinkDuration = Mathf.Max(.05f, blinkDuration);
        applied = -1;
    }

    private void LateUpdate()
    {
        if (Application.isPlaying)
        {
            if (blinking)
            {
                elapsed += Time.deltaTime;
                float phase = Mathf.Clamp01(elapsed / blinkDuration);
                closedAmount = blinkProfile != null ? Mathf.Clamp01(blinkProfile.Evaluate(phase)) : Mathf.Sin(phase * Mathf.PI);
                if (phase >= 1f)
                {
                    blinking = false;
                    closedAmount = 0;
                    ScheduleNext();
                }
            }
            else if (automaticBlink)
            {
                closedAmount = 0;
                wait -= Time.deltaTime;
                if (wait <= 0) BlinkNow();
            }
        }
        Apply();
    }

    public void BlinkNow()
    {
        if (!isActiveAndEnabled) return;
        elapsed = 0;
        blinking = true;
    }

    private void ScheduleNext()
    {
        if (random == null) random = new System.Random(GetInstanceID());
        wait = Mathf.Lerp(minimumInterval, Mathf.Max(minimumInterval, maximumInterval), (float)random.NextDouble());
    }

    // The eyelid child is transient. Prefabs/scenes store only this component and asset references.
    public void Apply()
    {
        if (importedEyelids != null && importedEyelids.Length > 0)
        {
            float value = Mathf.Clamp01(closedAmount);
            foreach (var renderer in importedEyelids)
            {
                if (!renderer || !renderer.sharedMesh) continue;
                int shape = renderer.sharedMesh.GetBlendShapeIndex("Blink");
                if (shape >= 0) renderer.SetBlendShapeWeight(shape, value * 100f);
                renderer.enabled = (!target || target.enabled) && value > .01f;
            }
            return;
        }
        if (!target) target = GetComponent<SkinnedMeshRenderer>();
        if (!target || !eyelidMesh || !skinMaterial || !creaseMaterial) return;
        if (!eyelids)
        {
            var child = new GameObject("__MouseEyelids");
            child.hideFlags = HideFlags.HideAndDontSave;
            child.layer = gameObject.layer;
            child.transform.SetParent(target.transform.parent, false);
            child.transform.localPosition = target.transform.localPosition;
            child.transform.localRotation = target.transform.localRotation;
            child.transform.localScale = target.transform.localScale;
            eyelids = child.AddComponent<SkinnedMeshRenderer>();
            eyelids.sharedMaterials = new[] { skinMaterial, creaseMaterial };
            eyelids.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            eyelids.receiveShadows = true;
            eyelids.updateWhenOffscreen = target.updateWhenOffscreen;
            applied = -1;
        }
        if (assignedMesh != eyelidMesh)
        {
            eyelids.sharedMesh = eyelidMesh;
            assignedMesh = eyelidMesh;
            applied = -1;
        }
        if (assignedRoot != target.rootBone || assignedBoneCount == 0)
        {
            var bones = target.bones;
            eyelids.bones = bones;
            eyelids.rootBone = target.rootBone;
            eyelids.localBounds = target.localBounds;
            assignedRoot = target.rootBone;
            assignedBoneCount = bones.Length;
        }
        eyelids.transform.localPosition = target.transform.localPosition;
        eyelids.transform.localRotation = target.transform.localRotation;
        eyelids.transform.localScale = target.transform.localScale;
        eyelids.enabled = target.enabled;
        // Keep this tiny deformer off the GPU render path. CPU baking also makes
        // editor previews agree with the imported rig's non-unit renderer scale.
        eyelids.forceRenderingOff = true;
        if (!eyelidView)
        {
            var view = new GameObject("__MouseEyelidsView");
            view.hideFlags = HideFlags.HideAndDontSave;
            view.layer = gameObject.layer;
            view.transform.SetParent(target.transform.root, false);
            bakedEyelids = new Mesh { name = "MouseEyelids_Posed", hideFlags = HideFlags.HideAndDontSave };
            bakedEyelids.MarkDynamic();
            view.AddComponent<MeshFilter>().sharedMesh = bakedEyelids;
            eyelidView = view.AddComponent<MeshRenderer>();
            eyelidView.sharedMaterials = new[] { skinMaterial, creaseMaterial };
            eyelidView.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        float amount = Mathf.Clamp01(closedAmount);
        if (!Mathf.Approximately(applied, amount))
        {
            int index = eyelidMesh.GetBlendShapeIndex("Blink");
            if (index >= 0) eyelids.SetBlendShapeWeight(index, amount * 100f);
            applied = amount;
        }
        // At rest the cover is fully inside the eyeball; no bake or draw is needed.
        eyelidView.enabled = target.enabled && amount > .01f;
        if (eyelidView.enabled)
        {
            eyelids.BakeMesh(bakedEyelids, false);
            eyelidView.transform.SetPositionAndRotation(target.transform.position, target.transform.rotation);
            var parentScale = eyelidView.transform.parent.lossyScale;
            eyelidView.transform.localScale = new Vector3(1f / parentScale.x, 1f / parentScale.y, 1f / parentScale.z);
        }
    }

    private static void ReleaseTransient(UnityEngine.Object obj)
    {
        if (!obj) return;
        if (Application.isPlaying) Destroy(obj);
#if UNITY_EDITOR
        else UnityEditor.EditorApplication.delayCall += () => { if (obj) DestroyImmediate(obj); };
#else
        else Destroy(obj);
#endif
    }

    private void OnDisable()
    {
        // Destroying a child synchronously from a parent's deactivation callback
        // is rejected by Unity. Hide immediately and release after that callback.
        if (eyelids)
        {
            eyelids.enabled = false;
            ReleaseTransient(eyelids.gameObject);
        }
        if (eyelidView)
        {
            eyelidView.enabled = false;
            ReleaseTransient(eyelidView.gameObject);
        }
        ReleaseTransient(bakedEyelids);
        eyelidView = null;
        bakedEyelids = null;
        eyelids = null;
        assignedMesh = null;
        assignedRoot = null;
        assignedBoneCount = 0;
        applied = -1;
    }
}
