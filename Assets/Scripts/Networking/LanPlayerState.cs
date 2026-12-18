using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// One server-owned state object per connected player.
/// </summary>
public sealed class LanPlayerState : NetworkBehaviour
{
    public readonly NetworkVariable<FixedString64Bytes> Nickname = new(
        default,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    public readonly NetworkVariable<bool> IsReady = new(
        false,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    public override void OnNetworkSpawn()
    {
        Nickname.OnValueChanged += OnNicknameChanged;
        IsReady.OnValueChanged += OnReadyChanged;

        if (IsOwner && LanSessionManager.Instance != null)
            SubmitNicknameServerRpc(LanSessionManager.Instance.PlayerNickname);

        NotifyStateChanged();
    }

    public override void OnNetworkDespawn()
    {
        Nickname.OnValueChanged -= OnNicknameChanged;
        IsReady.OnValueChanged -= OnReadyChanged;
        NotifyStateChanged();
    }

    [ServerRpc(RequireOwnership = false)]
    public void SubmitNicknameServerRpc(string requestedNickname, ServerRpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId)
            return;

        var fallback = $"玩家{OwnerClientId}";
        var safeName = Sanitize(requestedNickname, fallback, 24);
        Nickname.Value = new FixedString64Bytes(safeName);
        IsReady.Value = false;
    }

    [ServerRpc(RequireOwnership = false)]
    public void SetReadyServerRpc(bool ready, ServerRpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId)
            return;

        IsReady.Value = ready;
    }

    private void OnNicknameChanged(FixedString64Bytes previousValue, FixedString64Bytes newValue)
    {
        NotifyStateChanged();
    }

    private void OnReadyChanged(bool previousValue, bool newValue)
    {
        NotifyStateChanged();
    }

    private static void NotifyStateChanged()
    {
        if (LanSessionManager.Instance != null)
            LanSessionManager.Instance.NotifyStateChangedFromPlayer();
    }

    private static string Sanitize(string value, string fallback, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return fallback;
        value = value.Trim();
        return value.Length <= maxLength ? value : value.Substring(0, maxLength);
    }
}
