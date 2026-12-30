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
    static ManualLogSource L => AlchemyPlugin.L;

    static string StageFile() { return "teacher_stage_" + HoboCore.SaveScope.WorldKey() + ".json"; }
    public static int Stage() { try { return HoboCore.StateFile.Load<int>(StageFile(), 0); } catch { return 0; } }
    static void SetStage(int v) { try { HoboCore.StateFile.Save(StageFile(), v); } catch (Exception e) { L.LogWarning("[Teacher] SetStage: " + e.Message); } }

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
            L.LogInfo("[Teacher] injected arch 3100 into Pub inside (count=" + inside.Archetypes.Count + ")");
        }
        catch (Exception e) { L.LogWarning("[Teacher] inject: " + e.Message); }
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
            int stage = Stage(); if (stage < 0) stage = 0; if (stage > 4) stage = 4;
            bool hasHerb = false;
            try { hasHerb = Character.Instance.GetCountOfItemFromInventory(HerbId) > 0; } catch { }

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
                default:
                    rootText = "……坐下吧。";
                    if (hasNext)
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

            var oA = MkOpt(optId, optText, false, null); oA.nextIndxs.Add(1);
            opts.Add(oA); // 0
            var oBye = MkOpt(OptBye, "[离开]", true, "#bb786b");
            opts.Add(oBye); // 1

            root.nextIndxs.Add(0); root.nextIndxs.Add(1);
            rA.nextIndxs.Add(1); // 反应后只剩 [离开]，要推进得重新对话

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
                if (st < 4) { L.LogInfo("[Teacher] teach blocked (stage=" + st + ")"); return; }
                var beh = AlchemyBehaviour.Inst; var db = beh != null ? beh.Db : null;
                if (beh == null || db == null || db.recipes == null) return;
                for (int i = 0; i < db.recipes.Count; i++)
                {
                    var rc = db.recipes[i];
                    if (!beh.KnowsRecipe(rc.result)) { beh.LearnRecipe(rc.result); L.LogInfo("[Teacher] taught recipe result=" + rc.result + " (" + rc.note + ")"); break; }
                }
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
    public static void Prefix(Game.Inside ins) { TeacherNpc.EnsureInjected(ins); }
}

[HarmonyPatch(typeof(ConversationActive), "SelectOption")]
public static class PatchTeacherTeach
{
    public static void Postfix(FMC_Option myOption) { TeacherNpc.OnSelect(myOption); }
}
