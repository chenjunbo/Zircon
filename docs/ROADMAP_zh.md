# Zircon 改造路线图（去 DevExpress / 移植皓石分支功能 / 客户端跨平台）

> 本文档是这次改造的唯一进度记录。**每完成一个任务：先跑该任务的验收测试 → 通过后勾选状态 → 在文末「进度日志」追加一条记录**。
> 测试没通过的任务不得勾选；跳过的测试必须在日志里写明原因。

- 工作分支：`headless-web-admin`（基于 `master` @ `f60f4a1`）。之后每个阶段都从上一阶段的分支继续开，不直接改 `master`。
- 上游仓库：`D:\code\Zircon`（Suprcode/Zircon，.NET 10）
- 参考分支：`D:\code\mir3fenli`（皓石传奇三，zircon-legend-*）。**两边的网络协议不兼容，只能参考着重写，不能直接复制代码。**
- 状态标记：`[ ]` 未开始 · `[~]` 进行中 · `[x]` 完成且测试通过 · `[-]` 取消 / 不需要（写明原因）

---

## 0. 通用测试规范

所有任务完成后，至少要跑完下面的**回归基线**，再加上任务自己的验收项。

| 编号 | 命令（在仓库根目录执行） | 通过标准 |
|---|---|---|
| T-BUILD | `dotnet build "Zircon Server.sln" -c Debug` | 0 个错误；警告数不超过基线（55 个） |
| T-ITEM | `dotnet run --project Tests/ItemPacketChecks/ItemPacketChecks.csproj -p:BuildInParallel=false` | 输出 `Passed N item packet regression checks`，N 不小于基线（6735） |
| T-LOOT | `dotnet run --project Tests/GroundLootChecks/GroundLootChecks.csproj` | 正常输出 CSV，无异常 |
| T-DISP | `dotnet run --project Tests/DispatcherChecks/DispatcherChecks.csproj` | 输出 `Passed N dispatcher checks`，N 只增不减（当前 23 项，其中 9 项是 LogBuffer 的检查） |
| T-WEB | 先构建 ServerCore，再运行 `dotnet run --project Tests/WebAdminChecks/WebAdminChecks.csproj` | 输出 `Passed N web admin checks`，N 只增不减（当前 755，其中 372 项需要官方数据，见下文 Run C；分三次启动服务器）。这个测试会在临时目录里用测试库真实启动 ServerCore，通过 HTTP 访问，最后发 `exit` 正常关服，所以**已经包含 T-SRV 的启动和正常关服检查** |
| T-MAP | `dotnet run --project Tests/MapCollisionChecks` | 输出 `Passed N map collision checks`（当前 14）。需要官方地图（没有则跳过）：全部地图的碰撞层与原始加载代码逐格一致 |
| T-PATCH | `dotnet run --project Tests/PatchChecks` | 输出 `Passed N patch checks`（当前 48）。补丁生成器写出的清单用启动器自己的读取代码读，名字、校验和、压缩文件都对；没变化不重新压缩；`ServerCore --build-patch` 结果一样；不发给玩家的文件（`Users.db`、数据库副本和备份、日志、`*.ini`、`PatchIgnore.txt` 里写的）不进补丁；补丁里去掉的文件在玩家那边被删除、玩家自己的文件不动、以前补丁发过的设置和日志不删、补丁去掉一半以上的文件时一个都不删。需要先编译 ServerCore |
| T-CDATA | `dotnet run --project Tests/ClientDataChecks` | 输出 `Passed N client data checks`（当前 29）。需要官方 System.db（没有则跳过）：精简后的客户端数据包和原库逐行逐字段对比，并检查客户端代码没有用到被去掉的数据 |
| T-PLUGIN | `dotnet run --project Tests/PluginChecks` | 输出 `Passed N plugin checks`（当前 15）。加载示例插件 `Tests/PluginSample`，再用官方 System.db 的副本驱动 PluginStandalone 命令行 |
| T-PLAT | `dotnet run --project Tests/ClientPlatformChecks` | 输出 `Passed N client platform checks`（当前 48）。客户端自己的按键/鼠标/文字排版/计时器/显示器类型和 WinForms 的逐值、逐属性一致 |
| T-FORK | `dotnet run --project Tests/ForkContentChecks` | 输出 `Passed N fork content checks`（当前 45）。分支怪物 AI 和技能的编号、两个分支玩家技能的属性、P2-17 的开关默认值、二手货耐久、封号移出排行榜；有分支库（`D:\code\ZirconTestData\fork-db-2022` 或 `ZIRCON_TEST_DATA`）时再跑转换工具，核对行数、货币、外形改号、原库不动；有分支作者的 2025 库（`fork-server\datas\Database`）时也转换它，核对没有文件的地图音乐变成无音乐、它的每张地图在服务器包里都有 |
| T-FORKART | `dotnet run --project Tests/ForkArtChecks [官方客户端目录] [分支客户端目录] [补充包目录]` | 输出 `T-FORKART: N passed, 0 failed`（当前 144）。读客户端 `MonsterObject.cs` 里分支怪物那一段：2000+ 的分支外形每个都有绘制代码（没有任何图的火龙除外）、帧表和图库名都存在、分支自己的图库叫 `ForkMon-57/59/60/63`（和官方文件不重名）；新写的龙虾帧表和改用时装的齐天大圣逐帧检查 8 个方向；自己画的月河穿山甲（补充包里的 `ForkMon-31.Zl`）8 个方向每个动画每一帧都有、只含这些帧、不影响其它月河怪物；6 个备用图库（`ForkEquip` 等）里分支独有的图能取到、两边都有的仍用官方的；有两个客户端素材时（默认 `client-latest` 和 `fork-client`）逐个核对每个外形站立帧的图在图库里、而且和分支客户端里的图一致 |
| T-WIN | `dotnet run --project Tests/WindowChecks` | 输出 `Passed N window checks`（当前 42）。SDL 游戏窗口：窗口句柄、客户区大小、位置、边框、置顶、标题；SDL 报的显示器和 Windows 一致；Silk D3D11 和 Vulkan 两条管线画进 SDL 窗口（D3D11 读回后备缓冲区核对颜色，两条都核对缓冲区尺寸）；事件循环：排队的调用、事件送到客户端、关窗先确认；客户端 `SdlGameWindow` 把 SDL 事件转成游戏输入（按键顺序和字符同 WinForms、键码映射、鼠标按下/点击/双击/抬起、滚轮、失焦松开修饰键、输入法文字进输入框、SDL 剪贴板中文）；可选分辨率一直到显示器原生尺寸（4K 屏上有 3840x2160）；P4-6：Vulkan 从 SDL 窗口拿表面（SDL 报的实例扩展、管线确实走 SDL 表面、5 帧都画出并显示、交换链尺寸、改分辨率后重建），不带 Vulkan 支持的窗口走 Win32 句柄 |
| T-AUDIO | `dotnet run --project Tests/AudioChecks` | 输出 `Passed N audio checks`（当前 39）。让 OpenAL Soft 把混音写进 wav 文件（不需要声卡），分析录到的声音：音高、时长、音量（-6 dB 正好一半）、静音、循环、停止、叠加播放、失去焦点时静音；游戏声音文件夹里的所有格式（16 位单/双声道、22050/44100、32 位浮点、24 位、8 位、带 bext 块的游戏原文件）经 `DXSound` 播放都对；默认的 DirectSound 也测一遍（静音播放，没有声卡时跳过） |
| T-EDIT | `dotnet run --project Tests/TextEditChecks` | 输出 `Passed N text edit checks`（当前 65）。第一部分测编辑逻辑（输入、长度上限、单行/多行、选区、按词移动、退格/删除、剪贴板、撤销、密码框、只读、中文和代理对）；第二部分在离屏游戏窗口里建自研 `DXTextBox`，测按键、Tab 切换、鼠标点选/拖选/双击、数字框过滤、多行换行和滚动、密码框，并用 GDI 和 Skia 各画一遍检查字迹和选区，输出 `text-edit-gdi.png` / `text-edit-skia.png` |
| T-TEXT | `dotnet run --project Tests/TextEngineChecks [输出目录]` | 输出 `Passed N text engine checks`（当前 28）。同样的文字分别用 GDI 和 Skia 测量、绘制，比较尺寸（宽 ±10%、高 ±1 像素）和字迹位置（±2 像素），并输出并排对比图 `text-gdi-vs-skia.png`（左 GDI、右 Skia） |
| T-MIRDB | `dotnet run --project Tests/MirDbChecks` | 输出 `Passed N MirDB checks`（当前 12）。不需要测试数据：手工写旧字段类型的库，检查字段类型变化后值不丢 |
| T-ENC | `dotnet run --project Tests/EncryptionChecks` | 输出 `Passed N encryption checks`（当前 30；含 Users.db 单独密钥：客户端拿到的 System.db 密钥打不开 Users.db、旧服务器换密钥后拆开、Users.db 密钥错误被拒）。用种子库验证加密、解密、换密钥、错误密钥被拒、失败时恢复，以及 MirDB 的路径问题 |
| T-PORT | `dotnet run --project Tests/PortableChecks -- <客户端目录>`；Linux：`dotnet publish Tests/PortableChecks -c Release -r linux-x64 --self-contained -o <输出>`，再 `docker run --rm --network none -v <输出>:/app:ro -v <客户端>\Data:/client/Data:ro -w /client ubuntu:20.04 /app/PortableChecks` | 输出 `Passed N portable checks`（Windows 20，Linux 23）。Mac/Linux 版自己的代码：Windows 写法的路径（`.\Data\...`）找得到文件、字体替身、SkiaSharp 解码调色板和游戏加载器一致、光照贴图、用 Windows 写法的名字打开并读出 .Zl 图库 |
| T-SRV | （人工）用官方库加地图启动 ServerCore：把 `D:\code\Debug\ServerCore\` 复制到临时目录，放入官方 System.db 和 `ZirconTestData\server-config\Server.ini` | 日志出现 `Web admin started`、`Network Started`，没有地图相关错误；访问 `/api/health` 返回 `running`；输入 `exit` 后退出码为 0 |

注意：多个项目的输出目录在仓库**外面**（例如 `D:\code\Debug\ServerCore\`）。测试数据和数据库要放在测试专用目录，**不能指向正式数据库**。

`Tests/WebAdminChecks` 已经加入回归基线（T-WEB），Web 后台的每个接口完成时，都要在这里补上对应的检查。

---

## 阶段 0：准备与基线

- [x] **P0-1** 新建分支 `headless-web-admin`
- [x] **P0-2** 记录基线：.NET SDK 10.0.402；全量构建 0 错误 / 55 警告；T-ITEM 通过 6735 项；T-LOOT 正常
- [x] **P0-3** 准备测试数据。网上查过了：上游 Suprcode/Zircon **不公开**数据库和地图，LOMCN 社区一般从各私服作者那里获取；皓石分支的数据（服务端约 800MB，客户端约 3GB）放在百度网盘和 QQ 群里，见分支的 README。
  - 自动化测试**不依赖真实数据**：新增 `Tools/SeedTestDatabase`，生成服务器能接受的最小 `Database/System.db`，内容是金币物品，加上 Gold、GameGold、HuntGold 三种货币（`SEnvir.LoadDatabase` 硬性要求库里有 Gold 货币）。
  - 用法：`dotnet run --project Tools/SeedTestDatabase -- <服务器目录>`。如果目录里已有 System.db，会拒绝覆盖。
  - **官方数据来源（LOMCN 置顶帖 [Zircon Source Files and Setup Guide](https://www.lomcn.net/forum/threads/zircon-source-files-and-setup-guide.102240/)）**：
    - 数据库：MEGA 网盘上的 `Zircon Database 20251014.zip`（1.1 MB，解压后 `Database/System.db` 5.8 MB），已解压到 `D:\code\ZirconTestData\official-db-20251014\`
    - 客户端数据（含地图）：`https://mirfiles.com/resources/mir3/zircon/Client.7z`（1.64 GB，2019 年版），下载到 `D:\code\ZirconTestData\downloads\`；之后用 Launcher 从 `https://mirfiles.com/resources/mir3/zircon/patch/` 补丁到最新
    - 用法：同一份 System.db 要同时放到服务端 `Database/` 和客户端 `Data/`；服务端的 `MapPath` 指向客户端的 `Map\`
    - 帖子要求改的配置：关闭账号激活（RequireActivation=False）、允许开始游戏、幻影船区域填 "Phantom Ship Ent - Teleport Area"、熔岩巢穴区域填 "Lava Area Lv 1 - Entrance"
  - 所有测试数据都在 `D:\code\ZirconTestData\`（不进 git）；你提供的 2022 年分支库挪到了 `fork-db-2022\`，留作阶段 2 的参考。
  - 验收：把 ServerCore 复制到临时目录，生成测试库后启动，日志出现 `Network Started. Listen: 127.0.0.1:7000`。已通过。

- [-] **P0-4 让分支的库能在上游运行**（**已由 P2-15 的转换工具取代**。**优先级下调**：联调改用官方库，见 P0-5。只有将来要把分支服务器的老玩家迁过来时才需要做。MirDB 类型转换的 bug 仍然要修，已移到 P0-6）。你提供的 `System.db`、`Users.db`（2022-06-29）经 `Tools/InspectDatabase` 检查，是**皓石或其他中文分支格式的库**，证据是玩家库里有分支独有的 `AutoFightConfig`（挂机配置），账号上有 `ShengWang`（声望）字段。
  - 能读：内容数据全部加载成功，包括地图 354、物品 1453、怪物 461、NPC 203、技能 162、掉落 13136、刷怪点 1831、任务 59；账号 2、角色 3、物品 8。
  - 需要补数据（否则服务器起不来）：库里**没有 `CurrencyInfo`**，而上游要求必须有 Gold 货币。分支的货币是放在账号字段（`AccountInfo.Gold/GameGold/HuntGold`）上的，上游改成了 `CurrencyInfo` 加 `UserCurrency`。
  - 会丢失的数据：旧事件系统 `EventInfo`、`EventTarget`、`EventAction`（上游已经换成新的事件体系）；`AutoFightConfig`（P2-1 移植挂机时再定格式）；账号上的货币和声望；角色上的 `CanXuanfengZhan`、`CanXuanlonghuansha`、`ShengWang`。
  - **上游 MirDB 有个 bug**：字段类型变宽时（`MapInfo.Weather` 从 Byte 变成枚举 Int32，`GameGoldPayment.GameGoldAmount` 从 Int32 变成 Int64），`DBObject.Load` 会把值转换成**文件里的类型**再赋值，赋值失败的异常被吞掉，结果值被静默重置为默认值。也就是说所有地图的天气都会丢失。
  - 待做：(a) 修复 `DBObject.Load` 的类型转换（改为转换成属性的类型，枚举用 `Enum.ToObject`），并补测试；(b) 写一个转换工具 `Tools/ConvertForkDatabase`：建 Gold、GameGold、HuntGold 三种货币，把账号上的货币迁到 `UserCurrency`，转换结果输出到新目录，**不改原文件**；(c) 用转换后的库启动 ServerCore（T-SRV）。
  - 验收：InspectDatabase 只剩"已知会丢失"的项目；ServerCore 能用转换后的库启动；转换前后内容数据的条数一致。

- [~] **P0-5 官方数据联调环境**：官方 System.db 经 InspectDatabase 检查为**兼容**：无字段类型冲突；只缺上游较新的字段，取默认值；12 张新表为空，包括制作、地下城、里程碑、帮助。加载结果：地图 244、物品 1080、怪物 309、NPC 125、技能 190、掉落 10382、刷怪点 1471、任务 34、货币 5。
  - 已验证：ServerCore 用官方库启动成功（T-SRV）。缺地图文件时会出现"守卫生成失败"和"传送点起点无效"的日志，属于预期现象。
  - 已完成：Client.7z 下载完成，大小与服务器公布的一致，`7z t` 校验通过；用 winget 装了 7-Zip，解压到 `D:\code\ZirconTestData\client-2019\`（2135 个文件，7.5 GB，`Map\` 下 248 张地图）。
  - 测试用的服务端配置：`D:\code\ZirconTestData\server-config\Server.ini`，内容是 `MapPath` 指向客户端的 `Map\`、`AllowStartGame=True`、`LazyLoadMaps=False`。
    - `LazyLoadMaps=False` 只在测试时用，用来验证全部地图都能加载。上游默认是懒加载，启动时只加载 5 张主城地图。
    - 帖子里的 `RequireActivation` 在上游已经没有了：从本机 IP 注册的账号会自动激活（`SEnvir.IsServerMachineIPAddress`），本地测试不用配置。
  - 已验证：配置地图后重跑 T-SRV，"守卫生成失败"和"传送点起点无效"都从约 1900 行降到 0；全量加载地图没有任何报错。
  - **已自动化（P1-10）**：`Tests/WebAdminChecks` 的 Run C 用官方库加地图启动服务器，再用协议级测试机器人 `GameBot` 完成注册 → 登录 → 建角色 → 进入游戏（比奇城），说明服务端的登录流程完全可用。剩下的只是真实客户端（图形界面）这一侧。
  - 待做（人工联调）：运行 Launcher 把 2019 年的客户端数据补丁到最新 → 客户端 `Data/System.db` 换成官方库 → 本地注册、登录、进游戏。幻影船区域、熔岩巢穴区域的 Index 配置现在可以在 Web 后台的「服务器配置 → 怪物」里填写（P1-11 已完成）。
- [x] **P0-6 修复 MirDB 字段类型变宽时静默丢值的问题**（见 P0-4 的分析），补测试，并在提交说明里写明它是上游 bug。
  - 完成说明：`LibraryCore/MirDB/DBObject.cs` 的 `Load`：字段类型变了时，改为转换成**属性现在的类型**（新增 `ConvertStored`：枚举用 `Enum.ToObject`，其他用 `Convert.ChangeType`，固定用 InvariantCulture），装不下的值（比如超出 Int32 的 Int64）仍然留默认值，但只吞转换类异常并计数（`DBObject.ConversionFailures`），不再吞所有异常。
  - 更正 P0-4 的分析：实测**单纯变宽（Int32→Int64、Byte→Int32 枚举、Int16→Int32）原来就没问题**，因为 .NET 反射赋值会自动做基本类型的变宽转换；真正丢值的是其他变化：整数→Decimal、Int64→Int32（值装得下也丢）、整数→Boolean 等。
  - 测试：新增 T-MIRDB（`Tests/MirDbChecks`，10 项）：手工写一个用旧字段类型存的 System.db（9 个字段，覆盖变宽、变窄、整数→Decimal/Boolean/枚举、类型不变），用新类型读入，检查每个值；再保存、重新读入，值不变。旧代码跑这个测试 3 项失败（Decimal、变窄、Boolean），修复后全过。

---

## 阶段 1：服务端无头化 + Web 管理后台（替代 `Server` 项目，即 DevExpress 版 WinForms 管理器）

目标：只用 `ServerCore`（net10.0，跨平台）加浏览器后台，就能完成原来 `Server` 管理器里的全部运营和配置工作；支持 Linux 和 Docker 部署。

### 1A. 基础设施

- [x] **P1-1 主线程任务队列**：新增 `ServerLibrary/Envir/MainThreadDispatcher.cs`，提供 `InvokeAsync(Action)` / `InvokeAsync<T>(Func<T>)`（底层是 `ConcurrentQueue`）。`SEnvir.EnvirLoop` 在进入 `while (Started)` 前调用 `Bind`，每帧开头调用 `ProcessQueue()`，循环退出后调用 `Unbind()`（这时还没排到的任务会被取消）。
  - 实现约定：服务器没运行时调用会被拒绝（`InvalidOperationException`），不会在调用方线程上偷偷执行；在游戏主线程内部调用时直接同步执行（避免死锁）；每帧只处理本帧开始前已入队的任务，防止 Web 请求把主循环拖住。
  - 原因：分支的 Web 后台直接在 HTTP 线程里改游戏对象，有竞态风险。这里规定：**所有写操作必须通过 Invoke 交给游戏主线程执行**。
  - 验收：`Tests/DispatcherChecks`（T-DISP）共 14 项：16 线程 × 1000 次并发调用结果正确、都在循环线程上执行、返回值和异常能传回调用方、出异常后循环继续、嵌套调用不死锁、忙碌帧之后排队的任务能完成、在其他线程调用 ProcessQueue 会被拒绝、停止时待执行任务都有结果；T-BUILD、T-ITEM、T-LOOT
- [x] **P1-2 ServerCore 托管 Web**：`ServerCore.csproj` 加了 `FrameworkReference Microsoft.AspNetCore.App`；新增 `ServerCore/WebAdmin/WebAdminHost.cs`，用 Kestrel 加 Minimal API；提供 `GET /api/health`，它会经过 MainThreadDispatcher 到游戏主线程读取在线人数，2 秒没回应就返回 503 busy。
  - 新配置分区 `[WebAdmin]`（在 `ServerLibrary/Envir/Config.cs`）：`EnableWebAdmin=True`、`WebAdminBindAddress=127.0.0.1`、`WebAdminPort=7080`。**默认只监听本机**，Docker 部署时改成 0.0.0.0（P1-20）；在 P1-3 的登录认证做完之前，不要对外开放。
  - 和旧的 `WebServer.cs` 并存：它默认关闭，用的是 80 端口，和 7080 不冲突。是否合并留到 P1-2b 再评估。
  - 顺带修了上游 ServerCore 的两个缺陷：(1) Ctrl+C 时没有设置 `e.Cancel = true`，进程会被直接杀掉、**来不及存档**；(2) 输入被重定向或关闭时（Docker、服务模式），`Console.ReadLine()` 一直返回 null，主循环空转占满 CPU。现在改为后台线程读命令；新增 `exit`、`quit`、`stop` 命令用于正常关服。
  - `Tools/SeedTestDatabase` 的生成逻辑拆到了 `Seed.cs`，供测试共用。
  - 验收：T-WEB 共 13 项全部通过，包括：health 返回 200 且在线人数是经过游戏主线程读到的；未知路由返回 404；50 个并发请求都成功；绑定 127.0.0.1 时局域网地址访问不到；`exit` 正常关服，退出码 0；Users.db 已保存；Server.ini 在关服时重写并带上 [WebAdmin] 分区；关服后 Web 端口已关闭。T-SRV（官方库加地图）人工验证通过。**Ctrl+C 存档没有做自动化测试**（Windows 上不好用程序发 Ctrl+C），代码改动只有一行 `e.Cancel = true`。
- [x] **P1-3 认证**（方案已和你确认）：后台有两种登录方式。
  - **账号登录** `POST /api/auth/login {email, password}`：只允许 `AccountInfo.Admin = true`、已激活、未被封禁的账号；密码用游戏原有的 PBKDF2 校验（`SEnvir.PasswordMatch`，由 private 改成了 public）。
  - **主密码登录** `POST /api/auth/master {password}`：使用 `[System] MasterPassword`，用于还没有管理员账号时的首次部署。**如果主密码仍是源码里的默认值，或者少于 8 位，就拒绝登录（返回 403 master_disabled）**，因为上游源码是公开的，默认值谁都知道。默认值在读取 Server.ini 之前就记录下来，比较时不依赖写死的字符串。
  - **令牌**：服务端会话（`ServerCore/WebAdmin/AdminSessions.cs`），是 256 位随机值，只保存在内存里。**没有采用分支的 JWT 方案**，原因是：登出和刷新能让旧令牌立刻失效，被取消管理员或被封禁的账号会在下一次请求时被踢出，也不需要管理签名密钥；代价是服务器重启后需要重新登录。另有 `POST /api/auth/refresh`、`POST /api/auth/logout`、`GET /api/auth/me`。
  - **防暴力破解**：按"IP + 登录名"计算失败次数，达到 `WebAdminMaxFailedLogins`（默认 5 次）后，锁定 `WebAdminLockoutTime`（默认 15 分钟），锁定期间连正确密码也会被拒绝，返回 429 和 Retry-After。账号不存在、密码错、不是管理员，返回的错误完全一样，而且都会做一次哈希计算，防止通过响应内容或耗时猜出哪些账号存在。登录成功和失败都写入日志（带 IP，不记录密码）。
  - 新增配置项（`[WebAdmin]`）：`WebAdminTokenLifetime=01:00:00`、`WebAdminAllowMasterPassword=True`、`WebAdminMaxFailedLogins=5`、`WebAdminLockoutTime=00:15:00`。
  - `Tools/SeedTestDatabase/Seed.cs` 现在可以创建测试账号（管理员、普通玩家、封禁、未激活）。
  - 验收：T-WEB 从 13 项增加到 40 项，全部通过，覆盖以上所有规则，另外包括令牌 3 秒过期（第二次启动服务器时验证），以及关服时 Users.db 确实重新写入（比较修改时间）。**还没有测试"账号在登录期间被取消管理员"的情况**，因为目前还没有修改账号的接口，留到 P1-8 补上。
- [x] **P1-4 前端框架**：`ServerCore/wwwroot/`，构建时复制到输出目录。纯静态 HTML、CSS、JS，没有构建步骤，也不依赖第三方库。
  - `index.html` 加 `js/login.js`：登录页，分"管理员账号"和"主密码"两个标签；底部显示服务器状态；中英文切换。
  - `app.html` 加 `js/app.js`：后台外壳，包括顶栏（服务器状态、当前登录者、语言切换、退出）、左侧导航（分组：概览 / 运营 / 游戏数据 / 系统）、按 `#/页面` 切换内容。已完成**仪表盘**，显示服务器状态、在线人数、版本、当前登录信息，每 5 秒刷新。其余页面先占位，显示由哪个路线图任务完成。
  - `js/api.js`：请求封装。令牌存在 **sessionStorage**（关闭标签页即清除；分支存在 localStorage）；在有效期过去 80% 时自动刷新；收到 401 就清除令牌并跳回登录页。`js/i18n.js`：中英文对照表，选择的语言记在 localStorage。
  - 安全：服务端给所有响应加上严格的 CSP（只允许本站脚本和样式，**禁止内联代码**），以及 `X-Frame-Options: DENY`、`nosniff`、`Referrer-Policy: no-referrer`；接口响应加 `Cache-Control: no-store`。页面只用 `textContent` 写入文本，不用 innerHTML。WebRoot 固定为 `wwwroot`，所以 Server.ini、Database 等文件永远不会被访问到。
  - `Tools/SeedTestDatabase` 新增 `--admin <email> <password>` 参数，方便本地打开后台试用。
  - 验收：T-WEB 从 40 项增加到 57 项（页面和脚本能正常返回且类型正确、HTML 里没有内联代码、CSP 等安全头、接口不缓存、Server.ini 和数据库等 6 种私有路径或路径穿越都返回 404）。**浏览器人工测试**（Chrome，2026-12-22）：英文默认显示 → 错误密码提示 → 登录进入仪表盘（显示 Running、0、1.0.0.0、账号和有效期）→ 切换中文 → 打开未实现的页面看到占位提示 → 退出后显示"已退出登录" → 默认主密码登录被拒绝，并给出配置提示；控制台没有 JS 错误。
- [x] **P1-5 测试项目 `Tests/WebAdminChecks`**：在 P1-2 时已经建好，没有用 `WebApplicationFactory`，而是**真实启动 ServerCore 进程**，加上临时测试库，做黑盒测试，已纳入回归基线（T-WEB）。之后每做一个接口，都要在这里补上对应的检查。

### 1B. 运营功能（对应 `Server/SMain.cs` 主窗口 + 用户数据视图）

| 任务 | 替代的 DevExpress 视图 | 参考的分支实现 | 状态 |
|---|---|---|---|
| **P1-6** 仪表盘：在线人数、启动/停止、内存、存档、强制 GC | `SMain`（UpdateInterface / Start / Stop） | `DashboardEndpoints.cs`、`ServerControl.cs`、`app.js` 仪表盘页 | [x] |
| **P1-7** 系统日志和聊天日志（实时，SSE 或轮询） | `SystemLogView`、`ChatLogView` | `LogBuffer.cs`、`LogEndpoints.cs`、`js/pages/logs.js` | [x] |
| **P1-8** 账号管理：查询、封禁、改身份、重置密码 | `AccountView` | `GameThread.cs`、`AccountEndpoints.cs`、`js/pages/accounts.js` | [x] |
| **P1-9** 角色管理：查询、改等级、背包/仓库查看、恢复删除的角色 | `CharacterView` | `CharacterEndpoints.cs`、`js/pages/characters.js` | [x] |
| **P1-10** 在线玩家：踢人、传送、发物品、禁言 | — | `PlayerEndpoints.cs`、`js/pages/players.js`、`Tests/WebAdminChecks/GameBot.cs` | [x] |
| **P1-11** 服务器配置（`Config` 的全部字段，按分区编辑并保存） | `ConfigView` | `ConfigEndpoints.cs`、`js/pages/config.js` | [x] |
| **P1-12** 用户数据：邮件、掉落记录、攻城统计、元宝支付记录 | `UserMailView`、`UserDropView`、`UserConquestStatsView`、`GameGoldPaymentView`、`GameStoreSaleView` | `UserDataEndpoints.cs`、`js/pages/userdata.js` | [x] |
| **P1-13** 数据库加密设置 | `DatabaseEncryptionForm` | `ServerLibrary/Envir/DatabaseEncryption.cs`、`EncryptionEndpoints.cs`、配置页的「数据库加密」 | [x] |

> **P1-13 说明**
> - 接口：`GET /api/encryption` 返回是否开启、密钥指纹（SHA-256 的前 8 位十六进制）、两个库文件当前是加密、明文还是不存在。`POST /api/encryption {enabled, key?, newKey?}` 可以开启、关闭或更换密钥，**必须先停止游戏世界**（否则返回 409 not_stopped）。修改期间持有启动锁（`ServerControl.RunWhileStopped`），世界不能同时启动。**密钥从不返回**，只保存在 Server.ini 里。日志记录操作内容和指纹。
> - 流程（`DatabaseEncryption.Rewrite`，Web 和旧的 WinForms 窗口共用）：先确认旧密钥能读出每个文件的文件头 → 备份到 `Database/EncryptionBackup-<时间>/` → 读入 → 用新密钥**重写全部文件**（新增 `Session.RewriteAll`）→ 重新读一遍，核对记录数和文件格式 → 任何一步失败都恢复备份和原密钥。
> - **修掉的问题**（都有测试覆盖）：
>   1. **原来的加密窗口只会加密 Users.db，System.db 仍是明文**：它调用的 `Session.Save` 会跳过没有改动的文件。已用测试复现。
>   2. **AES 用错密钥并不会报错，而是读出乱码**：重写会把乱码写回去、毁掉数据库；**服务器启动时也一样**，下次存档会覆盖 Users.db。新增 `Encryption.CurrentKeyReads`：解密第一个数据块，检查文件头是否合法。重写之前、加载数据库之前都会先检查。
>   3. `Encryption.GetReader` 判断"文件已加密但没有密钥"并报错时，**没有关闭已经打开的文件**，导致文件一直被锁。
>   4. MirDB 的文件路径是用"目录 + System.db"直接拼出来的，目录末尾没有斜杠时，会读到空库、把文件写到别处。现在统一补上斜杠，并检查确实读到了 System.db。
>   5. 环境线程**启动失败**（例如数据库读不出来）时，不再让整个进程崩溃，而是记录日志、回到"已停止"状态，Web 后台保持可用。
> - 前端：配置页左侧最后一项是「数据库加密」，显示状态、指纹、两个文件的状态，有开启、换密钥、关闭三个按钮。游戏世界运行时按钮不可用，并提示先停止。
> - 测试：新增 T-ENC 共 21 项；T-WEB 新增 17 项，覆盖运行中被拒、非法密钥、开启后两个文件都加密、生成备份、ini 写入、不回显密钥、加密库能正常启动和登录、**用读不出的库启动会被拒绝但进程不退出**、换密钥、关闭、日志里不出现密钥。Chrome 人工测试：开启 → 显示已加密和指纹 → 关闭 → 明文；启动世界后数据完整。
> - **安全提醒**（已写在页面上）：上游会在每个客户端连接时把这个密钥发过去（`S.Connected.DatabaseKey`，客户端要用它读 System.db），所以这个加密只能防止直接复制数据库文件，**不能当作真正的机密**。Users.db 用的是同一把密钥。以后可以考虑 Users.db 单独用一把密钥，或者只加密 System.db，放到阶段 2 再评估（见风险第 9 条）。


> **P1-12 说明**
> - 接口：`GET /api/userdata/{mail|drops|conquest|payments|sales}?q=&sort=&desc=&page=&pageSize=` 是一个通用的只读列表。服务端同时返回列定义（键和类型），前端据此画表格。支持按任意列排序。搜索会匹配所有文本列，以及账号邮箱、角色名。`GET /api/userdata/mail/{编号}` 返回邮件正文和附件，`GET /api/userdata/payments/{编号}` 返回 PayPal 的原始通知内容。
> - 设计取舍：原来的 DevExpress 表格可以直接编辑这些记录，但它们都是玩家的历史记录，改了容易造成数据不一致，所以这里**只读**。要改邮件、补发物品，可以在 P1-14 通用编辑器里做，或者通过 P1-10 的发物品功能。
> - 前端：顶部是 5 个分类，有搜索、表头排序和翻页；点邮件或充值的行可以看详情；账号链接到 `#/accounts/<编号>`（**账号页现在也支持直接用地址打开详情**），角色链接到 `#/characters/<编号>`。
> - 种子工具：每个有角色的账号会各生成一条邮件（附 7 个 Test Potion）、掉落进度、商城销售、元宝充值和攻城统计。
> - 测试：T-WEB 新增 15 项，覆盖 5 种列表、未知分类返回 404、按邮箱和标题搜索、邮件详情和附件、充值的原始通知、攻城统计链接到角色和职业、排序、翻页。Chrome 人工测试：5 个分类都能切换，邮件和充值详情正常，账号链接能直接打开账号详情，控制台没有错误。测试中发现种子工具没有给攻城统计填职业，已修复，并补了检查。


> **P1-11 说明**
> - 接口：`GET /api/config` 通过反射列出 `Config` 的全部 11 个分区、126 个字段，和 ConfigReader 读写 ini 的规则一致。每个字段带类型、当前值、最小值，以及是否需要重启：标 world 的在仪表盘停止再启动游戏世界即可生效，例如网络地址、端口、地图目录、按需加载、网页服务；标 process 的要重启整个程序，即 Web 后台的开关、地址和端口。`PUT /api/config {values:{名称:值}}` **一次提交、全部校验、要么全部生效要么都不生效**：类型；端口 1–65535；IP 格式；时长格式和最小值（例如存档间隔至少 30 秒）；整数不能为负，MaxLevel 等至少为 1，MaxCurse 必须 ≤ 0；钓鱼奖励的最小值不能大于最大值；字符串不能含换行，防止注入 ini。值在游戏线程上修改，然后立即写入 Server.ini。只有真正变化的项会被应用并写日志。修改倍率会通知游戏重新计算服务器 Buff（和原来的 ConfigView 一样）；修改版本文件会重新计算校验值。
> - 安全：主密码、同步密钥、邮箱密码、加密密钥**从不返回**，只告诉前端是否已设置，可以写入新值，日志里显示为 `(secret)`。修改主密码后，其他主密码会话会全部退出。用主密码登录时不能关闭"允许主密码登录"，防止把自己锁在外面。数据库加密的两个字段在这里只读，留给 P1-13 做专门的流程。
> - 前端：左侧是分区，右侧是字段，字段名用中文显示，下面附上原始键名。有未保存的修改时，对应的分区和行会加标记。保存后提示是否需要重启。字段错误显示在对应输入框下面。
> - 测试：T-WEB 新增 30 项，包括各种非法值、一个错误让整批都不生效、写入后立即生效并写入 ini、修改主密码后旧会话失效、旧密码被拒、新密码可用、日志中隐藏密钥、关服后修改仍然保留。Chrome 人工测试（官方数据）：经验加成改成 100 后保存，ini 和日志都正确；IP 填 abc 被拒，并在字段下方显示错误；撤销功能正常；控制台没有错误。
> - 注意：修改 `wwwroot` 之后要**重新构建 ServerCore** 才会复制到输出目录（人工测试时踩过这个坑）。


> **P1-10 说明**
> - 接口：`GET /api/players`（在线列表：角色、账号、职业、等级、地图和文件名、坐标、IP、是否死亡、GM、观看人数、在线时长，以及各阶段的连接数），`POST /api/players/{角色编号}/teleport`（`map` 可以填文件名、地图名或 `#编号`，可以带 x、y；**先按文件名匹配**，因为比奇城的文件名就是 `0`；坐标越界返回 400，墙格返回 409 blocked；不填坐标就随机选一个可走的格子；`town:true` 回城，**死亡时就回城复活**），`…/give`（和 @make 一样：货币直接进钱包，其他物品按堆叠数量放进背包，背包满了就部分发放，并返回实际发了多少；默认带 GM 标记），`…/message`（以 GMWhisperIn 类型发送，前面加 `[GM]`），`POST /api/players/announce`（全服公告，发给游戏中和观看中的连接），`GET /api/lookup/maps|items`（表单的自动补全）。踢下线、改等级复用 `/api/characters`，禁言复用 `/api/accounts`。文本去掉控制字符，最长 200 个字符。每次操作都写日志。
> - **测试机器人 `Tests/WebAdminChecks/GameBot.cs`**：直接用 LibraryCore 的包和 TCP 实现了一个最小客户端（握手、ping、注册、登录、建角色、进入游戏，以及按条件等待某个包）。客户端解析部分包时要查 `Globals.*List`，所以机器人启动前会从 System.db 的临时副本加载这些列表（`GameBot.LoadClientDatabase`），做法和真客户端一样。另外有一个**人工测试辅助模式**：`dotnet run --project Tests/WebAdminChecks -- --bot <游戏端口> <System.db> <email> <密码> <角色名>`，可以让一个机器人一直在线。
> - **Run C**（找不到官方数据就自动跳过；路径可以用环境变量 `ZIRCON_TEST_DATA` 指定）共 48 项：注册、登录、建角色、进入游戏、在线列表、私信和公告**客户端确实收到 Chat 包**、发物品（客户端收到 ItemsGained，角色页面里能看到）、发金币（收到 CurrencyChanged，账号金币增加）、各种参数校验、传送到其他地图（收到 MapChanged）、按 #编号选地图、回城、**在线改等级**（收到 LevelChanged）、在线角色不能删除、在线禁言、**踢下线**（断开原因是 Kicked，在线列表清空）、**在线封号**（断开原因是 Banned，之后登录被拒并显示封号原因，解封后能登录）、**在线重置密码**（断开原因是 AnotherUserPassword，旧密码被拒、新密码可用）。P1-8 和 P1-9 里留着"需要客户端"的在线场景，到这里全部补上了。
> - **Chrome 人工测试**（官方数据，机器人在线）：列表显示 UiWarrior 在比奇城；传送到 D004（Banya Valley South）；发放 500 金币；改等级到 30；发私信；机器人站着不动被怪打死后，状态显示"死亡"；死亡时点回城原来只报错，**改成回城复活**后用脚本复现验证：在 D004 约 25 秒后死亡 → 回城 → 回到比奇城，dead=false；踢下线后列表清空；控制台没有错误。
> - 发现的问题：**上游的角色名规则只允许英文字母和数字**（`Globals.CharacterReg`），中文名建不了角色。已记入风险第 7 条。


> **P1-9 说明**
> - 接口：`GET /api/characters?q=&filter=(active|online|deleted)&page=`（可以按角色名或账号邮箱搜索，按等级排序；返回 `maxLevel`，即经验表的长度），`GET /api/characters/{index}`（基本信息、坐标、HP/MP、行会、伴侣；**装备**用部位名显示，**背包**按格子排列，**账号仓库**不含零件仓库；还有技能列表），`POST …/level`（1–maxLevel；在线时走 `PlayerObject.Level` 加 `LevelUp()`，和 @level 命令一样，会立即重新计算属性并通知客户端；离线时直接改；经验都清零；已删除的角色不能改），`…/delete`（软删除，角色在线时不能删），`…/restore`（和建角色的规则一致：账号下未删除的角色不能超过 `MaxCharacterCount`=4，名字不能和其他未删除角色重复），`…/kick`。每次操作都写日志。
> - 前端 `js/pages/characters.js`：列表、详情（装备、背包、仓库三张表，绑定和附加属性用标记显示）、改等级、两次点击确认删除、恢复。支持 `#/characters/编号` 直接打开某个角色，账号详情里的角色名就链接到这里。
> - `Tools/SeedTestDatabase`：`TestAccount` 新增 `Characters`（每个角色自带装备的 Test Sword 和背包里 5 个 Gold，账号仓库里有 42 个 Test Potion）；命令行新增 `--player <email> <pw>` 和 `--character <email> <名字> <职业> <等级> [deleted]`。
> - 验收：T-WEB 新增 18 项，共 138 项：列表和筛选、按名字或邮箱搜索、装备部位、背包和仓库物品数量、404、等级范围、离线改等级、已删除角色不能改等级、软删除和重复删除、恢复、名字被占用时拒绝恢复（name_taken）、恢复未删除的角色返回 409、踢离线角色返回 409；**持久化**：停止 → 启动后等级和恢复状态还在。**Chrome 人工测试**（种子库，中文角色名）：从账号详情点角色名跳转到角色页面，装备、背包、仓库显示正确；改等级 35→40；两次点击删除，列表显示"已删除"；恢复；切换英文后各列正常；控制台没有错误；日志有 3 条记录。
> - ~~还没测：在线角色改等级~~ → 已在 P1-10 的 Run C 中用测试机器人覆盖。


> **P1-8 说明**
> - 新增 `ServerCore/WebAdmin/GameThread.cs`：所有读写游戏数据的接口都通过它在游戏主线程执行。游戏世界没在运行时返回 503 `world_stopped`；主循环 10 秒内没有响应时返回 503 `busy`，并提示"操作可能稍后仍会生效"；返回的数据必须在主线程里先生成好列表（ToList），因为序列化是在网络线程上做的。
> - 接口：`GET /api/accounts?q=&filter=&page=&pageSize=`（q 可以搜邮箱、角色名、IP；filter 可选 online / admin / banned / chat-banned / inactive；按最后登录时间排序），`GET /api/accounts/{index}`（详情、货币、角色列表），`POST …/ban`（必须填原因；minutes 不填表示永久，实际为 100 年；如果在线会被踢下线），`…/unban`、`…/chat-ban`（0 表示解除）、`…/flags`（admin / observer / activated）、`…/password`（规则和游戏一致：5–15 位、不含空格；重置后踢下线，并让该账号在后台的登录全部失效）、`…/kick`。
> - 安全：**不返回**密码哈希、密保问题和答案、激活和重置密钥；不能封自己、不能取消自己的管理员身份、不能停用自己的账号（返回 409 `self`）；取消管理员身份、停用账号、重置密码都会立刻让该账号在后台的登录失效；每次操作都写日志，记录操作人、身份和 IP，日志里不会出现新密码。
> - 前端 `js/pages/accounts.js`：搜索栏、分页表格（带状态标记）、详情（基本信息和角色表）、操作区（封号/解封、禁言、身份、重置密码、踢下线）。重置密码需要在 5 秒内点两次确认。
> - 顺带修复：`Tools/SeedTestDatabase` 的注册时间原来用本地时间写入，和游戏不一致（游戏用 UTC），已改成 UTC。这是浏览器测试时发现"注册时间比封号到期还晚 13 小时"才查出来的。
> - 验收：T-WEB 新增 33 项，共 120 项：列表、搜索、筛选、分页、详情不泄露敏感字段、404、封号参数校验、不能封自己、封号/解封、禁言、授予管理员后能登录后台、取消后会话立刻失效、不能取消自己的管理员身份、密码规则、重置后旧会话失效且新旧密码表现正确、踢离线账号返回 409、操作写入日志且不含密码。**持久化验证**（P1-6 时留下的）：修改账号 → 停止游戏世界 → 再启动 → 管理员身份的撤销、观察者标记、禁言、新密码都还在。**Chrome 人工测试**（种子库）：列表、详情、未填原因时有提示、封号后列表显示"封号中"、解封、两次点击确认重置密码、curl 验证旧密码返回 401 新密码返回 200、服务器日志有 3 条操作记录；控制台没有错误。
> - ~~还没测：在线玩家被封号或踢下线~~ → 已在 P1-10 的 Run C 中用测试机器人覆盖（断开原因分别是 Banned、Kicked、AnotherUserPassword）。


> **P1-7 说明**
> - 新增 `ServerLibrary/Envir/LogBuffer.cs`：带序号的环形缓冲区。`SEnvir.SystemLog` 和 `SEnvir.ChatLog` 各保留最近 5000 条。多个读者可以各自读取"某个序号之后"的内容，互不影响（原来的 `DisplayLogs` 队列，取走一条就少一条）。时间统一用 UTC，由浏览器换算成本地时间显示。
> - 接口 `GET /api/logs/system|chat?after=序号&limit=条数`：返回 `entries`、`last`、`missed`（读得太慢、已被覆盖的条数）、`more`（还有没读完的）。前端每 2 秒轮询一次。不用 SSE，因为浏览器的 EventSource 不能带 Authorization 头。
> - **顺带修复上游的 3 个问题**：①控制台模式（ServerCore）下 `SEnvir.Log` 只输出到控制台，**从来不写 Logs.txt**，现在会写了；②`".\\Logs.txt"` 在 Linux 上会变成文件名的一部分，已改为 `Logs.txt` 和 `Chat Logs.txt`；③日志线程每 10 秒写一次，停服时最后几秒的日志会丢，现在环境停止时会补写一次（加了锁，防止和日志线程同时写）。另外，控制台模式下不再往没人读的 `DisplayChatLogs` 里写。
> - 前端：`js/ui.js` 存放公共函数和页面注册表；每个页面一个文件，放在 `js/pages/`；页面切换时，外壳会统一清理该页的定时器（`ctx.every`）。日志页面有系统日志和聊天日志两个页签，支持筛选、暂停/继续、清空显示（只清空本页，不影响服务器上的日志）、自动滚动到最新；每个页签最多保留 2000 行；被覆盖丢失的行数会提示用户去看日志文件。
> - 验收：T-DISP 新增 9 项 LogBuffer 检查（空读取、读取最新、按 limit 截取、增量读取、追上后返回空、覆盖后统计丢失条数、limit 上限、8 线程共 4 万次并发写入的序号唯一）。T-WEB 新增 10 项（需要登录、包含启动和后台操作的日志、带序号和时区、追上后为空、新日志在下次轮询出现、limit、聊天接口、错误参数返回 400、控制台模式写 Logs.txt 并包含关服前最后几行、没有 `.\` 开头的文件名），共 87 项。**用官方数据在 Chrome 中人工测试**：日志页面显示启动日志，时间为本地时间；用 curl 制造一次登录失败，2 秒内出现在页面上；筛选 "Web Admin" 后显示 3/7 行；切换到聊天页签显示 0 行（没有玩家在线）；仪表盘在代码拆分后仍然正常；浏览器控制台没有错误；关服后 Logs.txt 最后一行是 "Network Stopped."。
> - 还没测：聊天日志里出现真实聊天内容。机器人目前还不会发聊天（可以给 GameBot 加一个 C.Chat），以后补上。


> **P1-6 说明**
> - 接口：`GET /api/dashboard` 返回状态（stopped / starting / running / stopping）和一份在游戏主线程上取得的数据快照（在线、连接、观察者、对象、每秒循环、连接延迟、存档耗时、上次存档、网络流量和速度、已发送邮件），另外包含进程数据（内存占用、托管堆、GC 次数、线程数、CPU 时间、运行时长）。主循环 2 秒内没有响应时，标记 `busy`，只返回进程数据。`POST /api/server/start|stop|save|gc` 分别对应原来的按钮；状态不对时返回 409（`not_stopped` / `not_running` / `already_saving`）。每次操作都会写入日志，记录是谁、用什么身份、从哪个 IP 操作的。
> - **新增 `ServerCore/ServerControl.cs`，把"停止游戏世界"和"关闭进程"分开**：在后台停止游戏世界后，进程和后台网站都保持运行，可以再次启动；控制台输入 exit、Ctrl+C、**SIGTERM（docker stop / systemd，新增）** 才会关闭整个进程，关闭前会等存档完成。在启动过程中收到关闭请求，会等启动完成后再执行。
> - `SEnvir.SaveNow()`：手动存档，和定时存档共用同一套逻辑；正在存档时返回 false。新增 `SEnvir.LastSaveTime`。
> - 前端：仪表盘分为"服务器控制、游戏世界、延迟与存档、网络、进程"几块，每 5 秒刷新一次。停止需要在 5 秒内点两次确认，页面里不弹浏览器对话框。按钮会根据当前状态自动变为可点或不可点。
> - 注意：MirDB 只有在用户数据有改动时才会重写 Users.db，所以"停止后数据已保存"不能用文件修改时间来测。这项改到 P1-8（账号编辑）里测：改数据 → 停止 → 启动 → 检查数据还在。
> - 验收：T-WEB 共 77 项（新增 20 项：未登录时拒绝访问、仪表盘数据、存档完成、GC、各种 409、停止后进程不退出、停止时账号登录返回 503 但主密码登录和已有会话仍可用、重新启动后可以正常登录、游戏世界停止时输入 exit 能正常退出）。**用官方数据库和地图人工测试**（Chrome）：6,930 个对象，每秒约 10 万次循环，内存 171 MB；立即存档 → 显示"上次存档"时间；内存回收：托管堆 73 MB → 67 MB，耗时 66 ms；两次点击停止 → 已停止 → 启动 → 正在启动 → 运行中（约 10 秒重新加载全部数据）；服务器日志中 0 个异常，浏览器控制台 0 个错误。人工测试时发现"内存回收"按钮用过后不会恢复可点，已修复。


每项的验收：WebAdminChecks 覆盖对应 API（成功路径 + 权限拒绝 + 参数非法）；在浏览器里人工走一遍；T-BUILD、T-ITEM。

### 1C. 游戏内容编辑器（对应 `Server/Views/*InfoView`，共约 40 个）

做法：先做一个**通用的 DBObject 表格编辑器**（P1-14），通过反射读取 `SystemModels` 的字段，支持增、删、改、批量粘贴、关联字段下拉。大部分视图可以直接复用它；只有复杂的视图单独做页面。

- [x] **P1-14 通用表格编辑器**：`GET/PUT/POST/DELETE /api/db/{type}`，字段元数据接口，前端是通用网格页面。
  - 完成说明：`ServerCore/WebAdmin/DbEditor.cs` 和 `DbEditorEndpoints.cs`。编辑器像原来的 SMain 一样，单独打开一个 System 模式的 MirDB 会话，和运行中的游戏世界互不影响：修改先留在编辑器里，点「保存到 System.db」才写盘（P1-24 之后，大部分改动保存时直接应用到运行中的游戏；客户端也要换成新的 System.db，见 P1-23）。
  - 接口：表清单（只列系统表，用户数据表和 SystemDatabaseInfo 不出现）、字段元数据（类型、枚举值、引用目标、下属列表）、分页/搜索/排序/按引用筛选（`where=Item:3`）、单行详情、修改（所有值先校验，有一个错就全部不改）、新增、批量（最多 500 行，同样全对才生效）、删除、保存、放弃、引用下拉查询。
  - 安全措施：删除和「在下面插入」必须先停止游戏世界；删除前检查引用：被其他系统数据或玩家数据（Users.db）引用时拒绝（409 referenced），带下属数据（例如物品的掉落行）时先提示，确认后才连同删除（`cascade=true`）；插入会把后面的行编号加 1，并同步改写 Users.db 里玩家物品等引用（等同 SMain.ShiftUserDatabaseReferencesAfterInsert），要求编辑器没有未保存的修改，插入后立即保存；编辑器有未保存修改时，数据库加密操作会被拒绝（409 editor_unsaved）；所有操作写日志。
  - 前端：`js/pages/db.js`，导航「游戏数据 → 全部数据表」，路由 `#/db/<表>/<行>`。页面上方显示未保存/已保存的状态；引用字段带搜索建议，可以点击跳转；下属数据可以点进去查看（自动筛选）；删除和插入在页面内确认，不弹浏览器对话框。P1-15 会把物品、怪物等导航项接到这个编辑器。
  - 修复：只接收 HttpContext、返回 Task 的 lambda 会被 ASP.NET 当成 RequestDelegate，返回值被丢掉（保存接口返回空的 200），已改成显式 Delegate。
  - 要复刻 `SMain.InsertRowAfterFocusedObject` 和 `ShiftUserDatabaseReferencesAfterInsert` 的插入语义（插入行之后，要修正用户数据里的引用）。
  - 验收：增删改之后 `Session.Save`，重启加载，数据一致；插入行之后用户引用正确（单独写一项测试）
- [x] **P1-15 用通用编辑器批量接入下面这些视图**（每接一组勾一次）：
  - 完成说明：「游戏数据」下面的物品、怪物、地图、NPC 与任务、技能与成长、经济与玩法六个菜单都复用 P1-14 的编辑器，每个菜单只列本组的表（分组写在 `js/pages/db.js` 的 GROUPS 里，路由 `#/items/<表>/<行>` 等）；指向组外表的链接跳到「全部数据表」。自动测试会检查**每张可编辑的表都至少属于一个菜单**（测试当场发现漏了 WorldEventTrigger，已补上）。
  - WinForms 视图里的「保存」「插入行」由编辑器提供；「导入/导出 JSON」在 P1-16 做。MapInfoView 里矿区（Mining）的区域下拉只列当前地图的区域，Web 版暂时列出全部区域，由服务端校验引用存在。
  - `NPCListView` 显示的是 NPC 脚本变量（`GameNPCList`，存在 Users.db），放到「用户数据 → NPC 脚本变量」，和其他用户数据一样**只读**（见风险 #8）。
  - [x] 物品类：`ItemInfoView`、`ItemInfoStatView`、`SetInfoView`、`WeaponCraftStatInfoView`
  - [x] 怪物类：`MonsterInfoView`、`MonsterInfoStatView`、`DropInfoView`、`RespawnInfoView`
  - [x] 地图类：`MapInfoView`、`MapRegionView`、`SafeZoneInfoView`、`MovementInfoView`、`InstanceInfoView`、`DungeonInfoView`
  - [x] NPC 和任务：`NPCInfoView`、`NPCPageView`、`NPCListView`、`QuestInfoView`、`StoreInfoView`
  - [x] 角色成长：`BaseStatView`、`MagicInfoView`、`DisciplineInfoView`、`FameInfoView`、`MilestoneInfoView`
  - [x] 经济和玩法：`CurrencyInfoView`、`BundleInfoView`、`LootBoxInfoView`、`CraftingInfoView`、`FishingInfoView`、`CompanionInfoView`、`CastleInfoView`、`EventInfoView`、`HelpInfoView`
- [x] **P1-16 JSON 导入导出**：把 `Server/Helpers/JsonExporter.cs` 和 `JsonImporter.cs` 迁到 ServerLibrary，Web 上提供下载和上传。
  - 完成说明：真正干活的转换器（`DBObjectConverter`、`ImportReferenceResolver`）本来就在 ServerLibrary；`Server/Helpers` 里剩下的只是 WinForms 对话框，随 P1-21 一起删除。Web 版：`GET /api/db/{表}/export[?indexes=1,2]` 下载 JSON（格式和原来桌面版导出的一样，可以互相导入）；`POST /api/db/{表}/import` 上传。导入规则和原来一样：按 `[IsIdentity]` 字段（例如物品名）匹配已有行，匹配上就更新，没有就新增，下属列表整体替换。导入的内容进编辑器，要点保存才写入 System.db。
  - 安全措施：导入前编辑器不能有未保存的修改；导入失败（文件格式错、枚举值不存在等）时丢弃编辑器副本、从 System.db 重新加载，所以**失败不会留下半截数据**；文件上限 64 MB；导入导出都写日志。
  - 页面：每个数据表的工具栏有「导出 JSON」「导入 JSON」，编辑某一行时可以「导出这一行」。
  - 修复：`DBObjectConverter` 的转换器缓存是静态的，只按类型缓存，会一直记住第一次用到的数据库会话。桌面版只有一个会话所以没暴露；Web 编辑器保存/放弃后会重新加载会话，第二次导入就会写进旧会话（导入"成功"但什么都没改）。已改为按会话缓存，并加了锁。
  - 验收：导出后再导入，前后数据一致（往返测试）
- [x] **P1-17 诊断**：把 `Server/Diagnostics/OrphanDiagnostic.cs`（孤儿数据检查）和 `DiagnosticView` 迁成 API + 页面
  - 完成说明：`OrphanDiagnostic.cs` 移到 `ServerLibrary/Diagnostics/`（没有 WinForms 依赖，桌面版照样能用）。新增 `ServerCore/WebAdmin/DiagnosticsEndpoints.cs` 和页面「系统 → 诊断」：①网络数据包统计（对应 DiagnosticView）：开始/停止统计、清零、按名称筛选、按次数/耗时/大小排序，开启时每 3 秒刷新；②用户数据孤儿行（对应 OrphanDiagnosticView）：扫描、清理（页面内确认，把孤儿行标为临时数据，下次保存时丢弃），带文字报告。两者都读运行中的游戏数据，所以在游戏线程执行，游戏世界停止时返回 503。
  - 测试：Run A 检查开关、清零、扫描、清理需要 confirm；Run C 用机器人发聊天包，确认双向数据包都被统计。
  - 又碰到一次 ASP.NET 的坑：只接收 HttpContext、返回 Task 的 lambda 会被当成 RequestDelegate，结果被丢掉。已全局检查，只剩不返回 Task 的写法。
- [x] **P1-18 地图查看器**：`MapViewer` 依赖 RenderingCore 加 WinForms。Web 版用服务端渲染 PNG 瓦片，或者在前端用 Canvas 读取地图格子数据。**先评估再做**，必要时降级为只读的网格视图。
  - 评估：旧 MapViewer 的实际用途是**给地图区域（MapRegion）画范围**（地图贴图只是底图，要读客户端 .Zl 美术资源）。区域只关心格子，所以 Web 版用「可走/阻挡格子图」做底图，不需要美术资源，也不需要服务端渲染瓦片；画区域的功能完整保留（不是只读）。以后 P1-22 换成碰撞层文件也能直接用。
  - 完成说明：新增 `ServerLibrary/Models/MapGrid.cs`（读地图文件的宽高和可走格子），游戏的 `Map.Load` 也改用它（P1-22 只需改这一处）。接口 `ServerCore/WebAdmin/MapViewEndpoints.cs`：`GET /api/mapview/{地图}`（格子位图 + 区域列表）、`GET/PUT /api/mapview/region/{区域}`（区域格子，存储规则和旧 MapViewer 一样：密集时存整图位图，稀疏时存点列表）。改动进数据编辑器的会话，和其他编辑一样「保存到 System.db」后生效。页面「内容 → 地图查看」：Canvas 显示，Ctrl+滚轮缩放、拖动平移，画笔/橡皮（1–15 格，默认只画可走格子），应用/撤销；数据编辑器里 MapInfo 行有「在地图上查看」，MapRegion 行有「在地图上画区域」。
  - 测试：T-WEB Run C 用官方数据新增 20 项：格子图与地图文件逐格对照（800×800）、区域格数与 Size 一致、原样写回、改成 3 格（点列表）和全部可走格（位图）都能准确读回、错误长度/非 base64 拒绝、404、需要登录、放弃修改后恢复。Chrome 人工测试：比奇城显示正常，9×9 画笔加了 80 格（1 格阻挡被跳过）、橡皮恢复、应用后编辑器里 Size 变成 101、链接互通。
  - **补充（2026-12-23，和旧服务端逐项对照后补的）：地图画面底图**。新增 `ServerCore/WebAdmin/MapArt.cs`：服务端自己解码客户端 .Zl 图库（v0/v1/v2 无图集页；DXT1、DXT5、BGRA；不用 DirectX，Linux/Docker 也能用），按客户端的画法画地砖和中层/前层（只画整格的 = 地表；选「地表和物体」再画房屋树木等），输出 PNG（每格宽 1–48 像素，保持 3:2，最大 4096 宽、1600 万像素，最近一张缓存）。`GET /api/mapview/{地图}/art?cellPx=&objects=`；地图页加「底图」选择（只显示格子 / 地表 / 地表和物体），格子图半透明叠在上面，照样能画区域。服务器设置新增 `[WebAdmin] WebAdminClientPath`（客户端文件夹，默认空 = 不画）。ZL2 新格式图库暂不支持（画成空白）。
- [x] **P1-19 SyncForm**（数据同步）：先弄清它的用途再决定，可能并入 P1-16
  - 调查结果：和 P1-16 不是一回事。SyncForm 是「把本机 System.db 推到另一台服务器」：POST 到 `SyncRemotePreffix?Type=SystemDBSync&Key=SyncKey`，对方的旧 Web 服务（`WebServer.SystemDBSync`，需要 `AllowSystemDBSync`）备份旧文件后覆盖 System.db，对方下次启动游戏世界时生效；典型用法是开发机改好数据推到正式服。ConfigView 里还有「同步到本地」：把 System.db 复制到 `ClientPath\Data\`。
  - 完成说明：`ServerCore/WebAdmin/SyncEndpoints.cs`：`GET /api/sync`（状态，不返回密钥）、`POST /api/sync/local`（复制到客户端 Data 目录，先写临时文件再替换）、`POST /api/sync/remote`（推送）。目标地址和密钥**只从配置读**，网页不能随便填地址；编辑器有未保存修改时拒绝。页面：数据编辑器横幅上的「复制到客户端」「推送到远程服务器」。
  - 安全加固（接收端）：`SyncKey` 为空、短于 8 位或等于源码里的默认值时，**拒绝接收推送**（以前用默认密钥就能覆盖别人的 System.db）；密钥比较改为定长比较。发送端同样拒绝弱密钥。这会影响还在用默认 SyncKey 的旧部署：需要两边都改成私有密钥。
  - 测试：Run A 里让服务器推给自己（打开旧 Web 服务，端到端走一遍接收逻辑），检查备份已生成、文件一致；错误密钥、弱密钥（发送端和接收端）都被拒绝且文件不变；本地复制后文件一致。
  - 顺带发现：ConfigReader 会把 `Config` 里所有静态属性都当成配置项（只读属性会让启动崩溃），所以辅助判断写成方法 `Config.IsSyncKeyUsable()`。
- [x] **P1-23 客户端游戏数据更新（检查更新或主动推送）**（两步都已完成，自动测试通过；真实客户端界面请你实测一次，见「待你决定」第 11 条）（用户 2026-12-22 提出）：现在后台改完游戏数据，要手工把新的 System.db 拷给每个客户端，否则客户端版本对不上。改成客户端登录时检查版本，不一致就从服务端下载；也可以在服务端保存后主动推送给在线客户端。数据要**精简**：只下发客户端用得到的表和字段，不带掉落表、怪物刷新这类服务端数据，这一点和 P1-22 里记录的"客户端完整 System.db 泄露掉落表"一起解决。最好支持增量更新，只传变化的部分。
  - **【已决定 2026-12-22】**：传输方式两种都支持（现有游戏连接推送 + HTTP 下载）；精简规则：只传客户端代码实际用到的表和字段（先检查客户端代码需要哪些数据）；增量和整包都支持；客户端按需要的数据改。这是本次的规则，以后客户端功能变化导致需要的数据变化时，靠这套更新机制本身来支持（要设计成可以扩展的：数据清单带版本）。
  - 依赖：P1-14 编辑器保存后会得到新的 SystemDatabaseVersion，可作为版本号。
  - [x] **第 1 步：精简的客户端数据包 + HTTP 下载（已完成）**。先查了客户端代码（`Client/Envir/CEnvir.LoadDatabase` 用 MirDB 读 `Data/System.db`，连接时服务端已经把数据版本发给客户端，登录界面会显示版本是否一致）：客户端几乎所有表都要用到，真正用不到的是活动（World/Player/Monster Event 全套）、NPC 脚本的检查和动作、NPC 显示条件、NPC 脚本变量定义、安全区、守卫、矿区、城堡旗帜、宠物台词、钓鱼掉落、地下城、武器制作属性；掉落表客户端只用来判断「这件物品会不会掉」（运势查看器），刷怪表只用来列出「这张图有哪些怪」（大地图）。
    - 新增 `ServerLibrary/Envir/ClientDataPackage.cs`：从 System.db 生成客户端数据包：上面这些表清空；掉落行只留物品（每件物品一行，去掉怪物、几率、数量）；刷怪行只留怪物和区域（去掉数量、间隔等）；其他表逐字段原样保留，**数据版本号和服务端相同**，客户端照常当 System.db 读。规则写在带版本号的数据清单（manifest.json：格式、格式版本、规则版本 profile、数据版本、大小、SHA-256、每张表的行数和哈希、去掉的表和字段），以后客户端需要更多数据时提高 profile，服务端会自动重建。官方数据：5631 KB → 5321 KB（主要目的是不再把掉落几率、刷怪设置、NPC 脚本逻辑发给玩家；体积大头是客户端确实要用的数据）。
    - 新增 `ServerCore/WebAdmin/ClientDataEndpoints.cs`：`GET /client-data/manifest.json`、`GET /client-data/System.db`（**不用登录**，内容就是每个客户端本来就有的数据；ETag 是 SHA-256，没变化回 304），`GET /api/clientdata`、`POST /api/clientdata/build`（管理员）。数据包放在 `Database/ClientData/`，System.db 变了（按文件哈希判断）或规则版本变了才重建，重建时持有编辑器锁，不会读到保存到一半的文件。
    - 测试：新增 T-CDATA（17 项）：官方库生成数据包，按客户端的方式（Users 模式）打开，和原库逐表逐行逐字段比较（15802 行一致，只有规定的字段被清空）；运势查看器的 798 件可掉落物品不变；每张地图的怪物列表不变；物品属性不变；版本号相同；manifest 哈希正确；**客户端和共享代码里没有用到被去掉的表或列表**（以后客户端改了，这项会提醒更新规则）。T-WEB 新增 6 项：匿名下载、文件和清单一致、ETag 304、管理接口要登录、同一个库重建结果完全相同、保存后数据包跟着换版本且只有改动的表哈希变化。
  - [x] **第 2 步：增量更新、游戏连接传输、客户端自动更新（已完成，真实客户端界面待你实测，见「待你决定」第 11 条）**。
    - 新增 `LibraryCore/MirDB/SystemDbFile.cs`：把 System.db（解密后）拆成「表结构头 + 每张表的数据块」，拼回去字节完全一致；客户端发自己每张表的哈希（指纹），服务端只回不同的表（增量包，格式 ZCDD v1，带目标内容的 SHA-256），表结构不同（比如老版本写的库）就回整个文件。客户端拼好后**按服务端的内容哈希校验**，对不上就不写。
    - 游戏连接：新增 3 个包 `ZClientDataRequest`（客户端 → 服务端，指纹）、`ZClientDataPart`（服务端 → 客户端，每片 60 KB）、`ZClientDataAvailable`（服务端保存游戏数据后通知所有在线连接）。**包编号按包名排序产生**，所以名字以 Z 开头排在所有老包之后：老包编号不变，老客户端仍能完成握手、走到版本检查（第一版误放进 GeneralPackets，导致所有包编号后移，当场发现并改正；T-CDATA 新增一项检查新包占最后 3 个编号）。这 3 个包不转发给观战者；服务端在后台线程准备数据，不卡游戏循环；每个连接 5 秒最多请求一次。
    - HTTP：`POST /client-data/delta`（请求体是指纹，回增量包；表结构不同回 409 full_required，改下 `/client-data/System.db`）。
    - 客户端（`Client/Envir/CEnvir.cs`、`CConnection.cs`、`LoginScene.cs`）：连上后收到服务端的数据版本，和 `Data/ClientData.version` 不一样就先请求更新（登录框显示「正在更新游戏数据」和百分比），写好新的 `Data/System.db` 再加载；更新失败就用原来的数据加载并提示。游戏中收到 `ClientDataAvailable` 会在后台下载变化的表，聊天框提示「游戏数据已更新到 X，下次登录时生效」（游戏中不替换正在用的数据，避免物品、怪物等对象错乱）。收发逻辑在 `LibraryCore/ClientDataReceiver.cs`，客户端和测试机器人共用。
    - 测试：T-CDATA 增加到 23 项（拆分/拼接字节一致、清单哈希、最新客户端得到空增量、只差一张表就只发这张、损坏的增量被拒、表结构不同不给增量）。T-WEB 新增 7 项（Run C 机器人走游戏连接）：拿官方完整 System.db 的客户端连上，服务端发整个文件（官方库是旧表结构），89 片 5307 KB，结果和服务端数据包哈希一致，按客户端方式能打开；后台保存后机器人收到新版本通知，再请求只收到 2 张表（物品表和版本戳，108 KB）；HTTP 增量同样正确；表结构不同回 409。客户端项目编译通过。
    - 没做到：真实客户端（DirectX 窗口）在这台机器的后台会话里没有跑起游戏循环（连接都没发起），无法自动实测，需要你在桌面上试一次。
- [x] **P1-24 部分游戏数据免重启生效（热更新）**（第 1–3 步都已完成；不能安全热加载的已明确列为需要重启，见下）（用户 2026-12-22 提出）：目前编辑器保存后要重启游戏世界才生效。想法：给字段分级，纯数值字段（物品价格、掉落几率、怪物经验等）保存时在游戏线程里同步写到运行中的对象，立即生效；启动时预先构建的数据（刷怪点、地图区域、NPC 和商店、技能等）需要重建相关对象，单独评估；增删行和插入后的整体编号后移仍然需要重启。客户端显示依赖本地 System.db，要和 P1-23 一起设计。
  - **【已决定 2026-12-22】**：目标是**尽量所有内容都不需要重启**。做法：修改后重新加载对应的资源（例如重建刷怪点、NPC、商店、地图区域等运行时对象），前提是不会造成数据中断（在线玩家、背包物品、进行中的任务等不能丢或错乱）；确实不能安全热加载的，明确标出来仍需重启。
  - [x] **第 1 步：字段值和服务端专用的新行（已完成）**。新增 `ServerCore/WebAdmin/HotReload.cs`：游戏世界运行时点「保存到 System.db」，保存后在游戏线程里把编辑器和运行中的数据逐表逐行比较（同表同编号），改过的字段直接写到运行中的对象上，引用字段指向运行中同编号的对象；然后重建派生数据：物品/怪物/地图/活动等的属性合计（StatsChanged，改了属性行也会重建它所属的物品）、金币和精炼石等按效果查找的物品、BOSS 列表；改了物品、套装、地图的属性时，**在线玩家的属性立即重算并发给客户端**。服务端专用的新行（物品属性、怪物属性、掉落、地图属性、套装属性、副本属性、声望属性）也直接加到运行中的游戏，编号和编辑器一致。保存结果里列出「仍需重启」的部分和原因：新增的物品、怪物、NPC、地图等（客户端的 System.db 里还没有，见 P1-23）、删除的行、地图搭建时用到的数据（区域、安全区、守卫、城堡、矿区，以及指向区域的字段、地图文件名）、引用了游戏里还没有的新行。已经在地图上的怪物、NPC 和物品保留生成时的数值（怪物重生后用新值），和原版一致。页面：保存后的提示里显示应用了多少、哪些需要重启。
    - 测试：T-WEB 新增 8 项。Run A：保存后运行中的游戏立即使用新物品名；新物品和新怪物列为需要重启；指向新怪物的新掉落行被报告。Run C（官方数据 + 在线机器人）：给机器人穿着的武器的物品类型加 MaxAC 7 属性行并保存，机器人收到角色属性更新（MaxAC 3 → 10）；改成 12 再保存（→ 15）；改回 0 恢复；改地图区域不应用并列为需要重启。
  - [x] **第 2 步：刷怪点和区域（已完成）**。新增的刷怪行（RespawnInfo）直接加到运行中的游戏：地图已加载就立即开始刷怪，未加载的地图在加载时自己读到；刷怪点换到同一张地图的其他区域，下一次刷怪就用新区域。区域的文字字段直接生效；区域的格子（地图查看页重画的区域）只在**只有刷怪点和传送终点使用**时直接生效（它们每次刷怪、传送时才从区域的格子列表里挑一格，重建列表即可）；被安全区、传送起点、NPC、任务区域、Area 类型、城堡、守卫、矿区、活动等使用的区域，在地图搭建时就把格子写进了地图，改了以后列为「需要重启」（原因 region_in_use）。改区域所属地图、区域类型仍需重启。新增 `GET /api/mapview/{地图}/live`：运行中这张地图上的怪物（带所属刷怪点和区域）、NPC、玩家，地图没加载时返回 loaded=false。
    - 测试：T-WEB 新增 5 项（Run C，官方数据 + 在线机器人）：改区域描述直接生效；在机器人所在地图找一个只被刷怪使用的区域，把它重画成机器人周围的一小块可走格子，再加一行刷 4 只怪的刷怪点，保存后 20 秒内这张地图上出现 4 只这个刷怪点的怪，**全部站在重画后的区域里**；改一个被安全区/NPC/传送使用的区域，列为需要重启；测试结束把格子和刷怪数量改回去。
  - [x] **第 3 步（一部分）：NPC、传送点、任务区域（已完成）**。新增 `SEnvir.LoadedCopies`（一张地图已加载的世界副本和副本实例，不触发加载）、`SEnvir.RebuildCellMarkers`（清掉一张已加载地图上所有格子的传送起点和任务区域标记，再按当前数据用懒加载同样的方法重新标记；格子上的这两种标记不保存任何状态，站在上面的玩家不受影响）、`SEnvir.RespawnNPC`（从所有已加载地图上移除这个 NPC，正在和它对话的玩家对话框关闭，再在新区域生成，世界地图和原来有它的副本实例各一个，并通知附近玩家）。`HotReload.cs`：传送的起点/终点区域、任务的区域、NPC 的区域改了直接生效；这些区域本身的格子改了也直接生效（重新标记或重生 NPC）。还需重启的（当时）：安全区（下一步已做）、Area 类型区域、幽灵船/熔岩巢穴区域、城堡、守卫、矿区、活动等用到的区域。新增 `GET /api/mapview/{地图}/cell/{x}/{y}`：运行中这一格的传送起点、任务、安全区、Area 区域和上面的对象。保存提示里显示重新标记的地图数和移动的 NPC 数。
    - 测试：T-WEB 新增 13 项（Run C，官方数据 + 在线机器人）：把机器人所在地图的一个 NPC 移到机器人身边重画过的区域，保存后只重生 1 个、站在新区域里，**在线机器人收到这个 NPC 出现在新位置的包**（第一次测试发现重生的 NPC 没有通知附近玩家，已修）；移回原处；把一个任务的区域改到机器人脚下，这一格出现任务标记，改回后消失；把一个无条件的传送改成从机器人身边出发、到同地图另一个区域，**机器人走一步踩上去，被传送到新的终点区域里**，原来的起点格子标记清掉，改回后又标回去；安全区用的区域仍列为需要重启。
    - 小限制：在线客户端小地图上的传送、NPC 图标来自客户端本地数据，要下次登录（拿到 P1-23 的新数据）才会更新位置。
  - [x] **第 3 步（其余）：运行中新增物品、怪物、NPC、地图（决定 12，已完成）**，见「待你决定」第 12 条。
    - 测试：T-WEB 新增 8 项、T-CDATA 新增 5 项，见进度日志。
  - [x] **第 3 步（安全区，已完成）**：新增 `SEnvir.RebuildSafeZones`：清掉一张已加载地图所有格子的安全区和边框特效，按当前数据重新标记，然后像玩家走进走出一样：格子从安全变不安全（或反过来）的在线玩家收到 `SafeZoneChanged` 并暂停/恢复增益，怪物的安全区状态也更新；回城点在下次需要时重建。安全区表（服务端专用，客户端数据包里没有）改任何字段、新增行都直接生效；安全区用的区域重画格子也直接生效。保存结果多了 `safeZoneMaps`、`playersSafeZoneChanged`。
    - 测试：T-WEB 新增 6 项（Run C）：把机器人所在地图的安全区移到机器人当前站的区域，保存后机器人收到「进入安全区」、这一格标为这个安全区、原来的格子不再安全；移回后机器人收到「离开安全区」、原来的格子恢复；重画 Area 或城堡区域仍列为需要重启（官方数据里没有 Area 区域，用城堡区域）。
  - [-] **仍需重启（按决定「确实不能安全热加载的，明确标出来」）**：Area 类型区域、城堡、守卫、矿区、幽灵船/熔岩巢穴区域，以及删除行。这些在地图搭建时就写进了运行中的对象，并带有进行中的状态（攻城、守卫、矿区产出），重建会打断在线玩家；保存时会在「需要重启」里列出来。新增的物品、怪物、NPC、地图已在决定 12 完成。
- [x] **P1-25 用户数据可编辑**（用户 2026-12-22 决定）：用户数据页（邮件、掉落进度、攻城统计、充值、商城销售、NPC 脚本变量）和玩家物品都允许直接修改，**包括玩家身上装备的属性（UserItemStat）随意增删改**。在游戏线程里改运行中的对象；在线玩家的物品改动要同步通知客户端（或要求下线后改），写日志。
  - 完成说明（记录）：`UserDataEndpoints` 新增 `GET /api/userdata/{类型}/{编号}/fields`、`PUT`、`DELETE`。可改字段按类型列出：邮件（发件人、标题、正文、已读）、掉落进度（进度、次数）、攻城统计（城堡、行会、等级、各项数值）、元宝充值（元宝数、金额、币种、手续费、状态、错误标记）、商城销售（数量、价格、狩猎币）、NPC 脚本变量（三个字段）。先整批校验（类型、不能为负、未知字段），有错就什么都不改；每次改动写日志（旧值 → 新值）。删除邮件会连带删除附件物品，在线玩家的客户端会收到删除通知；在线账号的邮件不允许修改（客户端的邮件列表无法更新）。改记录只改记录本身，不会补发或扣除元宝、物品（页面上有提示）。页面：用户数据页每一行都能点开，下方有修改表单和「删除这条记录」（页面内二次确认）。
  - 完成说明（物品和附加属性）：新增 `ServerCore/WebAdmin/ItemEndpoints.cs`：`GET/PUT /api/items/{物品}`（数量、当前/最大耐久、等级、经验、标记、颜色、过期时间），`POST /api/items/{物品}/stats`、`PUT/DELETE /api/items/{物品}/stats/{属性}`（UserItemStat 增删改，增加时和游戏的 @AddStat 一样合并同类同来源的属性），`GET /api/items/meta`。**主人在线时**：改动用游戏自己的包立即同步到客户端（数量 ItemChanged、耐久 ItemDurability、等级/经验/标记 ItemExperience、属性 ItemStatsRefreshed），在身上和背包里的物品还会重新计算角色属性和负重、刷新外观；游戏没有通知客户端的字段（最大耐久、颜色、过期时间），以及在线玩家的宠物物品、邮件附件，返回 409 `owner_online`，要等玩家下线再改。页面：角色详情里点物品名称打开物品编辑器。
  - 测试：T-WEB 新增 28 项。Run A（种子库）：各类记录修改、错误值整批拒绝、类型错误拒绝、404、删除邮件连带附件（随后的孤儿扫描仍然干净）、删除攻城记录。Run C（官方数据 + 在线机器人）：改数量/等级/标记，机器人收到对应的包；在线时改最大耐久被拒；错误数量和标记整批拒绝；属性增、改（换属性种类和数值）、删，机器人收到 ItemStatsRefreshed；给机器人一把剑并让它用客户端的移动包穿上，给武器加 MaxAC 50，机器人收到角色属性更新（MaxAC 53），删掉后回落；下线后可以改最大耐久、颜色、过期时间，当前耐久超过最大耐久被拒。Chrome 人工测试：物品编辑器加属性、改等级和绑定后表格同步刷新；用户数据页修改并删除掉落进度。

### 1E. 资源占用优化（用户 2026-12-22 提出：地图太占资源）

- [x] **P1-22 服务端地图内存和启动优化（方案① 已完成）**：先列出方案给用户选，用户同意后再实施。
  - 完成说明（方案①）：新的碰撞层文件 `名称.cmap`：文件头 `ZCOL`、格式版本 1、宽高、来源 .map 的 SHA-256，后面每格 1 位。提取命令 `ServerCore --extract-maps <.map 所在目录> [<输出目录>]`（Docker 里也能用，见 `docs/DOCKER_zh.md`），每张图写完会读回逐格核对，先写临时文件再替换。读取都在 `MapGrid`（P1-18 新增）：地图目录里有 `.cmap` 就读它，没有就读 `.map`，两者都在而 `.map` 更新时读 `.map` 并写日志提醒重新提取。把 `[System] MapPath` 指向输出目录后，服务端不再需要客户端的地图文件。损坏的碰撞文件（文件头、版本、长度不对）会报错拒绝，不会读成错误的地图。
  - 测试 T-MAP（新增 `Tests/MapCollisionChecks`）：官方 **全部 248 张地图**，把 P1-22 之前 `Map.Load` 的原始代码原样保留在测试里作为基准，和新的 `.map` 解析、`.cmap` 读取逐格比较：共 3.2 亿多格，全部一致；另外检查来源选择、过期判断、损坏文件拒绝，共 13 项。T-WEB Run C 改为**只用碰撞层文件**启动服务器（先用 `--extract-maps` 提取），机器人注册、进游戏、移动、传送到其他地图、地图查看等 72 项全部通过，日志里没有地图缺失。Docker 镜像里提取也实测通过。
  - 实测对比（官方数据，`LazyLoadMaps=False` 全量加载 248 张图）：地图文件 **322.9 MB → 2.75 MB（小 118 倍）**；读取全部地图 302 ms → 20 ms；启动日志 Loading Time 2 秒 → 1 秒；**内存基本不变（1.52 GB → 1.50 GB）**，因为内存主要花在每个可走格的 `Cell` 对象上，方案①没动它。要省内存得做方案②或③，见「风险与待决事项」第 10 条，等你决定。
  - **【已决定 2026-12-22】先做方案①**：只给服务端提取"碰撞层"（宽高加上每格 1 位），服务端不再放美术资源。用户要求**好好测试会不会出问题**：对比新旧加载方式下每张图每一格的可走性完全一致，刷怪、寻路、传送、掉落选格行为不变，用官方 244 张图全量对比，并对比内存和启动时间。
  - 现状：服务端直接读取客户端那份完整的 `.map` 文件（`ServerLibrary/Models/Map.cs:58-90`），但只用每格 14 字节里的 1 个字节判断能不能走，图片层完全不读。可走格每格都创建一个 `Cell` 对象，不可走格为 null。`LazyLoadMaps=False` 时启动加载全部 244 张图：官方数据实测 123,683 个对象、内存约 1.5 GB；`LazyLoadMaps=True`（默认）时，地图第一次有人进入才加载，启动后约 6,930 个对象、内存约 171 MB。
  - 为什么服务端必须有地图：它是权威方。客户端的移动包只有方向和距离；移动校验、怪物寻路、刷怪和随机传送选格、掉落选格、范围技能、安全区和传送点都靠服务端查格子。
  - 待评估的方向：①只给服务端提取"碰撞层"（宽高加上每格 1 位），文件约缩到原来的 1/112，服务端也不用再放美术资源；②稀疏的 Cell，或者用位图加"有对象或区域时才创建 Cell"；③空闲地图卸载，长时间没人的懒加载地图释放掉；④默认保持 `LazyLoadMaps=True`，并在后台显示每张地图的加载状态和占用。
  - **相关问题：客户端带的是完整的 System.db**（用户 2026-12-22 提出）：客户端靠它把包里的编号还原成物品、怪物等数据，而且版本必须和服务端一致（握手时比对 `SystemDatabaseVersion`）。但服务端专用的数据（掉落表、爆率、刷怪等）也一起发给了玩家。可以考虑在发布时生成一份"客户端精简版 System.db"，去掉这些表或字段，防止泄露，也减小更新包。客户端的 Users.db 只存本机的界面设置（窗口、快捷键、聊天页签），和服务端的 Users.db 无关。
  - 验收（待定）：给出官方数据下各方案前后的内存和启动时间对比；碰撞结果与原实现逐格一致（自动比对全部 244 张图）。

### 1D. 部署与替换

- [x] **P1-20 Docker**：`ServerCore/Dockerfile` 和 `docker-compose.yml`，参考分支 `zircon-legend-server/Dockerfile`。不从 GitHub release 拉包，改成多阶段构建。数据卷挂载 `datas`、`Map`。
  - 完成说明：`ServerCore/Dockerfile`（sdk:10.0 构建 → aspnet:10.0 运行，非 root 用户）、`ServerCore/docker-entrypoint.sh`、`docker/docker-compose.yml`、`.dockerignore`，使用说明 `docs/DOCKER_zh.md`。程序在 `/zircon`，要保留的数据都通过符号链接放进数据卷 `/zircon/data`（Database、Backup、Server.ini、日志、Translations、Config），地图单独挂只读卷 `/zircon/Map`；换新镜像不影响数据。首次启动自动生成适合容器的 Server.ini（监听 0.0.0.0，主密码取环境变量 `ZIRCON_MASTER_PASSWORD`）。
  - Linux 路径：代码里 `.\Database\`、`.\Map\`、`.\Server.ini`、`Backup\System\` 等 Windows 写法在 Linux 上会变成带反斜杠的文件名。字面量统一改成 `/`（Windows 也认），用户在 Server.ini 里填的路径（MapPath、VersionPath、ClientPath，以及会话根目录）用新的 `Library.PathUtil.Native` 在使用时转换。客户端的 `Libraries.cs` 也是反斜杠，留给阶段 2（macOS 客户端）。
  - 验收（Docker Desktop / WSL2 实测）：镜像构建成功；用官方 System.db 和 248 张地图启动成功；宿主机访问 Web 后台 `/api/health` 正常；通过 Web 后台改配置，写回了数据卷里的 Server.ini；机器人从宿主机连进容器，注册、（后台手动激活后）登录、建角色、进游戏，在线列表显示在比奇城；`docker stop` 发 SIGTERM，1 秒内存档退出，Users.db 落盘，重启容器后角色还在；容器里没有带反斜杠的文件名。Windows 上全部回归测试照常通过。
  - 说明：从容器外连接的 IP 不算本机，新账号需要邮件激活或在后台手动激活（原有逻辑，未改）。
  - 验收：Linux 容器（WSL2 / Docker Desktop）启动成功，Web 后台能访问，客户端能连上
- [x] **P1-21 下线 `Server` 项目**（2026-12-23 已做：逐窗口对照后补齐缺口，再从 sln 移除并删除 `Server` 目录；文档里指向旧窗口的地方都改成网页后台）：确认 1B 和 1C 全部完成之后，从 sln 移除 `Server`（WinForms + DevExpress）。`PluginCore` 的处置放到阶段 3。
  - 验收：sln 里不再有 `Server` 项目；T-BUILD；把运营操作手册更新到 `docs/SERVER_RUNTIME.md`

---

## 阶段 2：移植皓石分支的功能

原则：按上游现有的结构重写（技能在 `Models/Magics`，命令在 `Envir/Commands`，事件在 `Envir/Events`）。新增的协议包追加到 `LibraryCore/Network/ClientPackets.cs` / `ServerPackets.cs` 的末尾，**不要改已有包的顺序**（包 ID 依赖顺序，改了会和已有客户端不兼容，需要先确认）。注意包 ID 实际是**按包名排序**得到的（`Library.Network.Packet` 的静态构造），新包的名字要排在所有已有包之后（P1-23 用 Z 开头），不要加到 GeneralPackets（它整体排在最前面）。

| 任务 | 功能 | 分支参考源码 | 上游现状 | 状态 |
|---|---|---|---|---|
| **P2-1** | 挂机 / 自动打怪：挂机配置、技能配置、切换寻怪模式、挂机时长 | 服务端 `Server/Envir/SConnection.cs`、`Server/Models/PlayerObject.cs`；客户端 `Scenes/Views/BigPatchDialog.cs`、`Envir/CConnection.cs`、`Models/UserObject.cs`、`Scenes/GameScene.cs`（相关包：AutoFightConfChanged、SkillConfig、Qiehuanxunzhaoguaiwumoshi、AutoTimeChanged） | 无。可以复用上游的 **AutoPath**（`Models/AutoPath`）来寻路 （**查清楚了**：在分支「辅助」窗口里，移植范围见「待你决定」第 18 条） 。**已做（决定 18）**：服务端挂机，见「待你决定」第 18 条 | [x] |
| **P2-2** | 拾取过滤 | `SConnection.cs`（PktFilterItem、PickUpA/C/S）；客户端 `BigPatchDialog.cs` | 只有组队拾取筛选（GroupLoot），没有个人拾取过滤 （**查清楚了**：在分支「辅助」窗口里，移植范围见「待你决定」第 18 条）。**已做（决定 18 ①）**：服务端个人拾取过滤，见第 18 条 | [x] |
| **P2-3** | 背包 / 仓库整理 | `SortBagItem`、`SortStorageItem`；客户端 `InventoryDialog.cs`、`StorageDialog.cs` | **上游已有 `C.ItemSort`**（背包、仓库、零件仓库）。核对结果：上游先合并没满的堆叠（分支不合并），再按 类型 → 名称 → 数量 排；分支按 类型 → 数据库顺序（一般是从低级到高级）→ 强化等级 → 附加属性数 → 耐久 排，零件按要合成的物品归在一起。已加配置 `ItemSortByDatabaseOrder`（默认关 = 上游排法；开 = 分支排法，堆叠照样合并），配置页可改、立即生效。默认用哪个见「待你决定」第 14 条。测试：T-WEB 新增 2 项（Run C：管理员机器人造出名称顺序和数据库顺序相反的两种药水，两种排法各整理一次，检查顺序和堆叠合并） | [x] |
| **P2-4** | 客户端文件校验 / 自动更新 | `CheckClientHash`、`CheckClientDb`、`UpgradeClient`；服务端 `SConnection.cs`；客户端 `CEnvir.cs`、`LoginScene.cs`；启动器 `CConnection.cs`、`CEnvir.cs` | 上游 Launcher 通过 HTTP 补丁清单更新（`PatchManager` 负责生成）。**先决定保留哪种机制**，倾向于保留上游的 HTTP 方式，只补一个"服务端强制校验客户端版本"的功能。**查清楚了（2026-12-23）**：①「服务端强制校验客户端版本」**上游已有**：`Config.CheckVersion`（默认开）+ `VersionPath`，连上时让客户端发 `Zircon.dll` 的 SHA-256，不一致就拒绝；②分支的 `CheckClientDb`（下发 System.db）已被 P1-23 取代（增量、带版本号、两种传输）；③分支的 `UpgradeClient`/`CheckClientHash` 是**通过游戏连接下发客户端文件**：服务端启动时把 `ClientPath` 下所有文件（包括地图）读进内存算 MD5，客户端逐个比对、分块下载。剩下的只是「客户端文件用哪种方式更新」，见「待你决定」第 19 条 **已决定并完成（2026-12-23，决定 19①）**：保留上游 HTTP 补丁 + `CheckVersion`；新的跨平台启动器见 P3-1 | [x] |
| **P2-5** | 赏金 / 元宝 | `HuntGoldChanged`、`GameGoldChanged`；`SEnvir.cs`、`MapObject.cs`、`PlayerObject.cs` | **上游已有** `CurrencyType.HuntGold` / `GameGold` 多货币系统。只需核对分支特有的获取规则（例如打怪掉赏金）。**核对结果：获取规则和上游完全一样**（每分钟攒 1 点可用赏金、上限 15，打怪时取走 1 点；在攻城地图上每分钟直接加 1 赏金；充值时推荐人得十分之一赏金），不用改。分支多的只有 3 个 GM 命令，已补上：`@REMOVEGAMEGOLD`（`@撤销充值`，扣回元宝和推荐人的分成）、`@REFUNDGAMEGOLD`（`@退还元宝`）、`@REFUNDHUNTGOLD`（`@退还赏金`），数量必须大于 0（分支不检查）。测试：T-WEB 新增 3 项（Run C：管理员机器人执行这几个命令，检查收到的货币变化） | [x] |
| **P2-6** | 账号扩展 / 简易登录 | `AccountExpand`、`LoginSimple`；`SConnection.cs` | 弄清楚含义之后再定。**已查清**：`LoginSimple` 是分支**启动器**用的登录（分支启动器在启动游戏前先连游戏服务器验证账号密码、拿到角色列表；和普通登录几乎一样，只是回复里不带账号物品和屏蔽列表；另外它也接受明文主密码，这一点不移植）。`AccountExpand` 是进游戏后单独拉账号物品和屏蔽列表的请求，**分支客户端和启动器都没有发送它**，是没用上的代码，不移植。所以 P2-6 只剩「新启动器要不要在启动前登录、显示角色列表」，归到 P3-1 一起定，见「待你决定」第 16 条 | [x] |
| **P2-7** | 武器基础精炼 | `WeaponRefineBase`；`SEnvir.cs`、客户端 `CConnection.cs` | 上游有精炼体系；核对差异。**核对结果**：分支改了 4 处。①精炼几率：上游写死 最大 90 − 等级、基础 60 − 等级×5，分支可配置（默认 60 − 等级×4）；②重置是否保留五分之一属性（上游总是保留，分支默认不保留）；③重置要等多久（上游 1 天，分支可配置）；④按品质限制武器最高等级（分支：极品 20、每低一档 −3，并用新数据包 `WeaponRefineBase` 告诉客户端）。**①②③已做**：配置 `WeaponRefineMaxChanceBase`、`WeaponRefineChanceBase`、`WeaponRefineChancePerLevel`、`WeaponResetKeepStats`、`WeaponResetWait`，默认都等于上游现在的值，配置页可改、立即生效。**④已做（决定 15，2026-12-23）**：配置 `WeaponRefineCap`/`WeaponRefineCapRarityStep`（默认关），新数据包 `ZWeaponRefineLimit`。原来没做的原因：上游客户端自己按 `Globals.WeaponExperienceList` 推算武器升级、显示「Max」，只改服务端会显示错，要和客户端一起改，见「待你决定」第 15 条。分支的「每多少点属性保留一点」配置在分支代码里没有用到，不移植。测试：T-WEB 新增 3 项（默认值、负数被拒、改了不用重启）；游戏内精炼效果没有自动测试 | [x] |
| **P2-8** | 中文 GM 命令 | 分支 `PlayerObject.cs` 里约 124 个 `case "..."`；对照 `GM命令使用指南.md` | 上游的 `Envir/Commands/Command/Admin` 有 38 个英文命令。给已有命令加中文别名，缺的补上新命令。**第 1 步已做**：别名表 `Commands/CommandAliases.cs`（分支的 `@MAP`、`@GM`、`@FORCEWAR`、`@FORCEENDWAR`、`@GCCOLLECT` 和 40 多个中文名）；11 个新命令（`@在线统计`、`@在线角色`、`@找怪物`、`@角色信息`、`@禁止登录`、`@清理怪物`、`@保存数据库`、`@仅限管理员登录`、`@转生等级`、`@恢复误删`、`@命令列表`），都只给管理员。说明见 `docs/GM_COMMANDS_zh.md`。测试：T-WEB 新增 21 项（Run C：用角色名 + 主密码登录的游戏内管理员机器人逐个执行命令，检查回复和效果；普通玩家用不了管理员命令）。剩下的（权限分级、`@身份`/`@修改密码`/`@修改配置`）已按决定 13 做完 | [x] |
| **P2-9** | Webhook 通知 | 分支 `Server/WebHook/*`（登录结果、在线人数定时上报、阈值告警）；参考 `Webhook通知使用指南.md` | **已移植**：`ServerLibrary/Envir/WebHook.cs`、`[WebHook]` 配置（后台可改，立即生效）、登录事件在 `AdminAuth.cs`；事件和字段与分支一致，间隔改为时长 `WebHookInterval`（最少 10 秒），地址按密码类配置处理。说明见 `docs/WEBHOOK_zh.md`。T-WEB 新增 16 项（本机接收端） | [x] |
| **P2-10** | 分支服务端的中文配置项（武器重置、黑铁矿纯度、技能最高等级等，见分支 `Program.cs`） | 分支 `Server/Envir/Config.cs` | 逐项对照，上游没有的才移植。**第 1 批已做**（默认值都等于上游现在的行为，开了才生效；后台配置页可改，立即生效）：`ConnectionLimit`（连接数超过就拒绝玩家登录，管理员不受限）、`PetChaseRange`（宠物不追离主人太远的目标）、`MinCommonPotionDropPrice`（不掉便宜的普通药水）、`WeaponResetCoolDown`（武器重置冷却，上游写死 14 天）、`MineOrePurityMin/Max`（挖矿得到的矿石纯度范围）。**第 2 批已做**：`RankingTopLimit`（排行榜只给玩家看前 N 名，按名字搜索也搜不到 N 名以外的；管理员不受限）、`UserBackupIntervalMinutes`（Users.db 每多少分钟保留一份备份，上游写死 60）。**第 3 批已做**：`ItemSummonedMonsterLifetime`（道具召唤出的 BOSS 存活多久后消失，默认 0 = 不消失；上游怪物没有寿命，新增了 `MonsterObject.LifeLimit`）。**第 4 批已做**：`DropMinArmourLevel`/`DropMinWeaponLevel`（不掉落需求等级低于此值、没有附加属性的普通防具首饰/武器）、`DropCommonPlainItems`（是否掉落没有效果的普通杂物），默认都等于上游（全部掉落）。**分支另外两处掉落改动没移植**（分支是写死的，会改变上游行为）：普通品质的毒药、护身符、火把永远不掉；250 级 BOSS 不吃玩家的基础掉落率加成、改用 `Boss掉落倍率`（默认 0）。**（2026-12-23 已做成配置，默认等于上游）**：`DropCommonPoisonsAmuletsTorches`（默认 True；关掉 = 分支的做法，普通品质的毒药、护身符、火把永远不掉），`BossDropRateLevel`（默认 0 = 关闭，分支是 250）加 `BossDropRate`（%）：达到这个等级的 BOSS 不吃玩家的基础掉落率加成，改用 `BossDropRate`。原记录：需要的话可以再做成默认关闭的配置。**第 5 批已做**：`WelcomeMessagesFile`（欢迎语文件，每行一条，玩家进游戏时在系统欢迎语后面发送；文件改了下次登录就生效，不用重启）。`UseProxy`、`AllowBuyGammeGold` 在分支代码里没有用到，不移植。上游已有的：`OnlyAdminLogin`（= `AllowLogin`，另有 `@仅限管理员登录`）、`数据清理间隔分钟`（上游每天强制回收一次内存）。**剩下的依赖别的任务**：按品质限制武器精炼上限（P2-7，「待你决定」第 15 条；几率、重置保留属性、重置等待已在 P2-7 做成配置）、转生次数/等级/标识文件（转生系统）、技能最高等级和技能经验倍率（`Globals.MagicMaxLevel` 客户端也在用，要和客户端一起改）、掉落归属（`MonsterDropGroupShare`、`CanSeeOthersDropped`、`MonsterDropProtectionDuration`，要和上游组队拾取一起看）、`Boss掉落倍率`、道具召唤怪物的成长文件、敏感词、地狱/异界之门地图名、`UpgradeChunkSize`（P2-4）。测试：T-WEB 新增 5 项（默认值、负数和最小大于最大被拒、改了不用重启、Run C 里连接数上限拒绝玩家登录）；宠物追击、药水掉落、矿石纯度、武器重置冷却只验证了编译和配置，游戏内效果需要人工确认 | [x] |

### 2B. 分支新增的怪物、技能和数据（用户 2026-12-25 要求：先迁怪物和技能，再转换分支库的数据，然后做补丁下载地址）

分支服务端是从 2023 年「雪域端」`Server.exe` 反编译来的，客户端源码比它旧，所以部分技能只有服务端逻辑、没有画面。枚举值存在数据库里（怪物外形 `MonsterImage`、技能 `MagicType` 等按数字存），所以**新值一律追加在上游枚举的末尾或用上游没用过的编号**，转换分支库时按名字映射成上游的数字。独立监视代理的完整清单：`scratchpad/fork-content-audit.md`（核对后合并进这里）。

| 任务 | 内容 | 分支源码 | 状态 |
|---|---|---|---|
| **P2-11** | 6 个怪物 AI：火鸟 FireBird（AI 153）、花园士兵 GardenSoldier（160）、花园守卫 GardenDefender（161）、红花 RedBlossom（162）、蓝花 BlueBlossom（163）、齐天大圣 QitiandashengAI（164）。编号和上游（最大 137、1001–1003）不冲突，原样保留。AI 103 分支是 GiantLizard、上游改成了 InfernalSoldier，保留上游。 **已做（2026-12-25）**：`ServerLibrary/Models/Monsters/ForkMonsters.cs`，`MonsterObject.GetMonster` 加 153/160–164。修了分支的一个 bug：红花的直线攻击原来忽略方向参数，现在按传入的方向。T-FORK 检查 AI 编号映射、齐天大圣的参数、上游编号不变；T-WEB 让机器人真实打一次火鸟和齐天大圣（见 Run C）。 | `Server/Models/Monsters/*.cs`、`MonsterObject.GetMonster` | [x] |
| **P2-12** | 这些怪物用到的技能：`IgyuScorchedEarth`(552)、`IgyuCyclone`(553)、`Qierbian`(554)，法术地面效果 `SpellEffect.QierBian`（追加在末尾），`MassCyclone` 可指定技能和几率、可指定方向的 `LineAoE`。分支客户端没有这几个技能的画面，先只做服务端。 **已做**：`MonsterObject.QierBian/QierbianEnd`、`SpellObject` 的 `QierBian` 地面效果（站在上面挨两次 8000 威力的攻击）、火鸟自己的 ScorchedEarth、`MassCyclone(type, chance)`。T-FORK 检查编号 552–554、SpellEffect 追加在末尾。 | `MonsterObject.cs:771/1057/3355/3367`、`SpellObject.cs:71` | [x] |
| **P2-13** | 分支玩家技能（核对后填写：上游改名的不算，真正缺的才移植，例如道士踢 TaoistCombatKick、AdvancedRenounce 等） **已做**：监视代理逐个核对，分支 159 个技能里只有 2 个真正缺：`AdvancedBloodyFlower`（刺客被动，按威力吸血，和 BloodyFlower 一样随普攻升级）、`AdvancedRenounce`（法师被动，常驻 MC +(1+等级)×10%，每次魔法命中升级）；在 `ServerLibrary/Models/Magics/ForkMagics.cs`。其余 12 个名字（SwirlingBlade 等，编号 560–573）只是枚举名，分支里没有逻辑。T-FORK 3 项。 | 见监视代理清单 | [x] |
| **P2-14** | 客户端怪物外形：分支新增约 90 个 `MonsterImage`（秦陵、泰山、月河、桃花、卧龙、海底、年兽、圣诞等）。图库 `Mon-61`～`Mon-68`、`EquipEffect-HH/MY/Shoe`、`ItemGlow`、`StoreItems`、`Horse_JinLion` 等在我们的客户端素材里**没有**；`Mon-38`～`Mon-42` 同名但官方版内容可能不同。**需要分支的客户端素材（Data 文件夹）**才能做和验证。 **已做（2026-12-25，素材从分支 README 的百度网盘分享下载）**：客户端 `MonsterObject` 加了 73 个分支外形的绘制（和分支客户端一样的图库、形状、帧；分支 24 个帧表放在新文件 `LibraryCore/ForkFrameSet.cs`，不改上游的 `FrameSet`）。核对素材后：分支用到的大部分图库和官方同名文件一样，但分支的 `Mon-57`、`Mon-59`、`Mon-60` 和官方同名文件装的是别的怪物，`Mon-63` 官方没有，所以这 4 个改名为 `Data\ForkMon-57/59/60/63.Zl`（新图库 `ForkMon_57/59/60/63`；数据库里的怪物、属性、掉落、刷怪、任务都关联怪物外形编号，不关联图库文件名，改名不影响它们）。分支自己也画不出来的，第二轮补上（2026-12-25）：齐天大圣的帧其实是官方时装图库 `M-Costume` 第 30 个形状（孙悟空时装，两边完全一样），改用它，不再需要分支没发布的 `Mon-61`，并修了分支倒地帧的错（31930 是下一个方向的第一帧）；`InfernalGuardian`/`InfernalWarrior` 用官方 `Mon-26` 第 1、2 个形状（`InfernalSoldier` 的兄弟），`LobsterSpawn` 用官方 `Mon-45` 第 2 个形状（上游声明了帧表却没填，按图写了一个）。仍然没有图的：月河穿山甲（`Yuehe06`，两份库都刷在月河村，见决定 #28）、火龙 `Huolong`（两份库都没用到）。分支给 37 个怪物声音起了名字但没有声音文件，不移。补充包整理在 `D:\code\ZirconTestData\fork-patch`（`Data\ForkMon-*.Zl` 4 个图库 54MB + `Map\` 分支独有地图 762 张和分支改过的 `15.map`，共 504MB），放进客户端目录或补丁目录即可。**第三轮（2026-12-25，决定 #27、#28）**：分支在 6 个同名图库里多出的图（`Equip` 112、`Ground` 48、`MiniMap` 39、`GameInter` 17、`CBIcons` 11、`MonMagicEx26` 1182 张）做成备用图库：客户端加载 `Data\X.Zl` 时旁边有 `Data\ForkX.Zl` 就挂上（`MirLibrary.Fallback`），官方有的图用官方的，官方没有的用分支的；分支库里用到它们的：2022 库 77 件装备外观、42 件地上物品、100 张地图的小地图（2025 库 32/8/28）。月河穿山甲自己画：`Tools/PangolinArt` 按穿山甲的身体结构建 3D 模型，按游戏的镜头、8 个方向和怪物默认帧表渲染（待机、走路、立起扑抓、受击、蜷成球死亡，224 张），写成 `Data\\ForkMon-31.Zl`（官方 `Mon-31` 的备用图库，第 6 个形状），怪物还是分支原来的 `Mon-31` 第 6 个形状。补充包改用脚本 `Tools/BuildForkPatch.ps1` 生成（630MB，含穿山甲）。所有素材的来源、位置、用途、外形对照表、缺的和没用到的，写在 `docs/FORK_ASSETS_zh.md`。T-FORKART 144 项。 | 客户端 `Models/MonsterObject.cs`、`Library/Libraries.cs`、`FrameSet` | [x] |
| **P2-15** | 转换分支库（即 P0-4 的工具 `Tools/ConvertForkDatabase`）：地图 354、怪物 461、技能 162、掉落 13136、刷怪点 1831、任务 59 等，枚举按名字映射，补 Gold 货币，修 `DBObject.Load` 类型变宽的 bug。分支独有地图需要地图文件。 **已做**：`dotnet run --project Tools/ConvertForkDatabase -- <分支库目录> <输出目录>`（输出目录必须是空的，原库不动）。所有存库的枚举字段按名字换算，17 个改了名的值有别名表；分支没起名的数字，如果这个枚举两边 90% 以上同名同号，就原样保留（ItemType 29–35、MonsterFlag 211–245 等）。实测分支 2022 库：怪物外形 452 行、地图音乐 74、技能流派 34、技能 13、物品类型 6 行改号，补了金币/元宝/赏金三种货币，行数一个不少；用转换后的库启动服务端正常。**分支独有的 42 张地图**（0_003、D2912、D3701–D3804、D4301–4308、GM_001–005、ID1/ID2/ID8_*、Shengdan、TrainField_01 等）两个客户端都没有，地图文件要你提供（见 P2-14）。P0-4 由它取代。T-FORK 11 项。**第二次核对后补（2026-12-25）**：①分支写在 `Enum.cs` 以外的枚举也按名字换算（`Stat`、`NPCCheckType`、`NPCActionType`、`EventActionType` 等，共 22 个）：分支的 NPC 脚本动作 16 是「给赏金」、检查 17 是「武器满级」，原样保留会变成上游的「扣货币」「货币检查」，现在 324 个动作、69 个检查按名字改号；上游补上分支的 `NPCCheckType` 7 个（`WeaponLevelFull` 已实现，其余和分支一样不处理就通过）、`NPCActionType` 5 个（不处理就跳过，和分支一样）、`Stat` 6 个（`CritReduction`、`MagicSpeed`、`JMCriticalDamage`、`PetHPPercent`、`DamageReduction`、`DamageAdd`，效果见 P2-18）。②分支没起名的数字只在上游也没起名时保留：分支没写逻辑的 15 个技能（神力爆发 128 等）放到 9000+原号，不会变成上游的同号技能；分支注释掉的属性（蕴灵等级 10007 等）、物品类型 29–35（器魄、翅膀、飞升莲花，上游 29–35 是钓鱼用品）、物品效果 101（声望）变成无效（属性行删掉、NPC 参数改成 None、物品类型改成 Nothing），转换报告里逐项列出。③账号：分支账号上的金币/元宝/赏金转成货币余额、封号到期时间 `ExpiryDate` → `BanExpiry`、`Identify` → GM 级别、`ForceGuild` → 行会成员的 `Forced`（MirDB 新增：字段名在新代码里是只读属性时交给 `[MigrationProperty]`）。④分支的活动表（`EventInfo`/`EventTarget`/`EventAction`，System.db 里 7/45/263 行）和 `AutoFightConfig` 上游没有对应功能，转换时丢弃并在报告里列出（MirDB 新增 `Session.UnloadedTables`）。T-FORK +5、T-MIRDB +2。**第三次核对后补（2026-12-25）**：⑤分支的密码是 PBKDF2-SHA1（上游 SHA256），转换的账号标上 `LegacyPasswordHash`，下次进游戏或改密码时按分支的算法核对一次、换成 SHA256（`SEnvir.AccountPasswordMatch`；网页后台登录不走这条，分支的 GM 先进一次游戏）；⑥分支背包 49 格、宠物背包 40 格（上游 48/30），多出的格子里的物品上游登录或召唤宠物时会崩，转换时移到同一背包的空格，没有就移到角色背包或仓库，放不下的列在报告里；⑦存在记录里的属性表（增益、宠物等级属性、角色属性）也按名字换算；⑧全服喊话到期时间（分支 `GlobalTime`，上游改名 `GlobalShoutExpiry`）迁过来；上游没有对应的字段在报告里列出：游戏时长 `TotalPlaySeconds`、技能冷却、分支客户端的 MD5 登录 `RealPassword`、声望和两个技能标记。T-FORK +2。**第四次核对**：上面几项都确认无误；另外注意分支默认技能最高 6 级（上游 4 级，P2-10 剩余项里有这个设置），转换来的 5–6 级技能原样保留，没有发现会出错的地方；分支普通玩家输错密码封号时间越来越长（次数 + 5 分钟），做成开关 `WrongPasswordBanGrows`（默认关 = 上游 1 分钟）；分支命令 `@账号信息` 已加，约 20 个分支命令名加了别名（见 docs/GM_COMMANDS_zh.md）。 | `D:\code\ZirconTestData\fork-db-2022\` | [x] |
| **P2-16** | 补丁下载地址由服务端下发：`[Patch] PatchDownloadUrl`（可指向本服务器、第三方存储或 CDN，`{host}` 换成服务器地址；空 = 本服务器补丁端口），版本不对时随断开包发给客户端，客户端带 `--patch-base` 打开启动器，启动器按系统在后面加平台目录（如 `osx-arm64/`）并记到 Launcher.ini。断开包加字段要让新旧客户端都能读（读包时到包尾就停）。 **已做**：`Config.PatchUrlFor`（只接受 http/https，自动补末尾 /，IPv6 加方括号）、`SConnection` 版本不对时发地址并写日志、客户端 `LauncherStart.Start(url)`、启动器 `--patch-base`（有 `--host` 时忽略）和 `PatchUpdater.HostsFromBase`。老版本的断开包（没有地址字段）新客户端照样能读。T-PATCH +2（共 36）、T-PLAT +1（共 48）、T-WEB 3 项（没设补丁站时不发、默认指向本服务器补丁端口、改成 CDN 地址立即生效、ftp 不发）。 | `SConnection.Process(G.Version)`、`G.Disconnect`、`LauncherStart`、`Launcher/Program.cs` | [x] |

| **P2-17** | 监视代理清单第 4 节里还没进路线图的分支玩法（改变玩法的都加开关、默认关，按 2026-12-22「开关默认关」的决定）：①大 BOSS 暴击（250 级以上 BOSS 5% 暴击，`@大BOSS暴击`）；②怪物攻城（GM 在当前地图发起：移走守卫、全服公告、刷攻城怪，结束时清怪、放回守卫）；③屏蔽物品掉落 / 批量屏蔽（`ItemInfo.BlockMonsterDrop`，网页物品编辑器可改）；④屏蔽地图（`MapInfo.Valid`）；⑤NPC 卖二手货（`NPCGood.Rate` 时耐久随机降低）；⑥强行邀请/驱逐行会（被强加的成员不能自己退）；⑦封号的账号移出排行榜、解封回来；⑧管理员密码错太多次封设备（1/7/30 天）；⑨宠物回血速度按宠物模式（不攻击时 2 秒、否则 10 秒）；⑩挂机时长卡（消耗品形状 29 加挂机时间、每月清零；和决定 18「挂机不限时」相反，只做开关，默认关）。游戏里用 GM 命令改地图/怪物倍率的那组命令不做（网页编辑器已经能改同样的数据）。召唤怪成长、转生上限和标识、技能最高等级、掉落归属、敏感词、地狱之门按地图名已在 P2-10 的剩余项里。**已做（2026-12-25）**，开关都在网页「服务器设置」里：①`BigBossCriticalChance`（默认 1 = 原版）/`BigBossMinLevel`（250），`@大BOSS暴击`；②`@开始怪物攻城`（别名 `@开启怪物攻城`）/`@怪物攻城 怪物名 数量 [范围]`/`@结束怪物攻城`，运营者以上，`Map.Guards` 记下守卫以便撤下和放回（分支在 GM 当时所在的地图放回守卫，这里记住攻城的地图）；③`ItemInfo.BlockMonsterDrop`（和分支同名，转换的库直接带过来）、`@屏蔽掉落`/`@批量屏蔽掉落`、网页物品编辑器可改；④**不做**：分支的「屏蔽地图」只改了 `MapInfo.Valid`，没有任何代码读它，分支里也不起作用；⑤`NpcGoodsUsed`（默认关），`SEnvir.MakeSecondHand`；⑥`GuildMemberInfo.Forced`（分支记在账号上，被会长踢出后标记不清除，这里记在成员上），`@强行邀请入会`/`@强行驱逐离会`，网页行会页「强制加入」；行会的增删通知改成 `Envir/GuildOps.cs` 共用（网页和 GM 命令一起用）；⑦`RankingHideBanned`（默认开）：封号期间不进排行榜、前五称号、网页排行榜，解封或到期自动回来；⑧`AdminDeviceBlock`（默认开）：GM 账号输错密码 5/8/10 次封设备 1/7/30 天，存 `BlockedDevices.txt`，`@设备黑名单`/`@解除设备`，网页「账号」页能解除；分支同时封 IP 1–3 天，这里不做（同一个路由器后面的人都会被封）；⑨`PetRegenByMode`（默认关），分支只在切换模式时设置、新召唤的宠物要切一次才生效，这里每次回血都按当前模式；⑩`AutoHuntTimeLimited`（默认关）：`AccountInfo.AutoTime`/`FlashTime`（和分支同名），形状 29 的消耗品加时间，挂机按秒扣，每月清零（从没记录过月份的账号只记下月份、不清零），网页账号详情显示剩余时间。T-FORK +8、T-WEB +7（见进度日志）。**第二次核对后改（2026-12-25）**：①怪物自己设了暴击率的（分支库 66 个 BOSS 是 10%），开 `MonsterCritFromStats` 后用它自己的（分支就是这样；官方库只有 1 个怪物设了，上游一律 1%，所以默认关）；①③的命令级别和分支一样：`@大BOSS暴击` 运营者、`@屏蔽掉落` 运营者（分支 `@屏蔽物品掉落` 要 GM 且运营者以上，已加这个别名）、`@批量屏蔽掉落` 管理员；⑧从第 5 次起每次输错都封设备（5–7 次 1 天、8–9 次 7 天、10 次以上 30 天），并且不再按上游封账号 1 分钟（分支也不封，GM 换台设备还能登）；火鸟烈焰：中间格是墙时两边也不烧，近侧是墙时远侧不烧；红花直线攻击、齐天大圣喷 3 格：一条线只算一次攻击力，每格打第一个敌人（和分支一样）；⑤核对结果：上游新建物品不加随机属性（只处理礼包），二手货和分支一样 | 见 `scratchpad/fork-content-audit.md` 第 4 节 | [x] |
| **P2-18** | 分支的战斗属性（第二次核对时发现，P2-15 已把属性补进 `Stat`）：暴击抵抗 `CritReduction`、暴伤减免 `JMCriticalDamage`、伤害减免 % `DamageReduction`、伤害增加 % `DamageAdd`（分支 `MonsterObject.cs:2608-2620`、`PlayerObject.cs:18061-18064`）；施法速度 `MagicSpeed`（按等级 +min(3, 等级/15)，上限 16，每点施法间隔 −21 ms，分支 `PlayerObject.cs:3997,4008,16605-16617`）；宠物血量 `PetHPPercent`（每转生 +40%，叠乘，分支 `PlayerObject.cs:4010-4014`、`MonsterObject.cs:902`）；抗性属性 `Defiance`（最小/最大防御魔御互换，分支 `PlayerObject.cs:4035-4043`）。改变玩法的加开关、默认关。**已做（2026-12-25）**：①暴击抵抗、暴伤减免、伤害减免 %、伤害增加 % 按分支公式算进玩家和怪物受到的伤害（这些属性只来自物品/套装/怪物数据，官方库里没有，所以不改变原版玩法，不加开关）；②施法速度：客户端和服务端共用 `Globals.CastDelay`（分支只改了服务端，客户端照样等 2 秒，等于没生效；这里两边一起改），37 个辅助技能每点 −21 ms，最多 16 点；按等级加的部分是开关 `MagicSpeedByLevel`（默认关）；③宠物血量：主人的 `PetHPPercent` 加到宠物血量上（分支只在主人同时有宠物攻击 % 时才加，这里单独生效）；按转生加 40%（叠乘）是开关 `PetHPByRebirth`（默认关），分支是直接覆盖属性，这里加在装备给的上面；⑤（第三次核对发现）火系技能施法更快：火球、大火球、地狱火、火墙、爆裂火焰、流星火雨、陨石施法后等 1.33 秒（原版 2 秒），开关 `FastFireMagic`（默认关），新包 `S.ZZZCastSettings` 把开关告诉客户端（进游戏时和改设置时）；④`Stat.Defiance`（10016）：最小防御变成最大、最大变成两者之和，分支库里只有 1 个怪物属性行用它（分支的代码只对玩家生效，怪物身上也没用），转换时按名字带过来。召唤怪按等级放大这些属性属于「召唤怪成长」，在 P2-10 的剩余项里 | 分支 `PlayerObject.cs`、`MonsterObject.cs` | [x] |

每项的验收：
1. 在 ItemPacketChecks 风格的检查项目里加服务端逻辑检查（可以新建 `Tests/FeatureChecks`）；
2. 起 ServerCore 和客户端，人工走一遍功能流程，并在日志里记录；
3. 回归基线全部通过。

---

## 阶段 3：去除其余项目中的 DevExpress

| 任务 | 项目 | 方案 | 状态 |
|---|---|---|---|
| **P3-1** | `Launcher` | 改成不依赖 DevExpress。为了配合阶段 4 的 Mac 客户端，**建议直接用 Avalonia 重写**（跨平台）；补丁逻辑 `PatchInformation.cs` 原样保留。**已做（2026-12-23，决定 16①/19①）**：用 Avalonia 11.3 重写（net10.0，Windows/macOS/Linux），只负责更新和启动游戏，登录留在客户端。更新逻辑抽到 `LibraryCore/PatchUpdater.cs`，文件格式和步骤与上游一样（`PList.Bin`、`Version.bin`、`Patch/` 下的 `.gz`）。另外加了：解压后核对 MD5，不对就不替换；清单里跳出客户端目录的路径拒绝；正在使用的文件（启动器自己）先改名 `.old` 再替换，下次启动删掉，所以不再需要 `Patcher.exe`（`Patcher` 项目已删除）；Linux/Mac 上保留可执行权限。界面按系统语言显示中文或英文。命令行 `Launcher --update [--repair] [--folder 目录] [--host 地址]` 不开窗口更新。`Launcher.ini` 新增 `[Launcher] ClientFileName`（空 = Windows 上 Zircon.exe，其他系统 Zircon）、`PatchNotesUrl`、`CheckOnStart`。 | [x] |
| **P3-2** | `Patcher` | 本质就是"等待、移动文件、重启启动器"，改成控制台程序或者合并进 Launcher。**已做**：去掉 DevExpress（原来是 DevExpress 的等待窗口），改成普通 WinForms 小窗口（标题、说明文字、滚动进度条），参数和步骤不变：等 5 秒 → 删除旧启动器 → 等 3 秒 → 把新文件移过去 → 启动；也去掉了没用到的 SqlClient、DataSetExtensions 包。注意：上游启动器实际用的是内嵌在 `Launcher/Resources/Patcher.exe` 的旧版文件（11 KB，初始提交时就有），不是这个项目编出来的；P3-1 重写启动器时再决定换成新的还是合并进去。测试：用临时文件实测——新文件替换了旧启动器并被启动，9 秒后自己退出 | [x] |
| **P3-3** | `PatchManager` | 改成命令行工具（生成清单和校验和、上传），或者集成到 Web 后台。**第 1 步已做**：先去掉 DevExpress，控件换成普通 WinForms 控件（文本框、勾选框、下拉框、按钮、进度条），生成补丁和上传的代码不变；原来「Clean Client」输入框右边的按钮没有绑定任何操作，去掉了。去掉 DevExpress 皮肤和没用到的 SqlClient、DataSetExtensions 包。测试：编译 0 错误 0 警告；启动后窗口「Patch Manager」正常打开（没有实际上传补丁）。命令行和 Web 后台「客户端补丁」页已按决定 17 做完 | [x] |
| **P3-4** | `ImageManager` | 改成普通 WinForms 或命令行（它本来就是批处理转换）。**已做**：DevExpress 控件换成普通 WinForms 控件（选目录的 ButtonEdit 换成文本框 + 「...」按钮，其余一一对应），界面布局、按钮和转换代码不变；去掉 DevExpress 皮肤和没用到的 SqlClient、DataSetExtensions 包。测试：编译 0 错误 0 警告；启动后窗口「Image Manager」正常打开（转换代码没改，没有用真实 WTL 文件跑） | [x] |
| **P3-5** | `PluginCore` / `PluginStandalone` | 插件接口里用到了 DevExpress 的 Ribbon（`Helpers/RibbonHelper`）和 GridActions。改成无 UI 的插件接口，插件的页面通过 Web 后台扩展。**会破坏现有第三方插件**，需要在文档里说明 **已做（2026-12-23）**：`PluginCore` 改成无界面、跨平台（net10.0）的 `IServerPlugin`（名称、说明、`Initialize(IPluginHost)`、`GetActions()`）；插件提供「操作」：全局操作或针对某张表一行的操作，带参数（文本/整数/真假，默认值、必填），在内容编辑器的会话上执行，`ChangesData` 的操作执行后编辑器标为未保存。`ServerCore` 启动时加载 `Plugin.*.dll`（程序目录、工作目录和它们的 `Plugins` 文件夹）；网页后台新增「插件」页（全局操作），内容编辑器的行详情里显示这张表的插件操作；接口 `GET /api/plugins`、`POST /api/plugins/{插件}/{操作}`；每次执行记日志（谁执行的）；插件抛异常只报告不影响服务器。`PluginStandalone` 改成命令行：`list` / `run 插件 操作 [--row 表:编号] [参数=值] [--save]`，不加 `--save` 不写文件。示例插件 `Tests/PluginSample`。**旧插件（AbstractStart、IPluginForm、SetupMenu、表格按钮）不能再加载，要按新接口改写**，见 `docs/PLUGINS.md`。 | [x] |
| **P3-6** | 收尾 | 全仓库 `grep -ri devexpress` 结果为 0；从 `Directory.Packages.props` / csproj 中移除对应包。**已做（2026-12-23）**：所有 csproj 都不再引用 DevExpress 包；代码和文档里提到它的注释改成「旧服务端窗口」等说法，只有本文件保留历史记录 | [x] |

验收：T-BUILD；每个工具实际跑一遍主流程；P3-6 的 grep 结果为空。

---

## 阶段 4：客户端跨平台（Windows / macOS，顺带 Linux）

现状（2026-12-22 统计）：

| 依赖 | 规模 | 替换方案 |
|---|---|---|
| WinForms 窗口 `TargetForm`、消息循环（`Client/Program.cs`） | 入口 | Silk.NET.Windowing（底层用 GLFW 或 SDL） |
| 鼠标和键盘事件（`MouseEventArgs` / `KeyEventArgs` / `Keys`） | 约 70 个文件，`Keys.` 有 353 处 | 定义自己的 `MirMouseEventArgs`、`MirKeys` 等平台无关类型，再从 Silk.NET 的输入事件转换过来 |
| `DXTextBox` 里嵌了一个真的 WinForms `TextBox` | 相关调用 962 处，涉及 36 个文件 | 自己实现文本输入：光标、选区、剪贴板，以及**中文输入法（IME）**，用 SDL 的 TextInput / TextEditing 事件。**这是风险最大的一项** |
| GDI+ 文字渲染（`TextRenderer`、`Graphics`、`new Font`） | 约 40 个文件，`new Font` 有 132 处 | SkiaSharp（或者 FreeType 加字形缓存）。需要打包中文字体 |
| 声音：DirectSound（`Client/Envir/DXSound.cs`） | 2 个文件 | Silk.NET.OpenAL 或 miniaudio；NAudio / NVorbis 的解码部分可以保留 |
| 渲染：RenderingCore 的 4 个后端（SharpDX D3D9 / D3D11、Silk D3D11、Silk Vulkan） | — | Mac 上用 **SilkVulkan + MoltenVK**。需要把 `KhrWin32Surface` 改成从 Silk 窗口创建 surface |
| P/Invoke：user32、gdi32、kernel32、shcore、d3dcompiler_47 | 25 处 | 逐个替换，或者用 `OperatingSystem.IsWindows()` 隔离 |
| 目标框架 `net10.0-windows8.0` | Client、RenderingCore | 改成多目标：`net10.0`（跨平台）+ `net10.0-windows`（保留 D3D 后端） |

任务（每一步都要保证 **Windows 上的现有客户端不出现回退**）：

- [~] **P4-1 抽象层**：引入平台无关的输入、窗口、剪贴板接口，Windows 先用 WinForms 实现，行为不变。**代码已做（2026-12-23），等你实测**：新增 `Client/Platform/`：
  - `Input.cs`：`MirKeys`、`MirMouseButtons`（数值和 WinForms 完全一样，客户端库里按 int 存的按键设置照常读出）、`MirMouseEventArgs`、`MirKeyEventArgs`、`MirKeyPressEventArgs`、`MirPreviewKeyEventArgs`、`MirCursor`。`GlobalUsings.cs` 用别名保留原来的名字（`Keys`、`MouseEventArgs` 等），所以 70 个文件的游戏代码基本不用改。
  - `GameWindow.cs`：`IGameWindow`（标题、大小、关闭、光标、缩放、布局暂停）和 `PlatformServices`（当前窗口、双击时间、滚轮步长）；`TargetForm` 实现它，游戏代码改为通过它操作窗口。
  - `WinFormsInput.cs`：WinForms 事件和自有类型的唯一转换点（`TargetForm` 和文本框边界用它，处理结果 Handled/SuppressKeyPress/KeyChar 回写）。
  - `TextFormat.cs` + `MirText.cs`：文字排版标志 `MirTextFormat`，文字测量/绘制入口（现在转给 TextRenderer 和渲染管线，P4-2 换掉）。
  - `UiTimer.cs`：游戏循环驱动的计时器，替换驯马窗口用的 WinForms Timer。
  - `DXTextBox` 新增 `InputKeyPress/InputKeyDown/InputKeyUp/InputPreviewKeyDown/InputMouseDown/InputMouseWheel/InputTextChanged/InputGotFocus/InputLostFocus` 事件，原来直接订阅内层 WinForms 文本框的 125 处都改成订阅这些（P4-3 换文本框时调用方不用改）。
  - 现在客户端里引用 WinForms 的只剩：`TargetForm`、`Program`、`DXTextBox`/`DXNumberTextBox`（P4-3 替换）、`DXSoundManager` 的窗口句柄（P4-4）和 `Platform/` 的转换层。剪贴板：游戏代码没有直接用剪贴板（只在 WinForms 文本框内部），留给 P4-3。
  - 测试：T-PLAT 19 项（新增）；文字渲染像素对比（LabelRenderingChecks）通过；GroundLootChecks、RenderingCacheChecks 构建通过；客户端编译 0 错误，警告数不变。真实窗口在这台机器的后台会话里截不到 DirectX 画面（截图全黑），**需要你按验收项实测一遍**。
  - 验收：Windows 客户端完整跑一遍：登录、选角、进游戏、聊天输入、打怪、交易
- [~] **P4-2 文字渲染换成 SkiaSharp**（Windows 上先切换，和旧版做截图对比）。**代码已做（2026-12-23），等你实测**：
  - 新增 `Client/Platform/SkiaText.cs`：用 SkiaSharp 2.88.9（和启动器的 Avalonia 同版本）排版、绘制文字，规则照 GDI TextRenderer：对齐（左/中/右、上/中/下）、自动换行（空格处断开，中文任意两字之间可断，超长单词按字断）、单行、省略号（"..."）、`&` 助记符、左右留白、裁剪；字体里没有的字（英文字体里的中文）自动找系统里有这个字的字体；行高、基线、留白都按实测的 GDI 数值对齐；没有真粗体的字体（如 Microsoft Sans Serif）照 GDI 模拟粗体（错开 1 像素画两遍、每字宽 1 像素）。
  - `MirText`：文字画布接口 `ITextCanvas`（GDI 和 Skia 两种实现），`DXLabel` 改成通过它画字（包括描边和渐变）；测量也走所选引擎，保证排版一致。
  - 客户端配置 `[Graphics] TextEngine=GDI`（默认，和原来完全一样）或 `Skia`。非 Windows 系统一律用 Skia。**你测试时把 Zircon.ini 里改成 `TextEngine=Skia`**，看界面文字（窗口标题、按钮、物品说明、聊天、中文换行、描边的名字）是否正常。
  - 还没走 Skia 的：输入框（WinForms 文本框，P4-3 替换）、截图上的日期文字（GDI+，只在 Windows）。Mac 上默认字体 Microsoft Sans Serif 不存在，会用系统默认字体，打包时要带中文字体（P4-7）。
  - 测试：T-TEXT 28 项（新增，12 种情况 × 尺寸和字迹位置，加 4 条规则）；默认 GDI 下 LabelRenderingChecks 像素对比通过（证明改走画布后像素不变）；T-PLAT 19。对比图我看过：英文、中文、换行、居中/右对齐、省略号、粗体、大字、描边、渐变都和 GDI 基本一致，粗体中文的字形比 GDI 略小一点。
  - 验收：参考 `Tools/LabelRenderingChecks` 做截图对比，中英文标签、描边、换行都正确
- [~] **P4-3 自研文本框替换 `DXTextBox` 内部的 WinForms TextBox**。**代码已做（2026-12-23），等你实测**：
  - `DXTextBox.TextBox` 改成接口 `ITextInput`（`Client/Platform/TextInput.cs`：文字、选区、长度上限、多行、建议文字、行号、首行和滚动），后面可以是原生 WinForms 框，也可以是自研编辑器。调用方不再碰 WinForms 框本身：聊天和公会公告、邮件里原来直接发 Windows 消息（`EM_GETFIRSTVISIBLELINE`/`EM_LINESCROLL`）滚动的地方改成 `FirstVisibleLine`/`ScrollLines`，鼠标事件改成 `InputMouseMove`/`InputMouseUp`，数字框改订阅 `InputKeyPress`/`InputTextChanged`。
  - 编辑逻辑 `Client/Platform/TextEditModel.cs`（不依赖界面）：照 WinForms 文本框的规则：长度上限限制输入和粘贴、不限制直接赋值；单行框忽略回车、粘贴只取第一行；Ctrl+A/C/X/V/Z、Shift+Del/Insert；Ctrl+←/→ 按词移动、Ctrl+退格删词；Home/End/↑/↓ 按显示的行；代理对（表情等）和 `\r\n` 当一个字符；密码框显示圆点且不能复制。
  - 自研框（`Client/Controls/DXTextBox.Own.cs`）：用 `MirText`（GDI 或 Skia，跟 `TextEngine` 走）画文字、选区（蓝底白字）、闪烁的光标、聊天补全的灰色建议文字；单行框横向滚动跟随光标，多行框按宽度自动换行（空格处断，中文任意处断）、纵向滚动、滚轮翻 3 行；鼠标点选、拖选、Shift+点选、双击全选（和原来一样）。按键由游戏窗口转给有焦点的框：调用方的 `InputKeyDown`/`InputKeyPress` 先处理（聊天回车、数字过滤照旧），F1–F12、Esc 照旧交给场景，Tab/Shift+Tab 切换输入框。
  - 中文输入法：有焦点的自研框才打开输入法（`ImmAssociateContextEx`），离开输入框就关掉（游戏快捷键不会被输入法吃掉）；输入法的候选窗放在光标处（`ImmSetCompositionWindow`/`ImmSetCandidateWindow`）；输入法上屏的文字走按键字符进框。Mac/Linux 的输入法在 P4-5 换 Silk 窗口时接 SDL 的文本输入事件（窗口接口 `StartTextInput/StopTextInput/SetTextInputArea` 已经留好）。
  - 剪贴板：`PlatformServices.Clipboard`（Windows 上用 WinForms 剪贴板）。
  - 客户端配置 `[Graphics] TextInput=Native`（默认，原生 WinForms 框，和原来完全一样）或 `Own`（自研框）。非 Windows 系统一律用自研框。**你测试时把 Zircon.ini 里改成 `TextInput=Own`**（可以和 `TextEngine=Skia` 一起试），测：登录框（密码）、聊天（中文输入法、Enter 发送、↑ 历史、Tab 补全的灰色建议）、邮件和公会公告（多行、滚动条）、数量框（只能输数字）、复制粘贴。
  - 测试：T-EDIT 62 项（新增）；默认原生框下 LabelRenderingChecks 像素对比通过，T-PLAT 19、T-TEXT 28、T-PATCH 32；整个解决方案 0 错误，警告都是原有的。渲染图我看过：GDI 和 Skia 两种引擎下文字、中文、选区、光标、多行换行、密码圆点都正常。
  - 验收：英文、中文输入法、粘贴、选中、密码框、多行（邮件 / 公告）都正常
- [~] **P4-4 声音换成 OpenAL / miniaudio**。**代码已做（2026-12-23），等你实测**：
  - 选了 OpenAL Soft（`Silk.NET.OpenAL` 2.23，和渲染层的 Silk 同版本；`Silk.NET.OpenAL.Soft.Native` 带 Windows/Mac/Linux 各架构的原生库，已确认客户端输出里有）。
  - 声音接口 `Client/Platform/Audio.cs`：设备（`IAudioDevice`）→ 声音（`IAudioClip`，解码后的一个声音）→ 播放声道（`IAudioVoice`，同一个声音叠加播放时每次一个）。两种实现：`DirectSoundAudio`（原来的 DirectSound 代码搬进来，Windows 默认）和 `OpenALAudio`。`DXSound` / `DXSoundManager` 改走接口，播放、叠加上限（`SoundOverLap`）、循环、停止、音量换算的规则都没变。
  - OpenAL 只直接播 8/16 位 PCM 单/双声道，其他格式（游戏里有 6 个 32 位浮点、1 个 24 位）解码时转成 16 位；MP3 在 OpenAL 下用 NLayer（纯托管，任何系统都能用）解码，DirectSound 下照旧用 Windows 自带的解码器。
  - 「后台播放声音」选项：DirectSound 照旧用缓冲区的全局焦点标志；OpenAL 在窗口失去焦点且选项关闭时把总音量设成 0。
  - 客户端配置 `[Sound] AudioEngine=DirectSound`（默认，和原来一样）或 `OpenAL`。非 Windows 系统一律用 OpenAL。**你测试时把 Zircon.ini 里改成 `AudioEngine=OpenAL`**，听背景音乐、技能和怪物音效，调各项音量和静音，切到别的窗口试「后台播放声音」开和关。
  - 顺带修了一个原有的小问题：DirectSound 停止时原来先把位置设回 0 再停，停下前会多播一点点，位置不在开头；现在先停再回到开头。
  - 测试：T-AUDIO 39 项（新增，见测试表）；T-EDIT 62、T-PLAT 19、T-TEXT 28、LabelRenderingChecks 通过；整个解决方案 0 错误，警告都是原有的。
  - 验收：背景音乐、技能音效、音量设置都正常
- [~] **P4-5 窗口和消息循环换成 Silk.NET**（Windows 上先用 Silk 加 D3D11 或 Vulkan 跑通）。代码完成，等你实测 `Window=SDL`：
  - 第 1 步（2026-12-23）：渲染层的窗口接口 `IRenderWindow`（`RenderingCore/Rendering/RenderWindow.cs`：窗口句柄、客户区大小、位置、边框、置顶、消息循环）。Silk 的 D3D11 和 Vulkan 两条管线改走这个接口，不再直接用 WinForms 窗体；SharpDX 的两条旧管线只在 Windows 上用，继续要 WinForms 窗体（不是 WinForms 窗口时初始化会失败，自动换下一条管线）。现在的实现 `WinFormsRenderWindow` 包着原来的窗体，消息循环、启动时摆放窗口的代码原样搬进去，行为不变。测试：整个解决方案 0 错误；LabelRenderingChecks 像素对比、T-EDIT 62 通过；真实客户端（测试数据目录里）启动 12 秒正常跑游戏循环，没有新错误。
  - 第 2 步（2026-12-23）：显示器类型 `DisplayScreen`（`RenderingCore/Rendering/DisplayScreen.cs`，设备名、范围、工作区、是否主屏）替换渲染层和 `TargetForm` 里的 WinForms `Screen`；显示器列表由 `DisplayScreen.Provider` 提供，Windows 上默认从 WinForms 取，Silk 窗口会换成自己的。测试：T-PLAT 21（新增 2 项：显示器列表、主屏和 WinForms 逐项一致）；LabelRenderingChecks 通过；真实客户端启动正常、无新错误。
  - 第 3 步（2026-12-23）：窗口输入的处理从 `TargetForm` 抽到 `Client/Platform/GameInput.cs`（按键、自研输入框的按键、Alt+回车全屏、截图键、鼠标坐标换算到场景、右键取消拿起的物品、失去焦点、关窗确认、截图），`TargetForm` 只做 WinForms 事件转换后调用它；SDL 窗口会调用同一套。`CEnvir.Target` 改成 `IGameWindow` 接口（新增窗口句柄 `NativeHandle`、截图 `CaptureImage`），原生输入框只在 WinForms 窗口里用。测试：T-EDIT 65（+3：GameInput 把按键送进输入框、鼠标坐标换算、游戏外关窗不用确认）；T-PLAT 21；LabelRenderingChecks 通过；真实客户端启动正常。
  - 第 4 步（2026-12-23）：SDL 窗口 `SdlRenderWindow`（`RenderingCore/Rendering/SdlRenderWindow.cs`，用 Silk.NET.SDL 2.23）实现 `IRenderWindow`：Windows 上取它的 HWND 给 D3D11 交换链和 Vulkan 表面；大小、位置（含边框）、有无边框、置顶、标题；自己的事件循环（关窗先问游戏、排队调用、把 SDL 事件交给客户端）；SDL 的显示器列表（给非 Windows 用）。测试：T-WIN 22（新增）。注意：游戏只支持固定几种分辨率，管线会把别的尺寸对齐到最近的一种（原有行为）。
  - 第 5 步（2026-12-23）：客户端 SDL 游戏窗口 `Client/Platform/SdlGameWindow.cs`（实现 `IGameWindow`），把 SDL 的键盘、鼠标、文本输入（输入法上屏文字）、焦点事件转成游戏输入，走和 TargetForm 相同的 `GameInput`：先 KeyDown，再 KeyPress（字符），再 KeyUp；先 MouseDown，再 MouseClick（或双击），再 MouseUp。按键按物理位置（SDL scancode）映射成 Windows 键码，快捷键绑定不用改。退格、回车、Esc、Tab、Ctrl+字母补成 WinForms 的控制字符。输入法：有焦点的输入框才开 SDL 文本输入，候选窗放到光标处。剪贴板用 SDL 的，截图在 Windows 上从窗口抓。
  - 开关：`Zircon.ini`（在 `Zircon.exe` 同目录）`[Graphics] Window=SDL`，默认 `WinForms`；非 Windows 永远是 SDL。SDL 窗口下自动用自研输入框（原生输入框要 WinForms 窗体），渲染管线若选了 SharpDX 会自动退到 Silk D3D11。
  - 测试：T-WIN 32（+10）；真实客户端两种模式各跑 12 秒：SDL 模式窗口类是 `SDL_app`、标题正常、无新错误日志；WinForms 模式不变。
  - 分辨率（你问的 4K）：可选分辨率本来就是显示器支持的全部模式（最低 1024x768），4K 屏上最高就是 3840x2160，已用测试确认。注意三点：①窗口模式下窗口会再乘“窗口缩放”（自动=系统 DPI，比如 160%），4K 分辨率要选全屏/无边框，或把窗口缩放设成 100%；②原来服务端只发 18 格内的怪物和玩家，4K 下屏幕能看到左右约 40 格、上下约 33 格。已按你的决定（2026-12-23）把 `MaxViewRange` 改成 40，并拆出 `MaxActionRange`（默认 18，见下面“视野 40”）；③界面文字会很小，用“界面缩放”（UIScalePercent）放大。
- [x] **P4-6 RenderingCore 的 Vulkan 后端跨平台化**（从 Silk 窗口创建 surface）（2026-12-23）
  - 新接口 `IVulkanSurfaceSource`（`RenderingCore/Rendering/RenderWindow.cs`）：窗口自己给出 Vulkan 需要的实例扩展并创建表面。`SdlRenderWindow` 实现它（`SDL_Vulkan_GetInstanceExtensions` / `SDL_Vulkan_CreateSurface`），Windows 上是 Win32 表面，macOS 上是 MoltenVK 的 Metal 表面，Linux 上是 X11/Wayland。
  - Vulkan 管线（`SilkVulkan/SilkVulcanRenderingPipeline.cs`）：窗口能给表面就用窗口的（`SurfaceSource = "SDL"`），否则用 Win32 句柄（只在 Windows）。驱动支持 `VK_KHR_portability_enumeration` 时打开它，设备有 `VK_KHR_portability_subset` 时启用它（MoltenVK 必须）。
  - SDL 窗口要在创建时带 Vulkan 支持：客户端在选了 Vulkan 管线或不在 Windows 时这样建；没有 Vulkan 加载器时自动退回普通窗口。
  - 测试：T-WIN 38（+6）；真实客户端 `Window=SDL` 加 Vulkan：进程加载了 vulkan-1.dll、没有 d3d11.dll（确实在用 Vulkan），SDL 加 D3D11 也正常，都没有新错误日志。Mac 上的实际运行在 P4-7 验收。
- [~] **P4-7 macOS 构建**：`osx-arm64` / `osx-x64` 发布、打包 MoltenVK、做成 .app，签名问题在这一步说明
  - 分步（2026-12-24 定）：①RenderingCore 多一个 `net10.0`（Mac/Linux）版本能编译；②Client 同样多一个 `net10.0` 版本（不带 SharpDX 管线、WinForms 窗口、原生输入框、DirectSound）；③文字量和画都走 Skia（Mac 版没有 GDI）；④显示模式和桌面分辨率走 SDL；⑤`dotnet publish -r osx-arm64/osx-x64` 出 .app（带 MoltenVK、SDL2、OpenAL、Skia 的原生库，Info.plist、图标），说明签名/公证；⑥你在 Mac 上实测。
  - 第 1 步（2026-12-24，完成）：`RenderingCore` 改成 `net10.0-windows8.0;net10.0` 两个版本，Windows 版的代码和行为不变。Mac/Linux 版：①没有 System.Drawing.Common（.NET 只在 Windows 上支持它），`RenderingCore/Portable/PortableDrawing.cs` 给出同名的 `Font`/`FontStyle`/`FontFamily`/`GraphicsUnit`/`TextFormatFlags`（只是字体描述，成员同 GDI），共用代码不用改；②WinForms 窗口 `WinFormsRenderWindow`、`Control` 渲染目标、GDI 的 `Graphics` 设置只编进 Windows 版；③Silk 管线量文字改走新的 `RenderingHostSettings.MeasureText`（客户端在第 2/3 步接 Skia），没接时按字号估算；④PNG 解码（地图库 ZL 格式、调色板）和光照贴图改用 `RenderingCore/Portable/PortableImage.cs`（SkiaSharp 解码、光照直接算）。顺手把两条 Silk 管线 `PeekMessage` 用的消息结构改成 Win32 的真实布局（原来误用了 WinForms 的 `Message`，只是更大，不影响结果）。测试：T-PLAT 43（+3：Skia 解码 PNG 和 GDI 逐字节一致、光照贴图和 GDI 画的平均差 2.9/255、中心不透明角上透明）；T-WIN 38、T-TEXT 28、T-EDIT 65、T-AUDIO 36（这台机器现在没有声卡，DirectSound 3 项跳过，与本次改动无关）、LabelRenderingChecks 像素对比通过；RenderingCore 两个版本、客户端 0 错误。
  - 要先做的（2026-12-23 盘点）：RenderingCore 和 Client 现在都是 `net10.0-windows` 加 WinForms，要改成多目标（Windows 版不变，另出 `net10.0` 版只带 Silk 管线和 SDL 窗口，SharpDX 管线、`WinFormsRenderWindow`、`TargetForm`、原生输入框只进 Windows 版）；Silk 管线里量文字用的是 GDI（`TextRenderer.MeasureText`，13 处），要改用 Skia（P4-2 的 `MirText`）；分辨率列表 `DisplayModeManager` 用 Windows 的 `EnumDisplaySettings`，Mac 上改用 SDL 的显示模式；System.Drawing 的 `Bitmap`/`Font` 在 .NET 里只支持 Windows，客户端里用到的地方要换掉；Retina 屏（SDL 的 HiDPI 绘制尺寸）。
  - 第 2 步（2026-12-24，完成）：`Client` 也改成 `net10.0-windows8.0;net10.0` 两个版本。Windows 版输出目录、代码和行为不变；Mac/Linux 版输出到 `Debug/ClientPortable/net10.0`，不带 WinForms 窗口 `TargetForm`、原生输入框、WinForms 剪贴板/输入转换、DirectSound、WinForms 资源和设置：永远是 SDL 窗口、自研输入框、OpenAL、Skia 量字和画字（渲染层量字的接口接到 Skia）、SDL 的显示器列表。截图要从 Win32 窗口抓，Mac 版先不支持（后面改成读回画面）。顺手修了两个目标共用 obj 目录导致整个解决方案并行编译时找不到资源文件的问题。测试：T-BUILD 0 错误、4 个警告（基线 55）；T-PLAT 43、T-EDIT 65、T-TEXT 28、T-AUDIO 36、T-WIN 38、LabelRenderingChecks 通过；**Mac 版在 Windows 上实际跑了 20 秒**（单独的临时目录、窗口模式，数据目录链接到测试客户端，不动你的设置）：SDL 窗口、D3D11、Skia、OpenAL 都加载，标题正常，唯一的错误日志是「没有声音输出设备」（这台机器现在没有声卡）。
  - 第 3 步之一（2026-12-24，完成）：Windows 写法的路径。代码和配置里到处是 `.\Data\Interface.Zl` 这种写法，Mac/Linux 上 `\` 是文件名的一部分、会找不到文件。在打开文件的地方统一换成系统的分隔符（`PathUtil.Native`，RenderingCore 里是同样的 `PortablePath.Native`）：图库、声音、地图（两处）、System.db、用户数据目录、聊天记录、错误日志、调色板；配置文件和翻译文件的路径原来就会换。Windows 上不变。新增测试 T-PORT（`Tests/PortableChecks`，见测试表）：**在 Linux（Docker 里的 Ubuntu 20.04，断网、数据只读挂载）上跑通 13 项**，包括用 Windows 写法的名字打开并读出 6 个真实图库（21094 张图的索引）、SkiaSharp 解码调色板与游戏加载器逐字节一致；Windows 上 12 项（少一项只在 Linux 才有意义）。
  - 第 4 步（2026-12-24，完成）：显示器和字体行高不再依赖 Windows。`DisplayModeManager` 在非 Windows 上改用 SDL：分辨率列表用 SDL 的显示模式、桌面分辨率用 SDL 的桌面模式、显示器范围用 SDL 报的范围；不切换显示模式（全屏 = 窗口铺满显示器）。原来这些都是 Windows 的 `EnumDisplaySettings`/`ChangeDisplaySettingsEx`，Mac 上一调用就会崩。字体替身的行高接到 Skia 的行高（原来是 1.2 倍字号的估算）。Windows 上不变。测试：T-WIN 40（+2：SDL 报的桌面分辨率和 Windows 一致（3840×2160），SDL 的 23 个显示模式都在 Windows 的列表里）；T-BUILD 0 错误；T-PLAT 43、T-PORT 12、T-EDIT 65。
  - 第 5 步（2026-12-24，完成，等你在 Mac 上实测）：出 Mac 版。`pwsh Tools/BuildMacApp.ps1 [-Output artifacts/mac] [-Version 1.0.0]` 在 Windows（或 Mac）上为 Apple 芯片（`osx-arm64`）和 Intel（`osx-x64`）各出一个 `Zircon.app` 和一个 `Zircon-<架构>.tar.gz`（tar 保留 Unix 权限，Windows 上打的 zip 会丢掉可执行位）。app 里：自带 .NET 运行时、SDL2、OpenAL Soft、SkiaSharp、shaderc、**MoltenVK**（新加 `Silk.NET.MoltenVK.Native`）、Vulkan 着色器、`Info.plist`（支持 Retina）、由 `Zircon.ico` 转成的图标。游戏数据不放进 app：把 `Data`、`Map`、`Sound`（和 `Zircon.ini`）放在 `Zircon.app` 所在的文件夹（和启动器 P4-8 的约定一样，更新数据不会破坏签名）。为 Mac 修了三处一启动就会出错的地方：①默认渲染是 DirectX 11，而默认管线失败时没有后备，Mac 上会直接起不来 → 非 Windows 默认 Vulkan，存着的「DirectX 11」也换成 Vulkan；②从访达打开的 app 当前目录是 `/`，所有相对路径都找不到 → 启动时切到客户端文件夹（app 所在文件夹）；③SDL 只按文件名找 Vulkan 库、找不到 app 里的 MoltenVK → 用完整路径先加载。测试：两个包在 Docker 的 Ubuntu 里解开检查：可执行文件是对应架构的 Mach-O、权限 755、原生库都在且架构对（SDL2/MoltenVK/Skia 是通用二进制）、`Info.plist` 合法、图标是 icns、着色器在；T-PORT Linux 15、Windows 13（+2：非 Windows 默认 Vulkan、app 所在文件夹）；T-BUILD 0 错误；T-PLAT 43、T-WIN 40、T-EDIT 65、T-TEXT 28、T-AUDIO 36。
  - 补（2026-12-24）：客户端原来从程序所在文件夹读写 `Zircon.ini`，在 Mac 上就是 app 包里面（`Zircon.app/Contents/MacOS`），和上面写的「放在 app 旁边」不符，而且往包里写会破坏签名 → `ConfigReader.ConfigBaseDirectory`：程序在 `.app` 包里时，配置文件放在 app 所在的文件夹（启动器的 `Launcher.ini` 同理）。T-PORT Linux 16（+1）。**Mac 客户端连 Windows 服务端**：服务端 `Server.ini` 的 `[Network] IPAddress` 改成 `0.0.0.0`（默认 127.0.0.1 只接受本机连接）并在 Windows 防火墙放行 7000 端口；Mac 上在 `Zircon.app` 旁边的 `Zircon.ini` 里写 `[Network]` `IPAddress=<Windows 的局域网 IP>`、`Port=7000`。
  - 补（2026-12-24，用户问为什么不把需要的文件一起打包）：`BuildMacApp.ps1 -ClientData <客户端文件夹> [-Server <IP[:端口]>]` 另出一个**完整包** `Zircon-<架构>-full.tar.gz`：解开是一个 `Zircon` 文件夹，里面有 `Zircon.app`、从客户端文件夹取的 `Data`、`Map`、`Sound`，和一个 `Zircon.ini`（窗口模式；给了 `-Server` 就写好服务端地址），解开即可玩。数据本来就是压缩过的，用快速压缩：用 client-latest 打 Apple 芯片的完整包 41 秒、3.1 GB。测试：Docker 里检查 2191 个数据文件都在（只跳过 Windows 的隐藏文件 `desktop.ini`）、抽查 `System.db` 的 MD5 和原文件一致、`Zircon.ini` 内容对、程序权限 755。数据仍放在 app 外面（不放进 app 包里），这样启动器更新数据不会破坏签名。
  - 补（2026-12-25）：完整包也带 `Launcher.app`、`Launcher.ini` 和 `FirstRun.command`（和小包一样）。新参数 `-Extra <文件夹>`：把分支补充包（`Tools/BuildForkPatch.ps1` 生成）的 Data/Map 叠加进去，同名文件以补充包为准。修正：Intel 包里的启动器以前是 Apple 芯片的程序（启动器项目不按架构分中间目录，第二次发布复用了第一次的 apphost），现在每个架构单独编译，打包时检查每个程序的 Mach-O 架构，不对就停下。
  - 补（2026-12-24，用户在 Mac 上实测后反馈）：①一直停在「Loading Client Information」：客户端读 `Data\System.db` 用的是程序所在文件夹，在 Mac 上是 app 包里面，找不到数据库 → `MirDB.Session` 也改用 `ConfigReader.ConfigBaseDirectory`（app 所在文件夹）；②窗口比屏幕还大、看不到标题栏按钮、被 Dock 挡住：Mac 的 Retina 屏报 144 DPI，客户端按 1.5 倍放大窗口，但 Mac 上 SDL 的窗口尺寸本来就是「点」→ Mac 上不再按 DPI 放大；③全屏（和无边框全屏）在 Mac 上改用系统全屏（`SDL_WINDOW_FULLSCREEN_DESKTOP`），不会被菜单栏和 Dock 挡住。测试：PortableChecks 在 Docker 里从一个假的 `Zircon.app/Contents/MacOS` 里运行（数据放在 app 旁边），17 项全过，数据库和 `Zircon.ini` 都在 app 旁边找到；原地运行 17 项；Windows 14 项；T-PLAT 43、T-WIN 40、T-EDIT 65。**等你在 Mac 上再试一次**。
  - **签名说明**：①苹果芯片上没签名的程序会被系统直接结束，Windows 上发布的 .NET 程序没有签名。没有苹果开发者账号时，在 Mac 上解开后执行 `xattr -cr Zircon.app && codesign --force --deep --sign - Zircon.app`（去掉下载隔离标记、做本机临时签名），第一次打开可能要右键 →「打开」。这样只适合自己和测试的人用。②正式发给玩家：要苹果开发者账号（Developer ID，99 美元/年），在 Mac 上用 `codesign --force --deep --options runtime --timestamp --entitlements Tools/Zircon.entitlements -s "Developer ID Application: …" Zircon.app` 签名（`Tools/Zircon.entitlements` 是 .NET 运行时需要的三项权限），再 `xcrun notarytool submit … --wait` 公证、`xcrun stapler staple Zircon.app`，玩家才能直接双击打开。③签名只覆盖 app 本身：游戏数据在 app 外面，启动器更新数据不影响签名；更新 app 里的程序则要发新的签好名的 app。
  - 后面几步要处理的（第 2 步时查到）：~~Windows 路径~~、~~`Font.Height`~~、~~`DisplayModeManager`~~（已做）；Retina 屏的绘制尺寸（要在 Mac 上看）；截图。
  - 验收：在 Mac 上实际登录并进入游戏（需要你提供 Mac 测试机，或者由你来测）
- [~] **P4-8 Launcher（P3-1 的 Avalonia 版）支持 Mac 补丁更新**（2026-12-23 已做能在 Windows 上做的部分：`Launcher.ini` 新增 `MacHost` / `LinuxHost`（Mac/Linux 客户端文件和 Windows 不同，用各自的补丁站，空 = 用 Host）和 `[Launcher] ClientFolder`；启动器放在 macOS 的 .app 里时，更新 .app 所在的文件夹，不往 app 包里写文件（会破坏签名）；补丁清单不带文件权限，所以 Linux/Mac 上替换的文件保留原权限，新文件里像程序的（顶层无扩展名、`.app/Contents/MacOS/` 下、`.dylib`/`.so`/`.sh`）设成 755；Mac 上默认启动 `Zircon.app`（用 `open`）。`dotnet publish -r osx-arm64 / osx-x64 / linux-x64` 都能发布。**剩下**：要等 P4-7 有 Mac 客户端后，在 Mac 上实测一次）
- [~] **P4-9 文字清晰度和分辨率匹配**（你 2026-12-24 提的：注册、登录、聊天等输入框和所有文字要清楚，和分辨率一致）。查到的原因：①全屏时窗口铺满显示器，但画面按游戏分辨率（如 1280×1024）画完再整体拉伸（你的屏是 2984×1961、150% 缩放，横向拉 2.3 倍、竖向 1.9 倍，比例也不对），所以文字发虚变形；窗口模式下按系统缩放 1.5 倍画字，是清楚的。②字体默认 Microsoft Sans Serif，没有中文字形，中文靠系统替换字体，小字号发糊。要做：全屏也按「屏幕 ÷ 游戏分辨率」算缩放、按实际像素画（不整体拉伸），比例不同时居中留黑边，鼠标坐标跟着换算；中文界面默认用微软雅黑；原生输入框字体跟着缩放；做截图对比测试。
  - 2026-12-24 已做：①全屏/无边框时文字按「屏幕 ÷ 游戏分辨率」较小的那个倍数画（你的屏 2984×1961 配 1280×1024 是 1.91 倍，原来是 1 倍再拉大），原生输入框（`TextInput=Native`，注册/登录/聊天框）字体跟着用同一倍数，原来全屏时框被拉大、字还是原大小；②中文界面且字体还是默认的 Microsoft Sans Serif 时，自动换成系统里有的中文字体（微软雅黑 UI → 微软雅黑 → 苹方 → 思源/Noto → 宋体），你自己选过的字体不动。测试 T-PLAT 新增 11 项。③（决定 22，2026-12-24）全屏时自动换成和屏幕同比例的游戏分辨率：在显示器的显示模式里挑和桌面同比例、游戏高度最接近你选的那个（Silk 管线按显示器缩放换算，换算回去必须正好是一个显示模式，至少 1024×768）；你选的分辨率记在 `WindowedGameSize`，回到窗口模式时恢复，下次启动也从它重新算；`FullScreenMatchAspect=False` 可关掉。登录/选角色界面（固定 1024×768 的图）不变。测试 T-PLAT 新增 8 项（这台机器 3840×2160：选 1280×1024 全屏后是 1760×990）。**等你实测**：重启客户端看登录、聊天框文字是否清楚，进游戏后全屏画面是否不再被拉宽。

---

## 阶段 5：游戏运营管理（Web 后台管理游戏的所有功能）

> 你 2026-12-24 的要求：除了原来管理端的功能，Web 后台最好能管理游戏的所有功能。原则：**改在线玩家/行会的东西走游戏自己的代码路径**（让在线客户端马上看到），离线的直接改数据；每个操作写 `[Web Admin]` 日志；每步都在 T-WEB 补检查（能用游戏机器人验证的用机器人）。

- [x] **P5-1 行会**（2026-12-24，「行会」页 + `api/guilds`）：行会列表/详情（成员、职位、资金、仓库、行会战）；改公告、资金、等级、成员上限；改职位、换会长、踢人、解散（在线成员马上收到）。
- [x] **P5-2 攻城**（2026-12-24，「攻城」页 + `api/castles`；攻城中不能换城主、不能解散参战或守城的行会）：城堡列表（城主行会、下次攻城时间、报名行会）；立即开始/结束攻城；指定城主行会。
- [x] **P5-3 系统邮件**（2026-12-24，「系统邮件」页 + `POST api/mail`；一封最多 7 个附件，和客户端读信格子数一致）：给一个角色、多个角色或全体角色发邮件，可附金币和物品（物品可设数量）；在线玩家马上收到新邮件提示。
- [x] **P5-4 寄售市场**（2026-12-24，「寄售市场」页 + `api/market`）：寄售列表（物品、价格、卖家、上架时间——游戏的寄售本身没有到期时间）、搜索；下架（物品通过邮件退回卖家）。
- [x] **P5-5 在线玩家更多操作**（2026-12-24，在线玩家页的货币、PK 值与复活、状态三个框；角色详情里改名）：加/减货币（金币、元宝、赏金及自定义货币；玩家登录时游戏会给每种货币建钱包，只有他登录之后才热加载进来的新货币会提示「没有这种货币的钱包」，重新登录即可）、改 PK 值、复活/回满、加/去状态（buff）；离线角色改名。
- [x] **P5-6 角色物品**（2026-12-24：修改早在 P1-25 物品编辑器里做了，这次补了删除 `DELETE api/items/{i}`，在线时客户端格子马上清空；寄售中、精炼中的物品不能删）：角色详情里删除/修改背包、仓库、装备里的物品（数量、持久、绑定），在线时同步给客户端。
- [x] **P5-7 伙伴**（2026-12-24，账号详情里「伙伴」：列表、改等级/经验/饱食/名字，另加「送一个伙伴」；跟随在线玩家的伙伴改了马上同步，那时不能改名）：角色的伙伴列表（等级、饥饿、背包），改等级/饥饿。
- [x] **P5-8 排行榜**（2026-12-24，「排行榜」页 + `api/rankings`，按职业、只看在线）：等级/职业排行，和游戏内排行一致。
- [x] **P5-9 定时公告**（2026-12-24，「定时公告」页 + `api/announcements`，存 `Announcements.json`；停机时错过的时间不补发）：按间隔或时间点自动发公告，可开关，存在服务器文件里，重启保留。
- [~] **P5-10 副本**（2026-12-24，「副本」页 + `api/instances`：列表、运行中的副本、冷却，关闭副本、清冷却。**还没测到**：关闭一个真正运行中的副本——测试机器人进不了副本，需要你在游戏里开一个副本后在网页上点一次「关闭」）：正在运行的副本实例（类型、队伍/行会、地图、剩余时间、人数），关闭实例。
- [x] **P5-11 世界事件**（2026-12-24，「世界事件」页 + `api/events`：世界/玩家/怪物事件的触发器、动作、当前进度和各玩家进度；推进事件时经过的动作照游戏触发器的方式执行，玩家/怪物事件按指定在线玩家计；进度归零。**测试数据里一个事件都没有**，所以只测到了列表、出错的情况和接口本身，推进后真正刷怪/发公告要等有事件数据时在游戏里看）：查看事件触发器状态、手动触发/重置怪物事件和世界事件。
- [x] **P5-12 角色的进度与社交数据**（2026-12-24，用户确认的缺口 1–6；角色详情页新的「进度与社交」部分 + `api/characters/{i}/progress` 等，代码 `ServerCore/WebAdmin/CharacterDataEndpoints.cs`、`wwwroot/js/pages/charprogress.js`）：①任务：列出角色和账号任务（目标、进度、接取/完成时间），「完成目标」（填满进度，玩家仍去 NPC 交任务领奖励）、「直接完成」（不给奖励，用来解开卡住的任务链）、「删除」（可重新接）；②修炼：等级、经验、专注点、修炼技能，改等级/经验（属性马上重算），清除修炼（连带修炼技能，要等下线）；③成就：已获得的成就和成就统计，删除成就（要等下线）；④好友（以及谁加了他）、黑名单（账号的，以及被多少账号拉黑），删除；⑤精炼中的武器：「立即完成」（成功与否仍在取回时决定）、「退回武器」（原样邮件退回）；⑥账号的掉落进度、福运和商城购买记录（寄售成交在库里没有按人记录，只有全服价格历史）。在线玩家用游戏自己的数据包马上同步（任务、修炼、好友、黑名单、精炼、邮件）；游戏没有数据包的（删除成就、清除修炼、账号在选角色界面时的黑名单）拒绝，并提示要等下线。测试：T-WEB 698（+16），机器人在游戏里真的接一个任务、加好友、拉黑，再由网页完成/删除，检查客户端收到的数据包；所有新错误码都有中英文。
- [x] **P5-13 运维**（用户确认的缺口 7–10，按顺序做）：⑦网页执行 GM 命令；⑧后台操作记录；⑨手动备份、下载和恢复数据库；⑩在线人数等的历史趋势图。（2026-12-25 全部完成）
  - ⑨ 页面「系统 → 数据库备份」（`ServerCore/WebAdmin/BackupEndpoints.cs`、`js/pages/backup.js`）：立即备份（游戏世界运行时先保存一次、等写完再复制；停止时持有启动锁复制），存到 `Backup/Manual/时间/`（System.db、Users.db、info.json 备注和操作人）；列出手动备份和游戏自动备份（`Backup/System`、`Backup/Users` 的 .db.gz，显示最新 200 个和总数/总大小）；下载（手动备份打包成 zip，自动备份直接下 .gz）；上传 zip（含 System.db 和/或 Users.db）成为新的手动备份；恢复（只在游戏世界停止时，持有启动锁；先解压/复制到临时目录并用当前密钥检查能读，读不出的拒绝；替换前把当前文件另存为 `时间-before-restore` 手动备份；替换失败自动放回；数据编辑器有未保存修改时拒绝恢复 System.db）；删除手动备份。名字只接受备份目录里的普通文件名。恢复按钮两次点击确认（不用浏览器弹窗）。都写系统日志和操作记录。
  - ⑩ 页面「系统 → 趋势图」（`ServerCore/WebAdmin/StatsHistory.cs`、`js/pages/trends.js`）：服务端每 `[WebAdmin] StatsSampleSeconds`（默认 60 秒）记录一次在线玩家、连接、对象、每秒循环、CPU、内存、网络收发（游戏世界停止时只记进程数据），追加到 `Logs/Stats-年-月.jsonl`，保留 `StatsKeepMonths`（默认 12）个月。`GET /api/stats/history?hours=` 把范围分成最多 240 个点，每点给平均和最高；没记录的时间段没有点，图上断开。页面 6 小时/24 小时/7 天/30 天/90 天，七张折线图（每张一个量、一条纵轴；网络两条线带图例），鼠标悬停显示时间和数值，下面有数据表。
  - ⑧ 完成（2026-12-25）：操作记录。中间件 `ServerCore/WebAdmin/AdminAudit.cs` 记录 /api 下每个修改类请求（POST/PUT/PATCH/DELETE，不含令牌续期）：时间、操作人（账号或 Master）、身份、IP、方法和路径、状态码、耗时，以及这次请求写进系统日志的 “[Web Admin] …; by 某人” 说明。请求内容不记录（可能有密码）。存 `Logs/WebAdminAudit-年-月.jsonl`，不自动删。`GET /api/audit?q=&who=&failed=&from=&to=&limit=`，网页「系统 → 操作记录」。测试 +7（T-WEB 715）。
  - ⑦ 完成（2026-12-24）：网页「GM 命令」页（`ServerCore/WebAdmin/GmCommandEndpoints.cs`、`wwwroot/js/pages/gm.js`，核心 `ServerLibrary/Envir/Commands/WebCommands.cs`）。命令必须选一个在线角色执行（命令里的“你”就是他），权限按网页身份：主密码=超级管理员，管理员账号至少管理员；执行时只对这个账号临时提升级别，执行完恢复。命令的回复收集起来返回网页，不发到角色聊天框；支持中文别名、不带 @、↑↓ 历史；命令列表显示别名、需要级别、你能不能用。每次执行记服务器日志。测试 +8（T-WEB 706）。顺带发现并记录一个坑：Minimal API 里只有 `HttpContext` 参数、返回 Task 的 lambda 会被当成 RequestDelegate，返回值被丢掉（空 200），要显式写成 `Func<HttpContext, Task<IResult>>`。
- [x] **P5-14 游戏内容汉化**（2026-12-24 用户提出：中文模式下物品、属性、技能、怪物、NPC、地图、任务等也显示中文）。2026-12-24 完成：
  - 对照表 `LibraryCore/Localization/zh-CN.json`（嵌入程序集，按官方英文名查）：物品 1078、技能 190、怪物 301、NPC 97、地图 214、任务 34、属性标题 130、物品说明 44、技能说明 190。来源：fork 数据库里有的中文名（按类型/外形/图片/需求匹配，技能按枚举匹配）、fork 的 Stat.cs 属性标题，其余手工翻译；属性改用经典叫法（攻击/魔法/道术/防御/魔御）。查找类 `Library.GameText`。
  - 客户端：语言是中文时 `GameText.Chinese = true`，加载 System.db 后 `CEnvir.ApplyGameText()` 在内存里把名字和说明换成中文（客户端从不写 System.db）；属性标题由 `StatDescription.Title` 直接按语言给出。表里没有的名字（服务器自己加的物品）保持原样。切换语言后要重启客户端才全部生效（和界面文字一样）。
  - 服务端：`StringMessages.IsChinese()/Show()`，57 处系统消息里的物品/技能/怪物/地图名按玩家语言显示；中文玩家在商城/寄售搜索里输入中文名也能搜到；GM 命令（@make 等）的物品名、怪物名也接受中文。
  - NPC 对话页面（脚本里的文字）不在这次范围内。
  - 测试：T-PORT 新增 4 项（对照表覆盖客户端 System.db 的每一行、属性标题随语言切换、未知名字不变），Windows 18 / Linux 21；T-WEB 698、T-PLAT 43、T-WIN 40 通过；整个解决方案 0 错误。
- [x] **P5-15 客户端检查更新（用启动器）**（2026-12-25 用户提出「客户端应该增加检查更新功能吧，是不是像通过启动器来检查」）。启动器（P3-1/P4-8）和补丁（P3-3/决定 17）原来就有，这次补齐 Mac 那条路：
  - 补丁分系统：`[Patch] PatchPlatformFolders`（`名字=目录;...`，例如 `osx-arm64=D:\Zircon\artifacts\mac\osx-arm64`），目录里只放该系统的程序（Mac 的 Zircon.app），共用的游戏文件取自干净客户端目录的 `PatchSharedFolders`（默认 `Data;Map;Sound`）。生成到 `输出目录\名字\`，地址 `/patch/名字/`；共用文件只在主补丁里压缩一次，各系统的补丁从那里取。
  - 单独的补丁端口 `PatchHttpPort`（0 = 不开）/ `PatchHttpBindAddress`（默认 0.0.0.0）：只回答 GET /patch/…，后台页面、API、登录都是 404，后台仍只监听本机。改了要重启服务端。
  - `PatchAllowsClientVersion`（默认开）：补丁目录里的 Zircon.dll（Windows 根目录、Mac 的 Zircon.app/Contents/MacOS/）也允许连接，每次生成补丁后自动重新读取，不用再手动改 VersionPath。
  - 客户端：版本不对时，如果旁边有启动器（Windows `Launcher.exe`、Mac `Launcher.app`、Linux `Launcher`），提示「客户端需要更新，现在打开启动器吗」，点「是」打开启动器并关闭游戏；没有启动器时提示去更新。
  - Mac 包：`Tools/BuildMacApp.ps1` 同时打 `Launcher.app`；带 `-Server 地址 -PatchPort 端口` 时附带 `Launcher.ini`（`MacHost=http://地址:端口/patch/osx-arm64/`）。程序目录 `artifacts/mac/<rid>/` 就是服务端的系统补丁目录。
  - 网页「客户端补丁」页显示各系统补丁和补丁端口地址；配置页有新选项的中文说明。
  - 测试：T-WEB +7（722）：Windows/Mac 补丁内容各自正确、共用文件只压缩一次、补丁端口只给补丁、未知系统 404、补丁里的客户端可连接、换新 Mac 版本并生成补丁后立即可连接。T-PLAT +1（46）：找得到旁边的启动器。T-PATCH 32 通过。
  - 待你实测：在 Mac 上用启动器更新一次（需要服务端开补丁端口，并在防火墙放行）。

## 风险与待决事项

1. **测试数据**：自动化测试用 SeedTestDatabase 生成的测试库；联调需要的真实数据需要你从分支的网盘或 QQ 群获取（上游数据格式和分支是否兼容，见 P2 前的评估）。
2. **协议兼容**：阶段 2 会新增协议包，旧客户端将无法连接，需要统一发布新客户端。
3. **插件破坏性变更**（P3-5）。
4. **Mac 验证**：我这边只能在 Windows 上测试，Mac 的实机验证需要你来配合。
5. **IME**（P4-3）：中文输入法是跨平台客户端里最容易出问题的一项。Windows 上已做（输入法候选窗跟随光标，`TextInput=Own` 时生效），需要你实测；Mac 上要等 P4-5 的 Silk/SDL 窗口。
6. **【已处理，P1-20】Linux 路径**：`Session` 默认路径是 `.\Database\`，`Config.MapPath` 是 `.\Map\`，用的都是反斜杠，在 Linux 上可能出问题。在 P1-20 处理。（`Logs.txt` 和 `Chat Logs.txt` 的路径已在 P1-7 修复。）
7. **【已处理 2026-12-23，67d9480】角色名不支持中文**：现在允许中文名（2–8 个字，可混字母数字），纯字母数字仍是 3–15 个。以下为原记录：上游 `Globals.CharacterReg` 是 `^[A-Za-z0-9]{3,15}$`，中文名会建角色失败（P1-10 测试中发现）。面向中文玩家需要放开，但要同时考虑长度、易混字符、客户端显示等问题。在阶段 2 移植分支功能时处理（分支里怎么做的要先查清楚）。**【已决定 2026-12-23】方案①：英文数字 3～15，含汉字 2～8，已有名字都合法。****已做**：`Globals.CharacterReg` 改为 `^(?:[A-Za-z0-9]{3,15}|(?=.*[\u4e00-\u9fa5])[A-Za-z0-9\u4e00-\u9fa5]{2,8})$`（新常量 `MinChineseNameLength`/`MaxChineseNameLength`），客户端的提示文字（中英文、改名窗口）一起改了；要发新客户端。（原：待你决定，已查清分支做法）分支改成 `^([A-Za-z0-9]|[\u4e00-\u9fa5]){2,8}$`：允许常用汉字，长度 2～8（上游 3～15）。这条规则在客户端和服务端共用的 `LibraryCore/Globals.cs` 里，客户端创建角色、改名、加好友、写信、拉黑时都用它检查，所以要发新客户端。可选：①（建议）英文数字照旧 3～15，含汉字的名字 2～8（`^(?:[A-Za-z0-9]{3,15}|[A-Za-z0-9\u4e00-\u9fa5]{2,8})$`），已有角色名都还合法；②完全照分支：所有名字 2～8（已有超过 8 个字母的英文名改名时会不合法）；③维持只允许英文数字。
8. **【已决定 2026-12-22：允许】用户数据是否允许直接修改**（用户回复：用户数据允许直接修改，**包括玩家身上装备的属性也可以随意增删改**。待做任务 P1-25。以下为原记录）（2026-12-22 记录）：原来桌面版的用户数据表格（邮件、掉落进度、攻城统计、元宝充值、商城销售）可以直接修改；Web 版（P1-12）目前做成了**只读**，因为这些是玩家的历史记录，随手修改容易导致数据对不上。需要补发物品时，可以用「在线玩家 → 发放物品」（P1-10），以后也可以用 P1-14 的通用编辑器。**如果你需要在用户数据页直接修改，告诉我，再加上编辑功能。** 做 P1-14 时会再问一次。
9. **【已决定并已做 2026-12-23】数据库加密强度**：Users.db 改用单独的密钥 `[System] UsersEncryptionKey`，从不发给客户端；客户端仍只拿 System.db 的密钥。网页后台「数据库加密」显示两把密钥的指纹；开启或更换密钥时两把都生成；旧服务器（以前只有一把密钥）页面上会提示，点“更换密钥”就拆开。`UsersEncryptionKey` 为空时 Users.db 继续用 System.db 的密钥，所以旧服务器照常启动。工具（InspectDatabase 等）读加密的 Users.db 时也要给这把密钥。原记录（P1-13 发现）：服务器会把数据库密钥发给每个连接的客户端，而 Users.db 用的也是这把密钥。如果要真正保护玩家数据，Users.db 需要单独用一把只有服务器知道的密钥（需要改 MirDB 和协议），在阶段 2 评估。

10. **【已决定 2026-12-23】②③④ 都做**：②空格子不建对象（位图），③懒加载地图长时间没人就卸载，④后台显示每张图的加载状态和内存。**④ 已做**：诊断页新增「地图加载和内存」（每张图是否加载、世界地图和副本、大小、可走格子、玩家、NPC、怪物、无人多久、格子数据估算；进程和托管内存）。**③ 已做**：配置 `UnloadIdleMapsMinutes`（默认 0 = 不卸载，和上游一样；建议设 30）：按需加载时，没人超过这么久、并且卸载不会丢东西的世界地图会被卸载，需要时再加载。「不会丢东西」指：图上只有 NPC、守卫、安全区边框和刷出来的怪；没有宠物、召唤怪、地上物品、其他技能效果；不是城堡地图；每个刷怪点都处在重新加载后的状态（普通刷怪点是满的，事件/定时刷怪点是空的，所以被打死、正在等刷新的 BOSS 会让地图保持加载，不会提前刷出来）。诊断页每张图显示不能卸载的原因，也可以手动「立即卸载」。副本还是上游原来的卸载方式。**② 已做**：每张图只存「能不能走」的位图（每格 1 位），`Cell` 对象在第一次用到时才创建（有东西放上去，或者被区域、安全区、传送点、任务区标记）；格子按 8×8 分块存放，空的块只占一个引用。只是找物体的扫描（视野、搜怪等）用 `PeekCell`，不会创建格子；随机选格改成在位图上抽样，每个可走格机会相同。**实测（官方数据，全量加载 248 张图）：内存 1518 MB → 632 MB（少 58%）**；机器人所在的图 88,250 个可走格只创建了 3,335 个格子对象。没有做「回收不再用的格子」（别的代码可能还拿着格子引用，回收不安全）；配合③卸载无人地图，长时间运行也不会一直涨。（原：待你决定）服务端地图内存（P1-22 后续）**：方案①（碰撞层）已做完，省的是磁盘和读取时间，**内存没变**：全量加载 248 张图仍约 1.5 GB，默认的懒加载（`LazyLoadMaps=True`）启动约 171 MB。要继续省内存，可选：②可走格不再每格建 `Cell` 对象，改成位图，只在格子上有东西（玩家、怪、物品、区域）时才建（改动大，涉及移动、寻路、刷怪、范围技能的所有查格子代码，收益最大）；③懒加载的地图长时间没人就卸载（改动小，要处理地图上的怪和掉落物、定时事件）；④只在后台显示每张图的加载状态和内存（最小改动）。**要做哪几个？**
11. **【请你实测】客户端自动更新游戏数据（P1-23）**：自动测试用的是协议机器人，真实客户端界面我这边跑不起来。试法：编译 Client，`Zircon.ini` 的 `[Network]` 里设 `UseNetworkConfig=True` 和服务端地址端口，客户端 `Data/System.db` 用一份旧的（比如官方原版），启动后登录框应先显示「正在更新游戏数据」，然后正常加载；`Data/ClientData.version` 会写上服务端的数据版本。进游戏后在后台改一个物品并保存，聊天框应出现「游戏数据已更新到 …，下次登录时生效」。**有问题告诉我现象即可。**
12. **【已决定 2026-12-23】方案①，另外加③做成开关（默认关）**：新行立即加到服务端，只对数据版本一致的客户端可见/可获得；另加客户端游戏中热加载新数据，配置开关默认关闭。**已做**：
   - ①：保存游戏数据时，新增的物品、怪物、NPC（及对话页、商品、按钮、条件、动作）、地图、地图区域、传送行直接加到运行中的游戏（`HotReload.LiveInsertTypes`）。新地图第一次用到时按文件名加载；新 NPC 在已加载的地图上生成；新传送点重新标记。客户端进游戏前发自己的数据版本（`C.ZZClientDataVersion`），服务端按保存顺序给每个版本编号（`ServerLibrary/Envir/ClientDataVisibility.cs`）；新增的物品、怪物、NPC、对话页、地图只对拿到这个版本的客户端可见：看不到新怪物、新 NPC、地上的新物品，新怪物也不会去打他；不能捡、不能获得新物品（后台「给物品」返回 `client_lacks_data`）；不能进入新地图，也打不开新对话页（都会提示「重新登录后才能」）。不报版本的旧客户端按开服时的数据处理。后台保存结果里会显示有多少行「暂不显示给旧客户端」。万一还有别的途径（交易、邮件、寄售等）把新物品发给旧客户端，客户端显示成「未知物品 #编号（重新登录后显示）」，不会出错。
   - ③：服务器配置新分区 `[ClientData] ClientDataHotReload`（默认关 = 下次登录才用新数据）。打开后，保存数据时在线客户端在游戏中下载新数据，把**新增的行**合并进正在用的数据（`LibraryCore/ClientDataMerge.cs`，同表同编号，引用指向已有对象，重算物品/怪物属性合计），然后把新版本报给服务端，新物品、怪物、NPC、地图马上能看到；已有行改动的数值仍然下次登录生效（不替换客户端正在用的对象，避免错乱）。
   - 删除行、城堡/守卫/矿区等开服时搭建的数据仍然需要重启。（原：待你决定）运行中新增物品、怪物、NPC、地图（P1-24 第 3 步剩下的部分）**：服务端可以直接把新行加到运行中的游戏，但在线玩家的客户端在游戏中不替换数据（P1-23 设计：下次登录才生效），如果这时把新物品发给他、或让他看到新怪物，客户端找不到这条数据，可能显示错乱甚至崩溃。可选：①（建议）新行立即加到服务端，但只对已经拿到新数据的客户端（登录时版本一致的）可见/可获得，其他在线玩家下次登录后才有；②新行等所有在线玩家都重新登录后再生效（简单，但可能等很久）；③客户端在游戏中也热加载新数据（改动大，风险高）；④维持现状：新增这几类需要重启。
13. **【已决定 2026-12-23】方案①：账号加「GM 级别」，按分支分级开放命令，主密码登录仍是最高级。****已做**：账号新字段 `GMLevel`（普通玩家/监督者/运营者/管理员/超级管理员，Users.db 老文件照常读，新字段默认普通玩家），后台账号页「身份」里可以设置，马上生效；`CommandLevels` 表按分支给每个命令定级别，没列出的都要管理员；主密码登录算超级管理员；进游戏提示身份；`@命令列表` 只列能用的。详见 `docs/GM_COMMANDS_zh.md`。`@身份`、`@修改配置`、`@修改密码` 三个命令（用户 2026-12-23「加命令」）**已加**：`@身份 账号 级别`（别名 `@管理`，需要管理员；级别可写 0–4、中文名或 true/false；只能改比自己低的账号、设成比自己低的级别，不能改自己，立即生效）；`@修改密码 账号 新密码`（监督者以上；自己或比自己低的账号，对方在线会被断开；聊天日志记成 `******`）；`@修改配置 名称 值`（需要管理员；和网页配置页同一套校验，保存到 Server.ini；密码、密钥、加密、网络、网页后台的设置只能在网页后台改）。（原：待你决定）GM 命令的权限分级和剩下的命令（P2-8）**：上游只有一级管理员（用角色名 + 主密码登录游戏），分支有五级（普通玩家、监督者、运营者、管理员、超级管理员），不同级别能用的命令不同。已移植的命令都只给管理员。要不要做分级？可选：①（建议）在账号上加一个「GM 级别」（后台账号页可设置），按分支的分级开放命令，主密码登录仍是最高级；②维持只有一级管理员。另外这几个先没做，需要你确认要不要：`@身份`（在游戏里给账号管理员权限）、`@修改配置`（分支不校验值）、`@修改密码`（后台已能改）。依赖分支专有系统的（怪物攻城、怪物倍率、屏蔽掉落、地图属性、大 BOSS 暴击等）需要先移植那些系统，列在 `docs/GM_COMMANDS_zh.md`。
14. **【已决定 2026-12-23】维持①上游排法（这一条没有给建议，用户说都按建议，保持现状）。**（原：待你决定）背包/仓库整理默认用哪种排法（P2-3）**：已做成配置 `ItemSortByDatabaseOrder`。①（现在的默认）上游：同类按名称排（中文名按服务器系统的排序规则，一般是拼音）；②分支：同类按数据库顺序排（一般是从低级到高级，例如小红药在大红药前），再按强化等级。两种都会合并没满的堆叠。**默认要不要改成分支的排法？**
15. **【已决定 2026-12-23】方案①：做，默认关闭。****已做**：配置 `WeaponRefineCap`（默认 0 = 不限制）和 `WeaponRefineCapRarityStep`（默认 3）：极品武器最高到 `WeaponRefineCap` 级，每低一档品质少 `WeaponRefineCapRarityStep` 级。服务端所有「武器是否满级」的判断（加武器经验、可精炼标记、满级才能做的提取/转移等 7 处）改用 `SEnvir.WeaponMaxLevel`；新数据包 `ZWeaponRefineLimit`（编号排在最后，老数据包编号不变）在进游戏时发给客户端，后台改配置后马上发给在线玩家；客户端用它算武器经验和显示等级/「Max」。**注意：上游武器最高只有 17 级**（`Globals.WeaponExperienceList` 只有 17 项），分支把它加到了 20 级；所以照分支设 20/3，这里实际是极品 17、高级 17、普通 14。要真正到 20 级需要扩展武器经验表（客户端服务端共用，要发新客户端），需要的话告诉我。（原：待你决定）按品质限制武器最高精炼等级（P2-7 剩下的部分）**：分支里普通品质的武器最高只能到 14 级、高级 17 级、极品 20 级（可配置），上游所有武器都能到最高级。要做的话服务端和客户端都要改（客户端要知道上限，才能正确显示等级和「Max」、预测升级），需要加一个新数据包（放在编号最后，不影响已有数据包）。可选：①（建议）做，默认关闭（=上游，所有品质都能到最高级），开了才按品质限制；②不做。
16. **【已决定 2026-12-23】方案①：启动器只负责更新。**（原：待你决定）新启动器要不要先登录（P2-6 → P3-1）**：分支的启动器在启动游戏前就用账号密码登录游戏服务器，显示角色列表，然后再开客户端；上游启动器只负责更新文件，账号在客户端里登录。可选：①（建议）新启动器只负责更新，和上游一样，登录留在客户端（简单，不用新的登录数据包）；②照分支做，启动器先登录（要加登录数据包，并把登录状态交给客户端）。
17. **【已决定 2026-12-23】方案①（命令行模式）+ ②（Web 后台也加上），窗口版保留。****① 已做**：补丁生成逻辑抽成跨平台的 `LibraryCore/PatchBuilder.cs`（和启动器读的格式完全一样：`PList.Bin` + 每个文件一个 `名字-用横线.gz`，名字一律用反斜杠，Linux 上生成的启动器也能用；只压缩新的和变了的文件，清单最后写、先写临时文件）。命令行：`ServerCore --build-patch <干净客户端目录> <输出目录>`（Windows/Linux/Mac/Docker 都能用，输出目录放到补丁网站上即可）；`PatchManager --build <客户端> <输出>`、`PatchManager --upload [<客户端>]`（用 PatchManager.ini 里的 FTP/SFTP 设置，不开窗口）。窗口版的上传流程搬到 `PatchUploader`，和 `--upload` 共用。**② 已做**：后台新页面「客户端补丁」：服务器配置新分区 `[Patch]`（`PatchClientFolder` 干净客户端目录、`PatchOutputFolder` 输出目录、`PatchServeHttp` 是否直接提供下载，默认关）；页面上可以把单个文件上传到干净客户端目录（同名替换，路径不能出目录）、列出和删除文件、在后台生成补丁（显示进度、上次结果和变化的文件）；开启 `PatchServeHttp` 后启动器的 Host 填 `http://后台地址/patch/` 就能更新，不用登录，只提供输出目录里的文件，不用重启。注意后台默认只监听本机，要给玩家用需要改监听地址或放在反向代理后面。（原：待你决定）补丁管理工具的最终形式（P3-3）**：已经去掉 DevExpress，现在是普通 Windows 窗口程序。可选：①（建议）再加命令行模式（`PatchManager --client <目录> --upload ...`），方便在 Linux/Mac 和自动化脚本里生成、上传补丁，窗口版保留；②做进 Web 后台（在后台页面上传、生成补丁清单，需要把客户端文件放到服务器上）；③维持现在的窗口程序。
18. **【已决定 2026-12-23】方案①：先服务端个人拾取过滤，再服务端挂机，其余按需。****拾取过滤已做**：设置存在角色上（`CharacterInfo.PickupSkipTypes/PickupSkipRarities/PickupSkipItems/AutoPickup`），可以按类型、品质、具体物品设「不捡」；服务端在按拾取键捡周围物品时检查（金币等货币和任务物品总是捡，点地上某一个物品照样能捡）；客户端只发设置（`C.ZPickupFilterSet`），服务端回 `S.ZPickupFilter`。自动拾取由服务器配置 `[Items] AllowAutoPickup` 控制（默认关 = 上游），开了以后玩家可以打开，服务器每半秒按过滤捡一个拾取范围内的物品；改开关时在线玩家马上收到。客户端在「过滤掉落」窗口加了「拾取设置」按钮，打开新窗口（中英文）。**服务端挂机已做**：服务器配置 `[Items] AllowAutoHunt`（默认关 = 上游）、`AutoHuntBlockedMaps`（不允许挂机的地图，文件名/地图名/编号）、`AutoHuntSearchRange`（找怪范围，默认 12 格）。玩家在「过滤掉落」窗口点「挂机」打开挂机窗口：选技能（只切换状态的技能如半月、烈火不能选，服务端也会拒绝）、范围（只在开始位置多少格内，0 = 不限）、生命低于多少停止（默认 30%）。服务器每一步：找最近的野怪（不打别人的宠物、卫兵），技能在射程内就放技能，相邻就普通攻击，否则走过去；没有怪就在范围内随便走走；不会走进安全区和地图出口。死亡、换地图、生命过低、地图禁止、服务器关掉开关、自己手动移动都会停止并告诉玩家原因。客户端只发开关和设置（`C.ZZAutoHuntSet`），服务端回 `S.ZZAutoHunt`；挂机时客户端把服务器的移动、攻击、施法照样播放出来。分支「辅助」窗口里其余小功能（喊话、天气、屏蔽白字、统计）按需再做。（原：待你决定）分支的「辅助」窗口要移植多少（P2-1 挂机、P2-2 拾取过滤）**：这两项都在分支客户端的 `BigPatchDialog.cs`（4685 行）里，同一个窗口还有：自动技能、自动练技能、自动喊话/自动回复、天气效果、屏蔽 NPC/怪物白字、挂机统计（每分钟经验/金币/赏金/杀怪）、便签、来消息提示音。分支的拾取过滤是**客户端自己决定捡哪些物品**，再用 `PickUpS` 把物品位置发给服务端；宠物拾取过滤用 `PktFilterItem` 发文本。上游只有「高亮物品名」（`FilterDropDialog`，10 个名字）和自动喝药（`AutoPotionDialog`）。可选：①（建议）分几步做：先做**服务端的个人拾取过滤**（按物品类型/品质/名字，存在角色上，服务端捡东西时检查，客户端只发设置，不让客户端指定捡哪个），再做挂机（服务端挂机，客户端只发开关和技能设置），其余小功能（喊话、天气、屏蔽白字、统计）按需挑；②整个窗口照分支移植（工作量最大，拾取逻辑留在客户端）；③不做。
19. **【已决定 2026-12-23】方案①：保留上游 HTTP 补丁 + CheckVersion。**（原：待你决定）客户端文件（程序、图片、地图）用哪种方式更新（P2-4）**：①（建议）保留上游的 HTTP 补丁（启动器下载 `PatchManager` 生成的清单和压缩文件，可放在任意网站/CDN 上，不占游戏服务器带宽和内存），版本校验用上游已有的 `CheckVersion`；②照分支，游戏服务器通过游戏连接下发文件（不用另外架网站，但服务器要把整个客户端读进内存，几 GB 的客户端会很吃内存，下载也占游戏带宽）；③两种都支持。
20. **【已决定 2026-12-24：不需要】网页后台要不要按 GM 级别分权限？**（你选了维持现状：只把 Admin 账号给信得过的人）（2026-12-24 审计代理提出）现在任何带 Admin 标记的账号登录网页后台都有全部权限（包括改主密码、加密、推送 System.db）；决定 13 的「GM 级别」只用在游戏内命令。可选：①维持现状（只把 Admin 账号给信得过的人）；②网页后台也按 GM 级别分：例如 1–2 级只能查看和管理玩家，3 级能改游戏数据，4 级（超级管理员）才能改服务器设置、加密和推送。**建议②**，但这是新功能、要你点头。
21. **【等你实测】几项只能在真游戏里看的效果**（审计代理列出，自动测试只测到了配置和纯计算）：P2-7/P2-10 的精炼成功率、宠物追击、便宜药水掉落、矿石纯度、武器重置冷却；P3-4 图片管理器的转换（只测到能打开窗口）；P1-20 Docker 只做过手工测试；P5-10 关闭运行中的副本。
22. **【已决定 2026-12-24：②，已做，见 P4-9 ③】全屏时画面比例**（P4-9 剩下的部分）全屏时游戏画面（例如 1280×1024，5:4）被拉满整个屏幕（你的屏 2984×1961，约 3:2），横向会拉宽约 22%，文字已经按倍数画清楚了，但形状仍被拉宽。可选：①按比例缩放、两侧留黑边，鼠标坐标跟着换算（要改每个渲染管线的输出和所有鼠标/输入框换算，只能截图验证）；②全屏时自动选一个和屏幕同比例的游戏分辨率（例如 1536×1008），界面本来就支持不同分辨率重新排版，不留黑边、不拉伸，改动小。**建议②**（必要时再加①作为选项）。
23. **【待你决定】Windows 防火墙放行 TCP 7100（补丁下载端口）**（2026-12-25）：服务端已在 0.0.0.0:7100 只提供补丁下载（后台页面和 API 都是 404），本机和本机局域网地址都测通了，但没有防火墙规则时 Mac 上的启动器连不进来。建议放行（和 7000 一样，只放行这一个端口）。
24. **【等你实测】Mac 上的启动器**（2026-12-25）：你反馈 Launcher 打不开，最可能是没签名（Windows 上打的 Mac 程序没有签名，Apple 芯片的 Mac 不运行）。新包里有 `FirstRun.command`，解压后双击一次：去掉下载隔离、给 Zircon.app 和 Launcher.app 做本机签名，然后打开启动器；启动器以后每次更新完会自己重新签名 Zircon.app。还打不开的话，看客户端目录 `Logs/Launcher-日期.log`（新加的启动器日志）。
25. **【已解决 2026-12-25】分支的客户端素材和地图文件**（2026-12-25，P2-14、P2-15）：分支新增的 77 个怪物外形要分支客户端的图库（`Mon-61`～`Mon-68` 等，我们的官方素材里没有；`Mon-38`～`Mon-42` 同名但内容可能不同），转换后的分支库里有 42 张地图我们没有地图文件。请告诉我分支客户端的 `Data` 文件夹和 `Map` 文件夹在哪里。没有它们，转换后的库也能运行，只是这些怪物显示不出来、这些地图进不去。（2026-12-25 查过：本机 `D:\code\mir3fenli` 只有分支源代码，C、D 盘都没有这些图库；分支 README 说素材约 3GB，只放在百度网盘和 QQ 群文件，链接见 `zircon-legend-client/README.md` 第 78 行。下载需要登录网盘，由你下载解压后告诉我目录）。**进展（2026-12-25）**：已用你电脑上的百度网盘客户端下载，存在 `D:\code\mir3fenli\开源项目\`。服务器包已解压到 `D:\code\ZirconTestData\fork-server`，补上了 38 张地图（2022 库还缺 `0_1`、`Shengdan`、`TrainField_01`，2025 库不缺）；客户端包也已解压到 `D:\code\ZirconTestData\fork-client`（7.7GB），怪物外形和地图已接入（见 P2-14），补充包在 `D:\code\ZirconTestData\fork-patch`。
26. **【已决定 2026-12-25：都先关，需要时在网页「服务器设置」里手动开】P2-17/P2-18 里改变玩法的分支功能默认关闭**（2026-12-25，按 2026-12-22「开关默认关」做的）：大 BOSS 暴击率默认 1%（原版，分支是 5%）、怪物用自己的暴击属性默认关（分支是开，转换来的分支库建议打开）、施法速度按等级加和宠物血量按转生加默认关、火系技能施法更快默认关、玩家输错密码封号时间递增默认关、NPC 卖二手货默认关、挂机时长卡默认关（和决定 18「挂机不限时」相反）。封号的账号移出排行榜不改变玩法，默认开。要和分支一样的话，在网页「服务器设置」里改即可。
27. **【已决定并完成 2026-12-25：按建议，官方优先、官方没有的用分支的（备用图库）】分支物品图标、小地图、怪物法术特效的图**（2026-12-25，P2-14 剩余）：分支在 7 个和官方同名的图库里多出一些图（物品 `Equip` 112 张、地上物品 `Ground` 48、小地图 `MiniMap` 39、界面 `GameInter` 17、`CBIcons` 11、怪物法术特效 `MonMagicEx26` 1182，另有少量同一位置的图两边不同）。分支的物品、地图如果用到这些编号，在我们的客户端里会显示空白或官方的图。**建议**：客户端读图时，官方图库里没有的编号再去 `Data\Fork\` 里同名的分支图库找（官方有的仍用官方的，不影响官方内容），补充包里带上这 7 个分支图库（约 1GB）。另一个做法是用图库编辑器把分支多出的图合并进官方图库，但每次官方更新素材都要重新合并。
28. **【已决定并完成 2026-12-25：先借用月河红爬虾；同日按你的要求改为自己画（`Tools/PangolinArt`，见 `docs/FORK_ASSETS_zh.md` 第 7 节）】月河穿山甲的外形**（2026-12-25，P2-14）：分支的「月河穿山甲」（`Yuehe06`，2022 库 #397、2025 库 #460，都刷在月河村，有掉落）用 `Mon-31` 第 6 个形状，但分支和官方的 `Mon-31` 都只有 0–5 号形状，分支里它就是隐形的。分支没用过的 6 个图库（`Mon-62`、`Mon-64`～`68`，约 60 个怪物）里没有穿山甲，网上也没找到。**建议**：先借用同一图库里外形相近的「月河红爬虾」（`Mon-31` 第 5 个形状），以后找到图再换；也可以保持隐形（和分支一样）。

---

## 进度日志

| 日期 | 任务 | 做了什么 | 测试结果 |
|---|---|---|---|
| 2026-12-22 | P0-1、P0-2 | 新建 `headless-web-admin` 分支；盘点上游和分支的差异，写出本路线图 | T-BUILD：0 错误 / 55 警告；T-ITEM：通过 6735 项；T-LOOT：正常 |
| 2026-12-22 | P1-1 | 新增 `MainThreadDispatcher` 并接入 `SEnvir.EnvirLoop`（改动 3 行）；新增 `Tests/DispatcherChecks` | T-DISP：通过 14 项；T-BUILD：0 错误 / 55 警告；T-ITEM：通过 6735 项；T-LOOT：正常；**T-SRV 未执行**：缺测试数据（P0-3） |
| 2026-12-22 | P0-3 | 在网上查找数据来源（上游不公开数据）；新增 `Tools/SeedTestDatabase` 生成最小测试库 | 空库启动会因为找不到 Gold 货币而崩溃（已确认）；生成测试库后 T-SRV 通过，日志出现 `Network Started. Listen: 127.0.0.1:7000` |
| 2026-12-22 | P0-4（分析） | 新增 `Tools/InspectDatabase`：只读，逐类型逐字段对比文件头和当前代码，并在副本上做一次完整加载。检查了你提供的 System.db 和 Users.db | 能加载；缺 Gold 货币，服务器无法启动；发现 MirDB 在字段类型变宽时会静默丢值；判定为中文分支格式的库 |
| 2026-12-22 | P0-5 | 在 LOMCN 找到官方数据（需要登录）；下载官方 Database 20251014 并解压，Client.7z 正在下载；分支库挪到 `ZirconTestData\fork-db-2022\` | InspectDatabase：兼容；T-SRV（官方库、无地图）：启动成功 |
| 2026-12-22 | P0-5 | 下载并解压 Client.7z（含地图）；安装 7-Zip；写好测试用的 Server.ini | 校验通过；T-SRV（官方库加地图）：地图相关错误从约 1900 行降到 0；全量加载地图无报错 |
| 2026-12-22 | P1-2 | ServerCore 托管 Kestrel Web 后台，提供 `/api/health`；新增 `[WebAdmin]` 配置；修复 Ctrl+C 不存档和输入关闭时空转两个问题；新增 `exit` 命令；新增 `Tests/WebAdminChecks`（T-WEB） | T-WEB：通过 13 项；T-DISP：通过 14 项；T-BUILD：0 错误 / 55 警告；T-ITEM：通过 6735 项；T-LOOT：正常；T-SRV（官方库加地图）：health 返回 running，局域网地址不可达，exit 后退出码 0 |
| 2026-12-22 | P1-3 | 后台登录认证：账号和主密码两种登录方式、服务端会话令牌、失败锁定、主密码为默认值时禁止登录；测试库生成器支持创建账号 | T-WEB：通过 40 项；T-DISP：通过 14 项；T-BUILD：0 错误 / 55 警告；T-ITEM：通过 6735 项；T-LOOT：正常 |
| 2026-12-22 | P1-4 | Web 前端框架：登录页、后台外壳、仪表盘、中英文切换、令牌自动刷新；严格 CSP 和安全头；SeedTestDatabase 新增 `--admin` 参数 | T-WEB：通过 57 项；T-DISP：通过 14 项；T-BUILD：0 错误 / 55 警告；T-ITEM：通过 6735 项；T-LOOT：正常；Chrome 人工走查通过 |
| 2026-12-22 | P1-6 | 仪表盘指标和服务器控制（启动、停止、立即存档、GC）；ServerControl 把停止游戏世界和关闭进程分开；支持 SIGTERM 正常关闭 | T-WEB：通过 77 项；T-DISP：通过 14 项；T-BUILD：0 错误 / 55 警告；T-ITEM：通过 6735 项；T-LOOT：正常；用官方数据在 Chrome 中人工测试通过 |
| 2026-12-22 | P1-7 | 系统日志和聊天日志：LogBuffer 环形缓冲区、轮询接口、日志页面；前端拆成 ui.js 加 pages/；修复控制台模式不写 Logs.txt、Linux 日志路径、停服时丢日志 | T-WEB：通过 87 项；T-DISP：通过 23 项；T-BUILD：0 错误 / 55 警告；T-ITEM：通过 6735 项；T-LOOT：正常；用官方数据在 Chrome 中人工测试通过 |
| 2026-12-22 | P1-8 | 账号管理：查询、筛选、详情、封号/禁言、身份、重置密码、踢下线；新增 GameThread 帮助类；修复种子工具的时区问题；新增 P1-22 地图资源优化待办 | T-WEB：通过 120 项（包含持久化验证）；T-DISP：通过 23 项；T-BUILD：0 错误 / 55 警告；T-ITEM：通过 6735 项；T-LOOT：正常；Chrome 人工测试通过 |
| 2026-12-22 | P1-9 | 角色管理：搜索、装备/背包/仓库/技能、改等级、软删除和恢复（检查名字和数量上限）、踢下线；种子工具支持创建角色 | T-WEB：通过 138 项；T-DISP：通过 23 项；T-BUILD：0 错误 / 55 警告；T-ITEM：通过 6735 项；T-LOOT：正常；Chrome 人工测试通过 |
| 2026-12-22 | P1-10 | 在线玩家：列表、传送（死亡时回城复活）、发物品和货币、私信、全服公告、地图和物品自动补全；协议级测试机器人 GameBot 和 Run C（官方数据）；`--bot` 人工测试模式；修复地图文件名是数字时的匹配错误；记录中文角色名问题和客户端 System.db 问题 | T-WEB：通过 186 项（Run C 48 项）；T-DISP：通过 23 项；T-BUILD：0 错误 / 55 警告；T-ITEM：通过 6735 项；T-LOOT：正常；Chrome 人工测试和回城复活脚本验证通过 |
| 2026-12-22 | P1-11 | 服务器配置：全部 126 个字段按分区编辑；整批校验、在游戏线程上生效、立即写入 ini；标出需要重启的项；密钥不回显；修改主密码后其他主密码会话失效 | T-WEB：通过 216 项；T-DISP：通过 23 项；T-BUILD：0 错误 / 55 警告；T-ITEM：通过 6735 项；T-LOOT：正常；Chrome 人工测试通过 |
| 2026-12-22 | P1-12 | 用户数据：邮件、掉落进度、攻城统计、元宝充值、商城销售的只读列表和详情；账号页支持用地址直接打开详情；种子工具生成这些记录 | T-WEB：通过 231 项；T-DISP：通过 23 项；T-BUILD：0 错误 / 55 警告；T-ITEM：通过 6735 项；T-LOOT：正常；Chrome 人工测试通过 |
| 2026-12-22 | P1-13 | 数据库加密：开启、关闭、换密钥（停服、备份、全部重写、校验、失败恢复）；修复原来的窗口漏加密 System.db、错误密钥读出乱码、文件锁泄漏、MirDB 路径拼接、启动失败导致进程崩溃；新增 T-ENC；按用户要求记录用户数据只读的待决事项 | T-ENC：通过 21 项；T-WEB：通过 248 项；T-DISP：通过 23 项；T-BUILD：0 错误 / 55 警告；T-ITEM：通过 6735 项；T-LOOT：正常；Chrome 人工测试通过 |
| 2026-12-22 | P1-14 | 通用游戏数据编辑器：独立 System 会话、字段元数据、搜索排序筛选、修改/新增/批量/删除/插入（同步改玩家数据引用）/保存/放弃，删除引用检查和下属数据确认；前端通用表格页；记录新需求 P1-23（客户端数据更新推送）、P1-24（免重启生效） | T-WEB：通过 287 项（新增 39 项编辑器检查，48 项 Run C）；T-ENC：通过 21 项；T-DISP：通过 23 项；T-BUILD：0 错误 / 55 警告；T-ITEM：通过 6735 项；T-LOOT：正常；Chrome 人工测试通过（编辑、报错提示、运行中删除被拒、保存后重启仍在、下属数据跳转） |
| 2026-12-22 | P1-15 | 六个游戏数据菜单接入通用编辑器（按组列表）；NPC 脚本变量加到用户数据（只读）；新增检查：所有表都有菜单 | T-WEB：通过 290 项（48 项 Run C）；T-ENC：21；T-DISP：23；T-BUILD：0 错误 / 55 警告；T-ITEM：6735；T-LOOT：正常；Chrome 人工测试通过（物品、怪物页，NPC 脚本变量页） |
| 2026-12-22 | P1-16 | JSON 导出（整表/选中行）和导入（按标识更新或新增，失败整体回滚）；修复转换器静态缓存记住旧会话的问题 | T-WEB：通过 299 项（新增 9 项往返检查：导出→导入→再导出完全一致）；T-ENC：21；T-DISP：23；T-BUILD：0 错误 / 55 警告；T-ITEM：6735；T-LOOT：正常；Chrome 人工测试通过（错误文件提示、正确文件导入） |
| 2026-12-22 | P1-17 | 诊断页：数据包统计（开关/清零/排序）、用户数据孤儿行扫描和清理；OrphanDiagnostic 移入 ServerLibrary；记录用户对风险 #8、P1-22/23/24 的决定，新增 P1-25 | T-WEB：通过 308 项（50 项 Run C）；T-ENC：21；T-DISP：23；T-BUILD：0 错误 / 55 警告；T-ITEM：6735；T-LOOT：正常；Chrome 人工测试通过 |
| 2026-12-22 | P1-19 | System.db 分发：复制到客户端、推送到远程服务器；接收端拒绝弱/默认 SyncKey，定长比较 | T-WEB：通过 318 项（50 项 Run C，新增 10 项含端到端推送）；T-ENC：21；T-DISP：23；T-BUILD：0 错误；T-ITEM：6735；T-LOOT：正常；Chrome 人工测试通过（错误提示） |
| 2026-12-22 | P1-20 | Docker 多阶段镜像、compose、入口脚本、部署文档；服务端路径改为跨平台写法（PathUtil.Native） | Docker Desktop 实测：官方数据启动、Web 后台、配置写回、机器人进游戏、SIGTERM 存档、重启后数据保留；Windows：T-WEB 318、T-ENC 21、T-DISP 23、T-BUILD 0 错误、T-ITEM 6735、T-LOOT 正常 |
| 2026-12-22 | P1-18 | 地图查看：可走格子图 + 区域重画（不需要美术资源）；MapGrid 供游戏和后台共用 | T-WEB：338（70 项 Run C，新增 20 项逐格对照官方地图）；T-ENC 21；T-DISP 23；T-BUILD 0 错误；T-ITEM 6735；T-LOOT 正常；Chrome 人工测试通过 |
| 2026-12-22 | P1-22 ① | 服务端碰撞层文件 .cmap 和 `--extract-maps` 提取命令；服务端可不带客户端地图运行；内存优化（②③④）记入待你决定 | T-MAP：13 项（248 张官方图逐格一致）；T-WEB：340（72 项 Run C，改为只用碰撞层启动）；T-ENC 21；T-DISP 23；T-BUILD 0 错误；T-ITEM 6735；T-LOOT 正常；Docker 内提取实测；全量加载对比：文件 323 MB→2.75 MB，启动 2 秒→1 秒，内存 1.52→1.50 GB |
| 2026-12-22 | P1-25 | 用户数据记录可改可删；物品编辑器（字段 + 附加属性增删改），在线玩家实时同步到客户端并重算属性，无法同步的字段要求下线 | T-WEB：368（89 项 Run C，新增 28 项含机器人收包和穿装备后角色属性变化）；T-MAP 13；T-ENC 21；T-DISP 23；T-BUILD 0 错误；T-ITEM 6735；T-LOOT 正常；Chrome 人工测试通过 |
| 2026-12-22 | P1-24 第 1 步 | 保存游戏数据时直接应用到运行中的游戏（字段值、服务端专用新行、派生数据重建、在线玩家属性重算），不能应用的列出原因 | T-WEB：376（93 项 Run C，新增 8 项含机器人收到属性更新）；T-MAP 13；T-ENC 21；T-DISP 23；T-BUILD 0 错误；T-ITEM 6735；T-LOOT 正常 |
| 2026-12-22 | P1-24 第 2 步 | 热更新支持新增刷怪点、刷怪点换区域、只被刷怪/传送终点使用的区域重画；被其他功能使用的区域列为需重启；新增运行中地图对象接口 | T-WEB：381（98 项 Run C，新增 5 项：重画区域 + 新刷怪点 20 秒内刷出 4 只怪且都在新区域内）；T-MAP 13；T-ENC 21；T-DISP 23；T-BUILD 0 错误；T-ITEM 6735；T-LOOT 正常 |
| 2026-12-23 | P1-23 第 1 步 | 精简客户端数据包（去掉客户端用不到的表、掉落几率和刷怪设置）、带版本的数据清单、公开 HTTP 下载（ETag）和管理接口 | T-CDATA：17（新增）；T-WEB：387（98 项 Run C，新增 6 项）；T-MAP 13；T-ENC 21；T-DISP 23；T-BUILD 0 错误；T-ITEM 6735；T-LOOT 正常 |
| 2026-12-23 | P1-23 第 2 步 | System.db 按表拆分/增量包（内容哈希校验）、游戏连接 3 个新包、HTTP 增量接口、保存后通知在线客户端、客户端登录前自动更新和游戏中后台更新 | T-CDATA：23；T-WEB：394（105 项 Run C，新增 7 项：机器人整包和增量更新、保存通知、HTTP 增量、409）；Client 编译 0 错误；T-MAP 13；T-ENC 21；T-DISP 23；T-BUILD 0 错误；T-ITEM 6735；T-LOOT 正常；真实客户端界面待用户实测 |
| 2026-12-23 | P1-23 修正 | 3 个客户端数据包改名为 Z 开头、移到 Client/ServerPackets，排在所有老包之后，老包编号不变；路线图写明包编号按名字排序 | T-CDATA：24（新增包编号检查）；T-WEB：394；Client 编译 0 错误；T-MAP 13；T-ENC 21；T-DISP 23；T-BUILD 0 错误；T-ITEM 6735；T-LOOT 正常 |
| 2026-12-23 | P0-6 | 修复上游 MirDB bug：字段类型变化后读库按属性的新类型转换（原来按文件里的旧类型转换，除基本变宽外都静默变成 0）；更正 P0-4 分析 | T-MIRDB：10（新增；旧代码 3 项失败）；T-CDATA 24；T-WEB 394；Client 编译 0 错误；T-MAP 13；T-ENC 21；T-DISP 23；T-BUILD 0 错误；T-ITEM 6735；T-LOOT 正常 |
| 2026-12-23 | P2-9 | 移植 Webhook 通知：定时在线人数、高/低阈值穿越（只发一次）、后台登录成功/失败（含失败原因，只发给 webhook）；默认关闭；后台配置立即生效；5 秒超时不重试；仪表盘接口显示发送/失败次数；新增 docs/WEBHOOK_zh.md | T-WEB：410（新增 16 项，本机接收端；105 项 Run C）；T-CDATA 24；T-MIRDB 10；Client 编译 0 错误；T-MAP 13；T-ENC 21；T-DISP 23；T-BUILD 0 错误；T-ITEM 6735；T-LOOT 正常 |
| 2026-12-23 | P1-24 第 3 步（一部分） | NPC、传送起点/终点、任务区域改了直接生效（重新标记已加载地图的格子、重生 NPC 并通知附近玩家、关闭正在进行的对话）；新增格子查看接口；新增物品/怪物等列入「待你决定」第 12 条 | T-WEB：423（新增 13 项，118 项 Run C，机器人实际走上改过的传送点并到达新终点）；T-CDATA 24；T-MIRDB 10；Client 编译 0 错误；T-MAP 13；T-ENC 21；T-DISP 23；T-BUILD 0 错误；T-ITEM 6735；T-LOOT 正常 |
| 2026-12-23 | P1-24 第 3 步（安全区） | 安全区改了直接生效：重新标记格子和边框，进出安全区的在线玩家收到通知；安全区表新增行也直接生效 | T-WEB：429（新增 6 项，124 项 Run C）；T-CDATA 24；T-MIRDB 10；Client 编译 0 错误；T-MAP 13；T-ENC 21；T-DISP 23；T-BUILD 0 错误；T-ITEM 6735；T-LOOT 正常 |
| 2026-12-23 | P2-8 第 1 步 | GM 命令别名（分支英文名 + 中文名）和 11 个分支管理员命令；权限分级等列入「待你决定」第 13 条；新增 docs/GM_COMMANDS_zh.md | T-WEB：450（新增 21 项，145 项 Run C）；T-CDATA 24；T-MIRDB 10；T-MAP 13；T-ENC 21；T-DISP 23；T-BUILD 0 错误；T-ITEM 6735；T-LOOT 正常 |
| 2026-12-23 | P2-10 第 1 批 | 分支配置项：ConnectionLimit、PetChaseRange、MinCommonPotionDropPrice、WeaponResetCoolDown、MineOrePurityMin/Max（默认等于上游行为，配置页可改，立即生效）；其余配置项逐项列出所依赖的任务 | T-WEB：455（新增 5 项，146 项 Run C）；T-CDATA 24；T-MIRDB 10；T-MAP 13；T-ENC 21；T-DISP 23；T-BUILD 0 错误；T-ITEM 6735；T-LOOT 正常 |
| 2026-12-23 | P2-3 | 背包/仓库整理：核对上游和分支的排法；新增配置 `ItemSortByDatabaseOrder`（默认上游排法，开了用分支排法，都合并堆叠）；默认用哪种列入「待你决定」第 14 条 | T-WEB：457（新增 2 项，148 项 Run C）；其余测试和 P2-10 同一轮代码之后未改动的部分照旧（T-BUILD 0 错误） |
| 2026-12-23 | P2-5 | 赏金/元宝：核对获取规则，和上游一样不用改；补上分支的 3 个 GM 命令 `@REMOVEGAMEGOLD`/`@REFUNDGAMEGOLD`/`@REFUNDHUNTGOLD`（中文名 `@撤销充值`/`@退还元宝`/`@退还赏金`） | T-WEB：460（新增 3 项，151 项 Run C）；T-BUILD 0 错误 |
| 2026-12-23 | P2-7（一部分） | 武器精炼：核对分支的 4 处改动；精炼几率、重置是否保留属性、重置等待时间做成配置（默认等于上游）；按品质限制最高等级要改客户端，列入「待你决定」第 15 条 | T-WEB：463（新增 3 项）；T-BUILD 0 错误 |
| 2026-12-23 | P2-6 | 查清 `LoginSimple`（分支启动器的登录）和 `AccountExpand`（没用上的代码）；不移植，启动器要不要先登录列入「待你决定」第 16 条 | 只改文档，无代码改动 |
| 2026-12-23 | P3-2 | Patcher 去掉 DevExpress，改成普通 WinForms 窗口，流程不变 | Patcher 编译 0 错误 0 警告；实测替换并启动新文件 |
| 2026-12-23 | P3-4 | ImageManager 去掉 DevExpress，改用普通 WinForms 控件 | 编译 0 错误 0 警告；启动冒烟测试窗口正常 |
| 2026-12-23 | P3-3 第 1 步 | PatchManager 去掉 DevExpress，改用普通 WinForms 控件；最终形式列入「待你决定」第 17 条 | 编译 0 错误 0 警告；启动冒烟测试窗口正常 |
| 2026-12-23 | 待你决定第 7 条 | 查清分支的角色名规则（允许汉字、长度 2～8），写入选项 | 只改文档 |
| 2026-12-23 | P2-1/P2-2 调查 | 分支挂机和拾取过滤都在客户端 BigPatchDialog（4685 行）里；移植范围列入「待你决定」第 18 条 | 只改文档 |
| 2026-12-23 | P2-4 调查 | 版本强制校验上游已有；System.db 下发已由 P1-23 取代；客户端文件的更新方式列入「待你决定」第 19 条 | 只改文档 |
| 2026-12-23 | P2-10 第 2 批 | `RankingTopLimit`（排行榜只给玩家看前 N 名，搜索也受限，管理员不受限）、`UserBackupIntervalMinutes`（Users.db 备份间隔，默认 60 = 上游） | T-WEB：466（新增 3 项，152 项 Run C：玩家机器人限制前 1 名后只看到第 1 名）；T-BUILD 0 错误 |
| 2026-12-23 | P2-10 第 3 批 | `ItemSummonedMonsterLifetime`：道具（口哨）召唤的 BOSS 到时消失；新增 `MonsterObject.LifeLimit` | T-WEB：468（新增 2 项，153 项 Run C：管理员机器人在 0_000 用 WhiteWhistle 召唤 BOSS，3 秒后 BOSS 被移除）；T-BUILD 0 错误 |
| 2026-12-23 | P2-10 第 3 批（测试修正） | 上一次提交时召唤测试把管理员机器人留在没有怪物的 0_000，后面的 `@找怪物`/`@清理怪物` 两项失败；改成测试完把机器人移回原来的地图 | T-WEB：468 全部通过（153 项 Run C） |
| 2026-12-23 | P2-10 第 4 批 | 掉落过滤：`DropMinArmourLevel`、`DropMinWeaponLevel`、`DropCommonPlainItems`（默认等于上游）；分支另外两处写死的掉落改动列明未移植 | T-WEB：471（新增 3 项）；T-ITEM 6735；T-LOOT 正常；T-BUILD 0 错误；掉落是随机的，游戏内效果没有自动测试 |
| 2026-12-23 | P2-10 第 5 批 | `WelcomeMessagesFile`：欢迎语文件，改文件不用重启 | T-WEB：472（新增 1 项，154 项 Run C：玩家机器人进游戏收到文件里的两行，空行跳过）；T-BUILD 0 错误 |
| 2026-12-23 | 决定 | 用户决定「待你决定」7、10、12～19（见各条【已决定 2026-12-23】）；13 里三个命令待确认，11 待用户实测 | 只改文档 |
| 2026-12-23 | 决定 7 | 角色名支持中文：英文数字 3～15，含汉字 2～8；客户端提示文字 | T-WEB：485（新增 13 项：机器人用 8 个名字建角色，合法的建好再删掉，不合法的回 BadCharacterName）；T-BUILD 0 错误；Client 编译 0 错误 |
| 2026-12-23 | 决定 10 ③④ | 诊断页地图加载和内存；无人地图自动卸载（`UnloadIdleMapsMinutes`，默认关）和手动卸载 | T-WEB：496（新增 11 项：244 张图里 5 张已加载、机器人所在图显示 1 个玩家、未加载的图不占内存；有玩家的图不能卸载；机器人离开的 4 号图卸载后重新加载，NPC 11 个、怪物 1009 只和卸载前一样）；T-BUILD 0 错误 |
| 2026-12-23 | 决定 10 ② | 地图格子改成位图 + 用到才创建的格子对象（8×8 分块） | 全量加载内存 1518 MB → 632 MB；T-MAP：14（新增：248 张图逐格对比新旧加载方式，格子位置、可走性、随机选格都一致）；T-WEB：497（新增 1 项）；T-ITEM 6735；T-DISP 23；T-LOOT 正常；T-BUILD 0 错误 |
| 2026-12-23 | 决定 15 | 按品质限制武器最高等级（默认关）：服务端判断、新数据包、客户端显示 | T-WEB：502（新增 5 项：默认值、拒绝负数、进游戏收到上限、按品质计算、改配置后在线玩家马上收到）；T-CDATA：24（新数据包编号在最后）；T-BUILD 0 错误；Client 编译 0 错误 |
| 2026-12-23 | 决定 13 | GM 级别：账号字段、后台设置、命令按级别开放、进游戏提示、命令列表按级别 | T-WEB：509（新增 7 项：后台设监督者、拒绝不存在的级别、监督者能用 @在线统计 不能用 @MAKE/@清理怪物、命令列表只列能用的、运营者能用 @清理怪物、改回普通玩家后没有管理员命令）；T-MIRDB 10；T-ENC 21；T-BUILD 0 错误 |
| 2026-12-23 | 决定 17 ① | 跨平台补丁生成器、`ServerCore --build-patch`、`PatchManager --build/--upload` | T-PATCH：10（新增）；PatchManager：`--build` 生成正确、无效参数显示用法、窗口照常打开（`--upload` 会连默认的外部 FTP，没有实测）；T-BUILD 0 错误 |
| 2026-12-23 | 决定 17 ② | 后台「客户端补丁」页：上传/删除客户端文件、后台生成补丁、可选直接提供补丁下载 | T-WEB：522（新增 13 项：需要登录、没设目录拒绝生成、上传到子目录、拒绝出目录的路径、列出文件、后台生成 2 个文件、关闭时不提供下载、开启后不登录也能下 PList.Bin 和 .gz 并解压一致、只提供补丁文件、删除文件、再生成只去掉删除的文件、页面已加载；配置分区数改为 13）；页面脚本语法检查通过；T-BUILD 0 错误 |
| 2026-12-23 | 决定 18 ①（P2-2） | 服务端个人拾取过滤（类型/品质/物品）+ 可选自动拾取（服务器开关默认关）；客户端拾取设置窗口 | T-WEB：531（新增 9 项，机器人：进游戏收到空过滤、保存后服务端回的内容对（未知物品去掉）、按拾取键不捡过滤的物品、点那个物品照样捡、服务器不开自动拾取时不捡、开关改了马上通知、自动拾取跳过过滤类型、清空过滤后自动捡起）；T-CDATA 24（新包在最后）；T-ITEM 6735；T-MIRDB 10；Client 编译 0 错误 |
| 2026-12-23 | 决定 18（P2-1） | 服务端挂机：找怪、走过去、攻击或放技能、范围挂机、低血停止；服务器开关默认关、禁挂机地图；客户端挂机窗口和动作播放 | T-WEB：539（新增 8 项，机器人在官方有怪地图上：进游戏收到状态、服务器不开时拒绝、开关改了马上通知、禁挂机地图拒绝、开始挂机（只切换状态的技能不保存）、服务器走到怪旁边并攻击、手动移动停止、服务器关开关停止）；T-CDATA 24；T-MIRDB 10；Client 编译 0 错误 |
| 2026-12-23 | 决定 12（P1-24 第 3 步其余） | 运行中新增物品/怪物/NPC/地图直接生效，只对数据版本一致的客户端可见/可获得；客户端游戏中载入新增行（开关默认关）；未知物品占位 | T-WEB：546（新增 8 项：保存后新物品新地图进游戏并暂不显示给旧客户端、旧客户端不能获得新物品、不能进新地图并收到提示、报新版本后能获得、能进新地图（第一次用到时加载）、通知默认不带热加载、开关打开后带热加载；Run A 原来「新物品新怪物要重启」改为直接加入；挂机测试等移动的时间放宽，避免怪物自己走过来时误报）；T-CDATA 29（新增 5 项：未知物品占位、合并新增行带编号和数值、子行和属性合计、已有行不变、合并后占位去掉且再合并为 0）；T-ITEM 6735；T-MIRDB 10；T-MAP 14；Client 编译 0 错误 |
| 2026-12-23 | 决定 13 剩下的命令 | `@身份`/`@管理`、`@修改密码`、`@修改配置`；配置页的校验和应用抽成公用（`ConfigEndpoints.ChangeFromGame`，游戏里通过 `CommandHooks.ConfigEditor` 调用）；聊天日志隐藏密码 | T-WEB：563（新增 17 项：设级别、数字/true 写法、不能给自己的级别、不能改自己、未知级别、别名；密码规则、改别人密码后能用新密码登录、聊天日志不含密码；改配置并写进 Server.ini、负数被拒、类型不对被拒、敏感和网页后台设置被拒、未知配置；运营者不能改同级的密码、@身份需要管理员、能改自己的密码不掉线）；服务端 sln 编译 0 错误 |
| 2026-12-23 | 和旧服务端逐项对照后补缺 | 地图画面底图（服务端解码 .Zl，`WebAdminClientPath`）；内容编辑器引用选择框「隐藏已被其他行用作这一项的」（`lookup?unusedBy=表.字段`，传送表的起点/终点区域，对应旧窗口 Hide Used Sources/Destinations）；仪表盘加「本轮处理的对象」（旧状态栏 Process Count） | T-WEB：575（新增 12 项：未设客户端文件夹时说明原因、设置后可画、PNG 尺寸和 3:2、地表 98% 有画面、物体层不同、大图限制、需要登录、地砖像素和独立解码的 DXT1 颜色一致、页面有底图选项；unusedBy 去掉已用区域、错误字段 400；编辑器和仪表盘有对应代码）；服务端 sln 0 错误 |
| 2026-12-23 | P3-5、P1-21 | 插件改成无界面接口（网页「插件」页、编辑器行操作、命令行 PluginStandalone、示例插件）；删除旧 DevExpress `Server` 项目，文档改指向网页后台 | T-PLUGIN：15（新增：只找 Plugin.*.dll、加载和初始化、坏文件报告、参数按类型检查和默认值、必填、失败和崩溃变成消息、插件文件夹；命令行 list、全局操作读官方数据、不加 --save 不写、加 --save 写入、缺行/错行 2、失败 1、未知插件命令目录 2）；T-WEB：588（新增 13 项插件：加载 5 个操作、行操作带表名、带参数执行、默认值、类型错误 400、读编辑器数据、失败和崩溃 422、行操作要表和行、必填、改行后编辑器未保存、未知 404、要登录、页面已加载；挂机测试被传送到安全区时重新传送，修正不稳定）；T-CDATA 29、T-ITEM 6735、T-MIRDB 10、T-MAP 14、T-PATCH 10；sln 0 错误 |
| 2026-12-23 | P3-1、P3-6 | Avalonia 跨平台启动器（只更新，HTTP 补丁），更新逻辑 `LibraryCore/PatchUpdater.cs`，删除 `Patcher`；清掉 DevExpress 残留 | T-PATCH：30（新增 20 项：空目录下载全部文件、进度按压缩字节、Version.bin 和临时文件、清单不走缓存、已是最新只下清单、删掉的文件重下、手改的文件修复才重下、新补丁只下变化的、损坏的下载不替换并下次重试、修复全部重算、正在使用的文件改名替换并下次清理、跳出目录的路径拒绝、站点没有清单报错；`Launcher --update` 走本机 HTTP 下载、`--repair`、没有清单退出 1、`--host` 只收 http/https、参数错误退出 2）；人工：窗口用 `--folder` 和本机空端口打开，中文界面、错误显示正常（截图核对）；sln 0 错误；T-PLUGIN 15、T-CDATA 29、T-MIRDB 10、T-MAP 14。注意：第一次跑测试时启动器没读到测试目录的 Launcher.ini，用默认的上游补丁站开始下载，已中止并删除下载的文件；现在 `--folder` 会读该目录的 Launcher.ini，测试都带 `--host`，并且 2 分钟超时就结束进程 |
| 2026-12-23 | P4-8（部分）、整理 | 启动器支持 Mac/Linux：各系统的补丁站、app 包外的客户端目录、新程序文件的可执行权限、启动 Zircon.app；勾掉已完成的 P1-23、P1-24（列出仍需重启的）、P2-4 | T-PATCH：32（新增：像程序的新文件判定、macOS app 里的客户端目录）；`dotnet publish` osx-arm64 / osx-x64 / linux-x64 成功（各有 apphost 和原生库）；Mac 实机待测 |
| 2026-12-23 | P4-1（代码） | 客户端平台抽象层 `Client/Platform`：自有输入类型（数值同 WinForms）、窗口接口、文字排版标志、游戏循环计时器；文本框事件改走 DXTextBox 自己的事件 | T-PLAT：19（新增：按键/鼠标/排版枚举逐值一致、所有按键×修饰键的事件属性一致、Handled/SuppressKeyPress/KeyChar 回写、已处理状态保留、鼠标事件、Tab 预览键、光标映射、计时器 6 项、滚轮步长）；LabelRenderingChecks 像素对比通过；客户端 0 错误、警告不变；真实窗口待你实测 |
| 2026-12-25 | 修：Mac 启动器一打开就退出 | 你在 Mac（Apple 芯片）上打开 `Launcher.app` 立刻崩溃。原因：启动器设置 `[Patcher]` 段里有一个只读的计算属性 `HostForThisSystem`（按系统选补丁地址），`ConfigReader` 读 `Launcher.ini` 时给每个属性赋值，遇到它就抛异常。只要 `Launcher.ini` 存在就会崩，Mac 包里带了写好地址的 `Launcher.ini`，所以必崩；Windows 上有这个文件也一样。改：`ConfigReader` 读和写都跳过没有公开 setter 的属性。重打 Mac 包 | T-PATCH 48（+2：带计算属性的设置文件能读、计算属性不写进文件；去掉修复时这两项失败，报错和 Mac 上一样）；Intel 包里的启动器在 Windows 上用本机 .NET 运行：修复前同样报 “Property set method not found”，修复后读完 `Launcher.ini`，从本地测试服务器更新 2571 个文件，退出码 0；两个包里启动器程序的架构各自正确 |
| 2026-12-25 | 网页后台：弹窗编辑、属性重名、标签不可选；Mac 完整包 | ①编辑改为弹出窗口（`Ui.asDialog`，浏览器自带的 `<dialog>`，不是 alert）：角色的物品编辑、游戏数据表的行编辑、用户数据、账号详情、行会详情、在线玩家详情；× / Esc / 点窗外关闭，关闭后列表定时刷新不会再弹出；数据表的提示也显示在弹窗里，操作按钮固定在弹窗底部。②属性中文名有 11 组重名（如火焰攻击和火焰抗性都叫「火焰」）：七种元素分为「X攻击」「X抗性」，生命/魔法（百分比），潜行，阴阳法环，凝血离魂失去的生命；技能「毒雾」和「毒云」分开。③部位名、表头、标签、按钮等不能选中（点上去也不会出现光标）；装备格不再被撑成一样高，属性说明过长时省略并悬停显示全文。④商城等名称末尾带 `#编号` 的也翻译。⑤Mac：`BuildMacApp.ps1` 加 `-Extra`，完整包带启动器和分支补充素材；修 Intel 启动器架构错误（见 P4-7） | 浏览器逐个打开弹窗：物品编辑、数据表编辑（保存提示、关闭后地址去掉行号、从地址直接打开）、账号详情；属性下拉无重名（脚本检查 Stat/MagicType 每个中文名唯一）；Mac 包：解开检查 Apple 芯片和 Intel 两个包里 `Zircon`、`Launcher` 程序的架构，各 3588 个条目，含 `ForkMon-31.Zl` 和分支 `15.map`，程序 755；T-WEB 755（+2：同一类型里没有两个值同名；`data/names-zh.json` 能取到且每类都在）。注意：T-WEB 测的是 ServerCore 编译输出里的网页（`Debug/ServerCore/wwwroot`），改了网页要先编译 ServerCore；上一条记的 753 是在没重新编译时跑的，测的是旧网页，这次重新编译后全部通过 |
| 2026-12-25 | 网页后台：游戏数据名字中文化；布局整理 | ①物品、地图、怪物、NPC、技能、任务的名字在中文界面显示中文，悬停显示原名：新工具 `Tools/BuildNameDictionary`（官方库每一行到分支中文库里找同一个东西对上中文名，对不上的用手工翻译 `translations.json`，技能书用技能的名字）生成 `wwwroot/data/names-zh.json`；`i18n-db.js` 的 `Names`、`ui.js` 的 `Ui.dataName`；用到角色、账号、在线玩家、寄售、邮件、事件、副本、GM、攻城、地图查看、物品编辑和全部数据表（名称列和关联值；英文名字字段照旧，那是要编辑的数据）。官方库全部名字都有中文；自己翻译的：物品 21、技能 64（其中 12 个分支在同编号上放了别的技能）、怪物 10、NPC 1，列表和生成方法见新文档 `docs/NAMES_zh.md`。②角色页：顶部角色卡（名字、在线圆点、职业等级地图坐标、8 项数据），下面分「概览/背包与仓库/技能/进度与社交/操作」标签；装备按部位排成格子；空列表只占一行；进度改成两列卡片；修了「角色资料」表单输入框被撑到约 160px 高的错误。③全站：间距按 4px，表头、徽章、标题字重统一，面板圆角 12，侧边栏固定不随页面滚走，切换页面回到顶部（原来停在上一页的位置，像空白页），英文界面的装备部位名 | T-WEB：753（第一次 752，唯一失败是挂机「走到怪物身边」，以前也偶发，随机落点；重跑全部通过）；浏览器中英文逐页看过：角色各标签、账号、在线玩家、寄售、物品、怪物、地图、配置、日志、经济；所有 JS 语法检查通过 |
| 2026-12-25 | 补丁：不发的文件、删除去掉的文件；自制月河穿山甲 | ①补丁生成（`PatchBuilder`，命令行、网页后台、`PatchManager`、Mac/Linux 补丁都用它）不收不该发给玩家的文件：默认 `Users.db`、数据库副本和备份（`*.db.*`、`*.bak`、`*-backup` 等）、日志、截图、`*.ini`（玩家自己的设置）、启动器自己的记录；客户端目录里的 `PatchIgnore.txt` 可以加规则（写法同 .gitignore，`!` 开头表示仍要发）；生成结果列出没发的文件（命令行 `x`，网页后台「没有发给玩家的文件」）。②启动器更新（`PatchUpdater`）删除以前装过（在 `Version.bin` 里）而新补丁里已经没有的文件，正在用的先改名 `.old`；只删补丁自己装的文件，玩家自己的文件不动；默认不发的那类文件（设置、日志、截图等）即使以前的补丁发过也不删（否则改用新规则后会删掉玩家的 `Zircon.ini`）；新补丁去掉一半以上已装文件时（多半是用错了目录生成）一个都不删并记日志；启动器日志和命令行显示删了哪些。③月河穿山甲改为自己画：新工具 `Tools/PangolinArt`（3D 模型 + 游戏镜头 + 8 方向 + 默认帧表，224 张图，DXT1，写成 `Data\\ForkMon-31.Zl`），客户端改回 `Mon-31` 第 6 个形状，补充包脚本自动生成它；`docs/FORK_ASSETS_zh.md` 第 7 节写了做法、规则和怎么改；`docs/CONTENT_AND_EDITORS.md` 写了补丁的两项新规则 | T-PATCH：46（+10：以前补丁发过的设置和日志不删；默认和自定义规则、列出没发的文件、不压缩到补丁站、Mac/Linux 共享目录同样排除、规则语法；去掉的文件被删除而玩家自己的文件保留、修复不再多删、用错目录生成的补丁不删、换回正确补丁）；T-FORKART：144（+3）；T-FORK 45；T-PLAT 48；解决方案 0 错误；生成的 Zl 用游戏的读图代码读回、颜色正确，预览图逐个动画看过 |
| 2026-12-25 | P2-14 第三轮：决定 #27、#28，素材文档 | `MirLibrary.Fallback`：每个按编号取图的方法在本图库没有这张图（无条目或 0×0 空条目）而备用图库有时转交给备用图库，释放时一起释放；客户端加载 `Data\X.Zl` 时挂上旁边的 `Data\ForkX.Zl`；6 个分支图库进补充包；月河穿山甲借用月河红爬虾；新增 `Tools/BuildForkPatch.ps1`（生成补充包）和 `docs/FORK_ASSETS_zh.md`（来源、补充包每个文件、78 个外形对照表、备用图库和分支数据里用到它们的物品/地图、两边不同的图、没用到的分支素材、找不到的、联网搜索记录），文档索引加链接 | T-FORKART：141（+8：6 个备用图库逐张核对分支独有的图能取到、两边都有的用官方的，穿山甲借用）；T-FORK 45；T-PLAT 48；T-PATCH 36；解决方案 0 错误；`Tools/CheckDocumentation.ps1` 跑不通（仓库里没有它要读的 `AGENTS.md`，以前就这样） |
| 2026-12-25 | P2-14 第二轮：改名、补齐分支画不出的外形 | 分支自己的 4 个图库改名 `Data\ForkMon-57/59/60/63.Zl`（查过两份库：怪物的属性、掉落、刷怪、任务只关联外形编号，改名不影响）；齐天大圣改用官方孙悟空时装（`M-Costume` 第 30 个形状，和分支的帧完全对上），修分支倒地帧越界；`InfernalGuardian`/`InfernalWarrior`/`LobsterSpawn` 用官方图（`Mon-26` 形状 1/2、`Mon-45` 形状 2，龙虾按图写了帧表）；补充包按新文件名重做；联网和分支未用图库里都没找到月河穿山甲，记为决定 #28 | T-FORKART：133（+10：新外形、逐帧检查龙虾和齐天大圣 8 个方向）；T-FORK 45；T-PLAT 48；解决方案 0 错误 |
| 2026-12-25 | P2-14 分支怪物外形、#25 客户端包 | 分支客户端包下载解压到 `fork-client`，和官方素材逐图比较：分支独有图库 `Mon-62`～`68`，分支的 `Mon-57/59/60` 和官方同名但内容不同，地图贴图官方是超集（分支 762 张新地图用官方贴图就能显示）。客户端加 73 个分支外形的绘制（`MonsterObject`，帧表在新文件 `LibraryCore/ForkFrameSet.cs`，分支图库放 `Data\Fork\`，新 `LibraryFile.ForkMon_57/59/60/61/63`）；整理补充包 `fork-patch`（4 个图库 + 763 张地图）；转换工具把分支没有声音文件的地图音乐（草庙村 41～桃源 52）转成无音乐（原样保留的话 41/42 会放上游的登录音乐），2025 库现在所有枚举值都转换；新增决定 #27（分支物品图标等多出的图） | T-FORKART（新）：123（每个能画的外形站立帧都在图库里且和分支的图一致；齐天大圣、月河 6 分支自己也没图）；T-FORK：45（+3：2025 库转换、无文件音乐变无音乐、地图文件都在）；T-PLAT 48；T-ITEM 6735；解决方案 0 错误 |
| 2026-12-25 | #25 分支素材（服务器包） | 从分支 README 的百度网盘分享下载了分支作者的服务器包和客户端包（客户端包 2.3GB 还在下载）。服务器包解压到 `D:\code\ZirconTestData\fork-server`（不运行里面的程序）：1011 张地图和一份 2025-05 的分支 System.db。我们的客户端缺的 41 张分支地图，服务器包有 38 张；同名的 249 张只有 `15.map` 和官方的不一样。2025 库用转换工具转到 `fork-converted-2025`：地图 289、物品 1660、怪物 410、掉落 14906，只有 6 个地图音乐名上游没有（昆仑、秦陵、桃源、圣诞歌、奔马道、幻境），等客户端包的声音文件 | 两份转换后的库都用服务器包的地图启动：2022 库只缺 `0_1`、`Shengdan`、`TrainField_01` 三张，2025 库一张不缺，都正常启动；没有改代码 |
| 2026-12-25 | 第四次核对后的修正 | `@账号信息`；约 20 个分支命令名的别名；玩家输错密码封号时间递增（开关 `WrongPasswordBanGrows` 默认关）；T-WEB 的火鸟/齐天大圣测试先把机器人转向空格子（`@monster` 刷在面前一格，面朝墙时刷不出来，这是之前偶尔失败的原因），`@清理怪物` 测试先刷两只普通怪（地图上可能只有守卫） | T-WEB：753（+3，372 机器人）；T-FORK 42；解决方案 0 错误 |
| 2026-12-25 | 第三次核对后的修正 | 转换的账号能用分支密码登录（SHA1 核对一次后换成 SHA256）；分支背包第 49 格、宠物背包 31–40 格的物品移到有的格子（原来登录会崩）；存在记录里的属性表按名字换算；全服喊话到期时间迁过来；没有对应的分支字段列在报告里；`@屏蔽掉落` 改运营者；火系技能施法更快（开关 `FastFireMagic` 默认关，新包 `S.ZZZCastSettings`） | T-FORK：42（+2）；T-WEB：750（一次挂机走路那项没走就打到怪、重跑通过）；T-MIRDB 12；T-ITEM 6735；T-PLAT 48；解决方案 0 错误 |
| 2026-12-25 | 第二次核对后的修正 + P2-18 | 转换工具：分支写在 Enum.cs 以外的枚举（NPC 脚本动作/检查、属性等 22 个）按名字换算，分支没写逻辑的技能停到 9000+、注释掉的属性和物品类型变无效，账号余额/封号到期/GM 级别/强制入会迁过来，丢弃的活动表列在报告里；MirDB 只读属性交给迁移字段、记录没读的表；P2-17 暴击（新开关 `MonsterCritFromStats`）、命令级别和别名、设备封禁每次都封且不封账号、火鸟和直线攻击和分支一致；P2-18 分支战斗属性（伤害减免/增加、暴击抵抗、暴伤减免、施法速度客户端服务端共用、宠物血量、Defiance） | T-FORK：40（+8）；T-MIRDB：12（+2）；T-WEB：750（369 机器人），一次火鸟/齐天大圣没刷出来、重跑通过，已加失败时的诊断输出；T-ITEM 6735；T-PLAT 48；T-PATCH 36；解决方案 0 错误 |
| 2026-12-25 | P2-17 分支其余玩法 | ①大 BOSS 暴击、②怪物攻城、③屏蔽掉落、⑤NPC 二手货、⑥强制入会、⑦封号不进排行榜、⑧封输错管理员密码的设备、⑨宠物回血按模式、⑩挂机时长卡，见 P2-17；④屏蔽地图在分支里不起作用，不做。改变玩法的默认关（待你决定第 26 条）。网页：配置说明、行会「强制加入」、账号页「被封的设备」和挂机时间、物品编辑器的「怪物不掉落」。GM 命令改了 System.db 的值时，网页编辑器的副本同步改（`SEnvir.NoteSystemEdit` → `DbEditor.NoteGameEdit`），否则编辑器下次保存会改回去。 | T-FORK 32（+8：默认值、二手货耐久分布、封号排行榜、宠物回血、设备黑名单规则和文件、挂机时长按月清零）；T-WEB 750（+7：@大BOSS暴击、@屏蔽掉落、@批量屏蔽掉落和编辑器同步、强制入会不能 @LEAVEGUILD、怪物攻城一整套）；T-PATCH 36、T-PLAT 48、T-ITEM 6735、T-MIRDB 10 |
| 2026-12-25 | P2-11～P2-16 分支怪物、技能、数据库转换、补丁地址 | 见 2B 节各行。T-WEB 里机器人真实打齐天大圣（看到 QierBian 地面效果）和火鸟；测试时发现挑到守卫当载体太强会先打死机器人，改挑等级最低的普通怪 | T-FORK 25；T-WEB +5（补丁地址 3、两只分支怪 2）；T-PATCH 36、T-PLAT 48 |
| 2026-12-25 | P5-13 ⑨ 数据库备份、⑩ 趋势图 | 见 P5-13。T-WEB 新增：备份 12 项（需要登录、运行中备份先保存、列表和备注、下载 zip、路径越界 404、运行中恢复 409、上传 zip / 读不出 / 不是 zip、停止后恢复且原文件另存、自动备份恢复 / 读不出 / 部分不对、删除、恢复后能启动登录、写日志、页面加载）；趋势图 4 项（需要登录、5 秒采样有数据、6 小时分 90 秒一点的平均和最高、停止时段无游戏数据、坏行跳过、页面加载）；所有服务端错误码都有中英文。T-WEB 共 740。图表样式在浏览器里用本地预览看过（坐标整齐、断线、悬停提示）。 |
| 2026-12-25 | Mac 启动器打不开 | 最可能是签名（见待你决定第 24 条）。Mac 包附带 `FirstRun.command`（去隔离 + 本机签名两个 app + 打开启动器）；`PatchUpdater` 在 macOS 上更新完后对改动过的 .app 执行 `xattr -cr` 和 `codesign --force --deep --sign -`（`AppsToSign` / `SignMacApp`）；启动器写 `Logs/Launcher-日期.log`（启动、补丁地址、更新结果、启动游戏、未处理的错误）。T-PATCH +1（33） |
| 2026-12-25 | 聊天频道按钮中文 | 聊天输入框左边的频道按钮直接显示枚举名（Local/Whisper/Group/Guild/Shout/Global/Observer），改为 `GameText.EnumText`：本地/私聊/组队/行会/喊话/全服/观战。全客户端再扫一遍，没有别的地方直接显示枚举名。T-PLAT +1（47） |
| 2026-12-25 | P5-15 客户端检查更新；技能说明换行 | 见 P5-15。另外：技能、声望、Buff 说明原来按空格断行（每行 45 个字母），中文没有空格，整段成一行，浮窗撑满屏幕（Windows 也一样）。`Functions.BreakStringIntoLines` 改为中文字符按 2 个字母宽、可以在字与字之间断行、行首不出现「，。、！？」等；英文断行结果和原来一样。中文模式下物品说明的长行也按宽度断行。T-PORT +2（Windows 20，Linux 23）。 |
| 2026-12-25 | Mac 输入框文字只露上半截 | Retina 改动后文字按 2 倍像素画，自绘输入框的贴图还按「点」建，行高是框高的两倍。贴图改按实际像素（`IGameWindow.PixelRatio`），输入法候选框位置换回点。Windows 上像素比为 1，不变；T-WIN 42 通过（Windows 上测不到 Retina，需你在 Mac 上确认） |
| 2026-12-25 | 界面汉化补全；Mac 输入框焦点；Retina 清晰度 | 客户端剩下约 430 处写死的英文界面文字改为中英文表（新增 partial 文字表 `Translations/*.NpcDialog.cs / *.Game.cs / *.Views.cs`，共约 410 条，界面文字总数 1266），包括物品提示框、技能提示、断线原因、NPC 对话窗口按钮、各对话框；职业/性别/物品类型/稀有度/攻击模式/宠物模式/技能系别/任务类型/精炼品质等通过 `GameText.EnumText` 显示中文（对照表 enums 125 条）。T-PLAT 新增 2 项：每条界面文字都有中文、中英文占位符一致（45）。Mac：自绘输入框点一下就失去焦点（鼠标抬起清空了 FocusControl），已修，T-WIN +1（42）。Retina：SDL 窗口开 AllowHighdpi，Vulkan 交换链按像素尺寸（`IVulkanSurfaceSource.DrawableSize`），文字栅格化倍率乘像素比，窗口大小仍按点。 |
| 2026-12-25 | P5-13⑧ 操作记录；多客户端版本；Mac 鼠标指针和怪物信息框；NPC 对话/任务汉化 | 操作记录（见 P5-13）。`VersionPath` 可用 `;` 写多个客户端文件（Windows 和 Mac 是不同的编译，各有各的哈希），之前 Mac 客户端被 Wrong Version 拒绝；T-WEB +2。Mac：临时的拉伸箭头鼠标在鼠标移开后恢复（SDL 没有 WinForms 的 Cursor.Current 语义），T-WIN 41。怪物信息框在鼠标离开且没有锁定目标时 1 秒后关闭（原来要按 Esc）。NPC 对话 164 段、任务文本 121 段的中文加入对照表（fork 的译文只在按钮编号一致时采用，其余手译），T-PORT 检查覆盖。T-WEB 715 |
| 2026-12-24 | P5-13⑦ 网页 GM 命令；客户端日志；Mac 连接修复 | 网页以在线角色身份执行 @ 命令（权限按网页身份，回复回到网页，记日志），T-WEB 706。客户端新增 `Logs/Client-日期.log`（启动信息、渲染器、每次连接和失败原因、握手、数据加载、断线、错误）。日志查出 Mac 连不上的原因：Zircon.ini 缺 `UseNetworkConfig=True`，客户端连的是默认 127.0.0.1:7000，而 macOS 的 AirPlay 接收器占着 7000 端口，于是“连上了”却没有握手。打包脚本写的 ini 补上这一行；左下角显示真正在连的地址和失败原因；IPv4 地址用 IPv4 socket。 |
| 2026-12-24 | P5-14 游戏内容汉化 | 物品/技能/怪物/NPC/地图/任务名、属性标题、物品和技能说明在中文模式下显示中文；服务端消息里的名字、商城搜索、GM 命令也支持中文。Mac 包加了本地网络权限说明，登录界面显示正在等待的服务器地址。T-PORT 18/21，T-WEB 698 |
| 2026-12-24 | P5-12 角色进度与社交 | 任务、修炼、成就、好友/黑名单、精炼、掉落与购买：网页查看和修改，在线玩家马上同步 | T-WEB 698（+16，机器人真实接任务、加好友、拉黑后由网页处理） |
| 2026-12-24 | P4-7 Mac 实测修复 | 数据库路径改到 app 旁边（原来一直 Loading）；Mac 上不按 DPI 放大窗口（原来比屏幕大、看不到标题栏）；全屏用系统全屏 | T-PORT 在假 Zircon.app 里 17 项、原地 17 项、Windows 14 项；T-PLAT 43、T-WIN 40、T-EDIT 65 |
| 2026-12-24 | P4-7 完整包 | `BuildMacApp.ps1 -ClientData … -Server …` 出解开即玩的 `Zircon-<架构>-full.tar.gz`（app + Data/Map/Sound + 写好服务端地址的 Zircon.ini） | Docker 检查：2191 个数据文件、System.db MD5 一致、ini 正确、权限 755；打包 41 秒、3.1 GB |
| 2026-12-24 | P4-7 补 | Mac 上 `Zircon.ini` 改为放在 `Zircon.app` 旁边（原来在 app 包里，会破坏签名）；写了 Mac 客户端连 Windows 服务端的配置 | T-PORT Linux 16/Windows 13；T-BUILD 0 错误；T-PLAT 43、T-WIN 40、T-PATCH 32、T-PLUGIN 15 |
| 2026-12-24 | P4-7 第 5 步 | `Tools/BuildMacApp.ps1` 出 `Zircon.app` 和 tar.gz（Apple 芯片 + Intel），带 MoltenVK；修三处 Mac 一启动就出错的地方（默认 DirectX 11 无后备、访达启动时当前目录是 /、SDL 找不到 MoltenVK）；写了签名/公证说明和 entitlements | 两个包在 Docker 里解开检查：架构、权限、原生库、plist、图标、着色器都对；T-PORT Linux 15/Windows 13；T-BUILD 0 错误；T-PLAT 43、T-WIN 40、T-EDIT 65、T-TEXT 28、T-AUDIO 36 |
| 2026-12-24 | P4-7 第 4 步 | 非 Windows 上分辨率列表、桌面分辨率、显示器范围改用 SDL，不切换显示模式（原来调 Windows API，Mac 上会崩）；字体替身行高接 Skia | T-WIN：40（+2：SDL 桌面分辨率、显示模式与 Windows 一致）；T-BUILD 0 错误；T-PLAT 43、T-PORT 12、T-EDIT 65 |
| 2026-12-24 | P4-7 第 3 步之一 | Windows 写法的路径在打开文件处统一换成系统分隔符（图库、声音、地图、System.db、用户数据、日志、调色板）；新增 T-PORT | T-PORT：Linux（Docker Ubuntu 20.04）13 项、Windows 12 项全过（真实图库按 Windows 写法的名字打开读出 21094 张图的索引）；T-BUILD 0 错误；T-PLAT 43、T-EDIT 65 |
| 2026-12-24 | P4-7 第 2 步 | Client 多出 `net10.0`（Mac/Linux）版本并能编译：只用 SDL 窗口、自研输入框、OpenAL、Skia 文字；WinForms 窗口、原生输入框、DirectSound 只进 Windows 版；两个版本的中间文件目录分开 | T-BUILD 0 错误/4 警告；T-PLAT 43、T-EDIT 65、T-TEXT 28、T-AUDIO 36、T-WIN 38、LabelRenderingChecks 通过；Mac 版在 Windows 上实跑 20 秒正常（SDL+D3D11+Skia+OpenAL，无新错误） |
| 2026-12-24 | P4-7 第 1 步 | RenderingCore 多出 `net10.0`（Mac/Linux）版本并能编译：字体类型替身、WinForms/GDI 只进 Windows 版、量文字走宿主接口、PNG 和光照贴图改用 SkiaSharp/直接计算；Windows 版不变 | T-PLAT：43（+3：PNG 解码与 GDI 逐字节一致、光照贴图与 GDI 平均差 2.9/255）；T-WIN 38、T-TEXT 28、T-EDIT 65、LabelRenderingChecks 通过 |
| 2026-12-24 | 决定 20、22；P4-9 ③ | 你定了：网页后台不按 GM 级别分权限（20）；全屏画面比例按建议②（22）。做了②：全屏时游戏分辨率自动换成和桌面同比例的显示模式（高度最接近你选的），回窗口模式恢复你选的；`Config.FullScreenMatchAspect`（默认开）、`WindowedGameSize`；读桌面分辨率用系统保存的桌面模式，不受全屏换模式影响。服务端（我启动的 PID 36908）已按你说的关掉 | T-PLAT：40（新增 8 项：同比例挑选、150%/200% 缩放换算、已同比例不变、无同比例模式时不变、奇数尺寸换算回去必须正好、这台机器的实际显示模式）；T-WIN 38；客户端编译 0 错误 |
| 2026-12-24 | 第六次审计：通过 | 第六个独立审计代理复查上一批修正（全部确认），再把整个网页后台的改动从头过了一遍：**没有找到**会让服务端或客户端崩溃、在线客户端不同步、或存档损坏的问题；中文检查也没有缺的界面文字、错误代码或英文信息。只改了两处措辞：删除已删除角色的提示单独一个错误代码（以前说「请先恢复」不对）、整理了一处代码注释。审计循环到此结束 | T-WEB：682 全过（其中 331 项用游戏机器人） |
| 2026-12-24 | 第五次审计 | 第五个独立审计代理：没有会崩溃或损坏数据的问题，上一批确认修好；只剩几个小问题，都改了：镶在寄售物品上的宝石也不能改；给在线玩家发货币物品时，如果这种货币是他登录后才加进来的（还没钱包）会出 500，改为提示让他重新登录；攻城进行中不能删攻城统计（不然这场的统计不再保存）；已删除的角色不能改名；账号在选角色界面时不能改离线等级；「玩家在线不能改」的提示说清楚是谁在线（主人、在线行会成员、宝石所在装备的主人）。已知并接受：离线改名后，在线好友和行会成员的列表要等他们重新登录才显示新名字（游戏自己改名也是这样） | T-WEB：682 全过 |
| 2026-12-24 | 第四次审计 | 第四个独立审计代理：没有找到会崩溃的问题，上一批修正都确认；修了它找到的不同步：后台能加的状态再缩小到 10 种技能类属性状态（服务器倍率、老玩家、GM 状态是游戏自己的，后台加一个同类型的会把真的顶掉；坚韧会给完全免毒免推），去状态也只能去这 10 种（以前能把永久物品状态、行会/城堡状态删掉）；镶在别人装备上的宝石、有成员在线的行会仓库物品、正在寄售的物品都不能在物品编辑器里改（以前改了在线客户端看不到，寄售的还能改数量让买家多拿）；解散行会、删除带附件的邮件时附件里镶的宝石一起删；玩家数据页的日志去掉换行 | T-WEB：682 全过（挂机测试改用「韧性」状态；服务器倍率状态加/去都被拒绝） |
| 2026-12-24 | 第三次审计 | 又一个独立审计代理复查上一批修正，确认 11 条里大部分修好，并找到两处会崩溃的：①后台能加任何类型的状态，物品状态/声望状态缺少对应数据，服务端刷新属性就抛异常，而且状态存进角色、每次登录都崩，客户端状态栏也崩——改为只能加纯属性的 14 种状态（游戏自己管理的物品、声望、行会、城堡、地图等状态不能加）；②账号在选角色界面时收到后台邮件/寄售退信会让客户端崩（游戏自己只发给已进游戏的）——改为只发给游戏中的玩家，信照样存进邮箱。另外修正：移动角色时它带着的伙伴留在原账号；公告写文件失败时只撤销这一次修改（不再重读文件丢掉发送记录）；删除镶在物品上的宝石要改删物品，删物品时宝石一起删（以前宝石成了孤儿）；删除/恢复角色也要整个账号离线；事件只能往前推（往回调再推会把一次性奖励发两遍），推进要点两次；新手行会不能当城主；登录失败的邮箱、封号理由、行会职位、事件键写日志时去掉换行；中文：技能职业不符的提示里职业名用中文，事件进度键（全服/玩家/组队/行会/副本）用中文 | T-WEB：682 全过（已有检查里加了：物品/声望状态被拒绝、事件不能往回推） |
| 2026-12-24 | 第二次审计 + P5-11 | 新的独立审计代理复查：上次 8 条里 7 条已修好，第 8 条（按种类全服清怪没确认）这次补上。它新找到的都改了：把行会成员账号的唯一角色移到别的账号会让行会数据包崩（改为拒绝，并且移动后两边的「最后角色」都对）；改职业会留下旧职业技能（改为删掉不合新职业的技能，身上装备不合新职业/性别就拒绝）；定时公告在游戏主循环卡住超过 10 秒时可能重复发送（改为排队前先记已发），写文件失败时内存里已经改了（改为失败就重新读文件并返回「保存失败」）；解散拥有城堡的行会不通知客户端（补广播）；把城堡给某个行会时它攻打这座城的报名还在（删掉）；账号在选角色界面时也能改名/改外观（改为整个账号离线才行）；没跟随的伙伴在账号在线时能改（客户端看不到，改为拒绝）；攻城开始/结束、换城主、删报名、踢成员、设会长都改成点两次；寄售下架理由、邮件标题、公告文字里的换行会伪造日志行（写日志时换行变空格）；删掉邮件最后一个附件后邮件仍显示有附件（清掉）。中文：「找不到…」「账号在线…」现在说清楚是哪个/为什么；另补了约 20 条服务端英文信息；数据编辑器「第 N 行 #x 不存在」；主密码那条配置错误；玩家数据页的字段错误；物品编辑器的标志/属性/来源、角色技能、技能查找、状态类型、物品类型、副本类型都显示中文名；英文界面不再夹中文标点。**P5-11** 世界事件页：世界/玩家/怪物事件的触发器、动作、进度，推进（动作按游戏触发器方式执行，玩家/怪物事件按指定在线玩家计）和归零 | T-WEB：682（331 项用游戏机器人；新增：事件列表、推进/归零、未知事件 404、未知类型 400；账号在线时不改未跟随的伙伴；改职业后不留别的职业的技能；注册用的连接关闭后账号很快变离线；挂机测试先给机器人加防御并回满，修正偶尔被怪打到 50% 以下就停的不稳定）；69 个服务端错误代码都有中英文 |
| 2026-12-24 | 监视代理审计 | 按你的要求开了独立审计代理（只读，不信任完成说明），逐项对照路线图、代码和测试。它找到的问题都已修正：清怪会清掉城门/城旗/城堡守卫（改为不清 `CastleObject`）；新手行会能被解散；只剩一人的行会能踢掉最后一人变成空行会；授予技能不检查职业；后台给物品时名字带空格（如 Mana Potion）找不到；约 70 条英文校验信息、20 多个错误代码在中文界面直接显示英文或「请求失败」；诊断页 `diag.why.instance` 显示原始键；旧管理器能改的角色字段（职业、性别、发型、称号、经验、所属账号）和账号字段（邮箱、真实姓名、生日、推荐人）网页没有；任意地图清怪要先有玩家在图上；清图按钮没有确认 | 新增 `js/i18n-msg.js`（服务端英文信息→中文，字段错误也翻）；T-WEB 新增覆盖检查：页面用到的 449 个界面键中英文都有、62 个服务端错误代码中英文都有；角色/账号资料编辑（离线才改外观、邮箱）；玩家页加「清理任意地图的怪物」，清图要点两次 |
| 2026-12-24 | P5-1～P5-10 | 行会、攻城、系统邮件、寄售市场、在线玩家货币/PK/复活/状态、角色改名、物品删除、伙伴、排行榜、定时公告、副本，共 9 个新页面或页内区域，都走游戏自己的代码路径（在线玩家马上看到） | T-WEB：677（其中 326 项用游戏机器人；新增约 67 项：机器人收到行会窗口、城主广播、攻城开始/结束、新邮件、寄售下架退信、货币变化、Buff、伙伴领养包、定时公告；各种非法输入 400/404/409） |
| 2026-12-24 | P4-9（部分） | 全屏文字按屏幕倍数画、原生输入框字体同倍数；中文界面默认换中文字体 | T-PLAT：32（新增 11 项：窗口/全屏/4K/上限的倍数，选字体的 4 种情况，能列出系统字体）；客户端编译 0 错误 |
| 2026-12-24 | 数据编辑器中文 | 表名、字段名、枚举值都有中文：新文件 `wwwroot/js/i18n-db.js`（79 张表、276 个字段名、全部小枚举；属性名用分支 Stat 的中文标题，技能名和怪物外观名取自分支数据库，其余手译）；schema 增加 `enumType`；表头、表单标签（旁边小字显示英文名）、下拉框、表格值、子表链接都走中文；技能/怪物外观/声音这三种素材类枚举没中文名时显示代码名 | T-WEB 新增 2 项：79 张表、521 个字段、2893 个枚举值都有中文名；属性和职业读法和游戏一致（最小物防、战士） |
| 2026-12-24 | 分支后台缺的 4 个操作 | 在线玩家页：授予技能 / 设技能等级（`POST api/players/{i}/skill`）、在玩家旁刷怪 1–100 只（`/spawn`）、清玩家所在地图的怪、全服清某种怪（`POST api/world/clear-monsters`，不动宠物和守卫）；技能、怪物查找接口；操作写日志；新数据要求客户端已有（决定 12）；另把 StoreInfo 单独做成「商城」页 | T-WEB：610（新增 8 项，机器人收到 NewMagic、看到刷出的怪、被清掉的怪从视野消失；已有技能只改等级不重复建；超范围参数 400） |
| 2026-12-24 | 客户端旧素材兼容 | 2019 年的 `Interface.Zl` 缺登录框等图片，登录界面一片空白：图片缺失时图片控件改用代码里给的大小，按钮改画通用按钮，登录框画纯色底板；语言切换后提示要重启客户端才全部生效 | 真实客户端截图：旧素材下能看到登录框并注册；之后经你同意从官方补丁站下载最新素材到 `ZirconTestData\client-latest`（检查 2196 个文件、更新 107 个、约 595 MB，0 失败），界面图片 151/112/130/260 等都在，客户端换回自己编译的版本、System.db 换回服务端那份 |
| 2026-12-23 | 风险 9、P2-10 | Users.db 单独密钥 `UsersEncryptionKey`（不发给客户端；开启和换密钥时自动生成；旧服务器换一次密钥就拆开）；分支两处掉落改动做成配置（普通毒药/护身符/火把、BOSS 掉落倍率），默认等于上游；视野、作用范围至少 1 格 | T-ENC 30（+9）；T-WEB 600（+10；连跑 3 次都过；挂机那项测试时把视野临时设回 18：视野 40 时醒着的怪约多 4.8 倍，1 级机器人还没走就被围到半血）；T-MIRDB 10、T-ITEM 6735、T-CDATA 29、T-PLUGIN 15、T-MAP 14、T-DISP 23、T-PATCH 32、T-WIN 38；解决方案 0 错误 |
| 2026-12-23 | P4-6 | Vulkan 表面改由窗口创建（`IVulkanSurfaceSource`，SDL 窗口实现），支持 MoltenVK 的 portability 扩展；客户端在选 Vulkan 或非 Windows 时建带 Vulkan 支持的 SDL 窗口 | T-WIN 38（+6）；T-PLAT 21；T-EDIT 65；T-TEXT 28；LabelRenderingChecks 通过；解决方案 0 错误；真实客户端 SDL+Vulkan、SDL+D3D11 启动正常 |
| 2026-12-23 | 视野 40 | 你定的 `MaxViewRange` 调到 40（4K 屏）。它原来还兼管玩法范围，直接改会让 Boss 群攻、瞬移，组队分经验，怪物追击，毒的归属，受击判定，NPC 对话都变成 40 格，所以拆成两个设置：`[Players] MaxViewRange=40` 只管看得到多远（发给客户端的对象、广播、普通聊天、刷新周围对象、法术显示、怪物是否醒着）；新增 `[Players] MaxActionRange=18` 管上面那些玩法范围，行为和原来一样。网页后台“设置”里两项都能改。注意：已有服务器的 `Server.ini` 里如果存过 `MaxViewRange=18`，要在后台改成 40 | T-WEB 590（+2：两个设置的值；机器人进图后 18 格外的怪会发过来，本次 159 只里 121 只在 18 格外，最远 40）；挂机那项偶发失败一次（随机落点被围攻到半血自动停），重跑两次都过；T-CDATA 29、T-ITEM 6735、T-MIRDB 10、T-MAP 14、T-DISP 23、T-PLUGIN 15、T-ENC 21；解决方案 0 错误 |
| 2026-12-23 | P4-5 第 5 步 | 客户端 SDL 游戏窗口 `SdlGameWindow`：SDL 输入转游戏输入、输入法、剪贴板；开关 `[Graphics] Window=SDL`（默认 WinForms） | T-WIN 32（+10）；T-EDIT 65；T-AUDIO 39；T-PLAT 21；T-TEXT 28；T-PATCH 32；解决方案 0 错误；真实客户端 SDL/WinForms 两种模式启动正常 |
| 2026-12-23 | P4-5 第 4 步 | SDL 窗口 `SdlRenderWindow`（Silk.NET.SDL）实现渲染窗口接口，Silk D3D11/Vulkan 能画进去 | T-WIN 22（新增，D3D11 读回像素、Vulkan 缓冲区尺寸、窗口属性、显示器、事件循环）；解决方案 0 错误 |
| 2026-12-23 | P4-5 第 3 步 | 输入处理抽成 `GameInput`（WinForms 窗口和以后的 SDL 窗口共用），`CEnvir.Target` 改成 `IGameWindow` | T-EDIT 65（+3）；T-PLAT 21；LabelRenderingChecks 通过；解决方案 0 错误；真实客户端启动正常 |
| 2026-12-23 | P4-5 第 2 步 | 显示器类型 `DisplayScreen` 替换 WinForms `Screen`（渲染层和 TargetForm），来源可替换 | T-PLAT 21（+2）；LabelRenderingChecks 通过；解决方案 0 错误；真实客户端启动正常 |
| 2026-12-23 | P4-5 第 1 步 | 渲染层窗口接口 `IRenderWindow`，Silk D3D11/Vulkan 管线改走接口，`WinFormsRenderWindow` 包原窗体（行为不变）；`RunMessageLoop` 不再传窗体 | 解决方案 0 错误；LabelRenderingChecks 像素对比通过；T-EDIT 62；真实客户端启动 12 秒正常，无新错误 |
| 2026-12-23 | P4-4（代码） | 声音接口（设备/声音/声道），DirectSound 和 OpenAL Soft 两种实现；非 PCM16 格式转换，MP3 用 NLayer；OpenAL 下失去焦点静音；配置 `AudioEngine=DirectSound/OpenAL`（默认 DirectSound）；修 DirectSound 停止后位置不归零 | T-AUDIO：39（新增，OpenAL 混音写进 wav 文件后分析音高/时长/音量/循环/停止/叠加/后台静音，7 种 wav 格式经 DXSound 播放，DirectSound 静音回归）；T-EDIT 62、T-PLAT 19、T-TEXT 28、LabelRenderingChecks 通过；整个解决方案 0 错误；真实客户端用 `AudioEngine=OpenAL` 待你实测 |
| 2026-12-23 | P4-3（代码） | 自研文本框：`DXTextBox.TextBox` 改成 `ITextInput` 接口，调用方不再碰 WinForms 框；编辑逻辑 `TextEditModel`；自研框用 MirText 画字、选区、光标，支持多行换行滚动、鼠标选字、中文输入法（光标处候选窗）、剪贴板；配置 `TextInput=Native/Own`（默认 Native） | T-EDIT：62（新增，编辑逻辑 34 + 离屏窗口里的真实输入框 28，GDI 和 Skia 两种引擎各画一遍）；LabelRenderingChecks 通过；T-PLAT 19、T-TEXT 28、T-PATCH 32；整个解决方案 0 错误；真实客户端用 `TextInput=Own` 待你实测 |
| 2026-12-23 | P4-2（代码） | SkiaSharp 文字引擎（按 GDI 规则排版、中文回退字体、模拟粗体），`DXLabel` 改走文字画布，配置 `TextEngine=GDI/Skia`（默认 GDI） | T-TEXT：28（新增）；LabelRenderingChecks 像素对比通过；T-PLAT 19；对比图人工看过；真实客户端用 Skia 待你实测 |
