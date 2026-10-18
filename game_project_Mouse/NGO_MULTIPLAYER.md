# NGO multiplayer

## Playing

1. Open `Assets/Scenes/MouseLobby.unity` and enter Play mode, or launch a build.
2. Select **방 만들기**. Give the displayed Relay code to the other players.
3. Other players enter the code and select **코드로 참가**.
4. One ready pad is enabled per connected player, up to three. All pads must be occupied to open the exit.
5. One player entering the open exit moves the group to MultiplayerTest.

The host must keep the game running. Host migration is not implemented.

## Inspector settings

Select the scene's **NetworkManager** object.

- **Mouse Relay Room UI**: Max Players (2–3), Show LAN Fallback, LAN Address/Port, Connection Timeout. Relay uses DTLS.
- **Mouse Network Session**: connection approval and scene spawn placement. The room UI supplies its Max Players setting at startup.
- **Network Manager / Network Config**: NGO player prefab, transport, tick rate and scene synchronization.

`Assets/Prefabs/NetworkMouse.prefab` retains the existing movement, camera, attack, guard, equipment and scarf tuning. NetworkMousePlayer now uses NGO variables and RPCs. The movement and Animator components are owner-authoritative. Attacks and equipment are approved by the host. Props stay server-owned and grant a validated holder a temporary physics-control lease.

The active lobby, test scene and player prefab no longer contain Mirror network components. The original Mirror library is still installed for rollback; active gameplay scripts do not use it. The experimental Mirror/Relay UTP adapter has been removed.

## Verification

Validated with the Unity Editor host and two independent Windows development clients through Unity Relay:

- Three connections, separate player ownership and scarf colors.
- Owner movement visible on the other peers.
- Equipment and shield state replication.
- Local grab acquisition and server-approved prop control.
- Three ready pads unlocking the exit.
- One player entering the exit loads MultiplayerTest for all three peers and retains equipment unlock state.

Different PCs/networks still require an external play test. Shared physics under high latency needs ordinary gameplay testing.

**Tools > Mouse Game > Build NGO Test Client** builds `Builds/NgoSmoke/MouseGame.exe`. Build outputs and verification captures are ignored by Git. Development builds accept `-mouse-test-code CODE` to run an opt-in headless join/movement probe; ordinary launches are unaffected.
