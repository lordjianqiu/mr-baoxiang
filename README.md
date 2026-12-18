# 宝匣拍卖行

Unity 2022.3 四席 MR 盲拍游戏。首次填写昵称并选择头像，之后默认进入上次使用的本机档案。个人大厅可查看资产、仓库或切换用户。单人模式在本机运行，由三位人机入局。局域网使用昵称静默连接主机，支持匹配和好友房。

## 首版玩法

- 1.6 米桌面划分为 20×20 拍品格，单格 8 厘米。系统随机决定装载量，多数局占 120–400 格，约一成稀疏局占 70–119 格。每桌至少 5 件，每件底座为矩形并在同一层摆放。目录含 1×1 钻石、1×5 灯杖、2×2 东方明珠、5×5 跑车和 6×6 藏宝图。
- 竞拍标的是整桌封箱藏品。五轮依次给出占地范围、大底座、高品质、大底座件数和总件数线索。角色技能、道具线索和估价只发给获得它们的玩家。每位玩家的角色、头像和提交状态对四席公开。规则调研和实现细节见[盲拍策划案](Docs/AuctionDesign.md)。
- 测绘员开局看最多 8 件的足迹轮廓，鉴色师开局看最多 8 个品质标记。断代师在首轮了解稀有品件数，第三轮进一步揭示其轮廓。寻珍客首轮找大件，第四轮对大件进行联鉴。系统结合公开线索和私人能力计算估价下限，同一件只计一次。
- 准备时可单买轮廓扫描仪、品质棱镜和联鉴镜，也可选测绘包、鉴色包或互证包。每局只买一套包，总库存上限 5 件，每轮限用 1 件。优先补全或探索可切换，线索已全部揭示时道具不消耗。人机有浮动预算，并根据自己掌握的线索和已公开的历史报价调整策略。
- 新档或新账号获得 3,000,000 金币。余额低于 1,000,000 时可在大厅每次领 200,000，每个档案或账号在北京时间每个自然日最多领取 5 次。初级场免费，中级场 5,000，高级场 20,000。入场费及道具成本在对局开始时支付。成交后，非红色拍品按结算估值自动换成金币，红色拍品进入个人收藏并可手动出售。单人余额、收藏和领取次数随本机档案保存，联机资产与领取次数保存在服务端 SQLite。
- 所有席位每轮共用 60 秒。可在倒计时结束前输入 99 金币至可用余额之间的整数。四席提交完毕或超时后封存 1 秒，然后沿 1 到 4 号席每隔 0.65 秒揭晓一席，揭晓完再判定成交。点「本轮不出价」或超时都记为本轮未出价。
- 出价键盘可填入自己的上轮报价、追加两个零，或把当前输入乘以 1.1、1.3、1.6、2，乘积向上取整。点「确认封存」才提交。
- 藏品图鉴可按品质、宽×深筛选。竞拍中，私人线索可以唯一确认的拍品会显示在原格上。可用控制器射线拿起，支持手部追踪的头显也可近距离捏取。静止 7 秒、拿起另一件或本轮封存后，便飞回原位。
- 每局最多五轮。前四轮在轮末比较最高价和第二高价，达到当轮的 2、1.6、1.3、1.1 倍门槛即提前成交。第五轮价高者得，并列时比较这些玩家的第四轮报价，仍无唯一最高价则流拍。第五轮全席零报价也流拍。结算揭晓具体件数、每件拍品估值、成交价和扣除道具费后的净收益，可在格盘上逐件查看 3D 模型。
- `Server/catalog.json` 配置了 27 种自制拍品。六档估值区间有交叉，单件范围为 99 至 30,000,000 金币。开箱显示每件的着色矩形底座、分格线和简模，桌边可逐件放大检查。[《异环》即刻落槌参考](https://www.ntestation.com/%E5%8D%B3%E5%88%BB%E8%90%BD%E6%A7%8C)
- XR 端使用控制器射线操作。桌面由各头显本地定位，可重摆和微调桌高。四位竞拍者的角色模型坐在桌子周围，座位的名牌和灯光随提交和揭晓更新。

## 本机联调

使用 Node.js 24 或更新版本。PowerShell 从项目根目录运行：

```powershell
$env:AUCTION_DEV_AUTH = '1'
$env:AUCTION_PORT = '8792'
node Server/server.mjs
```

在 Unity 打开 `Assets/Scenes/Auction.unity` 并点击 Play，或启动 `Builds/WindowsReveal/MRAuction.exe`，即可创建本机档案试玩单人模式。选择「局域网」后，主机地址默认是 `http://127.0.0.1:8792`，也可以在连接界面填写其他主机地址。「在线模式」目前显示暂未开放。运行 `node --test Server/auction.test.mjs` 可验证匹配、逐席揭晓和收藏。数据库默认保存在 `Server/auction.sqlite`。

单台 Quest 用 USB 联调时，执行 `adb reverse tcp:8792 tcp:8792`，将 `AUCTION_SERVER_URL` 设为 `http://127.0.0.1:8792`，通过 Unity 菜单 **Tools → MR Baoxiang → Build Quest Development APK** 构建并安装 `Builds/Quest/MRAuction.apk`。多台 Quest 在同一局域网时，用 `AUCTION_HOST=0.0.0.0` 启动开发服务端，并在构建前把 `AUCTION_SERVER_URL` 设为 Quest 可访问的地址，例如 `http://192.168.1.20:8792`。带有效 Meta App ID 的构建会使用真实账号验证。

## Quest 账号与部署

Docker 部署和 PICO 私有远程联调说明见[服务端部署指南](Server/DEPLOY.md)。

在 Meta 后台创建应用，配置与 Android 包名一致的应用，完成 Data Use Checkup 的 User ID 授权，并给测试账号分配访问权限。使用 HTTPS 公网入口转发至 Node 服务。构建时向 Unity 进程提供 `META_APP_ID` 和 `AUCTION_SERVER_URL`，或在 `Auction` 场景的 `Auction Game` 组件里填写这两个公开值，然后使用 **Build Quest Release APK**。

服务端部署时提供 `META_APP_ID`、`META_APP_SECRET`，并关闭 `AUCTION_DEV_AUTH`。客户端读取当前 Quest 账号的应用内数字 ID 和使用一次的证明。服务端向 Meta 验证证明，再绑定此账号并签发自己的会话令牌。App Secret 只保存在服务端。账号和会话保存在 SQLite，`AUCTION_DB` 可指定持久化文件路径。房间和进行中的对局在服务进程内存中，重启后需要重新开房。[Meta 账号验证文档](https://developers.meta.com/vr/documentation/native/ps-ownership/)

## PICO 开发联调

GitHub Releases 提供 PICO 试玩 APK。安装后，在头显的应用列表中打开「宝匣拍卖行」，按系统提示完成透视设置，就能从「单人竞拍」体验人机对局。局域网模式使用房主电脑的服务端地址，两边可在「改主机地址」中填写。

在独立的项目副本中安装 PICO Unity SDK 的 `com.bytedance.pico.xr` 包和 `com.unity.xr.compositionlayers` 2.5.0，保留 OpenXR 作为 Android 的 XR 加载器。在 Android 平台添加 `ENABLE_PICO_OPENXR_SDK` 脚本编译符号，切换到 Android 后运行 `AuctionSetup.BuildPicoDevelopment`。可用 `AUCTION_SERVER_URL` 配置头显可访问的测试服务地址。该构建通过开发访客连接本地联调服务，默认输出到 `Builds/Pico/MRAuction.apk`。[PICO OpenXR 开发指南](https://developer.picoxr.com/document/pico-unity-openxr-guide/)

围桌竞拍版的 USB 联调包是 `Builds/PicoReveal/MRAuctionLocal.apk`，预设 `http://127.0.0.1:8792`。用 USB 连接 PICO 并开启调试后，运行 `adb reverse tcp:8792 tcp:8792` 转发本地服务端。若重新插拔 USB 或重启 ADB，请重新执行转发命令。

用 Wi-Fi 联调时，先确认头显和电脑在局域网中能够互访，再让服务端监听局域网地址，并用电脑的局域网地址作为 `AUCTION_SERVER_URL` 构建 APK。

使用手柄射线指向「出价」，扣扳机打开游戏内数字键盘。逐位点按数字，检查金额，再按「确认封存」。

Unity 2022.3 导出的 Gradle 项目若在读取 Android 35 的 `android.jar` 时出现资源表错误，可以从导出目录用 Unity 自带的 Gradle 运行 `:launcher:assembleDebug`，并用 `-Pandroid.aapt2FromMavenOverride=<SDK>/build-tools/34.0.0/aapt2.exe` 指定已验证可用的 AAPT2。打包时可在空间充足的盘上建立临时工作目录，用进程环境变量 `GRADLE_USER_HOME`、`TEMP`、`TMP` 将 Gradle 缓存和临时文件指向该目录。签名校验通过并复制 APK 后，清理该临时目录。
