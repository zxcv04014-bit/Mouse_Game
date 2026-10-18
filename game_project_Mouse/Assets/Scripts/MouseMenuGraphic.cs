using UnityEngine;
using UnityEngine.UI;

/// <summary>Small editable vector decorations, without generated bitmap dependencies.</summary>
[AddComponentMenu("UI/Mouse Menu Graphic")]
[RequireComponent(typeof(CanvasRenderer))]
public sealed class MouseMenuGraphic : MaskableGraphic
{
    public enum Shape { RoundedRectangle, Cheese, Mice, Backdrop }
    [SerializeField] private Shape shape;
    [SerializeField, Min(0)] private float cornerRadius = 12;
    public Shape Drawing { get => shape; set { shape = value; SetVerticesDirty(); } }
    public float Radius { get => cornerRadius; set { cornerRadius = value; SetVerticesDirty(); } }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Rect r = rectTransform.rect;
        if (shape == Shape.RoundedRectangle) Rounded(mesh, r, Mathf.Min(cornerRadius, Mathf.Min(r.width, r.height) * .5f), color);
        else if (shape == Shape.Backdrop)
        {
            float[] stops = { 0, .22f, .5f, .78f, 1 };
            float[] alphas = { .08f, .48f, 1, .48f, .08f };
            for (int i = 0; i < 4; i++)
            {
                int start = mesh.currentVertCount;
                Color a = color, b = color; a.a *= alphas[i]; b.a *= alphas[i + 1];
                float y0 = Mathf.Lerp(r.yMin, r.yMax, stops[i]), y1 = Mathf.Lerp(r.yMin, r.yMax, stops[i + 1]);
                mesh.AddVert(new Vector3(r.xMin, y0), a, Vector2.zero); mesh.AddVert(new Vector3(r.xMax, y0), a, Vector2.zero);
                mesh.AddVert(new Vector3(r.xMax, y1), b, Vector2.zero); mesh.AddVert(new Vector3(r.xMin, y1), b, Vector2.zero);
                mesh.AddTriangle(start, start + 1, start + 2); mesh.AddTriangle(start, start + 2, start + 3);
            }
        }
        else if (shape == Shape.Cheese)
        {
            Poly(mesh, r, new[] { new Vector2(.12f, .18f), new Vector2(.86f, .18f), new Vector2(.86f, .7f), new Vector2(.4f, .88f), new Vector2(.12f, .52f) }, color);
            Color shade = color * new Color(.69f, .59f, .44f, 1);
            Ellipse(mesh, r, .36f, .43f, .065f, .08f, shade); Ellipse(mesh, r, .7f, .56f, .07f, .085f, shade);
            Ellipse(mesh, r, .65f, .28f, .045f, .055f, shade);
        }
        else
        {
            Mouse(mesh, r, .18f, .85f); Mouse(mesh, r, .5f, 1); Mouse(mesh, r, .82f, .85f);
            Poly(mesh, r, new[] { new Vector2(.435f, .88f), new Vector2(.42f, .99f), new Vector2(.475f, .94f), new Vector2(.5f, 1.06f), new Vector2(.525f, .94f), new Vector2(.58f, .99f), new Vector2(.565f, .88f) }, color);
        }
    }

    private void Mouse(VertexHelper mesh, Rect r, float x, float scale)
    {
        Ellipse(mesh, r, x, .23f * scale, .105f * scale, .25f * scale, color);
        Ellipse(mesh, r, x, .58f * scale, .115f * scale, .21f * scale, color);
        Ellipse(mesh, r, x - .095f * scale, .76f * scale, .057f * scale, .13f * scale, color);
        Ellipse(mesh, r, x + .095f * scale, .76f * scale, .057f * scale, .13f * scale, color);
    }
    private static Vector3 Point(Rect r, Vector2 p) => new Vector3(r.xMin + p.x * r.width, r.yMin + p.y * r.height);
    private static void Poly(VertexHelper mesh, Rect r, Vector2[] points, Color tint)
    {
        int start = mesh.currentVertCount;
        foreach (Vector2 p in points) mesh.AddVert(Point(r, p), tint, Vector2.zero);
        for (int i = 1; i < points.Length - 1; i++) mesh.AddTriangle(start, start + i, start + i + 1);
    }
    private static void Ellipse(VertexHelper mesh, Rect r, float x, float y, float rx, float ry, Color tint)
    {
        int start = mesh.currentVertCount;
        mesh.AddVert(Point(r, new Vector2(x, y)), tint, Vector2.zero);
        for (int i = 0; i <= 24; i++)
        {
            float angle = i * Mathf.PI * 2 / 24;
            mesh.AddVert(Point(r, new Vector2(x + Mathf.Cos(angle) * rx, y + Mathf.Sin(angle) * ry)), tint, Vector2.zero);
            if (i > 0) mesh.AddTriangle(start, start + i, start + i + 1);
        }
    }
    private static void Rounded(VertexHelper mesh, Rect r, float radius, Color tint)
    {
        mesh.AddVert(r.center, tint, Vector2.zero);
        for (int corner = 0; corner < 4; corner++)
        {
            Vector2 center = new Vector2(corner == 0 || corner == 3 ? r.xMax - radius : r.xMin + radius,
                corner < 2 ? r.yMax - radius : r.yMin + radius);
            for (int step = 0; step <= 8; step++)
            {
                float angle = (corner * 90 + step * 90f / 8) * Mathf.Deg2Rad;
                mesh.AddVert(center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius, tint, Vector2.zero);
            }
        }
        for (int i = 1; i <= 36; i++) mesh.AddTriangle(0, i, i == 36 ? 1 : i + 1);
    }
}
