using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Replaces the six original ribbons with tapered, skinned round whiskers.</summary>
[ExecuteAlways, DisallowMultipleComponent]
public sealed class MouseWhiskerShape : MonoBehaviour
{
    public SkinnedMeshRenderer target;
    public Mesh sourceMesh;
    public TextAsset regions;
    public Material whiskerMaterial;
    [Tooltip("Whisker radius relative to the character. Default 0.12.")]
    [Range(0.03f, 1f)] public float thickness = 0.12f;
    [Range(0.4f, 1.1f)] public float length = 0.85f;
    [Range(0f, 1f)] public float downwardCurve = 0.2f;
    [Serializable] private class RegionData { public int vertexCount; public Strand[] strands; }
    [Serializable] private class Strand { public int[] indices; public float[] centreY, centreZ; public float tip; public int side; }
    private Mesh shaped;
    private float lastThickness = -1f, lastLength, lastCurve;
    private const float OffsetY = -0.9635858f;
    private void OnEnable() => Rebuild();
    private void OnValidate() => lastThickness = -1f;
    private void Update()
    {
        if (lastThickness != thickness || lastLength != length || lastCurve != downwardCurve) Rebuild();
    }
    private void OnDisable()
    {
        if (target && target.sharedMesh == shaped)
        {
            // Drop the generated skinning buffer before restoring the smaller source mesh.
            target.sharedMesh = null;
            target.sharedMesh = sourceMesh;
            var materials = target.sharedMaterials;
            Array.Resize(ref materials, sourceMesh.subMeshCount);
            target.sharedMaterials = materials;
        }
        if (shaped) { if (Application.isPlaying) Destroy(shaped); else DestroyImmediate(shaped); }
    }
    private static float Evaluate(float[] c, float x) => ((c[0] * x + c[1]) * x + c[2]) * x + c[3];
    private static Vector3 Rest(Vector3 p) => new Vector3(p.x, -p.z, p.y - OffsetY) / 100f;
    private static Vector3 Design(Vector3 p) => new Vector3(p.x * 100f, p.z * 100f + OffsetY, -p.y * 100f);

    [ContextMenu("Rebuild Whiskers")]
    public void Rebuild()
    {
        if (!target || !sourceMesh || !regions || !whiskerMaterial) return;
        var data = JsonUtility.FromJson<RegionData>(regions.text);
        if (data == null) return;
        var original = sourceMesh.vertices;
        var vertices = new List<Vector3>(original);
        var normals = new List<Vector3>(sourceMesh.normals);
        var tangents = new List<Vector4>(sourceMesh.tangents);
        var uv = new List<Vector2>(sourceMesh.uv);
        var uv2 = new List<Vector2>(sourceMesh.uv2);
        var colors = new List<Color>(sourceMesh.colors);
        while(uv2.Count<original.Length) uv2.Add(Vector2.zero);
        while(colors.Count<original.Length) colors.Add(Color.white);
        var weights = new List<BoneWeight>(sourceMesh.boneWeights);
        var submeshes = new List<List<int>>();
        for (int sub = 0; sub < sourceMesh.subMeshCount; sub++)
            submeshes.Add(new List<int>(sourceMesh.GetTriangles(sub)));

        var tubeTriangles = new List<int>();
        const int segments = 20, sides = 8;
        foreach (var strand in data.strands)
        {
            float rootY = Evaluate(strand.centreY, 0.21f);
            float rootZ = Evaluate(strand.centreZ, 0.21f);
            Vector3 root = new Vector3(strand.side * 0.155f, rootY, rootZ - 0.003f);
            int anchor = Nearest(Rest(root), original, null);
            float splay = rootY > -0.65f ? 0.027f : rootY < -0.67f ? -0.029f : 0f;
            int start = vertices.Count;
            for (int ring = 0; ring <= segments; ring++)
            {
                float t = ring / (float)segments;
                Vector3 p = root + new Vector3(strand.side * (strand.tip - 0.155f) * length * t,
                    splay * t - downwardCurve * 0.025f * t * t, -0.038f * t * t);
                Vector3 tangent = new Vector3(strand.side * (strand.tip - 0.155f) * length,
                    splay - downwardCurve * 0.05f * t, -0.076f * t).normalized;
                Vector3 u = Vector3.Cross(tangent, Vector3.forward).normalized;
                Vector3 w = Vector3.Cross(tangent, u).normalized;
                float radius = 0.018f * thickness * Mathf.Lerp(1f, 0.03f, Mathf.Pow(t, 0.7f));
                for (int side = 0; side < sides; side++)
                {
                    float angle = side * Mathf.PI * 2f / sides;
                    Vector3 n = u * Mathf.Cos(angle) + w * Mathf.Sin(angle);
                    vertices.Add(Rest(p + n * radius));
                    normals.Add(new Vector3(n.x, -n.z, n.y));
                    tangents.Add(new Vector4(1f, 0f, 0f, 1f));
                    uv.Add(new Vector2(side / (float)sides, t)); weights.Add(weights[anchor]);
                    uv2.Add(Vector2.zero);colors.Add(Color.white);
                    if (ring == segments) continue;
                    int a = start + ring * sides + side, b = start + ring * sides + (side + 1) % sides;
                    tubeTriangles.Add(a); tubeTriangles.Add(b); tubeTriangles.Add(a + sides);
                    tubeTriangles.Add(b); tubeTriangles.Add(b + sides); tubeTriangles.Add(a + sides);
                }
            }
        }
        submeshes.Add(tubeTriangles);
        if (!shaped) shaped = new Mesh { name = "Mouse_RoundWhiskers", hideFlags = HideFlags.DontSave };
        if (target.sharedMesh == shaped) target.sharedMesh = null;
        shaped.Clear();
        shaped.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        shaped.SetVertices(vertices); shaped.SetNormals(normals); shaped.SetTangents(tangents); shaped.SetUVs(0, uv);
        shaped.SetUVs(1,uv2);shaped.SetColors(colors);
        shaped.bindposes = sourceMesh.bindposes; shaped.boneWeights = weights.ToArray();
        shaped.subMeshCount = submeshes.Count;
        for (int i = 0; i < submeshes.Count; i++) shaped.SetTriangles(submeshes[i], i);
        shaped.RecalculateBounds();
        target.sharedMesh = shaped;
        var materials = target.sharedMaterials;
        Array.Resize(ref materials, submeshes.Count); materials[materials.Length - 1] = whiskerMaterial;
        target.sharedMaterials = materials;
        lastThickness = thickness; lastLength = length; lastCurve = downwardCurve;
    }
    private static int Nearest(Vector3 p, Vector3[] vertices, bool[] excluded)
    {
        int best = 0; float distance = float.PositiveInfinity;
        for (int i = 0; i < vertices.Length; i++)
        {
            if (excluded != null && excluded[i]) continue;
            float d = (vertices[i] - p).sqrMagnitude;
            if (d < distance) { best = i; distance = d; }
        }
        return best;
    }
}
