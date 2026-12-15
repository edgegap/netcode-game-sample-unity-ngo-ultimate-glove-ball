// Copyright (c) Meta Platforms, Inc. and affiliates.
// Use of the material below is subject to the terms of the MIT License
// https://github.com/oculus-samples/Unity-UltimateGloveBall/tree/main/Assets/UltimateGloveBall/LICENSE
// Modified by Edgegap: Quick Match and Host Match ask the Edgegap Matchmaker for a dedicated server; joining a
// friend or an invite connects to the server named in their group presence. See CHANGES.md.

using System.Collections;
using Meta.Multiplayer.Core;
using Meta.XR.Samples;
using UltimateGloveBall.Arena.Services;
using UltimateGloveBall.MainMenu;
using UnityEngine;

namespace UltimateGloveBall.App
{
    /// <summary>
    /// Handles the navigation of the application.
    /// This will load the scenes and find a server or join the server of a friend.
    /// The group presence is updated with the server's session ID so that friends can follow.
    /// </summary>
    [MetaCodeSample("UltimateGloveBall")]
    public class NavigationController
    {
        private readonly SceneLoader m_sceneLoader = new();

        private MonoBehaviour m_coroutineRunner;
        private NetworkLayer m_networkLayer;
        private PlayerPresenceHandler m_playerPresenceHandler;
        private LocalPlayerState m_localPlayerState;

        public NavigationController(MonoBehaviour coroutineRunner, NetworkLayer networkLayer, LocalPlayerState localPlayerState, PlayerPresenceHandler playerPresenceHandler)
        {
            m_coroutineRunner = coroutineRunner;
            m_networkLayer = networkLayer;
            m_localPlayerState = localPlayerState;
            m_playerPresenceHandler = playerPresenceHandler;
        }

        public bool IsSceneLoaded()
        {
            return m_sceneLoader.SceneLoaded;
        }

        public void LoadMainMenu()
        {
            m_sceneLoader.LoadScene("MainMenu", false);
        }

        public void LoadArena()
        {
            m_sceneLoader.LoadScene("Arena");
        }

        public void GoToMainMenu(ArenaApprovalController.ConnectionStatus connectionStatus = ArenaApprovalController.ConnectionStatus.Success)
        {
            m_networkLayer.Leave();
            IEnumerator GoToLobbyAfterLeaving()
            {
                if (OVRScreenFade.instance.currentAlpha < 1)
                {
                    OVRScreenFade.instance.FadeOut();
                }

                yield return new WaitUntil(() => m_networkLayer.CurrentClientState == NetworkLayer.ClientState.Disconnected && OVRScreenFade.instance.currentAlpha >= 1);
                m_networkLayer.GoToLobby();
                yield return new WaitUntil(() => m_networkLayer.CurrentClientState == NetworkLayer.ClientState.ConnectedToLobby);
                yield return new WaitUntil(() => m_sceneLoader.SceneLoaded);
                if (OVRScreenFade.instance.currentAlpha >= 1)
                {
                    OVRScreenFade.instance.FadeIn();
                }

                yield return GenerateNewGroupPresence("MainMenu");

                ReturnToMenu(connectionStatus);
            }

            _ = StartCoroutine(GoToLobbyAfterLeaving());
        }

        /// <summary>Quick Match (isHosting false) or Host Match (isHosting true): get a server from the matchmaker.</summary>
        public void NavigateToMatch(bool isHosting)
        {
            var settings = EdgegapBootstrap.Settings;
            var profile = isHosting ? settings.PrivateMatchProfile : settings.QuickMatchProfile;
            Debug.Log($"Finding a {(isHosting ? "private" : "quick")} match (matchmaker profile '{profile}').");

            EdgegapBootstrap.Matchmaker.FindMatch(
                profile,
                assignment => _ = StartCoroutine(SwitchServer(
                    EdgegapSessionAddress.ForDeployment(assignment.RequestId, assignment.Port),
                    assignment.PublicIp, assignment.Port, false)),
                reason => ReturnToMenu(ArenaApprovalController.ConnectionStatus.NoMatchFound));
        }

        public void JoinMatch(string destinationAPI, string sessionId)
        {
            JoinSession(sessionId, false);
        }

        public void WatchMatch(string destinationAPI, string sessionId)
        {
            JoinSession(sessionId, true);
        }

        public void SwitchRoomFromInvite(string destination, string lobbySessionID, bool isHosting, bool isSpectator)
        {
            JoinSession(lobbySessionID, isSpectator);
        }

        /// <summary>Join the server a group presence session ID points to.</summary>
        public void JoinSession(string sessionId, bool isSpectator)
        {
            _ = StartCoroutine(JoinSessionRoutine(sessionId, isSpectator));
        }

        public IEnumerator JoinSessionRoutine(string sessionId, bool isSpectator)
        {
            string ip = null;
            ushort port = 0;
            yield return EdgegapSessionAddress.Resolve(sessionId, (resolvedIp, resolvedPort) =>
            {
                ip = resolvedIp;
                port = resolvedPort;
            });

            if (ip == null)
            {
                Debug.LogWarning($"Can't join session '{sessionId}': it doesn't point to a server that is running.");
                GoToMainMenu(ArenaApprovalController.ConnectionStatus.Undefined);
                yield break;
            }

            yield return SwitchServer(sessionId, ip, port, isSpectator);
        }

        private IEnumerator SwitchServer(string sessionId, string ip, ushort port, bool isSpectator)
        {
            Debug.Log($"Switching to server {sessionId} ({ip}:{port}) as {(isSpectator ? "spectator" : "player")}");
            OVRScreenFade.instance.FadeOut();
            yield return StartCoroutine(GenerateNewGroupPresence(PlayerPresenceHandler.ARENA_DESTINATION, sessionId));
            yield return StartCoroutine(new WaitUntil(() => OVRScreenFade.instance.currentAlpha >= 1));

            m_localPlayerState.IsSpectator = isSpectator;
            m_networkLayer.ConnectToServer(ip, port, sessionId);
        }

        private static void ReturnToMenu(ArenaApprovalController.ConnectionStatus connectionStatus)
        {
            var menuController = Object.FindFirstObjectByType<MainMenuController>();
            if (menuController)
            {
                menuController.OnReturnToMenu(connectionStatus);
            }
        }

        private IEnumerator GenerateNewGroupPresence(string destination, string lobbySessionId = null)
        {
            return m_playerPresenceHandler.GenerateNewGroupPresence(destination, lobbySessionId);
        }

        private Coroutine StartCoroutine(IEnumerator routine)
        {
            return m_coroutineRunner.StartCoroutine(routine);
        }
    }
}
