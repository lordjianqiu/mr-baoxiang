using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.Management;
using UnityEditor.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;

public static class MrBaoxiangUrpSetup
{
    private const string AssetPath = "Assets/Settings/Rendering/MRBaoxiang_URP.asset";
    private const string QuestMenuPath = "Tools/MR Baoxiang/Build Target/Meta Quest";
    private const string PicoMenuPath = "Tools/MR Baoxiang/Build Target/PICO";
    private const string PcHostMenuPath = "Tools/MR Baoxiang/Build Target/PC Host";

    [MenuItem("Tools/MR Baoxiang/Configure URP")]
    public static void Configure()
    {
        EnsureFolder("Assets", "Settings");
        EnsureFolder("Assets/Settings", "Rendering");

        var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(AssetPath);
        if (pipeline == null)
        {
            pipeline = UniversalRenderPipelineAsset.Create();
            pipeline.name = "MR Baoxiang URP";
            AssetDatabase.CreateAsset(pipeline, AssetPath);
        }

        // A URP asset without Renderer Data produces "Default Renderer is missing"
        // and cannot create a render pipeline. LoadBuiltinRendererData is the
        // supported Unity 2022.3 API and also serializes the renderer reference.
        var serializedPipeline = new SerializedObject(pipeline);
        var rendererList = serializedPipeline.FindProperty("m_RendererDataList");
        var hasDefaultRenderer = rendererList != null
            && rendererList.arraySize > 0
            && rendererList.GetArrayElementAtIndex(0).objectReferenceInstanceIDValue != 0;
        if (!hasDefaultRenderer)
        {
            pipeline.LoadBuiltinRendererData();
            AssetDatabase.SaveAssets();
        }

        GraphicsSettings.defaultRenderPipeline = pipeline;
        var activeQuality = QualitySettings.GetQualityLevel();
        for (var i = 0; i < QualitySettings.names.Length; i++)
        {
            QualitySettings.SetQualityLevel(i, false);
            QualitySettings.renderPipeline = pipeline;
        }
        QualitySettings.SetQualityLevel(activeQuality, false);

        EditorUtility.SetDirty(pipeline);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[MR Baoxiang] URP configured: " + AssetPath);
    }

    [MenuItem("Tools/MR Baoxiang/Configure Android XR")]
    public static void ConfigureAndroidXR()
    {
        PlayerSettings.companyName = "Hjq";
        PlayerSettings.productName = "MR Baoxiang";
        PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.hjq.mrbaoxiang");
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;

        ConfigureAndroidOpenXrLoader();

        var openXRSettings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
        if (openXRSettings == null)
        {
            Debug.LogError("[MR Baoxiang] Android OpenXR settings were not found.");
            return;
        }

        EnableCommonControllerProfiles(openXRSettings);

        EditorUtility.SetDirty(openXRSettings);
        AssetDatabase.SaveAssets();
        Debug.Log("[MR Baoxiang] Android IL2CPP, ARM64, OpenXR Loader, and controller profiles configured.");
    }

    [MenuItem(QuestMenuPath)]
    public static void ConfigureMetaQuestBuild()
    {
        ConfigureAndroidXR();
        ConfigureAndroidVulkan();

        var openXRSettings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
        if (openXRSettings == null)
        {
            Debug.LogError("[MR Baoxiang] Android OpenXR settings were not found.");
            return;
        }

        var metaQuestFound = SetFeatureEnabled(openXRSettings, "MetaQuestFeature", true);
        SetFeatureEnabled(openXRSettings, "OculusQuestFeature", false);
        SaveOpenXrSettings(openXRSettings);

        if (!metaQuestFound)
            Debug.LogError("[MR Baoxiang] Meta Quest Support feature was not found. Reinstall or update the OpenXR package before building for Quest.");
        else
            Debug.Log("[MR Baoxiang] Meta Quest build target configured: Vulkan + Meta Quest Support.");
    }

    [MenuItem(PicoMenuPath)]
    public static void ConfigurePicoBuild()
    {
        ConfigureAndroidXR();
        ConfigureAndroidVulkan();

        var openXRSettings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
        if (openXRSettings == null)
        {
            Debug.LogError("[MR Baoxiang] Android OpenXR settings were not found.");
            return;
        }

        SetFeatureEnabled(openXRSettings, "MetaQuestFeature", false);
        SetFeatureEnabled(openXRSettings, "OculusQuestFeature", false);
        EnableCommonControllerProfiles(openXRSettings);
        SaveOpenXrSettings(openXRSettings);
        Debug.Log("[MR Baoxiang] PICO build target configured: Vulkan + generic OpenXR.");
    }

    [MenuItem(QuestMenuPath, true)]
    private static bool ValidateMetaQuestBuild()
    {
        Menu.SetChecked(QuestMenuPath, IsFeatureEnabled("MetaQuestFeature"));
        return true;
    }

    [MenuItem(PicoMenuPath, true)]
    private static bool ValidatePicoBuild()
    {
        Menu.SetChecked(PicoMenuPath, !IsFeatureEnabled("MetaQuestFeature"));
        return true;
    }

    [MenuItem(PcHostMenuPath)]
    public static void ConfigurePcHostBuild()
    {
        EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64);
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, true);
        Debug.Log("[MR Baoxiang] PC Host build target configured: Windows 64-bit, Mono, desktop camera.");
    }

    private static void ConfigureAndroidOpenXrLoader()
    {
        const string loaderPath = "Assets/XR/Loaders/OpenXRLoader.asset";
        const string generalSettingsPath = "Assets/XR/Settings/XRGeneralSettingsPerBuildTarget.asset";

        var loader = AssetDatabase.LoadAssetAtPath<XRLoader>(loaderPath);
        if (loader == null)
        {
            Debug.LogError("[MR Baoxiang] OpenXR Loader asset was not found at " + loaderPath);
            return;
        }

        var generalSettings = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(generalSettingsPath);
        if (generalSettings == null)
        {
            generalSettings = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            generalSettings.name = "XRGeneralSettingsPerBuildTarget";
            AssetDatabase.CreateAsset(generalSettings, generalSettingsPath);
        }

        EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, generalSettings, true);

        if (!generalSettings.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android))
            generalSettings.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);

        var manager = generalSettings.ManagerSettingsForBuildTarget(BuildTargetGroup.Android);
        if (manager == null)
        {
            Debug.LogError("[MR Baoxiang] Android XR Manager settings could not be created.");
            return;
        }

        if (!manager.activeLoaders.Contains(loader) && !manager.TryAddLoader(loader))
        {
            Debug.LogError("[MR Baoxiang] Failed to add OpenXR Loader to Android XR Manager settings.");
            return;
        }

        var settings = generalSettings.SettingsForBuildTarget(BuildTargetGroup.Android);
        settings.InitManagerOnStart = true;
        EditorUtility.SetDirty(manager);
        EditorUtility.SetDirty(settings);
        EditorUtility.SetDirty(generalSettings);
    }

    private static void ConfigureAndroidVulkan()
    {
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
    }

    private static void EnableCommonControllerProfiles(OpenXRSettings openXRSettings)
    {
        SetFeatureEnabled(openXRSettings, "OculusTouchControllerProfile", true);
        SetFeatureEnabled(openXRSettings, "KHRSimpleControllerProfile", true);
        SetFeatureEnabled(openXRSettings, "MetaQuestTouchPlusControllerProfile", true);
    }

    private static bool SetFeatureEnabled(OpenXRSettings openXRSettings, string featureTypeName, bool enabled)
    {
        var found = false;
        foreach (var feature in openXRSettings.GetFeatures<OpenXRFeature>())
        {
            if (!string.Equals(feature.GetType().Name, featureTypeName, StringComparison.Ordinal))
                continue;

            feature.enabled = enabled;
            found = true;
        }

        return found;
    }

    private static bool IsFeatureEnabled(string featureTypeName)
    {
        var openXRSettings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
        if (openXRSettings == null)
            return false;

        return openXRSettings.GetFeatures<OpenXRFeature>().Any(feature =>
            string.Equals(feature.GetType().Name, featureTypeName, StringComparison.Ordinal)
            && feature.enabled);
    }

    private static void SaveOpenXrSettings(OpenXRSettings openXRSettings)
    {
        EditorUtility.SetDirty(openXRSettings);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    [MenuItem("Tools/MR Baoxiang/Add Sample Scene To Build")]
    public static void AddSampleSceneToBuild()
    {
        const string scenePath = "Assets/Scenes/SampleScene.unity";
        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        var found = false;
        foreach (var scene in scenes)
        {
            if (scene.path == scenePath)
            {
                scene.enabled = true;
                found = true;
            }
        }

        if (!found)
            scenes.Add(new EditorBuildSettingsScene(scenePath, true));

        EditorBuildSettings.scenes = scenes.ToArray();
        Debug.Log("[MR Baoxiang] Build scene configured: " + scenePath);
    }

    private static void EnsureFolder(string parent, string child)
    {
        var path = parent + "/" + child;
        if (!AssetDatabase.IsValidFolder(path))
            AssetDatabase.CreateFolder(parent, child);
    }
}
