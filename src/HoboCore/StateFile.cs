using System;
using System.IO;
using System.Text.Json;

namespace HoboCore;

/// <summary>状态文件：原子写（.tmp → 替换，旧文件留 .bak）+ 版本号 + 读失败回退 .bak。
/// 用法：StateFile.Save("alchemy_known.json", myList); var l = StateFile.Load<List<uint>>("alchemy_known.json");
/// 文件格式：{"v":1,"data":...}；文件放在 HoboCore 目录下。
/// </summary>
public static class StateFile
{
    public const int CurrentVersion = 1;
    public class Envelope<T> { public int v { get; set; } = CurrentVersion; public T data { get; set; } }

    static string PathOf(string fileName) => Path.IsPathRooted(fileName) ? fileName : Path.Combine(Core.Dir, fileName);

    public static T Load<T>(string fileName, T fallback = default)
    {
        Core.Init();
        string p = PathOf(fileName);
        foreach (var f in new[] { p, p + ".bak" })
        {
            if (!File.Exists(f)) continue;
            try
            {
                var env = JsonSerializer.Deserialize<Envelope<T>>(File.ReadAllText(f));
                if (env != null && env.data != null) return env.data;
            }
            catch (Exception e) { Core.Log.LogWarning($"[HoboCore] state read failed {Path.GetFileName(f)}: {e.Message}"); }
        }
        return fallback;
    }

    public static void Save<T>(string fileName, T data)
    {
        Core.Init();
        string p = PathOf(fileName);
        try
        {
            var tmp = p + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new Envelope<T> { v = CurrentVersion, data = data }));
            if (File.Exists(p)) { try { File.Copy(p, p + ".bak", true); } catch { } }
            File.Copy(tmp, p, true);
            File.Delete(tmp);
        }
        catch (Exception e) { Core.Log.LogError($"[HoboCore] state save failed {p}: {e.Message}"); }
    }
}
