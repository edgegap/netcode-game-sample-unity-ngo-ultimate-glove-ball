// Edgegap dedicated server lifecycle. Requires com.edgegap.unity-sdk 3.5.5+.
// On the server build only: reads the variables Edgegap and the matchmaker inject, logs the player count, and
// stops its own deployment when the arena is over (empty servers cost money). UGBApplication starts the NGO server.
// Based on the Edgegap NGO skill templates (edgegap-ngo), adapted for Ultimate Glove Ball.
using System;
using System.Collections;
using Edgegap;
using Edgegap.Matchmaking;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Networking;

[DisallowMultipleComponent]
public class EdgegapServerLifecycle : MonoBehaviour
{
    [Tooltip("Port name on the Edgegap app version.")]
    public string PortName = "gameport";

    [Tooltip("Stop the deployment if nobody connects within this time (matched players gave up).")]
    public float FirstPlayerTimeoutSeconds = 120f;

    [Tooltip("Stop the deployment once all players have been gone for this long.")]
    public float EmptyServerTimeoutSeconds = 30f;

    public DeploymentEnvironmentDTO DeploymentEnv { get; private set; }
    public MatchEnvironmentDTO<GameTicketAttributes> MatchEnv { get; private set; }

    /// <summary>Edgegap deployment ID (request ID), or null outside Edgegap.</summary>
    public static string RequestId => Environment.GetEnvironmentVariable("ARBITRIUM_REQUEST_ID");

    /// <summary>Number of players the matchmaker put in this match (0 when not started by a matchmaker).</summary>
    public int ExpectedPlayers => MatchEnv?.TicketIds?.Count ?? 0;

    private SafeHttpRequest request;
    private float startedAt;
    private float emptySince = -1f;
    private bool anyPlayerJoined;
    private bool stopping;
    private bool onEdgegap;
    private int lastPlayerCount;

    private void Start()
    {
        // Headless server: don't render or tick faster than needed.
        Application.targetFrameRate = 60;

        IDictionary env = Environment.GetEnvironmentVariables();

        // Check before parsing: SDK 3.5.5's DeploymentEnvironmentDTO throws a NullReferenceException
        // when ARBITRIUM_PORTS_MAPPING is missing, which is the case outside Edgegap (local runs).
        if (string.IsNullOrEmpty(env["ARBITRIUM_REQUEST_ID"] as string))
        {
            Debug.LogWarning("Edgegap Server | Not running on Edgegap, self-stop disabled.");
            return;
        }

        onEdgegap = true;
        DeploymentEnv = new DeploymentEnvironmentDTO(env);
        MatchEnv = new MatchEnvironmentDTO<GameTicketAttributes>(env);
        request = new SafeHttpRequest(this);
        startedAt = Time.realtimeSinceStartup;

        Debug.Log(
            $"Edgegap Server | Deployment '{DeploymentEnv.RequestID}' started for match "
                + $"'{MatchEnv.MatchId ?? "n/a"}', profile '{MatchEnv.MatchProfile ?? "n/a"}', "
                + $"{ExpectedPlayers} matched player(s)."
        );
    }

    private void Update()
    {
        if (!IsServerRunning())
            return;

        int players = ConnectedPlayerCount();
        if (players != lastPlayerCount)
        {
            Debug.Log($"Edgegap Server | {players} player(s) connected.");
            lastPlayerCount = players;
        }

        if (!onEdgegap || stopping)
            return;

        float now = Time.realtimeSinceStartup;

        if (players > 0)
        {
            anyPlayerJoined = true;
            emptySince = -1f;
            return;
        }

        if (!anyPlayerJoined)
        {
            if (now - startedAt > FirstPlayerTimeoutSeconds)
                SelfStop("no player connected in time");
            return;
        }

        if (emptySince < 0f)
            emptySince = now;
        else if (now - emptySince > EmptyServerTimeoutSeconds)
            SelfStop("all players left");
    }

    /// <summary>Call this from game code when the match ends (e.g. after showing results).</summary>
    public void SelfStop(string reason)
    {
        if (stopping)
            return;
        stopping = true;

        Debug.Log($"Edgegap Server | Stopping deployment: {reason}.");

        if (DeploymentEnv == null
            || string.IsNullOrEmpty(DeploymentEnv.SelfStopURL)
            || string.IsNullOrEmpty(DeploymentEnv.SelfStopToken))
        {
            Debug.LogError("Edgegap Server | Self-stop URL or token missing, quitting process instead.");
            Application.Quit();
            return;
        }

        // Edgegap's self-stop endpoint for this deployment. URL and one-time key are injected by Edgegap
        // into this server container and parsed by the SDK; they never leave Edgegap's infrastructure.
        request.Delete(
            DeploymentEnv.SelfStopURL,
            DeploymentEnv.SelfStopToken,
            (string response, UnityWebRequest req) => Debug.Log("Edgegap Server | Self-stop requested."),
            (string error, UnityWebRequest req) =>
            {
                Debug.LogError($"Edgegap Server | Self-stop failed, quitting process.\n{error}");
                Application.Quit();
            },
            new RetryParameters { MaxAttempts = 10, RemainingAttempts = 10 }
        );
    }

    // On a dedicated server ConnectedClientsIds holds only remote players and spectators.
    private bool IsServerRunning() => NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer;

    private int ConnectedPlayerCount() => NetworkManager.Singleton.ConnectedClientsIds.Count;
}
