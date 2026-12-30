using System;
using System.Text;
using BepInEx.Logging;
using Game;
using HarmonyLib;

namespace HoboAlchemy;

/// <summary>炼药老师 NPC「卡雷尔」（v2.75）= 有故事门槛：先问出他的事（要一瓶伏特加），讲完故事才肯教配方。
/// stage 0 陌生人 → 选「教我炼药。」他让你弄瓶伏特加（stage=1）→ 带酒来（「酒带来了。」消耗 651×1）讲出当年药房的事（stage=2）→ 之后才教配方。
/// 状态存 per-save：HoboCore.StateFile "teacher_stage_&lt;worldGUID&gt;.json"。</summary>
public static class TeacherNpc
{
    public const int ArchId = 3100;
    public const string NpcName = "卡雷尔";
    public const uint VodkaId = 651;
    public const string OptWho = "TCH_WHO", OptAsk = "TCH_ASK", OptTell = "TCH_TELL", OptGive = "TCH_GIVE", OptTeach = "UB_TCH_TEACH", OptDone = "TCH_DONE", OptBye = "TCH_BYE";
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
            int stage = Stage();
            bool hasVodka = false;
            try { hasVodka = Character.Instance.GetCountOfItemFromInventory(VodkaId) > 0; } catch { }

            var map = new FMC_Map();
            map.isHobo = false; map.archetype = (NPCAttributes.Archetype)ArchId; map.title = NpcName;
            var reacts = new Il2CppSystem.Collections.Generic.List<FMC_Reaction>();
            var opts = new Il2CppSystem.Collections.Generic.List<FMC_Option>();

            var root = new FMC_Reaction();
            root.id = "TCH_ROOT"; root.check = true; root.hardCheck = true; root.rat = 1; root.qv = -1;
            root.nextIndxs = new Il2CppSystem.Collections.Generic.List<int>();
            if (stage >= 2) root.t = "……坐下吧。站着挡光。";
            else if (stage == 1) root.t = "……酒呢？";
            else root.t = "……";

            var rWho = MkReact("TCH_WHO_R", "以前在药房熬药。三十年。手抖了，就搬到这儿坐着了。");
            var rAsk = MkReact("TCH_ASK_R", "方子不是白给的。……先去给我弄瓶伏特加来。喝完，我告诉你点事。");
            var rTell = MkReact("TCH_TELL_R", "先弄瓶伏特加来。喝完，我告诉你。");
            var rStory = MkReact("TCH_STORY_R", "……四年前，城东那间药房。我给一个孩子配退烧的药，手一抖，多下了两倍的量。孩子没救回来。药房把我赶出来了。我在这儿坐了四年。……你想学，我就教。这手艺不能跟着我烂在酒里。");
            var rTeach = MkReact("TCH_TEACH_R", "拿好这一方：" + nextNote + "。药材自己凑，火候自己看。熬坏了，别来找我。");
            var rDone = MkReact("TCH_DONE_R", "该教的都教了......剩下的路，你自己走。");

            reacts.Add(root);   // 0
            reacts.Add(rWho);   // 1
            reacts.Add(rAsk);   // 2
            reacts.Add(rTell);  // 3
            reacts.Add(rStory); // 4
            reacts.Add(rTeach); // 5
            reacts.Add(rDone);  // 6

            // 选项
            var oWho = MkOpt(OptWho, "你是哪位？", false, null); oWho.nextIndxs.Add(1); opts.Add(oWho);
            int iAction = -1;
            if (stage <= 0) { var o = MkOpt(OptAsk, "教我炼药。", false, null); o.nextIndxs.Add(2); opts.Add(o); iAction = 2; }
            else if (stage == 1)
            {
                if (hasVodka) { var o = MkOpt(OptGive, "酒带来了。", false, null); o.nextIndxs.Add(4); opts.Add(o); }
                else { var o = MkOpt(OptTell, "你刚才说有事？", false, null); o.nextIndxs.Add(3); opts.Add(o); }
            }
            else if (hasNext) { var o = MkOpt(OptTeach, "教我炼药。", false, null); o.nextIndxs.Add(5); opts.Add(o); }
            else { var o = MkOpt(OptDone, "还有别的方子吗？", false, null); o.nextIndxs.Add(6); opts.Add(o); }
            var oBye = MkOpt(OptBye, "[离开]", true, "#bb786b"); opts.Add(oBye);

            int n = opts.Count;
            // 根：全部选项
            for (int i = 0; i < n; i++) root.nextIndxs.Add(i);
            // 你是哪位 / 你刚才说有事：全部选项（stage 1 的 tell）
            for (int i = 0; i < n; i++) rWho.nextIndxs.Add(i);
            for (int i = 0; i < n; i++) rTell.nextIndxs.Add(i);
            // 说完之后只留 你是哪位 + 离开（不重复触发动作，避免同一地图里连续教）
            rAsk.nextIndxs.Add(0); rAsk.nextIndxs.Add(n - 1);
            rStory.nextIndxs.Add(0); rStory.nextIndxs.Add(n - 1);
            rTeach.nextIndxs.Add(0); rTeach.nextIndxs.Add(n - 1);
            rDone.nextIndxs.Add(0); rDone.nextIndxs.Add(n - 1);

            map.reacts = reacts; map.opts = opts; map.firstIndx = 0;
            try { map.AfterDeserialize(); } catch (Exception ex) { L.LogWarning("[Teacher] AfterDeserialize: " + ex.Message); }
            L.LogInfo("[Teacher] map built: stage=" + stage + " total=" + total + " known=" + known + " next=" + nextId + " hasVodka=" + hasVodka + " opts=" + opts.Count);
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
            string id = myOption.id;
            if (id == OptAsk) { SetStage(1); L.LogInfo("[Teacher] stage -> 1 (ask vodka)"); return; }
            if (id == OptGive)
            {
                int cnt = 0; try { cnt = Character.Instance.GetCountOfItemFromInventory(VodkaId); } catch { }
                if (cnt <= 0) { L.LogInfo("[Teacher] give: no vodka"); return; }
                try { bool del; Character.Instance.RemoveItem(VodkaId, 1, true, out del); } catch (Exception ee) { L.LogWarning("[Teacher] take vodka: " + ee.Message); }
                SetStage(2);
                L.LogInfo("[Teacher] stage -> 2 (story told, vodka " + cnt + "->" + (cnt - 1) + ")");
                return;
            }
            if (id == OptTeach)
            {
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
