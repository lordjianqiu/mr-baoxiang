using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Random = UnityEngine.Random;

public sealed class AuctionLocalGame
{
    [Serializable]
    private sealed class Content
    {
        public AuctionGuide guide;
        public AuctionVenue[] venues;
        public int[] weights;
    }

    private sealed class Seat
    {
        public string name, role;
        public long coins;
        public AuctionClosedBid bid;
        public float thinksUntil;
        public readonly Dictionary<int, Known> clues = new();
    }

    private sealed class Known
    {
        public AuctionOutline outline;
        public AuctionQuality quality;
    }

    private const int BoardSize = 20;
    private const int RoundCount = 5;
    private const int RoundMs = 60_000;
    private static readonly int[] Ratios = { 20, 16, 13, 11, 0 };
    private static readonly string[] BotNames = { "林砚", "姜落", "许禾" };
    private static readonly string[] BotRoles = { "surveyor", "curator", "seeker" };
    private static readonly float[] BotBids = { .64f, .81f, .88f };
    private static readonly float[] BotSteps = { .07f, .17f, .11f };
    private static readonly float[] BotFirstRounds = { .30f, .45f, .20f };
    private readonly AuctionLocalProfiles profiles;
    private readonly Content content;
    private readonly Dictionary<string, int> inventory = new();
    private readonly List<AuctionLot> lots = new();
    private readonly List<string> reports = new();
    private Seat[] seats;
    private AuctionClosedBid[] last = Array.Empty<AuctionClosedBid>();
    private string room, result, pack;
    private int round, venueIndex, spent, toolRound, area, winner, collected;
    private long paid, autoSold;
    private float deadline, revealAt = -1f;
    private string[] clues;
    private bool finished;

    public AuctionLocalGame(AuctionLocalProfiles profiles)
    {
        this.profiles = profiles;
        content = JsonUtility.FromJson<Content>(Resources.Load<TextAsset>("AuctionOffline").text);
    }

    public AuctionGuide Guide => content.guide;
    public AuctionVenue[] Venues => content.venues;
    private AuctionLocalProfiles.Profile Profile => profiles.Active;

    public AuctionSnapshot Start(AuctionMatchRequest request, float now)
    {
        venueIndex = Array.FindIndex(Venues, venue => venue.id == request.venue);
        if (venueIndex < 0 || !Guide.roles.Any(role => role.id == request.role))
            throw new InvalidOperationException("请选择有效的角色和场次");
        inventory.Clear();
        foreach (var tool in Guide.tools) inventory[tool.id] = 0;
        spent = 0;
        pack = request.pack;
        var bundle = Guide.packs.FirstOrDefault(item => item.id == pack);
        if (bundle != null)
        {
            spent += bundle.price;
            foreach (var stock in bundle.stock) inventory[stock.id] += stock.count;
        }
        foreach (var tool in request.tools ?? Array.Empty<string>())
        {
            var entry = Guide.tools.FirstOrDefault(candidate => candidate.id == tool);
            if (entry == null) throw new InvalidOperationException("无效的道具");
            inventory[tool]++;
            spent += entry.price;
        }
        if (inventory.Values.Sum() > 5) throw new InvalidOperationException("每局最多携带 5 件道具");
        var fee = Venues[venueIndex].fee;
        if (Profile.coins < fee + spent + 99) throw new InvalidOperationException("金币不足以入场");

        DrawBoard();
        seats = new Seat[4];
        seats[0] = new Seat { name = Profile.name, role = request.role, coins = Profile.coins - fee - spent };
        for (var index = 1; index < seats.Length; index++)
            seats[index] = new Seat { name = BotNames[index - 1], role = BotRoles[index - 1],
                coins = Random.Range(560, 1511) * (1000 + venueIndex * 225) - fee };
        Profile.coins = seats[0].coins;
        profiles.Commit();
        room = Guid.NewGuid().ToString("N").Substring(0, 5).ToUpperInvariant();
        round = 0;
        finished = false;
        winner = -1;
        paid = autoSold = 0;
        collected = 0;
        result = "";
        reports.Clear();
        last = Array.Empty<AuctionClosedBid>();
        OpenRound(now);
        return Snapshot(now);
    }

    public void Act(string action, long amount, float now)
    {
        if (finished || revealAt >= 0f || seats[0].bid != null || now >= deadline)
            throw new InvalidOperationException("本轮已封存");
        if (action == "bid" && (amount < 99 || amount > seats[0].coins))
            throw new InvalidOperationException("请输入余额范围内的有效出价");
        seats[0].bid = new AuctionClosedBid { seat = 0, bid = action == "bid" ? amount : 0, action = action };
        Tick(now);
    }

    public void UseTool(string tool, string mode)
    {
        if (finished || revealAt >= 0f || seats[0].bid != null || toolRound == round)
            throw new InvalidOperationException("本轮道具已锁定");
        if (!inventory.TryGetValue(tool, out var count) || count == 0)
            throw new InvalidOperationException("没有可用的道具");
        var kind = tool == "scanner" ? 1 : tool == "prism" ? 2 : 3;
        if (!Reveal(seats[0], kind, kind == 3 ? 1 : 3, mode == "pair", null))
            throw new InvalidOperationException("这类线索已全部揭示");
        inventory[tool]--;
        toolRound = round;
    }

    public void Tick(float now)
    {
        if (finished) return;
        if (revealAt >= 0f)
        {
            if (now >= revealAt + 3.6f) CloseRound(now);
            return;
        }
        for (var index = 1; index < seats.Length; index++)
            if (seats[index].bid == null && now >= seats[index].thinksUntil) BidAsBot(index);
        if (now < deadline && seats.Any(seat => seat.bid == null)) return;
        revealAt = now;
        for (var index = 0; index < seats.Length; index++)
            seats[index].bid ??= new AuctionClosedBid { seat = index, action = "timeout" };
    }

    public AuctionSnapshot Snapshot(float now)
    {
        var visible = revealAt < 0f || now < revealAt + 1f ? 0 :
            Mathf.Min(4, 1 + Mathf.FloorToInt((now - revealAt - 1f) / .65f));
        var intel = Intel(seats[0]);
        return new AuctionSnapshot
        {
            code = room, phase = finished ? "finished" : "auction", boardSize = BoardSize, yourSeat = 0,
            players = seats.Select((seat, index) => new AuctionPlayer { seat = index, name = seat.name,
                role = seat.role, credits = index == 0 || finished ? seat.coins : 0, ready = true,
                locked = seat.bid != null, isBot = index != 0, finalOffer = finished ? seat.bid.bid : 0 }).ToArray(),
            round = round, roundCount = RoundCount, roundDurationMs = RoundMs, threshold = Ratios[round - 1],
            remainingMs = finished || revealAt >= 0f ? 0 : Mathf.Max(0, Mathf.CeilToInt((deadline - now) * 1000)),
            yourBid = seats[0].bid?.bid ?? 0, minBid = 99, lastBids = last, revealing = revealAt >= 0f,
            revealBids = seats.Take(visible).Select(seat => seat.bid).ToArray(), clues = clues.Take(round).ToArray(),
            lots = finished ? lots.ToArray() : null, winnerSeat = winner, paid = paid, early = result == "ratio",
            result = result, valuedAt = finished ? lots.Sum(lot => (long)lot.revealedValue) : 0,
            occupiedCells = finished ? area : 0, autoSoldValue = autoSold, collectedLotCount = collected,
            venue = Venues[venueIndex].name, entryFee = Venues[venueIndex].fee, gearSpent = spent,
            role = seats[0].role, ready = true, pack = pack, toolUsed = toolRound == round,
            tools = Guide.tools.Select(tool => new AuctionToolStock { id = tool.id, price = tool.price,
                count = inventory[tool.id] }).ToArray(), intel = intel
        };
    }

    public AuctionWarehouse Warehouse(int page)
    {
        var pages = Mathf.Max(1, Mathf.CeilToInt(Profile.lots.Count / 6f));
        page = Mathf.Clamp(page, 0, pages - 1);
        return new AuctionWarehouse { profile = Profile.Summary(), page = page, pages = pages,
            lots = Profile.lots.AsEnumerable().Reverse().Skip(page * 6).Take(6).ToArray() };
    }

    public void Sell(int id)
    {
        var lot = Profile.lots.Find(candidate => candidate.warehouseId == id);
        if (lot == null) throw new InvalidOperationException("未找到这件收藏");
        Profile.coins += lot.revealedValue;
        Profile.lots.Remove(lot);
        profiles.Commit();
    }

    private void OpenRound(float now)
    {
        round++;
        revealAt = -1f;
        deadline = now + 60f;
        toolRound = 0;
        for (var index = 0; index < seats.Length; index++)
        {
            var seat = seats[index];
            seat.bid = null;
            seat.thinksUntil = now + (index == 2 ? 1f : 2f + index * .3f) + Random.Range(0f, 1.3f);
            if (round == 1 && seat.role == "surveyor") Reveal(seat, 1, 8, false, null);
            if (round == 1 && seat.role == "curator") Reveal(seat, 2, 8, false, null);
            if (round == 1 && seat.role == "seeker") Reveal(seat, 1, 1, false, lot => lot.width * lot.depth >= 8);
            if (round == 4 && seat.role == "seeker") Reveal(seat, 3, 3, true, lot => lot.width * lot.depth >= 8);
            if (round == 3 && seat.role == "appraiser") Reveal(seat, 1, 3, true, lot => lot.tier >= 4);
            if (round == 1 && index == 0 && seat.role == "appraiser")
            {
                var high = lots.Count(lot => lot.tier >= 4);
                var lower = high == 0 ? 0 : (high - 1) / 3 * 3 + 1;
                reports.Add(high == 0 ? "断代师 · 本桌无紫色及以上藏品" : $"断代师 · 紫色及以上约 {lower}–{lower + 2} 件");
            }
        }
    }

    private void CloseRound(float now)
    {
        var bids = seats.Select(seat => seat.bid).ToArray();
        var ranked = bids.Where(bid => bid.bid > 0).OrderByDescending(bid => bid.bid).ToArray();
        var leader = ranked.FirstOrDefault();
        var second = ranked.Length > 1 ? ranked[1].bid : 0;
        if (round < RoundCount && leader != null && leader.bid * 10 >= second * Ratios[round - 1])
            Settle(leader, "ratio");
        else if (round == RoundCount)
        {
            if (leader == null) Settle(null, "noBid");
            else if (leader.bid > second) Settle(leader, "highest");
            else
            {
                var tied = ranked.Where(bid => bid.bid == leader.bid).OrderByDescending(bid => last[bid.seat].bid).ToArray();
                if (last[tied[0].seat].bid > last[tied[1].seat].bid) Settle(tied[0], "previous");
                else Settle(null, "tie");
            }
        }
        last = bids;
        if (!finished) OpenRound(now);
    }

    private void Settle(AuctionClosedBid bid, string outcome)
    {
        result = outcome;
        finished = true;
        revealAt = -1f;
        if (bid == null) return;
        winner = bid.seat;
        paid = bid.bid;
        autoSold = lots.Where(lot => lot.tier < 6).Sum(lot => (long)lot.revealedValue);
        collected = lots.Count(lot => lot.tier == 6);
        seats[winner].coins += autoSold - paid;
        if (winner != 0) return;
        Profile.coins = seats[0].coins;
        foreach (var lot in lots.Where(lot => lot.tier == 6))
        {
            lot.warehouseId = Profile.nextId++;
            Profile.lots.Add(lot);
        }
        profiles.Commit();
    }

    private void BidAsBot(int index)
    {
        var seat = seats[index];
        var temperament = index - 1;
        var rival = last.Where(bid => bid.seat != index).Select(bid => bid.bid).DefaultIfEmpty().Max();
        if (round == (index == 2 ? 1 : 2))
            Reveal(seat, seat.role == "curator" ? 1 : 2, 3, index != 2, null);
        var estimate = EstimateForBot(seat);
        var willingness = Mathf.Lerp(BotFirstRounds[temperament], BotBids[temperament], (round - 1) / 4f);
        var cap = Math.Min(seat.coins * BotBids[temperament], estimate * willingness);
        var baseBid = cap * Random.Range(.65f, .86f);
        var follow = rival * (1 + BotSteps[temperament] + Random.Range(.01f, .06f));
        var prior = last.Length == 4 ? last[index].bid : 0;
        var target = prior > rival ? Math.Max(prior, baseBid) : Math.Max(follow, baseBid);
        var bidValue = rival >= cap && round >= 3 ? 0 : (long)(Math.Min(cap, target) / 50) * 50;
        seat.bid = new AuctionClosedBid { seat = index, bid = bidValue >= 99 ? bidValue : 0,
            action = bidValue >= 99 ? "bid" : "pass" };
    }

    private double EstimateForBot(Seat seat)
    {
        double Guess(AuctionLot lot) => lot.valueMin + (lot.valueMax - lot.valueMin) * .22;
        var known = seat.clues.Values.Sum(clue => Candidates(clue).Average(Guess));
        var publicArea = Mathf.CeilToInt(area / 50f) * 50 - 25;
        var knownCells = seat.clues.Values.Sum(clue => clue.outline == null ? 3 : clue.outline.width * clue.outline.depth);
        var weighted = Guide.lots.GroupBy(lot => lot.tier).Sum(tier => tier.Average(Guess) * content.weights[venueIndex * 6 + tier.Key - 1]);
        var weights = content.weights.Skip(venueIndex * 6).Take(6).Sum();
        return known + Math.Max(0, publicArea - knownCells) / 9f * weighted / weights;
    }

    private bool Reveal(Seat seat, int kind, int count, bool pair, Predicate<AuctionLot> filter)
    {
        var options = Enumerable.Range(0, lots.Count).Where(index =>
        {
            seat.clues.TryGetValue(index, out var known);
            return (filter == null || filter(lots[index])) &&
                (((kind & 1) != 0 && known?.outline == null) || ((kind & 2) != 0 && known?.quality == null));
        }).OrderBy(index => seat.clues.ContainsKey(index) == pair ? 0 : 1).ThenBy(_ => Random.value).Take(count).ToArray();
        foreach (var index in options)
        {
            var lot = lots[index];
            if (!seat.clues.TryGetValue(index, out var known)) seat.clues[index] = known = new Known();
            if ((kind & 1) != 0)
                known.outline ??= new AuctionOutline { x = lot.x, z = lot.z, width = lot.width, depth = lot.depth };
            if ((kind & 2) != 0)
                known.quality ??= new AuctionQuality { x = lot.x + Random.Range(0, lot.width),
                    z = lot.z + Random.Range(0, lot.depth), tier = lot.tier };
        }
        return options.Length > 0;
    }

    private IEnumerable<AuctionLot> Candidates(Known clue) => Guide.lots.Where(candidate =>
        (clue.outline == null || candidate.width == clue.outline.width && candidate.depth == clue.outline.depth)
        && (clue.quality == null || candidate.tier == clue.quality.tier));

    private AuctionIntel Intel(Seat seat)
    {
        var outlines = new List<AuctionOutline>();
        var qualities = new List<AuctionQuality>();
        var identified = new List<AuctionLot>();
        long estimate = Math.Max(0, 5 - seat.clues.Count) * Guide.lots.Min(lot => lot.valueMin);
        foreach (var clue in seat.clues.Values)
        {
            if (clue.outline != null) outlines.Add(clue.outline);
            if (clue.quality != null) qualities.Add(clue.quality);
            var candidates = Candidates(clue).ToArray();
            estimate += candidates.Min(lot => lot.valueMin);
            if (clue.outline != null && candidates.Length == 1)
                identified.Add(CopyLot(candidates[0], clue.outline.x, clue.outline.z));
        }
        return new AuctionIntel { estimate = estimate, outlines = outlines.ToArray(), qualities = qualities.ToArray(),
            identified = identified.ToArray(), reports = reports.ToArray() };
    }

    private void DrawBoard()
    {
        lots.Clear();
        area = 0;
        var target = Random.Range(venueIndex == 0 ? (Random.value < .1f ? 70 : 110) : 150 + venueIndex * 25, 401);
        var cells = new bool[BoardSize, BoardSize];
        var tiers = Guide.lots.GroupBy(lot => lot.tier).OrderBy(group => group.Key).Select(group => group.ToArray()).ToArray();
        var weights = content.weights.Skip(venueIndex * 6).Take(6).ToArray();
        var totalWeight = weights.Sum();
        while ((area < target || lots.Count < 5) && area < BoardSize * BoardSize)
        {
            var pick = Random.Range(0, totalWeight);
            var tier = 0;
            for (; tier < weights.Length - 1 && pick >= weights[tier]; tier++) pick -= weights[tier];
            var batch = tiers[tier];
            var candidate = batch[Random.Range(0, batch.Length)];
            var start = Random.Range(0, BoardSize * BoardSize);
            if (!Place(candidate, start, cells) && !Place(tiers[0][0], start, cells)) break;
        }
        var upper = Mathf.CeilToInt(area / 50f) * 50;
        var wide = lots.Count(lot => Math.Max(lot.width, lot.depth) >= 4);
        var upperWide = Mathf.CeilToInt(wide / 3f) * 3;
        var upperCount = Mathf.CeilToInt(lots.Count / 5f) * 5;
        clues = new[] { $"底座共占 {Mathf.Max(5, upper - 49)}–{upper} 格",
            wide > 0 ? "至少一件藏品的底座长边达到 4 格" : "每件藏品的底座长宽均小于 4 格",
            lots.Any(lot => lot.tier >= 4) ? "藏有紫色或更高品质的拍品" : "品质最高为蓝色或以下",
            wide > 0 ? $"长边达到 4 格的藏品有 {upperWide - 2}–{upperWide} 件" : "本桌没有长边达到 4 格的底座",
            $"本桌藏品有 {Mathf.Max(5, upperCount - 4)}–{upperCount} 件" };
    }

    private bool Place(AuctionLot lot, int start, bool[,] cells)
    {
        for (var offset = 0; offset < BoardSize * BoardSize; offset++)
        {
            var cell = (start + offset) % (BoardSize * BoardSize);
            var x = cell % BoardSize;
            var z = cell / BoardSize;
            if (x + lot.width > BoardSize || z + lot.depth > BoardSize) continue;
            var free = true;
            for (var dz = 0; dz < lot.depth && free; dz++)
                for (var dx = 0; dx < lot.width && free; dx++)
                    free = !cells[x + dx, z + dz];
            if (!free) continue;
            for (var dz = 0; dz < lot.depth; dz++)
                for (var dx = 0; dx < lot.width; dx++)
                    cells[x + dx, z + dz] = true;
            var placed = CopyLot(lot, x, z);
            placed.revealedValue = lot.valueMin + Mathf.FloorToInt((lot.valueMax - lot.valueMin) * Mathf.Pow(Random.value, 2));
            lots.Add(placed);
            area += lot.width * lot.depth;
            return true;
        }
        return false;
    }

    private static AuctionLot CopyLot(AuctionLot lot, int x, int z) => new()
    {
        id = lot.id, name = lot.name, model = lot.model, tier = lot.tier, height = lot.height, width = lot.width,
        depth = lot.depth, x = x, z = z, valueMin = lot.valueMin, valueMax = lot.valueMax
    };
}
