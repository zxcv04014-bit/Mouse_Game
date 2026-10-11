using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ConvertEquipmentRackToMannequin
{
    static Transform Group(string name,Transform parent)
    {var t=new GameObject(name).transform;t.SetParent(parent,false);return t;}
    static void Shape(string name,Transform parent,PrimitiveType shape,Vector3 position,Vector3 scale,Material material)
    {
        var o=GameObject.CreatePrimitive(shape);o.name=name;o.transform.SetParent(parent,false);
        o.transform.localPosition=position;o.transform.localScale=scale;
        o.GetComponent<Renderer>().sharedMaterial=material;UnityEngine.Object.DestroyImmediate(o.GetComponent<Collider>());
    }
    static void Limb(string name,Transform parent,Vector3 a,Vector3 b,float radius,Material material)
    {
        var t=Group(name,parent);var o=GameObject.CreatePrimitive(PrimitiveType.Cylinder);o.transform.SetParent(t,false);
        o.transform.localPosition=(a+b)*.5f;o.transform.localRotation=Quaternion.FromToRotation(Vector3.up,b-a);
        o.transform.localScale=new Vector3(radius*2,(b-a).magnitude*.5f,radius*2);
        o.GetComponent<Renderer>().sharedMaterial=material;UnityEngine.Object.DestroyImmediate(o.GetComponent<Collider>());
    }
    static void PositionDisplay(Transform t,Vector3 center,float relativeScale,float roll)
    {
        t.localScale*=relativeScale;t.localRotation=Quaternion.AngleAxis(roll,Vector3.forward)*t.localRotation;
        var rs=t.GetComponentsInChildren<Renderer>();var b=rs[0].bounds;foreach(var r in rs)b.Encapsulate(r.bounds);
        t.localPosition+=center-t.parent.InverseTransformPoint(b.center);
    }
    [MenuItem("Tools/Mouse Game/Convert Equipment Rack To Cork Mannequin")]
    public static void Menu(){Debug.Log(Run());}
    public static string Run()
    {
        var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if(Application.isPlaying||scene.path!="Assets/Scenes/MouseLobby.unity")throw new InvalidOperationException("Open MouseLobby in edit mode.");
        var root=GameObject.Find("Sword and Shield Equipment Rack");var source=GameObject.Find("Training dummy");
        if(!root||!source)throw new InvalidOperationException("Missing equipment rack or training dummy.");
        if(root.transform.Find("Cork equipment mannequin"))throw new InvalidOperationException("Mannequin exists; edit it directly to preserve manual changes.");
        Undo.RegisterFullObjectHierarchyUndo(root,"Convert rack to mannequin");
        // Keep the previous frame inactive in the same prefab, so it can be recovered without backup files.
        root.transform.Find("Timber frame").gameObject.SetActive(false);
        var body=Group("Cork equipment mannequin",root.transform);
        var renderers=source.GetComponentsInChildren<MeshRenderer>();
        var bounds=renderers[0].bounds;foreach(var r in renderers)bounds.Encapsulate(r.bounds);
        float scale=2.55f/bounds.size.y;
        var origin=new Vector3(bounds.center.x,bounds.min.y,bounds.center.z);
        foreach(var r in renderers)
        {
            if(r.name=="Dummy left arm")continue;
            var filter=r.GetComponent<MeshFilter>();if(!filter||!filter.sharedMesh)continue;
            var t=Group(r.name,body);t.localPosition=(r.transform.position-origin)*scale;
            t.localRotation=r.transform.rotation;t.localScale=r.transform.lossyScale*scale;
            t.gameObject.AddComponent<MeshFilter>().sharedMesh=filter.sharedMesh;
            t.gameObject.AddComponent<MeshRenderer>().sharedMaterials=r.sharedMaterials;
        }
        // The original dummy uses an atlas UV layout; primitive limbs need a tiling wood material instead.
        var wood=AssetDatabase.LoadAssetAtPath<Material>("Assets/Model/Environment/MouseLobby/EquipmentRack/Salvaged dark timber.mat");
        var iron=AssetDatabase.LoadAssetAtPath<Material>("Assets/Model/Environment/MouseLobby/EquipmentRack/Blackened iron hooks.mat");
        foreach(int side in new[]{-1,1})
        {
            var shoulder=new Vector3(side*.32f,1.69f,0);
            var elbow=new Vector3(side*.60f,1.40f,.12f);
            var wrist=new Vector3(side*.78f,1.44f,.35f);
            Limb(side<0?"Sword upper arm":"Shield upper arm",body,shoulder,elbow,.065f,wood);
            Limb(side<0?"Sword forearm":"Shield forearm",body,elbow,wrist,.06f,wood);
            Shape("Shoulder joint",body,PrimitiveType.Sphere,shoulder,Vector3.one*.18f,iron);
            Shape("Elbow joint",body,PrimitiveType.Sphere,elbow,Vector3.one*.15f,iron);
            Shape(side<0?"Sword gripping hand":"Shield gripping hand",body,PrimitiveType.Sphere,wrist,new Vector3(.15f,.19f,.15f),wood);
            if(side<0)
                for(int i=0;i<3;i++)Limb("Curled wooden finger",body,wrist+new Vector3(-.07f,-.05f+i*.045f,.055f),wrist+new Vector3(.07f,-.05f+i*.045f,.055f),.018f,wood);
        }
        var display=root.transform.Find("Display equipment - visual only");
        PositionDisplay(display.Find("Needle sword display"),new Vector3(-.78f,2.05f,.35f),1.55f/1.7f,8);
        PositionDisplay(display.Find("Bottle cap shield display"),new Vector3(.77f,1.53f,.52f),1,0);
        Shape("Base interaction plaque",body,PrimitiveType.Cube,new Vector3(0,.16f,.50f),new Vector3(.64f,.20f,.045f),iron);
        var label=Group("E interaction label",body);label.localPosition=new Vector3(0,.16f,.528f);label.localRotation=Quaternion.Euler(0,180,0);
        var text=label.gameObject.AddComponent<TextMesh>();text.text="[ E ]";text.fontSize=64;text.characterSize=.026f;text.anchor=TextAnchor.MiddleCenter;
        text.color=new Color(.92f,.78f,.5f);text.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");label.GetComponent<Renderer>().sharedMaterial=text.font.material;
        var collider=root.GetComponent<BoxCollider>();collider.center=new Vector3(0,1.30f,.12f);collider.size=new Vector3(2.05f,2.60f,1.05f);
        root.transform.Find("Interaction Point").localPosition=new Vector3(0,.9f,.80f);
        PrefabUtility.ApplyPrefabInstance(root,InteractionMode.AutomatedAction);
        EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();Selection.activeGameObject=root;
        return "Cork mannequin holds the sword and shield; existing E equipment interaction preserved. Original training dummy unchanged.";
    }
}
