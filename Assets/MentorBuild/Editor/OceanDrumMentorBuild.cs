using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class OceanDrumMentorBuild
{
    public static void Run() => Debug.Log(Build());
    public static void RunThreeMic() => Debug.Log(Build("../Builds/OceanDrum_3Mic_Windows_Demo/OceanDrum3Mic.exe"));
    public static void RunSideView() => Debug.Log(Build("../Builds/OceanDrum_3Mic_SideView/OceanDrumSideView.exe", "Assets/Scenes/OceanDrumSideView.unity"));
    public static void RunSideViewMpu6050() => Debug.Log(Build("../Builds/OceanDrum_3Mic_SideView_MPU6050/OceanDrumSideView.exe", "Assets/Scenes/OceanDrumSideView.unity"));
    public static void RunSideViewMpu6050Com3() => Debug.Log(Build("../Builds/OceanDrum_3Mic_SideView_MPU6050_COM3/OceanDrumSideView.exe", "Assets/Scenes/OceanDrumSideViewCom3.unity"));
    public static void RunSideViewMouseCamera() => Debug.Log(Build("../Builds/OceanDrum_3Mic_SideView_MouseCamera/OceanDrumSideView.exe", "Assets/Scenes/OceanDrumSideViewCom3.unity"));
    public static void RunFloorProjection() => Debug.Log(Build("../Builds/OceanDrum_3Mic_FloorProjection/OceanDrumSideView.exe", "Assets/Scenes/OceanDrumFloorProjection.unity"));
    public static void RunWideFloorProjection() => Debug.Log(Build("../Builds/OceanDrum_3Mic_WideFloorProjection/OceanDrumSideView.exe", "Assets/Scenes/OceanDrumWideFloorProjection.unity"));
    public static void RunRoughWideFloorProjection() => Debug.Log(Build("../Builds/OceanDrum_Rough1217_WideProjection/OceanDrumSideView.exe", "Assets/Scenes/ResonanceRoughWideProjection.unity"));
    public static void RunProjectionMapping() => Debug.Log(Build("../Builds/OceanDrum_ProjectionMapping/OceanDrumSideView.exe", "Assets/Scenes/ResonanceMappedProjection.unity"));
    public static void RunFlightProjection() => Debug.Log(Build("../Builds/OceanDrum_FlightProjection/OceanDrumSideView.exe", "Assets/Scenes/ResonanceMappedProjection.unity"));
    public static void RunTunedProjection() => Debug.Log(Build("../Builds/OceanDrum_TunedProjection/OceanDrumSideView.exe", "Assets/Scenes/ResonanceMappedProjection.unity"));
    public static void RunTwoWallsProjection() => Debug.Log(Build("../Builds/OceanDrum_TwoWalls1217/OceanDrumSideView.exe", "Assets/Scenes/ResonanceMappedProjection.unity"));
    public static void RunFoamSkyTwoWalls() => Debug.Log(Build("../Builds/OceanDrum_FoamSky_TwoWalls/OceanDrumSideView.exe", "Assets/Scenes/ResonanceFoamSkyTwoWalls.unity"));
    public static void RunSideViewNoTilt() => Debug.Log(Build("../Builds/OceanDrum_3Mic_SideView_NoTilt/OceanDrumSideView.exe", "Assets/Scenes/OceanDrumSideViewNoTilt.unity"));
    public static string Build() => Build("../Builds/OceanDrum_4Mic_Windows_Demo/OceanDrum4Mic.exe");

    private static string Build(string target, string scene = "Assets/Scenes/OceanDrumHeightmapTest.unity")
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64))
            throw new InvalidOperationException("Windows x64 build support is unavailable.");
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        var previousMode = PlayerSettings.fullScreenMode;
        var previousBackground = PlayerSettings.runInBackground;
        try
        {
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.runInBackground = true;
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scene },
                locationPathName = target,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException($"Build {report.summary.result}, errors {report.summary.totalErrors}");
            return $"Succeeded: {report.summary.outputPath}; {report.summary.totalSize} bytes; {report.summary.totalErrors} errors";
        }
        finally
        {
            PlayerSettings.fullScreenMode = previousMode;
            PlayerSettings.runInBackground = previousBackground;
        }
    }
}

