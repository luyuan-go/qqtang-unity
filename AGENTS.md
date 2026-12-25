# 《道家 QQ 堂 / 灵葫大作战 Unity 客户端》（qqtang-unity） AI 协作与必装游戏开发 Skills 入口

> 本仓库同时存在详细工程规范 [CLAUDE.md](CLAUDE.md)；代码边界、编译/测试命令及 `server/` 只读约定（唯一例外是“对局同步的新办法”）以 `CLAUDE.md` 为准。

- **技术栈**：Unity 2.5D 客户端 + 只读协议对齐 Go 服务端
- **核心品类**：2.5D 经典泡泡竞技与道家主题换装对战

## 1. 红线与优先级（强制）

1. **优先级**：`本轮用户显式指令 > 本仓规范（README/CLAUDE/AGENTS） > 全局良心商业化与零拒审红线 > 外部 GameDev Skills`。
2. **良心商业化 & 零拒审 & 反「像上班」红线**：严禁 Pay-to-Win 卖数值、概率抽卡赌数值、强制插屏广告、绕过官方支付/个人收款码/外链捐赠；严禁每日签到/定时领体力/日清一条龙打卡焦虑；坚持**有空就玩、随时能停、零数值外显纯外观/永久免广/买断 DLC**。
3. **版本安全**：动手前先看 `git status -sb`，严禁覆盖或回退既有未提交改动；严禁未经用户明确授权执行 `git push` / `git tag`；仓库文档与脚本一律使用相对路径或 `~/.agents/...`，禁止写死本机盘符。
4. **每次改完必跑同步一致性测试（用户 2026-12-22 定）**：不管谁改的、改了什么，改完一定由 **Gemini** 跑一遍 `tools/run-sync-checks.ps1`（约 5 分钟），结果会自动记进 [docs/SYNC_CONSISTENCY_TEST.md](docs/SYNC_CONSISTENCY_TEST.md) 最后的表。动了 `client/Assets/Scripts/Unity/`、`Core/Battle/` 或升级了 Unity 时，还要在游戏里看那份文档第 3 节的 8 条，写进报告旁边的 `screen.md`。两样都交了，再由 **Claude Code** 核实；核实之前不算改完。没通过时不要自己改代码、测试或上限去凑，把结果原样交回 Claude Code。

## 2. 本项目 5 维度优化优先调用的 GameDev Skills

> 所有 38 仓游戏开发 Skills 已统一安装到 **Codex (`~/.codex/skills`)、Claude Code (`~/.claude/skills`)、Antigravity (`~/.gemini/config/skills`)、Copilot (`~/.copilot/skills`) 与 `~/.agents/skills`**；全量仓库缓存位于 `~/.agents/gamedev-skills-repos/`，跨仓检索优先调用总路由 **`gamedev-skills-hub`**。

| 优化维度 | 本项目优先调用 Skills | 核查重点 |
|---|---|---|
| **① 代码、联机与客户端性能** | `claude-code-game-studios`、`unity-csharp-scripting`、`unity-build-pipeline`、`optimize-web`、`multiplayer-networking`、`game-arch-patterns`、`game-perf-patterns`、`gamedev-perf-profile`、`gamedev-soak-test` | GC 热路径、合批/图集、WebGL/IL2CPP 裁剪、服务端输入校验与限体、断线重连与压测/Soak |
| **② 策划文档与数值平衡** | `gamedev-balance-check`、`level-design`、`ai-behavior-trees-utility-ai`、`game-ai`、`gamedev-launch-checklist` | 数值成长曲线、产出/消耗闭环、防退化策略、类人 PvE AI 节奏、反上班合规与上线清单 |
| **③ UI / UX 与字体排版** | `game-ui-workflow`（全套 8 件）、`game-ui-ux`、`ui-ux-pro-max`、`create-ui`、`optimize-text-mesh-pro` | 安全区/小游戏胶囊避让、事件驱动 HUD、手柄/键鼠焦点导航、TMP 字体回退与 1:1 视觉还原 |
| **④ 角色、骨骼动画与特效** | `sprite-gen`、`spine-animation-ai`、`unity-animation`、`sprite-editor`、`manage-sprite-atlas`、`pixelfx`、`pixelcore`、`create-vfx-effects`、`create-game-assets` | 角色骨骼/状态机过渡、SpriteAtlas V2 合批、受击闪白与命中粒子特效、像素/道家 Q 版画风统一 |
| **⑤ 场景、手感、相机与音频** | `game-feel`、`camera-systems`、`shader-programming`、`configure-2d-pixel-perfect`、`audio-design`、`optimize-audio`、`route-audio-to-mixer-groups`、`craft-game-floors`、`input-systems`、`physics-tuning` | 帧率无关指数相机跟随、`trauma^2` 震屏与顿帧、移动端 Shader 精度、AudioMixer 总线与分贝音量滑块 |

## 2.5 成品标杆四大品质门禁（强制，2026-12-10 负责人定）

> **当前定位**：本项目**核心代码逻辑均已实现**，现阶段唯一目标是从“60 分功能 Demo”打磨至**「90 分成品游戏标杆」**。严禁把 38 仓 Skills 仅当“顺手参考”，必须将其作为**强制质量门禁**——没有实机截屏对照、视觉评分卡或 Python 万局仿真数据，一律不得宣称品质过关。

| 品质板块 | 强制绑定 Skills | 核心落地动作（告别程序美术与拍脑袋调表） | 必交过关证据 |
|---|---|---|---|
| **① UI 品质** | `game-ui-workflow`、`game-ui-ux`、`optimize-text-mesh-pro` | 停掉“代码硬拼面板”：先锁 1 页视觉契约（色板/3 级字号/描边/圆角）→ `gpt-image-2.6-sunburst (max)` 3 选 1 定稿 3 张基准母图（大厅/战斗 HUD/结算）→ 同源拆件、9-slice、`SpriteAtlas V2` → 客户端 `scale=1.000` 1:1 落地 | 实机/Editor 截屏与基准母图并排对照 + 安全区/胶囊避让全绿 |
| **② 场景品质** | `dream-loop`、`craft-game-floors`、`shader-programming`、`camera-systems` | 截取现有实机画面生成同构图成品目标图（`.dream-loop/target.png`）→ 强制**三层明度/饱和度分离**（地面远景低饱和，角色/弹幕高对比+脚底投影+边缘光）→ 补环境粒子/水波 Shader + 指数平滑相机 + 色彩分级/暗角 | 优化前后实机截屏对比 + `visual-scorecard` 逐项评分记录 |
| **③ 角色动作与手感** | `spine-animation-ai`/`sprite-gen`、`unity-animation`、`game-feel`、`create-vfx-effects`/`pixelfx`、`audio-design`、`route-audio-to-mixer-groups` | 动作补齐 **4 段节奏**（前摇 → 挤压拉伸爆发帧 → 30–60ms 命中定帧 → 收招缓冲）+ **受击三连击**（0.08s 白闪 Shader + 击退 + 命中粒子 + `trauma^2` 微震 + 弹跳跳字）+ **音效绑定**（3–5% 随机音高、`AudioMixer` 分贝总线与爆发 Ducking） | 关键动作/受击反馈实测分帧截屏或录屏 + `AudioMixer` 总线核验 |
| **④ 策划与数值品质** | `gamedev-balance-check` + 品类 Skill（`roguelike`/`card-game`/`tower-defense`/`rpg`）+ `level-design` | 先定硬体验指标（TTK、单局时长、1/3/5 分钟爽点节奏、主流流派胜率差 ≤ 8%）→ **强制写 Python 蒙特卡洛仿真跑 5,000–10,000 局**抓出退化策略与刮痧/暴毙断点 → 严守反「像上班」与零 P2W 红线 | 可复现 Python 仿真脚本 + 通关率/流派/经济曲线报告落盘 `docs/` |

**单项目 4 步推进闭环**：① 截实机 3 屏定视觉契约与 `target.png` 靶图 → ② 跑 Python 万局仿真调表并补齐动作 4 段手感与 `AudioMixer` → ③ 按靶图 1:1 换装成品 UI 与三层明暗场景 → ④ 真实编译/冒烟/截屏过关并沉淀复用。

<!-- image-gen-2tier-policy:start -->
## 2.6 AI 生图两级自动兜底规范（换任意电脑可用，强制）

- **统一调用入口（跨电脑相对路径优先）**：优先调用 `%LOCALAPPDATA%\DaoGameImageApi\Invoke-ImageApi.ps1`；换新电脑若尚未初始化本机目录，直接调用随仓脚本 `./tools/Invoke-ImageApi.ps1` 或主控工作区 `scripts/Invoke-ImageApi.ps1`（支持 Windows / macOS / Linux，零明文 Key 进仓）。
- **两级自动生图顺序（统一锁定 `gpt-image-2.6-sunburst` + `quality: "max"` 最高质量）**：
  1. **第一顺位（OpenAI API Key）**：优先轮换已配置的 OpenAI API Key（Windows DPAPI 加密密钥库 `keys.dpapi.json` 多 Slot 或跨平台 `$env:OPENAI_API_KEY`），锁定 `gpt-image-2.6-sunburst` + `max` 生成或带参考图编辑；
  2. **第二顺位（本机已登录 Codex 账号自动接管）**：若未配置 API Key 或全部 API Key 失效/无权限/额度耗尽，脚本自动调用本机已登录的 `codex exec`（内置 `image_generation`，按 `gpt-image-2.6-sunburst` / `max` 最高规格出图并校验 PNG 透明通道与文件头），直接落盘目标 PNG 与 `.generation.json` 回执；
  3. **最终兜底**：仅当 API Key 与本机 `codex login` 均不可用（返回码 `2`）时停止生图，输出纯功能中文需求正文手动交接 Codex；严禁静默降档画质或用其他低档生图冒充。
- **换电脑无缝恢复**：在新电脑只需任选其一——① 配置 `$env:OPENAI_API_KEY` / `Manage-Keys.ps1`；或 ② 执行一次 `codex login` 登录本地 Codex 账号——即可直接无缝生图。
- **每次作图必须诚实汇报四项来源**：① 实际生成通道（`OpenAI API Key · Slot N / masked` 或 `本地已登录 Codex 账号 · local_codex_cli`，严禁混淆）；② 实际调用模型与画质；③ 实际传入参考图；④ 成图与 `.generation.json` 回执路径。
<!-- image-gen-2tier-policy:end -->

## 3. 必装游戏开发专项 Skills 清单（38 仓全量，来源于 `luyuan-cpp/gamedev-agent-skills-list`）

- **来源仓库**：`https://github.com/luyuan-cpp/gamedev-agent-skills-list`
- **换电脑一键装齐**（在主控工作区根目录运行，自动克隆全部 38 仓到 `~/.agents/gamedev-skills-repos/` 并同步 96 项核心直装 + `gamedev-skills-hub` 到 Codex / Claude Code / Antigravity / Copilot）：
  ```powershell
  pwsh -NoProfile -File scripts/install-gamedev-skills.ps1
  ```

### 全部 38 个必装游戏开发仓库明细

| 分类 | 仓库 | 核心覆盖 |
|---|---|---|
| **一站式全流程 (5)** | `Donchitos/Claude-Code-Game-Studios` | 49 岗位 Agent + 78 工作流 Skill + 14 条分目录规则（Gameplay/Networking/UI/AI/Shader） |
| | `gamedev-skills/awesome-gamedev-agent-skills` | 79 细分 Skill + 智能路由（12 引擎 + 手感/UI/音频/相机/Shader/AI/类型模板） |
| | `htdt/godogen` | `engine-guide` + `asset-gen`（2D/3D/音频资产生成） |
| | `nexu-io/opengame` | 跨 20+ Agent 游戏模板与 3C/动画/美术 Skill |
| | `OpenDCAI/GameFactory-3A` | 3A 角色/场景/绑定/动作/VFX 全链路 QA 与生成 |
| **游戏 UI 专项 (5)** | `majidmanzarpour/threejs-game-skills` | 10 个 Three.js 游戏 UI/画面/VFX/移动端适配/QA Skill |
| | `guiguiyan930-source/game-ui-design-workflow` | 8 个中文游戏 UI 垂直工作流 Skill（PRD→规范→页生成→组件拆解→切图图集） |
| | `zimo-xiao-zheng/godot-ui-integration` | 设计稿转 Godot UI 与运行时视觉一致性比对 |
| | `winyunq/UnrealMotionGraphicsMCP` | UE5 UMG 界面与 HLSL 材质 MCP + Skill |
| | `nextlevelbuilder/ui-ux-pro-max-skill` | 通用 UI/UX 配色、排版层级与设计系统补强 |
| **场景与 3D 资产 (6)** | `arjun988/blender-skills` | 94 个 Blender 专家 Skill + `blender-director` |
| | `EL4CTEO/blender-skills` | 28 个 CI 验证 Blender 5.3 生产级 Skill |
| | `scenario-labs/skills` | 风格统一贴图/场景道具/音频/3D 资产与 DCC 管线 |
| | `achimala/dream-loop` | Blender + 生图 + Critic 多轮自检 3D 场景 |
| | `sixtysevenlf/dsh-blender-plugin` | GUI Blender 建模与事务回滚配方库 |
| | `viettranx/3dviz-pro-max` | 交互式 Three.js / Blender 3D 场景构建 |
| **角色/动画/特效 (7)** | `patch-gg/pixelfx` | 244 个代码驱动像素风游戏特效与编写 Skill |
| | `aldegad/sprite-gen` | 2D 角色精灵表与动画图集（分状态行/去底/切帧） |
| | `xikhar/pixelcore` | 分层动态光照像素风角色/动画/场景/UI |
| | `danielwh2/sprite-stacking` | 四视图像素角色转可旋转伪 3D 堆叠精灵 |
| | `GenielabsOpenSource/spine-animation-ai` | Spine 2D 角色骨骼自动绑定与动作生成 |
| | `with-pebbly/aseprite-ai-artist` | 直连 Aseprite 绘制像素角色与帧动画 |
| | `majidmanzarpour/blender-game-skills` | 概念图转可绑定 3D 游戏角色 |
| **客户端 & 引擎直连 (9)** | `IvanMurzak/Unity-MCP` | Unity Editor 直连 MCP + CLI + PlayMode 闭环测试 |
| | `Besty0728/Unity-Skills` | Unity 自动化 Skill 套件（权限分级/`dryRun`/失败回滚） |
| | `Unity-Technologies/skills` | **Unity 官方** 37 个生产级 Skill（WebGL 优化/SpriteAtlas/TMP/音频/UI/QA） |
| | `Unity-Technologies/unity-agent-plugin` | **Unity 官方** Agent 插件索引（`using-unity`） |
| | `EpicGames/unreal-engine-skills-for-claude-code-plugin` | **Epic 官方** UE5 MCP 与工具集 Skill |
| | `quodsoler/unreal-engine-skills` | 31 个 UE5 C++ 专项 Skill（GAS/Replication/多线程/UMG） |
| | `thedivergentai/Game-Dev-Agentic-Skills` | 184 个 Godot 4.7+ 与 Bevy ECS 玩法蓝图 Skill |
| | `jame581/GodotPrompter` | 70 个 Godot 4.x 架构与编码规范 Skill |
| | `op7418/guizang-game-skill` | 中文 3D 浏览器动作游戏端到端 Skill |
| **服务器与多人联机 (6)** | `FlameskyDexive/Legends-Of-Heroes` | ET 10（.NET 10 + Unity）双端实战与 YAML/AI Bridge Skill |
| | `ShrugYu/game-client-to-server-reverse` | 从 Unity/UE/Cocos 客户端反推协议并生成服务端 |
| | `HermeticOrmus/claude-code-game-development` | 跨引擎多人网络/游戏架构/性能/AI/特效插件 Skill |
| | `colyseus/skill` | Colyseus v0.18 房间制多人后端官方 Skill |
| | `sickn33/antigravity-awesome-skills` | 通用后端/工程超大索引（落盘 `CATALOG.md` 按需检索，**禁整仓盲装**） |
| | `alirezarezvani/claude-skills` | 工程与后端架构技能库（落盘 `engineering/` 按需检索） |

### 三端直装 96 项核心 GameDev Skills 汇总

- **聚合总路由与工作室规则（4）**：`gamedev-skills-hub`（38 仓总索引）、`claude-code-game-studios`（14 规则 + 49 岗位 + 78 技能）、`gamedev-router`、`unity-mcp`
- **跨引擎核心学科与玩法类型（19）**：`ai-behavior-trees-utility-ai`、`audio-design`、`camera-systems`、`create-game-assets`、`game-ai`、`game-feel`、`game-ui-ux`、`input-systems`、`level-design`、`physics-tuning`、`procedural-gen`、`save-systems`、`shader-programming`、`steam-publish`、`roguelike`、`card-game`、`tower-defense`、`rpg`、`create-vfx-effects`
- **Unity 官方与高星实战（24）**：`unity-animation`、`unity-build-pipeline`、`unity-csharp-scripting`、`unity-input-system`、`unity-navmesh`、`unity-physics`、`unity-scriptableobjects`、`unity-tilemap-2d`、`optimize-web`、`manage-sprite-atlas`、`optimize-text-mesh-pro`、`optimize-audio`、`route-audio-to-mixer-groups`、`craft-game-floors`、`create-ui`、`project-auditor-fixes`、`configure-2d-pixel-perfect`、`sprite-editor`、`implement-in-app-purchases`、`instrument-game-telemetry`、`build-multiplayer-game`、`using-unity`、`unity-skills`、`unity-yaml-editing`
- **Unreal Engine 5（14）**：`unreal-mcp`、`unreal-skill`、`ue-networking-replication`、`ue-gameplay-abilities`、`ue-actor-component-architecture`、`ue-async-threading`、`ue-ui-umg-slate`、`umg-mcp-authoring`、`umg-material-mcp`、`unreal-behavior-trees`、`unreal-cpp-gameplay`、`unreal-enhanced-input`、`unreal-niagara`、`unreal-packaging`
- **游戏 UI / 美术 / 动画 / 特效 / Web（25）**：`game-ui-workflow`、`game-ui-product-design`、`game-ui-specification`、`game-ui-page-generator`、`game-ui-extension`、`game-ui-component-breakdown`、`game-ui-sprite-sheet-splitter`、`game-ui-asset-pipeline`、`ui-ux-pro-max`、`godot-ui-integration`、`asset-gen`、`engine-guide`、`pixelfx`、`sprite-gen`、`pixelcore`、`sprite-stacking`、`spine-animation-ai`、`blender-image-to-3d`、`dream-loop`、`blender-modeling`、`3dviz-pro-max`、`guizang-game-skill`、`threejs-game-director`、`threejs-aaa-vfx-builder`、`threejs-qa-release`
- **多人联机与工作室质量门禁（10）**：`multiplayer-networking`、`game-arch-patterns`、`game-perf-patterns`、`game-client-to-server-reverse`、`colyseus-multiplayer`、`gamedev-balance-check`、`gamedev-perf-profile`、`gamedev-security-audit`、`gamedev-soak-test`、`gamedev-launch-checklist`
