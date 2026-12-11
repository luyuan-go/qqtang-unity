# 《道家 QQ 堂 / 灵葫大作战双端》5 维度深度审计与优化清单（2026-12-09）

> 审计依据：`AGENTS.md`、`CLAUDE.md`、`docs/` 既有交接规范，并结合已安装的 GameDev Skills（`gamedev-skills-hub`、`unity-csharp-scripting`、`optimize-web`、`manage-sprite-atlas`、`threejs-game-director`、`threejs-qa-release`、`gamedev-balance-check`、`level-design`、`game-ai`、`game-ui-ux`、`optimize-text-mesh-pro`、`sprite-gen`、`pixelfx`、`pixelcore`、`game-feel`、`audio-design`）开展系统核查。  
> 约束声明：严格遵守 `server/` 只读约定、零二进制提交、零 `git push` / `git tag`、零 Pay-to-Win / 零强插广告 / 零“像上班”打卡机制；保留总控已完成项（`link.xml` 与三仓 `AGENTS.md`/`CLAUDE.md` 写入）及所有既有未提交 WIP。

---

## 0. 审计前基线（已实测观察）

| 检查项 | 命令 | 基线结果 |
|---|---|---|
| 纯 C# 核心与 377 图压测 | `dotnet run --no-restore --project client/CoreTests/Qqtang.Core.Tests.csproj -- --unit-only` | `ALL 36 CHECKS PASSED!`；`StaticCatalogs (maps=330, pve=50, items=3125, recipes=56, pets=79, shop=22)`；`Real-map engine soak (377 maps, 210763 offline + 150800 online steps, 28654 PLAYER_MOVE samples replayed, 1 spawn cells not open, 64 rule-3 bun houses enterable)` |
| Unity 结构与 `.meta`/类名检查 | `python <skills>/unity-csharp-scripting/scripts/check_unity_project.py client` | `Summary: 0 errors, 1 warnings in 11794 files checked`（唯一告警：`client/Assets/Scripts/Unity/UI/BattleTouchControlsView.cs:210` `DaoistTouchPad` 与文件名不一致） |
| `server/` 改动状态 | `git diff --name-only server/` | 空（严格只读） |

---

## 1. 维度一：代码、联机与双端一致性（Code, Networking & Dual-End Parity）

| 优先级 | 编号 | 问题描述与位置 | 影响分析 | 处置方案 / 本轮状态 |
|---|---|---|---|---|
| **P0** | C-01 | **离线 AI 击杀与氧气耗尽死亡未调用 `MarkActorDefeated`**（`client/Assets/Scripts/Core/Battle/Rule1BattleSimulation.cs:3272, 3279`） | `StepOfflineBotsCombatAndSettlement` 在 Bot 触杀被困对手或 Bot 氧气耗尽时，只改 `State = Dead` 并调用 `ScatterDeathDrops`，遗漏了 `MarkActorDefeated`（导致 `RespawnAtMs` 在限时复活规则下为 0、变身/位移异常/持有道具未清空、缺失 `Eliminated` 音效；且 `L3271` 救援也缺少 `Rescued` 音效）。 | **本轮直接修复**：与 `ApplyKill` / `L3243` 对齐，先 `ScatterDeathDrops`，再调用 `MarkActorDefeated(...)` 并补齐 `Eliminated`/`Rescued` 音效提示与 CoreTests 单测。 |
| **P0** | C-02 | **`StreamingAssets` 依赖 `System.IO.File` 同步读盘且无 `SpriteAtlas` 合批**（`ArtAssetResolver.cs`、`AudioPlayer.cs`、`QqtangGameApp.cs`、`EditorSettings.asset:12`） | `ArtAssetResolver`、`AudioPlayer`、`QqtangGameApp.LoadBattleMap` 直接使用 `File.Exists`/`File.ReadAllBytes` 访问 `StreamingAssets`；WebGL 与 Android APK 无法通过 `File` 同步读取压缩包内 `StreamingAssets`。同时 `EditorSettings.asset` 中 `m_SpritePackerMode: 0`（禁用），缺少 `SpriteAtlas` V2。 | **P0 长期架构项（记录待排期）**：需配合 `docs/THREE_PLATFORM_ARCHITECTURE.md` 迁移至 Addressables / `UnityWebRequest` 异步预加载与 SpriteAtlas V2 打包，并配置 `Unity.Networking` WebGL WebSocket 代理。 |
| **P1** | C-03 | **WebGL 构建参数未按 `optimize-web` 调优**（`client/ProjectSettings/ProjectSettings.asset:742-778`） | `webGLInitialMemorySize: 32` MB（易在加载缓存美术/音频时触发堆扩展卡顿）、`webGLCompressionFormat: 1`（Gzip 而非 Brotli）、`managedStrippingLevel: {}`（未显式开启 High）、`mipStripping: 0`。 | **P1 优化清单**：已记录精确字段基线；待确认目标发布平台（微信/抖音小游戏 vs 独立 WebGL）后再统一调整并走真机导出验证（避免无 Unity 无头测试环境盲改序列化 YAML 引发构建差异）。 |
| **P1** | C-04 | **`BattleTouchControlsView.cs` 单文件内嵌 3 个 `MonoBehaviour`**（`client/Assets/Scripts/Unity/UI/BattleTouchControlsView.cs:210, 294`） | 触发 `check_unity_project.py` 警告：`DaoistTouchPad` / `DaoistTouchButton` 与文件名不一致，Inspector/Prefab 若需挂载会失败。 | **本轮直接修复**：拆分为独立脚本 `DaoistTouchPad.cs` 与 `DaoistTouchButton.cs`（两类均为运行时 `AddComponent` 创建，无 `.unity`/`.prefab` 引用，已在代码中验证零序列化引用）。 |
| **P1** | C-05 | **战场瞬态特效每发新建销毁 `GameObject` 与未负载缓存负命中**（`BattleArena3DView.cs:1418-1542`、`ArtAssetResolver.cs:264, 470-499`） | 每次爆炸 `SpawnCloudburstFx`、救援 `SpawnRescueArcFx`、碎块 `SpawnShatterSparks` 都 `new GameObject` 并 `Destroy`，高频连爆易造成 GC；`ArtAssetResolver.GetAnimatedBubbleSprite`（`L264`）与 `HasCachedAsset`/`GetTexture` 对不存在的资源重复执行 `File.Exists`。 | **本轮直接修复**：为 `BattleArena3DView` 增加 `Burst`/`Rescue`/`Spark` 对象池；为 `ArtAssetResolver` 增加 `_missingAssets` / 皮肤负缓存避免重复磁盘探测。 |
| **P1** | C-06 | **Unity 端 vs Web 端（`qqtang-daoist-remake`）双端确定性与规则覆盖差异** | 见下节「1.1 双端一致性矩阵」。 | **保持对齐边界**：`qqtang-unity` 严格对齐 Go `server/` 协议与原版 `25ms` 确定性引擎；Web 端定位轻量独立原型的差异清晰建账，不破坏任何端自身稳定性。 |
| **P2** | C-07 | **`QqtangSessionClient` 登录/联网层使用 `Task.Run` 与多处 `async void`**（`QqtangSessionClient.cs:92, 116`、`QqtangGameApp.cs:1173`） | `Task.Run` 在单线程 WebGL WASM 会异常或退化；多处事件入口为 `async void`（目前均有 `RunSafeAsync` 兜底，但并发按钮重复点击缺少防抖锁）。 | **P2 长期项**：后续上 WebGL 时需替换为浏览器 WebSocket/WSS 抽象并增加请求状态锁。 |

### 1.1 双端一致性对比矩阵（`qqtang-unity` vs 只读对照 `qqtang-daoist-remake`）

| 维度 | `qqtang-unity`（本仓客户端） | `qqtang-daoist-remake`（Web 原型对照，只读） | 一致性结论 |
|---|---|---|---|
| **固定步长与移动模型** | `25ms`（40Hz）固定步长，`FUN_005cfc10` 40px 像素网格、6px 过角吸附、`Current->Corner->End`、`150ms` 心跳，1:1 对齐 Go `server/` | `50ms` 步进原型，格心步进 `max(110, 370 - 30 * speed) ms/tile`，HTTP+SSE 房间同步（`src/game.js`、`server/app.mjs`） | **架构刻意区分**：Unity 为原生协议对齐端；Web 为轻量网页联机原型，不能套用同一物理参数。 |
| **泡泡引信与道具行为** | `3000ms` 炸弹引信；完整支持 9 套原生规则与原版持有动作 `41/42/43/44/46/63/64` 及变身形态 | `5000ms` 引信；6 种重制模式（`classic/brawl/bun/soccer/push/adventure`），缺原生规则 5（夺宝）/ 6 / 7 / 13 完整状态机 | 需避免玩法数值交叉污染；同步优化“被困持针自救”和“无 P2W”准则。 |
| **角色命名与世界观身份** | 16 个道家原创角色名（`StaticCatalogs.cs:168-183`，如清微童子、玄素仙姬），战内仅 4 套动作切图复用 | 三国/水浒/西游经典角色（关羽/林冲/孙悟空/赵云，`classic-character-identity.js`） | **双端题材身份未统一**：建议后续在策划总表统一角色 ID ↔ 名称/立绘映射，避免同作异名割裂。 |

---

## 2. 维度二：策划文档、数值平衡与 AI（Design Docs, Balance & AI）

| 优先级 | 编号 | 问题描述与位置 | 影响分析 | 处置方案 / 本轮状态 |
|---|---|---|---|---|
| **P1** | B-01 | **`LocalBattleAiBot` 每步每 AI 产生多次堆分配且视野有盲区**（`client/Assets/Scripts/Core/Battle/LocalBattleAiBot.cs:35-184`） | 1）每 25ms 每个 Bot 新建 `bool[,]`、`.Clone()`、`visited`、`Queue`、`List`（3 Bot × 40Hz ≈ 120+ 次/秒分配）；2）`MarkBombDanger` 未处理连环引爆传播与方向阻挡 `FlamePassableIn`；3）未躲避 PVE Boss 实体；4）被困持针（`NeedleCount > 0`）不会自救，而 Web 端 AI 会用针自救；5）尚无 `BunCapture` 夺包搬运策略。 | **本轮直接修复**：改为复用实例级缓冲区（零每帧分配）、接入炸弹连环危险传播与定向火焰透穿及 Boss 危险格、在离线模拟中增加 Bot 被困 `650ms` 类人延迟持针自救，并补充 CoreTests 单测；`BunCapture` AI 策略列为后续 P1 增强。 |
| **P1** | B-02 | **离线练习模式与联机原生规则存在数值口径差**（`Rule1BattleSimulation.cs:1304-1310, 3352-3368`、`BattleArena3DView.cs:1583`） | 离线 `SculptureDefense` 使用 `TankBaseHpByTeam = 1000`（每次火焰扣 `10`），而联机原生规则 13（坦克底座）为 `100` HP（`+30/-10/-5`）；且离线开局默认赠送大量初始道具（高数量炸弹/威力/速度/针/陷阱/变身卡），与真实对战起步节奏差异较大。 | **P1 平衡项**：保留当前离线练手爽感定位但需在选模/HUD 说明「离线练习配置」，长期建议补齐 `design/registry/` 数值基线表并区分「练习爽玩预设 / 原生规则标准预设」。 |
| **P1** | B-03 | **真图压测存在 `1 spawn cells not open`**（`RealMapSoakTests` 对 377 张本地 `.map` 的实测输出） | 377 张本地经典地图中有 1 个出生格初始碰撞非 `Open`，存在开局卡格隐患（目前已被客户端/服务端出生逻辑部分绕过但未根治）。 | **P1 关卡排查**：建议后续打印具体 `.map` 文件名与坐标并核对只读 `server/` 处理逻辑是否一致。 |
| **P0合规** | B-04 | **良心商业化合规核查**（`InventoryShopCraftView.cs:80`、`StaticCatalogs.cs:177-178`） | 商店已显式展示 `combat_bonus = 0` 与零数值公平承诺；无强制插屏广告、无每日签到打卡焦虑。但 `StaticCatalogs.Roles:177-178` 保留了历史字段 `PurpleDiamondOnly = true`，`InventoryShopCraftView` 存在历史协议继承的「砸彩蛋 (`0x00FE`)」入口名。 | **红线守卫**：后续商城与 UI 文案中严禁为紫钻或彩蛋绑定任何收费概率赌数值产出或战力属性，仅保留外观收集或纯游戏内活动免费券定位。 |

---

## 3. 维度三：UI / UX、字体排版与安全区（UI/UX & Typography）

| 优先级 | 编号 | 问题描述与位置 | 影响分析 | 处置方案 / 本轮状态 |
|---|---|---|---|---|
| **P0** | U-01 | **房间/战中/大厅聊天基于 `.Count` 判重，消息满 120 条后聊天冻结**（`RoomPanelView.cs:396`、`BattleHudAndSettlementView.cs:613`、`LobbyAndNavView.cs:471`、`PetAndSocialView.cs:410`、`ClientStateStore.cs:352`） | `ClientStateStore.MaxChatHistory = 120` 到达后列表长度恒为 120，`Count != _lastCount` 永久为 false，新聊天不再刷新；且切换房间/大厅重建时存在无意义 `ClearChildren` 闪屏与滚动条重置。注意 `ClientStateStore` 早已提供 `RoomChatRevision` / `LobbyChatRevision` / `KinChatRevision`（`ClearKin` 漏了 `KinChatRevision++`）。 | **本轮直接修复**：房间/战内迷你聊天/大厅聊天/家族聊天全部改用 `*ChatRevision` 增量刷新（并在 `ClientStateStore.ClearKin()` 补齐 `KinChatRevision++`）。 |
| **P0** | U-02 | **Rule 5（夺宝模式）战场 HUD 缺失队伍与个人宝石进度展示**（`BattleHudAndSettlementView.cs:481-535`） | 当前 HUD 仅展示 `TeamBunScores` 与 `TankBaseHpByTeam`，在 `sim.NativeRule == 5` 时既未将 `TreasureScore` 纳入 `partHash` 脏检查，也未渲染双方夺宝积分与目标分（`GetTeamTreasureScore` / `GetTeamTreasureTarget`），玩家无法判断胜负进度。 | **本轮直接修复**：`partHash` 纳入各队 `TreasureScore`，在 `NativeRule == 5` 时零 GC 拼接 `夺宝:队1=X/Y 队2=A/B`（含本机携带分）。 |
| **P1** | U-03 | **背包装备状态缺少所属角色标注，且非泡泡单槽装备本地不自动卸下同槽旧件**（`InventoryShopCraftView.cs:209`、`QqtangGameApp.cs:1178`；对照 `docs/HANDOFF_GEMINI.md §4`） | 背包仅显示 `[已装备/启用]`，未标出具体 `RoleId`；`RequestSetItemStatus` 仅对 `"bomb"` 分类清理本地同角色旧件 `Status=1`，但 Go 服务端 `equipment/loadout.go:48-59` 对所有装备槽（如 `cap/fhadorn`、`hair`、`cloth`、`frame`、`enter`、`bg`、`namecard` 等 22 个 `Slot`）均为同角色同槽互斥覆盖，导致切回大厅后本地背包出现同槽多件同时显示 `[已装备]`。 | **本轮直接修复**：在 `StaticCatalogs` 补充与 `loadout.go` 一致的 `GetEquipmentSlot(itemId)`，在 `RequestSetItemStatus` 卸除本地同 `(RoleId, Slot)` 旧件状态；并在背包行渲染 `[已装备·角{it.RoleId}]`。 |
| **P1** | U-04 | **未使用 TextMeshPro（TMP）且部分桌面端控件字号偏小 + 缺小游戏右上胶囊避让**（`Packages/manifest.json`、`UiFactory.cs`、`LobbyAndNavView.cs:118-120`、`BattleArena3DView.cs:724`） | 当前工程未安装 `com.unity.textmeshpro` / `com.unity.ugui` 内的 TMP（仅使用 `UnityEngine.UI.Text` + `Font.CreateDynamicFontFromOSFont` + 世界空间 `TextMesh`），WebGL/移动端若无内嵌静态/动态回退字库有缺字与模糊风险；字号多在 `11..14px`（参考分辨率 `1280x720`）；虽有 `SafeAreaFitter`，但 TopBar 最右侧按钮直接贴近右上角（微信/抖音小游戏胶囊区易遮挡）；未启用 `InputSystem` 手柄焦点高亮。 | **P1 长期优化项**：建议后续引入 `com.unity.ugui` TMP + 内置道风精简汉字动态字库/SDF，放大关键按钮/数值字号至 ≥15px，TopNavBar 右侧为小游戏胶囊预留安全留白，并补全 Modal 焦点锁定。 |
| **P2** | U-05 | **大厅/社交面板全量刷新仍调用 `ClearChildren` 重建列表**（`LobbyAndNavView.cs:405, 449`、`PetAndSocialView.cs:343, 384`） | 聊天列表已改为 Revision 增量，但房间列表/在线玩家/好友/家族成员列表在 6 秒轮询时仍销毁重建整批行节点。 | **P2 长期优化项**：后续可改为行对象复用池或内容摘要哈希对比。 |

---

## 4. 维度四：角色、骨骼动画与特效（Skins, Animation & VFX）

| 优先级 | 编号 | 问题描述与位置 | 影响分析 | 处置方案 / 本轮状态 |
|---|---|---|---|---|
| **P1** | V-01 | **角色战内模型复用度过高（16 名角色共用 4 套动作）**（`ArtAssetResolver.cs`、对照 `StaticCatalogs.Roles` 与 Web 端） | `StaticCatalogs` 定义了 16 名可玩道家角色且有对应头像，但战内行进/被困序列帧映射为 `Math.Abs((roleId - 1) % 4)`，5~22 号角色无法在战场上呈现独立装扮区分。 | **后续美术管线项**：需严格遵循全局 `gpt-image-2.6-sunburst (max)` 规范分批补齐差异化角色或 2.5D 纸娃娃挂件图层（头饰/背饰/服饰）。 |
| **P1** | V-02 | **泡泡皮肤覆盖率低（仅 `1189`、`1445`），且无“经典泡泡外观（竞技可读性）开关”**（`StaticCatalogs.cs:248-252`、`ArtAssetResolver.cs:255-275`、`docs/MONETIZATION_PLAN.md §3`） | 商城已有 `119/244/1005/1189/1445` 五款糖泡但实图仅 2 套；同时按商业化公平准则，高辨识度场景需支持玩家在设置中一键切换「统一样式显示对手皮肤」保证竞技公平。 | **后续内容与设置项**：待美术补齐其余 3 套糖泡皮肤（严遵 `gpt-image-2.6-sunburst (max)` + 像素尺寸与默认泡一致）；在设置弹窗增加经典泡泡开关。 |
| **P2** | V-03 | **运行时 `Texture2D` 加载未开 Mipmap 且未压缩为平台纹理格式**（`ArtAssetResolver.cs:535-543`） | 运行时从磁盘加载 PNG 生成 `TextureFormat.RGBA32` 且 `mipChain = false`，大分辨率原图缩放到 40px 网格易出现边缘闪烁，且在 WebGL / 低端移动设备占满非压缩显存。 | **P2 随 C-02 一并解决**：迁入 Unity 资源导入与 `SpriteAtlas` V2 管线后，统一在导入器启用平台压缩与合适过滤模式。 |

---

## 5. 维度五：场景、手感、相机与音频（Scene, Game Feel, Camera & Audio）

| 优先级 | 编号 | 问题描述与位置 | 影响分析 | 处置方案 / 本轮状态 |
|---|---|---|---|---|
| **P1** | F-01 | **相机震屏采用线性衰减 + 高频随机抖动且受 `Time.deltaTime` 影响**（`BattleArena3DView.cs:196-200, 822-831`） | 按 `game-feel` 规范，使用每帧 `Random.insideUnitCircle` 会产生刺耳高频噪点式画面撕裂，且未做平方衰减（`trauma * trauma`）、未使用 `Time.unscaledDeltaTime`，也缺少“减弱震屏”无障碍选项。 | **本轮直接修复**：升级为 `0..1` `trauma` 模型 + `trauma * trauma` 平滑双频正弦采样 + `Time.unscaledDeltaTime` 稳定衰减，并增加 `ReduceShake` 属性开关，爆炸强震叠加有上限保护。 |
| **P1** | F-02 | **音频音量滑块为线性乘法，缺少防连爆过载冷却与微变奏音高**（`AudioPlayer.cs:40-44, 67-73`） | 1）按 `audio-design` 规范，线性音量滑块导致前 70% 区间几乎无体感变化、底部 20% 骤降（应使用感知平方/dB 曲线）；2）多颗连环泡同时炸裂时连续调用 `PlaySfx("bubble-burst")` 无冷却节流，易叠加爆音；3）单一固定音高重复播放置泡/拾取音效易产生听觉疲劳；4）若单一 `AudioSource` 直接改 `pitch` 会牵连已触发的 `PlayOneShot` 音高。 | **本轮直接修复**：在 `AudioPlayer` 实现：a) 感知平方衰减曲线（`v * v`，保持 `0` 彻底静音）；b) `4`-声道池化 `AudioSource` 轮询播放，互不串改音高；c) 战斗高频 cue 最小间隔节流（如 `45ms`）；d) `0.95..1.05` 微幅音高抖动（胜利/失败/结算音效固定 `1.0f` 不变调）。 |
| **P2** | F-03 | **手牌/爆炸缺少轻量 squash-stretch 或受击闪白微反馈**（`BattleArena3DView.cs`） | 置泡瞬间的弹性缩放与水柱爆发的节奏还可进一步增强“砰”的打击手感和视觉清晰度。 | **P2 后续打磨**：后续可对新生成的炸弹 Sprite 增加 120ms 弹性出场缩放（`1.25 -> 1.0`）。 |

---

## 6. 本轮高收益安全优化落地记录与验证

### 6.1 本轮已落地代码与配置修改
1. **`client/Assets/Scripts/Core/Battle/Rule1BattleSimulation.cs`**：
   - 修复 `StepOfflineBotsCombatAndSettlement` 在离线 Bot 触杀（现调用 `ScatterDeathDrops(other); ApplyKill(actor, other);`）、救援（现调用 `ApplyRescue(actor, other)`）与氧气耗尽死亡（现调用 `ScatterDeathDrops(actor); MarkActorDefeated(actor);` + `BattleAudioCue.Eliminated`）时的状态清理与音效遗漏；
   - 新增离线 Bot 被困 `650ms` 后持针自救（复用 `CanUseHeldAction(actor, 63)` + `ApplyWorldItemUse`，兼容原版禁物格规则 `006102d9`）；
   - 修复 `BattleLifecycleKind.TimedRespawn` 离线结算被 `aliveTeams <= 1` 提前终结的缺陷（改为按时长或模式目标结算 `DetermineOfflineTimedWinner`，并用位掩码替代每帧 `HashSet<byte>` 分配）。
2. **`client/Assets/Scripts/Core/Battle/LocalBattleAiBot.cs`**：
   - 使用实例级可复用缓冲（`_danger`、`_hypoDanger`、`_visited`、`_bfsQueue`、`_bombChainQueue`、`_safeDirs`）与枚举目标分发 `BfsGoalKind`，消除每步每 Bot 堆分配与委托闭包开销；
   - `MarkBombsWithChain` 按原版 `GetExplosionReach` 规则引入炸弹互阻/链式传播与定向火焰透穿 `FlamePassableIn`，并将存活 Boss 所在格及邻接格纳入危险避让；新增 `OfflinePracticeMode.BunCapture` 夺包/归还寻路（其中连环/避险逃生已在单测验证，Boss 避让已在 377 图漫游压测覆盖、暂无专项断言）。
3. **`client/Assets/Scripts/Unity/UI/` & `client/Assets/Scripts/Core/State/` & `client/Assets/Scripts/Unity/QqtangGameApp.cs`**：
   - `RoomPanelView.cs`、`BattleHudAndSettlementView.cs`、`LobbyAndNavView.cs`、`PetAndSocialView.cs` 全面改用 `RoomChatRevision` / `LobbyChatRevision` / `KinChatRevision` 增量刷新，并补全 `ClientStateStore.ClearKin()` 的 `KinChatRevision++`；
   - `BattleHudAndSettlementView.cs` 增加 `NativeRule == 5` 夺宝模式的队伍宝石分/目标分（`GetTeamTreasureScore` / `GetTeamTreasureTarget`）与本机携带分零 GC 展示；
   - `StaticCatalogs.cs` 新增 `GetEquipmentSlot(ushort)`（对齐服务端 `equipment/loadout.go` 全量槽位定义），`QqtangGameApp.RequestSetItemStatus` 推广至全槽位同角色旧件互斥本地清理，`InventoryShopCraftView.cs` 在已装备标签显示 `[已装备 · 角{it.RoleId}]`。
4. **`client/Assets/Scripts/Unity/UI/BattleTouchControlsView.cs` → `DaoistTouchPad.cs` + `DaoistTouchButton.cs`**：
   - 将内嵌的两个 `MonoBehaviour` 拆分至各自同名文件，Unity 打包导入已同步生成对应 `.meta`。
5. **`client/Assets/Scripts/Unity/AudioPlayer.cs`、`ArtAssetResolver.cs`、`BattleArena3DView.cs`**：
   - `AudioPlayer` 升级为 `PerceptualGain(v) = v * v` 感知音量曲线、4 声道池化 `AudioSource`、`0.95..1.05` 微音高抖动及高频战斗音效 `25ms..55ms` 冷却节流；
   - `ArtAssetResolver` 增加 `_missingAssets` / `_daoistSkinExists` / `_warnedSkinSizes` 负缓存，消除重复 `File.Exists`；
   - `BattleArena3DView` 将相机震屏升级为 `Time.unscaledDeltaTime` 衰减的 `trauma^2` 双频正弦晃动（附 `ReduceShake` 开关，设置界面 UI 开关待后续接入），并为 `CloudburstFx` / `RescueArcFx` / `Spark` 增加对象池回收。
6. **`client/CoreTests/Program.cs`**：
   - 新增 `TestOfflineBotDefeatCleanupAndChainAi()`，并在 `TestStaticCatalogs()` / `TestBubbleSkinResolution()` 中补齐 `KinChatRevision++` 与 `GetEquipmentSlot` 断言。

### 6.2 最终验证实测结果
- **纯 C# 核心单测 + 377 图漫游压测**：`dotnet run --no-restore --project client/CoreTests/Qqtang.Core.Tests.csproj -- --unit-only` → **37 / 37 项全部通过**（`ALL 37 CHECKS PASSED!`，新增通过 `[PASS] Offline Bot Needle Self-Rescue + MarkActorDefeated Cleanup + Chain-Bomb AI Evasion`；377 张本地地图完成 210,834 离线步 + 150,800 在线步，零崩溃；未跑 `--unit-only` 之外的在线 Go 端到端联调）。
- **Unity 无头 Windows64 编译与构建**：`tools/build-unity-client.ps1 -SkipArtPrepare` → **`Unity exited with code 0`**，`local-runtime/logs/unity-build.log` 记录 **`Result=Succeeded Errors=0 Warnings=0`**。
- **Unity 结构与 `.meta` 严格检查**：`python <skills>/unity-csharp-scripting/scripts/check_unity_project.py --strict client` → **`Summary: 0 errors, 0 warnings in 11798 files checked`**（`EXIT:0`）。
- **只读与仓库边界核查**：`git diff --name-only server/` 为空；未触发 `git push` / `git tag`；无新增媒体或二进制提交。
