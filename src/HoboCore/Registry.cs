using System.Collections.Generic;
using UnityEngine;
using Game;

namespace HoboCore;

/// <summary>统一注册入口（目前：把克隆自原版的 HideoutInterior 家具塞进 ItemDatabase.items）。</summary>
public static class Registry
{
    public static readonly Dictionary<uint, BaseItem> Custom = new Dictionary<uint, BaseItem>();

    /// <summary>克隆一件原版家具（如 472 生锈的锅）为新的 HideoutInterior：新 id、新名字/描述，模型/行为沿用模板。</summary>
    public static HideoutInterior RegisterHideoutClone(uint newId, uint templateId, string title, string description)
    {
        Core.Init();
        if (ItemDatabase.items == null) { Core.Log.LogError("[HoboCore] ItemDatabase.items is null"); return null; }
        // v2.68：id 冲突检测——这个号已被别的条目占了（多半是别的 mod 也用了同号），日志报警，仍然注册（覆盖）
        if (ItemDatabase.items.ContainsKey(newId))
        {
            var old = ItemDatabase.GetItem(newId);
            Core.Log.LogWarning($"[HoboCore] id {newId} 已被占用（{(old != null ? old.GetType().Name + " '" + old.title + "'" : "null")}）—— 别的 mod 也用了这个号？我们的 '{title}' 会覆盖它");
        }
        var tplBase = ItemDatabase.GetItem(templateId);
        var tpl = tplBase != null ? tplBase.TryCast<HideoutInterior>() : null;
        if (tpl == null) { Core.Log.LogError($"[HoboCore] template {templateId} is not HideoutInterior (got {tplBase?.GetType().Name})"); return null; }
        var clone = tpl.Clone().TryCast<HideoutInterior>();
        if (clone == null) { Core.Log.LogError("[HoboCore] clone TryCast failed"); return null; }
        clone.id = newId;
        clone.title = title;
        clone.description = description;
        ItemDatabase.items[newId] = clone;
        Custom[newId] = clone;
        Core.Log.LogInfo($"[HoboCore] registered HideoutInterior {newId} '{title}' (clone of {templateId})");
        return clone;
    }

    /// <summary>把注册的家具挂上我们自己的模型 prefab（interop 里 HideoutInterior.prefab 是 GameObject 属性）。</summary>
    public static void SetHideoutModel(HideoutInterior item, GameObject prefab)
    {
        if (item == null || prefab == null) return;
        item.prefab = prefab;
    }
}
