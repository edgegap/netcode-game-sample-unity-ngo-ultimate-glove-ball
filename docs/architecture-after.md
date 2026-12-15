# Architecture after: authoritative dedicated servers on Edgegap

Goal: the same game, menus and Meta platform features, but every arena runs on a headless Linux NGO server that Edgegap deploys on demand close to the players. No headset hosts, so there is nothing to migrate.

## Topology

```mermaid
flowchart LR
  subgraph Quest[Quest clients]
    A[Quest A<br/>NGO client]
    B[Quest B<br/>NGO client]
    S[Quest C<br/>spectator]
  end
  MM[Edgegap Matchmaker<br/>profiles: quick, private]
  subgraph Edgegap[Edgegap deployment near the players]
    SRV[Ultimate Glove Ball server<br/>Linux dedicated server build<br/>NGO StartServer, UnityTransport UDP]
  end
  PV[Photon Voice room<br/>ugb-&lt;deployment id&gt;]
  MP[Meta Platform SDK<br/>group presence, invites]
  A -- "1. ticket" --> MM
  MM -- "2. deploy" --> SRV
  MM -- "3. IP:port" --> A
  A <-- "4. UDP" --> SRV
  B <-- UDP --> SRV
  S <-- UDP --> SRV
  A -. voice .-> PV
  B -. voice .-> PV
  A -- "5. lobby session ID = edgegap-&lt;deployment id&gt;-&lt;port&gt;" --> MP
  MP -- "invite / join intent" --> B
```

## What stays, what changes

| Area | Before | After |
|---|---|---|
| Game logic, balls, score, teams, spectators, crowd | Host-authoritative | **Unchanged code**, now running on the dedicated server. Ball physics and scoring were already written for "the server decides"; the server is just no longer a headset. |
| Own hands, body, avatar | Owner client, predicted | Unchanged. |
| Avatar data | Owner → host relays | Owner → server relays (same `AvatarNetworking` RPCs). The server never renders avatars. |
| NGO transport | Photon Realtime (relay) | **Unity Transport, UDP**, direct client → server. |
| Who is the server | A player's headset | Linux dedicated server build in a container on Edgegap. |
| Finding a match | Photon lobby + random room join | **Edgegap Matchmaker** (Quick Match and Host Match). |
| Friends, invites, join intents | Group presence carries the Photon room name | Group presence carries **the server's address** (`edgegap-<deployment id>-<port>`); the invited friend connects straight to that server. |
| Capacity checks | Approval + Photon room properties | Approval only (6 players, 4 spectators, unchanged limits). |
| Host migration | Fallback host election and restore | **Removed.** The match lives on the server; any player can leave and rejoin. |
| Region | Photon region, destinations per region | Edgegap places the server from the players' locations. The region setting goes away; group presence uses the single `Arena` destination. |
| Voice | Photon Voice, room = region + lobby ID | **Photon Voice kept** (smallest change). Room = `ugb-<deployment id>`, sent by the server. Still needs a Photon Voice App ID, as upstream does. |
| Platform SDK, Avatars, IAP, blocking | | Unchanged on clients; never initialized on the server. |
| Match end | Host presses Restart or leaves | Players press Restart; the server **stops its own deployment** 30 s after the last player leaves, or after 120 s if nobody ever joins. |

## Session flow

1. **Start**: `UGBApplication` initializes the Platform SDK and group presence as before. `NetworkLayer.Init()` no longer joins a Photon lobby: with no lobby session ID the client is "in menu"; with an `edgegap-…` ID it connects to that server.
2. **Quick Match**: the client sends a matchmaker ticket (profile `quick`, 2 to 6 players). The matchmaker groups tickets, Edgegap deploys a server near them and returns `public_ip` + external port. The client connects with UnityTransport and retries while the server boots.
3. **Host Match** (play with friends): ticket on profile `private` (a team of 1), so the matchmaker deploys a server at once for this player. Friends join through invites or the Friends menu.
4. **Friends / invites**: once connected, the client sets group presence to destination `Arena`, lobby session ID `edgegap-<deployment id>-<external port>`. A friend's Join or Watch, or an invite's join intent, parses that ID, resolves `<deployment id>.pr.edgegap.net` to an IP and connects as player or spectator. Approval still enforces 6 players / 4 spectators.
5. **Watch Match** (random spectating): see the decision below.
6. **In the arena**: any player can press Start Game in pre-game and Restart in post-game (the button sends a `ServerRpc`; before, only the host saw it).
7. **Leaving**: a player who leaves returns to the menu; the match goes on for the others. Rejoining through the Friends menu or presence puts them back on the same server.

### Watch Match: one choice

Photon's lobby let a spectator pick any public room. A matchmaker only creates new matches, so random spectating needs one of:
- **A. Friends only (recommended for the sample).** Watch Match opens the Friends list; spectating works through a friend's presence, like Join. Smallest change.
- **B. Edgegap Server Browser.** The server lists itself with free spectator slots and Watch Match picks one. Faithful to the original, more code (and a second Edgegap service to set up).

## Server build

- **Linux Dedicated Server** build target, built with the Edgegap Unity plugin (`com.edgegap.unity-servers-plugin`, Tools → Edgegap Server Hosting), which makes the image and pushes it to the Edgegap registry. A command-line build goes through a small `EdgegapPluginBuild.cs` editor wrapper for CI. App version port: `gameport`, 7777, UDP.
- `UNITY_SERVER`-guarded server bootstrap: skips the Platform SDK, XR and avatars, starts `NetworkManager.StartServer()` on `0.0.0.0:7777`, loads the Arena scene through NGO's scene manager, spawns `NetworkSession`, and logs `Edgegap Server | Starting server on 0.0.0.0:7777.`
- Lifecycle (from Edgegap's NGO templates): reads `ARBITRIUM_REQUEST_ID`, `ARBITRIUM_DELETE_URL` / `ARBITRIUM_DELETE_TOKEN` and the matchmaker variables (`MM_MATCH_ID`, `MM_TICKET_IDS`), and calls the self-stop URL when the arena is empty.
- Client-only components (`OVRScreenFade`, audio, VFX, Platform SDK, avatar rendering) are skipped on the server; any that throw in batch mode get a `UNITY_SERVER` guard.

## Planned file changes

Upstream files stay as close to Meta's as possible; new code lives in `Assets/Edgegap/`.

**New**
| File | Purpose |
|---|---|
| `Assets/Edgegap/EdgegapSettings.cs` + `Resources/EdgegapSettings.asset` | Matchmaker URL, auth token (client-safe), profiles, port. |
| `Assets/Edgegap/EdgegapServerLifecycle.cs`, `EdgegapQuitTimer.cs`, `EdgegapBootstrap.cs` | From the Edgegap NGO templates: server start on `0.0.0.0`, injected variables, self-stop. |
| `Assets/Edgegap/EdgegapMatchmakingClient.cs`, `EdgegapMatchmakingDTOs.cs` | From the templates: tickets, polling, cancel. Called from the existing menu buttons; no IMGUI panel. |
| `Assets/Edgegap/UgbServerBootstrap.cs` | Ultimate Glove Ball server entry: Arena scene, `NetworkSession`, voice room name. |
| `Assets/Edgegap/EdgegapSessionAddress.cs` | Encode/parse `edgegap-<deployment id>-<port>` and resolve it to an IP. |
| `Assets/Edgegap/Editor/EdgegapPluginBuild.cs` | Command-line server build through the plugin. |
| `matchmaker-config.json` | Profiles `quick` (2–6) and `private` (1), 30 s ticket expiry, no expansion stage. |
| `.dockerignore`, `.env.example` | Keep the Docker context small; document the variables (no secrets in git). |
| `README.md` (Edgegap section on top), `CHANGES.md`, `EDGEGAP.md`, `docs/architecture-*.md` | Docs. |

**Modified (Meta's files)**
| File | Change |
|---|---|
| `Packages/com.meta.multiplayer.netcode-photon/Core/NetworkLayer.cs` | Photon Realtime calls replaced by UnityTransport connect/start-server; host, migration and restore states removed; public callbacks kept where the game uses them. |
| `Packages/com.meta.multiplayer.netcode-photon/Core/NetworkSession.cs` | Fallback-host election removed; voice room kept. |
| `Assets/UltimateGloveBall/Prefabs/App/NetworkLayer.prefab` | `PhotonRealtimeTransport` → `UnityTransport` (port 7777), `PhotonConnectionHandler` removed. The only prefab edit. |
| `Packages/com.meta.multiplayer.netcode-photon/Core/SceneLoader.cs` | Networked scene loads are driven by the server (`IsServer`), not by "a client that is also the host". |
| `Assets/UltimateGloveBall/Scripts/App/NetworkStateHandler.cs` | No host player spawn; session spawned by the server bootstrap; migration callbacks removed. |
| `Assets/UltimateGloveBall/Scripts/App/NavigationController.cs` | Quick/Host Match → matchmaker; Join/Watch/invite → server address from presence. |
| `Assets/UltimateGloveBall/Scripts/App/UGBApplication.cs` | Skip Platform SDK on the server; parse `edgegap-…` lobby IDs from join intents. |
| `Assets/UltimateGloveBall/Scripts/App/PlayerPresenceHandler.cs` | Single `Arena` destination, no Photon region mapping. |
| `Assets/UltimateGloveBall/Scripts/Arena/Services/ArenaApprovalController.cs` | Drop Photon room properties; keep the limits and the disconnect reason. |
| `Assets/UltimateGloveBall/Scripts/Arena/Gameplay/GameManager.cs` | Start/Restart buttons for every player in pre/post-game, routed through a `ServerRpc`; host-migration resume removed. |
| `Assets/UltimateGloveBall/Scripts/Arena/Player/PlayerStateNetwork.cs` | No "master" player (`IsHost` is always false on clients). |
| `Assets/UltimateGloveBall/Scripts/MainMenu/SettingsMenu.cs`, `Arena/Player/Menu/DebugInfoMenu.cs` | Region selector removed; debug panel shows the Edgegap location instead of the Photon region. |
| `Packages/manifest.json` | Add the Edgegap Unity plugin and the Edgegap Unity SDK (Unity Transport already comes with NGO). |

**Removed**
| File | Why |
|---|---|
| `Assets/UltimateGloveBall/Scripts/App/PhotonConnectionHandler.cs` | Photon room options and random-join filters; no Photon rooms now. |
| `Assets/UltimateGloveBall/Scripts/App/NetworkRegionMapping.cs` | Photon region names. |

The Photon Realtime transport package stays in `Packages/`: its Photon Realtime library is what Photon Voice is built on. Only its NGO transport class is no longer used.

Host migration is deleted rather than left behind a define: with a dedicated server it has no job, and dead code paths would make the diff harder for Meta's reviewers to read. `CHANGES.md` lists each removal and why.

## Testing plan

1. Local: Linux server in Docker (`-p 7777:7777/udp`), two Editor/desktop clients (XR FPS Simulator) by direct address.
2. Edgegap direct deploy, two clients by address.
3. Matchmaker: Quick Match from two clients, Host Match + invite.
4. Quest headset + Meta XR Simulator: same match, ball consistency, one player leaves mid-match and rejoins, match survives, server stops itself after everyone leaves.
5. Stop every test deployment.
