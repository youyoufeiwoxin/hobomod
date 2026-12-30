using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace HoboCore;

/// <summary>AssetBundle 加载器：从 Core.BundleDir 读 .bundle 并缓存；GetAsset 拿 GameObject 等。</summary>
public static class BundleLoader
{
    static readonly Dictionary<string, AssetBundle> _cache = new Dictionary<string, AssetBundle>();

    public static AssetBundle Load(string bundleFile)
    {
        Core.Init();
        if (_cache.TryGetValue(bundleFile, out var cached) && cached != null) return cached;
        string p = Path.IsPathRooted(bundleFile) ? bundleFile : Path.Combine(Core.BundleDir, bundleFile);
        if (!File.Exists(p)) { Core.Log.LogError("[HoboCore] bundle not found: " + p); return null; }
        var b = AssetBundle.LoadFromFile(p);
        if (b == null) { Core.Log.LogError("[HoboCore] AssetBundle.LoadFromFile failed: " + p); return null; }
        _cache[bundleFile] = b;
        Core.Log.LogInfo("[HoboCore] bundle loaded: " + bundleFile);
        return b;
    }

    /// <summary>返回 UnityEngine.Object（GameObject/Sprite/Texture2D…），找不到返回 null。</summary>
    public static Object LoadAsset(string bundleFile, string assetName)
    {
        var b = Load(bundleFile);
        if (b == null) return null;
        var o = b.LoadAsset<Object>(assetName);
        if (o == null)
        {
            // 退一步：按容器里的完整路径找（assets/prefabs/cauldron.prefab）
            var all = b.GetAllAssetNames();
            string want = (assetName + ".prefab").ToLowerInvariant();
            foreach (var an in all)
            {
                if (an != null && an.ToLowerInvariant().EndsWith("/" + want)) { o = b.LoadAsset<Object>(an); break; }
            }
        }
        if (o == null) Core.Log.LogError($"[HoboCore] asset '{assetName}' not found in {bundleFile} (have: {string.Join(",", b.GetAllAssetNames())})");
        return o;
    }

    public static GameObject LoadGameObject(string bundleFile, string assetName)
    {
        var b = Load(bundleFile);
        if (b == null) return null;
        // 注意：必须用 GameObject 做泛型实参（LoadAsset<Object> 拿到的包装类型是 UnityEngine.Object，as GameObject 会 null）
        GameObject go = null;
        try { go = b.LoadAsset<GameObject>(assetName); } catch { }
        if (go == null)
        {
            var all = b.GetAllAssetNames();
            string want = (assetName + ".prefab").ToLowerInvariant();
            foreach (var an in all)
            {
                if (an != null && an.ToLowerInvariant().EndsWith("/" + want)) { try { go = b.LoadAsset<GameObject>(an); } catch { } break; }
            }
        }
        if (go == null) Core.Log.LogError($"[HoboCore] GameObject '{assetName}' not found in {bundleFile}");
        return go;
    }

    public static string[] ListAssets(string bundleFile)
    {
        var b = Load(bundleFile);
        return b == null ? new string[0] : b.GetAllAssetNames();
    }

    public static void UnloadAll()
    {
        foreach (var b in _cache.Values) if (b != null) b.Unload(false);
        _cache.Clear();
    }
}
