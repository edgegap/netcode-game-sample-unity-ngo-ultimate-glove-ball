// Dedicated server builds run headless on Linux: no XR. OpenXR refuses Linux standalone builds, and the
// Standalone XR loaders (used by the Windows editor and PC builds over Link) are shared with Linux.
// So, for a Linux Dedicated Server build only, this removes the Standalone XR loaders before any other build
// step runs and puts them back once the build is over (success or failure). The project's XR settings on disk
// are unchanged afterwards. Works for the Edgegap plugin's Build button and EdgegapPluginBuild alike.
#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;

public class EdgegapServerBuildXR : IPreprocessBuildWithReport
{
    public int callbackOrder => -1000; // before OpenXR's validation (0)

    private static List<string> s_removedLoaders;

    public void OnPreprocessBuild(BuildReport report)
    {
        if (report.summary.platform != BuildTarget.StandaloneLinux64
            || EditorUserBuildSettings.standaloneBuildSubtarget != StandaloneBuildSubtarget.Server)
            return;

        var settings = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Standalone);
        var manager = settings != null ? settings.Manager : null;
        if (manager == null || manager.activeLoaders.Count == 0)
            return;

        s_removedLoaders = manager.activeLoaders.Select(l => l.GetType().FullName).ToList();
        foreach (var loader in s_removedLoaders)
            XRPackageMetadataStore.RemoveLoader(manager, loader, BuildTargetGroup.Standalone);
        Debug.Log($"Edgegap | Server build: XR loaders off for this build ({string.Join(", ", s_removedLoaders)}).");

        EditorApplication.update += RestoreWhenBuildEnds;
    }

    private static void RestoreWhenBuildEnds()
    {
        if (BuildPipeline.isBuildingPlayer)
            return;
        EditorApplication.update -= RestoreWhenBuildEnds;
        Restore();
    }

    // Also called by EdgegapPluginBuild, since a batchmode build exits before the next editor update.
    public static void Restore()
    {
        if (s_removedLoaders == null)
            return;

        var manager = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Standalone)?.Manager;
        if (manager != null)
        {
            foreach (var loader in s_removedLoaders)
                XRPackageMetadataStore.AssignLoader(manager, loader, BuildTargetGroup.Standalone);
            AssetDatabase.SaveAssets();
        }

        Debug.Log("Edgegap | Server build: XR loaders restored.");
        s_removedLoaders = null;
    }
}
#endif
