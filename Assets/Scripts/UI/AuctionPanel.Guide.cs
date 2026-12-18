using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class AuctionPanel
{
    private const int GuideRows = 5;
    private static readonly string[] GuideTabs = { "藏品", "角色", "道具" };
    private static readonly Color32[] GuideTints = { new(204, 208, 204, 255), new(97, 192, 134, 255),
        new(104, 161, 223, 255), new(174, 124, 213, 255), new(239, 183, 87, 255), new(224, 93, 103, 255) };

    private AuctionGuide guide;
    private Action fetchGuide;
    private Action<AuctionLot> showGuideLot;
    private Action<AuctionOutline> showGuideClue;
    private GameObject guideRoot, guideList, guideDetails, guideFilters;
    private RectTransform footprint;
    private RawImage guidePortrait;
    private Texture2D guideLotAtlas, guideRoleAtlas;
    private Button guideEntry, tierFilter, sizeFilter, clueFilter, guidePrevious, guideNext, guideRetry;
    private readonly Button[] guideCategory = new Button[GuideTabs.Length];
    private readonly Button[] guideRows = new Button[GuideRows];
    private readonly Image[] guideRowSwatches = new Image[GuideRows];
    private readonly RawImage[] guideItemIcons = new RawImage[GuideRows];
    private readonly Text[] guideRowNames = new Text[GuideRows], guideRowFacts = new Text[GuideRows];
    private Text guideStatus, guideNote, guidePageNumber, guideName, guideSummary, guideDescription;
    private int guideTab, guidePage, guideTier, guideSize, guideClue = -1;
    private int[] guideSizes = Array.Empty<int>();
    private AuctionLot[] matchingLots = Array.Empty<AuctionLot>();
    private AuctionGuideEntry[] matchingEntries = Array.Empty<AuctionGuideEntry>();
    private string guideError;
    private bool GuideOpen => guideRoot != null && guideRoot.activeSelf;

    private void InitializeGuide(Action load, Action<AuctionLot> preview, Action<AuctionOutline> highlight)
    {
        fetchGuide = load;
        showGuideLot = preview;
        showGuideClue = highlight;
        guideEntry = ActionButton(panel, "图鉴", 250, 34, 88, 36, () => OpenGuide(guideTab), Card, TextColor, 18);
        guideRoot = Rect(panel, "Guide", 0, 124, 466, 521).gameObject;
        var root = guideRoot.transform;
        Label(root, "图鉴", 24, 12, 238, 41, 30, TextColor);
        ActionButton(root, "关闭", 348, 16, 94, 36, () => { HideGuide(); RefreshViews(true); }, Card, TextColor, 18);
        guideStatus = Label(root, "", 24, 54, 418, 32, 18, Gold);
        for (var index = 0; index < GuideTabs.Length; index++)
        {
            var tab = index;
            guideCategory[index] = ActionButton(root, GuideTabs[index], 24 + index * 142, 91, 134, 40,
                () => SelectGuideTab(tab), Card, TextColor, 18);
        }

        guideList = Rect(root, "Guide list", 0, 0, 466, 521).gameObject;
        var list = guideList.transform;
        guideFilters = Rect(list, "Guide filters", 0, 140, 466, 50).gameObject;
        tierFilter = ActionButton(guideFilters.transform, "全部品质", 24, 5, 134, 37, AdvanceGuideTier, Card, TextColor, 17);
        sizeFilter = ActionButton(guideFilters.transform, "全部尺寸", 166, 5, 134, 37, AdvanceGuideSize, Card, TextColor, 17);
        clueFilter = ActionButton(guideFilters.transform, "按已知线索", 308, 5, 134, 37, AdvanceGuideClue, Card, TextColor, 16);
        guideNote = Label(list, "", 24, 187, 418, 36, 17, Muted);
        guideLotAtlas = Resources.Load<Texture2D>("AuctionItemIcons");
        for (var index = 0; index < guideRows.Length; index++)
        {
            var row = index;
            guideRows[index] = ActionButton(list, "", 24, 226 + index * 49, 418, 44,
                () => OpenGuideRow(row), Card, TextColor, 16);
            var card = guideRows[index].transform;
            guideRowSwatches[index] = Block(card, "Quality", 10, 10, 3, 24, Teal);
            guideItemIcons[index] = AddItemIcon(card, guideLotAtlas, 21, 4, 36);
            guideRowNames[index] = Label(card, "", 23, 0, 221, 44, 19, TextColor);
            guideRowFacts[index] = Label(card, "", 242, 0, 158, 44, 16, Muted, TextAnchor.MiddleRight);
        }
        guidePrevious = ActionButton(list, "上一页", 24, 480, 108, 38, () => TurnGuidePage(-1), Card, TextColor, 17);
        guidePageNumber = Label(list, "", 138, 480, 190, 38, 16, Muted, TextAnchor.MiddleCenter);
        guideNext = ActionButton(list, "下一页", 334, 480, 108, 38, () => TurnGuidePage(1), Card, TextColor, 17);
        guideRetry = ActionButton(list, "重新加载", 24, 244, 198, 46, RequestGuide, Gold, Background, 19);

        guideDetails = Rect(root, "Guide details", 0, 0, 466, 521).gameObject;
        var details = guideDetails.transform;
        guideName = Label(details, "", 24, 150, 418, 45, 27, TextColor);
        guideSummary = Label(details, "", 24, 196, 418, 37, 20, Gold);
        guideDescription = Label(details, "", 24, 248, 418, 120, 20, TextColor, TextAnchor.UpperLeft);
        guideDescription.horizontalOverflow = HorizontalWrapMode.Wrap;
        guidePortrait = Rect(details, "Guide illustration", 24, 374, 95, 95).gameObject.AddComponent<RawImage>();
        guideRoleAtlas = Resources.Load<Texture2D>("AuctionRolePortraits");
        guidePortrait.raycastTarget = false;
        ActionButton(details, "返回列表", 24, 480, 418, 38, ShowGuideList, Card, TextColor, 18);
        guideRoot.SetActive(false);
        guideEntry.gameObject.SetActive(false);
    }

    public void SetGuide(AuctionGuide data)
    {
        guide = data;
        guideSizes = data?.lots?.Select(lot => lot.width * 10 + lot.depth).Distinct().OrderBy(size => size).ToArray()
            ?? Array.Empty<int>();
        guideError = null;
        if (GuideOpen) RenderGuideList();
    }

    public void GuideFailed(string error)
    {
        guideError = error;
        if (GuideOpen) RenderGuideList();
    }

    private void OpenGuide(int tab, bool useClue = false)
    {
        guideRoot.SetActive(true);
        guideTab = tab;
        guidePage = guideTier = guideSize = 0;
        guideClue = -1;
        if (useClue) ApplyGuideClue(0);
        RefreshViews(true);
        ShowGuideList();
        UpdateGuideStatus(false);
        if (guide == null) RequestGuide();
    }

    private void OpenMatchGuide() => OpenGuide(0, displayedRoom?.phase == "auction");

    private void HideGuide()
    {
        guideRoot.SetActive(false);
        showGuideLot(null);
        showGuideClue(null);
    }

    private void RequestGuide()
    {
        guideError = null;
        RenderGuideList();
        fetchGuide();
    }

    private void SelectGuideTab(int tab)
    {
        guideTab = tab;
        guidePage = 0;
        ShowGuideList();
    }

    private void ShowGuideList()
    {
        showGuideLot(null);
        guideDetails.SetActive(false);
        guideList.SetActive(true);
        RenderGuideList();
    }

    private void RenderGuideList()
    {
        for (var tab = 0; tab < guideCategory.Length; tab++)
            guideCategory[tab].targetGraphic.color = tab == guideTab ? new Color32(40, 92, 88, 255) : Card;

        var lotTab = guideTab == 0;
        guideFilters.SetActive(lotTab && guide != null);
        guideRetry.gameObject.SetActive(guideError != null);
        var clues = lotTab ? VisibleGuideClues() : new List<GuideClue>();
        showGuideClue(guideClue >= 0 && guideClue < clues.Count ? clues[guideClue].Outline : null);
        if (lotTab)
        {
            tierFilter.GetComponentInChildren<Text>().text = guideTier == 0 ? "全部品质" : TierLabels[guideTier - 1];
            sizeFilter.GetComponentInChildren<Text>().text = guideSize == 0 ? "全部尺寸" : $"{guideSize / 10}×{guideSize % 10}";
            clueFilter.interactable = clues.Count > 0;
            clueFilter.GetComponentInChildren<Text>().text = guideClue < 0 ? "按已知线索" : $"线索 {guideClue + 1}/{clues.Count} ›";
            matchingLots = guide?.lots?.Where(lot => (guideTier == 0 || lot.tier == guideTier) &&
                (guideSize == 0 || lot.width * 10 + lot.depth == guideSize)).ToArray() ?? Array.Empty<AuctionLot>();
        }
        else
        {
            matchingEntries = guideTab == 1 ? guide?.roles ?? Array.Empty<AuctionGuideEntry>() :
                (guide?.tools ?? Array.Empty<AuctionGuideEntry>()).Concat(guide?.packs ?? Array.Empty<AuctionGuideEntry>()).ToArray();
        }

        var count = lotTab ? matchingLots.Length : matchingEntries.Length;
        var pages = Math.Max(1, (count + GuideRows - 1) / GuideRows);
        guidePage = Mathf.Clamp(guidePage, 0, pages - 1);
        guideNote.text = guideError ?? (guide == null ? "正在读取图鉴…" :
            guideClue >= 0 && guideClue < clues.Count ? clues[guideClue].Caption + $" · {count} 种候选" :
            count == 0 ? "没有符合条件的藏品" : lotTab ? $"{count} 种藏品" :
            guideTab == 1 ? "角色技能按轮次自动触发" : "查看单件道具和道具包内容");
        for (var index = 0; index < guideRows.Length; index++)
        {
            var item = guidePage * GuideRows + index;
            var row = guideRows[index];
            row.gameObject.SetActive(item < count);
            if (item >= count) continue;
            guideRowSwatches[index].gameObject.SetActive(lotTab);
            var itemIcon = guideItemIcons[index];
            itemIcon.texture = lotTab ? guideLotAtlas : guideTab == 2 ? toolAtlas : null;
            var hasIcon = itemIcon.texture != null;
            itemIcon.gameObject.SetActive(hasIcon);
            guideRowNames[index].rectTransform.anchoredPosition = new Vector2(hasIcon ? 67 : 23, 0);
            guideRowNames[index].rectTransform.sizeDelta = new Vector2(hasIcon ? 173 : 221, 44);
            if (lotTab)
            {
                var lot = matchingLots[item];
                itemIcon.uvRect = ItemTile(lot.model);
                guideRowSwatches[index].color = GuideTints[lot.tier - 1];
                guideRowNames[index].text = lot.name;
                guideRowFacts[index].text = $"{TierLabels[lot.tier - 1]} · {lot.width}×{lot.depth}\n{GuideValue(lot)}";
            }
            else
            {
                var entry = matchingEntries[item];
                if (guideTab == 2) itemIcon.uvRect = ToolTile(GuideToolIcon(entry.id));
                guideRowNames[index].text = entry.name;
                guideRowFacts[index].text = entry.price > 0 ? $"{Coins(entry.price)} 金币" : entry.timing;
            }
        }
        guidePrevious.interactable = guidePage > 0;
        guideNext.interactable = guidePage + 1 < pages;
        guidePageNumber.text = count == 0 ? "" : $"{guidePage + 1} / {pages} 页";
    }

    private void OpenGuideRow(int row)
    {
        var index = guidePage * GuideRows + row;
        if (footprint != null) UnityEngine.Object.Destroy(footprint.gameObject);
        guidePortrait.texture = guideTab == 1 ? guideRoleAtlas : guideTab == 2 ? toolAtlas : null;
        guidePortrait.gameObject.SetActive(guidePortrait.texture != null);
        if (guideTab == 0)
        {
            var lot = matchingLots[index];
            guideName.text = lot.name;
            guideSummary.text = $"{TierLabels[lot.tier - 1]} · {lot.width}×{lot.depth} · 占 {lot.width * lot.depth} 格";
            guideDescription.text = $"估值 {GuideValue(lot)} 金币\n已确认的拍品可从格盘拿起查看";
            footprint = Rect(guideDetails.transform, "Catalog footprint", 24, 320, 162, 143);
            var unit = Mathf.Min(30f, 154f / lot.width, 136f / lot.depth);
            for (var z = 0; z < lot.depth; z++)
                for (var x = 0; x < lot.width; x++)
                    Block(footprint, "Cell", unit * x, unit * z, unit - 2, unit - 2, GuideTints[lot.tier - 1]);
            showGuideLot(lot);
        }
        else
        {
            var entry = matchingEntries[index];
            if (guideTab == 1)
            {
                var role = Array.IndexOf(RoleIds, entry.id);
                guidePortrait.uvRect = role >= 0 ? PortraitTile(role, false) : new Rect(0, 0, 1, 1);
            }
            else guidePortrait.uvRect = ToolTile(GuideToolIcon(entry.id));
            guideName.text = entry.name;
            guideSummary.text = entry.price > 0 ? $"{Coins(entry.price)} 金币" : entry.timing;
            var pack = guide.packs != null && Array.Exists(guide.packs, item => item.id == entry.id);
            guideDescription.text = entry.description;
            if (pack) guideDescription.text += "\n\n准备时购买，每局可买一套。";
            else if (entry.price > 0) guideDescription.text += "\n\n每轮限用 1 件道具，在封存出价前使用。";
        }
        guideList.SetActive(false);
        guideDetails.SetActive(true);
    }

    private static string GuideValue(AuctionLot lot) => lot.valueMin == lot.valueMax ? Coins(lot.valueMin) :
        $"{Coins(lot.valueMin)}–{Coins(lot.valueMax)}";

    private void TurnGuidePage(int step)
    {
        guidePage += step;
        RenderGuideList();
    }

    private void AdvanceGuideTier()
    {
        guideClue = -1;
        guideTier = (guideTier + 1) % (TierLabels.Length + 1);
        guidePage = 0;
        RenderGuideList();
    }

    private void AdvanceGuideSize()
    {
        guideClue = -1;
        var next = Array.IndexOf(guideSizes, guideSize) + 1;
        guideSize = next < guideSizes.Length ? guideSizes[next] : 0;
        guidePage = 0;
        RenderGuideList();
    }

    private void AdvanceGuideClue()
    {
        ApplyGuideClue(guideClue + 1);
        guidePage = 0;
        RenderGuideList();
    }

    private void ApplyGuideClue(int index)
    {
        var clues = VisibleGuideClues();
        guideClue = index >= 0 && index < clues.Count ? index : -1;
        guideTier = guideClue < 0 ? 0 : clues[index].Tier;
        guideSize = guideClue < 0 ? 0 : clues[index].Size;
    }

    private void UpdateGuideStatus(bool intelChanged)
    {
        guideStatus.text = displayedRoom?.phase == "auction" ? $"第 {displayedRoom.round} 轮 · 剩余 {remainingSeconds} 秒" :
            displayedRoom?.phase == "waiting" ? $"准备房间 · 剩余 {remainingSeconds} 秒" : "";
        if (displayedRoom?.phase != "auction") showGuideClue(null);
        if (!intelChanged || !guideList.activeSelf || guideTab != 0) return;
        if (guideClue >= 0) ApplyGuideClue(guideClue);
        RenderGuideList();
    }

    private static int GuideClueCount(AuctionSnapshot state) => (state?.intel?.outlines?.Length ?? 0) +
        (state?.intel?.qualities?.Length ?? 0);

    private List<GuideClue> VisibleGuideClues()
    {
        var clues = new List<GuideClue>();
        if (displayedRoom?.phase != "auction") return clues;
        var outlines = displayedRoom.intel?.outlines ?? Array.Empty<AuctionOutline>();
        var qualities = displayedRoom.intel?.qualities ?? Array.Empty<AuctionQuality>();
        foreach (var outline in outlines)
        {
            var quality = Array.Find(qualities, cell => ContainsCell(outline, cell));
            clues.Add(new GuideClue(outline.x, outline.z, outline.width * 10 + outline.depth, quality?.tier ?? 0));
        }
        foreach (var cell in qualities)
            if (!Array.Exists(outlines, outline => ContainsCell(outline, cell)))
                clues.Add(new GuideClue(cell.x, cell.z, 0, cell.tier));
        return clues;
    }

    private static bool ContainsCell(AuctionOutline outline, AuctionQuality cell) => cell.x >= outline.x &&
        cell.x < outline.x + outline.width && cell.z >= outline.z && cell.z < outline.z + outline.depth;

    private static RawImage AddItemIcon(Transform parent, Texture atlas, float x, float y, float size)
    {
        var icon = Rect(parent, "Item illustration", x, y, size, size).gameObject.AddComponent<RawImage>();
        icon.texture = atlas;
        icon.raycastTarget = false;
        icon.gameObject.SetActive(atlas != null);
        return icon;
    }

    private static Rect ItemTile(string model)
    {
        var index = model switch { "seal" => 0, "vase" => 1, "ship" => 2, "pearl" => 3, "map" => 4,
            "staff" => 5, "car" => 6, "gem" => 7, _ => 8 };
        return new Rect(index % 3 / 3f + .003f, (2 - index / 3) / 3f + .003f, .327f, .327f);
    }

    private readonly struct GuideClue
    {
        private readonly int x, z;
        public int Size { get; }
        public int Tier { get; }
        public string Caption => $"第 {z + 1} 行 · 第 {x + 1} 列";
        public AuctionOutline Outline => new() { x = this.x, z = this.z,
            width = Size == 0 ? 1 : Size / 10, depth = Size == 0 ? 1 : Size % 10 };

        public GuideClue(int x, int z, int size, int tier)
        {
            this.x = x;
            this.z = z;
            Size = size;
            Tier = tier;
        }
    }
}
