using UnityEngine;

/// <summary>
/// Makes a 3D TextMesh label respect depth: the built-in font material draws over everything, so lobby rack labels
/// showed through mice standing in front of them. Swaps in a material using Mouse/WorldTextDepth with the font's atlas.
/// </summary>
[RequireComponent(typeof(TextMesh), typeof(MeshRenderer))]
public sealed class WorldTextDepth : MonoBehaviour
{
    [SerializeField] private Shader shader;
    private Material material;

    private void OnEnable()
    {
        var text = GetComponent<TextMesh>();
        if (!shader) shader = Shader.Find("Mouse/WorldTextDepth");
        if (!shader || !text.font) return;
        if (!material) material = new Material(shader) { name = "World text (depth tested)", hideFlags = HideFlags.DontSave };
        material.mainTexture = text.font.material.mainTexture;
        GetComponent<MeshRenderer>().sharedMaterial = material;
        Font.textureRebuilt += OnFontRebuilt;
    }

    private void OnDisable() => Font.textureRebuilt -= OnFontRebuilt;

    private void OnFontRebuilt(Font font)
    {
        var text = GetComponent<TextMesh>();
        if (material && text && font == text.font) material.mainTexture = font.material.mainTexture;
    }

    private void OnDestroy() { if (material) Destroy(material); }
}
