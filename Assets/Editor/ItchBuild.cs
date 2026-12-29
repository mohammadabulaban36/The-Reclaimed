using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;

public static class ItchBuild
{
    [MenuItem("Build/Build itch.io ZIP")]
    public static void Build()
    {
        const string output = "Build/Itch";
        const string archive = "Build/The-Reclaimed-Web.zip";
        var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        var report = BuildPipeline.BuildPlayer(scenes, output, BuildTarget.WebGL, BuildOptions.None);
        if (report.summary.result != BuildResult.Succeeded)
            throw new Exception("Web build failed. Check the Unity Console.");

        using (var zip = new ZipArchive(File.Create(archive), ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(output + "/index.html", "index.html");
            foreach (var folder in new[] { "Build", "StreamingAssets" })
            {
                var path = Path.Combine(output, folder);
                if (!Directory.Exists(path)) continue;
                foreach (var file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                    zip.CreateEntryFromFile(file, file.Substring(output.Length + 1).Replace('\\', '/'));
            }
        }
        UnityEngine.Debug.Log("Created " + archive);
    }
}
