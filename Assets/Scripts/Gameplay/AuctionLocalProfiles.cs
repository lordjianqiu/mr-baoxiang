using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public sealed class AuctionLocalProfiles
{
    public const string DefaultSaveKey = "AuctionLocalProfiles.v1";
    public const int StartingCoins = 3_000_000;
    public const int ReliefThreshold = 1_000_000;
    public const int ReliefCoins = 200_000;
    public const int ReliefLimit = 5;

    public static long Today => (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 28_800_000L) / 86_400_000L;

    [Serializable]
    public sealed class Profile
    {
        public string id;
        public string name;
        public int avatar;
        public long coins = StartingCoins;
        public int nextId = 1;
        public List<AuctionLot> lots = new();
        public long reliefDay;
        public int reliefClaimed;

        public AuctionProfile Summary() => new()
        {
            name = name, coins = coins, lotCount = lots.Count,
            storedValue = lots.Sum(lot => (long)lot.revealedValue),
            reliefDay = reliefDay, reliefClaimed = reliefClaimed,
        };
    }

    [Serializable]
    private sealed class Save
    {
        public string active;
        public List<Profile> profiles = new();
    }

    private readonly Save data;
    private readonly string saveKey;
    public IReadOnlyList<Profile> All => data.profiles;
    public Profile Active => data.profiles.Find(profile => profile.id == data.active);

    public AuctionLocalProfiles(string saveKey = DefaultSaveKey)
    {
        this.saveKey = saveKey;
        var json = PlayerPrefs.GetString(saveKey, "");
        data = string.IsNullOrEmpty(json) ? new Save() : JsonUtility.FromJson<Save>(json) ?? new Save();
    }

    public void Open(string id)
    {
        if (!data.profiles.Any(profile => profile.id == id)) return;
        data.active = id;
        Commit();
    }

    public void Create(string name, int avatar, string existingGuest = null)
    {
        var id = data.profiles.Count == 0 && Guid.TryParseExact(existingGuest, "N", out var previous)
            ? previous.ToString("N") : Guid.NewGuid().ToString("N");
        var profile = new Profile { id = id, name = name, avatar = Mathf.Clamp(avatar, 0, 3) };
        data.profiles.Add(profile);
        Open(profile.id);
    }

    public void ChangeAvatar(int avatar)
    {
        Active.avatar = Mathf.Clamp(avatar, 0, 3);
        Commit();
    }

    public void ClaimRelief()
    {
        var profile = Active;
        var today = Today;
        if (profile.coins >= ReliefThreshold) throw new InvalidOperationException("余额低于 100 万才可领取");
        if (profile.reliefDay > today) throw new InvalidOperationException("请检查设备的日期设置");
        if (profile.reliefDay != today)
        {
            profile.reliefDay = today;
            profile.reliefClaimed = 0;
        }
        if (profile.reliefClaimed >= ReliefLimit) throw new InvalidOperationException("今日已领取 5 次");
        profile.reliefClaimed++;
        profile.coins += ReliefCoins;
        Commit();
    }

    public void Commit()
    {
        PlayerPrefs.SetString(saveKey, JsonUtility.ToJson(data));
        PlayerPrefs.Save();
    }

    public static bool ValidName(string raw)
    {
        var name = raw.Trim();
        if (name.Length < 1 || name.Length > 18) return false;
        return name.All(character => char.IsLetterOrDigit(character) ||
            " -_.'!@#&()+·，。！？（）".IndexOf(character) >= 0);
    }
}
