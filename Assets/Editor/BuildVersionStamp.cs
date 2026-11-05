using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ARSolutionEditor
{
    /// <summary>
    /// ビルドのたびに (1) アプリ名をビルド日付入りの一意な名前へ差し替え、
    /// (2) バージョン/ビルド日時を `Assets/Resources/BuildInfo.txt` へ書き出す。
    /// 画面右下のバージョン表示（<see cref="ARSolution.AdminViewerController"/>）はこのファイルを読む。
    /// すべてのiOSビルド経路（Build Settingsダイアログ・各種`BuildIos`メニュー）で自動実行される
    /// （IPreprocessBuildWithReportは`BuildPipeline.BuildPlayer`呼び出し全般で発火するため）。
    /// </summary>
    public class BuildVersionStamp : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.iOS) return;

            var buildTime = DateTime.Now;
            PlayerSettings.productName = $"ARS-{buildTime:yyyyMMdd}";

            var buildInfoPath = Path.Combine(Application.dataPath, "Resources", "BuildInfo.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(buildInfoPath)!);
            File.WriteAllText(buildInfoPath, $"v{PlayerSettings.bundleVersion} / {buildTime:yyyy-MM-dd HH:mm}");
            AssetDatabase.ImportAsset("Assets/Resources/BuildInfo.txt");

            Debug.Log($"[BuildVersionStamp] productName={PlayerSettings.productName}, " +
                      $"bundleVersion={PlayerSettings.bundleVersion}, buildTime={buildTime:yyyy-MM-dd HH:mm}");
        }
    }
}
