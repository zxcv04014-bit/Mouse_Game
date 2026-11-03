using System;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Rebuilds the existing three attacks on the mouse rig, with authored footwork and weapon guides.
public static class SetupMouseHammerAttack
{
    const string Library = "Assets/ExplosiveLLC/Warrior Pack Bundle 3 FREE/Hammer Warrior Mecanim Animation Pack/";
    static int currentStrike=1;
    static Vector3 guideModelNormal;
    static string Output => currentStrike==1 ? "Assets/Animations/Mouse_HammerAttack.anim" : "Assets/Animations/Mouse_HammerAttack"+currentStrike+".anim";
    static readonly string[] Bones = { "spine.001", "spine.002", "spine.003", "spine.004", "spine.005", "spine.006", "shoulder.L", "upper_arm.L", "forearm.L", "hand.L", "shoulder.R", "upper_arm.R", "forearm.R", "hand.R", "thigh.L", "shin.L", "foot.L", "toe.L", "thigh.R", "shin.R", "foot.R", "toe.R" };
    static Avatar BuildAvatar(GameObject root)
    {
        string[] human = { "Hips", "Spine", "Chest", "UpperChest", "Neck", "Head", "LeftShoulder", "LeftUpperArm", "LeftLowerArm", "LeftHand", "RightShoulder", "RightUpperArm", "RightLowerArm", "RightHand", "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "LeftToes", "RightUpperLeg", "RightLowerLeg", "RightFoot", "RightToes" };
        string[] mouse = { "spine", "spine.001", "spine.002", "spine.003", "spine.004", "spine.006", "shoulder.L", "upper_arm.L", "forearm.L", "hand.L", "shoulder.R", "upper_arm.R", "forearm.R", "hand.R", "thigh.L", "shin.L", "foot.L", "toe.L", "thigh.R", "shin.R", "foot.R", "toe.R" };
        var desc = new HumanDescription {
            human = human.Select((name,i) => new HumanBone { humanName = HumanTrait.BoneName[(int)Enum.Parse(typeof(HumanBodyBones), name)], boneName = mouse[i], limit = new HumanLimit { useDefaultValues = true } }).ToArray(),
            skeleton = root.GetComponentsInChildren<Transform>(true).Select(t => new SkeletonBone { name=t.name, position=t.localPosition, rotation=t.localRotation, scale=t.localScale }).ToArray(),
            armStretch=0, legStretch=0, upperArmTwist=.5f, lowerArmTwist=.5f, upperLegTwist=.5f, lowerLegTwist=.5f
        };
        var avatar=AvatarBuilder.BuildHumanAvatar(root,desc);
        if(!avatar.isValid || !avatar.isHuman) throw new InvalidOperationException("Mouse humanoid mapping failed");
        return avatar;
    }
    // Same asset, heavier rhythm: load -> fast strike -> contact hold -> weighted recovery.
    static float SourcePhase(float p)
    {
        if(p < .40f) return Mathf.Lerp(0f,.30f,Mathf.SmoothStep(0,1,p/.40f));
        if(p < .54f) return Mathf.Lerp(.30f,.62f,(p-.40f)/.14f);
        if(p < .61f) return .62f;
        if(p < .80f) return Mathf.Lerp(.62f,.83f,Mathf.SmoothStep(0,1,(p-.61f)/.19f));
        return Mathf.Lerp(.83f,1f,Mathf.SmoothStep(0,1,(p-.80f)/.20f));
    }
    static float BodyDrive(float p,float load,float hit)
    {
        if(p < .40f)return Mathf.Lerp(0,load,Mathf.SmoothStep(0,1,p/.40f));
        if(p < .54f)return Mathf.Lerp(load,hit,Mathf.SmoothStep(0,1,(p-.40f)/.14f));
        if(p < .61f)return hit;
        return Mathf.Lerp(hit,0,Mathf.SmoothStep(0,1,(p-.61f)/.39f));
    }
    static void GuidePose(float phase,out Vector3 position,out Quaternion rotation,out float spacing)
    {
        // Two opposing low sweeps, then an overhead finisher. The contact window is short;
        // most of the time belongs to anticipation and settling the heavy head.
        float[] times={0,.22f,.36f,.43f,.49f,.55f,.67f,.82f,1};
        Vector3 readyPoint=new Vector3(.20f,.70f,.34f);
        Vector3 readyAxis=new Vector3(-.9f,.4f,.15f);
        Vector3[] points;
        Vector3[] axes;
        if(currentStrike<3)
        {
            float side=currentStrike==1?1f:-1f;
            points=new[]{readyPoint,new Vector3(side*.08f,.74f,.35f),new Vector3(side*.10f,.76f,.35f),new Vector3(0,.73f,.40f),new Vector3(-side*.08f,.69f,.38f),new Vector3(-side*.10f,.68f,.36f),new Vector3(-side*.08f,.69f,.35f),readyPoint,readyPoint};
            axes=new[]{readyAxis,new Vector3(side*.87f,.40f,.28f),new Vector3(side*.94f,.24f,.24f),new Vector3(side*.2f,.02f,.98f),new Vector3(-side*.89f,-.24f,.39f),new Vector3(-side*.94f,-.22f,.26f),new Vector3(-side*.90f,-.10f,.42f),readyAxis,readyAxis};
        }
        else
        {
            points=new[]{readyPoint,new Vector3(0,.88f,.34f),new Vector3(0,.94f,.34f),new Vector3(0,.90f,.40f),new Vector3(0,.73f,.42f),new Vector3(0,.72f,.42f),new Vector3(0,.75f,.40f),readyPoint,readyPoint};
            axes=new[]{readyAxis,new Vector3(0,.94f,.34f),new Vector3(0,.96f,.28f),new Vector3(0,.45f,.89f),new Vector3(0,-.80f,.60f),new Vector3(0,-.80f,.60f),new Vector3(0,-.65f,.76f),readyAxis,readyAxis};
        }
        // Continue from the preceding follow-through without opening both hands
        // back into the idle grip between queued hits.
        if(currentStrike>1){points[0]=new Vector3(currentStrike==2?-.08f:.08f,.69f,.36f);axes[0]=new Vector3(currentStrike==2?-.90f:.90f,-.18f,.40f);}
        if(currentStrike<3){points[7]=points[8]=points[6];axes[7]=axes[8]=axes[6];}
        int i=0;while(i<times.Length-2 && phase>times[i+1])i++;
        float t=Mathf.InverseLerp(times[i],times[i+1],phase);
        if(phase<.36f || phase>.55f)t=Mathf.SmoothStep(0,1,t);
        position=Vector3.Lerp(points[i],points[i+1],t);
        Vector3 direction=Vector3.Slerp(axes[i].normalized,axes[i+1].normalized,t);
        if(currentStrike<3)
        {
            Vector3 from=axes[i].normalized,to=axes[i+1].normalized;
            Vector3 horizontal=Vector3.Slerp(Vector3.ProjectOnPlane(from,Vector3.up).normalized,Vector3.ProjectOnPlane(to,Vector3.up).normalized,t);
            float pitch=Mathf.Lerp(Mathf.Asin(from.y),Mathf.Asin(to.y),t);
            direction=horizontal*Mathf.Cos(pitch)+Vector3.up*Mathf.Sin(pitch);
        }
        Quaternion ready=Quaternion.FromToRotation(Vector3.up,new Vector3(-.86f,.43f,.18f).normalized);
        Vector3 normal=Quaternion.FromToRotation(ready*Vector3.up,direction)*ready*guideModelNormal;
        if(currentStrike==3)
        {
            float align=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.06f,.22f,phase))*(1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.67f,.9f,phase)));
            normal=Vector3.Slerp(normal,Vector3.left,align);
        }
        rotation=Quaternion.LookRotation(Vector3.ProjectOnPlane(normal,direction).normalized,direction);
        spacing=currentStrike==1 && phase<.08f?Mathf.Lerp(.65f,.12f,phase/.08f):currentStrike==3 && phase>.82f?Mathf.Lerp(.12f,.65f,(phase-.82f)/.18f):.12f;
    }
    static void Footwork(float phase,Transform character,Transform rig,Transform[] legs,Vector3[] restingFeet,Quaternion[] restingRotations)
    {
        int lead=currentStrike==2?1:0;
        float load=Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.35f,phase));
        float plant=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.35f,.54f,phase));
        float recover=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.73f,1,phase));
        float travel=Mathf.Lerp(-.045f*load,currentStrike==3?.15f:.12f,plant)*(1-recover);
        float lift=phase<.54f?Mathf.Sin(Mathf.PI*Mathf.Clamp01(phase/.54f))*.065f:phase>.73f?Mathf.Sin(Mathf.PI*recover)*.05f:0;
        for(int side=0;side<2;side++)
        {
            int index=side*4;var hip=legs[index];var knee=legs[index+1];var foot=legs[index+2];
            Vector3 offset=side==lead?new Vector3(0,lift,travel):new Vector3(0,0,-.025f*plant*(1-recover));
            Vector3 target=rig.TransformPoint(restingFeet[side])+character.TransformDirection(offset);
            float a=Vector3.Distance(hip.position,knee.position),b=Vector3.Distance(knee.position,foot.position);
            Vector3 delta=target-hip.position;float length=Mathf.Clamp(delta.magnitude,Mathf.Abs(a-b)+.001f,(a+b)*.997f);
            Vector3 direction=delta.normalized,bend=Vector3.ProjectOnPlane(character.forward,direction).normalized;
            float along=(a*a-b*b+length*length)/(2*length);
            Vector3 elbow=hip.position+direction*along+bend*Mathf.Sqrt(Mathf.Max(0,a*a-along*along));
            hip.rotation=Quaternion.FromToRotation(knee.position-hip.position,elbow-hip.position)*hip.rotation;
            knee.rotation=Quaternion.FromToRotation(foot.position-knee.position,hip.position+direction*length-knee.position)*knee.rotation;
            float pivot=(side==lead?4f:-5f)*(currentStrike==2?-1:1)*plant*(1-recover);
            foot.rotation=Quaternion.AngleAxis(pivot,character.up)*rig.rotation*restingRotations[side];
        }
    }
    [MenuItem("Tools/Mouse/Connect Hammer Attack1")]
    public static void Menu() { Debug.Log(Build()); }
    public static string Build()
    {
        var player=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab");
        if(player.GetComponentInChildren<Animator>().isHuman)return RefreshHumanoidWeaponGuides();
        string result="";
        for(int strike=1;strike<=3;strike++)result+=BuildStrike(strike)+"; ";
        var p=PrefabUtility.LoadPrefabContents("Assets/Prefabs/NetworkMouse.prefab");
        try{var so=new SerializedObject(p.GetComponent<NetworkMousePlayer>());var clips=so.FindProperty("hammerComboClips");clips.arraySize=3;for(int i=0;i<3;i++)clips.GetArrayElementAtIndex(i).objectReferenceValue=AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/Mouse_HammerAttack"+(i==0?"":(i+1).ToString())+".anim");so.FindProperty("hammerAttackClip").objectReferenceValue=clips.GetArrayElementAtIndex(0).objectReferenceValue;so.ApplyModifiedPropertiesWithoutUndo();PrefabUtility.SaveAsPrefabAsset(p,"Assets/Prefabs/NetworkMouse.prefab");}finally{PrefabUtility.UnloadPrefabContents(p);}
        AssetDatabase.SaveAssets();return result;
    }
    // Humanoid migration preserves the baked muscle, footstep and IK curves.
    // Updating weapon guides must not clear those clips back to Generic transforms.
    static string RefreshHumanoidWeaponGuides()
    {
        var prefab=PrefabUtility.LoadPrefabContents("Assets/Prefabs/NetworkMouse.prefab");
        try
        {
            var animator=prefab.GetComponentInChildren<Animator>();
            var socket=prefab.GetComponentsInChildren<Transform>(true).First(t=>t.name=="RightHandHammerSocket");
            guideModelNormal=socket.InverseTransformDirection(socket.GetComponentInChildren<MeshFilter>(true).transform.right).normalized;
            var guide=animator.transform.Find("HammerAttackGuide");var upper=guide.Find("UpperGrip");
            for(int strike=1;strike<=3;strike++)
            {
                currentStrike=strike;var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>(Output);
                if(!clip||!clip.humanMotion)throw new InvalidOperationException("Expected an existing Humanoid hammer clip");
                var curves=Enumerable.Range(0,8).Select(k=>new AnimationCurve()).ToArray();
                int frames=Mathf.CeilToInt(clip.length*60);
                for(int frame=0;frame<=frames;frame++)
                {
                    Vector3 point;Quaternion rotation;float gap;GuidePose((float)frame/frames,out point,out rotation,out gap);
                    point=animator.transform.InverseTransformPoint(prefab.transform.TransformPoint(point));
                    rotation=Quaternion.Inverse(animator.transform.rotation)*prefab.transform.rotation*rotation;
                    float time=clip.length*frame/frames;
                    for(int k=0;k<3;k++)curves[k].AddKey(time,point[k]);
                    for(int k=0;k<4;k++)curves[k+3].AddKey(time,rotation[k]);
                    curves[7].AddKey(time,gap/animator.transform.lossyScale.y);
                }
                string path=AnimationUtility.CalculateTransformPath(guide,animator.transform);string[] axes={"x","y","z","w"};
                for(int k=0;k<3;k++)AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(path,typeof(Transform),"m_LocalPosition."+axes[k]),curves[k]);
                for(int k=0;k<4;k++)AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(path,typeof(Transform),"m_LocalRotation."+axes[k]),curves[k+3]);
                AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(path+"/UpperGrip",typeof(Transform),"m_LocalPosition.y"),curves[7]);
                clip.EnsureQuaternionContinuity();EditorUtility.SetDirty(clip);
            }
            AssetDatabase.SaveAssets();return "Updated three weapon guides; Humanoid muscle and footstep curves retained";
        }
        finally{PrefabUtility.UnloadPrefabContents(prefab);}
    }
    static string BuildStrike(int strike)
    {
        currentStrike=strike;
        if(Application.isPlaying) throw new InvalidOperationException("Exit Play Mode first");
        var original=AssetDatabase.LoadAllAssetsAtPath(Library+"Animations/Hammer@Attack1.FBX").OfType<AnimationClip>().First(c=>!c.name.StartsWith("__preview"));
        var source=UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Library+"Characters/Hammer.FBX"));
        var mouse=UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
        source.hideFlags=mouse.hideFlags=HideFlags.HideAndDontSave;
        HumanPoseHandler src=null,dst=null; Avatar avatar=null;
        try
        {
            foreach(var b in source.GetComponentsInChildren<MonoBehaviour>(true)) b.enabled=false;
            foreach(var b in mouse.GetComponentsInChildren<MonoBehaviour>(true)) b.enabled=false;
            source.transform.position=mouse.transform.position=Vector3.zero;
            source.transform.rotation=mouse.transform.rotation=Quaternion.identity;
            var sa=source.GetComponentInChildren<Animator>(); var ma=mouse.GetComponentInChildren<Animator>();
            sa.enabled=false; ma.enabled=false;
            avatar=BuildAvatar(ma.gameObject);
            src=new HumanPoseHandler(sa.avatar,sa.transform);
            dst=new HumanPoseHandler(avatar,ma.transform);
            var baseline=new HumanPose(); dst.GetHumanPose(ref baseline);
            var guide=ma.transform.Find("HammerAttackGuide");
            if(!guide){guide=new GameObject("HammerAttackGuide").transform;guide.SetParent(ma.transform,false);}
            var upperGrip=guide.Find("UpperGrip");
            if(!upperGrip){upperGrip=new GameObject("UpperGrip").transform;upperGrip.SetParent(guide,false);}
            var guideCurves=Enumerable.Range(0,7).Select(i=>new AnimationCurve()).ToArray();
            var gapCurve=new AnimationCurve();
            var model=mouse.GetComponentsInChildren<Transform>(true).First(t=>t.name=="RightHandHammerSocket");
            guideModelNormal=model.InverseTransformDirection(model.GetComponentInChildren<MeshFilter>(true).transform.right).normalized;
            var all=ma.GetComponentsInChildren<Transform>(true);
            var positions=all.Select(t=>t.localPosition).ToArray();
            var rotations=all.Select(t=>t.localRotation).ToArray();
            var idle=AssetDatabase.LoadAllAssetsAtPath("Assets/Animations/Mouse_Idle.fbx").OfType<AnimationClip>().First(c=>!c.name.StartsWith("__preview"));
            idle.SampleAnimation(ma.gameObject,0);
            var idleRot=all.Select(t=>t.localRotation).ToArray();
            string[] legNames={"thigh.L","shin.L","foot.L","toe.L","thigh.R","shin.R","foot.R","toe.R"};
            var legs=legNames.Select(name=>all.First(t=>t.name==name)).ToArray();
            var restingFeet=new[]{ma.transform.InverseTransformPoint(legs[2].position),ma.transform.InverseTransformPoint(legs[6].position)};
            var restingFootRotations=new[]{Quaternion.Inverse(ma.transform.rotation)*legs[2].rotation,Quaternion.Inverse(ma.transform.rotation)*legs[6].rotation};
            var selected=Bones.Select(name=>all.First(t=>t.name==name)).ToArray();
            var curves=selected.Select(t=>new[]{new AnimationCurve(),new AnimationCurve(),new AnimationCurve(),new AnimationCurve()}).ToArray();
            float duration=strike==1?1.0f:strike==2?1.05f:1.30f;
            int frames=Mathf.CeilToInt(duration*60);
            var previous=new Quaternion[selected.Length];
            var sourceStart=new Quaternion[selected.Length];
            Matrix4x4 guideToLocal=ma.transform.worldToLocalMatrix*mouse.transform.localToWorldMatrix;
            Quaternion guideToRotation=Quaternion.Inverse(ma.transform.rotation)*mouse.transform.rotation;
            float guideScale=ma.transform.lossyScale.y;
            float motion=0;
            for(int f=0;f<=frames;f++)
            {
                float phase=(float)f/frames;
                float time=duration*phase;
                original.SampleAnimation(source,original.length*SourcePhase(phase));
                Vector3 guidePosition;Quaternion guideRotation;float spacing;
                GuidePose(phase,out guidePosition,out guideRotation,out spacing);
                var gp=guideToLocal.MultiplyPoint3x4(guidePosition);
                var gr=guideToRotation*guideRotation;
                for(int component=0;component<3;component++)guideCurves[component].AddKey(time,gp[component]);
                for(int component=0;component<4;component++)guideCurves[component+3].AddKey(time,gr[component]);
                gapCurve.AddKey(time,spacing/guideScale);
                var pose=new HumanPose(); src.GetHumanPose(ref pose);
                for(int i=0;i<pose.muscles.Length;i++)
                {
                    float scale=i<9?.65f:i<15?.15f:1f;
                    pose.muscles[i]=Mathf.Clamp(pose.muscles[i]*scale,-1,1);
                }
                pose.bodyPosition=baseline.bodyPosition; pose.bodyRotation=baseline.bodyRotation;
                for(int i=0;i<all.Length;i++){all[i].localPosition=positions[i];all[i].localRotation=rotations[i];}
                dst.SetHumanPose(ref pose);
                // HumanPose normalizes translations. Generic clips retain the mouse's authored lengths.
                for(int i=0;i<all.Length;i++)
                {
                    all[i].localPosition=positions[i];
                    if(!Bones.Contains(all[i].name)) all[i].localRotation=idleRot[i];
                }
                foreach(var leg in legs)leg.localRotation=idleRot[Array.IndexOf(all,leg)];
                Footwork(phase,mouse.transform,ma.transform,legs,restingFeet,restingFootRotations);
                for(int i=0;i<selected.Length;i++)
                {
                    var q=selected[i].localRotation;
                    if(f==0)sourceStart[i]=q;
                    if(selected[i].name.StartsWith("spine."))
                    {
                        int index=Array.IndexOf(all,selected[i]);
                        Quaternion delta=Quaternion.Inverse(sourceStart[i])*q;
                        bool neck=selected[i].name=="spine.004" || selected[i].name=="spine.005" || selected[i].name=="spine.006";
                        delta=Quaternion.RotateTowards(Quaternion.identity,delta,neck?8f:24f);
                        q=idleRot[index]*Quaternion.Slerp(Quaternion.identity,delta,neck?.2f:.75f);
                        if(!neck)
                        {
                            // Distribute anticipation and forward follow-through over the chest.
                            float lean=BodyDrive(phase,-9f,17f)/3f;
                            float yaw=BodyDrive(phase,11f,-14f)/3f*(strike==2?-1f:1f);
                            q=q*Quaternion.Euler(lean,yaw,0);
                        }
                        selected[i].localRotation=q;
                    }
                    if(f>0 && Quaternion.Dot(previous[i],q)<0) q=new Quaternion(-q.x,-q.y,-q.z,-q.w);
                    if(f>0)motion+=Quaternion.Angle(previous[i],q);
                    previous[i]=q;
                    for(int axis=0;axis<4;axis++) curves[i][axis].AddKey(time,q[axis]);
                }
            }
            if(motion<10) throw new InvalidOperationException("Source sampling produced no attack motion");
            var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>(Output);
            if(!clip){clip=new AnimationClip();AssetDatabase.CreateAsset(clip,Output);} else clip.ClearCurves();
            clip.name="Mouse Hammer Attack"+strike;clip.frameRate=60;
            string[] components={"x","y","z","w"};
            for(int i=0;i<selected.Length;i++)for(int axis=0;axis<4;axis++)
                AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(selected[i],ma.transform),typeof(Transform),"m_LocalRotation."+components[axis]),curves[i][axis]);
            string guidePath=AnimationUtility.CalculateTransformPath(guide,ma.transform);
            for(int i=0;i<3;i++)AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(guidePath,typeof(Transform),"m_LocalPosition."+components[i]),guideCurves[i]);
            for(int i=0;i<4;i++)AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(guidePath,typeof(Transform),"m_LocalRotation."+components[i]),guideCurves[i+3]);
            AnimationUtility.SetEditorCurve(clip,EditorCurveBinding.FloatCurve(guidePath+"/UpperGrip",typeof(Transform),"m_LocalPosition.y"),gapCurve);
            clip.EnsureQuaternionContinuity();
            var settings=AnimationUtility.GetAnimationClipSettings(clip);settings.loopTime=false;AnimationUtility.SetAnimationClipSettings(clip,settings);EditorUtility.SetDirty(clip);
            var controller=(AnimatorController)ma.runtimeAnimatorController;
            var mask=AssetDatabase.LoadAssetAtPath<AvatarMask>("Assets/Animations/Mouse_HammerUpperBody.mask");
            if(!mask){mask=new AvatarMask();AssetDatabase.CreateAsset(mask,"Assets/Animations/Mouse_HammerUpperBody.mask");}
            mask.name="Mouse Hammer Attack Body";
            var paths=all.Select(t=>AnimationUtility.CalculateTransformPath(t,ma.transform)).Distinct().ToArray();
            var active=selected.Select(t=>AnimationUtility.CalculateTransformPath(t,ma.transform)).Concat(new[]{guidePath,guidePath+"/UpperGrip"}).ToArray();
            mask.transformCount=paths.Length;
            for(int i=0;i<paths.Length;i++){mask.SetTransformPath(i,paths[i]);mask.SetTransformActive(i,active.Contains(paths[i]));}
            for(int i=0;i<(int)AvatarMaskBodyPart.LastBodyPart;i++)mask.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i,false);
            if(!controller.parameters.Any(p=>p.name=="HammerAttackSpeed"))controller.AddParameter("HammerAttackSpeed",AnimatorControllerParameterType.Float);
            if(!controller.layers.Any(l=>l.name=="Hammer Attack"))controller.AddLayer("Hammer Attack");
            var layers=controller.layers;int layerIndex=Array.FindIndex(layers,l=>l.name=="Hammer Attack");
            layers[layerIndex].avatarMask=mask;layers[layerIndex].defaultWeight=0;layers[layerIndex].blendingMode=AnimatorLayerBlendingMode.Override;
            var sm=layers[layerIndex].stateMachine;string stateName=strike==1?"Swing":"Swing"+strike;var state=sm.states.Select(s=>s.state).FirstOrDefault(s=>s.name==stateName) ?? sm.AddState(stateName);
            state.motion=clip;state.writeDefaultValues=false;state.speedParameter="HammerAttackSpeed";state.speedParameterActive=true;if(strike==1)sm.defaultState=state;controller.layers=layers;
            EditorUtility.SetDirty(state);EditorUtility.SetDirty(sm);EditorUtility.SetDirty(mask);EditorUtility.SetDirty(controller);
            var prefab=PrefabUtility.LoadPrefabContents("Assets/Prefabs/NetworkMouse.prefab");
            try{var pa=prefab.GetComponentInChildren<Animator>();var pg=pa.transform.Find("HammerAttackGuide");if(!pg){pg=new GameObject("HammerAttackGuide").transform;pg.SetParent(pa.transform,false);}var pu=pg.Find("UpperGrip");if(!pu){pu=new GameObject("UpperGrip").transform;pu.SetParent(pg,false);}Vector3 ready;Quaternion readyRotation;float readyGap;GuidePose(0,out ready,out readyRotation,out readyGap);pg.localPosition=pa.transform.InverseTransformPoint(prefab.transform.TransformPoint(ready));pg.localRotation=Quaternion.Inverse(pa.transform.rotation)*prefab.transform.rotation*readyRotation;pu.localPosition=Vector3.up*readyGap/pa.transform.lossyScale.y;var so=new SerializedObject(prefab.GetComponent<NetworkMousePlayer>());so.FindProperty("hammerAttackGuide").objectReferenceValue=pg;so.FindProperty("hammerAttackUpperGrip").objectReferenceValue=pu;so.FindProperty("hammerAttackClip").objectReferenceValue=clip;so.FindProperty("hammerAttackSpeed").floatValue=1f;so.ApplyModifiedPropertiesWithoutUndo();PrefabUtility.SaveAsPrefabAsset(prefab,"Assets/Prefabs/NetworkMouse.prefab");}finally{PrefabUtility.UnloadPrefabContents(prefab);}
            AssetDatabase.SaveAssets();return "Retargeted "+original.name+": "+frames+" frames, "+clip.length+" sec, footwork and upper body, total motion="+motion;
        }
        finally{if(src!=null)src.Dispose();if(dst!=null)dst.Dispose();if(avatar)UnityEngine.Object.DestroyImmediate(avatar);UnityEngine.Object.DestroyImmediate(source);UnityEngine.Object.DestroyImmediate(mouse);}
    }
}
