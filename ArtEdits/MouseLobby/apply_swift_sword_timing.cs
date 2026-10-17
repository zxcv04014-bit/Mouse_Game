var asset=UnityEditor.AssetDatabase.LoadMainAssetAtPath("Assets/Animations/MouseSwordAttackTuning.asset");
var settings=new UnityEditor.SerializedObject(asset);
settings.FindProperty("retimeAttacks").boolValue=true;
settings.FindProperty("attackClipSeconds").vector3Value=new UnityEngine.Vector3(.95f,1.05f,1.30f);
var timing=new UnityEngine.AnimationCurve(
    new UnityEngine.Keyframe(0,0),
    new UnityEngine.Keyframe(.07f,.12f),
    new UnityEngine.Keyframe(.32f,.38f),
    new UnityEngine.Keyframe(.60f,.64f),
    new UnityEngine.Keyframe(1,1));
for(int i=0;i<timing.length;i++)
{
    UnityEditor.AnimationUtility.SetKeyLeftTangentMode(timing,i,UnityEditor.AnimationUtility.TangentMode.ClampedAuto);
    UnityEditor.AnimationUtility.SetKeyRightTangentMode(timing,i,UnityEditor.AnimationUtility.TangentMode.ClampedAuto);
}
settings.FindProperty("attackTiming").animationCurveValue=timing;
settings.FindProperty("attackTransitionSeconds").floatValue=.055f;
settings.ApplyModifiedPropertiesWithoutUndo();
UnityEditor.EditorUtility.SetDirty(asset);
var setup=AppDomain.CurrentDomain.GetAssemblies().SelectMany(a=>a.GetTypes()).First(t=>t.Name=="SetupMouseSwordCombo");
var result=setup.GetMethod("Setup").Invoke(null,null);
UnityEditor.Selection.activeObject=asset;
return result;
