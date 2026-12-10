# 交接给 Gemini：泡泡皮肤联机画面验收

> 2026-12-08，Claude Code 交给 Gemini。
> **结果**：Gemini 当天跑完 6 条用例，全部通过。截图在 `local-runtime/skin-check/qa-evidence/`，日志是同目录下的 `client-a.log` 和 `client-b.log`。
> 2026-12-09 跟进：商城和背包已改用新名字（见第 4 节）。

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
