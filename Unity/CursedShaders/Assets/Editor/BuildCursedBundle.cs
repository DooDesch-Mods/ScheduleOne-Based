using System;
using System.IO;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;

// Batch build of the one AssetBundle "cursedlooks" with the five cursed-look shaders.
//
//   Unity.exe -batchmode -nographics -quit -projectPath <this project> -executeMethod BuildCursedBundle.Build -logFile <log>
//
// Writes AssetBundlesOut/cursedlooks, copies it to <Based>/Assets/Bundles/cursedlooks (embedded by Based.csproj),
// logs the asset names and exits 0 only when every shader compiled and is in the bundle.
public static class BuildCursedBundle
{
    private const string BundleName = "cursedlooks";

    private static readonly string[] ShaderPaths =
    {
        "Assets/Shaders/CursedBreathe.shader",
        "Assets/Shaders/CursedEyes.shader",
        "Assets/Shaders/CursedFalseWindow.shader",
        "Assets/Shaders/CursedCorner.shader",
        "Assets/Shaders/CursedFleshNoise.shader",
    };

    private static readonly string[] ShaderNames =
    {
        "Based/Cursed/Breathe",
        "Based/Cursed/Eyes",
        "Based/Cursed/FalseWindow",
        "Based/Cursed/Corner",
        "Based/Cursed/FleshNoise",
    };

    public static void Build()
    {
        try
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            bool ok = true;
            for (int i = 0; i < ShaderPaths.Length; i++)
            {
                AssetDatabase.ImportAsset(ShaderPaths[i], ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPaths[i]);
                if (shader == null)
                {
                    Debug.LogError("CURSED_FAIL: shader not imported: " + ShaderPaths[i]);
                    ok = false;
                    continue;
                }
                if (shader.name != ShaderNames[i])
                {
                    Debug.LogError("CURSED_FAIL: " + ShaderPaths[i] + " is named '" + shader.name + "', expected '" + ShaderNames[i] + "'");
                    ok = false;
                }
                foreach (ShaderMessage message in ShaderUtil.GetShaderMessages(shader))
                {
                    string line = "CURSED_SHADER_MESSAGE " + shader.name + " " + message.severity + ": " + message.message
                        + " (" + message.file + ":" + message.line + ")";
                    if (message.severity == ShaderCompilerMessageSeverity.Error)
                    {
                        Debug.LogError(line);
                        ok = false;
                    }
                    else Debug.LogWarning(line);
                }
                Debug.Log("CURSED_SHADER " + shader.name + " supported=" + shader.isSupported + " path=" + ShaderPaths[i]);
            }
            if (!ok) { Fail(2); return; }

            string projectDir = Directory.GetCurrentDirectory();
            string outDir = Path.Combine(projectDir, "AssetBundlesOut");
            Directory.CreateDirectory(outDir);

            var build = new AssetBundleBuild { assetBundleName = BundleName, assetNames = ShaderPaths };
            var manifest = BuildPipeline.BuildAssetBundles(outDir, new[] { build }, BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows64);
            string bundlePath = Path.Combine(outDir, BundleName);
            if (manifest == null || !File.Exists(bundlePath))
            {
                Debug.LogError("CURSED_FAIL: BuildAssetBundles produced no bundle at " + bundlePath);
                Fail(3);
                return;
            }

            // Read the bundle back, so the log shows what a player's game will find in it.
            var bundle = AssetBundle.LoadFromFile(bundlePath);
            if (bundle == null)
            {
                Debug.LogError("CURSED_FAIL: the built bundle does not load: " + bundlePath);
                Fail(4);
                return;
            }
            string[] assetNames = bundle.GetAllAssetNames();
            Shader[] shaders = bundle.LoadAllAssets<Shader>();
            foreach (string assetName in assetNames) Debug.Log("CURSED_BUNDLE_ASSET " + assetName);
            var bundledNames = new System.Collections.Generic.List<string>();
            foreach (Shader shader in shaders)
            {
                bundledNames.Add(shader.name);
                Debug.Log("CURSED_BUNDLE_SHADER " + shader.name);
            }
            bundle.Unload(true);

            foreach (string name in ShaderNames)
            {
                bool found = bundledNames.Contains(name);
                if (!found)
                {
                    Debug.LogError("CURSED_FAIL: shader missing from the bundle: " + name);
                    ok = false;
                }
            }
            if (!ok) { Fail(5); return; }

            // The mod repo is two levels above this project (<Based>/Unity/CursedShaders).
            string destDir = Path.GetFullPath(Path.Combine(projectDir, "..", "..", "Assets", "Bundles"));
            Directory.CreateDirectory(destDir);
            string dest = Path.Combine(destDir, BundleName);
            File.Copy(bundlePath, dest, true);
            Debug.Log("CURSED_BUNDLE_OK size=" + new FileInfo(dest).Length + " shaders=" + bundledNames.Count + " assets=" + assetNames.Length + " copied=" + dest);
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            Debug.LogError("CURSED_EXCEPTION: " + e);
            Fail(6);
        }
    }

    private static void Fail(int code)
    {
        if (Application.isBatchMode) EditorApplication.Exit(code);
    }
}
