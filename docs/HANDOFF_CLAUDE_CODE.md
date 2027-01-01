# Claude Code 交接文档：实时性优化 + UI 接入指南

> **并行分工**：
> - **Claude Code 专攻**：**1:1 原版实时性与操作手感**（`Core/Battle/*`、`Core/Network/*`、`Core/Protocol/*`、`BattleArena3DView.cs`、`QqtangGameApp.cs` 帧循环/输入/发包、`CoreTests`）——**严禁改动 `server/`，也不要改动 `Unity/UI/*`**。
> - **Gemini 专攻**：**全部 UI 视觉重构与道风界面美术接入**（`client/Assets/Scripts/Unity/UI/*` 及 UI 资源加载），通过稳定的 `UiContext` / `ClientStateStore` / `QqtangGameApp.Request*` 契约与底层并行协作，互不冲突。

> **每次改完都要跑同步一致性测试（用户 2026-12-22 定的规则）**：Gemini 跑 `tools/run-sync-checks.ps1`，Claude Code 核实。测什么、怎么测、怎么核实、每次的结果，都在 [SYNC_CONSISTENCY_TEST.md](SYNC_CONSISTENCY_TEST.md)。开始干活前先看它最后的表：“核实”空着的行，先核实。

---

## 1. 当前项目状态与已完成能力

### 已验证基线
- **Unity 版本**：`7000.0.0b2`（2026-12-24 从 `7000.0.0a22` 升上来；Unity 7.0 · CoreCLR；`tools/build-unity-client.ps1` 自动识别 `$env:UNITY_EDITOR_EXE`、Unity Hub 或最新 `7000.*` 安装目录）
- **核心单测**：`dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --unit-only` → **35/35 全过**；去掉 `-- --unit-only` 再跑 14 项真服端到端（现编未改动的 `server/`，Go 1.26 由 `GOTOOLCHAIN=auto` 自动切换；编不了时退回 `local-runtime/qqt-server.exe`）→ **49/49 全过**（2026-12-05）
- **独立客户端编译**：`powershell -ExecutionPolicy Bypass -File tools/build-unity-client.ps1 -SkipArtPrepare` → **`Result=Succeeded Errors=0 Warnings=0`**，产物输出至 `local-runtime/build/QqtangDaoistClient.exe`
- **渲染管线（2026-12-07）**：Unity 7 已移除内置渲染管线；不指定渲染管线资产时，播放器**什么都不画**（连登录界面也没有，窗口看起来“卡住”，Player.log 里是 “No Render Pipeline Asset is assigned, so cameras render nothing”）。无头编译通过不代表能显示，改动渲染相关设置后要实际打开一次客户端。现已加入 `com.unity.render-pipelines.universal` 17.7.0（编辑器自带），`HeadlessBuilder.EnsureUniversalRenderPipeline()` 每次构建前确保 `Assets/Settings/QqtangURP.asset`（前向 Universal Renderer）已设为默认管线。运行时创建的 `SpriteRenderer` / UGUI 在播放器里仍用内置不受光的 `Sprites-Default` / `UI-Default` 材质（URP 的默认 2D 材质只在编辑器内生效）。
- **本地服务端**：已编译就绪于 `local-runtime/qqt-server.exe` + `local-runtime/server-unity-local.json`（使用 `local-runtime/legacy-client` 匹配 v848 `Commodity.ini`）。测试账号：`1000001 / 123456`、`1000002 / 123456`（初始 5000 积分、99999 糖币、自带 AI/BOSS/单人探险卡）。
- **美术缓存**：`tools/prepare-art-cache.py` 从配套美术仓 `qqtang-daoist-remake`（自动探测 `$env:QQTANG_DAOIST_ART_DIR` / 同级目录 / GitHub Raw）与原版客户端同步本地缓存资源到 gitignored 的 `client/Assets/StreamingAssets/ArtCache/`（含 987 条精确地图元件几何元数据 `map_elem_meta.txt`、174 帧 4 方向跑步序列帧 `motion_meta.txt`、全套 9-slice 道风与春节 v6 UI 皮肤、18 个战场道具、护体玉罩/云爆/火焰/救援云弧特效），以及 377 张原生 `.map` 文件到 `StreamingAssets/LocalMaps/`。

### 近期已修完的关键问题
1. **`.map` 三层顺序与多格偏移**：已修正为原生标准 `Layer 2 = Ground`、`Layer 1 = Scene/Obstacles`、`Layer 0 = Canopy/Overlay`，只对正值锚点建图，4×2 / 3×3 / 5×4 多格建筑与 `offset` 完整对齐。
2. **正交 2.5D Y-Sort 战场渲染**：已替换掉全部 3D Cube/Sphere/Cylinder 与逐格 `new Material()`，改为合批 `SpriteRenderer` + 动态 Y-Sort + 遮挡半透明（`CanHide`）+ 4 方向跑步动画。
3. **纯 C# GBK (CP936) 编解码**：`GbkCodec.cs` 内嵌压缩码表，解决中文房间名导致服务端 `0x0066` 编码失败且兼容三端无 `I18N.CJK` 依赖。
4. **选图规则与房主同步**：`StaticCatalogs.cs` 已解析 `mapDesc.py` 全部 13 列（积分门槛、人数上限、道具场标记、是否可选），并补齐房主 `0x0078` / `0x0076` / `0x007A` 本地状态确认与中英分类修正（`中国城` `town` vs `抢包子` `bun`）。

---

## 2. 阶段一：先把实时性做好（且实时性与操作手感必须与原版客户端完全一致）

### 核心硬性要求：100% 复刻原版 QQ 堂客户端实时性与手感（禁止魔改物理参数）
- **绝对不要自创速度表、拐角容差、加速度、惯性或自定义碰撞规则**——所有移动手感、滑角拐弯、过泡判定、推箱蓄力、放泡/连爆时机、远端移动同步必须**与原版客户端完全一致**。
- **两份权威只读基准（开发与验收必须逐项对齐）**：
  1. **原版 `client.exe` 逆向对齐实现（仓库内只读参考，严禁修改）**：
     - `server/internal/game/battleengine/movement.go` — 原版 `FUN_005cfc10` 完整位移、格中心吸附（`nativeMovementDistanceToCenter`）、拐角滑行（`applyNativeCornerCorrection`）、炸弹 3px 边界条、22px 交互探针与推箱接触计数（`FUN_0060cac9`）。
     - `server/internal/game/battleengine/human_movement.go` — 原版 `PLAYER_MOVE (0x0FA2)` 三段路径 `Current → Corner → End`（`nativeHumanPathPosition`）及 `Sequence`/`TimeMS` 单调校验（并注释了原版客户端视觉平滑队列 `005d09d6 / 005d1211`）。
     - `server/internal/game/battleengine/bomb.go`、`native_runtime.go`、`actor_state.go`、`combat_test.go` — 原版引爆时间、连锁爆炸、过泡/踩泡、被困氧气与营救判定。
  2. **原版实机客户端对照**：本地 `QQTang-Local`（通过 `$env:QQTANG_ORIG_CLIENT_DIR` 或 `$HOME/Downloads/.../QQTang-Local` 指定，双开实机体感对比：走位顺滑度、擦墙自动滑角、按住一方向同时按另一方向秒拐弯、放泡响应、双端同步零瞬移）。

以下 7 项是当前代码里**已定位到具体文件与行号**、导致和原版手感/实时性存在差距的瓶颈，请严格按原版机制逐个对齐：

### P0-1：按原版 `PLAYER_MOVE (Current / Corner / End)` 走廊预测 + 视觉平滑队列修复远端 10Hz 瞬移
- **现状定位（与原版的本质差距）**：
  - 发送端 `client/Assets/Scripts/Core/Battle/Rule1BattleSimulation.cs:1479-1515`：
    - 移动心跳仅每 `100ms` 发一次，且把 `CornerPos = (0,0)`、`EndPos = CurrentPos`（**丢弃了原版的走廊终点与拐角预测**）。
  - 接收端 `client/Assets/Scripts/Core/Battle/Rule1BattleSimulation.cs:2589-2605`：
    - 收到 `PlayerMove` 直接硬写 `actor.PosX = entry.Move.CurrentPosX; actor.TargetPosX = entry.Move.EndPosX;`；
    - 因为 `TargetPos == Pos`，`StepRemoteActorInterpolation`（`L1518-1532`）实际从未产生平滑运动，导致对手画面表现为 **10FPS 瞬移抖动**；
    - 缺少原版 `Sequence`（`int16(move.Sequence - last.Sequence) < 0`）与 `TimeStamp` 乱序丢弃逻辑（见 `human_movement.go:53`）。
- **与原版 1:1 对齐的改造方案（零改服务端）**：
  1. **发送端按原版协议填充 `(CurrentPos, CornerPos, EndPos)`**：沿当前方向运行一次只读的 `FUN_005cfc10` 路径前瞻（到首个拐角或通道终点），起停/变向/滑角瞬间立即发包，持续移动期间按高频率（如 40~50ms）发心跳纠偏。
  2. **接收端完整移植 `human_movement.go:87-160` 的 `nativeHumanPathPosition` + 原版视觉平滑队列**：
     - 严格按 `TimeMS` 与 `int16(seq - lastSeq)` 过滤乱序旧包；
     - 逻辑位置按 `Current → Corner → End` 以精确 `NativeSpeedPixelsPerSecond(move.Speed)` 随时间平滑推进；
     - 渲染层对小误差（如 `<= 40px`）做快速柔和收敛（不瞬移跳帧），大误差（重生/传送）直接对齐，实现**和原版客户端一模一样的 60fps 丝滑对手移动**。

### P0-2：1:1 移植原版 `FUN_005cfc10` 本地移动与滑角手感（消除粘墙/卡角）
- **现状定位**：
  - `Rule1BattleSimulation.cs:1534-1595` 当前的 `MoveActorPixels` 是简化版碰撞，缺少 `server/internal/game/battleengine/movement.go:63-127` 中原版 `FUN_005cfc10` 的关键细节：
    - 碰撞发生时未先执行 `nativeMovementDistanceToCenter` 格中心截断再进入拐角分支；
    - 未完整对齐原版 `applyNativeCornerCorrection`（含炸弹 3px 入口条与垂直方向平滑滑入下一格道）；
    - 未对齐原版 `22px` 交互探针与 `NativeMapElementPushPulseMS` / `NativeMapElementPushThreshold` 推箱接触蓄力节奏；
    - 自己刚放下的泡泡的“离开前可自由穿过、离开后变为实心”判定需严格对齐原版 `bomb.go` / `movement.go`。
- **改造方案**：
  - 逐行对照 `server/internal/game/battleengine/movement.go` 将 `resolveNativeMovementDisplacement`、`nativeMovementDistanceToCenter`、`applyNativeCornerCorrection` 和炸弹可穿越判定 1:1 移植到 `Rule1BattleSimulation.cs`，并在 `CoreTests` 中补齐与原版 `movement_probe_test.go` / `native_slide_contact_test.go` 一致的像素级单测。

### P0-3：原版键盘/触控输入手感（4 方向后按优先栈 + 零吞键响应）
- **现状定位**：
  - `client/Assets/Scripts/Unity/QqtangGameApp.cs:458-465` 的 `ReadMoveInput()` 使用固定 `if (W) ... else if (S) ... else if (A) ... else if (D)` 优先级。按住 `W` 往上走的同时按 `D` 拐弯时，`W` 永远压过 `D`，必须完全松开 `W` 才能右转——与原版 QQ 堂“后按方向立即接管、松开后无缝回退前一个方向”的丝滑拐弯完全不同。
  - 放泡键 `Space/J` 仅在单帧 `GetKeyDown` 消费，若恰好在半步或冷却边界容易丢键。
- **改造方案**：
  - 维护 4 方向按键按下栈（`List<BattleDirection>`）：按下入栈顶，松开移除，始终取栈顶方向作为输入（WASD 与方向键共享同一栈，触控摇杆复用同一方向通道），与原版急停/秒拐弯手感完全一致。
  - 放泡/道具按键保留极短原版友好触发窗口（确保按住连放与快速点按不丢帧，同时严格遵守原版 `BombCapacity` 与同格禁叠放规则）。

### P0-4：后台窗口保活、固定时钟步进与尾包防护（双开本地联机无假延迟）
- **现状定位**：
  - `client/Assets/Scripts/Unity/QqtangGameApp.cs:78` 未设置 `Application.runInBackground = true` 与 `Application.targetFrameRate = 60`。单机双开两个窗口对比测试时，失焦窗口会被 Unity 降帧挂起，造成严重的假延迟与断包。
  - `QqtangGameApp.cs:382`：`_simAccumulatorMs += Time.deltaTime * 1000f;` 未对 `Time.deltaTime` 钳制。
  - 对局结束后仍有尾包发往 `0x0083`，触发服务端日志 `room_fast_packet_rejected`。
- **改造方案**：
  - `QqtangGameApp.Awake()` 强制开启 `Application.runInBackground = true; Application.targetFrameRate = 60;`。
  - `StepBattleFrame()` 对 `Time.deltaTime` 钳制上限（如 `0.1f`），单帧合并所有子步的 `OutgoingPeerEvents` 一次性发送，并在 `FlushOutgoingBattleEvents()` 入口校验 `_store.InBattle && _sim != null && !_sim.IsFinished`。

### P0-5：UDP 丢包容错 + 动态本机 IP + 关键事件双通道
- **现状定位**：
  - `QqtangSessionClient.cs:808-820` 每次仅发 1 条 `GameplayBatchEntry`，无历史冗余窗口；一旦 UDP 丢掉停步/转向包，对手位置会漂移到下次心跳。
  - `QqtangSessionClient.cs:128` 广播 UDP Presence 硬编码 `127.0.0.1`（跨机联机失效）。
- **改造方案**：
  - 利用原版 `GameplayBatch.Entries` 多条打包格式附带最近 **2~3 条**轻量动作冗余（接收端按 `Package.Time / Message.Sequence` 幂等去重）。
  - `SendUdpPresenceAsync` 改用 TCP 连接本地 IPv4 地址（兼容本机 `127.0.0.1` 与局域网跨机）。
  - 放泡（`0x0FA3`）、引爆（`0x0FA5`）、被炸（`0x0FA6`）、营救/击杀、道具/抢包子事件确保 UDP + TCP fast-packet 立即双达且幂等。

### P0-6：远端泡泡时钟偏差对齐 & 战斗期零 GC
- **现状定位**：
  - `Rule1BattleSimulation.cs:2619`：`ExplodeAtMs = Math.Max(ElapsedMs, placed.ClientTime) + BombFuseMs + 1;` 在双端收到 `GameBeginNotify` 存在 30~150ms 时刻差时会产生倒计时错拍。
  - `BattleHudAndSettlementView.cs` 每帧拼接 HUD 字符串造成 GC 微卡顿；`RoomPanelView.Refresh()` 每次 `StateVersion` 变化全量销毁重建控件。
- **改造方案**：
  - 估算远端时钟偏置（EMA）对齐远端泡泡倒计时与引爆表现，并给超时未收到 `NotifyBombExplode` 的远端泡泡做兜底清理。
  - 战斗 HUD 改为脏检查按需更新文本，房间 8 座位改用固定对象池。

### 阶段一实施状态（Claude Code，2026-11-30）
全部以 `server/internal/game/battleengine/*.go` 为唯一基准逐行移植（零改 `server/`），`CoreTests` 新增 12 项像素级对照（期望值直接取自服务端 Go 测试）。

| 项 | 状态 | 关键实现 |
|---|---|---|
| P0-1 远端同步 | ✅ | 发送端：`FUN_005f3695` 生产者——起停/变向/变速即新 `Sequence`，碰撞路径（`FUN_005cf9b8` 25ms 走廊投影 End/Corner）一变立即发送，否则**原版 150ms 心跳**（非自定义 20~30Hz）；样本按步起点时刻发布。接收端：`nativeHumanPathPosition` 路径回放 + `int16(seq-last)<0` / `TimeMS` 乱序丢弃 + 渲染层纠偏淡出（>40px 视为传送直接对齐）。被炸时发送原版强制（bit5）朝下检查点。 |
| P0-2 本地移动 | ✅ | `Rule1BattleSimulation.NativeMovement.cs`：`FUN_005cfc10` 整步终点/格中心截断/6px 滑角、源格 `direction|0x80` 出口、泡泡 3px 入口条逐像素扫描、`FUN_005b7999` 角点顺序、500~600ms 过泡蓄力仅由放泡激活、22px 接触探针 + `CMapElem` 推箱计数（7×2 点≈350ms）、踢泡 8 格回溯落点 + 400ms 飞行。**修正 GridAttr 位序**（Right=8/Up=4/Left=2/Down=1，出口查反方向）。 |
| P0-3 输入 | ✅ | WASD/方向键共享“后按优先”栈；放泡按下锁存到下一个模拟步消费，永不吞键。 |
| P0-4 时钟/后台 | ✅ | `runInBackground`、`targetFrameRate=60`；战斗场景时钟锚定 GAME_BEGIN 到达（Stopwatch），每帧最多追 8 个 25ms 步；每帧合并为 1 个 QQTPPP 包；GAME_OVER 后关闭战斗流量，裁判发出结算即停止模拟。 |
| P0-5 UDP | ✅ | 含非移动事件的包在后续 2 个数据报中原样（同 Index/Sequence）冗余；接收端 `PeerMessageDeduplicator` 按发送者滑窗去重；Presence/UDP_OK 通告 TCP 实际本机 IPv4。注意：服务端**不**向对端转发 TCP 0x0083/0x0065（仅记账），对端唯一投递通道是 UDP Type-2。 |
| P0-6 泡泡/GC | ✅（HUD 待 UI 侧） | 只有裁判引爆并发 0x0FA4（原版仲裁拓扑），非裁判丢包时宽限 1000ms 静默兜底；远端泡泡按 ClientTime 共享时钟计时（钳在 [now, now+3001]）；原版爆炸范围（遇已登记泡泡即止、保存的连锁关系、可破坏端点计入）；墙体 500ms 销毁倒计时期间仍阻挡；**爆炸只在瞬间命中**（火焰余焰不再困人）；营救/击杀为 41px 且仅跨格触发；拾取仅在跨入格时触发；`PLAYER_USE_BOMB` 威力=射程+1、BombID=外观 0xF20C7FFF。战场名牌零 GC。 |

**给 UI 侧（Gemini）的只读遥测字段**：`QqtangSessionClient.LastHelloRttMs`（大厅/战斗 HELLO 往返 ms，-1 表示未测）、`Rule1BattleSimulation.TryGetPeerClockLeadMs(playerId, out float)`（对端场景时钟领先量 EMA，含单程延迟）、`BattleCell.IsRetiring`/`RetireAtMs`（墙体销毁倒计时）、`BattleActor.VisualOffsetX/Y`（远端渲染纠偏量）。

**仍待处理**：`BattleHudAndSettlementView.UpdateHud` 每帧字符串拼接（UI 目录，归 Gemini）——建议按秒数/状态值脏检查后再写 `Text.text`；`RoomPanelView` 座位对象池同理。

### 客户端复查与修复（Claude Code，2026-12-05）
对照 `server/internal/game/battleengine`、`match/*.go`、`probe/*dispatch*.go` 逐条核实后修正；`server/` 零改动。`CoreTests` 现为单测 35 项（本轮新增 11 项，期望值均取自服务端实现）+ 真服端到端 14 项（新增 UDP 尾包补发、击杀仲裁两项）。

**A. 战斗引擎（已修）**

| 问题 | 原因 → 现在的行为 |
|---|---|
| 击杀/救援不走仲裁 | 原实现接触即本地生效，且把 `0x0FA8/0x0FAA`（请求）与 `0x0FA9/0x0FAB`（通知）当同一件事处理；Unity 当仲裁者时从不应答请求，原版客户端/服务端虚拟玩家发来的击杀、救援永远没有结果。现在：非仲裁者只发请求（TCP+UDP，坐标是**请求者自己**的位置），状态只在仲裁者的通知到达时改变一次；仲裁者校验（请求者存活、目标被困、队伍关系）后应答，`0x0FA9` 携带死亡掉落（`PlayerKilledMessage`，新协议类型）。击杀/救援计数对所有人一致，重复通知不重复计数/掉落。 |
| 死亡掉落 | `0x0FA9` 的掉落数组原先被丢弃；现按 `installDeathDrops` 落到指定格（替换同格旧物）。仲裁者撒落规则对齐 `death_drop.go`：上限 64、仅空地（无地图物件/泡泡/活人 ±19 占位/已有道具/陷阱场），先前上限 16 且不排除活人脚下。阵亡时清空持有道具、变身、移动状态（`eliminateActorWithDrops`）。 |
| 复活越权 | `0x0FBA` 只能由仲裁者发（服务端 `requireMatchArbitrator`，否则被拒且服务端认为该玩家一直未复活，之后其击杀/救援全部校验失败）。原实现非仲裁者会自己复活并发 `0x0FBA`。现在只有仲裁者给**所有**阵亡者计时并下发，其他客户端（含阵亡者本人）等通知；离场玩家（`BattleActor.Departed`）不复活；仲裁者易主后由新仲裁者重新计时。 |
| 耐久模式（规则 7/8）收发包 | 发送：每次非变身受击 `0x10F4`（LossHP=0）后紧跟同 Time/Pos 的 `0x0FA7`（原版逐层上报），变身受击改发 `0x10F4 IsAvatar=1`（不跟 `0x0FA7`）。接收：真人房间的 Type-2 UDP 是**逐字节原样转发**（`room_peer_udp.go handleLegacyUDPMulticast`，服务端只在 TCP `0x0065` 镜像上记账、不过滤转发内容），所以对端每一层都会收到 `0x10F4 + 0x0FA7`。接收端按 `match/competitive_durability.go` 的账本逐层配对（`ApplyDurabilityHarmReport` / `ApplyDurabilityDeathReport`）：`0x10F4` 扣一层并登记一条待配对上报；`0x0FA7` 先消耗待配对上报，没有 `0x10F4` 预告时（规则 NPC 击杀）自己扣一层；只有扣到 0 的那条 `0x0FA7` 才是死亡；`0x0FA7` 先于它的 `0x10F4` 到达也只算一层；完全相同的记录只生效一次。**原实现收到任何 `0x0FA7` 即判死，真人对局里第一次受击就会在对端“死亡”。** `IsAvatar` 只消耗变身不扣层；`0x1162`（箱子击退观测）不扣层。 |
| 夺宝（规则 5） | 宝石是场景道具 150/151/152（1/2/3 分），随 `GAME_BEGIN.NewItems` 藏在箱子里；携带分 = 1×n150 + 2×n151 + 3×n152，目标 = 每名队员 22 分，达标由**服务端**在仲裁者的 `0x0FAD` 上结算（`match/competitive_treasure.go`）。原实现只累加 `TreasureScore`：阵亡不清零（服务端在 `0x0FA7/0x0FA9` 上清空携带镜像，两边分数从此不一致），携带的宝石也不回到场上（宝石总量恰好等于一队的目标，死一次就再也无法达标）。现在：按宝石种类记数（`BattleActor.TreasureGems`），阵亡时宝石进入死亡掉落列表并在所有客户端清零；掉落的宝石可再次拾取计分。宝石在掉落列表中的**次序未核实**（现排在最前，保证 64 上限不会丢掉目标物）。 |
| UDP 尾包 | 关键事件靠“随后两个数据报重复携带”抗丢包，但本地玩家阵亡后不再产生 `PLAYER_MOVE` 心跳，最后一个关键包（典型是自己的 `0x0FA7`）的重复永远发不出去，丢一个 UDP 包对端就看不到这次死亡。现在无新事件且仍有欠发重复时，按 150 ms 心跳节奏单独补发（`QqtangSessionClient.FlushGameplayRepeatsAsync`，接收端按序号去重）。 |
| 结算 | `GAME_OVER.GameMode` 竞技固定为 0（原先写入规则号，服务端校验不过）；超时不再用自创的“击杀数/存活数”决胜；客户端仲裁者只为状态完整的规则结算：3（抢包子）与 7/8（仅剩一队或到时平局）。规则 4/5/6/13 由服务端在自己的到时点裁决（`ConcludeTimeout`）。 |
| 回合时长 | 竞技场取原版规则对象时钟（规则 4/5 = 180 s，其余 240 s），不再用 `GAME_BEGIN.GameTime`（竞技恒为 240000 的遗留标量）；探险（`Rule1BattleSimulation.IsAdventureMatch`）仍用 `GameTime`。HUD 倒计时随之正确。 |
| 坦克基地 | 删除自创的在线 `0x15B3` 上报（“基地 1000 血、每次 −50”）；服务端只接受 +30/−10/−5 且基地 100 血，原上报全部被拒。 |
| Boss | 非仲裁者不再用本地火焰给竞技 Boss 扣血（与仲裁者的 `0x10F4` 重复，Boss 在非仲裁端半血即死）；Boss 触碰变身玩家改为受击方自报 `0x0FA5 IsAvatar=1`（原先越权发仲裁者专属的 `0x10E0`）；收到 Boss 的 `0x0FA7` 时标记死亡。 |
| 道具使用 | `0x0FAF` 只是请求，由服务端回 `0x0FB0` 后才生效（原先本地立即生效再被通知二次生效）；飞镖/斧头的方向、威力、终点、目标泡泡身份按原版写入 Flag1..4；地图物件格不可使用；救命针不再附带无敌。 |
| 拾取/场地物 | `0x0FAC` 仅表意、`0x0FAD` 才是拾取凭证；先结算道具再结算香蕉皮/胶水；同格可叠放并按放置顺序触发；爆炸清除格内所有场地物（42/43 列入 `0x0FBF`，陷阱 41 由接收端按爆炸十字同步清除）；随机属性（场景 5）下限 0；持有道具上限 255（`BattleActor.MaxHeldActionStack`，**HUD 数量可能超过 9**）。 |
| 状态时序 | 移动状态/变身在“起始时钟 > 到期时刻”的那一步才结束，飞镖/斧头在到达时刻的下一步结算，与 `step.go` 顺序一致。 |
| 杂项 | `QqtangGameApp`、`CoreTests`、`tools/start-local-server.ps1` 里写死的个人目录改为 `$env:QQTANG_ORIG_CLIENT_DIR` → `~/Downloads/...` 探测（移动端/小游戏构建不探测）。 |

**B. 新增只读字段/接口（UI 侧可直接用）**
- `ClientStateStore.RoomChatRevision` / `LobbyChatRevision` / `KinChatRevision`：聊天列表每次变化自增（列表有 120 行上限，**不要用 `Count` 做脏检查**）；`AppendLocalLobbyChat(sender, text)`。
- `Rule1BattleSimulation.IsCarryingBun(playerId)` / `TryGetCarriedBun(playerId, out colour)` / `BunBases` / `LooseBuns`（抢包子原版规则状态）。
- `Rule1BattleSimulation.RoundDurationMs`（现为规则时钟）、`IsAdventureMatch`、`SettlementGameModeCompetitive`、`TimedRespawnDelayMs`、`RespawnProtectionMs`。
- `BattleActor.Departed`（已离场）、`KillCount` / `RescueCount`（现在对所有玩家都准确，可做实时计分板）、`NativeHitPoints`（规则 7/8 四滴血）。
- 夺宝（规则 5）：`BattleActor.TreasureGems[0..2]`（150/151/152 的携带数）、`BattleActor.TreasureScore`（携带分，阵亡清零）、`Rule1BattleSimulation.GetTeamTreasureScore(teamId)` / `GetTeamTreasureTarget(teamId)` / `TreasureTargetPerTeamMember`（=22）。
- `QqtangSessionClient.HasPendingGameplayRepeats` / `FlushGameplayRepeatsAsync(gameId, peers)`（仅 `QqtangGameApp` 调用，UI 无需关心）。

**C. 给 Gemini 的 UI 问题（Claude 未改 `Unity/UI/*`）**
1. `RoomPanelView.cs:396` 房间聊天按 `RoomChat.Count` 脏检查：满 120 行后计数不再变化，新消息不显示；换房后行数相同也不刷新。改用 `RoomChatRevision`（大厅/仙门同理）。
2. `LobbyAndNavView.Refresh()` 每次刷新都 `ClearChildren` 重建房间列表、玩家列表和聊天（GC 与滚动位置重置），建议按修订号/对象池增量更新。
3. 延迟显示取 `LastHelloRttMs`，该值只随 15 s 一次的 HELLO 更新；若要更实时需要新的测量来源（归 Core，需求明确后再加）。
4. `docs/ART_FALLBACK_POLICY.md` 的示例命令仍写着个人目录。
5. 夺宝模式 HUD 没有任何分数显示（`BattleHudAndSettlementView` 只画了包子分与坦克基地血量）。可用 `sim.NativeRule == 5` 时的 `GetTeamTreasureScore(teamId)` / `GetTeamTreasureTarget(teamId)` 画“队伍分/目标”，个人携带用 `local.TreasureScore`。

**D. 已核实但未实现 / 未能核实（不要当作已对齐原版）**
- 规则 13 坦克（基地 100 血、+30/−10/−5、道具 201/203/204、基地被毁后不复活）、规则 6 雕塑、规则 4 摔跤技能：客户端没有完整规则状态，在线只同步通用战斗事件，由服务端到时裁决。规则 5 夺宝的拾取/携带/掉落已对齐服务端镜像，胜负（达标或 180 s 到时）仍完全由服务端裁决，客户端不发 `GAME_OVER`。
- 规则 7/8 的受击模型（火焰直接扣一层 + `DurabilityHitProtectionMs`=1500 ms、不进入被困）、箱子击退伤害的产生方、机关装置：参考代码里没有原版规则对象实现，属近似。
- 定时复活的延迟（3000 ms）、复活保护（2000 ms）、复活点（原出生格）：原版由规则对象决定，参考里没有数值，仅在 Unity 当仲裁者时生效。
- Boss/PVE NPC 的巡逻速度、接触半径、技能间隔，以及离线练习的抢包山/雕塑攻防/机关躲避玩法，均为自拟。
- 引擎遗留：离线 Bot 的步序与踢/推；墙体二次被炸的倒计时细节；`0x0FB3` 推箱请求从未发出；变身结束后保护期有 ≤1 帧的时钟标签偏差。
- 平台：`StreamingAssets` 仍走 `System.IO`（Android/WebGL 不可用）、WebGL 无原生 TCP/UDP，见 [THREE_PLATFORM_ARCHITECTURE.md](THREE_PLATFORM_ARCHITECTURE.md)。
- 传输模型（已核实，写新逻辑前先看）：真人房间里对端**只**通过 Type-2 UDP 收到场景事件，且是原样转发、不经服务端过滤或去重；TCP `0x0065` 镜像与 `0x0083` 可靠副本只用于服务端校验/记账/结算（`room_fast_dispatch.go` 对玩法包记账后即返回，`game_event_dispatch.go` 对 `0x0FA7/0x0FA9/0x0FAD` 等只回 ACK），不会再下发给对端。因此请求类消息（`0x0FA8/0x0FAA/0x0FAC`…）所有对端都会收到，非仲裁者必须忽略；同一事件不会经 TCP 再来一遍。先前文档里“耐久模式 TCP 先到会导致 UDP 转发被丢弃”的说法是误读，已更正。
- 死亡掉落里持有道具的次序：参考实现按道具栏槽位顺序，客户端按固定道具顺序（只影响哪件物品落在哪一格，物品集合与落点集合一致）。
- **尚未做过真机双开对局验证**：以上为单元测试 + 无头构建 + CoreTests 真服端到端（两个协议会话对现编 `server/`：登录/房间/开局、Type-2 转发与尾包补发、自报死亡结算、击杀仲裁 `0x0FA8 → 0x0FA9` 带掉落、探险多关、竞技 Boss）通过；还没有人工双开 Unity 客户端实际对战，手感需真人对照原版确认。
- **2026-12-10 复核（Claude Code）**：以上各项这次都没有动，原因分三类。① 没有权威依据：规则 13 / 6 / 4 的完整状态、规则 7 / 8 的受击模型、定时复活的数值、包子铺触发格，参考实现里都没有原版规则对象，补上就等于自创规则。② 属于手感和同步代码：离线 Bot 步序与踢推、墙体二次被炸的倒计时、`0x0FB3` 推箱请求、变身结束的时钟标签；用户明确要求不改任何手感和同步代码。③ 属于单独的平台工程：`StreamingAssets` 读取方式和 WebGL 传输通道，后者还需要服务端配合，而 `server/` 只读。这一轮做的是商业服和战场外观，见 [COMMERCE_SERVICE.md](COMMERCE_SERVICE.md)；它们只读显示位置，没有改 `Core/Battle`、`Core/Network`、`Core/Protocol`。

**E. 测试工具（CoreTests，写新的联机逻辑时先用它验证）**
- `LiveMatchClient`（`client/CoreTests/Program.cs`）按 `QqtangGameApp` 的帧流程驱动一个真实会话：收 Type-2 包并按序号去重 → 收集仲裁者在收包时产生的应答 → 定步 25 ms → 一个 QQTPPP 数据报（含玩法以外事件时附 `0x0065` 镜像）+ 逐条 `0x0083` 可靠副本。两个实例即可对真服务端写双端场景（见第 7b 段击杀仲裁）。
- 真服段落结束时列出服务端拒收的客户端包（读服务端日志的 `game_event_rejected` / `room_fast_packet_rejected`，输出 `[INFO] The live server refused …`）；目前为 0。击杀仲裁用例断言该段零拒收，并先用一个伪造的非仲裁者 `0x0FA9` 自检扫描器确实能看到拒收。

### P1 附带发现（抢包子 `bun01_8.map` 触发格中心）—— 已处理
- `bun01_8.map` 的 `ObjectiveCells` 为 `[(1, 2), (9, 10)]`，这是 3×3 包子铺元件 `QQTMapElem8009 / 8010` 的**左上角锚点**；其 `GridAttr = (0, 7967, 0, 7967, 7967, 7967, 0, 7967, 0)` 中 `(0,0)` 角是不可通行的实心格，真正可步入的包子铺中心格是 `(anchorRow + 1, anchorCol + 1)` 即 `(2, 3)` 和 `(10, 11)`。
- 现状（2026-12-05 起）：`Rule1BattleSimulation.BunObjective.cs` 的 `ResolveBunTriggerCell` 把锚点解析为 `BunBase.TriggerCell`（锚点可进入就用锚点，否则用 3×3 中心，再否则用 3×3 内第一个可进入格）；拾取/交付判定与 `BattleArena3DView.SyncBunObjective` 的包子标记都用 `TriggerCell`。`CoreTests` 的真实地图浸泡测试逐张检查每张规则 3 地图的两座包子铺都落在可进入且位于锚点 3×3 内的格子上（2026-12-07 加）。
- 仍未核实：原版到底在包子铺哪一格触发拾取/交付。服务端 `competitive_bun.go` 不校验格子，参考代码里也没有原版规则对象，目前取中心格属推断。

### 六项手感与服务端参考实现的逐帧对照（Claude Code，2026-12-18）

用户真机双开对局后反馈“目前感觉一样”（上文 D 段“尚未做过真机双开对局验证”一条就此作废），并要求核对六项：移动速度、拐角滑移、贴泡与穿泡、放泡即时性、对方移动是否平滑、爆炸时机。这一轮没有改任何代码，`server/` 没有改动。

**方法**：把 `server/` 整个复制到临时目录，在副本里加临时测试，让参考引擎（`battleengine`）和服务端模拟原版的发包器（`competitiveAIMovementFrameSamples`）对带固定种子的随机输入逐条写出结果；再用一个 C# 程序（直接编译 `client/Assets/Scripts/Core/**`）把同样的输入喂给客户端，逐条比较。仓库里的 `server/` 始终没动。当天两端程序只在临时目录里；2026-12-19 已收进仓库，成为 `tools/run-parity-diff.ps1`，完整的做法、数据格式和判定规则见下一小节“两端对照工具”。

**结果：全部一致，0 处差异。**

| 对照内容 | 规模 | 对应哪一项 |
|---|---|---|
| 单次移动更新 `FUN_005cfc10`：碰撞、6 px 拐角滑移、格心停靠、泡泡 3 px 入口带、穿泡状态（其中 70,282 例发生拐角滑移，240,000 例场上有泡泡） | 320,000 例 | 拐角滑移、贴着泡泡走 |
| 每次更新走多少像素：速度表 1~10 档、余数累计、减速/滑行/加速状态 | 20,000 例 | 移动速度 |
| 随机整局行走，逐步比较本机位置、被困时刻、泡泡、火焰覆盖格、地图格；步长 20/25/50 ms；离线和联机（本机当仲裁者）两条代码路径各跑一遍。其中放下 1,179 个泡泡，648 次爆炸，310 次连爆 | 600 段 / 92,281 步 | 放泡、爆炸时机、连爆 |
| 箱子被炸后贴着它等，第一时间走进去 | 60 段 | 爆炸时机 |
| 穿泡时间窗：顶住泡泡 400~700 ms 之间逐档按放泡键 | 1,080 段 / 145,656 步 | 穿泡泡 |
| 对方路径上某一时刻的位置 `nativeHumanPathPosition` | 200,000 例 | 对方移动是否平滑 |
| 收包：过期、乱序、重复、时间超前、非法的 `PLAYER_MOVE`，比较“收还是丢”和每一步对方的位置（其中 8,252 个包该丢） | 500 段 / 26,745 包 / 100,000 步 | 对方移动是否平滑 |
| 发包：每一步发不发，以及 `Sequence`、`TimeStamp`、Current/Corner/End、方向字节、速度逐字段 | 600 段 / 22,374 包 | 对方看我是否平滑 |

**对照中顺带确认的行为**
- 穿泡泡：顶住泡泡的时间严格大于 500 ms、小于 600 ms 时成功放下一个泡泡，才能穿过去；正好 500 或 600 ms 不行；泡泡后面是地图边缘或紧挨着另一个泡泡也不行。只顶不放泡永远穿不过去。
- 被炸的箱子在爆炸后 500 ms 的那一步变成可走，等在旁边的角色当步就能走进去，进去时该格已经没有火焰。
- 放泡：按键在最近的一个逻辑步里生效，泡泡放在移动前所在的格子，当帧显示，`0x0FA3` 当帧发出，不等服务器回包。
- 两处只是记法不同，行为等价：参考引擎每格一条火焰记录，客户端每个泡泡臂一条；参考引擎在一步末尾把炸掉的箱子变成空地，客户端在下一步开头做，这中间没有本机的移动、放泡或爆炸计算。

**Unity 层的按键和放泡有没有额外延迟（12-18 读代码核对，结论：没有额外延迟）**
- 方向键：`QqtangGameApp.UpdateMoveKeyStack` 维护“后按优先”的四向键栈，每个渲染帧读一次，栈顶就是这一帧交给 `Step` 的方向；松开栈顶回落到下面仍按着的键。
- 放泡键：按下的那一帧把 `_bombPressPending` 置位，下一次逻辑步把它交给 `Step` 并清掉。所以按键落在没有逻辑步的渲染帧也不会丢；一个逻辑步里连按几下算一下（原版也是每帧采样一次）。
- 逻辑步固定 25 ms（`BattleFixedStepMs`，对应原版 `FUN_005cf9b8` 的 0x19 ms），由开局时启动的单调时钟驱动：每个渲染帧补到当前时刻，一帧最多补 8 步（`MaxBattleStepsPerFrame`）。所以按键到生效最多隔一个逻辑步（25 ms）加一个渲染帧；窗口失焦、卡顿都不会让本机的场景时钟相对别人漂移（`Application.runInBackground = true`）。
- 泡泡在 `Step` 里放下：放在移动之前所在的格子，当步出现在 `Bombs` 里，`0x0FA3` 当帧进发件箱，同一渲染帧末尾随一个 QQTPPP 数据报发出，不等服务器回包。
- 画面：`BattleArena3DView` 在上一步和这一步的位置之间按 `interpAlpha` 插值，所以角色画面比逻辑位置晚一步（最多 25 ms）；两步相差超过 60 px 时直接跳过去（复活、传送）。这一步插值和 60 px 阈值没有原版依据，见下一条。

**对方角色的画面平滑有没有原版依据（结论：逻辑位置有，画面过渡没有）**
- 有依据的：对方的逻辑位置。收到 `PLAYER_MOVE` 后按 Current → Corner → End 的路径和包里的速度逐步走（`nativeHumanPathPosition`），收不收、丢不丢按 `Sequence` 的 16 位有符号差和 `TimeStamp` 判断。这两部分与参考实现逐例一致（下表的“路径位置”“收包”两行）。以前“一卡一卡地瞬移”是因为发出的包 `EndPos == CurrentPos`，接收端没有路径可走；现在发包的每个字段也与参考一致（“发包”一行）。
- 没有依据的：新包把逻辑位置改到别处时，画面怎么从旧位置过渡过去。客户端的做法是保留画面偏移再按指数衰减（`BlendRemoteCorrection` / `DecayVisualOffset`，时间常数 60 ms，偏移超过 40 px 直接跳）。原版这部分是 `005d09d6 / 005d1211` 的视觉队列，参考实现没有实现它，这两个数是自拟的。

**仍然没有原版依据的部分（不要当作已对齐原版）**
- 对方位置被纠正时画面怎么过渡：`RemoteVisualSnapPixels = 40`、`RemoteVisualBlendTimeConstantMs = 60` 是自拟值。参考实现明确没有实现原版的视觉平滑队列（`005d09d6 / 005d1211`）。对方的逻辑位置与参考一致，只有纠正那一小段的过渡是近似。
- 步长与显示：客户端用固定 25 ms 逻辑步加一步插值，画面上的角色位置比逻辑位置晚一步（25 ms）。参考代码的注释说原版按渲染帧推进物理，原版实际的帧间隔没有依据。平均速度不受影响。
- 非仲裁者收不到 `0x0FA4` 时，1000 ms 后自己静默引爆（`RemoteExplosionFallbackGraceMs`）。这是客户端的保险，原版没有对应数值；正常收到包时不起作用（“对局同步的新办法”里没有这一条，泡泡什么时候炸只听裁决的）。非仲裁者看到的爆炸本来就比仲裁者晚一个网络延迟，这是原版的仲裁结构。
- 这次对照证明的是“客户端与服务端参考实现一致”。参考实现与原版程序本身是否一致，这次没有验证，仍以真人对照原版为准。
- 没有纳入这次对照、只有 CoreTests 里照参考测试抄来的用例：被炸瞬间的强制检查点包、远端泡泡 `0x0FA3` 的计时、推箱蓄力、道具与变身、规则 7/8。

### 两端对照工具（`tools/run-parity-diff.ps1`，Claude Code，2026-12-19）

2026-12-22 起它是同步一致性测试的一部分，平时不用单独跑：`tools/run-sync-checks.ps1` 会带上它（见 [SYNC_CONSISTENCY_TEST.md](SYNC_CONSISTENCY_TEST.md)）。

12-18 那一轮用的两端程序当时只在临时目录里。12-19 按用户要求收进仓库，做成一条命令，加上分批、并行和断点续跑，可以跑到 1 亿局。这一小节写清楚它怎么测、数据怎么比、怎么判定、跑出过什么、哪里没有覆盖。交给 Gemini 跑 1 亿局的步骤在 [HANDOFF_GEMINI.md](HANDOFF_GEMINI.md) 第 7 节。

#### 一条命令

```powershell
# 快速检查：1 批，十几秒（另加编译）。每次改 Core/Battle 之后都跑。
powershell -ExecutionPolicy Bypass -File tools/run-parity-diff.ps1

# 大样本：1,667 批 × 每批 60,000 局 = 1 亿局，16 批同时跑。中断后用同一条命令接着跑。
powershell -ExecutionPolicy Bypass -File tools/run-parity-diff.ps1 -Batches 1667 -Scale 100 -Jobs 16
```

| 参数 | 默认 | 含义 |
|---|---|---|
| `-Seed` | 20261218 | 第一批的随机种子，第 i 批用 `Seed + i` |
| `-Batches` | 1 | 批数 |
| `-Scale` | 1 | 每批的随机对局数 = 600 × Scale（发包对局也是 600 × Scale，收包序列 500 × Scale） |
| `-Jobs` | 1 | 同时比几批 |

最后一行是 `RESULT: …`。退出码 0 表示全部一致，1 表示有差异、数据不可用或没有跑完。需要 Go（副本的 `go.mod` 会自动取它要的版本，不用设 `GOTOOLCHAIN`）和 .NET 10 SDK。Windows PowerShell 5.1 和 PowerShell 7 都跑过。不要同时启动两个运行，它们共用一个工作目录。

#### 思路

同一份输入交给两套独立写成的实现，各算各的，再逐条比结果。
- **参考**：`server/internal/game/battleengine`（逆向原版得到的移动、泡泡、爆炸实现），以及 `server/internal/server/probe` 里按原版格式产生 `PLAYER_MOVE` 的发包器 `competitiveAIMovementFrameSamples`。
- **被测**：`client/Assets/Scripts/Core`。比对程序的工程文件直接编译这个目录下的全部 `.cs`，不是拷贝，所以比的就是仓库当前的客户端核心。

输入由参考一侧用固定种子的随机数生成。同一个种子每次生成的输入完全相同，所以任何一条差异都能凭种子重现。比较不设误差范围：坐标是整数像素，时间是整数毫秒，结果拼成一行文本，两边的文本必须逐字相同。

“`server/` 只读”靠“复制一份、只改副本”来满足：脚本把 `server/` 整个复制到 `%TEMP%\qqtang-parity-diff\server`，出题程序只放进副本。脚本开头检查工作目录不在仓库里面，否则直接报错。仓库的 `server/` 不会多出任何文件。

#### 文件

| 文件 | 作用 |
|---|---|
| `tools/run-parity-diff.ps1` | 复制、编译、分批、并行、断点续跑、汇总 |
| `tools/parity-diff/battleengine/zz_parity_dump_test.go` | 参考引擎一侧的出题程序。写成 `battleengine` 包里的测试，这样才能调用包内没有导出的函数 |
| `tools/parity-diff/battleengine/zz_parity_export.go` | 一个小函数 `ParityExpirePassStates`，只给发包对照用（见“参考一侧的一处对齐”） |
| `tools/parity-diff/probe/zz_parity_moves_test.go` | 发包对照的出题程序（`probe` 包里的测试） |
| `tools/parity-diff/harness/ParityHarness.csproj`、`Program.cs` | C# 比对程序 |

#### 脚本做了什么

1. 删掉旧副本，重新复制 `server/`，把两个出题目录里的 `.go` 文件拷进副本的 `internal/game/battleengine` 和 `internal/server/probe`。
2. 在副本里用 `go test -c` 编出 `battleengine.test.exe` 和 `probe.test.exe`，用 `dotnet build -c Release` 编出 `ParityHarness.dll`，都放在 `%TEMP%\qqtang-parity-diff\bin`。
3. 每一批设两个环境变量 `PARITY_SEED`（`-Seed` 加批号）和 `PARITY_SCALE`，在 `bin` 目录里执行：
   ```
   cmd /c "(.\battleengine.test.exe -test.run=TestZZDump -test.timeout=0 & .\probe.test.exe -test.run=TestZZDump -test.timeout=0) | dotnet ParityHarness.dll"
   ```
   两个出题程序先后把“输入 + 参考结果”写到标准输出，经管道直接进比对程序。数据不落盘：`-Scale 1` 的一批是 58 MB 文本，`-Scale 100` 的一批约 1.2 GB，1 亿局合计约 2 TB。
4. 比对程序退出码是 0 时，把这一批的报告存成一条记录 `local-runtime\parity-diff\<指纹>\scale-<Scale>\<种子>.txt`（先写成 `.tmp` 再改名，所以存在的记录一定是写完的）。不是 0 时打印这一批的报告和一行 `FAILED: batch with seed …`，整个运行停下，脚本退出码 1。
5. `-Jobs N` 时脚本把自己再启动 N 份当工人，第 k 个工人做批号除以 N 余 k 的那些批。主进程最多每分钟打印一行进度 `[时间] x of y batches identical`。任何一个工人失败，其余工人和它们启动的程序都会被停掉（只停这次运行自己启动的、位于 `bin` 目录里的程序）。
6. 全部批次都有记录以后，把每批报告里的计数相加，打印 `RESULT: all N batches identical (seeds a..b, scale s)` 和汇总表，退出码 0。

**断点续跑**：`<指纹>` 是三个程序文件各自 SHA-256 的前 8 位。这三个程序的源码（客户端核心、参考引擎和它依赖的包、对照工具）任何一处变了，指纹就变，旧记录自动不算数。指纹不变时，用同样的 `-Seed` 和 `-Scale` 再跑，已经有记录的批直接跳过（`-Batches` 可以改大，`-Jobs` 可以改）。启动时会先删掉没有写完的记录。记录放在仓库的 `local-runtime/` 下（Git 忽略），不放临时目录：最初放在 `%TEMP%`，2026-12-21 这台电脑意外关机再启动以后，`%TEMP%` 被清空，记录全部丢失。2026-12-22 改过来以后，把整个临时工作目录删掉再跑，已经比完的批仍然被认出并跳过。比对程序的工程文件特意关掉了构建时对 Git 的查询（`EnableSourceControlManagerQueries=false`）。默认设置下 .NET SDK 会把当前提交号写进两处：版本号字符串，以及调试文件（`.pdb`）里的源码链接信息；DLL 里记着调试文件的标识，所以每提交一次 DLL 就变一次，指纹跟着变，长时间的运行从头再来。只关版本号那一处不够（12-19 起初只关了这一处，提交前在一个临时仓库里核对才发现）：同样的源码只换一个提交，DLL 的哈希就不同；把查询整个关掉以后，换提交哈希不变。

#### 数据格式

出题程序每行一条，比对程序按行首字母分派。`|` 左边是输入，右边是参考结果。

```
G 宽 高 <格>...          地图。格：o 空地，s 实心墙，b/c/d 还要炸 1/2/3 次的箱子；可以带 :格属性[:出口属性]（十六进制）
B n (行 列)*n            单次移动用的泡泡布置
M x y 方向 距离 时钟 <穿泡状态 8 项> | x y 是否移动 <穿泡状态 8 项>
P 包时间 当前x 当前y 拐点x 拐点y 终点x 终点y 方向 速度档 是否移动 查询时刻 | x y
D 速度档 状态 间隔毫秒 余数 | 像素数 新余数
K <名字>                 后面的整局属于哪一组（random walks 或 scripted walks）
S 步长 速度档 泡泡数 威力 起点行 起点列 另一角色行 另一角色列      一局开始
T 方向 是否按放泡键 <快照>                                        一步
R 步长 远端行 远端列                                              一段收包序列开始
m 序号 时间 当前x 当前y 拐点x 拐点y 终点x 终点y 方向 速度档 是否移动 是否强制 | 结果（0 丢弃，1 接收，2 非法）
t x y                                                             这一步之后对方角色的位置
V 步长 速度档 泡泡数 威力 起点行 起点列 另一角色行 另一角色列      一段发包对局开始
t 方向 是否按放泡键 n [序号 时间 当前x 当前y 拐点x 拐点y 终点x 终点y 走向字节 速度]*n      这一步发出的 n 个包
X                        下一步在参考一侧做过“穿泡到期”对齐（只用来计数）
E                        一局（或一段）结束
# …                      给人看的备注，比对程序跳过
PASS                     一个出题程序正常结束（Go 测试框架打印的）
```

- 方向用字母 U/R/D/L/N 传，因为两边的枚举数值不同（Go：上 1、右 2、下 3、左 4；C#：右 1、上 2、左 3、下 4）。
- 穿泡状态 8 项：有没有“顶泡”记录、顶的是哪一格（行、列）、开始顶的时刻、最近一次顶的时刻、是否正在穿泡、穿泡开始的时刻、穿泡时长。
- 快照：每个角色一段 `x,y,状态;`，然后是 `b.<格>…`（有泡泡的格，格 = 行 × 宽 + 列，从小到大）、`;f.<格>…`（有火焰的格）、`;g<每格一个字母>`（字母和 G 行相同）。

#### 一批比什么、怎么比

报告里一共 11 组。前三组和脚本对局每批数量固定，随机对局、收包、发包随 `-Scale` 增长。

**第 1 组：单次移动更新（M，每批 320,000 例）。对应拐角滑移、贴着泡泡走。**
- 参考：`ResolveNativeMovementProbe`（`FUN_005cfc10` 的一次更新）。客户端：`ProbeResolveNativeDisplacement`。
- 输入：2,000 张随机地图（5~9 × 5~9 格；每 3 张里有 1 张带随机的原生格属性：35% 的格带随机的 4 位通行位和 4 位火焰位，其中三成再带出口属性）× 4 组泡泡布置（第 1 组没有泡泡，其余每组 1~3 个）× 40 次。每一次：位置取某一格的中心加随机偏移（一半在 ±8 px 以内，围绕 6 px 的拐角阈值；一半在 ±20 px 以内），有泡泡时 60% 的位置取在泡泡所在格和它周围一圈；方向随机；距离 1~45 px（六成在 1~13 px；故意包含超过单次 40 px 上限的）；时钟 3,000~203,000 ms；穿泡状态随机（一半带顶泡记录，三成正在穿泡）。
- 比较：结果坐标、是否移动、8 项穿泡状态。

**第 2 组：对方路径上某一时刻的位置（P，每批 200,000 例）。对应对方移动是否平滑。**
- 参考：`nativeHumanPathPosition`。客户端：`Rule1BattleSimulation.NativeHumanPathPosition`。
- 输入：65% 是沿坐标轴的路径（一半是直线，长 0~199 px；一半带拐点：拐点在前方 -15~64 px，负数表示心跳包发出时已经过了拐点，横向偏 ±20 px，拐弯后再走 0~159 px），35% 是任意三个点；速度档 0~10，九成在移动；查询时刻是包时间之后 0~1,499 ms，其中 5% 取在包时间之前 0~49 ms。
- 比较：坐标。

**第 3 组：每次更新走多少像素（D，每批 20,000 例）。对应移动速度。**
- 参考：`consumeNativeMovementDistance`。客户端：私有方法 `ConsumeNativeMovementDistance`（比对程序用反射调用；这个方法改名时比对程序会直接报错，不会悄悄跳过）。
- 输入：速度档 1~10，状态（七成正常，三成在 正常 / 减速 / 强制滑行 / 加速 里随机），余数 0~999，间隔 1~300 ms。
- 比较：走的像素数和新的余数。

**第 4、5 组：随机对局，离线和联机两条代码路径（S，每批各 600 × Scale 局）。对应放泡、爆炸时机、连爆、箱子打开、被困。**

“1 亿局”里的一局指的就是这个：
- 地图：5~9 × 5~9 格，随机生成。一半的局只有空地（62%）和实心墙（38%）；另一半是空地 62%、实心墙 18%、箱子 20%。箱子里六成炸 1 次就开，三成要炸 2 次，一成要炸 3 次（真实地图的元件表里有 5 种要炸 2~3 次的元件）。
- 角色：1 号是被操作的角色，随机出生在一块空地上；2 号站在另一块空地上不动。1 号的速度档 1~10、泡泡数 1~4、威力 1~4 都是随机的。
- 步长：20、25、50 ms 里随机取一种（客户端实际用的是 25 ms）。
- 操作：开局随机朝一个方向走。每一步有 7% 的机会换一个随机方向，没换的话有 3% 的机会松开方向键；每一步有 4% 的机会按放泡键。
- 长度：150~399 步，或者到有角色被困为止。实测平均约 154 步，约合 5 秒游戏时间；约八成的局以 1 号被泡泡困住结束。
- 参考：`Engine.Step`。客户端：`Rule1BattleSimulation.Step`。每一步之后两边各出一份快照，逐字比较。一局里只要有一步不同，这一局就算不一致；报告给出第一处不同是第几步、哪个部位（本机状态 / 本机位置 / 另一个角色 / 泡泡 / 火焰 / 地图格）。
- 客户端每一局跑两遍：离线路径（`IsOfflineSoloMode = true`）和联机路径（本机是仲裁者）。联机时 2 号算远端真人，它有没有被炸由它自己的客户端上报，所以联机这一遍不比 2 号那一段。

它不是一场完整的比赛：没有 8 个人、没有道具、没有 4 分钟。它是把“走、拐、顶泡、放泡、爆炸、炸箱子、被困”这些基本动作用大量随机组合反复比。

**第 6、7 组：脚本对局，离线和联机（每批各 1,260 局，每批都一样，不随种子变）。玩家能直接感觉到的几个时刻。** 每局 7 秒游戏时间；步长 20 / 25 / 50 ms × 速度档 1~10：
- A1、A2（60 局）：放泡炸箱子，绕过去贴着箱子等，箱子一开就走进去（从左边、从上边两个方向）。
- B1~B4（120 局）：放泡后跑到墙边再回来一直顶自己的泡泡；放泡后先在泡泡上站 10 步，再离开、回来顶；放泡后走出 60 px 立刻折返（在半格处掉头）；并排放两个泡泡，再从旁边顶（连爆）。
- P1~P3（1,080 局）：穿泡时间窗。顶住泡泡，在正好顶了 400~700 ms 的那一步按放泡键，逐档扫过去（步长 20 ms 有 16 档，25 ms 有 13 档，50 ms 有 7 档）；三种地形：泡泡后面是通路、泡泡贴着地图边、泡泡后面紧挨着第二个泡泡。

**第 8、9 组：收包（R，每批 500 × Scale 段，每段 200 步）。对应对方移动是否平滑。**
- 参考：`Runtime.ReconcileHumanMovementPath` 加 `Engine.Step`。客户端：`ReconcileRemoteMovementPath` 加 `Step`。
- 输入：10 × 10 的空地图。每一步有 22% 的机会来一个 `PLAYER_MOVE`，来了之后还有 22% 的机会再来一个。包的内容：序号（四成的包会加 1；每 4 段里有 1 段从 65,520 附近开始，会跨过 16 位回绕），时间是当前时钟之前 0~119 ms，起点是上一个被接收的包的终点，方向随机，速度档 1~10，85% 在移动，四成带拐点。然后按概率把它做成有问题的包：8% 序号更旧，4% 序号加 40,000（16 位有符号差是负数），5% 时间和上一个包相同（其中六成标成强制包），4% 和上一个包完全相同（QQTPPP 尾部重发），4% 时间超前 1~200 ms，1% 速度档非法，1% 终点在地图外，1% 在移动却没有方向，3% 标成强制包。
- 比较两项：每个包是收还是丢；每一步之后对方角色的坐标。

**第 10 组：发包（V，每批 600 × Scale 段）。对应对方看我是否平滑。**
- 参考：`competitiveAIMovementFrameSamples`，服务端给机器人产生原版格式 `PLAYER_MOVE` 的发包器（照原版发包函数 `FUN_005f3695` 建的模型）。客户端：每一步之后 `OutgoingPeerEvents` 里的 `PlayerMove`。
- 输入：走法和随机对局相同；地图是 68% 空地，其余是实心墙，每两段里有一段把一部分墙换成炸 1 次就开的箱子。
- 比较：这一步发了几个包，以及每个包的 10 个字段：`Sequence`、`TimeStamp`、Current X/Y、Corner X/Y、End X/Y、走向字节、速度。
- 角色被炸的那一步不比：参考一侧这个包走的是另一条代码路径（`competitiveAIHitMovementSample`），出题程序在这一步写 `-1`。

**第 11 组：箱子在另一个玩家的客户端上是不是同时开（2026-12-22 加）。**
- 只比有箱子的对局：随机对局约一半，加脚本对局 60 局。联机那一遍里再开一个客户端当 2 号玩家，每一步把仲裁端发出的场景消息原样交给它，没有网络延迟。
- 比较：每一步之后，2 号客户端的地图上哪些格还挡着，和参考引擎是否相同。要炸多次的箱子只比开没开，因为没炸开之前仲裁端不会告诉别人它挨了几下。
- 报告里的计数 `boxes hit again during their countdown` 是箱子在倒计时里又被炸到的次数。它可以是 0，不作为数据可用的条件。

#### 两边时钟怎么对上

客户端的 `Step` 先把时钟加上步长，再按新时钟处理；参考引擎按当前时钟处理，处理完再加步长。两边都从 3,000 ms（原版的开局时钟）起步，所以同一步的输入对应同一个逻辑时刻。快照里不含时钟本身。

#### 两处只是记法不同，比对时归一（行为等价，不算差异）

1. **火焰**：参考引擎每格一条火焰记录，客户端每个泡泡的每条臂一条。比对程序比的是“有火焰的格的集合”。
2. **箱子什么时候算空地**：参考引擎在一步的末尾（时钟前进之后）把到期的箱子变成空地；客户端在下一步的开头做，在这之前这一步没有任何移动、放泡、爆炸的计算。所以客户端的一格只要“下一步一开头就到期”，比对程序就把它当成空地。12-18 第一次比的时候还没有这一条，600 局里有 38 局不一致，全部是“地图格”这一项，全部差在这一步，角色位置没有一处不同；加上这一条之后是 600/600。

#### 参考一侧的一处对齐（发包）

大样本（种子 5004，`-Scale 4`）查到一段发包不同：某一步客户端发了一个包，参考没有发，下一步才发。原因在参考的发包器，不在客户端：
- 原版一帧的顺序是先让到期的穿泡状态失效（`FUN_005d3422`），再移动和发包。参考引擎的 `Step` 第一件事也是这个（`step.go` 里的 `expireNativePassState`），客户端的 `Step` 也一样（`ExpireNativePassState` 在 `CaptureLocalStepOrigin` 之前）。
- 但是服务端的发包器在 `Step` 之外工作：它拿 `Step` 之前的引擎快照去推算路径（`before.ProjectNativeMovement`）。在穿泡刚好到期的那一帧，这份快照里穿泡还“有效”，推出来的路径和上一帧一样，于是这一帧不发包，晚一帧才发。
- 处理：不改客户端（它的顺序和原版一致），也不改 `server/`。出题程序在调用发包器之前，先在那份快照上执行一次到期处理（`ParityExpirePassStates`，是加在副本里的导出函数），并写一行 `X`。报告里的 `packet steps aligned for pass expiry` 就是这种步数，量级是每 100 万段发包对局约 1,600 步。对齐之后两边每一步都相同。
- 按代码推断，真实对局里服务端机器人在这一帧的 `PLAYER_MOVE` 会比原版客户端晚一帧。这是服务端机器人的事，和本客户端无关，没有实测过。

#### 怎么判定

比对程序对每一组打印一行 `MATCH <组名>: n/N identical` 或 `MISMATCH …`。不一致时附最多 5 个样例：输入、参考结果、客户端结果，对局还给出是第几局、第几步、哪个部位。然后是一行覆盖计数 `covered: …`。

退出码：
- 0：全部一致。
- 1：有任何一例不同。
- 2：这一批不可用。下面任何一条成立就是：两个出题程序没有都正常结束（`PASS` 必须正好 2 行）；11 组没有全部出现；任何一个覆盖计数是 0；重放中途出错（数据在一行中间断了，或者客户端核心抛了异常，报告里有异常全文）。数据断了重跑就好；重跑还在同一个种子出错，就是客户端核心真的抛了异常，要当成问题查。

覆盖计数是为了保证“比过了”不是一句空话，每一批都必须大于 0：拐角滑移、被挡住、旁边有泡泡的移动、放下的泡泡、爆炸、连爆、箱子打开、箱子被炸但没开、走进有泡泡的格、以被困结束的局、接收的包、丢弃的包、发出的包、随机局数、随机局的步数。

#### 工具自检：故意改错，看它报不报

在客户端核心的临时副本里一次只改一处（仓库没有动），用默认种子、`-Scale 1` 的同一份数据去比（随机对局和脚本对局的数字是离线、联机两遍各自的数量，两遍相同）：

| 故意改的地方 | 结果（不一致的数量） |
|---|---|
| 不改 | 全部一致，退出码 0 |
| 泡泡入口带 3 px 改成 4 px | 单次移动 1,000 例、随机对局 7 局、发包 10 段 |
| 速度表第 5 档 180 改成 184 px/s | 路径位置 5,954 例、每次像素数 1,588 例、随机对局 56 局、脚本对局 126 局、对方位置 426 段、发包 65 段 |
| 泡泡引信 3,000 改成 3,025 ms | 随机对局 365 局、脚本对局 990 局、发包 7 段 |
| 箱子消失时间 500 改成 525 ms | 随机对局 32 局、脚本对局 60 局、发包 1 段 |
| 心跳包间隔 150 改成 175 ms | 发包 600 段全部 |
| 收包的序号判断去掉 16 位回绕 | “收还是丢”440 段、对方位置 440 段 |
| 穿泡时间窗下限 500 改成 480 ms | 随机对局 1 局、脚本对局 30 局、发包 1 段 |
| 要炸多次的箱子改成炸一次就开 | 随机对局 123 局 |
| 把数据里一个参考结果改掉 1 px | 单次移动 1 例，退出码 1 |
| 数据在一行中间被截断 | 退出码 2（不可用） |
| 去掉 `PASS` 行 | 退出码 2（不可用） |
| 其他玩家的客户端不理会第二次爆炸（撤掉 12-22 的收包改动） | 种子 5003、`-Scale 10` 时第 11 组报出 1 局；CoreTests 用例也会失败 |
| 撤掉下面那处箱子修复 | **这一份数据报不出来**（600 局里没有碰到这种情况）。`-Scale 4`、种子 5009 报出 1 局；CoreTests 的新用例也会失败 |

最后一行说明：少见的情况要靠大样本才碰得到。箱子在倒计时里再被炸一次，大约每一两万局才出现一次。

#### 大样本查出的一个真问题（已修）

**现象**：`-Scale 4` 的 16 批里，种子 5004 和 5005 各有 1 局“地图格”不一致：同一个箱子，参考引擎里还是箱子，客户端已经是空地。

**原因**：箱子被炸到后要过 500 ms 才变成空地（原版 `CMapElem` 的状态 2 倒计时）。参考引擎的 `beginMapRetirement`（`native_scene_lifecycle.go`）对已经在倒计时的箱子取“原来的到期时刻”和“这次被炸的时刻 + 500 ms”里较晚的一个，也就是说倒计时里再被炸一次，500 ms 从这一次重新算，而且不再产生第二个“被摧毁”事件。客户端原来直接跳过已经在倒计时的箱子（`MarkBlastCell` 里的 `!tile.IsRetiring`），所以箱子在第一次被炸的 500 ms 后就开了，最多早 500 ms。

**修复**（`Rule1BattleSimulation.cs`）：`MarkBlastCell` 不再跳过倒计时中的箱子；`BreakWall` 遇到倒计时中的箱子时把到期时刻推到 `max(原到期时刻, 现在 + 500 ms)` 并返回 `false`，这样它不会第二次进 `0x0FA4` 的 `MapElems`。非仲裁端收包的路径 12-19 没有改，12-22 补上，见下面“其他玩家的客户端”。

**测试**：`NativeParityTests.TestWallRehitRestartsCountdown`——两个泡泡在箱子两边先后爆炸，同时跑仲裁端和另一个玩家的客户端，比较箱子在两边各是什么时候开的。三种情况：相隔 200 ms，两边都是第一次之后 700 ms 开；再加 50 ms 网络延迟，是 700 和 750 ms；第二次爆炸时仲裁端的箱子刚好已经开了、另一端因为延迟还没开，是 500 和 550 ms（不能重新数）。`MapElems` 里箱子只出现一次。CoreTests 仍是 41 项。

**玩家能感觉到什么**：只在一个箱子 500 ms 内被两次爆炸炸到时有区别（两个泡泡不同时爆、火焰都能到这个箱子）。改之前箱子比原版早开最多 0.5 秒。

**其他玩家的客户端（2026-12-22 补上）**：箱子什么时候消失是每个客户端自己数的，仲裁端只在箱子第一次被炸时把它列进 `0x0FA4` 的 `MapElems`。12-19 只改了仲裁端，结果碰到这种情况时仲裁端的箱子比别人晚开最多 0.5 秒，而改之前各端是一致的。12-22 用户决定一起改：
- 发包不变。爆炸包里本来就带着每个泡泡的火焰范围，范围包含它炸到的箱子那一格。收包的一端看到火焰又盖住一个正在倒计时的箱子，就从这次爆炸重新数 500 ms（`RestartMapRetirement`，仲裁端自己也走它）。
- 每格多记一个 `RetireHitMs`：倒计时是从仲裁端时钟的哪一刻数起的。第二次爆炸和它相差满 500 ms 时，仲裁端的箱子已经开了，这次爆炸不算又炸到；没有这个判断，第一个通知来得晚的客户端会让箱子多挡 0.5 秒。
- 同一个爆炸包的重复副本在进模拟之前已经按消息序号去掉（`PeerMessageDeduplicator`），不会多数一遍。
- 画面上，正在变淡的箱子第二次被炸时会重新变实，再淡出一次。它这时确实还挡路，所以是对的。
- 服务端给机器人用的镜像仍然在第一次之后 500 ms 开（`server/` 只读，改不了）。
- 验证：种子 5000~5015、`-Scale 10`，9.6 万局里箱子在倒计时里又被炸到 22 次，两边每次都同时开。
- 原版到底怎么做，要靠对着原版客户端抓包才能定：两个不连爆的泡泡在 0.5 秒内先后炸同一个箱子，看第二个 `0x0FA4` 的 `MapElems` 里有没有它。

#### 另外核对过的一点：占多格的元件

参考引擎炸到占多格的元件时，会把同一个元件的所有格一起回收；客户端的 `BreakWall` 一次只处理一格。查了本地的元件表 `mapElem.py`：721 种元件里有 186 种占多格，其中可以炸掉的（`LifeTime > 0`）是 0 种。所以这个区别在现有数据上不会出现，没有改代码。以后如果加了“占多格又能炸”的元件，这里要补。

#### 已经跑过的规模（2026-12-19，全部在本机）

| 运行 | 随机对局数（每局离线、联机各比一遍） | 结果 |
|---|---|---|
| 种子 5000~5015，`-Scale 4`，修复之前 | 38,400 | 2 局不一致，查出上面的箱子问题；1 段发包不一致，查出参考发包器的时序 |
| 同上，修复和对齐之后 | 38,400 | 全部一致 |
| 种子 6000~6015、6100~6115、6200~6223、6300~6331，`-Scale 4` | 211,200 | 全部一致 |
| 种子 100000~100063，`-Scale 20` | 768,000（1.19 亿步） | 全部一致 |
| 种子 7000~7007、7100~7107，`-Scale 20` | 192,000 | 全部一致 |
| 种子 20261218~20261233，`-Scale 100`（1 亿局计划的前 16 批） | 960,000（1.48 亿步） | 全部一致 |
| 随机对局里加入要炸 2~3 次的箱子之后，同样这 16 批又跑了两遍 | 960,000 × 2（各 1.48 亿步） | 全部一致 |
| 12-22 加入第 11 组之后，种子 5000~5015，`-Scale 10` | 96,000（1,480 万步），其中有箱子的对局加上脚本对局共 48,942 局还比了另一个玩家的客户端 | 全部一致 |

12-19 修复之后合计约 409 万局、6.3 亿步，没有一处不同。上表前六行是加入“要炸 2~3 次的箱子”之前的工具跑的。最后一遍之后，比对程序的工程文件还改过一行构建设置（见上面“断点续跑”；比较的代码没有变），所以这些运行留下的记录不会被现在的程序认作已完成，1 亿局要从第 1 批跑起。改完以后重跑的是快速检查。

12-19 最后一次的汇总输出，1 亿局跑完时的格式和它一样。12-22 以后会多两行：`boxes standing on the other player's client` 和 `boxes hit again during their countdown`。

```
RESULT: all 16 batches identical (seeds 20261218..20261233, scale 100). Cases compared in total:
             5,120,000  one movement update (collision, corner slide, bubble contact)
             3,200,000  remote path position at a given time
               320,000  pixels walked per update (speed table, remainder, status)
               960,000  random walks: whole steps, offline code path
               960,000  random walks: whole steps, online code path (local player arbitrates)
                20,160  scripted walks: whole steps, offline code path
                20,160  scripted walks: whole steps, online code path (local player arbitrates)
               800,000  remote packets: accepted or dropped (stale, reordered, duplicate)
               800,000  remote player position per step
               960,000  movement packets sent per step (every field)
             1,125,615  corner slides
             2,288,392  blocked moves
             3,840,000  moves next to bubbles
             1,921,323  bubbles placed
             1,087,786  explosions
               487,969  chain explosions
                56,981  blocks opened
               224,611  walls damaged, still standing
               133,076  steps entering a bubble's cell
               795,154  walks ending trapped
            28,246,802  remote packets accepted
            14,689,256  remote packets dropped
            35,182,284  movement packets sent
               960,000  random walks
           148,109,440  random-walk steps
                 1,533  packet steps aligned for pass expiry
```

#### 速度，以及 1 亿局要多久

本机是 16 核 32 线程。跑的时候机器上还开着 Unity 编辑器和别的程序，CPU 一直在 100%。

- 快速检查（1 批，`-Scale 1`）：12~13 秒，另加十几秒编译。
- `-Batches 16 -Scale 100 -Jobs 16`（96 万局）：跑了三次，分别用了 497、523、328 秒（差别来自当时别的程序占了多少 CPU），每秒约 1,800~2,900 局。
- 按这个范围，1,667 批（1 亿局）约 9.5~15 小时。机器完全空闲时的速度没有量过。
- 12-22 加了第 11 组，会比上面慢一些：同一份 `-Scale 4` 的数据，比对程序的处理器时间从 8.9 秒变成约 10 秒（各跑两次）。
- 别的程序占满 CPU 时会慢好几倍：12-22 `-Batches 16 -Scale 10 -Jobs 16`（9.6 万局）用了 290 秒，每秒只有约 330 局。按这个速度 1 亿局要好几天，所以跑之前先关掉占 CPU 的程序。
- 时间主要花在：参考引擎出题、客户端把每一局跑两遍。试过调 `GOMAXPROCS` 和 .NET 的垃圾回收设置，没有提升；`-Jobs` 从 16 加到 24、32，总速度不变（核已经占满）。
- 磁盘上每批只留下一条几 KB 的记录。内存占用没有专门量过；16 个工人同时跑时没有出过内存问题（本机 128 GB）。

#### 报 FAILED 时怎么查

1. 输出里有 `FAILED: batch with seed <种子> (scale <Scale>)`，上面是这一批的报告。看 `MISMATCH` 是哪一组，样例里有输入、参考结果（`go:`）、客户端结果（`c#:`），对局还有第几局、第几步、哪个部位。
2. 单独重现这一批：`powershell -ExecutionPolicy Bypass -File tools/run-parity-diff.ps1 -Seed <种子> -Scale <Scale>`。
3. 到参考代码里找这一步的规则（`step.go` 的阶段顺序、`movement.go`、`bomb.go`、`native_scene_lifecycle.go`、`human_movement.go`），判断是哪一边不对：
   - 客户端和参考的规则不同：改客户端，加一个 CoreTests 用例，再跑快速检查和原来失败的那个种子。
   - 只是两边记法或记账时机不同、行为等价：在比对程序里归一，并在上面“记法不同”一节写明理由。
   - 参考的旁路代码和它自己的引擎不一致（像发包器那一处）：在出题程序里对齐并计数，写明理由。`server/` 不改。
4. 不许为了让数字好看而放宽比较，也不许给客户端加参考里没有的数值。

#### 这套对照没有覆盖的

- 它证明的是“客户端核心与服务端参考实现一致”，不是“与原版程序一致”。参考实现有没有逆向错，只能靠真人对着原版客户端比。
- Unity 这一层不在里面：按键采样、渲染插值、对方位置纠正时的画面过渡（40 px / 60 ms 是自拟值）、非仲裁端 1,000 ms 的静默引爆保险。见上一小节。
- 没有纳入的规则：被炸瞬间的强制检查点包、远端泡泡 `0x0FA3` 的计时、有网络延迟时非仲裁端箱子的倒计时（从收包时刻起算；第 11 组是零延迟；“对局同步的新办法”里从爆炸那一刻起算，由多人对局测试检查）、推箱子、道具和变身（参考引擎的变身到期也在一步的中间处理，可能有和穿泡到期同类的时序问题，没有查）、规则 2~9 的各自玩法。这些目前只有 CoreTests 里照参考测试写的用例。
- 发包对照的地图里没有要炸多次的箱子；随机对局里有。
- 每一局只有一个会动的角色，时长几秒。多人互相影响（互相炸、抢位置）的组合没有随机比过；“对局同步的新办法”里几个人看到的是否一样，由多人对局测试检查（`--judged-soak`）。
- 空投道具没有比。12-22 照参考补齐了，由 CoreTests 的用例检查，见后面“空投道具”一节。

### 房主（仲裁者）卡住时别人会怎样（Claude Code，2026-12-22）

用户的问题：爆炸由房主的客户端算，房主卡了，别人不就跟着卡吗？所有同步应该在服务器上。

**谁决定什么。** 原版协议就是这样分的，`server/` 照着实现。服务器是独立的程序，不在房主电脑上；真人对局里它只把战斗消息原样转发（`room_peer_udp.go handleLegacyUDPMulticast`），不算爆炸。

| 内容 | 谁决定 | 房主卡住时别人会怎样 |
|---|---|---|
| 走路、放泡泡、推箱子、踢泡泡 | 各人自己的客户端，经服务器转发 | 不受影响 |
| 自己有没有被炸到、被困后的倒计时 | 各人自己的客户端 | 不受影响 |
| 泡泡爆炸 | 房主 | 等不到通知就自己引爆，一般晚 1 秒（`RemoteExplosionFallbackGraceMs`，自拟值），模拟里最多 2.3 秒 |
| 捡道具 | 房主 | 走上去捡不到 |
| 碰到被困的人（救人、击杀） | 房主 | 没有反应 |
| 复活、空投道具、冒险模式的怪物、抢包子、规则 3/7/8 的结束 | 房主 | 停住 |

**什么时候换房主**：离开房间或者连接断开，服务器才换人（`session_departure.go broadcastActiveArbitratorChange`）。画面卡死但连接还在，服务器不会换。网络直接断掉、没有正常关闭连接时，要等空闲超时，现在是 5 分钟（配置项 `idle_timeout_ms`）。手机和小游戏切到后台就会停住，所以上三端以后这种情况会比 PC 上常见。

**房主恢复以后还有一个问题（已修）**：房主的时钟落后了几秒，积压的消息却一次全用上，别人刚放的泡泡就按落后的时钟算引信，房主一追上时间，它们就提前爆炸，所有人都看得到。见下一节“顺带查出、已经修好的三个问题”。

**怎么改**：用户 2026-12-22 定了方向，已经做完，默认关闭，见下一节。上面说的都是关着时的情况。

### 对局同步的新办法：服务器只转发，客户端自己算（Claude Code，2026-12-22，代码写完，默认关闭）

**用户定的方向**：先说“放开，服务器来算”，随后改成：服务器只转发消息，不做任何判断；谁死了、其他玩法结果由客户端算；服务器只存战报；事后由客服或 AI 审核有没有开挂；玩家点举报后，服务器取出战报回放，人工审核。方案讲完后用户答“开始改”，所以 `server/` 从这次起可以为这件事改。用户又问过一次“也就是不用改成帧同步对吧”：对，不用，理由见下面“四种方式比较”。

**现在的状态**

| 部分 | 状态 |
|---|---|
| 客户端：裁决、收编号消息、上报结果 | 写完，模拟网络和真服务器联机测试都通过。2026-12-22 把模拟的多人对局从 24 局放大到上万局，又查出并修好 10 个少见的问题，见 [SYNC_CONSISTENCY_TEST.md](SYNC_CONSISTENCY_TEST.md) 第 11 节 |
| 服务器：编号、转发、存战报、按多数入账、收举报 | 写完，**默认关闭**。关着时原来的路不变 |
| 复查工具、看录像 | 写完。看录像的画面还没有人看过 |
| 举报按钮 | 客户端接口有了，按钮归 Gemini |
| Unity 构建 | 通过，`Errors=0 Warnings=0`（2026-12-24，`7000.0.0b2`） |
| 在游戏里玩 | **没做**，交接在 [HANDOFF_GEMINI.md](HANDOFF_GEMINI.md) 第 9 节和第 12 节 |
| 有机器人的房间、冒险模式 | 没做，仍走原来的办法 |

#### 怎么打开

```powershell
powershell -ExecutionPolicy Bypass -File tools/start-local-server.ps1 -JudgedRounds
```

或者在服务器配置里写 `"judged_rounds": { "enabled": true, "record_path": "battle-records" }`。`record_path` 从配置文件所在的目录算起，不写就是 `battle-records`。

用不用新办法，每局开局时决定。要同时满足：竞技模式；至少两个人；全是真人；每个人的客户端登录后都报过同一个规则版本号（`BattleJudge.RulesVersion`）。有一条不满足，整局走原来的办法。原版客户端不会报版本号，所以房间里有它就走原来的办法。日志里 `judged_round_started` 表示用了，`judged_round_not_possible` 表示没用，并写着是因为哪个玩家。

#### 怎么运作

1. 每个客户端照旧只发自己的事：走到哪、放了泡泡、我被炸到了、我碰到了道具或被困的人。
2. 服务器给每条消息编一个号、盖上对局时间，发给房间里所有人（**包括发的人自己**），同时存一份。它不看内容。25 毫秒内没有消息，就发一条空的，告诉大家时间走到哪了。
3. 每个客户端多跑一份“裁决”（`BattleJudge`）。它就是原来房主用的那套代码（`Rule1BattleSimulation`，本地玩家设成一个不在场的编号 `0xFFF0`），按编号一条一条吃进去，算出哪个泡泡炸了、道具归谁、谁被救、谁死、掉什么。大家吃的是同一串消息，算出来就一样。
4. 裁决的结果用到自己的画面上（`JudgedRound`），走原来收房主消息的同一个入口 `ApplyRemoteMessage`。没有房主了，谁卡都只影响他自己。
5. 自己走路、放泡泡、“我有没有被炸到”照旧在自己的客户端立刻算，不等服务器。和手感有关的代码没有动。
6. 每个客户端把裁决的结果报给服务器，超过一半在场的人说的一样就入账（见下面“谁来记账”）。

原来的服务器已经在转发（`room_peer_udp.go handleLegacyUDPMulticast`），缺的是三样：统一的编号、发回给发的人自己、存一份。没有统一编号时，两条差不多同时发出的消息在不同客户端上先后可能不同（比如两个人抢一个道具），各算各的就会对不上。

**代码在哪**

| 文件 | 内容 |
|---|---|
| `server/internal/server/probe/judged_round.go` | 服务器的全部新代码：编号、转发、入账、战报、举报。其他文件只加了一两行入口 |
| `client/Assets/Scripts/Core/Battle/BattleJudge.cs` | 裁决。只收“我自己做了什么”，别人发来的结论一律不认 |
| `client/Assets/Scripts/Core/Battle/JudgedRound.cs` | 客户端这一头：收发、补漏、把裁决用到画面上 |
| `client/Assets/Scripts/Core/Battle/RoundRecord.cs`、`RoundReplay.cs` | 读战报、放录像 |
| `client/Assets/Scripts/Unity/QqtangGameApp.cs` | 接到游戏里，加举报和看录像的入口 |
| `tools/review-round/` | 复查工具 |

**改裁决代码时要记住两条**：
- 会改变结果的改动，必须把 `BattleJudge.RulesVersion` 加 1。版本不同的客户端不会一起判一局，旧战报也要用旧版本看。
- 裁决里只能用整数。各平台的小数算出来可能有细微差别。

#### 消息格式

数字都是高位在前。四个编号只有我们的客户端和服务器互相发，走原来的游戏事件通道（TCP）：

| 编号 | 方向 | 内容 |
|---|---|---|
| `0x7A00` | 客户端 → 服务器，登录后一次 | 规则版本号 u16，0 表示不会判 |
| `0x7A01` | 服务器 → 客户端，`GAME_BEGIN` 之前 | 对局编号 u32，这个玩家的钥匙 8 字节 |
| `0x7A02` | 双向 | 一个数据包，给 UDP 不通的网络用 |
| `0x7A03` | 客户端 → 服务器，举报 | 对局编号 u32，被举报人的玩家编号 u16，对局时间 u32 毫秒 |

对局里的数据包平时走 UDP，每个不超过 1,100 字节，开头两个字节是 `QR`：

| | 依次是 |
|---|---|
| 客户端 → 服务器 | `QR`；种类 u8（1，或 3 = “后面缺了，请重发”）；钥匙 8；连续收到的最后一个编号 u32；自己第一条消息的编号 u32；条数 u8；每条：编号 u16、长度 u16、内容 |
| 服务器 → 客户端 | `QR`；种类 u8（2）；钥匙 8；到哪个时间为止是完整的 u32；第一条的编号 u32；条数 u8；每条：时间 u32、谁发的 u16、编号 u16、长度 u16、内容 |

- **丢包**：客户端每次都带上服务器还没确认的消息；服务器每次都带上 60 毫秒以内的消息。缺了更早的，客户端用种类 3 要，服务器一次最多补 4 个包。所以丢一个包的代价只是等下一个包。
- **节奏**：客户端有新消息马上发，没有就每 33 毫秒发一次；服务器有新消息时最快每 10 毫秒发一次，没有就每 25 毫秒发一次。
- **UDP 不通**：客户端连续 45 个包（约 1.5 秒）没有回音，这一局就改走 TCP。
- **防灌水**：每个玩家先有 16 KB，之后每秒 4 KB，超出的先不收，客户端会重发。

#### 谁来记账

服务器的战绩、奖励、任务本来就靠“房主报上来的结果”记。新办法里没有房主，改成每个客户端都报，内容完全相同的报告超过在场人数的一半才入账。入账走原来那段代码，只是在处理这一条时把其中一个报告人临时当成房主，所以记账规则没有变。

- 3 秒没有声音的人不算在场，不用等他。
- 凑不够一半的报告不入账，存进战报的“有争议”一栏，等人看。
- 两个人打、说法不同时，一条也入不了账，最后由服务器按超时判平局。
- 普通局的结束由服务器按死亡记录判定；规则 3、7、8 由客户端报结束。

#### 战报

一局一个文件：`<record_path>/年-月-日/时分秒-room<房间>-game<对局>.qrr`。4 个人打 50 秒约 16 KB。里面是开局数据、玩家名单、所有编号消息、有争议的报告；格式写在 `judged_round.go save` 的注释里。用同一个规则版本重算，和当时一模一样，所以可以当证据。

- 存战报的动作在一局结束后做，不占对局时间。**服务器在对局中途崩溃，那一局的战报就没有了。**
- **旧战报不会自动删**，要手工删日期文件夹。等有了正式的审核服务，再由它决定留哪些。
- 举报记在 `<record_path>/reports.jsonl`，一行一条：什么时候、哪个战报、谁举报、举报谁、对局的什么时间。只能举报自己刚打完（或正在打）的那一局，同一局对同一个人只记一次。

#### 复查工具

```powershell
dotnet run --project tools/review-round
```

默认看 `local-runtime/battle-records` 里的全部战报；后面可以跟一个战报或文件夹。被举报的排前面，然后是有可疑地方的，每局最后给一条看录像的命令。它查这些：

| 查什么 | 标准 |
|---|---|
| 站在火里没有被炸 | 爆炸前 100 毫秒到后 150 毫秒都在火里，没有护盾、没有变身，又没有报“被炸” |
| 走得太快、瞬移 | 比他当时最快能走的多走了 20 像素（半格）以上 |
| 隔空捡道具、救人、碰人、放泡泡、拿包子 | 离得超过 100 像素（2.5 格） |
| 泡泡威力或个数超过他能有的 | 和裁决里他最近 2 秒的最大值比 |
| 时钟跑到服务器前面 | 超过 250 毫秒 |
| 结果只有他一个人那么报 | 3 个人以上的局才看 |
| 弱提示：断网时没被炸、泡泡过了 1 秒多才传到 | 真卡也会这样，要看是不是总发生在关键时刻 |

- **这只是告诉人该看哪一段录像，不能自动封号。**
- 误报情况：真服务器联机的几十局里，诚实的玩家（包括丢包 20%、没有 UDP、卡住 5 秒的）没有一个被标成可疑，只有弱提示。模拟的对局放大到 1 万局（丢包最多 10%、卡住最多 8 秒）后，大约 4 局会冤枉一个人，都是“站在火里没被炸到”：爆炸传到他那里时，他已经走开了。速度这一条量过 84 局真实联机的战报，诚实玩家最多超 1 像素。
- 漏报情况：模拟一个同时作弊好几种的玩家，6 局每局都被查出来；他隐瞒的被炸查得到约一半（为了少冤枉人，2026-12-22 把“爆炸后还要在火里站多久”从 25 毫秒放宽到 150，量出来的数字在 SYNC_CONSISTENCY_TEST.md 第 11 节）。
- 工具故意不放进客户端里：里面写着查什么。

#### 看录像

```powershell
& ".\local-runtime\build\QqtangDaoistClient.exe" -replay "<战报文件的完整路径>" -replay-from 35
```

复查工具会把整条命令打印出来，直接粘贴运行就行。不用登录，也不用开服务器。空格暂停，←→ 跳 5 秒，↑↓ 调快慢（0.25~8 倍），Esc 出菜单。`-replay-from` 是从第几秒开始看，可以不写。头顶和名单上的 `P<编号>` 对应复查工具里的“画面上的 P<编号>”。只在 PC 上有这个入口。

#### 联机测试查出来的问题（都已修）

第 5 条练习场里就有，其余只在新办法里出现：

1. UDP 不通的玩家改走 TCP 后，服务器的回话说明不了 UDP 好没好，客户端来回切换。改成这一局不再切回。
2. 被淘汰的人还在看，最后一个活着的队友退出，对局不结束，要等到超时。原来的办法照旧，没有改。
3. 对局结果挂在报告人身上，他在结算前的停顿里退出，全房间都等不到结果。**原来的办法里也有这个问题，没有改**，要不要改以后定。
4. 规则 6 里泡泡炸到雕像，服务器因为“报告人不是房主本人”不收。
5. 练习场的机器人走进草丛会停住不动：草丛里放不了泡泡，它却一直想放。另外，草丛或死角的唯一出口上有香蕉皮、胶水时，它不敢踩，也会一直站着。两种都改了（`LocalBattleAiBot.cs`）。后一种很少见，联机测试跑了二十多次才碰到一次，用虚拟时钟模拟 3,000 局出现 7 局，改完 6,000 局没有。
6. 自己刚放下的泡泡，如果旁边正好有泡泡爆炸，会在自己画面上消失 1~2 秒，然后照样爆炸，躲不开。原因是自己的画面比服务器的消息早一点，先把它当成被炸掉的抹掉了。现在还在路上的泡泡不会被抹掉（`ActiveBomb.OnItsWay`）。
7. 2026-12-22 把模拟的多人对局放大到几千局，又查出 10 个少见的问题：空投道具消失、陷阱里憋死的人还困着、卡顿后泡泡先炸、箱子开得晚等。都已修好，逐条写在 [SYNC_CONSISTENCY_TEST.md](SYNC_CONSISTENCY_TEST.md) 第 11 节；还剩下的小差别在它的第 10 节。

#### 怎么测

平时只跑一条命令 `tools/run-sync-checks.ps1`，下面除了 `sync-breakages.py` 它都会跑。单独跑某一项时用：

```powershell
dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --unit-only
```

包含：同一局在 4 个模拟客户端上算出来一样（各种丢包、乱序、卡顿）、乱发假消息的玩家骗不了别人、复查工具能抓到作弊的人又不冤枉别人、飞鸟空投。

```powershell
dotnet run -c Release --project client/CoreTests/Qqtang.Core.Tests.csproj -- --judged-soak 5000 1
```

同样的模拟对局，要多少局有多少局（第二个数是第一局的种子）：每局换地图、玩法和网络，8 局里有 1 局有人乱发消息。5,000 局约一分半钟。少见的问题只有这样才碰得到。打印出来的种子可以单独重现：`--judged-soak 1 <种子>`。

```powershell
python tools/sync-breakages.py
```

测试自己灵不灵：把这部分代码在副本里一次改坏一处，一共 26 处，一两分钟，每一处都要能报出来。

```powershell
dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --judged-live
```

真服务器、真协议，11 个房间 44 个玩家同时打，每个房间一个网络好的、一个丢包 20% 的、一个没有 UDP 的、一个中途卡住 5 秒的，约一分钟。每秒比较各家裁决是否一致，最后检查入账、战报、举报，再让复查工具看一遍。临时文件夹跑完就删；没通过时会留下来，里面有服务器日志和每一局的战报。设 `QQT_KEEP_TEST_FOLDER=1` 则总是留下。**它按真实时间打，跑的时候不要让别的程序占满处理器**，否则会超时失败。

服务器自己的测试在 `server/` 目录里跑，只看新办法的加 `-run Judged`：

```powershell
go test ./internal/...
```

要原版数据的测试，在找不到原版客户端时会自动跳过。想让它们也跑，把 `server/` 复制一份到别处，在副本里用 `python tools/make-standin-client.py <副本>/runtime/client-patched` 拼一份替代数据。2026-12-22 这样跑是 1,263 项通过、1 项失败：`TestInstalledAIBubbleCosmeticsAndAllBubbleForgeEntries` 要物品的图片编号，替代数据里没有，改动前也失败。

服务器开销：44 个人同时打约 50 秒，服务器一共用了 13~15 秒处理器时间，约四分之一个核。

#### 四种方式比较

同一套模拟网络：4 个玩家，往返延迟 30/80/120/180 毫秒，每次再加 0~10 毫秒抖动，玩家 1 卡 5 秒。单位毫秒，写“一般/多数不超过”（中位数/p95）。

| | 原来：房主算 | 服务器算 | 纯帧同步 | **转发 + 客户端自己算（现在做的）** |
|---|---|---|---|---|
| 按键到自己的角色动 | 0 | 0 | 四个玩家分别 48/96/144/192；丢包 3% 时 p95 是 144/192/240/288 | **0** |
| 捡道具出结果，玩家 2~4 | 176/256 | 144/208 | 和按键一样要等一圈 | **144/208** |
| 捡道具出结果，玩家 1（原来的房主） | 0 | 48/64 | 48 | **48/48** |
| 救人、杀人出结果，玩家 2~4 | 176/240 | 144/208 | 同上 | **144/208** |
| 玩家 1 卡住时，别人的泡泡到时间后还留在画面上 | 1024/1324 | 不受影响 | 不受影响 | **24/49** |
| 玩家 1 卡住时，别人捡道具 | 1856/4816，等他恢复 | 144/208 | 不受影响 | **144/208** |
| 结束时 4 个画面完全一样 | 60 局里 50 局 | 96 局里 95 局 | 没有测 | **普通模式 181/181，其他模式 139/139**；2026-12-22 放大到 1 万局，修好查出来的问题之后 10,000/10,000 |

- 原来的办法有 10 局不一样，主要是掉落的道具不同：被困的人自己宣布“我憋死了”，房主同时判他被杀，两边各撒一份道具。新办法里憋死也由裁决来判，只有一个说法。
- “服务器算”和“只转发”一样快：时间花在网线上，服务器算一次的时间可以忽略。所以不判断并不会让延迟更低，好处是服务器简单、省处理器。
- 原来当房主的那个人，捡道具和救人从 0 变成等自己的一圈（48 毫秒左右）。其他人都变快。

**为什么不用纯帧同步。** 纯帧同步连自己走路都要等消息去服务器转一圈回来。往返 120 毫秒的玩家每次按键要晚 144 毫秒才动，丢包时整个画面会顿一下（丢包 3% 时，停顿超过 100 毫秒的情况每分钟约 53 次）。原版按下去下一步就动，这和“手感 1:1”的要求冲突。现在做的就是“除了自己走路和放泡泡，其余都按帧同步的办法做”。纯帧同步有一个好处要承认：“我没被炸到”这种假话当场就无效；现在的办法要靠战报事后查。

#### 动手前的试验（上表的数字从这里来）

正式代码写完后，这套试验已经收进 CoreTests（`JudgedRoundTests.cs`），以后跑那个就行。当时的程序在 `local-runtime/sync-experiment/`（不进 Git；`core/` 是打了补丁的核心副本，`app/Program.cs` 是模拟网络）。用的是真的客户端核心代码、真的地图、`LocalBattleAiBot` 操作四个角色。每局 60 秒对战加十几秒收尾，结束时逐个比较四个画面和裁决：角色状态、看得见的道具、地图。

```powershell
dotnet run -c Release --project local-runtime/sync-experiment/app/Wait.csproj -- "client/Assets/StreamingAssets/LocalMaps" 1 999 onlystream loss
```

参数依次是地图目录、模式（`1` 或 `2,3,4,5,6,7,8,13`）、最多几张图；`onlystream` 只跑新办法，`loss` 丢包 3%，`nofreeze` 没有人卡，`cheat` 让玩家 4 被炸了不承认，`longtail` 延长收尾。

结果：
- 裁决每秒比一次：普通模式 181 张图、丢包 3%，比了 38,010 次，没有一次不同；其他八种模式 139 张图 32,943 次，也没有。
- 只拿存下来的战报重新算一遍，每一局都和当时一模一样（181/181、139/139）。所以战报可以当证据，也可以拿来回放。
- 战报大小：4 个人每分钟压缩后 16~22 KB，一局 4 分钟约 65~90 KB。
- 多跑一份裁决，在这台电脑上每秒对局只花 0.2~0.7 毫秒处理器时间。
- 查外挂试了一条规则（站在火里却不上报被炸）：玩家 4 作弊时，60 局里有 34 局被标出来，另外三个人一次都没有。但在普通模式、丢包 3% 时，诚实的玩家 181 局里也会被误标 0~3 局；其他模式约 6%，因为规则还不认识护盾和变身。正式的复查工具认识护盾、变身和卡顿，误标降到了 0（见上面“复查工具”），但标记仍然只能用来排队给人看，不能自动封号。

没有验证的：真实网络、手机和小游戏上算出来是否一样（见“还没做的”）。

#### 顺带查出、已经修好的三个问题（现在的游戏里就有）

都有 CoreTests 用例，和参考引擎的快速对照一致。改动在 `Rule1BattleSimulation.cs`，第三个还在 `QqtangGameApp.DrainNetworkQueues` 加了一行。

1. **捡不起来的道具**：道具在房主那边已经被烧掉，通知到的时候，自己画面上的箱子还没消失，客户端就忽略了通知，之后箱子消失，露出一个永远捡不起来的道具。参考的做法是连藏着的一起清掉（`pickup.go retirePickupsAtCell`）。
2. **炸过的泡泡又冒出来**：丢包时，爆炸通知比“放了泡泡”先到，之后泡泡又被放上去，过几秒在自己画面上单独炸一次。
3. **房主卡住再恢复后，泡泡提前爆炸**：60 局里有 46 局出现，一般早 1.35 秒，最多早 4.1 秒，修好后是 0。参考的规则是引信从放下的时刻算起，不看什么时候收到（`replay_checkpoint.go ApplyVerifiedBombPlacementAt`）。客户端为了防假时间加了一个上限，却没有算上自己落后的时间；现在算上了（`ClockBehindMs`），假时间照样拦得住。

#### 还没做的

- **有机器人的房间**：机器人在服务器上跑，要让它们也接同一串消息。
- **冒险模式**：现在每个客户端各自算怪物。
- **规则 8 砸箱子、规则 6 的雕像、规则 13 的目标**：客户端本来就没有完整实现，和同步方式无关。
- 我们发的爆炸消息（`0x0FA4`）里，原版放泡泡样式编号的地方填的是流水号。服务器用样式 9 判断能不能伤到规则 6 的雕像，所以我们的泡泡伤不到它。
- 表情只有在新办法的对局里别人才看得见，原来的办法里还是只有自己看得见。
- 开关关着时，每次登录服务器会多一行“不认识 `0x7A00`”的日志，没有别的影响。
- 手机和小游戏上算出来是否和 PC 一样，没有真机验证过。办法：一台手机和两台 PC 打一局，再跑复查工具。手机算得不一样时，会出现“有 N 条结果只有他一个人这么报”。
- 正式的审核后台（谁看过、怎么处理）没有做，现在只有命令行工具和录像。

#### 要提前知道的代价

- 改自己数据的外挂（瞬移、加速、被炸了不承认、隔空捡道具）当局拦不住，只能事后处理。但“房主改数据骗所有人”会失效：大家只认自己算的，不认别人发来的裁决。
- 战报看不出来的：偷看箱子里有什么（道具位置开局就发给了客户端）、自动躲泡泡的脚本；故意断网看起来和网络差一样，只能看是不是总在关键时刻发生。
- 顺带能做的（没有做）：断线重连和观战。把战报快速算一遍就能追上现场，4 分钟的对局在这台电脑上约 0.1 秒。

相关旧调研：[REPLAY_ANTICHEAT_AND_TRANSPORT_NOTES.md](REPLAY_ANTICHEAT_AND_TRANSPORT_NOTES.md)（2026-11-27）推荐的也是“服务端留档 → 举报 → 回放复核”。

### 空投道具：已照参考补齐（Claude Code，2026-12-22）

参考：`server/internal/game/battleengine/pickup_dispatch.go`。原来的客户端有五处不一样，现在都改了，不管新办法开没开都生效（`Rule1BattleSimulation.cs` 的 `DispatchPickups`、`ApplyPickupDispatch`、`LandFlyingPickups`）：

| | 原版，也是现在的做法 | 以前的客户端 |
|---|---|---|
| 被炸掉的道具 | 记下来，之后由飞鸟重新投放（香蕉皮和胶水也算） | 永远消失 |
| 什么时候投 | 到期的定时道具和被炸掉的一起，每 30 秒最多投一次 | 定时道具一到期就投 |
| 投到哪一格 | 空地，而且没有元件、泡泡、道具、陷阱和活人站着 | 空地，没有泡泡和道具 |
| 什么时候能捡 | 飞鸟飞过、道具落地以后（1~5 秒，越靠左越晚） | 马上 |
| 通知里的定时道具（`DelayedItems`，原版房主才会这样发） | 和别的一起投下来，并从自己的表里划掉 | 不显示，还当成新的定时道具加进表里，以后自己当了房主会再投一次 |

- 飞鸟的画面（2026-12-24 补上）：`BattleArena3DView.SyncAirDrop`。鸟从右往左飞，飞到哪一列就放下那一列的道具；道具滑到目标格，正好在能捡的那一步落地；落地前目标格的地面上有一个淡粉色的圈。
  - 模拟层只多了给画面看的 `PickupBirdSentAtMs`、`PickupBirdAt` 和 `FlyingPickups`，规则、随机数和消息都没动。`TestAirDrops` 用离线、房主、新办法、客人四种身份检查：画面拿到的落地时刻就是第一次能捡到的时刻。
  - 图是 `effects/airdrop_bird_f0`~`f3`。没有图时不画鸟，圈和道具照常。圈的颜色是拿 380 张地图的空地量过才选的，淡金色在沙地和草地上看不见。
- 两端对照工具没有覆盖这一块，由 `BattleJudgeTests.TestAirDrops` 照参考测试里的数字检查。

---

## 3. 阶段二：接 UI（建议接口边界与美术清单）

### 保持不变的核心业务边界（UI 层只消费这 4 个接口）
UI 重构或接入正式 Prefab / Canvas 时，**不要把协议或模拟逻辑耦合进 UI**：
1. **状态读取**：`ClientStateStore`（通过 `StateVersion` + 事件 `OnToastRequested` / `OnGameBeginReceived` / `OnGameOverReceived` 驱动刷新）。
2. **用户动作**：统一调用 `QqtangGameApp.Request*()`（如 `RequestLogin`, `RequestCreateRoom`, `RequestEnterRoom`, `RequestSelectMap`, `RequestStartGame`, `RequestBuyCommodity`, `TriggerBattleWorldItem` 等）。
3. **静态目录**：`StaticCatalogs`（地图/道具/合成/宠物/段位称号/选图预校验 `ValidateCompetitiveMapSelection` + 中文分类 `GetFamilyLabel`）。
4. **美术资源**：`ArtAssetResolver`（三层回退 `ArtCache/daoist` → `ArtCache/original` → 程序兜底；后续三端发布只替换其底层文件读取为 `Addressables` 即可，见 [docs/THREE_PLATFORM_ARCHITECTURE.md](docs/THREE_PLATFORM_ARCHITECTURE.md)）。

### 现有 UI 文件清单（均位于 `client/Assets/Scripts/Unity/UI/`）
| 文件 | 职责 | 接入正式 UI 建议 |
|---|---|---|
| `UiFactory.cs` | 9-Slice 窗框/标题匾/按钮/滚动视图工厂 | 逐步过渡到 UGUI Prefab + 通用 Theme 资产 |
| `LoginPanelView.cs` | 登录、测试号快捷填入、4 角色选择、离线演武入口 | 接入正式登录大厅美术背景、动效与服务器选择 |
| `LobbyAndNavView.cs` | 顶部导航、大厅房间列表、在线玩家、大厅聊天、设置弹窗 | 房间列表对象池化 + 频道筛选 + 延迟/Ping 显示 |
| `RoomPanelView.cs` | 8 座位、角色/队伍/功能卡、选图弹窗（含分类与积分校验）、房聊 | 座位对象池化、角色半身立绘展示、准备态动效 |
| `InventoryShopCraftView.cs` | 背包/衣柜、商城购买、砸蛋/合成/锻造 | 分页虚拟滚动、道具详情卡、购买确认动效 |
| `PetAndSocialView.cs` | 灵宠培养、好友、家族(仙门)、道侣婚礼 | 分页切签优化与红点提示 |
| `BattleHudAndSettlementView.cs` | 顶部计时/比分、底部 7 格道具栏、暂停/聊天/藏宝室、结算 | 零 GC 脏刷新、道具 CD/数量角标、胜负结算动效 |
| `BattleTouchControlsView.cs` | 移动端 4 向玉盘摇杆 + 放泡/道具快捷按钮 | 支持动态浮现摇杆 + 滑动变向 + 自定义布局 |
| `SafeAreaFitter.cs` | 刘海屏/挖孔屏安全区适配 | 保留并确保所有新 Prefab 根节点挂接 |

> **2027-01-01 起界面以 [UI_KIT.md](UI_KIT.md) 为准**：每一页都用 v7 零件重做了，下面说的 v6 窗框、按钮和座位卡不再使用，图只是还留在缓存里。在游戏里要看的见 [HANDOFF_GEMINI.md](HANDOFF_GEMINI.md) 第 14 节。

### 阶段二 UI 实施状态（Gemini，2026-12-01）
已全部落地并通过 `CoreTests`（23/23 PASS）与 Unity `7000.0.0a22` CoreCLR 无头编译（`Errors=0 Warnings=0`）：
- **战斗 HUD 零每帧 GC**（`BattleHudAndSettlementView.cs`）：`UpdateHud` 全部改为按剩余秒数、角色状态、比分与遥测数值脏检查 + 复用 `StringBuilder` 更新，接入 `QqtangSessionClient.LastHelloRttMs`（Ping）与 `Rule1BattleSimulation.TryGetPeerClockLeadMs`（对端时钟领先量）实时显示。
- **大厅延迟指示与房间 8 座位对象池**（`LobbyAndNavView.cs` / `RoomPanelView.cs`）：大厅顶栏增加颜色分级 `Ping` 指标；房间 8 个座位改用固定 `SeatSlotView[8]` 对象池复用，取消每次刷新销毁重建，房间聊天改为增量追加。
- **道风春节 v6 UI 美术全套实装**（`UiFactory.cs` / `ArtAssetResolver.cs` / `LoginPanelView.cs` / `LobbyAndNavView.cs` / `RoomPanelView.cs` / `BattleHudAndSettlementView.cs`）：通过本机 OpenAI API（`gpt-image-2.6-sunburst` / `max`）共生成 11 张春节道风 v6 资产——登录/大厅双背景（`login_bg_spring` / `lobby_room_bg_spring`）、透明主窗壳（`window_frame_spring`）、春节版 `灵葫大作战` Logo（`logo_spring`）、战斗玉金 HUD 横栏（`hud_bar_spring`）、朱砂金边主按钮（`primary_btn_spring`）、宣纸铜钱座位/角色卡框（`seat_card_spring`）以及 4 位初始主角春节限定立绘（`portrait_role_1..4_spring`），全部纳入配套美术仓 `assets/ui/spring-festival-v6/` 并经 `prepare-art-cache.py` 精准透明裁边同步至 `ArtCache/daoist/`；商城页接入“不肝不氪、`combat_bonus = 0`”良心公约提示条。

### 已就绪的道风美术资产位置
- 源美术仓：配套仓库 `qqtang-daoist-remake`（`$env:QQTANG_DAOIST_ART_DIR` 或 GitHub `luhailong-java/qqtang-daoist-remake`，分支 `codex/initial-public`）
- 本地缓存目录（运行期由 `ArtAssetResolver` 加载）：`client/Assets/StreamingAssets/ArtCache/daoist/`
  - `ui/`：春节 v6 整景与主窗框（`login_bg_spring.png`、`lobby_room_bg_spring.png`、`window_frame_spring.png`、`dialog_frame_spring.png`）、9-Slice 窗框 `window_frame.png`、`paper_card.png`、`title_plaque.png`、`primary_normal/hover/pressed.png`、`controls/*`（13 张）、`icons/*` & `semantic/*`（24 张）、`touch/*`（4 张）、`actions/*`（4 张）、`logo.png`、`victory/defeat/draw.png`
  - `portraits/`、`characters/`（含 4 方向跑步序列帧与被困帧）、`maps/`（含全 19 主题族 4× 高清图元 + `map_elem_meta.txt`）、`pickups/`（18 个战场道具）、`effects/`（泡泡、9 帧火焰、8 帧玉罩、8 帧云爆、救援云弧）、`creatures/`、`transforms/`、`items/`

---

## 4. 每次改动后的标准验收流程

**改代码的人**做下面 1~4，然后交给 Gemini 跑同步一致性测试和在游戏里看，最后由 Claude Code 核实。规则、步骤和记录都在 [SYNC_CONSISTENCY_TEST.md](SYNC_CONSISTENCY_TEST.md)。

```powershell
# 1. 确认服务端只改了该改的（只允许为“对局同步的新办法”改 server/，或者用户同意后合并上游，见第 6 节；和它们无关的改动，输出必须为空）
git diff --name-only -- server/

# 2. 同步一致性测试，约 5 分钟：手感对照、多人对局、真服务器联机、规则用例、服务器自己的测试（最后必须是 RESULT: PASS）
#    写代码过程中想快一点，可以先只跑 dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --unit-only
powershell -ExecutionPolicy Bypass -File tools/run-sync-checks.ps1 -By Claude

# 3. 停掉旧客户端后无头编译 Unity（必须 Errors=0 Warnings=0）
Get-Process -Name QqtangDaoistClient -ErrorAction SilentlyContinue | Stop-Process -Force
powershell -ExecutionPolicy Bypass -File tools/build-unity-client.ps1 -SkipArtPrepare

# 4. 确认没有把图片/音频/.map/.exe 加入 Git
git status -s
```

---

## 5. 给 Claude Code 的首轮开场提示词（可直接复制）

```text
请先阅读仓库根目录的 CLAUDE.md、docs/HANDOFF_CLAUDE_CODE.md 和 docs/THREE_PLATFORM_ARCHITECTURE.md。

分工与红线约束：
1. 不要修改 server/（只读参考 server/internal/game/battleengine/ 的原版逆向物理与路径同步实现）。唯一的例外是“对局同步的新办法”（server/internal/server/probe/judged_round.go 和它的入口），默认关闭，关着时原来的路必须不变。
2. 并行分工：你只负责底层实时性、原版操作手感、网络同步与战场引擎（Core/*、BattleArena3DView.cs、QqtangGameApp.cs 的输入/循环/发包、CoreTests）；不要修改 client/Assets/Scripts/Unity/UI/*（全部 UI 由 Gemini 单独负责），也不要破坏现有 UiContext、ClientStateStore 字段和 QqtangGameApp.Request* 方法签名。
3. 实时性与操作手感必须和原版 QQ 堂客户端（本地 QQTang-Local 及 server/internal/game/battleengine 原版逻辑）1:1 完全一致，禁止自创物理速度、自定义拐角容差或魔改碰撞手感。
4. 不要向 Git 提交任何图片、音频、.map 或二进制文件；保持 Core/ 纯 C#（无 UnityEngine 依赖）与三端兼容。

当前任务（1:1 原版实时性与操作手感）：
按 docs/HANDOFF_CLAUDE_CODE.md 第 2 节的 P0-1 ~ P0-6：
- 严格对照 server/internal/game/battleengine/human_movement.go 实现原版 PLAYER_MOVE (Current/Corner/End) 走廊预测、Sequence/TimeMS 乱序过滤与视觉平滑队列，彻底解决远端 10Hz 瞬移；
- 严格对照 server/internal/game/battleengine/movement.go 1:1 移植原版 FUN_005cfc10 移动、格中心截断、滑角拐弯、过泡判定与推箱接触计数，并在 CoreTests 补齐像素级回归测试；
- 实现原版 4 方向后按优先栈、开启 Application.runInBackground 与帧步长钳制、补 UDP 冗余窗口与动态本机 IP、对齐远端泡泡时钟（如需给 UI 暴露 Ping/RTT 等只读指标，加在 ClientStateStore / QqtangSessionClient 上即可）。
每完成一轮改动，请运行 tools/run-sync-checks.ps1 -By Claude 和 tools/build-unity-client.ps1 -SkipArtPrepare（0 错 0 警告），再交给 Gemini 按 docs/SYNC_CONSISTENCY_TEST.md 测，测完由你核实。
```

---

## 6. 上游服务端：从哪来，怎么合并（Claude Code，2026-12-25）

`server/` 是 <https://github.com/kuuhaku1314/qqtang> 的拷贝，不是 GitHub 上的 fork。两边没有共同的提交历史，所以不能 `git pull`，要按差异打补丁。没有拷进来的只有 `build-assets/`、`client/original/`、`cmd/qqt-launcher-winforms/`；我们自己改过的只有“对局同步的新办法”那 13 个文件。

| 日期 | 合到上游的哪个提交 | 我们的提交 |
|---|---|---|
| 2026-11-24 | `4b3a245`（v1.3.4） | `e778fa8` |
| 2026-12-25 | `7579c82`（没有版本号） | `5df015f` |

### 下次怎么合

先问用户同不同意（`server/` 只读）。下面的 `7579c82` 换成上表最后一行的上游提交：

```powershell
# 上游放在仓库外面，约 290 MB
git clone --bare https://github.com/kuuhaku1314/qqtang.git "$env:TEMP\qqtang-upstream.git"
git -C "$env:TEMP\qqtang-upstream.git" log --oneline 7579c82..main
git -C "$env:TEMP\qqtang-upstream.git" diff --binary --full-index --output="$env:TEMP\upstream.patch" 7579c82 main -- . ':!build-assets' ':!client/original' ':!cmd/qqt-launcher-winforms'
# 在仓库根目录执行。合不上的地方会写进 .rej 文件，照着手工改，改完把 .rej 删掉
git apply --directory=server --reject "$env:TEMP\upstream.patch"
```

合完先在 `server/` 里跑 `go vet ./...`：上游删掉了我们还在用的东西时，Git 不会报，要靠编译查。再查一遍上游删掉的文件，`tools/`、`client/`、`docs/` 里还有没有在用。然后照第 4 节全部跑完，平时跳过的服务端测试也要跑（第 2 节的“怎么测”）。合并前先备份 `local-runtime/qqtang.sqlite*`。

### 2026-12-25 这一次

上游 3 个提交：修背包、装备和账号存档，精简配置，电脑人放泡泡时不再用到它看不到的信息。移动和泡泡的规则没有动，收发的消息只少了两个旧的家族命令，我们的客户端没用过。

- `config.go` 有一处冲突：裁决对局的设置和上游改写的路径处理挨在一起，两边都留。
- `judged_round.go` 用着上游删掉的 `newTCPDispatchOutcome` 和 `tcpSequenceDelivery.config`，改了两行，行为不变。
- 上游删了 `configs/starter-loadouts.json`（本来就是空列表），`tools/start-local-server.ps1` 和 `client/CoreTests/LiveServer.cs` 去掉了引用。别的机器上以前生成的 `local-runtime/server-unity-local.json` 里还写着它，直接启动会失败，用 `start-local-server.ps1` 启动一次就会重新生成。
- 旧账号：合并前后的服务端各用一份真实数据库的副本，两个账号登录看到的完全一样，每件道具穿上、收藏、取下之后也一样，商城服务用的几个接口返回也一样。
- 服务端测试连同平时跳过的，1,631 项通过（合并前 1,624 项）；唯一没过的 `TestInstalledAIBubbleCosmeticsAndAllBubbleForgeEntries` 合并前也没过，原因见“怎么测”。
