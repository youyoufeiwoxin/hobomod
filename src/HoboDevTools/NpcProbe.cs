using System;
using BepInEx.Logging;
using Game;
using HarmonyLib;
using UI;
using Il2CppSystem.Collections.Generic;

namespace HoboDevTools;

// NPC 探针（v2.46）：给一个「自定义 archetype (3100)」配名字 + 自造 FMC_Map 对话树，
// 然后用原版 GUIManager.CreateGUIConversation + InsiderNPCNormal 打开原版对话引擎（不改原版对话 UI）。
public static class NpcProbe
{
    public const int ArchId = 3100;
    public const string NpcName = "老陈";
    static ManualLogSource L => DevPlugin.L;
    static FMC_Map _map;

    public static void EnsurePatched()
    {
        try
        {
            var h = new Harmony("local.hobomod.devtools.npcprobe");
            h.PatchAll(typeof(NpcProbe).Assembly);
            L.LogInfo("[NpcProbe] harmony patched (conversation map + archetype name)");
        }
        catch (Exception ex) { L.LogWarning("[NpcProbe] patch failed: " + ex.Message); }
    }

    public static FMC_Map GetMap()
    {
        if (_map != null) return _map;
        var map = new FMC_Map();
        map.isHobo = false;
        map.archetype = (NPCAttributes.Archetype)ArchId;
        map.title = NpcName;
        var reacts = new List<FMC_Reaction>();
        var opts = new List<FMC_Option>();

        // 根反应：nextIndxs → opts 下标
        var root = new FMC_Reaction();
        root.id = "ID_1"; root.check = true; root.hardCheck = true; root.rat = 1; root.qv = -1;
        root.nextIndxs = new List<int>(); root.nextIndxs.Add(0);
        reacts.Add(root);

        var r1 = new FMC_Reaction();
        r1.id = "ID_3"; r1.hasExit = true; r1.rat = 1; r1.qv = -1;
        r1.t = "我是新来的。这条街上的人，我都认得差不多。";
        r1.nextIndxs = new List<int>(); r1.nextIndxs.Add(1);
        reacts.Add(r1);

        var o0 = new FMC_Option("你好，你是谁？", false, false);
        o0.id = "ID_2"; o0.rat = 1; o0.qv = -1;
        o0.nextIndxs = new List<int>(); o0.nextIndxs.Add(1);
        opts.Add(o0);

        var o1 = new FMC_Option("[离开]", false, false);
        o1.id = "ID_4"; o1.rat = 1; o1.qv = -1; o1.isLast = true; o1.col2 = "#bb786b";
        o1.nextIndxs = new List<int>();
        opts.Add(o1);

        map.reacts = reacts; map.opts = opts; map.firstIndx = 0;
        try { map.AfterDeserialize(); } catch (Exception ex) { L.LogWarning("[NpcProbe] AfterDeserialize: " + ex.Message); }
        _map = map;
        L.LogInfo("[NpcProbe] map built: reacts=" + map.reacts.Count + " opts=" + map.opts.Count + " first=" + (map.firstNode != null ? map.firstNode.id : "null"));
        return _map;
    }

    public static string Open()
    {
        try
        {
            var map = GetMap();
            var npc = new InsiderNPCNormal((NPCAttributes.Archetype)ArchId, 0);
            var tk = npc.TryCast<ITalkable>();
            var gm = GUIManager.Instance;
            if (gm == null) return "GUIManager.Instance null";
            L.LogInfo("[NpcProbe] opening conversation, talkable=" + (tk != null) + " map.first=" + (map.firstNode != null ? map.firstNode.id : "null"));
            gm.CreateGUIConversation(tk, true, false, false);
            return "npcprobe: CreateGUIConversation called";
        }
        catch (Exception ex) { L.LogWarning("[NpcProbe] open: " + ex); return "npcprobe ERR " + ex.Message; }
    }
}

[HarmonyPatch(typeof(ConversationManager), "GetConversationFromFile")]
public static class PatchNpcMap
{
    public static bool Prefix(NPCAttributes.Archetype archetype, ref FMC_Map __result)
    {
        if ((int)archetype != NpcProbe.ArchId) return true;
        __result = NpcProbe.GetMap();
        DevPlugin.L.LogInfo("[NpcProbe] served custom map for archetype " + (int)archetype);
        return false;
    }
}

[HarmonyPatch(typeof(Core.Strings.StringsManager), "GetNameArchetype")]
public static class PatchNpcName
{
    public static void Postfix(NPCAttributes.Archetype arch, ref string __result)
    {
        if ((int)arch == NpcProbe.ArchId) __result = NpcProbe.NpcName;
    }
}
