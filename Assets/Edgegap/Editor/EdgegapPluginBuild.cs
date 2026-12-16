// Command-line entry point for the Edgegap plugin's "Build server" button (Tools > Edgegap Server Hosting).
// Same output: a Linux Dedicated Server build in Builds/EdgegapServer/ServerBuild, which the plugin's Dockerfile copies.
// Usage (project closed in the Editor):
//   <Unity> -batchmode -projectPath <project> -executeMethod EdgegapPluginBuild.BuildServer -logFile build-server.log
#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class EdgegapPluginBuild
{
    public static void BuildServer()
    {
        // EdgegapBuildUtils is internal to the plugin assembly.
        Type utils = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("Edgegap.EdgegapBuildUtils"))
            .FirstOrDefault(t => t != null);
        if (utils == null)
        {
            Debug.LogError("EdgegapPluginBuild | Edgegap plugin (com.edgegap.unity-servers-plugin) not installed.");
            EditorApplication.Exit(1);
            return;
        }

        BuildReport report;
        try
        {
            report = (BuildReport)utils.GetMethod("BuildServer").Invoke(null, new object[] { "EdgegapServer" });
        }
        finally
        {
            EdgegapServerBuildXR.Restore(); // batchmode exits before the editor update that would restore XR
        }
        Debug.Log($"EdgegapPluginBuild | {report.summary.result}: {report.summary.outputPath}");
        EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
    }

    // Windows desktop client for local tests without a headset (XR stays on: with no headset it runs flat).
    // Run: Builds\WindowsClient\UltimateGloveBall.exe -edgegapConnect 127.0.0.1:7777
    public static void BuildWindowsClient()
    {
        EditorUserBuildSettings.standaloneBuildSubtarget = StandaloneBuildSubtarget.Player;
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64);
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
            target = BuildTarget.StandaloneWindows64,
            subtarget = (int)StandaloneBuildSubtarget.Player,
            locationPathName = "Builds/WindowsClient/UltimateGloveBall.exe",
        });
        Debug.Log($"EdgegapPluginBuild | Client {report.summary.result}: {report.summary.outputPath}");
        EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
    }
}
#endif
