using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace Codetective.VisualChecks
{
    public static class VisualCheckBuild
    {
        // Called by Tools/VisualChecks/run_player.py. Do not change project-wide defines.
        public static void BuildLinux()
        {
            const BuildTarget target = BuildTarget.StandaloneLinux64;
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, target))
                throw new InvalidOperationException("Install Linux Build Support for this editor.");
            string output = Environment.GetEnvironmentVariable("CODETECTIVE_BUILD_PATH");
            if (string.IsNullOrWhiteSpace(output) || !Path.IsPathRooted(output))
                throw new InvalidOperationException("CODETECTIVE_BUILD_PATH must be an absolute file path.");

            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                target = target,
                scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
                locationPathName = output,
                options = BuildOptions.Development,
                extraScriptingDefines = new[] { "CODETECTIVE_VISUAL_CHECKS" }
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException($"Visual check build failed with {report.summary.totalErrors} errors.");
        }
    }
}
