using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// Batch build of the AssetBundle "secretdlooks": the Secret D models (Mr. Vance, his corner, the dug cellar) with their
// textures, the merged material table and the baked poses of Vance's clips.
//
//   Unity.exe -batchmode -nographics -quit -projectPath <this project> -executeMethod BuildSecretDBundle.Build -logFile <log>
//
// Inputs: Assets/SecretD/<group>/*.fbx and *.png (exported from Blender, see <Based>/Art/SecretD/EXPORT-RULES.md) and
// <Based>/Art/SecretD/<group>/materials.json. Writes AssetBundlesOut/secretdlooks and copies it to
// <Based>/Assets/Bundles/secretdlooks. Log lines start with SECRETD_; the exit code is 0 only when the bundle holds
// every FBX and loads back.
public static class BuildSecretDBundle
{
    private const string BundleName = "secretdlooks";
    private const string Root = "Assets/SecretD";
    private const float BakeFps = 30f;

    public static void Build()
    {
        try
        {
            string projectDir = Directory.GetCurrentDirectory();
            string artDir = Path.GetFullPath(Path.Combine(projectDir, "..", "..", "Art", "SecretD"));
            MergeMaterialTables(artDir);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var assets = new List<string>();
            foreach (string path in AssetDatabase.FindAssets("", new[] { Root }).Select(AssetDatabase.GUIDToAssetPath).Distinct())
            {
                if (AssetDatabase.IsValidFolder(path)) continue;
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".fbx" || ext == ".png" || ext == ".json" || ext == ".bytes" || ext == ".wav" || ext == ".ogg") assets.Add(path);
            }
            // Sounds (Assets/SecretD/audio/*.wav|.ogg) go in by file name: the scare "cellar_scare", the bone cracks
            // "vance_crack_<n>".
            Debug.Log("SECRETD_AUDIO " + assets.Count(p => p.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase))
                + " sound file(s): " + string.Join(", ", assets.Where(p => p.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)).Select(Path.GetFileName)));
            int fbx = assets.Count(p => p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase));
            if (fbx == 0)
            {
                Debug.LogError("SECRETD_FAIL: no FBX under " + Root);
                Fail(2);
                return;
            }

            foreach (string model in assets.Where(p => p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                string baked = BakeClips(model);
                if (baked != null) assets.Add(baked);
            }
            assets = assets.Distinct().ToList();

            string outDir = Path.Combine(projectDir, "AssetBundlesOut");
            Directory.CreateDirectory(outDir);
            var build = new AssetBundleBuild { assetBundleName = BundleName, assetNames = assets.ToArray() };
            var manifest = BuildPipeline.BuildAssetBundles(outDir, new[] { build }, BuildAssetBundleOptions.ChunkBasedCompression,
                BuildTarget.StandaloneWindows64);
            string bundlePath = Path.Combine(outDir, BundleName);
            if (manifest == null || !File.Exists(bundlePath))
            {
                Debug.LogError("SECRETD_FAIL: BuildAssetBundles produced no bundle at " + bundlePath);
                Fail(3);
                return;
            }

            var bundle = AssetBundle.LoadFromFile(bundlePath);
            if (bundle == null)
            {
                Debug.LogError("SECRETD_FAIL: the built bundle does not load: " + bundlePath);
                Fail(4);
                return;
            }
            foreach (string name in bundle.GetAllAssetNames()) Debug.Log("SECRETD_BUNDLE_ASSET " + name);
            foreach (var tex in bundle.LoadAllAssets<Texture2D>())
                if (tex.name.StartsWith("vance_skin", StringComparison.Ordinal))
                    Debug.Log("SECRETD_TEXTURE " + tex.name + " " + tex.width + "x" + tex.height + " " + tex.format);
            int models = bundle.LoadAllAssets<GameObject>().Length;
            bundle.Unload(true);
            if (models < fbx)
            {
                Debug.LogError("SECRETD_FAIL: " + fbx + " FBX given, " + models + " models in the bundle");
                Fail(5);
                return;
            }

            string destDir = Path.GetFullPath(Path.Combine(projectDir, "..", "..", "Assets", "Bundles"));
            Directory.CreateDirectory(destDir);
            string dest = Path.Combine(destDir, BundleName);
            File.Copy(bundlePath, dest, true);
            Debug.Log("SECRETD_BUNDLE_OK size=" + new FileInfo(dest).Length + " assets=" + assets.Count + " models=" + models + " copied=" + dest);
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            Debug.LogError("SECRETD_EXCEPTION: " + e);
            Fail(6);
        }
    }

    // Every group's materials.json, merged into one table that the game reads as a TextAsset.
    private static void MergeMaterialTables(string artDir)
    {
        var parts = new List<string>();
        if (Directory.Exists(artDir))
            foreach (string file in Directory.GetFiles(artDir, "materials.json", SearchOption.AllDirectories).OrderBy(f => f))
            {
                string text = File.ReadAllText(file).Trim();
                if (text.Length < 2 || text[0] != '{' || text[text.Length - 1] != '}')
                {
                    Debug.LogError("SECRETD_FAIL: " + file + " is not a JSON object; skipped");
                    continue;
                }
                string body = text.Substring(1, text.Length - 2).Trim();
                if (body.Length > 0) parts.Add(body);
                Debug.Log("SECRETD_MATERIALS " + file);
            }
        else Debug.LogWarning("SECRETD_WARN: no art folder at " + artDir + "; the material table stays empty");
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, "secretd_materials.json"), "{\n" + string.Join(",\n", parts) + "\n}\n", new UTF8Encoding(false));
    }

    // Samples every clip of a skinned model at 30 fps into bone rotation deltas in the model's root space, measured from
    // the bind pose: delta = animatedRootRotation * inverse(restRootRotation). The game applies them to Vance's live
    // skeleton against that skeleton's own bind pose, so the two rigs' local bone axes do not have to agree. The hips
    // also carry a position delta in root space.
    //
    // File: "SDP1", int clipCount; per clip: string name, float fps, int frameCount, int boneCount, boneCount strings,
    // then per frame: 3 floats hips position delta, boneCount x 4 floats (x, y, z, w).
    private static string BakeClips(string modelPath)
    {
        var clips = AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<AnimationClip>()
            .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal)).ToList();
        if (clips.Count == 0) return null;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        var model = UnityEngine.Object.Instantiate(prefab);
        try
        {
            var skin = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).OrderByDescending(s => s.bones.Length).FirstOrDefault();
            if (skin == null || skin.sharedMesh == null)
            {
                Debug.LogError("SECRETD_FAIL: " + modelPath + " has clips but no skinned mesh; clips not baked");
                return null;
            }
            var root = model.transform;
            var bones = skin.bones;
            var bind = skin.sharedMesh.bindposes;
            var rendererToRoot = root.worldToLocalMatrix * skin.transform.localToWorldMatrix;
            var restRot = new Quaternion[bones.Length];
            var restPos = new Vector3[bones.Length];
            int hips = -1;
            for (int i = 0; i < bones.Length; i++)
            {
                var rest = rendererToRoot * bind[i].inverse;
                restRot[i] = rest.rotation;
                restPos[i] = rest.GetColumn(3);
                if (bones[i] != null && bones[i].name.EndsWith("Hips", StringComparison.Ordinal)) hips = i;
            }
            if (hips < 0) Debug.LogWarning("SECRETD_WARN: " + modelPath + " has no Hips bone; clips carry no position");

            string outPath = Path.ChangeExtension(modelPath, null) + "_poses.bytes";
            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                w.Write(Encoding.ASCII.GetBytes("SDP1"));
                w.Write(clips.Count);
                foreach (var clip in clips)
                {
                    int frames = Mathf.Max(1, Mathf.RoundToInt(clip.length * BakeFps) + 1);
                    w.Write(CleanClipName(clip.name));
                    w.Write(BakeFps);
                    w.Write(frames);
                    w.Write(bones.Length);
                    foreach (var bone in bones) w.Write(bone != null ? bone.name : "");
                    for (int f = 0; f < frames; f++)
                    {
                        clip.SampleAnimation(model, Mathf.Min(f / BakeFps, clip.length));
                        var hipsDelta = hips >= 0 ? root.InverseTransformPoint(bones[hips].position) - restPos[hips] : Vector3.zero;
                        w.Write(hipsDelta.x); w.Write(hipsDelta.y); w.Write(hipsDelta.z);
                        for (int i = 0; i < bones.Length; i++)
                        {
                            var q = bones[i] != null ? (Quaternion.Inverse(root.rotation) * bones[i].rotation) * Quaternion.Inverse(restRot[i]) : Quaternion.identity;
                            w.Write(q.x); w.Write(q.y); w.Write(q.z); w.Write(q.w);
                        }
                    }
                    Debug.Log("SECRETD_CLIP " + modelPath + " '" + CleanClipName(clip.name) + "' " + clip.length.ToString("0.00") + " s, " + frames + " frames, " + bones.Length + " bones");
                }
                w.Flush();
                File.WriteAllBytes(outPath, stream.ToArray());
            }
            AssetDatabase.ImportAsset(outPath, ImportAssetOptions.ForceSynchronousImport);
            return outPath;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(model);
        }
    }

    // Blender writes actions as "<Armature>|<action>".
    private static string CleanClipName(string name)
    {
        int bar = name.LastIndexOf('|');
        return bar >= 0 ? name.Substring(bar + 1) : name;
    }

    private static void Fail(int code)
    {
        if (Application.isBatchMode) EditorApplication.Exit(code);
    }
}

// Import settings for everything under Assets/SecretD: readable meshes (the scare bakes Vance's skinned mesh, and the game
// rebinds his bind poses), generic rigs with their clips, normal maps typed as such.
public sealed class SecretDImport : AssetPostprocessor
{
    // A new number reimports every asset this postprocessor touches.
    public override uint GetVersion() => 5;

    private void OnPreprocessModel()
    {
        if (!assetPath.StartsWith("Assets/SecretD/", StringComparison.Ordinal)) return;
        var importer = (ModelImporter)assetImporter;
        importer.isReadable = true;
        importer.globalScale = 1f;
        importer.useFileScale = true;
        importer.importCameras = false;
        importer.importLights = false;
        // The rent mouth opens, bites and chews by blend shapes.
        importer.importBlendShapes = assetPath.Contains("/mouth/");
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
        bool rigged = assetPath.Contains("/vance/");
        importer.animationType = rigged ? ModelImporterAnimationType.Generic : ModelImporterAnimationType.None;
        importer.importAnimation = rigged;
        importer.optimizeGameObjects = false;
    }

    private void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith("Assets/SecretD/", StringComparison.Ordinal)) return;
        var importer = (TextureImporter)assetImporter;
        bool normal = assetPath.EndsWith("_normal.png", StringComparison.OrdinalIgnoreCase);
        importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        importer.sRGBTexture = !normal;
        importer.mipmapEnabled = true;
        importer.isReadable = false;
        // The bundle is embedded in Based.dll: crunched DXT keeps it small. Small props get 512, Mr. Vance's skin (seen
        // a hand's breadth away in the scare) 2048, the rest 1024. His skin's normal map stays uncrunched at 2048:
        // crunch smears the sculpted pores, veins and sockets into a smooth face.
        bool skinNormal = normal && assetPath.EndsWith("/vance_skin_normal.png", StringComparison.OrdinalIgnoreCase);
        importer.textureCompression = TextureImporterCompression.Compressed;
        importer.crunchedCompression = !skinNormal;
        importer.compressionQuality = 60;
        // The cellar's earth and floor are seen from a hand's breadth on the stair: at 1024 px a 1.5 m tile gave 1.5 mm
        // per texel and blurred into blobs, and crunch rippled their normal maps.
        bool dug = assetPath.Contains("/cellar/cellar_earth_") || assetPath.Contains("/cellar/cellar_floor_");
        if (dug && normal) importer.crunchedCompression = false;
        importer.maxTextureSize = assetPath.Contains("/corner/") ? 512
            : assetPath.Contains("/vance/") && (!normal || skinNormal) ? 2048
            : dug ? 2048
            : assetPath.Contains("/mouth/mouth_skin_") || assetPath.Contains("/mouth/mouth_wet_") || assetPath.Contains("/mouth/mouth_tooth_") ? 2048
            : 1024;
        importer.alphaIsTransparency = false;
        // The tally's scratches are alpha-tested cutouts a few millimetres wide: plain mips average them away at room
        // distance, and crunch blurs the alpha edge. Coverage is kept per mip level and the texture stays uncrunched.
        if (assetPath.EndsWith("/cellar_tally_albedo.png", StringComparison.OrdinalIgnoreCase))
        {
            importer.mipMapsPreserveCoverage = true;
            importer.alphaTestReferenceValue = .5f;
            importer.crunchedCompression = false;
        }
    }
}
