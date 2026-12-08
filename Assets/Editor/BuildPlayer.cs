using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Rts.Ui.EditorTools
{
    /// <summary>
    /// Windows 64-bit player build into Build/Windows (batch: -executeMethod Rts.Ui.EditorTools.BuildPlayer.Windows).
    /// Run Tools/package_recoil_release.py first: the build carries StreamingAssets/Recoil as is.
    /// </summary>
    internal static class BuildPlayer
    {
        [MenuItem("RTS/Build Windows Player")]
        internal static void Windows()
        {
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string folder = Path.Combine(project, "Build", "Windows");
            if (!File.Exists(Path.Combine(Application.streamingAssetsPath, "Recoil", "spring-headless.exe")))
                Debug.LogWarning("BUILD StreamingAssets/Recoil is missing: run Tools/package_recoil_release.py first.");
            ReferenceRuntimeShaders();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            var options = new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = Path.Combine(folder, PlayerSettings.productName + ".exe"),
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            Debug.Log($"BUILD {summary.result} {summary.totalSize / 1e6:0} MB in {summary.totalTime.TotalSeconds:0} s, " +
                      $"{summary.totalErrors} errors -> {options.locationPathName}");
            if (Application.isBatchMode) EditorApplication.Exit(summary.result == BuildResult.Succeeded ? 0 : 1);
        }

        // Code makes materials from Shader.Find("Universal Render Pipeline/Lit" | "/Unlit"). Shaders no material
        // references are stripped from players, so Shader.Find returns null there. These materials in Resources
        // keep both shaders and the variants the code uses (instancing, alpha clip) in every build.
        private const string ShaderFolder = "Assets/Resources/BuildShaders";

        private static void ReferenceRuntimeShaders()
        {
            if (!AssetDatabase.IsValidFolder(ShaderFolder)) AssetDatabase.CreateFolder("Assets/Resources", "BuildShaders");
            Reference("Lit", "Universal Render Pipeline/Lit", false);
            Reference("Lit alpha clip", "Universal Render Pipeline/Lit", true);
            Reference("Unlit", "Universal Render Pipeline/Unlit", false);
            AssetDatabase.SaveAssets();
        }

        private static void Reference(string name, string shaderName, bool alphaClip)
        {
            string path = $"{ShaderFolder}/{name}.mat";
            if (AssetDatabase.LoadAssetAtPath<Material>(path) != null) return;
            var shader = Shader.Find(shaderName);
            if (shader == null) { Debug.LogError($"BUILD shader {shaderName} not found"); return; }
            var material = new Material(shader) { enableInstancing = true };
            if (alphaClip)
            {
                material.SetFloat("_AlphaClip", 1);
                material.EnableKeyword("_ALPHATEST_ON");
            }
            AssetDatabase.CreateAsset(material, path);
        }
    }
}
