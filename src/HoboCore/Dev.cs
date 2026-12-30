using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace HoboCore;

/// <summary>通用 dev 命令通道：往 BepInEx/plugins/HoboCore/cmd_in.txt 写一行命令（如 "alchemy give 383"），
/// 由调用 Dev.Tick() 的插件在 Update 里轮询执行，结果追加写到 cmd_out.txt。
/// 用法：Dev.Register("alchemy", args => { ... return "结果文本"; });
/// </summary>
public static class Dev
{
    static readonly Dictionary<string, Func<string, string>> _handlers = new Dictionary<string, Func<string, string>>();
    static string InPath => Path.Combine(Core.Dir, "cmd_in.txt");
    static string OutPath => Path.Combine(Core.Dir, "cmd_out.txt");

    public static void Register(string name, Func<string, string> handler)
    {
        Core.Init();
        _handlers[name] = handler;
    }

    /// <summary>默认通道（cmd_in.txt → cmd_out.txt），给 HoboAlchemy 用。</summary>
    public static void Tick() { TickFile(InPath, OutPath); }

    /// <summary>多插件通道：每个插件用自己的 owner 文件（cmd_in_&lt;owner&gt;.txt → cmd_out_&lt;owner&gt;.txt）。
    /// 注意：各插件引的是自己目录下的 HoboCore.dll 副本，静态 handler 表不共享 → 每个插件必须有自己的 owner 文件。</summary>
    public static void Tick(string owner)
    {
        if (string.IsNullOrEmpty(owner)) { Tick(); return; }
        TickFile(Path.Combine(Core.Dir, "cmd_in_" + owner + ".txt"), Path.Combine(Core.Dir, "cmd_out_" + owner + ".txt"));
    }

    static void TickFile(string inPath, string outPath)
    {
        try
        {
            if (!File.Exists(inPath)) return;
            string text = File.ReadAllText(inPath).Trim();
            File.Delete(inPath);
            if (text.Length == 0) return;
            var parts = text.Split(new[] { ' ' }, 2);
            string cmd = parts[0];
            string arg = parts.Length > 1 ? parts[1].Trim() : "";
            string res;
            if (string.Equals(cmd, "probe", StringComparison.OrdinalIgnoreCase))
            {
                try { res = Probe.Run(arg); } catch (Exception e) { res = "probe ERR " + e.GetType().Name + ": " + e.Message; }
            }
            else if (_handlers.TryGetValue(cmd, out var h))
            {
                try { res = h(arg) ?? "ok"; }
                catch (Exception e) { res = "ERR " + e.GetType().Name + ": " + e.Message; }
            }
            else res = "ERR unknown command: " + cmd + " (have: " + string.Join(",", _handlers.Keys) + ")";
            File.AppendAllText(outPath, DateTime.Now.ToString("HH:mm:ss") + " [" + text + "] -> " + res + "\n");
            Core.Log.LogInfo("[Dev] " + text + " -> " + res);
        }
        catch (Exception e) { Core.Log.LogWarning("[Dev] Tick failed: " + e.Message); }
    }
}
