// Edgegap settings, edited on Assets/Edgegap/Resources/EdgegapSettings.asset.
// EdgegapBootstrap reads them at startup, so the game's scenes don't need any change.
// Based on the Edgegap NGO skill templates (edgegap-ngo), adapted for Ultimate Glove Ball.
using UnityEngine;

[CreateAssetMenu(fileName = "EdgegapSettings", menuName = "Edgegap/Settings")]
public class EdgegapSettings : ScriptableObject
{
    public const string ResourcePath = "EdgegapSettings";

    [Header("Dedicated Server")]
    [Tooltip("UDP port the server listens on when ARBITRIUM_PORT_GAMEPORT_INTERNAL is not set (local runs). "
        + "On Edgegap the app version's internal port is used.")]
    public ushort ListenPort = 7777;

    [Tooltip("Stop the Edgegap deployment if nobody connects within this time.")]
    public float FirstPlayerTimeoutSeconds = 120f;

    [Tooltip("Stop the Edgegap deployment once all players have been gone for this long.")]
    public float EmptyServerTimeoutSeconds = 30f;

    [Header("Edgegap Matchmaker")]
    [Tooltip("Matchmaker API URL from the Edgegap dashboard.")]
    public string MatchmakerUrl = "";

    [Tooltip("Matchmaker Auth Token from the Edgegap dashboard. Safe to ship in clients: it grants no Edgegap account access.")]
    public string MatchmakerAuthToken = "";

    [Tooltip("Matchmaker profile for Quick Match (several players matched together).")]
    public string QuickMatchProfile = "quick";

    [Tooltip("Matchmaker profile for Host Match (a server for one player, friends join by invite).")]
    public string PrivateMatchProfile = "private";

    [Tooltip("Port name on the Edgegap app version.")]
    public string PortName = "gameport";

    [Tooltip("Ping Edgegap beacons and send the results in tickets. Needs a `latencies` rule in the profile.")]
    public bool UseLatencyBeacons = false;
}
