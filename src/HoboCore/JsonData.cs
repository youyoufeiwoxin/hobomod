using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HoboCore;

/// <summary>JSON 数据文件读取（Core.DataDir 下），按文件 mtime 自动热重载——改 JSON 不用重启。</summary>
public static class JsonData
{
    class Slot { public DateTime mtime; public object value; }
    static readonly Dictionary<string, Slot> _cache = new Dictionary<string, Slot>();
    static readonly JsonSerializerOptions Opt = new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static string PathOf(string fileName)
        => Path.IsPathRooted(fileName) ? fileName : Path.Combine(Core.DataDir, fileName);

    public static T Get<T>(string fileName) where T : class
    {
        Core.Init();
        string p = PathOf(fileName);
        if (!File.Exists(p)) { Core.Log.LogError("[HoboCore] data not found: " + p); return null; }
        var t = File.GetLastWriteTimeUtc(p);
        if (_cache.TryGetValue(p, out var s) && s.value is T tv && s.mtime == t) return tv;
        try
        {
            var txt = File.ReadAllText(p);
            var v = JsonSerializer.Deserialize<T>(txt, Opt);
            _cache[p] = new Slot { mtime = t, value = v };
            Core.Log.LogInfo("[HoboCore] json loaded (hot): " + Path.GetFileName(p));
            return v;
        }
        catch (Exception e)
        {
            // 解析失败：保留上一次合法数据（last-good），不覆盖缓存
            Core.Log.LogError($"[HoboCore] json parse FAIL {p}: {e.Message}");
            if (_cache.TryGetValue(p, out var prev) && prev.value is T pv) { Core.Log.LogWarning("[HoboCore] using last-good data for " + Path.GetFileName(p)); return pv; }
            return null;
        }
    }

    public static void Invalidate(string fileName) => _cache.Remove(PathOf(fileName));
    public static void InvalidateAll() => _cache.Clear();
}
