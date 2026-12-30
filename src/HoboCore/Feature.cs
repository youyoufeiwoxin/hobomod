using System;
using System.Collections.Generic;

namespace HoboCore;

/// <summary>功能开关 + 报错边界：每个模块用 Feature.Safe("名字", () => {...}) 包住逻辑。
/// - features.json（可选）：{"alchemy": true, "planting": false}，热重载，false=禁用该模块
/// - 运行期同一模块累计异常 >= MaxErrors(=8) → 自动禁用该模块并写 error 日志，不拖垮游戏
/// </summary>
public static class Feature
{
    public const int MaxErrors = 8;
    class Stat { public int errors; public string last; }
    static readonly Dictionary<string, Stat> _stats = new Dictionary<string, Stat>();
    static readonly HashSet<string> _disabled = new HashSet<string>();
    static Dictionary<string, bool> _flags;
    static DateTime _flagsMtime;

    static Dictionary<string, bool> Flags()
    {
        try
        {
            var p = JsonData.PathOf("features.json");
            if (!System.IO.File.Exists(p)) return null;
            var t = System.IO.File.GetLastWriteTimeUtc(p);
            if (_flags == null || t != _flagsMtime)
            {
                _flags = JsonData.Get<Dictionary<string, bool>>("features.json");
                _flagsMtime = t;
            }
        }
        catch { }
        return _flags;
    }

    public static IEnumerable<KeyValuePair<string, bool>> AllFlags()
        => Flags() ?? (IEnumerable<KeyValuePair<string, bool>>)new KeyValuePair<string, bool>[0];

    public static bool IsEnabled(string name)
    {
        if (_disabled.Contains(name)) return false;
        var f = Flags();
        if (f != null && f.TryGetValue(name, out var on)) return on;
        return true;
    }

    public static void Disable(string name, string why)
    {
        if (_disabled.Add(name))
        {
            Core.Init();
            Core.Log.LogError($"[HoboCore] feature '{name}' DISABLED: {why}");
        }
    }

    public static void Safe(string name, Action act)
    {
        if (!IsEnabled(name)) return;
        try { act(); }
        catch (Exception e) { Report(name, e); }
    }

    public static T Safe<T>(string name, Func<T> f, T fallback)
    {
        if (!IsEnabled(name)) return fallback;
        try { return f(); }
        catch (Exception e) { Report(name, e); return fallback; }
    }

    static void Report(string name, Exception e)
    {
        Core.Init();
        if (!_stats.TryGetValue(name, out var s)) { s = new Stat(); _stats[name] = s; }
        s.errors++; s.last = e.Message;
        if (s.errors <= 3) Core.Log.LogError($"[HoboCore] feature '{name}' error #{s.errors}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
        else if (s.errors == 4) Core.Log.LogError($"[HoboCore] feature '{name}' keeps failing, further errors silent");
        if (s.errors >= MaxErrors) Disable(name, "too many errors: " + s.last);
    }
}
