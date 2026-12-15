// Adds the Edgegap components at startup, so the game's scenes and prefabs stay untouched.
// - Dedicated server build (Linux Dedicated Server / -batchmode): EdgegapServerLifecycle watches the NGO server
//   that UGBApplication starts, and stops the Edgegap deployment once the arena is empty.
// - Client build: EdgegapMatchmakingClient, called by the main menu's Quick Match and Host Match buttons.
//
// Command-line overrides (handy for scripted tests and for Edgegap's UNITY_COMMANDLINE_ARGS):
//   -edgegapListenPort <port>     server listen port when ARBITRIUM_PORT_GAMEPORT_INTERNAL is not set
//   -edgegapMatchmakerUrl <url>   -edgegapAuthToken <token>
//   -edgegapConnect <ip>:<port>   test: join that server from the menu on startup (UGBApplication)
//   -edgegapQuitAfter <seconds>   test: quit after this long
// Based on the Edgegap NGO skill templates (edgegap-ngo), adapted for Ultimate Glove Ball.
using System;
using UnityEngine;

public static class EdgegapBootstrap
{
    public static EdgegapSettings Settings { get; private set; }
    public static EdgegapServerLifecycle Server { get; private set; }
    public static EdgegapMatchmakingClient Matchmaker { get; private set; }

    public static bool IsServerBuild
    {
        get
        {
#if UNITY_SERVER
            return true;
#else
            return Application.isBatchMode && !Application.isEditor;
#endif
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Initialize()
    {
        Settings = Resources.Load<EdgegapSettings>(EdgegapSettings.ResourcePath);
        if (Settings == null)
        {
            Debug.LogWarning("Edgegap | No Resources/EdgegapSettings asset, using defaults.");
            Settings = ScriptableObject.CreateInstance<EdgegapSettings>();
        }
        else
        {
            // Work on a copy: command-line overrides must not change the asset in the Editor.
            Settings = UnityEngine.Object.Instantiate(Settings);
        }

        ApplyCommandLine(Settings);

        var go = new GameObject("Edgegap");
        UnityEngine.Object.DontDestroyOnLoad(go);

        if (float.TryParse(Arg("-edgegapQuitAfter"), out float quitAfter))
            go.AddComponent<EdgegapQuitTimer>().Seconds = quitAfter;

        if (IsServerBuild)
        {
            Server = go.AddComponent<EdgegapServerLifecycle>();
            Server.PortName = Settings.PortName;
            Server.FirstPlayerTimeoutSeconds = Settings.FirstPlayerTimeoutSeconds;
            Server.EmptyServerTimeoutSeconds = Settings.EmptyServerTimeoutSeconds;
            return;
        }

        Matchmaker = go.AddComponent<EdgegapMatchmakingClient>();
        Matchmaker.BaseUrl = Settings.MatchmakerUrl;
        Matchmaker.AuthToken = Settings.MatchmakerAuthToken;
        Matchmaker.PortName = Settings.PortName;
        Matchmaker.UseLatencyBeacons = Settings.UseLatencyBeacons;
    }

    /// <summary>Server listen port: the app version's internal port on Edgegap, else the settings or -edgegapListenPort.</summary>
    public static ushort ServerListenPort()
    {
        string internalPort = Environment.GetEnvironmentVariable(
            $"ARBITRIUM_PORT_{Settings.PortName.ToUpperInvariant()}_INTERNAL");
        return ushort.TryParse(internalPort, out ushort p) ? p : Settings.ListenPort;
    }

    private static void ApplyCommandLine(EdgegapSettings s)
    {
        if (ushort.TryParse(Arg("-edgegapListenPort"), out ushort listenPort)) s.ListenPort = listenPort;
        if (Arg("-edgegapMatchmakerUrl") is string url) s.MatchmakerUrl = url;
        if (Arg("-edgegapAuthToken") is string token) s.MatchmakerAuthToken = token;
    }

    public static bool HasFlag(string name) => Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0;

    public static string Arg(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
