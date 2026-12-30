# HoboCore —— 公共插件库（v0.1.0）

目的：把各插件重复的东西（AssetBundle 加载、JSON 热重载、家具/物品注册、UI 组件、Harmony 登记、日志/目录约定）抽成一个类库，新玩法只写业务逻辑。

约定：**API 只增不改（semver）**；玩法插件之间不互相引用（只引用 HoboCore）；需要跨插件调用走反射（例：HoboAlchemy 通过反射找 HoboSpellbook.ManaApi）。

## 部署
- `BepInEx/plugins/HoboCore/HoboCore.dll`（类库，不是 BasePlugin，靠引用它的插件加载）
- `BepInEx/plugins/HoboCore/data/*.json` —— 玩法数据，**改完自动热重载**（按文件 mtime）
- `BepInEx/plugins/HoboCore/bundles/*.bundle` —— AssetBundle（现在有 cauldron.bundle、area_test.bundle）

## API（namespace HoboCore）
| 类 | 方法 | 说明 |
|---|---|---|
| `Core` | `Core.Init()`, `Core.Log`, `Core.DataDir`, `Core.BundleDir`, `Core.SelfCheck()` | 初始化 / 日志 / 目录 / 启动自检 |
| `BundleLoader` | `Load(bundle)`, `LoadAsset(bundle, name)`（返回 UnityEngine.Object）, `LoadGameObject(bundle, name)`, `ListAssets(bundle)`, `UnloadAll()` | AssetBundle 缓存加载 |
| `JsonData` | `Get<T>(fileName)`（mtime 变了自动重读）, `Invalidate(file)`, `InvalidateAll()` | JSON 数据热重载（解析失败保留 last-good） |
| `Feature` | `Safe(name, ()=>{...})`, `IsEnabled(name)`, `Disable(name, why)` | 报错边界：异常自动计数，同一模块累计 ≥8 次自动禁用；`features.json` 可关模块（热重载） |
| `StateFile` | `Save(file, data)`, `Load<T>(file)` | 状态文件原子写（.tmp→替换，旧文件 .bak）+ 版本号 `{"v":1,"data":…}` + 读失败回退 .bak |
| `Dev` | `Register(name, args => string)`, `Tick()`（插件 Update 里轮询 `BepInEx/plugins/HoboCore/cmd_in.txt`，结果追加 `cmd_out.txt`） | 文件命令通道（devctl） |
| `Registry` | `RegisterHideoutClone(newId, templateId, title, desc)` → 克隆原版 HideoutInterior 塞进 `ItemDatabase.items`（**id 已被占用会 WARN**）；`SetHideoutModel(item, prefab)` | 家具注册 |
| `UIFactory` | `NewCanvas/NewScaledCanvas`, `Rect/RectOn/RectAnchored`, `Bg/Img/Text/SpriteFile`, **`Panel/Button/Slot`**, `NotifyItem`, `AddInteracto/RemoveInteracto` | UGUI/TMP 组件库（字体用 HUD 的 TMP 字体资源） |
| `HookRegistry` | `ApplyAll(harmony, asm)`, `Status()` | Harmony patch 集中登记：逐个 try/catch，记录 目标方法/失败原因/程序集版本；失败记 **WARN 跳过** |
| `SaveScope` | `WorldKey()` | 当前存档 GUID（per-save 文件命名） |
| `Probe` | dev 命令 `probe types/fields/statics/obj/scene/roots/tree/comps/dict ...` | 运行时反射探针 |

## 注意（IL2CPP interop 的坑）
- 游戏类型在 **`Game`** 命名空间：`Game.BaseItem`、`Game.HideoutInterior`、`Game.ItemDatabase`（不是全局命名空间）
- interop 的 `HideoutInterior` 暴露的是 `GameObject prefab` 属性（没有 `modelPrefabs` 列表）
- `AssetBundle.LoadAsset` 要显式泛型：`b.LoadAsset<Object>(name)`
- csproj 需引用 `UnityEngine.AssetBundleModule.dll`（interop 目录）
- TMP 文本必须放到子物体（同一 GameObject 已有 Image 时 `AddComponent<TextMeshProUGUI>()` 返回 null）—— `UIFactory.Text` 已处理

## 用法示例
```csharp
using HoboCore;
Core.Init();
var prefab = BundleLoader.LoadGameObject("cauldron.bundle", "Cauldron");
var item = Registry.RegisterHideoutClone(1400, 472, "炼药锅", "…");
Registry.SetHideoutModel(item, prefab);

// Harmony：所有 patch 类集中登记（没打上只 WARN，不抛）
HookRegistry.ApplyAll(new Harmony("my.plugin"), typeof(MyPlugin).Assembly);

// 面板 / 按钮 / 格子
var panel = UIFactory.Panel(root.transform, "MyPanel", new Vector2(0, 0), new Vector2(0, 1), new Vector2(14, -50), new Vector2(172, 66), color);
var btn = UIFactory.Button(panel, "Go", new Vector2(0, 1), new Vector2(0, 1), new Vector2(8, -8), new Vector2(40, 40), color, () => { /* onClick */ });
```

## 已完成
- P0：`Core.SelfCheck()`（Unity/游戏/BepInEx 版本 + interop 类型 + features 开关）、`Feature` 报错边界、`JsonData` last-good、`StateFile` 原子写 + .bak + 版本
- P1：`Dev` 文件命令通道（devctl）、`04_工具/dev_all.py` 一键构建部署、自测清单（regression）
- P2 §8 分层：插件之间零引用（只引用 HoboCore；跨插件走反射）
- P2 §9 UIFactory：`Panel/Button/Slot/RectOn/RectAnchored`（v2.69 加）+ 原版风格套件（NewScaledCanvas/Img/SpriteFile/NotifyItem/AddInteracto）；HoboAlchemy 44 处 + HoboAccessorySlot 已用
- P2 §10 HookRegistry：HoboAlchemy + HoboSpellbook 走登记表（v2.69 起），失败 WARN 跳过，记录目标/程序集版本
- P2 §11 开源/社区：**群内分享包已发**（`07_分享给群友/10_HoboCore_SDK` 源码+示例 等 7 个子包，2026-12-30）；公开 GitHub 仓库未做

## 尚未做的（下一步）
- UIFactory 还没在 HoboSpellbook 里全面采用（那边是自绘的 788×947 书页，等大改 UI 时再换）
- `HookRegistry` 不覆盖 HoboDevTools（分享包里的独立探针插件不引用 HoboCore）
- P2 §11 公开开源仓库（群内分享包已发，GitHub 版不排期）
