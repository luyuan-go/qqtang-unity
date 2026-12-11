# Claude Code 交接文档：实时性优化 + UI 接入指南

> **并行分工**：
> - **Claude Code 专攻**：**1:1 原版实时性与操作手感**（`Core/Battle/*`、`Core/Network/*`、`Core/Protocol/*`、`BattleArena3DView.cs`、`QqtangGameApp.cs` 帧循环/输入/发包、`CoreTests`）——**严禁改动 `server/`，也不要改动 `Unity/UI/*`**。
> - **Gemini 专攻**：**全部 UI 视觉重构与道风界面美术接入**（`client/Assets/Scripts/Unity/UI/*` 及 UI 资源加载），通过稳定的 `UiContext` / `ClientStateStore` / `QqtangGameApp.Request*` 契约与底层并行协作，互不冲突。

---

## 1. 当前项目状态与已完成能力

### 已验证基线
- **Unity 版本**：`7000.0.0a22`（Unity 7.0 Alpha · CoreCLR；`tools/build-unity-client.ps1` 自动识别 `$env:UNITY_EDITOR_EXE`、Unity Hub 或最新 `7000.*` 安装目录）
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

```powershell
# 1. 确认未改动任何服务端代码（输出必须为空）
git diff --name-only server/

# 2. 跑纯 C# 核心测试（必须全部 PASS）
dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --unit-only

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
1. 绝对不要修改 server/ 下任何文件（只读参考 server/internal/game/battleengine/ 的原版逆向物理与路径同步实现）。
2. 并行分工：你只负责底层实时性、原版操作手感、网络同步与战场引擎（Core/*、BattleArena3DView.cs、QqtangGameApp.cs 的输入/循环/发包、CoreTests）；不要修改 client/Assets/Scripts/Unity/UI/*（全部 UI 由 Gemini 单独负责），也不要破坏现有 UiContext、ClientStateStore 字段和 QqtangGameApp.Request* 方法签名。
3. 实时性与操作手感必须和原版 QQ 堂客户端（本地 QQTang-Local 及 server/internal/game/battleengine 原版逻辑）1:1 完全一致，禁止自创物理速度、自定义拐角容差或魔改碰撞手感。
4. 不要向 Git 提交任何图片、音频、.map 或二进制文件；保持 Core/ 纯 C#（无 UnityEngine 依赖）与三端兼容。

当前任务（1:1 原版实时性与操作手感）：
按 docs/HANDOFF_CLAUDE_CODE.md 第 2 节的 P0-1 ~ P0-6：
- 严格对照 server/internal/game/battleengine/human_movement.go 实现原版 PLAYER_MOVE (Current/Corner/End) 走廊预测、Sequence/TimeMS 乱序过滤与视觉平滑队列，彻底解决远端 10Hz 瞬移；
- 严格对照 server/internal/game/battleengine/movement.go 1:1 移植原版 FUN_005cfc10 移动、格中心截断、滑角拐弯、过泡判定与推箱接触计数，并在 CoreTests 补齐像素级回归测试；
- 实现原版 4 方向后按优先栈、开启 Application.runInBackground 与帧步长钳制、补 UDP 冗余窗口与动态本机 IP、对齐远端泡泡时钟（如需给 UI 暴露 Ping/RTT 等只读指标，加在 ClientStateStore / QqtangSessionClient 上即可）。
每完成一轮改动，请运行 CoreTests 和 tools/build-unity-client.ps1 -SkipArtPrepare 验证 0 错 0 警告。
```
