using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

// Existing table art refinement; its network root and physics shape stay intact.
public static class RefineLobbyTinTable
{
    const string Folder="Assets/Model/Environment/MouseLobby/TinTable";
    static Material tin,edge;
    static Transform root;
    static Vector2 Outline(int i,float x,float z,float radius)
    {
        int corner=i/17;float a=(corner*90+i%17*90f/16)*Mathf.Deg2Rad;
        float cx=(corner==0||corner==3)?x-radius:-x+radius;
        float cz=(corner<2)?z-radius:-z+radius;
        return new Vector2(cx+Mathf.Cos(a)*radius,cz+Mathf.Sin(a)*radius);
    }
    static Mesh Surface(string name,float x,float z,float radius,float low,float high,bool cap)
    {
        var v=new List<Vector3>();var triangles=new List<int>();var uv=new List<Vector2>();
        for(int y=0;y<2;y++)for(int i=0;i<68;i++)
        {var p=Outline(i,x,z,radius);v.Add(new Vector3(p.x,y==0?low:high,p.y));uv.Add(new Vector2(i/68f,y));}
        for(int i=0;i<68;i++)
        {int n=(i+1)%68;triangles.AddRange(new[]{i,i+68,n+68,i,n+68,n});}
        if(cap)
        {
            // Separate cap vertices keep the rolled side and lid normals crisp.
            for(int y=0;y<2;y++)
            {
                int c=v.Count;v.Add(new Vector3(0,y==0?low:high,0));uv.Add(new Vector2(.5f,.5f));
                for(int i=0;i<68;i++){var p=Outline(i,x,z,radius);v.Add(new Vector3(p.x,y==0?low:high,p.y));uv.Add(new Vector2(p.x/(x*2)+.5f,p.y/(z*2)+.5f));}
                for(int i=0;i<68;i++){int a=c+1+i,b=c+1+(i+1)%68;triangles.AddRange(y==0?new[]{c,a,b}:new[]{c,b,a});}
            }
        }
        var m=new Mesh{name=name};m.SetVertices(v);m.SetUVs(0,uv);m.SetTriangles(triangles,0);m.RecalculateNormals();m.RecalculateBounds();return m;
    }
    static Mesh Roll(string name,float x,float z,float radius,float y,float tube)
    {
        var v=new List<Vector3>();var uv=new List<Vector2>();var tri=new List<int>();
        const int sides=10;
        for(int i=0;i<68;i++)
        {
            var p=Outline(i,x,z,radius);int corner=i/17;float a=(corner*90+i%17*90f/16)*Mathf.Deg2Rad;
            var outward=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
            for(int j=0;j<=sides;j++){float b=j*Mathf.PI*2/sides;v.Add(new Vector3(p.x,y,p.y)+tube*(Mathf.Cos(b)*outward+Mathf.Sin(b)*Vector3.up));uv.Add(new Vector2(i/68f,j/(float)sides));}
        }
        for(int i=0;i<68;i++)for(int j=0;j<sides;j++){int a=i*(sides+1)+j,b=((i+1)%68)*(sides+1)+j;tri.AddRange(new[]{a,b+1,b,a,a+1,b+1});}
        var m=new Mesh{name=name};m.SetVertices(v);m.SetUVs(0,uv);m.SetTriangles(tri,0);m.RecalculateNormals();m.RecalculateBounds();return m;
    }
    static void Part(string name,Mesh mesh,Material mat)
    {
        AssetDatabase.CreateAsset(mesh,Folder+"/"+name+".asset");var o=new GameObject(name);o.transform.SetParent(root,false);
        o.AddComponent<MeshFilter>().sharedMesh=mesh;o.AddComponent<MeshRenderer>().sharedMaterial=mat;
    }
    static Material Mat(string name,Color c,float metallic,float smooth)
    {
        var m=new Material(Shader.Find("Universal Render Pipeline/Lit")){name=name};m.SetColor("_BaseColor",c);m.SetFloat("_Metallic",metallic);m.SetFloat("_Smoothness",smooth);AssetDatabase.CreateAsset(m,Folder+"/"+name+".mat");return m;
    }
    [MenuItem("Tools/Mouse Game/Refine Existing Tin Table")]
    public static void Menu(){Debug.Log(Run());}
    public static string Run()
    {
        var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if(Application.isPlaying||scene.path!="Assets/Scenes/MouseLobby.unity")throw new InvalidOperationException("Open MouseLobby in edit mode.");
        var table=GameObject.Find("Briefing table");
        if(!table||GameObject.Find("Rounded tin table details")||AssetDatabase.IsValidFolder(Folder))throw new InvalidOperationException("Missing table or refinement already exists; preserve edits.");
        AssetDatabase.CreateFolder("Assets/Model/Environment/MouseLobby","TinTable");
        tin=Mat("Worn brushed tin",new Color(.43f,.47f,.46f),.72f,.3f);edge=Mat("Polished rolled seam",new Color(.6f,.63f,.61f),.82f,.48f);
        root=new GameObject("Rounded tin table details").transform;root.SetParent(table.transform,true);root.position=new Vector3(.975f,0,.3f);root.rotation=Quaternion.identity;
        // Cancel imported FBX scale so authored dimensions are in Unity metres.
        var s=table.transform.lossyScale;root.localScale=new Vector3(1/s.x,1/s.y,1/s.z);
        Undo.RegisterCreatedObjectUndo(root.gameObject,"Refine tin table");
        Part("Rounded sardine tin body",Surface("Tin body",2.06f,1.39f,.58f,.05f,1.27f,true),tin);
        Part("Recessed stamped lid",Surface("Pressed lid",2.03f,1.36f,.57f,1.27f,1.335f,true),tin);
        Part("Upper rolled can seam",Roll("Upper seam",2.095f,1.425f,.59f,1.3f,.045f),edge);
        Part("Lower rolled can seam",Roll("Lower seam",2.075f,1.405f,.59f,.075f,.045f),edge);
        foreach(float y in new[]{.17f,.235f,1.06f,1.125f})Part("Pressed side rib "+y.ToString("0.000",System.Globalization.CultureInfo.InvariantCulture),Roll("Side rib",2.055f,1.385f,.58f,y,.018f),tin);
        Part("Lid pressed groove",Roll("Lid groove",1.94f,1.27f,.55f,1.333f,.007f),edge);
        foreach(var r in table.GetComponentsInChildren<Renderer>(true))
        {
            if(r.transform.IsChildOf(root))continue;
            if(r.name=="Sardine tin body"||r.name=="Inset lid"||r.name=="Tin lid rolled edge"||r.name=="Rolled lower edge"||r.name.StartsWith("Table corner rivet"))
            {Undo.RecordObject(r,"Preserve original table art hidden");r.enabled=false;EditorUtility.SetDirty(r);}
            if(r.name=="Tin pull ring")
            {
                Undo.RecordObject(r.transform,"Place pull tab beside map");
                r.transform.position=new Vector3(2.82f,1.37f,-.65f);r.transform.localScale*=.78f;r.sharedMaterial=edge;EditorUtility.SetDirty(r);EditorUtility.SetDirty(r.transform);
            }
        }
        Selection.activeGameObject=root.gameObject;EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();
        return "Rounded can body, rolled seams and ribs added; retained label, table physics/network root and tabletop props.";
    }
}
