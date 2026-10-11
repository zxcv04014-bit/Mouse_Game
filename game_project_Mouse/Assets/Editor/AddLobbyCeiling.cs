using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.Rendering;

public static class AddLobbyCeiling
{
    const string Folder = "Assets/Model/Environment/MouseLobby";
    static readonly List<Vector3> Vertices = new List<Vector3>();
    static readonly List<Vector2> UVs = new List<Vector2>();
    static readonly List<int>[] Triangles = {new List<int>(), new List<int>()};
    static int Vertex(Vector3 p, int material)
    {
        int tile = material == 0 ? 14 : 16;
        UVs.Add(new Vector2((tile%4+.02f+(p.x/16.4f+.5f)*.96f)/4f,(tile/4+.02f+(p.z/16.4f+.5f)*.96f)/5f));
        Vertices.Add(p); return Vertices.Count-1;
    }
    static void Quad(int a,int b,int c,int d,int mat) {Triangles[mat].AddRange(new[]{a,b,c,a,c,d});}
    static void Ring(float radius, float height, float tube)
    {
        int start=Vertices.Count;
        for(int i=0;i<=96;i++) for(int j=0;j<=8;j++)
        {
            float a=i*Mathf.PI*2/96,b=j*Mathf.PI*2/8;float r=radius+tube*Mathf.Cos(b);
            Vertex(new Vector3(r*Mathf.Cos(a),height+tube*Mathf.Sin(b),r*Mathf.Sin(a)),1);
        }
        for(int i=0;i<96;i++)for(int j=0;j<8;j++){int a=start+i*9+j;Quad(a,a+1,a+10,a+9,1);}
    }
    [MenuItem("Tools/Mouse Game/Add Lobby Ceiling")]
    public static void Menu() {Debug.Log(Run());}
    public static string Run()
    {
        var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if(Application.isPlaying || scene.path!="Assets/Scenes/MouseLobby.unity")throw new InvalidOperationException("Open MouseLobby in edit mode.");
        if(GameObject.Find("Cookie Tin Ceiling"))throw new InvalidOperationException("Ceiling already exists; preserve Inspector edits.");
        Vertices.Clear();UVs.Clear();foreach(var t in Triangles)t.Clear();
        // Slightly domed, closed tin lid. Wall height is 5.25m.
        for(int side=0;side<2;side++)
        {
            int center=Vertex(new Vector3(0,5.6f+side*.14f,0),0),start=Vertices.Count;
            for(int i=0;i<=96;i++){float a=i*Mathf.PI*2/96;Vertex(new Vector3(8.08f*Mathf.Cos(a),5.25f+side*.14f,8.08f*Mathf.Sin(a)),0);}
            for(int i=0;i<96;i++)Triangles[0].AddRange(side==0?new[]{center,start+i,start+i+1}:new[]{center,start+i+1,start+i});
        }
        // Outer vertical edge, connecting the two caps.
        for(int i=0;i<96;i++)Quad(1+i,99+i,100+i,2+i,0);
        Ring(8.08f,5.32f,.085f);Ring(7.55f,5.273f,.025f);Ring(4.2f,5.418f,.018f);
        var mesh=new Mesh{name="Pressed tin ceiling"};mesh.SetVertices(Vertices);mesh.SetUVs(0,UVs);mesh.subMeshCount=2;
        for(int i=0;i<2;i++)mesh.SetTriangles(Triangles[i],i);mesh.RecalculateNormals();mesh.RecalculateBounds();
        AssetDatabase.CreateAsset(mesh,Folder+"/MouseLobby_Ceiling.asset");
        var sourceNames=new[]{"Tin _ mottled dark bronze","Worn amber rim"};var mats=new Material[2];
        for(int i=0;i<2;i++)
        {
            mats[i]=new Material(AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Materials/"+sourceNames[i]+".mat"));mats[i].name="Ceiling "+i;
            mats[i].SetFloat("_Surface",1);mats[i].SetFloat("_Blend",0);mats[i].SetFloat("_SrcBlend",(float)BlendMode.SrcAlpha);mats[i].SetFloat("_DstBlend",(float)BlendMode.OneMinusSrcAlpha);
            mats[i].SetFloat("_ZWrite",0);mats[i].EnableKeyword("_SURFACE_TYPE_TRANSPARENT");mats[i].SetOverrideTag("RenderType","Transparent");mats[i].renderQueue=(int)RenderQueue.Transparent;
            AssetDatabase.CreateAsset(mats[i],Folder+"/Materials/Ceiling_"+i+".mat");
        }
        var roof=new GameObject("Cookie Tin Ceiling");roof.AddComponent<MeshFilter>().sharedMesh=mesh;var renderer=roof.AddComponent<MeshRenderer>();renderer.sharedMaterials=mats;
        // Room lighting is authored as an indoor fill; don't black it out with exterior sun shadows.
        renderer.shadowCastingMode=ShadowCastingMode.Off;
        roof.AddComponent<MeshCollider>().sharedMesh=mesh;roof.AddComponent<LobbyCeilingVisibility>();
        PrefabUtility.SaveAsPrefabAsset(roof,"Assets/Prefabs/Environment/MouseLobbyCeiling.prefab");
        EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();
        return "Added closed tin ceiling, amber rolled rims, solid roof collider and local camera fade.";
    }
}
