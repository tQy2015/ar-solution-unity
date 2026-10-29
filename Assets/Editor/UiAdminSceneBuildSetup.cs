using UnityEditor;
using UnityEngine;

namespace ARSolutionEditor
{
    /// <summary>
    /// 管理者モードUI検証用: Test1029_UI.unity をBuild Settingsの唯一のActive Sceneとして登録し、
    /// iOS向けXcodeプロジェクトをBuilds/iOS/1029へ上書き生成する。
    /// CLIから `-executeMethod ARSolutionEditor.UiAdminSceneBuildSetup.BuildIos` で実行する。
    /// </summary>
    public static class UiAdminSceneBuildSetup
    {
        private const string ScenePath = "Assets/Scene/Test1029_UI.unity";
        private const string BuildOutputPath = "Builds/iOS/1029";

        [MenuItem("AR Solution/Build Test1029_UI Scene for iOS (overwrite 1029)")]
        public static void BuildIos()
        {
            PlayerSettings.iOS.targetOSVersionString = "15.0";

            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };
            Debug.Log($"[UiAdminSceneBuildSetup] EditorBuildSettings.scenes を {ScenePath} のみに設定しました。" +
                      $" targetOSVersionString={PlayerSettings.iOS.targetOSVersionString}");

            var report = BuildPipeline.BuildPlayer(
                EditorBuildSettings.scenes,
                BuildOutputPath,
                BuildTarget.iOS,
                BuildOptions.None);

            Debug.Log($"[UiAdminSceneBuildSetup] Build result: {report.summary.result}, " +
                      $"totalErrors={report.summary.totalErrors}, outputPath={report.summary.outputPath}");
        }
    }
}
