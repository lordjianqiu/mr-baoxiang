using System.Collections.Generic;
using UnityEngine;

public sealed partial class AuctionTable
{
    private const int DefaultBoardSize = 20;
    private const float TableWidth = 1.6f;
    private int boardSize = DefaultBoardSize;
    private float Cell => TableWidth / boardSize;
    private const float PreviewZ = -.49f;
    private const int DetailedLots = 48;
    private const int GridTileCells = 5;
    private readonly Transform root;
    private readonly Shader lit;
    private readonly Shader unlit;
    private readonly List<Material> materials = new();
    private readonly Material frame, surface, gold, jade, cream, rose, wood, water, ink;
    private readonly Material outlineMaterial;
    private readonly Material[] qualityMaterials, tileMaterials;
    private readonly Transform roundRail, timerFill, revealRail;
    private readonly MeshRenderer timerRenderer;
    private readonly MeshRenderer[] seatLamps = new MeshRenderer[4];
    private readonly Material timerLow, lockMaterial, revealMaterial;
    private Texture2D grid;
    private Mesh gridMesh, overviewMesh;
    private Transform lotsRoot, guidePreview, guideMark, intelRoot, scanLine;
    private string guideLotId;
    private string renderedRoom;
    private bool revealed;
    private int intelCount;
    private float scanStarted;
    private float lastRoundReveal = -1f;
    private int displayedRound;

    public AuctionTable(Transform root, Shader lit, Shader unlit, Transform viewer, bool xr)
    {
        this.root = root;
        this.lit = lit;
        this.unlit = unlit;
        frame = Material(0x132530, 0.30f);
        surface = Material(0x14383A, 0.05f);
        gold = Material(0xE9BA67, 0.36f);
        jade = Material(0x63C7AE, 0.18f);
        cream = Material(0xE5CE97, 0.22f);
        rose = Material(0xDD5174, 0.32f);
        wood = Material(0x80492D, 0.20f);
        water = Material(0x498DA2, 0.22f);
        ink = Material(0x1D4C54, 0.08f);
        outlineMaterial = Material(0x5CE5D8, 0, true);
        timerLow = Material(0xFF7968, 0, true);
        lockMaterial = Material(0xF5C573, 0, true);
        revealMaterial = Material(0xFFE3A1, 0, true);
        qualityMaterials = new[] { Material(0xF0F0E8, 0, true), Material(0x6BD48B, 0, true), Material(0x78AEFF, 0, true),
            Material(0xC78AF2, 0, true), Material(0xFFC75C, 0, true), Material(0xFF6666, 0, true) };
        tileMaterials = new[] { Material(0x99AAAB, 0, true), Material(0x519F77, 0, true), Material(0x508BC2, 0, true),
            Material(0x9368B9, 0, true), Material(0xC28B44, 0, true), Material(0xC05D66, 0, true) };

        Box(root, "Table frame", new Vector3(0, -.036f, 0), new Vector3(1.69f, .065f, 1.69f), frame);
        Box(root, "Brass edge", new Vector3(0, -.009f, 0), new Vector3(1.646f, .012f, 1.646f), gold);
        Box(root, "Tabletop", new Vector3(0, -.005f, 0), new Vector3(TableWidth, .01f, TableWidth), surface);
        foreach (var x in new[] { -.805f, .805f })
        {
            foreach (var z in new[] { -.805f, .805f })
            {
                Box(root, "Corner fitting", new Vector3(x, -.002f, z), new Vector3(.055f, .014f, .055f), frame);
                Primitive(root, "Corner stud", PrimitiveType.Cylinder, new Vector3(x, .007f, z),
                    new Vector3(.016f, .0035f, .016f), gold);
            }
        }
        CreateGrid();
        roundRail = new GameObject("Round rail").transform;
        roundRail.SetParent(root, false);
        roundRail.localPosition = new Vector3(0, .006f, -.813f);
        Box(roundRail, "Timer recess", Vector3.zero, new Vector3(1.31f, .008f, .023f), frame);
        timerFill = Box(roundRail, "Countdown", new Vector3(0, .005f, 0), new Vector3(1.23f, .003f, .009f), outlineMaterial);
        timerRenderer = timerFill.GetComponent<MeshRenderer>();
        revealRail = Box(roundRail, "Round reveal", new Vector3(0, .008f, 0), new Vector3(1.23f, .005f, .009f), revealMaterial);
        for (var index = 0; index < seatLamps.Length; index++)
        {
            var x = (index - 1.5f) * .16f;
            var lamp = Box(roundRail, $"Sealed seat {index + 1}", new Vector3(x, .008f, .024f),
                new Vector3(.088f, .008f, .012f), ink);
            seatLamps[index] = lamp.GetComponent<MeshRenderer>();
        }
        BuildOpening();
        BuildBidders(viewer);
        BuildTableCues();
        BuildSettlementEffects(xr);
        Show(null);
    }

    public void Show(AuctionSnapshot state)
    {
        var room = state?.code ?? "";
        var opened = state?.phase == "finished";
        var nextSize = state != null && state.boardSize > 0 ? state.boardSize : DefaultBoardSize;
        var sizeChanged = nextSize != boardSize;
        if (sizeChanged)
        {
            boardSize = nextSize;
            UpdateGridUv();
        }
        var boardChanged = room != renderedRoom || opened != revealed || sizeChanged;
        var active = state?.phase == "auction";
        UpdateInspection(state, room != renderedRoom);
        if (active && state.round == 1 && !state.revealing &&
            state.roundDurationMs - state.remainingMs < 5000 && (room != renderedRoom || displayedRound == 0))
        {
            openingStarted = Time.unscaledTime;
            PlayTableCue(root.position, vaultOpenCue);
        }
        if (!active) openingStarted = -1f;
        showClosedCrate = state == null || state.phase == "waiting";
        if (active && !boardChanged && state.round > displayedRound) lastRoundReveal = Time.unscaledTime;
        if (boardChanged) lastRoundReveal = -1f;
        displayedRound = state?.round ?? 0;
        roundRail.gameObject.SetActive(active);
        ShowBidders(active || opened ? state : null);
        ShowIntel(active ? state.intel : null, boardChanged);
        AnimateOpening();
        if (!boardChanged) return;
        renderedRoom = room;
        revealed = opened;
        BuildOverview(opened ? state.lots : null);
    }

    public void ShowGuideLot(AuctionLot lot)
    {
        if (lot?.id == guideLotId) return;
        guideLotId = lot?.id;
        if (guidePreview != null)
        {
            guidePreview.gameObject.SetActive(false);
            Object.Destroy(guidePreview.gameObject);
        }
        guidePreview = lot == null || displayedRound > 0 ? null : Showcase(lot, "Catalog model");
    }

    private Transform Showcase(AuctionLot lot, string title)
    {
        var display = new GameObject(title).transform;
        display.SetParent(root, false);
        display.localPosition = new Vector3(0, .012f, PreviewZ);
        var scale = Mathf.Min(.55f / lot.width, .29f / lot.depth, .55f / lot.height);
        Box(display, "Inspection plinth", new Vector3(0, .004f, 0),
            new Vector3(lot.width * scale, .008f, lot.depth * scale), qualityMaterials[lot.tier - 1]);
        Model(display, lot, scale, .008f);
        return display;
    }

    public void FocusGuideClue(AuctionOutline outline)
    {
        if (guideMark != null)
        {
            guideMark.gameObject.SetActive(false);
            Object.Destroy(guideMark.gameObject);
        }
        guideMark = null;
        if (outline == null) return;
        guideMark = new GameObject("Guide focus").transform;
        guideMark.SetParent(root, false);
        var width = outline.width * Cell;
        var depth = outline.depth * Cell;
        var center = CellCenter(outline.x + outline.width * .5f, outline.z + outline.depth * .5f) + Vector3.up * .004f;
        var stroke = Cell * .09f;
        for (var side = -1; side <= 1; side += 2)
        {
            Box(guideMark, "Focus", center + Vector3.right * side * (width - stroke) * .5f,
                new Vector3(stroke, .002f, depth), lockMaterial);
            Box(guideMark, "Focus", center + Vector3.forward * side * (depth - stroke) * .5f,
                new Vector3(width, .002f, stroke), lockMaterial);
        }
    }

    public void Animate(float timeLeft)
    {
        AnimateOpening();
        AnimateInspection();
        AnimateBidders();
        if (roundRail.gameObject.activeSelf)
        {
            const float fullLength = 1.23f;
            var width = timeLeft * fullLength;
            timerFill.localScale = new Vector3(Mathf.Max(.001f, width), .003f, .009f);
            timerFill.localPosition = new Vector3((width - fullLength) * .5f, .005f, 0);
            timerRenderer.sharedMaterial = timeLeft <= .25f ? timerLow : outlineMaterial;
            var sinceReveal = Time.unscaledTime - lastRoundReveal;
            var sweeping = lastRoundReveal >= 0f && sinceReveal < .65f;
            revealRail.gameObject.SetActive(sweeping);
            if (sweeping)
            {
                revealRail.localScale = new Vector3(.17f, .005f, .009f);
                revealRail.localPosition = new Vector3(Mathf.Lerp(-.53f, .53f, sinceReveal / .65f), .008f, 0);
            }
        }
        if (scanLine != null)
        {
            var progress = Mathf.Clamp01((Time.unscaledTime - scanStarted) / .65f);
            scanLine.localPosition = new Vector3(0, .008f, Mathf.Lerp(-TableWidth * .5f, TableWidth * .5f, progress));
            if (progress >= 1f)
            {
                Object.Destroy(scanLine.gameObject);
                scanLine = null;
            }
        }
        AdvanceSettlement(Time.unscaledDeltaTime);
    }

    private void ShowIntel(AuctionIntel intel, bool boardChanged)
    {
        var count = (intel?.outlines?.Length ?? 0) + (intel?.qualities?.Length ?? 0);
        if (!boardChanged && count == intelCount) return;
        var gained = count > intelCount;
        intelCount = count;
        if (intelRoot != null)
        {
            intelRoot.gameObject.SetActive(false);
            Object.Destroy(intelRoot.gameObject);
            intelRoot = null;
        }
        scanLine = null;
        if (count == 0) return;
        intelRoot = new GameObject("Private inspection marks").transform;
        intelRoot.SetParent(root, false);

        var outlines = intel.outlines ?? System.Array.Empty<AuctionOutline>();
        var qualities = intel.qualities ?? System.Array.Empty<AuctionQuality>();
        foreach (var outline in outlines)
        {
            var x = outline.x + outline.width * .5f;
            var z = outline.z + outline.depth * .5f;
            DrawOutline(outline, CellCenter(x, z), Cell);
        }
        foreach (var quality in qualities)
        {
            var x = quality.x + .5f;
            var z = quality.z + .5f;
            DrawQuality(quality, CellCenter(x, z), Cell);
        }
        if (gained && openingStarted < 0f)
        {
            scanLine = Box(intelRoot, "Scan sweep", new Vector3(0, .008f, -TableWidth * .5f),
                new Vector3(TableWidth, .002f, .008f), outlineMaterial);
            scanStarted = Time.unscaledTime;
        }
    }

    private void DrawOutline(AuctionOutline outline, Vector3 center, float unit)
    {
        var width = (outline.width - .07f) * unit;
        var depth = (outline.depth - .07f) * unit;
        var stroke = unit * .075f;
        for (var sign = -1; sign <= 1; sign += 2)
        {
            Box(intelRoot, "Private outline", center + Vector3.forward * sign * (depth - stroke) * .5f,
                new Vector3(width, .0005f, stroke), outlineMaterial);
            Box(intelRoot, "Private outline", center + Vector3.right * sign * (width - stroke) * .5f,
                new Vector3(stroke, .0005f, depth), outlineMaterial);
        }
    }

    private void DrawQuality(AuctionQuality quality, Vector3 center, float unit) =>
        Box(intelRoot, "Private quality cell", center + Vector3.up * .0005f,
            new Vector3(unit * .86f, .0005f, unit * .86f), qualityMaterials[quality.tier - 1]);

    private Vector3 CellCenter(float x, float z) => new Vector3(x * Cell - TableWidth * .5f, .0017f, z * Cell - TableWidth * .5f);

    private void BuildOverview(AuctionLot[] lots)
    {
        if (lotsRoot != null)
        {
            lotsRoot.gameObject.SetActive(false);
            Object.Destroy(lotsRoot.gameObject);
            lotsRoot = null;
        }
        if (overviewMesh != null) Object.Destroy(overviewMesh);
        overviewMesh = null;
        ResetSettlement();
        settledHitboxes.Clear();
        if (lots == null || lots.Length == 0) return;
        var ordered = (AuctionLot[])lots.Clone();
        System.Array.Sort(ordered, CompareSettlementLots);
        settlementSteps = new SettlementLot[ordered.Length];
        lotsRoot = new GameObject("Placed auction lots").transform;
        lotsRoot.SetParent(root, false);
        var vertices = new List<Vector3>(lots.Length * 8);
        var triangles = new List<int>[qualityMaterials.Length + 1];
        for (var index = 0; index < triangles.Length; index++) triangles[index] = new List<int>();
        var outlineVertices = new List<Vector3>(lots.Length * 16);
        var outlineTriangles = new List<int>(lots.Length * 24);
        var cell = Cell;
        var boardEdge = TableWidth * .5f;
        const float top = .014f;
        var gap = cell * .045f;
        var stroke = cell * .016f;
        for (var index = 0; index < ordered.Length; index++)
        {
            var lot = ordered[index];
            var tier = Mathf.Clamp(lot.tier - 1, 0, qualityMaterials.Length - 1);
            var x = lot.x * cell - boardEdge;
            var z = lot.z * cell - boardEdge;
            var left = x + gap;
            var back = z + gap;
            var right = x + lot.width * cell - gap;
            var front = z + lot.depth * cell - gap;
            var modelVisible = ordered.Length - index <= DetailedLots;
            var blockHeight = modelVisible ? top : Mathf.Clamp(lot.height * .026f, top, .22f);
            AddBlock(vertices, triangles[tier], left, back, right, front, blockHeight);
            var edge = cell * .065f;
            AddMark(outlineVertices, outlineTriangles, left, back, right, back + edge, .005f);
            AddMark(outlineVertices, outlineTriangles, left, front - edge, right, front, .005f);
            AddMark(outlineVertices, outlineTriangles, left, back + edge, left + edge, front - edge, .005f);
            AddMark(outlineVertices, outlineTriangles, right - edge, back + edge, right, front - edge, .005f);
            var marks = triangles[qualityMaterials.Length];
            for (var col = 1; col < lot.width; col++)
            {
                var boundary = x + col * cell;
                AddMark(vertices, marks, boundary - stroke, back, boundary + stroke, front, blockHeight);
            }
            for (var row = 1; row < lot.depth; row++)
            {
                var boundary = z + row * cell;
                AddMark(vertices, marks, left, boundary - stroke, right, boundary + stroke, blockHeight);
            }
            var lotRoot = new GameObject(lot.name).transform;
            lotRoot.SetParent(lotsRoot, false);
            lotRoot.localPosition = new Vector3((left + right) * .5f, 0, (back + front) * .5f);
            lotRoot.gameObject.SetActive(false);
            settledHitboxes.Add(AddLotHitbox(lotRoot, right - left, front - back, blockHeight), lot);
            var height = blockHeight;
            if (modelVisible)
            {
                var unit = Mathf.Min(cell * .88f, .33f / lot.height);
                Model(lotRoot, lot, unit, top);
                height = top + unit * lot.height;
                if (height > top + .04f)
                    settledHitboxes.Add(AddLotHitbox(lotRoot, lot.width * unit, lot.depth * unit, height), lot);
            }
            settlementSteps[index] = new SettlementLot(lot, lotRoot, height, tier, triangles[tier].Count, marks.Count);
        }
        overviewMesh = new Mesh { name = "Rectangular lot footprints", subMeshCount = triangles.Length };
        overviewMesh.SetVertices(vertices);
        for (var index = 0; index < triangles.Length; index++) overviewMesh.SetTriangles(triangles[index], index);
        overviewMesh.RecalculateNormals();
        var palette = new List<Material>(tileMaterials) { frame };
        lotsRoot.gameObject.AddComponent<MeshFilter>().sharedMesh = overviewMesh;
        lotsRoot.gameObject.AddComponent<MeshRenderer>().sharedMaterials = palette.ToArray();
        for (var index = 0; index < triangles.Length; index++) ShowOverviewTriangles(index, 0);
        BuildSettlementOutlines(outlineVertices, outlineTriangles);
    }

    private static void AddBlock(List<Vector3> vertices, List<int> triangles, float left, float back, float right, float front, float top)
    {
        var first = vertices.Count;
        AddQuad(vertices, left, back, right, front, 0f);
        AddQuad(vertices, left, back, right, front, top);
        for (var side = 0; side < 4; side++)
        {
            var a = first + side;
            var b = first + (side + 1) % 4;
            triangles.Add(a); triangles.Add(b); triangles.Add(b + 4);
            triangles.Add(a); triangles.Add(b + 4); triangles.Add(a + 4);
        }
        AddQuadTriangles(triangles, first + 4);
    }

    private static void AddMark(List<Vector3> vertices, List<int> triangles, float left, float back, float right, float front, float top)
    {
        AddQuadTriangles(triangles, vertices.Count);
        AddQuad(vertices, left, back, right, front, top + .0006f);
    }

    private static void AddQuad(List<Vector3> vertices, float left, float back, float right, float front, float y)
    {
        vertices.Add(new Vector3(left, y, back));
        vertices.Add(new Vector3(left, y, front));
        vertices.Add(new Vector3(right, y, front));
        vertices.Add(new Vector3(right, y, back));
    }

    private static void AddQuadTriangles(List<int> triangles, int start)
    {
        triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
        triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
    }

    private void CreateGrid()
    {
        const int pixelsPerCell = 32;
        const int tileSize = GridTileCells * pixelsPerCell;
        var pixels = new Color32[tileSize * tileSize];
        var baseColor = new Color32(21, 52, 54, 255);
        var fine = new Color32(62, 96, 96, 255);
        var major = new Color32(75, 113, 109, 255);
        for (var z = 0; z < tileSize; z++)
        {
            for (var x = 0; x < tileSize; x++)
            {
                var heavyLine = x < 2 || z < 2;
                var fineLine = x % pixelsPerCell < 2 || z % pixelsPerCell < 2;
                pixels[z * tileSize + x] = heavyLine ? major : fineLine ? fine : baseColor;
            }
        }
        grid = new Texture2D(tileSize, tileSize, TextureFormat.RGBA32, true)
        {
            name = "Tabletop grid tile", wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Trilinear, anisoLevel = 8,
        };
        grid.SetPixels32(pixels);
        grid.Apply(true, true);
        var edge = TableWidth * .5f;
        const float y = .0004f;
        gridMesh = new Mesh { name = "Auction grid" };
        gridMesh.vertices = new[] { new Vector3(-edge, y, -edge), new Vector3(-edge, y, edge),
            new Vector3(edge, y, edge), new Vector3(edge, y, -edge) };
        UpdateGridUv();
        gridMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        var material = Material(0xFFFFFF, 0, true);
        material.SetTexture("_BaseMap", grid);
        var obj = new GameObject("Tabletop grid", typeof(MeshFilter), typeof(MeshRenderer));
        obj.transform.SetParent(root, false);
        obj.GetComponent<MeshFilter>().sharedMesh = gridMesh;
        obj.GetComponent<MeshRenderer>().sharedMaterial = material;
    }

    private void UpdateGridUv()
    {
        var tiles = (float)boardSize / GridTileCells;
        gridMesh.uv = new[] { Vector2.zero, new Vector2(0, tiles), new Vector2(tiles, tiles), new Vector2(tiles, 0) };
    }

    private void Model(Transform parent, AuctionLot lot, float unit, float baseY = 0)
    {
        var group = new GameObject("Model").transform;
        group.SetParent(parent, false);
        group.localPosition = Vector3.up * baseY;
        group.localScale = new Vector3(unit * lot.width, unit * lot.height, unit * lot.depth);
        switch (lot.model)
        {
            case "pearl":
                Box(group, "Pedestal", new Vector3(0, .012f, 0), new Vector3(.94f, .024f, .94f), frame);
                Cylinder(group, "Core", .34f, .11f, .64f, cream);
                for (var i = 0; i < 3; i++)
                {
                    var direction = Quaternion.Euler(0, 120 * i, 0) * Vector3.forward;
                    Beam(group, direction * .41f + Vector3.up * .025f, direction * .14f + Vector3.up * .34f, .072f, cream);
                }
                Sphere(group, "Lower sphere", new Vector3(0, .30f, 0), new Vector3(.71f, .145f, .71f), rose);
                Cylinder(group, "Lower observation ring", .30f, .73f, .018f, gold);
                Sphere(group, "Upper sphere", new Vector3(0, .62f, 0), new Vector3(.51f, .106f, .51f), rose);
                Cylinder(group, "Upper observation ring", .62f, .54f, .014f, gold);
                Cylinder(group, "Upper shaft", .734f, .083f, .20f, cream);
                Sphere(group, "Top sphere", new Vector3(0, .80f, 0), new Vector3(.23f, .046f, .23f), rose);
                Cylinder(group, "Antenna", .90f, .032f, .20f, gold);
                break;
            case "vase":
                Cylinder(group, "Foot", .05f, .47f, .10f, gold);
                Sphere(group, "Glazed body", new Vector3(0, .41f, 0), new Vector3(.84f, .73f, .84f), jade);
                Cylinder(group, "Neck", .78f, .32f, .35f, jade);
                Cylinder(group, "Lip", .959f, .45f, .067f, gold);
                Cylinder(group, "Rim inset", .993f, .33f, .014f, ink);
                break;
            case "ship":
                Sphere(group, "Hull", new Vector3(0, .16f, 0), new Vector3(.96f, .32f, .74f), wood);
                Box(group, "Deck", new Vector3(0, .225f, 0), new Vector3(.70f, .045f, .48f), gold);
                for (var i = -1; i <= 1; i++)
                {
                    var x = i * .25f;
                    Box(group, "Mast", new Vector3(x, .59f, 0), new Vector3(.02f, .69f, .04f), wood);
                    Sphere(group, "Sail", new Vector3(x + .07f, .63f, 0), new Vector3(.16f, .46f, .40f), cream);
                }
                break;
            case "map":
                Box(group, "Parchment", new Vector3(0, .37f, 0), new Vector3(.89f, .74f, .85f), cream);
                Box(group, "Scroll edge", new Vector3(-.44f, .54f, 0), new Vector3(.085f, .92f, .91f), gold);
                Box(group, "Scroll edge", new Vector3(.44f, .54f, 0), new Vector3(.085f, .92f, .91f), gold);
                Sphere(group, "Ink island", new Vector3(-.19f, .74f, -.15f), new Vector3(.26f, .12f, .28f), water);
                Sphere(group, "Ink island", new Vector3(.18f, .74f, .14f), new Vector3(.23f, .13f, .29f), water);
                for (var i = 0; i < 5; i++)
                    Sphere(group, "Dotted route", new Vector3(-.25f + i * .094f, .78f, -.11f + i * .034f),
                        new Vector3(.035f, .09f, .035f), rose);
                break;
            case "staff":
                Box(group, "Staff shaft", new Vector3(0, .37f, -.05f), new Vector3(.26f, .34f, .80f), wood);
                Box(group, "Metal grip", new Vector3(0, .37f, .04f), new Vector3(.37f, .42f, .24f), gold);
                Sphere(group, "Lantern stone", new Vector3(0, .49f, .34f), new Vector3(.80f, .87f, .23f), jade);
                break;
            case "car":
                Box(group, "Sports car chassis", new Vector3(0, .36f, 0), new Vector3(.63f, .35f, .87f), rose);
                Box(group, "Cockpit", new Vector3(0, .67f, -.10f), new Vector3(.46f, .27f, .38f), ink);
                Box(group, "Hood", new Vector3(0, .48f, .23f), new Vector3(.54f, .14f, .34f), rose);
                for (var side = -1; side <= 1; side += 2)
                {
                    Sphere(group, "Wheel", new Vector3(side * .30f, .22f, .29f), new Vector3(.17f, .42f, .21f), frame);
                    Sphere(group, "Wheel", new Vector3(side * .30f, .22f, -.29f), new Vector3(.17f, .42f, .21f), frame);
                }
                break;
            case "gem":
                var diamond = Box(group, "Cut diamond", new Vector3(0, .49f, 0), new Vector3(.55f, .55f, .55f), water);
                diamond.localRotation = Quaternion.Euler(38f, 45f, 22f);
                break;
            default:
                Box(group, "Seal base", new Vector3(0, .24f, 0), new Vector3(.85f, .48f, .85f), jade);
                Sphere(group, "Carved handle", new Vector3(0, .68f, 0), new Vector3(.54f, .64f, .46f), jade);
                Box(group, "Engraved band", new Vector3(0, .075f, 0), new Vector3(.86f, .08f, .86f), gold);
                break;
        }
    }

    private void Beam(Transform parent, Vector3 a, Vector3 b, float width, Material material)
    {
        var beam = Box(parent, "Support", (a + b) * .5f, new Vector3(width, Vector3.Distance(a, b), width), material);
        beam.localRotation = Quaternion.FromToRotation(Vector3.up, b - a);
    }

    private void Cylinder(Transform parent, string name, float y, float width, float height, Material material) =>
        Primitive(parent, name, PrimitiveType.Cylinder, new Vector3(0, y, 0), new Vector3(width, height * .5f, width), material);

    private static Transform Sphere(Transform parent, string name, Vector3 position, Vector3 scale, Material material) =>
        Primitive(parent, name, PrimitiveType.Sphere, position, scale, material);

    private Transform Box(Transform parent, string name, Vector3 position, Vector3 scale, Material material) =>
        Primitive(parent, name, PrimitiveType.Cube, position, scale, material);

    private static Transform Primitive(Transform parent, string name, PrimitiveType shape, Vector3 position, Vector3 scale, Material material)
    {
        var obj = GameObject.CreatePrimitive(shape);
        obj.name = name;
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = position;
        obj.transform.localScale = scale;
        Object.Destroy(obj.GetComponent<Collider>());
        obj.GetComponent<MeshRenderer>().sharedMaterial = material;
        return obj.transform;
    }

    private Material Material(int rgb, float metallic, bool flat = false)
    {
        var color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        var material = new Material(flat ? unlit : lit) { color = color };
        if (!flat)
        {
            material.SetFloat("_Metallic", metallic);
            material.SetFloat("_Smoothness", .34f);
        }
        materials.Add(material);
        return material;
    }

    public void Dispose()
    {
        foreach (var material in materials) Object.Destroy(material);
        Object.Destroy(gridMesh);
        Object.Destroy(grid);
        Object.Destroy(orbitMesh);
        Object.Destroy(settlementOutlineMesh);
        Object.Destroy(magnifierMesh);
        Object.Destroy(vaultOpenCue);
        Object.Destroy(vaultScanCue);
        Object.Destroy(bidSealCue);
        Object.Destroy(bidRevealCue);
        if (overviewMesh != null) Object.Destroy(overviewMesh);
    }
}
