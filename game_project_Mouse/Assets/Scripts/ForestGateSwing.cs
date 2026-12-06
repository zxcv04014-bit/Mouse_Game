using UnityEngine;

// Shared swing for the forest temple's double gate doors (zones 1-4).
// Each leaf mesh is pivoted on its hinge edge and spans from the pivot toward the other leaf.
// Leaves open toward their local +Z (the side the players stand on when the gate opens): the stair
// railings, curbs and rocks behind the gates sit inside the swing arc on the -Z side.
// The hinge line is moved to the leaf's +Z face so the leaf's thickness doesn't cut into the pillar.
public struct ForestGateSwing
{
    private Transform door;
    private Vector3 closedPosition, hinge;
    private Quaternion closedRotation;
    private float sign;
    // Optional creak played (on every client, from the synced swing) when the leaf starts opening from shut.
    // Give it to one leaf of a pair only, or both leaves play it.
    private AudioClip openSound;
    private float openVolume, lastDegrees;

    public ForestGateSwing(Transform door, Transform otherLeaf, AudioClip openSound = null, float openVolume = .8f)
    {
        this.door = door;
        this.openSound = openSound;
        this.openVolume = openVolume;
        lastDegrees = 0f;
        closedPosition = door ? door.position : Vector3.zero;
        closedRotation = door ? door.rotation : Quaternion.identity;
        hinge = closedPosition;
        sign = 1f;
        if (!door) return;
        var filter = door.GetComponent<MeshFilter>();
        float faceZ = filter && filter.sharedMesh ? filter.sharedMesh.bounds.max.z * door.lossyScale.z : 0f;
        hinge = closedPosition + closedRotation * new Vector3(0f, 0f, faceZ);
        // A leaf spanning toward local -X opens with a positive yaw, toward +X with a negative one.
        float spanX = filter && filter.sharedMesh ? filter.sharedMesh.bounds.center.x
            : otherLeaf ? door.InverseTransformPoint(otherLeaf.position).x : -1f;
        sign = spanX < 0f ? 1f : -1f;
    }

    public void Apply(float degrees)
    {
        if (!door) return;
        if (openSound && lastDegrees < .5f && degrees >= .5f)
            GameSfx.PlayAt(openSound, hinge, openVolume, Random.Range(.95f, 1.05f), 3f, 35f);
        lastDegrees = degrees;
        var swing = Quaternion.AngleAxis(sign * degrees, Vector3.up);
        door.SetPositionAndRotation(hinge + swing * (closedPosition - hinge), swing * closedRotation);
    }
}
