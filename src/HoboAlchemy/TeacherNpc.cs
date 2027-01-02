using System;
using System.Text;
using BepInEx.Logging;
using Game;
using HarmonyLib;

namespace HoboAlchemy;

/// <summary>炼药老师「卡雷尔」（v2.76 改版）：躲在 Pub 酒吧里的魔法师，不亮身份。
/// 故事推进（stage 0..4，存 per-save HoboCore.StateFile teacher_stage_&lt;worldGUID&gt;.json）：
///  0 陌生人：你是哪位？ → 「喝你的酒。……一个糟老头子，有什么好问的。」（stage→1）
///  1 他嘴动了：你刚才念的什么？ → 「……没什么。你听错了。」（杯里的酒晃了一下，stage→2）
///  2 酒面结冰：你会魔法。 → 「……小声点。……想学？拿株草药来。」（stage→3）
///  3 要草药（383）：有草药 → 「草药，带来了。」消耗 1，stage→4；没有 → 「草药去哪儿找？」
///  4 门徒：教我炼药。→ 教下一个配方（11 个）；学完 → 「还有别的方子吗？」→「该教的都教了......」
/// 每次对话只推进一格；反应后只留「[离开]」，要再续得重新对话（地图按 stage 重建）。</summary>
public static class TeacherNpc
{
    public const int ArchId = 3100;
    public const string NpcName = "卡雷尔";
    public const uint HerbId = 383;
    public const string OptWho = "TCH_WHO", OptMutter = "TCH_MUTTER", OptMagic = "TCH_MAGIC", OptAskHerb = "TCH_ASKHERB", OptGiveHerb = "TCH_HERB", OptTeach = "UB_TCH_TEACH", OptDone = "TCH_DONE", OptBye = "TCH_BYE";
    public const string OptAskBrew = "TCH_ASKBREW", OptGiveBrew = "TCH_BREW", OptWhy = "TCH_WHY";
    public const uint BrewPotionId = 1343;   // 铁胃药（第二道门槛：学徒试炼——自己熬一瓶来）
    static ManualLogSource L => AlchemyPlugin.L;

    static string StageFile() { return "teacher_stage_" + HoboCore.SaveScope.WorldKey() + ".json"; }
    public static int Stage() { try { return HoboCore.StateFile.Load<int>(StageFile(), 0); } catch { return 0; } }
    static void SetStage(int v) { try { HoboCore.StateFile.Save(StageFile(), v); } catch (Exception e) { L.LogWarning("[Teacher] SetStage: " + e.Message); } }

    // 「从卡雷尔这儿学的」配方 id 列表（per-save；法术书配方详情里标来源用）
    static string TaughtFile() { return "teacher_taught_" + HoboCore.SaveScope.WorldKey() + ".json"; }
    static void RecordTaught(uint result)
    {
        try
        {
            var l = HoboCore.StateFile.Load<System.Collections.Generic.List<uint>>(TaughtFile());
            if (l == null) l = new System.Collections.Generic.List<uint>();
            if (l.Contains(result)) return;
            l.Add(result);
            HoboCore.StateFile.Save(TaughtFile(), l);
        }
        catch (Exception e) { L.LogWarning("[Teacher] RecordTaught: " + e.Message); }
    }

    // 立绘：原版 GUIInsideManager.heads 是 Archetype → Sprite 的字典（OnAwake 里 Resources.LoadAll 后按 archetype 名填），
    // 没有 3100 → 用 defaultHead（灰剪影）。这里借 Hobo_Dedek(11) 那张「兜帽+花白胡子老头」给 3100（每次进内景/开对话前补一次）。
    public const int HeadSourceArch = 11;
    public static void EnsureHead(UI.GUIInsideManager gim)
    {
        try
        {
            if (gim == null) return;
            var heads = gim.Heads;
            if (heads == null) return;
            if (heads.ContainsKey((NPCAttributes.Archetype)ArchId)) return;
            UnityEngine.Sprite sp = null;
            if (heads.ContainsKey((NPCAttributes.Archetype)HeadSourceArch)) sp = heads[(NPCAttributes.Archetype)HeadSourceArch];
            if (sp == null) return;
            heads[(NPCAttributes.Archetype)ArchId] = sp;
            L.LogInfo("[Teacher] head sprite for 3100 <- " + sp.name);
        }
        catch (Exception e) { L.LogWarning("[Teacher] head: " + e.Message); }
    }

    public static void EnsureInjected(Game.Inside inside)
    {
        try
        {
            if (inside == null) return;
            PlaceOfInterest.PlaceType pt;
            try { pt = inside.MyPlaceType; } catch { return; }
            if (pt != PlaceOfInterest.PlaceType.Pub) return;
            var ar = inside.Archetypes;
            if (ar == null) { ar = new Il2CppSystem.Collections.Generic.List<NPCAttributes.Archetype>(); inside.Archetypes = ar; }
            for (int k = 0; k < ar.Count; k++) if ((int)ar[k] == ArchId) return;
            ar.Add((NPCAttributes.Archetype)ArchId);
            inside.Archetypes = ar;
            EnsureReputation();
            L.LogInfo("[Teacher] injected arch 3100 into Pub inside (count=" + inside.Archetypes.Count + ")");
        }
        catch (Exception e) { L.LogWarning("[Teacher] inject: " + e.Message); }
    }

    // v2.87：把 3100 写进原版数据——世界加载时一次性塞进 Pub 的 Inside.Archetypes（不再是等 SetInside 才临时塞），
    // 并补登记 ArchetypeInfo（ArchetypesManager.archetypes，缺了会回退 default）和声望字典条目。
    static bool _archetypeInfoOk; static bool _dictWarned;
    public static void EnsureReputation()
    {
        try
        {
            if (Character.reputations == null) return;
            var key = (NPCAttributes.Archetype)ArchId;
            if (!Character.reputations.ContainsKey(key)) Character.reputations[key] = 0;
        }
        catch (Exception e) { L.LogWarning("[Teacher] EnsureReputation: " + e.Message); }
    }

    public static void EnsureArchetypeInfo()
    {
        try
        {
            var sbf = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            object raw = null;
            var f = typeof(Game.ArchetypesManager).GetField("archetypes", sbf);
            if (f != null) raw = f.GetValue(null);
            if (raw == null) { var pr = typeof(Game.ArchetypesManager).GetProperty("archetypes", sbf); if (pr != null) raw = pr.GetValue(null); }
            var dict = raw as Il2CppSystem.Collections.Generic.Dictionary<NPCAttributes.Archetype, Game.ArchetypeInfo>;
            if (dict == null) { if (!_dictWarned) { _dictWarned = true; L.LogWarning("[Teacher] EnsureArchetypeInfo: dict null raw=" + (raw != null ? raw.GetType().FullName : "null")); } return; }
            if (dict.ContainsKey((NPCAttributes.Archetype)ArchId)) { _archetypeInfoOk = true; return; }
            Game.ArchetypeInfo src = null;
            try { if (dict.ContainsKey((NPCAttributes.Archetype)5)) src = dict[(NPCAttributes.Archetype)5]; } catch { }   // Specific_Hektor（也泡在 Pub）
            if (src == null) { foreach (var kv in dict) { src = kv.Value; if (src != null) break; } }
            if (src == null) return;
            var info = new Game.ArchetypeInfo();
            info.voiceType = src.voiceType; info.voiceIndex = src.voiceIndex; info.defaultBT = src.defaultBT;
            info.shopTable = src.shopTable; info.sellTable = src.sellTable; info.beggingPrimTable = src.beggingPrimTable; info.beggingSecondTable = src.beggingSecondTable;
            info.pricePercentSell = src.pricePercentSell; info.pricePercentShop = src.pricePercentShop;
            info.isRandom = src.isRandom; info.randomMin = src.randomMin; info.randomMax = src.randomMax; info.differentMinMax = src.differentMinMax;
            info.defense = src.defense; info.strength = src.strength; info.criticalChance = src.criticalChance;
            dict[(NPCAttributes.Archetype)ArchId] = info;
            _archetypeInfoOk = true;
            L.LogInfo("[Teacher] archetype info registered for 3100 (clone of 5)");
        }
        catch (Exception e) { L.LogWarning("[Teacher] EnsureArchetypeInfo: " + e.Message); }
    }

    public static void EnsureWorld()
    {
        try
        {
            var pm = UnityEngine.Object.FindObjectOfType<Game.Props_Manager>();
            var arr = pm != null ? pm.allInsides : null;
            int n = 0;
            if (arr != null)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    var ins = arr[i]; if (ins == null) continue;
                    PlaceOfInterest.PlaceType pt; try { pt = ins.MyPlaceType; } catch { continue; }
                    if (pt != PlaceOfInterest.PlaceType.Pub) continue;
                    EnsureInjected(ins); n++;
                }
            }
            EnsureArchetypeInfo();
            EnsureReputation();
            L.LogInfo("[Teacher] EnsureWorld: pub insides=" + n + " archetypeInfo=" + _archetypeInfoOk);
        }
        catch (Exception e) { L.LogWarning("[Teacher] EnsureWorld: " + e.Message); }
    }

    static FMC_Reaction MkReact(string id, string text)
    {
        var r = new FMC_Reaction();
        r.id = id; r.rat = 1; r.qv = -1; r.hasExit = !string.IsNullOrEmpty(text);
        if (!string.IsNullOrEmpty(text)) r.t = text;
        r.nextIndxs = new Il2CppSystem.Collections.Generic.List<int>();
        return r;
    }

    static FMC_Option MkOpt(string id, string text, bool last, string col2)
    {
        var o = new FMC_Option(text, false, false);
        o.id = id; o.rat = 1; o.qv = -1;
        o.nextIndxs = new Il2CppSystem.Collections.Generic.List<int>();
        if (last) { o.isLast = true; if (!string.IsNullOrEmpty(col2)) o.col2 = col2; }
        return o;
    }

    public static FMC_Map GetMap()
    {
        try
        {
            var beh = AlchemyBehaviour.Inst;
            var db = beh != null ? beh.Db : null;
            int total = 0, known = 0; uint nextId = 0; string nextNote = "";
            if (db != null && db.recipes != null)
            {
                total = db.recipes.Count;
                for (int i = 0; i < db.recipes.Count; i++)
                {
                    var rc = db.recipes[i];
                    if (beh.KnowsRecipe(rc.result)) known++;
                    else if (nextId == 0) { nextId = rc.result; nextNote = rc.note ?? ("配方 " + rc.result); }
                }
            }
            bool hasNext = nextId != 0;
            int stage = Stage(); if (stage < 0) stage = 0; if (stage > 6) stage = 6;
            bool hasHerb = false;
            try { hasHerb = Character.Instance.GetCountOfItemFromInventory(HerbId) > 0; } catch { }
            bool hasBrew = false;
            try { hasBrew = Character.Instance.GetCountOfItemFromInventory(BrewPotionId) > 0; } catch { }

            var map = new FMC_Map();
            map.isHobo = false; map.archetype = (NPCAttributes.Archetype)ArchId; map.title = NpcName;
            var reacts = new Il2CppSystem.Collections.Generic.List<FMC_Reaction>();
            var opts = new Il2CppSystem.Collections.Generic.List<FMC_Option>();

            var root = new FMC_Reaction();
            root.id = "TCH_ROOT"; root.check = true; root.hardCheck = true; root.rat = 1; root.qv = -1;
            root.nextIndxs = new Il2CppSystem.Collections.Generic.List<int>();
            reacts.Add(root); // 0

            string optId, optText, reactId, reactText;
            string rootText = null;
            switch (stage)
            {
                case 0:
                    optId = OptWho; optText = "你是哪位？";
                    reactId = "TCH_R_WHO0"; reactText = "喝你的酒。……一个糟老头子，有什么好问的。";
                    break;
                case 1:
                    rootText = "他盯着面前的酒杯，嘴唇动了动。杯里的酒面，晃了一下。";
                    optId = OptMutter; optText = "你刚才念的什么？";
                    reactId = "TCH_R_MUTTER"; reactText = "……没什么。你听错了。";
                    break;
                case 2:
                    rootText = "杯子里的酒结了一层薄冰，还冒着白气。";
                    optId = OptMagic; optText = "你会魔法。";
                    reactId = "TCH_R_MAGIC"; reactText = "……小声点。会一点。你要是嘴不严，我这条命就没了。……想学？拿株草药来。别声张。";
                    break;
                case 3:
                    if (hasHerb)
                    {
                        rootText = "……草药呢？";
                        optId = OptGiveHerb; optText = "草药，带来了。";
                        reactId = "TCH_R_HERB"; reactText = "成色还行。……行了，想学什么？";
                    }
                    else
                    {
                        rootText = "……还没弄来？";
                        optId = OptAskHerb; optText = "草药去哪儿找？";
                        reactId = "TCH_R_ASKHERB"; reactText = "垃圾桶、草药铺子，随你找。别声张。";
                    }
                    break;
                case 5:
                    if (hasBrew)
                    {
                        rootText = "……熬出来了？";
                        optId = OptGiveBrew; optText = "铁胃药，熬好了。";
                        reactId = "TCH_R_BREW"; reactText = "……嗯。手没抖。……行了，接着学吧。";
                    }
                    else
                    {
                        rootText = "……药呢？";
                        optId = OptAskBrew; optText = "怎么熬？";
                        reactId = "TCH_R_ASKBREW"; reactText = "两株草药，一味调料。……三样丢进锅，火候自己看。……别熬糊了。";
                    }
                    break;
                default:
                    rootText = "……坐下吧。";
                    if (stage == 4 && known == 3)
                    {
                        // 教完两方（1342/1343）后，第三次“教我炼药”改成学徒试炼：自己熬一瓶铁胃药来，拿来才继续教
                        optId = OptTeach; optText = "教我炼药。";
                        reactId = "TCH_R_GATE"; reactText = "……停。……方子记在脑子里，手不动，等于没学。……把我教你的那一方熬出来——一瓶【铁胃药】，熬好了拿来。……别拿半吊子糊弄我。";
                    }
                    else if (hasNext)
                    {
                        optId = OptTeach; optText = "教我炼药。";
                        reactId = "TCH_R_TEACH"; reactText = "拿好这一方：" + nextNote + "。药材自己凑，火候自己看。熬坏了，别来找我。";
                    }
                    else
                    {
                        optId = OptDone; optText = "还有别的方子吗？";
                        reactId = "TCH_R_DONE"; reactText = "该教的都教了......剩下的路，你自己走。";
                    }
                    break;
            }
            if (!string.IsNullOrEmpty(rootText)) root.t = rootText;

            var rA = MkReact(reactId, reactText);
            reacts.Add(rA); // 1

            bool addWhy = (stage == 4 || stage == 6);   // 学徒阶段的闲聊：问他为什么躲在这儿
            FMC_Reaction rWhy = null;
            if (addWhy) { rWhy = MkReact("TCH_R_WHY", "……这条街上，没人会多看一眼一个醉老头子。……二十年前，城那边的人可不这么想。……问那么多干什么，学你的。"); reacts.Add(rWhy); /* 2 */ }

            var oA = MkOpt(optId, optText, false, null); oA.nextIndxs.Add(1);
            opts.Add(oA); // 0
            int whyIdx = -1;
            if (addWhy) { whyIdx = opts.Count; var oWhy = MkOpt(OptWhy, "你为什么躲在这儿？", false, null); oWhy.nextIndxs.Add(2); opts.Add(oWhy); }
            var oBye = MkOpt(OptBye, "[离开]", true, "#bb786b");
            opts.Add(oBye);
            int byeIdx = opts.Count - 1;

            for (int oi = 0; oi < opts.Count; oi++) root.nextIndxs.Add(oi);
            rA.nextIndxs.Add(byeIdx); // 反应后只剩 [离开]，要推进得重新对话
            if (rWhy != null) rWhy.nextIndxs.Add(byeIdx);

            map.reacts = reacts; map.opts = opts; map.firstIndx = 0;
            try { map.AfterDeserialize(); } catch (Exception ex) { L.LogWarning("[Teacher] AfterDeserialize: " + ex.Message); }
            L.LogInfo("[Teacher] map built: stage=" + stage + " total=" + total + " known=" + known + " next=" + nextId + " hasHerb=" + hasHerb + " opt=" + optId);
            return map;
        }
        catch (Exception e)
        {
            L.LogWarning("[Teacher] GetMap ERR: " + e);
            var m = new FMC_Map(); m.isHobo = false; m.archetype = (NPCAttributes.Archetype)ArchId; m.title = NpcName;
            m.reacts = new Il2CppSystem.Collections.Generic.List<FMC_Reaction>();
            m.opts = new Il2CppSystem.Collections.Generic.List<FMC_Option>();
            return m;
        }
    }

    public static void OnSelect(FMC_Option myOption)
    {
        try
        {
            if (myOption == null) return;
            string id = myOption.id; int st = Stage();
            if (id == OptWho && st == 0) { SetStage(1); L.LogInfo("[Teacher] stage 0 -> 1"); return; }
            if (id == OptMutter && st == 1) { SetStage(2); L.LogInfo("[Teacher] stage 1 -> 2"); return; }
            if (id == OptMagic && st == 2) { SetStage(3); L.LogInfo("[Teacher] stage 2 -> 3 (ask herb)"); return; }
            if (id == OptGiveHerb)
            {
                int cnt = 0; try { cnt = Character.Instance.GetCountOfItemFromInventory(HerbId); } catch { }
                if (cnt <= 0) { L.LogInfo("[Teacher] give: no herb"); return; }
                try { bool del; Character.Instance.RemoveItem(HerbId, 1, true, out del); } catch (Exception ee) { L.LogWarning("[Teacher] take herb: " + ee.Message); }
                SetStage(4);
                L.LogInfo("[Teacher] stage 3 -> 4 (herb " + cnt + "->" + (cnt - 1) + "), teaching unlocked");
                return;
            }
            if (id == OptTeach)
            {
                if (st == 5) { L.LogInfo("[Teacher] teach blocked (stage=5, waiting for 铁胃药)"); return; }
                if (st < 4) { L.LogInfo("[Teacher] teach blocked (stage=" + st + ")"); return; }
                var beh = AlchemyBehaviour.Inst; var db = beh != null ? beh.Db : null;
                if (beh == null || db == null || db.recipes == null) return;
                int knownNow = 0;
                for (int k = 0; k < db.recipes.Count; k++) if (beh.KnowsRecipe(db.recipes[k].result)) knownNow++;
                if (st == 4 && knownNow == 3) { SetStage(5); L.LogInfo("[Teacher] stage 4 -> 5 (brew trial: 铁胃药 1343)"); return; }
                for (int i = 0; i < db.recipes.Count; i++)
                {
                    var rc = db.recipes[i];
                    if (!beh.KnowsRecipe(rc.result)) { beh.LearnRecipe(rc.result); RecordTaught(rc.result); L.LogInfo("[Teacher] taught recipe result=" + rc.result + " (" + rc.note + ")"); break; }
                }
            }
            if (id == OptGiveBrew)
            {
                int cnt2 = 0; try { cnt2 = Character.Instance.GetCountOfItemFromInventory(BrewPotionId); } catch { }
                if (cnt2 <= 0) { L.LogInfo("[Teacher] give brew: none"); return; }
                try { bool del; Character.Instance.RemoveItem(BrewPotionId, 1, true, out del); } catch (Exception ee) { L.LogWarning("[Teacher] take brew: " + ee.Message); }
                SetStage(6);
                L.LogInfo("[Teacher] stage 5 -> 6 (铁胃药 " + cnt2 + "->" + (cnt2 - 1) + ")");
                return;
            }
        }
        catch (Exception e) { L.LogWarning("[Teacher] OnSelect: " + e.Message); }
    }
}

[HarmonyPatch(typeof(ConversationManager), "GetConversationFromFile")]
public static class PatchTeacherMap
{
    public static bool Prefix(NPCAttributes.Archetype archetype, ref FMC_Map __result)
    {
        if ((int)archetype != TeacherNpc.ArchId) return true;
        try { var gm = UI.GUIManager.Instance; TeacherNpc.EnsureHead(gm != null ? gm.GUIInside : null); } catch { }
        __result = TeacherNpc.GetMap();
        return false;
    }
}

[HarmonyPatch(typeof(Core.Strings.StringsManager), "GetNameArchetype")]
public static class PatchTeacherName
{
    public static void Postfix(NPCAttributes.Archetype arch, ref string __result)
    {
        if ((int)arch == TeacherNpc.ArchId) __result = TeacherNpc.NpcName;
    }
}

[HarmonyPatch(typeof(UI.GUIInsideManager), "SetInside")]
public static class PatchTeacherInside
{
    public static void Prefix(UI.GUIInsideManager __instance, Game.Inside ins) { TeacherNpc.EnsureInjected(ins); TeacherNpc.EnsureHead(__instance); }
}

[HarmonyPatch(typeof(UI.GUIInsideManager), "OnAwake")]
public static class PatchTeacherHead
{
    public static void Postfix(UI.GUIInsideManager __instance) { TeacherNpc.EnsureHead(__instance); }
}

[HarmonyPatch(typeof(ConversationActive), "SelectOption")]
public static class PatchTeacherTeach
{
    public static void Postfix(FMC_Option myOption) { TeacherNpc.OnSelect(myOption); }
}

[HarmonyPatch(typeof(Game.ArchetypesManager), "LoadArchetypesInGames")]
public static class PatchTeacherArchetypeInfo
{
    public static void Postfix() { TeacherNpc.EnsureArchetypeInfo(); }
}

[HarmonyPatch(typeof(Game.Inside), "GetInsiders")]
public static class PatchTeacherInsiders
{
    public static void Prefix(Game.Inside __instance) { TeacherNpc.EnsureInjected(__instance); }
}

[HarmonyPatch(typeof(Game.Props_Manager), "Instance_OnSceneEntered")]
public static class PatchTeacherWorld2
{
    public static void Postfix() { TeacherNpc.EnsureWorld(); }
}
