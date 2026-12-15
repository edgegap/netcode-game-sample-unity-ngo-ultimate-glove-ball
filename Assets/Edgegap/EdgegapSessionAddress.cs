// Session IDs shared through Meta group presence (lobby session ID), so friends and invites reach the same server.
//   edgegap-<deployment id>-<port>   a server on Edgegap; <deployment id>.pr.edgegap.net resolves to its IP
//   direct-<ip>-<port>               a server at a fixed address (local tests), dots in the IP replaced by '_'
using System;
using System.Collections;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using UnityEngine;

public static class EdgegapSessionAddress
{
    private const string EDGEGAP_PREFIX = "edgegap-";
    private const string DIRECT_PREFIX = "direct-";

    public static string ForDeployment(string requestId, ushort port) => $"{EDGEGAP_PREFIX}{requestId}-{port}";

    public static string ForAddress(string ip, ushort port) => $"{DIRECT_PREFIX}{ip.Replace('.', '_')}-{port}";

    public static bool IsServerSession(string sessionId) =>
        !string.IsNullOrEmpty(sessionId) && (sessionId.StartsWith(EDGEGAP_PREFIX) || sessionId.StartsWith(DIRECT_PREFIX));

    /// <summary>Resolve a session ID to an IP and port. Calls onResolved(ip, port), or onResolved(null, 0) on failure.</summary>
    public static IEnumerator Resolve(string sessionId, Action<string, ushort> onResolved)
    {
        if (!IsServerSession(sessionId))
        {
            onResolved(null, 0);
            yield break;
        }

        int dash = sessionId.LastIndexOf('-');
        if (!ushort.TryParse(sessionId.Substring(dash + 1), out ushort port))
        {
            onResolved(null, 0);
            yield break;
        }

        if (sessionId.StartsWith(DIRECT_PREFIX))
        {
            string ip = sessionId.Substring(DIRECT_PREFIX.Length, dash - DIRECT_PREFIX.Length).Replace('_', '.');
            onResolved(ip, port);
            yield break;
        }

        // UnityTransport needs an IP address, not a host name.
        string requestId = sessionId.Substring(EDGEGAP_PREFIX.Length, dash - EDGEGAP_PREFIX.Length);
        string host = $"{requestId}.pr.edgegap.net";
        Task<IPAddress[]> lookup = Dns.GetHostAddressesAsync(host);
        yield return new WaitUntil(() => lookup.IsCompleted);

        IPAddress address = lookup.Status == TaskStatus.RanToCompletion
            ? lookup.Result.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
            : null;
        if (address == null)
        {
            Debug.LogWarning($"Edgegap | Could not resolve {host}: {lookup.Exception?.GetBaseException().Message}");
            onResolved(null, 0);
            yield break;
        }

        onResolved(address.ToString(), port);
    }
}
