# 交接给 Gemini

> **第 14 节是最新的交接（2027-01-01）：界面全部换了一遍，要在游戏里看 12 条。12.2 的三项也在这一版上看，一起做。**
> **第 12 节长期有效（2026-12-22 起）：每次改完，不管谁改的，都由你跑一遍同步一致性测试，把结果交给 Claude Code 核实。现在要做的是 12.2。**
> 第 13 节（2026-12-24）：空投补上了飞鸟的画面。12-25 在游戏里看过了，只差开着同步开关时的截图（见 12.2）。
> **第 11 节**（2026-12-22）：房间主题、名片、配套水柱、系列和好友赠礼，请在游戏里看一遍。商业服的连库测试 Claude Code 2026-12-24 已经跑过，全部通过。
> **第 10 节也是 2026-12-22 的新交接**：通行证第 1 季的 12 件外观有了美术（两款泡泡、4 款脚印、4 款残影、2 款入场特效），请在游戏里看一遍。
> **第 9 节也是 2026-12-22 的新交接**：对局同步的新办法（服务器只转发，客户端自己算，默认关闭）。要你做的是构建、在游戏里试、加举报按钮。
> 第 8 节（2026-12-21）：两款泡泡皮肤换成了第二版美术，请重跑皮肤验收的第 1、2、4、6 条。
> 第 7 节（2026-12-19）：用对照工具跑 1 亿局手感对照，外加一处客户端修复的构建和冒烟。
> **第 0 节**（2026-12-10 写，2026-12-22 按新界面更新）：商业服、客户端商业接入和商城界面，还没验收。
> 第 1–6 节是 2026-12-08 的泡泡皮肤验收，已于当天 6 条用例全部通过，留作记录。截图在 `local-runtime/skin-check/qa-evidence/`，日志是同目录下的 `client-a.log` 和 `client-b.log`。2026-12-09 跟进：商城和背包已改用新名字（见第 4 节）。

## 0. 商业服、客户端商业接入与商城界面（2026-12-13 更新）

设计和接口全在 [COMMERCE_SERVICE.md](COMMERCE_SERVICE.md)。这里只写你要做的事。没有分支：商业服和客户端接入已经在提交 `7247a61` 里，12 月 13 日的改动（商城界面、背包上限检查、按所见价格成交）在提交 `130625a` 里。

### 0.1 现在的状态

| 项 | Claude Code 做过的检查 | 没做的 |
|---|---|---|
| 商业服（`services/commerce/`，Go） | `go build`、`go vet`、`gofmt` 干净；测试全部通过，含依赖 PostgreSQL 的 16 个（2026-12-24）。用客户端的商城代码连真的商业服和游戏服走过一遍：登录、充值、买系列、赠礼、领通行证奖励、退款，余额和游戏背包都对 | 没有从游戏界面上点过 |
| 客户端 `Core` | CoreTests 单元测试 50/50 | — |
| 客户端 Unity 层 | Unity 无头构建通过，`Errors=0 Warnings=0`（2026-12-22） | 没有在游戏里看过 |
| 商城界面（`Unity/UI/CommerceView.cs`，另外在 `LobbyAndNavView.cs`、`InventoryShopCraftView.cs` 里各加了几行） | 同上；另外在编辑器里离屏渲染，看过 16:9、20:9、4:3 三种屏幕（2026-12-22） | **没有在游戏里点过**（0.7、第 11 节） |

这套接口是手写 JSON，没有协议生成这一步，不用找生成脚本。

### 0.2 编译

1. 确认没人乱动 `server/`，应该什么都不列出（为对局同步改的那些已经在提交 `c3f53d6` 里，清单见 9.3 节）：
   ```powershell
   git diff --name-only HEAD -- server/
   ```
2. 客户端核心测试，要全部通过（2026-12-22 是 50/50）：
   ```powershell
   dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --unit-only
   ```
3. Unity 构建，要 `Errors=0 Warnings=0`。先关掉正在跑的客户端。
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools/build-unity-client.ps1 -SkipArtPrepare
   ```
   这 4 个 `.meta` 是 Unity 给新文件生成的，已经在工作区里：`Assets/Scripts/Core/Commerce.meta`、`Core/Commerce/CommerceClient.cs.meta`、`Unity/CommerceHttpTransport.cs.meta`、`Unity/UI/CommerceView.cs.meta`。它们要和代码一起提交。
4. 商业服（本机 Go 是 1.24，`go.mod` 要 1.26，用已缓存的工具链）：
   ```powershell
   cd services/commerce; $env:GOTOOLCHAIN = "go1.26.11"; go build ./...; go vet ./...
   ```

### 0.3 跑依赖数据库的测试

**2026-12-24 Claude Code 已经跑过，全部通过，这次不用再跑。** 以后谁改了 `services/commerce/`，再照下面跑一遍。

需要 Docker Desktop。以前起过这个数据库的话，先执行一次 `docker compose -f services/commerce/docker-compose.yml down -v`：2026-12-22 给 `purchases` 表加了一列，旧库不会自动补上，商业服每次购买都会报 500。

这些测试**每次都会把目标库整个清空重建**，所以单独建一个库，不要指向你想保留数据的库。

```powershell
docker compose -f services/commerce/docker-compose.yml up -d
```

```powershell
docker compose -f services/commerce/docker-compose.yml exec postgres createdb -U commerce commerce_test
```

```powershell
cd services/commerce; $env:GOTOOLCHAIN = "go1.26.11"; $env:COMMERCE_TEST_DATABASE_URL = "postgres://commerce:commerce@127.0.0.1:5432/commerce_test?sslmode=disable"; go test ./... -count=1 -v
```

预期：`internal/commerce` 里 19 个测试全部 `PASS`，没有 `SKIP`。出现 `SKIP` 说明环境变量没生效。

最要紧的是这几个：

| 测试 | 验证的是 |
|---|---|
| `TestTwoPurchasesAtOnceCannotSpendTheSameBalance` | 同一份灵石不能同时买两样东西；连点两下只算一次 |
| `TestPlayersGiftingEachOtherAtOnceDoNotDeadlock` | 两人同时互赠不死锁 |
| `TestOrderNeedsAnAccountThatHasSignedIn` | `INSERT ... SELECT` 的参数类型推断没写错；没有账号时返回 404 |
| `TestDevSignInNeverTakesOverAnotherSignInsAccount` | 本地登录的两种边界情况不再是 500 |
| `TestAccountFirstSeenAsAGiftRecipientIsStillManaged` | 先被赠礼建出来的账号仍然是托管账号 |
| `TestConcurrentPurchasesOfOneSkinChargeOnce`、`TestRefundTakesBackGiftsUntilTheDebtIsCovered` | 并发只扣一次；退款追回赠礼；收礼人看得到是谁送的，被追回的礼物从列表里消失 |
| `TestSeriesChargesOnceForWhatIsMissing`、`TestSeriesAndGiftOfTheSameSkinAtOnce` | 系列只收还没有的那几件的钱，重发不重复扣；正在买系列时别人送来其中一件，不会多扣 |
| `TestAFullBackpackIsRefusedBeforeItCostsAnything` | 背包满 500 种时不卖、不领，不扣灵石 |
| `TestPurchaseChargesOnceAndDelivers` | 除了只扣一次，还包括：价格和现价不一致时拒绝 |

有失败的话，把完整输出交回 Claude Code，不要改 `services/commerce/` 里的代码。

### 0.4 商业服冒烟（用 HTTP，不需要界面）

**下面表里的检查和退款，Claude Code 2026-12-24 已经走过一遍，都对。** 这次只要照这里把三个服务启动起来，就可以直接做 0.5。

启动顺序：数据库（上一步已起）→ 游戏服 → 商业服。商业服启动时会向游戏服读物品表来校验商品目录，游戏服没起它就起不来。

```powershell
powershell -ExecutionPolicy Bypass -File tools/start-local-server.ps1
```

不要直接运行 `qqt-server.exe`：本机的原版客户端目录已经不在了，会报找不到 `itemCFG.py`。这个脚本会改用本机剩下的副本，并重写配置（9.4）。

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

通行证第 1 季的 10 件脚印、残影、入场特效已经有图（见第 10 节），其它物品还是占位图：柔光圆点或光环，颜色由物品 ID 决定。先用 GM 接口把物品发给测试账号，再在背包里穿上：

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

水柱皮肤（`skins/flame_<ID>_f0..f8.png`）目前只有 1189 和 1445 有图（第 11 节），穿其它泡泡皮肤的人水柱还是默认的，这是预期。

「经典显示」在设置里，验收见 0.7。激励视频试穿要等小游戏平台层接好视频才会出现入口，桌面版看不到，这是预期。

### 0.7 商城界面验收

界面已经写好，需要你在游戏里看一遍。设计和每条规则的理由在 [COMMERCE_SERVICE.md](COMMERCE_SERVICE.md) 第 8.3 节。三个服务都要在跑，用 1000001 登录。

开始前让两个测试账号回到「没买过任何东西」：按 0.4 末尾清空商业服数据库；两个客户端都退出后，用 GM 接口删掉之前发过的泡泡：

```powershell
foreach ($u in 1000001, 1000002) { foreach ($id in 1189, 1445, 2435, 4606) { Invoke-RestMethod -Method Delete -Uri "http://127.0.0.1:18100/gm/api/accounts/$u/inventory/$id" | Out-Null } }
```

先把功能走一遍：

| # | 操作 | 预期 |
|---|---|---|
| 1 | 点商城页签 | 顶上有一条：三个子页签、灵石余额、「充值」。默认停在糖币商城 |
| 2 | 在糖币商城搜 1189、1445、401 | 搜不到：它们是灵石商品或通行证奖励。停掉商业服再重新登录，就又能搜到 |
| 3 | 灵石商城 | 第一张是「新春系列 · 3 件」，后面是两款泡泡（各 120 灵石）和两款房间主题（各 180 灵石）。图都是游戏里的真实样子，不是旧图标。桌面版没有试穿入口 |
| 4 | 余额为 0 时点「购买」 | 弹确认框，写着「还差 120」，按钮是「去充值」 |
| 5 | 充值 ¥30 档 | 余额变成 300。没有任何首充、限时提示 |
| 6 | 点「购买」→「确认购买」，快速连点两下 | 只扣一次。余额 180。这张卡先变「发放中」，一两秒后变「已拥有」，背包里有这件 |
| 7 | 赠礼 | 步骤在 11.4 |
| 8 | 系列 | 步骤在 11.4 |
| 9 | 通行证页 | 第 1 卷，10 级，每级两栏：免费、典藏。进度等于 3×胜 + 2×（负 + 平），12 分一级 |
| 10 | 打到有奖励可领（免费轨第 2 级，24 分） | 子页签和顶栏的商城页签上各出现一个红点。点「领取」后红点消失，奖励进背包 |
| 11 | 解锁典藏轨（180 灵石，余额不够就再充一次） | 已达到的典藏奖励马上变成「可领取」 |
| 12 | 设置 → 打开「经典显示」，开一局 | 这个客户端里所有人都是默认泡泡，没有脚印、残影、入场特效；另一个已经开着的客户端不受影响（两个客户端共用 PlayerPrefs，重启后会一起变）。关掉后从下一局起恢复 |
| 13 | 开着确认框时切到别的页签再切回来 | 确认框已经关掉 |

再看画面。Claude Code 只看过编辑器里离屏渲染的图，没有看过真实窗口，所以下面这些都要你判断，按 [AGENTS.md](../AGENTS.md) §2.5 的标准（目标图在 `local-runtime/ui-target/commerce/`）：

- 文字有没有被截断或挤在一起。分别看 1280×720、940×554、手机宽屏（例如 2400×1080）和 4:3。
- 子页签、货架卡片、通行证行的间距和字号，和你做的其他面板是否一致。
- 确认框和充值框的边框花纹有没有压到文字。最高的两个是充值框（7 档）和赠礼框（带好友列表）。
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
- **名字已改好；图标 2026-12-22 也改好了**
  - 原来的说法不对：名字不是来自 `StaticCatalogs.cs` 第 309–310 行，那只是找不到数据文件时的兜底种子。实际显示的名字来自 `StreamingAssets/Catalogs/` 下的 `Commodity.ini`（商城）和 `item-id-catalog.json`（背包）。
  - 现在由 `StaticCatalogs.DaoistItemNames` 在加载后覆盖成新名字。
  - 背包和商城的图标现在画的是外观在游戏里的真实样子（`ArtAssetResolver.GetItemLookSprite`），没有我们自己的图时才用原版图标。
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
| 客户端核心的一处修复：箱子在 500 ms 倒计时里再被炸一次，倒计时要重新算（`Rule1BattleSimulation.cs`，是这套对照查出来的）。12-22 起其他玩家的客户端也按同一条规则，所有人看到的一样 | CoreTests 41/41；对照一致 | 没有做 Unity 构建，没有在游戏里看过 |
| 12-22 又修了三个问题：捡不起来的道具、炸过的泡泡又冒出来、房主卡住再恢复后泡泡提前爆炸（`Rule1BattleSimulation.cs`、`QqtangGameApp.cs`；原因见 HANDOFF_CLAUDE_CODE.md 的“顺带查出、已经修好的三个问题”） | CoreTests 43/43；对照一致；Unity 层类型检查 0 警告 0 错误 | 没有做 Unity 构建，没有在游戏里看过。检查方法见 7.6 第 4、5 条 |

这些改动已于 2026-12-19 提交到 `main`（`git log --oneline -1 -- tools/run-parity-diff.ps1` 能看到是哪一次）：`client/Assets/Scripts/Core/Battle/Rule1BattleSimulation.cs`、`client/CoreTests/NativeParityTests.cs`、`tools/run-parity-diff.ps1`、`tools/parity-diff/`、两份交接文档。2026-12-22 又改了三处：其他玩家的客户端也重新数、对照多了第 11 组、断点记录换了位置，在提交 `c3f53d6` 里。

### 7.3 先做的检查

1. 没有人乱动 `server/`，应该什么都不列出（为对局同步改的那些已经在提交 `c3f53d6` 里，清单见 9.3 节）：
   ```powershell
   git diff --name-only HEAD -- server/
   ```
2. 客户端核心测试，要全部通过（2026-12-22 是 50 项）：
   ```powershell
   dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --unit-only
   ```
3. 对照的快速检查，十几秒（另加编译）：
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools/run-parity-diff.ps1
   ```
   应该看到 11 行 `MATCH`，然后是 `RESULT: client core is identical to the reference engine on every case.`，退出码 0。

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
# 第三段：1,667 批 = 1 亿零 2 万局，约 9.5~15 小时（按 12-19 本机三次实测的速度估的，快慢取决于别的程序占了多少 CPU；12-22 CPU 被别的程序占满时慢了好几倍，跑之前先关掉它们）
powershell -ExecutionPolicy Bypass -File tools/run-parity-diff.ps1 -Batches 1667 -Scale 100 -Jobs 16
```

要注意的：
- **一次只能有一个运行**，它们共用 `%TEMP%\qqtang-parity-diff`。
- **运行期间不要改** `client/Assets/Scripts/Core`、`server/`、`tools/parity-diff` 里的文件（拉代码、切换提交如果带来这些目录的变化，效果一样）。这些一变，下次启动时两端程序就变了，已经比完的批会全部重来。正在跑的那一次不受影响；只是提交、内容没变也不受影响。
- **中断了就再执行同一条命令**（关了窗口、Ctrl+C、蓝屏、断电都一样），它从没比完的批接着跑。已经比完的记录在 `local-runtime\parity-diff\`，不要删；2026-12-22 之前放在临时目录，重启时会被清空，现在不会了。开头会有一行 `[resume] x of y batches were already compared with these builds`。
- 跑的时候 CPU 一直满载。想少占一点，把 `-Jobs` 改小（比如 8），总时间相应变长。中途换 `-Jobs` 不影响续跑。
- 电脑不要进入睡眠。
- 这台电脑最近仍有意外关机（系统日志里 12-15、12-18 和 12-21 都有记录），满载十来个小时，中途断掉并不意外。断了就照上面那条续跑；没写完的记录启动时会被自动删掉重比，不会被当成已完成。
- 进度最多每分钟打印一行：`[时间] x of 1667 batches identical`。
- 磁盘只会多出每批一条几 KB 的记录。

2026-12-22 起也可以用一条命令把 1 亿局手感对照和 10 万局多人对局一起跑，断了同样再执行一次接着跑，见 [SYNC_CONSISTENCY_TEST.md](SYNC_CONSISTENCY_TEST.md) 第 8 节。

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
1. 不要改任何代码，不要删 `%TEMP%\qqtang-parity-diff` 和 `local-runtime\parity-diff`。
2. 把从第一行 `MISMATCH` 到 `FAILED` 的输出原样贴回来。它在屏幕上，也在 `%TEMP%\qqtang-parity-diff\worker-<编号>.log` 里。
3. 交回 Claude Code 判断：是客户端不对、两边只是记法不同，还是参考代码自己前后不一致。查出差异正是跑大样本的目的，不算跑失败。

**退出码 2（`UNUSABLE`）**：这一批不可用，比如出题程序被别的东西杀掉、数据中途断了。再执行同一条命令。同一个种子反复这样，就把输出贴回来（那可能是客户端核心抛了异常，输出里有异常全文）。

### 7.6 顺带要你做的：箱子修复的构建和冒烟

1. Unity 无头构建，要 `Errors=0 Warnings=0`（先关掉正在运行的 `QqtangDaoistClient.exe`）：
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools/build-unity-client.ps1 -SkipArtPrepare
   ```
2. 进一局普通对战，确认炸箱子没有变样：箱子被炸后大约半秒消失，消失后能走进去，没有炸了却不消失的箱子。
3. 能做就做（用眼睛很难分辨，要录屏逐帧看），在**离线演武**里做：让两个泡泡先后炸到同一个箱子，而且它们互相不在对方的火焰上（比如一个放在箱子左边，另一个晚 0.3 秒放在箱子下边）。箱子应该在**后一个**泡泡爆炸之后约 0.5 秒消失，不是前一个之后 0.5 秒。这条规则已经有 CoreTests 用例和对照保证，游戏里看不清不算不通过。第二次被炸时，正在变淡的箱子会重新变实，再淡出一次，这是对的。联机时两个客户端上的箱子应该同时消失（差一点网络延迟）。
4. 双开联机打一局普通对战，留意两件事：箱子消失后露出来的道具都能捡起来；没有泡泡在一个画面上单独又炸一次。
5. 让房主卡几秒再恢复：建房的人就是房主，按住他窗口的标题栏约 5 秒（画面应该停住；停不住就跳过这条）。这期间和松手的瞬间，另一个人一直放泡泡。松手后，**刚放下的泡泡要等满 3 秒才爆炸**，不能一松手就炸。

### 7.7 不要做

- 不要改 `server/`，也不要往里面放文件。出题程序只能在脚本复制出来的副本里。
- 不要为了让结果一致去改比对程序的比较规则，也不要给客户端加参考实现里没有的数值。
- 不要同时跑两个对照。
- 不要把 `%TEMP%\qqtang-parity-diff` 里的东西或者 `tools/parity-diff/harness/` 下的 `bin`、`obj` 加进 Git。

## 8. 泡泡皮肤第二版（2026-12-21 交接）

用户要求用 gpt-image-2.6 最高档，把 Claude Code 之前做的两款泡泡皮肤重做一版。名字、物品 ID 和代码都没变，只换了 6 张图。

### 8.1 改了什么

| 项 | 第一版（12-08） | 第二版（12-21） |
|---|---|---|
| 出图通道 | OpenAI API Key，`gpt-image-2.6-sunburst` / `max` | API Key 余额用完，改由本机已登录的 Codex 出图。请求的是同一个模型和 `max`，但 Codex 确认不了实际用的模型和画质 |
| 外圈 | 一圈半透明的发光雾边 | 没有雾边，边缘干净。半透明像素少了约六成 |
| 结和流苏 | 伸出泡泡左上角 | 收在泡泡轮廓上 |
| 大小 | 本体比默认泡泡宽 4–11% | 本体对齐默认泡泡：每帧至少一边完全一样，另一边最多小 4%，底边对齐，三帧的呼吸幅度跟默认泡泡一致 |

- 6 张图已经换进 `client/Assets/StreamingAssets/ArtCache/daoist/skins/`，也换进了 `local-runtime/build/QqtangDaoistClient_Data/StreamingAssets/ArtCache/daoist/skins/`。不用重新构建，也不用跑 `prepare-art-cache.py`。
- 本机没有美术仓时，同步脚本会保留缓存里已有的文件，不会拿 GitHub 上的第一版盖回去。
- 第一版的 6 张留在 `local-runtime/art-staging/previous-v1/`。要换回去，按同样的文件名拷回上面两个目录。
- 对比图：`local-runtime/art-staging/preview/skins-v1-vs-v2.png`。从上到下依次是默认泡泡、第一版灯笼、第二版灯笼、第一版金龙、第二版金龙；左半边是草地色底，右半边是灰底；每行最右边那个是 1 倍大小。

### 8.2 要你做的

1. 按第 2 节准备环境：验收服务器、两个客户端、登录。
2. 重跑第 3 节的第 1、2、4、6 条。第 2 条重点看这几样：
   - 皮肤泡泡和默认泡泡一样大；
   - 三帧的呼吸节奏和默认泡泡一样；
   - 浅色和深色地图上都没有一圈光边；
   - 正常窗口大小下，左上角的结看得出来。
3. 截图放进 `local-runtime/skin-check/qa-evidence-v2/`，和第一版的截图放在一起对照。

### 8.3 美术仓还要提交（用户或手上有美术仓的人做）

本机已经没有美术仓：`E:\work\qqtang-daoist-remake` 不在了，整仓有 6 GB，没有重新克隆。要提交的文件先放在 `local-runtime/art-staging/qqtang-daoist-remake/`，路径和美术仓一一对应：

- 新增 `assets/effects/bubble-skins-spring-v2.png`，以及它的出图回执 `.generation.json`
- 新增 `docs/bubble-skins-spring-v2.prompt.txt`
- 修改 `scripts/export-bubble-skins.py`：改读第二版的图，并且让皮肤本体对齐默认泡泡的本体
- 覆盖 `assets/effects/bubbles/skins/1189/00–02.png`、`1445/00–02.png`，以及每张旁边的 `.provenance.json`

同一目录下的 `bubble-pulses-a-v1.png`、`bubble-skins-spring-v1.png`、`bubbles/bomb-1/` 下的 3 张、第一版的提示词和回执，都是从 GitHub 拿来当参考的原件，没有改，不用提交。

推送到 GitHub 之前，别的机器跑同步拿到的仍是第一版。

### 8.4 不要做

- 不要改 `BattleArena3DView` 和 `ArtAssetResolver`，也不要动移动、同步、手感相关的代码。这次一行代码都没改。
- 不要把图片和 `local-runtime/` 下的任何东西提交进游戏仓库。

## 9. 对局同步的新办法（2026-12-22 交接）

### 9.1 这是什么

以前一局里有一个玩家是“房主”：泡泡炸没炸、道具归谁、谁被救谁被杀，都由他的客户端说了算。他一卡，别人的画面就跟着出问题。

现在加了一种新办法：服务器给每条消息编号、转发给所有人、存一份；每个客户端按同样的顺序自己算结果，谁卡都只影响自己。自己走路、放泡泡还是立刻生效，和以前一样。服务器存下来的战报可以放录像，玩家可以举报，客服对着录像判断。

**默认关闭**，启动服务器时加 `-JudgedRounds` 才打开。全部细节在 [HANDOFF_CLAUDE_CODE.md](HANDOFF_CLAUDE_CODE.md) 的“对局同步的新办法”一节。

### 9.2 现在的状态

| 项 | Claude Code 做过的 | 没做的 |
|---|---|---|
| 客户端核心 | CoreTests 全过；11 个房间 44 个真客户端对真服务器同时打，各家算出来的结果没有一处不同；模拟的多人对局跑到 1 万局，没有一局对不上 | 手机、小游戏上没跑过 |
| 服务器 | `go vet` 干净，Go 测试通过，只有一项例外：`TestInstalledAIBubbleCosmeticsAndAllBubbleForgeEntries` 要原版客户端的图片编号，用替代数据时会失败，改动前也一样 | — |
| 客户端 Unity 层（`QqtangGameApp.cs`） | Unity 无头构建通过，`Errors=0 Warnings=0`（2026-12-24，`7000.0.0b2`） | **没有在游戏里看过** |
| 看录像 | 同上 | **没有人看过画面** |
| 举报 | 客户端接口和服务器都有 | 没有按钮（9.6，归你） |

代码在 `main` 的提交 `c3f53d6` 里（2026-12-22，已推送）。

### 9.3 先做的检查

1. 和改动前的提交 `95cf399` 相比，`server/` 里改过的应该正好是这 13 个文件：
   ```powershell
   git diff --name-only 95cf399 -- server/
   ```
   - `internal/game/match/`：`competitive.go`、`competitive_bun.go`、`competitive_test.go`
   - `internal/server/probe/`：`competitive_airborne.go`、`competitive_battles.go`、`competitive_death_dispatch.go`、`competitive_sculpture_damage.go`、`config.go`、`live_sessions.go`、`match_start_dispatch.go`、`server.go`，以及两个新文件 `judged_round.go`、`judged_round_test.go`
2. 客户端核心测试：
   ```powershell
   dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --unit-only
   ```
3. 联机测试，约一分钟。它自己编译、启动服务器，不占 18000 端口，也不动 `local-runtime/`。它按真实时间打，**跑的时候别让其他程序占满处理器**，否则会超时失败：
   ```powershell
   dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --judged-live
   ```
4. Unity 构建，要 `Errors=0 Warnings=0`（先关掉正在运行的客户端）：
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools/build-unity-client.ps1 -SkipArtPrepare
   ```

### 9.4 启动服务器

```powershell
powershell -ExecutionPolicy Bypass -File tools/start-local-server.ps1 -JudgedRounds
```

- 本机的原版客户端目录已经不在了。脚本发现找不到时，会用本机剩下的副本拼一份数据给服务器用（`local-runtime/standin-client`），能正常登录、开局。它没有图片，日志里的 `gm_item_image_alias_skipped` 警告不用管。
- 不加 `-JudgedRounds` 就是原来的办法。每次运行这个脚本都会重写配置，开关以最后一次为准。
- `tools/启动本地服务端.cmd` 在本机上等于不加开关。

### 9.5 在游戏里要看的

两个客户端照第 2 节第 5、6 步开（日志文件名自己定），账号 1000001 和 1000002。**1~7 开着开关做**。

| # | 操作 | 预期 |
|---|---|---|
| 1 | 建房、进房，打一局普通对战 | `local-runtime/server.jsonl` 里有一行 `judged_round_started`；打完有一行 `judged_round_recorded`，`local-runtime/battle-records/<日期>/` 下多一个 `.qrr` 文件 |
| 2 | 同一局里留意手感 | 走路、拐角、贴着泡泡走、放泡泡和以前一样，都是立刻生效 |
| 3 | 同一局里留意结果 | 两个画面上箱子、道具、泡泡、谁被困谁死都一样；道具一碰就没；结算的胜负和积分两边一致 |
| 4 | 按住**建房那个人**的窗口标题栏约 5 秒（画面要停住；停不住就跳过）。这期间另一个人放泡泡、捡道具 | 另一个人完全不受影响：泡泡到时间就炸，道具照样能捡。松手后，卡住的画面很快追上，两边又一样 |
| 5 | 按 E 发表情 | 两个画面上都看得到（开关关着时只有自己看得到，那是老问题） |
| 6 | 道具图里炸掉几个露出来的道具，等 30 秒 | 被炸掉的道具又出现在空地上，能捡。这条开不开开关、离线演武里都一样。飞鸟的画面照第 13 节看 |
| 7 | 打到一半，一个人退出对局 | 另一个人马上看到结算 |
| 8 | 运行 `dotnet run --project tools/review-round` | 列出刚才的几局，每局写着“没有发现可疑的地方”或弱提示（“可能真卡”）。第 4 条那一局出现弱提示是对的 |
| 9 | 看录像：`& ".\local-runtime\build\QqtangDaoistClient.exe" -replay "<.qrr 文件的完整路径>" -replay-from 10`。有弱提示或被举报的局，复查工具会把整条命令打印出来 | 不用登录，直接出现对局画面，和当时一样。空格暂停，←→ 跳 5 秒，↑↓ 快慢，Esc 出菜单、能退回登录页。往回跳时不闪退，音效不会一下子全响 |
| 10 | 重启服务器，**不加** `-JudgedRounds`，再打一局 | 没有 `judged_round_started`，一切和以前一样 |
| 11 | 离线演武选一张有草丛的图，看机器人。有香蕉皮的话，扔在草丛出口试试 | 机器人走进草丛后还会继续走，不会停住不动；出口只有一个、上面有香蕉皮时，它会踩过去 |

不对的地方，把时间、账号、`server.jsonl` 里那一局前后的几行和那个 `.qrr` 文件的位置写回来。战报能重放，这样最好查。

### 9.6 界面上要做的（归你）

1. **举报按钮**。
   - 放在结算页每个其他玩家那一行，战斗菜单（Esc）里也可以放。
   - 只在 `App.CanReportPlayers` 为真时显示。这一局有战报才为真；离线演武、看录像、重新登录以后都是假。
   - 点了调用 `App.RequestReportPlayer(playerId)`，`playerId` 就是结算行里的 `r.PlayerId`。提示文字它自己会弹。同一局对同一个人重复点，服务器只记一次，按钮可以点过就变灰。
   - 验收：点完后 `local-runtime/battle-records/reports.jsonl` 多一行；再跑复查工具，这一局排在最前面。
2. **录像的控制条**（可选）。现在进度和按键说明显示在提示文字里，够客服用。要做成进度条的话先跟 Claude Code 说一声，需要加几个只读字段。

### 9.7 不要做

- 不要改 `server/` 和 `client/Assets/Scripts/Core/Battle/`。发现问题写回来，由 Claude Code 改。
- 不要改 `BattleJudge.RulesVersion`。
- 不要把 `tools/review-round` 放进客户端：里面写着外挂查什么。
- 不要把 `local-runtime/battle-records/` 里的东西提交进 Git。

## 10. 通行证第 1 季的外观美术（2026-12-22 交接）

用户让 Claude Code 接着做美术。通行证第 1 季（`services/commerce/catalog.example.json` 的 `pass_volumes`）里有 12 件奖励在战场上看得见，原来都没有图：脚印、残影、入场特效显示成柔光占位，两款泡泡显示成默认泡泡。现在都有了图。代码一行没改。

| 物品 ID | 名字 | 种类 | 图 |
|---|---|---|---|
| 256 | 草莓糖泡 | 泡泡 | 红色草莓泡，奶油色的籽，左上角一簇绿叶 |
| 414 | 恐龙蛋糖泡 | 泡泡 | 薄荷绿的斑点蛋，一道裂纹，左上角三个橙色小背刺 |
| 400 | 凌波微步 | 脚印 | 水色小脚丫，外面一圈水纹 |
| 401 | 熊猫脚印 | 脚印 | 黑色熊猫爪，象牙色描边 |
| 1008 | 风火轮 | 脚印 | 金色轮子，外圈一圈火 |
| 1042 | 数字脚印520 | 脚印 | 红色爱心，中间白字「520」 |
| 329 | 雪花幻影 | 残影 | 一团大小不一的雪花 |
| 231 | 星光幻影 | 残影 | 一团金色星星和白色闪光 |
| 330 | 火焰幻影 | 残影 | 一团旋转的火焰 |
| 1006 | 鞭炮幻影 | 残影 | 几根鞭炮，加红金两色纸屑 |
| 12 | 灯光四射 | 入场特效 | 红金圆环，向外射出 16 道金光 |
| 13 | 明星登场 | 入场特效 | 红金圆环，环上 8 颗粉金色星星 |

- 名片（12002、12003、12004）只在界面上显示，当天随后也出了图，见第 11 节。
- 图已经放进 `client/Assets/StreamingAssets/ArtCache/daoist/skins/`，也放进了已构建客户端的同一目录。不用重新构建，也不用跑 `prepare-art-cache.py`。
- 预览在 `local-runtime/art-staging/preview/`，都按游戏里的大小、透明度和淡出画在地面上：
  - `pass1-decals-cell36.png`：940 宽窗口里的样子，一格 36 像素，整张放大了 2 倍方便看。
  - `pass1-decals-cell77.png`：手机上的大小，一格 77 像素。
  - `pass1-decals-detail.png`：10 张图的原图。
  - `pass1-bubbles.png`：两款泡泡和默认泡泡并排。
- 下面两点已经知道，不算问题：
  - 940 宽的窗口里，脚印只有 11 像素左右。熊猫爪认得出来，「520」三个字要到大屏上才看得清。脚印画多大是代码定的（0.3 格），不是图的问题；觉得太小就记下来交回，不要自己改。
  - 两款泡泡的本体比默认泡泡最多窄 6%，最窄的是压扁那一帧（春节两款是 4%）。原因是叶子和背刺比泡泡顶部高一点，而导出时整只泡泡连装饰要装进默认泡泡的外框。只会更小，不会更大，不占便宜。

### 10.1 要你做的

1. 停掉正在跑的服务器和客户端。
2. 启动这次的验收服务器。它用自己的数据库，不影响别的验收：
   ```powershell
   & ".\local-runtime\qqt-server.exe" -config ".\local-runtime\skin-check\pass1\server.json"
   ```
   - 本机的原版客户端目录已经不在了，所以这份配置直接用第 9.4 节说的 `local-runtime/standin-client`。这个目录不在的话，先跑一次 `python tools/make-standin-client.py`。
   - 第一次启动时，会按 `local-runtime/skin-check/pass1/seeds.json` 预置：
     - 1000001：角色 1 穿着 256、400、329、12，背包里另有 1008、330。
     - 1000002：角色 2 穿着 414、401、231、13，背包里另有 1042、1006。
   - 想从头再来：停服，删掉 `local-runtime/skin-check/pass1/qqtang.sqlite*`。
3. 照第 2 节第 5、6 步开两个客户端并登录，日志写到 `local-runtime/skin-check/pass1/client-a.log` 和 `client-b.log`。

| # | 操作 | 预期 |
|---|---|---|
| 1 | A 建房，B 进房；A 用角色 1，B 用角色 2，开局 | 准备阶段 A 脚下扩散开金光圆环，B 脚下是星星圆环，大约 1 秒淡出。两个窗口里一样 |
| 2 | 两人跑动 | A 身后留下水纹脚丫和雪花，B 身后留下熊猫爪和星光，很快淡出。两个窗口里一样 |
| 3 | 两人放泡泡 | A 是草莓泡，B 是恐龙蛋泡，和默认泡泡占格一样大；3 帧动画和默认泡泡同节奏 |
| 4 | 退出房间，A 换上 1008 和 330，B 换上 1042 和 1006，重新建房开局 | A 留下风火轮和火焰，B 留下 520 爱心和鞭炮。背包穿不上这两类的话：停服，在 `seeds.json` 里把两人的 `footprint`、`phantom` 换成这几个 ID，删掉 `pass1/qqtang.sqlite*` 再启动 |
| 5 | 在浅色地面、深色地面、草丛边走 | 所有外观都在泡泡、水柱、方块、玩家下面；草丛里不留痕迹；图案边上没有一圈黑边或光边 |
| 6 | 打开两个日志 | 没有 `Bubble skin ... showing the default bubble.` 警告，也没有异常 |

截图放进 `local-runtime/skin-check/pass1/qa-evidence/`。

### 10.2 美术仓还要提交（用户或手上有美术仓的人做）

和第 8.3 节一样，要提交的文件在 `local-runtime/art-staging/qqtang-daoist-remake/`，路径和美术仓一一对应。这次新增或改动的有：

- 三张出图和各自的回执：`assets/effects/bubble-skins-pass1-v1.png`、`battle-trails-pass1-v1.png`、`entrances-pass1-v1.png`，以及同名的 `.generation.json`
- 三份提示词：`docs/bubble-skins-pass1-v1.prompt.txt`、`docs/battle-trails-pass1-v1.prompt.txt`、`docs/entrances-pass1-v1.prompt.txt`
- 新的导出脚本 `scripts/export-battle-cosmetics.py`；`scripts/export-bubble-skins.py` 又改了一次，现在一次处理多张图
- 切出来的图：`assets/effects/bubbles/skins/256/`、`414/` 下各 3 帧，`assets/effects/cosmetics/` 下的 `footprint/`、`phantom/`、`entrance/` 共 10 张，每张旁边有 `.provenance.json`

游戏仓库这边，`tools/prepare-art-cache.py` 已经加好这 16 个文件的映射。美术仓推送之前，别的机器跑同步拿不到这些图，会照旧显示占位和默认泡泡。

### 10.3 不要做

- 不要改 `BattleArena3DView` 和 `ArtAssetResolver`，也不要动移动、同步、手感相关的代码。
- 不要把图片和 `local-runtime/` 下的任何东西提交进游戏仓库。

## 11. 房间主题、名片、配套水柱、系列与好友赠礼（2026-12-22 交接）

用户要求把「别人看得见」的外观补齐，并且这一轮允许 Claude Code 改 `Unity/UI/`。没有改 `server/`，也没有碰移动、同步、判定代码。为什么这么设计，见 [MONETIZATION_PLAN.md](MONETIZATION_PLAN.md) 第 12 节和 [COMMERCE_SERVICE.md](COMMERCE_SERVICE.md) 5.14、8.3、8.5。

### 11.1 改了什么

| 内容 | 在哪里看得到 | 物品 ID |
|---|---|---|
| 房间主题 | 房主穿上后，铺在房间的座位区后面，全房间都看得到 | 2435 新春庙会、4606 十里桃源 |
| 名片 | 铺在各人自己的座位卡底下，全房间都看得到 | 12002 蓝天名片、12003 彩虹名片、12004 桃花名片 |
| 配套水柱 | 泡泡炸开的时候 | 1189（朱红和金色祥云）、1445（青玉色云气和金鳞） |
| 真实样子的图标 | 商城、通行证、背包 | 所有有我们自己图的外观 |
| 灵石商城改成卡片货架 | 点图看大图；系列卡「补齐 / 买全套」；赠礼从好友列表里选人；页底有「收到的礼物」 | — |

图已经在 `client/Assets/StreamingAssets/ArtCache/daoist/skins/` 里，`local-runtime/build/` 里的客户端也是带着这些改动新构建的。不用重新构建，也不用跑 `prepare-art-cache.py`。

### 11.2 现在的状态

| 项 | Claude Code 做过的 | 没做的 |
|---|---|---|
| 客户端核心 | CoreTests 67 项全过，含真服务器联机：一个人穿上泡泡 1189、主题 2435、名片 12004，房间里另一个客户端都读得到 | — |
| Unity | 无头构建 `Errors=0 Warnings=0`；界面在编辑器里离屏渲染，看过 16:9、20:9、4:3，截图在 `local-runtime/skin-check/room/preview/` | **没有在游戏里看过** |
| 水柱 | 18 帧的尺寸和透明度与默认水柱逐像素相同；拿 181 种真实地面量过边缘对比度，不比默认难看清 | **没有在对局里看过** |
| 商业服 | 测试全部通过，含 16 个连库测试；示例商品目录拿真的游戏服物品表（3125 件）校验过；系列和赠礼对着真的商业服和游戏服买过、送过、退过款（0.1） | 没有从游戏界面上点过（11.4） |

### 11.3 房间和对局（不需要商业服）

1. 停掉正在跑的服务器和客户端。
2. 启动这次的验收服务器。它用自己的数据库，不影响别的验收：
   ```powershell
   & ".\local-runtime\qqt-server.exe" -config ".\local-runtime\skin-check\room\server.json"
   ```
   - 第一次启动时，会按 `local-runtime/skin-check/room/seeds.json` 预置：
     - 1000001：角色 1 穿着 1189、2435、12004，背包里另有 4606。
     - 1000002：角色 2 穿着 1445、4606、12002，背包里另有 12003。
   - 想从头再来：停服，删掉 `local-runtime/skin-check/room/qqtang.sqlite*`。
   - 报错说找不到 `standin-client` 的话，先跑一次 `python tools/make-standin-client.py`。
3. 照第 2 节第 5、6 步开两个客户端并登录，日志写到 `local-runtime/skin-check/room/client-a.log` 和 `client-b.log`。

| # | 操作 | 预期 |
|---|---|---|
| 1 | A 建房，B 进房 | 两个窗口里，座位区后面都是新春庙会，左上角写「房间主题「新春庙会」 · 房主 DaoistOne」。A 的座位卡是桃花，B 的是蓝天 |
| 2 | 看房间里的文字和按钮 | 名字、角色、队伍、准备状态、空位的字都看得清；准备、踢人、锁座位、换队、换角色都点得到 |
| 3 | A 用角色 1、B 用角色 2，开局，双方放泡泡 | A 的泡泡炸开是朱红金色的云气，B 的是青玉色带金鳞。两个窗口里一样。范围、节奏、消失的时间和默认水柱一样；浅色和深色地面上都看得清边缘 |
| 4 | 打完回到房间，B 换成别的角色 | B 的名片不变。泡泡皮肤按角色穿，所以换了角色再开局，B 的泡泡和水柱是默认的，这是预期 |
| 5 | A 离开房间，B 变成房主 | B 的窗口里主题变成十里桃源，房主写 DaoistTwo |
| 6 | A 在大厅打开背包 | 1189、2435、4606、12004 的图标都是游戏里的真实样子 |
| 7 | A 卸下 2435，自己建房 | 房间是原来的版式，没有主题，也没有左上角那行字 |
| 8 | 1280×720、940×554、手机宽屏、4:3 各看一遍房间 | 文字不重叠，座位卡不超出框 |
| 9 | 打开两个日志 | 没有 `showing the default` 这类警告，也没有异常 |

### 11.4 系列和赠礼（需要 Docker）

1. 按 0.3 的第一条命令启动数据库（以前起过的话先 `down -v`）。连库测试已经跑过，不用再跑。
2. 停掉 11.3 的服务器，按 0.4 启动游戏服和商业服，再按 0.7 开头那条命令清掉两个账号之前拿到的外观。
3. A 用 1000001，B 用 1000002，各自登录。
4. A 在「社交」里输入 1000002，点「添加好友」；B 点「同意」。游戏里的好友是单向的：谁发的申请，对方才会出现在谁的列表里。所以这时 A 的列表里有 B，B 的列表里没有 A。

| # | 操作 | 预期 |
|---|---|---|
| 1 | B 打开灵石商城，随便点一件的「赠送」 | 列表里写着还没有好友、先去「社交」加；「确认赠送」是灰的 |
| 2 | A 充值 ¥68 档，看系列卡 | 余额 680。系列卡写「一起买  357 灵石（单买 420）」，按钮是「买全套」 |
| 3 | A 点金龙贺岁糖泡的「赠送」 | 列表里有 DaoistTwo，写着在线。没点人之前「确认赠送」是灰的；点了之后那一行变绿，按钮变亮 |
| 4 | A 点「确认赠送」 | 吐司「已送给 DaoistTwo！剩余灵石 560」；右上角「本周还能送」从 5 变成 4 |
| 5 | B 切到别的页签，再回到商城 | 吐司「DaoistOne 送了你「金龙贺岁糖泡」」。灵石商城页底部有「收到的礼物」一行，背包里有这件 |
| 6 | B 看系列卡 | 「还差 2 件  255 灵石（单买 300）」，按钮是「补齐」 |
| 7 | A 点「买全套」→「确认购买」，快速连点两下 | 确认框里列出三件的名字和 357 灵石。只扣一次，余额 203。系列卡变成「已集齐」，三件都变成「已拥有」 |
| 8 | B 退出客户端重新登录 | 那条礼物吐司不再出现，「收到的礼物」还在 |

### 11.5 已经知道、这次没做的（归你，不急）

- **4:3 屏幕上，顶栏右边装不下**：「战绩」只露出半个，「设置」和「注销」完全看不到。见 `shop-pass-4x3.png`。这次没有动顶栏（`LobbyAndNavView.cs`），以前就是这样，平板上会碰到。
- 灵石没有图标，只写了「灵石」两个字；目标图 `local-runtime/ui-target/commerce/commerce-shelf-v1.png` 里有一颗绿宝石。
- 通行证页还是一级一行，没有照 `commerce-pass-v1.png` 做成表格，也没有锁的图标。

### 11.6 美术仓还要提交（用户或手上有美术仓的人做）

和第 8.3、10.2 节一样，文件在 `local-runtime/art-staging/qqtang-daoist-remake/`，路径和美术仓一一对应。这次新增的有：

- `assets/ui/room-themes/`：两张源图 `2435-v1.png`、`4606-v1.png` 和各自的 `.generation.json`，导出的 `2435.png`、`4606.png` 和各自的 `.provenance.json`
- `assets/ui/namecards/`：三张源图 `12002-v1.png`、`12003-v1.png`、`12004-v1.png` 和各自的 `.generation.json`，导出的三张和各自的 `.provenance.json`
- `assets/effects/flames/`：两张源图 `flame-skin-1189-v1.png`、`flame-skin-1445-v1.png` 和各自的 `.generation.json`；`skins/1189/`、`skins/1445/` 下各 9 帧和各自的 `.provenance.json`
- `docs/`：`room-theme-*`、`namecard-*`、`flame-skin-*` 开头的 7 份提示词
- `scripts/`：`export-room-cosmetics.py`、`export-flame-skins.py`

`tools/prepare-art-cache.py` 已经加好这 23 个文件的映射。美术仓推送之前，别的机器跑同步拿不到这些图：房间会是原来的样子，水柱是默认的，商城里显示原版图标。

### 11.7 不要做

- 不要改 `server/`、`services/commerce/`、`Core/`，也不要动移动、同步、判定代码。
- 0.7 末尾那几条商城规则照旧。另外两条：没点好友之前不能送；收到礼物只弹一次吐司，不加弹窗和红点。
- 不要把图片和 `local-runtime/` 下的任何东西提交进游戏仓库。

## 12. 每次改完都要跑的同步一致性测试（2026-12-22 起，长期有效）

用户的要求：每次改完东西，一定要由你测一遍完全一致性，再把结果交给 Claude Code 核实。不管是谁改的、改了什么。测什么、怎么测、怎样算通过，全部写在 [SYNC_CONSISTENCY_TEST.md](SYNC_CONSISTENCY_TEST.md)。

### 12.1 每次做这三步

1. **跑测试**，约 5 分钟。先关掉 Unity 编辑器和游戏，前两分钟别让别的程序占满处理器：
   ```powershell
   powershell -ExecutionPolicy Bypass -File tools/run-sync-checks.ps1
   ```
   跑完它自己存报告，并在 SYNC_CONSISTENCY_TEST.md 最后的表里加一行。
2. **在游戏里看**：改过 `client/Assets/Scripts/Unity/` 或 `client/Assets/Scripts/Core/Battle/`，或者升级了 Unity 时，构建后照那份文档第 3 节的 8 条看一遍，写进报告旁边的 `screen.md`，截图也放那里。
3. **交结果**：把从 `RESULT:` 开始的几行、报告的路径、这次改了什么、在游戏里看的结果，一起回复给用户。用户会让 Claude Code 核实。

没通过时什么都不要改，照那份文档第 6 节原样交回。

### 12.2 现在要做的这一次

2027-01-01 核实完写的，同一天换界面以后改过。代码编号 `dfb0cf87cf19`。和第 14.1 节的 12 条一起做，写在同一份 `screen.md` 里。

| 项 | 现在的状态 | 要你做的 |
|---|---|---|
| 自动测试 | 2027-01-01 06:11 已经通过 | 代码编号不变就不用再跑 |
| 在游戏里看 | 12-25 那次都看完了，只有合成按钮不对，12-28 已经修好。之后界面整个换过，**现在这一版还没有看** | 用现在的工作区构建，看下面三项，写进 `local-runtime/sync-checks/20270101-061150/screen.md`，截图放旁边 |

1. 同步开关关着，那份文档第 3 节的 8 条从头看一遍。12-28 拍的图里，第 7 条有两样没拍到：
   - **抢道具**：两个人同时走进同一个有道具的格子。抢到的人，底栏的数字要变，地上的道具要消失。12-28 那组图里两个人的数字都没变，道具也一个没少。
   - **救人**：同队的人要碰到被困的人。救成了，他能继续走，救他的人“救援”加 1。12-28 的 `check7b_rescued.png` 里，人其实已经死了。
2. 打开同步开关，补拍三样：
   - 自己的泡泡不提前炸：先放一颗泡泡，再让窗口卡住。12-28 那组图里没有泡泡。
   - 房主卡住 5 秒再恢复：卡住之前房主不能正被困着，不然这一局当场就结束了，12-28 就是这样。
   - 空投飞鸟：两个窗口都要拍到鸟和粉圈。
3. 新的结算界面：开着开关时，对手那一行有举报按钮，点了变成“已举报”；关着时没有。

写 `screen.md` 时注意两点：
- 开头写上看的是哪个代码编号。`20261227-125705/` 里现在那份写的是 `c738327ecdd2`，那一版的改动后来没有留下，不能算数。
- 截图存好以后打开看一眼，拍到的是不是那件事。

### 12.3 不要做

- 不要改测试、上限、比较的规则，也不要改 `server/`、`Core/Battle/`。
- 不要改表里的数字，不要删没通过的行；“核实”那一格留给 Claude Code。
- 不要把 `local-runtime/` 下的报告和截图提交进 Git。

---

## 13. 空投飞鸟的画面（2026-12-24 交接）

### 13.1 改了什么

以前空投的道具到时间就直接出现在地上，玩家不知道会落在哪。现在：

- 一只白鹤提着红福袋，从右往左飞过棋盘，约 5 秒。
- 飞到哪一列，就放下那一列的道具；道具滑到目标格落地，落地那一刻就能捡。
- 鸟一出现，每个目标格的地面上就有一个淡粉色的圈，道具落地时消失。人、泡泡、水柱、箱子都盖在圈上面。

规则没有动：什么时候投、投到哪、什么时候能捡，和以前一毫秒不差，收发的消息也一样。

### 13.2 现在的状态

| 项 | Claude Code 做过的 | 没做的 |
|---|---|---|
| 规则没变 | CoreTests 单元测试 50/50；新旧代码的落地时刻对照了 1,267 万次，没有一次不同；`run-parity-diff.ps1` 一处不同都没有；同步一致性测试自己跑过一遍，`PASS`（代码编号 `55fc2dcd80cd`） | —（同步一致性测试你已经跑过，已核实） |
| 画面 | 在编辑器里离屏渲染过：离线、房主、客人（同步开关开着和关着）四种身份，9 张地图，另外在一张地图上看过 20:9 的宽屏和没有图的情况。截图在 `local-runtime/skin-check/airdrop/preview/` | 12-25 你在游戏里看过，写的是 8 条都对。只差开着同步开关时的截图：那几张图里没有鸟（见 12.2） |
| 构建 | 无头构建 `Errors=0 Warnings=0`，`local-runtime/build/` 里就是带飞鸟的客户端 | — |

### 13.3 在游戏里要看的

**怎么让它出现**：选一张有道具的图，炸开箱子露出几个道具，再放泡泡把露出来的道具炸掉，然后等。最多等 30 秒，两次之间至少隔 30 秒。

第 3、4 条同步开关关着和开着各看一遍（开关见 9.4），其余的看一遍就行。

| # | 操作 | 预期 |
|---|---|---|
| 1 | 离线演武，让它出现 | 白鹤扇着翅膀从右往左飞过；每件道具从福袋的位置落下来，正好落进粉圈里，圈随即消失 |
| 2 | 在圈外等着，道具一落地就走进去 | 马上捡到。如果一直站在圈里不动，落在脚下的道具不会自动捡，走出去再走回来才捡：原版就是这样，不是问题 |
| 3 | 两个客户端联机打一局，让它出现，两个窗口并排看 | 两个窗口里都有鸟和圈，道具落在同样的格子上。下落的快慢可以不一样：开关关着时，客人窗口里每件都落 0.2 秒，房主窗口里离鸟越远的落得越久。原来的规则就是这样 |
| 4 | 同一局里，两个人去抢刚落地的道具 | 只归一个人，两个窗口一样 |
| 5 | 在圈上放泡泡，再看它爆炸；让人从圈上走过 | 人、泡泡、水柱都盖在圈上面，看得清 |
| 6 | 沙地（地图 301）、草地（101）、水面（1）、石板（201）各看一次 | 圈都看得见，又不抢眼 |
| 7 | 离线演武里，鸟飞着的时候退出，再开一局 | 新的一局里没有上一局留下的鸟、圈和道具 |
| 8 | 看日志 | 没有异常 |

不对的地方，把截图、地图号、是房主还是客人、同步开关开没开写回来。

### 13.4 美术仓还要提交（用户或手上有美术仓的人做）

和第 8.3、10.2、11.6 节一样，文件在 `local-runtime/art-staging/qqtang-daoist-remake/`，路径和美术仓一一对应。这次新增的有：

- `assets/effects/airdrop-bird-v1.png` 和它的 `.generation.json`（源图）
- `assets/effects/airdrop-bird/00.png`~`03.png` 和各自的 `.provenance.json`（4 帧翅膀）
- `docs/airdrop-bird-v1.prompt.txt`、`scripts/export-airdrop-bird.py`

`tools/prepare-art-cache.py` 已经加好这 4 张图的映射。美术仓推送之前，别的机器跑同步拿不到它们：那里看不到鸟，圈和道具照常。

### 13.5 不要做

- 不要改 `Rule1BattleSimulation.cs`、`BattleArena3DView.cs` 和测试。鸟的大小、圈的颜色想调的话，写下来交回。
- 不要把图片和 `local-runtime/` 下的任何东西提交进游戏仓库。

## 14. 所有界面换了一遍（2027-01-01）

用户要求「界面做得正常、商业一点」。每一页都按定稿图重做：同一套零件、同一种字体。规则没动：对局、移动、同步的代码没有改，`UiContext` 和 `Request*` 的名字也没有改。怎么照着加新界面，见 [UI_KIT.md](UI_KIT.md)。

Claude Code 离屏画过每一页（16:9、4:3、20:9，都看了），也用脚本在没有窗口的 Unity 里点过真实场景：登录、大厅每一页、开房、两个人打一局。**还没有人在屏幕上看过。**

### 14.1 在游戏里看的

先构建。两个客户端联机，同步开关关着就行。

这一版的代码编号是 `dfb0cf87cf19`，自动测试 2027-01-01 06:11 已经通过。**12.2 的三项也在这一版上看**，和下面 12 条一起做。结果都写进 `local-runtime/sync-checks/20270101-061150/screen.md`，截图放旁边。

| # | 操作 | 应该看到 |
|---|---|---|
| 1 | 用错的密码登录一次，再用对的 | 先是一句中文提示，说明哪里错了；对了就进大厅 |
| 2 | 大厅里打开「英雄图鉴」，选排在第 5 个以后的英雄；自己开房、进别人的房、快速加入各一次；退出登录再登录；关掉游戏再开 | 座位上、对局里都是他；重新登录、重开以后还是他 |
| 3 | 房间里：换队、准备、踢人、关一个席位再打开、切换模式、选地图、房间设置、聊天按回车；「功能卡」关掉一张再打开；一个人点「开始对战」 | 都有反应，另一个窗口同时变。切到聊天房再切回来也正常。关掉的卡进了背包的收藏柜；一个人开不了局时有一句话说明为什么 |
| 4 | 商城买一件；背包里装备、卸下、收进收藏柜；穿上一件衣服，再换一个英雄看背包；「锻造」里砸一次蛋、学一个配方、合成一次、锻造一次 | 数量和状态当场就变，不用重新登录。衣服只算在穿它的英雄身上，换了英雄就不显示「已装备」，换回来又有 |
| 5 | 灵宠：领养、喂食、学技能、改名、出战、休息 | 同上 |
| 6 | 社交：加好友、私聊；建家族、改职位名称、把公告清空再保存、邀请、退出；求婚、在聊天房里办婚礼 | 对方窗口里弹出来的话是中文，点同意或拒绝都有结果。改过的职位名称显示在每个成员的标签上 |
| 7 | 打一局 4 人以上的；再用第 12 条那个 960×720 的窗口打一局 | 顶栏有每个人的头像，没有被时钟、地图名牌或菜单按钮挡住：被困的变蓝，出局的变暗；脚下有名字；棋盘最上面和最下面一行都看得见 |
| 8 | 对局里按回车打字（字里带 W A S D 和空格），再按回车发出 | 打字时人不走、不放泡；发完马上又能走 |
| 9 | 对局菜单里点「显示触屏按键」，用鼠标按摇杆的上下左右；点一下「表情」，再按空格 | 四个方向都能走（以前只有上和右）；放泡、绝技、表情、道具格都能点；空格只放泡，不会再点一次刚才的按钮 |
| 10 | 赢一局、输一局，再打一局让对手中途退出；「再来一局」和「返回房间」各点一次 | 名次、击倒、救援、积分对得上；退出的人也还是他的名字；按钮去对地方 |
| 11 | 从大厅开一局离线演武，打完 | 回到大厅，不是回到登录页 |
| 12 | 用 `-screen-width 960 -screen-height 720` 和 `-screen-width 1600 -screen-height 720` 各开一次，每页走一遍 | 字不折行、不出框，糖币数字完整 |

不对的地方：截图、哪一页、怎么点的，写回来。

### 14.2 美术仓还要提交（用户或手上有美术仓的人做）

文件在 `local-runtime/art-staging/qqtang-daoist-remake/`，路径和美术仓一一对应。这次新增的有：

- `assets/ui-v7/`（定稿图、零件大图、切好的零件、物品图、字体和许可证、每张图的 `.generation.json`）
- `docs/ui-v7-*.prompt.txt`、`scripts/export-ui-v7.py`
- `assets/maps/thumbs/thumb_big_*.png` 和 `scripts/render-daoist-map-thumbs.py`（选图用的大预览图）
- `assets/pets/daoist-v1/pet_big_*.png`（灵宠大图）

`tools/prepare-art-cache.py` 已经会装这些。**美术仓推送之前，别的电脑拉代码后界面是纯色的，也没有新字体。**

### 14.3 不要做

- 不要再画一版新的界面风格。要加零件就加进 v7 这一套。
- 不要把图片、字体和 `local-runtime/` 下的任何东西提交进游戏仓库。
