# Architecture before: Meta's Ultimate Glove Ball (listen server over Photon)

This describes upstream [oculus-samples/Unity-UltimateGloveBall](https://github.com/oculus-samples/Unity-UltimateGloveBall) at commit `9edac23` (Unity 6000.0.59f2, Netcode for GameObjects 1.14.1, Meta XR SDK 81.0.0, Meta Avatars SDK 33.0.0).

## Topology

One headset is both the NGO server and a player (`NetworkManager.StartHost()`). Everyone else is an NGO client. No traffic goes peer to peer: all NGO messages travel through a Photon Realtime room in Photon Cloud, which acts as a relay between the host and the clients. Voice goes through a second, separate Photon Voice room.

```mermaid
flowchart LR
  subgraph PhotonCloud[Photon Cloud]
    R[Photon Realtime room<br/>name = lobbySessionId<br/>props: ps / spec / vis]
    V[Photon Voice room<br/>region-lobbySessionId]
  end
  H[Quest A<br/>NGO host = server + player] <--> R
  C1[Quest B<br/>NGO client] <--> R
  C2[Quest C<br/>spectator] <--> R
  H -.voice.-> V
  C1 -.voice.-> V
  MP[Meta Platform SDK<br/>group presence, invites,<br/>destinations] --- H
  MP --- C1
```

## NGO wiring

| Piece | Where | What it does |
|---|---|---|
| `NetworkManager` + `PhotonRealtimeTransport` + `NetworkLayer` | `Assets/UltimateGloveBall/Prefabs/App/NetworkLayer.prefab`, `Startup.unity` | The NGO transport is Photon Realtime. `NetworkLayer` has `[RequireComponent(typeof(PhotonRealtimeTransport))]`. |
| `NetworkLayer` | `Packages/com.meta.multiplayer.netcode-photon/Core/NetworkLayer.cs` | State machine: `StartingLobby → ConnectedToLobby → StartingHost / StartingClient → Connected`, plus `Migrating*`, `Restoring*`, `SwitchingPhotonRealtimeRoom`, `SwitchingLobby`. Starts NGO as host or client, joins Photon rooms, handles region changes and disconnect reasons. |
| Connection approval | `Assets/UltimateGloveBall/Scripts/Arena/Services/ArenaApprovalController.cs` | Runs on the host. Payload is `ConnectionPayload { IsPlayer }` (JSON). Caps: 6 players, 4 spectators, 1024-byte payload. When a cap is hit it sets Photon room properties (`ps`, `spec`) so random joins skip the room, and sends the reason to the rejected client with a named message. |
| Photon room options | `Assets/UltimateGloveBall/Scripts/App/PhotonConnectionHandler.cs` | Room creation (`ps`, `spec`, `vis` lobby properties, private vs public) and random-join filters (player slot or spectator slot open). |
| Transport package | `Packages/com.community.netcode.transport.photon-realtime@b28923aa5d` | Unity's community Photon transport, modified by Meta: connect intent (client/host/lobby), private rooms, region override, random-join failure, room parameters. |

## Session flow

1. `UGBApplication.Init()` initializes the Meta Platform SDK (entitlement check, logged-in user, join-intent and invite callbacks), fetches destinations, sets group presence (`MainMenu`, or `Arena` with a lobby session ID when launched from an invite), then calls `NetworkLayer.Init(lobbySessionId, region)`.
2. No lobby session ID: the player joins the **Photon lobby** (`StartLobby`) and the main menu loads.
3. Main menu (`MainMenuController`, `NavigationController`):
   - **Quick Match**: join a random public room with a free player slot; if none, Photon fails the join and `NetworkLayer` falls back to **hosting** a new room.
   - **Host Match**: host a private room named after the player's lobby session ID.
   - **Watch Match**: join a random public room with a free spectator slot.
   - **Friends**: join or watch the friend's room, named by the friend's group presence lobby session ID.
4. `NetworkLayer.SwitchPhotonRealtimeRoom()` shuts NGO down if needed and restarts it as host or client in the target room.
5. Group presence is updated to destination `Arena[-region]` with the room name as the lobby session ID, so friends see a Join button and invites carry the room name. On a join intent, `UGBApplication.OnJoinIntentReceived` routes to `NavigationController.SwitchRoomFromInvite`.

## Region

Photon picks the cloud region. `PlayerPresenceHandler` maps Meta **destinations** (`Arena`, `Arena-<region>`) to Photon regions so an invited friend connects to the same Photon region. `SettingsMenu` lets the player switch region (`NetworkLayer.SetRegion`). `NetworkRegionMapping` turns region codes into display names.

## Host migration

- `NetworkSession` (spawned by the host) elects a **fallback host**: the lowest client ID that isn't a spectator (`CanMigrateAsHost` returns `!IsSpectator`).
- When Photon reports `OnMasterClientSwitched`, every client shuts NGO down; the fallback host restarts as host in the same Photon room (`RestoreHost`), the others restart as clients after 1 s with 3 retries (`RestoreClient`).
- `GameManager.OnHostMigrationStarted` saves the remaining match time; on the new host, `OnNetworkSpawn` resumes the countdown or the in-game timer (`HandleInGameHostMigration`). Clients re-request their spawn at their last position.
- Match state that lives only on the old host (ball positions, shield charge, per-player state) is rebuilt, not transferred.

## Authority

The host is the server, so the code is already written server-authoritative for most things:

| System | Authority |
|---|---|
| Ball spawning, physics, grabbing, throws, hits | Server (`BallNetworking`, `BallStateSync`, `BallSpawner`). Clients predict their own throw and catch up with server packets (jitter buffer). Grabbing is decided by the server (`TakeOwnershipServerRpc`). |
| Score, game phase, timer, teams | Server (`GameManager`, `NetworkedScore`, `NetworkedTeam`). |
| Player shield, respawn, invulnerability | Server (`PlayerControllerNetwork`, `RespawnController`), requested by owner RPCs. |
| Player body, hands, gloves | Owner client (`ClientNetworkTransform`, `GloveNetworking`, `GloveArmatureNetworking`). |
| Avatar data | Owner client streams to the server by unreliable `ServerRpc`, the server relays to the other clients (`AvatarNetworking`). |

## Things that assume "the host is also a player"

| Where | Assumption |
|---|---|
| `NetworkStateHandler.OnHostStarted` / `OnHostRestored` | The host spawns `NetworkSession` and then **its own player** with `SpawnPlayer(LocalClientId, …)`, and starts VoIP on it. |
| `GameManager.OnNetworkSpawn` | The **Start Game** and **Restart** buttons are only activated `if (IsServer)`: only the host can start or restart a match, by pressing a button in the arena. `GameManager.StartGame()` runs locally on the host. |
| `PlayerStateNetwork` | `SetIsMaster(IsHost)` marks the host's player as master (shown in UI). |
| `ArenaApprovalController.ApprovalCheck` | `clientId == LocalClientId` is the host's own approval, always accepted as a player. |
| `NetworkStateHandler.SpawnSession` | Photon Voice room name is built from the host's Photon region and lobby session ID. |
| `NetworkLayer.OnDisconnected` | Joining as client fails → become host (Quick Match fallback). |
| `UGBApplication` / `NetworkLayer.Init` | Editor auto-start joins or hosts a room named after the device or `NetworkSettings.RoomName`. |

## Platform SDK usage (kept as is)

- Entitlement check, logged-in user and display name (`UGBApplication.InitializeOculusModules`).
- Group presence, destinations, join intents, invite panel (`PlayerPresenceHandler`, `GroupPresenceState`, `GameManager.InviteFriend`).
- Blocking and muting (`BlockUserManager`, `UserMutingManager`).
- Meta Avatars (`AvatarEntity`, `PlayerAvatarEntity`, `AvatarNetworking`).
- In-app purchases (`IAPManager`, `StoreMenuController`).
