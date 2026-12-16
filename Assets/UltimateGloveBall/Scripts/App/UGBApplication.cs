// Copyright (c) Meta Platforms, Inc. and affiliates.
// Use of the material below is subject to the terms of the MIT License
// https://github.com/oculus-samples/Unity-UltimateGloveBall/tree/main/Assets/UltimateGloveBall/LICENSE

using System.Collections;
using System.Threading.Tasks;
using Meta.Multiplayer.Core;
using Meta.Utilities;
using Meta.XR.Samples;
using Oculus.Platform;
using UnityEngine;

namespace UltimateGloveBall.App
{
    /// <summary>
    /// This is the Entry Point of the whole Ultimate Glove Ball application.
    /// Initializes the core of the application on Start, loads controllers and handlers.
    /// This singleton also exposes controllers and handlers to be used through the application.
    /// Initializes the Oculus Platform, fetch the player state on login and handles join intent.
    /// </summary>
    [MetaCodeSample("UltimateGloveBall")]
    public class UGBApplication : Singleton<UGBApplication>
    {
        public NetworkLayer NetworkLayer;
        public VoipController Voip;
        [SerializeField] private NetworkSession m_sessionPrefab;

        private LaunchType m_launchType;

        private LocalPlayerState LocalPlayerState => LocalPlayerState.Instance;

        public NavigationController NavigationController { get; private set; }
        public PlayerPresenceHandler PlayerPresenceHandler { get; private set; }
        public NetworkStateHandler NetworkStateHandler { get; private set; }

        protected override void InternalAwake()
        {
            DontDestroyOnLoad(this);
        }

        private void OnDestroy()
        {
            NetworkStateHandler?.Dispose();
        }

        private void Start()
        {
            // Edgegap: the dedicated server build runs no Platform SDK, XR or avatars; it starts the NGO server.
            if (EdgegapBootstrap.IsServerBuild)
            {
                InitServer();
                return;
            }

            if (UnityEngine.Application.isEditor)
            {
                if (NetworkSettings.Autostart)
                {
                    LocalPlayerState.SetApplicationID(
                        NetworkSettings.UseDeviceRoom ? SystemInfo.deviceUniqueIdentifier : NetworkSettings.RoomName);
                }
            }

            _ = StartCoroutine(Init());
        }

        private IEnumerator Init()
        {
            _ = InitializeOculusModules();

            // Initialize Player Presence
            PlayerPresenceHandler = new PlayerPresenceHandler();
            yield return PlayerPresenceHandler.Init();
#if !UNITY_EDITOR && !UNITY_STANDALONE_WIN
            if (!Core.IsInitialized())
            {
                Debug.LogError("Platform features are disabled. The app might not work as expected");
                LocalPlayerState.Init($"TestUser-{Random.Range(0, 100)}", (ulong)Random.Range(0, 100000));
                m_launchType = LaunchType.Normal;
            }
            else
            {
                yield return new WaitUntil(() => !string.IsNullOrWhiteSpace(LocalPlayerState.Username));
            }
#else
            // Edgegap: desktop clients without the Meta PC app get a test name, like the Quest path above.
            if (string.IsNullOrWhiteSpace(LocalPlayerState.Username))
            {
                LocalPlayerState.Init($"TestUser-{Random.Range(0, 100)}", (ulong)Random.Range(0, 100000));
            }
            m_launchType = LaunchType.Normal;
#endif
            _ = BlockUserManager.Instance.Initialize();
            NavigationController =
                new NavigationController(this, NetworkLayer, LocalPlayerState, PlayerPresenceHandler);
            NetworkStateHandler = new NetworkStateHandler(this, NetworkLayer, NavigationController, Voip,
                LocalPlayerState, PlayerPresenceHandler, InstantiateSession);
            // Get the products and the purchases of the current logged in user
            // get all icons products
            IAPManager.Instance.FetchProducts(UserIconManager.Instance.AllSkus, ProductCategories.ICONS);
            // get cat consumable
            IAPManager.Instance.FetchProducts(new[] { ProductCategories.CAT }, ProductCategories.CONSUMABLES);
            IAPManager.Instance.FetchPurchases();

            if (m_launchType == LaunchType.Normal)
            {
                if (LocalPlayerState.HasCustomAppId)
                {
                    StartCoroutine(PlayerPresenceHandler.GenerateNewGroupPresence(
                        "Arena",
                        $"{LocalPlayerState.ApplicationID}"));
                }
                else
                {
                    StartCoroutine(
                        PlayerPresenceHandler.GenerateNewGroupPresence(
                            "MainMenu")
                    );
                }
            }

            yield return new WaitUntil(() => PlayerPresenceHandler.GroupPresenceState is { Destination: { } });

            // Edgegap: launched from an invite or a friend's Join, the lobby session ID names the server to join.
            // -edgegapConnect <ip>:<port> joins a server directly (local tests).
            var sessionId = PlayerPresenceHandler.GroupPresenceState.LobbySessionID;
            var directAddress = EdgegapBootstrap.Arg("-edgegapConnect")?.Split(':');
            if (directAddress is { Length: 2 } && ushort.TryParse(directAddress[1], out var directPort))
            {
                sessionId = EdgegapSessionAddress.ForAddress(directAddress[0], directPort);
            }

            NetworkLayer.Init(EdgegapSessionAddress.IsServerSession(sessionId)
                ? () => NavigationController.JoinSessionRoutine(sessionId, LocalPlayerState.IsSpectator)
                : null);

            // Edgegap: -edgegapQuickMatch presses Quick Match once in the lobby (headset-free tests).
            if (EdgegapBootstrap.HasFlag("-edgegapQuickMatch") && !EdgegapSessionAddress.IsServerSession(sessionId))
            {
                yield return new WaitUntil(() => NetworkLayer.CurrentClientState == NetworkLayer.ClientState.ConnectedToLobby);
                NavigationController.NavigateToMatch(false);
            }
        }

        private void InitServer()
        {
            var port = EdgegapBootstrap.ServerListenPort();
            PlayerPresenceHandler = new PlayerPresenceHandler();
            NavigationController = new NavigationController(this, NetworkLayer, LocalPlayerState, PlayerPresenceHandler);
            NetworkStateHandler = new NetworkStateHandler(this, NetworkLayer, NavigationController, Voip,
                LocalPlayerState, PlayerPresenceHandler, InstantiateSession)
            {
                // Every player of this server joins the same Photon Voice room.
                VoiceRoomName = $"ugb-{EdgegapServerLifecycle.RequestId ?? $"local-{port}"}",
            };

            Debug.Log($"Edgegap Server | Starting server on 0.0.0.0:{port}.");
            NetworkLayer.StartServer(port);
        }

        private async Task InitializeOculusModules()
        {
            try
            {
                var coreInit = await Core.AsyncInitialize().Gen();
                if (coreInit.IsError)
                {
                    LogError("Failed to initialize Oculus Platform SDK", coreInit.GetError());
                    return;
                }

                Debug.Log("Oculus Platform SDK initialized successfully");

                var isUserEntitled = await Entitlements.IsUserEntitledToApplication().Gen();
                if (isUserEntitled.IsError)
                {
                    LogError("You are not entitled to use this app", isUserEntitled.GetError());
                    return;
                }

                m_launchType = ApplicationLifecycle.GetLaunchDetails().LaunchType;

                GroupPresence.SetJoinIntentReceivedNotificationCallback(OnJoinIntentReceived);
                GroupPresence.SetInvitationsSentNotificationCallback(OnInvitationsSent);

                var getLoggedInuser = await Users.GetLoggedInUser().Gen();
                if (getLoggedInuser.IsError)
                {
                    LogError("Cannot get user info", getLoggedInuser.GetError());
                    return;
                }

                // Workaround.
                // At the moment, Platform.Users.GetLoggedInUser() seems to only be returning the user ID.
                // Display name is blank.
                // Platform.Users.Get(ulong userID) returns the display name.
                var getUser = await Users.Get(getLoggedInuser.Data.ID).Gen();
                LocalPlayerState.Init(getUser.Data.DisplayName, getUser.Data.ID);
            }
            catch (System.Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        private void OnJoinIntentReceived(Message<Oculus.Platform.Models.GroupPresenceJoinIntent> message)
        {
            Debug.Log("------JOIN INTENT RECEIVED------");
            Debug.Log("Destination:       " + message.Data.DestinationApiName);
            Debug.Log("Lobby Session ID:  " + message.Data.LobbySessionId);
            Debug.Log("Match Session ID:  " + message.Data.MatchSessionId);
            Debug.Log("Deep Link Message: " + message.Data.DeeplinkMessage);
            Debug.Log("--------------------------------");

            var messageLobbySessionId = message.Data.LobbySessionId;

            // no Group Presence yet:
            // app is being launched by this join intent, either
            // through an in-app direct invite, or through a deeplink
            if (PlayerPresenceHandler.GroupPresenceState == null)
            {
                var lobbySessionID = message.Data.DestinationApiName.StartsWith("Arena") && !string.IsNullOrEmpty(messageLobbySessionId)
                    ? messageLobbySessionId
                    : "Arena-" + LocalPlayerState.ApplicationID;

                _ = StartCoroutine(PlayerPresenceHandler.GenerateNewGroupPresence(
                    message.Data.DestinationApiName,
                    lobbySessionID));
            }
            // game was already running, meaning the user already has a Group Presence, and
            // is already either hosting or a client of another host.
            else
            {
                NavigationController.SwitchRoomFromInvite(
                    message.Data.DestinationApiName, messageLobbySessionId, false, false);
            }
        }

        private void OnInvitationsSent(Message<Oculus.Platform.Models.LaunchInvitePanelFlowResult> message)
        {
            Debug.Log("-------INVITED USERS LIST-------");
            Debug.Log("Size: " + message.Data.InvitedUsers.Count);
            foreach (var user in message.Data.InvitedUsers)
            {
                Debug.Log("Username: " + user.DisplayName);
                Debug.Log("User ID:  " + user.ID);
            }

            Debug.Log("--------------------------------");
        }

        private void LogError(string message, Oculus.Platform.Models.Error error)
        {
            Debug.LogError(message);
            Debug.LogError("ERROR MESSAGE:   " + error.Message);
            Debug.LogError("ERROR CODE:      " + error.Code);
            Debug.LogError("ERROR HTTP CODE: " + error.HttpCode);
        }

        private NetworkSession InstantiateSession()
        {
            return Instantiate(m_sessionPrefab);
        }
    }
}