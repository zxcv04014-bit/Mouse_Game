using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class BuildNgoSmokeClient
{
    [MenuItem("Tools/Mouse Game/Build NGO Test Client")]
    public static string Run()
    {
        string path = Path.GetFullPath("Builds/NgoSmoke/MouseGame.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
            locationPathName = path,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.Development
        });
        string result = report.summary.result + ": errors=" + report.summary.totalErrors + ", output=" + path;
        Debug.Log(result);
        return result;
    }
}
