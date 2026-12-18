using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// Binds the persistent lobby Canvas stored in SampleScene to the LAN session.
/// The scene owns the visual layout; this component only owns state and actions.
/// </summary>
public sealed class LanMenuUI : MonoBehaviour
{
    private Canvas canvas;
    private Text statusText;
    private Text playersText;
    private InputField nicknameInput;
    private InputField roomInput;
    private InputField addressInput;
    private InputField portInput;
    private Transform roomListRoot;
    private GameObject connectionControls;
    private GameObject readyControls;
    private GameObject hostOnlyControls;
    private readonly Dictionary<string, GameObject> roomButtons = new();
    private LanSessionManager session;
    private float nextRefresh;
    private bool worldSpaceMenu;
    private bool listenersBound;

    private void Start()
    {
        session = LanSessionManager.Instance;
        if (session == null)
        {
            Debug.LogError("[MR Baoxiang] LanMenuUI requires LanSessionManager.");
            return;
        }

        BindSceneUi();
        ConfigureInputModule();
        session.StateChanged += Refresh;
        session.RoomDiscovered += AddRoom;
        SceneManager.sceneLoaded += OnSceneLoaded;
        Refresh();
    }

    private void Update()
    {
        PositionWorldSpaceMenu();
        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + 0.25f;
            Refresh();
        }
    }

    private void BindSceneUi()
    {
        canvas = transform.Find("LAN Lobby Canvas")?.GetComponent<Canvas>();
        if (canvas == null)
        {
            Debug.LogError("[MR Baoxiang] Missing scene UI: LAN Lobby Canvas. Run Tools/MR Baoxiang/Configure LAN Multiplayer.");
            return;
        }

        worldSpaceMenu = Application.isMobilePlatform;
        canvas.renderMode = worldSpaceMenu ? RenderMode.WorldSpace : RenderMode.ScreenSpaceOverlay;
        var canvasRect = canvas.GetComponent<RectTransform>();
        if (worldSpaceMenu)
        {
            canvas.worldCamera = Camera.main;
            canvasRect.sizeDelta = new Vector2(900f, 1000f);
            canvasRect.localScale = Vector3.one * 0.0015f;
            if (canvas.GetComponent<TrackedDeviceGraphicRaycaster>() == null)
                canvas.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();
        }
        else
        {
            canvasRect.localScale = Vector3.one;
            var tracked = canvas.GetComponent<TrackedDeviceGraphicRaycaster>();
            if (tracked != null)
                tracked.enabled = false;
        }

        var panel = canvas.transform.Find("LobbyPanel");
        if (panel == null)
        {
            Debug.LogError("[MR Baoxiang] Missing scene UI panel: LobbyPanel.");
            return;
        }

        nicknameInput = FindInput(panel, "NicknameInput");
        roomInput = FindInput(panel, "RoomInput");
        addressInput = FindInput(panel, "AddressInput");
        portInput = FindInput(panel, "PortInput");
        statusText = FindText(panel, "StatusText");
        playersText = FindText(panel, "PlayersText");
        roomListRoot = panel.Find("RoomList");
        hostOnlyControls = panel.Find("HostButtons")?.gameObject;
        connectionControls = panel.Find("ClientButtons")?.gameObject;
        readyControls = panel.Find("ReadyButtons")?.gameObject;

        if (!listenersBound)
        {
            AddButtonListener(panel, "HostButtons/CreateHost", OnHostClicked);
            AddButtonListener(panel, "HostButtons/StartGame", OnStartGameClicked);
            AddButtonListener(panel, "ClientButtons/SearchRooms", OnSearchClicked);
            AddButtonListener(panel, "ClientButtons/Connect", OnConnectClicked);
            AddButtonListener(panel, "RefreshRooms", OnSearchClicked);
            AddButtonListener(panel, "ReadyButtons/Ready", () => session.SetReady(true));
            AddButtonListener(panel, "ReadyButtons/CancelReady", () => session.SetReady(false));
            AddButtonListener(panel, "ReadyButtons/LeaveRoom", session.LeaveSession);
            listenersBound = true;
        }
    }

    private void ConfigureInputModule()
    {
        var eventSystem = FindObjectOfType<EventSystem>();
        if (eventSystem == null)
        {
            var eventSystemObject = new GameObject("EventSystem", typeof(EventSystem));
            eventSystem = eventSystemObject.GetComponent<EventSystem>();
            DontDestroyOnLoad(eventSystemObject);
        }

        var xrModule = eventSystem.GetComponent<XRUIInputModule>();
        var pcModule = eventSystem.GetComponent<InputSystemUIInputModule>();
        if (worldSpaceMenu)
        {
            if (xrModule == null)
                xrModule = eventSystem.gameObject.AddComponent<XRUIInputModule>();
            xrModule.enabled = true;
            if (pcModule != null)
                pcModule.enabled = false;
        }
        else
        {
            if (pcModule != null)
                pcModule.enabled = false;
            if (xrModule != null)
                xrModule.enabled = false;
            var desktopModule = eventSystem.GetComponent<StandaloneInputModule>();
            if (desktopModule == null)
                desktopModule = eventSystem.gameObject.AddComponent<StandaloneInputModule>();
            desktopModule.enabled = true;
        }
    }

    private void PositionWorldSpaceMenu()
    {
        if (!worldSpaceMenu || canvas == null || !canvas.gameObject.activeSelf)
            return;
        var camera = Camera.main;
        if (camera == null)
            return;
        canvas.worldCamera = camera;
        canvas.transform.position = camera.transform.position + camera.transform.forward * 1.25f;
        canvas.transform.rotation = Quaternion.LookRotation(camera.transform.position - canvas.transform.position, Vector3.up);
    }

    private void Refresh()
    {
        if (session == null || statusText == null || canvas == null)
            return;
        var inLobby = SceneManager.GetActiveScene().name == LanSessionManager.LobbySceneName;
        if (canvas.gameObject.activeSelf != inLobby)
            canvas.gameObject.SetActive(inLobby);
        if (!inLobby)
            return;

        statusText.text = session.LastStatus;
        var players = session.GetPlayers().ToList();
        playersText.text = players.Count == 0
            ? "当前没有已连接玩家"
            : string.Join("\n", players.Select(player =>
                $"{(player.IsReady.Value ? "[已准备]" : "[未准备]")} {GetPlayerName(player)}"));

        var connected = session.IsListening;
        if (connectionControls != null) connectionControls.SetActive(!connected);
        if (readyControls != null) readyControls.SetActive(connected && !session.IsHost);
        if (hostOnlyControls != null) hostOnlyControls.SetActive(!Application.isMobilePlatform);
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == LanSessionManager.LobbySceneName)
        {
            listenersBound = false;
            BindSceneUi();
            ConfigureInputModule();
        }
        Refresh();
    }

    private void OnHostClicked()
    {
        if (Application.isMobilePlatform)
        {
            statusText.text = "MR 客户端不能创建 Host，请连接 PC Host";
            return;
        }
        session.StartHost(roomInput.text, nicknameInput.text, ParsePort());
    }

    private void OnConnectClicked() => session.StartClient(addressInput.text, nicknameInput.text, ParsePort());
    private void OnSearchClicked() => session.RequestRoomList();
    private void OnStartGameClicked() => session.TryStartGame();

    private int ParsePort()
    {
        return int.TryParse(portInput == null ? string.Empty : portInput.text, out var port)
            ? port : LanSessionManager.DefaultPort;
    }

    private void AddRoom(LanRoomAdvertisement room)
    {
        if (roomListRoot == null || room == null)
            return;
        var key = $"{room.address}:{room.port}";
        if (roomButtons.TryGetValue(key, out var existing))
            Destroy(existing);
        var button = CreateRuntimeRoomButton(roomListRoot,
            $"{room.roomName}  {room.address}:{room.port}  ({room.playerCount}/{room.maxPlayers})",
            () => SelectRoom(room));
        roomButtons[key] = button.gameObject;
    }

    private void SelectRoom(LanRoomAdvertisement room)
    {
        addressInput.text = room.address;
        portInput.text = room.port.ToString();
        roomInput.text = room.roomName;
        session.SetRoomHint(room.roomName);
    }

    private static string GetPlayerName(LanPlayerState player)
    {
        var value = player.Nickname.Value.ToString();
        return string.IsNullOrWhiteSpace(value) ? $"玩家 {player.OwnerClientId}" : value;
    }

    private static InputField FindInput(Transform root, string name) => root.Find(name)?.GetComponent<InputField>();
    private static Text FindText(Transform root, string name) => root.Find(name)?.GetComponent<Text>();

    private static void AddButtonListener(Transform root, string path, UnityEngine.Events.UnityAction action)
    {
        var button = root.Find(path)?.GetComponent<Button>();
        if (button != null) button.onClick.AddListener(action);
    }

    private static Button CreateRuntimeRoomButton(Transform parent, string label, UnityEngine.Events.UnityAction action)
    {
        var objectRoot = new GameObject("RoomButton", typeof(RectTransform), typeof(Image), typeof(Button));
        objectRoot.transform.SetParent(parent, false);
        objectRoot.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 42f);
        objectRoot.GetComponent<Image>().color = new Color(0.16f, 0.34f, 0.52f, 1f);
        var button = objectRoot.GetComponent<Button>();
        button.onClick.AddListener(action);
        var textObject = new GameObject("Text", typeof(RectTransform), typeof(Text));
        textObject.transform.SetParent(objectRoot.transform, false);
        var rect = textObject.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(12f, 0f); rect.offsetMax = new Vector2(-12f, 0f);
        var text = textObject.GetComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = 16; text.color = Color.white; text.alignment = TextAnchor.MiddleLeft;
        text.horizontalOverflow = HorizontalWrapMode.Overflow; text.text = label;
        return button;
    }

    private void OnDestroy()
    {
        if (session != null)
        {
            session.StateChanged -= Refresh;
            session.RoomDiscovered -= AddRoom;
        }
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }
}
