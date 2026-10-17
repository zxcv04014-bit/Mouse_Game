using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Explicit setup only; merely opening the project never replaces player animation.
public static class SetupUniversalMouseSword
{
    [MenuItem("Tools/Mouse/Apply Universal Library 2 Sword Combo")]
    public static void Apply()
    {
        const string path="Assets/Animations/UniversalAnimationLibrary2/UAL2_Standard.fbx";
        var importer=(ModelImporter)AssetImporter.GetAtPath(path);
        if(!importer)throw new InvalidOperationException("Universal Library 2 source FBX is missing.");
        // Generic curves can be sampled on the source skeleton before explicit
        // Humanoid transfer to the mouse's existing Generic rig.
        importer.animationType=ModelImporterAnimationType.Generic;
        importer.bakeAxisConversion=true;
        importer.importAnimation=true;
        importer.animationCompression=ModelImporterAnimationCompression.Off;
        var importedClips=importer.defaultClipAnimations;
        foreach(var clip in importedClips)clip.name=clip.name.Split('|').Last();
        importer.clipAnimations=importedClips;
        importer.SaveAndReimport();
        var clips=AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().ToArray();
        string[] names={"Sword_Regular_A","Sword_Regular_B","Sword_Regular_C"};
        foreach(var name in names)if(!clips.Any(c=>c.name==name))throw new InvalidOperationException("Missing source clip "+name+". Found: "+string.Join(",",clips.Select(c=>c.name).ToArray()));
        var tuning=AssetDatabase.LoadAssetAtPath<MouseSwordAttackTuning>("Assets/Animations/MouseSwordAttackTuning.asset");
        if(!tuning)throw new InvalidOperationException("Mouse attack tuning asset is missing.");
        tuning.useUniversalLibrary2=true;tuning.universalLibraryPath=path;tuning.universalStrikeNames=names;
        tuning.useMouseCombatPoses=false;
        tuning.retimeAttacks=true;
        tuning.attackClipSeconds=new Vector3(.95f,1.05f,1.30f);
        tuning.attackTiming=new AnimationCurve(new Keyframe(0,0),new Keyframe(.07f,.12f),new Keyframe(.32f,.38f),new Keyframe(.60f,.64f),new Keyframe(1,1));
        for(int key=0;key<tuning.attackTiming.length;key++)
        {
            AnimationUtility.SetKeyLeftTangentMode(tuning.attackTiming,key,AnimationUtility.TangentMode.ClampedAuto);
            AnimationUtility.SetKeyRightTangentMode(tuning.attackTiming,key,AnimationUtility.TangentMode.ClampedAuto);
        }
        tuning.attackTransitionSeconds=.055f;
        tuning.fitUniversalReach=true;
        tuning.useDirectionalCuts=true;
        tuning.universalReachMin=new Vector3(.04f,-.22f,.25f);
        tuning.universalReachMax=new Vector3(.25f,-.06f,.36f);
        tuning.universalBladeForward=.55f;
        tuning.maximumCombatWristBend=40;tuning.maximumCombatForearmRoll=75;tuning.combatElbowGripAlignment=.85f;
        tuning.combatJointTurnSpeed=1080;tuning.combatForearmTurnSpeed=900;
        tuning.sourceStart=0;tuning.sourceEnd=1;
        tuning.preserveSourceSwordArc=false;
        tuning.bladeDirectionInRetargetedHand=new Vector3(0,0,1);
        tuning.bakeWeaponGrip=true;
        tuning.entryBlendFraction=.10f;tuning.blendOnlyFirstStrikeEntry=true;tuning.recoveryBlendStart=.82f;
        tuning.pelvisYaw=20;tuning.sourceTorsoMotion=.85f;tuning.maximumTorsoYaw=26;tuning.maximumTorsoLean=12;
        tuning.strikeForwardLean=0;
        tuning.plantAttackFeet=true;tuning.preserveAttackSteps=true;tuning.attackStepMotion=.35f;
        tuning.maximumAttackStep=.075f;tuning.maximumAttackFootLift=.035f;
        tuning.fitSwordToHead=false;
        tuning.universalArmOutward=35;
        tuning.universalHeadRadius=.42f;
        tuning.maximumArmClearanceAngle=60;tuning.maximumWristClearanceAngle=35;
        EditorUtility.SetDirty(tuning);
        Debug.Log(SetupMouseSwordCombo.Setup());
        var contents=PrefabUtility.LoadPrefabContents("Assets/Prefabs/NetworkMouse.prefab");
        try
        {
            var so=new SerializedObject(contents.GetComponent<NetworkMousePlayer>());
            so.FindProperty("swordAttackSpeed").floatValue=1f;
            so.FindProperty("correctAttackTorso").boolValue=false;
            so.FindProperty("preventAttackHeadOverlap").boolValue=false;
            so.FindProperty("swordHeadRadius").floatValue=.5f;
            so.ApplyModifiedPropertiesWithoutUndo();PrefabUtility.SaveAsPrefabAsset(contents,"Assets/Prefabs/NetworkMouse.prefab");
        }
        finally{PrefabUtility.UnloadPrefabContents(contents);}
        AssetDatabase.SaveAssets();
        ReviewMouseSwordCombo.UseAnimatorTimeline=true;ReviewMouseSwordCombo.GripCloseup=false;
        ReviewMouseSwordCombo.ReviewColumns=20;
        Debug.Log(ReviewMouseSwordCombo.Capture("UniversalSwordFront",true,false));
        Debug.Log(ReviewMouseSwordCombo.Capture("UniversalSwordSide",true,true));
        ReviewMouseSwordCombo.GripCloseup=true;ReviewMouseSwordCombo.ReviewColumns=10;
        Debug.Log(ReviewMouseSwordCombo.Capture("UniversalSwordGrip",true,false));
        ReviewMouseSwordCombo.GripCloseup=false;
    }

    public static void Batch()
    {
        try{Apply();Debug.Log("UNIVERSAL_SWORD_SETUP_PASS");EditorApplication.Exit(0);}
        catch(Exception ex){Debug.LogException(ex);EditorApplication.Exit(1);}
    }
}
