using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Bench.Editor
{
    /// <summary>배치 모드에서 측정을 돌리거나 측정용 플레이어를 빌드한다.</summary>
    public static class BenchEditor
    {
        public static void RunInEditor()
        {
            var path = Runner.Arg("-benchOut") ?? "bench-editor.json";
            File.WriteAllText(path, Runner.Arg("-mode") == "owner"
                ? Runner.RunOwnership(Runner.Warmup, Runner.Iterations)
                : Runner.Run(Runner.Sizes, Runner.Targets, Runner.Warmup, Runner.Iterations));
            Debug.Log($"[Bench] wrote {path}");
            EditorApplication.Exit(0);
        }

        public static void BuildPlayer()
        {
            const string scenePath = "Assets/Bench.unity";
            if (!File.Exists(scenePath))
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, scenePath);
            }

            var backend = Runner.Arg("-backend") == "mono" ? ScriptingImplementation.Mono2x : ScriptingImplementation.IL2CPP;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, backend);
            var output = Runner.Arg("-buildOut") ?? "Build/Bench.exe";
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scenePath },
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
            Debug.Log($"[Bench] build {report.summary.result} {backend} -> {output}");
            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
