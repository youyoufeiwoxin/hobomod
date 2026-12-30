using System;
using System.IO;
using BepInEx.Logging;

namespace HoboCore;

/// <summary>HoboCore 公共库入口：目录约定、日志、初始化。
/// 部署位置：BepInEx/plugins/HoboCore/HoboCore.dll
///   BepInEx/plugins/HoboCore/data/*.json      （改完自动热重载）
///   BepInEx/plugins/HoboCore/bundles/*.bundle （AssetBundle）
/// 其他插件引用 HoboCore.dll 并调用 Core.Init() / BundleLoader / JsonData / Registry。
/// </summary>
public static class Core
{
    public const string Name = "HoboCore";
    public const string Version = "0.1.0";
    public static ManualLogSource Log;
    static bool _init;
    /// <summary>安静模式：HoboCore/插件默认少打日志（需要在 Core.Dir 放一个 verbose.txt 才打开详细启动日志）。</summary>
    public static bool Verbose = false;

    // 固定指向 plugins/HoboCore（不论 HoboCore.dll 从哪个插件目录被加载）
    public static string Dir => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(typeof(Core).Assembly.Location)), "HoboCore");
    public static string DataDir => Path.Combine(Dir, "data");
    public static string BundleDir => Path.Combine(Dir, "bundles");

    public static void Init()
    {
        if (_init) return;
        _init = true;
        Log = Logger.CreateLogSource("HoboCore");
        try { Verbose = File.Exists(Path.Combine(Dir, "verbose.txt")); } catch { }
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(BundleDir);
        Log.LogInfo($"[HoboCore] init v{Version} at {Dir}");
        SelfCheck();
    }

    /// <summary>启动自检：游戏/Unity/BepInEx 版本 + interop 类型是否可用 + 打印已禁用的功能开关。只记录，不抛异常。</summary>
    public static void SelfCheck()
    {
        try { Log.LogInfo($"[HoboCore] self-check: Unity={UnityEngine.Application.unityVersion} game={UnityEngine.Application.version} BepInEx={typeof(BepInEx.Unity.IL2CPP.BasePlugin).Assembly.GetName().Version}"); }
        catch (Exception e) { Log.LogWarning("[HoboCore] self-check env read failed: " + e.Message); }
        try { var t = typeof(Game.ItemDatabase); Log.LogInfo("[HoboCore] interop OK: " + t.FullName); }
        catch (Exception e) { Log.LogError("[HoboCore] interop type missing (Game.ItemDatabase): " + e.Message); }
        try { foreach (var kv in Feature.AllFlags()) Log.LogInfo($"[HoboCore] feature '{kv.Key}' = {(kv.Value ? "on" : "OFF")}"); }
        catch { }
    }
}
