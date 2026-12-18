using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class AuctionTable
{
    private const float BidderPlateScale = .00195f;
    private static readonly Color32 PlateIdle = new(10, 23, 31, 255);
    private static readonly Color32 PlateLocked = new(13, 48, 47, 255);
    private static readonly Color32 PlateReveal = new(60, 41, 22, 255);
    private static readonly string[] BidderRoles = { "surveyor", "curator", "appraiser", "seeker" };
    private static readonly string[] BidderTitles = { "测绘员", "鉴色师", "断代师", "寻珍客" };
    private static readonly Vector3[] BidderPositions =
    {
        new(-.44f, 0, -1.28f), new(-1.23f, 0, .06f), new(0, 0, 1.19f), new(1.23f, 0, .06f)
    };
    private readonly BidderSeat[] bidders = new BidderSeat[4];
    private Transform bidderViewer;
    private Font bidderFont;

    private sealed class BidderSeat
    {
        public Transform Root, Figure, Head, Plate, Seal;
        public MeshRenderer Lamp, SealRenderer;
        public Image PlateFace, PlateRule;
        public Text Name, Status;
        public int Role = -1;
        public bool Highlighted, Locked;
        public float RevealAt = -10f;
    }

    private void BuildBidders(Transform viewer)
    {
        bidderViewer = viewer;
        bidderFont = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "Noto Sans CJK SC", "Noto Sans SC", "Arial" }, 28)
            ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        for (var index = 0; index < bidders.Length; index++)
        {
            var seat = new BidderSeat();
            bidders[index] = seat;
            seat.Root = BidderPart(root, $"Bidder position {index + 1}", BidderPositions[index]);
            seat.Root.localRotation = Quaternion.LookRotation(-BidderPositions[index]);

            var chair = BidderPart(seat.Root, "Chair", Vector3.zero);
            Box(chair, "Seat", new Vector3(0, -.37f, 0), new Vector3(.37f, .065f, .34f), frame);
            Box(chair, "Backrest", new Vector3(0, -.17f, -.16f), new Vector3(.37f, .35f, .045f), frame);
            Box(chair, "Backrest trim", new Vector3(0, .012f, -.16f), new Vector3(.38f, .024f, .049f), gold);
            foreach (var x in new[] { -.136f, .136f })
                Box(chair, "Leg", new Vector3(x, -.565f, -.02f), new Vector3(.038f, .36f, .25f), frame);
            seat.Lamp = Box(seat.Root, "Bid status light", new Vector3(0, .013f, .25f),
                new Vector3(.23f, .018f, .042f), ink).GetComponent<MeshRenderer>();
            seat.Seal = Orbit(seat.Root, "Seat seal", lockMaterial);
            seat.Seal.localPosition = new Vector3(0, .018f, .26f);
            seat.SealRenderer = seat.Seal.GetComponent<MeshRenderer>();

            var plate = new GameObject("Bidder nameplate", typeof(RectTransform), typeof(Canvas));
            plate.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            plate.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 2f;
            seat.Plate = plate.transform;
            seat.Plate.SetParent(seat.Root, false);
            seat.Plate.localPosition = new Vector3(0, .49f, .06f);
            seat.Plate.localScale = Vector3.one * BidderPlateScale;
            ((RectTransform)seat.Plate).sizeDelta = new Vector2(280, 84);
            seat.PlateFace = plate.AddComponent<Image>();
            seat.PlateFace.color = PlateIdle;
            seat.PlateFace.raycastTarget = false;
            seat.PlateRule = new GameObject("Nameplate accent", typeof(RectTransform)).AddComponent<Image>();
            seat.PlateRule.rectTransform.SetParent(seat.Plate, false);
            seat.PlateRule.rectTransform.sizeDelta = new Vector2(258, 3);
            seat.PlateRule.rectTransform.anchoredPosition = new Vector2(0, 39);
            seat.PlateRule.raycastTarget = false;
            seat.Name = BidderText(seat.Plate, 20, 23, new Color32(240, 235, 215, 255));
            seat.Status = BidderText(seat.Plate, -16, 32, new Color32(134, 202, 190, 255));
            seat.Status.fontStyle = FontStyle.Bold;
        }
    }

    private Text BidderText(Transform parent, float y, int size, Color color)
    {
        var label = new GameObject("Label", typeof(RectTransform)).AddComponent<Text>();
        label.transform.SetParent(parent, false);
        label.rectTransform.sizeDelta = new Vector2(262, 37);
        label.rectTransform.anchoredPosition = new Vector2(0, y);
        label.font = bidderFont;
        label.fontSize = size;
        label.resizeTextForBestFit = true;
        label.resizeTextMinSize = 18;
        label.resizeTextMaxSize = size;
        label.alignment = TextAnchor.MiddleCenter;
        label.supportRichText = false;
        label.raycastTarget = false;
        label.color = color;
        return label;
    }

    private static Transform BidderPart(Transform parent, string name, Vector3 position)
    {
        var part = new GameObject(name).transform;
        part.SetParent(parent, false);
        part.localPosition = position;
        return part;
    }

    private Material[] bidderCoats, bidderHair;
    private Material bidderSkin, bidderSoles, bidderEyes;

    private void DressBidder(BidderSeat seat, int role)
    {
        if (seat.Figure != null)
        {
            seat.Figure.gameObject.SetActive(false);
            Object.Destroy(seat.Figure.gameObject);
        }
        bidderCoats ??= new[] { Material(0x257C79, .11f), Material(0x734D82, .11f),
            Material(0x3F5780, .11f), Material(0x9B4A49, .11f) };
        bidderHair ??= new[] { Material(0x22363C, .04f), Material(0x3B283E, .04f),
            Material(0xB2B5BE, .04f), Material(0x51302F, .04f) };
        bidderSkin ??= Material(0xE1AE8E, .03f);
        bidderSoles ??= Material(0x343848, .08f);
        bidderEyes ??= Material(0x1B2835, 0, true);
        var coat = bidderCoats[role];
        var hair = bidderHair[role];
        seat.Role = role;
        var figure = seat.Figure = BidderPart(seat.Root, BidderRoles[role], Vector3.zero);
        Sphere(figure, "Jacket", new Vector3(0, -.155f, 0), new Vector3(.285f, .35f, .20f), coat);
        Box(figure, "Fastening", new Vector3(0, -.12f, .098f), new Vector3(.022f, .17f, .014f), gold);
        Sphere(figure, "Collar", new Vector3(0, .012f, .007f), new Vector3(.135f, .062f, .117f), cream);
        foreach (var side in new[] { -1, 1 })
        {
            var elbow = new Vector3(side * .18f, -.19f, .045f);
            BidderLimb(figure, "Sleeve", new Vector3(side * .116f, -.04f, 0), elbow, .091f, coat);
            var wrist = new Vector3(side * .145f, -.106f, .165f);
            BidderLimb(figure, "Cuff", elbow, wrist, .082f, coat);
            Sphere(figure, "Hand", wrist + new Vector3(0, .01f, .025f), new Vector3(.059f, .048f, .068f), bidderSkin);
            var knee = new Vector3(side * .106f, -.37f, .19f);
            BidderLimb(figure, "Thigh", new Vector3(side * .077f, -.306f, -.005f), knee, .113f, bidderSoles);
            BidderLimb(figure, "Trouser leg", knee, new Vector3(side * .112f, -.648f, .20f), .091f, bidderSoles);
            Sphere(figure, "Shoe", new Vector3(side * .113f, -.68f, .24f), new Vector3(.101f, .077f, .168f), bidderSoles);
        }
        var head = seat.Head = BidderPart(figure, "Head", new Vector3(0, .15f, .02f));
        Sphere(head, "Hair", new Vector3(0, .043f, -.019f), new Vector3(.257f, .254f, .232f), hair);
        Sphere(head, "Face", new Vector3(0, -.022f, .022f), new Vector3(.207f, .21f, .177f), bidderSkin);
        Sphere(head, "Fringe", new Vector3(-.034f, .057f, .074f), new Vector3(.174f, .083f, .092f), hair)
            .localRotation = Quaternion.Euler(0, 0, 21);
        foreach (var side in new[] { -1, 1 })
        {
            Sphere(head, "Eye", new Vector3(side * .043f, -.017f, .105f), new Vector3(.029f, .036f, .01f), bidderEyes);
            Sphere(head, "Eye catchlight", new Vector3(side * .043f - .004f, -.009f, .110f),
                new Vector3(.007f, .008f, .004f), cream);
        }
        switch (role)
        {
            case 0:
                Box(head, "Survey goggles", new Vector3(0, .085f, .09f), new Vector3(.177f, .043f, .055f), gold);
                Box(head, "Visor", new Vector3(0, .085f, .122f), new Vector3(.148f, .024f, .018f), jade);
                break;
            case 1:
                Sphere(head, "Hair bun", new Vector3(.079f, .128f, -.06f), Vector3.one * .13f, hair);
                Box(head, "Crystal pin", new Vector3(.109f, .032f, .052f), Vector3.one * .038f, jade)
                    .localRotation = Quaternion.Euler(0, 0, 45);
                break;
            case 2:
                Primitive(head, "Hat brim", PrimitiveType.Cylinder, new Vector3(0, .099f, -.017f), new Vector3(.319f, .011f, .286f), coat);
                Primitive(head, "Hat crown", PrimitiveType.Cylinder, new Vector3(0, .14f, -.02f), new Vector3(.215f, .033f, .202f), coat);
                break;
            case 3:
                Sphere(head, "Ponytail", new Vector3(.096f, -.033f, -.113f), new Vector3(.119f, .245f, .126f), hair);
                Sphere(figure, "Scarf", new Vector3(0, .004f, .063f), new Vector3(.192f, .064f, .09f), rose);
                break;
        }
    }

    private static void BidderLimb(Transform parent, string name, Vector3 a, Vector3 b, float width, Material material)
    {
        var segment = b - a;
        var limb = Primitive(parent, name, PrimitiveType.Capsule, (a + b) * .5f,
            new Vector3(width, (segment.magnitude + width * .65f) * .5f, width), material);
        limb.localRotation = Quaternion.FromToRotation(Vector3.up, segment);
    }

    private void ShowBidders(AuctionSnapshot state)
    {
        var revealedSeat = -1;
        var newlyLocked = false;
        for (var index = 0; index < bidders.Length; index++)
        {
            var seat = bidders[index];
            seat.Root.gameObject.SetActive(state != null);
            if (state == null)
            {
                seat.Highlighted = seat.Locked = false;
                continue;
            }
            var number = (index + state.yourSeat) % bidders.Length;
            var player = state.players[number];
            var role = System.Array.IndexOf(BidderRoles, player.role);
            if (role < 0) role = 0;
            if (seat.Role != role) DressBidder(seat, role);
            seat.Figure.gameObject.SetActive(!player.left);
            var showing = number < state.RevealedBidCount;
            var finished = state.phase == "finished";
            var highlighted = finished ? state.winnerSeat == number : state.revealing && state.RevealedBidCount == number + 1;
            if (highlighted && !seat.Highlighted)
            {
                seat.RevealAt = Time.unscaledTime;
                revealedSeat = index;
            }
            var locked = !finished && player.locked && !showing;
            newlyLocked |= locked && !seat.Locked && !state.revealing;
            seat.Highlighted = highlighted;
            seat.Locked = locked;
            var name = index == 0 ? "你" : player.name;
            seat.Name.text = $"{number + 1}席  {BidderTitles[role]} · {name}";
            var bid = showing ? state.revealBids[number].bid : player.finalOffer;
            seat.Status.text = showing || finished ? (bid > 0 ? bid.ToString("N0", CultureInfo.InvariantCulture) :
                showing && state.revealBids[number].action == "timeout" ? "超时" : player.left ? "已离席" : "未出价") :
                state.revealing ? "待揭晓" : player.left ? "已离席" : player.locked ? "已提交" : "待出价";
            seat.Status.color = highlighted ? new Color32(255, 226, 161, 255) : locked ?
                new Color32(124, 231, 199, 255) : new Color32(176, 197, 197, 255);
            seat.PlateFace.color = highlighted ? PlateReveal : locked ? PlateLocked : PlateIdle;
            seat.PlateRule.color = seat.Status.color;
            seat.Lamp.sharedMaterial = highlighted ? revealMaterial : player.locked ? lockMaterial : ink;
            seatLamps[number].sharedMaterial = seat.Lamp.sharedMaterial;
            seat.Seal.gameObject.SetActive(highlighted || locked);
            seat.SealRenderer.sharedMaterial = highlighted ? revealMaterial : outlineMaterial;
        }
        if (revealedSeat >= 0) PlayTableCue(bidders[revealedSeat].Root.position, bidRevealCue);
        else if (newlyLocked) PlayTableCue(root.position, bidSealCue);
    }

    private void AnimateBidders()
    {
        for (var index = 0; index < bidders.Length; index++)
        {
            var seat = bidders[index];
            if (!seat.Root.gameObject.activeSelf) continue;
            var sightline = seat.Plate.position - bidderViewer.position;
            if (sightline.sqrMagnitude > .0001f)
                seat.Plate.rotation = Quaternion.LookRotation(sightline);
            var revealProgress = Mathf.Clamp01((Time.unscaledTime - seat.RevealAt) / .46f);
            var lift = seat.Highlighted ? Mathf.Sin(revealProgress * Mathf.PI) : 0f;
            seat.Plate.localPosition = new Vector3(0, .49f + lift * .06f, .06f);
            seat.Plate.localScale = Vector3.one * (BidderPlateScale * (1f + .12f * lift));
            if (seat.Seal.gameObject.activeSelf)
            {
                seat.Seal.localScale = Vector3.one * (.158f + lift * .07f);
                seat.Seal.localRotation = Quaternion.Euler(0, Time.unscaledTime * (seat.Highlighted ? 100f : 26f), 0);
            }
            var t = Time.unscaledTime * 1.8f + index * 1.4f;
            seat.Head.localRotation = Quaternion.Euler((seat.Highlighted ? -8f : 0f) + Mathf.Sin(t) * 2.5f,
                Mathf.Sin(t * .7f) * 4f, 0);
        }
    }
}
