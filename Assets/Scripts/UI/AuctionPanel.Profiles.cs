using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class AuctionPanel
{
    private const int ProfilesPerPage = 4;
    private const string Keys = "abcdefghijklmnopqrstuvwxyz0123456789-_.!@#&()+:/ ";
    private GameObject profileList, profileEditor;
    private InputField typed;
    private Text editTitle, profilePageText;
    private Button editCancel, homeOffline;
    private RawImage[] profileIcons, editIcons;
    private Text[] profileLabels, keyLabels;
    private Button[] profileRows, editAvatars;
    private Action<string, int> createProfile;
    private Action<string> openProfile;
    private Action<int> changeAvatar;
    private Action openNetwork, returnLocal, retryNetwork;
    private IReadOnlyList<AuctionLocalProfiles.Profile> entries;
    private bool localHome = true, editingAddress, editingAvatar, isXr, uppercase, initialized;
    private string activeId;
    private int pageIndex, avatarIndex;
    private bool ProfilesOpen => profileList != null && (profileList.activeSelf || profileEditor.activeSelf);

    public void InitializeProfiles(bool xr, Action<string, int> create, Action<string> open, Action<int> updateAvatar,
        Action network, Action offline, Action reconnect)
    {
        isXr = xr;
        createProfile = create;
        openProfile = open;
        changeAvatar = updateAvatar;
        openNetwork = network;
        returnLocal = offline;
        retryNetwork = reconnect;
        homeOffline = homeRoot.transform.Find("返回本机").GetComponent<Button>();
        var atlas = Resources.Load<Texture2D>("AuctionRolePortraits");

        profileList = Rect(panel, "Saved profiles", 0, 124, 466, 521).gameObject;
        var list = profileList.transform;
        Label(list, "本机用户", 24, 20, 242, 42, 32, TextColor);
        ActionButton(list, "返回", 351, 22, 91, 38, CloseProfiles, Card, TextColor, 19);
        profileRows = new Button[ProfilesPerPage];
        profileIcons = new RawImage[ProfilesPerPage];
        profileLabels = new Text[ProfilesPerPage];
        for (var index = 0; index < ProfilesPerPage; index++)
        {
            var slot = index;
            var row = profileRows[index] = ActionButton(list, "", 24, 78 + index * 77, 418, 66, () =>
            {
                var selection = pageIndex * ProfilesPerPage + slot;
                if (selection < entries.Count) openProfile(entries[selection].id);
            }, Card, TextColor);
            profileIcons[index] = Avatar(row.transform, atlas, 10, 7, 51);
            profileLabels[index] = Label(row.transform, "", 77, 2, 330, 62, 21, TextColor);
        }
        ActionButton(list, "上一页", 24, 393, 103, 38, () => TurnProfiles(-1), Card, TextColor, 17);
        profilePageText = Label(list, "", 132, 395, 200, 35, 19, Muted, TextAnchor.MiddleCenter);
        ActionButton(list, "下一页", 339, 393, 103, 38, () => TurnProfiles(1), Card, TextColor, 17);
        ActionButton(list, "开新档", 24, 451, 272, 52, () => Edit(false, false), Gold, Background, 24);
        ActionButton(list, "换头像", 310, 451, 132, 52, () => Edit(false, true), Card, TextColor, 21);

        profileEditor = Rect(panel, "Profile editor", 0, 124, 466, 523).gameObject;
        var editor = profileEditor.transform;
        editTitle = Label(editor, "", 24, 15, 418, 45, 29, TextColor);
        typed = Input(editor, "输入昵称", "", 24, 65, 418, 42, 180);
        typed.readOnly = xr;
        typed.interactable = !xr;
        editAvatars = new Button[4];
        editIcons = new RawImage[4];
        for (var index = 0; index < editAvatars.Length; index++)
        {
            var selected = index;
            var button = editAvatars[index] = ActionButton(editor, "", 24 + index * 105, 117, 98, 57,
                () => SelectAvatar(selected), Card, TextColor);
            editIcons[index] = Avatar(button.transform, atlas, 24, 4, 50);
            editIcons[index].uvRect = PortraitTile(index);
        }
        if (xr)
        {
            keyLabels = new Text[Keys.Length];
            for (var index = 0; index < Keys.Length; index++)
            {
                var key = index;
                var button = ActionButton(editor, "", 24 + index % 9 * 47, 185 + index / 9 * 42, 42, 38,
                    () => AppendKey(key), Card, TextColor, 19);
                keyLabels[index] = button.GetComponentInChildren<Text>();
            }
            ActionButton(editor, "大小写", 24, 441, 111, 37, () => { uppercase = !uppercase; UpdateKeys(); }, Card, TextColor, 17);
            ActionButton(editor, "退格", 149, 441, 93, 37, () =>
            {
                if (typed.text.Length > 0) typed.text = typed.text.Substring(0, typed.text.Length - 1);
            }, Card, TextColor, 17);
            UpdateKeys();
        }
        editCancel = ActionButton(editor, "返回", 257, 441, 73, 37, CancelEdit, Card, TextColor, 17);
        ActionButton(editor, "确认", 345, 441, 97, 37, ConfirmEdit, Gold, Background, 19);

        var loginRoot = login.transform;
        ActionButton(loginRoot, "改主机地址", 24, 434, 199, 44, () => Edit(true, false), Card, TextColor, 20);
        ActionButton(loginRoot, "返回本机", 240, 434, 202, 44, () => returnLocal?.Invoke(), Card, TextColor, 20);
        profileList.SetActive(false);
        profileEditor.SetActive(false);
        initialized = true;
    }

    public void SetProfiles(IReadOnlyList<AuctionLocalProfiles.Profile> profiles, string active)
    {
        entries = profiles;
        activeId = active;
        nickname.text = CurrentProfile()?.name ?? "";
        homeAvatar.uvRect = PortraitTile(CurrentProfile()?.avatar ?? 0);
        profileEditor.SetActive(false);
        profileList.SetActive(false);
        if (active == null) Edit(false, false);
    }

    public void SetLocalHome(bool local, bool friends = false)
    {
        localHome = local;
        homePlayTitle.text = local ? "单人竞拍" : "局域网匹配";
        homeNetwork.GetComponentInChildren<Text>().text = local ? "局域网" : "好友房";
        homeProfiles.gameObject.SetActive(local);
        homeOffline.gameObject.SetActive(!local);
        homePage = friends ? HomePage.Friends : HomePage.Lobby;
        RefreshViews(local && activeId != null || friends);
    }

    public void SetAddress(string value) => address.text = value;
    private AuctionLocalProfiles.Profile CurrentProfile()
    {
        if (entries == null) return null;
        foreach (var entry in entries) if (entry.id == activeId) return entry;
        return null;
    }

    private static RawImage Avatar(Transform parent, Texture texture, float x, float y, float size)
    {
        var image = Rect(parent, "Avatar", x, y, size, size).gameObject.AddComponent<RawImage>();
        image.texture = texture;
        image.raycastTarget = false;
        return image;
    }

    private void OpenProfiles()
    {
        if (!initialized) return;
        profileEditor.SetActive(false);
        profileList.SetActive(true);
        TurnProfiles(0);
        RefreshViews(activeId != null);
    }

    private void TurnProfiles(int delta)
    {
        var pages = Mathf.Max(1, Mathf.CeilToInt((entries?.Count ?? 0) / (float)ProfilesPerPage));
        pageIndex = Mathf.Clamp(pageIndex + delta, 0, pages - 1);
        profilePageText.text = $"{pageIndex + 1} / {pages}";
        for (var slot = 0; slot < ProfilesPerPage; slot++)
        {
            var index = pageIndex * ProfilesPerPage + slot;
            var profile = entries != null && index < entries.Count ? entries[index] : null;
            profileRows[slot].gameObject.SetActive(profile != null);
            if (profile == null) continue;
            var summary = profile.Summary();
            profileIcons[slot].uvRect = PortraitTile(profile.avatar);
            profileLabels[slot].text = $"{profile.name}{(profile.id == activeId ? "  ·  当前" : "")}\n资产  {Coins(summary.coins + summary.storedValue)}";
        }
    }

    private void CloseProfiles()
    {
        profileList.SetActive(false);
        profileEditor.SetActive(false);
        RefreshViews(activeId != null && localHome);
    }

    private void Edit(bool server, bool avatar)
    {
        editingAddress = server;
        editingAvatar = avatar;
        if (avatar && CurrentProfile() == null) return;
        profileList.SetActive(false);
        profileEditor.SetActive(true);
        editTitle.text = server ? "主机地址" : avatar ? "选择用户头像" : "开新档 · 设置昵称";
        typed.text = server ? address.text : avatar ? CurrentProfile().name : "";
        typed.characterLimit = server ? 180 : 18;
        typed.interactable = !isXr && !avatar;
        foreach (var button in editAvatars) button.gameObject.SetActive(!server);
        if (keyLabels != null)
            foreach (var key in keyLabels) key.transform.parent.gameObject.SetActive(!avatar);
        SelectAvatar(avatar ? CurrentProfile().avatar : 0);
        editCancel.interactable = activeId != null || server;
        RefreshViews(activeId != null && localHome);
        if (!isXr && !avatar) typed.ActivateInputField();
    }

    private void SelectAvatar(int selected)
    {
        avatarIndex = selected;
        for (var index = 0; index < editAvatars.Length; index++)
            editAvatars[index].GetComponent<Image>().color = index == selected ? Teal : Card;
    }

    private void UpdateKeys()
    {
        for (var index = 0; index < keyLabels.Length; index++)
            keyLabels[index].text = Keys[index] == ' ' ? "空格" : Key(index).ToString();
    }

    private char Key(int index) => uppercase ? char.ToUpperInvariant(Keys[index]) : Keys[index];

    private void AppendKey(int index)
    {
        if (typed.text.Length < typed.characterLimit) typed.text += Key(index);
    }

    private void CancelEdit()
    {
        if (editingAddress) CloseProfiles();
        else if (activeId != null) OpenProfiles();
    }

    private void ConfirmEdit()
    {
        var input = typed.text.Trim();
        if (editingAddress)
        {
            SetAddress(input.Contains("://") ? input : "http://" + input);
            CloseProfiles();
            retryNetwork();
        }
        else if (editingAvatar) changeAvatar(avatarIndex);
        else if (AuctionLocalProfiles.ValidName(input)) createProfile(input, avatarIndex);
        else editTitle.text = "请输入 1–18 字的昵称";
    }
}
