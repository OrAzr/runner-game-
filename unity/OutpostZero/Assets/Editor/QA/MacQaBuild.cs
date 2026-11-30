#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace OutpostZero.EditorTools
{
    /// <summary>
    /// Batchmode entry that builds a StandaloneOSX (Mono) player for local screenshot QA on a Mac.
    /// Invoked as OutpostZero.EditorTools.MacQaBuild.Build. Never builds iOS. Driven by tools/qa/run_mac_qa.sh.
    /// </summary>
    public static class MacQaBuild
    {
        public static void Build()
        {
            try
            {
                AssetDatabase.Refresh();
                OutpostSceneBuilder.BuildScene();
                LinuxQaBuild.IncludeRuntimeShaders();

                var location = Arg("-qaBuildPath");
                if (string.IsNullOrEmpty(location)) location = "build/Mac/OutpostZero.app";
                location = Path.GetFullPath(location);
                if (Directory.Exists(location)) Directory.Delete(location, true);
                Directory.CreateDirectory(Path.GetDirectoryName(location));

                PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
                PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
                PlayerSettings.defaultIsNativeResolution = false;
                PlayerSettings.defaultScreenWidth = 585;
                PlayerSettings.defaultScreenHeight = 1266;
                PlayerSettings.resizableWindow = true;
                PlayerSettings.runInBackground = true;
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);

                var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
                if (scenes.Length == 0) throw new Exception("No enabled scenes after OutpostSceneBuilder.BuildScene.");

                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = location,
                    target = BuildTarget.StandaloneOSX,
                    targetGroup = BuildTargetGroup.Standalone,
                    options = BuildOptions.None
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new Exception("Mac player build failed: " + report.summary.result);
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }
    }
}
#endif
