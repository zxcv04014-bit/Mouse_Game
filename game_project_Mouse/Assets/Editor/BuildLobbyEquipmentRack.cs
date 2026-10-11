using System;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;

public static class BuildLobbyEquipmentRack
{
    const string Folder="Assets/Model/Environment/MouseLobby/EquipmentRack";
    static Material wood,iron,brass;
    static Transform Group(string name,Transform parent)
    {var t=new GameObject(name).transform;t.SetParent(parent,false);return t;}
    static GameObject Box(string name,Transform parent,Vector3 p,Vector3 s,Material mat)
    {
        var o=GameObject.CreatePrimitive(PrimitiveType.Cube);o.name=name;o.transform.SetParent(parent,false);o.transform.localPosition=p;o.transform.localScale=s;
        o.GetComponent<Renderer>().sharedMaterial=mat;UnityEngine.Object.DestroyImmediate(o.GetComponent<Collider>());return o;
    }
    static void Rod(string name,Transform parent,Vector3 a,Vector3 b,float radius,Material mat)
    {
        var o=GameObject.CreatePrimitive(PrimitiveType.Cylinder);o.name=name;o.transform.SetParent(parent,false);o.transform.localPosition=(a+b)*.5f;
        o.transform.localRotation=Quaternion.FromToRotation(Vector3.up,(b-a).normalized);o.transform.localScale=new Vector3(radius*2,(b-a).magnitude*.5f,radius*2);
        o.GetComponent<Renderer>().sharedMaterial=mat;UnityEngine.Object.DestroyImmediate(o.GetComponent<Collider>());
    }
    static Material Mat(string name,Color c,float metal,float smooth)
    {
        var m=new Material(Shader.Find("Universal Render Pipeline/Lit")){name=name};m.SetColor("_BaseColor",c);m.SetFloat("_Metallic",metal);m.SetFloat("_Smoothness",smooth);AssetDatabase.CreateAsset(m,Folder+"/"+name+".mat");return m;
    }
    static void DisplaySocket(Transform source,Transform parent,string name,Vector3 center,float size,bool shield)
    {
        // Copy only render geometry, never scripts, network identities or weapon collision.
        var display=new GameObject(name).transform;
        foreach(var f in source.GetComponentsInChildren<MeshFilter>(true))
        {
            var renderer=f.GetComponent<MeshRenderer>();if(!renderer||!renderer.enabled||!f.sharedMesh)continue;
            var piece=new GameObject(f.name).transform;piece.SetParent(display,false);
            piece.SetPositionAndRotation(f.transform.position,f.transform.rotation);piece.localScale=f.transform.lossyScale;
            piece.gameObject.AddComponent<MeshFilter>().sharedMesh=f.sharedMesh;
            piece.gameObject.AddComponent<MeshRenderer>().sharedMaterials=renderer.sharedMaterials;
        }
        if(display.childCount==0)throw new InvalidOperationException("No display mesh in "+source.name);
        var first=source.GetComponentInChildren<MeshFilter>(true);
        var s=first.sharedMesh.bounds.size;int axis=s.x>s.y&&s.x>s.z?0:s.y>s.z?1:2;var direction=Vector3.zero;direction[axis]=1;
        var from=shield?source.GetChild(0).TransformDirection(Vector3.down):first.transform.TransformDirection(direction);
        display.rotation=Quaternion.FromToRotation(from,shield?Vector3.forward:Vector3.up);
        if(!shield)display.rotation=Quaternion.AngleAxis(-8,Vector3.forward)*Quaternion.AngleAxis(90,Vector3.up)*display.rotation;
        var renderers=display.GetComponentsInChildren<Renderer>();Bounds b=renderers[0].bounds;foreach(var r in renderers)b.Encapsulate(r.bounds);
        float longest=Mathf.Max(b.size.x,Mathf.Max(b.size.y,b.size.z));display.localScale=Vector3.one*(size/longest);
        b=renderers[0].bounds;foreach(var r in renderers)b.Encapsulate(r.bounds);
        display.position=center-b.center;display.SetParent(parent,false);
    }
    static void Label(Transform root,string text,Vector3 p,float size)
    {
        var t=Group(text,root);t.localPosition=p;t.localRotation=Quaternion.Euler(0,180,0);
        var label=t.gameObject.AddComponent<TextMesh>();label.text=text;label.anchor=TextAnchor.MiddleCenter;label.alignment=TextAlignment.Center;
        label.characterSize=size;label.fontSize=64;label.color=new Color(.92f,.78f,.5f);label.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.GetComponent<MeshRenderer>().sharedMaterial=label.font.material;
    }
    [MenuItem("Tools/Mouse Game/Add Shared Sword Shield Rack")]
    public static void Menu(){Debug.Log(Run());}
    public static string Run()
    {
        var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if(Application.isPlaying||scene.path!="Assets/Scenes/MouseLobby.unity")throw new InvalidOperationException("Open MouseLobby in edit mode.");
        if(GameObject.Find("Sword and Shield Equipment Rack")||AssetDatabase.IsValidFolder(Folder))throw new InvalidOperationException("Rack exists; preserve Inspector edits.");
        var player=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab");
        var sword=player.GetComponentsInChildren<Transform>(true).First(t=>t.name=="RightHandWeaponSocket");
        var shield=player.GetComponentsInChildren<Transform>(true).First(t=>t.name=="LeftHandShieldSocket");
        AssetDatabase.CreateFolder("Assets/Model/Environment/MouseLobby","EquipmentRack");
        wood=Mat("Salvaged dark timber",new Color(.25f,.14f,.065f),0,.12f);iron=Mat("Blackened iron hooks",new Color(.09f,.1f,.09f),.7f,.3f);brass=Mat("Warm worn brass",new Color(.48f,.29f,.1f),.65f,.35f);
        var grain=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Model/Environment/MouseLobby/ExitCorridor/SurfaceGrain.asset");
        if(grain){wood.SetTexture("_BaseMap",grain);wood.SetTextureScale("_BaseMap",new Vector2(1,4));}
        var root=Group("Sword and Shield Equipment Rack",null);Undo.RegisterCreatedObjectUndo(root.gameObject,"Add equipment rack");
        root.position=new Vector3(-5.25f,0,-4.65f);root.rotation=Quaternion.LookRotation(new Vector3(5.25f,0,4.65f));
        var frame=Group("Timber frame",root);
        for(int i=0;i<3;i++)Box("Backboard plank "+(i+1),frame,new Vector3((i-1)*.71f,1.35f,-.22f),new Vector3(.69f,2.18f,.13f),wood);
        foreach(int side in new[]{-1,1})
        {
            Box("Side post",frame,new Vector3(side*1.12f,1.19f,-.15f),new Vector3(.13f,2.38f,.18f),wood);
            Box("Stable foot",frame,new Vector3(side*1.02f,.075f,0),new Vector3(.28f,.15f,.7f),wood);
            foreach(float y in new[]{.4f,2.2f})Rod("Brass nail",frame,new Vector3(side*.99f,y,-.12f),new Vector3(side*.99f,y,-.08f),.028f,brass);
        }
        Box("Top rail",frame,new Vector3(0,2.42f,-.15f),new Vector3(2.4f,.17f,.23f),wood);
        Box("Lower brace",frame,new Vector3(0,.3f,-.12f),new Vector3(2.2f,.16f,.19f),wood);
        Box("Upper iron band",frame,new Vector3(0,2.17f,-.135f),new Vector3(2.1f,.045f,.04f),iron);
        var gear=Group("Display equipment - visual only",root);
        DisplaySocket(sword,gear,"Needle sword display",new Vector3(-.52f,1.3f,.02f),1.7f,false);
        DisplaySocket(shield,gear,"Bottle cap shield display",new Vector3(.53f,1.35f,.05f),.88f,true);
        foreach(float x in new[]{-.52f,.53f})
        {
            Rod("Gear support hook",frame,new Vector3(x,1.08f,-.13f),new Vector3(x,1.08f,.15f),.025f,iron);
            Rod("Hook lip",frame,new Vector3(x,1.08f,.15f),new Vector3(x,1.17f,.15f),.025f,iron);
        }
        Box("Interaction plaque",frame,new Vector3(0,.56f,-.115f),new Vector3(1.65f,.29f,.04f),iron);
        Label(frame,"SWORD + SHIELD",new Vector3(0,2.41f,-.018f),.035f);
        Label(frame,"[ E ]  EQUIP",new Vector3(0,.56f,-.087f),.035f);
        var marker=Group("Interaction Point",root);marker.localPosition=new Vector3(0,.9f,.65f);
        var lamp=Group("Proximity lamp",root);lamp.localPosition=new Vector3(0,1.7f,.6f);var light=lamp.gameObject.AddComponent<Light>();light.type=LightType.Point;light.color=new Color(1,.73f,.4f);light.intensity=.2f;light.range=2.8f;light.shadows=LightShadows.None;
        var box=root.gameObject.AddComponent<BoxCollider>();box.center=new Vector3(0,1.22f,-.05f);box.size=new Vector3(2.4f,2.44f,.7f);
        var rack=root.gameObject.AddComponent<LobbyEquipmentRack>();var so=new SerializedObject(rack);so.FindProperty("interactionPoint").objectReferenceValue=marker;so.FindProperty("proximityLight").objectReferenceValue=light;so.ApplyModifiedPropertiesWithoutUndo();
        // Explicit prefab values prevent the old auto-equipped setup returning after respawn.
        var prefab=PrefabUtility.LoadPrefabContents("Assets/Prefabs/NetworkMouse.prefab");
        try
        {
            var settings=new SerializedObject(prefab.GetComponent<NetworkMousePlayer>());
            settings.FindProperty("startWithWeapon").boolValue=false;settings.FindProperty("equipmentUnlocked").boolValue=false;
            settings.FindProperty("weaponEquipped").boolValue=false;settings.FindProperty("equipmentInteractKey").intValue=(int)UnityEngine.InputSystem.Key.E;
            settings.ApplyModifiedPropertiesWithoutUndo();PrefabUtility.SaveAsPrefabAsset(prefab,"Assets/Prefabs/NetworkMouse.prefab");
        }
        finally{PrefabUtility.UnloadPrefabContents(prefab);}
        PrefabUtility.SaveAsPrefabAssetAndConnect(root.gameObject,"Assets/Prefabs/Environment/LobbyEquipmentRack.prefab",InteractionMode.AutomatedAction);
        EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();Selection.activeGameObject=root.gameObject;
        return "Shared sword/shield rack added; network mouse starts bare-handed, E equips at the rack, Q toggles only acquired equipment.";
    }
}
