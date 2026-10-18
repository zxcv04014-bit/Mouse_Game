using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

public sealed class MouseOwnerNetworkTransform : NetworkTransform
{
    protected override bool OnIsServerAuthoritative() => false;

    [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
    public void MoveToSceneSpawnRpc(Vector3 position, Quaternion rotation)
    {
        var grabber = GetComponent<MouseGrabber>();
        if (grabber) { bool wasEnabled = grabber.enabled; grabber.enabled = false; grabber.enabled = wasEnabled; }
        var body = GetComponent<Rigidbody>();
        if (body)
        {
            body.position = position; body.rotation = rotation;
            if (!body.isKinematic) { body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero; }
        }
        Teleport(position, rotation, transform.localScale);
        var player = GetComponent<NetworkMousePlayer>();
        if (player) player.StartLocalPlayer();
    }
}
