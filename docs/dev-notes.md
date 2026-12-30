# 开发错题本（踩过的坑 · 防再犯）

> 用法：新坑当场记一条：现象 → 根因 → 规则。写代码/写 JSON 前扫一眼规则。

## A. HoboEX / 数据字段

### A1. GiveRecipe 的配方 id 放错字段 → 学成 0 号配方
- 现象：万加对话点了"安神草药"后，学到的不是配方 202，而是别的配方。
- 根因：HoboEX 源码 `Character.Instance.AddRecipe((uint)action.value, true, true)` —— 读的是 **value**。我们写成了 `{type:"GiveRecipe", key:"202", value:0}`。
- 规则：**GiveRecipe 用 value=配方id，key 留空**。hobojson 的 give_recipe() 已修，校验器也加了规则（value<=0 直接报错）。
- 相关：GiveItem 用 key=物品id、value=±数量；GiveRecipe 恰好相反。

### A2. SetGlobalBool 遇到不存在的 key
- 现象：日志 `SetGlobalBool native failed (Key might be missing). Attempting manual injection...` 然后成功。
- 规则：这是 HoboEX 的正常兜底，不是 bug；新 flag 第一次为 1 时会看到这行，不用管。

### A3. 原版任务的 QuestNode 条件 & 强推节点
- 规则1：`QuestNode` 条件 key 格式 `任务ID.节点ID`（如 `Vortex.Bigas4`），语义 = 当前 inProgressNodes 里有这个 id；**挂在原版任务上实测有效**。
- 规则2：想强推原版任务到某节点，**不要**用 `Node_ToProgress(quest,node)`（实测会把该节点直接标 done 并前进到下一个）。要**直接改 `qi.inProgressNodes`**（清空后 Add 目标节点）。
- 规则3：分支点要以原版 quests JSON 的 qnodes/opts 为准：Vortex 的"交付 2 包 Vortex"对话在 **Bigas4**（aC, arch Hobo_Bigas, optIndxs 28），Ceka2 只是等待交付节点。设计稿曾写错成 Ceka2。
- 规则4：TotalniTrauma2 的 Libor2 节点 id 正确；原版奖励串核对：`questdone_TotalniTrauma2.Libor2_1`、`timer_LiborVyhulilVortex_200`、`itemreal_574_-1`。

### A4. 消耗品 `changes` 必须 8 条
- 现象/规则：少于 8 条 HoboEX 会 IndexOutOfRange；多于 8 也不对。用 zero8() 补齐。
- influence 枚举(Consumable.ParameterType)：8 Health…10 Morale…15 Toxicity、16 Inebriety…；typeChange：1 Buff / 2 Primary / 3 Secondary / 4 Normal。士气=10 type2；毒性=15 type3；醉意=16 type3；FaithBuff=2 type1 value1。

### A5. 淡茶配草药不合设定；饰品数值偏小气
- 规则：配方材料要经得起常识（草药+伏特加=药酒 > 草药+淡茶）；数值参考原版或 xinghe（魅力可到 +40）别再给 +1。

## B. 游戏运行时 / 互操作（Il2Cpp）

### B1. Character.GetParameter() 返回 BaseParameter 代理，强转 ParameterNormal 会炸
- 规则：用 `bp.TryCast<ParameterNormal>()`，不要 `(ParameterNormal)bp`。

### B2. 持久化不能依赖 Character 的 GlobalNum/GlobalBool
- 现象：重启后 `GetGlobalNum("UB_AccSlot0")` 读回 0，属性加值也丢了。
- 规则：槽位这种插件状态写自己的 `slots_state.txt`（插件目录）；别指望游戏 global 数值能活过重启。

### B3. 传送：要动 `PlayerManager.Instance.transform`
- 现象：`Character.Instance.transform.position = …` 改了没反应（它的 position 是 0,0,0）。
- 规则：用 PlayerManager.Instance.transform.position（HoboEX 的 TeleportManager 也是这么做的）。

### B4. 属性面板的"装备加成 +N 显示"用游戏自己那套
- 规则：`GUIManager.Instance.gUISheet.invmanager.dictFinalValues[参数]=值` + `ActualizeDeltas()`；详情卡用 `GUISheetItemDetail.Show(item)` + `Content.gearGameObject` 切 gear 样式 + `parametersGear[i].SetValues(...)`；用完记得把改过的（gearImgSmell/gearDurabilitySlider）恢复，别弄坏原版装备卡。

### B5. 我们的 UI 挂在游戏 UI 下（courageSlider），不是独立 Canvas
- 规则：独立 overlay Canvas 会被游戏 GUISheet 盖住（sortingOrder 要极大/overrideSorting 才行，实测一度仍被盖）；挂到 `GUIManager.Instance.gUISheet.invmanager.courageSlider.transform` 下就能跟着书本滑入动画走。
- 注意 RectTransform 的 pivot（0,1）是左上角：`rt.position` 是 pivot 点不是中心；要算中心用 `TransformPoint(rect角)` 取中点。

### B6. 原版 NPC 不一定有独立 ITalkable 对象
- 旧糖厂三人：通过「乞丐收容所」菜单（场景交互物：黑色小帐篷）进入对话，不是各自独立 ITalkable；他们实体在帐篷里/脚底下（帐篷在传送点 (-277.67,-62.3,116.999) 下方坡上，要走下坡到帐篷前 E）。
- 教训：不能凭"名字扫描找不到"就断定 NPC 不存在。

## C. 工具链 / 自动化

### C1. 全局模拟键鼠（keybd_event/mouse_event）会打到用户当前焦点窗口
- 现象：发 W 走路时把 w 打进了用户的输入框；转视角时把 Windows 开始菜单点出来了。
- 规则：**禁用 OS 级键鼠模拟**。改用插件内文件命令通道 `devctl`（写 cmd_in.txt → 插件 Update 轮询执行 → cmd_out.txt）。

### C2. 不要用 F1~F12 当调试热键（HoboEX 已占）
- HoboEX 配置：F1 保存传送点、F2 暂停时间、F6 快速存档、F10 关对话、F11 快速堆叠。
- 规则：调试热键用 Ctrl+数字；或干脆用 devctl 命令。

### C3. devctl 同类命令重复发会被忽略
- 现象：连发两次 `pos`，第二次超时。根因：`_lastCmd` 判等把相同文本当"没变"。
- 规则：已去掉 `_lastCmd` 判断（文件执行后清空，下次同内容也算新命令）。

### C4. 进游戏/启动游戏时别闪用户屏幕
- 教训：Steam 启动的全屏窗口在加载阶段就显示了，按窗口标题去"抓到就最小化"来不及；直接 exe 藏在另一个桌面(CreateDesktop+CreateProcess lpDesktop)成功过一次但不稳定（依赖 Steam 状态，有时进程秒退）。
- 现状：**不主动启动游戏**；让用户自己开。插件内 `continue` 命令（CheckContinueButton() → OnClickContinue()）可在主菜单最小化状态下直接进存档，不用按回车。

### C5. 模拟键鼠的"选区"没作用在游戏窗口上
- 规则：`uitest.focus()` 用 Alt 键小技巧（keybd_event ALT down → SetForegroundWindow → ALT up）才能抢到前台。不过 C1 之后已不需要。

## D. 流程

### D1. 不要每一步都逐条游戏内实测
- 教训：整条测一遍成本高、易被环境卡住；成功率高的东西（同类机制已验过的选项/数值）不必重复验。
- 规则：新机制第一次用时测一次；之后同类只跑 `hobojson validate` + 抽查关键字段；挑高风险点（新 action 类型/new 条件/新 hook 点）才实测。


### D2. 新做的任务「在任务树里是空的」——登记漏了四处
- 现象：皮条客 4 任务 / 冰毒供应商 / 克拉肯之后 5 任务做出来后，任务树点开只有一行「说明」，没有「内容」和「对话分支条件」；内容总览的「任务对话全文」里也没有这几段对话。
- 根因（四处登记各漏各的）：
  1. 任务树面板的「内容」来自 `quest_details.json`（只有原版 294 条）和 `build_quest_tree_v2.py` 里的 `OURS_TEXT`（只有一行）；我们的任务节点日记没进 `DATA.details`。→ 已改成 build_quest_tree_v2.py 把 `content_data.json` 的 `quests[].nodes` 并进 DATA.details（note=第一条，more=其余）。
  2. `build_our_branches.py` 的 `FILE2Q` 是「一个 options 文件 → 一个任务」；拆成多任务后分支条件全堆在第一个任务上，其余任务面板一条都没有。→ 已改成按选项 id 前缀再分一次（见 AGENTS.md §5.1）。
  3. `build_docs.py` 的 `DLG_FILES` 是白名单，新 options 文件不加进去，内容总览「任务对话全文」就没有它。→ 已扩到 18 个文件（133 条入口）。
  4. `OURS_TEXT.note` 只写了「A → B → C」一句，比旧任务的整段说明短太多。
- 规则：**每加一个任务/对话，过一遍 AGENTS.md §5.1 登记清单**（options/quests、build_our_branches 的 FILE2Q + 选项 id 归属 + F 表人话、build_quest_tree_v2 的 OURS/OURS_TEXT/泳道/边、content_data.quests 的 nodes/entry/reward、build_docs 的 DLG_FILES）。做完刷新 `06_发布/任务树.html` 点开卡片、以及总览的「一·B、任务对话全文」各看一眼有没有字。

### D3. 人名凭记忆/读音写
- 现象：对话/任务说明里出现过 8 个非官方译名（黑名单在 `04_工具/check_names.py`，不进正文）。
- 规则：写人名/地名一律查 **`04_工具/原版人名表.md`**（游戏 strings_gui 名牌 1100–1196 + npc_names.txt 全量表，只列正确写法）；写完后用 `python 04_工具/check_names.py <文件|->` 自检；`check_rules.py` 第 7 项也会拦。**给用户的回复和提案同样要过检查**（之前就是在回复里又写出了旧错名）。

## 开书后第一下点击被吃（「库存页直接点神秘页签不响应」根因，2026-12-27 v2.37）
- 现象：开书后第一下点页签没反应（原版页签也一样），点第二下才行。
- 根因：打开书本瞬间 EventSystem/Canvas/MouseBarrier（全屏不可见 Image、Canvas sort 200）会被激活并吃掉点击；射线顺序 MouseBarrier(d=0) → PrimaryMenuSlotTrade(d=32) → Bariera(d=17)。
- 排查手段：SpellPlugin 的 dev 命令 `ray`（下次点击打 EventSystem.RaycastAll 全部命中+路径+组件）和 `bar`（监视 MouseBarrier 开关）。hobo.py：`hobo.spell("ray 900")` → 点击 → `hobo.logtail("[Spell] ray")`。
- 修复：① 书本打开期间 Update/LateUpdate 把 MouseBarrier 关掉（每帧 Find，防销毁重建）；② Update 里记住鼠标按下位置，0.8s 内每帧用矩形自己命中主页面签 → SetPrimaryCategory(cat,0)（幂等，原版 OnPointerClick 再触发也安全）。
- 实测：新开书后第一下点神秘 3/3 进页；神秘↔Crafting 来回切正常。
