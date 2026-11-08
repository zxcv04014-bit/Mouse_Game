using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public static class RepairMouseAttackFace
{
    const string Folder="Assets/Model/MouseHumanoid/";
    [MenuItem("Tools/Mouse/Repair Attack Face Weights")]
    public static void Run()
    {
        var root=PrefabUtility.LoadPrefabContents("Assets/Prefabs/NetworkMouse.prefab");
        var source=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Animations/MouseAuthoredHammer/Mouse_Hammer_Attack_01.fbx");
        var report=new List<string>();var remap=new Dictionary<Mesh,Mesh>();
        try
        {
            foreach(var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if(!new[]{"Mouse_Body","Mouse_CheekRepair","Mouse_Eyelids","Mouse_EyelidCrease","Mouse_Whiskers"}.Contains(skin.name))continue;
                int head=Array.FindIndex(skin.bones,b=>b&&b.name=="spine.006");if(head<0)continue;
                var original=skin.sharedMesh;var weights=original.boneWeights;int changed=0,matched=0;
                if(skin.name=="Mouse_Body")
                {
                    var src=source.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(s=>s.name==skin.name);
                    var matrix=source.transform.worldToLocalMatrix*src.transform.localToWorldMatrix;
                    var sourcePoints=src.sharedMesh.vertices.Select(v=>matrix.MultiplyPoint3x4(v)).ToArray();
                    var sourceWeights=src.sharedMesh.boneWeights;
                    var grid=new Dictionary<Vector3Int,List<int>>();
                    Func<Vector3,Vector3Int> cell=p=>new Vector3Int(Mathf.RoundToInt(p.x*10000),Mathf.RoundToInt(p.y*10000),Mathf.RoundToInt(p.z*10000));
                    for(int i=0;i<sourcePoints.Length;i++){var c=cell(sourcePoints[i]);if(!grid.ContainsKey(c))grid[c]=new List<int>();grid[c].Add(i);}
                    var targetMatrix=root.transform.worldToLocalMatrix*skin.transform.localToWorldMatrix;
                    var vertices=original.vertices;
                    for(int i=0;i<weights.Length;i++)
                    {
                        var w=weights[i];float hw=HeadWeight(w,skin.bones);
                        if(hw<.02f)continue;
                        var p=targetMatrix.MultiplyPoint3x4(vertices[i]);var c=cell(p);int nearest=-1;float distance=.0002f*.0002f;
                        for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++)
                        {
                            if(!grid.TryGetValue(c+new Vector3Int(x,y,z),out var candidates))continue;
                            foreach(int j in candidates){float d=(p-sourcePoints[j]).sqrMagnitude;if(d<=distance){distance=d;nearest=j;}}
                        }
                        if(nearest<0)throw new InvalidOperationException("Unmatched face vertex "+i+" at "+p);
                        var sw=sourceWeights[nearest];var mapped=new BoneWeight();
                        for(int k=0;k<4;k++)
                        {
                            int si=Index(sw,k);float value=Weight(sw,k);if(value<=0)continue;
                            int ti=Array.FindIndex(skin.bones,b=>b&&b.name==src.bones[si].name);
                            if(ti<0)throw new InvalidOperationException("Missing face bone "+src.bones[si].name);
                            Set(ref mapped,k,ti,value);
                        }
                        matched++;if(!Same(w,mapped)){weights[i]=mapped;changed++;}
                    }
                }
                else
                {
                    for(int i=0;i<weights.Length;i++){var w=new BoneWeight{boneIndex0=head,weight0=1};if(!Same(weights[i],w)){weights[i]=w;changed++;}}
                }
                string path=Folder+skin.name+"_FaceWeights.asset";
                var corrected=AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if(!corrected){corrected=UnityEngine.Object.Instantiate(original);corrected.name=skin.name+" Face Weights";AssetDatabase.CreateAsset(corrected,path);}
                corrected.boneWeights=weights;EditorUtility.SetDirty(corrected);remap[original]=corrected;skin.sharedMesh=corrected;
                report.Add(skin.name+": vertices="+weights.Length+", matched="+matched+", corrected="+changed);
            }
            foreach(var blink in root.GetComponentsInChildren<MouseBlink>(true))if(blink.eyelidMesh&&remap.TryGetValue(blink.eyelidMesh,out var fixedLids))blink.eyelidMesh=fixedLids;
            var so=new SerializedObject(root.GetComponent<NetworkMousePlayer>());
            so.FindProperty("hammerAttackSpeed").floatValue=1.25f;
            so.FindProperty("stopMovementDuringHammerAttack").boolValue=true;
            so.FindProperty("hammerMovementLockFraction").floatValue=.9f;
            so.ApplyModifiedPropertiesWithoutUndo();PrefabUtility.SaveAsPrefabAsset(root,"Assets/Prefabs/NetworkMouse.prefab");
            AssetDatabase.SaveAssets();Directory.CreateDirectory("../ArtEdits/MouseAnimationReview/FaceAttackRepair");File.WriteAllLines("../ArtEdits/MouseAnimationReview/FaceAttackRepair/repair.txt",report);
            Debug.Log(string.Join("\n",report));
        }
        finally{PrefabUtility.UnloadPrefabContents(root);}
    }
    static int Index(BoneWeight w,int i)=>i==0?w.boneIndex0:i==1?w.boneIndex1:i==2?w.boneIndex2:w.boneIndex3;
    static float Weight(BoneWeight w,int i)=>i==0?w.weight0:i==1?w.weight1:i==2?w.weight2:w.weight3;
    static void Set(ref BoneWeight w,int i,int bone,float value){if(i==0){w.boneIndex0=bone;w.weight0=value;}else if(i==1){w.boneIndex1=bone;w.weight1=value;}else if(i==2){w.boneIndex2=bone;w.weight2=value;}else{w.boneIndex3=bone;w.weight3=value;}}
    static float HeadWeight(BoneWeight w,Transform[] bones){float total=0;for(int i=0;i<4;i++)if(bones[Index(w,i)]&&bones[Index(w,i)].name.StartsWith("spine.006"))total+=Weight(w,i);return total;}
    static bool Same(BoneWeight a,BoneWeight b){for(int i=0;i<4;i++)if(Index(a,i)!=Index(b,i)||Mathf.Abs(Weight(a,i)-Weight(b,i))>.000001f)return false;return true;}
}
