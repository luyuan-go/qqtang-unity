using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Qqtang.UnityClient.Editor
{
    public static class HeadlessBuilder
    {
        private const string MainScene = "Assets/Scenes/Main.unity";
        private const string PipelineAssetPath = "Assets/Settings/QqtangURP.asset";
        private const string RendererAssetPath = "Assets/Settings/QqtangURP_Renderer.asset";

        public static void BuildWindows64()
        {
            EnsureUniversalRenderPipeline();
            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            string outputDir = Path.Combine(repoRoot, "local-runtime", "build");
            Directory.CreateDirectory(outputDir);
            string exePath = Path.Combine(outputDir, "QqtangDaoistClient.exe");

            PlayerSettings.companyName = "LinghuStudio";
            PlayerSettings.productName = "QqtangDaoistClient";
            PlayerSettings.defaultIsNativeResolution = false;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;

            var options = new BuildPlayerOptions
            {
                scenes = new[] { MainScene },
                locationPathName = exePath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            Debug.Log($"[HeadlessBuilder] Result={summary.result} Errors={summary.totalErrors} Warnings={summary.totalWarnings} Output={exePath} Size={summary.totalSize}");
            if (summary.result != BuildResult.Succeeded)
            {
                EditorApplication.Exit(1);
                return;
            }
            EditorApplication.Exit(0);
        }

        /// <summary>
        /// Unity 7 has no Built-In Render Pipeline: without a pipeline asset the player renders nothing, not even
        /// the UI ("No Render Pipeline Asset is assigned, so cameras render nothing"). The forward Universal Renderer
        /// draws the runtime SpriteRenderers / UGUI with the built-in unlit Sprites-Default / UI-Default materials,
        /// exactly as the built-in pipeline did. Idempotent: creates the assets once, then only re-assigns them.
        /// </summary>
        public static void EnsureUniversalRenderPipeline()
        {
            if (GraphicsSettings.defaultRenderPipeline is UniversalRenderPipelineAsset) return;
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelineAssetPath);
            if (pipeline == null)
            {
                if (!AssetDatabase.IsValidFolder("Assets/Settings")) AssetDatabase.CreateFolder("Assets", "Settings");
                var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, RendererAssetPath);
                pipeline = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(pipeline, PipelineAssetPath);
            }
            GraphicsSettings.defaultRenderPipeline = pipeline;
            AssetDatabase.SaveAssets();
            Debug.Log($"[HeadlessBuilder] Render pipeline set to {PipelineAssetPath}");
        }
    }
}
