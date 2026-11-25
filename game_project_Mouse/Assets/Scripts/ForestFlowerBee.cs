using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

[RequireComponent(typeof(NetworkObject), typeof(NetworkTransform), typeof(MouseHealth))]
public sealed class ForestFlowerBee : NetworkBehaviour
{
    [SerializeField] private GameObject model;
    [SerializeField] private Collider hitbox;
    [SerializeField, Min(.1f)] private float flightSpeed = 6f;
    [SerializeField, Min(.1f)] private float attackRange = .8f;
    [SerializeField, Min(.1f)] private float attackInterval = 1.4f;
    [SerializeField, Min(0)] private int contactDamage = 1;

    private readonly NetworkVariable<bool> active = new NetworkVariable<bool>();
    private MouseHealth health;
    private double nextAttack;
    private float lane;

    public bool IsActive => IsSpawned && active.Value;
    private void Awake() => health = GetComponent<MouseHealth>();

    public void Launch(Vector3 position, float laneOffset)
    {
        if (!IsSpawned || !IsServer) return;
        lane = laneOffset;
        nextAttack = NetworkManager.ServerTime.Time + 1.4;
        health.ResetForEncounter();
        GetComponent<NetworkTransform>().Teleport(position, Quaternion.identity, transform.localScale);
        active.Value = true;
    }

    public void Recall()
    {
        if (IsSpawned && IsServer) active.Value = false;
    }

    private void Update()
    {
        bool visible = IsSpawned && active.Value && !health.IsDead;
        if (model && model.activeSelf != visible) model.SetActive(visible);
        if (hitbox) hitbox.enabled = visible;
        if (!visible || !IsServer) return;

        NetworkMousePlayer nearest = null;
        float closest = 40f * 40f;
        foreach (var client in NetworkManager.ConnectedClientsList)
        {
            if (!client.PlayerObject || !client.PlayerObject.TryGetComponent(out NetworkMousePlayer player)
                || !player.IsAlive) continue;
            float distance = (player.transform.position - transform.position).sqrMagnitude;
            if (distance < closest) { closest = distance; nearest = player; }
        }
        if (!nearest) return;

        double time = NetworkManager.ServerTime.Time;
        Vector3 target = nearest.transform.position + Vector3.up * (.85f + .12f * Mathf.Sin((float)(time % 60d) * 7f + lane));
        Vector3 toward = target - transform.position;
        Vector3 planar = Vector3.ProjectOnPlane(toward, Vector3.up);
        if (planar.sqrMagnitude > .001f) transform.rotation = Quaternion.LookRotation(planar);
        if (toward.magnitude > attackRange)
        {
            target += transform.right * lane * Mathf.Clamp01(toward.magnitude / 3f);
            transform.position = Vector3.MoveTowards(transform.position, target, flightSpeed * Time.deltaTime);
        }
        else if (time >= nextAttack && contactDamage > 0 && nearest.TryGetComponent(out MouseHealth targetHealth))
        {
            nextAttack = time + attackInterval;
            targetHealth.TakeDamage(contactDamage, transform.position);
        }
    }
}

