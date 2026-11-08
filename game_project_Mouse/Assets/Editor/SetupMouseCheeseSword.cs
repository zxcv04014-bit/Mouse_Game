using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class SetupMouseCheeseSword
{
    public const string Model="Assets/Prefabs/Weapons/Meshy_AI_Swiss_Cheese_Sword_20261106_texture.fbx";
    const string MeshPath="Assets/Prefabs/Weapons/CheeseSword_Mesh.asset";
    const string MaterialPath="Assets/Prefabs/Weapons/CheeseSword.mat";
    static Mesh mesh;static Material material;
    static readonly Vector3 Grip=new Vector3(-.33f,0,0);
    [MenuItem("Tools/Mouse/Equip Swiss Cheese Sword")]
    public static void Run()
    {
        if(Application.isPlaying)throw new InvalidOperationException("Stop Play Mode first.");
        var source=AssetDatabase.LoadAssetAtPath<GameObject>(Model).GetComponentInChildren<MeshFilter>();
        mesh=AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        if(!mesh)
        {
            var src=source.sharedMesh;mesh=new Mesh{name="Swiss cheese sword - meter mesh",indexFormat=src.indexFormat};
            mesh.vertices=src.vertices.Select(v=>v*100).ToArray();mesh.normals=src.normals;mesh.tangents=src.tangents;mesh.uv=src.uv;mesh.subMeshCount=src.subMeshCount;
            for(int i=0;i<src.subMeshCount;i++)mesh.SetTriangles(src.GetTriangles(i),i);mesh.RecalculateBounds();AssetDatabase.CreateAsset(mesh,MeshPath);
        }
        material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if(!material){material=new Material(Shader.Find("Universal Render Pipeline/Lit")){name="Swiss Cheese Sword"};AssetDatabase.CreateAsset(material,MaterialPath);}
        material.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Prefabs/Weapons/Meshy_AI_Swiss_Cheese_Sword_20261106_texture.png"));material.SetColor("_BaseColor",Color.white);material.SetFloat("_Metallic",.12f);material.SetFloat("_Smoothness",.35f);EditorUtility.SetDirty(material);
        const string playerPath="Assets/Prefabs/NetworkMouse.prefab";var player=PrefabUtility.LoadPrefabContents(playerPath);
        try
        {
            var all=player.GetComponentsInChildren<Transform>(true);var socket=all.Single(t=>t.name=="RightHandWeaponSocket");var hand=all.Single(t=>t.name=="hand.R");
            var old=socket.GetComponentInChildren<MeshFilter>(true);var rotation=old?old.transform.rotation:socket.rotation;
            foreach(Transform child in socket.Cast<Transform>().ToArray())UnityEngine.Object.DestroyImmediate(child.gameObject);
            var weapon=Create(socket);weapon.transform.rotation=rotation;
            SetWorldScale(weapon.transform,.98f);weapon.transform.position=hand.TransformPoint(new Vector3(.00055f,.00055f,.00020f))-weapon.transform.TransformVector(Grip);
            var so=new SerializedObject(player.GetComponent<NetworkMousePlayer>());so.FindProperty("weaponSocket").objectReferenceValue=socket;so.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(player,playerPath);
        }
        finally{PrefabUtility.UnloadPrefabContents(player);}
        string weaponPath="Assets/Prefabs/Weapons/NeedleSword.prefab";
        if(AssetDatabase.LoadAssetAtPath<GameObject>(weaponPath))
        {
            var root=PrefabUtility.LoadPrefabContents(weaponPath);
            try
            {
                foreach(Transform child in root.transform.Cast<Transform>().ToArray())UnityEngine.Object.DestroyImmediate(child.gameObject);
                root.name="CheeseSword";var weapon=Create(root.transform);SetWorldScale(weapon.transform,.98f);weapon.transform.localPosition=-Vector3.Scale(Grip,weapon.transform.localScale);PrefabUtility.SaveAsPrefabAsset(root,weaponPath);
            }
            finally{PrefabUtility.UnloadPrefabContents(root);}
            string error=AssetDatabase.MoveAsset(weaponPath,"Assets/Prefabs/Weapons/CheeseSword.prefab");if(!string.IsNullOrEmpty(error))throw new InvalidOperationException(error);
        }
        var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();int count=0;
        foreach(var root in scene.GetRootGameObjects())foreach(var filter in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if(!filter.sharedMesh)continue;string path=AssetDatabase.GetAssetPath(filter.sharedMesh);
            if(!path.Contains("NeedleSword")&&!path.Contains("Needle_Sword"))continue;
            var bounds=filter.sharedMesh.bounds;var grip=bounds.center;grip.x=bounds.min.x+bounds.size.x*.12f;
            var point=filter.transform.TransformPoint(grip);float length=bounds.size.x*filter.transform.lossyScale.x;
            filter.sharedMesh=mesh;filter.GetComponent<MeshRenderer>().sharedMaterials=Enumerable.Repeat(material,mesh.subMeshCount).ToArray();SetWorldScale(filter.transform,length/mesh.bounds.size.x);filter.transform.position=point-filter.transform.TransformVector(Grip);filter.name="CheeseSword display";
            if(PrefabUtility.IsPartOfPrefabInstance(filter))PrefabUtility.RecordPrefabInstancePropertyModifications(filter);count++;
        }
        if(count>0){EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);}
        AssetDatabase.SaveAssets();Debug.Log("Replaced player sword, weapon prefab and "+count+" scene displays with Swiss Cheese Sword; weapon socket restored.");
    }
    static GameObject Create(Transform parent)
    {
        var go=new GameObject("CheeseSword");go.transform.SetParent(parent,false);go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterials=Enumerable.Repeat(material,mesh.subMeshCount).ToArray();return go;
    }
    static void SetWorldScale(Transform t,float scale){var p=t.parent?t.parent.lossyScale:Vector3.one;t.localScale=new Vector3(scale/p.x,scale/p.y,scale/p.z);}
}
