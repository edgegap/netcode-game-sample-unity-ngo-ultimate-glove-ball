// Copyright (c) Meta Platforms, Inc. and affiliates.
// Modified by Edgegap: the fallback-host election is removed, a dedicated server has no host to replace.

using Unity.Netcode;
using UnityEngine;

namespace Meta.Multiplayer.Core
{
    /// <summary>
    /// Keeps the state of the current network session, sharing the state from the server to the clients
    /// Handles the voice room name.
    /// </summary>
    public class NetworkSession : NetworkBehaviour
    {
        public static string PhotonVoiceRoom { get; private set; } = "";

        public override void OnDestroy()
        {
            PhotonVoiceRoom = "";
            base.OnDestroy();
        }

        #region PhotonVoiceRoom
        public void SetPhotonVoiceRoom(string voiceRoomName)
        {
            PhotonVoiceRoom = voiceRoomName;
        }

        public void UpdatePhotonVoiceRoomToClient(ulong clientId)
        {
            var clientRpcParams = new ClientRpcParams
            {
                Send = new ClientRpcSendParams
                {
                    TargetClientIds = new ulong[] { clientId }
                }
            };
            SetPhotonVoiceRoomClientRpc(PhotonVoiceRoom, clientRpcParams);
        }

        [ClientRpc]
        private void SetPhotonVoiceRoomClientRpc(string photonVoiceRoom, ClientRpcParams clientRpcParams)
        {
            Debug.Log("PHOTON VOICE ROOM TO JOIN: " + photonVoiceRoom);
            PhotonVoiceRoom = photonVoiceRoom;
        }
        #endregion
    }
}
