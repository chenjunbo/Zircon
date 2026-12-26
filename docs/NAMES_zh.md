# 游戏数据名字的中文（网页管理后台）

官方数据库里物品、地图、怪物、NPC、技能、任务、城堡、副本的名字都是英文。网页管理后台切到中文时，这些名字显示为中文；鼠标停在中文名上会显示数据库里的原名。英文界面照旧显示原名。

## 用在哪里

- 对照表：`ServerCore/wwwroot/data/names-zh.json`（生成的文件，随网页一起发布）。
- 读取：`ServerCore/wwwroot/js/i18n-db.js` 里的 `Names`。打开后台时加载一次（`app.js`），然后才显示页面。
  - `Names.item/map/monster/npc/magic/quest/castle/instance(英文名)` 返回中文名；表里没有就原样返回。
  - `Names.any(名字)`：不知道是哪一类时使用，按物品、怪物、地图、NPC、技能、任务的顺序查。
- `Ui.dataName(类别, 英文名, 标签, 样式)`：生成一个显示中文名的元素，悬停显示原名。
- 用到的页面：
  - 角色（列表、角色卡、装备、背包、仓库、技能、进度里的任务、NPC、武器、掉落、商城记录）；
  - 物品编辑标题；
  - 账号；
  - 在线玩家（地图、提示、地图/物品/技能/怪物搜索建议）；
  - 寄售市场、系统邮件、世界事件、副本、GM 命令、攻城、行会（城堡、仓库物品）、地图查看、诊断（地图）；
  - 全部数据表：「名称」一列和关联其它表的值。名称末尾带 `#编号` 的（如商城商品、伙伴）和「地图 - 区域」格式的地图区域也会翻译。表里的英文名字字段**不翻译**，它们是实际要编辑和保存的数据。
- 服务器管理员自己加的、或者本来就是中文的名字，表里没有，就照原样显示。

## 怎么生成

```
dotnet run --project Tools/BuildNameDictionary -- <官方库 Database 目录> ServerCore/wwwroot/data/names-zh.json <分支库目录> [<分支库目录> ...]
```

当前这份用的数据：

- 官方库：`D:\code\ZirconTestData\official-db-20251014\Database`；
- 分支库：`D:\code\ZirconTestData\fork-converted`（2022）和 `fork-converted-2025`。

### 取名的顺序

1. **和分支中文库对照**（`translations.json` 里有的名字以它为准，见第 2 步）。官方库的每一行到分支库里找同一个东西：

   | 类别 | 怎么认 |
   |---|---|
   | 物品 | 类型、图像、外形、需求类型、需求值 |
   | 地图 | 地图文件名 |
   | 怪物 | 图像和等级 |
   | NPC | 所在地图文件和位置 |
   | 技能 | 技能编号 |
   | 任务 | 编号 |

   找到多行时，编号相同的优先；两份库给出不同中文名的不用。

2. **我们自己的翻译**（优先于第 1 步）：`Tools/BuildNameDictionary/translations.json`，手工维护。
   - 联网查过（传奇3 的技能表、国服资料站），没找到对应的中文名，就按游戏里的作用和原名的意思翻译。
   - `_prefixes` 是前缀规则：Advanced / Empowered / Augmented → 「强化」，后面接技能本来的中文名。

3. **技能书**一律用它教的技能的名字，所以书和技能在各处叫法一样。

生成时会打印每类有多少名字、多少是自己翻译的，以及还剩哪些英文名。`names-zh.json` 的 `translated` 部分列出自己翻译的名字。

**改名字**：
- 在 `translations.json` 里加同名条目，再重新生成。它优先于对照到的名字，所以也能改正分支库的错字或张冠李戴。
- 直接改 `names-zh.json` 也能马上生效，但下次生成会被覆盖。

## 当前结果（2026-12-25）

| 类别 | 有中文名 | 其中自己翻译 |
|---|---|---|
| 物品 | 1078 | 21 |
| 技能 | 191 | 64 |
| 地图 | 214 | 0 |
| 怪物 | 301 | 10 |
| NPC | 97 | 1 |
| 任务 | 34 | 0 |
| 城堡 | 1 | 0 |
| 副本 | 1 | 1（Test → 测试副本） |
| 地图区域 | 672（官方库 1666 个区域） | 672（按词翻译，见下） |

官方库里所有名字都有中文名。

### 地图区域（2026-12-26）

地图区域（`MapRegion` 的描述，如 `Player Spawns`、`Floor 3 Door W`）用在回城点下拉框（角色页"位置"）、数据表里的「地图 - 区域」、地图查看的区域列表。

分支库的区域中文名**不能用**：按地图文件和第一个点对上的 110 个里大部分张冠李戴（例如 `Respawn Area 1` 对成「传送门」、`Cave 1 Door` 对成「一仙真人」），分支把同一个中文名重复用在不相干的区域上。所以区域名按词翻译（`Tools/BuildNameDictionary/translations.json`）：

- `_region_words`：地名（和地图的中文名一致，如 `Bichon Town` 比奇县、`The Lair` 赤龙城）、店铺和 NPC、其它词。前面带 `*` 的是区域本身是什么：`Door`/`Entrance` 入口、`Landing` 到达点（从门传送过来落脚的地方）、`Area` 区域、`Spawn` 刷怪点、`Player Spawns` 玩家出生点、`Safe Zone` 安全区等。
- `_region_directions`：N/E/S/W、NE…、Left/Right/Top/Bottom → 北东南西、东北…、左右上下。英文方向在后（`Door W`），中文放到它修饰的词前面（西入口）；隔着层数也一样（`Left Floor 4 Door` → 4层左入口）。
- `Floor N` / `Lv N` / `4th` → N层；`Row N` → 第N排。
- `_region_typos`：数据里的错字（Landiing、Landning、Entance、Aea、door）。
- `region`：整句翻译，优先于按词拼（如 `The Lair Entrance - Door` → 前往赤龙城入口，避免「入口入口」）。

例子：`Floor 3 Door W` → 3层西入口；`Banya South Landing` → 潘夜南到达点；`Bottom Landing Top Area` → 上区域下到达点；`Dragon Abyss Lv 5 NE - Door` → 龙渊5层东北入口。有一个词不在表里，整个名字就保持英文并在生成时列出（现在没有）。服务器管理员自己起的区域名同样照原样显示。

### 自己翻译的名字（请审阅）

**技能**：

| 英文 | 中文 | 英文 | 中文 |
|---|---|---|---|
| Fire Bounce | 弹跳火球 | Elemental Hurricane | 元素飓风 |
| Elemental Swords | 元素飞剑 | Superior Magic Shield | 至尊魔法盾 |
| Chain Of Fire | 火链术 | Four Wheels | 四方轮斩 |
| Crescent Moon | 新月斩 | Dragon Wave | 龙啸波 |
| Ice Dragon | 冰龙诀 | Frozen Dragon | 冰封龙 |
| Ice Rain | 冰雨 | Lightning Strike | 落雷 |
| Burning | 灼烧 | Burning Fire | 烈焰焚身 |
| Fire Sword | 火焰剑 | Flaming Daggers | 火焰飞刀 |
| Taecheon Sword | 太天剑 | Heavenly Sky | 苍穹 |
| Hundred Fist | 百裂拳 | Shredding | 碎裂斩 |
| Hemorrhage | 裂伤 | Offensive Blow | 破势一击 |
| Defensive Blow | 守势一击 | Last Stand | 背水一战 |
| Dual Weapon Skills | 双兵器精通 | Concentration | 凝神 |
| Shock | 震慑 | Chain | 锁链术 |
| Containment | 禁锢术 | Binding Talisman | 束缚符 |
| Brain Storm | 神识风暴 | Soul Resonance | 灵魂共鸣 |
| Spiritualism | 通灵术 | Summon Dead | 召唤亡灵 |
| Corpse Exploder | 尸爆术 | Parasite | 寄生蛊 |
| Poison Cloud | 毒雾 | Vitality | 生生不息 |
| Magic Immunity | 魔法免疫 | Physical Immunity | 物理免疫 |
| _Blank_ | （空） | | |

下面 12 个，分支库在同一个技能编号上放的是它自己的另一个技能，名字对不上官方技能（括号里是分支的名字），所以用我们的翻译：

| 英文 | 中文（分支的名字） | 英文 | 中文（分支的名字） |
|---|---|---|---|
| Asteroid | 天降陨石（天之怒火） | Crushing Wave | 碎浪击（魔魂天咒） |
| Dark Soul Prison | 幽魂牢笼（黑暗囚笼） | Defensive Mastery | 防御精通（苍龙护体） |
| Dragon Blood | 龙血诀（激励） | Fatal Blow | 致命一击（复仇之剑） |
| Magic Combustion | 魔力燃烧（旋龙幻杀） | Mass Beckon | 群体狮子吼（吸气魔吼） |
| Searing Light | 灼目圣光（大圣召唤术） | Seismic Slam | 震地锤（天雷锤） |
| Storm | 风暴术（混元掌） | Tornado | 旋风术（魔光盾） |

另有 6 个技能在 `translations.json` 里写了，结果和分支的名字一样。另有 5 个「强化」技能按前缀规则得出：强化十方斩、强化铁布衫、强化移花接木、强化百花盛开、强化阴阳法环。

**物品**：

| 英文 | 中文 | 英文 | 中文 |
|---|---|---|---|
| Gold | 金币 | Fame Point | 声望点 |
| Contribution Point | 贡献点 | Commoner Outfit (M) / (F) | 布衣（男）/（女） |
| Talon Staff Of A'Ryong | 阿龙爪杖 | Divine Blade Of Judgement | 神裁之刃 |
| Valkyrie Blade of Reckoning | 女武神·清算之刃 | StormCaller The Sky Blade | 唤雷·天穹之刃 |
| Lifebinder The Ancient Healer | 远古医者·缚命杖 | Crescent Moon Cry of the Fallen | 新月·堕者之泣 |
| Chaotic Heaven Blade 2 | 混沌天刃（二） | Janitors Dual Blade | 清道夫双刃 |
| War Thurible | 战魂香炉 | Penance Thurible | 赎罪香炉 |
| Censorship Thurible | 审判香炉 | Petrichor Thurible | 雨霖香炉 |
| Royal Horse Armour | 皇家马铠 | Blue Dragon Armour | 青龙马铠 |
| Flame Ring | 烈焰戒指 | Heal Ring | 治愈戒指 |

**怪物**：

| 英文 | 中文 |
|---|---|
| Sabuk Flag | 沙巴克旗帜 |
| Tornado | 龙卷风 |
| Undead Soul | 不死魂灵 |
| Cursed Doll | 诅咒人偶 |
| Terracotta1–4 | 兵马俑·甲 / 乙 / 丙 / 丁 |
| TerracottaSub | 兵马俑副将 |
| TerracottaBoss | 兵马俑统领 |

**NPC**：Chief Yonghyeon 族长容贤。

联网查过的资料：

- https://wiki.biligame.com/fzzl/%E5%88%86%E7%B1%BB:%E6%8A%80%E8%83%BD
- https://sites.google.com/view/evanandmir/navigate/skills

这些资料里没有找到上面这些名字的国服叫法。

## 属性和类型的中文名

数值、类型、标志这类名字（属性 `Stat`、技能类型、物品类型等）不在上面的对照表里，写在 `ServerCore/wwwroot/js/i18n-db.js` 的 `DB.enums`。

同一类里每个中文名必须唯一，否则下拉框里会出现两个一样的选项（2026-12-25 修过一次：火焰攻击和火焰抗性都叫「火焰」）。

改名后用下面的检查确认没有重名：`DB.enums` 每一类的值去重后数量不变。

### 怪物外观（`MonsterImage`）

2026-12-25 重做。原来的表是按**数字**对上的：分支的枚举从 1 开始顺序编号（守卫 = 1、鸡 = 2……），上游改过编号（守卫 = 36），结果上游的守卫显示成分支第 36 项「八角虫」，几乎整张表都错开了。现在按**名字**对：

1. 分支编号 N → 分支的英文名 → 上游同名的值，沿用分支的中文名；
2. 用官方数据库核对：每个外观被哪些怪物用、那些怪物的中文名（`data/names-zh.json`），241 个用到的外观里 225 个一致；不一致的（非宠物、只有一个怪物用）改用怪物的名字，例如 TaintedTerror 改为「魔石守护神」；宠物外观（`Companion_*`）保留分支的宠物名；
3. 分支拼错的两个按上游拼写对上：WasHatchling → WaspHatchling「跳跳蜂」，IcySpiritSolider → IcySpiritSoldier「冰魄鬼卒」；
4. 还剩 60 个两边都没有中文名，按已有叫法自己翻译（诺玛 = Numa、沃玛 = Uma、半兽 = Oma、多脚虫 = Mutant Flea、沙巴克 = Sabuk）。看不出是什么怪的写成「SD 系列怪物 4」「63 系列怪物 1」这种，不编造；
5. 重名的两个改开：WhiteBone「白骨骷髅」（骷髅是 Skeleton），Companion_Pig「宠物小猪」。现在怪物外观每个中文名也唯一。

### 技能（`MagicType`）

同样的问题：上游把分支的一些技能挪了编号，按数字对上的中文名错了位（FireBounce 显示「透心链」、AugmentDestructiveSurge 显示「旋风斩」）。另有一批是直译（「头脑风暴」「四轮」「新月」）。现在一律用游戏里这个技能的名字：官方 `MagicInfo` 每条记录有技能类型和英文名，英文名在 `data/names-zh.json` 的 `magic` 里有中文名（对上 190 条，原来 48 条不一致）。分支挪走的名字回到自己的值上（SwirlingBlade「旋风斩」、RayOfLight「透心链」等 13 个）。原来就没有中文名的 4 个：DragonBreath「神灵守护」（分支代码里的注释），火鸟专用的 IgyuScorchedEarth「火鸟焦土」、IgyuCyclone「火鸟旋风」、Qierbian「Qierbian 地面双击」（按效果起名）。

其它类型（物品类型、技能系别、怪物标记、NPC 对话类型）两边同一编号名字不同的地方也查过，中文名都跟着名字走，没有错位。

### 任务名

任务是按编号从分支库取中文名的，分支自己的任务名就是半中半英（「固化的毒药 Pt. 1」，Curing 被理解成「固化」），按编号还把「Hunting for Haylee's Key」对成了大卫那条。18 个任务名写进 `translations.json` 的 `quest`（解毒（一）、粉碎遗骸（一）、坠入黑暗（一）、收复石阁庙（一）——石阁庙是 Carved Stone Tomb 在地图表里的名字、寻找大卫的钥匙、寻找海莉的钥匙）。还剩的英文只有通行写法：PVP、Boss、罗马数字。
