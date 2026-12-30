# HoboAlchemy 0.1.0（炼药插件 · 第一个 HoboCore 使用者）

## 干什么
1. 启动后（等 `ItemDatabase.items` 就绪）用 HoboCore 加载 `cauldron.bundle` 里的 `Cauldron` prefab，克隆原版 472 生锈的锅 → 注册新家具 **1400 炼药锅**（名字/描述已改，模型换成我们的）到 `ItemDatabase.items`
2. 按 **F8** 开关炼药界面（UGUI）
3. 三个格子点击循环切换材料（列表来自 `HoboCore/data/alchemy.json`），点「熬制」：
   - 检查背包材料（`Character.Instance.GetCountOfItemFromInventory`），不够就提示
   - 扣材料（`Character.Instance.RemoveItem`）
   - 三槽无序匹配 `recipes`（排序后比较），匹配不到出 `fail`（不明药水）
   - 产物 `ItemDatabase.GetItem(res,1,false,true)` → `Character.Instance.AddItemToInventory`
4. 成功配方记进 `alchemy_known.json`（插件目录），不重复

## 数据：`BepInEx/plugins/HoboCore/data/alchemy.json`（改完热重载，不用重启）
```json
{ "materials":[{"id":383,"name":"草药"}, ...],
  "recipes":[{"a":383,"b":383,"c":480,"result":346,"note":"..."}],
  "fail": 360 }
```
- v0.1 的 result 先用原版现有物品跑通流程（康普茶/抗生素/治疗药膏/旋涡），fail=涂料稀释剂
- 正式 9 种药水（1341–1350）的物品数据 + 图标 + 规则型 hook 还没做，下一步补

## 构建 / 部署
```
cd 02_源码/HoboAlchemy && dotnet build -c Release
复制 bin/Release/HoboAlchemy.dll → BepInEx/plugins/HoboAlchemy/
复制 bin/Release/HoboCore.dll    → BepInEx/plugins/HoboAlchemy/ (HoboCore 也要在 plugins/HoboCore/)
复制 alchemy.json → BepInEx/plugins/HoboCore/data/
```

## 状态
- 已编译通过、已部署，**未进游戏实测**
- 缺口：HideoutInterior 的 title/description 可能会被 `StringsManager_LanguageChanged` 重置（HoboEX 是用 customStrings 注入解决的）——待实测确认
- 缺口：家具能不能在装饰界面里出现 / 放下来后能不能交互，未测
- 缺口：F8 和别的插件冲突未查
