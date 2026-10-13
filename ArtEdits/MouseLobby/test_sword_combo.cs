if(!UnityEditor.EditorApplication.isPlaying)throw new Exception("Play mode required");
UnityEditor.EditorApplication.isPaused=true;
var types=AppDomain.CurrentDomain.GetAssemblies().SelectMany(a=>a.GetTypes()).ToArray();var t=types.First(x=>x.Name=="NetworkMousePlayer");var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
var p=UnityEngine.Object.FindObjectsOfType(t).Cast<UnityEngine.Component>().First(x=>(bool)t.GetProperty("isLocalPlayer").GetValue(x,null));
System.Action<string,object> set=(n,v)=>t.GetField(n,flags).SetValue(p,v);
System.Func<string,object> get=n=>t.GetField(n,flags).GetValue(p);
System.Action<string> call=n=>t.GetMethod(n,flags).Invoke(p,null);
var log=new System.Collections.Generic.List<string>();System.Action<bool,string> check=(ok,label)=>{if(!ok)throw new Exception("FAIL: "+label);log.Add("PASS: "+label);};
call("TryAttack");check(!(bool)get("serverComboActive"),"Bare hands cannot attack");
var rt=types.First(x=>x.Name=="LobbyEquipmentRack");var rack=(UnityEngine.Component)UnityEngine.Object.FindObjectOfType(rt);var anchor=(UnityEngine.Vector3)rt.GetProperty("InteractionPosition").GetValue(rack,null);
p.transform.position=anchor+rack.transform.forward*.8f-UnityEngine.Vector3.up*.9f;UnityEngine.Physics.SyncTransforms();set("nextRackUseTime",0d);t.GetMethod("RequestEquipmentFromRack").Invoke(p,null);
check((bool)t.GetProperty("HasWeapon").GetValue(p,null),"Equipment acquired normally");
call("TryAttack");check((int)get("serverComboStep")==1&&(bool)get("serverComboActive"),"First click starts imported strike 1");
for(int strike=2;strike<=3;strike++)
{
    set("comboStartedAt",(double)get("comboStartedAt")-(float)get("comboDuration")*.25);
    call("TryAttack");check((bool)get("comboQueued"),"Click buffers strike "+strike);
    set("comboStartedAt",(double)get("comboStartedAt")-(float)get("comboDuration"));call("UpdateComboOnServer");
    check((int)get("serverComboStep")==strike,"Buffered attack advances to strike "+strike);
}
call("TryAttack");check(!(bool)get("comboQueued"),"Third strike cannot queue a fourth");
set("comboEndsAt",-1d);call("UpdateComboOnServer");check(!(bool)get("serverComboActive")&&(int)get("serverComboStep")==0,"Finisher ends combo");
call("TryAttack");check(!(bool)get("serverComboActive"),"Finisher recovery blocks immediate restart");
set("nextAttackTime",0d);call("TryAttack");set("comboEndsAt",-1d);call("UpdateComboOnServer");check(!(bool)get("serverComboActive"),"No additional click stops after one strike");
set("comboContinuesUntil",-1d);call("TryAttack");check((int)get("serverComboStep")==1,"Combo timeout restarts from strike 1");
t.GetMethod("SetBlocking",flags).Invoke(p,new object[]{true});check(!(bool)get("serverComboActive")&&(float)get("swingRemaining")==0,"Guard cancels attack");
t.GetMethod("SetBlocking",flags).Invoke(p,new object[]{false});set("nextAttackTime",0d);call("TryAttack");t.GetMethod("SetWeaponEquipped").Invoke(p,new object[]{false});
check(!(bool)get("serverComboActive")&&((UnityEngine.Behaviour)p.GetComponent(types.First(x=>x.Name=="MouseGrabber"))).enabled,"Bare-hand toggle cancels attack and restores grabbing");
t.GetMethod("SetWeaponEquipped").Invoke(p,new object[]{true});set("nextAttackTime",0d);call("TryAttack");
p.transform.SetPositionAndRotation(new UnityEngine.Vector3(-1,.1f,3),UnityEngine.Quaternion.identity);
var anim=p.GetComponentInChildren<UnityEngine.Animator>();int layer=anim.GetLayerIndex("Sword Attack");anim.SetLayerWeight(layer,1);anim.Play("Sword Attack.Attack 1",layer,.35f);anim.Update(0);
check(layer>=0&&anim.GetCurrentAnimatorStateInfo(layer).IsName("Sword Attack.Attack 1"),"Imported clip plays on dedicated attack layer");
return string.Join("\n",log.ToArray());
