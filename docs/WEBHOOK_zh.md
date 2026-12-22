# Webhook 通知（P2-9）

从皓石分支移植（分支源码 `Server/WebHook/*`、`Webhook通知使用指南.md`），按上游结构重写：代码在 `ServerLibrary/Envir/WebHook.cs`，配置在 `Server.ini` 的 `[WebHook]` 节，登录事件由 `ServerCore/WebAdmin/AdminAuth.cs` 发出。

服务器在下面这些事件发生时，向你配置的地址发一个 HTTP POST（`Content-Type: application/json`）。**默认关闭，地址默认为空，升级后不会往外发任何东西。**

| 事件 | `eventType` | 什么时候发 | 其他字段 |
|---|---|---|---|
| 定时在线人数 | `online_count_periodic` | 世界启动后每隔一个间隔发一次（第一次在启动后一个完整间隔） | `onlineCount` |
| 在线人数超过高阈值 | `online_threshold_high` | 人数从不高于阈值变成高于阈值时发一次；回到阈值或以下后再超过才会再发 | `currentCount`、`threshold`、`direction`=`up` |
| 在线人数低于低阈值 | `online_threshold_low` | 和上面对称 | `currentCount`、`threshold`、`direction`=`down` |
| 后台登录成功 | `admin_login_success` | 账号或主密码登录 Web 后台成功 | `email`（主密码登录是 `<master>`）、`ip` |
| 后台登录失败 | `admin_login_fail` | 登录失败（被锁定期间的尝试不发） | `email`、`ip`、`failReason` |

每个事件都带 `timestamp`（UTC）。`failReason` 是 `account_not_found`（账号不存在）、`password_error`（密码错误，先于权限判断）、`insufficient_permission`（不是管理员或未激活）、`account_banned`（已封禁）之一。**失败原因只发给你的 webhook**，登录接口对外的回答仍然一样（不泄露账号是否存在）。事件里不会有任何密码、哈希或密钥。

例子：

```json
{"eventType":"online_threshold_low","timestamp":"2026-12-23T08:30:00Z","currentCount":3,"threshold":5,"direction":"down"}
```

## 配置

在后台「服务器配置 → Webhook 通知」里改，**立即生效，不用重启**；也可以直接改 `Server.ini`：

```ini
[WebHook]
WebHookEnabled=True
WebHookUrl=https://你的接收地址/webhook
WebHookInterval=00:05:00
WebHookHighThreshold=0
WebHookLowThreshold=0
```

| 配置 | 默认 | 说明 |
|---|---|---|
| `WebHookEnabled` | `False` | 总开关，关闭时什么都不发 |
| `WebHookUrl` | 空 | 必须以 `http://` 或 `https://` 开头。地址里可能带密钥，所以后台把它当作密码类配置：只显示「已设置」，不回显，日志里也只写 `(secret)` |
| `WebHookInterval` | `00:05:00` | 定时上报间隔，最少 10 秒。**和分支不同**：分支是 `WebHookIntervalMinutes`（整数分钟），这里是时长 |
| `WebHookHighThreshold` | `0` | 0 表示不发高阈值事件 |
| `WebHookLowThreshold` | `0` | 0 表示不发低阈值事件 |

改短间隔时立刻按新间隔算下一次；阈值在下一次采样时按新值判断。世界重启后阈值状态清零（如果启动时人数就低于低阈值，第一次采样会发一次，这是预期的）。

## 发送规则

- 后台线程发送，5 秒超时，失败（连不上、超时、非 2xx）只写日志，不重试、不排队，接收方挂了不会拖慢游戏或登录。
- 日志关键字 `[WebHook]`：`Sent <类型>, status 200`（只写到内存日志）、`Failed <类型>, status 500`、`Timed out <类型>`、`Error <类型>: ...`、`URL not set`、`URL is not a valid http:// or https:// address`。
- 后台仪表盘接口 `GET /api/dashboard` 的 `game.webHook` 有 `enabled`、`sent`、`failed`（启动以来的次数）。
- 钉钉、企业微信、飞书、Telegram 机器人要求固定的报文格式，不能直接填它们的地址，需要自己做一层转换。

## 测试

T-WEB（`Tests/WebAdminChecks`）Run A 在本机起一个接收端（`Tests/WebAdminChecks/HookReceiver.cs`，只监听 127.0.0.1），检查：默认关闭；间隔小于 10 秒被拒；改配置不用重启；地址按密码类处理；8 种登录尝试都发出，失败原因正确；成功登录带账号和 IP；报文里没有密码；登录接口回答不变；定时上报约 10 秒一次；低阈值只发一次；接收端返回 500 时记为失败且不影响登录；关掉开关后不再发送。高阈值和低阈值是同一段对称代码，自动测试里只有 0 个玩家在线，所以只测了低阈值。
