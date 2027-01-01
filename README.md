# 《灵葫大作战 / QQ 堂 Unity 跨端重制版》（qqtang-unity）

Unity 7.0 (`7000.0.0b2`) 跨平台 2.5D 客户端 + 原版协议 100% 兼容 Go 实时联机战斗服（`server/`）+ 独立零数值良心商业化微服务（`services/commerce/`）。

> **总纲与交接入口**：完整 10 项全栈架构、UI 1:1 流水线与红线规范见 [AGENTS.md](AGENTS.md)，战斗/UI 协作职责边界见 [CLAUDE.md](CLAUDE.md)，跨电脑开发进度与回执台账见 [HANDOFF_PROGRESS.md](HANDOFF_PROGRESS.md)。
> **零二进制/零密钥入库声明**：本仓库仅保存源码、JSON 配置、脚本与 Markdown 文档，**不包含任何 `.png` / `.wav` / `.map` / `.exe` 二进制文件或明文 API Key**（见 [.gitignore](.gitignore) 与 [docs/ART_FALLBACK_POLICY.md](docs/ART_FALLBACK_POLICY.md)）。

---

## 仓库结构（全部采用相对路径，换机即用）

```text
qqtang-unity/
├── AGENTS.md                     全量 10 项开发规范、体验红线、UI 1:1 与 38 仓 GameDev Skills 总纲
├── CLAUDE.md                     战斗同步只读/冻结边界（Claude Code 负责同步手感，Gemini 负责 UI 与局外活动）
├── HANDOFF_PROGRESS.md           换电脑无缝接续进度、已完成项核查、生图回执与待办台账
├── config/                       一端三风格、分城按需分包与免费大模型免重启热换配置
│   ├── theme_build_config.json   默认优先首包风格（≤4 MiB）、横竖屏独立分辨率与 SpriteAtlas V2 规范
│   ├── theme_catalog.json        dao_q / native / coc_cartoon 三套独立美术风格清单与脚底根点契约
│   ├── city_pack_catalog.json    主城首包内置 + 分城（水乡/雪域/机关工坊/夺宝秘境）按需下载校验清单
│   └── free_llm_providers.json   多源免费大模型（Groq/Cerebras/Gemini/OpenRouter :free/Ollama）热换与防过时配置
├── server/                       Go 原版协议 100% 兼容多人联机战斗服（74 条 TCP 指令 + QQTPPP UDP + judged_rounds）
├── services/commerce/            独立零数值良心商业化 Go 服务（1 局试穿/8.5 折缺口补齐包/好友赠礼/永不过期手记/Docker）
├── client/                       Unity 2.5D 跨端客户端工程
│   ├── Assets/Scripts/Core/      100% 纯 C# 协议、状态、商业化客户端与原版 9 规则战斗核心（零 UnityEngine 依赖）
│   ├── Assets/Scripts/Unity/     2.5D 正交棋盘渲染、三级美术加载器（ArtAssetResolver）与音频/应用总控
│   │   └── UI/                   1:1 同源切图商业 UI（LoginPanelView / HeroGalleryModalView / ActivityWorkshopModalView / LobbyAndNavView / RoomPanelView / CommerceView / BattleHudAndSettlementView）
│   └── CoreTests/                .NET 10 单元测试（50 项）+ 真服 44 客户端联机/9.6 万步手感对照/5,000 局弱网一致性测试
├── tools/
│   ├── prepare-art-cache.py      一键同步本地美术/45 英雄/v6 1:1 UI 切片/糖果水泡特效/音频/地图缓存（支持 --profile steam|webgl）
│   ├── build-unity-client.ps1    无头构建独立 Windows 64 位客户端
│   ├── start-local-server.ps1    一键构建并拉起本地 Go 联机服务端
│   └── run-sync-checks.ps1       同步与原版手感一致性必跑全量验收套件
└── docs/                         商业化架构、三端适配、界面规范（UI_KIT.md）、5 维度体检与同步一致性测试记录
```

---

## 核心已落地特性

1. **原版 QQ 堂 100% 玩法与协议对齐（零阉割）**：
   - 完整实现 74 条 TCP 协议、`QQTPPP` UDP 实时同步、全部 **20 位经典角色**（毛毛、阿莎、包子、可乐、小虾米、波波丽、火影、小倩、春丽、哪吒、糖果公主、玛利亚、海王子、泰坦、小悟空、精灵伊丹、魔法师泰比、公主克莉丝、战士多吉、杰王子）、**9 大原生战斗规则**、**377 张地图**、7 槽局内道具、8 种变身、180 级段位、商城/合成/锻造/灵宠/家族/伴侣婚礼及 8 种免服离线演武模式。
2. **「凭什么玩我们」差异化亮点与局外活动工坊（零改战斗同步代码）**：
   - **45 英雄零数值同台（[HeroGalleryModalView.cs](client/Assets/Scripts/Unity/UI/HeroGalleryModalView.cs)）**：在 20 位经典角色基础上扩展 **25 位五大名著纯外观高清英雄**（三国、水浒、西游、山海经、封神演义各 5 位），100% `combat_bonus == 0`。
   - **庆典活动与 6 位码创意挑战工坊（[ActivityWorkshopModalView.cs](client/Assets/Scripts/Unity/UI/ActivityWorkshopModalView.cs)）**：主界面、大厅顶栏与等待房间顶栏均可一键打开，支持房间春日主题背景全队共享、玩法与地图组合生成 **6 位校验分享码**（一键复制或发送到房间聊天拉人同图挑战）、以及 **随时可跳过的非阻断新手引导**（边玩边看）。AI 性格、风格热切与分城下载目前只有配置、没有真实效果，界面上先不放入口，接上功能后再加。
3. **预览先行 1:1 商业级 UI 与高清实战视觉（`xuanming-ui-1to1-fidelity`）**：
   - 标题主界面（预留微信/抖音小游戏右上胶囊安全区）、45 英雄全图鉴弹窗（`1920×1080` 独立 `CanvasScaler` + `1680×944` `scale = 1.000` 同源切片，静态外框 `max_diff == 0`）、实时对局顶底商业翠玉鎏金 HUD、左右锦鲤荷塘庭院侧景、亮泽蓝晶糖果水泡与青金十字水花爆炸、高辨识度局内道具图标均已按定稿靶图 1:1 落地并实机 1080p 截屏核验。

---

<!-- multiplatform-targets:start -->
## 全主流热门平台支持目标与一端三风格 / 主城优先分包架构

1. **3 大运行时底座 + `IPlatformService` 统一解耦**：
   - **PC / 桌面端（Windows / macOS）**：Steam（含 Steam Deck）、WeGame、Epic、TapTap PC、itch.io（键鼠 + 手柄双输入，16:9 / 16:10 安全区）。
   - **原生移动端（Android / iOS / HarmonyOS NEXT）**：TapTap、好游快爆、B 站、4399、App Store、Google Play、主流安卓商店与鸿蒙原生（触控摇杆、`SafeAreaFitter` 刘海/折叠屏避让、ASTC 压缩）。
   - **WebGL / WASM 小游戏与网页端**：微信（`wx.*`）、抖音（`tt.*`）、快手、QQ、B 站、支付宝、快游戏及 Discord Activities、YouTube Playables、Poki、CrazyGames、Telegram Mini Apps（统一 **WSS / HTTPS** + CORS 预检放行，严控首包 ≤ 4 MiB）。
   - **主机平台预留**：Switch（含 Switch 2）、PS5、Xbox Series X|S 统一手柄与 `EventSystem` 焦点导航。
2. **一端三风格配置驱动换皮 + 主城首包优先/分城按需分包下载**：
   - 通过 [config/theme_build_config.json](config/theme_build_config.json) 与 [config/theme_catalog.json](config/theme_catalog.json) 管理 `dao_q`（道家 Q 版国风）、`coc_cartoon`（欧美明亮卡通奇幻原创风）、`native`（经典糖果王国原生高清风）三套视觉；2D/2.5D 角色优先走 **2D 骨骼动画** 多风格换肤，3D 资产优先检测调用本地 **Tripo** 或直接换贴图，三套风格脚底根点（`pivotY = 0.09375`）与棋盘判定 100% 对齐。
   - **首包仅打入默认优先风格的 1 套主城资源包（`city_main` ≤ 4 MiB）**；其余风格与未开启分城（[config/city_pack_catalog.json](config/city_pack_catalog.json)）均按需下载、SHA-256 校验通过后热切换/进图，缺键自动回退默认风格零白块。
   - **横竖屏两套 UI 独立制作 + 每 UI 显式定锚点 + `SpriteAtlas V2` 图集 Icon 模式**：横屏 `1920×1080`（弹窗 `1680×944`）与竖屏 `1080×1920`（弹窗 `960×1568`）分别独立出母图、同源直切三件套与显式锚点 `layout.json`，高频图标与按钮打入 `SpriteAtlas V2`（`Padding >= 4px`、禁旋转、禁 Tight Packing、禁 Mipmap）。
<!-- multiplatform-targets:end -->

<!-- fair-monetization-design:start -->
## 游戏体验四条硬红线与高转化良心商业化（不肝、不氪、不像上班、随时玩）

1. **体验四条硬红线**：① **不像上班**（零定点领体力、零强制每日一条龙、零滚服战力榜）；② **不氪**（硬约束 `combat_bonus == 0`，零数值售卖、零概率抽卡赌数值）；③ **不肝**（3 分钟紧凑爽局随时玩随时停，久不上线不掉队）；④ **过审零风险**（无版号小游戏物理隐藏真钱内购与赠礼，激励广告按端门控）。
2. **按端分层变现与转化三板斧（`services/commerce/`）**：
   - **PC / 主机端**：低价买断本体 +「房主买断、全队共享」DLC；
   - **小游戏 / 网页端**：零强制插屏广告，仅周限额自愿激励视频 + 一次性低价**「永久免广告特权卡」**；
   - **全平台纯外观直购**：角色皮肤、0 数值同屏陪伴灵宠（全员送免费默认宠物）、水泡/水花皮肤、入场与结算演出、名片与房间主题；支持 **1 局免费试穿**、**Steam 式缺口 8.5 折补齐礼盒**、**好友纯外观赠礼（退款精准回收）**、**永不过期游历手记书架** 与 **开黑房间主题全队共享**。
<!-- fair-monetization-design:end -->

<!-- fullstack-dev-workflow:start -->
## 快速开始、本地 Codex 生图与换电脑无缝接续

1. **换新电脑一键拉取与准备**：
   ```powershell
   git clone --recurse-submodules https://github.com/luyuan-go/qqtang-unity.git
   cd qqtang-unity
   codex login
   python tools/prepare-art-cache.py --profile steam
   ```
2. **模型分工与本地 Codex 作图规范（原 OpenAI API Key 已删除）**：
   - 架构、协议、C#/Go 代码、UI 1:1 接线、编译与自动化测试由 **Gemini** 负责（严守不改移动同步与战斗代码红线）。
   - 所有 2D 原画与横/竖屏 UI 预览母图统一通过**本机已登录 Codex CLI**（`%LOCALAPPDATA%\DaoGameImageApi\Invoke-ImageApi.ps1 -ForceCodexFallback`，锁定 `gpt-image-2.6-sunburst` + `max` 最高画质）生成，落盘 `.generation.json` 回执并如实汇报四项来源；无原画/无预览图模块必须先出预览图定稿，再按母图同源 1:1 切图落地。
3. **编译、本地联调与必跑同步一致性核验**：
   ```powershell
   # 1. 核验同步代码指纹状态（纯 UI 改动下指纹保持既有 PASS）或跑全量 5 分钟一致性套件
   powershell -ExecutionPolicy Bypass -File tools/run-sync-checks.ps1 -Status
   dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --unit-only

   # 2. 无头编译 Windows 64 位客户端（要求 Errors=0 Warnings=0）
   powershell -ExecutionPolicy Bypass -File tools/build-unity-client.ps1 -SkipArtPrepare

   # 3. 启动本地联机服务端（或直接双击客户端体验离线单人演武与 45 英雄图鉴/6 位码工坊）
   powershell -ExecutionPolicy Bypass -File tools/start-local-server.ps1
   ```
<!-- fullstack-dev-workflow:end -->
