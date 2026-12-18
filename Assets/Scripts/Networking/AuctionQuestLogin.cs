using System;
using System.Collections;
using System.Globalization;
using Oculus.Platform;
using Oculus.Platform.Models;
using UnityEngine;

public static class AuctionQuestLogin
{
    public static IEnumerator Collect(string appId, AuctionLogin login, Action<string> completed)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            completed("请配置此 Quest 应用的 Meta App ID");
            yield break;
        }

        if (!Core.IsInitialized())
        {
            Request<PlatformInitialize> initialize;
            try { initialize = Core.AsyncInitialize(appId); }
            catch (Exception exception)
            {
                completed("Meta 初始化失败：" + exception.Message);
                yield break;
            }
            var setup = new PlatformResponse<PlatformInitialize>();
            yield return setup.WaitFor(initialize);
            if (!setup.Success)
            {
                completed("Meta 初始化失败：" + setup.Error);
                yield break;
            }
        }

        var entitlement = new PlatformResponse();
        yield return entitlement.WaitFor(Entitlements.IsUserEntitledToApplication());
        if (!entitlement.Success)
        {
            completed("当前 Meta 用户缺少应用使用权限：" + entitlement.Error);
            yield break;
        }

        var user = new PlatformResponse<User>();
        yield return user.WaitFor(Users.GetLoggedInUser());
        if (!user.Success || user.Message.Data.ID == 0)
        {
            completed("无法读取 Quest 用户 ID：" + user.Error);
            yield break;
        }

        var proof = new PlatformResponse<UserProof>();
        yield return proof.WaitFor(Users.GetUserProof());
        if (!proof.Success || string.IsNullOrEmpty(proof.Message.Data.Value))
        {
            completed("无法获取 Quest 登录凭证：" + proof.Error);
            yield break;
        }

        login.userId = user.Message.Data.ID.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(user.Message.Data.DisplayName)) login.name = user.Message.Data.DisplayName;
        login.nonce = proof.Message.Data.Value;
        completed(null);
    }

    private class PlatformResponse
    {
        protected Message Reply;
        public bool Success => Reply != null && !Reply.IsError;
        public string Error => Reply?.GetError()?.Message ?? "请求失败或超时";

        public IEnumerator WaitFor(Request request)
        {
            request?.OnComplete(message => Reply = message);
            return Wait();
        }

        protected IEnumerator Wait()
        {
            var deadline = Time.realtimeSinceStartup + 10f;
            while (Reply == null && Time.realtimeSinceStartup < deadline) yield return null;
        }
    }

    private sealed class PlatformResponse<T> : PlatformResponse
    {
        public Message<T> Message => (Message<T>)Reply;

        public IEnumerator WaitFor(Request<T> request)
        {
            request?.OnComplete(message => Reply = message);
            return Wait();
        }
    }
}
