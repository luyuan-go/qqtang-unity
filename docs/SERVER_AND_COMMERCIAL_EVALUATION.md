# 服务端改动评估 & 良心商业化与全端架构落地方案

> 回答核心问题：**「如果未来决定改动服务端（从现役不改 `server/` 升级为对外正式发行架构），具体需要改哪些模块？」**
> 当前阶段仍严格遵循**零修改 `server/`** 红线，本文仅作架构评估与客户端商业化/全端对接规范。

---

## 一、如果要改动服务端，需要改动什么？

目前仓库内置的 `server/` 是**原版 QQ 堂完整二进制协议 Go 服务端**（单进程承载账号认证 `QQTAUTH1`、大厅/房间/选图/商城/背包/合成/砸蛋/灵宠/好友/家族/结婚 + 实时 `QQTPPP` UDP 对战转发与裁判结算），**已具备完整可玩闭环**。

如果未来要正式面向 **PC（Steam/WeGame/Epic）+ 移动（App Store/Google Play/TapTap/鸿蒙）+ 小游戏（微信/抖音/快手/Discord/Poki）** 商业发行，按投入从小到大有两条路线：

### 路线 A（推荐起步）：保留现役 Go 战斗/房间内核，仅做「最小增量改动 / 外部旁路」
**改动范围最小、0 重写风险，1:1 原版实时手感零损失：**
1. **独立外部 WebSocket 旁路网关（零改 `server/`）**：
   - 微信/抖音小游戏与 WebGL 不支持裸 TCP/UDP Socket，在 `server/` 外单起一个轻量 WSS/HTTPS 转发网关，将客户端 `LocalPacket` 与 `GameplayBatch` 二进制帧原样透传到 `127.0.0.1:18000/18001`，并默认放行 **CORS 预检**（`OPTIONS`、`Access-Control-Allow-Origin/Headers/Methods`）。
2. **若允许微调 `server/`（仅 5 处明确扩展点）**：
   - **第三方平台登录票据鉴权**：在 `QQTAUTH1` 旁新增 HTTP/JSON 登录换票接口（校验 Steam Ticket / 微信 `code2Session` / 抖音 `jscode2session` / TapTap / Apple / Google 令牌），签发短期会话票据接入原 UIN 账号体系。
   - **良心商业化 0 数值强校验**：在商品目录校验、订单发货与通行证表增加硬约束 `combat_bonus == 0`；新增「永久免广告特权卡」「永不过期游历通行证（无赛季清零）」「开黑房间春节主题视觉共享状态广播」三张轻量表与扁平数组 JSON 接口（兼容 Unity `JsonUtility`，避免返回动态 `map[string]any`）。
   - **房间选图扩展与热更新配置**：开放自定义房间词缀 / 节庆活动地图白名单与积分门槛配置化（例如让新玩家首局就能直接开玩热门抢包子全图，无需先刷到 6000 分）。
   - **跨机公网部署与防作弊**：将 `directory_hall.server_ip` / UDP 中继支持公网/NAT 穿透地址；对 `NotifyGameOver`、`NotifyPlayerDie` 增加基础频率与合法性风控日志。
   - **生产级数据库与多服横向扩容**：把开发用单文件 SQLite 切换为 MySQL/PostgreSQL，并加 Prometheus 延迟/在线指标。

### 路线 B（长期大型发行）：Fork `xuanming-server-mmo` 局外平台服 + 独立多人战斗服
如果希望把所有局外账号、多端支付、跨游戏好友/家族/商城/通行证/活动统一沉淀到 `xuanming-server-mmo` 体系，同时保留 QQ 堂独立实时对战：
1. **局外平台服（独立子仓，Fork `luyuan-cpp/xuanming-server-mmo` 并保留 `upstream`）**：
   - 严守零改上游原有文件，全部新业务放在独立扩展目录（如 `modules/qqtang_ext/`）；
   - 提供扁平数组 JSON + CORS 放行接口：多端平台登录（`IPlatformService` 对接）、0 数值纯外观商城与订单发货、永久免广告卡、永不过期通行证、云存档、跨平台好友/开黑房间邀请。
2. **独立多人战斗服（独立子仓，可直接从现役 `server/` 裁剪出纯房间+对战核心，不依赖 `xuanming-server-mmo` 战斗服）**：
   - 仅保留 3 个轻量解耦接口与平台服对接：
     1. `POST /battle/rooms/create`（平台服创建/分配战斗房间与地图/词缀）；
     2. `ticket` 建连鉴权与断线重连（战斗服验签短期 JWT/HMAC 票据）；
     3. `POST /platform/settlement`（对局结束回传胜负、局内表现、外观触发记录，驱动平台服发放通行证经验与战绩）。
3. **客户端协议桥接成本**：
   - **注意**：路线 B 改动量明显大于路线 A——需要把现有客户端的 `QqtangSessionClient` 拆成「平台 HTTP/JSON 客户端（登录/商城/社交/通行证）」+「战斗服 WSS/UDP 客户端（房间与对战）」两套连接。因此**建议先完成当前 UI 换肤 + 双开实时性验证，再决定是否切路线 B**。

---

## 二、游戏体验红线与良心商业化体系（「不肝、不氪、不像上班、随时玩」）

1. **体验红线（写入数据校验与商城 UI 展示）**：
   - **不像上班**：不做定点领体力、不做强制每日一条龙、不做限时错过血亏任务、不做滚服战力榜。
   - **不氪（零 Pay-to-Win）**：商城与外观数据模型硬约束 `combat_bonus == 0`；无概率抽卡赌数值；核心玩法全员平等。
   - **不肝（随时玩、随时停）**：单局 3~6 分钟紧凑节奏，无体力卡死；长时间不上线回来照样零门槛开黑。
2. **按端分层变现**：
   - **PC / 主机端（Steam / WeGame / Epic / TapTap PC / Switch）**：低价买断本体 + 高性价比内容 DLC（新主题秘境/新角色包/新春扩展包）。
   - **小游戏与网页端（微信 / 抖音 / 快手 / QQ / B 站 / 支付宝 / Poki / YouTube Playables / Discord）**：严禁强制插屏与误触广告；仅做纯自愿激励视频 + 一次性低价**「永久免广告特权卡」**。
   - **全平台长期营收**：明码标价 **0 数值纯外观直购**（道家 Q 版/春节招财角色皮肤、灵泡/火焰/法阵皮肤、入场战旗、结算 MVP 动作、头像框、聊天气泡、联机表情）+ **「永不过期」轻量游历通行证** + **开黑房间视觉氛围全队共享**（任意队友拥有春节招财主题房间皮肤，全房共享视觉、零战斗数值）。

---

## 三、阶段二 Image 2.6（`gpt-image-2.6-sunburst / max`）新增 UI 美术来源登记

所有新图均严格通过本机加密密钥库 `%LOCALAPPDATA%\DaoGameImageApi\Invoke-ImageApi.ps1`（`Slot 1 / sk-proj-...crkA`）生成，主控仓零图片入库，源图与 `.generation.json` 存放在配套美术仓 `<qqtang-daoist-remake>/assets/ui/spring-festival-v6/`，由 `tools/prepare-art-cache.py` 自动同步到客户端运行缓存：

| 资源用途 | 运行期缓存键 | 模型 / 画质 | 实际传入参考图（来自标准图仓） | 成图路径与回执 |
|---|---|---|---|---|
| 登录页春节道风日景主背景 | `ui/login_bg_spring` | `gpt-image-2.6-sunburst / max` | `q_daoist_scene_bg_2560x1080.png` | `assets/ui/spring-festival-v6/login_bg_spring.png`（含 `.generation.json`） |
| 大厅/房间春节道风仙庭背景 | `ui/lobby_room_bg_spring` | `gpt-image-2.6-sunburst / max` | `q_daoist_scene_bg_2560x1080.png` | `assets/ui/spring-festival-v6/lobby_room_bg_spring.png`（含 `.generation.json`） |
| 新春招财道风透明窗壳母板 | `ui/window_frame_spring` | `gpt-image-2.6-sunburst / max` | `designs/ranked-play-v2-ui-20261125/assets/approved-guild-reference.png`、`designs/mail-ui-v1/01-mail-event.png`、`designs/team-ui-v2/team-ui-v2.png` | `assets/ui/spring-festival-v6/window_frame_spring.png`（含 `.generation.json`） |
| 春节版「灵葫大作战」主 Logo | `ui/logo` | `gpt-image-2.6-sunburst / max` | `assets/branding/linghu-wordmark-login-1024.png`、`designs/ranked-play-v2-ui-20261125/assets/approved-guild-reference.png` | `assets/ui/spring-festival-v6/logo_spring.png`（含 `.generation.json`） |
| 战斗顶部/底部 9-Slice 玉金春节 HUD 栏 | `ui/hud_bar_spring` | `gpt-image-2.6-sunburst / max` | `designs/ranked-play-v2-ui-20261125/assets/approved-guild-reference.png`、`designs/mail-ui-v1/01-mail-event.png`、`designs/team-ui-v2/team-ui-v2.png` | `assets/ui/spring-festival-v6/hud_bar_spring.png`（含 `.generation.json`） |
| 朱砂金边春节主操作按钮（9-Slice） | `ui/primary_btn_spring` | `gpt-image-2.6-sunburst / max` | `designs/ranked-play-v2-ui-20261125/assets/approved-guild-reference.png`、`designs/mail-ui-v1/01-mail-event.png`、`assets/ui/primary-normal.png` | `assets/ui/spring-festival-v6/primary_btn_spring.png`（含 `.generation.json`） |
| 房间 8 座位 / 登录选角春节宣纸卡框 | `ui/seat_card_spring` | `gpt-image-2.6-sunburst / max` | `designs/ranked-play-v2-ui-20261125/assets/approved-guild-reference.png`、`designs/team-ui-v2/team-ui-v2.png`、`assets/ui/paper-card.png` | `assets/ui/spring-festival-v6/seat_card_spring.png`（含 `.generation.json`） |
| 小灵童（Role 1）春节限定立绘 | `portraits/role_1` | `gpt-image-2.6-sunburst / max` | `assets/characters/portraits-candidates/daoist-child-256.png`、`designs/ranked-play-v2-ui-20261125/assets/approved-guild-reference.png` | `assets/ui/spring-festival-v6/portrait_role_1_spring.png`（含 `.generation.json`） |
| 月影仙子（Role 2）春节限定立绘 | `portraits/role_2` | `gpt-image-2.6-sunburst / max` | `assets/characters/portraits-candidates/moon-shadow-256.png`、`designs/ranked-play-v2-ui-20261125/assets/approved-guild-reference.png` | `assets/ui/spring-festival-v6/portrait_role_2_spring.png`（含 `.generation.json`） |
| 玄山小将（Role 3）春节限定立绘 | `portraits/role_3` | `gpt-image-2.6-sunburst / max` | `assets/characters/portraits-candidates/mountain-guardian-256.png`、`designs/ranked-play-v2-ui-20261125/assets/approved-guild-reference.png` | `assets/ui/spring-festival-v6/portrait_role_3_spring.png`（含 `.generation.json`） |
| 青莲仙姬（Role 4）春节限定立绘 | `portraits/role_4` | `gpt-image-2.6-sunburst / max` | `assets/characters/portraits-candidates/lotus-healer-256.png`、`designs/ranked-play-v2-ui-20261125/assets/approved-guild-reference.png` | `assets/ui/spring-festival-v6/portrait_role_4_spring.png`（含 `.generation.json`） |
