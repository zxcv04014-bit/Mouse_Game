using System.Collections.Generic;
using UnityEngine;

// Keep prop support intact without making decorative rug edges trip players.
[DisallowMultipleComponent]
public sealed class LobbyFloorDecoration : MonoBehaviour
{
    private struct Pair { public Collider decoration, player; }
    private static readonly HashSet<LobbyFloorDecoration> active = new HashSet<LobbyFloorDecoration>();
    private readonly List<Pair> ignored = new List<Pair>();
    private Collider[] surfaces;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetRegistry() { active.Clear(); }

    private void OnEnable()
    {
        surfaces = GetComponentsInChildren<Collider>(true);
        active.Add(this);
        foreach (var player in FindObjectsByType<MouseMovement>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            IgnorePlayer(player.GetComponent<CapsuleCollider>());
    }

    public static void IgnoreFor(Collider player)
    {
        foreach (var decoration in active) if (decoration) decoration.IgnorePlayer(player);
    }

    private void IgnorePlayer(Collider player)
    {
        if (!player) return;
        foreach (var surface in surfaces)
        {
            if (!surface || surface.isTrigger || Physics.GetIgnoreCollision(surface, player)) continue;
            Physics.IgnoreCollision(surface, player, true);
            ignored.Add(new Pair { decoration = surface, player = player });
        }
    }

    private void OnDisable()
    {
        active.Remove(this);
        foreach (var pair in ignored)
            if (pair.decoration && pair.player) Physics.IgnoreCollision(pair.decoration, pair.player, false);
        ignored.Clear();
    }
}
