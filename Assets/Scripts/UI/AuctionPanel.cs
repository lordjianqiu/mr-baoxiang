using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

public sealed partial class AuctionPanel
{
    private static readonly Color Background = new Color32(13, 23, 32, 255);
    private static readonly Color Card = new Color32(29, 47, 60, 255);
    private static readonly Color TextColor = new Color32(245, 240, 224, 255);
    private static readonly Color Muted = new Color32(199, 218, 218, 255);
    private static readonly Color Gold = new Color32(241, 195, 112, 255);
    private static readonly Color Teal = new Color32(108, 211, 183, 255);
    private static readonly Color Alert = new Color32(255, 145, 122, 255);
    private static readonly string[] TierLabels = { "白色", "绿色", "蓝色", "紫色", "金色", "红色" };
    private static readonly string[] ToolIds = { "scanner", "prism", "lens" };
    private static readonly string[] ShortToolNames = { "轮廓仪", "棱镜", "联鉴镜" };
    private static readonly string[] PackIds = { "survey", "color", "cross" };
    private static readonly string[] PackNames = { "测绘包", "鉴色包", "互证包" };
    private static readonly string[] RoleIds = { "surveyor", "curator", "appraiser", "seeker" };
    private static readonly string[] RoleDetails = { "测绘员\n首轮揭示 8 件轮廓", "鉴色师\n首轮揭示 8 件品质",
        "断代师\n紫+件数 · 第 3 轮看轮廓", "寻珍客\n首轮找大件 · 第 4 轮联鉴" };
    private readonly Font font;
    private readonly RectTransform panel;
    private readonly GameObject login, lobby, match, keypad, numeric, preparation;
    private readonly Text status, roomTitle, detail, heading, subheading, price, recent, codeText, modeText;
    private readonly Text roundClock, roundPriceLabel, roundEstimateLabel;
    private readonly Image matchClockTrack, matchClockFill;
    private readonly Image[] roundTicks = new Image[5];
    private readonly Text[] seats = new Text[4], seatRoles = new Text[4], seatStates = new Text[4], seatPrevious = new Text[4];
    private readonly Image[] seatCards = new Image[4];
    private readonly Image[] seatStrips = new Image[4];
    private readonly RawImage[] seatPortraits = new RawImage[4];
    private readonly Button[] buyTools = new Button[ToolIds.Length], useTools = new Button[ToolIds.Length];
    private readonly Button[] buyPacks = new Button[PackIds.Length];
    private readonly Text[] packPrices = new Text[PackIds.Length];
    private readonly Button[] roleChoices = new Button[RoleIds.Length];
    private readonly Text prepRoom, prepStatus, prepCredits, estimate;
    private readonly Button ready;
    private readonly Button scanMode;
    private readonly Button clueHistory;
    private readonly Button skipReveal;
    private readonly Button signIn, create, join, leave, bid, pass, fill, joinWithCode, submitNumber;
    private readonly InputField address, nickname, code;
    private readonly InputField number;
    private readonly Text numericLimits, numericError;
    private readonly Button previousNumber;
    private readonly Button[] bidMultipliers = new Button[4];
    private readonly Action<string, long> act;
    private readonly Sprite panelFace, buttonFace;
    private int numericRound, numericMinimum;
    private long numericMaximum, previousBid;
    private AuctionSnapshot displayedRoom;
    private int remainingSeconds;
    private bool pairScan = true;
    private bool earlierClues;
    private string questCode = "";

    public RectTransform Root { get; }
    public string ServerAddress => address.text;
    public string Nickname => nickname.text;
    public string RoomCode => code.text;

    public AuctionPanel(Transform parent, Camera camera, bool xr, string serverAddress, string playerName, bool questLogin,
        Action connect, Action createRoom, Action<string> joinRoom, Action fillRoom, Action leaveRoom,
        Action<string, long> act, Action<string, string> prepare, Action<string, string> useTool,
        Action recenter, Action<float> adjustTableHeight, Action loadGuide, Action<AuctionLot> previewGuideLot,
        Action<AuctionOutline> highlightGuideClue, Action<AuctionMatchRequest> beginMatch,
        Action<int> loadWarehouse, Action<int, int> sellLot, Action claimRelief, Action skipSettlement)
    {
        this.act = act;
        prepareRoom = prepare;
        panelFace = CreateSurface(15);
        buttonFace = CreateSurface(8);
        toolAtlas = Resources.Load<Texture2D>("AuctionToolIcons");
        font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Noto Sans CJK SC", "Noto Sans SC", "Arial" }, 25)
            ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var canvasObject = new GameObject("Auction interface", typeof(RectTransform), typeof(Canvas));
        Root = canvasObject.GetComponent<RectTransform>();
        Root.SetParent(parent, false);
        var canvas = canvasObject.GetComponent<Canvas>();
        canvas.worldCamera = camera;
        if (xr)
        {
            canvas.renderMode = RenderMode.WorldSpace;
            Root.sizeDelta = new Vector2(466, 714);
            Root.localScale = Vector3.one * .00135f;
            canvasObject.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 2f;
            canvasObject.AddComponent<TrackedDeviceGraphicRaycaster>();
        }
        else
        {
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1366, 768);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            canvasObject.AddComponent<GraphicRaycaster>();
            var dock = Block(Root, "Desktop sidebar", 0, 0, DesktopSidebarWidth, 0, new Color32(8, 16, 23, 255));
            dock.rectTransform.anchorMin = new Vector2(1, 0);
            dock.rectTransform.anchorMax = new Vector2(1, 1);
            dock.rectTransform.pivot = new Vector2(1, .5f);
            dock.rectTransform.anchoredPosition = Vector2.zero;
        }

        panel = Rect(Root, "Panel", 0, 0, 466, 714);
        panel.anchorMin = panel.anchorMax = xr ? new Vector2(.5f, .5f) : new Vector2(1f, .5f);
        panel.pivot = xr ? new Vector2(.5f, .5f) : new Vector2(1f, .5f);
        panel.anchoredPosition = xr ? Vector2.zero : new Vector2(-22, 0);
        var backdrop = panel.gameObject.AddComponent<Image>();
        SetSurface(backdrop, panelFace);
        backdrop.color = Background;
        if (!xr)
        {
            var shadow = Block(Root, "Panel shadow", 0, 0, 472, 720, new Color(.015f, .025f, .032f, .63f));
            SetSurface(shadow, panelFace);
            shadow.rectTransform.anchorMin = shadow.rectTransform.anchorMax = panel.anchorMin;
            shadow.rectTransform.pivot = panel.pivot;
            shadow.rectTransform.anchoredPosition = panel.anchoredPosition + new Vector2(3, -5);
            shadow.transform.SetSiblingIndex(panel.GetSiblingIndex());
        }
        Block(panel, "Gold rim", 24, 8, 418, 2, new Color32(180, 139, 76, 255));
        Block(panel, "Title accent", 24, 22, 4, 41, Gold);
        Label(panel, "宝匣拍卖行", 36, 20, 208, 52, 36, TextColor).fontStyle = FontStyle.Bold;
        Block(panel, "Brand rule", 24, 85, 100, 2, Teal);
        Block(panel, "Brand rule", 24, 91, 43, 2, Gold);
        Block(panel, "Divider", 24, 119, 418, 1, Card * 1.8f);
        if (xr)
        {
            ActionButton(panel, "重新摆桌", 352, 34, 90, 36, recenter, Card, TextColor, 17);
            ActionButton(panel, "降桌", 314, 76, 60, 34, () => adjustTableHeight(-.025f), Card, TextColor, 16);
            ActionButton(panel, "升桌", 382, 76, 60, 34, () => adjustTableHeight(.025f), Card, TextColor, 16);
        }

        login = Rect(panel, "Login", 0, 124, 466, 503).gameObject;
        var loginRoot = (RectTransform)login.transform;
        Label(loginRoot, "进入拍卖行", 24, 34, 418, 41, 29, TextColor);
        var usb = xr && Uri.TryCreate(serverAddress, UriKind.Absolute, out var endpoint) && endpoint.IsLoopback;
        modeText = Label(loginRoot, questLogin ? "使用当前 Quest 账号连接" : usb ? "局域网主机 · USB 联调" : "通过主机地址连接",
            25, 83, 415, 32, 21, Muted);
        Label(loginRoot, "服务端地址", 25, 152, 412, 29, 19, Muted);
        address = Input(loginRoot, "服务端地址", serverAddress, 24, 184, 418, 49, 180);
        Label(loginRoot, "昵称", 25, 258, 412, 29, 19, Muted);
        nickname = Input(loginRoot, "昵称", playerName, 24, 288, 418, 49, 18);
        address.readOnly = nickname.readOnly = xr;
        if (xr) address.interactable = nickname.interactable = false;
        signIn = ActionButton(loginRoot, "重新连接", 24, 374, 418, 53, connect, Gold, Background);

        lobby = Rect(panel, "Lobby", 0, 124, 466, 503).gameObject;
        var lobbyRoot = (RectTransform)lobby.transform;
        Label(lobbyRoot, "好友房", 24, 34, 418, 41, 29, TextColor);
        create = ActionButton(lobbyRoot, "创建盲拍房间", 24, 108, 418, 54, createRoom, Gold, Background);
        Label(lobbyRoot, "房间码", 24, 207, 418, 38, 21, Muted);
        code = Input(lobbyRoot, "5 位房间码", "", 24, 253, 418, 49, 5);
        if (xr) code.gameObject.SetActive(false);
        join = ActionButton(lobbyRoot, xr ? "输入房间码" : "加入房间", 24, xr ? 253 : 322, 418, 51,
            () => { if (xr) { lobby.SetActive(false); keypad.SetActive(true); } else joinRoom(code.text); }, Card, TextColor);
        ActionButton(lobbyRoot, "返回大厅", 24, 404, 418, 44, ReturnHome, Card, TextColor, 18);

        keypad = Rect(panel, "Room code keypad", 0, 124, 466, 503).gameObject;
        var keys = (RectTransform)keypad.transform;
        codeText = Label(keys, "房间码  _ _ _ _ _", 24, 18, 418, 45, 27, TextColor);
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        for (var index = 0; index < alphabet.Length; index++)
        {
            var key = alphabet[index];
            ActionButton(keys, key.ToString(), 24 + index % 8 * 53, 90 + index / 8 * 58, 47, 50,
                () => { if (questCode.Length < 5) questCode += key; UpdateCode(); }, Card, TextColor);
        }
        ActionButton(keys, "返回", 24, 334, 116, 51, () => { keypad.SetActive(false); lobby.SetActive(true); }, Card, TextColor);
        ActionButton(keys, "退格", 151, 334, 116, 51,
            () => { if (questCode.Length > 0) questCode = questCode.Substring(0, questCode.Length - 1); UpdateCode(); }, Card, TextColor);
        joinWithCode = ActionButton(keys, "加入", 278, 334, 164, 51, () => joinRoom(questCode), Gold, Background);

        preparation = Rect(panel, "Preparation", 0, 124, 466, 503).gameObject;
        var prepRoot = preparation.transform;
        prepRoom = Label(prepRoot, "", 24, 13, 418, 39, 25, Teal);
        prepStatus = Label(prepRoot, "", 24, 53, 418, 39, 19, Muted);
        Label(prepRoot, "选择角色", 24, 91, 418, 32, 21, TextColor);
        ActionButton(prepRoot, "角色图鉴", 323, 91, 119, 32,
            () => OpenGuide(1), Card, TextColor, 16);
        for (var index = 0; index < RoleIds.Length; index++)
        {
            var role = RoleIds[index];
            roleChoices[index] = ActionButton(prepRoot, RoleDetails[index], 24 + 214 * (index % 2),
                126 + 59 * (index / 2), 204, 51, () => ChangeLoadout("role", role), Card, TextColor, 16);
        }
        Label(prepRoot, "购买道具包或单件", 24, 240, 280, 30, 20, TextColor);
        ActionButton(prepRoot, "道具图鉴", 323, 240, 119, 32,
            () => OpenGuide(2), Card, TextColor, 16);
        prepCredits = Label(prepRoot, "", 24, 269, 418, 28, 18, Gold);
        for (var index = 0; index < PackIds.Length; index++)
        {
            var pack = PackIds[index];
            buyPacks[index] = ActionButton(prepRoot, PackNames[index], 24 + 142 * index, 302, 134, 65,
                () => ChangeLoadout("pack", pack), Card, TextColor, 15);
            AddPackContents(buyPacks[index], index);
            packPrices[index] = Label(buyPacks[index].transform, "", 0, 42, 134, 20, 15, Gold, TextAnchor.MiddleCenter);
        }
        for (var index = 0; index < ToolIds.Length; index++)
        {
            var tool = ToolIds[index];
            buyTools[index] = ActionButton(prepRoot, ShortToolNames[index], 24 + 142 * index, 375, 134, 48,
                () => ChangeLoadout("buy", tool), Card, TextColor, 15);
            var label = buyTools[index].GetComponentInChildren<Text>().rectTransform;
            label.anchoredPosition = new Vector2(39, 0);
            label.sizeDelta = new Vector2(90, 48);
            ToolIcon(buyTools[index].transform, index, 6, 8, 32);
        }
        fill = ActionButton(prepRoot, "补齐人机", 24, 436, 154, 51, fillRoom, Card, TextColor, 20);
        ready = ActionButton(prepRoot, "确认准备", 192, 436, 250, 51,
            ConfirmLoadout, Gold, Background);

        match = Rect(panel, "Match", 0, 124, 466, 503).gameObject;
        var matchRoot = (RectTransform)match.transform;
        roomTitle = Label(matchRoot, "", 24, 13, 212, 39, 20, Muted);
        clueHistory = ActionButton(matchRoot, "早期线索", 246, 16, 100, 34, () =>
        {
            earlierClues = !earlierClues;
            ShowClues(displayedRoom);
        }, Card, TextColor, 16);
        ActionButton(matchRoot, "查拍品", 354, 16, 88, 34, OpenMatchGuide, Card, TextColor, 16);
        var roundBand = Block(matchRoot, "Round dashboard", 24, 56, 418, 111, Card);
        SetSurface(roundBand, buttonFace);
        Block(roundBand.transform, "Live edge", 0, 8, 4, 94, Teal);
        heading = Label(roundBand.transform, "", 15, 4, 265, 43, 32, TextColor);
        heading.fontStyle = FontStyle.Bold;
        subheading = Label(roundBand.transform, "", 15, 48, 257, 27, 18, Muted);
        detail = Label(roundBand.transform, "", 15, 76, 258, 23, 17, TextColor);
        var clock = Block(roundBand.transform, "Clock well", 279, 9, 127, 86, Background);
        SetSurface(clock, buttonFace);
        roundClock = Label(clock.transform, "", 0, 4, 127, 52, 40, Gold, TextAnchor.MiddleCenter);
        roundClock.fontStyle = FontStyle.Bold;
        FitAmount(roundClock, 40);
        matchClockTrack = Block(clock.transform, "Clock track", 13, 63, 101, 4, new Color32(53, 82, 92, 255));
        matchClockFill = Block(matchClockTrack.transform, "Clock remaining", 0, 0, 101, 4, Teal);
        for (var step = 0; step < roundTicks.Length; step++)
            roundTicks[step] = Block(roundBand.transform, "Auction round", 15 + step * 52, 103, 44, 3, Muted);

        var estimateCard = Block(matchRoot, "Appraisal", 24, 175, 204, 61, Card);
        var priceCard = Block(matchRoot, "My offer", 238, 175, 204, 61, Card);
        SetSurface(estimateCard, buttonFace);
        SetSurface(priceCard, buttonFace);
        roundEstimateLabel = Label(estimateCard.transform, "已知估价", 12, 4, 180, 22, 16, Muted);
        roundPriceLabel = Label(priceCard.transform, "我的报价", 12, 4, 180, 22, 16, Muted);
        estimate = Label(estimateCard.transform, "", 12, 25, 180, 34, 27, Teal);
        price = Label(priceCard.transform, "", 12, 25, 180, 34, 27, Gold);
        FitAmount(estimate, 27);
        FitAmount(price, 27);

        scanMode = ActionButton(matchRoot, "补全扫描", 24, 488, 78, 32, () =>
        {
            pairScan = !pairScan;
            scanMode.GetComponentInChildren<Text>().text = pairScan ? "补全扫描" : "探索扫描";
        }, Card, TextColor, 16);

        var seatAtlas = Resources.Load<Texture2D>("AuctionRolePortraits");
        for (var seat = 0; seat < seats.Length; seat++)
        {
            var y = 246 + seat / 2 * 54;
            var x = 24 + seat % 2 * 214;
            seatCards[seat] = Block(matchRoot, "Seat " + (seat + 1), x, y, 204, 51, Card);
            SetSurface(seatCards[seat], buttonFace);
            seatStrips[seat] = Block(matchRoot, "Seat indicator", x + 1, y + 8, 3, 35, Muted);
            seatPortraits[seat] = Rect(matchRoot, "Seat portrait", x + 6, y + 6, 38, 38).gameObject.AddComponent<RawImage>();
            seatPortraits[seat].texture = seatAtlas;
            seatPortraits[seat].raycastTarget = false;
            seats[seat] = Label(matchRoot, "", x + 50, y + 1, 147, 23, 17, TextColor);
            seatRoles[seat] = Label(matchRoot, "", x + 50, y + 22, 57, 24, 15, Muted);
            seatStates[seat] = Label(matchRoot, "", x + 104, y + 17, 93, 23, 18, Teal, TextAnchor.MiddleRight);
            seatStates[seat].fontStyle = FontStyle.Bold;
            seatStates[seat].resizeTextForBestFit = true;
            seatStates[seat].resizeTextMinSize = 13;
            seatStates[seat].resizeTextMaxSize = 18;
            seatPrevious[seat] = Label(matchRoot, "", x + 89, y + 36, 108, 15, 14, Muted, TextAnchor.MiddleRight);
        }

        recent = Label(matchRoot, "", 24, 355, 418, 73, 17, Muted, TextAnchor.UpperLeft);
        recent.horizontalOverflow = HorizontalWrapMode.Wrap;
        BuildResultChart(matchRoot);
        skipReveal = ActionButton(matchRoot, "跳过揭露", 24, 430, 418, 54, skipSettlement, Gold, Background, 25);
        skipReveal.gameObject.SetActive(false);
        bid = ActionButton(matchRoot, "出价", 24, 428, 273, 51, () => OpenNumber(xr), Gold, Background, 27);
        pass = ActionButton(matchRoot, "本轮不出价", 307, 428, 135, 51, () => act("pass", 0), Card, TextColor, 18);
        for (var index = 0; index < ToolIds.Length; index++)
        {
            var tool = ToolIds[index];
            useTools[index] = ActionButton(matchRoot, "", 110 + index * 112, 487, 108, 34,
                () => useTool(tool, pairScan ? "pair" : "expand"), Card, TextColor, 20);
            var label = useTools[index].GetComponentInChildren<Text>().rectTransform;
            label.anchoredPosition = new Vector2(37, 0);
            label.sizeDelta = new Vector2(66, 34);
            ToolIcon(useTools[index].transform, index, 10, 3, 28);
        }

        numeric = Rect(panel, "Numeric entry", 0, 124, 466, 503).gameObject;
        var numericRoot = numeric.transform;
        Block(numericRoot, "Bid header edge", 24, 23, 3, 31, Gold);
        Label(numericRoot, "出价", 36, 16, 406, 47, 34, TextColor).fontStyle = FontStyle.Bold;
        numericLimits = Label(numericRoot, "", 24, 65, 418, 32, 19, Muted);
        number = Input(numericRoot, "输入整数", "", 24, 104, 288, 46, 16);
        previousNumber = ActionButton(numericRoot, "上轮报价", 324, 104, 118, 46,
            () => number.text = previousBid.ToString(CultureInfo.InvariantCulture), Card, Teal, 20);
        number.contentType = InputField.ContentType.IntegerNumber;
        number.readOnly = xr;
        number.interactable = !xr;
        const string digits = "123456789";
        for (var index = 0; index < digits.Length; index++)
        {
            var digit = digits[index];
            ActionButton(numericRoot, digit.ToString(), 24 + index % 3 * 144, 160 + index / 3 * 46, 130, 41,
                () => AppendDigits(digit.ToString()), Card, TextColor);
        }
        ActionButton(numericRoot, "0", 24, 298, 98, 41, () => AppendDigits("0"), Card, TextColor);
        ActionButton(numericRoot, "00", 131, 298, 98, 41, () => AppendDigits("00"), Card, TextColor);
        ActionButton(numericRoot, "退格", 238, 298, 98, 41,
            () => { if (number.text.Length > 0) number.text = number.text.Substring(0, number.text.Length - 1); }, Card, TextColor, 19);
        ActionButton(numericRoot, "清空", 345, 298, 97, 41, () => number.text = "", Card, TextColor, 19);
        var factors = new[] { 1.1m, 1.3m, 1.6m, 2m };
        for (var index = 0; index < factors.Length; index++)
        {
            var factor = factors[index];
            bidMultipliers[index] = ActionButton(numericRoot, "×" + factor.ToString(CultureInfo.InvariantCulture),
                24 + index * 107, 351, 98, 42, () => MultiplyBid(factor), Card, Teal, 22);
        }
        numericError = Label(numericRoot, "", 24, 399, 418, 31, 19, Muted);
        ActionButton(numericRoot, "返回", 24, 437, 121, 54, CloseNumber, Card, TextColor);
        submitNumber = ActionButton(numericRoot, "确认封存", 156, 437, 286, 54, SubmitNumber, Gold, Background);
        number.onValueChanged.AddListener(_ => UpdateNumber());
        numeric.SetActive(false);
        leave = ActionButton(panel, "离开房间", 308, 654, 134, 42, leaveRoom, Card, TextColor, 19);
        status = Label(panel, "", 24, 652, 266, 52, 17, Muted);
        status.horizontalOverflow = HorizontalWrapMode.Wrap;
        InitializeGuide(loadGuide, previewGuideLot, highlightGuideClue);
        InitializeHome(prepRoot, beginMatch, loadWarehouse, sellLot, claimRelief);
        BuildLotBubble(parent, camera, xr);
        UpdateCode();
    }

    public void Show(bool loggedIn, AuctionSnapshot state, bool busy, string message, int seconds, int latestClues,
        int settlementStep = -1, AuctionLot settlementFocus = null)
    {
        var newRound = state?.code != displayedRoom?.code || state?.round != displayedRoom?.round;
        var newPhase = state?.phase != displayedRoom?.phase;
        var newIntel = GuideClueCount(state) != GuideClueCount(displayedRoom);
        if (newRound) earlierClues = false;
        displayedRoom = state;
        remainingSeconds = seconds;
        var waiting = state?.phase == "waiting";
        var canBid = state?.CanSubmit == true && seconds > 0;
        if (numeric.activeSelf && (!loggedIn || !canBid || state.round != numericRound))
            numeric.SetActive(false);
        if (newPhase && settlementStep >= 0 && GuideOpen) HideGuide();
        RefreshViews(loggedIn);
        if (GuideOpen) UpdateGuideStatus(newRound || newIntel || newPhase);
        UpdateHome(busy);
        signIn.interactable = create.interactable = join.interactable = !busy;
        leave.interactable = !busy && state?.revealing != true;
        joinWithCode.interactable = !busy && questCode.Length == 5;
        status.text = message;
        if (numeric.activeSelf) UpdateNumber();
        if (state == null) return;
        if (waiting)
        {
            if (state.matching) RenderQueue(state, seconds);
            else RenderPreparation(state, busy, seconds);
            leave.GetComponentInChildren<Text>().text = state.matching ? "取消匹配" : "离开房间";
            return;
        }

        var auction = state.phase == "auction";
        var finished = state.phase == "finished";
        var uncovering = finished && settlementStep >= 0;
        skipReveal.gameObject.SetActive(uncovering);
        skipReveal.interactable = uncovering && !busy;
        recent.gameObject.SetActive(auction);
        resultChart.gameObject.SetActive(finished && !uncovering);
        roomTitle.text = $"{state.venue}  ·  {state.code}";
        for (var step = 0; step < roundTicks.Length; step++)
            roundTicks[step].color = step + 1 == state.round ? Gold :
                step < state.round ? Teal : new Color32(78, 112, 122, 255);
        matchClockTrack.enabled = (auction && !state.revealing) || uncovering;
        matchClockFill.enabled = matchClockTrack.enabled;
        clueHistory.gameObject.SetActive(auction && (state.clues?.Length ?? 0) > 3);
        if (auction)
        {
            heading.text = state.revealing ? "逐席揭晓" : "限时竞拍";
            var rule = state.threshold > 0 ? $"{state.threshold / 10m:0.#} 倍提前成交" : "同价看上轮";
            subheading.text = $"第 {state.round} 轮  ·  {rule}";
            var me = state.players[state.yourSeat];
            var locked = 0;
            foreach (var player in state.players)
                if (player.locked) locked++;
            var lastBid = GetLastBid(state, state.yourSeat);
            detail.text = state.revealing
                ? (state.RevealedBidCount == 0 ? "报价已封存，马上揭晓" : $"已揭晓 {state.RevealedBidCount}/{state.players.Length} 席")
                : $"已提交 {locked}/{state.players.Length} 席";
            detail.color = state.revealing ? Gold : TextColor;
            roundClock.text = state.revealing ? $"{state.RevealedBidCount}/{state.players.Length}" : $"{seconds / 60:00}:{seconds % 60:00}";
            roundClock.color = !state.revealing && seconds <= 5 ? Alert : Gold;
            var time = Mathf.Clamp01(seconds * 1000f / Mathf.Max(state.roundDurationMs, 1));
            matchClockFill.rectTransform.sizeDelta = new Vector2(101f * time, 4f);
            matchClockFill.color = seconds <= 5 ? Alert : Teal;
            roundPriceLabel.text = !state.revealing && !me.locked && lastBid > 0 ? "我的上轮报价" : "我的报价";
            price.text = state.revealing ? "已封存" : me.locked ? Quote(state.yourBid) : lastBid > 0 ? Coins(lastBid) : "待出价";
            roundEstimateLabel.text = latestClues > 0 ? $"已知估价下限  ·  +{latestClues} 线索" : "已知估价下限";
            estimate.text = Coins(state.intel?.estimate ?? 0);
            ShowClues(state);
        }
        else if (uncovering)
        {
            var total = state.lots?.Length ?? 0;
            heading.text = settlementFocus == null ? "全桌轮廓" : "逐件揭露";
            subheading.text = $"共 {total} 件藏品";
            detail.color = settlementFocus == null ? Muted : GuideTints[Mathf.Clamp(settlementFocus.tier - 1, 0, GuideTints.Length - 1)];
            detail.text = settlementFocus == null ? "准备揭露" : $"{TierLabels[Mathf.Clamp(settlementFocus.tier - 1, 0, TierLabels.Length - 1)]} · {settlementFocus.width}×{settlementFocus.depth}";
            roundClock.text = $"{settlementStep}/{total}";
            roundClock.color = Gold;
            matchClockFill.rectTransform.sizeDelta = new Vector2(101f * settlementStep / Mathf.Max(1, total), 4);
            matchClockFill.color = detail.color;
            roundEstimateLabel.text = "当前拍品";
            estimate.text = settlementFocus?.name ?? "—";
            estimate.color = TextColor;
            roundPriceLabel.text = "拍品价格";
            price.text = settlementFocus == null ? "—" : Coins(settlementFocus.revealedValue);
        }
        else if (finished)
        {
            heading.text = state.early ? $"第 {state.round} 轮提前成交" : "开箱结果";
            subheading.text = $"清点 {state.lots?.Length ?? 0} 件  ·  总估值 {Coins(state.valuedAt)} 金币";
            detail.color = TextColor;
            detail.text = state.winnerSeat == state.yourSeat ? "你拍下了整桌藏品" :
                state.winnerSeat >= 0 ? $"整桌归 {SeatName(state.players[state.winnerSeat])}" :
                state.result == "tie" ? "最高价两轮并列 · 流拍" : "本桌流拍";
            if (state.result == "previous") detail.text += " · 上轮价胜";
            roundClock.text = state.winnerSeat >= 0 ? "成交" : "流拍";
            roundClock.color = state.winnerSeat >= 0 ? Gold : Muted;
            roundPriceLabel.text = "成交价";
            price.text = state.winnerSeat >= 0 ? Coins(state.paid) : "—";
            var yourCost = state.gearSpent + state.entryFee;
            var yourNet = (state.winnerSeat == state.yourSeat ? state.valuedAt - state.paid : 0) - yourCost;
            roundEstimateLabel.text = "本局净收益";
            estimate.text = $"{(yourNet > 0 ? "+" : "")}{Coins(yourNet)}";
            estimate.color = yourNet < 0 ? Alert : Teal;
            ShowResultChart(state);
        }
        for (var seat = 0; seat < seats.Length; seat++)
        {
            var player = seat < state.players.Length ? state.players[seat] : null;
            var visibleBid = seat < state.RevealedBidCount ? state.revealBids[seat] : null;
            var focus = (state.revealing && state.RevealedBidCount == seat + 1) || (finished && state.winnerSeat == seat);
            var role = player == null ? -1 : Array.IndexOf(RoleIds, player.role);
            seatPortraits[seat].enabled = role >= 0 && seatPortraits[seat].texture != null;
            if (role >= 0) seatPortraits[seat].uvRect = PortraitTile(role);
            seats[seat].text = player == null ? $"座位 {seat + 1} · 空" :
                $"{seat + 1}  {(seat == state.yourSeat ? "你" : SeatName(player))}";
            seatRoles[seat].text = role >= 0 ? RoleDetails[role].Split('\n')[0] : "";
            seatStates[seat].text = player == null ? "" : finished ? Quote(player.finalOffer) :
                visibleBid != null ? BidResult(visibleBid) : state.revealing ? "待揭晓" :
                player.left ? "已离席" : player.locked ? "已提交" : "待出价";
            seatStates[seat].color = focus ? Gold : player?.locked == true || finished ? Teal : Muted;
            seatPrevious[seat].text = auction && !state.revealing && seat < (state.lastBids?.Length ?? 0)
                ? $"上轮 {BidResult(state.lastBids[seat])}" : "";
            seatCards[seat].color = focus ? new Color32(100, 74, 39, 255) :
                player?.locked == true ? new Color32(34, 85, 78, 255) : Card;
            seatStrips[seat].color = focus ? Gold : player?.locked == true ? Teal : new Color32(73, 98, 117, 255);
        }

        bid.gameObject.SetActive(auction);
        pass.gameObject.SetActive(auction);
        scanMode.gameObject.SetActive(auction && CountTools(state) > 0);
        scanMode.interactable = canBid && !busy && !state.toolUsed;
        for (var index = 0; index < useTools.Length; index++)
        {
            var stock = GetTool(state, index);
            useTools[index].gameObject.SetActive(auction);
            useTools[index].interactable = canBid && !busy && !state.toolUsed && (stock?.count ?? 0) > 0;
            useTools[index].GetComponentInChildren<Text>().text = $"×{stock?.count ?? 0}";
        }
        bid.interactable = pass.interactable = canBid && !busy;
        leave.GetComponentInChildren<Text>().text = finished ? "返回大厅" : "离开房间";
        if (auction) estimate.color = Teal;
    }

    private void RefreshViews(bool loggedIn)
    {
        if (!loggedIn && GuideOpen) HideGuide();
        var waiting = displayedRoom?.phase == "waiting";
        var overlay = numeric.activeSelf || GuideOpen || ProfilesOpen;
        login.SetActive(!loggedIn && !overlay);
        if (!loggedIn || displayedRoom != null || GuideOpen) keypad.SetActive(false);
        var homeReady = loggedIn && displayedRoom == null && !overlay && !keypad.activeSelf;
        lobby.SetActive(homeReady && homePage == HomePage.Friends);
        preparation.SetActive(!overlay && ((waiting && !displayedRoom.matching) || (homeReady && homePage == HomePage.Loadout)));
        match.SetActive(displayedRoom != null && !waiting && !overlay);
        leave.gameObject.SetActive(displayedRoom != null && !overlay);
        guideEntry.gameObject.SetActive(loggedIn && !overlay);
        RefreshHomeViews(homeReady, waiting && displayedRoom.matching && !overlay);
    }

    private void RenderPreparation(AuctionSnapshot state, bool busy, int seconds, bool draft = false)
    {
        var data = state.players[state.yourSeat];
        var missing = 4 - state.players.Length;
        prepRoom.text = draft ? "竞拍准备" : $"准备房间 {state.code}  ·  {state.players.Length}/4";
        prepStatus.text = draft ? "选一位角色，道具选带" : missing > 0 ? $"{seconds} 秒后自动补齐 · 可分享房间码" :
            $"准备完毕即开局 · {seconds} 秒后自动开始";
        var purchased = CountTools(state);
        prepCredits.text = $"余额 {Coins(data.credits)}  ·  {purchased}/5 件  ·  每轮限用 1 件";
        for (var index = 0; index < roleChoices.Length; index++)
        {
            var selected = state.role == RoleIds[index];
            roleChoices[index].targetGraphic.color = selected ? new Color32(40, 92, 88, 255) : Card;
            roleChoices[index].interactable = !busy && !state.ready;
        }
        for (var index = 0; index < buyPacks.Length; index++)
        {
            var pack = state.packs == null ? null : Array.Find(state.packs, entry => entry.id == PackIds[index]);
            var selected = state.pack == PackIds[index];
            buyPacks[index].interactable = !busy && !state.ready && string.IsNullOrEmpty(state.pack)
                && purchased <= 2 && pack != null && pack.price <= data.credits;
            buyPacks[index].targetGraphic.color = selected ? new Color32(40, 92, 88, 255) : Card;
            ShowPackContents(index);
            packPrices[index].text = selected ? "已购买" : Coins(pack?.price ?? 0);
        }
        for (var index = 0; index < buyTools.Length; index++)
        {
            var stock = GetTool(state, index);
            buyTools[index].interactable = !busy && !state.ready && purchased < 5 && stock != null && stock.price <= data.credits;
            buyTools[index].GetComponentInChildren<Text>().text = $"{ShortToolNames[index]} ×{stock?.count ?? 0}\n{Coins(stock?.price ?? 0)}";
        }
        fill.gameObject.SetActive(!draft && state.yourSeat == 0 && missing > 0);
        fill.interactable = !busy;
        ready.GetComponentInChildren<Text>().text = draft ? "选择场次" : state.ready ? "取消准备" : "确认准备";
        ready.interactable = !busy && (!draft || !string.IsNullOrEmpty(state.role));
    }

    private static int CountTools(AuctionSnapshot state)
    {
        var count = 0;
        if (state.tools != null)
            foreach (var stock in state.tools) count += stock.count;
        return count;
    }

    private static AuctionToolStock GetTool(AuctionSnapshot state, int index) =>
        state.tools == null ? null : Array.Find(state.tools, tool => tool.id == ToolIds[index]);

    private static string SeatName(AuctionPlayer player) => player.isBot ? player.name + "（人机）" : player.name;

    private static void FitAmount(Text text, int size)
    {
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 15;
        text.resizeTextMaxSize = size;
        text.fontStyle = FontStyle.Bold;
    }

    private static string Coins(long amount) => amount.ToString("N0", CultureInfo.InvariantCulture);

    private static string Quote(long amount) => amount > 0 ? Coins(amount) : "未出价";

    private static string BidResult(AuctionClosedBid entry) => entry.action == "timeout" ? "超时" :
        entry.action == "left" ? "已离席" : Quote(entry.bid);

    private static long GetLastBid(AuctionSnapshot state, int seat) =>
        (state.lastBids?.Length ?? 0) > seat ? state.lastBids[seat].bid : 0;

    private void ShowClues(AuctionSnapshot state)
    {
        var clues = state.clues ?? Array.Empty<string>();
        var count = Math.Min(3, clues.Length);
        var start = earlierClues ? 0 : clues.Length - count;
        recent.text = string.Join("\n", clues, start, count);
        if ((state.intel?.reports?.Length ?? 0) > 0) recent.text += "\n" + state.intel.reports[0];
        clueHistory.GetComponentInChildren<Text>().text = earlierClues ? "最新线索" : "早期线索";
    }

    private void OpenNumber(bool xr)
    {
        numericRound = displayedRoom.round;
        numericMinimum = displayedRoom.minBid;
        numericMaximum = displayedRoom.players[displayedRoom.yourSeat].credits;
        previousBid = GetLastBid(displayedRoom, displayedRoom.yourSeat);
        numeric.SetActive(true);
        number.text = "";
        RefreshViews(true);
        UpdateNumber();
        if (!xr) number.ActivateInputField();
    }

    private void AppendDigits(string digits)
    {
        if (number.text.Length + digits.Length <= number.characterLimit) number.text += digits;
    }

    private void MultiplyBid(decimal factor)
    {
        if (!TryDraftBid(out var value)) return;
        var product = decimal.Ceiling(value * factor).ToString("0", CultureInfo.InvariantCulture);
        if (product.Length <= number.characterLimit) number.text = product;
        else numericError.text = "计算结果超出最大位数";
    }

    private bool TryDraftBid(out long value) => long.TryParse(number.text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
        && value > 0;

    private bool TryNumber(out long value) => TryDraftBid(out value)
        && value >= numericMinimum && value <= numericMaximum;

    private void UpdateNumber()
    {
        numericLimits.text = $"第 {numericRound} 轮 · {remainingSeconds} 秒 · {Coins(numericMinimum)}–{Coins(numericMaximum)} 金币";
        var valid = TryNumber(out var value);
        numericError.text = valid ? $"封存 {Coins(value)} 金币，轮末一同揭晓" : number.text.Length == 0
            ? "请输入本轮金额" : "出价须在最低价与余额之间";
        previousNumber.interactable = previousBid > 0;
        var hasDraft = TryDraftBid(out _);
        foreach (var button in bidMultipliers) button.interactable = hasDraft;
        submitNumber.interactable = valid;
    }

    private void SubmitNumber()
    {
        if (!TryNumber(out var value)) return;
        CloseNumber();
        act("bid", value);
    }

    private void CloseNumber()
    {
        numeric.SetActive(false);
        RefreshViews(true);
    }

    private void UpdateCode()
    {
        codeText.text = "房间码  " + questCode.PadRight(5, '_');
        joinWithCode.interactable = questCode.Length == 5;
    }

    private static RectTransform Rect(Transform parent, string name, float x, float y, float width, float height)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
        return rect;
    }

    private static Image Block(Transform parent, string name, float x, float y, float width, float height, Color color)
    {
        var image = Rect(parent, name, x, y, width, height).gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private Text Label(Transform parent, string value, float x, float y, float width, float height, int size, Color color,
        TextAnchor align = TextAnchor.MiddleLeft)
    {
        var text = Rect(parent, "Label", x, y, width, height).gameObject.AddComponent<Text>();
        text.font = font;
        text.fontSize = size;
        text.color = color;
        text.alignment = align;
        text.raycastTarget = false;
        text.supportRichText = false;
        text.text = value;
        return text;
    }

    private Button ActionButton(Transform parent, string value, float x, float y, float width, float height,
        Action action, Color fill, Color textColor, int size = 22)
    {
        var image = Block(parent, value, x, y, width, height, fill);
        SetSurface(image, buttonFace);
        image.raycastTarget = true;
        var button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(() => action());
        var colors = button.colors;
        colors.disabledColor = new Color(.66f, .72f, .72f, .47f);
        colors.highlightedColor = new Color(1.13f, 1.13f, 1.13f, 1f);
        colors.pressedColor = new Color(.82f, .85f, .85f, 1f);
        colors.fadeDuration = .09f;
        button.colors = colors;
        Label(image.transform, value, 0, 0, width, height, size, textColor, TextAnchor.MiddleCenter);
        return button;
    }

    private InputField Input(Transform parent, string placeholder, string value, float x, float y, float width, float height, int limit)
    {
        var image = Block(parent, placeholder, x, y, width, height, Card);
        SetSurface(image, buttonFace);
        image.raycastTarget = true;
        var input = image.gameObject.AddComponent<InputField>();
        input.targetGraphic = image;
        input.textComponent = Label(image.transform, "", 13, 0, width - 26, height, 23, TextColor);
        input.placeholder = Label(image.transform, placeholder, 13, 0, width - 26, height, 22, Muted);
        input.characterLimit = limit;
        input.text = value;
        return input;
    }

    private static void SetSurface(Image image, Sprite surface)
    {
        image.sprite = surface;
        image.type = Image.Type.Sliced;
    }

    private static Sprite CreateSurface(int radius)
    {
        const int size = 48;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var pixels = new Color32[size * size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var corner = new Vector2(Mathf.Max(0, Mathf.Abs(x + .5f - size * .5f) - (size * .5f - radius)),
                    Mathf.Max(0, Mathf.Abs(y + .5f - size * .5f) - (size * .5f - radius)));
                var alpha = Mathf.Clamp01(radius + .25f - corner.magnitude);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255f * alpha));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        var border = radius + 1f;
        return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f), 100,
            0, SpriteMeshType.FullRect, new Vector4(border, border, border, border));
    }

    public void Dispose()
    {
        UnityEngine.Object.Destroy(panelFace.texture);
        UnityEngine.Object.Destroy(buttonFace.texture);
        UnityEngine.Object.Destroy(panelFace);
        UnityEngine.Object.Destroy(buttonFace);
    }
}
