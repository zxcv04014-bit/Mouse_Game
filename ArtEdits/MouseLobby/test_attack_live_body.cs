// Run in a local-host Play session. Observe real Update/Animator evaluation, then
// pause at the strike for visual review. No Animator flags or layer weights are forced.
if(!UnityEditor.EditorApplication.isPlaying)throw new Exception("Local-host Play mode required");
var types=AppDomain.CurrentDomain.GetAssemblies().SelectMany(assembly=>assembly.GetTypes()).ToArray();
var type=types.First(t=>t.Name=="NetworkMousePlayer");var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
var player=UnityEngine.Object.FindObjectsOfType(type).Cast<UnityEngine.Component>().First(p=>(bool)type.GetProperty("isLocalPlayer").GetValue(p,null));
if(!(bool)type.GetProperty("HasWeapon").GetValue(player,null))
{
    var rackType=types.First(t=>t.Name=="LobbyEquipmentRack");var rack=(UnityEngine.Component)UnityEngine.Object.FindObjectOfType(rackType);
    var original=player.transform.position;
    try
    {
        player.transform.position=(UnityEngine.Vector3)rackType.GetProperty("InteractionPosition").GetValue(rack,null)+rack.transform.forward*.8f-UnityEngine.Vector3.up*.9f;
        UnityEngine.Physics.SyncTransforms();type.GetField("nextRackUseTime",flags).SetValue(player,0d);type.GetMethod("RequestEquipmentFromRack").Invoke(player,null);
    }
    finally{player.transform.position=original;UnityEngine.Physics.SyncTransforms();}
}
if(!(bool)type.GetProperty("HasWeapon").GetValue(player,null))throw new Exception("Equipment acquisition failed");
var anim=player.GetComponentInChildren<UnityEngine.Animator>();var hips=player.GetComponentsInChildren<UnityEngine.Transform>().First(t=>t.name=="spine");
var originalHips=player.transform.InverseTransformPoint(hips.position);var originalHipRotation=UnityEngine.Quaternion.Inverse(player.transform.rotation)*hips.rotation;
float begin=UnityEngine.Time.time,maxFull=0,maxUpper=0,shift=0,turn=0;int observations=0,lastFrame=-1;bool started=false;
int upper=anim.GetLayerIndex("Sword Attack"),full=anim.GetLayerIndex("Sword Attack Full Body");
UnityEditor.SessionState.SetString("MouseAttackLiveBody","pending");
UnityEditor.EditorApplication.CallbackFunction pulse=null;
pulse=()=>
{
    if(!player||!UnityEditor.EditorApplication.isPlaying){UnityEditor.EditorApplication.update-=pulse;return;}
    if(lastFrame==UnityEngine.Time.frameCount)return;lastFrame=UnityEngine.Time.frameCount;
    if(!started)
    {
        if(UnityEngine.Time.time-begin<.75f)return;
        originalHips=player.transform.InverseTransformPoint(hips.position);originalHipRotation=UnityEngine.Quaternion.Inverse(player.transform.rotation)*hips.rotation;
        type.GetField("nextAttackTime",flags).SetValue(player,0d);type.GetMethod("TryAttack",flags).Invoke(player,null);
        begin=UnityEngine.Time.time;started=true;return;
    }
    observations++;maxFull=UnityEngine.Mathf.Max(maxFull,anim.GetLayerWeight(full));maxUpper=UnityEngine.Mathf.Max(maxUpper,anim.GetLayerWeight(upper));
    shift=UnityEngine.Mathf.Max(shift,UnityEngine.Vector3.Distance(originalHips,player.transform.InverseTransformPoint(hips.position)));
    turn=UnityEngine.Mathf.Max(turn,UnityEngine.Quaternion.Angle(originalHipRotation,UnityEngine.Quaternion.Inverse(player.transform.rotation)*hips.rotation));
    if(UnityEngine.Time.time-begin<.75f)return;
    UnityEditor.EditorApplication.update-=pulse;
    bool pass=observations>=15&&maxFull>.8f&&maxUpper>.8f&&shift>.03f&&turn>8f;
    string result=(pass?"PASS":"FAIL")+" live attack: upper="+maxUpper.ToString("F2")+" full="+maxFull.ToString("F2")+" pelvis displacement="+shift.ToString("F3")+"m rotation="+turn.ToString("F1")+"deg; grounded="+anim.GetBool("IsGrounded")+" walking="+anim.GetBool("IsWalking")+" observations="+observations;
    UnityEditor.SessionState.SetString("MouseAttackLiveBody",result);UnityEditor.EditorApplication.isPaused=true;
};
UnityEditor.EditorApplication.update+=pulse;
return "Live body observation scheduled; read SessionState MouseAttackLiveBody after the strike pauses";
