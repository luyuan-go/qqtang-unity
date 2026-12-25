# CLAUDE.md — QQTang Daoist Unity Client (Three-Platform Remake)

> **Detailed handoff & engineering backlog**: read [docs/HANDOFF_CLAUDE_CODE.md](docs/HANDOFF_CLAUDE_CODE.md) and [docs/THREE_PLATFORM_ARCHITECTURE.md](docs/THREE_PLATFORM_ARCHITECTURE.md) first before making changes.

## Hard Constraints (NEVER Violate)

1. **DO NOT modify anything under `server/`, with one exception**: judged rounds (approved by the user on 2026-12-22).
   - `server/` is the Go QQTang protocol-compatible server (authoritative reference). `server/internal/game/battleengine/` and everything else stay read-only.
   - The exception: `server/internal/server/probe/judged_round.go` and its entry points, where the server numbers, forwards and stores battle messages so that every client judges for itself. It is off by default (`judged_rounds.enabled`), and with it off the original client must be served exactly as before. See [docs/HANDOFF_CLAUDE_CODE.md](docs/HANDOFF_CLAUDE_CODE.md), "对局同步的新办法".
   - Verify before every commit: `git diff --name-only -- server/` MUST be empty unless you worked on judged rounds.
2. **ZERO media or binary files in Git**.
   - NEVER commit `.png`, `.jpg`, `.wav`, `.ogg`, `.mp3`, `.map`, `.exe`, `.dll`, or anything under `local-runtime/`, `client/Assets/StreamingAssets/ArtCache/`, or `client/Assets/StreamingAssets/LocalMaps/`.
   - Local art & maps are synced on demand by `tools/prepare-art-cache.py` from:
     - Daoist custom art source: companion repo `qqtang-daoist-remake` (set `$env:QQTANG_DAOIST_ART_DIR`, place sibling `../qqtang-daoist-remake`, or auto-fetch from GitHub `luhailong-java/qqtang-daoist-remake`)
     - Optional original QQTang reference client: set `$env:QQTANG_ORIG_CLIENT_DIR` or place under `$HOME/Downloads/.../QQTang-Local/runtime/client-patched`
3. **Three-Platform Compatibility (PC + Android/iOS + WeChat/Douyin MiniGame WebGL)**.
   - Keep `client/Assets/Scripts/Core/` 100% pure C# with **zero UnityEngine dependencies** (must compile & pass under .NET `CoreTests` and Unity IL2CPP/WebGL).
   - Keep pure-C# GBK (`GbkCodec.cs` / `LegacyTextEncoding`) — do NOT depend on `System.Text.Encoding.CodePages` or `I18N.CJK`.
   - Keep `BattleArena3DView` on Orthographic 2.5D shared-material `SpriteRenderer` (no 3D primitive Cubes/Spheres/Cylinders, no per-tile `new Material()`).
4. **After every change: the sync consistency test** (the user's rule of 2026-12-22). A change is only done once Gemini has run `tools/run-sync-checks.ps1` on exactly this code and Claude Code has verified the result. What is tested and how, how to hand over, how to verify, and the log of all runs: [docs/SYNC_CONSISTENCY_TEST.md](docs/SYNC_CONSISTENCY_TEST.md).
   - Claude Code: at the start of a session look at the table at the end of that document. A row with an empty last cell is yours to verify (its section 5) before other work. After a change of your own, hand it over to Gemini for the test and say so to the user.
   - Never weaken a test, a limit or a comparison to make a run pass.

## Team Ownership Split (Claude Code vs Gemini — Avoid File Conflicts!)

This workspace is worked on collaboratively with a strict boundary:

- **Claude Code OWNS (Real-Time Sync, 1:1 Original Control Feel, Protocol & Battle Engine)**:
  - `client/Assets/Scripts/Core/Battle/*` (`Rule1BattleSimulation.cs`, `MapDataLoader.cs`, `LocalBattleAiBot.cs`)
  - `client/Assets/Scripts/Core/Network/*` (`QqtangSessionClient.cs`)
  - `client/Assets/Scripts/Core/Protocol/*`
  - `client/Assets/Scripts/Core/State/*` (additive, backward-compatible state/metrics fields only, e.g. RTT/Ping)
  - `client/Assets/Scripts/Unity/BattleArena3DView.cs` (battle entity sync/interpolation/FX)
  - `client/Assets/Scripts/Unity/QqtangGameApp.cs` (runInBackground, input stack, fixed-step loop, network flush — **keep existing `Request*` signatures & `UiContext` intact**)
  - `client/CoreTests/*`
- **Gemini OWNS (All UI Panels, Daoist UI Art Integration, Responsive 3-Platform Layouts)**:
  - `client/Assets/Scripts/Unity/UI/*` (**Claude Code: DO NOT edit files under `Unity/UI/`** unless explicitly asked by the user!)
  - UI skin/portrait/icon loading in `ArtAssetResolver.cs` & UI asset sync in `tools/prepare-art-cache.py`

## Current Priorities for Claude Code

1. **Real-Time Battle Sync & Control Feel MUST Match Original QQTang Client 1:1 (`先把实时性做好，且实时性与操作手感必须和原版客户端完全一致`)**:
   - **NEVER invent custom physics, speeds, tolerances, or ad-hoc feel tweaks!** Every movement constant, corner-slide rule, bomb pass-through/fuse, and `PlayerMove (Current/Corner/End)` path sync MUST match the original QQTang client 1:1.
   - **Authoritative read-only references for 1:1 parity**:
     - Reverse-engineered native client physics & human-move path engine (READ-ONLY): `server/internal/game/battleengine/movement.go` (`FUN_005cfc10`, corner correction, cell-center clamp, bomb 3px entry strip, push counter), `server/internal/game/battleengine/human_movement.go` (`Current/Corner/End` path playback + `005d09d6/005d1211` visual blending), `server/internal/game/battleengine/bomb.go`, `server/internal/game/battleengine/native_runtime.go`.
     - Original reference client for side-by-side feel comparison: local `QQTang-Local` (`$env:QQTANG_ORIG_CLIENT_DIR` or `$HOME/Downloads/.../QQTang-Local`).
   - Concrete fixes required:
     - Port exact `FUN_005cfc10` movement + corner-slide + `PlayerMove (CurrentPos/CornerPos/EndPos)` corridor projection & receiver path playback with `Sequence`/`TimeStamp` guard and visual blending (replacing current `EndPos == CurrentPos` 10Hz teleport stutter).
     - Enable `Application.runInBackground = true`, clamp `Time.deltaTime`, implement original-style last-pressed 4-way key stack & instant bomb placement responsiveness, guard trailing TCP fast packets after `GameOver`, and align remote bomb/explosion sync.
   - See full line-by-line parity checklist in [docs/HANDOFF_CLAUDE_CODE.md](docs/HANDOFF_CLAUDE_CODE.md#2-阶段一先把实时性做好且实时性与操作手感必须与原版客户端完全一致).
   - Leave UI changes (`client/Assets/Scripts/Unity/UI/*`) to Gemini; if you add helpful read-only telemetry (like `PingMs` on `QqtangSessionClient` / `ClientStateStore`), document the field name so Gemini's UI can display it.

## Essential Commands (Windows / PowerShell)

```powershell
# 0. After every change: the whole sync consistency test, about 5 minutes, must end with RESULT: PASS (-By Claude when you run it yourself)
powershell -ExecutionPolicy Bypass -File tools/run-sync-checks.ps1
#    Has the present code been tested? Runs nothing.
powershell -ExecutionPolicy Bypass -File tools/run-sync-checks.ps1 -Status

# 1. Pure-C# protocol, simulation, catalog & real .map tests (must pass 100%)
dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --unit-only
#    Judged rounds, 44 real clients on a real server, about a minute in real time: keep the PC otherwise idle
dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --judged-live

# 2. Headless Unity 7.0 (7000.0.0b2 / CoreCLR) Windows build (must exit 0 with Errors=0 Warnings=0)
#    Close running QqtangDaoistClient.exe first to avoid file lock.
powershell -ExecutionPolicy Bypass -File tools/build-unity-client.ps1 -SkipArtPrepare

# 3. Sync/refresh Daoist + original art cache (only needed when source art changes)
python tools/prepare-art-cache.py

# 4. Start local Go server (Ports: 18000 Game TCP+UDP, 18001 Shop TCP, 18100 GM HTTP)
& ".\local-runtime\qqt-server.exe" -config ".\local-runtime\server-unity-local.json"
# (Or run tools/start-local-server.ps1 if rebuilding qqt-server.exe or config; add -JudgedRounds to switch judged rounds on)

# 5. Launch two local test clients (Default test accounts: 1000001/123456, 1000002/123456)
Start-Process ".\local-runtime\build\QqtangDaoistClient.exe" -ArgumentList "-screen-fullscreen 0 -screen-width 1120 -screen-height 660"
```

## Key Directory Map

- `client/Assets/Scripts/Core/Protocol/` — QQ-TEA, `LocalPacketCodec`, `GbkCodec`, `QqtPppUdpCodec`, `GameplayBatch`, all 74 wire messages.
- `client/Assets/Scripts/Core/Network/QqtangSessionClient.cs` — TCP + QQTPPP UDP session & request correlation.
- `client/Assets/Scripts/Core/State/` — `ClientStateStore.cs` (single reactive state store), `StaticCatalogs.cs` (maps/items/pets/recipes + exact server-matching `ValidateCompetitiveMapSelection`).
- `client/Assets/Scripts/Core/Battle/` — `MapDataLoader.cs` (v3/v4 `.map` 3-layer parser: L2=Ground, L1=Scene, L0=Canopy), `Rule1BattleSimulation.cs` (deterministic fixed-step battle sim + all 9 native rules), `LocalBattleAiBot.cs`; judged rounds: `BattleJudge.cs`, `JudgedRound.cs`, `RoundRecord.cs`, `RoundReplay.cs`.
- `client/Assets/Scripts/Unity/` — `QqtangGameApp.cs` (app coordinator), `BattleArena3DView.cs` (2.5D orthographic Y-sorted renderer), `ArtAssetResolver.cs` (3-tier Daoist → Original → Procedural loader), `AudioPlayer.cs`.
- `client/Assets/Scripts/Unity/UI/` — `UiFactory.cs`, `LoginPanelView.cs`, `LobbyAndNavView.cs`, `RoomPanelView.cs`, `InventoryShopCraftView.cs`, `PetAndSocialView.cs`, `BattleHudAndSettlementView.cs`, `BattleTouchControlsView.cs`, `SafeAreaFitter.cs`.
- `server/` — Go server, **READ-ONLY** except for judged rounds (hard constraint 1). Inspect it for the exact wire protocol and validation rules.

## 必装游戏开发 Agent Skills（38 仓全量）

- 完整 38 仓明细（来源 `https://github.com/luyuan-cpp/gamedev-agent-skills-list`）、96 项三端直装列表与本项目 5 维度（代码/策划数值/UI/角色动画特效/场景手感客户端）优先调用映射见 [AGENTS.md](AGENTS.md)（Codex / Claude Code / Antigravity / Copilot 通用，总路由 `gamedev-skills-hub`）。
- **成品标杆四大品质门禁（强制）**：核心代码逻辑已实现，UI 1:1 母图/场景三层光影/角色 4 段手感/Python 万局数值仿真 90 分成品标准见 [AGENTS.md](AGENTS.md) §2.5。
