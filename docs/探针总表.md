# 探针总表（v2.47）

> 三条 dev 命令通道 + 测试链。写脚本用 `04_工具/hobo.py`（`hobo.dev(...)` / `hobo.spell(...)` / `hobo.alchemy(...)`），别每次现写。

## 通道别发错
| 通道 | 文件 | hobo.py | 宿主 |
|---|---|---|---|
| dev | `BepInEx/plugins/HoboDevTools/cmd_in.txt → cmd_out.txt` | `hobo.dev("...")` | HoboDevTools.DevBehaviour 轮询（0.4s） |
| spell | `BepInEx/plugins/HoboSpellbook/spell_cmd.txt` | `hobo.spell("...")` | SpellBehaviour.PollTestCmd（0.3s） |
| alchemy / probe | `BepInEx/plugins/HoboCore/cmd_in.txt → cmd_out.txt` | `hobo.alchemy("...")` | HoboAlchemy 里 `HoboCore.Dev.Tick()` 轮询 |

## 1. HoboDevTools（hobo.dev）
- 通用：`state` `tp x y z` `pos` `gb <key> <int>` `gn <key> <int>` `give <id> [n]` `take <id> [n]` `sheet` `save` `lock on|off` `heal` `quest <q> <node>` `rep <arch> <v>` `find <sub>` `choose <i>` `dump`
- `talk [arch]`：遍历全场 `ITalkable`（MonoBehaviour 的 TryCast），打印所有 archetype，并调 `AIManagerServer/AIManagerClient.StartConversation` 直接开对话。—— 找「附近有谁」的原版探针。
- 探针（v2.45/46 加）：
  - `area`：从 `plugins/HoboCore/bundles/area_test.bundle` 载 `AreaTest` 实例化到玩家头顶 150m，返回 `tp` 坐标；`areadio`：相机/渲染器/材质/网格/`isVisible` 诊断。
  - `areafront` / `cubefront` / `bundlefront <bundle> <asset>`：近处实例化对比用。
  - `probestate`：列相机（位置/朝向/targetTexture/occ/fov）+ 找 `CubeFront(probe)` 等对象。
  - `layers`：全场 Renderer 按 Unity 层计数 + 每层样例名（排查层剔除）。
  - `npcprobe`：自定义 archetype 3100「老陈」+ 自造 FMC_Map → `GUIManager.Instance.CreateGUIConversation(tk, true, false, false)` 开原版对话 UI（v2.46）。

## 2. HoboSpellbook（hobo.spell）
- `cast <i>` `mana <f>` `wheel open|close` `hover <i>` `state`
- 探针：`hud`（HUD 层级转储 `DumpHud`）、`tabs`（页签转储）、`uidump [name]`（UI 树转储）、`ray [frames]`（射线诊断）、`bar [frames]`（MouseBarrier 诊断）。

## 3. HoboCore 通用 `probe`（走 alchemy 通道：hobo.alchemy("probe ...")）
不写死游戏类型，反射读 `Assembly-CSharp`（interop）：

| 命令 | 作用 | 实测样例 |
|---|---|---|
| `probe types <子串>` | 在 Assembly-CSharp 里按名字找类型 | `probe types FMC_` → 12 types: Game.FMC_Condition Game.FMC_Map ... |
| `probe fields <类型>` | 列 interop 字段（属性）+ 方法名 | `probe fields Game.FMC_Map` → isHobo:Boolean firstIndx:Int32 reacts:List`1 opts:List`1 ... AfterDeserialize |
| `probe statics <类型> [名字子串] [max]` | 读静态字段/属性值（Dictionary/List 展开 kv，max 默认 12） | `probe statics Game.ArchetypesManager` → archetypes = Dictionary`2 count=170 ; defaultArchetypeInfo = ArchetypeInfo |
| `probe obj <类型> [n]` | `FindObjectsOfType<T>(true)` 找活实例并 dump 字段 | `probe obj Game.ConversationManager 1` → instances=1 #0 {transform=GameManagers ... name="GameManagers"} |
| `probe scene <名字子串>` | 列场景里名字匹配的 GameObject（带父链） | `probe scene Canvas` → 16 go: StreetAtlas.Canvas ; AlchemyCanvas ; ... HUDCanvas |
| `probe roots` | 列活动场景根对象 | `probe roots` → scene Main roots=25: LoggingManager ; UniversalGameManager ; ... |
| `probe dict <Type> <staticDictField> <key>` | 取静态字典某项并 dump 属性 | `probe dict Game.SpawnItemTableDatabase tablesShop Anatoly` |
| `probe tree <名字> [depth] [maxNodes]` | 列 GameObject 子树（[off] 标记；根节点附组件/网格/材质） | `probe tree HUDCanvas 2 40` |
| `probe comps <名字>` | 列名字匹配对象的组件 | `probe comps HUDCanvas` |

类型名可写全名（`Game.FMC_Map`）或短名（`FMC_Map`）。
限制：`probe obj` 只对 `UnityEngine.Object` 派生类型（MonoBehaviour/ScriptableObject）有效，纯 C# 对象（如 InsiderNPCNormal）找不到。（v2.48 起 Il2Cpp Dictionary 的 kv 展开已修，走 GetEnumerator/MoveNext/Current 反射）

## 测试链
`testsave.py restore cauldron_test3` → `relaunch_sp.py`（build+cp HoboSpellbook/HoboDevTools、启动、continue、lock on、开 Inv 书）→ `hobo.py`（`mystic/section/cell/row/page/shot/log/alchemy/spell/dev/wheel/waitlog`）。收尾 `taskkill //F //IM HoboRPG.exe` + `testsave.py restore cauldron_test3`。

## 已知答案（探针抓出来的）
- 游戏是 URP（`probe statics` 拿不到这个——是 `GraphicsSettings.currentRenderPipeline`）；内置 Standard 材质不画，要自写 URP 兼容 shader。
- `Character.GlobalNums` 存盘后重启不恢复 → per-save 文件（`HoboCore.SaveScope.WorldKey()`）。
- 开书第一下点击被 `EventSystem/Canvas/MouseBarrier` 吃掉。
- `FMC_Option` 无无参 ctor；`FMC_Map.AfterDeserialize()` 遇到 `nextIndxs == null` 抛 NRE。
- 读档后 `dev talk`/`npcprobe` 能直接起原版对话；对话树可完全由 C# 构造、由 `GetConversationFromFile` 前缀返回。
