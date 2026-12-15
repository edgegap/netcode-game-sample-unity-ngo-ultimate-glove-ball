// Copyright (c) Meta Platforms, Inc. and affiliates.
// Use of the material below is subject to the terms of the MIT License
// https://github.com/oculus-samples/Unity-UltimateGloveBall/tree/main/Assets/UltimateGloveBall/LICENSE
// Modified by Edgegap: the server is a dedicated server, not a player. It loads the arena and owns the session;
// players only spawn as clients. Host migration callbacks are removed. See CHANGES.md.

using System;
using System.Collections;
using Meta.Multiplayer.Core;
using Meta.XR.Samples;
using UltimateGloveBall.Arena.Services;
using Unity.Netcode;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UltimateGloveBall.App
{
    /// <summary>
    /// Handles the callbacks from the NetworkLayer.
    /// Setup the state of the application based on the connection state of the network layer.
    /// Handles Server start, Client Connection and Lobby Connection.
    /// </summary>
    [MetaCodeSample("UltimateGloveBall")]
    public class NetworkStateHandler
    {
        private MonoBehaviour m_coroutineRunner;
        private NetworkLayer m_networkLayer;
        private NavigationController m_navigationController;
        private VoipController m_voip;
        private LocalPlayerState m_localPlayerState;
        private PlayerPresenceHandler m_playerPresenceHandler;
        private Func<NetworkSession> m_createSessionFunc;
        private NetworkSession m_session;

        /// <summary>Server only: the Photon Voice room every player of this server joins.</summary>
        public string VoiceRoomName { get; set; } = "ugb-local";

        private bool IsSpectator => m_localPlayerState.IsSpectator;

        public NetworkStateHandler(
            MonoBehaviour coroutineRunner,
            NetworkLayer networkLayer,
            NavigationController navigationController,
            VoipController voip,
            LocalPlayerState localPlayerState,
            PlayerPresenceHandler playerPresenceHandler,
            Func<NetworkSession> createSessionFunc)
        {
            m_coroutineRunner = coroutineRunner;
            m_networkLayer = networkLayer;
            m_navigationController = navigationController;
            m_voip = voip;
            m_localPlayerState = localPlayerState;
            m_playerPresenceHandler = playerPresenceHandler;
            m_createSessionFunc = createSessionFunc;

            m_networkLayer.OnClientConnectedCallback += OnClientConnected;
            m_networkLayer.StartLobbyCallback += OnLobbyStarted;
            m_networkLayer.StartServerCallback += OnServerStarted;
            m_networkLayer.StartClientCallback += OnClientStarted;
            m_networkLayer.OnConnectionFailedCallback += OnConnectionFailed;

            // Functions
            m_networkLayer.GetOnClientConnectingPayloadFunc = GetClientConnectingPayload;
        }

        public void Dispose()
        {
            m_networkLayer.OnClientConnectedCallback -= OnClientConnected;
            m_networkLayer.StartLobbyCallback -= OnLobbyStarted;
            m_networkLayer.StartServerCallback -= OnServerStarted;
            m_networkLayer.StartClientCallback -= OnClientStarted;
            m_networkLayer.OnConnectionFailedCallback -= OnConnectionFailed;
        }

        private Coroutine StartCoroutine(IEnumerator routine)
        {
            return m_coroutineRunner.StartCoroutine(routine);
        }

        private void StartVoip(Transform transform)
        {
            m_voip.StartVoip(transform);
        }

        private void SpawnSession()
        {
            m_session = m_createSessionFunc.Invoke();
            m_session.SetPhotonVoiceRoom(VoiceRoomName);
            m_session.GetComponent<NetworkObject>().Spawn();
        }

        #region Network Layer Callbacks
        private void OnClientConnected(ulong clientId)
        {
            var networkManager = NetworkManager.Singleton;
            if (networkManager.IsServer)
            {
                _ = StartCoroutine(SendSessionToClient());
                return;
            }

            // Our own connection: spawn our player and tell friends where we are.
            _ = StartCoroutine(
                m_playerPresenceHandler.GenerateNewGroupPresence(PlayerPresenceHandler.ARENA_DESTINATION, m_networkLayer.CurrentRoom));

            _ = StartCoroutine(RequestSpawn());

            IEnumerator SendSessionToClient()
            {
                yield return new WaitUntil(() => m_session != null);
                m_session.UpdatePhotonVoiceRoomToClient(clientId);
            }

            IEnumerator RequestSpawn()
            {
                // The arena scene and its spawning manager arrive through NGO scene sync.
                yield return new WaitUntil(() => SpawningManagerBase.Instance != null && SpawningManagerBase.Instance.IsSpawned);
                m_session = Object.FindFirstObjectByType<NetworkSession>();
                SpawningManagerBase.Instance.RequestSpawnServerRpc(
                    clientId, m_localPlayerState.PlayerUid, IsSpectator, Vector3.zero);
            }
        }

        private void OnLobbyStarted()
        {
            Debug.Log("OnLobbyStarted");

            m_navigationController.LoadMainMenu();
        }

        private void OnServerStarted()
        {
            Debug.Log("OnServerStarted");

            m_navigationController.LoadArena();

            _ = StartCoroutine(Impl());

            IEnumerator Impl()
            {
                yield return new WaitUntil(() => m_navigationController.IsSceneLoaded());

                SpawnSession();
                Debug.Log("Arena loaded, server ready for players.");
            }
        }

        private void OnClientStarted()
        {
            var player = NetworkManager.Singleton.SpawnManager.GetLocalPlayerObject();
            StartVoip(player.transform);
        }

        private void OnConnectionFailed(int failureCode)
        {
            m_navigationController.GoToMainMenu((ArenaApprovalController.ConnectionStatus)failureCode);
        }

        private string GetClientConnectingPayload()
        {
            return JsonUtility.ToJson(new ArenaApprovalController.ConnectionPayload()
            {
                IsPlayer = !IsSpectator,
            });
        }
        #endregion // Network Layer Callbacks
    }
}
