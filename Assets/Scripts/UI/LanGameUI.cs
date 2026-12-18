using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// World-space in-game HUD. It follows the locally positioned table and is not networked.
/// </summary>
public sealed class LanGameUI : MonoBehaviour
{
    private Canvas canvas;
    private Text statusText;
    private Text playersText;
    private Button readyButton;
    private Button cancelButton;
    private Transform table;
    private LanSessionManager session;
    private float nextRefresh;
    private bool worldSpaceUi;

    private void Start()
    {
        session = LanSessionManager.Instance;
        table = GameObject.Find("MR Game Table")?.transform;
        BuildUi();
        if (session != null)
            session.StateChanged += Refresh;
        Refresh();
    }

    private void Update()
    {
        if (worldSpaceUi && table != null && canvas != null)
        {
            canvas.transform.position = table.position + new Vector3(0f, 0.85f, 0.25f);
            canvas.transform.rotation = Quaternion.Euler(58f, 180f, 0f);
        }

        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime + 0.25f;
            Refresh();
        }
    }

    private void BuildUi()
    {
        var canvasObject = new GameObject("MR Game HUD");
        canvasObject.transform.SetParent(transform, false);
        canvas = canvasObject.AddComponent<Canvas>();
        worldSpaceUi = Application.isMobilePlatform;
        canvas.renderMode = worldSpaceUi ? RenderMode.WorldSpace : RenderMode.ScreenSpaceOverlay;
        if (worldSpaceUi)
        {
            canvas.worldCamera = Camera.main;
            canvasObject.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 10f;
        }
        else
        {
            var scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
        }
        canvasObject.AddComponent<GraphicRaycaster>();
        if (worldSpaceUi)
            canvasObject.AddComponent<TrackedDeviceGraphicRaycaster>();

        var rect = canvas.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(720f, 360f);
        rect.localScale = Vector3.one * 0.0015f;

        var panelObject = new GameObject("HUD Panel", typeof(RectTransform), typeof(Image));
        panelObject.transform.SetParent(canvas.transform, false);
        var panelRect = panelObject.GetComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = Vector2.zero;
        panelObject.GetComponent<Image>().color = new Color(0.03f, 0.06f, 0.08f, 0.9f);

        var layout = panelObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(24, 24, 18, 18);
        layout.spacing = 6;
        layout.childControlWidth = true;
        layout.childControlHeight = false;

        CreateLabel(panelObject.transform, "MR 对局桌面", 26, Color.white, 42);
        statusText = CreateLabel(panelObject.transform, "", 16, new Color(1f, 0.86f, 0.45f), 36);
        playersText = CreateLabel(panelObject.transform, "", 16, new Color(0.75f, 0.92f, 0.8f), 120);
        var row = new GameObject("HUD Actions", typeof(RectTransform));
        row.transform.SetParent(panelObject.transform, false);
        var rowLayout = row.AddComponent<HorizontalLayoutGroup>();
        rowLayout.spacing = 8;
        rowLayout.childControlWidth = false;
        readyButton = CreateButton(row.transform, "准备", () => session?.SetReady(true), 150);
        cancelButton = CreateButton(row.transform, "取消准备", () => session?.SetReady(false), 150);
        CreateButton(row.transform, "离开房间", () => session?.LeaveSession(), 150);
    }

    private void Refresh()
    {
        if (session == null || statusText == null)
            return;

        statusText.text = session.LastStatus;
        var players = session.GetPlayers().ToList();
        playersText.text = players.Count == 0
            ? "等待玩家状态..."
            : string.Join("\n", players.Select(player =>
                $"{(player.IsReady.Value ? "[已准备]" : "[未准备]")} {GetPlayerName(player)}"));

        var localPlayer = session.GetLocalPlayer();
        var connected = session.IsListening && localPlayer != null;
        readyButton.gameObject.SetActive(!session.IsHost);
        cancelButton.gameObject.SetActive(!session.IsHost);
        readyButton.interactable = connected && !session.IsHost && !localPlayer.IsReady.Value;
        cancelButton.interactable = connected && !session.IsHost && localPlayer.IsReady.Value;
    }

    private static string GetPlayerName(LanPlayerState player)
    {
        var value = player.Nickname.Value.ToString();
        return string.IsNullOrWhiteSpace(value) ? $"玩家 {player.OwnerClientId}" : value;
    }

    private static Text CreateLabel(Transform parent, string content, int fontSize, Color color, float height)
    {
        var objectRoot = new GameObject("Label", typeof(RectTransform));
        objectRoot.transform.SetParent(parent, false);
        var rect = objectRoot.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        rect.sizeDelta = new Vector2(0, height);
        var text = objectRoot.AddComponent<Text>();
        text.text = content;
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = fontSize;
        text.color = color;
        text.alignment = TextAnchor.MiddleLeft;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        return text;
    }

    private static Button CreateButton(Transform parent, string label, UnityEngine.Events.UnityAction action, float width)
    {
        var objectRoot = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button));
        objectRoot.transform.SetParent(parent, false);
        objectRoot.GetComponent<RectTransform>().sizeDelta = new Vector2(width, 42);
        objectRoot.GetComponent<Image>().color = new Color(0.16f, 0.34f, 0.52f, 1f);
        var button = objectRoot.GetComponent<Button>();
        button.onClick.AddListener(action);
        var text = CreateLabel(objectRoot.transform, label, 16, Color.white, 42);
        text.alignment = TextAnchor.MiddleCenter;
        return button;
    }

    private void OnDestroy()
    {
        if (session != null)
            session.StateChanged -= Refresh;
    }
}
