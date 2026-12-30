# -*- coding: utf-8 -*-
"""modkit —— 「傻瓜式」内容开发命令行：改 packs/ 里的 JSON，一条命令校验 + 部署（热重载，不用重启游戏）。

用法:
  python 04_工具/modkit.py check                  # 校验 packs 全部内容（spellbook / alchemy / items / dialogues / quests / furniture）
  python 04_工具/modkit.py deploy                 # packs → 游戏数据（HoboCore/data + chef_mod 四处），游戏里热重载
  python 04_工具/modkit.py deploy --build         # 再把 C# 也编译部署一遍（dev_all --no-restart）
  python 04_工具/modkit.py pull                   # 反方向：02_源码/chef_mod_dev（build_*.py 生成的）→ packs
  python 04_工具/modkit.py new spell calm2 安神咒2 30 8 "士气 +20 · 持续 2 分钟" [--effect tempstat:Morale:20:120] [--icon spell_calm.png] [--learn UB_Spell_X]
  python 04_工具/modkit.py new recipe 1353 383 383 480 "清醒" 90      # 炼药：result a b c func [dur]
  python 04_工具/modkit.py new section handbook 图鉴 list entries
  python 04_工具/modkit.py new entry handbook 某条目 "第一行" "正文说明" ui_white.png
  python 04_工具/modkit.py new furniture 1401 472 新锅 "说明" [--bundle cauldron.bundle --prefab Cauldron --fix cauldron]
  python 04_工具/modkit.py new dialogue ub_new.json Hobo_Chef UB_NEW_1 "你好。"   # 建一个只有一句的对话文件
  python 04_工具/modkit.py clone item 1300 1353 新名字 [--icon x.png]   # 按现有物品克隆一件（新 id + 新名字）
  python 04_工具/modkit.py list spells|recipes|sections|items|dialogues|quests|furniture
  python 04_工具/modkit.py icon check             # 物品图标三处落盘 + PROMPTS.txt 记录
  python 04_工具/modkit.py icon place <src.png> <文件名> [--id N]   # SD 出的图落盘四处
  python 04_工具/modkit.py status                 # packs vs 各处副本：一致/不一致/谁新（漂移检测）
  python 04_工具/modkit.py test                   # 静态冒烟：check → check_rules.py
  python 04_工具/modkit.py test --game            # 进游戏冒烟：restore cauldron_test3 → relaunch_sp → 查日志 → 收尾（--keep 不关游戏）

数据源（唯一真源）：packs/ 下 spellbook/{spells,sections}.json、alchemy/alchemy.json、items/items.json、
  dialogues/*.json、quests/*.json、furniture/furniture.json
  chef_mod 四处：02_源码/chef_mod_dev、02_源码/chef_mod、06_发布/chef_mod、游戏 HoboEX/mods/chef_mod
"""
import json, os, sys, glob, shutil, subprocess, copy

ROOT = os.environ.get("HOBO_ROOT") or os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PACKS = os.path.join(ROOT, "packs")
GAME = os.environ.get("HOBO_GAME_DIR") or ""
CORE_DATA = os.path.join(ROOT, "02_源码", "HoboCore", "data")
PLUG_CORE_DATA = os.environ.get("HOBO_PLUGIN_DATA") or os.path.join(ROOT, "deploy")
SPRITES = os.path.join(ROOT, "02_源码", "HoboSpellbook")
DEV = os.path.join(ROOT, "02_源码", "chef_mod_dev")
MOD_DIRS = [DEV]
if os.environ.get("HOBO_MOD_DIRS"):
    MOD_DIRS += [x for x in os.environ["HOBO_MOD_DIRS"].split(";") if x]
if GAME:
    MOD_DIRS.append(os.path.join(GAME, "BepInEx", "plugins", "HoboEX", "mods", "chef_mod"))
ICON_REF = os.path.join(ROOT, "01_参考资料", "图标")
GAME_ICONS = os.path.join(GAME, "BepInEx", "plugins", "HoboEX", "assets", "icons") if GAME else ""
SD_OUT = os.path.join(ROOT, "04_工具", "sd", "out")
PROMPTS = os.path.join(ROOT, "04_工具", "sd", "PROMPTS.txt")
HERE = os.path.dirname(os.path.abspath(__file__))
TOOLS = os.path.join(ROOT, "04_工具")
if not os.path.isdir(TOOLS): TOOLS = HERE
LOG = os.path.join(GAME, "BepInEx", "LogOutput.log") if GAME else ""
PY = sys.executable
EFFECT_TYPES = {"tempstat", "addstat", "zero", "teleportanchor"}
STATS = {"Morale", "WarmResistance", "Health", "Food", "Defense", "Attack", "Alcohol", "Toxicity", "Dirtiness"}
MOD_COLOR = "#FF9EC4"

sys.path.insert(0, TOOLS)
try:
    import hobojson
except Exception:
    hobojson = None

def load(p): return json.load(open(p, encoding="utf-8"))

def save(p, o):
    """spellbook/alchemy 的老格式：indent=1 + CRLF。"""
    os.makedirs(os.path.dirname(p), exist_ok=True)
    open(p, "w", encoding="utf-8", newline="").write(json.dumps(o, ensure_ascii=False, indent=1).replace("\n", "\r\n") + "\r\n")

def save2(p, o):
    """chef_mod 家族（items/options/quests）：indent=2，沿用原文件的换行风格。"""
    os.makedirs(os.path.dirname(p), exist_ok=True)
    nl = "\n"
    try: nl = "\r\n" if "\r\n" in open(p, encoding="utf-8", newline="").read(4000) else "\n"
    except Exception: pass
    txt = json.dumps(o, ensure_ascii=False, indent=2)
    if nl != "\n": txt = txt.replace("\n", nl)
    open(p, "w", encoding="utf-8", newline="").write(txt + nl)

def p_spells(): return os.path.join(PACKS, "spellbook", "spells.json")
def p_sections(): return os.path.join(PACKS, "spellbook", "sections.json")
def p_alchemy(): return os.path.join(PACKS, "alchemy", "alchemy.json")
def p_items(): return os.path.join(PACKS, "items", "items.json")
def p_furniture(): return os.path.join(PACKS, "furniture", "furniture.json")
def p_dialogues(): return os.path.join(PACKS, "dialogues")
def p_quests(): return os.path.join(PACKS, "quests")

# ---------------------------------------------------------------- check
def _chk_items(err):
    try: it = load(p_items())
    except Exception as e: err("items.json 解析失败: %s" % e); return 0
    ids = {}; n = 0
    for cat in ("consumables", "scraps", "gears"):
        for x in it.get(cat) or []:
            n += 1; i = x.get("id")
            if not i: err("物品缺 id: %r" % (x.get("customTitle"),)); continue
            if i in ids: err("物品 id 重复: %s (%s / %s)" % (i, ids[i], cat))
            ids[i] = cat
            if not x.get("customTitle"): err("%s 缺 customTitle" % i)
            if not x.get("iconPath"): err("%s 缺 iconPath" % i)
            if cat == "consumables" and len(x.get("changes") or []) != 8: err("消耗品 %s 的 changes 不是 8 条" % i)
    for s in it.get("shops") or []:
        seen = set()
        for g in s.get("items") or []:
            i = g.get("itemID")
            if i not in ids: err("商店 %s 引用了不存在的物品 %s" % (s.get("title"), i))
            if i in seen: err("商店 %s 内 itemID 重复 %s" % (s.get("title"), i))
            seen.add(i)
    return n

def _count_dialogues():
    files = 0; n = 0
    for f in sorted(glob.glob(os.path.join(p_dialogues(), "*.json"))):
        j = load(f); files += 1
        def walk(o):
            nonlocal n
            for x in o or []:
                n += 1
                for r in x.get("reactions") or []: walk(r.get("options") or [])
        for d in j.get("dialogues") or []: walk(d.get("entryOptions") or [])
    return files, n

def _count_quests():
    files = 0; n = 0
    for f in sorted(glob.glob(os.path.join(p_quests(), "*.json"))):
        n += len(load(f).get("quests") or []); files += 1
    return files, n

def _chk_furniture(err):
    try: d = load(p_furniture())
    except Exception as e: err("furniture.json 解析失败: %s" % e); return 0
    ids = set(); n = 0
    for f in d.get("furniture") or []:
        n += 1; i = f.get("id")
        if not i: err("家具缺 id"); continue
        if i in ids: err("家具 id 重复: %s" % i)
        ids.add(i)
        if not f.get("templateId"): err("家具 %s 缺 templateId（克隆哪件原版家具）" % i)
        if not f.get("title"): err("家具 %s 缺 title" % i)
    return n

def cmd_check():
    bad = []; ok = []
    def err(m): bad.append(m)
    try: sp = load(p_spells())["spells"]
    except Exception as e: err("spells.json 解析失败: %s" % e); sp = []
    ids = set()
    for s in sp:
        i = s.get("Id", "?")
        if not i or i == "?": err("法术缺 Id: %r" % s.get("Name"))
        if i in ids: err("法术 Id 重复: " + i)
        ids.add(i)
        if not s.get("Name"): err("%s 缺 Name" % i)
        ic = s.get("IconFile", "")
        if ic and os.path.isdir(SPRITES) and not os.path.exists(os.path.join(SPRITES, ic)): err("%s 的图标不存在: %s" % (i, ic))
        if s.get("Cost", 0) < 0 or s.get("Cooldown", 0) < 0: err("%s 的 Cost/Cooldown 不能为负" % i)
        e = s.get("Effect") or {}
        t = (e.get("type") or "").lower()
        if t not in EFFECT_TYPES: err("%s 的 Effect.type 不认识: %r" % (i, e.get("type")))
        elif t in ("tempstat", "addstat") and e.get("stat") not in STATS: err("%s 的 Effect.stat 不认识: %r" % (i, e.get("stat")))
        elif t == "zero":
            for st in (e.get("stats") or []):
                if st not in STATS: err("%s 的 zero.stats 不认识: %r" % (i, st))
    ok.append("spells %d" % len(sp))
    try: sec = load(p_sections())["sections"]
    except Exception as e: err("sections.json 解析失败: %s" % e); sec = []
    sids = set()
    for s in sec:
        i = s.get("id") or "?"
        if i in sids: err("分区 id 重复: " + i)
        sids.add(i)
        src = (s.get("source") or "").lower()
        if src not in ("spells", "recipes", "entries"): err("分区 %s 的 source 不认识: %r" % (i, s.get("source")))
        if src == "entries":
            for k, e in enumerate(s.get("entries") or []):
                if not e.get("name"): err("分区 %s 第 %d 条缺 name" % (i, k))
    ok.append("sections %d" % len(sec))
    try: al = load(p_alchemy())
    except Exception as e: err("alchemy.json 解析失败: %s" % e); al = {"materials": [], "recipes": []}
    mats = {m.get("id") for m in al.get("materials", [])}
    res = set()
    for r in al.get("recipes", []):
        for k in ("a", "b", "c"):
            if r.get(k) not in mats: err("配方 %s 的材料 %s=%r 不在 materials 里" % (r.get("result"), k, r.get(k)))
        if r.get("result") in res: err("配方 result 重复: %s" % r.get("result"))
        res.add(r.get("result"))
        if not r.get("func"): err("配方 %s 缺 func（功能短词）" % r.get("result"))
        if r.get("dur", 0) < 0: err("配方 %s 的 dur 不能为负" % r.get("result"))
    ok.append("recipes %d" % len(al.get("recipes", [])))
    # ---- chef_mod 内容 ----
    ok.append("items %d" % _chk_items(err))
    if os.path.isdir(p_dialogues()):
        f1, o1 = _count_dialogues(); ok.append("dialogues %d 文件/%d 选项" % (f1, o1))
    else: err("缺 packs/dialogues/")
    if os.path.isdir(p_quests()):
        f2, q2 = _count_quests(); ok.append("quests %d 文件/%d 任务" % (f2, q2))
    else: err("缺 packs/quests/")
    if os.path.exists(p_furniture()): ok.append("furniture %d" % _chk_furniture(err))
    else: err("缺 packs/furniture/furniture.json")
    if hobojson is not None:
        try:
            verrs, _ = hobojson.validate(PACKS)
            for e in verrs: err("hobojson: " + e)
        except Exception as e: err("hobojson.validate 出错: %s" % e)
    # AGENTS.md §5.1 登记检查（和 check_rules 第 8 项同一套）：
    # options 文件必须在 build_docs.py 的 DLG_FILES；questID 必须在 build_quest_tree_v2.py 里出现
    try:
        import re as _re
        _bd = os.path.join(TOOLS, "build_docs.py")
        if os.path.exists(_bd):
            _docs = open(_bd, encoding="utf-8").read()
            _m = _re.search(r"DLG_FILES = \[(.*?)\]", _docs, _re.S)
            _dlg = set(_re.findall(r'"([a-z0-9_]+\.json)"', _m.group(1))) if _m else set()
            for f in sorted(os.listdir(p_dialogues())):
                if f.endswith(".json") and f != "zz_dev.json" and f not in _dlg:
                    err("登记检查: packs/dialogues/%s 没进 build_docs.py 的 DLG_FILES（内容总览对话全文看不到）" % f)
        _qbf = os.path.join(TOOLS, "build_quest_tree_v2.py")
        if os.path.exists(_qbf):
            _qt = open(_qbf, encoding="utf-8").read()
            for f in sorted(glob.glob(os.path.join(p_quests(), "*.json"))):
                for q in load(f).get("quests") or []:
                    qid = q.get("questID")
                    if qid and qid not in _qt: err("登记检查: 任务 %s（%s）没在 build_quest_tree_v2.py 里登记" % (qid, os.path.basename(f)))
    except Exception as e: err("登记检查出错: %s" % e)
    print("OK  " + " / ".join(ok) if not bad else "FAIL %d 项:" % len(bad))
    for b in bad: print("  - " + b)
    return 0 if not bad else 1

# ---------------------------------------------------------------- deploy / pull / status
def _md5(p):
    import hashlib
    return hashlib.md5(open(p, "rb").read()).hexdigest()

def _drift_list():
    """packs 与 chef_mod_dev 的差异（build_*.py 只写 chef_mod_dev，忘了 pull 就会对不上）。"""
    out = []
    q = os.path.join(DEV, "items.json")
    if os.path.exists(q) and os.path.exists(p_items()) and _md5(q) != _md5(p_items()):
        out.append(("items.json", "dev 新" if os.path.getmtime(q) > os.path.getmtime(p_items()) else "packs 新"))
    for pdir, sub, kind in ((p_dialogues(), "options", "dialogues"), (p_quests(), "quests", "quests")):
        for f in sorted(glob.glob(os.path.join(pdir, "*.json"))):
            b = os.path.basename(f); q2 = os.path.join(DEV, sub, b)
            if os.path.exists(q2) and _md5(f) != _md5(q2):
                out.append((kind + "/" + b, "dev 新" if os.path.getmtime(q2) > os.path.getmtime(f) else "packs 新"))
    return out

def cmd_status():
    """packs（真源） vs 各处副本：一致/不一致/谁新。"""
    rows = []
    def cmp(label, a, b):
        if not os.path.exists(a) and not os.path.exists(b): return
        if not os.path.exists(a): rows.append((label, "packs 缺")); return
        if not os.path.exists(b):
            if not os.path.isdir(os.path.dirname(b)): return
            rows.append((label, "副本缺")); return
        if _md5(a) == _md5(b): return
        rows.append((label, "packs 新" if os.path.getmtime(a) > os.path.getmtime(b) else "副本新"))
    for sub in ("spellbook", "alchemy"):
        for f in glob.glob(os.path.join(PACKS, sub, "*.json")):
            b = os.path.basename(f)
            for d, tag in ((CORE_DATA, "HoboCore/data"), (PLUG_CORE_DATA, "plugins/HoboCore/data")):
                cmp("%s → %s" % (b, tag), f, os.path.join(d, b))
    if os.path.exists(p_furniture()):
        for d, tag in ((CORE_DATA, "HoboCore/data"), (PLUG_CORE_DATA, "plugins/HoboCore/data")):
            cmp("furniture.json → %s" % tag, p_furniture(), os.path.join(d, "furniture.json"))
    names = ["chef_mod_dev", "chef_mod", "06_发布/chef_mod", "游戏 HoboEX/mods/chef_mod"]
    for i, d in enumerate(MOD_DIRS):
        tag = names[i] if i < len(names) else os.path.basename(d)
        cmp("items.json → " + tag, p_items(), os.path.join(d, "items.json"))
        for f in sorted(glob.glob(os.path.join(p_dialogues(), "*.json"))):
            b = os.path.basename(f)
            if b == "zz_dev.json": continue
            cmp("dialogues/%s → %s" % (b, tag), f, os.path.join(d, "options", b))
        for f in sorted(glob.glob(os.path.join(p_quests(), "*.json"))):
            b = os.path.basename(f)
            cmp("quests/%s → %s" % (b, tag), f, os.path.join(d, "quests", b))
    drift = _drift_list()
    print("== modkit status ==")
    if not rows and not drift:
        print("全部一致（packs = chef_mod 四处 = HoboCore/data 两处）"); return 0
    for label, st in rows[:60]: print("  %-56s %s" % (label, st))
    if len(rows) > 60: print("  ... 还有 %d 条" % (len(rows) - 60))
    if drift:
        print("  -- packs vs chef_mod_dev:")
        for n, st in drift[:30]: print("     %-44s %s（%s）" % (n, st, "→ modkit pull" if st == "dev 新" else "→ modkit deploy"))
    return 0

def cmd_deploy(build=False, force=False):
    if cmd_check() != 0: print("packs 校验不过，没部署"); return 1
    drift = _drift_list()
    devnew = [x for x in drift if x[1] == "dev 新"]
    if devnew and not force:
        print("packs 与 chef_mod_dev 不一致（%d 个，其中 dev 新 %d 个）—— build_*.py 改过还没 pull？" % (len(drift), len(devnew)))
        for n in devnew[:10]: print("   dev 新:", n[0])
        print("先跑 python 04_工具/modkit.py pull 把 dev 拉回 packs 再 deploy；确定用 packs 覆盖 dev 就加 --force")
        return 1
    os.makedirs(CORE_DATA, exist_ok=True); os.makedirs(PLUG_CORE_DATA, exist_ok=True)
    n = 0
    for sub in ("spellbook", "alchemy"):
        for f in glob.glob(os.path.join(PACKS, sub, "*.json")):
            b = os.path.basename(f)
            for dst in (CORE_DATA, PLUG_CORE_DATA):
                shutil.copyfile(f, os.path.join(dst, b))
            n += 1
    if os.path.exists(p_furniture()):
        for dst in (CORE_DATA, PLUG_CORE_DATA):
            shutil.copyfile(p_furniture(), os.path.join(dst, "furniture.json"))
        n += 1
    m = 0
    for d in MOD_DIRS:
        os.makedirs(d, exist_ok=True)
        shutil.copyfile(p_items(), os.path.join(d, "items.json"))
        od = os.path.join(d, "options"); os.makedirs(od, exist_ok=True)
        for f in glob.glob(os.path.join(p_dialogues(), "*.json")):
            if os.path.basename(f) == "zz_dev.json": continue
            shutil.copyfile(f, os.path.join(od, os.path.basename(f))); m += 1
        qd = os.path.join(d, "quests"); os.makedirs(qd, exist_ok=True)
        for f in glob.glob(os.path.join(p_quests(), "*.json")):
            shutil.copyfile(f, os.path.join(qd, os.path.basename(f))); m += 1
    print("deployed: %d 个 json → HoboCore/data（2 处）；items/options/quests 共 %d 个文件 × 4 处（chef_mod_dev / chef_mod / 06_发布 / 游戏 HoboEX/mods）" % (n, m))
    print("  → 游戏里按 mtime 热重载（不用重启）")
    if build:
        subprocess.run([PY, os.path.join(TOOLS, "dev_all.py"), "--no-restart"], check=False)
    return 0

def cmd_pull():
    """build_*.py 生成到 02_源码/chef_mod_dev 之后，把它拉回 packs（packs 是 deploy 的唯一真源）。"""
    os.makedirs(os.path.dirname(p_items()), exist_ok=True)
    os.makedirs(p_dialogues(), exist_ok=True); os.makedirs(p_quests(), exist_ok=True)
    shutil.copyfile(os.path.join(DEV, "items.json"), p_items())
    nd = 0
    for f in glob.glob(os.path.join(DEV, "options", "*.json")):
        if os.path.basename(f) == "zz_dev.json": continue
        shutil.copyfile(f, os.path.join(p_dialogues(), os.path.basename(f))); nd += 1
    nq = 0
    for f in glob.glob(os.path.join(DEV, "quests", "*.json")):
        shutil.copyfile(f, os.path.join(p_quests(), os.path.basename(f))); nq += 1
    print("pulled: items.json + dialogues %d + quests %d → packs/（chef_mod_dev → packs）" % (nd, nq))
    return 0

# ---------------------------------------------------------------- new / clone
def _add_option_args(a, i):
    """解析 --bundle/--prefab/--fix 这类两段式参数。"""
    kw = {}
    while i < len(a):
        if a[i] in ("--bundle", "--prefab", "--fix") and i + 1 < len(a):
            kw[a[i][2:]] = a[i + 1]; i += 2
        else: i += 1
    return kw

def cmd_new(a):
    kind = a[0] if a else ""
    if kind == "spell":
        sid, name = a[1], a[2]; cost = float(a[3]) if len(a) > 3 else 30; cd = float(a[4]) if len(a) > 4 else 8
        hint = a[5] if len(a) > 5 else ""; eff = None; icon = "spell_calm.png"; learn = None
        i = 6
        while i < len(a):
            if a[i] == "--effect": eff = a[i+1]; i += 2
            elif a[i] == "--icon": icon = a[i+1]; i += 2
            elif a[i] == "--learn": learn = a[i+1]; i += 2
            else: i += 1
        d = load(p_spells())
        if any(s.get("Id") == sid for s in d["spells"]): print("已存在 Id:", sid); return 1
        e = None
        if eff:
            pp = eff.split(":")
            if pp[0].lower() == "tempstat": e = {"type": "tempstat", "stat": pp[1], "amount": float(pp[2]), "seconds": float(pp[3])}
            elif pp[0].lower() == "addstat": e = {"type": "addstat", "stat": pp[1], "amount": float(pp[2])}
            elif pp[0].lower() == "zero": e = {"type": "zero", "stats": pp[1].split(",")}
            else: e = {"type": pp[0]}
        ent = {"Id": sid, "Name": name, "IconFile": icon, "Cost": cost, "Cooldown": cd, "Hint": hint, "Effect": e}
        if learn: ent["LearnFlag"] = learn
        d["spells"].append(ent); save(p_spells(), d); print("added spell", sid)
    elif kind == "recipe":
        res, ma, mb, mc, func = a[1], int(a[2]), int(a[3]), int(a[4]), a[5]; dur = float(a[6]) if len(a) > 6 else 90
        d = load(p_alchemy())
        if any(r.get("result") == res for r in d["recipes"]): print("已存在 result:", res); return 1
        d["recipes"].append({"a": ma, "b": mb, "c": mc, "result": res, "note": func, "func": func, "dur": dur})
        save(p_alchemy(), d); print("added recipe", res)
    elif kind == "section":
        sid, title = a[1], a[2]; layout = a[3] if len(a) > 3 else "list"; source = a[4] if len(a) > 4 else "entries"
        d = load(p_sections())
        if any(s.get("id") == sid for s in d["sections"]): print("已存在 section:", sid); return 1
        ent = {"id": sid, "title": title, "layout": layout, "source": source}
        if source == "entries": ent["entries"] = []
        d["sections"].append(ent); save(p_sections(), d); print("added section", sid)
    elif kind == "entry":
        sid, name = a[1], a[2]; line1 = a[3] if len(a) > 3 else ""; text = a[4] if len(a) > 4 else ""; icon = a[5] if len(a) > 5 else ""
        d = load(p_sections())
        for s in d["sections"]:
            if s.get("id") == sid:
                s.setdefault("entries", []).append({"icon": icon, "name": name, "line1": line1, "text": text}); save(p_sections(), d); print("added entry ->", sid); return 0
        print("section not found:", sid); return 1
    elif kind == "furniture":
        fid = int(a[1]); tpl = int(a[2]); title = a[3]; desc = a[4] if len(a) > 4 else ""
        kw = _add_option_args(a, 5)
        d = load(p_furniture()) if os.path.exists(p_furniture()) else {"furniture": []}
        d.setdefault("furniture", [])
        if any(x.get("id") == fid for x in d["furniture"]): print("已存在家具 id:", fid); return 1
        ent = {"id": fid, "templateId": tpl, "title": title, "description": desc}
        for k in ("bundle", "prefab", "fix"):
            if kw.get(k): ent[k] = kw[k]
        d["furniture"].append(ent); save2(p_furniture(), d); print("added furniture", fid, title)
    elif kind == "dialogue":
        fn = a[1] if a[1].endswith(".json") else a[1] + ".json"
        npc = a[2]; oid = a[3]; text = a[4]
        path = os.path.join(p_dialogues(), fn)
        if os.path.exists(path): print("已存在对话文件:", fn, "（直接改 JSON 再 check/deploy）"); return 1
        if hobojson is None: print("hobojson 模块不可用"); return 1
        opt = hobojson.option(oid, text, is_exit=True)
        opt["color"] = MOD_COLOR
        data = {"dialogues": [hobojson.dialogue(npc, [opt])]}
        save2(path, data); print("added dialogue file", fn, "（一句骨架，直接在 packs/dialogues/%s 里加分支）" % fn)
    else: print(__doc__); return 1
    return 0

def cmd_clone(a):
    kind = a[0] if a else ""
    if kind != "item": print(__doc__); return 1
    src, new_id, title = int(a[1]), int(a[2]), a[3]
    icon = None; i = 4
    while i < len(a):
        if a[i] == "--icon": icon = a[i+1]; i += 2
        else: i += 1
    d = load(p_items())
    cats = ("consumables", "scraps", "gears")
    found = None
    for c in cats:
        for x in d.get(c) or []:
            if x.get("id") == src: found = (c, x); break
        if found: break
    if not found: print("找不到源物品", src); return 1
    for c in cats:
        if any(x.get("id") == new_id for x in d.get(c) or []): print("已存在 id", new_id); return 1
    cat, x = found
    y = copy.deepcopy(x); y["id"] = new_id; y["customTitle"] = title
    if icon: y["iconPath"] = "assets/icons/" + icon
    mx = 0
    for c in cats:
        for z in d.get(c) or []:
            if isinstance(z.get("index"), int): mx = max(mx, z["index"])
    if isinstance(y.get("index"), int): y["index"] = mx + 1
    d[cat].append(y); save2(p_items(), d)
    print("cloned item", src, "->", new_id, "(%s, iconPath=%s, index=%s)" % (cat, y.get("iconPath"), y.get("index")))
    return 0

def cmd_list(what):
    if what == "spells":
        for s in load(p_spells())["spells"]: print(s.get("Id"), s.get("Name"), "cost", s.get("Cost"), "cd", s.get("Cooldown"))
    elif what == "recipes":
        for r in load(p_alchemy())["recipes"]: print(r.get("result"), r.get("a"), r.get("b"), r.get("c"), r.get("func"), r.get("dur"))
    elif what == "sections":
        for s in load(p_sections())["sections"]: print(s.get("id"), s.get("title"), s.get("layout"), s.get("source"), len(s.get("entries") or []))
    elif what == "items":
        it = load(p_items())
        for cat in ("consumables", "scraps", "gears"):
            for x in it.get(cat) or []: print(x.get("id"), cat, x.get("customTitle"), x.get("iconPath"))
    elif what == "dialogues":
        for f in sorted(glob.glob(os.path.join(p_dialogues(), "*.json"))):
            j = load(f); npcs = [d.get("npcArchetype") for d in j.get("dialogues") or []]
            print(os.path.basename(f), "npcs=" + ",".join(str(n) for n in npcs), "dialogues=%d" % len(j.get("dialogues") or []))
    elif what == "quests":
        for f in sorted(glob.glob(os.path.join(p_quests(), "*.json"))):
            j = load(f)
            for q in j.get("quests") or []: print(os.path.basename(f), q.get("questID"), q.get("questTitle"), "nodes=%d" % len(q.get("nodes") or []))
    elif what == "furniture":
        for f in load(p_furniture()).get("furniture") or []: print(f.get("id"), "tpl=" + str(f.get("templateId")), f.get("title"), f.get("bundle") or "", f.get("prefab") or "")
    else: print(__doc__)

# ---------------------------------------------------------------- icon
def cmd_icon(a):
    sub = a[0] if a else "check"
    if sub == "check":
        it = load(p_items()); miss = []; nop = []; warn = []; n = 0
        prompts = open(PROMPTS, encoding="utf-8", errors="ignore").read() if os.path.exists(PROMPTS) else ""
        for cat in ("consumables", "scraps", "gears"):
            for x in it.get(cat) or []:
                if x.get("id", 0) < 1300: continue
                n += 1; b = os.path.basename(x.get("iconPath") or "")
                if not b: miss.append("%s 没 iconPath" % x.get("id")); continue
                if GAME_ICONS and os.path.isdir(GAME_ICONS) and not os.path.exists(os.path.join(GAME_ICONS, b)): miss.append("%s 缺游戏 icons/%s" % (x.get("id"), b))
                for d in (DEV, ICON_REF):
                    if os.path.isdir(d) and not os.path.exists(os.path.join(d, b)): warn.append("%s 图标 %s 不在 %s（历史遗留，只在游戏 icons + 01_参考资料/图标）" % (x.get("id"), b, os.path.basename(d)))
                if x.get("id", 0) >= 1320 and b not in prompts: nop.append("%s %s（1320 起必须在 PROMPTS.txt 有记录）" % (x.get("id"), b))
        print("icon check: %d 件（id>=1300）" % n)
        for m in miss: print("  MISSING", m)
        for m in nop: print("  NO PROMPT", m)
        for m in warn: print("  WARN", m)
        print("OK" if not miss and not nop else "FAIL")
        return 0 if not miss and not nop else 1
    if sub == "place":
        if len(a) < 3: print("用法: modkit.py icon place <src.png> <文件名> [--id N]"); return 1
        src = a[1]; name = a[2]; i = 3; iid = None
        while i < len(a):
            if a[i] == "--id" and i + 1 < len(a): iid = a[i+1]; i += 2
            else: i += 1
        if not os.path.exists(src): print("找不到源图:", src); return 1
        for d in (DEV, ICON_REF, GAME_ICONS):
            if not d: continue
            os.makedirs(d, exist_ok=True); shutil.copyfile(src, os.path.join(d, name))
        if iid:
            os.makedirs(SD_OUT, exist_ok=True); shutil.copyfile(src, os.path.join(SD_OUT, "final_%s.png" % iid))
        print("icon placed:", name, "→ chef_mod_dev / 01_参考资料/图标 / 游戏 assets/icons" + (" / sd/out/final_%s.png" % iid if iid else ""))
        try:
            ptxt = open(PROMPTS, encoding="utf-8", errors="ignore").read() if os.path.exists(PROMPTS) else ""
            if name not in ptxt:
                with open(PROMPTS, "a", encoding="utf-8") as fh:
                    fh.write("\n%s %s  <- %s  prompt: (待补：写这张图的 SD prompt)\n" % (iid or "?", name, os.path.basename(src)))
                print("  PROMPTS.txt 追加了一行占位（id=%s）—— 把 prompt 补上" % (iid or "?"))
        except Exception as e: print("  写 PROMPTS.txt 失败:", e)
        return 0
    print(__doc__); return 1

# ---------------------------------------------------------------- test
def cmd_test(a):
    game = "--game" in a; keep = "--keep" in a
    rc = cmd_check()
    r = subprocess.run([PY, os.path.join(TOOLS, "check_rules.py")])
    static_ok = (rc == 0 and r.returncode == 0)
    print("modkit test 静态:", "OK" if static_ok else "FAIL")
    if not game: return 0 if static_ok else 1
    # 进游戏冒烟：还原测试存档 → relaunch_sp（起游戏 + continue + lock on + 开书）→ 查日志 → 收尾
    subprocess.run([PY, os.path.join(TOOLS, "testsave.py"), "restore", "cauldron_test3"])
    subprocess.run([PY, os.path.join(TOOLS, "relaunch_sp.py")])
    lines = open(LOG, encoding="utf-8", errors="ignore").read().splitlines()  # 每次启动 LogOutput.log 会重写，直接读全量
    ours = ("[HoboCore]", "[Alchemy]", "[Spell]", "[HoboDevTools]", "[Accessory]", "[HoboSpellbook]")
    bad = [l for l in lines if any(o in l for o in ours) and ("Exception" in l or "ERROR" in l or "parse FAIL" in l or " ERR " in l)]
    marks = [l for l in lines if any(x in l for x in ("plugin loaded", "json loaded (hot)", "registered furniture", "registered HideoutInterior", "spells.json loaded"))]
    other = [l for l in lines if ("Exception" in l or " ERROR" in l) and not any(o in l for o in ours)]
    print("日志 %d 行；我们插件的错误 %d 行；启动标记 %d 行；游戏自身异常 %d 行(已忽略)" % (len(lines), len(bad), len(marks), len(other)))
    for l in bad[:20]: print("  ERR", l[:200])
    for l in marks[:20]: print("  OK ", l[:200])
    if not keep:
        subprocess.run(["taskkill", "/F", "/IM", "HoboRPG.exe"], capture_output=True)
        subprocess.run([PY, os.path.join(TOOLS, "testsave.py"), "restore", "cauldron_test3"])
    return 0 if (static_ok and not bad) else 1

if __name__ == "__main__":
    av = sys.argv[1:]
    if not av: print(__doc__); sys.exit(0)
    c = av[0]
    if c == "check": sys.exit(cmd_check())
    if c == "deploy": sys.exit(cmd_deploy("--build" in av, "--force" in av))
    if c == "status": sys.exit(cmd_status())
    if c == "pull": sys.exit(cmd_pull())
    if c == "new": sys.exit(cmd_new(av[1:]))
    if c == "clone": sys.exit(cmd_clone(av[1:]))
    if c == "list": cmd_list(av[1] if len(av) > 1 else "")
    elif c == "icon": sys.exit(cmd_icon(av[1:]))
    elif c == "test": sys.exit(cmd_test(av[1:]))
    elif c not in ("check", "deploy", "pull", "status", "new", "clone", "list"): print(__doc__)
