# 《灵葫大作战》（qqtang-unity）跨机开发进度与交接总台账（HANDOFF_PROGRESS）

> **用途**：确保任意新开 AI 窗口或更换新电脑执行 `git clone --recurse-submodules` + `codex login` 后，无需依赖本机临时上下文即可 100% 按同一套高标准无缝接续开发。全部路径均为仓库相对路径。

---

## 一、已核实完成的基础设施与核心模块（直接复用，跳过重复搭建）

1. **GitHub 仓库与零二进制膨大治理**：
   - 远端仓库：`https://github.com/luyuan-go/qqtang-unity.git`（`main` 分支）。
   - `.gitignore` 已强制拦截全部大体积二进制（`.png` / `.wav` / `.map` / `.exe` / `local-runtime/` / `StreamingAssets/ArtCache/`），代码仓体积纯净轻巧，无历史大包袱，天然契合微信/抖音小游戏首包 ≤ 4 MiB 约束。
2. **全量 38 仓 GameDev Skills + 专项 UI / 图集 Skills**：
   - `gamedev-skills-hub`（38 仓 96+ 核心直装技能）、`xuanming-ui-1to1-fidelity`（商业 UI 1:1 零偏差三阶段流水线）、`manage-sprite-atlas`（Unity `SpriteAtlas V2` 预构建合批）、`dream-loop` 等均已在四端安装就绪。
3. **原版 QQ 堂 100% 玩法对齐与实时联机底座（冻结保护区，严禁 UI 任务越界修改）**：
   - `server/`（Go 74 条 TCP 指令、`QQTPPP` UDP、`judged_rounds` 裁决同步）与 `client/Assets/Scripts/Core/Battle/`（原版帧级移动、6px 拐角滑移、500~600ms 穿泡窗、9 大原生规则、377 张真实地图、7 槽局内道具、8 变身、BOSS 探险）已 100% 对齐并通过 `tools/run-sync-checks.ps1`（`Code: 82c1e26abb28`，`live 17/17`、`unit 50/50`、`server 1555/1555`、`walks 96,000`、`rounds 5,000` 全部 `PASS`）。
4. **独立良心商业化微服务（`services/commerce/` + `CommerceView.cs`）**：
   - 已落地零数值约束（`combat_bonus == 0`）、灵石钱包、1 局免费试穿、Steam 式缺口 8.5 折自动抵扣礼盒、好友纯外观赠礼（含退款精准回收位图）、永不过期游历手记通行证与 `docker-compose.yml` 容器编排。
5. **45 位高清角色全量重制（零 `% 4` 复用、零数值加成）**：
   - **经典 QQ 堂 20 位原版角色**（`RoleId 1..11, 13..16, 18..22`）+ **五大名著 25 位纯外观角色**（三国、水浒、西游记、山海经、封神演义各 5 位），共 `1,080` 张高清立绘/头像/四向待机/四向跑动/被困水泡序列帧（脚底根点统一锁定 `pivotY = 0.09375`）。

---

## 二、本轮（2026-12-29）新增与改动明细（严格只改 UI、局外活动工坊、配置与规范文档，零改移动同步/战斗代码）

### 1. 纯 UI 1:1 升级与局外活动/工坊扩展（`client/Assets/Scripts/Unity/UI/`）
- **新增 [client/Assets/Scripts/Unity/UI/HeroGalleryModalView.cs](client/Assets/Scripts/Unity/UI/HeroGalleryModalView.cs)**：
  - 基于定稿透明母图 `preview-03-hero-gallery-modal-1080p.png`（`1680×944` RGBA，四角 `alpha == 0`）同源掏空 `gallery_shell_empty.png`（静态外框 `max_diff == 0`）与原位切片，挂载于独立 `1920×1080` `CanvasScaler`（`scale = 1.000`），支持 `全部45 / 经典20 / 三国5 / 水浒5 / 西游5 / 山海经5 / 封神5` 7 页签筛选、全身立绘石台展示与零数值一键出战切换。
- **新增 [client/Assets/Scripts/Unity/UI/ActivityWorkshopModalView.cs](client/Assets/Scripts/Unity/UI/ActivityWorkshopModalView.cs)**：
  - 严格遵循「只改 UI 和加局外活动，不碰任何移动同步、技能与战斗代码」，复用同源 `1680×944` 雕花鎏金壳体（`scale = 1.000`），集成四大局外玩法模块：
    1. **庆典活动（零打卡·永不过期）**：房间春日庆典主题全队共享、45 英雄零数值巡礼、永不过期游历手记快捷跳转；
    2. **6 位码创意挑战工坊**：自定义拟人 AI 性格、3 分钟极速爽局/规则预设、挑战地图与异步免费大模型军师开关，确定性生成带校验位的 **6 位分享码**（支持一键复制、解析导入好友/主播分享码、在房间内一键发至房间聊天邀战）；
    3. **一端三风格热切 & 分城按需分包门禁（`ICityPackageGate`）**：可视化管理 `dao_q / native / coc_cartoon` 风格热切与「主城首包内置秒进 + 水乡/雪域/机关/夺宝分城按需校验加载」门禁；
    4. **45 秒零说教非阻断新手引导**：顶部轻气泡 4 步核心循环提示 + 全程随时可点的「老玩家跳过引导」按钮（`PlayerPrefs` 持久化不重复打扰，可随时重温）。
- **升级 [client/Assets/Scripts/Unity/UI/LoginPanelView.cs](client/Assets/Scripts/Unity/UI/LoginPanelView.cs)**：
  - 1:1 对齐定稿 `preview-01-title-screen-1080p.png`：账号选服胶囊移至左上角，右上角完整留空避让微信/抖音小游戏胶囊；底部换装同源雕花展示坞（毛毛/阿莎/孙悟空/关羽 4 快捷卡 + `庆典活动 · 工坊 ▸` + `45英雄全图鉴 ▸` + 立体联机/单人演武双主按钮）。
- **升级 [client/Assets/Scripts/Unity/UI/BattleHudAndSettlementView.cs](client/Assets/Scripts/Unity/UI/BattleHudAndSettlementView.cs)**：
  - 1:1 对齐定稿 `preview-02-battle-gameplay-1080p.png`：顶栏 4 玩家圆框头像 + 蓝/红/绿/粉光泽宝珠 + 雕花鎏金倒计时与地图卷轴名牌 + 右侧安全区菜单圆钮；底栏 4 枚图标化属性胶囊 + 6 枚方框道具槽（`1..6`）+ 立体操作按钮；`BattleBackdropSync` 升级为 `1920×1080` 原生比例渲染左右锦鲤荷塘春日庭院侧景（**零帧级 GC 分配，且未触碰结算逻辑与任何战斗推演类**）。
- **升级 [client/Assets/Scripts/Unity/UI/LobbyAndNavView.cs](client/Assets/Scripts/Unity/UI/LobbyAndNavView.cs) 与 [client/Assets/Scripts/Unity/UI/RoomPanelView.cs](client/Assets/Scripts/Unity/UI/RoomPanelView.cs)**：
  - 大厅顶栏与房间顶栏新增 `庆典活动` 入口；房间角色栏新增 `45英雄全图鉴 ▸` 入口并在本机席位同步展示所选名著纯外观头像（**未改动任何房间开局/协议/同步逻辑**）。
- **升级 [tools/prepare-art-cache.py](tools/prepare-art-cache.py)**：
  - 支持叠加同步本地 `local-runtime/art-staging/qqtang-daoist-remake` 下的 `assets/ui-v6/exported`（1:1 同源 UI 切片）与 `assets/vfx-v6/exported`（亮泽蓝晶糖果水泡、9 帧青金十字水花爆炸、高辨识地面道具与 96px Lanczos3 预缩 HUD 图标，水泡/水花严格保持原尺寸以 100% 兼容商城泡泡皮肤），保留 `--profile steam|webgl` 双档导出。

### 2. 新增一端三风格、分城按需分包与免费大模型热换配置（`config/`）
- [config/theme_build_config.json](config/theme_build_config.json)：默认首包风格 `dao_q`、小游戏首包上限 `4.0 MiB`、横屏 `1920×1080` / 竖屏 `1080×1920` 独立母图分辨率、`SpriteAtlas V2` 参数与 `max_combat_bonus: 0` 红线。
- [config/theme_catalog.json](config/theme_catalog.json)：`dao_q` / `native` / `coc_cartoon` 三套独立风格包清单与统一脚底根点 `pivot_ground_y_norm: 0.09375`。
- [config/city_pack_catalog.json](config/city_pack_catalog.json)：主城首包 `city_main` 与 4 大按需分城包（水乡、雪域、机关推箱、仙窟夺宝）体积及 SHA-256 清单。
- [config/free_llm_providers.json](config/free_llm_providers.json)：零明文密钥的多源免费大模型级联表（`model: "auto"`、`:free` 后缀防扣费守卫、HTTP 429 冷却切换、回包 TTL 过时拦截器与本地军师兜底）。

### 3. 本轮本地已登录 Codex（`local_codex_cli`，请求 `gpt-image-2.6-sunburst / max`）生图资产台账
> 全部原图、提示词、切图脚本与 `.generation.json` 回执保存于本地暂存美术目录 `local-runtime/art-staging/qqtang-daoist-remake/`（不入代码 Git）：
- **已落地并完成 1080p 实机 1:1 对照验收（3 张 UI/实战靶图 + 1 张透明特效道具表）**：
  1. `assets/previews-v6/preview-01-title-screen-1080p.png`（`1680×944` RGB）+ `.generation.json`
  2. `assets/previews-v6/preview-02-battle-gameplay-1080p.png`（`1920×1080` RGB，同步锁定 `.dream-loop/target.png`）+ `.generation.json`
  3. `assets/previews-v6/preview-03-hero-gallery-modal-1080p.png`（`1680×944` RGBA，四角 `alpha == 0`）+ `.generation.json`
  4. `assets/vfx-v6/candy-water-vfx-and-pickups-hd.png`（`1536×1024` RGBA，四角 `alpha == 0`）+ `.generation.json`
- **已按「先画预览图再落地」生成完毕、待审定后 1:1 切图落地（3 张横屏核心界面靶图）**：
  5. `assets/previews-v6/preview-04-lobby-hall-1080p.png`（灵葫堂·联机对战大厅，`1680×944` RGB）+ `.generation.json`
  6. `assets/previews-v6/preview-05-waiting-room-1080p.png`（8 席位联机等待房间，`1680×944` RGB）+ `.generation.json`
  7. `assets/previews-v6/preview-06-match-settlement-modal-1080p.png`（胜负结算透明底弹窗，`1680×944` RGBA，四角 `alpha == 0`）+ `.generation.json`

---

## 三、受测战斗/同步代码零改动证明与构建验证

- **战斗/同步文件零改动校验**：`git diff --name-only -- server/ client/Assets/Scripts/Core/ client/Assets/Scripts/Unity/BattleArena3DView.cs client/Assets/Scripts/Unity/QqtangGameApp.cs client/Assets/Scripts/Unity/UI/BattleTouchControlsView.cs` 输出为空（**0 行改动**）。
- **同步一致性指纹校验（`tools/run-sync-checks.ps1 -Status`）**：当前受测代码指纹保持 **`82c1e26abb28`（`78a7332`）**，对应全量 `RESULT: PASS`（`live 17/17`、`unit 50/50`、`server 1555 passed / 0 failed`、`walks 96,000`、`rounds 5,000`）。
- **Unity 7.0 (`7000.0.0b2`) 无头独立包实编**：`[HeadlessBuilder] Result=Succeeded Errors=0 Warnings=0`。

---

## 四、后续推进路线图（严格按「先定稿预览图 → 同源 1:1 切图 → `SpriteAtlas V2` 合批 → 实机截屏验收」推进）

1. **横屏剩余 3 屏 1:1 同源切图落地**：待 `preview-04`（大厅）、`preview-05`（8 席位等待房间）、`preview-06`（胜负结算透明弹窗）审定确认后，按 `export-v6-1to1-ui.py` 同源直切并接入 `LobbyAndNavView` / `RoomPanelView` 外观层 / `SettlementRoot`（严守不碰房间与战斗同步逻辑）。
2. **竖屏独立 UI（`1080×1920` / 弹窗 `960×1568`）与 `coc_cartoon` 风格预览母图重做定稿**：通过本地已登录 Codex（`Invoke-ImageApi.ps1 -ForceCodexFallback`，`gpt-image-2.6-sunburst / max`）先出齐竖屏版独立母图与 `coc_cartoon` 原创风格预览母图，定稿后导出 `layout.portrait.json`（含显式 `anchorMin/anchorMax/pivot`）与远端主题分包。
3. **Unity `SpriteAtlas V2` 预构建图集流水线与 WebGL 首包 ≤ 4 MiB 实编验收**：按 `manage-sprite-atlas` 规范通过 `IPreprocessBuildWithReport` 自动打包主题 UI/Icon 图集（`Padding >= 4px`、禁旋转、禁 Mipmap），实编 `client/Builds/WebGL` 验证首包体积与分城按需下载全链路。
