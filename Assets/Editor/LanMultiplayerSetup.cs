using System.Collections.Generic;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// One-click editor setup for the LAN prototype.
/// </summary>
public static class LanMultiplayerSetup
{
    private const string LobbyScenePath = "Assets/Scenes/SampleScene.unity";
    private const string GameScenePath = "Assets/Scenes/GameScene.unity";
    private const string PlayerPrefabPath = "Assets/Prefabs/LanPlayer.prefab";

    [MenuItem("Tools/MR Baoxiang/Configure LAN Multiplayer")]
    public static void Configure()
    {
        EnsureFolder("Assets", "Prefabs");
        EnsureFolder("Assets", "Scripts");
        EnsureFolder("Assets/Scripts", "Networking");
        EnsureFolder("Assets/Scripts", "Gameplay");
        EnsureFolder("Assets/Scripts", "UI");

        var playerPrefab = CreatePlayerPrefab();
        ConfigureLobbyScene(playerPrefab);
        CreateGameScene();
        AddScenesToBuildSettings();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[MR Baoxiang] LAN multiplayer configured. Host: PC, clients: Quest/PICO OpenXR.");
    }

    private static GameObject CreatePlayerPrefab()
    {
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        if (existing != null)
            return existing;

        var player = new GameObject("LanPlayer");
        player.AddComponent<NetworkObject>();
        player.AddComponent<LanPlayerState>();
        var prefab = PrefabUtility.SaveAsPrefabAsset(player, PlayerPrefabPath);
        Object.DestroyImmediate(player);
        return prefab;
    }

    private static void ConfigureLobbyScene(GameObject playerPrefab)
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(LobbyScenePath) == null)
        {
            Debug.LogError("[MR Baoxiang] Lobby scene not found: " + LobbyScenePath);
            return;
        }

        var scene = EditorSceneManager.OpenScene(LobbyScenePath, OpenSceneMode.Single);
        var managerObject = GameObject.Find("LanNetworkManager");
        if (managerObject == null)
            managerObject = new GameObject("LanNetworkManager");

        var manager = managerObject.GetComponent<NetworkManager>() ?? managerObject.AddComponent<NetworkManager>();
        var transport = managerObject.GetComponent<UnityTransport>() ?? managerObject.AddComponent<UnityTransport>();
        var session = managerObject.GetComponent<LanSessionManager>() ?? managerObject.AddComponent<LanSessionManager>();
        if (managerObject.GetComponent<LanMenuUI>() == null)
            managerObject.AddComponent<LanMenuUI>();

        if (manager.NetworkConfig == null)
            manager.NetworkConfig = new NetworkConfig();
        manager.NetworkConfig.NetworkTransport = transport;
        manager.NetworkConfig.PlayerPrefab = playerPrefab;
        manager.NetworkConfig.EnableSceneManagement = true;
        manager.NetworkConfig.TickRate = 30;
        manager.NetworkConfig.ConnectionApproval = false;

        var serializedSession = new SerializedObject(session);
        serializedSession.FindProperty("playerPrefab").objectReferenceValue = playerPrefab;
        serializedSession.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    private static void CreateGameScene()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(GameScenePath) != null)
            return;

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var root = new GameObject("Lan Game Scene");
        root.AddComponent<LanGameSceneBootstrap>();
        EditorSceneManager.SaveScene(scene, GameScenePath);
        EditorSceneManager.OpenScene(LobbyScenePath, OpenSceneMode.Single);
    }

    private static void AddScenesToBuildSettings()
    {
        var sceneList = new List<EditorBuildSettingsScene>();
        foreach (var scene in EditorBuildSettings.scenes)
        {
            if (scene.path != LobbyScenePath && scene.path != GameScenePath)
                sceneList.Add(scene);
        }

        sceneList.Insert(0, new EditorBuildSettingsScene(LobbyScenePath, true));
        sceneList.Insert(1, new EditorBuildSettingsScene(GameScenePath, true));
        EditorBuildSettings.scenes = sceneList.ToArray();
    }

    private static void EnsureFolder(string parent, string child)
    {
        var path = parent + "/" + child;
        if (!AssetDatabase.IsValidFolder(path))
            AssetDatabase.CreateFolder(parent, child);
    }
}
