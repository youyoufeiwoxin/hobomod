using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using UnityEngine;

namespace HoboSpellbook;

// 「神秘」页左页的分区注册表：一块内容 = 一个 MysticSection（标题/条目数/图标/文字/点击）。
// 以后要加新内容（别的图鉴、手册……）：写一个 Build 函数 new 一个 MysticSection 加进列表就行，页面骨架不用动。
public class MysticStat { public Sprite Icon; public string Text; }

public class MysticSection
{
    public string Id;
    public string Title;
    public string Layout;      // "grid"=原版库存格（图一） / "list"=原版制作清单（图二）
    public Func<int> Count;
    public Func<int, Sprite> Icon;
    public Func<int, string> Name;         // 详情卡标题
    public Func<int, string> Line1;        // 详情卡第一行（小字）
    public Func<int, string> Text;         // 详情卡右侧文字（配方=功能说明）
    public Func<int, List<MysticStat>> Stats;   // 详情卡右侧图标数值行（法术=魔力/冷却/效果）
    public Func<int, bool> IsDimmed;       // 图标置灰（可空）
    public Action<int> OnClick;            // 点击条目（可空）
}

// sections.json 的数据模型（HoboCore/data/sections.json）
public class SectionEntryDef { public string icon { get; set; } public string name { get; set; } public string line1 { get; set; } public string text { get; set; } }
public class SectionSpecDef { public string id { get; set; } public string title { get; set; } public string layout { get; set; } public string source { get; set; } public List<SectionEntryDef> entries { get; set; } }
public class SectionFileDef { public List<SectionSpecDef> sections { get; set; } }

// 药水配方数据（读 HoboCore 的 alchemy.json）
public class AlchemyRecipeDef { public uint a { get; set; } public uint b { get; set; } public uint c { get; set; } public uint result { get; set; } public string func { get; set; } public float dur { get; set; } }
public class AlchemyMatDef { public uint id { get; set; } public string name { get; set; } }
public class AlchemyFileDef { public List<AlchemyMatDef> materials { get; set; } public List<AlchemyRecipeDef> recipes { get; set; } }

public static class AlchemyBook
{
    static bool _loaded;
    public static readonly List<AlchemyRecipeDef> Recipes = new List<AlchemyRecipeDef>();
    static readonly Dictionary<uint, string> _names = new Dictionary<uint, string>();

    public static void EnsureLoaded()
    {
        if (_loaded) return; _loaded = true;
        try
        {
            var dir = Path.GetDirectoryName(typeof(AlchemyBook).Assembly.Location);
            var p = Path.GetFullPath(Path.Combine(dir, "..", "HoboCore", "data", "alchemy.json"));
            if (!File.Exists(p)) { SpellbookPlugin.L.LogWarning("[Spell] alchemy.json not found: " + p); return; }
            var def = JsonSerializer.Deserialize<AlchemyFileDef>(File.ReadAllText(p));
            if (def == null) return;
            if (def.materials != null) foreach (var m in def.materials) if (m != null) _names[m.id] = m.name;
            if (def.recipes != null) Recipes.AddRange(def.recipes);
            SpellbookPlugin.L.LogInfo("[Spell] alchemy recipes loaded: " + Recipes.Count);
        }
        catch (Exception e) { SpellbookPlugin.L.LogWarning("[Spell] alchemy.json: " + e.Message); }
    }

    public static string MatName(uint id)
    {
        string n; if (_names.TryGetValue(id, out n)) return n;
        try { var bi = Game.ItemDatabase.GetItem(id, 1, false, true); if (bi != null && !string.IsNullOrEmpty(bi.title)) return bi.title; } catch { }
        return "#" + id;
    }

    public static string MaterialsText(AlchemyRecipeDef r)
    {
        var cnt = new Dictionary<uint, int>();
        foreach (var id in new[] { r.a, r.b, r.c }) { if (id == 0) continue; if (!cnt.ContainsKey(id)) cnt[id] = 0; cnt[id]++; }
        var parts = new List<string>();
        foreach (var kv in cnt) parts.Add(MatName(kv.Key) + " ×" + kv.Value);
        return string.Join(" · ", parts);
    }

    // ---- 配方知识：读 HoboCore 目录的 alchemy_known.json（HoboAlchemy 在锅上搓成功时把 result id 写进去；以后 NPC/任务教会也写这里）----
    static readonly HashSet<uint> _known = new HashSet<uint>();
    static DateTime _knownMtime = DateTime.MinValue;
    static string _knownKey = "";
    static string SaveKey() { return HoboCore.SaveScope.WorldKey(); }
    static string KnownPath()
    {
        var dir = Path.GetDirectoryName(typeof(AlchemyBook).Assembly.Location);
        return Path.GetFullPath(Path.Combine(dir, "..", "HoboCore", "alchemy_known_" + (SaveKey()) + ".json"));
    }
    public static void RefreshKnown()
    {
        try
        {
            string key = SaveKey(); string p = KnownPath();
            var mt = _knownMtimeFor(key);
            if (key == _knownKey && mt == _knownMtime) return;
            _knownKey = key; _knownMtime = mt;
            _known.Clear();
            var l = HoboCore.StateFile.Load<List<uint>>("alchemy_known_" + key + ".json");
            if (l != null) foreach (var x in l) _known.Add(x);
        }
        catch (Exception e) { SpellbookPlugin.L.LogWarning("[Spell] alchemy_known: " + e.Message); }
    }

    static DateTime _knownMtimeFor(string key) { try { string kp = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(AlchemyBook).Assembly.Location), "..", "HoboCore", "alchemy_known_" + key + ".json")); return File.Exists(kp) ? File.GetLastWriteTimeUtc(kp) : DateTime.MinValue; } catch { return DateTime.MinValue; } }
    // ---- 配方来源：HoboAlchemy 的 TeacherNpc 每教一个写一条 teacher_taught_<guid>.json ----
    static readonly HashSet<uint> _taught = new HashSet<uint>();
    static DateTime _taughtMtime = DateTime.MinValue;
    static string _taughtKey = "";
    static DateTime TaughtMtimeFor(string key) { try { string kp = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(AlchemyBook).Assembly.Location), "..", "HoboCore", "teacher_taught_" + key + ".json")); return File.Exists(kp) ? File.GetLastWriteTimeUtc(kp) : DateTime.MinValue; } catch { return DateTime.MinValue; } }
    public static void RefreshTaught()
    {
        try
        {
            string key = SaveKey(); var mt = TaughtMtimeFor(key);
            if (key == _taughtKey && mt == _taughtMtime) return;
            _taughtKey = key; _taughtMtime = mt;
            _taught.Clear();
            var l = HoboCore.StateFile.Load<List<uint>>("teacher_taught_" + key + ".json");
            if (l != null) foreach (var x in l) _taught.Add(x);
        }
        catch (Exception e) { SpellbookPlugin.L.LogWarning("[Spell] teacher_taught: " + e.Message); }
    }
    public static bool TaughtByTeacher(uint result) { RefreshTaught(); return _taught.Contains(result); }

    public static int KnownCount() { RefreshKnown(); int k = 0; foreach (var r in Recipes) if (r != null && _known.Contains(r.result)) k++; return k; }
    public static AlchemyRecipeDef KnownAt(int i)
    {
        RefreshKnown(); int k = 0;
        foreach (var r in Recipes) { if (r == null || !_known.Contains(r.result)) continue; if (k == i) return r; k++; }
        return null;
    }
    public static string ItemDesc(uint result)
    {
        try { var it = Game.ItemDatabase.GetItem(result, 1, false, true); if (it != null && !string.IsNullOrEmpty(it.description)) return it.description; } catch { }
        return "";
    }
    public static string MaterialsLines(AlchemyRecipeDef r)
    {
        var cnt = new Dictionary<uint, int>();
        foreach (var id in new[] { r.a, r.b, r.c }) { if (id == 0) continue; if (!cnt.ContainsKey(id)) cnt[id] = 0; cnt[id]++; }
        var parts = new List<string>();
        foreach (var kv in cnt) parts.Add(MatName(kv.Key) + " ×" + kv.Value);
        return string.Join("\n", parts);
    }
}
