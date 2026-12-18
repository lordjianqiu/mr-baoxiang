using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Hands.OpenXR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.UI;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Meta;
using UnityEngine.XR.OpenXR.Features.MetaQuestSupport;
using UnityEngine.XR.OpenXR.Features.Interactions;
using Object = UnityEngine.Object;

public static class AuctionSetup
{
    private const string ScenePath = "Assets/Scenes/Auction.unity";
    private const string SourceScene = "Assets/Scenes/SampleScene.unity";

    [MenuItem("Tools/MR Baoxiang/Set Up Auction Scene")]
    public static void Configure() => Configure(false);

    private static void Configure(bool pico)
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
        {
            if (!AssetDatabase.CopyAsset(SourceScene, ScenePath)) throw new InvalidOperationException("Could not copy the existing XR rig scene.");
            CreateScene();
        }

        FeatureHelpers.RefreshFeatures(BuildTargetGroup.Android);
        var android = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
        SetFeature(android.GetFeature<MetaQuestFeature>(), !pico);
        SetFeature(android.GetFeature<ARSessionFeature>(), !pico);
        SetFeature(android.GetFeature<ARCameraFeature>(), !pico);
        SetFeature(android.GetFeature<OculusTouchControllerProfile>(), !pico);
        SetFeature(android.GetFeature<KHRSimpleControllerProfile>(), !pico);
        SetFeature(android.GetFeature<MetaQuestTouchPlusControllerProfile>(), !pico);
        SetFeature(android.GetFeature<HandTracking>(), true);
        SetFeature(android.GetFeature<HandInteractionProfile>(), true);
#if ENABLE_PICO_OPENXR_SDK
        SetFeature(android.GetFeature<ByteDance.PICO.OpenXR.PICOFeature>(), pico);
        SetFeature(android.GetFeature<ByteDance.PICO.OpenXR.OpenXRExtensions>(), pico);
        SetFeature(android.GetFeature<ByteDance.PICO.OpenXR.PassthroughFeature>(), pico);
        SetFeature(android.GetFeature<ByteDance.PICO.OpenXR.Interactions.PICO4ControllerProfile>(), pico);
        SetFeature(android.GetFeature<ByteDance.PICO.OpenXR.Interactions.PICO4UltraControllerProfile>(), pico);
        if (pico)
        {
            ConfigurePicoAssets();
            var handSettings = ByteDance.PICO.OpenXR.PXR_OpenXRProjectSetting.GetProjectConfig();
            handSettings.isHandTracking = true;
            EditorUtility.SetDirty(handSettings);
        }
#endif
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        // Unity 2022 Vulkan development builds can crash on PICO during startup.
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android,
            new[] { pico ? GraphicsDeviceType.OpenGLES3 : GraphicsDeviceType.Vulkan });
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.insecureHttpOption = InsecureHttpOption.DevelopmentOnly;
        ConfigurePassthroughRendering();

        var scenes = EditorBuildSettings.scenes.Where(scene => scene.path != ScenePath).ToList();
        scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
        AssetDatabase.SaveAssets();
        Debug.Log("Auction scene configured.");
    }

    [MenuItem("Tools/MR Baoxiang/Build Quest Development APK")]
    public static void BuildQuestDevelopment() => Build(BuildTarget.Android, BuildOptions.Development,
        Environment.GetEnvironmentVariable("AUCTION_BUILD_PATH") ?? "Builds/Quest/MRAuction.apk");

    [MenuItem("Tools/MR Baoxiang/Build Quest Release APK")]
    public static void BuildQuestRelease() => Build(BuildTarget.Android, BuildOptions.None,
        Environment.GetEnvironmentVariable("AUCTION_BUILD_PATH") ?? "Builds/Quest/MRAuction-release.apk");

    public static void BuildWindowsDevelopment() => Build(BuildTarget.StandaloneWindows64, BuildOptions.Development,
        Environment.GetEnvironmentVariable("AUCTION_BUILD_PATH") ?? "Builds/Windows/MRAuction.exe");

#if ENABLE_PICO_OPENXR_SDK
    private static void ConfigurePicoAssets()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
        ByteDance.PICO.XR.PXR_ProjectSetting.GetProjectConfig();

        const string settingsKey = "ByteDance.PICO.XR.Settings";
        if (EditorBuildSettings.TryGetConfigObject<ByteDance.PICO.XR.PXR_Settings>(settingsKey, out var current) && current != null)
            return;
        const string assetPath = "Assets/XR/Settings/AuctionPicoSettings.asset";
        var settings = AssetDatabase.LoadAssetAtPath<ByteDance.PICO.XR.PXR_Settings>(assetPath);
        if (settings == null)
        {
            settings = ScriptableObject.CreateInstance<ByteDance.PICO.XR.PXR_Settings>();
            AssetDatabase.CreateAsset(settings, assetPath);
        }
        EditorBuildSettings.AddConfigObject(settingsKey, settings, true);
    }

    public static void BuildPicoDevelopment() => Build(BuildTarget.Android, BuildOptions.Development,
        Environment.GetEnvironmentVariable("AUCTION_BUILD_PATH") ?? "Builds/Pico/MRAuction.apk", true);
#endif

    private static void Build(BuildTarget target, BuildOptions options, string path, bool pico = false)
    {
        Configure(pico);
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var game = Object.FindObjectOfType<AuctionGame>();
        var serialized = new SerializedObject(game);
        var address = serialized.FindProperty("serverAddress");
        var metaId = serialized.FindProperty("metaAppId");
        var baseAddress = address.stringValue;
        var baseMetaId = metaId.stringValue;
        var basePackage = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
        var addressValue = Environment.GetEnvironmentVariable("AUCTION_SERVER_URL") ?? baseAddress;
        var metaIdValue = Environment.GetEnvironmentVariable("META_APP_ID") ?? baseMetaId;
        if (target == BuildTarget.Android && options == BuildOptions.None
            && (string.IsNullOrWhiteSpace(metaIdValue) || !Uri.TryCreate(addressValue, UriKind.Absolute, out var server)
                || server.Scheme != Uri.UriSchemeHttps))
        {
            throw new BuildFailedException("A Quest release requires a Meta App ID and HTTPS server endpoint.");
        }

        address.stringValue = addressValue;
        metaId.stringValue = metaIdValue;
        if (serialized.ApplyModifiedPropertiesWithoutUndo()) EditorSceneManager.SaveScene(scene);
        try
        {
            if (pico)
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android,
                    basePackage.EndsWith(".pico", StringComparison.Ordinal) ? basePackage : basePackage + ".pico");
            else if (target == BuildTarget.Android && options == BuildOptions.Development && string.IsNullOrEmpty(metaIdValue))
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, basePackage + ".auctiondev");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath }, locationPathName = path, target = target, options = options,
                extraScriptingDefines = pico ? new[] { "AUCTION_PICO_PLAYER" } : Array.Empty<string>(),
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException($"Auction {target} build failed with {report.summary.totalErrors} errors.");
            Debug.Log($"Auction {target} build succeeded: {Path.GetFullPath(path)}");
        }
        finally
        {
            if (target == BuildTarget.Android)
            {
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, basePackage);
                if (pico) Configure(false);
                else AssetDatabase.SaveAssets();
            }
            if (baseAddress != addressValue || baseMetaId != metaIdValue)
            {
                var restoredScene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var restoredGame = new SerializedObject(Object.FindObjectOfType<AuctionGame>());
                restoredGame.FindProperty("serverAddress").stringValue = baseAddress;
                restoredGame.FindProperty("metaAppId").stringValue = baseMetaId;
                restoredGame.ApplyModifiedPropertiesWithoutUndo();
                EditorSceneManager.SaveScene(restoredScene);
            }
        }
    }

    private static void ConfigurePassthroughRendering()
    {
        var pipeline = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
        if (pipeline == null) return;
        pipeline.supportsHDR = false;
        EditorUtility.SetDirty(pipeline);
        var settings = new SerializedObject(pipeline);
        settings.FindProperty("m_SupportsTerrainHoles").boolValue = false;
        var renderers = settings.FindProperty("m_RendererDataList");
        for (var index = 0; index < renderers.arraySize; index++)
        {
            if (renderers.GetArrayElementAtIndex(index).objectReferenceValue is not UniversalRendererData renderer) continue;
            renderer.intermediateTextureMode = IntermediateTextureMode.Auto;
            EditorUtility.SetDirty(renderer);
        }
        settings.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void CreateScene()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var roots = scene.GetRootGameObjects();
        var origin = roots.Single(root => root.name == "XR Origin");
        var camera = origin.GetComponentInChildren<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.clear;
        camera.allowHDR = false;
        camera.nearClipPlane = .03f;
        camera.gameObject.AddComponent<ARCameraManager>();
        foreach (var ray in origin.GetComponentsInChildren<XRRayInteractor>())
        {
            var controller = ray.GetComponent<XRBaseController>();
            if (controller == null)
            {
                var device = ray.gameObject.AddComponent<XRController>();
                device.controllerNode = ray.name.StartsWith("Left", StringComparison.Ordinal) ? XRNode.LeftHand : XRNode.RightHand;
                device.enableInputTracking = false;
            }
            ray.enableUIInteraction = true;
        }

        var eventSystem = roots.Single(root => root.name == "EventSystem").GetComponent<EventSystem>();
        foreach (var module in eventSystem.GetComponents<BaseInputModule>())
            if (module is not XRUIInputModule) Object.DestroyImmediate(module);
        var xrInput = eventSystem.GetComponent<XRUIInputModule>() ?? eventSystem.gameObject.AddComponent<XRUIInputModule>();
        xrInput.enableXRInput = true;
        foreach (var root in roots)
            if (root != origin && root != eventSystem.gameObject && root.name != "XR Interaction Manager" && root.GetComponent<Light>() == null)
                Object.DestroyImmediate(root);

        var arSession = new GameObject("Meta AR Session", typeof(ARSession));
        arSession.transform.SetParent(origin.transform, false);
        var desktop = new GameObject("Desktop Camera", typeof(Camera), typeof(AudioListener));
        desktop.tag = "MainCamera";
        var desktopCamera = desktop.GetComponent<Camera>();
        desktopCamera.fieldOfView = 44;
        var buildRoot = new GameObject("Auction Game");
        var game = new SerializedObject(buildRoot.AddComponent<AuctionGame>());
        game.FindProperty("questCamera").objectReferenceValue = camera;
        game.FindProperty("desktopCamera").objectReferenceValue = desktopCamera;
        game.FindProperty("xrOrigin").objectReferenceValue = origin;
        game.FindProperty("eventSystem").objectReferenceValue = eventSystem;
        game.FindProperty("litShader").objectReferenceValue = Shader.Find("Universal Render Pipeline/Lit");
        game.FindProperty("unlitShader").objectReferenceValue = Shader.Find("Universal Render Pipeline/Unlit");
        game.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.SaveScene(scene);
    }

    private static void SetFeature(UnityEngine.XR.OpenXR.Features.OpenXRFeature feature, bool enabled)
    {
        if (feature == null)
        {
            if (enabled) throw new InvalidOperationException("Missing an OpenXR feature required by the auction build.");
            return;
        }
        feature.enabled = enabled;
        EditorUtility.SetDirty(feature);
    }
}
