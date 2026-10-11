using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

public static class UpgradePrincessPortrait
{
    const string Folder="Assets/Model/Environment/MouseLobby/PrincessPoster";
    [MenuItem("Tools/Mouse Game/Apply Princess Rescue Poster")]
    public static void Menu(){Debug.Log(Run());}
    public static string Run()
    {
        var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if(Application.isPlaying||scene.path!="Assets/Scenes/MouseLobby.unity")throw new InvalidOperationException("Open MouseLobby in edit mode.");
        var card=GameObject.Find("Princess portrait card");
        if(!card)throw new InvalidOperationException("Portrait card not found.");
        if(AssetDatabase.LoadAssetAtPath<Mesh>(Folder+"/PrincessCardFront.asset"))throw new InvalidOperationException("Poster already applied; preserve edits.");
        var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(Folder+"/PrincessRescue_Poster.png");
        if(!texture)throw new InvalidOperationException("Import poster artwork first.");
        var importer=(TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture));
        importer.textureType=TextureImporterType.Default;importer.sRGBTexture=true;importer.mipmapEnabled=true;
        importer.wrapMode=TextureWrapMode.Clamp;importer.filterMode=FilterMode.Trilinear;importer.anisoLevel=8;
        importer.maxTextureSize=2048;importer.textureCompression=TextureImporterCompression.CompressedHQ;importer.SaveAndReimport();
        var filter=card.GetComponent<MeshFilter>();var renderer=card.GetComponent<Renderer>();
        var mesh=UnityEngine.Object.Instantiate(filter.sharedMesh);mesh.name="Princess card with separate printed front";
        var vertices=mesh.vertices;var normals=mesh.normals;var uv=mesh.uv;var indices=mesh.triangles;
        var front=new List<int>();var back=new List<int>();var bounds=renderer.bounds;
        for(int i=0;i<vertices.Length;i++)
        {
            if(Vector3.Dot(card.transform.TransformDirection(normals[i]),Vector3.forward)<.8f)continue;
            var p=card.transform.TransformPoint(vertices[i]);
            uv[i]=new Vector2(1-Mathf.InverseLerp(bounds.min.x,bounds.max.x,p.x),Mathf.InverseLerp(bounds.min.y,bounds.max.y,p.y));
        }
        for(int i=0;i<indices.Length;i+=3)
        {
            var n=card.transform.TransformDirection(normals[indices[i]]+normals[indices[i+1]]+normals[indices[i+2]]).normalized;
            var list=Vector3.Dot(n,Vector3.forward)>.8f?front:back;
            list.Add(indices[i]);list.Add(indices[i+1]);list.Add(indices[i+2]);
        }
        if(front.Count==0)throw new InvalidOperationException("No front-facing card triangles.");
        mesh.uv=uv;mesh.subMeshCount=2;mesh.SetTriangles(back,0);mesh.SetTriangles(front,1);mesh.RecalculateBounds();
        AssetDatabase.CreateAsset(mesh,Folder+"/PrincessCardFront.asset");
        var mat=new Material(Shader.Find("Universal Render Pipeline/Lit"));mat.name="Princess rescue poster print";
        mat.SetTexture("_BaseMap",texture);mat.SetColor("_BaseColor",Color.white);mat.SetFloat("_Smoothness",.06f);
        AssetDatabase.CreateAsset(mat,Folder+"/PrincessRescuePrint.mat");
        Undo.RecordObjects(new UnityEngine.Object[]{filter,renderer},"Print princess rescue poster");
        var original=renderer.sharedMaterial;filter.sharedMesh=mesh;renderer.sharedMaterials=new[]{original,mat};
        int hidden=0;
        foreach(var r in card.transform.parent.GetComponentsInChildren<Renderer>(true))
            if(r.name.StartsWith("Portrait ")&&r.name!="Portrait card kickstand")
            {Undo.RecordObject(r,"Hide original portrait shapes");r.enabled=false;EditorUtility.SetDirty(r);hidden++;}
        EditorUtility.SetDirty(filter);EditorUtility.SetDirty(renderer);Selection.activeGameObject=card;
        EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();
        return "Poster applied to front only; preserved card back, kickstand and interaction. Front triangles="+front.Count/3+" hidden shapes="+hidden;
    }
}
