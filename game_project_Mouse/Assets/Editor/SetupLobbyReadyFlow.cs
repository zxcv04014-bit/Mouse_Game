using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Unity.Netcode;

public static class SetupLobbyReadyFlow
{
    [MenuItem("Tools/Mouse Game/Connect Lobby Ready Pads")]
    public static void Menu() { Debug.Log(Run()); }
    public static string Run()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (Application.isPlaying || scene.path != "Assets/Scenes/MouseLobby.unity") throw new InvalidOperationException("Open MouseLobby in edit mode.");
        if (UnityEngine.Object.FindFirstObjectByType<MouseLobbyFlow>()) throw new InvalidOperationException("Ready flow already exists; preserve Inspector edits.");
        var root = new GameObject("Lobby Ready & Departure"); root.AddComponent<NetworkObject>();
        var flow = root.AddComponent<MouseLobbyFlow>(); var pads = new LobbyReadyPad[3];
        var colors = new[] {new Color(1f,.2f,.09f),new Color(.1f,.65f,1f),new Color(1f,.65f,.1f)};
        var renderers = UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
        for (int i = 0; i < 3; i++)
        {
            var cap = renderers.First(r => r.name == "Ready pad " + (i+1)); Bounds b = cap.bounds;
            var number = renderers.Where(r => r.name.StartsWith("Ready pad number")).OrderBy(r => (r.bounds.center-b.center).sqrMagnitude).First();
            var padRoot = new GameObject("Ready " + (i+1)); padRoot.transform.SetParent(root.transform); padRoot.transform.position = new Vector3(b.center.x,b.max.y,b.center.z);
            var stand = padRoot.AddComponent<BoxCollider>(); stand.center = new Vector3(0,-b.size.y*.5f,0); stand.size = b.size;
            var pad = padRoot.AddComponent<LobbyReadyPad>(); pads[i] = pad;
            // Private material copies: the rest of the room shares its original atlas materials.
            foreach (var r in new[] {cap,number}) {var mat = new Material(r.sharedMaterial); mat.EnableKeyword("_EMISSION"); r.sharedMaterial = mat; AssetDatabase.CreateAsset(mat,"Assets/Model/Environment/MouseLobby/Materials/Ready_"+(i+1)+"_"+(r==cap?"Cap":"Number")+".mat");}
            var lightRoot = new GameObject("Ready glow"); lightRoot.transform.SetParent(padRoot.transform,false); lightRoot.transform.localPosition = Vector3.up*.25f;
            var light = lightRoot.AddComponent<Light>(); light.type = LightType.Point; light.color = colors[i]; light.range = 1.8f; light.intensity = .9f; light.enabled = false;
            var so = new SerializedObject(pad); so.FindProperty("padNumber").intValue = i+1;
            so.FindProperty("readyColor").colorValue = colors[i]; so.FindProperty("glow").objectReferenceValue = light;
            var indicators=so.FindProperty("indicators"); indicators.arraySize=2; indicators.GetArrayElementAtIndex(0).objectReferenceValue=cap; indicators.GetArrayElementAtIndex(1).objectReferenceValue=number;
            so.ApplyModifiedPropertiesWithoutUndo(); pad.SetReady(false);
        }
        var gate=GameObject.Find("Departure gate"); var gateBounds=gate.GetComponent<Renderer>().bounds;
        var outward=new Vector3(gateBounds.center.x,0,gateBounds.center.z).normalized;
        var exit=new GameObject("Departure Zone"); exit.transform.SetParent(root.transform); exit.transform.position=new Vector3(gateBounds.center.x,1.1f,gateBounds.center.z)+outward*.75f;
        exit.transform.rotation=Quaternion.LookRotation(outward); var zone=exit.AddComponent<BoxCollider>(); zone.size=new Vector3(2.4f,2.2f,1.5f); zone.isTrigger=true;
        var fs=new SerializedObject(flow); fs.FindProperty("closedGate").objectReferenceValue=gate; fs.FindProperty("exitZone").objectReferenceValue=zone;
        var list=fs.FindProperty("pads"); list.arraySize=3; for(int i=0;i<3;i++)list.GetArrayElementAtIndex(i).objectReferenceValue=pads[i]; fs.ApplyModifiedPropertiesWithoutUndo();
        var builds=EditorBuildSettings.scenes.ToList();
        if(!builds.Any(s=>s.path==scene.path)) builds.Add(new EditorBuildSettingsScene(scene.path,true));
        EditorBuildSettings.scenes=builds.ToArray();
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets();
        return "3 server-checked ready pads; latched unlock; network departure to MultiplayerTest. MouseLobby added to build scene list.";
    }
}
