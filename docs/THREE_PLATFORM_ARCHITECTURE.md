# 三端发布架构指南（PC + Android/iOS + 微信/抖音小游戏）

本项目已将战场核心切换为**高清正交 2.5D Sprite 合批渲染 + 9-Slice 道风 UGUI + `SafeAreaFitter` + 移动端触控摇杆/放泡键**，单局 DrawCall 由 300+ 降至约 10 以内，已为三端性能与触控打下基础。

要将本工程正式打包发布到 **PC + Android/iOS + 微信/抖音小游戏（WebGL）**，后续只需按以下 3 项架构收口即可零重写平滑落地：

## 1. 资源加载层替换（`StreamingAssets + File.ReadAllBytes` → `Addressables + Sprite Atlas + CDN`）

| 平台 | 当前 `File.ReadAllBytes(StreamingAssets)` 限制 | 推荐正式方案 |
|---|---|---|
| **PC (Windows/Mac)** | 可用，但散图占用体积与内存偏高 | Unity `Sprite Atlas` 图集合批 + DXT5/BC7 压缩 |
| **Android / iOS** | Android APK 内 `StreamingAssets` 为压缩包，`File.ReadAllBytes` 无法直接读取 | 接入 **Unity Addressables**（本地内置核心包 + 按地图主题按需加载），纹理统一 **ASTC 6x6** 压缩 |
| **微信 / 抖音小游戏** | 首包限制严格（微信小游戏首包 ≤ 4MB，WASM + 资源需走远程 CDN） | 使用微信/抖音官方 Unity 转换插件 + **Addressables 远程 CDN 组**：首包仅含登录/大厅 UI，进入地图前异步下载对应主题图集与 `.map` |

> 建议保留 `ArtAssetResolver` 的对外接口不变，仅将底层 `TryLoadPng` 替换为异步 `IAssetProvider`（PC 调试走本地缓存，正式三端走 Addressables / `UnityWebRequestTexture`）。

## 2. 网络传输层适配（零改 `server/` 源码 + 独立外部代理）

- **严格零改 `server/` 源码**：现有 Go 服务端与全部 74 条原生二进制协议保持完全不变。
- **PC + Android + iOS**：继续直连 `server/` 现有原生 TCP (`18000`/`18001`) 与 `QQTPPP` UDP (`18000`)；iOS 审核只需确保域名解析支持 IPv6 NAT64（使用 `Dns.GetHostAddressesAsync` 优先兼容 `AddressFamily.InterNetworkV6`）。
- **微信 / 抖音小游戏（WebGL）**：小程序/浏览器环境不支持裸 `TcpClient` / `UdpClient`。可在服务端之外单独部署一个**独立透明 TCP/UDP ↔ WebSocket 旁路代理进程**（完全不改动 `server/` 代码）：
  - 客户端 `QqtangSessionClient` 抽象出 `ITransportChannel`：原生端用 `TcpSocketChannel + UdpSocketChannel`，WebGL/小游戏端用 `WebSocketChannel` 将原有 `local_packet` 与 `GameplayBatch` 二进制帧原样封装进 WebSocket Binary Frame 交给旁路代理转发到 `127.0.0.1:18000/18001`。

## 3. 渲染与包体优化清单（移动端 / 小游戏上线前必做）

1. **升级至 URP 2D Renderer**：开启轻度 Bloom（仅作用于灵泡、火焰、护体玉罩、灯笼发光层）与统一色调映射，画面层次感可再提一个档次。
2. **清理超大散图**：`prepare-art-cache.py` 已将 1254px 的变身/探险怪缓存自动等比缩至 256px（单项显存下降 16×）；上线前建议将 `daoist/maps/` 按 19 个主题族分别打进独立 `Sprite Atlas`，单张地图只加载所属主题图集。
3. **音频压缩**：PC/移动端改用 **Vorbis / ADPCM** 压缩（音频由未压缩 WAV 降至原体积 1/8），小游戏端音频走微信 `InnerAudioContext` 或流式加载。
4. **首帧与触控体验**：登录页与战斗 HUD 已内置 `SafeAreaFitter` 和 `BattleTouchControlsView`（可在设置或战斗顶部「触控」按钮随时在 PC 上预览调试）。
