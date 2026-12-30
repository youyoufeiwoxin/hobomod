using System;
using System.Text;
using BepInEx.Logging;
using Game;
using HarmonyLib;

namespace HoboAlchemy;

/// <summary>炼药老师 NPC（正式版，v2.72）：archetype 3100「卡雷尔」，住 Pajzl 酒吧（place=Pub 的内景）。
/// - 名字：Harmony 后置 StringsManager.GetNameArchetype
/// - 对话：Harmony 前缀 ConversationManager.GetConversationFromFile 返回我们造的 FMC_Map
/// - 进内景列表：Harmony 前缀 GUIInsideManager.SetInside → 把 3100 加进 Pub 的 Archetypes（和 v2.71 探针同一套）
/// - 教配方：Harmony 后置 ConversationActive.SelectOption → 选「教我炼药」时学下一个未学的配方（alchemy.json recipes，写 alchemy_known_&lt;guid&gt;.json）
/// </summary>
public static class TeacherNpc
{
    public const int ArchId = 3100;
    public const string NpcName = "卡雷尔";
    public const string OptTeach = "UB_TCH_TEACH";
    static ManualLogSource L => AlchemyPlugin.L;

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

    static FMC_Reaction MkReact(string id, string text, int[] next)
    {
        var r = new FMC_Reaction();
        r.id = id; r.rat = 1; r.qv = -1; r.hasExit = string.IsNullOrEmpty(text) ? false : true;
        if (!string.IsNullOrEmpty(text)) r.t = text;
        r.nextIndxs = new Il2CppSystem.Collections.Generic.List<int>();
        if (next != null) for (int i = 0; i < next.Length; i++) r.nextIndxs.Add(next[i]);
        return r;
    }

    public static FMC_Map GetMap()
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

        var map = new FMC_Map();
        map.isHobo = false;
        map.archetype = (NPCAttributes.Archetype)ArchId;
        map.title = NpcName;
        var reacts = new Il2CppSystem.Collections.Generic.List<FMC_Reaction>();
        var opts = new Il2CppSystem.Collections.Generic.List<FMC_Option>();

        var root = new FMC_Reaction();
        root.id = "TCH_ROOT"; root.check = true; root.hardCheck = true; root.rat = 1; root.qv = -1;
        root.nextIndxs = new Il2CppSystem.Collections.Generic.List<int>();
        root.nextIndxs.Add(0);
        if (hasNext) root.nextIndxs.Add(1);
        root.nextIndxs.Add(2);

        var rIntro = MkReact("TCH_INTRO", "以前在药房打杂。熬了三十年药，手抖了，就搬到这儿坐着了。", new int[] { 0, 1, 2 });
        if (!hasNext) rIntro.nextIndxs = new Il2CppSystem.Collections.Generic.List<int>();
        // 重新按状态挂 nextIndxs
        rIntro.nextIndxs = new Il2CppSystem.Collections.Generic.List<int>();
        rIntro.nextIndxs.Add(0);
        if (hasNext) rIntro.nextIndxs.Add(1);
        rIntro.nextIndxs.Add(2);

        var rTeach = MkReact("TCH_TEACH", "拿好这一方：" + nextNote + "。药材自己凑，火候自己看。熬坏了，别来找我。", null);
        rTeach.nextIndxs.Add(0);
        if (hasNext) rTeach.nextIndxs.Add(1);
        rTeach.nextIndxs.Add(2);

        var rDone = MkReact("TCH_DONE", "该教的都教了......剩下的路，你自己走。", null);
        rDone.nextIndxs.Add(0); rDone.nextIndxs.Add(2);

        reacts.Add(root);       // 0
        reacts.Add(rIntro);     // 1
        reacts.Add(rTeach);     // 2
        reacts.Add(rDone);      // 3

        var o0 = new FMC_Option("你是哪位？", false, false); o0.id = "TCH_WHO"; o0.rat = 1; o0.qv = -1;
        o0.nextIndxs = new Il2CppSystem.Collections.Generic.List<int>(); o0.nextIndxs.Add(1);
        opts.Add(o0);

        var o1 = new FMC_Option(hasNext ? "教我炼药。" : "还有别的方子吗？", false, false); o1.id = OptTeach; o1.rat = 1; o1.qv = -1;
        o1.nextIndxs = new Il2CppSystem.Collections.Generic.List<int>(); o1.nextIndxs.Add(hasNext ? 2 : 3);
        opts.Add(o1);

        var o2 = new FMC_Option("[离开]", false, false); o2.id = "TCH_BYE"; o2.rat = 1; o2.qv = -1; o2.isLast = true; o2.col2 = "#bb786b";
        o2.nextIndxs = new Il2CppSystem.Collections.Generic.List<int>();
        opts.Add(o2);

        map.reacts = reacts; map.opts = opts; map.firstIndx = 0;
        try { map.AfterDeserialize(); } catch (Exception ex) { L.LogWarning("[Teacher] AfterDeserialize: " + ex.Message); }
        L.LogInfo("[Teacher] map built: total=" + total + " known=" + known + " next=" + nextId + " opts=" + opts.Count);
        return map;
    }

    public static void OnSelect(FMC_Option myOption)
    {
        try
        {
            if (myOption == null || myOption.id != OptTeach) return;
            var beh = AlchemyBehaviour.Inst; var db = beh != null ? beh.Db : null;
            if (beh == null || db == null || db.recipes == null) return;
            for (int i = 0; i < db.recipes.Count; i++)
            {
                var rc = db.recipes[i];
                if (!beh.KnowsRecipe(rc.result)) { beh.LearnRecipe(rc.result); L.LogInfo("[Teacher] taught recipe result=" + rc.result + " (" + rc.note + ")"); break; }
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
