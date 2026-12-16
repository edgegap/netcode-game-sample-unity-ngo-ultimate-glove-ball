# Changes from Meta's Ultimate Glove Ball

Upstream: [oculus-samples/Unity-UltimateGloveBall](https://github.com/oculus-samples/Unity-UltimateGloveBall) at `9edac23`. This fork runs every arena on an authoritative dedicated server deployed by [Edgegap](https://edgegap.com), instead of on a player's headset over Photon Realtime. Game logic, avatars, Platform SDK features and Photon Voice are Meta's code, unchanged. Background: [docs/architecture-before.md](docs/architecture-before.md) and [docs/architecture-after.md](docs/architecture-after.md).

Every modified Meta file carries a `Modified by Edgegap` or `// Edgegap:` comment where it changed.

## Modified

| File | Change | Why |
|---|---|---|
| `Packages/com.meta.multiplayer.netcode-photon/Core/NetworkLayer.cs` | Photon Realtime room joins replaced by Unity Transport `StartServer` / `StartClient` to an address, with retries while a new server boots. Host, migration and restore states and callbacks removed. | Clients connect straight to a dedicated server. With no host there is nothing to migrate. |
| `Packages/com.meta.multiplayer.netcode-photon/Core/NetworkSession.cs` | Fallback-host election removed; voice room kept. | Same. |
| `Packages/com.meta.multiplayer.netcode-photon/Core/SceneLoader.cs` | Networked scene loads when `IsServer` instead of `IsClient`. | A dedicated server is a server but not a client; on a host both were true. |
| `Assets/UltimateGloveBall/Prefabs/App/NetworkLayer.prefab` | `PhotonRealtimeTransport` → `UnityTransport` (UDP 7777); `PhotonConnectionHandler` removed. | Transport switch. The only prefab change. |
| `Assets/UltimateGloveBall/Scripts/App/UGBApplication.cs` | Server build: skip the Platform SDK and start the NGO server on the Edgegap port. Client: join the server named by the group presence lobby session ID (invites), or `-edgegapConnect` for local tests; `-edgegapQuickMatch` presses Quick Match on test clients. Desktop clients without the Meta PC app get a test name, as on Quest. | Server entry point; invites carry a server address now. |
| `Assets/UltimateGloveBall/Scripts/App/NetworkStateHandler.cs` | The server loads the arena and spawns `NetworkSession` but no player of its own. Clients request their spawn once the arena has synced. Migration callbacks removed. | The server is not a player. |
| `Assets/UltimateGloveBall/Scripts/App/NavigationController.cs` | Quick Match and Host Match ask the Edgegap Matchmaker for a server (profiles `quick` and `private`); Join, Watch and invites resolve the friend's session ID to the server's address. | Matchmaking replaces the Photon lobby and random rooms. |
| `Assets/UltimateGloveBall/Scripts/App/PlayerPresenceHandler.cs` | One `Arena` destination; Photon region mapping removed. | Edgegap places each server near its players. |
| `Assets/UltimateGloveBall/Scripts/Arena/Services/ArenaApprovalController.cs` | Photon room properties removed; disconnections tracked from startup; `NoMatchFound` status added. Player and spectator limits unchanged. | No Photon rooms; on a dedicated server the host self-approval that used to register the disconnect handler never happens. |
| `Assets/UltimateGloveBall/Scripts/Arena/Gameplay/GameManager.cs` | Start and Restart buttons shown to every player and routed to the server through `StartGameServerRpc`. Host-migration time save and resume removed. | Before, only the host saw these buttons. |
| `Assets/UltimateGloveBall/Scripts/Arena/Services/LocalPlayerEntities.cs` | Clears its lists when the server starts instead of when a host starts. | Same lifecycle, server instead of host. |
| `Assets/UltimateGloveBall/Scripts/MainMenu/MainMenuController.cs` | Watch Match opens the Friends list; message for `NoMatchFound`. | Each arena is its own server; spectating goes through a friend's presence. |
| `Assets/UltimateGloveBall/Scripts/MainMenu/SettingsMenu.cs` | Region dropdown hidden. | No Photon region to choose. |
| `Assets/UltimateGloveBall/Scripts/Arena/Player/Menu/DebugInfoMenu.cs` | Shows the server's session ID instead of the Photon region. | Same. |
| `Assets/UltimateGloveBall/Scripts/App/LocalPlayerState.cs` | `-edgegapPlayerSuffix` appended to the player ID. | Two desktop test clients on one PC share PlayerPrefs, so they would get the same ID. |
| `Assets/UltimateGloveBall/Scripts/Arena/Player/GloveNetworking.cs` | Audio mixer group set only when an `AudioController` exists. | The server has none; the exception also skipped the line that stops it applying client glove transforms. |
| `Assets/UltimateGloveBall/Scripts/Arena/Player/PlayerStateNetwork.cs` | Player icon set only when a `UserIconManager` exists. | The server has none. |
| `Packages/com.meta.multiplayer.netcode-photon/com.meta.multiplayer.netcode-photon.asmdef` | References `Unity.Networking.Transport`. | `NetworkLayer` now sets Unity Transport connection data. |
| `Packages/Photon/.../Linux/x86/libopus_egpv.so.meta` | 32-bit Opus library excluded from 64-bit Linux builds. | Both the 32-bit and 64-bit copies were set for Linux x64, which stops the server build. |
| `ProjectSettings/ProjectVersion.txt`, `Packages/packages-lock.json`, XR and render settings | Unity 6000.0.66f2 and the package versions it resolves. | Meta's current minimum for Meta XR SDK 81. |
| `Packages/manifest.json` | Adds the Edgegap Unity plugin (server build, image, upload) and the Edgegap Unity SDK (matchmaker client, injected variables). | Build and matchmaking. |

## Removed

| File | Why |
|---|---|
| `Assets/UltimateGloveBall/Scripts/App/PhotonConnectionHandler.cs` | Photon room options and random-join filters. |
| `Assets/UltimateGloveBall/Scripts/App/NetworkRegionMapping.cs` | Photon region display names. |

The Photon Realtime transport package (`Packages/com.community.netcode.transport.photon-realtime@b28923aa5d`) stays: Photon Voice is built on the Photon Realtime library inside it. Its NGO transport class is no longer used.

## Added

| File | Purpose |
|---|---|
| `Assets/Edgegap/EdgegapBootstrap.cs` | Adds the Edgegap components at startup, so no scene changes. Command-line overrides for tests. |
| `Assets/Edgegap/EdgegapServerLifecycle.cs` | Server only: reads Edgegap's injected variables, logs players, stops its own deployment when the arena is empty. |
| `Assets/Edgegap/EdgegapMatchmakingClient.cs`, `EdgegapMatchmakingDTOs.cs` | Edgegap Matchmaker tickets for Quick Match and Host Match. |
| `Assets/Edgegap/EdgegapSessionAddress.cs` | Session IDs in group presence: `edgegap-<deployment id>-<port>`, resolved to the server's IP. |
| `Assets/Edgegap/EdgegapSettings.cs`, `Resources/EdgegapSettings.asset` | Matchmaker URL, auth token, profiles, port. |
| `Assets/Edgegap/EdgegapQuitTimer.cs`, `link.xml` | Coroutine host and test timer; keeps SDK types under IL2CPP stripping. |
| `Assets/Edgegap/Editor/EdgegapPluginBuild.cs` | Command-line server build through the Edgegap plugin (CI), and a Windows desktop client build for headset-free tests. |
| `Assets/Edgegap/Editor/EdgegapServerBuildXR.cs` | Turns the Standalone XR loaders off for the length of a Linux server build, then restores them. OpenXR refuses Linux builds, and a dedicated server needs no XR. |
| `matchmaker-config.json` | Matchmaker profiles `quick` (2 to 6 players) and `private` (1 player, friends join by invite). |
| `.dockerignore` | Sends only the server build to Docker. |
| `CHANGES.md`, `docs/architecture-before.md`, `docs/architecture-after.md` | This documentation. |
