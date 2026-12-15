// Edgegap matchmaking client (Group Up flow, solo group). Requires com.edgegap.unity-sdk 3.5.5+.
// Flow: FindMatch(profile) -> ticket -> SEARCHING -> MATCH_FOUND (server starting) -> HOST_ASSIGNED -> callback
// with the server's address. The game connects through its own NetworkLayer, so its connection payload,
// approval and spawning run as before.
// Based on the Edgegap NGO skill templates (edgegap-ngo), adapted for Ultimate Glove Ball.
using System;
using System.Collections.Generic;
using Edgegap;
using Edgegap.Matchmaking;
using UnityEngine;
using UnityEngine.Networking;

[DisallowMultipleComponent]
public class EdgegapMatchmakingClient : MonoBehaviour
{
    /// <summary>A server was assigned: public IP, external port, Edgegap deployment (request) ID.</summary>
    public struct Assignment
    {
        public string PublicIp;
        public ushort Port;
        public string RequestId;
    }

    [Header("Matchmaker (from the Edgegap dashboard)")]
    [Tooltip("Matchmaker API URL from the Edgegap dashboard (no trailing slash needed).")]
    public string BaseUrl;

    [Tooltip("Matchmaker Auth Token. Safe to ship in clients: it grants no Edgegap account access.")]
    public string AuthToken;

    [Tooltip("Port name defined on your Edgegap app version. Must match exactly.")]
    public string PortName = "gameport";

    [Tooltip("Ping Edgegap beacons and send results in tickets. Needs a `latencies` rule in the profile.")]
    public bool UseLatencyBeacons = false;

    [Header("Logging")]
    public bool LogGroupUpdates = true;
    public bool LogPollingUpdates = false;

    public GroupClient<GameGroupUpRequestDTO, GameTicketAttributes> MatchmakingClient { get; private set; }
    public string Status { get; private set; } = "Matchmaker not initialized.";
    public bool IsMatchmakerHealthy { get; private set; }
    public bool IsSearching { get; private set; }

    /// <summary>Ticket ID of the current match. Send it to the server on connect if you validate players.</summary>
    public string TicketId { get; private set; }

    private Action<Assignment> m_onAssigned;
    private Action<string> m_onFailed;

    private void Start()
    {
        if (string.IsNullOrWhiteSpace(BaseUrl) || string.IsNullOrWhiteSpace(AuthToken))
        {
            Status = "Set the matchmaker URL and Auth Token on Assets/Edgegap/Resources/EdgegapSettings.";
            Debug.LogError($"Edgegap MM | {Status}");
            return;
        }

        MatchmakingClient = new GroupClient<GameGroupUpRequestDTO, GameTicketAttributes>(
            this,
            BaseUrl.Trim().TrimEnd('/'), // SDK builds "{BaseUrl}/path"
            AuthToken.Trim(), // sent raw as the Authorization header, no "Bearer"
            3,
            1f,
            10,
            30f,
            LogGroupUpdates,
            LogPollingUpdates
        );

        Status = "Checking matchmaker...";
        MatchmakingClient.Initialize(OnMonitorUpdate, OnGroupUpdate);
    }

    private void OnApplicationQuit()
    {
        // Best effort: unmatched tickets also expire on their own.
        if (IsSearching)
            MatchmakingClient?.StopMatchmaking();
    }

    /// <summary>Ask the matchmaker for a server. Exactly one of the callbacks runs.</summary>
    public void FindMatch(string profile, Action<Assignment> onAssigned, Action<string> onFailed)
    {
        if (MatchmakingClient == null || !IsMatchmakerHealthy)
        {
            onFailed?.Invoke(Status);
            return;
        }

        if (IsSearching)
        {
            onFailed?.Invoke("Already searching for a match.");
            return;
        }

        IsSearching = true;
        m_onAssigned = onAssigned;
        m_onFailed = onFailed;

        if (!UseLatencyBeacons)
        {
            CreateTicket(profile, null);
            return;
        }

        Status = "Measuring latency...";
        MatchmakingClient.Beacons(
            (BeaconsResponseDTO beacons) =>
                MatchmakingClient.MeasureBeaconsRoundTripTime(beacons.Beacons, b => CreateTicket(profile, b)),
            (string error, UnityWebRequest request) => Fail("Couldn't retrieve latency beacons.")
        );
    }

    public void CancelMatchmaking()
    {
        if (MatchmakingClient == null || !IsSearching)
            return;

        Status = "Cancelling...";
        MatchmakingClient.StopMatchmaking(() =>
        {
            GroupUpResponseDTO current = MatchmakingClient.Group.Current;
            if (current?.GroupID != null)
            {
                // DELETE was rejected (409) because a match was already found. The SDK stopped
                // polling, so resume to receive the assignment instead of stranding the player.
                Status = "Match already found, joining...";
                MatchmakingClient.ResumeMatchmaking(current, abandon: true);
                return;
            }

            Fail("Matchmaking cancelled.");
        });
    }

    private void CreateTicket(string profile, Dictionary<string, float> beacons)
    {
        if (beacons != null)
        {
            // 0 ms means "unmeasured" (ping failed), not "closest": drop those values.
            var measured = new Dictionary<string, float>();
            foreach (var kv in beacons)
                if (kv.Value > 0f)
                    measured[kv.Key] = kv.Value;
            beacons = measured.Count > 0 ? measured : null;
        }

        Status = "Searching for a match...";

        // abandon: true is required: the SDK's Observable starts with an empty (non-null) group,
        // so the first CreateGroup without it fails with "conflict, abandon and restart".
        MatchmakingClient.CreateGroup(new GameGroupUpRequestDTO(profile, beacons, isReady: true), abandon: true);
    }

    private void OnMonitorUpdate(Observable<MonitorResponseDTO> monitor, ObservableActionType action, string message)
    {
        if (action == ObservableActionType.Update && message == "healthy")
        {
            IsMatchmakerHealthy = true;
            Status = "Ready to matchmake.";
        }
        else if (action == ObservableActionType.Update || action == ObservableActionType.Error)
        {
            IsMatchmakerHealthy = false;
            Status = "Matchmaker unavailable.";
            if (IsSearching)
                MatchmakingClient.StopMatchmaking(() => Fail(Status));
        }
    }

    private void OnGroupUpdate(Observable<GroupUpResponseDTO> group, ObservableActionType action, string message)
    {
        if (action == ObservableActionType.Error)
        {
            Fail("Matchmaking failed, try again.");
            return;
        }

        if (action != ObservableActionType.Update || !IsSearching)
            return;

        GroupUpResponseDTO current = group.Current;
        if (current?.GroupID == null)
            return;

        switch (current.Status)
        {
            case "SEARCHING":
                Status = "Searching for players...";
                break;
            case "TEAM_FOUND":
                Status = "Team found...";
                break;
            case "MATCH_FOUND":
                Status = "Match found, starting server...";
                break;
            case "HOST_ASSIGNED":
                // Read the assignment now: the SDK clears the group 30 s later.
                TicketId = current.TicketID;
                OnAssigned(current.Assignment);
                break;
            case "CANCELLED":
                Fail("No match found in time, try again.");
                break;
        }
    }

    private void OnAssigned(DeploymentDTO assignment)
    {
        if (assignment?.Ports == null || !assignment.Ports.TryGetValue(PortName, out PortMappingDTO port)
            || !ushort.TryParse(port.External, out ushort externalPort))
        {
            Debug.LogError($"Edgegap MM | Assignment has no usable port named '{PortName}'. "
                + $"Check the port name on the app version.\n{assignment}");
            Fail("The server has no game port.");
            return;
        }

        // Deployment URLs always have the form {request id}.pr.edgegap.net.
        string requestId = assignment.Fqdn?.Split('.')[0];

        IsSearching = false;
        Status = "Joining server...";
        Debug.Log($"Edgegap MM | Server assigned: {assignment.Fqdn} ({assignment.PublicIP}) port {externalPort}.");

        var onAssigned = m_onAssigned;
        m_onAssigned = null;
        m_onFailed = null;
        onAssigned?.Invoke(new Assignment { PublicIp = assignment.PublicIP, Port = externalPort, RequestId = requestId });
    }

    private void Fail(string reason)
    {
        IsSearching = false;
        Status = reason;
        Debug.LogWarning($"Edgegap MM | {reason}");

        var onFailed = m_onFailed;
        m_onAssigned = null;
        m_onFailed = null;
        onFailed?.Invoke(reason);
    }
}
