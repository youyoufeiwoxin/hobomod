# -*- coding: utf-8 -*-
"""HoboEX mod JSON 小工具：构造器 + 校验器

用法:
  from hobojson import *
  opt = option("UB_X_1", "你好", cond=[gb("UB_X_Started", 1)], actions=[give_item(16, -1)],
               reactions=[reaction("UB_X_1_R", "好。", [option("UB_X_1_E", "（结束）", is_exit=True)])])
  write_json(path, {"dialogues":[dialogue("Specific_Chef", [opt])]})

  python hobojson.py validate D:/HoboMOD/02_源码/chef_mod_dev
"""
import json, os, sys

ACTION_TYPES = {"GiveBT","GiveBuff","GiveCourage","GiveItem","GiveParameter","GiveRecipe","GiveReputation","ItemNotif","Pay","QuestDone","QuestFail","RemoveQuest","SetAngry","SetGlobalBool","SetGlobalNums","SetTimer","StartQuest"}
COND_TYPES = {"Angry","BT","Cash","Courage","GlobalBool","GlobalNums","Item","Parameter","QuestNode","Recipe","Reputation","SK","Timer"}

def _pad_opt(o):
    base = {"color":"","gameType":0,"difficulty":0,"forceType":0,"shopType":0,
            "isExit":False,"forceHide":True,"actions":[],"conditions":[],"reactions":[]}
    base.update(o)
    return base

def cond(type_, key="", value=0):
    return {"type": type_, "key": str(key), "value": int(value)}

def action(type_, key="", value=0):
    return {"type": type_, "key": str(key), "value": int(value)}

# --- condition shorthands ---
def gb(key, val=1):     return cond("GlobalBool", key, val)
def gn(key, val=1):     return cond("GlobalNums", key, val)
def item(id_, n=1):     return cond("Item", id_, n)
def rep(key, val):      return cond("Reputation", key, val)
def quest_node(key):    return cond("QuestNode", key, 0)

# --- action shorthands ---
def set_gb(key, val=1): return action("SetGlobalBool", key, val)
def set_gn(key, val):   return action("SetGlobalNums", key, val)
def give_item(id_, n=1):return action("GiveItem", id_, n)
def pay(v):             return action("Pay", "", v)
def start_quest(q):     return action("StartQuest", q, 0)
def quest_done(key):    return action("QuestDone", key, 0)
def remove_quest(q):    return action("RemoveQuest", q, 0)
def give_recipe(r):     return action("GiveRecipe", "", int(r))
def set_timer(k, v):    return action("SetTimer", k, v)
def give_buff(k, v=1):  return action("GiveBuff", k, v)
def give_param(k, v):   return action("GiveParameter", k, v)

def option(id_, text, conditions=None, actions=None, reactions=None, is_exit=False, force_hide=True, **kw):
    d = {"id": id_, "text": text, "isExit": is_exit, "forceHide": force_hide,
         "conditions": list(conditions or []), "actions": list(actions or []),
         "reactions": list(reactions or [])}
    d.update(kw)
    return _pad_opt(d)

def reaction(id_, text, options=None, actions=None, conditions=None, show_native_exit=False, game_res=0, **kw):
    d = {"id": id_, "text": text, "showNativeExit": show_native_exit, "gameRes": game_res,
         "actions": list(actions or []), "conditions": list(conditions or []),
         "options": list(options or [])}
    d.update(kw)
    return d

def dialogue(npc_archetype, options):
    return {"npcArchetype": npc_archetype, "entryOptions": list(options)}

def write_json(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as f:
        json.dump(data, f, ensure_ascii=False, indent=2)

# ---------------- validator ----------------
def _walk_opts(options, errs, ctx):
    seen = set()
    for o in options:
        if not isinstance(o, dict): errs.append(f"{ctx}: option not object"); continue
        oid = o.get("id", "")
        if not oid: errs.append(f"{ctx}: option without id (text={o.get('text','')!r})")
        elif oid in seen: errs.append(f"{ctx}: duplicate option id {oid}")
        seen.add(oid)
        if not o.get("text"): errs.append(f"{ctx}/{oid}: empty text")
        for k in ("conditions", "actions"):
            for it in o.get(k, []) or []:
                t = it.get("type")
                if k == "conditions" and t not in COND_TYPES: errs.append(f"{ctx}/{oid}: bad condition type {t}")
                if k == "actions" and t not in ACTION_TYPES: errs.append(f"{ctx}/{oid}: bad action type {t}")
                if t in ("GlobalBool","GlobalNums","SetGlobalBool","SetGlobalNums","QuestNode","Reputation","Timer","GiveBuff","GiveParameter","StartQuest","QuestDone","RemoveQuest","GiveItem") and not it.get("key"):
                    errs.append(f"{ctx}/{oid}: {t} without key")
                if t == "GiveRecipe" and int(it.get("value", 0)) <= 0:
                    errs.append(f"{ctx}/{oid}: GiveRecipe must put recipe id in value (HoboEX reads action.value), got value={it.get('value')} key={it.get('key')!r}")
        for r in o.get("reactions", []) or []:
            rid = r.get("id","")
            if not rid: errs.append(f"{ctx}/{oid}: reaction without id")
            if not r.get("text"): errs.append(f"{ctx}/{oid}/{rid}: empty text")
            _walk_opts(r.get("options", []), errs, f"{ctx}/{oid}/{rid}")

def validate(path):
    errs, warns = [], []
    files = []
    if os.path.isdir(path):
        for dp, _, fns in os.walk(path):
            for f in fns:
                if f.endswith(".json"): files.append(os.path.join(dp, f))
    else:
        files = [path]
    for fp in files:
        rel = os.path.relpath(fp, path) if os.path.isdir(path) else os.path.basename(fp)
        try:
            data = json.load(open(fp, encoding="utf-8"))
        except Exception as e:
            errs.append(f"{rel}: JSON parse error: {e}"); continue
        if "dialogues" in data:
            for d in data["dialogues"]:
                if not d.get("npcArchetype"): errs.append(f"{rel}: dialogue without npcArchetype")
                _walk_opts(d.get("entryOptions", []), errs, rel + "/" + str(d.get("npcArchetype")))
            # global duplicate option ids across file
            allids = []
            def collect(o_):
                for o in o_:
                    allids.append(o.get("id",""))
                    for r in o.get("reactions", []) or []: collect(r.get("options", []))
            for d in data["dialogues"]: collect(d.get("entryOptions", []))
            dups = {x for x in allids if x and allids.count(x) > 1}
            if dups: errs.append(f"{rel}: duplicate ids across file: {sorted(dups)[:5]}")
        if "quests" in data:
            qids = set()
            for q in data["quests"]:
                qid = q.get("questID","")
                if not qid: errs.append(f"{rel}: quest without questID")
                if qid in qids: errs.append(f"{rel}: duplicate questID {qid}")
                qids.add(qid)
                nids = [n.get("id") for n in q.get("nodes", [])]
                if q.get("firstNodeID") not in nids: errs.append(f"{rel}/{qid}: firstNodeID not in nodes")
                if len(nids) != len(set(nids)): errs.append(f"{rel}/{qid}: duplicate node ids")
                for n in q.get("nodes", []):
                    for nx in n.get("nextNodeIDs", []) or []:
                        if nx not in nids: errs.append(f"{rel}/{qid}: nextNodeID {nx} missing")
        if "consumables" in data:
            for c in data["consumables"]:
                if len(c.get("changes", [])) != 8: errs.append(f"{rel}: consumable {c.get('id')} changes != 8 (HoboEX IndexOutOfRange)")
        if "scraps" in data:
            ids = [s.get("id") for s in data["scraps"]]
            if len(ids) != len(set(ids)): errs.append(f"{rel}: duplicate scrap ids")
    return errs, warns

if __name__ == "__main__":
    cmd = sys.argv[1] if len(sys.argv) > 1 else "validate"
    target = sys.argv[2] if len(sys.argv) > 2 else r"D:/HoboMOD/02_源码/chef_mod_dev"
    if cmd == "validate":
        errs, warns = validate(target)
        for w in warns: print("WARN", w)
        for e in errs: print("ERR ", e)
        print(("OK " if not errs else "FAIL ") + f"{len(errs)} errors, {len(warns)} warnings  ({target})")
        sys.exit(1 if errs else 0)
