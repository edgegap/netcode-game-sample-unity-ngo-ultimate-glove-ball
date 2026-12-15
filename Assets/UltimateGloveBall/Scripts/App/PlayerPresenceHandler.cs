// Copyright (c) Meta Platforms, Inc. and affiliates.
// Use of the material below is subject to the terms of the MIT License
// https://github.com/oculus-samples/Unity-UltimateGloveBall/tree/main/Assets/UltimateGloveBall/LICENSE

using System.Collections;
using System.Collections.Generic;
using Meta.Multiplayer.Core;
using Meta.XR.Samples;
using Oculus.Platform;
using UnityEngine;

namespace UltimateGloveBall.App
{
    /// <summary>
    /// Handles the current user presence.
    /// Loads and keeps track of the Destinations through the RichPresence API and extract the deeplink message.
    /// Generate and exposes the current group presence state.
    /// </summary>
    [MetaCodeSample("UltimateGloveBall")]
    public class PlayerPresenceHandler
    {
        // Edgegap: one Arena destination. The server's location comes from the players, not from a Photon region.
        public const string ARENA_DESTINATION = "Arena";

        private bool m_destinationReceived;
        private readonly Dictionary<string, string> m_destinationsAPIToDisplayName = new();

        public GroupPresenceState GroupPresenceState { get; private set; }

        public IEnumerator Init()
        {
            var getDest = RichPresence.GetDestinations();
            if (getDest != null)
            {
                _ = getDest.OnComplete(OnGetDestinations);
                yield return new WaitUntil(() => m_destinationReceived);
            }
        }

        public IEnumerator GenerateNewGroupPresence(string dest, string roomName = null)
        {
            GroupPresenceState ??= new GroupPresenceState();
            var lobbyId = string.Empty;
            var joinable = false;
            if (dest != "MainMenu")
            {
                lobbyId = roomName ?? $"Arena-{LocalPlayerState.Instance.Username}-{(uint)(Random.value * uint.MaxValue)}";
                joinable = true;
            }
            return GroupPresenceState.Set(
                dest,
                lobbyId,
                string.Empty,
                joinable
            );
        }

        public string GetDestinationDisplayName(string destinationAPI)
        {
            if (!m_destinationsAPIToDisplayName.TryGetValue(destinationAPI, out var displayName))
            {
                displayName = destinationAPI;
            }

            return displayName;
        }

        private void OnGetDestinations(Message<Oculus.Platform.Models.DestinationList> message)
        {
            if (message.IsError)
            {
                LogError("Could not get the list of destinations!", message.GetError());
            }
            else
            {
                foreach (var destination in message.Data)
                {
                    var apiName = destination.ApiName;
                    m_destinationsAPIToDisplayName[apiName] = destination.DisplayName;
                }
            }
            m_destinationReceived = true;
        }

        private void LogError(string message, Oculus.Platform.Models.Error error)
        {
            Debug.LogError($"{message}" +
                           $"ERROR MESSAGE:   {error.Message}" +
                           $"ERROR CODE:      {error.Code}" +
                           $"ERROR HTTP CODE: {error.HttpCode}");
        }
    }
}