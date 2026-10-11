// Execute as a Unity MCP execute_code body after StartHost in MouseLobby.
UnityEditor.EditorApplication.isPaused=true;
var types=AppDomain.CurrentDomain.GetAssemblies().SelectMany(a=>a.GetTypes()).ToArray();
var pt=types.First(t=>t.Name=="NetworkMousePlayer");
var rt=types.First(t=>t.Name=="LobbyEquipmentRack");
var nt=types.First(t=>t.FullName=="Mirror.NetworkServer");
var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
var player=UnityEngine.Object.FindObjectsOfType(pt).Cast<UnityEngine.Component>().First(p=>(bool)pt.GetProperty("isLocalPlayer").GetValue(p,null));
var rack=(UnityEngine.Component)UnityEngine.Object.FindObjectOfType(rt);
var log=new System.Collections.Generic.List<string>();
System.Action<bool,string> check=(ok,label)=>{if(!ok)throw new System.Exception("FAIL: "+label);log.Add("PASS: "+label);};
System.Func<UnityEngine.Component,bool> armed=p=>(bool)pt.GetProperty("HasWeapon").GetValue(p,null);
System.Func<UnityEngine.Component,bool> unlocked=p=>(bool)pt.GetProperty("HasUnlockedEquipment").GetValue(p,null);
System.Action<UnityEngine.Component,bool> equip=(p,v)=>pt.GetMethod("SetWeaponEquipped").Invoke(p,new object[]{v});
System.Func<UnityEngine.Component,bool> acquire=p=>{pt.GetField("nextRackUseTime",flags).SetValue(p,0d);return (bool)pt.GetMethod("TryEquipFromNearbyRack",flags).Invoke(p,null);};
check(!armed(player)&&!unlocked(player),"Host spawns bare-handed and locked");
equip(player,true);check(!armed(player),"Q/equip cannot bypass rack acquisition");
player.transform.position=UnityEngine.Vector3.zero;UnityEngine.Physics.SyncTransforms();
check(!acquire(player),"Server rejects remote equipment request");
var anchor=(UnityEngine.Vector3)rt.GetProperty("InteractionPosition").GetValue(rack,null);
player.transform.position=anchor+rack.transform.forward*.85f-UnityEngine.Vector3.up*.9f;
UnityEngine.Physics.SyncTransforms();check((bool)rt.GetMethod("CanUse").Invoke(rack,new object[]{player}),"Rack reachable from the front");
var obstacle=UnityEngine.GameObject.CreatePrimitive(UnityEngine.PrimitiveType.Cube);
obstacle.name="Temporary equipment LOS test";obstacle.transform.position=anchor+rack.transform.forward*.4f;obstacle.transform.localScale=UnityEngine.Vector3.one*.3f;
UnityEngine.Physics.SyncTransforms();check(!acquire(player),"Server rejects interaction through solid obstruction");
UnityEngine.Object.DestroyImmediate(obstacle);UnityEngine.Physics.SyncTransforms();
pt.GetField("nextRackUseTime",flags).SetValue(player,0d);
pt.GetMethod("RequestEquipmentFromRack").Invoke(player,null);
check(armed(player)&&unlocked(player),"Local interaction grants sword/shield set");
check(!((UnityEngine.Behaviour)player.GetComponent(types.First(t=>t.Name=="MouseGrabber"))).enabled && !((UnityEngine.Behaviour)player.GetComponent(types.First(t=>t.Name=="MouseReach"))).enabled,"Weapon mode disables grabbing and mouse arm reach");
equip(player,false);check(!armed(player)&&unlocked(player),"Bare-hand toggle retains equipment ownership");
check(((UnityEngine.Behaviour)player.GetComponent(types.First(t=>t.Name=="MouseGrabber"))).enabled,"Bare-hand toggle restores grabbing");
equip(player,true);check(armed(player),"Owned equipment can be re-equipped");
var prefab=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>("Assets/Prefabs/NetworkMouse.prefab");
for(int i=0;i<2;i++)
{
    var obj=UnityEngine.Object.Instantiate(prefab);obj.name="Server rack test player "+(i+2);
    obj.transform.position=anchor+rack.transform.forward*1.1f+rack.transform.right*(i==0?-.8f:.8f)-UnityEngine.Vector3.up*.9f;
    nt.GetMethods().First(m=>m.Name=="Spawn"&&m.GetParameters().Length==2&&m.GetParameters()[0].ParameterType==typeof(UnityEngine.GameObject)&&m.GetParameters()[1].ParameterType.Name=="NetworkConnectionToClient").Invoke(null,new object[]{obj,null});
    var other=obj.GetComponent(pt);check(!armed(other)&&!unlocked(other),"Additional player starts bare-handed "+(i+2));
    player.transform.position=anchor+rack.transform.forward*1.1f+rack.transform.right*3-UnityEngine.Vector3.up*.9f;
    UnityEngine.Physics.SyncTransforms();check(acquire(other)&&armed(other),"Shared rack grants another independent set "+(i+2));
    nt.GetMethod("Destroy",new[]{typeof(UnityEngine.GameObject)}).Invoke(null,new object[]{obj});
}
player.transform.position=anchor+rack.transform.forward*1.1f-UnityEngine.Vector3.up*.9f;
return string.Join("\n",log.ToArray());
