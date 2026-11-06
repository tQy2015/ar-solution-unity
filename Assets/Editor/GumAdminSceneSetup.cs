using ARSolution;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ARSolutionEditor
{
    /// <summary>
    /// Test1022_gum sceneに管理ビューアー用コンポーネントと初期モデル一覧を冪等に設定する。
    /// 実行: AR Solution > Setup Administrator Viewer for Current Scene
    /// </summary>
    public static class GumAdminSceneSetup
    {
        [MenuItem("AR Solution/Setup Administrator Viewer for Current Scene")]
        public static void SetupCurrentScene()
        {
            var spawner = Object.FindObjectOfType<ObjectDetectionSpawner>();
            if (spawner == null)
            {
                EditorUtility.DisplayDialog("AR Solution", "ObjectDetectionSpawner が現在のシーンにありません。", "OK");
                return;
            }

            var cube = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/TargetCube.prefab");
            var bear = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/TeddyBear/Bear.fbx");
            var dummySphere = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Dummy/DummySphere.prefab");
            var dummyCapsule = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Dummy/DummyCapsule.prefab");
            var dummyCylinder = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Dummy/DummyCylinder.prefab");
            if (cube == null || bear == null || dummySphere == null || dummyCapsule == null || dummyCylinder == null)
            {
                EditorUtility.DisplayDialog("AR Solution", "モデルアセットを読み込めません（TargetCube / Bear.fbx / Dummy*）。", "OK");
                return;
            }

            Undo.RecordObject(spawner, "Configure administrator viewer models");
            spawner.ConfigureModelDefinitions(new[]
            {
                new ObjectDetectionSpawner.ModelDefinition
                {
                    id = "target-cube",
                    label = "Target Cube",
                    prefab = cube,
                    defaultOffset = Vector3.zero
                },
                new ObjectDetectionSpawner.ModelDefinition
                {
                    id = "bear",
                    label = "Bear",
                    prefab = bear,
                    defaultOffset = Vector3.zero,
                    defaultScale = Vector3.one * 2f
                },
                new ObjectDetectionSpawner.ModelDefinition
                {
                    id = "dummy-sphere",
                    label = "Dummy Sphere",
                    prefab = dummySphere,
                    defaultOffset = Vector3.zero
                },
                new ObjectDetectionSpawner.ModelDefinition
                {
                    id = "dummy-capsule",
                    label = "Dummy Capsule",
                    prefab = dummyCapsule,
                    defaultOffset = Vector3.zero
                },
                new ObjectDetectionSpawner.ModelDefinition
                {
                    id = "dummy-cylinder",
                    label = "Dummy Cylinder",
                    prefab = dummyCylinder,
                    defaultOffset = Vector3.zero
                }
            }, "target-cube");

            if (spawner.GetComponent<AdminViewerController>() == null)
                Undo.AddComponent<AdminViewerController>(spawner.gameObject);

            EditorUtility.SetDirty(spawner);
            EditorSceneManager.MarkSceneDirty(spawner.gameObject.scene);
            EditorSceneManager.SaveScene(spawner.gameObject.scene);
            Debug.Log("[GumAdminSceneSetup] 管理者ビューアーを設定・保存しました。");
        }
    }
}
