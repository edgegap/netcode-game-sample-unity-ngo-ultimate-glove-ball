// Copyright (c) Meta Platforms, Inc. and affiliates.
// Modified by Edgegap: Unity Transport to an authoritative dedicated server instead of Photon Realtime
// with a player host. Host migration is removed: the match lives on the server. See CHANGES.md.

using System;
using System.Collections;
using Meta.Utilities;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace Meta.Multiplayer.Core
{
    /// <summary>
    /// Handles network connection using the Unity Netcode API and Unity Transport.
    /// Clients connect to a dedicated server address; the server build starts NGO as a server.
    /// It handles the connection, connection retries and disconnection of the user.
    /// Register to the callbacks to handle different events through the connection flow.
    /// </summary>
    [RequireComponent(typeof(UnityTransport))]
    public class NetworkLayer : MonoBehaviour
    {
        public enum ClientState
        {
            Disconnected,
            Disconnecting,
            StartingLobby,
            StartingClient,
            StartingServer,
            Connected,
            ConnectedToLobby,
        }

        // We register this function so that we can call it internally when we receive the message
        // in ReceiveServerToClientSetDisconnectReason_CustomMessage
        private static Action<int> s_onDisconnectReasonReceivedStatic;

        [SerializeField, AutoSet] private UnityTransport m_transport;

        [Tooltip("A dedicated server may still be booting when its address arrives, so the client retries.")]
        [SerializeField] private int m_connectAttempts = 10;
        [SerializeField] private float m_connectRetryDelaySeconds = 2f;

        public Action<ulong> OnClientConnectedCallback;
        public Action<ulong> OnClientDisconnectedCallback;
        public Action StartServerCallback;
        public Action StartLobbyCallback;
        public Action StartClientCallback;
        /// <summary>Called with a ConnectionStatus code when connecting fails or the server drops the client.</summary>
        public Action<int> OnConnectionFailedCallback;
        public Func<string> GetOnClientConnectingPayloadFunc;

        public ClientState CurrentClientState { get; private set; } = ClientState.Disconnected;

        /// <summary>Session ID of the server this client is on (shared through group presence), or null.</summary>
        public string CurrentRoom { get; private set; }

        private int m_failureCode = 0;
        private bool m_hasFailureCode = false;

        private void OnEnable()
        {
            DontDestroyOnLoad(this);
            // Assign the OnDisconnectReasonReceived to keep track of it when
            // ReceiveServerToClientSetDisconnectReason_CustomMessage is called
            s_onDisconnectReasonReceivedStatic = OnDisconnectReasonReceived;
        }

        private void Start()
        {
            NetworkManager.Singleton.OnClientConnectedCallback += OnClientConnected;
            NetworkManager.Singleton.OnClientDisconnectCallback += OnClientDisconnected;
        }

        /// <summary>Client entry point: stay in the menu, or join the server a group presence session ID points to.</summary>
        public void Init(Func<IEnumerator> joinSessionRoutine)
        {
            if (joinSessionRoutine == null)
            {
                _ = StartCoroutine(StartLobby());
            }
            else
            {
                _ = StartCoroutine(joinSessionRoutine());
            }
        }

        public void GoToLobby()
        {
            _ = StartCoroutine(StartLobby());
        }

        // The "lobby" is the main menu while not connected to any server. Matchmaking and invites happen from there.
        private IEnumerator StartLobby()
        {
            CurrentClientState = ClientState.StartingLobby;
            CurrentRoom = null;
            yield return new WaitUntil(() => !NetworkManager.Singleton.ShutdownInProgress);

            CurrentClientState = ClientState.ConnectedToLobby;

            StartLobbyCallback?.Invoke();

            Debug.Log("You are in the Lobby.");
        }

        /// <summary>Dedicated server: listen on all interfaces.</summary>
        public void StartServer(ushort port)
        {
            CurrentClientState = ClientState.StartingServer;
            m_transport.SetConnectionData("0.0.0.0", port, "0.0.0.0");

            if (!NetworkManager.Singleton.StartServer())
            {
                Debug.LogError("NetworkManager.StartServer failed.");
                CurrentClientState = ClientState.Disconnected;
                return;
            }

            CurrentClientState = ClientState.Connected;
            Debug.Log($"Server listening on 0.0.0.0:{port}.");
            StartServerCallback?.Invoke();
        }

        /// <summary>Client: connect to a dedicated server, retrying while it boots.</summary>
        public void ConnectToServer(string ipAddress, ushort port, string sessionId)
        {
            if (CurrentClientState is ClientState.StartingClient or ClientState.Connected)
            {
                Debug.LogWarning("Already connecting or connected, leaving the current server first.");
                Leave();
            }

            _ = StartCoroutine(StartClient(ipAddress, port, sessionId));
        }

        private IEnumerator StartClient(string ipAddress, ushort port, string sessionId)
        {
            CurrentClientState = ClientState.StartingClient;
            CurrentRoom = sessionId;
            m_hasFailureCode = false;

            var networkManager = NetworkManager.Singleton;
            yield return new WaitUntil(() => !networkManager.ShutdownInProgress);

            if (GetOnClientConnectingPayloadFunc != null)
            {
                var payload = GetOnClientConnectingPayloadFunc();
                networkManager.NetworkConfig.ConnectionData = System.Text.Encoding.UTF8.GetBytes(payload);
            }

            for (var attempt = 1; attempt <= m_connectAttempts; attempt++)
            {
                if (CurrentClientState != ClientState.StartingClient)
                    yield break;

                Debug.Log($"Connecting to {ipAddress}:{port} (attempt {attempt}/{m_connectAttempts}).");
                m_transport.SetConnectionData(ipAddress, port);
                if (!networkManager.StartClient())
                {
                    Debug.LogError("NetworkManager.StartClient failed.");
                    break;
                }

                networkManager.CustomMessagingManager.RegisterNamedMessageHandler(
                    nameof(ReceiveServerToClientSetDisconnectReason_CustomMessage),
                    ReceiveServerToClientSetDisconnectReason_CustomMessage);

                // Wait until we have our player object, or the connection attempt ended.
                yield return new WaitUntil(() => !networkManager.IsClient || HasLocalPlayerObject());

                if (HasLocalPlayerObject() && CurrentClientState == ClientState.StartingClient)
                {
                    CurrentClientState = ClientState.Connected;
                    StartClientCallback?.Invoke();
                    Debug.Log("You are a client.");
                    yield break;
                }

                // The server answered and refused us (full arena): don't retry.
                if (m_hasFailureCode)
                    break;

                yield return new WaitUntil(() => !networkManager.ShutdownInProgress);
                yield return new WaitForSeconds(m_connectRetryDelaySeconds);
            }

            if (CurrentClientState != ClientState.StartingClient)
                yield break;

            Debug.LogWarning($"Could not join the server at {ipAddress}:{port}.");
            CurrentClientState = ClientState.Disconnected;
            CurrentRoom = null;
            OnConnectionFailedCallback?.Invoke(m_hasFailureCode ? m_failureCode : 0);
        }

        private static bool HasLocalPlayerObject()
        {
            var nm = NetworkManager.Singleton;
            return nm.IsConnectedClient && nm.LocalClient != null && nm.SpawnManager != null &&
                   nm.SpawnManager.GetLocalPlayerObject() != null;
        }

        private void OnClientConnected(ulong clientId)
        {
            OnClientConnectedCallback?.Invoke(clientId);
        }

        private void OnClientDisconnected(ulong clientId)
        {
            var nm = NetworkManager.Singleton;
            if (nm.IsServer)
            {
                OnClientDisconnectedCallback?.Invoke(clientId);
                return;
            }

            // On a client this is our own disconnection. While connecting, StartClient retries.
            if (CurrentClientState == ClientState.Connected)
            {
                Debug.LogWarning("Disconnected from the server.");
                CurrentClientState = ClientState.Disconnected;
                CurrentRoom = null;
                OnConnectionFailedCallback?.Invoke(m_hasFailureCode ? m_failureCode : 0);
            }
        }

        public void Leave()
        {
            CurrentRoom = null;
            if (NetworkManager.Singleton.IsListening)
            {
                CurrentClientState = ClientState.Disconnecting;
                NetworkManager.Singleton.Shutdown();
                _ = StartCoroutine(WaitForShutdown());
            }
            else
            {
                CurrentClientState = ClientState.Disconnected;
            }
        }

        private IEnumerator WaitForShutdown()
        {
            yield return new WaitUntil(() => !NetworkManager.Singleton.ShutdownInProgress);
            if (CurrentClientState == ClientState.Disconnecting)
                CurrentClientState = ClientState.Disconnected;
        }

        private void OnDisconnectReasonReceived(int failureCode)
        {
            m_failureCode = failureCode;
            m_hasFailureCode = true;
        }

        public static void ReceiveServerToClientSetDisconnectReason_CustomMessage(ulong clientID, FastBufferReader reader)
        {
            reader.ReadValueSafe(out int status);
            s_onDisconnectReasonReceivedStatic(status);
        }
    }
}
