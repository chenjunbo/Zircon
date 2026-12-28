# 分支（zircon-legend）素材清单

这份文档记录移植分支内容时用到的所有素材：从哪里来、放在哪里、怎么用、哪些用了官方的、哪些缺。代码里涉及的地方：`LibraryCore/Libraries.cs`（`ForkMon_*`）、`LibraryCore/ForkFrameSet.cs`、`Client/Models/MonsterObject.cs`（`#region Fork (zircon-legend) monsters`）、`RenderingCore/Library/MirLibrary.cs`（`Fallback`）、`Client/Program.cs`（挂备用图库）、`Tools/BuildForkPatch.ps1`（生成补充包）、`Tools/ConvertForkDatabase`（数据库）。测试：T-FORKART（`Tests/ForkArtChecks`）、T-FORK（`Tests/ForkContentChecks`）。路线图：P2-14、P2-15、决定 #25、#27、#28。

## 1. 来源

| 素材 | 来源 | 下载 | 本机位置 |
|---|---|---|---|
| 分支源代码 | `D:\code\mir3fenli`（zircon-legend-server / -client / -library / -laucher） | — | 同左 |
| 分支客户端包 `开源客户端运行文件-20250131.zip`（2.3GB，解压 7.7GB：`Data`、`Map`、`Sound`、`Translations`） | 分支 README（`zircon-legend-client/README.md` 第 78 行）的百度网盘分享「开源项目」文件夹；分支作者另在 QQ 群 915941142 群文件放了同一份 | 2026-12-25 用本机百度网盘客户端下载（非会员约 5.5 小时） | 压缩包：`D:\code\mir3fenli\开源项目\`；解压：`D:\code\ZirconTestData\fork-client` |
| 分支服务器包 `开源服务器运行文件-20260915.zip`（42.5MB，解压 828MB：`datas\Map` 1011 张地图、`datas\Database\System.db`（2025-05）、`block_devices.txt`） | 同上 | 同上 | 解压：`D:\code\ZirconTestData\fork-server` |
| 解压密码 `解压密码.txt` | 同上（分享里的第三个文件） | 同上 | `D:\code\mir3fenli\开源项目\` |
| 分支 2022 数据库 | 你提供的 | — | `D:\code\ZirconTestData\fork-db-2022` |
| 官方客户端素材（对照用） | 官方补丁（最新） | — | `D:\code\ZirconTestData\client-latest` |

分支 README 的说明：运行文件里有大量来自网络的图形资源，**仅供学习游戏技术**。正式开服前请自己确认这些素材的版权。

压缩包里的程序（`.exe`、`.dll`）都没有运行过，也没有用到。

## 2. 转换后的数据库

| 库 | 转换结果 | 说明 |
|---|---|---|
| 2022 库 | `D:\code\ZirconTestData\fork-converted` | 地图 354 行，其中 `0_1`、`Shengdan`、`TrainField_01` 三张地图文件两个分支包里都没有 |
| 2025 库（服务器包里的） | `D:\code\ZirconTestData\fork-converted-2025` | 地图 289、物品 1660、怪物 410、掉落 14906，地图文件全有 |

转换命令：`dotnet run --project Tools/ConvertForkDatabase -- <分支库目录> <空的输出目录>`。

分支给 12 首地图音乐起了名字（草庙村 41、雪原 42、昆仑 43、泰山 44、塞外 45、奔马道 46、秦陵 47、镇元 48、幻境 49、卧龙 50、圣诞歌 51、桃源 52），但分支客户端里没有对应的声音文件，在分支里是静音的。转换时这些都改成「无音乐」，因为 41/42 在上游是登录界面的音乐。分支的声音文件夹和官方的完全相同，没有新增声音。

## 3. 补充包（客户端要装的分支素材）

生成：`pwsh Tools/BuildForkPatch.ps1 -ForkClient D:\code\ZirconTestData\fork-client -OfficialClient D:\code\ZirconTestData\client-latest -Out <空目录>`

当前生成在 `D:\code\ZirconTestData\fork-patch`，共 630MB，目录结构和客户端一样，整个放进客户端目录或补丁目录即可：

| 文件 | 来自分支包的 | 大小 | 用途 |
|---|---|---|---|
| `Data\ForkMon-57.Zl` | `Data\Mon-57.Zl` | 27.5MB | 混沌。官方 `Mon-57` 是别的怪物，所以改名 |
| `Data\ForkMon-59.Zl` | `Data\Mon-59.Zl` | 1.1MB | 礼花。官方 `Mon-59` 是别的怪物，所以改名 |
| `Data\ForkMon-60.Zl` | `Data\Mon-60.Zl` | 4.7MB | 新型冠状病毒 / 飞镖奥密克戎。官方 `Mon-60` 是别的怪物，所以改名 |
| `Data\ForkMon-63.Zl` | `Data\Mon-63.Zl` | 20.1MB | `Mon63_1`～`Mon63_9` 七个外形（两份库都没用到）。官方没有 `Mon-63`，为了以后不和官方新增的重名，也改名 |
| `Data\ForkEquip.Zl` | `Data\Equip.Zl` | 3.4MB | 备用图库，见第 5 节 |
| `Data\ForkGround.Zl` | `Data\Ground.Zl` | 0.4MB | 备用图库 |
| `Data\ForkMiniMap.Zl` | `Data\MiniMap.Zl` | 45MB | 备用图库 |
| `Data\ForkGameInter.Zl` | `Data\GameInter.Zl` | 14.2MB | 备用图库 |
| `Data\ForkCBIcons.Zl` | `Data\CBIcons.Zl` | 0.1MB | 备用图库 |
| `Data\ForkMonMagicEx26.Zl` | `Data\MonMagicEx26.Zl` | 11.8MB | 备用图库 |
| `Data\ForkMon-31.Zl` | 不来自分支包：`Tools/PangolinArt` 画的 | 0.6MB | 月河穿山甲，`Mon-31` 第 6 个形状（图号 6000–6399），是官方 `Mon-31` 的备用图库，见第 7 节 |
| `Map\*.map`（762 张） | `Map\` 里官方没有的 | 约 500MB | 分支新地图（桃花源、秦陵、昆仑、卧龙、海底、奔马岛、`D35xx`、`ED*` 活动图、`tbichon_*`、`tnakwon_*` 等） |
| `Map\15.map` | `Map\15.map` | — | 分支改过的 15 号地图，**会替换官方的**（分支库在这张图上的 NPC 和刷怪按它摆放）。用官方库时不要装这一张 |

改名不影响数据：数据库里的怪物（属性、掉落、刷怪、任务）关联的是外形编号（`MonsterImage`），只有客户端「外形 → 图库」的对照表（`MonsterObject`）引用文件名。

服务端也要地图文件：用分支库时，把服务端的 `MapPath` 指向含这些地图的目录（例如分支服务器包的 `datas\Map`），或者把补充包的 `Map` 放进服务端地图目录。

## 4. 怪物外形对照表

分支新增的外形是 2000 号以后（上游 `LibraryCore/Enum.cs`）。「图来自：官方」表示官方客户端的同名图库，T-FORKART 逐个核对过它和分支客户端里的图一模一样。

| 编号 | 外形 | 分支库里的怪物 | 图库 | 形状 | 帧表 | 图来自 | 说明 |
|---|---|---|---|---|---|---|---|
| 2001 | InfernalGuardian | 13 | Mon-26.Zl | 1 | FrameSet.InfernalSoldier | 官方 | 分支没写显示代码，用官方图 |
| 2002 | InfernalWarrior | 14 | Mon-26.Zl | 2 | FrameSet.InfernalSoldier | 官方 | 分支没写显示代码，用官方图 |
| 2003 | LobsterSpawn | （两份库都没用到） | Mon-45.Zl | 2 | ForkFrameSet.LobsterSpawn | 官方 | 分支没写显示代码，用官方图，帧表按图新写 |
| 2004 | Taishan01 | 泰山狂徒 | Mon-24.Zl | 0 | 默认 | 官方 |  |
| 2005 | Taishan02 | 泰山城恶霸、镇元塔_泰山恶霸 | Mon-24.Zl | 1 | 默认 | 官方 |  |
| 2006 | Taishan03 | （两份库都没用到） | Mon-24.Zl | 2 | 默认 | 官方 |  |
| 2007 | Taishan04 | 伏龙幻境_行者、泰山打手 | Mon-24.Zl | 3 | 默认 | 官方 |  |
| 2008 | Taishan05 | 泰山咒术师、义马林树精 | Mon-24.Zl | 4 | 默认 | 官方 |  |
| 2009 | Taishan06 | 泰山力虎 | Mon-24.Zl | 5 | 默认 | 官方 |  |
| 2010 | Taishan07 | 泰山男护卫 | Mon-24.Zl | 6 | 默认 | 官方 |  |
| 2011 | Yuehe00 | 义马林变异腾妖、月河大滕妖 | Mon-31.Zl | 0 | 默认 | 官方 |  |
| 2012 | Yuehe01 | 月河小滕妖 | Mon-31.Zl | 1 | 默认 | 官方 |  |
| 2013 | Yuehe02 | 月河绿刺猬 | Mon-31.Zl | 2 | 默认 | 官方 |  |
| 2014 | Yuehe03 | 月河红刺猬 | Mon-31.Zl | 3 | 默认 | 官方 |  |
| 2015 | Yuehe04 | 月河绿爬虾 | Mon-31.Zl | 4 | 默认 | 官方 |  |
| 2016 | Yuehe05 | 月河红爬虾 | Mon-31.Zl | 5 | 默认 | 官方 |  |
| 2017 | Yuehe06 | 月河穿山甲 | Mon-31.Zl | 6 | 默认 | 自制（`ForkMon-31.Zl`） | 谁都没有图，用 `Tools/PangolinArt` 画的（决定 #28，见第 7 节） |
| 2018 | Dashewan | 大蛇丸、卧龙宫主、镇元塔_卧龙宫主 | Mon-33.Zl | 0 | 默认 | 官方 |  |
| 2019 | GardenSoldier | 桃园骑士 | Mon-38.Zl | 0 | ForkFrameSet.GardenSoldier | 官方 |  |
| 2020 | GardenDefender | 桃园武士 | Mon-38.Zl | 1 | ForkFrameSet.GardenDefender | 官方 |  |
| 2021 | RedBlossom | 红色桃花妖 | Mon-38.Zl | 2 | ForkFrameSet.RedBlossom | 官方 |  |
| 2022 | BlueBlossom | 蓝色桃花妖 | Mon-38.Zl | 3 | ForkFrameSet.BlueBlossom | 官方 |  |
| 2023 | FireBird | 桃园火凤凰 | Mon-38.Zl | 4 | ForkFrameSet.FireBird | 官方 |  |
| 2024 | Taohua06 | 红色大猩猩、义马林变异猩猩 | Mon-38.Zl | 5 | ForkFrameSet.GardenDefender | 官方 |  |
| 2025 | Taohua07 | 蓝色大猩猩 | Mon-38.Zl | 6 | ForkFrameSet.GardenDefender | 官方 |  |
| 2026 | Taohua08 | 月池荷花妖 | Mon-38.Zl | 7 | ForkFrameSet.Hehua | 官方 |  |
| 2027 | Taohua09 | 桃园蓝凤凰 | Mon-38.Zl | 8 | ForkFrameSet.FireBird | 官方 |  |
| 2028 | Benma01 | 马匪头目、义马林马匪 | Mon-39.Zl | 0 | 默认 | 官方 |  |
| 2029 | Benma02 | 女马匪 | Mon-40.Zl | 6 | 默认 | 官方 |  |
| 2030 | Benma03 | 男马匪 | Mon-40.Zl | 7 | 默认 | 官方 |  |
| 2031 | Qinling01 | 秦陵护卫将军、秦陵炎魔将军 | Mon-42.Zl | 0 | ForkFrameSet.SDMob28 | 官方 |  |
| 2032 | Qinling02 | 秦陵炎魔将军、秦陵重锤将军 | Mon-42.Zl | 1 | ForkFrameSet.SDMob27 | 官方 |  |
| 2033 | Qinling03 | 秦陵陷阱 | Mon-42.Zl | 2 | ForkFrameSet.Xianjin | 官方 |  |
| 2034 | Qinling04 | 秦陵二长明塔、秦陵三长明塔、秦陵一长明塔 | Mon-42.Zl | 3 | ForkFrameSet.Changmingdeng | 官方 |  |
| 2035 | Companion_Snow | 雪人 | Mon-41.Zl | 7 | 默认 | 官方 |  |
| 2036 | CrazedPrimate | 昆仑雪猿 | Mon-36.Zl | 2 | ForkFrameSet.CrazedPrimate | 官方 |  |
| 2037 | HellBringer | 昆仑冥将 | Mon-36.Zl | 3 | ForkFrameSet.HellBringer | 官方 |  |
| 2038 | YurinMon0 | 雪山飞狼 | Mon-37.Zl | 0 | ForkFrameSet.YurinMon0 | 官方 |  |
| 2039 | YurinMon1 | 雪域血狼 | Mon-37.Zl | 1 | ForkFrameSet.YurinMon1 | 官方 |  |
| 2040 | WhiteBeardedTiger | 雪域雪豹 | Mon-37.Zl | 2 | ForkFrameSet.WhiteBeardedTiger | 官方 |  |
| 2041 | BlackBeardedTiger | 雪域黑豹 | Mon-37.Zl | 3 | ForkFrameSet.WhiteBeardedTiger | 官方 |  |
| 2042 | HardenedRhino | 雪域犀牛 | Mon-37.Zl | 4 | ForkFrameSet.HardenedRhino | 官方 |  |
| 2043 | Mammoth | 史前猛犸象 | Mon-37.Zl | 5 | ForkFrameSet.Mammoth | 官方 |  |
| 2044 | CursedSlave1 | 昆仑蠕虫 | Mon-37.Zl | 6 | ForkFrameSet.CursedSlave1 | 官方 |  |
| 2045 | CursedSlave2 | 昆仑僵尸 | Mon-37.Zl | 7 | ForkFrameSet.CursedSlave2 | 官方 |  |
| 2046 | CursedSlave3 | 昆仑雪尸 | Mon-37.Zl | 8 | ForkFrameSet.CursedSlave3 | 官方 |  |
| 2047 | PoisonousGolem | 昆仑守卫 | Mon-37.Zl | 9 | ForkFrameSet.PoisonousGolem | 官方 |  |
| 2048 | Huanjingsamll | （两份库都没用到） | Mon-33.Zl | 2 | 默认 | 官方 |  |
| 2050 | Luwang | 鹿王、圣诞麋鹿、雪域麋鹿 | Mon-16.Zl | 1 | 默认 | 官方 |  |
| 2051 | Yangling | 雪绵羊、羊头领 | Mon-50.Zl | 0 | 默认 | 官方 |  |
| 2052 | Zhandouji | 雪域山鸡、战斗鸡、FOX大鸡霸 | Mon-56.Zl | 0 | 默认 | 官方 |  |
| 2053 | Wolong1 | 卧龙流星锤 | Mon-32.Zl | 0 | 默认 | 官方 |  |
| 2054 | Wolong3 | 卧龙绿爬虾 | Mon-32.Zl | 2 | 默认 | 官方 |  |
| 2055 | Wolong4 | 卧龙刀客蝙蝠、义马林变异蝙蝠、镇元塔_卧龙刀客蝙蝠 | Mon-32.Zl | 3 | 默认 | 官方 |  |
| 2056 | Wolong5 | 卧龙长矛蝙蝠、镇元塔_卧龙长矛蝙蝠 | Mon-32.Zl | 4 | 默认 | 官方 |  |
| 2057 | ShengdanMan | 不送礼的圣诞老人、镇元塔_邪恶圣诞老人 | Mon-16.Zl | 5 | 默认 | 官方 |  |
| 2058 | ShengdanTree | 圣诞树 | Mon-16.Zl | 3 | 默认 | 官方 |  |
| 2059 | Yanhua | 礼花 | ForkMon-59.Zl | 0 | ForkFrameSet.Yanhua | 分支（补充包） |  |
| 2060 | Nian | 年、义马林老板 | Mon-46.Zl | 1 | 默认 | 官方 |  |
| 2061 | Bindu | 飞镖奥密克戎、新型冠状病毒 | ForkMon-60.Zl | 0 | 默认 | 分支（补充包） |  |
| 2062 | Qitiandashen | 齐天大圣 | M-Costume.Zl | 0 | ForkFrameSet.Qitiandashen | 官方 | 官方孙悟空时装（分支用的 Mon-61 从未发布） |
| 2063 | NewSenlingXueren | 雪域雪人 | Mon-16.Zl | 2 | 默认 | 官方 |  |
| 2064 | 红狐 | 红狐仙 | Mon-11.Zl | 0 | 默认 | 官方 |  |
| 2065 | 白狐 | 白狐仙 | Mon-11.Zl | 2 | 默认 | 官方 |  |
| 2066 | 黄狐 | 黄大仙 | Mon-11.Zl | 3 | 默认 | 官方 |  |
| 2067 | 镜中仙 | 镜中仙 | Mon-43.Zl | 3 | 默认 | 官方 |  |
| 2068 | 五雷使 | 五雷使 | Mon-43.Zl | 4 | 默认 | 官方 |  |
| 2069 | 白泽 | 白泽 | Mon-51.Zl | 0 | 默认 | 官方 |  |
| 2070 | 混沌 | 混沌 | ForkMon-57.Zl | 8 | 默认 | 分支（补充包） |  |
| 2071 | Mon63_1 | （两份库都没用到） | ForkMon-63.Zl | 1 | 默认 | 分支（补充包） |  |
| 2072 | Mon63_2 | （两份库都没用到） | ForkMon-63.Zl | 2 | 默认 | 分支（补充包） |  |
| 2073 | Mon63_5 | （两份库都没用到） | ForkMon-63.Zl | 5 | 默认 | 分支（补充包） |  |
| 2074 | Mon63_6 | （两份库都没用到） | ForkMon-63.Zl | 6 | 默认 | 分支（补充包） |  |
| 2075 | Mon63_7 | （两份库都没用到） | ForkMon-63.Zl | 7 | 默认 | 分支（补充包） |  |
| 2076 | Mon63_8 | （两份库都没用到） | ForkMon-63.Zl | 8 | 默认 | 分支（补充包） |  |
| 2077 | Mon63_9 | （两份库都没用到） | ForkMon-63.Zl | 9 | 默认 | 分支（补充包） |  |
| 2049 | Huolong | （两份库都没用到） | — | — | — | — | 哪里都没有图，显示默认怪物 |

另外 17 个分支外形，上游本来就有，只是名字不同（如分支 `Haidi01` = 上游 `SeaHorseCavalry`，`Qinling05` = `Terracotta1`），按上游的图显示，转换工具按别名表改号。

分支给 37 个怪物声音起了名（如 `GardenSoldierStruck`），但分支客户端里没有对应的声音文件，这些怪物在分支里本来就没有声音，没有移植。

## 5. 备用图库（官方优先、官方没有的用分支的）

分支在 6 个和官方同名的图库里多出一些图。客户端加载 `Data\X.Zl` 时，如果旁边有 `Data\ForkX.Zl`，就把它挂成备用图库（`MirLibrary.Fallback`）：某个编号官方有图就用官方的，官方没有才用分支的。这样两边的图都能用，而且官方以后更新素材不用重新合并。

| 图库 | 只有分支有的图 | 两边都有（用官方的） | 分支数据里用到的（2022 库 / 2025 库） |
|---|---|---|---|
| `Equip`（穿戴外观） | 112 | 619 | 77 件 / 32 件物品（龙血项链、九晶聚瑞帽、金身系列、山河扇等） |
| `Ground`（地上物品） | 48 | 1810 | 42 件 / 8 件（玉虚手镯、龙魂符、金葫芦、赏金等） |
| `MiniMap`（小地图） | 39 | 246 | 100 张 / 28 张地图（桃花源、秦陵、昆仑、海底、奔马岛等） |
| `GameInter`（界面） | 17 | 1980 | 分支界面用 |
| `CBIcons` | 11 | 164 | 分支界面用 |
| `MonMagicEx26`（怪物法术特效） | 1182 | 380 | 分支怪物法术特效用；上游客户端还没有画这些法术的代码（P2-12 只做了服务端） |

两边都有图、但图不一样的位置，用官方的（物品 `Equip` 3、`Ground` 38、`Inventory` 91、`Interface` 28、`GameInter` 23、`SaleItem` 55、`CBIcons` 2、`MiniMap` 1、`MonMagicEx26` 315、角色 `M-Hum` 1016、武器 `WM-Weapon3` 760、怪物 `Mon-10` 80、地图贴图 `Object1c` 2 和 `Wood\Animationsc` 49）。如果以后发现某件分支物品显示得和分支不一样，原因就在这里。

地图贴图：分支的 14 个地图贴图图库，官方版都包含分支的全部图，所以分支的新地图用官方贴图就能显示，不需要分支的贴图图库。

## 6. 分支包里有、但没有用到的

| 素材 | 内容 | 为什么没用 |
|---|---|---|
| `Data\Mon-58.Zl` | 比官方多 7456 张图（10 个形状） | 分支和上游的代码都没有用 `Mon-58` 的外形 |
| `Data\Mon-62.Zl`、`Mon-64.Zl`～`Mon-68.Zl` | 约 60 个怪物（人形战士、蜘蛛、甲虫、骷髅、翼人、旗帜等） | 分支代码从没引用过；需要时可以新增外形接进来 |
| `Mon-63.Zl` 的形状 0、3、4 | 3 个怪物 | 分支没有对应的外形 |
| `Translations\` | 分支的翻译文件 | 上游用自己的语言包 |

## 7. 找不到图的，和自己画的

- **月河穿山甲**（`Yuehe06`，两份库都刷在月河村，有掉落）：分支用 `Mon-31` 第 6 个形状，但分支和官方的 `Mon-31` 里第 6 个形状都是空的，分支里它是隐形的。网上也没找到（第 8 节）。**现在用程序自己画**（决定 #28），见下面。
- **火龙**（`Huolong`）：哪里都没有图，两份库都没用到，显示默认怪物。

### 自制的月河穿山甲（`Tools/PangolinArt`）

没有用任何外部图片，每个像素都是这个程序算出来的，所以没有版权问题。

- **模型**：按穿山甲的身体结构做的 3D 模型，由一串串球体组成：
  - 背上和尾巴上是一排排叠着的角质鳞片（每片的圆边朝尾巴，下一排压住上一排的根部，所以根部偏暗）；
  - 肚皮是没有鳞片的浅色皮肤；
  - 小小的锥形头，有眼睛和小耳朵；
  - 四条短腿，前脚是又长又弯的浅色爪子。
  - 颜色是青铜褐色，光从左上方来（和游戏里其它图一样）。
- **符合游戏的规则**：
  - 镜头：一个格子是 48×32 像素，所以地面按 2/3 压扁，相当于从约 42° 俯看。
  - 8 个方向：0 朝屏幕上方，顺时针每次转 45°（`MirDirection`）。
  - 帧表用怪物默认帧表 `FrameSet.DefaultMonster`，每个方向占 10 个编号：
    - 待机 4 帧：呼吸，尾巴尖轻轻摆；
    - 走路 6 帧：对角的两条腿一起迈，尾巴左右甩；
    - 攻击 6 帧：用后腿立起来，再用前爪向前扑抓，然后恢复；
    - 受击 2 帧：往后一缩，抬头；
    - 死亡 10 帧：像真的穿山甲一样蜷成一个球，最后一帧就是尸体。
  - 共 224 张图，图号 6000–6399。
  - 锚点放在格子中间偏下（24, 18），和人物、其它怪物一致。
  - 大小：从嘴到尾巴尖约 130 像素（约 2.7 格），比同图库的红爬虾小。
  - 宽高是 4 的倍数（DXT1 按 4×4 压缩）。
  - 影子：不单独存影子图，阴影类型 49，游戏用本体轮廓投影，和大多数怪物一样。
- **怎么放进游戏**：写成 `Data\ForkMon-31.Zl`，作为官方 `Mon-31` 的备用图库（第 5 节）。官方 `Mon-31` 的第 6 个形状是空的，所以显示的就是这只穿山甲；其它月河怪物仍然用官方的图。怪物数据不用改，和分支写法一样，还是 `Mon-31` 第 6 个形状。
- **重新生成或修改**：`dotnet run --project Tools/PangolinArt -- <输出>\Data\ForkMon-31.Zl [预览目录]`。给了预览目录时，每个动画输出一张 PNG：每行一个方向，标出了格子。`Tools/BuildForkPatch.ps1` 生成补充包时会自动跑一遍。想改造型、颜色或动作，改 `Program.cs` 里的 `Pangolin`（模型）、`Pose`（每帧动作）、`Renderer`（颜色和光照）。
- **测试**：T-FORKART 检查四件事：
  - 官方 `Mon-31` 的第 6 个形状确实是空的；
  - 官方图库挂上它以后，8 个方向的待机、走路、攻击、受击、死亡、尸体每一帧都有图；
  - 它只含这些帧；
  - 其它 `Mon-31` 怪物仍然用官方的图。

## 8. 联网搜索记录（2026-12-25）

为了找 `Mon-61`（齐天大圣）和月河穿山甲的图，搜了中文传奇 3 素材站和 LOMCN（英文 Zircon 社区），都没有找到这两个图库或这只怪物的素材：

- 传奇 3 手游官网的月河要塞怪物页：没有穿山甲，https://cq3gtb.com/sys-nd/56.html
- LOMCN Zircon 维基和下载区：只有官方客户端，https://www.lomcn.net/wiki/index.php/Zircon 、https://www.lomcn.net/forum/forums/zircon-mir3-files-open-source.735/
- 官方源码：https://github.com/Suprcode/Zircon

齐天大圣最后在官方的时装图库里找到了（`M-Costume` 第 30 个形状，孙悟空时装，分支的帧排法和玩家角色一样，就是从这里来的）。

## 9. 把分支的地图组导进官方库（P2-19，2026-12-28）

- 工具：`Tools/ImportForkMaps`。规则和用法写在路线图 P2-19，以及 `Program.cs` 开头的注释里。
- 测试服务器导入了 23 张图：奔马岛 `20`，卧龙寺 `D3101 D3102 D3103 D3106`，海底世界 `D4301 D4302 D4303 D4304_1 D4305 D4308`，秦陵 `D3701 D3702 D3702_1 D3702_2 D3702_3 D3703`，桃花源 `ID1_001 ID1_002 ID1_003 ID2_001 ID2_002 ID2_003`。
- 地图文件：卧龙寺的 4 张官方本来就有，文件也一样，补充包里没有。另外 19 张取自补充包 `Map\`，要放进服务器的 `MapPath`，也要放进客户端（补丁源）的 `Map\`。
- 怪物图：35 种怪用的都是官方图库里的图（第 4 节）。地图的小地图在 `ForkMiniMap.Zl` 里，客户端要装补充包的 `Data\`。

## 10. 传奇3手游网站给的客户端（2026-12-28，只解包没运行）

- 来源：用户给的 https://cq3gtb.com/h-col-114.html （传奇3手游网站的下载页）。页面上的「传奇3光通高爆版」链到渠道网站 youxin75.com，最后是一个安卓安装包：download.umgm.cc 上的 `game_package729-228764.apk`，461MB，sha256 `6a6efd4045a72331de0d5bbb0f03cbdfb043248d3994b9b4e81ebd06585c0c5a`。
- 只用 Python 的 zipfile 读过里面的文件，没有解出来，也没有运行。用户确认导不进来后已删除（原来放在 `D:\code\ZirconTestData\downloads\cq3gt-client`）。
- 内容：LayaAir 引擎做的网页游戏（JS 跑在 V8 上）。`assets/cache` 共 421MB，是它服务器 `cq3rescdn.myvspk.com` 上资源的启动缓存，文件名是哈希。
  - 7100 张 PNG 和 1598 个图集 JSON，是新画的手游图，不是传奇3 的 `.wil`/`.Zl` 图库。
  - 另有 FairyGUI 界面、ogg 音乐，以及 11 个 `WMP` 开头的自定义格式文件。看文件头像是地图格子：宽高 200×200 到 500×500，每个 6–28KB。
  - 另有 3 个 Windows 程序（`MZ` 开头），没碰。
- 结论：**没法从这个包导入那些我们没有的地图**（熔岩魔宫、鬼蜮沼泽、伊玛森林、鲁王地宫等）。原因有三：
  1. 包里只有 11 张地图的格子，没有名字，也没有地图贴图（我们的客户端画不出来）；
  2. 完整的地图和图片要游戏运行时从它的服务器下载；
  3. 怪物、刷怪、掉落都在它的服务器上，客户端里只有一份怪物特效说明表。
- 另外：这个包是商业游戏的素材，按规定不进代码仓库。
