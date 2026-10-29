using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.iOS.Xcode;

namespace ARSolutionEditor
{
    /// <summary>
    /// Unity 2022.3 が出力する PluginBase の公開ヘッダーには、同一 framework 内の
    /// ヘッダーをダブルクォートで include している箇所がある。新しいXcodeでは
    /// CLANG_WARN_QUOTED_INCLUDE_IN_FRAMEWORK_HEADER がエラーになるため、生成直後の
    /// Xcodeプロジェクトでこの警告を無効化する。
    /// </summary>
    public static class XcodeBuildSettingsPostprocessor
    {
        private const string QuotedIncludeWarning = "CLANG_WARN_QUOTED_INCLUDE_IN_FRAMEWORK_HEADER";
        private const string UserScriptSandboxing = "ENABLE_USER_SCRIPT_SANDBOXING";
        private const string ModuleVerifier = "ENABLE_MODULE_VERIFIER";

        [PostProcessBuild(999)]
        public static void DisableQuotedFrameworkIncludeWarning(BuildTarget buildTarget, string buildPath)
        {
            if (buildTarget != BuildTarget.iOS)
                return;

            var projectPath = PBXProject.GetPBXProjectPath(buildPath);
            var project = new PBXProject();
            project.ReadFromFile(projectPath);

            // UnityFrameworkで発生するが、main targetにも同じ設定を明示して
            // Xcode設定の継承に依存しないようにする。
            project.SetBuildProperty(project.GetUnityMainTargetGuid(), QuotedIncludeWarning, "NO");
            project.SetBuildProperty(project.GetUnityFrameworkTargetGuid(), QuotedIncludeWarning, "NO");
            project.SetBuildProperty(project.GetUnityMainTargetGuid(), UserScriptSandboxing, "NO");
            project.SetBuildProperty(project.GetUnityFrameworkTargetGuid(), UserScriptSandboxing, "NO");
            // Unity 2022.3の公開ヘッダー群はXcode 27の厳格なframework module
            // verifierに準拠しないため、通常のコンパイルとは別に走る検証を無効化する。
            project.SetBuildProperty(project.GetUnityFrameworkTargetGuid(), ModuleVerifier, "NO");

            // Unity 2022.3 の IL2CPP Run Script はXcode 27のUser Script Sandboxing下で
            // libhostfxr.dylibを読めないため、GameAssembly targetにも明示する。
            var gameAssemblyTargetGuid = project.TargetGuidByName("GameAssembly");
            if (!string.IsNullOrEmpty(gameAssemblyTargetGuid))
                project.SetBuildProperty(gameAssemblyTargetGuid, UserScriptSandboxing, "NO");
            project.WriteToFile(projectPath);
        }
    }
}
