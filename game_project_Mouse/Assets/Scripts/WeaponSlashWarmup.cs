using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.VFX;

internal static class WeaponSlashWarmup
{
    private static readonly HashSet<GameObject> Prepared = new HashSet<GameObject>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => Prepared.Clear();

    public static IEnumerator Prepare(Transform owner, params GameObject[] effects)
    {
        if (Application.isBatchMode || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            yield break;

        // Render the real VFX Graph passes on a tiny private surface before combat.
        // Simply instantiating a culled graph may leave its draw shaders cold.
        var origin = owner.position + new Vector3(3072f, 3072f, 3072f);
        GameObject stage = null;
        RenderTexture target = null;
        try
        {
            foreach (var prefab in effects)
            {
                if (!prefab || Prepared.Contains(prefab)) continue;
                if (!stage)
                {
                    stage = new GameObject("Weapon Slash Warmup");
                    stage.transform.SetParent(owner, true);
                    stage.transform.position = origin;
                    target = new RenderTexture(48, 48, 16);
                    target.name = "Weapon Slash Warmup";
                    var camera = stage.AddComponent<Camera>();
                    camera.targetTexture = target;
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = Color.black;
                    camera.orthographic = true;
                    camera.orthographicSize = .6f;
                    camera.nearClipPlane = .05f;
                    camera.farClipPlane = 5f;
                    camera.depth = -100f;
                    camera.transform.position = origin + new Vector3(.3f, 1.1f, -1.5f);
                    camera.transform.LookAt(origin);
                }

                var instance = Object.Instantiate(prefab, origin, Quaternion.identity, stage.transform);
                foreach (var effect in instance.GetComponentsInChildren<VisualEffect>(true))
                {
                    if (effect.HasBool("Spawn Slash")) effect.SetBool("Spawn Slash", true);
                    if (effect.HasBool("Spawn Particles")) effect.SetBool("Spawn Particles", true);
                    effect.Reinit();
                    effect.Simulate(1f / 60f, 2u);
                }

                yield return null;
                yield return null;
                yield return null;
                Prepared.Add(prefab);
                instance.SetActive(false);
                Object.Destroy(instance);
            }
        }
        finally
        {
            if (stage) Object.Destroy(stage);
            if (target) Object.Destroy(target);
        }
    }
}
