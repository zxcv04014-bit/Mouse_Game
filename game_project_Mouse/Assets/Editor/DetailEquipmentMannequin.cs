using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class DetailEquipmentMannequin
{
    const string Folder="Assets/Model/Environment/MouseLobby/EquipmentRack/MannequinDetails";
    static readonly List<Mesh> temporaryMeshes=new List<Mesh>();
    static Transform Group(string name,Transform parent){var t=new GameObject(name).transform;t.SetParent(parent,false);return t;}
    static Transform Shape(Transform parent,string name,PrimitiveType type,Vector3 position,Vector3 scale,Material material)
    {
        var o=GameObject.CreatePrimitive(type);o.name=name;o.transform.SetParent(parent,false);o.transform.localPosition=position;o.transform.localScale=scale;
        o.GetComponent<Renderer>().sharedMaterial=material;UnityEngine.Object.DestroyImmediate(o.GetComponent<Collider>());return o.transform;
    }
    static void Line(Transform parent,Vector3 a,Vector3 b,float radius,Material material)
    {
        var t=Shape(parent,"Thread or edge",PrimitiveType.Cylinder,(a+b)*.5f,new Vector3(radius*2,(b-a).magnitude*.5f,radius*2),material);
        t.localRotation=Quaternion.FromToRotation(Vector3.up,b-a);
    }
    static void Ring(Transform parent,Vector3 position,float radius,float thickness,Vector3 normal,Material material)
    {
        const int segments=40,sides=6;var vs=new Vector3[segments*sides];var ns=new Vector3[vs.Length];var uv=new Vector2[vs.Length];var ts=new int[segments*sides*6];
        for(int i=0;i<segments;i++)for(int j=0;j<sides;j++)
        {
            float a=i*Mathf.PI*2/segments,b=j*Mathf.PI*2/sides;int k=i*sides+j;
            var radial=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));ns[k]=radial*Mathf.Cos(b)+Vector3.up*Mathf.Sin(b);vs[k]=radial*radius+ns[k]*thickness;uv[k]=new Vector2((float)i/segments,(float)j/sides);
            int x=((i+1)%segments)*sides+j,y=i*sides+(j+1)%sides,z=((i+1)%segments)*sides+(j+1)%sides;int n=k*6;
            ts[n]=k;ts[n+1]=y;ts[n+2]=x;ts[n+3]=x;ts[n+4]=y;ts[n+5]=z;
        }
        var mesh=new Mesh{name="Rounded trim"};mesh.vertices=vs;mesh.normals=ns;mesh.uv=uv;mesh.triangles=ts;mesh.RecalculateBounds();temporaryMeshes.Add(mesh);
        var t=Group("Rounded trim",parent);t.localPosition=position;t.localRotation=Quaternion.FromToRotation(Vector3.up,normal);
        t.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;t.gameObject.AddComponent<MeshRenderer>().sharedMaterial=material;
    }
    static Material Material(string name,Color color,float metallic,float smoothness)
    {
        var m=new Material(Shader.Find("Universal Render Pipeline/Lit")){name=name};m.SetColor("_BaseColor",color);m.SetFloat("_Metallic",metallic);m.SetFloat("_Smoothness",smoothness);
        AssetDatabase.CreateAsset(m,Folder+"/"+name+".mat");return m;
    }
    static void Bake(Transform group)
    {
        // One renderer per editable feature, rather than a draw call for every stitch and rivet.
        var filters=group.GetComponentsInChildren<MeshFilter>();var mats=filters.Select(f=>f.GetComponent<Renderer>().sharedMaterial).Distinct().ToArray();var intermediate=new List<Mesh>();
        foreach(var mat in mats)
        {
            var mesh=new Mesh();mesh.CombineMeshes(filters.Where(f=>f.GetComponent<Renderer>().sharedMaterial==mat).Select(f=>new CombineInstance{mesh=f.sharedMesh,transform=group.worldToLocalMatrix*f.transform.localToWorldMatrix}).ToArray(),true,true);intermediate.Add(mesh);
        }
        var result=new Mesh{name=group.name};result.CombineMeshes(intermediate.Select(m=>new CombineInstance{mesh=m,transform=Matrix4x4.identity}).ToArray(),false,false);result.RecalculateBounds();
        AssetDatabase.CreateAsset(result,Folder+"/"+group.name+".asset");
        foreach(var f in filters)UnityEngine.Object.DestroyImmediate(f.gameObject);
        foreach(var m in intermediate)UnityEngine.Object.DestroyImmediate(m);
        group.gameObject.AddComponent<MeshFilter>().sharedMesh=result;group.gameObject.AddComponent<MeshRenderer>().sharedMaterials=mats;
    }
    [MenuItem("Tools/Mouse Game/Detail Equipment Mannequin")]
    public static void Menu(){Debug.Log(Run());}
    public static string Run()
    {
        var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if(Application.isPlaying||scene.path!="Assets/Scenes/MouseLobby.unity")throw new InvalidOperationException("Open MouseLobby in edit mode.");
        var rack=GameObject.Find("Sword and Shield Equipment Rack");var body=rack.transform.Find("Cork equipment mannequin");
        if(body.Find("Handcrafted details")||AssetDatabase.IsValidFolder(Folder))throw new InvalidOperationException("Details exist; edit individual feature transforms/materials in Inspector.");
        Undo.RegisterFullObjectHierarchyUndo(rack,"Add mannequin details");AssetDatabase.CreateFolder("Assets/Model/Environment/MouseLobby/EquipmentRack","MannequinDetails");
        var dark=AssetDatabase.LoadAssetAtPath<Material>("Assets/Model/Environment/MouseLobby/EquipmentRack/Blackened iron hooks.mat");
        var brass=AssetDatabase.LoadAssetAtPath<Material>("Assets/Model/Environment/MouseLobby/EquipmentRack/Warm worn brass.mat");
        var steel=AssetDatabase.LoadAssetAtPath<Material>("Assets/Model/Weapons/Materials/NeedleSword_BrushedSteel.mat");
        var canvas=Material("Worn canvas patch",new Color(.43f,.29f,.15f),0,.16f);
        var cord=Material("Flax thread",new Color(.68f,.50f,.28f),0,.1f);
        var seam=Material("Dark cork seams",new Color(.11f,.065f,.027f),0,.12f);
        var details=Group("Handcrafted details",body);
        var helmet=Group("Tin helmet rim and pull tab",details);
        Shape(helmet,"Rounded tin crown",PrimitiveType.Sphere,new Vector3(0,2.51f,0),new Vector3(.61f,.19f,.61f),steel);
        Ring(helmet,new Vector3(0,2.47f,0),.375f,.018f,Vector3.up,dark);
        Ring(helmet,new Vector3(0,2.535f,0),.295f,.008f,Vector3.up,steel);
        Ring(helmet,new Vector3(0,2.615f,.025f),.055f,.012f,new Vector3(0,.8f,.6f),brass);
        for(int i=0;i<8;i++){float a=i*Mathf.PI/4;Shape(helmet,"Rim rivet",PrimitiveType.Sphere,new Vector3(Mathf.Cos(a)*.36f,2.49f,Mathf.Sin(a)*.36f),Vector3.one*.028f,brass);}
        var face=Group("Stitched cork face",details);
        Shape(face,"Little cork nose",PrimitiveType.Sphere,new Vector3(0,2.19f,.29f),new Vector3(.065f,.05f,.045f),canvas);
        for(int i=0;i<5;i++){float x=(i-2)*.033f,y=2.10f+Mathf.Abs(i-2)*.012f;Line(face,new Vector3(x-.008f,y-.015f,.286f),new Vector3(x+.008f,y+.015f,.286f),.004f,seam);}
        var stitching=Group("Cork binding and repair patch",details);
        foreach(float y in new[]{.96f,1.95f}){Ring(stitching,new Vector3(0,y,0),.372f,.014f,Vector3.up,seam);Ring(stitching,new Vector3(0,y+.027f,0),.372f,.006f,Vector3.up,cord);}
        Line(stitching,new Vector3(-.25f,1.02f,.286f),new Vector3(-.25f,1.88f,.286f),.005f,seam);
        for(int i=0;i<10;i++){float y=1.06f+i*.085f;Line(stitching,new Vector3(-.278f,y-.012f,.276f),new Vector3(-.222f,y+.012f,.308f),.005f,cord);}
        var patch=Group("Sewn patch",stitching);patch.localPosition=new Vector3(.12f,1.12f,.355f);patch.localRotation=Quaternion.Euler(0,18,-9);
        Shape(patch,"Patch cloth",PrimitiveType.Cube,Vector3.zero,new Vector3(.19f,.17f,.018f),canvas);
        for(int i=0;i<4;i++){float x=-.072f+i*.048f;Line(patch,new Vector3(x,-.075f,.012f),new Vector3(x,.0f-.057f,.012f),.0035f,cord);Line(patch,new Vector3(x,.057f,.012f),new Vector3(x,.075f,.012f),.0035f,cord);}
        var joints=Group("Pivot washers and screws",details);
        foreach(int side in new[]{-1,1})foreach(var p in new[]{new Vector3(side*.32f,1.69f,.085f),new Vector3(side*.60f,1.40f,.195f)})
        {
            var washer=Shape(joints,"Brass pivot",PrimitiveType.Cylinder,p,new Vector3(.085f,.009f,.085f),brass);washer.localRotation=Quaternion.Euler(90,0,0);
            var slot=Shape(joints,"Screw slot",PrimitiveType.Cube,p+Vector3.forward*.010f,new Vector3(.05f,.007f,.004f),dark);slot.localRotation=Quaternion.Euler(0,0,25*side);
        }
        var wraps=Group("Forearm cord wraps",details);
        foreach(int side in new[]{-1,1})
        {
            var a=new Vector3(side*.60f,1.40f,.12f);var b=new Vector3(side*.78f,1.44f,.35f);
            for(int i=0;i<3;i++)Ring(wraps,Vector3.Lerp(a,b,.62f+i*.08f),.063f,.007f,(b-a).normalized,cord);
        }
        var basis=Group("Base reinforcement and fasteners",details);
        foreach(float y in new[]{.055f,.27f})Ring(basis,new Vector3(0,y,0),.525f,.014f,Vector3.up,dark);
        for(int i=0;i<8;i++){float a=i*Mathf.PI/4;Shape(basis,"Base rivet",PrimitiveType.Sphere,new Vector3(Mathf.Cos(a)*.53f,.235f,Mathf.Sin(a)*.53f),Vector3.one*.026f,brass);}
        foreach(float y in new[]{.36f,.83f})Ring(basis,new Vector3(0,y,0),.073f,.013f,Vector3.up,brass);
        foreach(float x in new[]{-.28f,.28f})foreach(float y in new[]{.09f,.23f})Shape(basis,"Plaque pin",PrimitiveType.Sphere,new Vector3(x,y,.53f),Vector3.one*.022f,brass);
        // Bake only direct feature groups; the patch's local placement remains baked into its parent feature.
        foreach(Transform feature in details)Bake(feature);
        foreach(var m in temporaryMeshes)UnityEngine.Object.DestroyImmediate(m);temporaryMeshes.Clear();
        PrefabUtility.ApplyPrefabInstance(rack,InteractionMode.AutomatedAction);EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();Selection.activeGameObject=rack;
        return "Added six editable detail groups; weapon transforms, interaction component and collider unchanged.";
    }
}
