# qqtang-unity

Unity 3D + 2D 纸片精灵客户端与原版协议兼容 Go 服务端（Monorepo）。

> **零图片入库声明**：本仓库仅保存服务端源码、Unity 客户端 C# 代码、配置与工具脚本，**不包含任何图片、音视频媒体或原始客户端二进制文件**（见 [.gitignore](.gitignore) 与 [docs/ART_FALLBACK_POLICY.md](docs/ART_FALLBACK_POLICY.md)）。

## 仓库结构

```text
qqtang-unity/
├── server/                       Go 原版协议兼容服务端（基于 kuuhaku1314/qqtang，Apache-2.0）
├── client/                       Unity 6000.6.0f1 3D + 2D Billboard 客户端工程
│   ├── Assets/Scripts/Core/      纯 C# 协议、状态存储、静态目录与规则 1 战斗核心（无 UnityEngine 依赖）
│   │   ├── Protocol/             QQTAUTH1 / QQ-TEA / LocalPacket / GameMessages / ExtendedGameMessages / ModeAndBossMessages / QQTPPP UDP
│   │   ├── Network/              QqtangSessionClient（主连接 + 独立商城辅助连接 + UDP 实时同步）
│   │   ├── State/                ClientStateStore（全子系统统一状态源）& StaticCatalogs（地图/道具/配方/灵宠/商品目录）
│   │   └── Battle/               MapDataLoader（真实 .map v3/v4 解析）、Rule1BattleSimulation & LocalBattleAiBot（离线 AI）
│   ├── Assets/Scripts/Unity/     Unity 3D 渲染、道风 UGUI 全模块、AudioPlayer（BGM+SFX）与主控
│   │   ├── UI/                   UiFactory / LoginPanelView / LobbyAndNavView / RoomPanelView / InventoryShopCraftView / PetAndSocialView / BattleHudAndSettlementView
│   │   ├── BattleArena3DView.cs  3D 棋盘 + 2D Billboard 角色/头顶悬浮名牌与耐久HP/被困气泡贴图/8种变身道风立绘/多帧动态糖泡与十字火焰/抢包山灵包光环/探险金色过关传送门/树冠覆盖层/陷阱香蕉胶水/飞镖斧头弹道/Boss巡逻与血条/基地血柱/灵宠伴飞
│   │   ├── ArtAssetResolver.cs   三级美术回退（道风 19 图集+16角色立绘+4被困+8变身+动态泡焰+胜负徽章 -> 原版 object.pkg/map/*.img 1,336 张解码含380地图缩略图 -> 程序化兜底）
│   │   └── QqtangGameApp.cs      全流程总控（PlayerPrefs 持久化、异常断线恢复、联机 74 协议 + 7 大离线单机演武与全图选择器）
│   ├── Assets/Editor/            HeadlessBuilder.cs（命令行无弹窗构建独立 Windows .exe）
│   └── CoreTests/                .NET 10 单元测试 + 真实 Go 服务端全子系统联机端到端验证（23 项，含探险多关拾取切关 + 竞技 BOSS 副本 Map 11 实测）
├── tools/
│   ├── prepare-art-cache.py      本地拉取全部 19 套道家替补图/16 立绘/4 被困/8 变身/多帧泡焰/胜负徽章/21 首音频（869 PNG + 21 WAV）+ 1,336 张原版 .img 解码（含 380 地图缩略图）+ 377 份 .map 与目录同步
│   ├── build-unity-client.ps1    一键无界面构建独立 Windows 客户端 (local-runtime/build/QqtangDaoistClient.exe)
│   └── start-local-server.ps1    一键构建并启动本地 Go 服务端（含主游戏端口 18000 与商城端口 18001）
└── docs/
    ├── ART_FALLBACK_POLICY.md                美术替补盘点与三级回退说明
    └── REPLAY_ANTICHEAT_AND_TRANSPORT_NOTES.md 中继、位置权威、回放反作弊与 UDP 选型调研记录
```

## 已实现的全部逻辑与 UI 模块

- **零改服务端直连原生二进制协议（全量覆盖服务端 74 条 TCP 命令与全部实时局内协议）**：
  - 认证与传输：`QQTAUTH1` PBKDF2-HMAC-SHA256、16 轮 `QQ-TEA`、`local_packet` / `RoomFastPacket`、`QQTPPP` UDP Type-1/2/3 与 `0x20`/`0x21` 握手、运行时异常断线检测与干净回退登录页、`PlayerPrefs` 持久化服务器/UIN/角色与音画镜头缩放配置。
  - 大厅与房间：登录 (`0x0064`) / 注销 (`0x0065`)、房间列表 (`0x0066`/`0x008C`)、在线玩家列表 (`0x006A`)、建房 (`0x006B`)、进房 (`0x0068`/`0x008D`)、快速加入 (`0x008A`)、离房 (`0x0069`/`0x008E`)、选图 (`0x0078`/`0x0079`)、改房间设置 (`0x0098`/`0x0099`)、切房间模式 (`0x00D0`/`0x00D1`)、锁座 (`0x007F`/`0x0080`)、踢人 (`0x006F`/`0x0074`)、换队 (`0x0070`/`0x007A`)、换角色 (`0x0071`/`0x007B`)、准备 (`0x0072`/`0x0073`/`0x007C`)、聊天室背景 (`0x00FF`/`0x0100`/`0x0101`)、房间道具/配方书学习 (`0x007D`/`0x007E`)、开局 (`0x0082`/`0x0089`)。
  - 聊天系统：大厅聊天含小喇叭 (`0x006E`/`0x0092`)、房间与局内迷你聊天 (`0x006D`/`0x0093`)、跨区私聊 (`0x006C`/`0x0095`)、家族聊天 (`0x00BE`/`0x00BF`)。
  - 经济与养成：糖币查询与推送 (`0x008B`/`0x0094`)、配置版本校验 (`0x0266`)、背包装备/收藏柜开关 (`Status=2` 停用被动卡) 与道具同步 (`0x0085`/`0x00D9`)、独立商城端口目录与购买 (`0x035E`/`0x0259`)、配方合成 (`0x00CF`)、形象锻造 (`0x0353`)、砸彩蛋 (`0x00FE`)、隐藏藏宝室进出与拾取 (`0x00AB`–`0x00AE`)、灵宠列表（含原生精灵头像）与全 7 项操作（喂养/携带/收起/放生/改名/**学技** `PetEventLearnSkill`/领养，`0x00D4`/`0x00D5`）。
  - 社交系统：好友列表/申请/审批/查找/删除 (`0x00A2`–`0x00A6`/`0x0067`)、家族创建/信息/成员/邀请/宣言/公告/5 级职级称号 (`0x00B8`/`0x00C6`)/族徽/职级单步升降/聊天/全服排行/踢人/退出/解散 (`0x00B5`–`0x00CB`/`0x0140`/`0x0141`)、伴侣信息/求婚/应答/爱情宣言/离婚与中式/西式婚礼仪式 (`0x0104`–`0x010E`)。
  - 全部 9 大原版战斗规则与实时推演：覆盖全部 330 张竞技地图与 50 关探险地图（直读 `mapDesc.py` 与 377 份原版 `.map` 二进制）、方向退出碰撞属性 (`NativePlayerExitAttr`)、定时补给空投 (`ScheduledPickups` + `0x0FAE`)、全 9 种原生规则生命周期与时长（Rule 1 普通、Rule 2 踢泡 `0x1159` + 被动特效 `FE Q F`、Rule 3 抢包山仲裁者去重 `0x0FB6`–`0x0FB9`、Rule 4 比武摔跤 `0x115B`/`0x115C` 180s、Rule 5 夺宝 180s、Rule 6 雕像、Rule 7 机械世界 4 血耐久 + `0x10EF`–`0x10F3`/`0x115D`、Rule 8 推箱子 4 血耐久 + `0x115E`–`0x1168`/`0x0FBE`、Rule 13 坦克基地 `0x15B3`）、规则 3/4/5/6/7/8/13 仲裁者胜负/超时裁决 (`0x0FBB`)、规则 3/4/5/6/13 自动定时复活 (`0x0FBA`)、原版 7 槽局内道具（扎针 63 / 捕兽陷阱 41 / 香蕉皮强滑 42 / 胶水减速 43 / 飞镖与斧头远程引爆 44·46 / 遥控 64）、战备消耗品触发与取消 (`0x1174`/`0x1175`/`0x10F5`–`0x10F7`)、全部 8 种变身及 3 秒护盾与恢复 (`0x10E0`)、阵亡道具散落、仲裁者切换与中途离场 (`0x0FB1`/`0x10EC`)、竞技/PVE BOSS 巡逻追击与精确 `BossId` 死亡回报 (`0x1389`/`0x138A`/`0x10F4`/`0x1169`–`0x116B`)、探险多关无缝切图 (`0x1177` 裸体解析 / `0x1178` 含 `0xFFFFFFFF` 续关 ID) 与明细结算 (`0x0FBB`)。
- **零服务端离线单机演武（7 大模式 + 全 330+ 地图浏览器）**：登录页自带缩略图全地图选择器与全部 **7 种单机演武模式**（**离线 1v1 竞技**、**离线 1v3 混战**、**单人 BOSS 挑战**、**抢包山**、**雕塑攻防**、**踢泡大战**、**机械世界躲避**、**推箱大战**），由 `LocalBattleAiBot` 执行避险/吃道具/追击救援与安全放泡，无需启动 Go 服务端即可试玩全部局内道具、变身与模式机制。
- **完整道风 UGUI + 音频系统**：道风 Wordmark、全部 16 角色 256px 精绘立绘、380 张地图缩略图预览、道风胜负平结算徽章、道具缩略图、灵宠精灵头像、聊天室背景横幅、顶部导航栏（含 **「战绩」精确 180 级竞技段位 + 30 级探险等级双进度条档案弹窗** 与 **「设置」持久化音画/镜头缩放/资源统计/键位弹窗**）、大厅（含跨区私聊）、8 座位房间与 330 竞技 + 50 探险双模式地图搜索、背包（含收藏柜开关与配方书使用）/商城/锻造砸蛋、灵宠（含学技）与好友/家族治理排行/伴侣婚礼面板、7 键战斗道具与模式绝技 HUD（`1`–`6` + `F` 绝技/战备 + `C` 取消 + `E` 表情，含规则标签、耐久生命、被动特效、变身倒计时、Boss 台词/血量、探险切关入口与 `Enter` 局内迷你聊天）、隐藏藏宝室弹窗、暂停菜单、明细结算榜单，以及大厅/战斗双循环 BGM 与完整 21 首原版道风音效（本地缓存，零媒体入库）。

## 快速开始

### 1. 运行全量自动化测试（23 项，含全 9 规则/道具变身/仲裁者单测 + 真实 Go 服务端双端联机、探险多关拾取切关与竞技 BOSS 副本实测 E2E）

```powershell
dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj
```

### 2. 准备本地美术、21 首音频、图标、地图与目录缓存（均不入 Git）

```powershell
python tools/prepare-art-cache.py
```

### 3. 启动本地服务端并用 Unity 6000.6.0f1 运行客户端（或免服务端直接离线演武）

```powershell
powershell -ExecutionPolicy Bypass -File tools/start-local-server.ps1
```

在 Unity Hub 中打开 `client/`，打开 `Assets/Scenes/Main.unity` 点击 Play：
- 联机：使用默认账号 `1000001` / `123456`（第二个客户端用 `1000002` / `123456`）连接 `127.0.0.1:18000`；
- 单机：直接点击登录卡片上的 **「离线 1v1 演武」** 或 **「离线 1v3 混战」**。

### 4. 一键无界面构建独立 Windows 64 位客户端 `.exe`

```powershell
powershell -ExecutionPolicy Bypass -File tools/build-unity-client.ps1
```

产物输出至 gitignored 的 `local-runtime/build/QqtangDaoistClient.exe`。

### 5. 推送至 GitHub (`luyuan-go/qqtang-unity`)

在 GitHub `luyuan-go` 下新建空仓库 `qqtang-unity` 后执行：

```powershell
git push -u origin main
```

<!-- multiplatform-targets:start -->
## 全主流热门平台支持目标与 Unity 跨端规范

客户端统一采用 **Unity** 开发，按 **3 大运行时底座 + 1 层 `IPlatformService` 平台适配接口** 解耦设计，一套核心代码覆盖国内外主流热门平台：

1. **PC / 桌面端底座（Windows / macOS）**
   - 目标平台：**Steam（含 Steam Deck）**、**WeGame**、**Epic Games Store**、**TapTap PC**、**itch.io**。
   - 适配要点：原生键鼠 + 手柄双输入，预留 Steamworks 适配（票据登录、好友联机邀请、成就、云存档）及 16:9 / 16:10 宽屏安全区。
2. **原生移动端底座（Android / iOS / 鸿蒙）**
   - 目标平台：**TapTap**、**好游快爆**、**B 站游戏中心**、**4399**、**App Store（国区/海外）**、**Google Play**、国内主流安卓商店（华为/小米/OPPO/vivo/应用宝），以及 **鸿蒙原生（HarmonyOS NEXT）**。
   - 适配要点：触控虚拟摇杆与按钮手势、刘海屏/折叠屏安全区适配、ASTC 贴图压缩与分包热更。
3. **WebGL / WASM 小游戏与网页底座**
   - 国内小游戏：**微信小游戏（`wx.*`）**、**抖音小游戏（`tt.*`）**、**快手小游戏**、**QQ 小游戏**、**B 站小游戏**、**支付宝小游戏**、**手机厂商快游戏（华为/OPPO/vivo/小米）**。
   - 海外网页与社交小游戏：**Discord Activities**、**YouTube Playables**、**Poki**、**CrazyGames**、**Telegram Mini Apps**。
   - 适配要点：严禁使用裸 TCP Socket，统一走 **WSS / HTTPS**；JS 桥接层自动识别 `wx.connectSocket` / `tt.connectSocket` / `ks` / 标准 `WebSocket`；运行时美术与源图严格分离，走 Addressables / CDN 远端分包加载，严控首包体积与 WASM 内存上限。
4. **主机平台预留（后期移植）**
   - 目标平台：**Nintendo Switch（含 Switch 2）**、**PlayStation 5**、**Xbox Series X|S**。
   - 适配要点：首版即做好统一手柄映射与 UI 焦点导航抽象，避免强绑定纯鼠标操作。
5. **统一解耦红线**
   - 登录、账号票据、好友邀请、支付、广告、云存档与上报统一收口至 `IPlatformService` 适配层，核心玩法与联机同步逻辑零平台耦合。
<!-- multiplatform-targets:end -->

<!-- fair-monetization-design:start -->
## 游戏体验红线与良心商业化方案（不肝、不氪、不像上班、随时玩）

### 1. 玩家体验四条硬红线
- **不像上班（绝不逼打卡）**：不做定点领体力、不做强制每日一条龙、不做错过就血亏的限时日常、不做滚服与战力排行榜逼氪。
- **不氪（零 Pay-to-Win）**：绝不卖数值、不做概率抽卡赌数值、不做付费专属数值碾压；免费/买断玩家靠正常游玩即可体验全部核心玩法与流派毕业。
- **不肝（随时玩、随时停）**：单局节奏紧凑可控（3~12 分钟一局或随进随退）、无体力卡死限制；支持单人秒开与多人随时开黑，长时间不上线再回来也不掉队、零焦虑。
- **无痛成长**：局外养成随正常游玩自然积累，不设恶意卡点逼肝。

### 2. 按端分层的良心变现体系
- **PC / 主机端（Steam / WeGame / Epic / TapTap PC / Switch）**：低价买断制本体 + 高性价比内容扩展 DLC（新秘境、新角色合集、春节/国风主题扩展包）。
- **小游戏与网页端（微信 / 抖音 / 快手 / QQ / Poki / YouTube Playables 等）**：严禁强制插屏与误触诱导广告；仅提供**纯自愿点击的激励视频广告**（锦上添花奖励）＋**一次性低价「永久免广告特权卡」**（买断后直接跳过所有广告领奖励）。
- **全平台长期营收（明码标价纯外观直购）**：0 数值加成、拒绝概率抽卡，提供角色道家 Q 版/春节招财限定皮肤、技能/法阵/弹幕特效皮肤、入场战旗、结算 MVP 动作、头像框、称号、聊天气泡与联机快捷表情包（支持组合包折扣）。
- **「永不过期」轻量主题战令 / 游历通行证**：购买后**永久有效、绝不赛季清零逼肝**，随时上线打几把即可逐步领满外观与装饰奖励。
- **多人联机社交裂变**：联机房内一人拥有春节招财道场主题/队伍共鸣特效皮肤即可全队共享视觉氛围，并支持好友开黑拼团或外观赠礼，不破坏战力公平。
<!-- fair-monetization-design:end -->

<!-- fullstack-dev-workflow:start -->
## 全栈工程架构、AI 作图与换机无缝接续规范

1. **仓库与 Submodule + LFS 瘦身**：主控仓统一纳管美术、Unity 客户端、平台服、独立战斗服子模块；拆分大二进制与文本代码并控制 LFS 与小游戏首包体积。
2. **服务端解耦架构**：局外平台服基于 `luyuan-cpp/xuanming-server-mmo` 保留上游同步链路（业务增量隔离在独立目录，低冲突跟进上游 Bug 修复）；多人联机战斗使用**独立新建的本游戏专属战斗服**（不依赖原 MMO 回合制战斗服），通过轻量建房/票据/结算接口解耦对接。
3. **玩法核验与克制扩展**：所有核心玩法、UI 接线、服务端与客户端须通过实际编译与联调验证；仅扩展真正提升耐玩度与联机乐趣的内容，绝不硬扩展无玩点系统。
4. **Gemini 与作图两级自动兜底（首选 OpenAI API Key `gpt-image-2.6-sunburst / max` → 失效自动调用本机已登录 Codex 账号，换机可用）**：
   - 架构、协议、服务端/客户端代码、UI 接线、编译与测试全部由 **Gemini** 负责。
   - 新增/修补 UI 与美术统一调用 `%LOCALAPPDATA%\DaoGameImageApi\Invoke-ImageApi.ps1`（换新电脑可直接调用仓内 `tools/Invoke-ImageApi.ps1` 或主控工作区 `scripts/Invoke-ImageApi.ps1`，支持 Windows/macOS/Linux，严禁明文 Key 进 Git）：
     - **第一顺位**：轮换本机已配置 OpenAI API Key（DPAPI 密钥库或 `$env:OPENAI_API_KEY`），锁定 **`gpt-image-2.6-sunburst` + `max` 最高画质**，按需传入道家 Q 版标准参照原图自然融入春节元素；
     - **第二顺位（自动兜底）**：若 API Key 未配置、失效或额度耗尽，脚本自动调用**本机已登录的 Codex CLI 账号**（`codex exec --enable image_generation`，按 `gpt-image-2.6-sunburst / max` 最高规格生成并校验透明 PNG）；
     - **每次作图必须如实汇报四项来源**：① 实际生成通道（`OpenAI API Key Slot/掩码` 或 `本地已登录 Codex 账号 local_codex_cli`）；② 实际模型与画质；③ 参考图；④ 成图与 `.generation.json` 回执路径。
   - 仅当 OpenAI API Key 与本机 Codex CLI 均不可用（返回码 `2` 且 `fallback: "CODEX"`）时才停止生图并手动交接 **Codex**（Codex 只作图与切图；除本地 `.md` 外须在回复中直接贴可复制纯功能正文，不替 Codex 定画风，不含引擎/脚本/协议术语）。
5. **每完成一个功能立即 Commit + Push（换电脑无缝接续）**：
   - 每完成一个独立功能、修复、图片产出或文档交付并验证后，立即正常 `git commit` + `git push`（先推子模块及 Git LFS 实图，再更新并推主控仓指针；禁止强推）。
   - 仓内一律使用相对路径并随仓维护进度、依赖说明与 `.generation.json` 回执，确保换新电脑 `git clone --recurse-submodules` 后可直接继续开发。
<!-- fullstack-dev-workflow:end -->
