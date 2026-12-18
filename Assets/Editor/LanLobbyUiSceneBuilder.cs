using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

public static class LanLobbyUiSceneBuilder
{
    [MenuItem("Tools/MR Baoxiang/Build Scene UI")]
    public static void Build()
    {
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity", OpenSceneMode.Single);
        var manager = GameObject.Find("LanNetworkManager");
        if (manager == null)
        {
            Debug.LogError("[MR Baoxiang] LanNetworkManager was not found.");
            return;
        }

        ConfigureDesktopEventSystem();

        var oldCanvas = manager.transform.Find("LAN Lobby Canvas");
        if (oldCanvas != null)
            Object.DestroyImmediate(oldCanvas.gameObject);

        var canvasObject = new GameObject("LAN Lobby Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(DesktopMouseUiFallback));
        canvasObject.transform.SetParent(manager.transform, false);
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280f, 720f);

        var panelObject = CreatePanel(canvasObject.transform, "LobbyPanel", new Vector2(680f, 880f), new Color(0.04f, 0.06f, 0.09f, 0.94f));
        var panelLayout = panelObject.AddComponent<VerticalLayoutGroup>();
        panelLayout.padding = new RectOffset(28, 28, 22, 22);
        panelLayout.spacing = 6f;
        panelLayout.childControlWidth = true;
        panelLayout.childControlHeight = false;

        CreateLabel(panelObject.transform, "Title", "MR 局域网房间", 30, Color.white, 48f);
        CreateLabel(panelObject.transform, "Description", "PC Host 创建房间；MR 客户端搜索或输入服务器地址。", 15, new Color(0.72f, 0.8f, 0.88f), 34f);
        CreateInput(panelObject.transform, "NicknameInput", "昵称", "玩家", 40f);
        CreateInput(panelObject.transform, "RoomInput", "房间名（Host）", "MR房间", 40f);
        CreateInput(panelObject.transform, "AddressInput", "服务器 IP", "127.0.0.1", 40f);
        CreateInput(panelObject.transform, "PortInput", "端口", "7777", 40f);

        var hostRow = CreateRow(panelObject.transform, "HostButtons");
        CreateButton(hostRow.transform, "CreateHost", "创建 Host 房间", 210f);
        CreateButton(hostRow.transform, "StartGame", "开始游戏", 160f);

        var clientRow = CreateRow(panelObject.transform, "ClientButtons");
        CreateButton(clientRow.transform, "SearchRooms", "搜索局域网房间", 210f);
        CreateButton(clientRow.transform, "Connect", "手动连接", 160f);

        CreateLabel(panelObject.transform, "RoomListTitle", "发现的房间", 18, Color.white, 30f);
        var roomList = new GameObject("RoomList", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
        roomList.transform.SetParent(panelObject.transform, false);
        roomList.GetComponent<LayoutElement>().preferredHeight = 90f;
        var roomLayout = roomList.GetComponent<VerticalLayoutGroup>();
        roomLayout.spacing = 4f; roomLayout.childControlWidth = true; roomLayout.childControlHeight = false;
        CreateButton(panelObject.transform, "RefreshRooms", "刷新房间列表", 180f);

        var readyRow = CreateRow(panelObject.transform, "ReadyButtons");
        CreateButton(readyRow.transform, "Ready", "准备", 130f);
        CreateButton(readyRow.transform, "CancelReady", "取消准备", 130f);
        CreateButton(readyRow.transform, "LeaveRoom", "离开房间", 130f);

        CreateLabel(panelObject.transform, "StatusText", "未连接", 16, new Color(1f, 0.86f, 0.45f), 42f);
        CreateLabel(panelObject.transform, "PlayersText", "玩家状态将在连接后显示", 16, new Color(0.75f, 0.92f, 0.8f), 72f);

        EditorSceneManager.MarkSceneDirty(scene);
        Selection.activeGameObject = canvasObject;
        EditorApplication.delayCall += () =>
        {
            Canvas.ForceUpdateCanvases();
            EditorSceneManager.SaveScene(scene);
        };
        Debug.Log("[MR Baoxiang] Scene UI built in SampleScene.");
    }

    private static void ConfigureDesktopEventSystem()
    {
        var eventSystem = Object.FindObjectOfType<EventSystem>();
        if (eventSystem == null)
            eventSystem = new GameObject("EventSystem", typeof(EventSystem)).GetComponent<EventSystem>();

        var xrModule = eventSystem.GetComponent<XRUIInputModule>();
        if (xrModule != null)
            Object.DestroyImmediate(xrModule);

        var inputSystemModule = eventSystem.GetComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
        if (inputSystemModule != null)
            Object.DestroyImmediate(inputSystemModule);

        if (eventSystem.GetComponent<StandaloneInputModule>() == null)
            eventSystem.gameObject.AddComponent<StandaloneInputModule>();
    }

    private static GameObject CreatePanel(Transform parent, string name, Vector2 size, Color color)
    {
        var panel = new GameObject(name, typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(parent, false);
        var rect = panel.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f); rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f); rect.sizeDelta = size;
        panel.GetComponent<Image>().color = color;
        return panel;
    }

    private static Text CreateLabel(Transform parent, string name, string content, int fontSize, Color color, float height)
    {
        var objectRoot = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(LayoutElement));
        objectRoot.transform.SetParent(parent, false);
        var layoutElement = objectRoot.GetComponent<LayoutElement>(); layoutElement.preferredHeight = height;
        var text = objectRoot.GetComponent<Text>();
        text.text = content; text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = fontSize; text.color = color; text.alignment = TextAnchor.MiddleLeft;
        text.horizontalOverflow = HorizontalWrapMode.Overflow; text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    private static InputField CreateInput(Transform parent, string name, string placeholderText, string value, float height)
    {
        var objectRoot = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(InputField), typeof(LayoutElement));
        objectRoot.transform.SetParent(parent, false);
        objectRoot.GetComponent<LayoutElement>().preferredHeight = height;
        objectRoot.GetComponent<Image>().color = new Color(0.12f, 0.16f, 0.22f, 1f);
        var input = objectRoot.GetComponent<InputField>(); input.text = value;
        var textObject = new GameObject("Text", typeof(RectTransform), typeof(Text)); textObject.transform.SetParent(objectRoot.transform, false);
        var textRect = textObject.GetComponent<RectTransform>(); textRect.anchorMin = Vector2.zero; textRect.anchorMax = Vector2.one; textRect.offsetMin = new Vector2(12, 0); textRect.offsetMax = new Vector2(-12, 0);
        var text = textObject.GetComponent<Text>(); text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); text.fontSize = 18; text.color = Color.white; text.alignment = TextAnchor.MiddleLeft; input.textComponent = text;
        var placeholderObject = new GameObject("Placeholder", typeof(RectTransform), typeof(Text)); placeholderObject.transform.SetParent(objectRoot.transform, false);
        var placeholderRect = placeholderObject.GetComponent<RectTransform>(); placeholderRect.anchorMin = Vector2.zero; placeholderRect.anchorMax = Vector2.one; placeholderRect.offsetMin = new Vector2(12, 0); placeholderRect.offsetMax = new Vector2(-12, 0);
        var placeholder = placeholderObject.GetComponent<Text>(); placeholder.text = placeholderText; placeholder.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); placeholder.fontSize = 18; placeholder.color = new Color(0.58f, 0.64f, 0.72f); placeholder.alignment = TextAnchor.MiddleLeft; input.placeholder = placeholder;
        return input;
    }

    private static GameObject CreateRow(Transform parent, string name)
    {
        var row = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement)); row.transform.SetParent(parent, false);
        row.GetComponent<LayoutElement>().preferredHeight = 42f; var layout = row.GetComponent<HorizontalLayoutGroup>(); layout.spacing = 10f; layout.childControlWidth = false; layout.childControlHeight = true; return row;
    }

    private static Button CreateButton(Transform parent, string name, string label, float width)
    {
        var objectRoot = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement)); objectRoot.transform.SetParent(parent, false);
        var layout = objectRoot.GetComponent<LayoutElement>(); layout.preferredWidth = width; layout.preferredHeight = 42f;
        objectRoot.GetComponent<Image>().color = new Color(0.16f, 0.34f, 0.52f, 1f);
        var textObject = new GameObject("Text", typeof(RectTransform), typeof(Text)); textObject.transform.SetParent(objectRoot.transform, false); var rect = textObject.GetComponent<RectTransform>(); rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
        var text = textObject.GetComponent<Text>(); text.text = label; text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); text.fontSize = 16; text.color = Color.white; text.alignment = TextAnchor.MiddleCenter; text.horizontalOverflow = HorizontalWrapMode.Overflow;
        return objectRoot.GetComponent<Button>();
    }
}
