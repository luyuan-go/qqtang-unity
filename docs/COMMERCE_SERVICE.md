# 商业服（commerce service）：设计、实现与交接（2026-12-10，2026-12-13 补上界面，2026-12-22 加系列和好友赠礼）

> 范围：真钱和外观相关的全部服务端代码（`services/commerce/`，Go）与客户端代码（`client/Assets/Scripts/Core/Commerce/`、`Unity/CommerceHttpTransport.cs`、`Unity/UI/CommerceView.cs`，以及 `QqtangGameApp`、`BattleArena3DView`、`ArtAssetResolver`、`StaticCatalogs`、`ClientStateStore` 里的相关部分）。
> 上位文档：[MONETIZATION_PLAN.md](MONETIZATION_PLAN.md)（卖什么、不卖什么）。本文回答「怎么做的、为什么这么做、还差什么」。
> 交给 Gemini 的编译、测试和画面验收清单在 [HANDOFF_GEMINI.md](HANDOFF_GEMINI.md) 第 0 节和第 11 节。

## 0. 结论

| 部分 | 状态 |
|---|---|
| 商业服代码（登录、灵石钱包、充值订单、购买、系列与赠礼、通行证、激励视频试穿、发货到游戏） | 写完。`go build`、`go vet`、`gofmt` 干净 |
| 商业服的测试 | 2026-12-24 全部通过，含依赖 PostgreSQL 的 16 个；其中 7 个管扣钱和并发的又重复跑了 12 遍。故意改坏 11 处，每一处都有测试报错。步骤在第 12 节 |
| 三个服务连起来 | 2026-12-24 第一次真的跑起来：真的数据库、游戏服、商业服，用客户端自己的 `CommerceClient` 登录、充值、买系列、赠礼、领通行证奖励、退款，24 步的余额和游戏背包都对。**没有从游戏界面上点过** |
| 客户端商业逻辑（HTTP 客户端、状态、`QqtangGameApp.Request*` 接口） | 写完。CoreTests 单元测试 50/50 通过 |
| 客户端战场外观（每人各自的泡泡、爆炸水柱、残影、脚印、入场特效、「经典显示」、试穿） | 写完。Unity 无头构建 `Errors=0 Warnings=0`；**没有在游戏里看过** |
| 商城、钱包、通行证、赠礼、「经典显示」开关这些**界面** | 写完（`Unity/UI/CommerceView.cs`，第 8.3 节）。在编辑器里离屏渲染看过 16:9、20:9、4:3 三种屏幕；**没有在游戏里点过**，画面验收归 Gemini |
| `server/` | 一行没改。`git diff --name-only HEAD -- server/` 为空 |
| 移动、同步、判定、手感代码 | 一行没改（第 8.5 节说明外观代码为什么碰不到它们） |

真钱要收进来还差的东西都不是代码：真实的平台登录和支付适配器要商户号，国内内购要版号，原版素材要替换（第 11 节）。

## 1. 为什么是独立服务，以及它为什么安全

`CLAUDE.md` 红线 1 禁止改 `server/`。所以选 [MONETIZATION_PLAN.md](MONETIZATION_PLAN.md) §4 的方案甲：商业服是独立进程，只通过游戏服的 GM HTTP 接口读写游戏数据。

方案甲当时留了两个没验证的问题，现在都有结论（读 `server/` 源码得出，没有改它）：

| 问题 | 结论 | 依据 |
|---|---|---|
| 在线会话会不会用旧快照把 GM 发的货覆盖掉 | 不会 | `PlayerService` 的每个写操作都先按 UIN 加锁，再从数据库重读账号，改完才存。GM 服务用的是同一个 `PlayerService` |
| GM 发货后在线玩家看不看得到 | 游戏服不推送，但客户端自己补上了 | 游戏服只在登录时下发背包。客户端每次拉 `/v1/me` 后，把「已送达」的物品补进本地背包（`ClientStateStore.ApplyCommerceMe`）。之后穿戴走正常协议，游戏服从数据库读得到这件物品 |
| `PUT .../inventory/{itemId}` 是「设置数量」不是「增加」 | 正好用来做幂等 | 发货重试多少次结果都一样。代价是只能卖不可叠加的东西，这和「只卖外观」的红线一致 |

GM 接口是管理员接口：只监听本机（`127.0.0.1:18100`），凭据只放在商业服里，客户端永远不直连。

## 2. 架构

```
客户端 (CommerceClient) ──HTTPS──> 网关/负载均衡 ──> 商业服副本 ×N ──> PostgreSQL（唯一的状态）
                                                        │
支付平台 ──服务器通知──> 网关 ──> 商业服副本           └──HTTP──> 游戏服 GM 接口（只在本机）──> 游戏数据库
```

- 商业服进程**不保存任何状态**。余额、订单、限额、待发货的东西全在 PostgreSQL。
- 发货是异步的：购买事务只写数据库；每个副本里的发货工人随后把物品送进游戏背包。

代码位置（`services/commerce/`）：

| 路径 | 内容 |
|---|---|
| `cmd/commerce/main.go` | 读配置、建表、校验商品目录、启动 HTTP 和发货工人、优雅停机 |
| `internal/httpapi/` | HTTP 层：解码、鉴权、把错误种类映射成状态码。不含任何业务规则 |
| `internal/commerce/` | 全部业务规则：`login.go`、`orders.go`、`purchase.go`、`pass.go`、`ads.go`、`sync.go`（发货）、`catalog.go`、`schema.sql` |
| `internal/pass/` | 通行证进度的纯算术 |
| `internal/auth/` | 会话令牌 |
| `internal/payment/` | 支付通知的验签接口，以及本地测试用的 `dev` 提供方 |
| `internal/gm/` | 游戏服 GM 接口的客户端 |
| `catalog.example.json`、`commerce.example.json`、`docker-compose.yml` | 示例商品目录、示例配置、本地 PostgreSQL |

## 3. HTTP 接口

请求和应答都是 JSON。除登录、目录和支付通知外，请求头要带 `Authorization: Bearer <token>`。请求体里出现不认识的字段会被拒绝（400），请求体上限 64 KiB。

| 方法与路径 | 用途 | 请求体 | 应答 |
|---|---|---|---|
| `GET /healthz` | 进程活着 | — | 204 |
| `GET /readyz` | 连得上数据库（负载均衡据此摘流量） | — | 204，否则 503 |
| `POST /v1/auth/login` | 平台登录 | `provider`、`credential` | `uin`、`token`、`expires_at`（Unix 秒）、`game_password`（只有托管账号有） |
| `GET /v1/catalog` | 商品目录（不用登录） | — | `items[]{sku,item_id,price}`、`series[]{sku,name,item_ids[]}`、`series_percent`（5.14）、`topups[]{product_id,amount_cents,spirit}`、`pass_volumes[]{volume,sku,price,free[10],premium[10]}`、`ads_enabled`、`payment_providers[]` |
| `GET /v1/me` | 钱包和拥有的东西 | — | `uin`、`balance`、`items[]{item_id,delivered}`、`premium_volumes[]`、`gifts_received[]{id,from_uin,from_name,item_id,sent_at}`（最近 20 件，新的在前）、`gifts_left_this_week`、`ads_left_this_week`、`try_ons[]{item_id,expires_at}` |
| `GET /v1/pass` | 通行证 | — | `points`、`volumes[]{volume,progress,tiers_reached,premium,claimed_free[],claimed_premium[],claimable}` |
| `POST /v1/pass/claim` | 一键领取某一卷里已达到的全部奖励 | `volume` | 同 `GET /v1/pass` |
| `POST /v1/orders` | 开一张充值订单 | `product_id`、`provider` | `id`、`product_id`、`amount_cents`、`spirit`、`provider`、`state` |
| `GET /v1/orders/{id}` | 查自己的订单 | — | 同上 |
| `POST /v1/purchases` | 用灵石买外观、系列里还没有的那几件，或通行证典藏轨；带 `recipient_uin` 就是赠礼，只能送单件外观 | `request_id`、`sku`、`price`（玩家看到的价格，见 5.12）、`recipient_uin`（可选） | `id`、`sku`、`price`、`recipient_uin`、`item_id`、`pass_volume`、`balance` |
| `POST /v1/ads/reward` | 上报看完一条激励视频，换 1 小时试穿 | `request_id`、`item_id` | `item_id`、`expires_at` |
| `POST /v1/payments/{provider}/notify` | 支付平台的服务器通知 | 由平台决定，适配器验签 | 204 |
| `POST /v1/dev/orders/{id}/pay` | 只在开发环境存在：把自己的 `dev` 订单标成已支付 | `{}` | 订单 |

出错时应答是 `{"error": 种类, "message": 说明}`：

| 种类 | 状态码 | 含义 |
|---|---|---|
| `invalid_request` | 400 | 请求不对 |
| `unauthorized` | 401 | 没登录、令牌过期、支付通知验签失败 |
| `insufficient_funds` | 402 | 灵石不够（余额为负时也是这个） |
| `disabled` | 403 | 功能关着（激励视频） |
| `not_found` | 404 | 没有这个商品、订单、玩家 |
| `already_owned`、`conflict` | 409 | 已经有了；或状态冲突（例如退款通知先于支付通知到达） |
| `price_changed` | 409 | 现价和玩家看到的不一样（5.12）。没有扣灵石 |
| `inventory_full` | 409 | 收货人的背包放不下（5.13）。没有扣灵石，通行证奖励也没有领掉 |
| `limit_reached` | 429 | 本周次数用完，或账号不满 7 天不能赠礼 |
| `internal` | 500 | 意外错误。详情只进日志，不给客户端 |

这套接口是手写的 JSON，没有协议生成这一步。两边的字段名已逐个对过；Go 侧有 `internal/httpapi/server_test.go`，客户端有 `TestCommerceClientAsync`（`client/CoreTests/Program.cs`）。

## 4. 数据模型（`internal/commerce/schema.sql`）

| 表 | 一行是什么 | 关键约束 |
|---|---|---|
| `accounts` | 一个玩家：余额、是否托管游戏密码、首次登录时间。**这一行同时是这个玩家的锁** | 主键 `uin` |
| `identities` | 平台身份 → 游戏账号 | 主键 `(provider, external_id)`；`uin` 唯一（一对一） |
| `ledger` | 余额的每一次变动，和变动本身在同一个事务里写 | `UNIQUE (uin, reason, reference)` |
| `orders` | 一张充值订单，状态 `created → paid → refunded` | `UNIQUE (provider, provider_txn)` |
| `purchases` | 一次灵石消费（含赠礼）。赠礼还记下送礼人当时的昵称 `sender_name`，给收礼人看 | `UNIQUE (uin, request_id)` |
| `entitlements` | 某玩家**应该**拥有或不拥有某件外观，以及送达进度 | 主键 `(uin, item_id)`；`version` / `synced_version` |
| `pass_premium` | 某玩家买了某一卷的典藏轨 | 主键 `(uin, volume)` |
| `pass_claims` | 领过的通行证奖励 | 主键 `(uin, volume, tier, track)` |
| `ad_rewards` | 一次激励视频试穿，只用来算周上限和有效期 | 主键 `(uin, request_id)` |

游戏还没上线，所以 `schema.sql` 就是第一版，没有迁移脚本，数据可以整库清掉重建。上线之后再改表结构，要改成带版本号的迁移（见第 11 节）。

2026-12-22 给 `purchases` 加了 `sender_name` 这一列。`CREATE TABLE IF NOT EXISTS` 不会给已有的表补列，所以**在那之前建过的本地开发库要重建**，否则每次购买都会返回 500：先停商业服，再执行 `docker compose -f services/commerce/docker-compose.yml down -v`，然后 `up -d`。

## 5. 一致性设计

每一条都是「问题 → 做法 → 为什么」。

### 5.1 一个玩家同一时刻只有一个请求在改他的钱

- **问题**：同一个玩家的两个请求可能落在两个副本上，同时读到「余额 120」，各扣一次。
- **做法**：凡是动余额或周限额的事务，第一步先锁住这个玩家的 `accounts` 行（`lockAccount`）。测试：`TestTwoPurchasesAtOnceCannotSpendTheSameBalance`。
- **为什么**：锁在数据库里，所以对所有副本都有效，不需要另外的分布式锁或 Redis。不同玩家互不阻塞。

### 5.2 锁用 `FOR NO KEY UPDATE`，不用 `FOR UPDATE`

- **问题**：A 送礼给 B 的同时 B 送礼给 A。每个事务先锁自己的行，然后插入一条引用对方的 `purchases` 记录。外键检查要对方那一行的 `KEY SHARE` 锁，而 `FOR UPDATE` 会挡住它。两个事务互相等，死锁。
- **做法**：`SELECT ... FOR NO KEY UPDATE`。
- **为什么**：这个模式不挡 `KEY SHARE`，外键检查直接通过；它仍然挡住别的事务改这一行的余额。`UPDATE accounts SET balance = ...` 本身拿的也是这个级别的锁，所以没有削弱任何保护。
- 测试：`TestPlayersGiftingEachOtherAtOnceDoNotDeadlock`。

### 5.3 全局统一的加锁顺序

订单行 → 付款人的 `accounts` 行 → `purchases` 行 → `entitlements` 行。任何事务都不会在拿着一个玩家的 `accounts` 锁时去等另一个玩家的 `accounts` 锁，所以不会成环。

### 5.4 会重复到达的输入，都带一个由唯一约束兜底的键

| 输入 | 为什么会重复 | 键 |
|---|---|---|
| 客户端的购买、广告上报 | 应答丢了，客户端重发 | 客户端生成的 `request_id`，`UNIQUE (uin, request_id)` |
| 支付平台的通知 | 平台不收到 2xx 就一直重发 | 我们的订单号，加上平台的交易号 `UNIQUE (provider, provider_txn)` |
| 余额变动 | 上面两层之上任何重试 | `UNIQUE (uin, reason, reference)` |

重复的请求得到的是**第一次的结果**，不是报错。兜底靠数据库约束，而不是「先查有没有，再写」：后者在两个副本并发时会同时查到「没有」。

### 5.5 订单状态机和乱序通知

每一步都以订单当前状态为条件：`created` 才能变 `paid`，`paid` 才能变 `refunded`。重复的通知什么都不改。

退款通知有可能比支付通知先到。这时返回 409，平台稍后会重试，那时支付已经入账。通知里的金额、提供方、交易号和订单对不上的一律拒绝。

### 5.6 发货：数据库里记「应该是什么」，工人负责让游戏变成那样

- **问题**：扣灵石在 PostgreSQL，物品在游戏服的数据库，两边没法放进同一个事务。先扣钱再调 GM，进程在两步之间死掉，玩家付了钱没东西；反过来则白拿。
- **做法**：
  1. 购买事务只写数据库：扣余额、记流水、在 `entitlements` 里写「这个玩家应该拥有这件物品」并把 `version` 加 1。这些要么全成，要么全不成。
  2. 每个副本里的发货工人不停地找 `synced_version < version` 的行，读游戏背包，缺就发、多就收，成功后把 `synced_version` 写成当时读到的 `version`。
- **为什么是「状态」而不是「事件」**：工人每次都是让游戏**变成表里现在的样子**，不是重放一条「发货」消息。所以重复执行、迟到执行、进程中途死掉重来，结果都一样。先买后退、退了又买这类连续变化也不会乱序：同一件物品只有一行，变化只是把 `version` 往上加。
- **为什么不用消息队列**：这里需要的只是「提交后至少执行一次，并且幂等」，一张表加一个索引就够，少维护一个组件。
- **多副本怎么分活**：工人用 `FOR UPDATE SKIP LOCKED` 取行。一行同一时刻只会被一个工人拿到；副本越多发货越快；工人死了，锁随连接释放，别的工人接手。
- **同一件物品的变化怎么保证有序**：工人调 GM 的这段时间一直锁着这一行（GM 调用 10 秒超时）。这期间的新变化会等它提交，然后把 `version` 加 1，这一行就会再被同步一次。
- **失败重试**：从 2 秒指数退避到 10 分钟，错误信息记在 `last_sync_error`。一直失败的行每次都排到队尾，不会堵住别的行。
- **收回物品**：游戏服不允许从在线玩家身上删物品（返回 409）。收回会一直重试到玩家下线为止。

### 5.7 退款和赠礼追回

- **问题**：盗刷信用卡充值 → 买皮肤送给小号 → 原卡主退款。如果只扣回灵石，小号白拿了皮肤。
- **做法**：退款时扣回对应的灵石，余额可以变成负数；负余额期间什么都买不了。如果扣完为负，就把这笔充值之后送出去的礼物从收礼人那里收回，从最新的开始，直到欠的补平为止。每收回一件，按原价把灵石还给付款人，相当于那一单没买过。
- 自己买给自己的东西不收回：余额为负已经足够阻止继续消费。
- 只支持整单退款。平台如果发来部分退款，金额对不上，会被拒绝并记日志，需要人工处理。

### 5.8 通行证进度不存库

- **问题**：再存一个「通行证进度」计数器，就可能和游戏服的战绩对不上，或者被客户端刷。
- **做法**：进度每次读的时候现算：从游戏服读这个账号已结算的胜、负、平场数（竞技加冒险），胜 3 分，负或平 2 分。12 分一档，10 档一卷，各卷按顺序吃进度。
- **为什么**：数据源只有游戏服自己的战绩一个，没有第二份可以漂移。客户端什么都不用上报。多出来的分数自动留给下一卷，玩家打的每一局都不会白打。
- 库里只存两样：买了哪一卷的典藏轨、领过哪些奖励。领取是「把已达到而没领的全部领掉」，两条轨一起，重复点没有副作用。

### 5.9 「已经拥有」怎么判断

两处有一处有就算有，拒绝购买：收货人的游戏背包（哪怕那件是 GM 手工发的），和商业服已经卖给他、还没送到的东西。`entitlements` 的主键 `(uin, item_id)` 是并发时的最后一道保险：两个副本同时卖同一件，只有一个能写进去（`TestConcurrentPurchasesOfOneSkinChargeOnce`）。

### 5.10 商品目录在启动时校验

商业服启动时从游戏服读物品表，逐条检查 `catalog.json`：卖的和奖励的每一件都必须是游戏里的装扮，并且不在 `frame`（头像框）槽位；同一件物品只能有一个来源（一个 SKU 或一格通行证奖励）。任何一条不满足，进程直接拒绝启动并指出是哪一件。

这样「卖角色、卖局内道具、卖积分卡、卖宠物」在配置层面就做不到：它们都不是装扮。头像框只做荣誉奖励，也卖不了。

### 5.11 限额按滚动 7 天算

赠礼每 7 天最多 5 笔，激励视频每 7 天最多 14 次。计数是在已经锁住玩家那一行之后数最近 7 天的记录，所以并发时也数得准。没有日上限，也没有「每周一清零」这种让人掐点的时刻。

赠礼还要求送礼账号在商业服首次登录满 7 天（开发环境为 0）。方案里原来写的是「好友满 7 天」，但 GM 接口读不到好友关系，所以换成了账号年龄：同样挡住「新建小号立刻转移」。

客户端只让玩家从自己的好友列表里选收礼人，但商业服查不到好友关系，不校验这一点：改过的客户端可以送给任何一个存在的玩家。挡住滥用的是账号年龄、每周 5 笔和退款追回（5.7），不是好友列表。

### 5.12 只按玩家看到的价格成交

- **问题**：客户端登录时拉一次商品目录，之后一直显示那时的价格。商业服改了价，没重新登录的玩家在确认框里看到 120，实际却会被扣 150。
- **做法**：购买请求必须带上玩家看到的 `price`。和现价不一致就返回 `price_changed`，一分不扣；客户端重新拉目录，让玩家看着新价格再决定。
- **顺序有讲究**：先查 `request_id` 有没有成交过，再比价格。所以「已经买成、只是应答丢了」的重发，即使中间改了价，拿到的仍是第一次的结果，不会变成报错。
- **滚动发布也靠它**：改价时新旧副本会同时在线几分钟，目录来自旧副本、购买落在新副本是正常情况。有了这条检查，最坏只是提示一次「价格有变动」，不会多扣。
- 真钱充值不需要这一步：付款金额由支付平台自己的收银台再显示一遍，到账的灵石数在开订单时就定死在订单里。

### 5.13 背包放不下就不卖、不领

- **问题**：游戏服规定一个账号最多 500 种物品，满了以后 GM 发新物品会返回 409。之前商业服不知道这个上限：背包满的玩家照样能下单，灵石扣了，物品永远停在「发放中」。
- **做法**：购买和赠礼前读收货人的背包（这一步本来就要做，用来判断「已经拥有」），放不下就返回 `inventory_full`，不扣灵石。领通行证时，这一次要领的几件必须全放得下，否则一件都不领；奖励不会过期，腾出位置再领就是。
- **剩下的缝隙**：检查之后、到账之前的一两秒里，玩家在游戏里又拿到别的新物品，正好占掉最后一格。这种情况不会丢东西：发货会一直重试，有空位就送达（5.6）。
- 测试：`TestHasRoomForStopsAtTheGamesItemLimit`（不需要数据库）、`TestAFullBackpackIsRefusedBeforeItCostsAnything`。

### 5.14 系列：一次买下还没有的那几件

- **是什么**：`catalog.json` 的 `series` 里，一行把货架上的几件外观组成一个系列，它自己有一个 `sku`。买它等于一次买下还没有的那几件，按这几件的货架价合计的 85% 收（`SeriesPercent`），不足 1 灵石的部分进位。一件都没有时一起买，也是这个算法。
- **价格不写在目录里**：它取决于玩家还差哪几件。客户端用同一个算式算出来显示给玩家（`CommerceCatalog.MissingOf`），服务端在锁住玩家之后再算一次（`SKU.offer`）。两边不一样就返回 `price_changed`，一分不扣，和单件改价是同一条路（5.12）。
- **正在买的时候别人送来其中一件**：先提交的那笔算数。系列这一笔写 `entitlements` 时会发现有一件已经有了，于是整笔回滚，返回 `already_owned`，一分不扣；客户端刷新后显示新的差几件和新价格。
- **只能买给自己**：送人的价格取决于对方已经有哪几件，报出价格就等于告诉送礼人对方有什么。
- **启动时校验**（5.10）：系列要有名字，至少两件，每一件都必须在货架上单卖，不能重复。所以单件原价永远看得到。
- 测试：`TestSeriesPriceCoversOnlyWhatIsMissing`（不需要数据库）、`TestSeriesChargesOnceForWhatIsMissing`、`TestSeriesAndGiftOfTheSameSkinAtOnce`。

## 6. 水平扩展

- **无状态副本**：进程里不存会话，不存计数，不存缓存。加副本、减副本、滚动重启随时可以做，按 CPU 或请求延迟伸缩即可。
- **会话令牌自带信息**：令牌 = UIN + 过期时间 + HMAC-SHA256 签名。任何副本只凭共享密钥就能验，不需要会话存储。代价是令牌在过期前无法单独吊销；所以有效期只有 12 小时，泄露密钥时换密钥即可让全部令牌失效。
- **限额计数放在 PostgreSQL，不放 Redis**：这些计数一周只有几次到十几次，并且必须和扣钱在同一个事务里才算强一致。放在已经锁住的那一行旁边最简单也最准。高频、可以容忍误差的跨实例计数（例如聊天刷屏）才适合放 Redis。
- **发货工人每个副本都跑**（`sync_workers`，默认 2），靠 `SKIP LOCKED` 自动分活。
- **多副本同时启动**：建表在 PostgreSQL 咨询锁（advisory lock）下进行，一次只有一个副本在执行。
- **健康检查**：`/healthz` 给进程存活探针，`/readyz` 给就绪探针。收到 SIGTERM 后停止接新请求，最多等 15 秒让在途请求结束。
- **瓶颈在哪里**：
  - PostgreSQL 是唯一的写入点。每个副本最多 20 个连接，副本数 × 20 不能超过数据库的 `max_connections`；超过时在前面加连接池（PgBouncer）。
  - 游戏服 GM 接口是单点（游戏服用 SQLite）。它只限制**发货速度**，不限制购买：购买在提交数据库后就已经成功，发货慢只是晚几秒到背包。
  - 购买和读通行证都要读一次游戏服（查背包、查战绩）。游戏服不可用时这些请求会失败，但不会造成错账。
- **放在网关而不是进程里的事**：TLS、跨域（浏览器版 WebGL 需要）、按 IP 限流（尤其是不用登录的 `/v1/auth/login`）、支付通知只放行支付平台的 IP 段。这样副本保持无状态。

## 7. 安全

- 令牌密钥至少 32 字节。生产环境**只能**用环境变量 `COMMERCE_TOKEN_SECRET` 提供；配置文件里写了就拒绝启动（示例值太容易被原样带上线）。数据库地址和 GM 密码也可以用环境变量覆盖。
- 生产环境拒绝 `dev` 登录和 `dev` 支付；没有配置任何真实登录提供方时拒绝启动，而不是空转。
- 托管账号（商业服为平台玩家新建的游戏账号）每次登录都换一个新的 16 位随机游戏密码，用完即弃，哪里都不存。
- 支付通知先由适配器验签，再核对订单的提供方、金额、交易号。
- 日志每个请求一行，只有方法、路径、状态码、耗时。令牌在请求头里，请求体从不记录。
- 意外错误对客户端只说 `internal`，细节只进日志。
- 激励视频的「看完了」只有客户端知道，服务端证明不了。所以它的奖励被设计成对别人一文不值（只有自己看得见的 1 小时试穿），服务端只管周上限和总开关。

## 8. 客户端

### 8.1 文件

| 文件 | 内容 |
|---|---|
| `Core/Commerce/CommerceClient.cs` | 纯 C#。请求、解析、错误种类、带同一个 `request_id` 的重试 |
| `Unity/CommerceHttpTransport.cs` | 用 `UnityWebRequest` 发请求（PC、手机、WebGL 小游戏都能用） |
| `Core/State/ClientStateStore.cs` | `CommerceCatalog`、`CommerceMe`、`CommercePass` 三个状态和对应的 `Apply*` |
| `Core/State/StaticCatalogs.cs` | `BattleCosmetics`、`EquippedBattleCosmetics`、`WithTryOns`；房间里看得见的主题和名片用 `WornRoomItem` |
| `Unity/QqtangGameApp.cs` | 登录后接上商业服；给界面用的 `Request*` |
| `Unity/UI/CommerceView.cs` | 商城页签里灵石这一侧的全部界面：余额、充值、外观货架、系列、赠礼、收到的礼物、试穿入口、通行证 |
| `Unity/UI/RoomPanelView.cs` | 房间主题和名片（8.5） |
| `Unity/UI/LobbyAndNavView.cs`、`Unity/UI/InventoryShopCraftView.cs` | 各加了几行：设置里的「经典显示」、商城页签上的红点；糖币商城不再列出灵石商品；背包图标改成外观在游戏里的真实样子 |
| `Unity/BattleArena3DView.cs`、`Unity/ArtAssetResolver.cs` | 战场上画外观；`GetItemLookSprite` 给货架、通行证、背包取图 |

Unity 会为新文件和 `Core/Commerce` 目录生成 `.meta`，第一次打开工程后要一起提交。

### 8.2 流程

- **本地测试登录**：照旧用 UIN 和密码登录游戏服。登录成功后，客户端用 `dev` 方式、以这个 UIN 登录商业服，然后拉目录、钱包和通行证。商业服连不上时三个状态保持为空，灵石商城和通行证不显示，糖币商城和游戏照常。之后每次打开商城页、每局结算都会再找一次，所以商业服重启后玩家不用重新登录。
- **平台登录**（`RequestPlatformLogin`）：先拿平台凭据登录商业服，商业服返回 UIN 和一次性游戏密码，再用它们登录游戏服。
- **什么时候刷新**：登录后、每局结算后（通行证进度变了）、界面调用 `RequestCommerceRefresh` 时（打开商城或通行证页）。
- **购买或领取之后**：重新拉 `/v1/me`，每秒一次、最多 5 次，直到物品显示「已送达」。送达的物品由 `ApplyCommerceMe` 补进本地背包，不用重新登录。
- **收到礼物**：每次拉到 `/v1/me` 都比一下最新一件礼物的编号，比这台设备上次提示过的大，就用吐司说一次「X 送了你「Y」」（`AnnounceGifts`，编号记在 `PlayerPrefs` 的 `qqt_gift_seen_<UIN>`）。不为它单独轮询，所以对方不会马上看到，要等到登录、结算或打开商城。
- **商业服地址**：`PlayerPrefs` 的 `qqt_commerce_url`，默认 `http://127.0.0.1:18200`。发布版必须改成 HTTPS 地址（第 11 节）。
- **会话 12 小时过期**：本地测试登录会自动重登；生产环境提示「商城登录已过期，请重新登录」。

### 8.3 界面，以及它用的接口

界面全在 `Unity/UI/CommerceView.cs`。商城是一个窗口、三个页面：窗口顶上一条是「糖币商城 / 灵石商城 / 通行证」三个子页签、灵石余额和充值按钮，下面换页。灵石商城左边一栏放系列，右边是单件货架和收到的礼物（2027-01-01 改版，规则没变）。每一条决定和它的理由：

| 做法 | 为什么 |
|---|---|
| 放在商城页签里面，不新开顶层页签；默认停在糖币商城 | 顶栏已经排满；也不把花钱的页面推到玩家面前 |
| 目录、钱包、通行证三样都拿到了才显示这一条 | 商业服没开时，商城页签和以前完全一样，不会有点了没反应的按钮 |
| 货架上画的是这件外观在对局里的真实样子，没有我们自己的图时才用原版图标 | 原版图标画的是别的东西：1189 的图标是冰蓝泡泡，对局里是红灯笼。照图标卖等于货不对板 |
| 点图片看大图。糖泡有同款水柱的，两张并排放，类别写「糖泡+同款水柱」 | 房间主题缩在卡片里看不清；水柱平时看不到，不摆出来玩家不知道有 |
| 系列单独放在左边一栏，写明还差几件、一起买多少、单买多少；集齐了只写「已集齐」 | 三个数都摆出来，玩家自己比。没有「限时」「省 X 元」 |
| 送礼时从好友列表里点一个人，在线的排前面；没点人之前「确认赠送」是灰的 | 手填 UIN 会填错，而礼物送出去收不回来 |
| 收到礼物只弹一次吐司，灵石商城的货架下面有「收到的礼物」 | 要让人知道是谁送的，但不弹窗、不亮红点 |
| 每次花灵石都先弹确认框，写明价格、余额、买后剩多少 | 花钱的动作要看清楚再点 |
| 第一次点「确认」就先关掉确认框，再发请求 | 连点两下，第二下点不到东西。服务端还有 `request_id` 和「每件只能拥有一次」两层兜底 |
| 余额不够时，确认按钮变成「去充值」；这个版本不能充值就写「灵石不足」并禁用 | 不留一个点下去必然报错的按钮 |
| 充值入口只在 `CanTopUp` 为真时出现：有档位、商业服收这个渠道、本机接好了支付 | 正式版在支付适配器接好之前，不会露出充值按钮 |
| 钱包、物品、通行证拿到新数据时才重建列表 | 界面状态随时在变。每次都重建的话，按下和抬起之间按钮被换掉，玩家那一下就白点了 |
| 红点只表示「有通行证奖励可以领」，子页签和顶栏的商城页签上各一个 | 红点是方便，不是催促。新商品、余额都不亮红点 |
| 试穿按钮放在大图里，只在有视频可播时出现；正在试穿的写「试穿中」，不显示剩余时间。房间主题和名片没有试穿 | 方案 §1 不要倒计时。主题和名片是静止的图，大图里已经看全了 |
| 糖币商城不列出灵石商品和通行证奖励 | 第 9 节。商业服没开时照旧全部列出 |
| 「经典显示」放在设置里，一直可见 | 别人的皮肤来自游戏服，和商业服开没开无关 |

读状态（`ClientStateStore`，变化时 `StateVersion` 会变）：

| 字段 | 内容 | 为空表示 |
|---|---|---|
| `CommerceCatalog` | `Items[]{Sku, ItemId, Price}`、`Series[]{Sku, Name, ItemIds}`、`SeriesPercent`、`TopUps[]{ProductId, AmountCents, Spirit}`、`PassVolumes[]{Volume, Sku, Price, Free[10], Premium[10]}`、`PaymentProviders`、`AdsEnabled`；`AllItemIds()` 是货架和通行证的全部物品；`MissingOf(series, has, …)` 算一个系列还差哪几件、多少钱 | 商业服没连上：隐藏灵石商城和通行证 |
| `CommerceMe` | `Balance`、`Items[]{ItemId, Delivered}`、`PremiumVolumes`、`GiftsReceived[]{Id, FromUin, FromName, ItemId, SentAtUnix}`、`GiftsLeftThisWeek`、`AdsLeftThisWeek`、`TryOns[]{ItemId, ExpiresAtUnix}` | 同上 |
| `CommercePass` | `Points`、`Volumes[]{Volume, Progress(0..120), TiersReached, Premium, ClaimedFree, ClaimedPremium, Claimable}` | 同上 |

发动作（`QqtangGameApp`）：

| 接口 | 用途 |
|---|---|
| `RequestCommerceRefresh()` | 打开商城或通行证页时调用。登录时没连上商业服的话，它会重新找一次 |
| `RequestTopUp(productId)` | 充值。本地用 `dev` 支付，直接到账。入口只在 `CanTopUp` 为真时显示 |
| `RequestCommercePurchase(sku, price, recipientUin = 0)` | 买外观、系列或典藏轨；`price` 传玩家看到的价格（5.12，系列见 5.14）；`recipientUin` 非 0 是赠礼，只能送单件外观 |
| `RequestPassClaim(volume)` | 一键领取。红点只在 `Claimable > 0` 时亮 |
| `RequestAdTryOn(itemId)` | 看视频换试穿。入口只在 `CanShowRewardedAd` 为真时显示 |
| `ClassicDisplay` / `SetClassicDisplay(bool)` | 「经典显示」开关，下一局生效 |
| `RequestPlatformLogin(provider, credential, host, port, roleId)` | 平台登录 |

平台层（以后接微信、抖音、Steam 时设置，界面不用管）：`ShowRewardedAd`、`PaymentProvider`、`PayOrder`。

原有的 `Request*` 签名和 `UiContext` 都没有改。结果和错误通过现有的吐司提示给出，玩家会碰到的错误种类都有中文说明（`CommerceErrorText`）。

### 8.4 几个容易做错的地方

| 问题 | 做法 |
|---|---|
| WebGL 小游戏没有线程池。`ConfigureAwait(false)` 会把后续代码丢到线程池，在那里永远不执行 | `CommerceClient` 里的 `await` 都留在调用方的上下文（Unity 主线程） |
| `Task.Delay` 靠定时器线程，WebGL 上同样不可靠 | 轮询之间用 `Awaitable.WaitForSecondsAsync` |
| 玩家登出或换号时，上一个账号的请求还在路上，应答回来会写进下一个账号的界面 | `CommerceClient.SignOut()` 让所有在途请求以 `unauthorized` 失败，登录应答也不会被装上。登出、掉线、换号都会调用它 |
| 旧令牌的「已过期」应答晚到，把刚换好的新会话清掉 | 只有当前令牌还是发请求时那一个，才清除 |
| 应答丢了，玩家再点一次，会不会扣两次 | 一次点击一个 `request_id`，自动重发最多 3 次都用同一个。另外每个 SKU 只能拥有一次，换新 `request_id` 再买也只会得到「已经拥有」 |
| 连上了要先登录的 Wi-Fi，拿到一个 200 的网页 | 2xx 但不是 JSON 对象，一律当作没有应答。传输层把超时、断线、应答不完整都报成「没有应答」 |
| 客户端自己加减余额，和服务端对不上 | 不做本地记账。每次操作后重新拉 `/v1/me`，以服务端为准 |

### 8.5 战场外观，以及为什么它碰不到手感

开局时算一次每个玩家这一局的外观（`QqtangGameApp.AssignBattleCosmetics` → `BattleArena3DView.CosmeticsByPlayer`）：

- 自己：本地背包里穿在这局所用角色上的外观，再叠上还没过期的试穿（只有自己这台机器看得见）。
- 别人：进房时游戏服发来的成员快照。
- 离线练习里的 AI：默认外观。
- 开了「经典显示」：所有人都是默认外观。

| 外观 | 物品类目 | 画法 | 美术文件（`ArtCache/daoist/skins/`） |
|---|---|---|---|
| 泡泡皮肤 | `bomb` | 按泡泡的主人换贴图 | `bubble_<ID>_f0..f2.png` |
| 爆炸水柱 | 跟随泡泡皮肤 | 按水柱的主人换贴图 | `flame_<ID>_f0..f8.png`，9 张要么全给要么全不给。1189 和 1445 已有 |
| 脚印 | `footprint` | 每走 16 像素在脚下留一个，0.7 秒淡出 | `footprint_<ID>.png` |
| 残影 | `huanying` | 每走 16 像素留一个，0.32 秒淡出 | `phantom_<ID>.png` |
| 入场特效 | `enter` | 开局时在出生点播一次，1.2 秒 | `entrance_<ID>.png` |

后三种在美术到位前用柔光圆点或光环占位，颜色由物品 ID 决定，所以不同物品能分得出来。通行证第 1 季的 10 件已于 2026-12-22 出图，见 [MONETIZATION_PLAN.md](MONETIZATION_PLAN.md) 第 11 节；其余物品仍是占位。

保证外观不影响输赢的规则，都写成了代码而不是约定：

- **同尺寸**：泡泡和水柱的皮肤帧必须和默认帧像素尺寸完全相同，否则自动退回默认并打一条警告。贴图按最长边缩放，尺寸相同就意味着占格相同。
- **永远在地面层**：脚印、残影、入场特效的排序值固定在 -2000 附近。地面图块都在 -2400 以下，所有参与前后遮挡的东西（泡泡、水柱、方块、玩家）都在 0 以上。所以它们画在地面之上、其余一切之下，不可能盖住泡泡或水柱。
- **躲在草丛里不留痕迹**：玩家站在可藏身的图块下时不产生脚印和残影，否则会暴露位置。被困住时也不产生。
- **入场特效 1.2 秒**，开局本来就有 3 秒的准备阶段，不延长开局，不挡操作。
- **配套水柱只换颜色**：导出时每帧的尺寸和透明度都从默认水柱原样拷贝，所以爆炸范围看起来和默认一样。
- **只读不写**：这些代码只读取「已经算好的显示位置」，不写回任何模拟状态。没有改 `Core/Battle`、`Core/Network`、`Core/Protocol`，没有改插值和时序。全部用对象池和共享材质，没有新建 `Material`。

**房间主题和名片**不在战场上，画在房间界面里（`RoomPanelView`）：

| 外观 | 槽位 | 画法 | 美术文件（`ArtCache/daoist/skins/`） |
|---|---|---|---|
| 房间主题 | `background` | 房主穿着的那件，铺在座位区后面，全房间都看得到。房主没穿就是原来的版式 | `background_<ID>.png` |
| 名片 | `namecard` | 各人穿着的那件，铺在自己的座位卡底下 | `namecard_<ID>.png` |

- 自己的读本地背包，别人的读进房时的成员快照，和战场外观一样。所以在房间外换好再进房，别人才看得到新的。
- 它们跟着玩家走，不跟着角色走，原因见 [MONETIZATION_PLAN.md](MONETIZATION_PLAN.md) 第 12 节。
- 不受「经典显示」影响：那个开关只管对局里的画面。

## 9. 这次查出来并且已经修掉的问题

| 问题 | 后果 | 修法 |
|---|---|---|
| 两个玩家同时互相送礼会死锁 | 其中一笔失败 | `FOR NO KEY UPDATE`（5.2） |
| 数据库清空后，旧令牌还能用来开订单 | 外键报错，返回 500 | `INSERT ... SELECT ... FROM accounts`，没有账号就返回 404 |
| 本地测试登录写成 `01000001` 这类非规范数字 | 撞唯一约束，返回 500 | 只有规范的十进制写法才认领已有账号，其余当新玩家 |
| 用别人托管账号的 UIN 做本地测试登录 | 撞唯一约束，返回 500 | 返回 409「该账号已绑定另一个登录」 |
| 收礼人的账号行可能在他首次登录完成之前被赠礼建出来 | 账号被错记成「非托管」，拿不到游戏密码 | 写入时对托管标志取「或」 |
| 生产环境把令牌密钥写在配置文件里 | 看得到文件的人能伪造任何玩家的会话 | 拒绝启动，只接受环境变量 |
| 生产环境一个登录提供方都没配 | 进程空转，谁也登不上 | 拒绝启动 |
| 支付方式列表来自 map 遍历 | 各副本返回的顺序不同 | 排序；空列表返回 `[]` 而不是 `null` |
| 没有就绪探针和请求日志 | 数据库断了还在接流量；出问题无从查起 | `/readyz`；每请求一行日志 |
| `MiniJson` 遇到一串非 JSON 字符会死循环 | 客户端卡死（它解析的是网络上来的数据） | `ReadNumber` 没读到任何字符时前进一格 |
| `ConfigureAwait(false)`、`Task.Delay` | WebGL 小游戏里后续代码不执行 | 8.4 |
| 登出或换号时在途应答串到下一个账号 | 看到别人的钱包和物品 | 8.4 |
| 掉线回到登录页时没有结束商业会话 | 同上 | 掉线时也调用 `SignOut()` |
| 200 但内容不完整或不是 JSON | 被当成「成功，余额 0、没有物品」 | 8.4 |
| 草丛里的玩家会留下脚印 | 花钱买的外观反而暴露自己 | 8.5 |
| 水柱皮肤只预热了 9 帧 | 对局中第一次用到其余帧号时有一次小的分配 | 36 帧全部预热 |
| 背包满 500 种的玩家还能下单 | 扣了灵石，物品永远「发放中」 | 5.13 |
| 改价以后，没重新登录的玩家看到旧价、被扣新价 | 实扣和确认框写的不一样 | 5.12 |
| 要卖 120 灵石的泡泡，同时在糖币商城里几乎白送（测试账号有近一亿糖币） | 没有人需要充值 | 糖币商城不再列出灵石商品和通行证奖励。游戏服那一侧见第 10 节 |
| 登录那一刻商业服正好没应答 | 这次登录期间一直看不到商城，要重新登录才有 | 打开商城页、每局结算时重新找一次 |

## 10. 有意保留的边界

| 边界 | 原因 |
|---|---|
| 只支持整单退款 | 部分退款要决定收回哪些东西，规则没定。现在会拒绝并记日志 |
| 物品只能在玩家下线后收回 | 游戏服的规则，不改 `server/` 就绕不过去 |
| 游戏账号被 GM 删掉后，它的发货会一直重试（每 10 分钟一次） | 不会堵住别人；日志里看得到。删号本身是人工操作 |
| 同一个平台交易号出现在两张订单上会返回 500 | 这只可能是平台或适配器出错，应当报警而不是悄悄处理 |
| 令牌过期前不能单独吊销 | 换来的是不需要会话存储（第 6 节）。有效期 12 小时 |
| 充值到账后才开始算赠礼追回的时间点 | 只追回「这笔充值之后」送出的礼物，之前送的和这笔钱无关 |
| 重试之间没有等待 | `Core` 里不能用 Unity 的等待，也不能用 `Task.Delay`。最多 3 次，之后提示玩家稍后再试 |
| 改过的客户端仍然能用糖币买到灵石商品 | 我们的客户端已经不列出它们，但游戏服照样接受这样的购买请求。要彻底堵上，得在上线前把这些商品从游戏服的商城表里拿掉（改数据文件，不改 `server/` 代码），见第 11 节 |
| 一次要领的通行证奖励放不下时，一件都不领 | 比「领一半、剩一半」好解释。奖励不会过期 |
| 系列不能整套送人 | 5.14 |
| 收到的礼物只列最近 20 件；因退款被收回的礼物会从列表里消失 | 够看「谁送了我什么」，又不会越拉越长 |
| 系列里的东西退款时不收回 | 和其他买给自己的东西一样（5.7） |
| 泡泡皮肤等战场外观按角色穿，换个角色就看不到了 | 原版的装备规则：一件东西只能穿在一个角色上。要改成跟着玩家走得先定规则，这次没动 |
| 货架上没有「穿上」按钮，买完要去背包穿 | 背包本来就能穿，不做第二个入口 |

## 11. 上线前还要做的事（都不在这次的代码范围内）

1. **真实的登录适配器**（微信、抖音、Steam、Apple、Google）：实现 `commerce.IdentityProvider`，在 `cmd/commerce/main.go` 注册。需要各平台的应用和密钥。
2. **真实的支付适配器**：实现 `payment.Provider`（验签并翻译成 `payment.Event`）。需要商户号；国内内购还需要版号。
3. **对账任务**：每天拿平台账单和 `orders` 表核对，补上平台始终没通知到的订单。它要用平台的查询接口，所以和支付适配器一起做。
4. **网关**：HTTPS 域名、跨域、限流、支付通知的来源限制（第 6 节）。微信和抖音小游戏还要把域名加进白名单。
5. **客户端发布版的商业服地址**：现在默认是本机 HTTP 地址。安卓默认禁止明文 HTTP，小游戏只允许 HTTPS。
6. **表结构迁移**：上线后改表要换成带版本号的迁移，不能再整库重建。
7. **指标**：现在只有结构化日志。上线前接上指标采集（请求量、延迟、发货积压 `count(*) WHERE synced_version < version`、发货失败次数）。
8. **把真钱商品从游戏服的糖币商城表里拿掉**（客户端已经不显示，但服务端还会卖，见第 10 节），并替换原版物品表、地图和美术（[MONETIZATION_PLAN.md](MONETIZATION_PLAN.md) §6）。
9. **小游戏的游戏连接**：游戏本身的网络层还是 TCP/UDP 套接字，WebGL 用不了，要先做 WebSocket 通道（[THREE_PLATFORM_ARCHITECTURE.md](THREE_PLATFORM_ARCHITECTURE.md)）。商业服这一侧已经是 WebGL 可用的。
10. **Java**：本项目没有 Java 代码（服务端 Go，客户端 C#，工具 Python），这一项没有要做的事。

## 12. 运行和测试

前提：Docker Desktop 已启动；游戏服已经在跑（商业服启动时要从它读物品表）。本机的 Go 是 1.24，`go.mod` 要求 1.26；设 `GOTOOLCHAIN=go1.26.11` 用本机已缓存的工具链，免得重新下载。

启动数据库：

```powershell
docker compose -f services/commerce/docker-compose.yml up -d
```

启动商业服（开发配置，监听 `127.0.0.1:18200`）：

```powershell
cd services/commerce; $env:GOTOOLCHAIN = "go1.26.11"; go run ./cmd/commerce -config commerce.example.json
```

跑测试。依赖数据库的测试**每次都会把目标库的 `public` 模式整个删掉重建**，所以给它单独建一个库：

```powershell
docker compose -f services/commerce/docker-compose.yml exec postgres createdb -U commerce commerce_test
```

```powershell
cd services/commerce; $env:GOTOOLCHAIN = "go1.26.11"; $env:COMMERCE_TEST_DATABASE_URL = "postgres://commerce:commerce@127.0.0.1:5432/commerce_test?sslmode=disable"; go test ./... -count=1 -v
```

`internal/commerce` 应该是 19 个 `PASS`、没有 `SKIP`。不设 `COMMERCE_TEST_DATABASE_URL` 时，其中 16 个会被跳过而不是失败，看输出时注意区分。

客户端：

```powershell
dotnet run --project client/CoreTests/Qqtang.Core.Tests.csproj -- --unit-only
```

冒烟步骤见 [HANDOFF_GEMINI.md](HANDOFF_GEMINI.md) 第 0 节；房间主题、名片、水柱、系列和赠礼的画面验收见第 11 节。
