using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class SetupMouseSwordCombo
{
    static MouseSwordAttackTuning tuning;
    static Vector3 previousCombatElbowPole;
    static string SourceBone(string legacy)
    {
        if(!tuning.useUniversalLibrary2)return legacy;
        string[] oldNames={"Hips","Spine","Chest","UpperChest","Neck","Head","Left_Shoulder","Left_UpperArm","Left_LowerArm","Left_Hand","Right_Shoulder","Right_UpperArm","Right_LowerArm","Right_Hand","Left_UpperLeg","Left_LowerLeg","Left_Foot","Left_Toes","Right_UpperLeg","Right_LowerLeg","Right_Foot","Right_Toes","Right_MiddleProximal","Right_IndexProximal","Right_PinkyProximal"};
        string[] newNames={"pelvis","spine_01","spine_02","spine_03","neck_01","Head","clavicle_l","upperarm_l","lowerarm_l","hand_l","clavicle_r","upperarm_r","lowerarm_r","hand_r","thigh_l","calf_l","foot_l","ball_l","thigh_r","calf_r","foot_r","ball_r","middle_01_r","index_01_r","pinky_01_r"};
        int index=Array.IndexOf(oldNames,legacy);
        return index>=0?newNames[index]:legacy;
    }
    static readonly string[] MouseBones={"spine","spine.001","spine.002","spine.003","spine.004","spine.005","spine.006","shoulder.L","upper_arm.L","forearm.L","hand.L","shoulder.R","upper_arm.R","forearm.R","hand.R","thigh.L","shin.L","foot.L","toe.L","thigh.R","shin.R","foot.R","toe.R"};
    static bool ShieldArm(string n)=>n=="shoulder.L"||n=="upper_arm.L"||n=="forearm.L"||n=="hand.L";
    static bool Upper(string n)=>n.StartsWith("spine.")||ShieldArm(n)||n=="shoulder.R"||n=="upper_arm.R"||n=="forearm.R"||n=="hand.R";
    static Vector3 Quadratic(Vector3 a,Vector3 control,Vector3 b,float t)
        =>Vector3.Lerp(Vector3.Lerp(a,control,t),Vector3.Lerp(control,b,t),t);
    static MouseCombatKeyPose DirectionalCut(int strike,float time,float duration,Vector3 idleOffset,Vector3 idleBlade)
    {
        float active=Mathf.Clamp(tuning.directionalCutSeconds[strike],.05f,duration*.8f);
        float phase=Mathf.Clamp01(time/active),load=Mathf.SmoothStep(0,1,phase/.25f);
        float cut=Mathf.SmoothStep(0,1,(phase-.25f)/.75f);
        var startHand=strike==0?idleOffset:tuning.cutFinishHands[strike-1];
        var startBlade=strike==0?idleBlade:tuning.cutFinishBlades[strike-1];
        float startHip=strike==0?0:tuning.cutFinishHipYaw[strike-1];
        float startChest=strike==0?0:tuning.cutFinishChestYaw[strike-1];
        var result=new MouseCombatKeyPose();
        if(phase<.25f)
        {
            result.hand=Vector3.Lerp(startHand,tuning.cutLoadHands[strike],load);
            result.blade=Vector3.Slerp(startBlade.normalized,tuning.cutLoadBlades[strike].normalized,load);
            result.hipYaw=Mathf.Lerp(startHip,tuning.cutLoadHipYaw[strike],load);
            result.chestYaw=Mathf.Lerp(startChest,tuning.cutLoadChestYaw[strike],load);
            result.crouch=.025f*load;
        }
        else
        {
            result.hand=Quadratic(tuning.cutLoadHands[strike],tuning.cutPassHands[strike],tuning.cutFinishHands[strike],cut);
            result.blade=Vector3.Slerp(tuning.cutLoadBlades[strike].normalized,tuning.cutFinishBlades[strike].normalized,cut);
            // The hips start the cut; the arm follows through rather than reversing at contact.
            float body=Mathf.SmoothStep(0,1,(phase-.20f)/.65f);
            result.hipYaw=Mathf.Lerp(tuning.cutLoadHipYaw[strike],tuning.cutFinishHipYaw[strike],body);
            result.chestYaw=Mathf.Lerp(tuning.cutLoadChestYaw[strike],tuning.cutFinishChestYaw[strike],body);
            result.lean=Mathf.Sin(cut*Mathf.PI)*(strike==2?7:4);
            result.crouch=.025f+Mathf.Sin(cut*Mathf.PI)*.02f;
        }
        if(time>active)
        {
            float recovery=Mathf.Clamp01((time-active)/Mathf.Max(.01f,duration-active));
            float settle=Mathf.SmoothStep(0,1,recovery);
            result.hand=Quadratic(tuning.cutFinishHands[strike],new Vector3(.14f,-.24f,.25f),idleOffset,settle);
            var lowered=new Vector3(.2f,-.85f,.5f).normalized;
            result.blade=recovery<.4f?Vector3.Slerp(tuning.cutFinishBlades[strike].normalized,lowered,Mathf.SmoothStep(0,1,recovery/.4f))
                :Vector3.Slerp(lowered,idleBlade.normalized,Mathf.SmoothStep(0,1,(recovery-.4f)/.6f));
            result.hipYaw=tuning.cutFinishHipYaw[strike]*(1-settle);
            result.chestYaw=tuning.cutFinishChestYaw[strike]*(1-settle);
            result.lean=0;result.crouch=.025f*(1-settle);
        }
        return result;
    }
    static MouseCombatKeyPose CombatPose(int strike,float phase,Vector3 idleHand,Vector3 idleBlade)
    {
        var keys=(MouseCombatKeyPose[])(strike==0?tuning.firstStrike:strike==1?tuning.secondStrike:tuning.thirdStrike).Clone();
        if(strike==0){keys[0].hand=idleHand;keys[0].blade=idleBlade;keys[0].hipYaw=keys[0].chestYaw=keys[0].lean=keys[0].crouch=0;}
        keys[keys.Length-1].hand=idleHand;keys[keys.Length-1].blade=idleBlade;
        int i=0;while(i<keys.Length-2&&phase>keys[i+1].time)i++;
        var a=keys[i];var b=keys[i+1];var p=keys[Mathf.Max(0,i-1)];var n=keys[Mathf.Min(keys.Length-1,i+2)];
        float span=b.time-a.time,u=Mathf.Clamp01((phase-a.time)/Mathf.Max(.001f,span));
        // Time-aware Hermite tangents keep velocity continuous through contact and
        // follow-through, rather than stopping at each posed key.
        Func<float,float,float,float,float> curve=(v0,v1,v2,v3)=>{
            float m0=i==0?0:(v2-v0)/Mathf.Max(.001f,b.time-p.time)*span;
            float m1=i+1==keys.Length-1?0:(v3-v1)/Mathf.Max(.001f,n.time-a.time)*span;
            return (2*u*u*u-3*u*u+1)*v1+(u*u*u-2*u*u+u)*m0+(-2*u*u*u+3*u*u)*v2+(u*u*u-u*u)*m1;
        };
        var result=a;
        for(int axis=0;axis<3;axis++){result.hand[axis]=curve(p.hand[axis],a.hand[axis],b.hand[axis],n.hand[axis]);result.blade[axis]=curve(p.blade[axis],a.blade[axis],b.blade[axis],n.blade[axis]);}
        result.blade.Normalize();result.hipYaw=curve(p.hipYaw,a.hipYaw,b.hipYaw,n.hipYaw);result.chestYaw=curve(p.chestYaw,a.chestYaw,b.chestYaw,n.chestYaw);
        result.lean=curve(p.lean,a.lean,b.lean,n.lean);result.crouch=curve(p.crouch,a.crouch,b.crouch,n.crouch);return result;
    }
    static void ApplyCombatBody(Transform character,Transform[] bones,Quaternion[] idle,Vector3 idleHips,MouseCombatKeyPose pose)
    {
        bones[0].localRotation=idle[0];bones[0].rotation=Quaternion.AngleAxis(pose.hipYaw,character.up)*bones[0].rotation;
        bones[0].position=idleHips-character.up*Mathf.Max(0,pose.crouch)+character.forward*(pose.lean*.004f);
        float[] shares={.25f,.35f,.4f};
        for(int i=1;i<=3;i++)
        {bones[i].localRotation=idle[i];bones[i].rotation=Quaternion.AngleAxis(pose.chestYaw*shares[i-1],character.up)*Quaternion.AngleAxis(pose.lean*shares[i-1],character.right)*bones[i].rotation;}
        for(int i=4;i<=6;i++)bones[i].localRotation=idle[i];
    }
    static void ApplyCombatArm(Transform character,Transform[] bones,Quaternion[] idle,MouseCombatKeyPose pose,Quaternion handFrame,ref float previousTwist,float dt)
    {
        for(int i=11;i<=14;i++)bones[i].localRotation=idle[i];
        var upper=bones[12];var lower=bones[13];var hand=bones[14];
        var target=character.TransformPoint(pose.hand);
        float reach=(Vector3.Distance(upper.position,lower.position)+Vector3.Distance(lower.position,hand.position))*.96f;
        target=upper.position+Vector3.ClampMagnitude(target-upper.position,reach);
        // Elbow stays outside the belly; retain a small bend even at maximum reach.
        var pole=character.right*.8f-character.up*.45f-character.forward*.15f;
        if(tuning.combatElbowGripAlignment>0)
        {
            var aim=(target-upper.position).normalized;
            float a=Vector3.Distance(upper.position,lower.position),b=Vector3.Distance(lower.position,hand.position),d=Vector3.Distance(upper.position,target);
            float along=(a*a-b*b+d*d)/(2*Mathf.Max(.001f,d));
            float height=Mathf.Sqrt(Mathf.Max(.000001f,a*a-along*along));
            var elbowBlade=character.TransformDirection(pose.blade).normalized;
            var projected=Vector3.ProjectOnPlane(elbowBlade,aim);
            var baseline=Vector3.ProjectOnPlane(pole,aim).normalized;
            if(previousCombatElbowPole.sqrMagnitude<.001f)previousCombatElbowPole=baseline;
            if(projected.magnitude>.15f)
            {
                float ratio=Mathf.Clamp((d-along)*Vector3.Dot(aim,elbowBlade)/(height*projected.magnitude),-.95f,.95f);
                var first=projected.normalized*ratio;
                var side=Vector3.Cross(aim,projected.normalized)*Mathf.Sqrt(1-ratio*ratio);
                var p=first+side;var q=first-side;
                var fitted=Vector3.Dot(p,previousCombatElbowPole)>Vector3.Dot(q,previousCombatElbowPole)?p:q;
                float weight=tuning.combatElbowGripAlignment*Mathf.SmoothStep(0,1,(projected.magnitude-.15f)/.25f);
                var desiredPole=Vector3.Slerp(baseline,fitted,weight);
                previousCombatElbowPole=Vector3.Slerp(previousCombatElbowPole,desiredPole,1-Mathf.Exp(-dt/.04f)).normalized;
                pole=previousCombatElbowPole;
            }
        }
        var original=hand.rotation;
        PlantLeg(upper,lower,hand,target,original,pole);
        // Restore neutral wrist relative to the now-solved forearm, then fit the
        // fixed socket direction with an explicit anatomical bend budget.
        hand.localRotation=idle[14];var neutral=hand.rotation;
        var blade=character.TransformDirection(pose.blade);
        var forearmAxis=(hand.position-lower.position).normalized;
        var localBlade=handFrame*Vector3.forward;
        var from=Vector3.ProjectOnPlane(neutral*localBlade,forearmAxis);
        var to=Vector3.ProjectOnPlane(blade,forearmAxis);
        if(from.sqrMagnitude>.001f&&to.sqrMagnitude>.001f)
        {
            // Share the grip turn with forearm pronation. Asking only the wrist to
            // supply this rotation left the blade vertical even during the cut.
            float twist=Vector3.SignedAngle(from,to,forearmAxis);
            float nearest=previousTwist+Mathf.DeltaAngle(previousTwist,twist);
            nearest=Mathf.Clamp(nearest,-tuning.maximumCombatForearmRoll,tuning.maximumCombatForearmRoll);
            twist=Mathf.MoveTowards(previousTwist,nearest,tuning.combatForearmTurnSpeed*dt);
            previousTwist=twist;
            lower.rotation=Quaternion.AngleAxis(twist,forearmAxis)*lower.rotation;
            hand.localRotation=idle[14];neutral=hand.rotation;
        }
        var desired=Quaternion.FromToRotation(neutral*localBlade,blade)*neutral;
        hand.rotation=Quaternion.RotateTowards(neutral,desired,tuning.maximumCombatWristBend);
    }
    internal static void FitPlanarGrip(Transform[] arm,Quaternion desiredHand,Quaternion[] reference)
    {
        var target=arm[2].position;var shoulder=arm[0].position;
        var originalTarget=target;
        float upperLength=Vector3.Distance(arm[0].position,arm[1].position);
        var forearmVector=arm[1].InverseTransformDirection(arm[2].position-arm[1].position);
        var idealForearm=desiredHand*Quaternion.Inverse(reference[2]);
        var idealOffset=idealForearm*forearmVector;
        var idealTarget=shoulder+(originalTarget-idealOffset-shoulder).normalized*upperLength+idealOffset;
        var aim=(target-shoulder).normalized;
        var baseline=Vector3.ProjectOnPlane(arm[1].position-shoulder,aim).normalized;
        var originalUpper=arm[0].rotation;
        float bestScore=float.PositiveInfinity,bestAngle=0;
        var best=new Quaternion[3];
        Action<float> evaluate=angle=>{
            arm[0].rotation=originalUpper;arm[1].localRotation=reference[1];arm[2].localRotation=reference[2];
            var pole=Quaternion.AngleAxis(angle,aim)*baseline;
            PlantLeg(arm[0],arm[1],arm[2],target,desiredHand,pole);
            arm[2].localRotation=reference[2];
            var forearmAxis=(arm[2].position-arm[1].position).normalized;
            var from=Vector3.ProjectOnPlane(arm[1].rotation*Vector3.right,forearmAxis);
            var to=Vector3.ProjectOnPlane(idealForearm*Vector3.right,forearmAxis);
            if(from.sqrMagnitude<.001f||to.sqrMagnitude<.001f)
            {from=Vector3.ProjectOnPlane(arm[1].rotation*Vector3.up,forearmAxis);to=Vector3.ProjectOnPlane(idealForearm*Vector3.up,forearmAxis);}
            if(from.sqrMagnitude>.001f&&to.sqrMagnitude>.001f)
                arm[1].rotation=Quaternion.AngleAxis(Vector3.SignedAngle(from,to,forearmAxis),forearmAxis)*arm[1].rotation;
            arm[2].rotation=desiredHand;
            float wrist=Quaternion.Angle(reference[2],arm[2].localRotation);
            float forearm=Quaternion.Angle(reference[1],arm[1].localRotation);
            float upper=Quaternion.Angle(originalUpper,arm[0].rotation);
            float score=wrist*wrist+forearm*forearm*.025f+upper*upper*.01f;
            if(score<bestScore){bestScore=score;bestAngle=angle;for(int i=0;i<3;i++)best[i]=arm[i].localRotation;}
        };
        Action solve=()=>{
            bestScore=float.PositiveInfinity;
            aim=(target-shoulder).normalized;
            baseline=Vector3.ProjectOnPlane(baseline,aim).normalized;
            for(int angle=-180;angle<180;angle+=10)evaluate(angle);
            float coarse=bestAngle;for(float angle=coarse-10;angle<=coarse+10;angle+=1)evaluate(angle);
            for(int i=0;i<3;i++)arm[i].localRotation=best[i];
        };
        solve();
        // Keep the blade's full orientation, not just its length axis. If the
        // original hand location demands excessive wrist bend, move the arm's
        // target toward its neutral-grip reachable position instead of twisting the wrist.
        for(int step=1;step<=10&&Quaternion.Angle(reference[2],arm[2].localRotation)>tuning.maximumCombatWristBend;step++)
        {target=Vector3.Lerp(originalTarget,idealTarget,step*.1f);solve();}
    }
    static void BakePlanarFirstStrike(AnimationClip clip,GameObject character,Animator animator,Transform[] bones,MeshFilter sword,AnimationClip idle,float duration,int samples)
    {
        var arm=new[]{bones[12],bones[13],bones[14]};
        idle.SampleAnimation(animator.gameObject,0);clip.SampleAnimation(animator.gameObject,0);
        var neutral=arm.Select(t=>t.localRotation).ToArray();
        idle.SampleAnimation(animator.gameObject,0);clip.SampleAnimation(animator.gameObject,duration*tuning.planarArmPoseSample);
        var loadLocal=arm.Select(t=>t.localRotation).ToArray();
        var originalBlade=sword.transform.TransformDirection(Vector3.right).normalized;
        var loadBlade=character.transform.TransformDirection(tuning.planarLoadBlade.normalized);
        var finishBlade=character.transform.TransformDirection(tuning.planarFinishBlade.normalized);
        var loadUpper=Quaternion.FromToRotation(originalBlade,loadBlade)*arm[0].rotation;
        var finishUpper=Quaternion.FromToRotation(loadBlade,finishBlade)*loadUpper;
        var rawLoadUpper=loadUpper;var rawFinishUpper=finishUpper;
        var planeNormal=Vector3.Cross(loadBlade,finishBlade).normalized;
        if(Vector3.Dot(planeNormal,character.transform.right)<0)planeNormal=-planeNormal;
        var elbowPole=character.transform.forward+planeNormal*tuning.planarElbowOutwardBias;
        Func<Quaternion,Vector3,Quaternion> forwardRoll=(rotation,blade)=>{
            arm[0].rotation=rotation;
            for(int joint=1;joint<3;joint++)arm[joint].localRotation=loadLocal[joint];
            var from=Vector3.ProjectOnPlane(arm[2].position-arm[0].position,blade);
            var toward=Vector3.ProjectOnPlane(elbowPole,blade);
            return from.sqrMagnitude>.000001f&&toward.sqrMagnitude>.000001f
                ?Quaternion.AngleAxis(Vector3.SignedAngle(from,toward,blade),blade)*rotation:rotation;
        };
        loadUpper=forwardRoll(rawLoadUpper,loadBlade);finishUpper=forwardRoll(rawFinishUpper,finishBlade);
        arm[0].rotation=loadUpper;for(int joint=1;joint<3;joint++)arm[joint].localRotation=loadLocal[joint];
        var loadHandRotation=arm[2].rotation;
        arm[0].rotation=finishUpper;for(int joint=1;joint<3;joint++)arm[joint].localRotation=loadLocal[joint];
        FitPlanarGrip(arm,Quaternion.FromToRotation(loadBlade,finishBlade)*loadHandRotation,loadLocal);
        finishUpper=arm[0].rotation;var finishLocal=arm.Select(t=>t.localRotation).ToArray();
        var phases=tuning.planarStrikePhases;
        if(phases.x<=0||phases.y<=phases.x||phases.z<phases.y||phases.w<=phases.z||phases.w>1)
            throw new InvalidOperationException("Planar Strike Phases must increase: load, cut, hold, recovery.");
        var curves=Enumerable.Range(0,12).Select(i=>new AnimationCurve()).ToArray();
        for(int frame=0;frame<=samples;frame++)
        {
            float phase=(float)frame/samples,time=duration*phase;
            idle.SampleAnimation(animator.gameObject,0);clip.SampleAnimation(animator.gameObject,time);
            // First choose the forward hand path, then solve elbow/forearm and
            // bounded wrist bend for a parallel-transported full grip rotation.
            // Forward-path roll must never leak into the blade's axial orientation.
            if(phase<=phases.x)
            {
                float blend=Mathf.SmoothStep(0,1,phase/phases.x);
                var idleUpper=arm[0].parent.rotation*neutral[0];
                arm[0].rotation=Quaternion.Slerp(idleUpper,loadUpper,blend);
                for(int joint=1;joint<3;joint++)arm[joint].localRotation=Quaternion.Slerp(neutral[joint],loadLocal[joint],blend);
            }
            else if(phase<=phases.z)
            {
                float blend=Mathf.SmoothStep(0,1,(phase-phases.x)/(phases.y-phases.x));
                arm[0].rotation=forwardRoll(Quaternion.Slerp(rawLoadUpper,rawFinishUpper,blend),Vector3.Slerp(loadBlade,finishBlade,blend));
                for(int joint=1;joint<3;joint++)arm[joint].localRotation=loadLocal[joint];
                var blade=Vector3.Slerp(loadBlade,finishBlade,blend);
                FitPlanarGrip(arm,Quaternion.FromToRotation(loadBlade,blade)*loadHandRotation,loadLocal);
            }
            else
            {
                float blend=Mathf.SmoothStep(0,1,(phase-phases.z)/(phases.w-phases.z));
                var idleUpper=arm[0].parent.rotation*neutral[0];
                arm[0].rotation=Quaternion.Slerp(finishUpper,idleUpper,blend);
                for(int joint=1;joint<3;joint++)arm[joint].localRotation=Quaternion.Slerp(finishLocal[joint],neutral[joint],blend);
            }
            for(int joint=0;joint<3;joint++)for(int axis=0;axis<4;axis++)curves[joint*4+axis].AddKey(time,arm[joint].localRotation[axis]);
        }
        for(int joint=0;joint<3;joint++)for(int axis=0;axis<4;axis++)
        {
            var curve=curves[joint*4+axis];
            for(int key=0;key<curve.length;key++){AnimationUtility.SetKeyLeftTangentMode(curve,key,AnimationUtility.TangentMode.Linear);AnimationUtility.SetKeyRightTangentMode(curve,key,AnimationUtility.TangentMode.Linear);}
            clip.SetCurve(AnimationUtility.CalculateTransformPath(arm[joint],animator.transform),typeof(Transform),"m_LocalRotation."+"xyzw"[axis],curve);
        }
        clip.EnsureQuaternionContinuity();
    }
    static void RetimeAttack(AnimationClip clip,int strike)
    {
        if(!tuning.retimeAttacks)return;
        float originalDuration=clip.length;
        float duration=Mathf.Clamp(tuning.attackClipSeconds[strike],.6f,3f);
        // Sample the final playback timeline at 120 Hz. Sampling the old, much
        // longer timeline at 240 Hz needlessly multiplied every serialized curve.
        // Validate monotonic timing: a custom Inspector curve must never reverse time.
        float previous=-1;
        for(int i=0;i<=1000;i++)
        {
            float value=tuning.attackTiming.Evaluate(i/1000f);
            if(value<previous||value<-.0001f||value>1.0001f)throw new InvalidOperationException("Attack Timing must increase continuously from 0 to 1.");
            previous=value;
        }
        if(Mathf.Abs(tuning.attackTiming.Evaluate(0))>.001f||Mathf.Abs(tuning.attackTiming.Evaluate(1)-1)>.001f)throw new InvalidOperationException("Attack Timing endpoints must be (0,0) and (1,1).");
        int count=Mathf.CeilToInt(duration*120);
        var sourceTimes=new float[count+1];
        for(int i=0;i<=count;i++)
        {
            float targetPhase=(float)i/count,lo=0f,hi=1f;
            for(int iteration=0;iteration<20;iteration++){float mid=(lo+hi)*.5f;if(tuning.attackTiming.Evaluate(mid)<targetPhase)lo=mid;else hi=mid;}
            sourceTimes[i]=(i==0?0f:i==count?1f:(lo+hi)*.5f)*originalDuration;
        }
        foreach(var binding in AnimationUtility.GetCurveBindings(clip))
        {
            var source=AnimationUtility.GetEditorCurve(clip,binding);
            var keys=new Keyframe[count+1];
            for(int i=0;i<=count;i++)
            {
                keys[i]=new Keyframe((float)i/count*duration,source.Evaluate(sourceTimes[i]));
            }
            var curve=new AnimationCurve(keys);
            for(int i=0;i<keys.Length;i++){AnimationUtility.SetKeyLeftTangentMode(curve,i,AnimationUtility.TangentMode.Linear);AnimationUtility.SetKeyRightTangentMode(curve,i,AnimationUtility.TangentMode.Linear);}
            AnimationUtility.SetEditorCurve(clip,binding,curve);
        }
        clip.EnsureQuaternionContinuity();
    }
    static Quaternion ChestFrame(Transform hips,Transform neck,Transform leftArm,Transform rightArm)
    {
        var right=(rightArm.position-leftArm.position).normalized;
        var up=Vector3.ProjectOnPlane(neck.position-hips.position,right).normalized;
        return Quaternion.LookRotation(Vector3.Cross(right,up),up);
    }
    static Quaternion LimbFrame(Vector3 lengthAxis,Vector3 thumbSide)
    {
        return Quaternion.LookRotation(Vector3.ProjectOnPlane(thumbSide,lengthAxis).normalized,lengthAxis.normalized);
    }
    static Quaternion SmoothClearance(Quaternion[] corrections,int index,float dt)
    {
        float sigma=Mathf.Max(.01f,tuning.clearanceSmoothingSeconds);
        int radius=Mathf.CeilToInt(sigma*3f/dt);float total=0;
        var mean=Quaternion.identity;
        for(int sample=Mathf.Max(0,index-radius);sample<=Mathf.Min(corrections.Length-1,index+radius);sample++)
        {
            float distance=(sample-index)*dt;float weight=Mathf.Exp(-distance*distance/(2*sigma*sigma));
            mean=Quaternion.Slerp(mean,corrections[sample],weight/(total+weight));total+=weight;
        }
        return mean;
    }
    static void TransferSwordArm(Transform[] sourceArm,Transform[] targetArm,Quaternion chestTransfer,Quaternion[] axisConversions)
    {
        // Work in an anatomical chest frame, not incompatible FBX world/bind axes.
        // Keep the mouse's bone lengths while retaining source extension, twist and wrist action.
        for(int joint=0;joint<sourceArm.Length;joint++)
        {
            var desired=chestTransfer*sourceArm[joint].rotation*axisConversions[joint];
            targetArm[joint].rotation=Quaternion.Slerp(targetArm[joint].rotation,desired,tuning.swordArmMotion);
        }
    }
    static void TransferTorso(Transform[] bones,Quaternion[] idle,Quaternion idleHipRotation,Quaternion sourceDelta,Quaternion sourceHipBasis,float weight)
    {
        // Source delta is pelvis-relative, so a spinning human root does not twist
        // the mouse backwards. Convert it to character axes before applying limits.
        var delta=sourceHipBasis*sourceDelta*Quaternion.Inverse(sourceHipBasis);
        delta=Quaternion.Slerp(Quaternion.identity,delta,tuning.sourceTorsoMotion*weight);
        var twist=new Quaternion(0,delta.y,0,delta.w).normalized;
        var lean=delta*Quaternion.Inverse(twist);
        var bounded=Quaternion.RotateTowards(Quaternion.identity,lean,tuning.maximumTorsoLean)
            *Quaternion.RotateTowards(Quaternion.identity,twist,tuning.maximumTorsoYaw);
        var pelvisFrame=bones[0].rotation*Quaternion.Inverse(idleHipRotation);
        float[] shares={.25f,.35f,.4f};
        for(int joint=1;joint<=3;joint++)
        {
            bones[joint].localRotation=idle[joint];
            var share=Quaternion.Slerp(Quaternion.identity,bounded,shares[joint-1]);
            bones[joint].rotation=pelvisFrame*share*Quaternion.Inverse(pelvisFrame)*bones[joint].rotation;
        }
    }
    sealed class SwordHeadFit : IDisposable
    {
        readonly Mesh surface=new Mesh();
        readonly MeshCollider collider;
        readonly SkinnedMeshRenderer skin;
        readonly MeshFilter sword;
        readonly Transform character,head;
        readonly Quaternion headRest;
        readonly float headStability;
        readonly int[] triangles;
        Quaternion previousArm=Quaternion.identity,previousWrist=Quaternion.identity,currentRawArm,currentRawWrist;
        float step=1f/60f;
        public void Reset(float dt){previousArm=previousWrist=Quaternion.identity;step=dt;}
        public SwordHeadFit(PreviewRenderUtility preview,GameObject target,SkinnedMeshRenderer renderer)
        {
            skin=renderer;character=target.transform;
            var all=target.GetComponentsInChildren<Transform>(true);
            head=all.First(t=>t.name=="spine.006");
            // Match the runtime head overlay, including its bind-frame reference.
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab");
            headRest=Quaternion.Inverse(prefab.transform.rotation)*prefab.GetComponentsInChildren<Transform>(true).First(t=>t.name=="spine.006").rotation;
            var player=new SerializedObject(target.GetComponent<NetworkMousePlayer>());
            headStability=player.FindProperty("attackHeadStability").floatValue;
            var socket=all.First(t=>t.name=="RightHandWeaponSocket");
            sword=socket.GetComponentInChildren<MeshFilter>(true);
            // Use exactly the same grip-preserving socket calibration as runtime.
            if(sword&&player.FindProperty("correctAttackBladeAxis").boolValue)
            {
                var axis=player.FindProperty("attackBladeAxisInHand").vector3Value.normalized;
                var bounds=sword.sharedMesh.bounds;var grip=bounds.center;grip.x=Mathf.Lerp(bounds.min.x,bounds.max.x,.11f);
                var gripWorld=sword.transform.TransformPoint(grip);var inSocket=socket.InverseTransformPoint(gripWorld);var inHand=socket.parent.InverseTransformPoint(gripWorld);
                var blade=socket.parent.InverseTransformDirection(sword.transform.TransformDirection(Vector3.right));
                socket.localRotation=Quaternion.FromToRotation(blade,axis)*socket.localRotation;
                socket.localPosition=inHand-socket.localRotation*Vector3.Scale(socket.localScale,inSocket);
            }
            var ids=skin.bones.Select((b,i)=>new{b,i}).Where(x=>x.b&&(x.b.name=="spine.005"||x.b.name.StartsWith("spine.006"))).Select(x=>x.i).ToArray();
            var headVertices=skin.sharedMesh.boneWeights.Select(w=>(ids.Contains(w.boneIndex0)?w.weight0:0)+(ids.Contains(w.boneIndex1)?w.weight1:0)+(ids.Contains(w.boneIndex2)?w.weight2:0)+(ids.Contains(w.boneIndex3)?w.weight3:0)>.5f).ToArray();
            var meshTris=skin.sharedMesh.triangles;
            triangles=Enumerable.Range(0,meshTris.Length/3).Where(i=>headVertices[meshTris[i*3]]&&headVertices[meshTris[i*3+1]]&&headVertices[meshTris[i*3+2]]).SelectMany(i=>new[]{meshTris[i*3],meshTris[i*3+1],meshTris[i*3+2]}).ToArray();
            var obj=new GameObject("Temporary attack head clearance");preview.AddSingleGO(obj);
            obj.transform.SetPositionAndRotation(skin.transform.position,skin.transform.rotation);collider=obj.AddComponent<MeshCollider>();
        }
        bool Clear()
        {
            var bounds=sword.sharedMesh.bounds;var a=bounds.center;var b=bounds.center;
            a.x=Mathf.Lerp(bounds.min.x,bounds.max.x,.24f);b.x=bounds.max.x;
            var start=sword.transform.TransformPoint(a);var end=sword.transform.TransformPoint(b);
            var delta=end-start;float length=delta.magnitude;
            // Parallel rays provide a small surface margin instead of a binary centerline snap.
            var offsets=new[]{Vector3.zero,character.right*tuning.headClearance,-character.right*tuning.headClearance,character.up*tuning.headClearance,-character.up*tuning.headClearance};
            foreach(var offset in offsets)
            {
                RaycastHit hit;
                if(collider.Raycast(new Ray(start+offset,delta/length),out hit,length)||collider.Raycast(new Ray(end+offset,-delta/length),out hit,length))return false;
            }
            return true;
        }
        bool FitWrist(Transform hand,Quaternion original)
        {
            var blade=sword.transform.TransformDirection(Vector3.right);
            var directions=new[]{character.forward,character.right,character.up,-character.up};
            var axes=directions.Select(d=>Vector3.Cross(blade,d).normalized).ToArray();
            var limits=directions.Select(d=>Mathf.Min(tuning.maximumWristClearanceAngle,Vector3.Angle(blade,d))).ToArray();
            for(float angle=1;angle<=tuning.maximumWristClearanceAngle+1;angle++)for(int direction=0;direction<axes.Length;direction++)
            {
                if(axes[direction].sqrMagnitude<.001f||angle>limits[direction]+1)continue;
                float candidate=Mathf.Min(angle,limits[direction]);hand.rotation=Quaternion.RotateTowards(currentRawWrist,Quaternion.AngleAxis(candidate,axes[direction])*original,tuning.maximumWristClearanceAngle);
                if(Clear())
                {
                    float low=Mathf.Max(0,candidate-1),high=candidate;
                    for(int i=0;i<6;i++){float mid=(low+high)*.5f;hand.rotation=Quaternion.RotateTowards(currentRawWrist,Quaternion.AngleAxis(mid,axes[direction])*original,tuning.maximumWristClearanceAngle);if(Clear())high=mid;else low=mid;}
                    hand.rotation=Quaternion.RotateTowards(currentRawWrist,Quaternion.AngleAxis(high,axes[direction])*original,tuning.maximumWristClearanceAngle);return true;
                }
            }
            hand.rotation=original;return false;
        }
        public void Apply(Transform upper,Transform hand)
        {
            if(!sword||!tuning.fitSwordToHead)return;
            currentRawArm=upper.rotation;currentRawWrist=hand.rotation;
            try
            {
            var headRotation=head.rotation;
            head.rotation=Quaternion.Slerp(head.rotation,character.rotation*headRest,headStability);
            skin.BakeMesh(surface);head.rotation=headRotation;
            surface.triangles=triangles;surface.RecalculateBounds();collider.sharedMesh=null;collider.sharedMesh=surface;
            // Continue a nearby safe solution instead of switching between unrelated
            // outward/forward solutions on consecutive frames. Only the correction decays.
            upper.rotation=Quaternion.RotateTowards(previousArm,Quaternion.identity,150f*step)*currentRawArm;
            hand.rotation=Quaternion.RotateTowards(previousWrist,Quaternion.identity,150f*step)*currentRawWrist;
            if(Clear())return;
            var original=upper.rotation;var wrist=hand.rotation;
            var offset=hand.position-upper.position;
            var directions=new[]{character.right,character.forward,(character.right+character.forward).normalized,(character.right*.5f+character.forward).normalized,(character.right+character.forward*.5f).normalized};
            var axes=directions.Select(d=>Vector3.Cross(offset,d).normalized).ToArray();
            var limits=directions.Select(d=>Mathf.Min(tuning.maximumArmClearanceAngle,Vector3.Angle(offset,d))).ToArray();
            Action<Vector3,float> pose=(axis,angle)=>{upper.rotation=Quaternion.RotateTowards(currentRawArm,Quaternion.AngleAxis(angle,axis)*original,tuning.maximumArmClearanceAngle);hand.rotation=wrist;};
            for(float angle=1;angle<=tuning.maximumArmClearanceAngle+1;angle+=1)
            {
                for(int direction=0;direction<axes.Length;direction++)
                {
                    if(axes[direction].sqrMagnitude<.001f||angle>limits[direction]+1)continue;
                    float candidate=Mathf.Min(limits[direction],angle);pose(axes[direction],candidate);
                    if(Clear())
                    {
                        float low=Mathf.Max(0,candidate-1),high=candidate;
                        for(int iteration=0;iteration<6;iteration++){float mid=(low+high)*.5f;pose(axes[direction],mid);if(Clear())high=mid;else low=mid;}
                        pose(axes[direction],high);return;
                    }
                }
            }
            // Do not leave a failed search in an arbitrary extreme arm pose.
            upper.rotation=original;hand.rotation=wrist;
            if(FitWrist(hand,wrist))return;
            // A small combined adjustment is preferable to fully extending the arm sideways.
            for(float angle=5;angle<=tuning.maximumArmClearanceAngle;angle+=5)for(int direction=0;direction<axes.Length;direction++)
            {
                if(axes[direction].sqrMagnitude<.001f||angle>limits[direction])continue;
                pose(axes[direction],angle);
                if(FitWrist(hand,wrist))return;
            }
            upper.rotation=original;hand.rotation=wrist;
            }
            finally
            {
                previousArm=upper.rotation*Quaternion.Inverse(currentRawArm);
                previousWrist=hand.rotation*Quaternion.Inverse(currentRawWrist);
            }
        }
        public void Dispose(){UnityEngine.Object.DestroyImmediate(collider.gameObject);UnityEngine.Object.DestroyImmediate(surface);}
    }
    static void KeepSwordInFront(Transform upper,Transform forearm,Transform hand,Transform character)
    {
        var shoulder=upper.position;
        float a=Vector3.Distance(shoulder,forearm.position),b=Vector3.Distance(forearm.position,hand.position);
        var offset=Quaternion.Inverse(character.rotation)*(hand.position-shoulder);
        float yaw=Mathf.Atan2(offset.x,offset.z)*Mathf.Rad2Deg;
        float horizontal=new Vector2(offset.x,offset.z).magnitude;
        var corrected=Quaternion.Euler(0,Mathf.Clamp(yaw,-tuning.maximumSwordHandYaw,tuning.maximumSwordHandYaw),0)*Vector3.forward*horizontal+Vector3.up*offset.y;
        var aim=character.rotation*corrected.normalized;
        float distance=Mathf.Clamp(corrected.magnitude,Mathf.Abs(a-b)+.001f,(a+b)*.99f);
        var bend=Vector3.ProjectOnPlane(forearm.position-shoulder,aim);
        if(bend.sqrMagnitude<.000001f)bend=Vector3.ProjectOnPlane(character.right-character.up,aim);
        bend.Normalize();float along=(a*a-b*b+distance*distance)/(2*distance);
        var elbow=shoulder+aim*along+bend*Mathf.Sqrt(Mathf.Max(0,a*a-along*along));
        var wrist=hand.rotation;
        upper.rotation=Quaternion.FromToRotation(forearm.position-shoulder,elbow-shoulder)*upper.rotation;
        forearm.rotation=Quaternion.FromToRotation(hand.position-forearm.position,shoulder+aim*distance-forearm.position)*forearm.rotation;
        var blade=wrist*Vector3.up;
        var safeBlade=Vector3.RotateTowards(character.forward,blade,tuning.maximumBladeBackswing*Mathf.Deg2Rad,0).normalized;
        hand.rotation=Quaternion.FromToRotation(blade,safeBlade)*wrist;
    }
    static Quaternion LimitBody(Quaternion delta,float unwrappedYaw)
    {
        var yaw=new Quaternion(0,delta.y,0,delta.w);float mag=Mathf.Sqrt(yaw.y*yaw.y+yaw.w*yaw.w);
        yaw=mag>.0001f?new Quaternion(0,yaw.y/mag,0,yaw.w/mag):Quaternion.identity;
        // Keep the direction of an authored turn. Sine compression wrongly reversed
        // the hips at 90 degrees while the source sword continued the same swing.
        var turn=tuning.continuousPelvisTurn
            ?Quaternion.AngleAxis(tuning.pelvisYaw*(2f/Mathf.PI)*Mathf.Atan(unwrappedYaw*tuning.sourceHeadingScale/Mathf.Max(1f,tuning.pelvisYaw)),Vector3.up)
            :Quaternion.RotateTowards(Quaternion.identity,yaw,tuning.pelvisYaw);
        return Quaternion.RotateTowards(Quaternion.identity,delta*Quaternion.Inverse(yaw),tuning.pelvisLean)*turn;
    }
    internal static void PlantLeg(Transform thigh,Transform shin,Transform foot,Vector3 target,Quaternion rotation,Vector3 kneePole)
    {
        Vector3 hip=thigh.position;
        float a=Vector3.Distance(hip,shin.position),b=Vector3.Distance(shin.position,foot.position);
        Vector3 offset=target-hip;
        float distance=Mathf.Clamp(offset.magnitude,Mathf.Abs(a-b)+.00001f,(a+b)*.9999f);
        Vector3 aim=offset.normalized;
        Vector3 bend=Vector3.ProjectOnPlane(kneePole,aim);
        if(bend.sqrMagnitude<.000001f)bend=Vector3.ProjectOnPlane(Vector3.forward,aim);
        bend.Normalize();
        float along=(a*a-b*b+distance*distance)/(2f*distance);
        Vector3 knee=hip+aim*along+bend*Mathf.Sqrt(Mathf.Max(0f,a*a-along*along));
        thigh.rotation=Quaternion.FromToRotation(shin.position-hip,knee-hip)*thigh.rotation;
        shin.rotation=Quaternion.FromToRotation(foot.position-shin.position,hip+aim*distance-shin.position)*shin.rotation;
        foot.rotation=rotation;
    }

    static Avatar HumanAvatar(GameObject root,bool mouse)
    {
        string[] human={"Hips","Spine","Chest","UpperChest","Neck","Head","LeftShoulder","LeftUpperArm","LeftLowerArm","LeftHand","RightShoulder","RightUpperArm","RightLowerArm","RightHand","LeftUpperLeg","LeftLowerLeg","LeftFoot","LeftToes","RightUpperLeg","RightLowerLeg","RightFoot","RightToes"};
        string[] target={"spine","spine.001","spine.002","spine.003","spine.004","spine.006","shoulder.L","upper_arm.L","forearm.L","hand.L","shoulder.R","upper_arm.R","forearm.R","hand.R","thigh.L","shin.L","foot.L","toe.L","thigh.R","shin.R","foot.R","toe.R"};
        string[] source={"Hips","Spine","Chest","UpperChest","Neck","Head","Left_Shoulder","Left_UpperArm","Left_LowerArm","Left_Hand","Right_Shoulder","Right_UpperArm","Right_LowerArm","Right_Hand","Left_UpperLeg","Left_LowerLeg","Left_Foot","Left_Toes","Right_UpperLeg","Right_LowerLeg","Right_Foot","Right_Toes"};
        var mapping=mouse?target:source.Select(SourceBone).ToArray();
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
        const string tuningPath="Assets/Animations/MouseSwordAttackTuning.asset";
        tuning=AssetDatabase.LoadAssetAtPath<MouseSwordAttackTuning>(tuningPath);
        if(!tuning){tuning=ScriptableObject.CreateInstance<MouseSwordAttackTuning>();AssetDatabase.CreateAsset(tuning,tuningPath);}
        if(tuning.useAuthoredFirstStrike)return MouseAuthoredSwordAttack.Build(tuning);
        var preview=new PreviewRenderUtility();
        var clips=new AnimationClip[3];
        var fullClips=new AnimationClip[3];
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab");
        var target=preview.InstantiatePrefabInScene(prefab);
        var previewPlayer=new SerializedObject(target.GetComponent<NetworkMousePlayer>());
        previewPlayer.FindProperty("correctAttackBladeAxis").boolValue=!tuning.bakeWeaponGrip&&!tuning.preserveSourceSwordArc;
        previewPlayer.FindProperty("attackBladeAxisInHand").vector3Value=tuning.bladeDirectionInRetargetedHand.normalized;
        previewPlayer.ApplyModifiedPropertiesWithoutUndo();
        var animator=target.GetComponentInChildren<Animator>();
        var targetAll=target.GetComponentsInChildren<Transform>(true);
        var targetRest=targetAll.Select(t=>t.localRotation).ToArray();
        var targetBones=MouseBones.Select(n=>targetAll.First(t=>t.name==n)).ToArray();
        var weaponSocket=targetAll.First(t=>t.name=="RightHandWeaponSocket");
        var weaponMesh=weaponSocket.GetComponentInChildren<MeshFilter>(true);
        var fixedBladeAxis=weaponSocket.parent.InverseTransformDirection(weaponMesh.transform.TransformDirection(Vector3.right));
        var gripCalibration=tuning.bakeWeaponGrip&&tuning.bladeDirectionInRetargetedHand.sqrMagnitude>.001f
            ?Quaternion.FromToRotation(fixedBladeAxis,tuning.bladeDirectionInRetargetedHand.normalized):Quaternion.identity;
        var targetChestReference=Quaternion.Inverse(targetBones[3].rotation)*ChestFrame(targetBones[0],targetBones[4],targetBones[8],targetBones[12]);
        var targetSwordArm=new[]{targetBones[11],targetBones[12],targetBones[13],targetBones[14]};
        var targetLimbFrames=new[]{
            LimbFrame(targetBones[12].localPosition,Vector3.forward),
            LimbFrame(targetBones[13].localPosition,Vector3.forward),
            LimbFrame(targetBones[14].localPosition,Vector3.forward),
            LimbFrame(targetAll.First(t=>t.name=="middle.01.R").localPosition,
                targetAll.First(t=>t.name=="index.01.R").localPosition-targetAll.First(t=>t.name=="pinky.01.R").localPosition)};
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
        idle.SampleAnimation(animator.gameObject,0);
        target.GetComponent<NetworkMousePlayer>().FitSwordHoldingArm(targetBones[12],1f);
        var idleRotations=targetBones.Select(t=>t.localRotation).ToArray();var idleHips=targetBones[0].position;
        var idleHipRotation=targetBones[0].rotation;
        var idleHand=target.transform.InverseTransformPoint(targetBones[14].position);
        var idleSwordOffset=target.transform.InverseTransformDirection(targetBones[14].position-targetBones[12].position);
        var idleBlade=target.transform.InverseTransformDirection(weaponMesh.transform.TransformDirection(Vector3.right));
        var handFrame=Quaternion.LookRotation(fixedBladeAxis,targetAll.First(t=>t.name=="middle.01.R").localPosition.normalized);
        var footTargets=new[]{targetBones[17].position,targetBones[21].position};
        var footRotations=new[]{targetBones[17].rotation,targetBones[21].rotation};
        var kneePoles=new Vector3[2];var legLengths=new float[2];
        for(int leg=0;leg<2;leg++)
        {
            int thigh=leg==0?15:19;
            var axis=targetBones[thigh+2].position-targetBones[thigh].position;
            kneePoles[leg]=Vector3.ProjectOnPlane(targetBones[thigh+1].position-targetBones[thigh].position,axis);
            if(kneePoles[leg].sqrMagnitude<.000001f)kneePoles[leg]=target.transform.forward;
            legLengths[leg]=Vector3.Distance(targetBones[thigh].position,targetBones[thigh+1].position)+Vector3.Distance(targetBones[thigh+1].position,targetBones[thigh+2].position);
        }
        // Base locomotion already supplies the imported metarig's root-height offset.
        // Bake pelvis positions in that same frame, otherwise the offset is applied twice.
        for(int i=0;i<targetAll.Length;i++)
        {
            targetPositions[i]=targetAll[i].localPosition;
            targetRest[i]=targetAll[i].localRotation;
        }
        var mappedBones=new System.Collections.Generic.HashSet<Transform>(targetBones);
        var skin=target.GetComponentsInChildren<SkinnedMeshRenderer>().OrderByDescending(r=>r.sharedMesh.vertexCount).First();
        var footIndices=skin.bones.Select((b,i)=>new{b,i}).Where(x=>x.b&&(x.b.name.StartsWith("foot.")||x.b.name.StartsWith("toe."))).Select(x=>x.i).ToArray();
        var weights=skin.sharedMesh.boneWeights;var feet=Enumerable.Range(0,weights.Length).Where(i=>(footIndices.Contains(weights[i].boneIndex0)?weights[i].weight0:0)+(footIndices.Contains(weights[i].boneIndex1)?weights[i].weight1:0)+(footIndices.Contains(weights[i].boneIndex2)?weights[i].weight2:0)+(footIndices.Contains(weights[i].boneIndex3)?weights[i].weight3:0)>.5f).ToArray();
        var baked=new Mesh();skin.BakeMesh(baked);var verts=baked.vertices;float floor=feet.Min(i=>(skin.transform.position+skin.transform.rotation*verts[i]).y);
        var headFit=new SwordHeadFit(preview,target,skin);
        // The per-frame pose reset must keep the calibrated preview grip. Runtime applies
        // that same calibration in LateUpdate; testing the idle socket here checks the wrong blade.
        for(int i=0;i<targetAll.Length;i++)if(targetAll[i].name=="RightHandWeaponSocket")
        {targetRest[i]=targetAll[i].localRotation;targetPositions[i]=targetAll[i].localPosition;}
        try
        {
            for(int strike=0;strike<3;strike++)
            {
                if(tuning.rebuildFirstStrikeOnly&&strike>0)
                {
                    clips[strike]=AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/MouseSwordAttack"+(strike+1)+".anim");
                    fullClips[strike]=AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/MouseSwordAttack"+(strike+1)+"_FullBody.anim");
                    if(!clips[strike]||!fullClips[strike])throw new InvalidOperationException("Existing strike "+(strike+1)+" is missing; disable Rebuild First Strike Only to generate all clips.");
                    continue;
                }
                string sourcePath=tuning.useUniversalLibrary2?tuning.universalLibraryPath:"Assets/Animations/1Hand_Up_Attack_A_"+(strike+1)+".fbx";
                var sourcePrefab=AssetDatabase.LoadAssetAtPath<GameObject>(sourcePath);
                var imported=AssetDatabase.LoadAllAssetsAtPath(sourcePath).OfType<AnimationClip>().First(c=>!c.name.StartsWith("__preview__")&&(!tuning.useUniversalLibrary2||c.name==tuning.universalStrikeNames[strike]));
                var recovery=tuning.useUniversalLibrary2?AssetDatabase.LoadAllAssetsAtPath(sourcePath).OfType<AnimationClip>().FirstOrDefault(c=>c.name==tuning.universalStrikeNames[strike]+"_Rec"):null;
                var source=preview.InstantiatePrefabInScene(sourcePrefab);
                var sourceAvatar=HumanAvatar(source,false);
                var sourceHandler=new HumanPoseHandler(sourceAvatar,source.transform);
                try
                {
                    var all=source.GetComponentsInChildren<Transform>(true);var rest=all.Select(t=>t.localRotation).ToArray();
                    var sourcePositions=all.Select(t=>t.localPosition).ToArray();
                    var sourceChest=all.First(t=>t.name==SourceBone("UpperChest"));
                    var sourceArm=new[]{"Right_Shoulder","Right_UpperArm","Right_LowerArm","Right_Hand"}.Select(n=>all.First(t=>t.name==SourceBone(n))).ToArray();
                    var sourceChestReference=Quaternion.Inverse(sourceChest.rotation)*ChestFrame(all.First(t=>t.name==SourceBone("Hips")),all.First(t=>t.name==SourceBone("Neck")),all.First(t=>t.name==SourceBone("Left_UpperArm")),sourceArm[1]);
                    var sourceLimbFrames=new[]{
                        LimbFrame(sourceArm[1].localPosition,Vector3.forward),
                        LimbFrame(sourceArm[2].localPosition,Vector3.back),
                        LimbFrame(sourceArm[3].localPosition,Vector3.back),
                        LimbFrame(all.First(t=>t.name==SourceBone("Right_MiddleProximal")).localPosition,
                            all.First(t=>t.name==SourceBone("Right_IndexProximal")).localPosition-all.First(t=>t.name==SourceBone("Right_PinkyProximal")).localPosition)};
                    var axisConversions=sourceLimbFrames.Select((q,i)=>q*Quaternion.Inverse(targetLimbFrames[i])).ToArray();
                    var curves=Enumerable.Range(0,targetBones.Length*4).Select(i=>new AnimationCurve()).ToArray();
                    var hipCurves=Enumerable.Range(0,3).Select(i=>new AnimationCurve()).ToArray();
                    var previousSwordRotations=new Quaternion[targetBones.Length];
                    var previousShift=Vector3.zero;
                    float previousSourceYaw=0f,unwrappedSourceYaw=0f;
                    float combatForearmTwist=0f,previousCombatPhase=0f;
                    previousCombatElbowPole=Vector3.zero;
                    var previousCombatRotations=new Quaternion[4];
                    imported.SampleAnimation(source,0);var sourceBase=new HumanPose();sourceHandler.GetHumanPose(ref sourceBase);
                    var sourceHips=all.First(t=>t.name==SourceBone("Hips"));
                    float sourceHipHeight=Vector3.Dot(source.transform.up,sourceHips.position-source.transform.position);
                    var sourceTorsoRest=Quaternion.Inverse(sourceHips.rotation)*sourceChest.rotation;
                    var sourceHipBasis=Quaternion.Inverse(source.transform.rotation)*sourceHips.rotation;
                    float start=Mathf.Clamp(tuning.sourceStart,0f,.95f);
                    float end=Mathf.Clamp(tuning.sourceEnd,start+.05f,1f);
                    float duration=(imported.length+(recovery?recovery.length:0))*(end-start);
                    // Chest-space conversion is nonlinear at the fast turn. Bake densely enough
                    // that interpolation does not round off the original strike between frames.
                    int samples=Mathf.Max(2,Mathf.CeilToInt(duration*120));
                    for(int frame=0;frame<=samples;frame++)
                    {
                        float time=duration*frame/samples;float sourceTime=imported.length*start+time;
                        float phase=(float)frame/samples;
                        float combatPhase=tuning.retimeAttacks?tuning.attackTiming.Evaluate(phase):phase;
                        var combatPose=tuning.useMouseCombatPoses?CombatPose(strike,combatPhase,idleHand,idleBlade):default(MouseCombatKeyPose);
                        bool blendEntry=!tuning.blendOnlyFirstStrikeEntry||strike==0;
                        float sourceWeight=blendEntry&&tuning.entryBlendFraction>0?Mathf.SmoothStep(0,1,phase/tuning.entryBlendFraction):1f;
                        if(recovery&&sourceTime>imported.length)
                            sourceWeight*=1f-Mathf.SmoothStep(0,1,(sourceTime-imported.length)/(recovery.length*.75f));
                        if(tuning.recoveryBlendStart<1f&&phase>tuning.recoveryBlendStart)
                            sourceWeight*=1f-Mathf.SmoothStep(0,1,(phase-tuning.recoveryBlendStart)/(1f-tuning.recoveryBlendStart));
                        for(int i=0;i<all.Length;i++){all[i].localRotation=rest[i];all[i].localPosition=sourcePositions[i];}
                        for(int i=0;i<targetAll.Length;i++){targetAll[i].localRotation=targetRest[i];targetAll[i].localPosition=targetPositions[i];}
                        if(recovery&&sourceTime>imported.length)recovery.SampleAnimation(source,sourceTime-imported.length);
                        else imported.SampleAnimation(source,sourceTime);
                        // Transfer anatomical muscle motion, not world quaternions between incompatible
                        // bind axes. Root travel/heading stays with the player's locomotion controller.
                        var pose=new HumanPose();sourceHandler.GetHumanPose(ref pose);
                        for(int channel=0;channel<pose.muscles.Length;channel++)
                        {
                            float value=pose.muscles[channel];
                            // Source clips can exceed the avatar's anatomical range. Split the
                            // torso/neck budgets across joints; do not accumulate a full turn on each.
                            if(channel<9)value=Mathf.Clamp(value*tuning.torsoMuscleScale,-tuning.torsoMuscleLimit,tuning.torsoMuscleLimit);
                            else if(channel<15)value=Mathf.Clamp(value*tuning.neckMuscleScale,-tuning.neckMuscleLimit,tuning.neckMuscleLimit);
                            else value=Mathf.Clamp(value,-1f,1f);
                            pose.muscles[channel]=value;
                        }
                        var shift=(pose.bodyPosition-sourceBase.bodyPosition)*tuning.horizontalTravelScale;shift.y=0;shift=Vector3.ClampMagnitude(shift,tuning.maximumHorizontalTravel);
                        if(frame>0)shift=Vector3.MoveTowards(previousShift,shift,tuning.travelSpeed*duration/samples);
                        previousShift=shift;
                        pose.bodyPosition=targetBase.bodyPosition+shift;
                        var sourceBodyDelta=pose.bodyRotation*Quaternion.Inverse(sourceBase.bodyRotation);
                        float sourceYaw=2f*Mathf.Atan2(sourceBodyDelta.y,sourceBodyDelta.w)*Mathf.Rad2Deg;
                        unwrappedSourceYaw+=Mathf.DeltaAngle(previousSourceYaw,sourceYaw);previousSourceYaw=sourceYaw;
                        pose.bodyRotation=LimitBody(sourceBodyDelta,unwrappedSourceYaw)*targetBase.bodyRotation;
                        targetHandler.SetHumanPose(ref pose);
                        targetBones[0].localRotation=hipCalibration*targetBones[0].localRotation;
                        // Generic playback uses the imported bone lengths, not HumanPose's normalized
                        // translation. Keep those lengths and author the pelvis in actual world meters.
                        for(int i=0;i<targetAll.Length;i++)
                        {
                            targetAll[i].localPosition=targetPositions[i];
                            // Generic playback retains Idle on unmapped helper/root bones.
                            // Solve the feet in that same frame, not the imported bind frame.
                            if(!mappedBones.Contains(targetAll[i]))targetAll[i].localRotation=targetRest[i];
                        }
                        targetBones[0].position=idleHips+shift;
                        targetBones[0].localRotation=Quaternion.Slerp(idleRotations[0],targetBones[0].localRotation,sourceWeight);
                        if(tuning.preserveSourceTorso)
                        {
                            var torsoDelta=(Quaternion.Inverse(sourceHips.rotation)*sourceChest.rotation)*Quaternion.Inverse(sourceTorsoRest);
                            TransferTorso(targetBones,idleRotations,idleHipRotation,torsoDelta,sourceHipBasis,sourceWeight);
                            // A small chest-led weight shift makes the cut read forward,
                            // without increasing the long mouse abdomen's lateral twist.
                            float loading=Mathf.SmoothStep(0f,1f,phase/.16f)*(1f-Mathf.SmoothStep(0f,1f,(phase-.16f)/.16f));
                            float cutting=Mathf.SmoothStep(0f,1f,(phase-.18f)/.16f)*(1f-Mathf.SmoothStep(0f,1f,(phase-.48f)/.3f));
                            float lean=tuning.strikeForwardLean*(cutting-.35f*loading)*sourceWeight;
                            targetBones[2].rotation=Quaternion.AngleAxis(lean,target.transform.right)*targetBones[2].rotation;
                        }
                        if(strike==0&&tuning.firstStrikeBodyDrive)
                        {
                            targetBones[0].rotation=Quaternion.AngleAxis(tuning.firstStrikeHipYaw.Evaluate(phase),target.transform.up)*targetBones[0].rotation;
                            targetBones[0].position+=target.transform.right*tuning.firstStrikeWeightShift.Evaluate(phase);
                            float[] bodyShares={.25f,.35f,.4f};
                            for(int joint=1;joint<=3;joint++)
                                targetBones[joint].rotation=Quaternion.AngleAxis(tuning.firstStrikeChestYaw.Evaluate(phase)*bodyShares[joint-1],target.transform.up)
                                    *Quaternion.AngleAxis(tuning.firstStrikeForwardLean.Evaluate(phase)*bodyShares[joint-1],target.transform.right)*targetBones[joint].rotation;
                        }
                        if(tuning.useMouseCombatPoses)ApplyCombatBody(target.transform,targetBones,idleRotations,idleHips,combatPose);
                        for(int i=0;i<targetBones.Length;i++)if(ShieldArm(MouseBones[i]))targetBones[i].localRotation=idleRotations[i];
                        for(int i=0;i<targetBones.Length;i++)
                        {
                            string bone=MouseBones[i];
                            bool leg=bone.StartsWith("thigh.")||bone.StartsWith("shin.")||bone.StartsWith("foot.")||bone.StartsWith("toe.");
                            bool sword=bone=="shoulder.R"||bone=="upper_arm.R"||bone=="forearm.R"||bone=="hand.R";
                            if(leg||sword)targetBones[i].localRotation=Quaternion.Slerp(idleRotations[i],targetBones[i].localRotation,leg?tuning.legMotion:tuning.swordArmMotion);
                        }
                        if(tuning.constrainSwordToFront&&!tuning.preserveSourceSwordArc)
                            KeepSwordInFront(targetBones[12],targetBones[13],targetBones[14],target.transform);
                        for(int bone=0;bone<targetBones.Length;bone++)
                        {
                            if(ShieldArm(MouseBones[bone]))continue;
                            if(bone>=11&&bone<=14&&!tuning.filterSwordArm)continue;
                            var authored=targetBones[bone].localRotation;
                            if(frame>0)
                            {
                                float dt=duration/samples;
                                var smooth=Quaternion.Slerp(previousSwordRotations[bone],authored,1f-Mathf.Exp(-dt/Mathf.Max(.005f,tuning.armSmoothingSeconds)));
                                float maxSpeed=bone==0?tuning.pelvisAngularSpeed:bone>=11&&bone<=14?tuning.armAngularSpeed:tuning.bodyAngularSpeed;
                                authored=Quaternion.RotateTowards(previousSwordRotations[bone],smooth,maxSpeed*dt);
                            }
                            targetBones[bone].localRotation=authored;
                            previousSwordRotations[bone]=authored;
                        }
                        if(tuning.preserveSourceSwordArc&&!tuning.useAnatomicalSourceArm)
                            TransferSwordArm(sourceArm,targetSwordArm,
                                targetBones[3].rotation*targetChestReference*Quaternion.Inverse(sourceChest.rotation*sourceChestReference),axisConversions);
                        // Fit the wrist to the fixed prop socket, not the prop to the hand each
                        // LateUpdate. Both skin and sword now turn together, including blends.
                        targetBones[14].rotation=targetBones[14].rotation*gripCalibration;
                        for(int arm=11;arm<=14;arm++)targetBones[arm].localRotation=Quaternion.Slerp(idleRotations[arm],targetBones[arm].localRotation,sourceWeight);
                        if(tuning.preserveSourceSwordArc)
                            targetBones[12].rotation=Quaternion.AngleAxis((tuning.sourceArmYawDegrees+(tuning.sourceArmWindupYaw==null?0:tuning.sourceArmWindupYaw.Evaluate(phase)))*sourceWeight,target.transform.up)
                                *Quaternion.AngleAxis(-tuning.sourceArmForwardDegrees*sourceWeight,target.transform.right)
                                *Quaternion.AngleAxis((-tuning.sourceArmOutwardDegrees+(tuning.sourceArmDiagonalRoll==null?0:tuning.sourceArmDiagonalRoll.Evaluate(phase)))*sourceWeight,target.transform.forward)*targetBones[12].rotation;
                        if(tuning.useUniversalLibrary2&&tuning.useDirectionalCuts)
                        {
                            var cutPose=DirectionalCut(strike,time,duration,idleSwordOffset,idleBlade);
                            ApplyCombatBody(target.transform,targetBones,idleRotations,idleHips,cutPose);
                            targetBones[11].localRotation=idleRotations[11];
                            cutPose.hand=target.transform.InverseTransformPoint(targetBones[12].position+target.transform.TransformDirection(cutPose.hand));
                            ApplyCombatArm(target.transform,targetBones,idleRotations,cutPose,handFrame,ref combatForearmTwist,frame==0?1000f:duration/samples);
                            for(int joint=11;joint<=14;joint++)
                            {
                                if(frame>0)targetBones[joint].localRotation=Quaternion.RotateTowards(previousCombatRotations[joint-11],targetBones[joint].localRotation,tuning.combatJointTurnSpeed*duration/samples);
                                previousCombatRotations[joint-11]=targetBones[joint].localRotation;
                            }
                        }
                        else if(tuning.useUniversalLibrary2&&tuning.fitUniversalReach)
                        {
                            // Retain the source hand trajectory, fitted continuously into
                            // reachable space below/in front of this mouse's large head.
                            // Solve forearm roll and wrist together instead of pushing the
                            // finished pose into a fixed collision-avoidance hand position.
                            var local=target.transform.InverseTransformDirection(targetBones[14].position-targetBones[12].position);
                            for(int axis=0;axis<3;axis++)
                            {
                                float min=tuning.universalReachMin[axis],max=tuning.universalReachMax[axis];
                                float half=Mathf.Max(.001f,(max-min)*.5f),middle=(min+max)*.5f;
                                local[axis]=middle+half*(float)Math.Tanh((local[axis]-middle)/half);
                            }
                            var desiredHand=targetBones[12].position+target.transform.TransformDirection(local);
                            var blade=target.transform.InverseTransformDirection(weaponMesh.transform.TransformDirection(Vector3.right));
                            blade.z=Mathf.Max(tuning.universalBladeForward,blade.z);blade.Normalize();
                            var reachPose=new MouseCombatKeyPose{hand=target.transform.InverseTransformPoint(desiredHand),blade=blade};
                            ApplyCombatArm(target.transform,targetBones,idleRotations,reachPose,handFrame,ref combatForearmTwist,frame==0?1000f:duration/samples);
                            for(int joint=11;joint<=14;joint++)
                            {
                                var fitted=Quaternion.Slerp(idleRotations[joint],targetBones[joint].localRotation,sourceWeight);
                                if(frame>0)fitted=Quaternion.RotateTowards(previousCombatRotations[joint-11],fitted,tuning.combatJointTurnSpeed*duration/samples);
                                targetBones[joint].localRotation=fitted;previousCombatRotations[joint-11]=fitted;
                            }
                        }
                        else if(tuning.useUniversalLibrary2&&!tuning.preserveSourceSwordArc)
                        {
                            var wristRotation=targetBones[14].rotation;
                            targetBones[12].rotation=Quaternion.AngleAxis(tuning.universalArmOutward*sourceWeight,target.transform.forward)*targetBones[12].rotation;
                            targetBones[14].rotation=wristRotation;
                            var headCenter=targetBones[6].position+target.transform.TransformDirection(tuning.universalHeadCenterOffset);
                            float radius=tuning.universalHeadRadius;
                            var away=targetBones[14].position-headCenter;
                            if(away.magnitude<radius+.035f)
                            {
                                var direction=(away+target.transform.right*.08f+target.transform.forward*.08f).normalized;
                                PlantLeg(targetBones[12],targetBones[13],targetBones[14],headCenter+direction*(radius+.035f),wristRotation,target.transform.right-target.transform.up);
                            }
                            var bounds=weaponMesh.sharedMesh.bounds;var bladeStart=bounds.center;
                            bladeStart.x=Mathf.Lerp(bounds.min.x,bounds.max.x,.24f);
                            var startWorld=weaponMesh.transform.TransformPoint(bladeStart);
                            var toward=headCenter-startWorld;float distance=toward.magnitude;
                            if(distance>radius)
                            {
                                var direction=weaponMesh.transform.TransformDirection(Vector3.right).normalized;
                                var centerDirection=toward/distance;
                                float angle=Vector3.Angle(direction,centerDirection);
                                float safeAngle=Mathf.Asin(Mathf.Clamp01(radius/distance))*Mathf.Rad2Deg+5;
                                if(angle<safeAngle)
                                {
                                    var outward=Vector3.ProjectOnPlane(direction,centerDirection).normalized;
                                    if(outward.sqrMagnitude<.001f)outward=Vector3.ProjectOnPlane(target.transform.forward,centerDirection).normalized;
                                    var safe=Quaternion.AngleAxis(safeAngle,Vector3.Cross(centerDirection,outward))*centerDirection;
                                    targetBones[14].rotation=Quaternion.FromToRotation(direction,safe)*targetBones[14].rotation;
                                }
                            }
                            for(int joint=11;joint<=14;joint++)
                            {
                                if(frame>0)targetBones[joint].localRotation=Quaternion.RotateTowards(previousCombatRotations[joint-11],targetBones[joint].localRotation,tuning.combatJointTurnSpeed*duration/samples);
                                previousCombatRotations[joint-11]=targetBones[joint].localRotation;
                            }
                        }
                        if(tuning.useMouseCombatPoses)
                        {
                            float combatDt=frame==0?1000f:(combatPhase-previousCombatPhase)*(tuning.retimeAttacks?tuning.attackClipSeconds[strike]:duration);
                            ApplyCombatArm(target.transform,targetBones,idleRotations,combatPose,handFrame,ref combatForearmTwist,combatDt);
                            previousCombatPhase=combatPhase;
                            float settle=1f-Mathf.SmoothStep(0f,1f,(combatPhase-.84f)/.16f);
                            if(strike==0)settle*=Mathf.SmoothStep(0f,1f,combatPhase/.06f);
                            for(int joint=11;joint<=14;joint++)
                            {
                                var rotation=Quaternion.Slerp(idleRotations[joint],targetBones[joint].localRotation,settle);
                                if(frame>0)rotation=Quaternion.RotateTowards(previousCombatRotations[joint-11],rotation,tuning.combatJointTurnSpeed*combatDt);
                                targetBones[joint].localRotation=rotation;previousCombatRotations[joint-11]=rotation;
                            }
                        }
                        if(tuning.plantAttackFeet)
                        {
                            var contactTargets=(Vector3[])footTargets.Clone();
                            var contactRotations=(Quaternion[])footRotations.Clone();
                            if(tuning.preserveAttackSteps)
                            {
                                for(int leg=0;leg<2;leg++)
                                {
                                    int ankle=leg==0?17:21;
                                    var displacement=(targetBones[ankle].position-footTargets[leg])*tuning.attackStepMotion;
                                    var horizontal=Vector3.ClampMagnitude(Vector3.ProjectOnPlane(displacement,Vector3.up),tuning.maximumAttackStep);
                                    contactTargets[leg]+=sourceWeight*(horizontal+Vector3.up*Mathf.Clamp(displacement.y,0f,tuning.maximumAttackFootLift));
                                    var hipDelta=targetBones[0].rotation*Quaternion.Inverse(idleHipRotation);
                                    var heading=new Quaternion(0,hipDelta.y,0,hipDelta.w).normalized;
                                    var pivot=Quaternion.Slerp(Quaternion.identity,heading,.5f);
                                    if(tuning.useUniversalLibrary2&&tuning.fitUniversalReach)
                                        pivot=Quaternion.RotateTowards(Quaternion.identity,pivot,Mathf.Min(10,tuning.pelvisYaw*.5f));
                                    contactRotations[leg]=pivot*footRotations[leg];
                                }
                            }
                            if(tuning.useMouseCombatPoses)
                            {
                                float stepIn=Mathf.Clamp01((combatPhase-.04f)/.18f),stepOut=Mathf.Clamp01((combatPhase-.74f)/.22f);
                                float advance=Mathf.SmoothStep(0f,1f,stepIn)*(1f-Mathf.SmoothStep(0f,1f,stepOut));
                                float lift=.025f*Mathf.Sin(Mathf.PI*stepIn)+.02f*Mathf.Sin(Mathf.PI*stepOut);
                                for(int leg=0;leg<2;leg++)
                                {
                                    contactTargets[leg]=footTargets[leg]+(leg==1?target.transform.forward*tuning.combatStepDistance*advance+target.transform.up*lift:Vector3.zero);
                                    contactRotations[leg]=Quaternion.AngleAxis(combatPose.hipYaw*.4f,target.transform.up)*footRotations[leg];
                                }
                            }
                            // Keep both ankle positions AND sole orientations, not just the
                            // lowest vertex's height. Pelvis recoil is absorbed by the knees.
                            float recoil=tuning.stanceLowering+tuning.stanceRecoil*Mathf.Pow(Mathf.Sin(Mathf.PI*time/duration),2f);
                            float sourceLowering=sourceHipHeight-Vector3.Dot(source.transform.up,sourceHips.position-source.transform.position);
                            recoil+=Mathf.Clamp(sourceLowering*tuning.sourceCrouchScale,0f,tuning.maximumSourceCrouch)*sourceWeight;
                            if(!tuning.useMouseCombatPoses)targetBones[0].position-=Vector3.up*recoil;
                            float extraLowering=0f;
                            for(int leg=0;leg<2;leg++)
                            {
                                int thigh=leg==0?15:19;
                                var offset=targetBones[thigh].position-contactTargets[leg];
                                float horizontal=offset.x*offset.x+offset.z*offset.z;
                                float reach=legLengths[leg]*.9995f;
                                float allowedHeight=Mathf.Sqrt(Mathf.Max(0f,reach*reach-horizontal));
                                extraLowering=Mathf.Max(extraLowering,offset.y-allowedHeight);
                            }
                            targetBones[0].position-=Vector3.up*extraLowering;
                            PlantLeg(targetBones[15],targetBones[16],targetBones[17],contactTargets[0],contactRotations[0],kneePoles[0]);
                            PlantLeg(targetBones[19],targetBones[20],targetBones[21],contactTargets[1],contactRotations[1],kneePoles[1]);
                            targetBones[18].localRotation=idleRotations[18];targetBones[22].localRotation=idleRotations[22];
                        }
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
                        clip.ClearCurves();clip.name=clipName;clip.frameRate=120;
                        for(int i=0;i<targetBones.Length;i++)
                        {
                            if(!full&&!Upper(MouseBones[i]))continue;
                            for(int axis=0;axis<4;axis++)
                            {
                                var curve=curves[i*4+axis];
                                for(int key=0;key<curve.length;key++){AnimationUtility.SetKeyLeftTangentMode(curve,key,AnimationUtility.TangentMode.Linear);AnimationUtility.SetKeyRightTangentMode(curve,key,AnimationUtility.TangentMode.Linear);}
                                clip.SetCurve(AnimationUtility.CalculateTransformPath(targetBones[i],animator.transform),typeof(Transform),"m_LocalRotation."+"xyzw"[axis],curve);
                            }
                        }
                        if(full)for(int axis=0;axis<3;axis++)clip.SetCurve(AnimationUtility.CalculateTransformPath(targetBones[0],animator.transform),typeof(Transform),"m_LocalPosition."+"xyz"[axis],hipCurves[axis]);
                        if(full)
                        {
                            // An Override layer only replaces bound properties. Missing
                            // model-root/arm channels otherwise continue the moving Idle
                            // underneath the attack, even with full layer weight.
                            var authored=AnimationUtility.GetCurveBindings(clip);
                            foreach(var binding in AnimationUtility.GetCurveBindings(idle))
                            {
                                if(authored.Any(b=>b.path==binding.path&&b.type==binding.type&&b.propertyName==binding.propertyName))continue;
                                var baseline=AnimationUtility.GetEditorCurve(idle,binding);
                                AnimationUtility.SetEditorCurve(clip,binding,AnimationCurve.Constant(0,duration,baseline.Evaluate(0)));
                            }
                        }
                        clip.EnsureQuaternionContinuity();var settings=AnimationUtility.GetAnimationClipSettings(clip);settings.loopTime=false;settings.keepOriginalPositionY=true;settings.keepOriginalPositionXZ=true;settings.keepOriginalOrientation=true;AnimationUtility.SetAnimationClipSettings(clip,settings);
                        if(strike==0&&tuning.planarFirstStrike)BakePlanarFirstStrike(clip,target,animator,targetBones,weaponMesh,idle,duration,samples);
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
                        if(tuning.fitSwordToHead)
                        {
                            // Recheck the saved Generic pose with Idle/helper transforms present,
                            // just as the Animator sees it, rather than trusting the avatar preview.
                            var fitted=Enumerable.Range(0,12).Select(i=>new AnimationCurve()).ToArray();
                            int fitSamples=Mathf.CeilToInt(duration*60);
                            headFit.Reset(duration/fitSamples);
                            var armOffsets=new Quaternion[fitSamples+1];var wristOffsets=new Quaternion[fitSamples+1];
                            for(int frame=0;frame<=fitSamples;frame++)
                            {
                                float at=duration*frame/fitSamples;
                                for(int j=0;j<targetAll.Length;j++){targetAll[j].localRotation=targetRest[j];targetAll[j].localPosition=targetPositions[j];}
                                idle.SampleAnimation(animator.gameObject,0);clip.SampleAnimation(animator.gameObject,at);
                                var sourceUpper=targetBones[12].rotation;var sourceWrist=targetBones[14].rotation;
                                headFit.Apply(targetBones[12],targetBones[14]);
                                armOffsets[frame]=targetBones[12].rotation*Quaternion.Inverse(sourceUpper);
                                wristOffsets[frame]=targetBones[14].rotation*Quaternion.Inverse(sourceWrist);
                            }
                            var smoothArms=Enumerable.Range(0,fitSamples+1).Select(frame=>SmoothClearance(armOffsets,frame,duration/fitSamples)).ToArray();
                            var smoothWrists=Enumerable.Range(0,fitSamples+1).Select(frame=>SmoothClearance(wristOffsets,frame,duration/fitSamples)).ToArray();
                            headFit.Reset(duration/samples);
                            for(int frame=0;frame<=samples;frame++)
                            {
                                float at=duration*frame/samples;
                                for(int j=0;j<targetAll.Length;j++){targetAll[j].localRotation=targetRest[j];targetAll[j].localPosition=targetPositions[j];}
                                idle.SampleAnimation(animator.gameObject,0);clip.SampleAnimation(animator.gameObject,at);
                                var sourceUpper=targetBones[12].rotation;var sourceWrist=targetBones[14].rotation;
                                // Smooth just the additional fit, with a two-sided lookahead. The
                                // original anticipation/acceleration/follow-through stays untouched.
                                float fitFrame=(float)frame*fitSamples/samples;int fitIndex=Mathf.Min(fitSamples-1,Mathf.FloorToInt(fitFrame));float fraction=fitFrame-fitIndex;
                                targetBones[12].rotation=Quaternion.Slerp(smoothArms[fitIndex],smoothArms[fitIndex+1],fraction)*sourceUpper;
                                targetBones[14].rotation=Quaternion.Slerp(smoothWrists[fitIndex],smoothWrists[fitIndex+1],fraction)*sourceWrist;
                                // Smoothing can interpolate a safe correction back through
                                // the larger mouse head. Recheck the final pose before baking.
                                if(tuning.useUniversalLibrary2)headFit.Apply(targetBones[12],targetBones[14]);
                                for(int joint=0;joint<3;joint++)for(int axis=0;axis<4;axis++)fitted[joint*4+axis].AddKey(at,targetBones[12+joint].localRotation[axis]);
                            }
                            for(int joint=0;joint<3;joint++)for(int axis=0;axis<4;axis++)
                            {
                                var curve=fitted[joint*4+axis];
                                for(int key=0;key<curve.length;key++){AnimationUtility.SetKeyLeftTangentMode(curve,key,AnimationUtility.TangentMode.Linear);AnimationUtility.SetKeyRightTangentMode(curve,key,AnimationUtility.TangentMode.Linear);}
                                clip.SetCurve(AnimationUtility.CalculateTransformPath(targetBones[12+joint],animator.transform),typeof(Transform),"m_LocalRotation."+"xyzw"[axis],curve);
                            }
                            clip.EnsureQuaternionContinuity();
                        }
                        RetimeAttack(clip,strike);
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
                if(!contents.GetComponent<MouseAttackFootPlant>())contents.AddComponent<MouseAttackFootPlant>();
                var so=new SerializedObject(contents.GetComponent<NetworkMousePlayer>());var prop=so.FindProperty("swordAttackClips");prop.arraySize=3;
                so.FindProperty("correctAttackBladeAxis").boolValue=!tuning.bakeWeaponGrip&&!tuning.preserveSourceSwordArc;
                so.FindProperty("attackBladeAxisInHand").vector3Value=tuning.bladeDirectionInRetargetedHand.normalized;
                for(int i=0;i<3;i++)prop.GetArrayElementAtIndex(i).objectReferenceValue=clips[i];so.ApplyModifiedPropertiesWithoutUndo();PrefabUtility.SaveAsPrefabAsset(contents,"Assets/Prefabs/NetworkMouse.prefab");
                if(tuning.useUniversalLibrary2)
                {
                    var sources=AssetDatabase.LoadAllAssetsAtPath(tuning.universalLibraryPath).OfType<AnimationClip>().ToArray();
                    var links=tuning.rebuildFirstStrikeOnly?so.FindProperty("comboLinkPoints").vector3Value:Vector3.zero;
                    for(int i=0;i<3;i++)
                    {
                        if(tuning.rebuildFirstStrikeOnly&&i>0)continue;
                        var attack=sources.First(c=>c.name==tuning.universalStrikeNames[i]);
                        var recovery=sources.FirstOrDefault(c=>c.name==tuning.universalStrikeNames[i]+"_Rec");
                        float phase=recovery?attack.length/(attack.length+recovery.length):.72f;
                        if(tuning.useDirectionalCuts&&recovery)
                        {
                            float raw=attack.length+recovery.length;
                            phase=Mathf.Clamp(tuning.directionalCutSeconds[i],.05f,raw*.8f)/raw;
                        }
                        links[i]=tuning.retimeAttacks?tuning.attackTiming.Evaluate(phase):phase;
                    }
                    so.Update();so.FindProperty("comboLinkPoints").vector3Value=links;
                    so.ApplyModifiedPropertiesWithoutUndo();PrefabUtility.SaveAsPrefabAsset(contents,"Assets/Prefabs/NetworkMouse.prefab");
                }
            }
            finally{PrefabUtility.UnloadPrefabContents(contents);}
            ConnectMouseSwordAnimator.Connect();
            AssetDatabase.SaveAssets();return "Connected three retargeted sword attacks: "+string.Join(", ",clips.Select(c=>c.name+" "+c.length.ToString("F2")+"s").ToArray());
        }
        finally{headFit.Dispose();UnityEngine.Object.DestroyImmediate(baked);targetHandler.Dispose();UnityEngine.Object.DestroyImmediate(targetAvatar);preview.Cleanup();}
    }
}
