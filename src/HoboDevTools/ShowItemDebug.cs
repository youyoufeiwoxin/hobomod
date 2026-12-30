using System;
using System.Text;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using Game;

namespace HoboDevTools;

/// <summary>调试（v2.79）：给 GUISheetItemDetailContent.ShowItem 挂 prefix，打印 this/item/price + 哪个属性是 null，
/// 用来查 HoboAccessorySlot hover 详情调用 Show 时 ShowItem 里的 NRE。</summary>
[HarmonyPatch(typeof(GUISheetItemDetailContent), "ShowItem")]
public static class PatchShowItemDebug
{
    static ManualLogSource L => DevPlugin.L;
    public static void Prefix(GUISheetItemDetailContent __instance, Game.BaseItem _item, float priceModificator)
    {
        try
        {
            var sb = new StringBuilder("[ShowItem] this=").Append(__instance != null);
            sb.Append(" item=").Append(_item == null ? "null" : ((int)_item.id) + ":" + _item.title);
            sb.Append(" price=").Append(priceModificator);
            if (__instance != null)
            {
                var props = __instance.GetType().GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                var nulls = new StringBuilder();
                foreach (var p in props)
                {
                    if (p.GetIndexParameters().Length > 0) continue;
                    try { var v = p.GetValue(__instance); if (v == null) nulls.Append(p.Name).Append(","); } catch { }
                }
                sb.Append(" nullProps=[").Append(nulls).Append("]");
            }
            L.LogInfo(sb.ToString());
        }
        catch (Exception e) { L.LogWarning("[ShowItem] dbg: " + e.Message); }
    }
}
