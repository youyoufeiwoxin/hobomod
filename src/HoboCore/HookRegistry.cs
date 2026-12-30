using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace HoboCore;

/// <summary>集中登记并应用所有 Harmony patch（P2 §10）：
/// - 逐个 patch 类 try/catch，记录 命中目标（类名.方法名）/ 失败原因 / 所属程序集+版本
/// - 没找到目标方法 → 记 WARN 跳过（不抛异常、不拖垮插件）
/// - 用法：HookRegistry.ApplyAll(new Harmony("id"), typeof(MyPlugin).Assembly);  HookRegistry.Status()
/// 注意：HoboDevTools（分享包里的独立探针插件）不引用 HoboCore，仍用它自己的 Harmony，不走这里。</summary>
public static class HookRegistry
{
    public class Entry { public string name; public string asm; public string targets; public bool ok; public string err; }
    static readonly List<Entry> _all = new List<Entry>();

    public static void ApplyAll(Harmony harmony, Assembly asm)
    {
        Core.Init();
        string an = asm != null ? (asm.GetName().Name + " " + asm.GetName().Version) : "?";
        int ok = 0, bad = 0;
        foreach (var t in asm.GetTypes())
        {
            var attrs = t.GetCustomAttributes(typeof(HarmonyPatch), true);
            if (attrs == null || attrs.Length == 0) continue;
            try
            {
                var proc = harmony.CreateClassProcessor(t);
                var ms = proc.Patch();
                var tg = new List<string>();
                if (ms != null) foreach (var m in ms) tg.Add((m.DeclaringType != null ? m.DeclaringType.Name : "?") + "." + m.Name);
                if (tg.Count == 0)
                {
                    _all.Add(new Entry { name = t.Name, asm = an, ok = false, err = "no target" }); bad++;
                    Core.Log.LogWarning("[Hook] " + t.Name + " (" + an + ") 没找到目标方法，跳过");
                    continue;
                }
                _all.Add(new Entry { name = t.Name, asm = an, targets = string.Join(",", tg), ok = true });
                ok++;
                Core.Log.LogInfo("[Hook] " + t.Name + " -> " + string.Join(",", tg) + " OK");
            }
            catch (Exception ex)
            {
                _all.Add(new Entry { name = t.Name, asm = an, ok = false, err = ex.Message }); bad++;
                Core.Log.LogWarning("[Hook] " + t.Name + " (" + an + ") 打不上，跳过: " + ex.Message);
            }
        }
        Core.Log.LogInfo("[Hook] " + an + ": applied " + ok + " ok, " + bad + " skipped");
    }

    public static string Status()
    {
        var parts = new List<string>();
        foreach (var e in _all) parts.Add(e.name + (e.ok ? "->" + e.targets : " SKIP(" + e.err + ")"));
        return parts.Count == 0 ? "none" : string.Join(" | ", parts);
    }
}
