using System;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class AuctionPanel
{
    public const float DesktopSidebarWidth = 490f;
    private readonly RawImage[,] packIcons = new RawImage[3, 3];
    private readonly Text[,] packCounts = new Text[3, 3];
    private readonly Image[] tierSegments = new Image[6];
    private readonly Text[] tierCounts = new Text[6];
    private readonly int[] lotCounts = new int[6];
    private Texture2D toolAtlas;
    private RectTransform resultChart, lotBubble;
    private Image occupancyFill, lotSwatch;
    private Text occupancy, resultLedger, lotName, lotCategory, lotValue;
    private Camera hoverCamera;
    private bool hoverInXr, bubbleShowsSettlement;
    private AuctionLot bubbledLot;

    private RawImage ToolIcon(Transform parent, int icon, float x, float y, float size)
    {
        var image = AddItemIcon(parent, toolAtlas, x, y, size);
        image.uvRect = ToolTile(icon);
        return image;
    }

    private static Rect ToolTile(int icon) => new Rect(icon * .25f, 0, .25f, 1);

    private static int GuideToolIcon(string id)
    {
        var tool = Array.IndexOf(ToolIds, id);
        return tool >= 0 ? tool : 3;
    }

    private void AddPackContents(Button button, int pack)
    {
        var title = button.GetComponentInChildren<Text>();
        title.rectTransform.sizeDelta = new Vector2(134, 18);
        title.rectTransform.anchoredPosition = new Vector2(0, -2);
        for (var tool = 0; tool < ToolIds.Length; tool++)
        {
            var x = 10 + tool * 40;
            packIcons[pack, tool] = ToolIcon(button.transform, tool, x, 20, 22);
            packCounts[pack, tool] = Label(button.transform, "", x + 21, 20, 18, 22, 14, TextColor);
        }
    }

    private void ShowPackContents(int pack)
    {
        var catalogPack = guide?.packs == null ? null : Array.Find(guide.packs, item => item.id == PackIds[pack]);
        for (var tool = 0; tool < ToolIds.Length; tool++)
        {
            var id = ToolIds[tool];
            var count = catalogPack?.stock == null ? 0 : Array.Find(catalogPack.stock, item => item.id == id)?.count ?? 0;
            packIcons[pack, tool].gameObject.SetActive(count > 0);
            packCounts[pack, tool].text = count > 0 ? count.ToString() : "";
        }
    }

    private void BuildResultChart(Transform parent)
    {
        resultChart = Rect(parent, "Settlement overview", 24, 356, 418, 155);
        var face = resultChart.gameObject.AddComponent<Image>();
        SetSurface(face, buttonFace);
        face.color = Card;
        face.raycastTarget = false;
        Label(resultChart, "占格率", 12, 5, 112, 23, 16, Muted);
        occupancy = Label(resultChart, "", 130, 5, 276, 23, 17, TextColor, TextAnchor.MiddleRight);
        Block(resultChart, "Occupancy track", 12, 30, 394, 8, Background);
        occupancyFill = Block(resultChart, "Occupied cells", 12, 30, 394, 8, Teal);
        Label(resultChart, "品质分布", 12, 43, 184, 24, 16, Muted);
        Block(resultChart, "Quality track", 12, 70, 394, 8, Background);
        for (var tier = 0; tier < tierSegments.Length; tier++)
        {
            var x = 12 + tier * 66;
            tierSegments[tier] = Block(resultChart, "Quality share", 12, 70, 0, 8, GuideTints[tier]);
            Block(resultChart, "Quality key", x, 88, 8, 8, GuideTints[tier]);
            tierCounts[tier] = Label(resultChart, "", x + 13, 81, 48, 22, 16, TextColor);
        }
        Block(resultChart, "Ledger rule", 12, 105, 394, 1, new Color32(72, 99, 111, 255));
        resultLedger = Label(resultChart, "", 12, 108, 394, 42, 16, Muted);
        resultChart.gameObject.SetActive(false);
    }

    private void ShowResultChart(AuctionSnapshot state)
    {
        const float span = 394f;
        var cells = state.boardSize * state.boardSize;
        var fill = cells > 0 ? Mathf.Clamp01((float)state.occupiedCells / cells) : 0f;
        occupancy.text = $"{state.occupiedCells}/{cells}  ·  {fill:P0}";
        occupancyFill.rectTransform.sizeDelta = new Vector2(span * fill, 8);
        Array.Clear(lotCounts, 0, lotCounts.Length);
        var lots = state.lots ?? Array.Empty<AuctionLot>();
        foreach (var lot in lots) lotCounts[Mathf.Clamp(lot.tier - 1, 0, lotCounts.Length - 1)]++;
        var x = 12f;
        for (var tier = 0; tier < tierCounts.Length; tier++)
        {
            var width = lots.Length > 0 ? span * lotCounts[tier] / lots.Length : 0f;
            tierSegments[tier].rectTransform.anchoredPosition = new Vector2(x, -70);
            tierSegments[tier].rectTransform.sizeDelta = new Vector2(width, 8);
            tierCounts[tier].text = lotCounts[tier].ToString();
            x += width;
        }
        resultLedger.text = $"入场及道具 {Coins(state.gearSpent + state.entryFee)}";
        if (state.winnerSeat == state.yourSeat)
            resultLedger.text += $"\n出售到账 {Coins(state.autoSoldValue)}  ·  收藏 {state.collectedLotCount} 件";
        else if (state.winnerSeat >= 0)
        {
            var buyerNet = state.valuedAt - state.paid;
            resultLedger.text += $"\n买家{(buyerNet < 0 ? "亏损" : "盈利")} {Coins(Math.Abs(buyerNet))}";
        }
    }

    private void BuildLotBubble(Transform parent, Camera camera, bool xr)
    {
        hoverCamera = camera;
        hoverInXr = xr;
        var bubble = Block(xr ? parent : Root, "Lot hover bubble", 0, 0, 326, 112, Background);
        lotBubble = bubble.rectTransform;
        SetSurface(bubble, buttonFace);
        if (xr)
        {
            var canvas = bubble.gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = camera;
            bubble.gameObject.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 2f;
            lotBubble.pivot = new Vector2(.5f, 0);
            lotBubble.localScale = Vector3.one * .0015f;
        }
        lotSwatch = Block(lotBubble, "Lot quality", 10, 12, 4, 86, Teal);
        lotName = Label(lotBubble, "", 26, 7, 282, 34, 24, TextColor);
        lotName.fontStyle = FontStyle.Bold;
        FitAmount(lotName, 24);
        lotCategory = Label(lotBubble, "", 26, 43, 282, 23, 18, Muted);
        lotValue = Label(lotBubble, "", 26, 70, 282, 34, 24, Gold);
        FitAmount(lotValue, 24);
        lotBubble.gameObject.SetActive(false);
    }

    public void ShowLotHover(AuctionLot lot, bool finished, Vector3 anchor, Vector2 pointer)
    {
        if (lot == null || !match.activeInHierarchy)
        {
            if (lotBubble.gameObject.activeSelf) lotBubble.gameObject.SetActive(false);
            return;
        }
        if (bubbledLot != lot || bubbleShowsSettlement != finished)
        {
            bubbledLot = lot;
            bubbleShowsSettlement = finished;
            var tier = Mathf.Clamp(lot.tier - 1, 0, TierLabels.Length - 1);
            lotName.text = lot.name;
            lotCategory.text = $"{LotCategory(lot.model)}  ·  {TierLabels[tier]}  ·  {lot.width}×{lot.depth}";
            lotSwatch.color = GuideTints[tier];
            lotValue.text = finished ? $"价格  {Coins(lot.revealedValue)}" : $"参考价  {GuideValue(lot)}";
        }
        if (hoverInXr)
        {
            var position = anchor + Vector3.up * .055f;
            lotBubble.SetPositionAndRotation(position, Quaternion.LookRotation(position - hoverCamera.transform.position));
        }
        else
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(Root, pointer, null, out var local);
            var relative = local - new Vector2(Root.rect.xMin, Root.rect.yMax);
            var sceneRight = Root.rect.width - DesktopSidebarWidth;
            var width = lotBubble.rect.width;
            var height = lotBubble.rect.height;
            var x = relative.x + width + 24 < sceneRight ? relative.x + 16 : relative.x - width - 16;
            var y = relative.y > -Root.rect.height + height + 24 ? relative.y - 16 : relative.y + height + 16;
            lotBubble.anchoredPosition = new Vector2(Mathf.Clamp(x, 8, sceneRight - width - 8),
                Mathf.Clamp(y, -Root.rect.height + height + 8, -8));
        }
        if (!lotBubble.gameObject.activeSelf) lotBubble.gameObject.SetActive(true);
    }

    private static string LotCategory(string model) => model switch
    {
        "seal" => "印章与徽记",
        "map" => "图卷",
        "vase" => "陶瓷",
        "ship" => "船舶模型",
        "pearl" => "建筑模型",
        "staff" => "法杖",
        "car" => "汽车模型",
        "gem" => "珠宝",
        _ => "收藏品"
    };
}
