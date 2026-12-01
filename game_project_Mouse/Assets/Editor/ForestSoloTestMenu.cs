#if UNITY_EDITOR
using System.Linq;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
public static class ForestSoloTestMenu
{
    [MenuItem("Tools/Forest Temple/Solo Test/Equip Sword _F6")]
    private static void Sword() => Equip(MouseWeaponKind.SwordAndShield);
    [MenuItem("Tools/Forest Temple/Solo Test/Equip Hammer _F7")]
    private static void Hammer() => Equip(MouseWeaponKind.Hammer);
    [MenuItem("Tools/Forest Temple/Solo Test/Equip Bow _F8")]
    private static void Bow() => Equip(MouseWeaponKind.Bow);
    private static void Equip(MouseWeaponKind kind)
    {
        foreach (var player in Object.FindObjectsByType<NetworkMousePlayer>(FindObjectsSortMode.None))
            if (player.EditorEquipForForestTest(kind)) { Debug.Log("Forest solo test weapon: " + kind); return; }
        Debug.LogWarning("Forest solo test: start a local Host first. These shortcuts work only for the host player in the Unity Editor.");
    }

    // Teleports every connected player to a zone's entrance (host only, Play mode).
    // Each zone starts at the socket the previous area hands over to; players face the zone's exit socket.
    [MenuItem("Tools/Forest Temple/Solo Test/Teleport/Zone 1 #F1")]
    private static void Zone1() => Teleport("Zone 1", "EN2_SOCKET_NEXT_Q1", "Q1_SOCKET_NEXT_Q2");
    [MenuItem("Tools/Forest Temple/Solo Test/Teleport/Zone 2 #F2")]
    private static void Zone2() => Teleport("Zone 2", "Q1_SOCKET_NEXT_Q2", "Q2_SOCKET_NEXT_Q3");
    [MenuItem("Tools/Forest Temple/Solo Test/Teleport/Zone 3 _F9")]
    private static void Zone3() => Teleport("Zone 3", "Q2_SOCKET_NEXT_Q3", "Q3_SOCKET_NEXT_Q4");
    // Past the zone 3 gate, between the two levers (the gate needs someone on the plate otherwise).
    [MenuItem("Tools/Forest Temple/Solo Test/Teleport/Zone 3 Levers _F10")]
    private static void Zone3Levers()
    {
        Transform blue = Find("Q3_Lever_1_Blue"), red = Find("Q3_Lever_2_Red"), exit = Find("Q3_SOCKET_NEXT_Q4");
        if (!blue || !red || !exit) { Debug.LogWarning("Forest teleport: zone 3 levers are not in the loaded scene (open ForestTemple)."); return; }
        Vector3 middle = (blue.position + red.position) * .5f;
        Vector3 forward = Vector3.ProjectOnPlane(exit.position - middle, Vector3.up).normalized;
        // Start a little on the gate side so players land just behind the levers, facing the exit.
        Teleport("Zone 3 levers", middle - forward * (StepIn + 1.2f), exit.position);
    }
    [MenuItem("Tools/Forest Temple/Solo Test/Teleport/Zone 4 #F4")]
    private static void Zone4() => Teleport("Zone 4", "Q3_SOCKET_NEXT_Q4", "Q4_SOCKET_NEXT_BRIDGE");
    [MenuItem("Tools/Forest Temple/Solo Test/Teleport/Battle Bridge #F5")]
    private static void Bridge() => Teleport("Battle Bridge", "Q4_SOCKET_NEXT_BRIDGE", "BR_SOCKET_END");

    // Where the battle bridge meets the Medusa temple walkway (the temple island is scaled around that point),
    // facing the temple door.
    [MenuItem("Tools/Forest Temple/Solo Test/Teleport/Medusa Temple Path #F3")]
    private static void MedusaPath()
    {
        Transform temple = Find("ForestTemple_MedusaTemple"), door = Find("Medusa Temple Door (to boss room)");
        if (!temple || !door) { Debug.LogWarning("Forest teleport: the Medusa temple or its door is not in the loaded scene (open ForestTemple)."); return; }
        float s = temple.localScale.x;
        Vector3 junction = Mathf.Abs(1f - s) > .01f ? temple.position / (1f - s) : door.position;
        Vector3 toDoor = Vector3.ProjectOnPlane(door.position - junction, Vector3.up).normalized;
        Teleport("Medusa temple path", junction - toDoor * (StepIn + 1f), door.position);
        // Testing skips the plaza fight: unlock the temple door right away. Going through the networked plaza state
        // (server) arms the exit and opens the door on every client, not only on the host.
        var exit = door.GetComponent<CerberusApproach.CerberusSceneExit>();
        if (exit && Application.isPlaying)
        {
            var arena = Object.FindFirstObjectByType<ForestTemple.ForestGuardianArena>();
            if (arena && arena.IsSpawned && arena.IsServer) arena.ForceClearOnServer();
            else exit.Arm();
            foreach (var t in new[] { "Door_Sealed_Red", "Door_Open_Blue" })
            {
                var light = door.Find(t);
                if (light) light.gameObject.SetActive(t == "Door_Open_Blue");
            }
            Debug.Log("Forest teleport: Medusa temple door unlocked for testing.");
        }
    }

    // How far into the zone (meters, toward its exit) players land, so they are clear of the doorway.
    const float StepIn = 2.5f;
    // Height of the player root above the floor, matching the scene's spawn points.
    const float RootHeight = 1.5f;
    const float Spacing = 1.4f;

    private static void Teleport(string label, string entryName, string exitName)
    {
        Transform entry = Find(entryName), exit = Find(exitName);
        if (!entry) { Debug.LogWarning("Forest teleport: '" + entryName + "' is not in the loaded scene (open ForestTemple)."); return; }
        Teleport(label, entry.position, exit ? exit.position : entry.position + Vector3.forward);
    }

    private static void Teleport(string label, Vector3 entryPosition, Vector3 exitPosition)
    {
        var manager = NetworkManager.Singleton;
        if (!Application.isPlaying || !manager || !manager.IsServer)
        {
            Debug.LogWarning("Forest teleport: enter Play mode and start a local Host first.");
            return;
        }
        Vector3 forward = Vector3.ProjectOnPlane(exitPosition - entryPosition, Vector3.up).normalized;
        if (forward.sqrMagnitude < .01f) forward = Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Quaternion facing = Quaternion.LookRotation(forward, Vector3.up);
        var players = manager.ConnectedClientsList
            .Select(c => c.PlayerObject ? c.PlayerObject.GetComponent<MouseOwnerNetworkTransform>() : null)
            .Where(p => p).ToArray();
        for (int i = 0; i < players.Length; i++)
        {
            // Side by side, centred on the entrance.
            Vector3 lane = entryPosition + right * (i - (players.Length - 1) * .5f) * Spacing;
            Vector3 spot = lane + forward * StepIn;
            // Step further in until the spot is clear of railings and props.
            for (float step = StepIn; step <= StepIn + 4f; step += 1f)
            {
                spot = lane + forward * step;
                if (Physics.Raycast(spot + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 12f, ~0, QueryTriggerInteraction.Ignore))
                    spot.y = hit.point.y;
                if (!Physics.CheckCapsule(spot + Vector3.up * .45f, spot + Vector3.up * 1.4f, .3f, ~0, QueryTriggerInteraction.Ignore)) break;
            }
            players[i].MoveToSceneSpawnRpc(spot + Vector3.up * RootHeight, facing);
        }
        Debug.Log("Forest teleport: " + players.Length + " player(s) moved to " + label + ".");
    }

    private static Transform Find(string name) =>
        Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault(t => t.name == name);
}
#endif
