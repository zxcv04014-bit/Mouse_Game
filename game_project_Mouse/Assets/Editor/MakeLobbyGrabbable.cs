using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Mirror;

public static class MakeLobbyGrabbable
{
    static readonly Vector3[] Stools = {new Vector3(3.45f,.6f,3), new Vector3(.75f,.6f,3.825f),new Vector3(-1.875f,.6f,2.775f)};
    static readonly Vector3[] Lanterns = {new Vector3(5.55f,2.7f,-2.175f),new Vector3(-1.425f,.7f,-6.15f)};
    static int Near(Vector3 p, Vector3[] centers) => Enumerable.Range(0, centers.Length).OrderBy(i=>(p-centers[i]).sqrMagnitude).First();
    static bool Starts(string n, params string[] prefixes) => prefixes.Any(p=>n.StartsWith(p,StringComparison.Ordinal));
    static string Key(MeshRenderer r)
    {
        string n=r.name; Vector3 p=r.bounds.center;
        if(Starts(n,"Princess portrait","Portrait ")) return "Princess portrait";
        if(Starts(n,"Map ","Mountain ink","Ink lake","Red dashed","Colored pin","Slightly curled","Castle ")) return "Rescue map";
        if(Starts(n,"Sardine tin","Rolled lower","Tin lid","Inset lid","Table corner","Old red sardine","Tin label","Embossed sardine","Sardine tail","Tin pull")) return "Briefing table";
        if(Starts(n,"Spool ","Continuous wound","Cushion seam")) return "Thread stool "+(Near(p,Stools)+1);
        if(Starts(n,"Frayed fabric","Rug stitched")) return null; // Floor coverings are fixed scenery.
        if(Starts(n,"Shelf ","Matchbox sleeve","Cardboard drawer","Button drawer","Button stitch")) return "Supply shelf";
        if(n.StartsWith("Pocket book")) return "Book "+n;
        if(Starts(n,"Dummy ","Cork training")) return "Training dummy";
        if(Starts(n,"Weapon rack")) return "Needle rack";
        if(Starts(n,"Stored sewing","Needle eye")) {
            var centers=Enumerable.Range(0,5).Select(i=>new Vector3(-(3.5f-.48f+i*.24f)*1.5f,1.3f,-1.9f*1.5f)).ToArray();
            return "Spare needle "+(Near(p,centers)+1);
        }
        if(Starts(n,"Salvaged matchbox","Crate cloth")) {
            var centers=Enumerable.Range(0,3).Select(i=>new Vector3(-(-3.2f+i*.44f)*1.5f,.4f,-2.9f*1.5f)).ToArray();
            return "Supply crate "+(Near(p,centers)+1);
        }
        if(n=="Loose cheese wedge") return "Cheese wedge";
        if(n.StartsWith("Scattered sewing")) return "Button "+n;
        if(n.StartsWith("Lantern ")) return "Lantern "+(Near(p,Lanterns)+1);
        return null; // Architecture, signs, banners, mounted lights stay fixed.
    }
    [MenuItem("Tools/Mouse Game/Make Lobby Props Grabbable")]
    public static void Menu() { Debug.Log(Run()); }
    public static string Run()
    {
        var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if(Application.isPlaying || scene.path!="Assets/Scenes/MouseLobby.unity") throw new InvalidOperationException("Open MouseLobby in edit mode first.");
        if(GameObject.Find("Movable Lobby Props")) throw new InvalidOperationException("Already configured; preserve Inspector edits.");
        var environment=scene.GetRootGameObjects().First(g=>g.GetComponentsInChildren<MeshRenderer>().Length>100);
        Undo.RegisterFullObjectHierarchyUndo(environment,"Make lobby props movable");
        PrefabUtility.UnpackPrefabInstance(environment,PrefabUnpackMode.Completely,InteractionMode.AutomatedAction);
        foreach(var c in environment.GetComponentsInChildren<BoxCollider>().Where(c=>c.name.StartsWith("COLL_"))) UnityEngine.Object.DestroyImmediate(c);
        var renderers=environment.GetComponentsInChildren<MeshRenderer>();
        var groups=new Dictionary<string,List<MeshRenderer>>();
        foreach(var r in renderers) {string key=Key(r); if(key==null) continue; if(!groups.ContainsKey(key))groups[key]=new List<MeshRenderer>(); groups[key].Add(r);}
        // Button holes are geometry, not separate physical parts.
        foreach(var r in renderers.Where(r=>r.name.StartsWith("Button hole"))) {
            var nearest=groups.Where(g=>g.Key.StartsWith("Button ")).OrderBy(g=>(g.Value[0].bounds.center-r.bounds.center).sqrMagnitude).First(); nearest.Value.Add(r);
        }
        var container=new GameObject("Movable Lobby Props");
        int parts=0;
        foreach(var group in groups)
        {
            var bounds=group.Value[0].bounds; foreach(var r in group.Value) bounds.Encapsulate(r.bounds);
            var root=new GameObject(group.Key); root.transform.SetParent(container.transform); root.transform.position=bounds.center;
            foreach(var r in group.Value) {r.transform.SetParent(root.transform,true); parts++;}
            var box=root.AddComponent<BoxCollider>(); box.size=Vector3.Max(bounds.size,Vector3.one*.035f);
            var rb=root.AddComponent<Rigidbody>(); rb.mass=group.Key=="Briefing table"||group.Key=="Supply shelf"?8f:group.Key.StartsWith("Thread stool")?2f:group.Key.StartsWith("Button ")?.1f:group.Key=="Rescue map"?.15f:1f;
            rb.linearDamping=1f; rb.angularDamping=2f; rb.interpolation=RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;
            var grab=root.AddComponent<GrabbableObject>(); var so=new SerializedObject(grab); so.FindProperty("massFromSize").boolValue=false; so.ApplyModifiedPropertiesWithoutUndo();
            // AddComponent invokes OnValidate; restore the hand-tuned weight afterwards.
            rb.mass=group.Key=="Briefing table"||group.Key=="Supply shelf"?8f:group.Key.StartsWith("Thread stool")?2f:group.Key.StartsWith("Button ")?.1f:group.Key=="Rescue map"?.15f:1f;
            RefineCollider(root);
            root.AddComponent<NetworkIdentity>();
            var networkProp = root.AddComponent<NetworkGrabbable>(); networkProp.syncInterval=.05f;
            if (group.Key.StartsWith("Button "))
            {
                var networkSettings = new SerializedObject(networkProp);
                networkSettings.FindProperty("keepInitialArrangement").boolValue=false;
                networkSettings.ApplyModifiedPropertiesWithoutUndo();
            }
        }
        // Lantern light sources travel with their cages, not with the room.
        foreach(var light in environment.GetComponentsInChildren<Light>().Where(l=>Mathf.Approximately(l.intensity,1.5f))) {
            string key="Lantern "+(Near(light.transform.position,Lanterns)+1);
            var root=container.transform.Find(key); if(root)light.transform.SetParent(root,true);
        }
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets();
        return groups.Count+" movable network props, "+parts+" mesh parts grouped. Walls/floor remain fixed. Scene only; art prefab preserved.";
    }
    static void RefineCollider(GameObject root)
    {
        var box=root.GetComponent<BoxCollider>();
        if(root.name=="Briefing table")
        {
            Bounds b=box.bounds; b.SetMinMax(b.min,new Vector3(b.max.x,1.335f,b.max.z));
            box.center=root.transform.InverseTransformPoint(b.center); box.size=b.size;
        }
        if(root.name=="Rescue map")
        {
            var paper=root.GetComponentsInChildren<MeshRenderer>().First(r=>r.name.StartsWith("Slightly curled"));
            Bounds b=paper.bounds; box.center=root.transform.InverseTransformPoint(b.center); box.size=new Vector3(b.size.x,.035f,b.size.z);
        }
        if(root.name=="Needle rack")
        {
            UnityEngine.Object.DestroyImmediate(box);
            foreach(var r in root.GetComponentsInChildren<MeshRenderer>())
            {
                var part=new GameObject("Rack collision"); part.transform.SetParent(root.transform,false);
                var c=part.AddComponent<BoxCollider>(); c.center=root.transform.InverseTransformPoint(r.bounds.center); c.size=r.bounds.size;
            }
        }
    }
    public static string RefineExisting()
    {
        if(Application.isPlaying) throw new InvalidOperationException("Stop Play first.");
        var container=GameObject.Find("Movable Lobby Props");
        foreach(Transform child in container.transform) RefineCollider(child.gameObject);
        EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        return "Refined table, map and compound rack colliders.";
    }
}
