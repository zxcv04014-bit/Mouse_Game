using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// Isolated visual review: every strike is rendered from beginning to end, without lobby furniture hiding the mesh.
public static class ReviewMouseSwordCombo
{
    public static string CaptureSource(string name)
    {
        var preview=new PreviewRenderUtility();var sheet=new Texture2D(2560,768,TextureFormat.RGB24,false);var baked=new Mesh();var boneMaterial=new Material(Shader.Find("Universal Render Pipeline/Lit"));boneMaterial.color=new Color(.65f,.75f,.9f);
        try
        {
            var obj=preview.InstantiatePrefabInScene(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Animations/1Hand_Up_Attack_A_1.fbx"));
            var all=obj.GetComponentsInChildren<Transform>();var positions=all.Select(t=>t.localPosition).ToArray();var rotations=all.Select(t=>t.localRotation).ToArray();
            string[] children={"Spine","Chest","UpperChest","Neck","Head","Left_Shoulder","Left_UpperArm","Left_LowerArm","Left_Hand","Right_Shoulder","Right_UpperArm","Right_LowerArm","Right_Hand","Left_UpperLeg","Left_LowerLeg","Left_Foot","Left_Toes","Right_UpperLeg","Right_LowerLeg","Right_Foot","Right_Toes"};
            var joints=children.Select(n=>all.First(t=>t.name==n)).ToArray();
            var rods=joints.Select(j=>{var o=GameObject.CreatePrimitive(PrimitiveType.Cylinder);preview.AddSingleGO(o);o.GetComponent<Renderer>().sharedMaterial=boneMaterial;return o.transform;}).ToArray();
            var top=all.First(t=>t.name=="Head").position;var foot=all.First(t=>t.name=="Left_Foot").position;var center=(top+foot)*.5f;float height=Vector3.Distance(top,foot);
            preview.camera.clearFlags=CameraClearFlags.SolidColor;preview.camera.backgroundColor=new Color(.15f,.17f,.2f);preview.camera.fieldOfView=32;preview.camera.nearClipPlane=.01f;preview.camera.farClipPlane=100;
            float distance=Mathf.Max(3,height*2.4f);preview.camera.transform.position=center+new Vector3(distance*.4f,distance*.08f,distance);preview.camera.transform.LookAt(center);
            preview.lights[0].intensity=1.5f;preview.lights[0].transform.rotation=Quaternion.Euler(35,-30,0);preview.lights[1].intensity=1;preview.ambientColor=Color.gray;
            for(int strike=1;strike<=3;strike++)
            {
                var clip=AssetDatabase.LoadAllAssetsAtPath("Assets/Animations/1Hand_Up_Attack_A_"+strike+".fbx").OfType<AnimationClip>().First(c=>!c.name.StartsWith("__preview__"));
                for(int frame=0;frame<10;frame++)
                {
                    for(int i=0;i<all.Length;i++){all[i].localPosition=positions[i];all[i].localRotation=rotations[i];}
                    clip.SampleAnimation(obj,clip.length*frame/9f);
                    for(int i=0;i<joints.Length;i++){var a=joints[i].parent.position;var b=joints[i].position;rods[i].position=(a+b)*.5f;rods[i].rotation=Quaternion.FromToRotation(Vector3.up,b-a);rods[i].localScale=new Vector3(height*.035f,(b-a).magnitude*.5f,height*.035f);}
                    preview.BeginStaticPreview(new Rect(0,0,256,256));preview.Render(true);var img=preview.EndStaticPreview();sheet.SetPixels(frame*256,(3-strike)*256,256,256,img.GetPixels());UnityEngine.Object.DestroyImmediate(img);
                }
            }
            sheet.Apply();Directory.CreateDirectory("Captures");var path=Path.GetFullPath("Captures/"+name+".png");File.WriteAllBytes(path,sheet.EncodeToPNG());return path;
        }
        finally{UnityEngine.Object.DestroyImmediate(baked);UnityEngine.Object.DestroyImmediate(sheet);UnityEngine.Object.DestroyImmediate(boneMaterial);preview.Cleanup();}
    }
    public static Vector3 BladeAxisInHand;
    public static bool UseAnimatorTimeline;
    public static bool Moving;
    public static string Capture(string name,bool correction,bool side)
    {
        var preview=new PreviewRenderUtility();
        const int size=256,frames=10;
        var sheet=new Texture2D(size*frames,size*3,TextureFormat.RGB24,false);
        var floorMaterial=new Material(Shader.Find("Universal Render Pipeline/Lit"));floorMaterial.color=new Color(.24f,.27f,.31f);
        try
        {
            var obj=preview.InstantiatePrefabInScene(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
            var player=obj.GetComponent<NetworkMousePlayer>();var flags=BindingFlags.Instance|BindingFlags.NonPublic;var type=player.GetType();
            type.GetMethod("Awake",flags).Invoke(player,null);type.GetField("weaponEquipped",flags).SetValue(player,true);type.GetMethod("ApplyEquipment",flags).Invoke(player,null);
            type.GetField("attackLayerWeight",flags).SetValue(player,1f);
            if(BladeAxisInHand.sqrMagnitude>.1f)
            {
                var socket=obj.GetComponentsInChildren<Transform>(true).First(t=>t.name=="RightHandWeaponSocket");
                var f=socket.GetComponentInChildren<MeshFilter>();
                var axis=socket.parent.InverseTransformDirection(f.transform.TransformDirection(Vector3.right));
                socket.localRotation=Quaternion.FromToRotation(axis,BladeAxisInHand.normalized)*socket.localRotation;
            }
            var animator=obj.GetComponentInChildren<Animator>();animator.enabled=false;
            var controller=AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>("Assets/Animations/Mouse.controller");
            var idle=(AnimationClip)controller.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion;
            var all=obj.GetComponentsInChildren<Transform>();var positions=all.Select(t=>t.localPosition).ToArray();var rotations=all.Select(t=>t.localRotation).ToArray();
            preview.camera.clearFlags=CameraClearFlags.SolidColor;preview.camera.backgroundColor=new Color(.15f,.17f,.20f);preview.camera.fieldOfView=32;
            preview.camera.nearClipPlane=.01f;preview.camera.farClipPlane=50;
            preview.lights[0].intensity=1.4f;preview.lights[0].transform.rotation=Quaternion.Euler(35,-30,0);
            preview.lights[1].intensity=1.0f;preview.lights[1].transform.rotation=Quaternion.Euler(30,140,0);preview.ambientColor=new Color(.55f,.55f,.55f);
            idle.SampleAnimation(animator.gameObject,0);
            var skin=obj.GetComponentsInChildren<SkinnedMeshRenderer>().OrderByDescending(r=>r.sharedMesh.vertexCount).First();
            // BakeMesh already includes renderer scale; TransformPoint would apply the FBX's 100x scale twice.
            var mesh=new Mesh();skin.BakeMesh(mesh);var center=skin.transform.position+skin.transform.rotation*mesh.bounds.center;UnityEngine.Object.DestroyImmediate(mesh);
            var footBones=skin.bones.Select((b,i)=>new{b,i}).Where(x=>x.b&&(x.b.name.StartsWith("foot.")||x.b.name.StartsWith("toe."))).Select(x=>x.i).ToArray();
            var weights=skin.sharedMesh.boneWeights;var feet=Enumerable.Range(0,weights.Length).Where(i=>(footBones.Contains(weights[i].boneIndex0)?weights[i].weight0:0)+(footBones.Contains(weights[i].boneIndex1)?weights[i].weight1:0)+(footBones.Contains(weights[i].boneIndex2)?weights[i].weight2:0)+(footBones.Contains(weights[i].boneIndex3)?weights[i].weight3:0)>.5f).ToArray();
            mesh=new Mesh();skin.BakeMesh(mesh);var baselineVertices=mesh.vertices;float floor=feet.Min(i=>(skin.transform.position+skin.transform.rotation*baselineVertices[i]).y);UnityEngine.Object.DestroyImmediate(mesh);
            var plane=GameObject.CreatePrimitive(PrimitiveType.Plane);preview.AddSingleGO(plane);plane.transform.position=new Vector3(center.x,floor-.008f,center.z);plane.transform.localScale=Vector3.one*.45f;plane.GetComponent<Renderer>().sharedMaterial=floorMaterial;
            // Static editor sampling does not always refresh GPU skinning. Render the explicitly
            // baked current pose so the review cannot silently show a stale bind-pose body.
            var skins=obj.GetComponentsInChildren<SkinnedMeshRenderer>();
            var baked=skins.Select(s=>new Mesh()).ToArray();
            for(int i=0;i<skins.Length;i++)
            {
                var visual=new GameObject("Current sampled skin");preview.AddSingleGO(visual);
                visual.transform.SetPositionAndRotation(skins[i].transform.position,skins[i].transform.rotation);
                visual.AddComponent<MeshFilter>().sharedMesh=baked[i];visual.AddComponent<MeshRenderer>().sharedMaterials=skins[i].sharedMaterials;
                skins[i].enabled=false;
            }
            preview.camera.transform.position=center+(side?new Vector3(4.6f,.6f,.15f):new Vector3(2.1f,.65f,4.3f));preview.camera.transform.LookAt(center);
            var attackClips=Enumerable.Range(1,3).Select(i=>AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/MouseSwordAttack"+i+".anim")).ToArray();
            float speed=(float)type.GetField("swordAttackSpeed",flags).GetValue(player);float link=(float)type.GetField("comboLinkPoint",flags).GetValue(player);float second=attackClips[0].length/speed*link,third=second+attackClips[1].length/speed*link,end=third+attackClips[2].length/speed;
            float clock=0,weight=0;int stage=1,attackLayer=animator.GetLayerIndex("Sword Attack");
            int fullLayer=Moving?-1:animator.GetLayerIndex("Sword Attack Full Body");
            if(UseAnimatorTimeline)
            {
                animator.Rebind();animator.SetBool("IsGrounded",true);animator.SetFloat("SwordAttackSpeed",speed);animator.SetLayerWeight(attackLayer,0);animator.Update(0);
                animator.SetBool("IsWalking",Moving);
                animator.CrossFadeInFixedTime("Sword Attack.Attack 1",.1f,attackLayer,0);type.GetField("attackLayer",flags).SetValue(player,attackLayer);
                if(fullLayer>=0)animator.CrossFadeInFixedTime("Sword Attack Full Body.Attack 1",.1f,fullLayer,0);
            }
            for(int strike=1;strike<=3;strike++)
            {
                var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/MouseSwordAttack"+strike+".anim");
                for(int frame=0;frame<frames;frame++)
                {
                    if(UseAnimatorTimeline)
                    {
                        float until=(end+.25f)*((strike-1)*frames+frame)/(3*frames-1);
                        while(clock<until)
                        {
                            float dt=Mathf.Min(1f/60,until-clock);clock+=dt;
                            type.GetMethod("RestoreCombatPose",flags).Invoke(player,null);
                            if(stage==1&&clock>=second){stage=2;animator.CrossFadeInFixedTime("Sword Attack.Attack 2",.1f,attackLayer,0);if(fullLayer>=0)animator.CrossFadeInFixedTime("Sword Attack Full Body.Attack 2",.1f,fullLayer,0);}
                            if(stage==2&&clock>=third){stage=3;animator.CrossFadeInFixedTime("Sword Attack.Attack 3",.1f,attackLayer,0);if(fullLayer>=0)animator.CrossFadeInFixedTime("Sword Attack Full Body.Attack 3",.1f,fullLayer,0);}
                            weight=Mathf.MoveTowards(weight,clock<end?1:0,dt/.1f);animator.SetLayerWeight(attackLayer,weight);
                            type.GetField("attackLayerWeight",flags).SetValue(player,weight);type.GetField("swingRemaining",flags).SetValue(player,clock<end?1f:0f);
                            if(fullLayer>=0){animator.SetLayerWeight(fullLayer,weight);type.GetField("fullBodyAttackWeight",flags).SetValue(player,weight);}
                            animator.Update(dt);type.GetMethod("LateUpdate",flags).Invoke(player,null);
                        }
                    }
                    else
                    {
                        type.GetMethod("RestoreCombatPose",flags).Invoke(player,null);
                        for(int i=0;i<all.Length;i++){all[i].localPosition=positions[i];all[i].localRotation=rotations[i];}
                        idle.SampleAnimation(animator.gameObject,0);clip.SampleAnimation(animator.gameObject,clip.length*frame/(frames-1));
                    }
                    if(correction&&!UseAnimatorTimeline)
                    {
                        type.GetMethod("ApplyAttackTorsoCorrection",flags).Invoke(player,null);
                        if(BladeAxisInHand.sqrMagnitude<.1f)type.GetMethod("ApplyAttackWeaponCorrection",flags).Invoke(player,null);
                    }
                    for(int i=0;i<skins.Length;i++)skins[i].BakeMesh(baked[i]);
                    preview.BeginStaticPreview(new Rect(0,0,size,size));preview.Render(true);var img=preview.EndStaticPreview();
                    sheet.SetPixels(frame*size,(3-strike)*size,size,size,img.GetPixels());UnityEngine.Object.DestroyImmediate(img);
                }
            }
            foreach(var m in baked)UnityEngine.Object.DestroyImmediate(m);
            sheet.Apply();Directory.CreateDirectory("Captures");var path=Path.GetFullPath("Captures/"+name+".png");File.WriteAllBytes(path,sheet.EncodeToPNG());return path;
        }
        finally{UnityEngine.Object.DestroyImmediate(sheet);UnityEngine.Object.DestroyImmediate(floorMaterial);preview.Cleanup();}
    }
}
