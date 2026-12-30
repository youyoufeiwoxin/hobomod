using System;
using System.Text;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using Game;

namespace HoboDevTools;

/// <summary>诊断（v2.82）：GUISheetItemDetailContent.ShowItem 在 gUISheet.isActive 时会读
/// gUISheet.actualManager（0x138）并在其为 null 时抛 NRE。这个 prefix 只在「isActive 但 actualManager 是 null」
/// 这种不一致状态出现时打一条警告，平时不写日志。</summary>
[HarmonyPatch(typeof(GUISheetItemDetailContent), "ShowItem")]
public static class PatchShowItemDebug
{
    static ManualLogSource L => DevPlugin.L;
    static bool _warned;

    static object Member(object o, string name)
    {
        if (o == null) return null;
        var t = o.GetType();
        var f = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        try { var p = t.GetProperty(name, f); if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(o); } catch { }
        try { var fi = t.GetField(name, f); if (fi != null) return fi.GetValue(o); } catch { }
        return null;
    }

    public static void Prefix(GUISheetItemDetailContent __instance, Game.BaseItem _item, float priceModificator)
    {
        try
        {
            var gm = UI.GUIManager.Instance;
            var sheet = gm != null ? Member(gm, "gUISheet") : null;
            if (gm == null || sheet == null) return;
            var act = Member(sheet, "isActive");
            bool isActive = act is bool b && b;
            var am = Member(sheet, "actualManager");
            if (_item != null && isActive && am == null)
            {
                if (!_warned)
                {
                    _warned = true;
                    var item = _item == null ? "null" : ((int)_item.id) + ":" + _item.title;
                    L.LogWarning("[ShowItem] GUISheet.isActive=true but actualManager=null -> vanilla ShowItem will NRE (item=" + item + " price=" + priceModificator + ")");
                }
            }
            else _warned = false;
        }
        catch { }
    }
}
