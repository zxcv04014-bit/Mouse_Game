using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Limit distant rendering only while this forest camera is active.
[DefaultExecutionOrder(-1000), DisallowMultipleComponent, RequireComponent(typeof(Camera))]
public sealed class ForestScenePerformance : MonoBehaviour
{
    [SerializeField, Min(40f)] private float viewDistance = 140f;
    [SerializeField, Range(.5f, 2f)] private float maximumLodBias = 1f;
    [SerializeField, Min(10f)] private float shadowDistance = 35f;
    [SerializeField, Range(1, 4)] private int shadowCascades = 2;

    private Camera forestCamera;
    private RenderPipelineAsset previousPipeline;
    private UniversalRenderPipelineAsset runtimePipeline;
    private float previousFarClip, previousLodBias, appliedLodBias;
    private bool applied;

    private void OnEnable()
    {
        if (!Application.isPlaying) return;
        forestCamera = GetComponent<Camera>();
        previousFarClip = forestCamera.farClipPlane;
        previousLodBias = QualitySettings.lodBias;
        previousPipeline = QualitySettings.renderPipeline;
        appliedLodBias = Mathf.Min(previousLodBias, maximumLodBias);
        forestCamera.farClipPlane = Mathf.Min(previousFarClip, viewDistance);
        QualitySettings.lodBias = appliedLodBias;
        applied = true;

        var source = (previousPipeline ? previousPipeline : GraphicsSettings.defaultRenderPipeline)
            as UniversalRenderPipelineAsset;
        if (!source) return;
        // A runtime copy avoids changing the lobby or the shared project asset.
        runtimePipeline = Instantiate(source);
        runtimePipeline.name = source.name + " (Forest runtime)";
        runtimePipeline.hideFlags = HideFlags.HideAndDontSave;
        runtimePipeline.shadowDistance = Mathf.Min(source.shadowDistance, shadowDistance);
        runtimePipeline.shadowCascadeCount = Mathf.Min(source.shadowCascadeCount, shadowCascades);
        QualitySettings.renderPipeline = runtimePipeline;
    }

    private void OnDisable()
    {
        if (!applied) return;
        applied = false;
        if (forestCamera) forestCamera.farClipPlane = previousFarClip;
        if (Mathf.Approximately(QualitySettings.lodBias, appliedLodBias))
            QualitySettings.lodBias = previousLodBias;
        if (runtimePipeline)
        {
            if (QualitySettings.renderPipeline == runtimePipeline)
                QualitySettings.renderPipeline = previousPipeline;
            if (Application.isPlaying) Destroy(runtimePipeline);
            else DestroyImmediate(runtimePipeline);
            runtimePipeline = null;
        }
    }
}
