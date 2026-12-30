# 《无人认领》MOD 开发套件 · Hobo Tough Life

Hobo Tough Life（1.20.010）的 MOD 源码 + 内容数据 + 内容工具。基于 BepInEx 6（IL2CPP）+ Harmony，.NET 6。

建议阅读顺序：本页 → `tools/README.md`（改内容）→ `docs/dev-notes.md`（踩过的坑）。

- 文档站：<https://youyoufeiwoxin.github.io/hobomod/>
- 下载（编译好的插件）：<https://github.com/youyoufeiwoxin/hobomod/releases>


## 目录

| 路径 | 内容 |
|---|---|
| `src/HoboCore` | 公共库：`JsonData` 热重载 / `BundleLoader` / `Registry` 家具注册 / `UIFactory` UGUI 组件（Panel/Button/Slot…）/ `HookRegistry` Harmony 集中登记 / `Feature` 报错边界 / `StateFile` 原子写 / `Dev` 文件命令通道 / `Probe` 反射探针 |
| `src/HoboAlchemy` | 炼药：炼药锅（HideoutInterior 家具）+ 三槽炼药 UI + 药水效果 |
| `src/HoboSpellbook` | 法术书：法术 / 神秘页分区 / 轮盘 / HUD 法力条 |
| `src/HoboAccessorySlot` | 饰品槽：额外饰品/载具槽位 |
| `src/HoboDevTools` | 开发探针（独立插件，不依赖 HoboCore）：NPC 对话探针 + devctl 文件命令通道 |
| `packs/` | 内容真源 JSON：`spellbook/`（法术、分区）`alchemy/`（配方）`items/`（物品库+商店）`dialogues/`（对话）`quests/`（任务）`furniture/`（家具） |
| `tools/` | `modkit.py` 内容命令行（check/deploy/pull/new/clone/list/icon/status/test）、`hobojson.py` 对话/任务 JSON 构造器 + 校验器 → `tools/README.md` |
| `docs/` | `dev-notes.md`（开发错题本：IL2CPP/HoboEX 踩坑）、`probe-commands.md`（探针总表）、Pages 首页 `index.md` |

## 构建

前置：.NET 6 SDK；游戏本体 + BepInEx 6（IL2CPP）已安装；`BepInExDir` 指向你的 `BepInEx` 目录（环境变量或 `-p:BepInExDir=...`，默认 `D:\SteamLibrary\steamapps\common\Hobo Tough Life\BepInEx`）。

先编译 **HoboCore** 并把 dll 拷到 `BepInEx/plugins/HoboCore/`（其它插件引用它），再编译其余插件：

```powershell
dotnet build -c Release src/HoboCore/HoboCore.csproj -p:BepInExDir="D:\你的游戏目录\BepInEx"
# 把 bin/Release/HoboCore.dll 拷到 BepInEx/plugins/HoboCore/HoboCore.dll
dotnet build -c Release src/HoboSpellbook/HoboSpellbook.csproj -p:BepInExDir="..."
dotnet build -c Release src/HoboAlchemy/HoboAlchemy.csproj -p:BepInExDir="..."
dotnet build -c Release src/HoboAccessorySlot/HoboAccessorySlot.csproj -p:BepInExDir="..."
dotnet build -c Release src/HoboDevTools/HoboDevTools.csproj -p:BepInExDir="..."
```

各插件的 dll（以及同目录的 png 贴图）放进 `BepInEx/plugins/<插件名>/`。`HoboCore/data/*.json` 是内容数据（见下）。

## 改内容（不碰 C#）

`packs/` 是唯一真源：改 JSON → `python tools/modkit.py check` → `python tools/modkit.py deploy`（拷贝到 `HoboCore/data` 和 chef_mod 目录，游戏按 mtime 热重载）。命令、JSON schema、环境变量见 `tools/README.md`。

## JSON 字段说明（HoboEX）

items / dialogues / quests 的字段是 HoboEX ModMaker 的格式：对话 = `dialogues[].entryOptions` 选项树（conditions/actions/reactions），任务 = `quests[].nodes` + `nextNodeIDs`，物品 = `consumables/scraps/gears/shops`（consumable 的 `changes` 必须正好 8 条）。写错了 `tools/hobojson.py validate` 会抓。

## 许可 / 声明

- 本仓库代码与内容采用 MIT 许可（见 `LICENSE`）。
- **不含**游戏本体、原版资源、反编译产物或原版数据导出；需要自备游戏与 BepInEx。
- 与 HoboEX（另一个 MOD 框架）无隶属关系；数据格式按其 ModMaker 约定。
