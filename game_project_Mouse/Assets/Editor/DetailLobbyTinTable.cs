using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

public static class DetailLobbyTinTable
{
    const string Folder="Assets/Model/Environment/MouseLobby/TinTable";
    static Transform root;
    static Material paper,oxidation;
    static Mesh Mesh(string name,List<Vector3> v,List<int> triangles,List<Vector2> uv=null)
    {
        var m=new Mesh{name=name};m.SetVertices(v);m.SetTriangles(triangles,0);if(uv!=null)m.SetUVs(0,uv);m.RecalculateNormals();m.RecalculateBounds();return m;
    }
    static GameObject Part(string name,Mesh mesh,Material mat)
    {
        AssetDatabase.CreateAsset(mesh,Folder+"/"+name+".asset");var o=new GameObject(name);o.transform.SetParent(root,false);
        o.AddComponent<MeshFilter>().sharedMesh=mesh;o.AddComponent<MeshRenderer>().sharedMaterial=mat;return o;
    }
    static Material Mat(string name,Color color,float metal,float smooth)
    {
        var m=new Material(Shader.Find("Universal Render Pipeline/Lit")){name=name};m.SetColor("_BaseColor",color);m.SetFloat("_Metallic",metal);m.SetFloat("_Smoothness",smooth);AssetDatabase.CreateAsset(m,Folder+"/"+name+".mat");return m;
    }
    static Mesh Tab()
    {
        var v=new List<Vector3>();var uv=new List<Vector2>();var tri=new List<int>();
        const int n=64;
        // Four rings: inner/outer on underside and top, with a real opening.
        for(int ring=0;ring<4;ring++)for(int i=0;i<n;i++)
        {
            float a=i*Mathf.PI*2/n;bool outer=ring%2==1;
            float x=Mathf.Cos(a)*(outer?.18f:.105f),z=Mathf.Sin(a)*(outer?.27f:.155f);
            v.Add(new Vector3(1.845f+x,1.35f+(ring>=2?.026f:0),-.95f+z));uv.Add(new Vector2(x*2+.5f,z*2+.5f));
        }
        for(int i=0;i<n;i++)
        {
            int j=(i+1)%n;
            tri.AddRange(new[]{2*n+i,2*n+j,3*n+j,2*n+i,3*n+j,3*n+i});
            tri.AddRange(new[]{i,n+j,j,i,n+i,n+j});
            tri.AddRange(new[]{n+i,3*n+j,n+j,n+i,3*n+i,3*n+j});
            tri.AddRange(new[]{i,j,2*n+j,i,2*n+j,2*n+i});
        }
        return Mesh("Flat pull tab",v,tri,uv);
    }
    static Mesh TornLabel(Mesh original)
    {
        var points=new[]{new Vector2(-1,-.94f),new Vector2(-.8f,-1),new Vector2(-.74f,-.94f),new Vector2(-.67f,-1),new Vector2(-.32f,-.98f),new Vector2(-.27f,-.91f),new Vector2(-.22f,-1),new Vector2(.43f,-1),new Vector2(.48f,-.93f),new Vector2(.54f,-1),new Vector2(.91f,-.96f),new Vector2(1,-.75f),new Vector2(.98f,.13f),new Vector2(.94f,.21f),new Vector2(1,.3f),new Vector2(.98f,.73f),new Vector2(.87f,1),new Vector2(.39f,.97f),new Vector2(.33f,.91f),new Vector2(.27f,1),new Vector2(-.32f,.98f),new Vector2(-.38f,.92f),new Vector2(-.45f,1),new Vector2(-.91f,.98f),new Vector2(-1,.8f),new Vector2(-.96f,.21f),new Vector2(-1,.12f)};
        Vector2 min=Vector2.one*float.MaxValue,max=Vector2.one*float.MinValue;
        foreach(var p in original.uv){min=Vector2.Min(min,p);max=Vector2.Max(max,p);}
        var v=new List<Vector3>{new Vector3(0,.6f,1.413f)};var uv=new List<Vector2>{(min+max)*.5f};var tri=new List<int>();
        foreach(var p in points){v.Add(new Vector3(p.x*1.43f,.6f+p.y*.32f,1.413f));uv.Add(new Vector2(Mathf.Lerp(min.x,max.x,p.x*.5f+.5f),Mathf.Lerp(min.y,max.y,p.y*.5f+.5f)));}
        for(int i=0;i<points.Length;i++)tri.AddRange(new[]{0,i+1,(i+1)%points.Length+1});
        return Mesh("Chipped paper label",v,tri,uv);
    }
    static void Ring(string name,float x,float z,float r,float y,float tube,Material mat)
    {
        var method=typeof(RefineLobbyTinTable).GetMethod("Roll",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
        Part(name,(Mesh)method.Invoke(null,new object[]{name,x,z,r,y,tube}),mat);
    }
    static void Cube(string name,Vector3 p,Vector3 size,Material mat)
    {
        var o=GameObject.CreatePrimitive(PrimitiveType.Cube);o.name=name;o.transform.SetParent(root,false);o.transform.localPosition=p;o.transform.localScale=size;
        o.GetComponent<Renderer>().sharedMaterial=mat;UnityEngine.Object.DestroyImmediate(o.GetComponent<Collider>());
    }
    [MenuItem("Tools/Mouse Game/Add Tin Table Surface Details")]
    public static void Menu(){Debug.Log(Run());}
    public static string Run()
    {
        var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if(Application.isPlaying||scene.path!="Assets/Scenes/MouseLobby.unity")throw new InvalidOperationException("Open MouseLobby in edit mode.");
        var existing=GameObject.Find("Rounded tin table details");
        if(!existing||GameObject.Find("Tin wear and stamped details"))throw new InvalidOperationException("Missing base or detail already applied.");
        var tex=AssetDatabase.LoadAssetAtPath<Texture2D>(Folder+"/TinWear.png");if(!tex)throw new InvalidOperationException("Import TinWear texture first.");
        var importer=(TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(tex));importer.wrapMode=TextureWrapMode.Repeat;importer.mipmapEnabled=true;importer.anisoLevel=8;importer.filterMode=FilterMode.Trilinear;importer.maxTextureSize=2048;importer.textureCompression=TextureImporterCompression.CompressedHQ;importer.SaveAndReimport();
        var tin=AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Worn brushed tin.mat");var edge=AssetDatabase.LoadAssetAtPath<Material>(Folder+"/Polished rolled seam.mat");
        foreach(var m in new[]{tin,edge}){Undo.RecordObject(m,"Add tin surface wear");m.SetTexture("_BaseMap",tex);m.SetColor("_BaseColor",Color.white);m.SetTextureScale("_BaseMap",new Vector2(3,1));EditorUtility.SetDirty(m);}
        tin.SetFloat("_Smoothness",.26f);edge.SetFloat("_Smoothness",.43f);
        root=new GameObject("Tin wear and stamped details").transform;root.SetParent(existing.transform,false);Undo.RegisterCreatedObjectUndo(root.gameObject,"Detail tin table");
        paper=Mat("Exposed label paper",new Color(.6f,.51f,.33f),0,.08f);paper.SetFloat("_Cull",0);oxidation=Mat("Seam patina",new Color(.17f,.16f,.12f),.45f,.15f);
        Ring("Fine opening score",2.018f,1.348f,.57f,1.341f,.004f,oxidation);
        Ring("Upper seam patina",2.078f,1.408f,.59f,1.25f,.009f,oxidation);
        Ring("Lower seam patina",2.067f,1.397f,.59f,.123f,.007f,oxidation);
        Part("Flat stamped pull tab",Tab(),edge);
        Cube("Tab hinge",new Vector3(1.845f,1.35f,-.68f),new Vector3(.12f,.025f,.16f),edge);
        var rivet=GameObject.CreatePrimitive(PrimitiveType.Sphere);rivet.name="Pull tab rivet";rivet.transform.SetParent(root,false);rivet.transform.localPosition=new Vector3(1.845f,1.369f,-.64f);rivet.transform.localScale=new Vector3(.085f,.025f,.085f);rivet.GetComponent<Renderer>().sharedMaterial=edge;UnityEngine.Object.DestroyImmediate(rivet.GetComponent<Collider>());
        var oldRing=GameObject.Find("Tin pull ring").GetComponent<Renderer>();Undo.RecordObject(oldRing,"Preserve old pull ring");oldRing.enabled=false;EditorUtility.SetDirty(oldRing);
        var oldLabel=GameObject.Find("Old red sardine label").GetComponent<Renderer>();
        Part("Torn vintage sardine label",TornLabel(oldLabel.GetComponent<MeshFilter>().sharedMesh),oldLabel.sharedMaterial);
        Undo.RecordObject(oldLabel,"Preserve original red label");oldLabel.enabled=false;EditorUtility.SetDirty(oldLabel);
        // Small peeled corner: paper underside bends away from the printed face.
        Part("Peeled paper corner",Mesh("Lifted label corner",new List<Vector3>{new Vector3(1.24f,.905f,1.418f),new Vector3(1.4f,.85f,1.418f),new Vector3(1.36f,.775f,1.475f)},new List<int>{0,2,1}),paper);
        // Edge loss, not decorative pinstripes: short irregular exposed paper flakes.
        var flakes=new List<Vector3>();var triangles=new List<int>();var random=new System.Random(84);
        for(int i=0;i<30;i++)
        {
            float x=-1.33f+(float)random.NextDouble()*2.65f;bool top=i%2==0;
            float y=top?.904f:.298f;float width=.014f+(float)random.NextDouble()*.055f;float depth=.006f+(float)random.NextDouble()*.025f;
            int n=flakes.Count;flakes.Add(new Vector3(x,y,1.416f));flakes.Add(new Vector3(x+width,y-.006f,1.416f));flakes.Add(new Vector3(x+width*.35f,y+(top?-depth:depth),1.416f));triangles.AddRange(top?new[]{n,n+2,n+1}:new[]{n,n+1,n+2});
        }
        Part("Worn paper edge flakes",Mesh("Label edge wear",flakes,triangles),paper);
        foreach(var name in new[]{"Worn paper edge flakes","Peeled paper corner"})
            GameObject.Find(name).GetComponent<Renderer>().shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
        var groove=GameObject.Find("Lid pressed groove");
        if(groove)groove.transform.localPosition=Vector3.up*.009f;
        Selection.activeGameObject=root.gameObject;EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();
        return "Applied tin wear, opening score, seam patina, stamped tab, rivet and chipped/peeled label. No physics changes.";
    }
}
