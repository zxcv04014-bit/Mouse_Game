using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class ReviewMouseGrip
{
    public static string Capture()
    {
        var sheet = new Texture2D(1024,512,TextureFormat.RGB24,false);
        var report = "";
        try
        {
            for(int variant=0;variant<2;variant++)
            {
                var preview = new PreviewRenderUtility();
                var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                var meshes = new System.Collections.Generic.List<Mesh>();
                material.color=new Color(.85f,.62f,.2f);
                try
                {
                    var obj=preview.InstantiatePrefabInScene(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/NetworkMouse.prefab"));
                    var flags=BindingFlags.NonPublic|BindingFlags.Instance;
                    var player=obj.GetComponent<NetworkMousePlayer>();typeof(NetworkMousePlayer).GetMethod("Awake",flags).Invoke(player,null);
                    typeof(NetworkMousePlayer).GetField("weaponEquipped",flags).SetValue(player,false);typeof(NetworkMousePlayer).GetMethod("ApplyEquipment",flags).Invoke(player,null);
                    var animator=obj.GetComponentInChildren<Animator>();animator.enabled=false;
                    var controller=AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/Animations/Mouse.controller");
                    var idle=(AnimationClip)controller.layers[0].stateMachine.states.First(s=>s.state.name=="Idle").state.motion;
                    idle.SampleAnimation(animator.gameObject,0);
                    var grab=obj.GetComponent<MouseGrabber>();typeof(MouseGrabber).GetMethod("Awake",flags).Invoke(grab,null);
                    var reach=obj.GetComponent<MouseReach>();reach.ConfigureRig();
                    if(variant==0){typeof(MouseReach).GetField("heldHandSeparation",flags).SetValue(reach,.035f);typeof(MouseReach).GetField("fitHeldHandsToObject",flags).SetValue(reach,false);}
                    var prop=GameObject.CreatePrimitive(PrimitiveType.Cube);preview.AddSingleGO(prop);prop.transform.localScale=new Vector3(.5f,.28f,.28f);
                    prop.transform.position=reach.ShoulderCenter+obj.transform.forward*.55f;
                    prop.GetComponent<Renderer>().sharedMaterial=material;
                    var item=prop.AddComponent<GrabbableObject>();typeof(GrabbableObject).GetMethod("Awake",flags).Invoke(item,null);item.Body.useGravity=false;
                    if(!grab.TryGrab(item))throw new Exception("Preview acquisition failed");
                    typeof(MouseGrabber).GetField("aimOffset",flags).SetValue(grab,Quaternion.Inverse(obj.transform.rotation)*(reach.ShoulderCenter+obj.transform.forward*reach.MaximumReach*.9f-obj.transform.position));
                    for(int step=0;step<20;step++)
                    {
                        typeof(MouseReach).GetMethod("Update",flags).Invoke(reach,null);idle.SampleAnimation(animator.gameObject,0);
                        typeof(MouseReach).GetMethod("ApplyHeldPose",flags).Invoke(reach,null);
                        Vector3 offset;reach.TryGetHoldOffset(item,out offset);
                        Vector3 delta=obj.transform.position+obj.transform.rotation*offset-grab.HeldGrabPoint;
                        prop.transform.position+=delta;item.Body.position=prop.transform.position;
                    }
                    typeof(MouseReach).GetMethod("Update",flags).Invoke(reach,null);idle.SampleAnimation(animator.gameObject,0);typeof(MouseReach).GetMethod("ApplyHeldPose",flags).Invoke(reach,null);
                    var hands=obj.GetComponentsInChildren<Transform>(true).Where(t=>t.name=="hand.R"||t.name=="hand.L").ToArray();
                    report+=(variant==0?"Before":"After")+" wrist spacing="+Vector3.Distance(hands[0].position,hands[1].position).ToString("F3")+"m; ";
                    foreach(var skin in obj.GetComponentsInChildren<SkinnedMeshRenderer>())
                    {
                        var mesh=new Mesh();meshes.Add(mesh);skin.BakeMesh(mesh);var visual=new GameObject("Baked grip review");preview.AddSingleGO(visual);
                        visual.transform.SetPositionAndRotation(skin.transform.position,skin.transform.rotation);visual.AddComponent<MeshFilter>().sharedMesh=mesh;visual.AddComponent<MeshRenderer>().sharedMaterials=skin.sharedMaterials;skin.enabled=false;
                    }
                    preview.camera.clearFlags=CameraClearFlags.SolidColor;preview.camera.backgroundColor=new Color(.17f,.19f,.22f);preview.camera.fieldOfView=30;preview.camera.nearClipPlane=.01f;preview.camera.farClipPlane=30;
                    var center=reach.ShoulderCenter+Vector3.up*.05f;
                    preview.camera.transform.position=center+new Vector3(2f,.65f,1.2f);preview.camera.transform.LookAt(center);
                    preview.lights[0].intensity=1.4f;preview.lights[0].transform.rotation=Quaternion.Euler(35,-30,0);preview.lights[1].intensity=1;preview.ambientColor=Color.gray;
                    preview.BeginStaticPreview(new Rect(0,0,512,512));preview.Render(true);var image=preview.EndStaticPreview();sheet.SetPixels(variant*512,0,512,512,image.GetPixels());UnityEngine.Object.DestroyImmediate(image);
                    grab.Release();
                }
                finally{preview.Cleanup();foreach(var mesh in meshes)UnityEngine.Object.DestroyImmediate(mesh);UnityEngine.Object.DestroyImmediate(material);}
            }
            sheet.Apply();Directory.CreateDirectory("Captures");var path=Path.GetFullPath("Captures/MouseGripComparison.png");File.WriteAllBytes(path,sheet.EncodeToPNG());return report+path;
        }
        finally{UnityEngine.Object.DestroyImmediate(sheet);}
    }
}
