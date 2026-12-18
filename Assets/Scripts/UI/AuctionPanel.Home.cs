using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class AuctionPanel
{
    private enum HomePage { Lobby, Loadout, Venues, Warehouse, Friends }
    private const int WarehouseRows = 6;
    private HomePage homePage;
    private AuctionProfile profile;
    private AuctionVenue[] venues = Array.Empty<AuctionVenue>();
    private AuctionWarehouse warehouse;
    private AuctionLot warehouseSelection;
    private GameObject homeRoot, venueRoot, warehouseRoot, queueRoot;
    private Text homeName, homeCash, homeAssets, homeStorage, homePlayTitle, venueBalance, queueHeading, queueTimer, queueSeats;
    private Text warehouseTitle, warehousePageNumber, warehouseMessage;
    private Button draftBack, clearLoadout, warehousePrevious, warehouseNext, sellSelected;
    private Button homeProfiles, homeNetwork;
    private GameObject onlineNotice;
    private Button reliefButton;
    private Text reliefLabel;
    private readonly Button[] venueChoices = new Button[3], warehouseRows = new Button[WarehouseRows];
    private readonly RawImage[] warehouseIcons = new RawImage[WarehouseRows];
    private RawImage homeAvatar;
    private readonly Text[] venueNames = new Text[3], venueDescriptions = new Text[3], venueFees = new Text[3];
    private Action<string, string> prepareRoom;
    private Action<AuctionMatchRequest> matchVenue;
    private Action<int> requestWarehouse;
    private Action<int, int> sellWarehouseItem;
    private readonly List<string> draftTools = new();
    private string draftRole, draftPack;
    private bool homeBusy, warehousePending;
    private string warehouseError;

    private void InitializeHome(Transform prep, Action<AuctionMatchRequest> beginMatch,
        Action<int> loadWarehouse, Action<int, int> sellLot, Action claimRelief)
    {
        matchVenue = beginMatch;
        requestWarehouse = loadWarehouse;
        sellWarehouseItem = sellLot;
        homeRoot = HomeSection("Personal lobby");
        var home = homeRoot.transform;
        var play = ActionButton(home, "", 24, 3, 418, 173, StartLoadout, Card, TextColor);
        var hero = Rect(play.transform, "Coffer key art", 0, 0, 418, 173).gameObject.AddComponent<RawImage>();
        hero.texture = Resources.Load<Texture2D>("AuctionLobbyKeyArt");
        hero.uvRect = new Rect(0, .085f, 1, .83f);
        hero.raycastTarget = false;
        if (hero.texture != null) play.targetGraphic = hero;
        else hero.enabled = false;
        Block(play.transform, "Gold edge", 0, 0, 418, 2, Gold);
        Block(play.transform, "Cyan edge", 0, 171, 418, 2, Teal);
        homePlayTitle = Label(play.transform, "单人竞拍", 18, 29, 177, 49, 32, TextColor);
        homePlayTitle.fontStyle = FontStyle.Bold;
        var playTab = Block(play.transform, "Start tab", 18, 103, 102, 40, Gold);
        SetSurface(playTab, buttonFace);
        Label(playTab.transform, "开始  ›", 0, 0, 102, 40, 22, Background, TextAnchor.MiddleCenter).fontStyle = FontStyle.Bold;

        var assetCard = Block(home, "Player and assets", 24, 186, 418, 109, Card);
        SetSurface(assetCard, buttonFace);
        homeAvatar = Avatar(assetCard.transform, Resources.Load<Texture2D>("AuctionRolePortraits"), 12, 10, 56);
        homeName = Label(assetCard.transform, "", 82, 7, 322, 30, 22, TextColor);
        Label(assetCard.transform, "金币", 83, 43, 55, 24, 18, Muted);
        homeCash = Label(assetCard.transform, "", 137, 33, 267, 44, 34, Gold);
        Block(assetCard.transform, "Balance divider", 12, 76, 394, 1, new Color32(72, 99, 111, 255));
        homeAssets = Label(assetCard.transform, "", 12, 80, 249, 26, 17, TextColor);
        homeStorage = Label(assetCard.transform, "", 261, 80, 145, 26, 17, Muted, TextAnchor.MiddleRight);
        reliefButton = ActionButton(home, "", 24, 304, 418, 42, claimRelief, Card, Teal, 20);
        reliefLabel = reliefButton.GetComponentInChildren<Text>();
        LobbyTile(home, "个人收藏", 24, 357, Gold, OpenWarehouse);
        homeProfiles = LobbyTile(home, "切换用户", 238, 357, Gold, OpenProfiles);
        LobbyTile(home, "返回本机", 238, 357, Teal, () => returnLocal?.Invoke());
        homeNetwork = LobbyTile(home, "局域网", 24, 430, Teal, () =>
        {
            if (localHome) openNetwork?.Invoke();
            else SwitchHome(HomePage.Friends);
        });
        LobbyTile(home, "在线模式", 238, 430, Muted, ShowOnlineNotice);

        draftBack = ActionButton(prep, "返回大厅", 322, 16, 120, 34, ReturnHome, Card, TextColor, 16);
        clearLoadout = ActionButton(prep, "清空道具", 24, 436, 154, 51, () =>
        {
            draftPack = null;
            draftTools.Clear();
            UpdateHome(homeBusy);
        }, Card, TextColor, 18);

        venueRoot = HomeSection("Venues");
        var market = venueRoot.transform;
        Label(market, "选择场次", 24, 14, 265, 46, 31, TextColor);
        ActionButton(market, "返回准备", 319, 19, 123, 35, () => SwitchHome(HomePage.Loadout), Card, TextColor, 17);
        venueBalance = Label(market, "", 24, 68, 418, 31, 18, Gold);
        for (var index = 0; index < venueChoices.Length; index++)
        {
            var slot = index;
            venueChoices[index] = ActionButton(market, "", 24, 118 + index * 117, 418, 101,
                () => PickVenue(slot), Card, TextColor);
            var choice = venueChoices[index].transform;
            var accent = Block(choice, "Venue accent", 17, 18, 4, 62, index == 0 ? Teal : index == 1 ? Gold : Alert);
            accent.raycastTarget = false;
            venueNames[index] = Label(choice, "", 33, 10, 204, 34, 23, TextColor);
            venueFees[index] = Label(choice, "", 248, 10, 152, 34, 20, Gold, TextAnchor.MiddleRight);
            venueDescriptions[index] = Label(choice, "", 33, 48, 359, 36, 17, Muted);
            venueDescriptions[index].horizontalOverflow = HorizontalWrapMode.Wrap;
        }
        Label(market, "同场真人优先，最多等待 20 秒", 24, 480, 418, 33, 17, Muted);

        queueRoot = HomeSection("Matchmaking");
        var queue = queueRoot.transform;
        queueHeading = Label(queue, "", 24, 45, 418, 52, 33, TextColor);
        queueTimer = Label(queue, "", 24, 128, 418, 82, 50, Gold, TextAnchor.MiddleCenter);
        queueSeats = Label(queue, "", 24, 222, 418, 47, 24, Teal, TextAnchor.MiddleCenter);
        Label(queue, "真人优先。倒计时结束，空位由人机补齐。", 24, 282, 418, 60, 19, Muted, TextAnchor.MiddleCenter);

        warehouseRoot = HomeSection("Warehouse");
        var store = warehouseRoot.transform;
        Label(store, "个人收藏", 24, 13, 270, 42, 31, TextColor);
        ActionButton(store, "返回大厅", 320, 18, 122, 34, ReturnHome, Card, TextColor, 17);
        warehouseTitle = Label(store, "", 24, 60, 418, 32, 19, Gold);
        warehouseMessage = Label(store, "", 24, 97, 418, 33, 17, Muted);
        var itemAtlas = Resources.Load<Texture2D>("AuctionItemIcons");
        for (var index = 0; index < warehouseRows.Length; index++)
        {
            var row = index;
            warehouseRows[index] = ActionButton(store, "", 24, 130 + index * 48, 418, 42,
                () => SelectWarehouseLot(row), Card, TextColor, 17);
            warehouseIcons[index] = AddItemIcon(warehouseRows[index].transform, itemAtlas, 12, 4, 34);
        }
        warehousePrevious = ActionButton(store, "上一页", 24, 424, 106, 32,
            () => requestWarehouse(warehouse.page - 1), Card, TextColor, 16);
        warehousePageNumber = Label(store, "", 139, 424, 188, 32, 16, Muted, TextAnchor.MiddleCenter);
        warehouseNext = ActionButton(store, "下一页", 336, 424, 106, 32,
            () => requestWarehouse(warehouse.page + 1), Card, TextColor, 16);
        sellSelected = ActionButton(store, "选择一件藏品", 24, 470, 418, 47, () =>
        {
            if (warehouseSelection != null && !homeBusy && !warehousePending)
                sellWarehouseItem(warehouseSelection.warehouseId, warehouse.page);
        }, Gold, Background, 19);
        AddRolePortraits();
        var blocker = Block(panel, "Online notice", 0, 0, 466, 714, new Color32(5, 10, 18, 220));
        blocker.raycastTarget = true;
        onlineNotice = blocker.gameObject;
        var sheet = Block(blocker.transform, "Notice sheet", 36, 235, 394, 222, Background);
        SetSurface(sheet, panelFace);
        Block(sheet.transform, "Notice edge", 15, 0, 364, 2, Gold);
        Label(sheet.transform, "在线模式", 0, 23, 394, 34, 21, Muted, TextAnchor.MiddleCenter);
        Label(sheet.transform, "暂未开放", 0, 68, 394, 50, 33, TextColor, TextAnchor.MiddleCenter).fontStyle = FontStyle.Bold;
        ActionButton(sheet.transform, "知道了", 92, 147, 210, 48, () => onlineNotice.SetActive(false), Gold, Background, 23);
        onlineNotice.SetActive(false);
    }

    private Button LobbyTile(Transform parent, string title, float x, float y, Color accent, Action action)
    {
        var tile = ActionButton(parent, title, x, y, 204, 61, action, Card, TextColor, 23);
        var label = tile.GetComponentInChildren<Text>();
        label.alignment = TextAnchor.MiddleLeft;
        label.rectTransform.anchoredPosition = new Vector2(19, 0);
        label.rectTransform.sizeDelta = new Vector2(157, 61);
        Block(tile.transform, "Tile edge", 0, 7, 3, 47, accent);
        Label(tile.transform, "›", 162, 0, 29, 61, 26, accent, TextAnchor.MiddleRight);
        return tile;
    }

    private void ShowOnlineNotice() => onlineNotice.SetActive(true);

    private GameObject HomeSection(string name)
    {
        var section = Rect(panel, name, 0, 124, 466, 521).gameObject;
        section.SetActive(false);
        return section;
    }

    public void SetHome(AuctionProfile data, AuctionVenue[] available = null)
    {
        if (data != null) profile = data;
        if (available != null) venues = available;
        UpdateHome(homeBusy);
    }

    private void RefreshHomeViews(bool visible, bool matching)
    {
        homeRoot.SetActive(visible && homePage == HomePage.Lobby);
        venueRoot.SetActive(visible && homePage == HomePage.Venues);
        warehouseRoot.SetActive(visible && homePage == HomePage.Warehouse);
        queueRoot.SetActive(matching);
        var editing = visible && homePage == HomePage.Loadout;
        draftBack.gameObject.SetActive(editing);
        clearLoadout.gameObject.SetActive(editing);
    }

    private void UpdateHome(bool busy)
    {
        homeBusy = busy;
        RefreshRelief();
        if (displayedRoom != null) { homePage = HomePage.Lobby; return; }
        if (profile != null)
        {
            homeName.text = profile.name;
            homeCash.text = Coins(profile.coins);
            homeAssets.text = $"总资产  {Coins(profile.coins + profile.storedValue)}";
            homeStorage.text = $"收藏  {profile.lotCount} 件";
        }
        if (homePage == HomePage.Loadout) RenderPreparation(Draft(), busy, 0, true);
        if (homePage == HomePage.Venues) RenderVenues();
        if (homePage == HomePage.Warehouse) RenderWarehouse();
    }

    public void RefreshRelief()
    {
        var today = AuctionLocalProfiles.Today;
        var used = profile?.reliefDay == today ? profile.reliefClaimed : 0;
        var low = profile != null && profile.coins < AuctionLocalProfiles.ReliefThreshold;
        var exhausted = used >= AuctionLocalProfiles.ReliefLimit;
        reliefButton.interactable = low && !exhausted && !homeBusy;
        var title = exhausted ? "今日已领完" : low ? "领取 20 万金币" : "余额低于 100 万可领取";
        reliefLabel.text = $"{title}  ·  今日 {used}/{AuctionLocalProfiles.ReliefLimit}";
    }

    private void ReturnHome()
    {
        warehouseSelection = null;
        showGuideLot(null);
        SwitchHome(HomePage.Lobby);
    }

    private void SwitchHome(HomePage page)
    {
        homePage = page;
        RefreshViews(true);
        UpdateHome(homeBusy);
    }

    private void StartLoadout()
    {
        draftRole = draftPack = null;
        draftTools.Clear();
        SwitchHome(HomePage.Loadout);
    }

    private AuctionSnapshot Draft()
    {
        var pack = guide?.packs?.FirstOrDefault(entry => entry.id == draftPack);
        var paid = pack?.price ?? 0;
        var tools = new List<AuctionToolStock>();
        foreach (var tool in guide?.tools ?? Array.Empty<AuctionGuideEntry>())
        {
            var singles = draftTools.Count(id => id == tool.id);
            var bundled = pack?.stock?.FirstOrDefault(stock => stock.id == tool.id)?.count ?? 0;
            tools.Add(new AuctionToolStock { id = tool.id, price = tool.price, count = singles + bundled });
            paid += singles * tool.price;
        }
        return new AuctionSnapshot { role = draftRole, pack = draftPack, gearSpent = paid, tools = tools.ToArray(),
            packs = guide?.packs?.Select(entry => new AuctionToolPack { id = entry.id, price = entry.price }).ToArray(),
            players = new[] { new AuctionPlayer { credits = (profile?.coins ?? 0) - paid } } };
    }

    private void ChangeLoadout(string action, string choice)
    {
        if (displayedRoom != null) { prepareRoom(action, choice); return; }
        if (homeBusy || homePage != HomePage.Loadout) return;
        if (action == "role") draftRole = choice;
        if (action == "pack") draftPack = choice;
        if (action == "buy") draftTools.Add(choice);
        UpdateHome(false);
    }

    private void ConfirmLoadout()
    {
        if (displayedRoom != null) prepareRoom(displayedRoom.ready ? "unready" : "ready", "");
        else if (!string.IsNullOrEmpty(draftRole)) SwitchHome(HomePage.Venues);
    }

    private void RenderVenues()
    {
        var remaining = Draft().players[0].credits;
        venueBalance.text = $"扣除已选道具后可用 {Coins(remaining)} 金币";
        for (var index = 0; index < venueChoices.Length; index++)
        {
            var visible = index < venues.Length;
            venueChoices[index].gameObject.SetActive(visible);
            if (!visible) continue;
            var venue = venues[index];
            venueNames[index].text = venue.name;
            venueFees[index].text = venue.fee == 0 ? "免费入场" : $"入场 {Coins(venue.fee)}";
            venueDescriptions[index].text = venue.description;
            venueChoices[index].interactable = !homeBusy && remaining >= venue.fee + 99;
        }
    }

    private void PickVenue(int index)
    {
        if (homeBusy || string.IsNullOrEmpty(draftRole) || index >= venues.Length) return;
        matchVenue(new AuctionMatchRequest { venue = venues[index].id, role = draftRole,
            pack = draftPack ?? "", tools = draftTools.ToArray() });
    }

    private void RenderQueue(AuctionSnapshot state, int seconds)
    {
        queueHeading.text = $"{state.venue} · 匹配中";
        queueTimer.text = $"{seconds:00} 秒";
        queueSeats.text = $"真人 {state.players.Length}/4 席";
    }

    private void OpenWarehouse()
    {
        warehouseSelection = null;
        SwitchHome(HomePage.Warehouse);
        requestWarehouse(0);
    }

    public void SetWarehouseLoading()
    {
        warehousePending = true;
        warehouseError = null;
        warehouseSelection = null;
        showGuideLot(null);
        UpdateHome(homeBusy);
    }

    public void SetWarehouse(AuctionWarehouse data)
    {
        warehouse = data;
        warehousePending = false;
        SetHome(data.profile);
    }

    public void WarehouseFailed(string error)
    {
        warehousePending = false;
        warehouseError = error;
        UpdateHome(homeBusy);
    }

    private void RenderWarehouse()
    {
        warehouseTitle.text = $"未售 {profile?.lotCount ?? 0} 件 · 估值 {Coins(profile?.storedValue ?? 0)} 金币";
        warehouseMessage.text = warehouseError ?? (warehousePending ? "正在打开仓库…" :
            (warehouse?.lots?.Length ?? 0) == 0 ? "拍到的红色藏品会存到这里" : "选择藏品可在桌边预览");
        for (var index = 0; index < warehouseRows.Length; index++)
        {
            var row = warehouseRows[index];
            var visible = !warehousePending && index < (warehouse?.lots?.Length ?? 0);
            row.gameObject.SetActive(visible);
            if (!visible) continue;
            var lot = warehouse.lots[index];
            row.interactable = !homeBusy;
            row.targetGraphic.color = warehouseSelection == lot ? new Color32(40, 92, 88, 255) : Card;
            warehouseIcons[index].uvRect = ItemTile(lot.model);
            row.GetComponentInChildren<Text>().text = $"{lot.name} · {TierLabels[lot.tier - 1]} · {Coins(lot.revealedValue)}";
        }
        warehousePageNumber.text = warehouse == null ? "" : $"{warehouse.page + 1} / {warehouse.pages} 页";
        warehousePrevious.interactable = !warehousePending && !homeBusy && (warehouse?.page ?? 0) > 0;
        warehouseNext.interactable = !warehousePending && !homeBusy && warehouse != null && warehouse.page + 1 < warehouse.pages;
        sellSelected.interactable = !homeBusy && !warehousePending && warehouseSelection != null;
        sellSelected.GetComponentInChildren<Text>().text = warehouseSelection == null ? "选择一件藏品" :
            $"出售此件 · {Coins(warehouseSelection.revealedValue)} 金币";
    }

    private void SelectWarehouseLot(int row)
    {
        if (warehousePending || warehouse == null || row >= warehouse.lots.Length) return;
        warehouseSelection = warehouse.lots[row];
        showGuideLot(warehouseSelection);
        RenderWarehouse();
    }

    private void AddRolePortraits()
    {
        var atlas = Resources.Load<Texture2D>("AuctionRolePortraits");
        if (atlas == null) return;
        for (var index = 0; index < roleChoices.Length; index++)
        {
            var button = roleChoices[index];
            var label = button.GetComponentInChildren<Text>();
            label.rectTransform.anchoredPosition = new Vector2(54, 0);
            label.rectTransform.sizeDelta = new Vector2(145, 51);
            label.fontSize = 14;
            var portrait = Rect(button.transform, "Role portrait", 5, 4, 43, 43).gameObject.AddComponent<RawImage>();
            portrait.texture = atlas;
            portrait.uvRect = PortraitTile(index);
            portrait.raycastTarget = false;
        }
    }

    private static Rect PortraitTile(int index, bool close = true) => close
        ? new Rect(index % 2 * .5f + .09f, (1 - index / 2) * .5f + .16f, .32f, .32f)
        : new Rect(index % 2 * .5f + .002f, (1 - index / 2) * .5f + .002f, .496f, .496f);
}
