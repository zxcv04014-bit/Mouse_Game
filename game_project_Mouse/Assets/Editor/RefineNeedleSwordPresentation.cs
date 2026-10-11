using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class RefineNeedleSwordPresentation
{
    const string Folder="Assets/Model/Weapons/Materials";
    const string MeshPath=Folder+"/NeedleSword_CleanSurface.asset";
    static Material Material(string name,Color color,float metallic,float smoothness)
    {
        var m=new Material(Shader.Find("Universal Render Pipeline/Lit")){name=name};
        m.SetColor("_BaseColor",color);m.SetFloat("_Metallic",metallic);m.SetFloat("_Smoothness",smoothness);
        AssetDatabase.CreateAsset(m,Folder+"/"+name+".mat");return m;
    }
    static Vector3 Grip(Mesh m)
    {var p=m.bounds.center;p.x=Mathf.Lerp(m.bounds.min.x,m.bounds.max.x,.11f);return p;}
    static void Apply(MeshFilter f,Mesh mesh,Material[] materials)
    {
        // Keep the grip fixed while enlarging the blade and guard. Never move the character's hand socket.
        var grip=f.transform.TransformPoint(Grip(f.sharedMesh));
        f.transform.localScale*=1.12f;f.transform.position+=grip-f.transform.TransformPoint(Grip(f.sharedMesh));
        f.sharedMesh=mesh;f.GetComponent<MeshRenderer>().sharedMaterials=materials;
    }
    [MenuItem("Tools/Mouse Game/Refine Needle Sword Surface And Size")]
    public static void Menu(){Debug.Log(Run());}
    public static string Run()
    {
        var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if(Application.isPlaying||scene.path!="Assets/Scenes/MouseLobby.unity")throw new InvalidOperationException("Open MouseLobby in edit mode.");
        if(AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath))throw new InvalidOperationException("Already refined; adjust prefab transforms/materials in Inspector.");
        var root=GameObject.Find("Sword and Shield Equipment Rack");
        var display=root.transform.Find("Display equipment - visual only/Needle sword display").GetComponentInChildren<MeshFilter>();
        var source=display.sharedMesh;var mesh=UnityEngine.Object.Instantiate(source);mesh.name="Needle sword - steel blade and wrapped grip";
        var vertices=mesh.vertices;var original=mesh.triangles;var steel=new List<int>();var grip=new List<int>();
        for(int i=0;i<original.Length;i+=3)
        {
            float x=(vertices[original[i]].x+vertices[original[i+1]].x+vertices[original[i+2]].x)/3;
            float h=Mathf.InverseLerp(mesh.bounds.min.x,mesh.bounds.max.x,x);
            var target=h>.055f&&h<.18f?grip:steel;
            target.Add(original[i]);target.Add(original[i+1]);target.Add(original[i+2]);
        }
        mesh.subMeshCount=2;mesh.SetTriangles(steel,0);mesh.SetTriangles(grip,1);mesh.RecalculateBounds();
        AssetDatabase.CreateAsset(mesh,MeshPath);
        var materials=new[]{Material("NeedleSword_BrushedSteel",new Color(.58f,.63f,.68f),.8f,.42f),Material("NeedleSword_DarkGrip",new Color(.115f,.055f,.025f),0,.28f)};
        // Save the explicit player override before changing the shared weapon prefab: enlarge each only once.
        foreach(var path in new[]{"Assets/Prefabs/NetworkMouse.prefab","Assets/Prefabs/Weapons/NeedleSword.prefab"})
        {
            var prefab=PrefabUtility.LoadPrefabContents(path);
            try
            {
                var f=prefab.GetComponentsInChildren<MeshFilter>(true).First(x=>x.name=="Needle_Sword");
                Apply(f,mesh,materials);PrefabUtility.SaveAsPrefabAsset(prefab,path);
            }
            finally{PrefabUtility.UnloadPrefabContents(prefab);}
        }
        Undo.RegisterFullObjectHierarchyUndo(root,"Refine mannequin sword");Apply(display,mesh,materials);
        PrefabUtility.ApplyPrefabInstance(root,InteractionMode.AutomatedAction);
        EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();
        return "Sword enlarged 12% at fixed grip; clean steel/grip materials replace patchy atlas on player, weapon prefab and mannequin. Triangles: "+steel.Count/3+" steel, "+grip.Count/3+" grip.";
    }
}
