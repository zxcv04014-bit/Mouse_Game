using Unity.Netcode.Components;

public sealed class MouseOwnerNetworkAnimator : NetworkAnimator
{
    protected override bool OnIsServerAuthoritative() => false;
}
