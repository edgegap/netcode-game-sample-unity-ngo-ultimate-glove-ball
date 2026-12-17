![Ultimate Glove Ball Banner](./Documentation/Media/banner.png "Ultimate Glove Ball")

# Ultimate Glove Ball

The VR Developer Tools team created Ultimate Glove Ball to showcase how to build an ESport game using the Oculus Social Platform API. It is based on our [SharedSpaces](https://github.com/oculus-samples/Unity-SharedSpaces) project, with expanded functionalities for an ESport game context. This project demonstrates how VR games can offer asymmetric experiences featuring both players and spectators.

This codebase serves as a reference and template for multiplayer VR games. You can try the game on the [Meta Horizon Store - Ultimate Glove Ball](https://www.meta.com/en-gb/experiences/ultimate-glove-ball/5704438046269164/).

## This fork: dedicated servers on Edgegap

In Meta's original, one headset hosts each arena over Photon Realtime, and host migration takes over when that player leaves. In this fork, every arena runs on an authoritative dedicated server: a headless Linux build of the same Unity project, started on demand by [Edgegap](https://edgegap.com) near the players and stopped when the arena empties. No player hosts, so leaving never ends anyone else's match.

What changed, in short:

- **Transport:** Unity Transport (UDP 7777) to the server replaces Photon Realtime rooms. Host migration is gone.
- **Matchmaking:** Quick Match and Host Match ask the Edgegap Matchmaker for a server (profiles `quick`, 2 to 6 players, and `private`, for a match you invite friends to).
- **Invites and Join:** Meta group presence carries the server's session ID, so friends who accept an invite or press Join land on the same server. Watch Match goes through the Friends list.
- **Lifecycle:** the server stops its own deployment once the arena is empty.
- **Unchanged:** gameplay, Meta Avatars, the Platform SDK features and Photon Voice.

Every changed file and the reason for it: [CHANGES.md](./CHANGES.md). Design notes: [docs/architecture-before.md](./docs/architecture-before.md) and [docs/architecture-after.md](./docs/architecture-after.md).

### Run a server locally

1. Build the Linux server: **Tools > Edgegap Server Hosting** > **Build server**, or from the command line:

    ```sh
    <Unity> -batchmode -nographics -projectPath . -executeMethod EdgegapPluginBuild.BuildServer -logFile build-server.log
    ```

2. Build and run the image with the plugin's Dockerfile:

    ```sh
    docker build --platform linux/amd64 -f Library/PackageCache/com.edgegap.unity-servers-plugin@<hash>/Editor/Dockerfile -t ugb-server .
    docker run -p 7777:7777/udp -e ARBITRIUM_PORT_GAMEPORT_INTERNAL=7777 ugb-server
    ```

3. Start clients with `-edgegapConnect 127.0.0.1:7777`. For two desktop clients on one PC, build with `EdgegapPluginBuild.BuildWindowsClient` (start Unity with `-buildTarget Win64`) and give each a different `-edgegapPlayerSuffix`.

### Set up with the API

One script does the whole Edgegap side with your API token (dashboard: **User Settings > Tokens**): it creates your container registry, pushes the server image with short-lived credentials, creates the application and its version (UDP port `7777`, named `gameport`), creates a free Matchmaker from [matchmaker-config.json](./matchmaker-config.json) (profiles `quick`, 2 to 6 players, and `private`), starts it and prints its URL and token. Run it again at any time: it reuses what exists, and it starts the Matchmaker again after its 3-hour free window.

1. Build the Linux server and the image as in "Run a server locally" above (steps 1 and 2, tag it `ugb-server`).
2. Run the script (needs `docker`; the shell version also needs `curl` and `jq`):

    ```powershell
    $env:EDGEGAP_API_TOKEN = "token <your API token>"
    ./scripts/edgegap-setup.ps1 -Image ugb-server
    ```

    ```sh
    export EDGEGAP_API_TOKEN="token <your API token>"
    ./scripts/edgegap-setup.sh --image ugb-server
    ```

    Options: `--tag` (default: UTC `YYYYMMDD-HHMM`, used as image tag and version name), `--app`, `--name` (Matchmaker name), `--only registry|matchmaker`, `--delete` (stop and delete the Matchmaker).
3. Pass the printed URL and token to the game with `-edgegapMatchmakerUrl` and `-edgegapAuthToken`, or paste them into [Assets/Edgegap/Resources/EdgegapSettings.asset](./Assets/Edgegap/Resources/EdgegapSettings.asset). Keep the token out of public commits.
4. Build the Quest app and press Quick Match. `-edgegapQuickMatch` presses it for you on desktop test clients.

The same steps as raw API calls (`$AUTH` is your token value, starting with `token `):

```sh
API=https://api.edgegap.com

# Registry (idempotent), then 24 h credentials for the push
curl -s -X POST $API/v3/container-registry -H "authorization: $AUTH"
curl -s -X POST $API/v3/container-registry/short-lived-credentials -H "authorization: $AUTH" \
  -H "content-type: application/json" -d '{"label":"ugb"}'      # -> id, username, secret
echo "$SECRET" | docker login registry.edgegap.com --username "$USERNAME" --password-stdin
docker tag ugb-server registry.edgegap.com/$PROJECT/ultimate-glove-ball:$TAG && docker push registry.edgegap.com/$PROJECT/ultimate-glove-ball:$TAG
curl -s -X DELETE $API/v3/container-registry/short-lived-credentials/$CRED_ID -H "authorization: $AUTH"

# Application and version
curl -s -X POST $API/v1/app -H "authorization: $AUTH" -H "content-type: application/json" \
  -d '{"name":"ultimate-glove-ball","is_active":true,"image":"<base64 icon>"}'
curl -s -X POST $API/v1/app/ultimate-glove-ball/version -H "authorization: $AUTH" -H "content-type: application/json" -d '{
  "name":"'$TAG'","is_active":true,"docker_repository":"registry.edgegap.com","registry_profile":"Edgegap",
  "docker_image":"'$PROJECT'/ultimate-glove-ball","docker_tag":"'$TAG'","req_cpu":1024,"req_memory":2048,"req_video":0,
  "max_duration":60,"restart_policy":"never",
  "ports":[{"port":7777,"protocol":"UDP","to_check":true,"tls_upgrade":false,"name":"gameport"}]}'

# Matchmaker: create from matchmaker-config.json (put your version name in place of REPLACE-WITH-APP-VERSION, drop its "version" key), start, read URL + token
curl -s -X POST $API/v3/managed-services/matchmaking/instances -H "authorization: $AUTH" -H "content-type: application/json" \
  -d '{"name":"ultimate-glove-ball","config":{...},"tier":"free","location":null,"service_version":"3.3.3"}'
curl -s -X POST $API/v3/managed-services/matchmaking/instances/$ID/start -H "authorization: $AUTH"
curl -s $API/v3/managed-services/matchmaking/instances/$ID/access -H "authorization: $AUTH"    # -> url, token
```

Prefer the dashboard? The plugin (**Tools > Edgegap Server Hosting**) can build, containerize and upload the image, and the Matchmaker page accepts the same [matchmaker-config.json](./matchmaker-config.json).

Voice chat still uses Photon Voice: set your Photon Voice App ID as described in [Configuration](./Documentation/Configuration.md#photon-configuration). A Photon Realtime App ID is no longer needed.

## Project Description

This application for Meta Quest devices showcases a fast-paced sports game playable with friends or strangers. It integrates user connections for joining random games or specific rooms, inviting friends, launching group parties in the same arena, or joining as a spectator. The project includes Meta Avatars for player representation and voice chat for easy communication.

Built with the Unity engine, this fork uses Unity Transport to a dedicated server and [Unity Netcode for GameObjects](https://github.com/Unity-Technologies/com.unity.netcode.gameobjects). It also includes [Meta Utilities](./Packages/com.meta.utilities/README.md) and [Meta Input Utilities](./Packages/com.meta.utilities.input/README.md) packages, offering useful tools and methods.

## How to Run the Project in Unity

1. [Configure the project](./Documentation/Configuration.md) with Meta Quest and Photon Voice.
2. Use Unity 6000.0.66f2 or newer.
3. Load the [Assets/UltimateGloveBall/Scenes/Startup](./Assets/UltimateGloveBall/Scenes/Startup.unity) scene.
4. Test in the editor using two methods:

    <details>
      <summary><b>Quest Link</b></summary>

      + Enable Quest Link: Put on your headset, go to "Quick Settings," and select "Quest Link" (or "Quest Air Link" if using Air Link).
      + Choose your desktop from the list and select "Launch" to control your desktop from your headset.
      + With the headset on, select "Desktop" from the control panel. You should see your desktop in VR.
      + Navigate to Unity and press "Play" to launch the application on your headset.
    </details>

    <details>
      <summary><b>XR FPS Simulator</b></summary>

      + In Unity, press "Play" to enjoy the simulated XR controls.
      + Review the [XR FPS Simulator documentation](./Packages/com.meta.utilities.input/README.md#xr-device-fps-simulator) for more information. The mouse is [captured by the simulator](./Packages/com.meta.utilities.input/README.md#mouse-capture) in play mode. To use the mouse in-game, hold Left Alt.
    </details>

## Dependencies

This project uses the following plugins and software:

- [Unity](https://unity.com/download) 6000.0.66f2 or newer
- [Edgegap Unity plugin](https://github.com/edgegap/buildtool-unity-plugin) and [Edgegap Unity SDK](https://github.com/edgegap/sdk-unity-sessions-matchmaker-server-browser)
- [Dependencies Hunter](https://github.com/AlexeyPerov/Unity-Dependencies-Hunter.git#upm)
- [Meta Avatars SDK](https://developers.meta.com/horizon/downloads/package/meta-avatars-sdk/)
- [Meta XR Utilities](https://npm.developer.oculus.com/-/web/detail/com.meta.xr.sdk.utilities)
- [Oculus Integration SDK](https://developers.meta.com/horizon/downloads/package/unity-integration/): released under the *[Oculus SDK License Agreement](./Assets/Oculus/LICENSE.txt)*.
- [ParrelSync](https://github.com/brogan89/ParrelSync)
- [Photon Realtime for Netcode](https://github.com/Unity-Technologies/multiplayer-community-contributions/tree/main/Transports/com.community.netcode.transport.photon-realtime)
- [Photon Voice 2](https://assetstore.unity.com/packages/tools/audio/photon-voice-2-130518)
- [Unity Netcode for GameObjects](https://github.com/Unity-Technologies/com.unity.netcode.gameobjects)
- [Unity Toolbar Extender](https://github.com/marijnz/unity-toolbar-extender.git)

To test this project in Unity, you need [The Meta Quest App](https://www.meta.com/quest/setup/).

# Getting the Code

First, ensure Git LFS is installed by running:

```sh
git lfs install
```

Then, clone this repository using the "Code" button above or this command:

```sh
git clone https://github.com/edgegap/netcode-game-sample-unity-ngo-ultimate-glove-ball.git
```

# Documentation

More information is available in the [Documentation](./Documentation) section.

- [Avatars](./Documentation/Avatars.md)
- [Ball Physics And Networking](./Documentation/BallPhysicsAndNetworking.md)
- [Code Structure](./Documentation/CodeStructure.md)
- [Configuration](./Documentation/Configuration.md)
- [In-App Purchases (IAP)](./Documentation/IAP.md)
- [Light Baking](./Documentation/LightBaking.md)
- [Multiplayer](./Documentation/Multiplayer.md)

Custom Packages:

- [Meta Multiplayer for Netcode and Photon](./Packages/com.meta.multiplayer.netcode-photon/README.md)
- [Meta Utilities](https://github.com/meta-quest/Unity-UtilityPackages/blob/main/com.meta.utilities/README.md)
- [Meta Input Utilities](https://github.com/meta-quest/Unity-UtilityPackages/blob/main/com.meta.utilities.input/README.md)

# Where are the Meta Avatar SDK and Photon Packages?

The [Photon Voice 2](https://assetstore.unity.com/packages/tools/audio/photon-voice-2-130518) package is stored in the [Packages](./Packages) folder. To update them, import their updated Asset Store packages and copy them into their respective `Packages` folders.

The *Photon Voice 2* package is released under the *[License Agreement for Exit Games Photon](./Packages/Photon/Photon/license.txt)*.

The [Photon Realtime for Netcode](https://github.com/Unity-Technologies/multiplayer-community-contributions/tree/main/Transports/com.community.netcode.transport.photon-realtime) package is copied in the [Packages](./Packages) folder as `com.community.netcode.transport.photon-realtime@b28923aa5d` since it was modified to fit our needs.

# License

Most of Ultimate GloveBall is licensed under [MIT LICENSE](./LICENSE) (Meta Platforms). The Edgegap changes in this fork are also MIT. Files from [Text Mesh Pro](https://unity.com/legal/licenses/unity-companion-license), [Photon Voice](./Packages/Photon/Photon/license.txt), and [Photon SDK](./Packages/com.community.netcode.transport.photon-realtime@b28923aa5d/Runtime/Photon/LICENSE.md) are licensed under their respective terms.

# Contribution

See the [CONTRIBUTING](./CONTRIBUTING.md) file for how to contribute.
