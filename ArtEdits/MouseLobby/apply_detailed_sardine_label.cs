// Execute in Unity MCP execute_code, edit mode. Only the table label artwork changes.
if (UnityEngine.Application.isPlaying) throw new Exception("Use edit mode.");
var label = UnityEngine.GameObject.Find("Torn vintage sardine label");
if (label == null || label.scene.path != "Assets/Scenes/MouseLobby.unity") throw new Exception("Open MouseLobby with the detailed table.");
string folder = "Assets/Model/Environment/MouseLobby/TinTable/";
string path = folder + "SardineLabel_Detailed.png";
UnityEditor.AssetDatabase.Refresh(UnityEditor.ImportAssetOptions.ForceSynchronousImport);
var texture = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Texture2D>(path);
if (texture == null) throw new Exception("Import label texture first.");
var importer = (UnityEditor.TextureImporter)UnityEditor.AssetImporter.GetAtPath(path);
importer.textureType = UnityEditor.TextureImporterType.Default;
importer.sRGBTexture = true; importer.mipmapEnabled = true;
importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
importer.filterMode = UnityEngine.FilterMode.Trilinear;
importer.anisoLevel = 8; importer.maxTextureSize = 2048;
importer.textureCompression = UnityEditor.TextureImporterCompression.CompressedHQ;
importer.SaveAndReimport();
var renderer = label.GetComponent<UnityEngine.Renderer>();
var mesh = label.GetComponent<UnityEngine.MeshFilter>().sharedMesh;
UnityEditor.Undo.RecordObject(mesh, "Remap detailed sardine print");
var bounds = mesh.bounds; var vertices = mesh.vertices;
var uv = new UnityEngine.Vector2[vertices.Length];
for (int i = 0; i < vertices.Length; i++)
    uv[i] = new UnityEngine.Vector2(1 - UnityEngine.Mathf.InverseLerp(bounds.min.x, bounds.max.x, vertices[i].x), UnityEngine.Mathf.InverseLerp(bounds.min.y, bounds.max.y, vertices[i].y));
mesh.uv = uv; UnityEditor.EditorUtility.SetDirty(mesh);
var material = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Material>(folder + "DetailedSardineLabel.mat");
if (material == null)
{
    material = new UnityEngine.Material(UnityEngine.Shader.Find("Universal Render Pipeline/Lit"));
    material.name = "Vintage engraved sardine label";
    UnityEditor.AssetDatabase.CreateAsset(material, folder + "DetailedSardineLabel.mat");
}
UnityEditor.Undo.RecordObject(material, "Apply detailed sardine print");
material.SetTexture("_BaseMap", texture); material.SetColor("_BaseColor", UnityEngine.Color.white);
material.SetFloat("_Metallic", 0); material.SetFloat("_Smoothness", .08f);
UnityEditor.EditorUtility.SetDirty(material);
UnityEditor.Undo.RecordObject(renderer, "Replace simple label artwork");
renderer.sharedMaterial = material; UnityEditor.EditorUtility.SetDirty(renderer);
var table = UnityEngine.GameObject.Find("Briefing table");
int hidden = 0;
foreach (var r in table.GetComponentsInChildren<UnityEngine.Renderer>(true))
    if (r.name.StartsWith("Embossed sardine") || r.name.StartsWith("Sardine tail") || r.name == "Tin label")
    {
        UnityEditor.Undo.RecordObject(r, "Preserve original label symbols hidden");
        r.enabled = false; UnityEditor.EditorUtility.SetDirty(r); hidden++;
    }
UnityEditor.Selection.activeGameObject = label;
UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(label.scene);
UnityEditor.SceneManagement.EditorSceneManager.SaveScene(label.scene);
UnityEditor.AssetDatabase.SaveAssets();
return "Detailed sardine print applied; old symbols hidden=" + hidden + "; can geometry and interactions unchanged.";
