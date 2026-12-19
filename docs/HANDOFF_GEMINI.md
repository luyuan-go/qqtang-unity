# 交接给 Gemini

> **第 7 节是最新的交接**（2026-12-19）：用对照工具跑 1 亿局手感对照，外加一处客户端修复的构建和冒烟。
> **第 0 节是新交接**（2026-12-10 写，2026-12-13 更新）：商业服、客户端商业接入和商城界面，还没验收。
> 第 1–6 节是 2026-12-08 的泡泡皮肤验收，已于当天 6 条用例全部通过，留作记录。截图在 `local-runtime/skin-check/qa-evidence/`，日志是同目录下的 `client-a.log` 和 `client-b.log`。2026-12-09 跟进：商城和背包已改用新名字（见第 4 节）。

## 0. 商业服、客户端商业接入与商城界面（2026-12-13 更新）

设计和接口全在 [COMMERCE_SERVICE.md](COMMERCE_SERVICE.md)。这里只写你要做的事。没有分支：商业服和客户端接入已经在提交 `7247a61` 里，12 月 13 日的改动（商城界面、背包上限检查、按所见价格成交）还在 `main` 的工作区里，没有提交。

### 0.1 现在的状态

| 项 | Claude Code 做过的检查 | 没做的 |
|---|---|---|
| 商业服（`services/commerce/`，Go） | `go build`、`go vet`、`gofmt` 干净；不需要数据库的测试全过 | 依赖 PostgreSQL 的 13 个测试**一次都没跑过**；进程没有真正启动过 |
| 客户端 `Core` | CoreTests 40/40 | — |
| 客户端 Unity 层 | 用 Unity 生成的工程文件做过一次只编译检查，0 错 0 警告 | 没有做 Unity 构建，没有在游戏里看过 |
| 商城界面（`Unity/UI/CommerceView.cs`，另外在 `LobbyAndNavView.cs`、`InventoryShopCraftView.cs` 里各加了几行） | 同上，只编译检查 | **没有人看过画面**。版式、字号、皮肤都没有对照截图核过（0.7） |

这套接口是手写 JSON，没有协议生成这一步，不用找生成脚本。

### 0.2 编译

1. 确认没人动过只读目录，输出必须为空：
   ```powershell
   git diff --name-only HEAD -- server/
   ```
2. 客户端核心测试，要全部通过（写这一节时是 40/40，2026-12-19 加了一项，现在是 41/41）：
   ```powershell
   dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --unit-only
   ```
3. Unity 构建，要 `Errors=0 Warnings=0`。先关掉正在跑的客户端。
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools/build-unity-client.ps1 -SkipArtPrepare
   ```
   Unity 会给新文件生成 `.meta`：`Assets/Scripts/Core/Commerce.meta`、`Core/Commerce/CommerceClient.cs.meta`、`Unity/CommerceHttpTransport.cs.meta`、`Unity/UI/CommerceView.cs.meta`。它们要和代码一起提交。
4. 商业服（本机 Go 是 1.24，`go.mod` 要 1.26，用已缓存的工具链）：
   ```powershell
   cd services/commerce; $env:GOTOOLCHAIN = "go1.26.11"; go build ./...; go vet ./...
   ```

### 0.3 跑依赖数据库的测试

需要 Docker Desktop。这些测试**每次都会把目标库整个清空重建**，所以单独建一个库，不要指向你想保留数据的库。

```powershell
docker compose -f services/commerce/docker-compose.yml up -d
```

```powershell
docker compose -f services/commerce/docker-compose.yml exec postgres createdb -U commerce commerce_test
```

```powershell
cd services/commerce; $env:GOTOOLCHAIN = "go1.26.11"; $env:COMMERCE_TEST_DATABASE_URL = "postgres://commerce:commerce@127.0.0.1:5432/commerce_test?sslmode=disable"; go test ./... -count=1 -v
```

预期：`internal/commerce` 里 14 个测试全部 `PASS`，没有 `SKIP`。出现 `SKIP` 说明环境变量没生效。

最要紧的是这几个，它们对应的修复只做过纸面推演：

| 测试 | 验证的是 |
|---|---|
| `TestPlayersGiftingEachOtherAtOnceDoNotDeadlock` | 两人同时互赠不死锁 |
| `TestOrderNeedsAnAccountThatHasSignedIn` | `INSERT ... SELECT` 的参数类型推断没写错；没有账号时返回 404 |
| `TestDevSignInNeverTakesOverAnotherSignInsAccount` | 本地登录的两种边界情况不再是 500 |
| `TestAccountFirstSeenAsAGiftRecipientIsStillManaged` | 先被赠礼建出来的账号仍然是托管账号 |
| `TestConcurrentPurchasesOfOneSkinChargeOnce`、`TestRefundTakesBackGiftsUntilTheDebtIsCovered` | 并发只扣一次；退款追回赠礼 |
| `TestAFullBackpackIsRefusedBeforeItCostsAnything` | 背包满 500 种时不卖、不领，不扣灵石 |
| `TestPurchaseChargesOnceAndDelivers` | 除了只扣一次，还包括：价格和现价不一致时拒绝 |

有失败的话，把完整输出交回 Claude Code，不要改 `services/commerce/` 里的代码。

### 0.4 商业服冒烟（用 HTTP，不需要界面）

启动顺序：数据库（上一步已起）→ 游戏服 → 商业服。商业服启动时会向游戏服读物品表来校验商品目录，游戏服没起它就起不来。

```powershell
& ".\local-runtime\qqt-server.exe" -config ".\local-runtime\server-unity-local.json"
```

```powershell
cd services/commerce; $env:GOTOOLCHAIN = "go1.26.11"; go run ./cmd/commerce -config commerce.example.json
```

看到 `commerce service listening` 就是起来了。如果报 `catalog ...: ... item N is not a cosmetic`，说明示例目录里的某个物品 ID 在这台机器的游戏物品表里不是装扮，把那一行报给 Claude Code。

然后在另一个 PowerShell 窗口里整段执行：

```powershell
$base = "http://127.0.0.1:18200"
$s = Invoke-RestMethod -Method Post -Uri "$base/v1/auth/login" -ContentType "application/json" -Body '{"provider":"dev","credential":"1000001"}'
$h = @{ Authorization = "Bearer $($s.token)" }
Invoke-RestMethod -Uri "$base/v1/catalog" | ConvertTo-Json -Depth 5
$o = Invoke-RestMethod -Method Post -Uri "$base/v1/orders" -Headers $h -ContentType "application/json" -Body '{"product_id":"spirit-300","provider":"dev"}'
Invoke-RestMethod -Method Post -Uri "$base/v1/dev/orders/$($o.id)/pay" -Headers $h -ContentType "application/json" -Body '{}'
Invoke-RestMethod -Method Post -Uri "$base/v1/purchases" -Headers $h -ContentType "application/json" -Body '{"request_id":"smoke-1","sku":"bubble-1445","price":120}'
Start-Sleep -Seconds 3
Invoke-RestMethod -Uri "$base/v1/me" -Headers $h | ConvertTo-Json -Depth 5
(Invoke-RestMethod -Uri "http://127.0.0.1:18100/gm/api/accounts/1000001").profile.inventory | Where-Object id -eq 1445
Invoke-RestMethod -Uri "$base/v1/pass" -Headers $h | ConvertTo-Json -Depth 5
```

| # | 看什么 | 预期 |
|---|---|---|
| 1 | 登录 | `uin` 是 1000001，没有 `game_password`（测试账号保留自己的密码） |
| 2 | 支付 | 订单 `state` 从 `created` 变成 `paid` |
| 3 | 购买 | `balance` 是 180（300 − 120） |
| 4 | `/v1/me` | `balance` 180；`items` 里有 `item_id` 1445 且 `delivered` 为 `true` |
| 5 | GM 查背包 | 有一行 `id` 1445、`quantity` 1 |
| 6 | 把购买那一行原样再执行一次 | 应答和第一次相同，余额仍是 180 |
| 7 | 把 `request_id` 改成 `smoke-2` 再买同一件 | 409，`error` 是 `already_owned` |
| 7b | 买 `bubble-1189`，`price` 故意写成 1 | 409，`error` 是 `price_changed`，余额不变 |
| 8 | `/v1/pass` | `points` 等于 3×胜场 + 2×（负场 + 平场），含冒险模式 |

如果第 3 步就是 `already_owned`，说明 1000001 早就有 1445，换成 `bubble-1189` 再试。

退款（会把余额扣成 −120，自己买的皮肤不收回）：

```powershell
$body = '{"order_id":"' + $o.id + '","provider_txn":"dev-' + $o.id + '","amount_cents":3000,"kind":"refunded"}'
$hmac = [System.Security.Cryptography.HMACSHA256]::new([Text.Encoding]::UTF8.GetBytes("local-dev-only"))
$sig = -join ($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes($body)) | ForEach-Object { $_.ToString("x2") })
Invoke-RestMethod -Method Post -Uri "$base/v1/payments/dev/notify" -Headers @{ "X-Dev-Signature" = $sig } -ContentType "application/json" -Body $body
Invoke-RestMethod -Uri "$base/v1/me" -Headers $h | ConvertTo-Json -Depth 5
```

预期：`balance` 是 −120；整段再执行一次，余额不变。之后任何购买都返回 402 `insufficient_funds`。

想从头再来：停掉商业服，执行 `docker compose -f services/commerce/docker-compose.yml down -v` 再 `up -d`。游戏服那边发出去的物品要用 GM 接口删（玩家离线时 `DELETE /gm/api/accounts/{uin}/inventory/{itemId}`）。

### 0.5 客户端冒烟

| # | 操作 | 预期 |
|---|---|---|
| 1 | 三个服务都在跑。客户端用 1000001 登录 | 正常进大厅。`Player.log` 里没有异常。商业服的日志里出现 `/v1/auth/login`、`/v1/catalog`、`/v1/me`、`/v1/pass` 四行，状态码都是 200 |
| 2 | 0.4 里买的 1445，在客户端背包里找 | 登录后就在背包里（不用游戏服重新下发） |
| 3 | 客户端保持登录，用 0.4 的办法再买一件（例如 `bubble-1189`，`price` 120），然后打完一局 | 结算后背包里出现新买的这件，不用重新登录 |
| 4 | 穿上新买的泡泡，开一局 | 两个客户端里看到的都是新皮肤 |
| 5 | **不启动**商业服，客户端登录、开局、结算、打开商城页 | 一切照常。没有吐司，没有异常。商城页和以前一样，只有糖币商城 |
| 6 | 接着第 5 步，不退出客户端，把商业服启动起来，再点一次商城页签 | 顶上出现「糖币商城 / 灵石商城 / 通行证」这一条，不用重新登录 |
| 7 | 客户端登录着的时候停掉商业服，打完一局 | 一切照常，没有吐司 |

### 0.6 战场外观

脚印、残影、入场特效还没有美术，现在显示的是占位图：柔光圆点或光环，颜色由物品 ID 决定。先用 GM 接口把物品发给测试账号，再在背包里穿上：

```powershell
foreach ($id in 401, 231, 13) { Invoke-RestMethod -Method Put -Uri "http://127.0.0.1:18100/gm/api/accounts/1000001/inventory/$id" -ContentType "application/json" -Body '{"quantity":1}' }
```

401 是脚印，231 是残影，13 是入场特效。发完要重新登录才看得到（这是 GM 直发，不走商业服）。如果背包界面穿不上这三类，就照第 2 节的办法用验收服务器，在 `local-runtime/skin-check/seeds.json` 的 `inventory` 和 `assignments` 里预置，槽位名分别是 `footprint`、`phantom`、`entrance`。

| # | 看什么 | 预期 |
|---|---|---|
| 1 | 开局的 3 秒准备阶段 | 穿了入场特效的玩家脚下有一个光环扩散开，约 1 秒消失。不延长开局 |
| 2 | 跑动 | 身后每隔不到半格留下一个脚印点和一团残影，很快淡出 |
| 3 | 泡泡、水柱、方块、其他玩家 | 脚印、残影、光环永远在它们**下面**，任何时候都不遮挡 |
| 4 | 走进可以藏身的草丛或树冠 | 里面不留脚印和残影 |
| 5 | 被泡泡困住 | 不留脚印和残影 |
| 6 | 另一个客户端 | 看到的效果相同（外观读的是进房快照，对方要在进房前穿好） |
| 7 | 帧率和手感 | 和没穿时没有区别。有区别请记下复现步骤交回，不要自己调 |
| 8 | 离线 1v1 | AI 没有任何外观 |

水柱皮肤（`skins/flame_<ID>_f0..f8.png`）目前没有图，所以所有人的水柱都还是默认的，这是预期。

「经典显示」在设置里，验收见 0.7。激励视频试穿要等小游戏平台层接好视频才会出现入口，桌面版看不到，这是预期。

### 0.7 商城界面验收

界面已经写好，需要你在游戏里看一遍。设计和每条规则的理由在 [COMMERCE_SERVICE.md](COMMERCE_SERVICE.md) 第 8.3 节。三个服务都要在跑，用 1000001 登录。

开始前让两个测试账号回到「没买过任何东西」：按 0.4 末尾清空商业服数据库；两个客户端都退出后，用 GM 接口删掉之前发过的泡泡：

```powershell
foreach ($u in 1000001, 1000002) { foreach ($id in 1189, 1445) { Invoke-RestMethod -Method Delete -Uri "http://127.0.0.1:18100/gm/api/accounts/$u/inventory/$id" | Out-Null } }
```

先把功能走一遍：

| # | 操作 | 预期 |
|---|---|---|
| 1 | 点商城页签 | 顶上有一条：三个子页签、灵石余额、「充值」。默认停在糖币商城 |
| 2 | 在糖币商城搜 1189、1445、401 | 搜不到：它们是灵石商品或通行证奖励。停掉商业服再重新登录，就又能搜到 |
| 3 | 灵石商城 | 两款泡泡，图是红灯笼和青玉金龙（对局里的真实样子），不是旧图标。价格 120 灵石。桌面版没有试穿入口 |
| 4 | 余额为 0 时点「购买」 | 弹确认框，写着「还差 120」，按钮是「去充值」 |
| 5 | 充值 ¥30 档 | 余额变成 300。没有任何首充、限时提示 |
| 6 | 点「购买」→「确认购买」，快速连点两下 | 只扣一次。余额 180。这一行先变「发放中」，一两秒后变「已拥有」，背包里有这件 |
| 7 | 把另一款送给 1000002 | 要填对方 UIN。填自己、填空、填 0 都会提示重填，不会发请求。送成功后吐司写「已赠送给 1000002」，「本周还能送」减 1。对方重新打开商城页或打完一局，背包里就有 |
| 8 | 送给一个不存在的 UIN（例如 999） | 吐司「没有找到这位玩家或这件商品」，余额不变 |
| 9 | 通行证页 | 第 1 卷，10 级，每级两栏：免费、典藏。进度等于 3×胜 + 2×（负 + 平），12 分一级 |
| 10 | 打到有奖励可领（免费轨第 2 级，24 分） | 子页签和顶栏的商城页签上各出现一个红点。点「领取」后红点消失，奖励进背包 |
| 11 | 解锁典藏轨（180 灵石，余额不够就再充一次） | 已达到的典藏奖励马上变成「可领取」 |
| 12 | 设置 → 打开「经典显示」，开一局 | 这个客户端里所有人都是默认泡泡，没有脚印、残影、入场特效；另一个已经开着的客户端不受影响（两个客户端共用 PlayerPrefs，重启后会一起变）。关掉后从下一局起恢复 |
| 13 | 开着确认框时切到别的页签再切回来 | 确认框已经关掉 |

再看画面。**我没有看过任何一张截图**，所以下面这些都要你判断，按 [AGENTS.md](../AGENTS.md) §2.5 的标准：

- 文字有没有被截断或挤在一起。分别看 1280×720、940×554、手机宽屏（例如 2400×1080）和 4:3。
- 子页签、货架行、通行证行的间距和字号，和你做的其他面板是否一致。
- 确认框和充值框的边框花纹有没有压到文字。充值框有 7 档，是最高的一个。
- 设置窗口加了一行开关，高度从 440 调到 478，看看底部按钮是否还在框内。

版式、间距、字号、皮肤、图标，你可以直接改 `CommerceView.cs`。**规则不要改**：默认停在糖币商城、花灵石先确认、第一次点就关确认框、红点只在能领奖时亮、不加倒计时和弹窗。

### 0.8 不要做

- 不要改 `server/`，不要动移动、同步、判定代码。
- `CommerceView.cs` 只改版式和皮肤，规则见 0.7 末尾。
- 不要改 `services/commerce/`、`Core/Commerce/`、`CommerceHttpTransport.cs`，以及 `QqtangGameApp`、`BattleArena3DView`、`ArtAssetResolver` 里的商业和外观代码。有问题把复现步骤和日志交回 Claude Code。
- 不要把 `commerce.example.json` 里的密钥用到任何对外的环境。
- 不要把图片和 `local-runtime/` 下的任何东西提交进 Git。

## 1. 改了什么

开局时给每个玩家算一次「这局所用角色上穿的泡泡皮肤」。战场按泡泡的主人换贴图，所有人看到的一样。

- **皮肤从哪里读**
  - 自己：读本地背包 `ClientStateStore.Inventory`。
  - 别人：读进房时服务端发来的成员快照 `PlayerInfoInRoomOld.Items`。
- **怎么判定穿了哪个**：在 `StaticCatalogs.EquippedBubbleSkin(items, roleId)` 里，同时满足下面四条才算：
  - `Status == 1`
  - `RoleId` 等于本局角色
  - `Quantity > 0`
  - 类别是 `bomb`（泡泡皮肤，商品类型 769）
- **战场怎么画**：`BattleArena3DView.BubbleSkinByPlayer[玩家ID]` 交给 `ArtAssetResolver.GetAnimatedBubbleSprite`，读取 `ArtCache/daoist/skins/bubble_<ID>_f0..f2.png`。
  - 皮肤帧和默认泡泡帧的像素尺寸不一致时，自动退回默认泡泡，并在日志里打警告。
- **换装**：服务端每个角色只有一个泡泡槽。客户端 `QqtangGameApp.RequestSetItemStatus` 装备新泡泡时，会在本地把同角色的旧泡泡标成未装备。
- **首批两款**：图已经在本机缓存 `client/Assets/StreamingAssets/ArtCache/daoist/skins/`，共 6 张。

| 物品 ID | 新名字 | 长相 | 原表名字 |
|---|---|---|---|
| 1189 | 春雷灯笼糖泡 | 红色灯笼泡，金色祥云纹，左上角红流苏 | 雷电糖泡 |
| 1445 | 金龙贺岁糖泡 | 青玉色透明泡，金龙盘绕，左边挂红中国结 | 龙之糖泡 |

- **已经验证过的**
  - CoreTests 单元测试 36/36 通过。
  - 联机测试 51 项全部通过。其中 10b 是：1000001 买 1189 并穿到角色 1，另一个客户端能在房间快照里读到。
  - Unity 构建 `Errors=0 Warnings=0`。

## 2. 准备环境

1. 先停掉正在跑的 `qqt-server` 和客户端。验收服务器用的也是 18000、18001、18100 这几个端口。
2. 客户端直接用 `local-runtime/build/QqtangDaoistClient.exe`，它已经包含这次的改动。要重建的话：
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools/build-unity-client.ps1 -SkipArtPrepare
   ```
3. 缓存里已经有图，不用跑 `prepare-art-cache.py`。
   - 皮肤源图已提交到美术仓库 `E:\work\qqtang-daoist-remake`（`codex/initial-public` 分支，提交 `ae69609f7`）。
   - 在本机跑同步没问题。推送到 GitHub 之前，如果脚本走 GitHub 自动拉取，就拿不到这 6 张图，游戏里只会显示默认泡泡。
4. 启动验收专用服务器。它用独立的数据库，不影响平时的 `local-runtime/qqtang.sqlite`：
   ```powershell
   & ".\local-runtime\qqt-server.exe" -config ".\local-runtime\skin-check\server.json"
   ```
   - 第一次启动时，会按 `local-runtime/skin-check/seeds.json` 预置：
     - 1000001：背包里有 1189 和 1445；角色 1（清微童子）穿着 1189。
     - 1000002：背包里有 1445；角色 2（玄素仙姬）穿着 1445。
   - 想从头再来：停服，删掉 `local-runtime/skin-check/qqtang.sqlite*`。
5. 开两个客户端，各写各的日志。两个实例共用一个 Player.log 会互相抢。下面的窗口尺寸能在 1920 宽的屏幕上左右并排。
   ```powershell
   Start-Process ".\local-runtime\build\QqtangDaoistClient.exe" -ArgumentList "-screen-fullscreen 0 -screen-width 940 -screen-height 554 -logFile F:\game\qqtang-unity\local-runtime\skin-check\client-a.log"
   ```
   ```powershell
   Start-Process ".\local-runtime\build\QqtangDaoistClient.exe" -ArgumentList "-screen-fullscreen 0 -screen-width 940 -screen-height 554 -logFile F:\game\qqtang-unity\local-runtime\skin-check\client-b.log"
   ```
6. 登录。两个客户端共用 PlayerPrefs，会记住上次的账号和角色，所以一律用快捷按钮：
   1. 在 A 上点「道长一号 (1000001)」，会自动选角色 1。
   2. 在 B 上点「仙姬二号 (1000002)」，会自动选角色 2。
   3. 两边都点「联机登录灵葫堂」。

## 3. 验收用例

| # | 操作 | 预期 |
|---|---|---|
| 1 | A 建房，B 进房。A 用角色 1，B 用角色 2，开局。双方各放几个泡泡（空格键或 J 键） | 两个窗口里都一样：A 的泡泡是红灯笼（1189），B 的泡泡是青玉金龙（1445） |
| 2 | 在同一局里细看 | 皮肤泡泡和默认泡泡占格一样大，不偏位；3 帧动画的节奏和默认泡泡相同；同时有好几个泡泡时，帧是错开的；爆炸和水柱跟原来一样 |
| 3 | B 在房间里换成角色 3，再开一局 | B 的泡泡变回默认（皮肤按角色穿，角色 3 没穿）；A 不受影响 |
| 4 | 两人都退出房间。A 当前角色是 1，在大厅背包里装备 1445。然后重新建房、进房、开局 | 装备后，背包里的 1189 立刻显示为未装备；开局后两个窗口里 A 的泡泡都变成金龙 |
| 5 | 不登录，直接在登录页点「离线 1v1」 | 默认泡泡，因为没登录时背包是空的。AI 的泡泡永远是默认的 |
| 6 | 打开 `client-a.log` 和 `client-b.log` | 没有 `Bubble skin ... showing the default bubble.` 这条警告，也没有异常 |

## 4. 已知问题

下面这些不是这次改动引入的，有的在你负责的范围里。

- **在房间里换泡泡，对方看不到**
  - 原因：服务端换装后只给本人刷新背包，不会重发房间成员快照。
  - 结果：自己这边立刻生效，对方要等你重新进房才看到。
  - Gemini 验收时发现：房间界面没有背包入口，所以现在从界面上碰不到这个问题。以后如果在房间里加背包入口，要先补上这块。
- **名字已改好，图标还是旧的**
  - 原来的说法不对：名字不是来自 `StaticCatalogs.cs` 第 309–310 行，那只是找不到数据文件时的兜底种子。实际显示的名字来自 `StreamingAssets/Catalogs/` 下的 `Commodity.ini`（商城）和 `item-id-catalog.json`（背包）。
  - 现在由 `StaticCatalogs.BubbleSkinNames` 在加载后覆盖成新名字。要等重新构建客户端才生效。
  - 商城和背包的图标走 UI 图标加载，归你。
- **背包里看不出穿在哪个角色上**：物品数据里有 `RoleId`，界面没显示。归你。
- **其他装扮槽也有同样的本地状态问题**
  - 帽子、衣服等装扮在本地装备时，不会把同槽的旧装备标成未装备。服务端的数据是对的，重新登录后就正常。
  - 修法可以参照 `QqtangGameApp.RequestSetItemStatus` 里处理泡泡的那一段。在 UI 侧修的话属于你的范围。

## 5. 不要做

- 不要改 `server/`，不要动移动、同步、手感相关的代码。
- 不要把图片和 `local-runtime/` 下的任何东西提交进 Git。
- 皮肤渲染出问题时（尺寸不对、帧没错开、把一个人的泡泡显示成了别人的），请记下复现步骤和日志交回 Claude Code。不要直接改 `BattleArena3DView` 或 `ArtAssetResolver.GetAnimatedBubbleSprite`。

## 6. 以后加新皮肤

步骤见 `docs/MONETIZATION_PLAN.md` 第 9 节的「加新皮肤的步骤」。

## 7. 手感两端对照：跑 1 亿局（2026-12-19 交接）

用户要求：按 Claude Code 核对手感的同一套办法，跑 1 亿局对照。办法、数据格式、判定规则都写在 [HANDOFF_CLAUDE_CODE.md](HANDOFF_CLAUDE_CODE.md) 的“两端对照工具”一节，这里只写你要做的事。

### 7.1 这是什么

一条命令 `tools/run-parity-diff.ps1`：让 `server/` 里的参考引擎和客户端核心 `client/Assets/Scripts/Core` 跑同样的随机输入，每一步的结果逐字比较。它不启动游戏，不需要服务器进程，不需要数据库，也不动 `server/`（它在 `%TEMP%\qqtang-parity-diff` 里复制一份再用）。

“一局”是一段几秒钟的随机对局：随机小地图，一个角色随机地走、拐、顶泡、放泡，直到被困或者走满 150~399 步。它不是一场完整的 8 人比赛。

### 7.2 现在的状态

| 项 | Claude Code 做过的 | 没做的 |
|---|---|---|
| 对照工具 | 快速检查通过；修复之后累计约 409 万局（6.3 亿步）全部一致；故意改错的自检都能报出来 | 1 亿局没有跑完，只跑了前 16 批 |
| 客户端核心的一处修复：箱子在 500 ms 倒计时里再被炸一次，倒计时要重新算（`Rule1BattleSimulation.cs`，是这套对照查出来的） | CoreTests 41/41；对照一致 | 没有做 Unity 构建，没有在游戏里看过 |

这些改动已于 2026-12-19 提交到 `main`（`git log --oneline -1 -- tools/run-parity-diff.ps1` 能看到是哪一次）：`client/Assets/Scripts/Core/Battle/Rule1BattleSimulation.cs`、`client/CoreTests/NativeParityTests.cs`、`tools/run-parity-diff.ps1`、`tools/parity-diff/`、两份交接文档。

### 7.3 先做的检查

1. 只读目录没有人动过，输出必须为空：
   ```powershell
   git diff --name-only HEAD -- server/
   ```
2. 客户端核心测试，要 41 项全过：
   ```powershell
   dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --unit-only
   ```
3. 对照的快速检查，十几秒（另加编译）：
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools/run-parity-diff.ps1
   ```
   应该看到 10 行 `MATCH`，然后是 `RESULT: client core is identical to the reference engine on every case.`，退出码 0。

### 7.4 跑 1 亿局

什么时候开始由用户定：它会让 CPU 满载十个小时上下。

分三段跑。三段的种子相同，后一段会跳过前一段已经比完的批，所以不会重复花时间。

```powershell
# 第一段：16 批 = 96 万局，5~9 分钟。Claude Code 跑过这 16 批（全部一致），但之后比对程序改过一行构建设置，那次的记录不算数，这一段会实际重跑。
powershell -ExecutionPolicy Bypass -File tools/run-parity-diff.ps1 -Batches 16 -Scale 100 -Jobs 16
```

```powershell
# 第二段：167 批 = 1,002 万局，约 1~1.5 小时
powershell -ExecutionPolicy Bypass -File tools/run-parity-diff.ps1 -Batches 167 -Scale 100 -Jobs 16
```

```powershell
# 第三段：1,667 批 = 1 亿零 2 万局，约 9.5~15 小时（按 12-19 本机三次实测的速度估的，快慢取决于别的程序占了多少 CPU）
powershell -ExecutionPolicy Bypass -File tools/run-parity-diff.ps1 -Batches 1667 -Scale 100 -Jobs 16
```

要注意的：
- **一次只能有一个运行**，它们共用 `%TEMP%\qqtang-parity-diff`。
- **运行期间不要改** `client/Assets/Scripts/Core`、`server/`、`tools/parity-diff` 里的文件（拉代码、切换提交如果带来这些目录的变化，效果一样）。这些一变，下次启动时两端程序就变了，已经比完的批会全部重来。正在跑的那一次不受影响；只是提交、内容没变也不受影响。
- **中断了就再执行同一条命令**（关了窗口、Ctrl+C、蓝屏、断电都一样），它从没比完的批接着跑。开头会有一行 `[resume] x of y batches were already compared with these builds`。
- 跑的时候 CPU 一直满载。想少占一点，把 `-Jobs` 改小（比如 8），总时间相应变长。中途换 `-Jobs` 不影响续跑。
- 电脑不要进入睡眠。
- 这台电脑最近仍有意外关机（系统日志里 12-15 和 12-18 各有记录），满载十来个小时，中途断掉并不意外。断了就照上面那条续跑；没写完的记录启动时会被自动删掉重比，不会被当成已完成。
- 进度最多每分钟打印一行：`[时间] x of 1667 batches identical`。
- 磁盘只会多出每批一条几 KB 的记录。

### 7.5 结果怎么看

**全部一致**：最后是下面这样，退出码 0。把从 `RESULT:` 到 `[done]` 的整段贴回来，再写上几次运行加起来一共用了多久。

```
RESULT: all 1667 batches identical (seeds 20261218..20262884, scale 100). Cases compared in total:
       100,020,000  random walks: whole steps, offline code path
       100,020,000  random walks: whole steps, online code path (local player arbitrates)
               ...
[done] ... s for this run; records in ...
```

**有差异**：运行会停下，输出里有这样几行，退出码 1。

```
MISMATCH <哪一组>: n/N identical
    - <样例：输入、go 的结果、c# 的结果>
FAILED: batch with seed <种子> (scale 100); harness exit code 1 (1 = a difference, 2 = batch unusable).
To see it again: tools/run-parity-diff.ps1 -Seed <种子> -Scale 100
```

这时：
1. 不要改任何代码，不要删 `%TEMP%\qqtang-parity-diff`。
2. 把从第一行 `MISMATCH` 到 `FAILED` 的输出原样贴回来。它在屏幕上，也在 `%TEMP%\qqtang-parity-diff\worker-<编号>.log` 里。
3. 交回 Claude Code 判断：是客户端不对、两边只是记法不同，还是参考代码自己前后不一致。查出差异正是跑大样本的目的，不算跑失败。

**退出码 2（`UNUSABLE`）**：这一批不可用，比如出题程序被别的东西杀掉、数据中途断了。再执行同一条命令。同一个种子反复这样，就把输出贴回来（那可能是客户端核心抛了异常，输出里有异常全文）。

### 7.6 顺带要你做的：箱子修复的构建和冒烟

1. Unity 无头构建，要 `Errors=0 Warnings=0`（先关掉正在运行的 `QqtangDaoistClient.exe`）：
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools/build-unity-client.ps1 -SkipArtPrepare
   ```
2. 进一局普通对战，确认炸箱子没有变样：箱子被炸后大约半秒消失，消失后能走进去，没有炸了却不消失的箱子。
3. 能做就做（用眼睛很难分辨，要录屏逐帧看），在**离线演武**里做：让两个泡泡先后炸到同一个箱子，而且它们互相不在对方的火焰上（比如一个放在箱子左边，另一个晚 0.3 秒放在箱子下边）。箱子应该在**后一个**泡泡爆炸之后约 0.5 秒消失，不是前一个之后 0.5 秒。这条规则已经有 CoreTests 用例和对照保证，游戏里看不清不算不通过。联机时只有当仲裁者的那一端按这条规则，其它端仍然在第一次爆炸之后 0.5 秒消失，原因写在 HANDOFF_CLAUDE_CODE.md 的“大样本查出的一个真问题”里。

### 7.7 不要做

- 不要改 `server/`，也不要往里面放文件。出题程序只能在脚本复制出来的副本里。
- 不要为了让结果一致去改比对程序的比较规则，也不要给客户端加参考实现里没有的数值。
- 不要同时跑两个对照。
- 不要把 `%TEMP%\qqtang-parity-diff` 里的东西或者 `tools/parity-diff/harness/` 下的 `bin`、`obj` 加进 Git。
