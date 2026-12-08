using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class BuildMdvrShader
{
    private const string EditorVersion = "6000.3.18f1";
    private const string UrpVersion = "17.3.0";
    private const string UrpPackagePath = "Packages/com.unity.render-pipelines.universal";
    private const string UberPostPath = "Shaders/PostProcessing/UberPost.shader";
    private const string ExpectedOriginal = "2e898fb3085347e8b9803564be89604f41ab7c30f64d909cafb42d94cf0fbfc4";
    private const string ExpectedLocalShader = "43428d1855b96915a28b81fb1bb171dce31ffdba612a0973de39f5caa53d3037";
    private const string ShaderName = "Hidden/MDVR/UberPostAlpha";
    private const string BundleName = "mdvr-uberpost-alpha.bundle";
    private const string Generated = "Assets/GeneratedMdvr";
    private const string ShaderAsset = Generated + "/UberPostAlpha.shader";
    private const BuildTarget Target = BuildTarget.StandaloneWindows64;

    [MenuItem("MDVR/Build local shader bundle")]
    public static void Build()
    {
        if (Application.platform != RuntimePlatform.WindowsEditor || Application.unityVersion != EditorVersion)
            throw new InvalidOperationException($"Open this project in Unity {EditorVersion} on Windows.");
        if (EditorUserBuildSettings.activeBuildTarget != Target)
            throw new InvalidOperationException("Select Windows 64-bit in File > Build Profiles and switch to it first.");

        var project = Directory.GetParent(Application.dataPath);
        var repo = project?.Parent?.FullName;
        if (repo == null || !File.Exists(Path.Combine(repo, "tools", "Profile.psd1")))
            throw new InvalidOperationException("Open the shader-builder folder from the MDVR source repository.");

        var userData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(userData))
            throw new InvalidOperationException("Windows could not locate Local AppData for the current user.");
        var destination = Path.Combine(userData, "MDVR", "shader", $"{EditorVersion}-urp{UrpVersion}", "win64");

        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        Debug.Log("MDVR shader build phase 1/3. Preparing and importing the local URP shader.");
        var source = DeriveLocalShader();
        Directory.CreateDirectory(Path.Combine(project.FullName, Generated));
        AssetDatabase.Refresh();
        ConfigurePipeline();
        File.WriteAllText(Path.Combine(project.FullName, ShaderAsset), source, new UTF8Encoding(false));
        AssetDatabase.ImportAsset(ShaderAsset, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderAsset);
        if (shader == null || shader.name != ShaderName || ShaderUtil.ShaderHasError(shader))
            throw new InvalidOperationException("The local shader failed to import. Check the Unity Console.");

        Directory.CreateDirectory(destination);
        var path = Path.Combine(destination, BundleName);
        var staging = Directory.CreateDirectory(Path.Combine(destination, "build-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            Debug.Log($"MDVR shader build phase 2/3 ({elapsed.Elapsed.TotalSeconds:F0}s elapsed). Compiling shader variants and building the Windows bundle.");
            var plan = new AssetBundleBuild { assetBundleName = BundleName, assetNames = new[] { ShaderAsset } };
            var manifest = BuildPipeline.BuildAssetBundles(staging, new[] { plan },
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode, Target);
            if (manifest == null) throw new InvalidOperationException("Unity could not build the shader AssetBundle. Check the first error in the Console.");

            var built = Path.Combine(staging, BundleName);
            Debug.Log($"MDVR shader build phase 3/3 ({elapsed.Elapsed.TotalSeconds:F0}s elapsed). Verifying the bundle and writing its SHA-256 receipt.");
            VerifyBundle(built);
            using (var stream = File.OpenRead(built)) File.WriteAllText(built + ".sha256", Hash(stream) + "\n");
            using (File.Open(Path.Combine(destination, "publish.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                PublishBundle(built, path);
        }
        finally
        {
            try { Directory.Delete(staging, true); }
            catch (Exception error) { Debug.LogWarning($"Could not remove temporary shader build at {staging}. {error.Message}"); }
        }
        Debug.Log($"MDVR shader bundle verified at {path}. Build took {elapsed.Elapsed.TotalSeconds:F0}s. Open INSTALL-MDVR.cmd after building the DLLs.");
    }

    private static void PublishBundle(string built, string path)
    {
        var receipt = path + ".sha256";
        var backup = File.Exists(receipt) ? built + ".previous-sha256" : null;
        // The installer rejects mismatched hashes if it reads between these two replacements.
        PublishFile(built + ".sha256", receipt, backup);
        try
        {
            PublishFile(built, path);
        }
        catch
        {
            if (backup == null) File.Delete(receipt);
            else File.Replace(backup, receipt, null);
            throw;
        }
    }

    private static void PublishFile(string source, string destination, string backup = null)
    {
        if (File.Exists(destination)) File.Replace(source, destination, backup);
        else File.Move(source, destination);
    }

    private static string DeriveLocalShader()
    {
        var package = PackageInfo.FindForAssetPath($"{UrpPackagePath}/{UberPostPath}");
        if (package == null)
            throw new InvalidOperationException($"Wait for Unity Package Manager to install URP {UrpVersion}. Check Package Manager if the import stopped.");
        if (package.version != UrpVersion)
            throw new InvalidOperationException($"This project resolved URP {package.version}. Restore shader-builder/Packages/manifest.json from the MDVR source so Unity installs {UrpVersion}.");

        // Read the original from the reader's Unity installation and keep the generated copy local.
        var originalPath = Path.Combine(package.resolvedPath, UberPostPath);
        if (!File.Exists(originalPath))
            throw new InvalidOperationException($"The installed URP package is missing {UberPostPath}. Check the package import in Unity.");
        var original = File.ReadAllText(originalPath).Replace("\r\n", "\n");
        VerifySource(original, ExpectedOriginal);
        var guard = new Regex(@"^([ \t]*)#if[ \t]+(?:_ENABLE_ALPHA_OUTPUT|defined[ \t]*\([ \t]*_ENABLE_ALPHA_OUTPUT[ \t]*\))[ \t]*$", RegexOptions.Multiline);
        if (guard.Matches(original).Count != 3)
            throw new InvalidOperationException("Unexpected number of alpha output guards in the installed URP shader.");
        var source = guard.Replace(original, "$1#if 1").Replace(
            "Hidden/Universal Render Pipeline/UberPost", ShaderName);
        VerifySource(source, ExpectedLocalShader);
        return source;
    }

    private static void ConfigurePipeline()
    {
        const string pipelineAsset = Generated + "/BuildPipeline.asset";
        var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(pipelineAsset);
        if (pipeline == null)
        {
            pipeline = UniversalRenderPipelineAsset.Create();
            AssetDatabase.CreateAsset(pipeline, pipelineAsset);
            pipeline.LoadBuiltinRendererData();
        }

        var settings = typeof(UniversalRenderPipelineAsset).Assembly.GetType(
            "UnityEngine.Rendering.Universal.UniversalRenderPipelineGlobalSettings", true);
        var ensure = settings.GetMethod("Ensure", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
            null, new[] { typeof(bool) }, null);
        if (ensure == null) throw new InvalidOperationException("URP Global Settings could not be initialized.");
        ensure.Invoke(null, new object[] { true });
        GraphicsSettings.defaultRenderPipeline = pipeline;
        QualitySettings.renderPipeline = pipeline;

        // This project has no game scenes. Retain the post-processing variants the game selects at runtime.
        var stripping = GraphicsSettings.GetRenderPipelineSettings<URPShaderStrippingSetting>();
        if (stripping == null) throw new InvalidOperationException("URP shader stripping settings are missing.");
        stripping.stripUnusedVariants = false;
        stripping.stripUnusedPostProcessingVariants = false;
        stripping.stripScreenCoordOverrideVariants = false;

        PlayerSettings.SetUseDefaultGraphicsAPIs(Target, false);
        PlayerSettings.SetGraphicsAPIs(Target, new[] { GraphicsDeviceType.Direct3D11, GraphicsDeviceType.Direct3D12 });
        AssetDatabase.SaveAssets();
    }

    private static void VerifyBundle(string path)
    {
        var bundle = AssetBundle.LoadFromFile(path);
        if (bundle == null) throw new InvalidOperationException("The Editor could not load the generated bundle.");
        try
        {
            if (!bundle.LoadAllAssets<Shader>().Any(asset => asset != null && asset.name == ShaderName))
                throw new InvalidOperationException($"The generated bundle is missing {ShaderName}.");
        }
        finally { bundle.Unload(true); }
    }

    private static void VerifySource(string text, string expected)
    {
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(text)))
            if (Hash(stream) != expected)
                throw new InvalidOperationException("The local UberPost text does not match the shader recipe for URP 17.3.0.");
    }

    private static string Hash(Stream stream)
    {
        using (var sha256 = SHA256.Create())
            return BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }
}
