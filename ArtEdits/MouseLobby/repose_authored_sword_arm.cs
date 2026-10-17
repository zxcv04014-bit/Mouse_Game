// One-time editor pose authoring. This is not a runtime IK/correction pass.
var data=AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Animations/MouseAuthoredSwordAttack.asset");
var so=new SerializedObject(data);var poses=so.FindProperty("poses");
var preview=new PreviewRenderUtility();
try
{
    var obj=preview.InstantiatePrefabInScene(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
    var anim=obj.GetComponentInChildren<Animator>();var all=obj.GetComponentsInChildren<Transform>(true);
    var arm=new[]{"upper_arm.R","forearm.R","hand.R"}.Select(n=>all.First(t=>t.name==n)).ToArray();
    var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/MouseSwordAttack1_FullBody.anim");
    clip.SampleAnimation(anim.gameObject,0);
    var reference=arm.Select(t=>t.localRotation).ToArray();
    var pole=arm[0].parent.InverseTransformDirection(arm[1].position-(arm[0].position+arm[2].position)*.5f).normalized;
    var targets=new[]{new Vector3(.04f,-.14f,.28f),new Vector3(.10f,-.20f,.25f),new Vector3(-.04f,-.08f,.34f),new Vector3(-.18f,.06f,.27f),new Vector3(-.18f,.06f,.27f),new Vector3(.04f,-.14f,.28f)};
    for(int key=1;key<5;key++)
    {
        clip.SampleAnimation(anim.gameObject,poses.GetArrayElementAtIndex(key).FindPropertyRelative("time").floatValue);
        for(int i=0;i<3;i++)arm[i].localRotation=reference[i];
        Vector3 shoulder=arm[0].position,offset=obj.transform.TransformDirection(targets[key]);
        float a=Vector3.Distance(shoulder,arm[1].position),b=Vector3.Distance(arm[1].position,arm[2].position);
        float d=Mathf.Clamp(offset.magnitude,Mathf.Abs(a-b)+.01f,(a+b)*.94f);var aim=offset.normalized;
        var bend=Vector3.ProjectOnPlane(arm[0].parent.TransformDirection(pole),aim).normalized;
        float along=(a*a-b*b+d*d)/(2*d);var elbow=shoulder+aim*along+bend*Mathf.Sqrt(Mathf.Max(0,a*a-along*along));
        arm[0].rotation=Quaternion.FromToRotation(arm[1].position-shoulder,elbow-shoulder)*arm[0].rotation;
        arm[1].rotation=Quaternion.FromToRotation(arm[2].position-arm[1].position,shoulder+aim*d-arm[1].position)*arm[1].rotation;
        arm[2].localRotation=reference[2];
        var eulers=poses.GetArrayElementAtIndex(key).FindPropertyRelative("localEuler");
        for(int i=0;i<3;i++)eulers.GetArrayElementAtIndex(12+i).vector3Value=arm[i].localEulerAngles;
    }
    so.ApplyModifiedPropertiesWithoutUndo();EditorUtility.SetDirty(data);AssetDatabase.SaveAssets();
    var type=AppDomain.CurrentDomain.GetAssemblies().SelectMany(a=>a.GetTypes()).First(t=>t.Name=="SetupMouseSwordCombo");
    return type.GetMethod("Setup").Invoke(null,null);
}
finally{preview.Cleanup();}
