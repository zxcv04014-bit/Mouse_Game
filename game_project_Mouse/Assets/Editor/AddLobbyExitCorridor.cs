using System;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

// Additive builder: never regenerates the lobby or overwrites an existing corridor.
public static class AddLobbyExitCorridor
{
    const string Folder = "Assets/Model/Environment/MouseLobby/ExitCorridor";
    static Material wall, floor, metal, rust, wood, paper, tape, glow;
    static Transform Group(string name, Transform parent)
    {
        var t = new GameObject(name).transform; t.SetParent(parent, false); return t;
    }
    static GameObject Box(string name, Transform parent, Vector3 p, Vector3 size, Material mat, bool solid = false)
    {
        var o = GameObject.CreatePrimitive(PrimitiveType.Cube); o.name = name;
        o.transform.SetParent(parent, false); o.transform.localPosition = p; o.transform.localScale = size;
        o.GetComponent<Renderer>().sharedMaterial = mat;
        if (!solid) UnityEngine.Object.DestroyImmediate(o.GetComponent<Collider>());
        return o;
    }
    static GameObject Rod(string name, Transform parent, Vector3 a, Vector3 b, float radius, Material mat)
    {
        var o = GameObject.CreatePrimitive(PrimitiveType.Cylinder); o.name = name;
        o.transform.SetParent(parent, false); o.transform.localPosition = (a+b)*.5f;
        o.transform.localRotation = Quaternion.FromToRotation(Vector3.up, (b-a).normalized);
        o.transform.localScale = new Vector3(radius*2, (b-a).magnitude*.5f, radius*2);
        o.GetComponent<Renderer>().sharedMaterial = mat;
        UnityEngine.Object.DestroyImmediate(o.GetComponent<Collider>()); return o;
    }
    static Material Mat(string name, Color color, float metallic = 0, float smooth = .12f)
    {
        var m = new Material(Shader.Find("Universal Render Pipeline/Lit")); m.name = name;
        m.SetColor("_BaseColor",color); m.SetFloat("_Metallic",metallic); m.SetFloat("_Smoothness",smooth);
        AssetDatabase.CreateAsset(m,Folder+"/"+name+".mat"); return m;
    }
    static void Crate(Transform parent, Vector3 position, float scale, float yaw)
    {
        var g = Group("Salvaged wooden crate",parent); g.localPosition=position; g.localRotation=Quaternion.Euler(0,yaw,0);g.localScale=Vector3.one*scale;
        Box("Dark gaps",g,new Vector3(0,.48f,0),new Vector3(1.04f,.96f,.8f),metal);
        for(int i=0;i<5;i++)
        {
            float x=-.44f+i*.22f;
            Box("Front plank "+i,g,new Vector3(x,.48f,-.43f),new Vector3(.205f,.94f,.07f),wood);
            Box("Back plank "+i,g,new Vector3(x,.48f,.43f),new Vector3(.205f,.94f,.07f),wood);
            Box("Lid plank "+i,g,new Vector3(x,.98f,0),new Vector3(.205f,.07f,.9f),wood);
        }
        for(int side=-1;side<=1;side+=2)
        {
            Box("Side panel",g,new Vector3(side*.55f,.48f,0),new Vector3(.07f,.96f,.9f),wood);
            foreach(float y in new[]{.15f,.8f}) Box("Cross brace",g,new Vector3(0,y,side*.48f),new Vector3(1.12f,.12f,.07f),paper);
        }
    }
    static void Carton(Transform parent, Vector3 p, Vector3 size, float yaw, bool open)
    {
        var g=Group(open?"Open cardboard box":"Taped cardboard parcel",parent);g.localPosition=p;g.localRotation=Quaternion.Euler(0,yaw,0);
        Box("Bottom",g,new Vector3(0,.025f,0),new Vector3(size.x,.05f,size.z),paper);
        foreach(int side in new[]{-1,1})
        {
            Box("Side",g,new Vector3(side*size.x*.5f,size.y*.5f,0),new Vector3(.035f,size.y,size.z),paper);
            Box("Side",g,new Vector3(0,size.y*.5f,side*size.z*.5f),new Vector3(size.x,size.y,.035f),paper);
            if(open)
            {
                var flap=Box("Folded flap",g,new Vector3(side*size.x*.69f,size.y-.07f,0),new Vector3(size.x*.42f,.025f,size.z),paper);
                flap.transform.localRotation=Quaternion.Euler(0,0,side*-20);
            }
        }
        if(!open)
        {
            Box("Lid",g,new Vector3(0,size.y,0),new Vector3(size.x,.025f,size.z),paper);
            Box("Packing tape",g,new Vector3(0,size.y+.018f,0),new Vector3(.13f,.012f,size.z+.01f),tape);
        }
        Box("Old label",g,new Vector3(0,size.y*.55f,-size.z*.5f-.022f),new Vector3(size.x*.4f,size.y*.25f,.008f),tape);
    }
    [MenuItem("Tools/Mouse Game/Add Exit Corridor")]
    public static void Menu(){Debug.Log(Run());}
    public static string Run()
    {
        var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if(Application.isPlaying || scene.path!="Assets/Scenes/MouseLobby.unity")throw new InvalidOperationException("Open MouseLobby in edit mode.");
        if(GameObject.Find("Lobby Exit Corridor"))throw new InvalidOperationException("Corridor already exists; preserve Inspector adjustments.");
        if(AssetDatabase.IsValidFolder(Folder))throw new InvalidOperationException("Corridor assets already exist; do not overwrite them.");
        AssetDatabase.CreateFolder("Assets/Model/Environment/MouseLobby","ExitCorridor");
        wall=Mat("Dusty plaster",new Color(.39f,.34f,.27f));floor=Mat("Aged concrete",new Color(.24f,.22f,.18f));
        metal=Mat("Dark iron",new Color(.08f,.09f,.085f),.65f,.25f);rust=Mat("Oxidized copper",new Color(.28f,.14f,.075f),.6f,.2f);
        wood=Mat("Old crate timber",new Color(.38f,.24f,.11f));paper=Mat("Brown cardboard",new Color(.53f,.36f,.19f));
        tape=Mat("Faded paper label",new Color(.72f,.61f,.4f));glow=Mat("Warm lamp glass",new Color(1,.62f,.19f));
        glow.EnableKeyword("_EMISSION");glow.SetColor("_EmissionColor",new Color(1,.49f,.12f)*3);
        // A reusable neutral grain map; variation is material-driven, not baked lighting.
        var tex=new Texture2D(128,128,TextureFormat.RGB24,true);tex.name="Subtle surface grain";
        var pixels=new Color[128*128];var random=new System.Random(37);
        for(int y=0;y<128;y++)for(int x=0;x<128;x++)
        {
            float n=.78f+Mathf.PerlinNoise(x*.07f,y*.07f)*.2f+(float)random.NextDouble()*.06f;
            pixels[y*128+x]=new Color(n,n,n);
        }
        tex.SetPixels(pixels);tex.Apply();tex.wrapMode=TextureWrapMode.Repeat;AssetDatabase.CreateAsset(tex,Folder+"/SurfaceGrain.asset");
        foreach(var m in new[]{wall,floor,rust,wood,paper}){m.SetTexture("_BaseMap",tex);m.SetTextureScale("_BaseMap",new Vector2(3,3));}
        var root=Group("Lobby Exit Corridor",null);
        root.position=new Vector3(-4.47f,0,-9.17f);root.rotation=Quaternion.LookRotation(new Vector3(-.44f,0,-.90f));
        Undo.RegisterCreatedObjectUndo(root.gameObject,"Add lobby exit corridor");
        var structure=Group("Structure - fixed collision",root);
        // Wide vestibule leaves the complete outward door swing unobstructed.
        Box("Vestibule floor",structure,new Vector3(0,-.105f,2.9f),new Vector3(6.1f,.2f,6.4f),floor,true);
        Box("Right turning passage floor",structure,new Vector3(4.45f,-.105f,5.05f),new Vector3(3.2f,.2f,2.1f),floor,true);
        Box("Left wall",structure,new Vector3(-3,2.2f,3),new Vector3(.25f,4.4f,6.3f),wall,true);
        Box("Right entrance wall",structure,new Vector3(3,2.2f,1.85f),new Vector3(.25f,4.4f,3.9f),wall,true);
        Box("Far wall",structure,new Vector3(1.55f,2.2f,6.15f),new Vector3(9.35f,4.4f,.25f),wall,true);
        Box("Bend inner wall",structure,new Vector3(4.6f,2.2f,3.9f),new Vector3(3.45f,4.4f,.25f),wall,true);
        Box("Passage end",structure,new Vector3(6.2f,2.2f,5.05f),new Vector3(.25f,4.4f,2.5f),wall,true);
        Box("Vestibule ceiling",structure,new Vector3(0,4.38f,3),new Vector3(6.3f,.2f,6.5f),wall,true);
        Box("Passage ceiling",structure,new Vector3(4.5f,4.38f,5.05f),new Vector3(3.6f,.2f,2.5f),wall,true);
        var details=Group("Wall framing and floor seams",root);
        for(int i=0;i<4;i++)
        {
            float z=.4f+i*1.8f;
            foreach(int side in new[]{-1,1})
                if(side<0 || i<2)Box("Wall stud",details,new Vector3(side*2.85f,2.15f,z),new Vector3(.1f,4.25f,.15f),wood);
            Box("Ceiling joist",details,new Vector3(0,4.19f,z),new Vector3(5.8f,.2f,.15f),wood);
        }
        Box("Back wall lower trim",details,new Vector3(1.5f,.17f,5.98f),new Vector3(9,.28f,.1f),wood);
        var pipes=Group("Utility pipes",root);
        Rod("Long supply pipe",pipes,new Vector3(-2.65f,3.3f,.3f),new Vector3(-2.65f,3.3f,5.6f),.13f,rust);
        Rod("Rear supply pipe",pipes,new Vector3(-2.65f,3.3f,5.6f),new Vector3(5.8f,3.3f,5.6f),.13f,rust);
        Rod("Vertical downpipe",pipes,new Vector3(-2.65f,.15f,5.6f),new Vector3(-2.65f,3.3f,5.6f),.13f,rust);
        foreach(float z in new[]{1.1f,3.5f,5.2f})
        {
            Rod("Pipe sleeve",pipes,new Vector3(-2.65f,3.3f,z-.055f),new Vector3(-2.65f,3.3f,z+.055f),.18f,metal);
            Box("Pipe wall bracket",pipes,new Vector3(-2.82f,3.3f,z),new Vector3(.28f,.35f,.12f),metal);
        }
        // Small pressure wheel and capped junction break up the long silhouette.
        Rod("Valve stem",pipes,new Vector3(-2.65f,1.8f,5.6f),new Vector3(-2.3f,1.8f,5.6f),.045f,metal);
        Rod("Valve hub",pipes,new Vector3(-2.3f,1.8f,5.6f),new Vector3(-2.25f,1.8f,5.6f),.19f,rust);
        var storage=Group("Storage props - decorative",root);
        Crate(storage,new Vector3(-2,.03f,4.7f),1.05f,-8);Crate(storage,new Vector3(-2,1.08f,4.7f),.78f,8);
        Carton(storage,new Vector3(.45f,.03f,5.35f),new Vector3(1.05f,.8f,.8f),-12,true);
        Carton(storage,new Vector3(1.7f,.03f,5.35f),new Vector3(.8f,.6f,.7f),9,false);
        var sheet=Box("Leaning corrugated sheet",storage,new Vector3(-2.56f,1.1f,3.95f),new Vector3(.035f,2.1f,1.1f),paper);
        sheet.transform.localRotation=Quaternion.Euler(0,-10,-12);
        var lights=Group("Lighting",root);
        Box("Lamp wall plate",lights,new Vector3(2.1f,2.8f,5.93f),new Vector3(.44f,.65f,.12f),metal);
        Rod("Warm utility lamp",lights,new Vector3(2.1f,2.55f,5.76f),new Vector3(2.1f,3.03f,5.76f),.13f,glow);
        foreach(float y in new[]{2.54f,3.04f})Rod("Lamp end cap",lights,new Vector3(2.1f,y-.025f,5.76f),new Vector3(2.1f,y+.025f,5.76f),.17f,metal);
        for(int i=0;i<4;i++){float a=i*Mathf.PI*.5f;var d=new Vector3(Mathf.Cos(a)*.16f,0,Mathf.Sin(a)*.16f);Rod("Lamp cage",lights,new Vector3(2.1f,2.54f,5.76f)+d,new Vector3(2.1f,3.04f,5.76f)+d,.012f,metal);}
        Point(lights,"Warm light around corner",new Vector3(3.6f,2.7f,4.9f),new Color(1,.66f,.31f),5,6.5f);
        Point(lights,"Lamp spill",new Vector3(2.1f,2.75f,5.35f),new Color(1,.73f,.44f),3,5);
        Point(lights,"Entrance soft fill",new Vector3(0,3.2f,1.7f),new Color(.67f,.72f,.77f),1.3f,5);
        PrefabUtility.SaveAsPrefabAssetAndConnect(root.gameObject,"Assets/Prefabs/Environment/MouseLobbyExitCorridor.prefab",InteractionMode.AutomatedAction);
        EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();
        return "Added editable exit corridor without changing door, exit trigger, or existing lobby objects.";
    }
    static void Point(Transform parent,string name,Vector3 p,Color c,float intensity,float range)
    {
        var t=Group(name,parent);t.localPosition=p;var l=t.gameObject.AddComponent<Light>();l.type=LightType.Point;l.color=c;l.intensity=intensity;l.range=range;l.shadows=LightShadows.None;
    }
}
