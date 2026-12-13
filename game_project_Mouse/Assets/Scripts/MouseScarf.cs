using System.Collections.Generic;
using UnityEngine;

[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class MouseScarf : MonoBehaviour
{
    public enum ScarfColor { Red, Blue, Yellow, Custom }
    public int PlayerColorIndex => (int)color;
    public void SetPlayerColor(int index)
    {
        color = (ScarfColor)Mathf.Clamp(index, 0, 2);
        Refresh();
    }

    [Header("Appearance")]
    [SerializeField] private ScarfColor color = ScarfColor.Red;
    [SerializeField] private Color customColor = new Color(0.8f, 0.12f, 0.14f);

    [Header("Shape (world units)")]
    [SerializeField, Range(0.12f, 0.32f)] private float outerRadius = 0.27f;
    [SerializeField, Range(0.06f, 0.26f)] private float innerRadius = 0.19f;
    [SerializeField, Range(0.025f, 0.14f)] private float bandHeight = 0.11f;
    [SerializeField, Range(0.08f, 0.38f)] private float tailLength = 0.23f;
    [SerializeField, Range(0.06f, 0.22f)] private float tailWidth = 0.10f;
    [Tooltip("Negative values bring the cloth ends toward the body; positive values lift them away.")]
    [SerializeField, Range(-0.12f, 0.12f)] private float tailOutset = -0.025f;
    [SerializeField] private bool hangBehind = true;

    [Header("Muffler")]
    [Tooltip("Wear the knitted muffler model instead of this thin scarf. Shown in Prefab Mode too, so it can be fitted there.")]
    [SerializeField] private bool muffler = true;
    [Tooltip("Overall size of the muffler (1 = default fit).")]
    [SerializeField, Range(0.5f, 2f)] private float mufflerSize = 1.126f;
    [Tooltip("Move the muffler: X = mouse's right, Y = up, Z = toward the face (metres).")]
    [SerializeField] private Vector3 mufflerOffset = new Vector3(-0.02f, -0.02f, -0.02f);
    [Tooltip("Tilt the muffler in degrees: X = nod forward/back, Y = turn, Z = lean sideways.")]
    [SerializeField] private Vector3 mufflerRotation = new Vector3(-1f, 0f, -14f);
    [Tooltip("Length of the hanging ends (1 = model's full length).")]
    [SerializeField, Range(0.2f, 1f)] private float mufflerTailLength = 0.5f;
    public Color CurrentTint => lastColor;
    public float MufflerSize => mufflerSize;
    public Vector3 MufflerOffset => mufflerOffset;
    public Vector3 MufflerRotation => mufflerRotation;
    public float MufflerTailLength => mufflerTailLength;
    private MouseMuffler mufflerInstance;

    [Header("Cloth Motion (Play Mode)")]
    [SerializeField] private bool animateCloth = true;
    [SerializeField, Range(0f, 0.04f)] private float swayAmount = 0.012f;
    [SerializeField, Range(0.5f, 5f)] private float swaySpeed = 2.2f;
    [SerializeField, Range(0f, 0.09f)] private float runLift = 0.04f;
    [SerializeField, Range(0.5f, 6f)] private float springFrequency = 2.5f;
    [SerializeField, Range(0.2f, 1.5f)] private float damping = 0.65f;
    [SerializeField, Min(0.1f)] private float fullMotionSpeed = 6f;

    private Mesh generatedMesh;
    private MeshFilter filter;
    private Renderer meshRenderer;
    private MaterialPropertyBlock propertyBlock;
    private int lastShapeHash;
    private Color lastColor;
    private Vector3[] restVertices, movingVertices;
    private int firstTailStart, secondTailStart, tailsEnd;
    private Rigidbody characterBody;
    private Transform motionRoot;
    private Vector3 previousPosition, previousForward, tipOffset, tipVelocity;
    private float motionAmount, motionPhase;
    private bool motionReady;

    private void OnEnable()
    {
        filter = GetComponent<MeshFilter>();
        meshRenderer = GetComponent<SkinnedMeshRenderer>();
        if (!meshRenderer) meshRenderer = GetComponent<MeshRenderer>();
        lastShapeHash = 0;
        characterBody = GetComponentInParent<Rigidbody>();
        motionRoot = characterBody != null ? characterBody.transform : transform.root;
        motionReady = false;
        Refresh();
        SyncMuffler();
    }

    private void SyncMuffler()
    {
        if (muffler && !mufflerInstance) mufflerInstance = MouseMuffler.Attach(this);
        else if (!muffler && mufflerInstance) { mufflerInstance.Remove(); mufflerInstance = null; }
    }

    private void OnValidate()
    {
        lastShapeHash = 0;
    }

    private void LateUpdate()
    {
        Refresh();
        SyncMuffler();
        if (Application.isPlaying && filter) UpdateClothMotion();
    }

    private void UpdateClothMotion()
    {
        if (generatedMesh == null || restVertices == null || motionRoot == null) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        Vector3 position = motionRoot.position;
        Vector3 forward = motionRoot.forward;
        if (!animateCloth || !motionReady || dt > 0.15f
            || (position - previousPosition).sqrMagnitude > 4f)
        {
            previousPosition = position;
            previousForward = forward;
            tipOffset = tipVelocity = Vector3.zero;
            motionAmount = 0f;
            motionReady = true;
            generatedMesh.vertices = restVertices;
            generatedMesh.RecalculateNormals();
            generatedMesh.RecalculateBounds();
            return;
        }
        Vector3 worldVelocity = characterBody != null
            ? characterBody.linearVelocity : (position - previousPosition) / dt;
        float speed = Vector3.ProjectOnPlane(worldVelocity, Vector3.up).magnitude;
        float turnSpeed = Mathf.Clamp(Vector3.SignedAngle(previousForward, forward, Vector3.up) / dt, -720f, 720f);
        previousPosition = position;
        previousForward = forward;
        float activity = Mathf.Clamp01(speed / Mathf.Max(0.1f, fullMotionSpeed));
        motionAmount = Mathf.Lerp(motionAmount, activity, 1f - Mathf.Exp(-5f * dt));
        motionPhase += dt * Mathf.PI * 2f * swaySpeed * Mathf.Lerp(0.7f, 1.3f, motionAmount);
        float direction = hangBehind ? -1f : 1f;
        Vector3 target = new Vector3(
            Mathf.Sin(motionPhase) * swayAmount * motionAmount - turnSpeed * 0.00004f,
            Mathf.Clamp(-worldVelocity.y * 0.003f, -0.008f, 0.012f) + runLift * motionAmount * 0.25f,
            direction * runLift * motionAmount);
        target.x = Mathf.Clamp(target.x, -0.035f, 0.035f);
        // Substeps keep the damped spring stable across varying frame rates.
        int steps = Mathf.CeilToInt(dt / (1f / 120f));
        float step = dt / steps;
        float omega = Mathf.PI * 2f * springFrequency;
        for (int i = 0; i < steps; i++)
        {
            tipVelocity += (omega * omega * (target - tipOffset) - 2f * damping * omega * tipVelocity) * step;
            tipOffset += tipVelocity * step;
        }
        for (int i = firstTailStart; i < tailsEnd; i++)
        {
            Vector3 rest = restVertices[i];
            bool second = i >= secondTailStart;
            float length = tailLength * (second ? 0.78f : 1f);
            float t = Mathf.Clamp01((-rest.y - 0.02f) / Mathf.Max(0.01f, length));
            float weight = t * t;
            float flutter = Mathf.Sin(motionPhase - t * 2.8f + (second ? 0.6f : 0f))
                * swayAmount * 0.3f * motionAmount;
            Vector3 offset = tipOffset;
            offset.x += flutter;
            // Permit lift away from the back, never spring through the fitted rest surface.
            offset.z = direction * Mathf.Max(0f, offset.z * direction);
            movingVertices[i] = rest + offset * weight;
        }
        generatedMesh.vertices = movingVertices;
        generatedMesh.RecalculateNormals();
        generatedMesh.RecalculateBounds();
    }

    private void OnDestroy()
    {
        if (generatedMesh != null)
        {
            if (Application.isPlaying) Destroy(generatedMesh);
            else DestroyImmediate(generatedMesh);
        }
    }

    private void OnDisable()
    {
        if (mufflerInstance) { mufflerInstance.Remove(); mufflerInstance = null; }
        motionReady = false;
        if (generatedMesh == null || restVertices == null) return;
        generatedMesh.vertices = restVertices;
        generatedMesh.RecalculateNormals();
        generatedMesh.RecalculateBounds();
    }

    private void Refresh()
    {
        if (meshRenderer == null) return;
        int shapeHash = outerRadius.GetHashCode() ^ (innerRadius.GetHashCode() * 7)
            ^ (bandHeight.GetHashCode() * 13) ^ (tailLength.GetHashCode() * 23)
            ^ (tailWidth.GetHashCode() * 29) ^ (tailOutset.GetHashCode() * 41)
            ^ (hangBehind ? 31 : 37);
        if (filter && (generatedMesh == null || shapeHash != lastShapeHash))
        {
            BuildMesh();
            lastShapeHash = shapeHash;
        }

        Color tint = color switch
        {
            ScarfColor.Blue => new Color(0.08f, 0.31f, 0.8f),
            ScarfColor.Yellow => new Color(0.97f, 0.67f, 0.08f),
            ScarfColor.Custom => customColor,
            _ => new Color(0.85f, 0.08f, 0.11f)
        };
        if (propertyBlock == null) propertyBlock = new MaterialPropertyBlock();
        if (tint != lastColor)
        {
            meshRenderer.GetPropertyBlock(propertyBlock);
            propertyBlock.SetColor("_BaseColor", tint);
            meshRenderer.SetPropertyBlock(propertyBlock);
            lastColor = tint;
        }
    }

    private void BuildMesh()
    {
        if (generatedMesh != null)
        {
            if (Application.isPlaying) Destroy(generatedMesh);
            else DestroyImmediate(generatedMesh);
        }
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        var uv = new List<Vector2>();
        float inner = Mathf.Min(innerRadius, outerRadius - 0.018f);
        float halfHeight = bandHeight * 0.5f;
        // Rounded cross-section: the narrow edges read as folded fabric, not a tube.
        Vector2[] profile =
        {
            new Vector2(outerRadius - 0.012f, -halfHeight),
            new Vector2(outerRadius, -halfHeight * 0.65f),
            new Vector2(outerRadius + 0.006f, 0),
            new Vector2(outerRadius, halfHeight * 0.65f),
            new Vector2(outerRadius - 0.012f, halfHeight),
            new Vector2(inner, halfHeight * 0.9f),
            new Vector2(inner, -halfHeight * 0.9f)
        };
        const int sides = 40;
        int ringStart = vertices.Count;
        for (int i = 0; i <= sides; i++)
        {
            float angle = 2f * Mathf.PI * i / sides;
            float wave = 0.003f * Mathf.Sin(angle * 3f + 0.4f);
            for (int j = 0; j < profile.Length; j++)
            {
                vertices.Add(Ring(profile[j].x + wave, angle) + Vector3.up * (profile[j].y + wave));
                uv.Add(new Vector2((float)i / sides, (float)j / profile.Length));
            }
        }
        for (int i = 0; i < sides; i++)
        {
            for (int j = 0; j < profile.Length; j++)
            {
                int a = ringStart + i * profile.Length + j;
                int b = ringStart + (i + 1) * profile.Length + j;
                int c = ringStart + (i + 1) * profile.Length + (j + 1) % profile.Length;
                int d = ringStart + i * profile.Length + (j + 1) % profile.Length;
                triangles.Add(a); triangles.Add(b); triangles.Add(c);
                triangles.Add(a); triangles.Add(c); triangles.Add(d);
            }
        }

        // The mouse faces +Z, so -Z places the knot and cloth ends on its back.
        float direction = hangBehind ? -1f : 1f;
        float side = direction * (outerRadius - 0.028f);
        firstTailStart = vertices.Count;
        AddTail(vertices, triangles, uv, -0.008f, side, tailLength, -0.043f,
            tailWidth, tailOutset, direction);
        secondTailStart = vertices.Count;
        AddTail(vertices, triangles, uv, 0.012f, side + direction * 0.008f,
            tailLength * 0.78f, 0.036f, tailWidth * 0.82f, tailOutset, direction);
        tailsEnd = vertices.Count;
        AddKnot(vertices, triangles, uv, new Vector3(0.005f, -0.018f, side + direction * 0.023f));

        generatedMesh = new Mesh { name = "Mouse Scarf (generated)", hideFlags = HideFlags.DontSave };
        generatedMesh.MarkDynamic();
        restVertices = vertices.ToArray();
        movingVertices = (Vector3[])restVertices.Clone();
        generatedMesh.SetVertices(vertices);
        generatedMesh.SetTriangles(triangles, 0);
        generatedMesh.SetUVs(0, uv);
        generatedMesh.RecalculateNormals();
        generatedMesh.RecalculateBounds();
        filter.sharedMesh = generatedMesh;
    }

    private static Vector3 Ring(float radius, float angle) =>
        new Vector3(Mathf.Sin(angle) * radius, 0, Mathf.Cos(angle) * radius);

    private static void AddTail(List<Vector3> vertices, List<int> triangles, List<Vector2> uv,
        float x, float z, float length, float sway, float width, float outset, float direction)
    {
        const int rows = 18;
        const int columns = 8;
        int start = vertices.Count;
        int stride = columns + 1;
        int surfaceSize = (rows + 1) * stride;
        Vector3 thickness = Vector3.forward * (-direction * 0.005f);
        // Share vertices across each cloth surface so lighting follows a continuous fold.
        // Keep front/back and edge vertices separate to preserve the thin fabric edge.
        for (int layer = 0; layer < 2; layer++)
        {
            for (int row = 0; row <= rows; row++)
            {
                float t = (float)row / rows;
                for (int column = 0; column <= columns; column++)
                {
                    float u = (float)column / columns;
                    vertices.Add(TailPoint(x, z, length, sway, width, outset, direction, t, u)
                        + thickness * layer);
                    uv.Add(new Vector2(u, t));
                }
            }
        }
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                int a = start + row * stride + column;
                int b = a + 1;
                int d = a + stride;
                int c = d + 1;
                Face(triangles, a, b, c, d, direction > 0);
                Face(triangles, a + surfaceSize, b + surfaceSize,
                    c + surfaceSize, d + surfaceSize, direction < 0);
                if (column == 0) ClothEdge(vertices, triangles, uv, a, d, thickness, direction);
                if (column == columns - 1) ClothEdge(vertices, triangles, uv, c, b, thickness, direction);
                if (row == 0) ClothEdge(vertices, triangles, uv, b, a, thickness, direction);
                if (row == rows - 1) ClothEdge(vertices, triangles, uv, d, c, thickness, direction);
            }
        }
    }

    private static void Face(List<int> triangles, int a, int b, int c, int d, bool reverse)
    {
        triangles.Add(a); triangles.Add(reverse ? c : b); triangles.Add(reverse ? b : c);
        triangles.Add(a); triangles.Add(reverse ? d : c); triangles.Add(reverse ? c : d);
    }

    private static void ClothEdge(List<Vector3> vertices, List<int> triangles, List<Vector2> uv,
        int first, int second, Vector3 thickness, float direction)
    {
        Vector3 a = vertices[first];
        Vector3 b = vertices[second];
        if (direction < 0) Quad(vertices, triangles, uv, a, b, b + thickness, a + thickness);
        else Quad(vertices, triangles, uv, b, a, a + thickness, b + thickness);
    }

    private static Vector3 TailPoint(float x, float z, float length, float sway,
        float width, float outset, float direction, float t, float u)
    {
        float release = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.32f));
        float halfWidth = width * Mathf.Lerp(0.19f, 0.48f, release) * (1f - 0.22f * t);
        float across = u * 2f - 1f;
        float fold = 0.003f * Mathf.Cos(across * Mathf.PI) * Mathf.Sin(t * Mathf.PI);
        float hemBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.82f, 1f, t));
        float roundedHem = 0.009f * across * across * hemBlend;
        float fall = t * t * (3f - 2f * t);
        return new Vector3(x + sway * fall + across * halfWidth,
            -0.02f - length * t + roundedHem + 0.004f * across * hemBlend,
            z + direction * (0.018f + outset * fall + 0.006f * Mathf.Sin(t * Mathf.PI) + fold));
    }

    private static void AddKnot(List<Vector3> vertices, List<int> triangles, List<Vector2> uv, Vector3 center)
    {
        const int slices = 12;
        const int stacks = 6;
        int start = vertices.Count;
        for (int stack = 0; stack <= stacks; stack++)
        {
            float latitude = Mathf.PI * stack / stacks;
            for (int slice = 0; slice <= slices; slice++)
            {
                float longitude = 2f * Mathf.PI * slice / slices;
                vertices.Add(center + new Vector3(
                    0.04f * Mathf.Sin(latitude) * Mathf.Cos(longitude),
                    0.028f * Mathf.Cos(latitude),
                    0.024f * Mathf.Sin(latitude) * Mathf.Sin(longitude)));
                uv.Add(new Vector2((float)slice / slices, (float)stack / stacks));
            }
        }
        for (int stack = 0; stack < stacks; stack++)
        {
            for (int slice = 0; slice < slices; slice++)
            {
                int a = start + stack * (slices + 1) + slice;
                int b = a + slices + 1;
                triangles.Add(a); triangles.Add(a + 1); triangles.Add(b);
                triangles.Add(a + 1); triangles.Add(b + 1); triangles.Add(b);
            }
        }
    }

    private static void Quad(List<Vector3> vertices, List<int> triangles, List<Vector2> uv,
        Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        int start = vertices.Count;
        vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
        uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(1, 0));
        uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(0, 1));
        triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
        triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
    }

}
