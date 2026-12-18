using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

/// <summary>
/// Owns the LAN session lifecycle. The host is authoritative for room state and scene changes.
/// </summary>
[DefaultExecutionOrder(-9000)]
public sealed class LanSessionManager : MonoBehaviour
{
    public const string LobbySceneName = "SampleScene";
    public const string GameSceneName = "GameScene";
    public const int DefaultPort = 7777;
    public const int MaxClients = 4;

    public static LanSessionManager Instance { get; private set; }

    [SerializeField] private GameObject playerPrefab;
    [SerializeField] private int defaultPort = DefaultPort;

    private NetworkManager networkManager;
    private UnityTransport transport;
    private LanRoomDiscovery discovery;
    private bool callbacksRegistered;
    private bool shuttingDown;
    private bool loadingGame;
    private string roomName = "MR房间";
    private string nickname = "玩家";
    private string lastStatus = "未连接";

    public event Action StateChanged;
    public event Action<LanRoomAdvertisement> RoomDiscovered;

    public NetworkManager NetworkManager => networkManager;
    public string PlayerNickname => nickname;
    public string RoomName => roomName;
    public int Port { get; private set; } = DefaultPort;
    public string LastStatus => lastStatus;
    public bool IsListening => networkManager != null && networkManager.IsListening;
    public bool IsHost => networkManager != null && networkManager.IsHost;
    public bool IsClient => networkManager != null && networkManager.IsClient;
    public bool IsGameScene => SceneManager.GetActiveScene().name == GameSceneName;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
        if (Application.isMobilePlatform)
            PreserveSharedXrObjects();
        else
            ConfigureDesktopRuntime();
        networkManager = GetComponent<NetworkManager>();
        transport = GetComponent<UnityTransport>();
        discovery = GetComponent<LanRoomDiscovery>();
        if (discovery == null)
            discovery = gameObject.AddComponent<LanRoomDiscovery>();

        Port = Mathf.Clamp(defaultPort, 1024, 65535);
        ConfigureNetworkManager();
        SceneManager.sceneLoaded += OnSceneLoaded;
        discovery.RoomReceived += OnRoomReceived;
        if (Application.isMobilePlatform)
            StartCoroutine(ReenableXrLineVisuals());
    }

    private void ConfigureNetworkManager()
    {
        if (networkManager == null)
        {
            SetStatus("NetworkManager 缺失");
            return;
        }

        if (transport == null)
            transport = networkManager.GetComponent<UnityTransport>();

        if (networkManager.NetworkConfig == null)
            networkManager.NetworkConfig = new NetworkConfig();

        networkManager.NetworkConfig.NetworkTransport = transport;
        networkManager.NetworkConfig.EnableSceneManagement = true;
        networkManager.NetworkConfig.TickRate = 30;
        networkManager.NetworkConfig.ConnectionApproval = false;
        if (playerPrefab != null)
        {
            networkManager.NetworkConfig.PlayerPrefab = playerPrefab;
            if (!networkManager.NetworkConfig.Prefabs.Contains(playerPrefab))
                networkManager.AddNetworkPrefab(playerPrefab);
        }

        if (!callbacksRegistered)
        {
            networkManager.OnClientConnectedCallback += OnClientConnected;
            networkManager.OnClientDisconnectCallback += OnClientDisconnected;
            callbacksRegistered = true;
        }
    }

    public void SetPlayerPrefab(GameObject prefab)
    {
        playerPrefab = prefab;
        if (networkManager != null && prefab != null)
        {
            networkManager.NetworkConfig.PlayerPrefab = prefab;
            if (!networkManager.NetworkConfig.Prefabs.Contains(prefab))
                networkManager.AddNetworkPrefab(prefab);
        }
    }

    public bool StartHost(string requestedRoomName, string requestedNickname, int requestedPort)
    {
        if (IsListening || networkManager == null || transport == null)
        {
            SetStatus("已有网络连接");
            return false;
        }

        roomName = Sanitize(requestedRoomName, "MR房间", 32);
        nickname = Sanitize(requestedNickname, "主持人", 24);
        Port = ClampPort(requestedPort);
        shuttingDown = false;
        loadingGame = false;
        ConfigureNetworkManager();
        transport.SetConnectionData("127.0.0.1", (ushort)Port, "0.0.0.0");

        if (!networkManager.StartHost())
        {
            SetStatus("Host 启动失败，请检查端口是否被占用");
            return false;
        }

        discovery.StartHostResponder(this);
        SetStatus($"房间已创建：{roomName}，端口 {Port}");
        return true;
    }

    public bool StartClient(string address, string requestedNickname, int requestedPort)
    {
        if (IsListening || networkManager == null || transport == null)
        {
            SetStatus("已有网络连接");
            return false;
        }

        address = Sanitize(address, "127.0.0.1", 64);
        nickname = Sanitize(requestedNickname, "玩家", 24);
        Port = ClampPort(requestedPort);
        shuttingDown = false;
        loadingGame = false;
        ConfigureNetworkManager();
        transport.SetConnectionData(address, (ushort)Port);
        SetStatus($"正在连接 {address}:{Port}...");

        if (!networkManager.StartClient())
        {
            SetStatus("客户端启动失败");
            return false;
        }

        return true;
    }

    public void RequestRoomList()
    {
        discovery.RequestRooms();
        SetStatus("正在搜索局域网房间...");
    }

    public void SetRoomHint(string discoveredRoomName)
    {
        roomName = Sanitize(discoveredRoomName, roomName, 32);
        NotifyStateChanged();
    }

    public void SetReady(bool ready)
    {
        var localPlayer = GetLocalPlayer();
        if (localPlayer == null)
        {
            SetStatus("玩家对象尚未生成，请稍候");
            return;
        }

        localPlayer.SetReadyServerRpc(ready);
        SetStatus(ready ? "已准备" : "已取消准备");
    }

    public void TryStartGame()
    {
        if (!IsHost || loadingGame)
        {
            SetStatus("只有 Host 可以开始游戏");
            return;
        }

        var players = GetPlayers().ToList();
        if (players.Count == 0 || players.Any(player => !player.IsReady.Value))
        {
            SetStatus("需要所有已连接玩家准备后才能开始");
            return;
        }

        loadingGame = true;
        var result = networkManager.SceneManager.LoadScene(GameSceneName, LoadSceneMode.Single);
        if (result != SceneEventProgressStatus.Started)
        {
            loadingGame = false;
            SetStatus("游戏场景加载失败，请确认 GameScene 已加入 Build Settings");
        }
        else
        {
            SetStatus("正在进入游戏...");
        }
    }

    public void LeaveSession()
    {
        if (networkManager == null)
            return;

        shuttingDown = true;
        loadingGame = false;
        discovery.StopHostResponder();
        if (networkManager.IsListening)
            networkManager.Shutdown();
        shuttingDown = false;
        SetStatus("已断开连接");
        ShowLobbySceneIfNeeded();
    }

    public IEnumerable<LanPlayerState> GetPlayers()
    {
        return FindObjectsOfType<LanPlayerState>()
            .Where(player => player != null && player.IsSpawned && player.OwnerClientId != NetworkManager.ServerClientId)
            .OrderBy(player => player.OwnerClientId);
    }

    public LanPlayerState GetLocalPlayer()
    {
        if (networkManager == null || !networkManager.IsListening)
            return null;
        if (networkManager.LocalClient == null || networkManager.LocalClient.PlayerObject == null)
            return null;
        return networkManager.LocalClient.PlayerObject.GetComponent<LanPlayerState>();
    }

    public LanRoomAdvertisement BuildAdvertisement()
    {
        return new LanRoomAdvertisement
        {
            roomName = roomName,
            port = Port,
            playerCount = GetPlayers().Count(),
            maxPlayers = MaxClients,
            hostName = Environment.MachineName
        };
    }

    private void OnClientConnected(ulong clientId)
    {
        if (networkManager != null
            && networkManager.IsServer
            && clientId != NetworkManager.ServerClientId
            && networkManager.ConnectedClientsIds.Count - 1 > MaxClients)
        {
            networkManager.DisconnectClient(clientId);
            SetStatus("房间已满，拒绝额外客户端");
            return;
        }

        if (networkManager != null && clientId == networkManager.LocalClientId)
            SetStatus(IsHost ? "Host 已启动，等待玩家加入" : "已连接服务器");
        else
            SetStatus("有玩家加入房间");
    }

    private void OnClientDisconnected(ulong clientId)
    {
        if (shuttingDown)
            return;

        if (networkManager != null && networkManager.IsHost && clientId != networkManager.LocalClientId)
        {
            SetStatus("有玩家已掉线，房间仍可继续");
            return;
        }

        if (networkManager != null && clientId == networkManager.LocalClientId)
        {
            discovery.StopHostResponder();
            if (networkManager.IsListening)
                networkManager.Shutdown();
            loadingGame = false;
            SetStatus("连接已断开，可重新连接服务器");
            ShowLobbySceneIfNeeded();
        }
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == LobbySceneName)
            RemoveSharedSceneDuplicates();
        loadingGame = scene.name == GameSceneName;
        NotifyStateChanged();
    }

    private void OnRoomReceived(LanRoomAdvertisement room)
    {
        RoomDiscovered?.Invoke(room);
    }

    private void ShowLobbySceneIfNeeded()
    {
        if (SceneManager.GetActiveScene().name != LobbySceneName)
            SceneManager.LoadScene(LobbySceneName, LoadSceneMode.Single);
    }

    private void SetStatus(string status)
    {
        lastStatus = status;
        NotifyStateChanged();
    }

    private void NotifyStateChanged()
    {
        StateChanged?.Invoke();
    }

    public void NotifyStateChangedFromPlayer()
    {
        NotifyStateChanged();
    }

    private static void PreserveSharedXrObjects()
    {
        var sharedObjects = new[] { "XR Origin", "XR Interaction Manager", "EventSystem" };
        foreach (var objectName in sharedObjects)
        {
            var sharedObject = GameObject.Find(objectName);
            if (sharedObject != null)
                DontDestroyOnLoad(sharedObject);
        }

        AddControllerComponent("Left Controller", XRNode.LeftHand);
        AddControllerComponent("Right Controller", XRNode.RightHand);
    }

    private static void ConfigureDesktopRuntime()
    {
        var xrOrigin = GameObject.Find("XR Origin");
        if (xrOrigin != null)
            xrOrigin.SetActive(false);

        var xrManager = GameObject.Find("XR Interaction Manager");
        if (xrManager != null)
            xrManager.SetActive(false);

        var desktopCamera = GameObject.Find("PC Desktop Camera");
        if (desktopCamera == null)
        {
            desktopCamera = new GameObject("PC Desktop Camera");
            desktopCamera.tag = "MainCamera";
            desktopCamera.transform.position = new Vector3(0f, 1.55f, -2.2f);
            desktopCamera.transform.rotation = Quaternion.Euler(28f, 0f, 0f);
            var camera = desktopCamera.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.06f, 0.08f, 0.1f, 1f);
            camera.fieldOfView = 55f;
            desktopCamera.AddComponent<AudioListener>();
            desktopCamera.AddComponent<PhysicsRaycaster>();
        }

        var eventSystem = FindObjectOfType<EventSystem>();
        if (eventSystem == null)
        {
            var eventSystemObject = new GameObject("EventSystem", typeof(EventSystem));
            eventSystem = eventSystemObject.GetComponent<EventSystem>();
        }

        var xrModule = eventSystem.GetComponent<XRUIInputModule>();
        if (xrModule != null)
            xrModule.enabled = false;

        var inputSystemModule = eventSystem.GetComponent<InputSystemUIInputModule>();
        if (inputSystemModule != null)
            inputSystemModule.enabled = false;

        var desktopModule = eventSystem.GetComponent<StandaloneInputModule>();
        if (desktopModule == null)
            desktopModule = eventSystem.gameObject.AddComponent<StandaloneInputModule>();
        desktopModule.enabled = true;
    }

    private static void AddControllerComponent(string objectName, XRNode node)
    {
        var controllerObject = GameObject.Find(objectName);
        if (controllerObject == null || controllerObject.GetComponent<XRBaseController>() != null)
            return;

        var controller = controllerObject.AddComponent<XRController>();
        controller.controllerNode = node;
    }

    private static void RemoveSharedSceneDuplicates()
    {
        var sharedNames = new[] { "XR Origin", "XR Interaction Manager", "EventSystem" };
        foreach (var objectName in sharedNames)
        {
            foreach (var candidate in FindObjectsOfType<GameObject>())
            {
                if (candidate.name == objectName && candidate.scene.name != "DontDestroyOnLoad")
                    Destroy(candidate);
            }
        }
    }

    private IEnumerator ReenableXrLineVisuals()
    {
        yield return null;
        foreach (var rayInteractor in FindObjectsOfType<XRRayInteractor>())
        {
            rayInteractor.enabled = false;
            rayInteractor.enabled = true;
        }

        yield return null;
        foreach (var lineVisual in FindObjectsOfType<XRInteractorLineVisual>())
        {
            lineVisual.enabled = false;
            lineVisual.enabled = true;
        }
    }

    private static int ClampPort(int value)
    {
        return Mathf.Clamp(value <= 0 ? DefaultPort : value, 1024, 65535);
    }

    private static string Sanitize(string value, string fallback, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;
        value = value.Trim();
        return value.Length <= maxLength ? value : value.Substring(0, maxLength);
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (discovery != null)
        {
            discovery.RoomReceived -= OnRoomReceived;
            discovery.StopHostResponder();
        }
    }

    private void OnApplicationQuit()
    {
        shuttingDown = true;
        if (networkManager != null && networkManager.IsListening)
            networkManager.Shutdown();
    }
}
