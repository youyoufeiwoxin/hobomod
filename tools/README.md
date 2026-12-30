# modkit 样板（把内容数据化：JSON → 校验 → 部署 → 热重载）

这是我们全部内容管线的「傻瓜命令行」：packs/ 改 JSON → `modkit.py check` → `modkit.py deploy`，游戏里按 mtime 热重载（不用重启）。

## 文件
- `modkit.py`：check / deploy / pull / new / clone / list / icon / test（路径可用环境变量覆盖，见下）。
- `hobojson.py`：HoboEX 对话/任务 JSON 的校验器（modkit check 会调用它）。
- `packs/`：
  - `spellbook/spells.json`、`spellbook/sections.json`（法术 8、神秘页分区 2）
  - `alchemy/alchemy.json`（炼药：材料 7、配方 11）
  - `items/items.json`（chef_mod 的物品库：消耗品 34 / 材料 18 / 装备 1 / 商店 7 / 配方 5）
  - `dialogues/*.json`（21 个对话文件：npcArchetype + entryOptions 树）
  - `quests/*.json`（24 个任务文件：questID / nodes / nextNodeIDs）
  - `furniture/furniture.json`（HideoutInterior 克隆：id / templateId / title / description / bundle / prefab / fix）

## 用法
```
python modkit.py status           # packs vs 各副本：一致/不一致/谁新（漂移检测）
python modkit.py check            # 校验 packs 全部（含 hobojson validate：条件/动作类型、changes=8、firstNodeID…）
python modkit.py deploy           # packs → 数据目录（插件 mtime 热重载）
python modkit.py deploy --build   # 再跑 dev_all --no-restart 编译 C#
python modkit.py pull             # 反过来：02_源码/chef_mod_dev（build_*.py 生成的）→ packs
python modkit.py new spell calm2 安神咒2 30 8 "士气 +20 · 持续 2 分钟" --effect tempstat:Morale:20:120
python modkit.py new recipe 1353 383 383 480 "清醒" 90
python modkit.py new furniture 1401 472 新锅 "说明" --bundle cauldron.bundle --prefab Cauldron --fix cauldron
python modkit.py new dialogue ub_new.json Hobo_Chef UB_NEW_1 "你好。"
python modkit.py clone item 1300 1353 新名字 --icon x.png
python modkit.py list spells|recipes|sections|items|dialogues|quests|furniture
python modkit.py icon check
python modkit.py icon place <src.png> <文件名> [--id N]
python modkit.py test            # 静态冒烟
python modkit.py test --game     # 进游戏冒烟（restore 存档 → relaunch → 查日志 → 收尾）
```

## 环境变量（不是我们机器上的话）
- `HOBO_ROOT`：默认 = 脚本所在目录（里面有 `packs/`）。
- `HOBO_PLUGIN_DATA`：deploy 目标目录（默认 `./deploy`）。
- `HOBO_GAME_DIR`：游戏根目录（有的话会一起同步到 HoboEX/mods/chef_mod + 图标目录）。
- `HOBO_MOD_DIRS`：额外的 chef_mod 目录（`;` 分隔）。

## JSON 结构（速览）
- `spells.json`: `{ spells: [{ Id, Name, IconFile, Cost, Cooldown, Hint, LearnFlag?, Effect: { type: tempstat|addstat|zero|teleportanchor, stat?, amount?, seconds?, stats? } }] }`
- `sections.json`: `{ sections: [{ id, title, layout, source: spells|recipes|entries, entries?: [...] }] }`
- `alchemy.json`: `{ materials: [{id,name}], recipes: [{ a, b, c, result, note, func, dur }] }`
- `items.json`: `{ consumables, scraps, gears, shops, recipes }`（consumables 的 `changes` 必须正好 8 条；`iconPath` 是 `assets/icons/xxx.png`）
- `dialogues/*.json`: `{ dialogues: [{ npcArchetype, entryOptions: [option…] }] }`，option = `{ id, text, color:"#FF9EC4", conditions, actions, reactions: [{ id, text, options: [...] }] }`
- `quests/*.json`: `{ quests: [{ questID, questTitle, isAutoStart, isPermanent, firstNodeID, nodes: [{ id, nextNodeIDs, ... }] }] }`
- `furniture.json`: `{ furniture: [{ id, templateId, title, description, bundle?, prefab?, fix? }] }`（`templateId` 是原版 ItemDatabase 里的家具 id，克隆它；`fix:"cauldron"` 才走炼药锅那套 shader/碰撞修复）

说明：这些 schema 是配我们自己的 C# 读端（HoboSpellbook 的 SpellPlugin/SpellPage、HoboAlchemy、HoboCore Registry）的；想拿去给 HoboEX 用要自己对一遍字段。HoboEX 的 items/options/quests 字段就是 HoboEX ModMaker 的导出格式。
