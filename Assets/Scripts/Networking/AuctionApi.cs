using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

public sealed class AuctionApi
{
    public string Address { get; set; }
    public string Token { get; set; }

    public IEnumerator Send<T>(string path, string body, Action<T> success, Action<long, string> failure, int timeout = 12)
    {
        using var request = new UnityWebRequest(Address + path, body == null ? "GET" : "POST");
        request.downloadHandler = new DownloadHandlerBuffer();
        request.timeout = timeout;
        request.SetRequestHeader("X-Auction-View", "venue-wallet");
        if (body != null)
        {
            request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
            request.SetRequestHeader("Content-Type", "application/json");
        }
        if (!string.IsNullOrEmpty(Token))
            request.SetRequestHeader("Authorization", "Bearer " + Token);

        UnityWebRequestAsyncOperation operation;
        try { operation = request.SendWebRequest(); }
        catch (InvalidOperationException exception)
        {
            failure(0, exception.Message);
            yield break;
        }
        yield return operation;

        if (request.result == UnityWebRequest.Result.Success)
        {
            T result;
            try { result = JsonUtility.FromJson<T>(request.downloadHandler.text); }
            catch (ArgumentException)
            {
                failure(0, "服务端返回了无效的数据");
                yield break;
            }
            success(result);
        }
        else
        {
            var message = request.error;
            try
            {
                var error = JsonUtility.FromJson<AuctionError>(request.downloadHandler.text);
                if (!string.IsNullOrEmpty(error?.error)) message = error.error;
            }
            catch (ArgumentException) { }
            failure(request.responseCode, message);
        }
    }
}

[Serializable] public sealed class AuctionLogin
{
    public string provider;
    public string name;
    public string devId;
    public string userId;
    public string nonce;
}

[Serializable] public sealed class AuctionSession
{
    public string token;
    public string name;
    public AuctionSnapshot room;
    public AuctionProfile profile;
    public AuctionVenue[] venues;
    public AuctionGuide guide;
}

[Serializable] public sealed class AuctionSnapshot
{
    public string code;
    public string phase;
    public AuctionPlayer[] players;
    public AuctionLot[] lots;
    public int yourSeat;
    public int boardSize;
    public int round;
    public int roundCount;
    public long yourBid;
    public int minBid;
    public int remainingMs;
    public int roundDurationMs;
    public int lobbyRemainingMs;
    public string[] clues;
    public AuctionClosedBid[] lastBids;
    public bool revealing;
    public AuctionClosedBid[] revealBids;
    public int winnerSeat;
    public int occupiedCells;
    public long paid;
    public long autoSoldValue;
    public int collectedLotCount;
    public string venue;
    public int entryFee;
    public int gearSpent;
    public bool matching;
    public long valuedAt;
    public int threshold;
    public bool early;
    public string result;
    public string role;
    public bool ready;
    public bool toolUsed;
    public string pack;
    public AuctionToolPack[] packs;
    public AuctionToolStock[] tools;
    public AuctionIntel intel;

    public int RevealedBidCount => revealBids?.Length ?? 0;

    public bool CanSubmit => phase == "auction" && !revealing && players != null && yourSeat >= 0 && yourSeat < players.Length
        && !players[yourSeat].locked && !players[yourSeat].left;
}

[Serializable] public sealed class AuctionPlayer
{
    public int seat;
    public string name;
    public string role;
    public long credits;
    public long finalOffer;
    public bool left;
    public bool isBot;
    public bool ready;
    public bool locked;
}

[Serializable] public sealed class AuctionLot
{
    public string id;
    public string model;
    public string name;
    public int tier;
    public int width;
    public int depth;
    public float height;
    public int x;
    public int z;
    public int revealedValue;
    public int valueMin;
    public int valueMax;
    public int warehouseId;
}

[Serializable] public sealed class AuctionGuide
{
    public AuctionLot[] lots;
    public AuctionGuideEntry[] roles;
    public AuctionGuideEntry[] tools;
    public AuctionGuideEntry[] packs;
}

[Serializable] public sealed class AuctionGuideEntry
{
    public string id;
    public string name;
    public string timing;
    public string description;
    public int price;
    public AuctionToolStock[] stock;
}

[Serializable] public sealed class AuctionProfile
{
    public string name;
    public long coins;
    public int lotCount;
    public long storedValue;
    public long reliefDay;
    public int reliefClaimed;
}
[Serializable] public sealed class AuctionVenue { public string id; public string name; public int fee; public string description; }
[Serializable] public sealed class AuctionMatchRequest { public string venue; public string role; public string pack; public string[] tools; }
[Serializable] public sealed class AuctionWarehouse { public AuctionProfile profile; public int page; public int pages; public AuctionLot[] lots; }
[Serializable] public sealed class AuctionSale { public int id; }
[Serializable] public sealed class AuctionTurn { public int round; public string action; public long amount; }
[Serializable] public sealed class AuctionClosedBid { public int seat; public long bid; public string action; }
[Serializable] public sealed class AuctionOption { public string action; public string choice; public int round; public string scan; }
[Serializable] public sealed class AuctionToolStock { public string id; public int price; public int count; }
[Serializable] public sealed class AuctionToolPack { public string id; public int price; }
[Serializable] public sealed class AuctionIntel { public long estimate; public string[] reports; public AuctionOutline[] outlines; public AuctionQuality[] qualities; public AuctionLot[] identified; }
[Serializable] public sealed class AuctionOutline { public int x; public int z; public int width; public int depth; }
[Serializable] public sealed class AuctionQuality { public int x; public int z; public int tier; }
[Serializable] public sealed class AuctionJoin { public string code; }
[Serializable] public sealed class AuctionError { public string error; }
[Serializable] public sealed class AuctionOk { public bool ok; public AuctionProfile profile; }
