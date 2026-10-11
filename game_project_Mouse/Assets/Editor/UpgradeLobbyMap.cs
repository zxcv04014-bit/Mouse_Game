using System;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

public static class UpgradeLobbyMap
{
    const string Folder="Assets/Model/Environment/MouseLobby/RescueMap";
    [MenuItem("Tools/Mouse Game/Apply Detailed Rescue Map")]
    public static void Menu(){Debug.Log(Run());}
    public static string Run()
    {
        var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if(Application.isPlaying || scene.path!="Assets/Scenes/MouseLobby.unity")throw new InvalidOperationException("Open MouseLobby in edit mode.");
        var map=GameObject.Find("Slightly curled parchment map");
        if(!map)throw new InvalidOperationException("Existing map was not found.");
        if(AssetDatabase.LoadAssetAtPath<Mesh>(Folder+"/DetailedParchment.asset"))throw new InvalidOperationException("Detailed map already exists; preserve edits.");
        var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(Folder+"/RescueMap_Detailed.png");
        if(!texture)throw new InvalidOperationException("Import the detailed map texture first.");
        var importer=(TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture));
        importer.textureType=TextureImporterType.Default;importer.sRGBTexture=true;importer.mipmapEnabled=true;
        importer.wrapMode=TextureWrapMode.Clamp;importer.filterMode=FilterMode.Trilinear;importer.anisoLevel=8;
        importer.maxTextureSize=2048;importer.textureCompression=TextureImporterCompression.CompressedHQ;importer.SaveAndReimport();
        var filter=map.GetComponent<MeshFilter>();var renderer=map.GetComponent<Renderer>();
        Undo.RecordObjects(new UnityEngine.Object[]{filter,renderer},"Detail lobby map");
        var mesh=UnityEngine.Object.Instantiate(filter.sharedMesh);mesh.name="Detailed curled parchment";
        var vertices=mesh.vertices;var uv=new Vector2[vertices.Length];var bounds=renderer.bounds;
        // Planar coordinates follow the actual curled paper, not a floating decal.
        for(int i=0;i<vertices.Length;i++)
        {
            var p=map.transform.TransformPoint(vertices[i]);
            uv[i]=new Vector2(1-Mathf.InverseLerp(bounds.min.x,bounds.max.x,p.x),1-Mathf.InverseLerp(bounds.min.z,bounds.max.z,p.z));
        }
        mesh.uv=uv;AssetDatabase.CreateAsset(mesh,Folder+"/DetailedParchment.asset");filter.sharedMesh=mesh;
        var mat=new Material(Shader.Find("Universal Render Pipeline/Lit"));mat.name="Detailed rescue map";
        mat.SetTexture("_BaseMap",texture);mat.SetColor("_BaseColor",Color.white);mat.SetFloat("_Smoothness",.05f);
        AssetDatabase.CreateAsset(mat,Folder+"/DetailedRescueMap.mat");renderer.sharedMaterial=mat;
        int hidden=0;
        foreach(var r in map.transform.parent.GetComponentsInChildren<Renderer>(true))
        {
            string n=r.name;
            if(n.StartsWith("Castle ")||n.StartsWith("Ink lake")||n.StartsWith("Mountain ink")||n.StartsWith("Map title")||n.StartsWith("Map decorative")||n.StartsWith("Red dashed"))
            {
                // Retain the source geometry for easy rollback, but avoid doubled ink.
                Undo.RecordObject(r,"Replace old map ink");r.enabled=false;EditorUtility.SetDirty(r);hidden++;
            }
        }
        EditorUtility.SetDirty(filter);EditorUtility.SetDirty(renderer);Selection.activeGameObject=map;
        EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();
        return "Detailed texture applied to original curled paper; pins and grab/collision retained; hidden old ink renderers="+hidden;
    }
}
