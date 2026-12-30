# 《灵葫大作战 / QQ 堂 Unity 跨端重制版》（qqtang-unity）AI 协作总纲与全量开发规范

> 本仓库同时维护工程边界规范 [CLAUDE.md](CLAUDE.md)、架构说明 [README.md](README.md) 与跨机交接进度表 [HANDOFF_PROGRESS.md](HANDOFF_PROGRESS.md)；`server/` 只读约定（唯一例外是默认关闭的“对局同步的新办法”）及 Claude Code / Gemini 代码职责边界以 `CLAUDE.md` 与本文第 1 节为准。

- **技术栈**：Unity 跨端 2.5D 客户端（PC / 原生移动端 / WebGL & 小游戏）+ 原版协议 100% 兼容 Go 战斗服（`server/`）+ 独立零数值良心商业化/局外平台服务（`services/commerce/`）
- **核心品类**：2.5D 经典泡泡竞技、45 英雄（经典 20 + 五大名著 25 纯外观）零数值公平对战与好友 6 位码秒开黑

---

## 1. 最高红线、职责隔离与优先级（强制）

1. **优先级**：`本轮用户显式指令 > 本仓规范（AGENTS / CLAUDE / README） > 全局良心商业化与零拒审红线 > 外部 GameDev Skills`。
2. **战斗 / 移动同步 / 技能代码冻结红线（严禁越界修改）**：
   - **严禁 Gemini 擅自修改任何移动、碰撞、拐角滑移、穿泡、网络同步、局内技能或战斗推演代码**（包括 `client/Assets/Scripts/Core/Battle/*`、`Core/Network/*`、`Core/Protocol/*`、`BattleArena3DView.cs`、`BattleTouchControlsView.cs`、`QqtangGameApp.cs` 战斗循环及 `server/`）。
   - Gemini **只负责 UI 视觉 1:1 升级（`client/Assets/Scripts/Unity/UI/*`）、局外庆典活动 / 6 位码创意工坊 / 一端三风格与分城分包门禁 / 45 秒非阻断新手引导 / 良心商业化展示、美术资源管线（`tools/prepare-art-cache.py`）与规范文档维护**；房间内仅允许新增局外活动/主题共享/换角图鉴等非战斗入口。
3. **每次改完必跑/核验同步一致性测试（用户 2026-12-22 定）**：
   - 凡触碰受测同步范围（见 `tools/run-sync-checks.ps1` 的 `$tested` 清单），改完必须由 **Gemini** 运行 `powershell -ExecutionPolicy Bypass -File tools/run-sync-checks.ps1`（约 5 分钟），结果自动记入 [docs/SYNC_CONSISTENCY_TEST.md](docs/SYNC_CONSISTENCY_TEST.md) 末尾表格；动了 `Unity/` 战斗视图、`Core/Battle/` 或升级 Unity 时须实机核查第 3 节 8 条并写入报告同目录 `screen.md`（未手测项如实写“没看”），交 **Claude Code** 核实后才算完成。若仅修改纯 UI 面板、活动弹窗、配置或文档，运行 `tools/run-sync-checks.ps1 -Status` 确认代码指纹仍对应既有 `PASS` 记录即可。
4. **零二进制/零明文密钥入仓 & 相对路径硬约束**：
   - 仓库仅提交源码、JSON 配置、脚本与 Markdown 文档；`.png`、`.wav`、`.map`、`.exe` 等大二进制一律留在 `.gitignore` 覆盖的本地缓存或独立美术仓/LFS 子模块，严禁污染代码历史或撑爆小游戏首包。
   - 仓内代码、脚本、配置与文档一律使用**仓库相对路径**（或 `~/.agents/...`），严禁写死本机盘符、绝对路径或任何明文 API Key。

---

## 2. 十项全栈架构、体验、UI 1:1 与上线交付总规范

### 一、仓库、Submodule 与 LFS 瘦身
1. 主控仓与美术仓（`qqtang-daoist-remake`）、客户端（`client/`）、局外商业化/平台服务（`services/commerce/`）及独立联机战斗服（`server/`）保持清晰模块/子模块边界；已完成建仓或挂载的部分直接复用，不重复拆建。
2. 严格拆分大二进制原画与文本源码：原画母图、生成回执（`.generation.json`）与中间切片统一归档于美术目录/LFS，运行时仅按配置导出目标分辨率资产，严防历史膨胀与小游戏首包超限。

### 二、服务端解耦架构（局外平台跟进上游 + 独立多人联机战斗服）
1. 局外平台/商业化能力若对接 `xuanming-server-mmo`，须保留 `upstream` 同步链路并将本游戏新增局外业务置于独立目录（当前已落地零耦合独立微服务 `services/commerce/`，零侵入上游文件）。
2. **本游戏是多人实时联机竞技游戏，绝不依赖原 MMO 回合制战斗服**：使用本项目专属的独立 Go 实时联机战斗服（`server/`，支持 74 条 TCP 指令、`QQTPPP` UDP 实时同步与可选 `judged_rounds` 裁决同步），与局外服务通过轻量票据、鉴权与结算接口解耦对接。
3. HTTP 接口层默认放行 WebGL / 小游戏 **CORS 预检**，并返回兼容 Unity `JsonUtility` 的扁平数组结构（禁用无法反序列化的动态字典键）。

### 三、全主流热门平台 Unity 客户端（3 大运行时底座 + `IPlatformService`）
登录、票据、好友邀请、支付、激励广告、云存档与上报统一收口至 `IPlatformService`，核心玩法与联机逻辑零平台耦合：
1. **PC / 桌面端底座（Windows / macOS）**：覆盖 Steam（含 Steam Deck）、WeGame、Epic、TapTap PC、itch.io；支持键鼠 + 手柄双输入、Steamworks 预留与 16:9 / 16:10 宽屏安全区。
2. **原生移动端底座（Android / iOS / HarmonyOS NEXT）**：覆盖 TapTap、好游快爆、B 站、4399、App Store、Google Play、主流安卓商店与鸿蒙原生；支持虚拟摇杆、`SafeAreaFitter` 刘海/折叠屏避让、ASTC 压缩与分包热更。
3. **WebGL / WASM 小游戏与网页底座**：覆盖微信（`wx.*`）、抖音（`tt.*`）、快手、QQ、B 站、支付宝、快游戏及海外 Discord Activities、YouTube Playables、Poki、CrazyGames、Telegram Mini Apps；禁用裸 TCP，统一走 **WSS / HTTPS** 桥接，运行时美术走远端按需分包，**严格控制小游戏首包 ≤ 4 MiB**。
4. **主机平台预留（Switch / Switch 2 / PS5 / Xbox Series X|S）**：统一手柄映射与 UGUI `EventSystem` 焦点导航，不写死纯鼠标交互。

### 四、一端三风格配置驱动换皮 + 主城优先/分城按需分包下载架构
**核心铁律**：玩法逻辑、数值、碰撞/棋盘规则、联机协议 100% 同一套，仅视觉风格不同；**绝不把 3 套风格或全部分城一次性塞进首包**（配置位于 [config/theme_build_config.json](config/theme_build_config.json)、[config/theme_catalog.json](config/theme_catalog.json)、[config/city_pack_catalog.json](config/city_pack_catalog.json)）：
1. **三套独立原创美术风格（UI + 角色 + 地图全覆盖）**：
   - `dao_q`（道家 Q 版春节招财国风）：朱砂/鎏金/青玉/宣纸质感 UI、国风道家 Q 版角色与仙山庭院地图（默认首包优先风格）；
   - `coc_cartoon`（部落冲突式欧美明亮卡通奇幻风）：高饱和明亮日景、粗轮廓大头 Q 比例、暖木石砖场景与强触感立体圆角 UI（**100% 原创美术，严禁照搬任何受版权/商标保护形象**）；
   - `native`（经典糖果王国高清单机原生风）：忠实重制经典 20 角色 + 五大名著 25 纯外观角色与高辨识糖果水泡竞技场。
2. **2D / 2.5D 骨骼动画与 3D 贴图/本地 Tripo 务实策略**：
   - **2D / 2.5D 角色**：优先采用 **2D 骨骼动画（Spine 2D / Unity 2D Animation `SpriteSkin`）** 实现「一套骨骼多风格换肤」，兼顾流畅度与低包体；
   - **3D 模型**：需新建 3D 资产时优先检测调用本机已安装的 **Tripo**；三风格切换时能直接换贴图/材质球（复用原骨骼/碰撞盒）则直接换贴图，UV/结构不支持硬换的保持原样不强行穿帮。
3. **无原画/无 UI 预览图必先重做定稿，且横屏/竖屏 UI 两套独立制作（硬前置门禁）**：
   - 严禁无图盲拼！凡无原画或无完整 UI 预览图（或原图粗糙走样）的模块，必须先用**本机已登录 Codex（锁定 `gpt-image-2.6-sunburst` + `max`）**补齐定稿原画与**横屏版（`1920×1080` / 弹窗 `1680×944`）+ 竖屏版（`1080×1920` / 弹窗 `960×1568`）两套独立 UI 预览母图**，审定后再按母图 1:1 拆件与装配。
4. **逻辑键解耦、物理根点对齐与远端风格热切换**：
   - 客户端通过主题配置与 `ArtAssetResolver` 逻辑键加载资源，三套风格角色脚底根点（`pivotY = 0.09375`）与棋盘格坐标 100% 一致，不同风格玩家可同房无缝联机；
   - 首包仅打入 `-DefaultTheme` 指定的 1 套主城核心资源（≤ 4 MiB），其余风格作为独立远端包按需下载校验并热切换，缺键自动回退默认风格（零白块/红叉），可通过 `allow_runtime_theme_switch` 一键开关。
5. **只下载主城首包 + 未开启分城按需下载门禁（`ICityPackageGate`）**：
   - 冷启动仅加载主城包（`city_main`）；进入未缓存分城（水乡/雪域/机关工坊/夺宝秘境等）前强制校验版本与 SHA-256，未下载则弹窗展示分城名与包体大小，确认下载校验完成后再进图，已缓存分城直接秒进。

### 五、玩家体验四条硬红线与高转化良心商业化（「不肝、不氪、不像上班、随时玩」）
1. **体验四条硬红线**：① **不像上班**（零定点领体力、零每日打卡一条龙、零滚服战力榜）；② **不氪**（商城/外观硬约束 `combat_bonus == 0`，零数值售卖、零概率抽卡赌数值）；③ **不肝**（3 分钟极速爽局随时玩随时停，久不上线不掉队）；④ **过审零风险**（无版号小游戏物理隐藏真钱充值与赠礼，激励广告默认关闭按端门控）。
2. **按端分层良心变现（已落地 `services/commerce/` + `CommerceView.cs`）**：
   - **PC / 主机端**：低价买断本体 +「房主买断、全队共享」内容 DLC；
   - **小游戏 / 网页端**：零强制插屏广告，仅提供周限额自愿激励视频 + 一次性低价**「永久免广告特权卡」**；
   - **全平台纯外观与转化三板斧**：角色皮肤、0 数值同屏陪伴灵宠（全员送免费默认宠物）、水泡/水花特效皮肤、入场战旗、结算演出、名片与房间主题；配套 **① 1 局免费试穿/试带**、**② Steam 式缺口 8.5 折礼盒自动抵扣**、**③ 好友纯外观赠礼（带退款精准回收硬闸）**、**④ 永不过期游历手记书架** 与 **⑤ 联机房间庆典背景全队共享**。

### 六、原版 100% 玩法对齐 +「凭什么玩我们」独创卖点 + 45 秒零说教引导 + 双脑拟人 PVE
1. **原版 100% 对齐优先**：已完整对齐原版 QQ 堂 74 条协议、20 位经典角色、9 大原生规则、377 张地图、7 槽局内道具、8 种变身与原版帧级移动/滑角/穿泡手感。
2. **「凭什么玩我们」三大差异化亮点（局外活动与工坊扩展，零破坏原版战斗手感）**：
   - **① 45 英雄（20 经典 + 三国/水浒/西游/山海/封神 25 纯外观）零数值同台 & 房间庆典视觉全队共享**；
   - **② 6 位码创意挑战工坊（`ActivityWorkshopModalView`）**：自定义拟人 AI 性格、节奏规则与挑战地图，一键生成 **6 位校验分享码**（如 `QH...`）发群或发房间聊天秒拉好友同图挑战；
   - **③ 3 分钟开局即高潮爽局 + 局后同图复刻挑衅**。
3. **45 秒零说教、可跳过非阻断新手引导**：禁止灰屏锁死说教，采用顶部非阻断轻气泡引导 4 步核心循环，全程提供 **「老玩家跳过引导」** 按钮并持久化，可在「庆典活动 → 45秒新手引导」随时重温。
4. **双脑拟人 PVE 与最强免费大模型免重启热换（配置：[config/free_llm_providers.json](config/free_llm_providers.json)）**：
   - **本地快脑**：Utility AI + 轻状态机，具注意力惯性、走位意识与可反制破绽；
   - **异步慢脑**：非阻塞协程仅下达 15~18 秒宏观方针与局势台词，绝不卡战斗 Tick；级联 `Groq / Cerebras / Gemini Flash / OpenRouter :free / 硅基流动 / 智谱 GLM-Flash / 本地 Ollama`，支持 `model: "auto"`、`:free` 后缀防误扣费校验、剥离 `<think>`、HTTP 429 冷却切换、mtime 免重启热换，以及**回包 TTL 与局势反转过时拦截器**（无 Key 时 0 延迟回退本地军师）。

### 七、上线交付四条硬门槛
1. **实机 & WebGL 真实出包验收**：无头构建 `Errors=0 Warnings=0`，核验小游戏首包 ≤ 4 MiB、风格热切与分城按需下载门禁无 404/无白块，所有新界面必须真包实跑截屏验收。
2. **真实渠道 SDK 与验单闭环**：通过 `GAME_AUTH_MODE=sandbox|prod`、`GAME_PAY_MODE=sandbox|prod` 环境变量切换沙箱与微信/抖音/Steam/苹果谷歌真实鉴权、幂等回调验签、退款回滚及免广卡核验。
3. **公网生产部署加固**：提供 TLS/WSS 反代（Nginx/Caddy）与 `docker-compose.yml` 编排、持久化定时备份恢复脚本、HTTP/WS IP+账号令牌桶限流、连接数与包体上限及防重放审计日志。
4. **全栈自动化与联调实证**：单元测试、服务端测试与 `tools/run-sync-checks.ps1` 全绿留档。

### 八、`xuanming-ui-1to1-fidelity` 横竖屏独立 1:1 UI + 每 UI 独立锚点 + `SpriteAtlas V2` 图集模式
1. **阶段 A（母图定稿）**：无图必先用本地 Codex（`gpt-image-2.6-sunburst / max`）定稿；**横屏版（`1920×1080` / 弹窗 `1680×944`）与竖屏版（`1080×1920` / 弹窗 `960×1568`）严格分开独立制作**，透明弹窗四角 `alpha == 0`、零错字。
2. **阶段 B（同源三件套直切）**：严禁另画空框！从定稿母图原位掏空 `shell_empty.png`（静态外框 `max_diff == 0`）、原位直切 `slices/*.png` 与 Lanczos3 预缩 Icon（清理 `alpha <= 3` 脏点），输出含**每 UI 显式锚点契约（`anchorMin / anchorMax / pivot / safeArea`）**的 `layout.landscape.json` / `layout.portrait.json` 与 `qa_composite.png` 预检。
3. **阶段 C（`SpriteAtlas V2` 合批 + `scale = 1.000` 实机并排硬验收）**：
   - 高频图标、按钮、页签统一按主题打入 **Unity `SpriteAtlas V2`**（`Padding >= 4px`、`Allow Rotation = Off`、`Tight Packing = Off`、禁 Mipmap、平台 ASTC/WebGL 压缩，经 `IPreprocessBuildWithReport` 自动生成，`shell_empty.png` 大底壳独立分层不挤占 2048 图集）；
   - Unity 中按 `1920×1080` / `1080×1920` 独立 `CanvasScaler`（`scale = 1.000`）与显式锚点落位，每个界面必须输出 **实机截屏 vs 定稿预览母图并排对照**，不一致处修到完全一致为止。

### 九、模型分工与本地 Codex 2D / 本地 Tripo 3D / 2D 骨骼规范（原 OpenAI API Key 已删除）
1. **Gemini**：负责全部架构、协议、C#/Go 代码、`SpriteAtlas V2` 与横竖屏 1:1 UI 装配、分包门禁、编译与自动化测试（严守第 1 节不改移动同步与战斗代码边界）。
2. **2D 作图（统一走本机已登录 Codex CLI，`gpt-image-2.6-sunburst` + `max`）**：
   - 原 OpenAI API Key 已删除，不再依赖任何外部明文 Key；统一调用 `%LOCALAPPDATA%\DaoGameImageApi\Invoke-ImageApi.ps1 -ForceCodexFallback`（或仓内脚本，换新电脑只需 `codex login` 一次即可无缝出图）。
   - **每次作图必须诚实汇报四项来源**：① 实际生成通道（`本地已登录 Codex 账号 · local_codex_cli`）；② 实际请求模型与画质（`gpt-image-2.6-sunburst / max`）；③ 实际传入参考图路径；④ 成图与 `.generation.json` 回执路径。
   - 若本机 Codex 未登录/不可用（返回码 `2`），立即停止生图并贴出纯功能中文需求正文交手动 Codex 窗口（只作图切图，不夹带引擎/协议术语）。
3. **3D 模型与 2D 骨骼**：3D 新资产优先调用本机已安装的 **Tripo**，支持换贴图的直接换贴图，不支持的保持原样；2D/2.5D 角色优先走 **2D 骨骼动画** 一套骨骼多风格换肤。

### 十、规范随仓落盘与每完成一个功能立即 Commit + Push（换机无缝接续）
1. 本规范同步维护于 [AGENTS.md](AGENTS.md)、[README.md](README.md) 与 [HANDOFF_PROGRESS.md](HANDOFF_PROGRESS.md)。
2. 在用户授权自动推送的开发流中，每完成一个独立功能、UI/美术接入或文档更新并通过编译与测试核验后，立即正常 `git add`、`git commit` 与 `git push`（有子模块变动时先推子模块及确认 `git lfs status` 零残留，再推主控仓指针；严禁 `force push` / `reset --hard` / 提交明文 Key），核验远端 `origin/main` SHA 后向用户清晰汇报本次全部改动项。

---

## 3. 本项目 5 维度优化优先调用的 GameDev Skills 与四大品质门禁

> 全部 38 仓游戏开发 Skills（来源 `https://github.com/luyuan-cpp/gamedev-agent-skills-list`）与 `xuanming-ui-1to1-fidelity`、`manage-sprite-atlas` 已统一安装至 Codex (`~/.codex/skills`)、Claude Code (`~/.claude/skills`)、Antigravity (`~/.gemini/config/skills`)、Copilot (`~/.copilot/skills`) 与 `~/.agents/skills`，总路由 **`gamedev-skills-hub`**。

| 优化维度 | 强制优先调用 Skills | 核查与交付证据 |
|---|---|---|
| **① 代码、联机、性能与安全** | `claude-code-game-studios`、`unity-csharp-scripting`、`unity-build-pipeline`、`optimize-web`、`manage-sprite-atlas`、`multiplayer-networking`、`game-arch-patterns`、`game-perf-patterns`、`gamedev-perf-profile`、`gamedev-security-audit`、`gamedev-soak-test` | 零 GC 热路径、`SpriteAtlas V2` 合批、WebGL 首包 ≤ 4 MiB、防刷限流、`run-sync-checks.ps1` 全绿 |
| **② 策划与数值平衡** | `gamedev-balance-check`、`level-design`、`ai-behavior-trees-utility-ai`、`game-ai`、`gamedev-launch-checklist` | Python 蒙特卡洛 5,000–10,000 局仿真报告落盘 `docs/`、零 P2W 与反打卡核验 |
| **③ UI / UX、横竖屏锚点与 1:1 还原** | `xuanming-ui-1to1-fidelity`、`manage-sprite-atlas`、`game-ui-workflow`（全套 8 件）、`game-ui-ux`、`ui-ux-pro-max`、`create-ui`、`optimize-text-mesh-pro` | 横/竖屏独立母图 → 同源三件套 `max_diff == 0` → `scale = 1.000` 实机截屏并排对照 + 胶囊安全区全绿 |
| **④ 角色、2D 骨骼/Tripo 与特效** | `spine-animation-ai`、`sprite-gen`、`unity-animation`、`sprite-editor`、`pixelfx`、`pixelcore`、`create-vfx-effects`、`create-game-assets` | 2D 骨骼多风格换肤、核心动作 4 段节奏与受击反馈、蓝晶糖果水泡与十字水花高辨识度 |
| **⑤ 场景、手感、相机与音频** | `dream-loop`、`craft-game-floors`、`game-feel`、`camera-systems`、`shader-programming`、`configure-2d-pixel-perfect`、`audio-design`、`optimize-audio`、`route-audio-to-mixer-groups` | `.dream-loop/target.png` 三层明度分离、零重复高清地砖、`AudioMixer` 分贝总线与 3–5% 随机音高 |

### 全部 38 个必装游戏开发仓库与 96+ 核心直装清单

- **一站式全流程 (5)**：`Donchitos/Claude-Code-Game-Studios`、`gamedev-skills/awesome-gamedev-agent-skills`、`htdt/godogen`、`nexu-io/opengame`、`OpenDCAI/GameFactory-3A`
- **游戏 UI 专项 (5 + 本机必装)**：`xuanming-ui-1to1-fidelity`、`majidmanzarpour/threejs-game-skills`、`guiguiyan930-source/game-ui-design-workflow`、`zimo-xiao-zheng/godot-ui-integration`、`winyunq/UnrealMotionGraphicsMCP`、`nextlevelbuilder/ui-ux-pro-max-skill`
- **场景与 3D 资产 (6)**：`arjun988/blender-skills`、`EL4CTEO/blender-skills`、`scenario-labs/skills`、`achimala/dream-loop`、`sixtysevenlf/dsh-blender-plugin`、`viettranx/3dviz-pro-max`
- **角色/动画/特效 (7)**：`patch-gg/pixelfx`、`aldegad/sprite-gen`、`xikhar/pixelcore`、`danielwh2/sprite-stacking`、`GenielabsOpenSource/spine-animation-ai`、`with-pebbly/aseprite-ai-artist`、`majidmanzarpour/blender-game-skills`
- **客户端 & 引擎直连 (9)**：`IvanMurzak/Unity-MCP`、`Besty0728/Unity-Skills`、`Unity-Technologies/skills`（含 `manage-sprite-atlas` / `optimize-web` / `optimize-text-mesh-pro`）、`Unity-Technologies/unity-agent-plugin`、`EpicGames/unreal-engine-skills-for-claude-code-plugin`、`quodsoler/unreal-engine-skills`、`thedivergentai/Game-Dev-Agentic-Skills`、`jame581/GodotPrompter`、`op7418/guizang-game-skill`
- **服务器与多人联机 (6)**：`FlameskyDexive/Legends-Of-Heroes`、`ShrugYu/game-client-to-server-reverse`、`HermeticOrmus/claude-code-game-development`、`colyseus/skill`、`sickn33/antigravity-awesome-skills`、`alirezarezvani/claude-skills`
