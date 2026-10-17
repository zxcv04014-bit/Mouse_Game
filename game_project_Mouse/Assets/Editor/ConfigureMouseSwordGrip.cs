using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class ConfigureMouseSwordGrip
{
    public static string Apply()
    {
        const string path="Assets/Prefabs/NetworkMouse.prefab";
        var root=PrefabUtility.LoadPrefabContents(path);
        try
        {
            var all=root.GetComponentsInChildren<Transform>(true);
            var rotations=all.Select(t=>t.localRotation).ToArray();
            var positions=all.Select(t=>t.localPosition).ToArray();
            var animator=root.GetComponentInChildren<Animator>();
            var controller=AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/Animations/Mouse.controller");
            var idle=(AnimationClip)controller.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion;
            idle.SampleAnimation(animator.gameObject,0);
            var hand=all.First(t=>t.name=="hand.R");
            var thumb=all.First(t=>t.name=="thumb.02.R");
            var tip=thumb.GetChild(0);
            var target=hand.TransformPoint(new Vector3(.00055f,.00055f,.00020f));
            thumb.rotation=Quaternion.FromToRotation(tip.position-thumb.position,target-thumb.position)*thumb.rotation;
            var bones=hand.GetComponentsInChildren<Transform>().Where(t=>new[]{"index.","middle.","ring.","pinky.","thumb."}.Any(n=>t.name.StartsWith(n))&&!t.name.EndsWith("_end")).ToArray();
            var poses=bones.Select(t=>t.localEulerAngles).ToArray();
            for(int i=0;i<all.Length;i++){all[i].localRotation=rotations[i];all[i].localPosition=positions[i];}
            var socket=all.First(t=>t.name=="RightHandWeaponSocket");
            // Absolute placement makes repeated setup safe (no cumulative offset).
            socket.localPosition=new Vector3(.00018f,.00012f,.00040f);
            var grip=root.GetComponent<MouseSwordGrip>();if(!grip)grip=root.AddComponent<MouseSwordGrip>();
            var so=new SerializedObject(grip);var entries=so.FindProperty("fingers");entries.arraySize=bones.Length;
            for(int i=0;i<bones.Length;i++)
            {
                var entry=entries.GetArrayElementAtIndex(i);
                entry.FindPropertyRelative("bone").objectReferenceValue=bones[i];
                entry.FindPropertyRelative("localEuler").vector3Value=poses[i];
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.SaveAsPrefabAsset(root,path);
            return "Configured "+bones.Length+" finger bones; socket aligned; original prefab pose preserved.";
        }
        finally{PrefabUtility.UnloadPrefabContents(root);}
    }
}
