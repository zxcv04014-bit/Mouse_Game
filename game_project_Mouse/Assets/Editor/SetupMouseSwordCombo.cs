using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class SetupMouseSwordCombo
{
    static readonly string[] MouseBones={"spine","spine.001","spine.002","spine.003","spine.004","spine.005","spine.006","shoulder.L","upper_arm.L","forearm.L","hand.L","shoulder.R","upper_arm.R","forearm.R","hand.R","thigh.L","shin.L","foot.L","toe.L","thigh.R","shin.R","foot.R","toe.R"};
    static bool ShieldArm(string n)=>n=="shoulder.L"||n=="upper_arm.L"||n=="forearm.L"||n=="hand.L";
    static bool Upper(string n)=>n.StartsWith("spine.")||n=="shoulder.R"||n=="upper_arm.R"||n=="forearm.R"||n=="hand.R";
    static Quaternion LimitBody(Quaternion delta)
    {
        var yaw=new Quaternion(0,delta.y,0,delta.w);float mag=Mathf.Sqrt(yaw.y*yaw.y+yaw.w*yaw.w);
        yaw=mag>.0001f?new Quaternion(0,yaw.y/mag,0,yaw.w/mag):Quaternion.identity;
        return Quaternion.RotateTowards(Quaternion.identity,delta*Quaternion.Inverse(yaw),20)*Quaternion.RotateTowards(Quaternion.identity,yaw,35);
    }
    static Avatar HumanAvatar(GameObject root,bool mouse)
    {
        string[] human={"Hips","Spine","Chest","UpperChest","Neck","Head","LeftShoulder","LeftUpperArm","LeftLowerArm","LeftHand","RightShoulder","RightUpperArm","RightLowerArm","RightHand","LeftUpperLeg","LeftLowerLeg","LeftFoot","LeftToes","RightUpperLeg","RightLowerLeg","RightFoot","RightToes"};
        string[] target={"spine","spine.001","spine.002","spine.003","spine.004","spine.006","shoulder.L","upper_arm.L","forearm.L","hand.L","shoulder.R","upper_arm.R","forearm.R","hand.R","thigh.L","shin.L","foot.L","toe.L","thigh.R","shin.R","foot.R","toe.R"};
        string[] source={"Hips","Spine","Chest","UpperChest","Neck","Head","Left_Shoulder","Left_UpperArm","Left_LowerArm","Left_Hand","Right_Shoulder","Right_UpperArm","Right_LowerArm","Right_Hand","Left_UpperLeg","Left_LowerLeg","Left_Foot","Left_Toes","Right_UpperLeg","Right_LowerLeg","Right_Foot","Right_Toes"};
        var mapping=mouse?target:source;
        var description=new HumanDescription
        {
            human=human.Select((n,i)=>new HumanBone{humanName=HumanTrait.BoneName[(int)Enum.Parse(typeof(HumanBodyBones),n)],boneName=mapping[i],limit=new HumanLimit{useDefaultValues=true}}).ToArray(),
            skeleton=root.GetComponentsInChildren<Transform>(true).Select(t=>new SkeletonBone{name=t.name,position=t.localPosition,rotation=t.localRotation,scale=t.localScale}).ToArray(),
            armStretch=.05f,legStretch=.05f,upperArmTwist=.5f,lowerArmTwist=.5f,upperLegTwist=.5f,lowerLegTwist=.5f
        };
        var avatar=AvatarBuilder.BuildHumanAvatar(root,description);
        if(!avatar.isValid||!avatar.isHuman)throw new InvalidOperationException("Invalid temporary humanoid mapping: "+root.name);
        return avatar;
    }
    [MenuItem("Tools/Mouse/Connect Three Hit Sword Combo")]
    public static string Setup()
    {
        if(EditorApplication.isPlaying)throw new InvalidOperationException("Stop Play mode before setup.");
        var preview=new PreviewRenderUtility();
        var clips=new AnimationClip[3];
        var fullClips=new AnimationClip[3];
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab");
        var target=preview.InstantiatePrefabInScene(prefab);
        var animator=target.GetComponentInChildren<Animator>();
        var targetAll=target.GetComponentsInChildren<Transform>(true);
        var targetRest=targetAll.Select(t=>t.localRotation).ToArray();
        var targetBones=MouseBones.Select(n=>targetAll.First(t=>t.name==n)).ToArray();
        var targetPositions=targetAll.Select(t=>t.localPosition).ToArray();
        var targetAvatar=HumanAvatar(animator.gameObject,true);
        var targetHandler=new HumanPoseHandler(targetAvatar,animator.transform);
        var targetBase=new HumanPose();targetHandler.GetHumanPose(ref targetBase);
        var originalHipRotation=targetBones[0].localRotation;
        targetHandler.SetHumanPose(ref targetBase);
        var hipCalibration=originalHipRotation*Quaternion.Inverse(targetBones[0].localRotation);
        for(int i=0;i<targetAll.Length;i++){targetAll[i].localRotation=targetRest[i];targetAll[i].localPosition=targetPositions[i];}
        var controllerAsset=AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/Animations/Mouse.controller");
        var idle=(AnimationClip)controllerAsset.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion;
        idle.SampleAnimation(animator.gameObject,0);var idleRotations=targetBones.Select(t=>t.localRotation).ToArray();var idleHips=targetBones[0].position;
        // Base locomotion already supplies the imported metarig's root-height offset.
        // Bake pelvis positions in that same frame, otherwise the offset is applied twice.
        for(int i=0;i<targetAll.Length;i++)targetPositions[i]=targetAll[i].localPosition;
        var skin=target.GetComponentsInChildren<SkinnedMeshRenderer>().OrderByDescending(r=>r.sharedMesh.vertexCount).First();
        var footIndices=skin.bones.Select((b,i)=>new{b,i}).Where(x=>x.b&&(x.b.name.StartsWith("foot.")||x.b.name.StartsWith("toe."))).Select(x=>x.i).ToArray();
        var weights=skin.sharedMesh.boneWeights;var feet=Enumerable.Range(0,weights.Length).Where(i=>(footIndices.Contains(weights[i].boneIndex0)?weights[i].weight0:0)+(footIndices.Contains(weights[i].boneIndex1)?weights[i].weight1:0)+(footIndices.Contains(weights[i].boneIndex2)?weights[i].weight2:0)+(footIndices.Contains(weights[i].boneIndex3)?weights[i].weight3:0)>.5f).ToArray();
        var baked=new Mesh();skin.BakeMesh(baked);var verts=baked.vertices;float floor=feet.Min(i=>(skin.transform.position+skin.transform.rotation*verts[i]).y);
        try
        {
            for(int strike=0;strike<3;strike++)
            {
                string sourcePath="Assets/Animations/1Hand_Up_Attack_A_"+(strike+1)+".fbx";
                var sourcePrefab=AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
                var imported=AssetDatabase.LoadAllAssetsAtPath(sourcePath).OfType<AnimationClip>().First(c=>!c.name.StartsWith("__preview__"));
                var source=preview.InstantiatePrefabInScene(sourcePrefab);
                var sourceAvatar=HumanAvatar(source,false);
                var sourceHandler=new HumanPoseHandler(sourceAvatar,source.transform);
                try
                {
                    var all=source.GetComponentsInChildren<Transform>(true);var rest=all.Select(t=>t.localRotation).ToArray();
                    var sourcePositions=all.Select(t=>t.localPosition).ToArray();
                    var curves=Enumerable.Range(0,targetBones.Length*4).Select(i=>new AnimationCurve()).ToArray();
                    var hipCurves=Enumerable.Range(0,3).Select(i=>new AnimationCurve()).ToArray();
                    imported.SampleAnimation(source,0);var sourceBase=new HumanPose();sourceHandler.GetHumanPose(ref sourceBase);
                    float duration=imported.length*.80f;
                    int samples=Mathf.Max(2,Mathf.CeilToInt(duration*60));
                    for(int frame=0;frame<=samples;frame++)
                    {
                        float time=duration*frame/samples;float sourceTime=imported.length*.02f+time;
                        for(int i=0;i<all.Length;i++){all[i].localRotation=rest[i];all[i].localPosition=sourcePositions[i];}
                        for(int i=0;i<targetAll.Length;i++){targetAll[i].localRotation=targetRest[i];targetAll[i].localPosition=targetPositions[i];}
                        imported.SampleAnimation(source,sourceTime);
                        // Transfer anatomical muscle motion, not world quaternions between incompatible
                        // bind axes. Root travel/heading stays with the player's locomotion controller.
                        var pose=new HumanPose();sourceHandler.GetHumanPose(ref pose);
                        for(int channel=0;channel<pose.muscles.Length;channel++)
                        {
                            float value=pose.muscles[channel];
                            // Source clips can exceed the avatar's anatomical range. Split the
                            // torso/neck budgets across joints; do not accumulate a full turn on each.
                            if(channel<9)value=Mathf.Clamp(value*.65f,-.35f,.35f);
                            else if(channel<15)value=Mathf.Clamp(value*.45f,-.3f,.3f);
                            else value=Mathf.Clamp(value,-1f,1f);
                            pose.muscles[channel]=value;
                        }
                        var shift=(pose.bodyPosition-sourceBase.bodyPosition)*.25f;shift.y=0;shift=Vector3.ClampMagnitude(shift,.12f);
                        pose.bodyPosition=targetBase.bodyPosition+shift;
                        pose.bodyRotation=LimitBody(pose.bodyRotation*Quaternion.Inverse(sourceBase.bodyRotation))*targetBase.bodyRotation;
                        targetHandler.SetHumanPose(ref pose);
                        targetBones[0].localRotation=hipCalibration*targetBones[0].localRotation;
                        // Generic playback uses the imported bone lengths, not HumanPose's normalized
                        // translation. Keep those lengths and author the pelvis in actual world meters.
                        for(int i=0;i<targetAll.Length;i++)targetAll[i].localPosition=targetPositions[i];
                        targetBones[0].position=idleHips+shift;
                        for(int i=0;i<targetBones.Length;i++)if(ShieldArm(MouseBones[i]))targetBones[i].localRotation=idleRotations[i];
                        skin.BakeMesh(baked);verts=baked.vertices;float lowest=feet.Min(i=>(skin.transform.position+skin.transform.rotation*verts[i]).y);
                        targetBones[0].position+=Vector3.up*(floor-lowest);
                        for(int axis=0;axis<3;axis++)hipCurves[axis].AddKey(time,targetBones[0].localPosition[axis]);
                        for(int i=0;i<targetBones.Length;i++)
                        {
                            var local=targetBones[i].localRotation;
                            for(int j=0;j<4;j++)curves[i*4+j].AddKey(time,local[j]);
                        }
                    }
                    for(int variant=0;variant<2;variant++)
                    {
                        bool full=variant==1;string clipName="MouseSwordAttack"+(strike+1)+(full?"_FullBody":"");string path="Assets/Animations/"+clipName+".anim";
                        var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>(path);if(!clip){clip=new AnimationClip();AssetDatabase.CreateAsset(clip,path);}
                        clip.ClearCurves();clip.name=clipName;clip.frameRate=60;
                        for(int i=0;i<targetBones.Length;i++)
                        {
                            if(ShieldArm(MouseBones[i])||(!full&&!Upper(MouseBones[i])))continue;
                            for(int axis=0;axis<4;axis++)
                            {
                                var curve=curves[i*4+axis];
                                for(int key=0;key<curve.length;key++){AnimationUtility.SetKeyLeftTangentMode(curve,key,AnimationUtility.TangentMode.Linear);AnimationUtility.SetKeyRightTangentMode(curve,key,AnimationUtility.TangentMode.Linear);}
                                clip.SetCurve(AnimationUtility.CalculateTransformPath(targetBones[i],animator.transform),typeof(Transform),"m_LocalRotation."+"xyzw"[axis],curve);
                            }
                        }
                        if(full)for(int axis=0;axis<3;axis++)clip.SetCurve(AnimationUtility.CalculateTransformPath(targetBones[0],animator.transform),typeof(Transform),"m_LocalPosition."+"xyz"[axis],hipCurves[axis]);
                        clip.EnsureQuaternionContinuity();var settings=AnimationUtility.GetAnimationClipSettings(clip);settings.loopTime=false;settings.keepOriginalPositionY=true;settings.keepOriginalPositionXZ=true;settings.keepOriginalOrientation=true;AnimationUtility.SetAnimationClipSettings(clip,settings);
                        if(full)
                        {
                            // Validate the baked Generic clip itself, not the temporary humanoid pose:
                            // helper bones and base-Idle offsets can otherwise leave a small contact error.
                            var planted=Enumerable.Range(0,3).Select(i=>new AnimationCurve()).ToArray();
                            int contactSamples=samples*4;
                            for(int frame=0;frame<=contactSamples;frame++)
                            {
                                float at=duration*frame/contactSamples;
                                for(int j=0;j<targetAll.Length;j++){targetAll[j].localRotation=targetRest[j];targetAll[j].localPosition=targetPositions[j];}
                                idle.SampleAnimation(animator.gameObject,0);clip.SampleAnimation(animator.gameObject,at);
                                skin.BakeMesh(baked);verts=baked.vertices;float low=feet.Min(j=>(skin.transform.position+skin.transform.rotation*verts[j]).y);
                                targetBones[0].position+=Vector3.up*(floor-low);
                                for(int axis=0;axis<3;axis++)planted[axis].AddKey(at,targetBones[0].localPosition[axis]);
                            }
                            for(int axis=0;axis<3;axis++)
                            {
                                for(int key=0;key<planted[axis].length;key++){AnimationUtility.SetKeyLeftTangentMode(planted[axis],key,AnimationUtility.TangentMode.Linear);AnimationUtility.SetKeyRightTangentMode(planted[axis],key,AnimationUtility.TangentMode.Linear);}
                                clip.SetCurve(AnimationUtility.CalculateTransformPath(targetBones[0],animator.transform),typeof(Transform),"m_LocalPosition."+"xyz"[axis],planted[axis]);
                            }
                        }
                        EditorUtility.SetDirty(clip);if(full)fullClips[strike]=clip;else clips[strike]=clip;
                    }
                }
                finally{sourceHandler.Dispose();UnityEngine.Object.DestroyImmediate(sourceAvatar);UnityEngine.Object.DestroyImmediate(source);}
            }
            const string maskPath="Assets/Animations/MouseSwordUpperBody.mask";
            var mask=AssetDatabase.LoadAssetAtPath<AvatarMask>(maskPath);
            if(!mask){mask=new AvatarMask{name="MouseSwordUpperBody"};AssetDatabase.CreateAsset(mask,maskPath);}
            var paths=targetAll.Select(t=>AnimationUtility.CalculateTransformPath(t,animator.transform)).Where(p=>!p.StartsWith("../")).Distinct().ToArray();
            // Only exact authored rotations: legs, root translation and tail remain on locomotion.
            var active=targetBones.Where(t=>Upper(t.name)).Select(t=>AnimationUtility.CalculateTransformPath(t,animator.transform)).ToArray();
            mask.transformCount=paths.Length;
            for(int i=0;i<paths.Length;i++){mask.SetTransformPath(i,paths[i]);mask.SetTransformActive(i,active.Contains(paths[i]));}
            for(int i=0;i<(int)AvatarMaskBodyPart.LastBodyPart;i++)mask.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i,false);
            var controller=AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/Animations/Mouse.controller");
            if(!controller.parameters.Any(p=>p.name=="SwordAttackSpeed"))controller.AddParameter("SwordAttackSpeed",AnimatorControllerParameterType.Float);
            int index=Array.FindIndex(controller.layers,l=>l.name=="Sword Attack");if(index<0){controller.AddLayer("Sword Attack");index=controller.layers.Length-1;}
            var layers=controller.layers;var layer=layers[index];layer.avatarMask=mask;layer.defaultWeight=0;layer.blendingMode=AnimatorLayerBlendingMode.Override;
            var sm=layer.stateMachine;var empty=sm.states.Select(s=>s.state).FirstOrDefault(s=>s.name=="Empty")??sm.AddState("Empty");empty.writeDefaultValues=false;sm.defaultState=empty;
            for(int i=0;i<3;i++)
            {
                string name="Attack "+(i+1);var state=sm.states.Select(s=>s.state).FirstOrDefault(s=>s.name==name)??sm.AddState(name);
                state.motion=clips[i];state.writeDefaultValues=false;state.speedParameter="SwordAttackSpeed";state.speedParameterActive=true;
                EditorUtility.SetDirty(state);
            }
            layers[index]=layer;controller.layers=layers;EditorUtility.SetDirty(mask);EditorUtility.SetDirty(sm);EditorUtility.SetDirty(controller);
            int fullIndex=Array.FindIndex(controller.layers,l=>l.name=="Sword Attack Full Body");if(fullIndex<0){controller.AddLayer("Sword Attack Full Body");fullIndex=controller.layers.Length-1;}
            layers=controller.layers;var fullLayer=layers[fullIndex];fullLayer.defaultWeight=0;fullLayer.avatarMask=null;fullLayer.blendingMode=AnimatorLayerBlendingMode.Override;
            var fullMachine=fullLayer.stateMachine;var fullEmpty=fullMachine.states.Select(s=>s.state).FirstOrDefault(s=>s.name=="Empty")??fullMachine.AddState("Empty");fullEmpty.writeDefaultValues=false;fullMachine.defaultState=fullEmpty;
            for(int i=0;i<3;i++){string stateName="Attack "+(i+1);var state=fullMachine.states.Select(s=>s.state).FirstOrDefault(s=>s.name==stateName)??fullMachine.AddState(stateName);state.motion=fullClips[i];state.writeDefaultValues=false;state.speedParameter="SwordAttackSpeed";state.speedParameterActive=true;EditorUtility.SetDirty(state);}
            layers[fullIndex]=fullLayer;controller.layers=layers;EditorUtility.SetDirty(fullMachine);EditorUtility.SetDirty(controller);
            var contents=PrefabUtility.LoadPrefabContents("Assets/Prefabs/NetworkMouse.prefab");
            try
            {
                var so=new SerializedObject(contents.GetComponent<NetworkMousePlayer>());var prop=so.FindProperty("swordAttackClips");prop.arraySize=3;
                for(int i=0;i<3;i++)prop.GetArrayElementAtIndex(i).objectReferenceValue=clips[i];so.ApplyModifiedPropertiesWithoutUndo();PrefabUtility.SaveAsPrefabAsset(contents,"Assets/Prefabs/NetworkMouse.prefab");
            }
            finally{PrefabUtility.UnloadPrefabContents(contents);}
            ConnectMouseSwordAnimator.Connect();
            AssetDatabase.SaveAssets();return "Connected three retargeted sword attacks: "+string.Join(", ",clips.Select(c=>c.name+" "+c.length.ToString("F2")+"s").ToArray());
        }
        finally{UnityEngine.Object.DestroyImmediate(baked);targetHandler.Dispose();UnityEngine.Object.DestroyImmediate(targetAvatar);preview.Cleanup();}
    }
}
