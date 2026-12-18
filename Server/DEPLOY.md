# 宝匣拍卖行服务端部署

部署包包含 Node.js 服务、拍品目录、容器配置和测试。账号、金币和收藏保存在 SQLite 卷里。服务使用单实例，重启后需要重开尚在进行的对局。

## Quest 公网部署

在一台装有 Docker Engine 28 或更新版本和 Compose v2 的 Linux 服务器上解压。准备一个指向服务器的域名，并开放 TCP 80 和 443。Caddy 会申请并续期 HTTPS 证书。[Caddy HTTPS 文档](https://caddyserver.com/docs/automatic-https)

把 `.env.example` 复制为 `.env`，在里面填写域名和 Meta 应用 ID。另建 `secrets/meta-app-secret.txt`，文件只写 Meta 应用密钥。以下命令先创建密钥目录，再用编辑器填写内容。

```sh
cp .env.example .env
mkdir -p -m 700 secrets
chmod 700 secrets
touch secrets/meta-app-secret.txt
chmod 600 secrets/meta-app-secret.txt
```

填写配置和密钥后，让容器内的应用用户可以读取挂载的密钥文件。外层目录保留仅所有者可访问的权限。

```sh
chmod 444 secrets/meta-app-secret.txt
docker compose up -d --build
docker compose ps
curl -fsS https://你的域名/health
```

健康检查返回 `{"ok":true}`。构建 Quest 客户端时，将 `AUCTION_SERVER_URL` 设为该 HTTPS 地址，并使用同一 Meta 应用 ID。Meta 应用密钥只放在服务端。公网配置关闭开发访客登录。

更新时运行 `docker compose up -d --build`。备份时先停服，备份 `auction_data` 卷，再启动服务。保留该卷即可在重建容器时沿用账号和收藏。

## PICO 私有远程联调

当前 PICO APK 使用开发访客身份。可在装有 Docker Engine 28 或更新版本的服务器上使用下列独立配置。服务端只发布到服务器自己的回环地址，数据也使用独立的测试卷。[Docker 端口发布说明](https://docs.docker.com/engine/network/port-publishing/)

```sh
docker compose -f compose.pico-test.yaml up -d --build
curl -fsS http://127.0.0.1:8792/health
```

在连接 PICO 的电脑上开一个终端，使用已有的 SSH 账户建立隧道。另开一个终端，使用 ADB 把头显里的 8792 转到电脑的 18792。这样可以沿用现有 USB 联调 APK。

```sh
ssh -N -L 127.0.0.1:18792:127.0.0.1:8792 用户名@服务器
```

```sh
adb reverse tcp:8792 tcp:18792
```

保持 SSH 和 USB 连接，打开游戏后选择「局域网」。回到电脑上的本地测试服时，运行 `adb reverse tcp:8792 tcp:8792`。面向公众发布 PICO 版本前，需要接入可验证的 PICO 账号或其他正式登录方式。
