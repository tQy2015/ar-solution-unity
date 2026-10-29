using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ARSolutionEditor
{
    /// <summary>現在開いているUnity sceneを別名の新しい版として複製し、Build Settingsへ追加する。</summary>
    public static class SceneVersionDuplicator
    {
        [MenuItem("AR Solution/Create New Scene Version...")]
        public static void CreateNewSceneVersion()
        {
            var currentScene = EditorSceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(currentScene.path))
            {
                EditorUtility.DisplayDialog("AR Solution", "まず現在のシーンを保存してください。", "OK");
                return;
            }

            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var defaultName = $"{System.IO.Path.GetFileNameWithoutExtension(currentScene.path)}_v{System.DateTime.Now:yyyyMMdd_HHmm}";
            var destination = EditorUtility.SaveFilePanelInProject(
                "新しいシーン版を作成", defaultName, "unity", "保存先と別名を指定してください。", "Assets/Scene");
            if (string.IsNullOrEmpty(destination)) return;
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(destination) != null)
            {
                EditorUtility.DisplayDialog("AR Solution", "同名のシーンが既にあります。別名を指定してください。", "OK");
                return;
            }
            if (!AssetDatabase.CopyAsset(currentScene.path, destination))
            {
                EditorUtility.DisplayDialog("AR Solution", "シーン複製に失敗しました。", "OK");
                return;
            }

            var scenes = new System.Collections.Generic.List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            scenes.Add(new EditorBuildSettingsScene(destination, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
            EditorSceneManager.OpenScene(destination);
            Debug.Log($"[SceneVersionDuplicator] {destination} を新しいシーン版として作成しました。");
        }
    }
}
