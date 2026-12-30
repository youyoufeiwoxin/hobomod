using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;

namespace HoboCore;

/// <summary>通用运行时探针（`probe` dev 命令）。不写死游戏类型——靠反射读 Assembly-CSharp 的 interop 类型/静态字段/活实例。
/// 用法（HoboCore 的 cmd_in.txt 通道，由 HoboAlchemy 的 Dev.Tick() 轮询；hobo.py 里是 hobo.alchemy("probe ...")）：
///   probe types &lt;子串&gt;             在 Assembly-CSharp 里按名字找类型（全名/字段数）
///   probe fields &lt;类型&gt;              列字段（interop 里原版字段是属性名）和方法名
///   probe statics &lt;类型&gt; [名字子串]   读静态字段/属性当前值（字典/列表会展开前 12 项）
///   probe obj &lt;类型&gt; [n]             FindObjectsOfType&lt;T&gt;(true) 找活实例，dump 各字段值
///   probe scene &lt;名字子串&gt;           场景里名字匹配的 GameObject（带父链路径）
/// 类型名可写全名（Game.FMC_Map）或短名（FMC_Map）。</summary>
public static class Probe
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    public const string Usage = "probe types <sub> | fields <Type> | statics <Type> [nameSub] [max] | obj <Type> [n] | scene <nameSub> | roots";

    public static string Run(string arg)
    {
        if (string.IsNullOrWhiteSpace(arg)) return Usage;
        arg = arg.Trim();
        int sp = arg.IndexOf(' ');
        string sub = sp < 0 ? arg : arg.Substring(0, sp);
        string rest = sp < 0 ? "" : arg.Substring(sp + 1).Trim();
        switch (sub.ToLowerInvariant())
        {
            case "types": return Types(rest);
            case "fields": return Fields(rest);
            case "statics": return Statics(rest);
            case "obj": return Obj(rest);
            case "scene": return Scene(rest);
            case "roots": return Roots();
            case "tree": return Tree(rest);
            case "dict": return DictLookup(rest);
            case "comps": return Comps(rest);
            default: return Usage;
        }
    }

    static Assembly GameAsm()
    {
        try { return typeof(Game.ItemDatabase).Assembly; } catch { return null; }
    }

    static Type FindType(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        Type best = null;
        var ga = GameAsm();
        if (ga != null)
        {
            try
            {
                foreach (var t in ga.GetTypes())
                {
                    if (t.FullName == name) return t;
                    if (t.Name == name && best == null) best = t;
                }
            }
            catch { }
        }
        if (best != null) return best;
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                foreach (var t in a.GetTypes())
                {
                    if (t.FullName == name) return t;
                    if (t.Name == name && best == null) best = t;
                }
            }
            catch { }
        }
        return best;
    }

    static IEnumerable<object> EnumCol(object col, int max)
    {
        if (col == null) yield break;
        var t = col.GetType();
        if (col is IEnumerable en && !(col is string))
        {
            int c0 = 0;
            foreach (var o in en) { if (c0++ >= max) break; yield return o; }
            yield break;
        }
        MethodInfo ge = null;
        foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance)) if (m.Name == "GetEnumerator" && m.GetParameters().Length == 0) { ge = m; break; }
        if (ge == null) yield break;
        object enumerator = null;
        try { enumerator = ge.Invoke(col, null); } catch { yield break; }
        if (enumerator == null) yield break;
        var et = enumerator.GetType();
        var mnext = et.GetMethod("MoveNext", BindingFlags.Public | BindingFlags.Instance);
        var pcur = et.GetProperty("Current", BindingFlags.Public | BindingFlags.Instance);
        var mcur = et.GetMethod("get_Current", BindingFlags.Public | BindingFlags.Instance);
        if (mnext == null) yield break;
        int n = 0;
        while (n < max)
        {
            object moved;
            try { moved = mnext.Invoke(enumerator, null); } catch { yield break; }
            if (!(moved is bool) || !(bool)moved) yield break;
            object cur = null;
            try { if (pcur != null) cur = pcur.GetValue(enumerator); else if (mcur != null) cur = mcur.Invoke(enumerator, null); } catch { }
            yield return cur; n++;
        }
    }

    static string Fmt(object v, int max = 12, int depth = 0)
    {
        if (v == null) return "null";
        if (v is string s) return "\"" + (s.Length > 60 ? s.Substring(0, 60) + "\u2026" : s) + "\"";
        var t = v.GetType();
        if (t.IsPrimitive || v is decimal || t.IsEnum) return v.ToString();
        if (t.IsGenericType && t.Name.StartsWith("KeyValuePair"))
        {
            try
            {
                object k = null, vv = null; bool ok = false;
                var kp = t.GetProperty("Key"); var vp = t.GetProperty("Value");
                if (kp != null && vp != null) { k = kp.GetValue(v); vv = vp.GetValue(v); ok = true; }
                else
                {
                    var kf = t.GetField("Key"); var vf = t.GetField("Value");
                    if (kf != null && vf != null) { k = kf.GetValue(v); vv = vf.GetValue(v); ok = true; }
                }
                if (ok) return Fmt(k, 3, depth + 1) + "=>" + Fmt(vv, 3, depth + 1);
            }
            catch { }
        }
        if (v is UnityEngine.Object uo) { try { return (uo == null ? "null" : uo.name) + "(" + t.Name + ")"; } catch { return t.Name; } }
        if (depth >= 2) return t.Name;
        int n = -1;
        try { var cp = t.GetProperty("Count", All); if (cp != null) n = Convert.ToInt32(cp.GetValue(v)); } catch { }
        var sb = new StringBuilder(t.Name);
        if (n >= 0) sb.Append(" count=" + n);
        var items = new List<string>();
        try
        {
            if (t.Name.StartsWith("Dictionary"))
            {
                int c0 = 0;
                foreach (var o in EnumCol(v, max)) { if (c0++ >= max) break; items.Add(Fmt(o, 3, depth + 1)); }
            }
            else if (v is IDictionary d)
            {
                foreach (DictionaryEntry e in d) { if (items.Count >= max) break; items.Add(Fmt(e.Key, 3, depth + 1) + "=>" + Fmt(e.Value, 3, depth + 1)); }
            }
            else
            {
                int c0 = 0;
                foreach (var o in EnumCol(v, max)) { if (c0++ >= max) break; items.Add(Fmt(o, 3, depth + 1)); }
            }
        }
        catch { }
        if (items.Count > 0) sb.Append(" [" + string.Join(", ", items) + (n > items.Count ? ", \u2026" : "") + "]");
        return sb.ToString();
    }

    static string Types(string sub)
    {
        if (string.IsNullOrEmpty(sub)) return "usage: probe types <sub>";
        var sb = new StringBuilder(); int c = 0, total = 0;
        var ga = GameAsm();
        if (ga != null)
        {
            try
            {
                foreach (var t in ga.GetTypes())
                {
                    if (t.FullName == null || t.FullName.IndexOf(sub, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    total++;
                    if (c++ >= 60) continue;
                    sb.Append(t.FullName + " ");
                }
            }
            catch (Exception ex) { return "types ERR " + ex.Message; }
        }
        return total == 0 ? "no type matching " + sub : (total + " types: " + sb.ToString());
    }

    static string Fields(string rest)
    {
        var t = FindType(rest);
        if (t == null) return "type not found: " + rest;
        var sb = new StringBuilder();
        sb.Append("== " + t.FullName + " fields: ");
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            sb.Append(p.Name + ":" + p.PropertyType.Name + " ");
        sb.Append("== methods: ");
        int c = 0;
        foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            if (m.IsSpecialName && m.Name.StartsWith("get_")) continue;
            if (c++ >= 80) { sb.Append("..."); break; }
            sb.Append(m.Name + " ");
        }
        return sb.ToString();
    }

    static string Statics(string rest)
    {
        var parts = rest.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "usage: probe statics <Type> [nameSub] [max]";
        var t = FindType(parts[0]);
        if (t == null) return "type not found: " + parts[0];
        string filt = parts.Length > 1 && parts[1].Length > 0 && parts[1] != "-" ? parts[1] : null;
        int max = 12; if (parts.Length > 2) int.TryParse(parts[2], out max);
        var sb = new StringBuilder();
        foreach (var p in t.GetProperties(All))
        {
            try { if (p.GetMethod == null || !p.GetMethod.IsStatic) continue; } catch { continue; }
            if (filt != null && p.Name.IndexOf(filt, StringComparison.OrdinalIgnoreCase) < 0) continue;
            string val; try { val = Fmt(p.GetValue(null, null), max); } catch (Exception ex) { val = "<" + ex.GetType().Name + ">"; }
            sb.Append(p.Name + " = " + val + " ; ");
        }
        foreach (var f in t.GetFields(All))
        {
            if (!f.IsStatic) continue;
            if (f.Name.StartsWith("Native")) continue;
            if (filt != null && f.Name.IndexOf(filt, StringComparison.OrdinalIgnoreCase) < 0) continue;
            string val; try { val = Fmt(f.GetValue(null), max); } catch (Exception ex) { val = "<" + ex.GetType().Name + ">"; }
            sb.Append(f.Name + " = " + val + " ; ");
        }
        return sb.Length == 0 ? "no static fields on " + t.FullName : sb.ToString();
    }

    static string DictLookup(string rest)
    {
        var parts = rest.Split(new[] { ' ' }, 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return "usage: probe dict <Type> <staticDictField> <key>";
        var t = FindType(parts[0]);
        if (t == null) return "type not found: " + parts[0];
        object dict = null;
        foreach (var p in t.GetProperties(All)) { try { if (p.GetMethod != null && p.GetMethod.IsStatic && p.Name == parts[1]) dict = p.GetValue(null, null); } catch { } }
        if (dict == null) foreach (var f in t.GetFields(All)) { try { if (f.IsStatic && f.Name == parts[1]) dict = f.GetValue(null); } catch { } }
        if (dict == null) return "dict field not found or null: " + parts[1];
        var dt = dict.GetType();
        var im = dt.GetMethod("get_Item", All);
        if (im == null) { var ip = dt.GetProperty("Item", All); if (ip != null) im = ip.GetMethod; }
        if (im == null) return "no indexer on " + dt.Name;
        object k = parts[2];
        var pt = im.GetParameters()[0].ParameterType;
        try { if (pt.IsEnum) k = Enum.Parse(pt, parts[2]); else if (pt == typeof(int)) k = int.Parse(parts[2]); else if (pt == typeof(uint)) k = uint.Parse(parts[2]); } catch { }
        object val;
        try { val = im.Invoke(dict, new object[] { k }); } catch (Exception ex) { return "not found: " + parts[2] + " (" + ex.GetType().Name + ")"; }
        if (val == null) return parts[2] + " => null";
        var vt = val.GetType();
        var sb = new StringBuilder(parts[2] + " => " + vt.Name + " {");
        int c = 0;
        foreach (var p in vt.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (c++ >= 30) { sb.Append("..."); break; }
            string v; try { v = Fmt(p.GetValue(val, null), 8); } catch { continue; }
            sb.Append(p.Name + "=" + v + " ");
        }
        sb.Append("}");
        return sb.ToString();
    }

    static string Tree(string rest)
    {
        var parts = rest.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "usage: probe tree <nameSub> [depth] [maxNodes]";
        string sub = parts[0];
        int depth = parts.Length > 1 ? int.Parse(parts[1]) : 4;
        int maxNodes = parts.Length > 2 ? int.Parse(parts[2]) : 80;
        var gos = UnityEngine.Object.FindObjectsOfType<UnityEngine.GameObject>(true);
        UnityEngine.GameObject root = null;
        foreach (var g in gos) { if (g != null && g.name != null && g.name.IndexOf(sub, StringComparison.OrdinalIgnoreCase) >= 0 && g.activeInHierarchy) { root = g; break; } }
        if (root == null) return "no active GameObject matching " + sub;
        var sb = new StringBuilder();
        int count = 0;
        DumpNode(root.transform, 0, depth, maxNodes, ref count, sb);
        return sb.ToString();
    }

    static void DumpNode(UnityEngine.Transform t, int level, int maxDepth, int maxNodes, ref int count, StringBuilder sb)
    {
        if (t == null || count >= maxNodes) return;
        count++;
        sb.Append(new string(' ', level * 2)).Append(t.name);
        if (!t.gameObject.activeSelf) sb.Append(" [off]");
        if (level == 0)
        {
            try
            {
                var comps = t.GetComponents<UnityEngine.Component>();
                sb.Append(" {");
                for (int i = 0; i < comps.Length && i < 15; i++) if (comps[i] != null) sb.Append(comps[i].GetType().Name + " ");
                var mf = t.GetComponent<UnityEngine.MeshFilter>(); var r = t.GetComponent<UnityEngine.Renderer>();
                if (mf != null && mf.sharedMesh != null) sb.Append("mesh=" + mf.sharedMesh.name + " ");
                if (r != null) { var mat = r.sharedMaterial; if (mat != null) sb.Append("mat=" + mat.name + "/" + (mat.shader != null ? mat.shader.name : "?") + " "); }
                sb.Append("}");
            }
            catch { }
        }
        sb.Append("\n");
        if (level >= maxDepth) return;
        for (int i = 0; i < t.childCount && count < maxNodes; i++) DumpNode(t.GetChild(i), level + 1, maxDepth, maxNodes, ref count, sb);
    }

    static string Comps(string rest)
    {
        if (string.IsNullOrEmpty(rest)) return "usage: probe comps <nameSub>";
        var gos = UnityEngine.Object.FindObjectsOfType<UnityEngine.GameObject>(true);
        var sb = new StringBuilder(); int matched = 0;
        foreach (var g in gos)
        {
            if (g == null || g.name == null || g.name.IndexOf(rest, StringComparison.OrdinalIgnoreCase) < 0) continue;
            matched++;
            if (matched > 12) continue;
            sb.Append("[" + g.name + "] ");
            var cs = g.GetComponents<UnityEngine.Component>();
            for (int i = 0; i < cs.Length && i < 15; i++) if (cs[i] != null) sb.Append(cs[i].GetType().Name + " ");
            sb.Append("; ");
        }
        return matched == 0 ? "no GameObject matching " + rest : (matched + " go: " + sb);
    }

    static string Roots()
    {
        try
        {
            var sc = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var gos = sc.GetRootGameObjects();
            var sb = new StringBuilder("scene " + sc.name + " roots=" + gos.Length + ": ");
            int c = 0;
            foreach (var g in gos) { if (g == null) continue; if (c++ >= 80) break; sb.Append(g.name + (g.activeInHierarchy ? "" : "[off]") + " ; "); }
            return sb.ToString();
        }
        catch (Exception ex) { return "roots ERR " + ex.Message; }
    }

    static string Obj(string rest)
    {
        var parts = rest.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "usage: probe obj <Type> [n]";
        var t = FindType(parts[0]);
        if (t == null) return "type not found: " + parts[0];
        int max = parts.Length > 1 ? int.Parse(parts[1]) : 5;
        var mi = typeof(UnityEngine.Object).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(m => m.Name == "FindObjectsOfType" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(bool));
        if (mi == null) return "FindObjectsOfType<T>(bool) not found";
        object arrObj = mi.MakeGenericMethod(t).Invoke(null, new object[] { true });
        var at = arrObj.GetType();
        var lenProp = at.GetProperty("Length") ?? at.GetProperty("Count");
        int alen = lenProp != null ? Convert.ToInt32(lenProp.GetValue(arrObj)) : 0;
        var idxProp = at.GetProperty("Item");
        var sb = new StringBuilder();
        sb.Append(t.Name + " instances=" + alen + " : ");
        for (int i = 0; i < alen && i < max; i++)
        {
            object o = idxProp != null ? idxProp.GetValue(arrObj, new object[] { i }) : null; if (o == null) continue;
            sb.Append("#" + i + " {");
            int c = 0;
            foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (c++ >= 25) { sb.Append("..."); break; }
                string v; try { v = Fmt(p.GetValue(o, null), 5); } catch { continue; }
                sb.Append(p.Name + "=" + v + " ");
            }
            sb.Append("} ");
        }
        return sb.ToString();
    }

    static string PathOf(UnityEngine.Transform tr)
    {
        var sb = new StringBuilder();
        int d = 0;
        while (tr != null && d++ < 8) { if (sb.Length > 0) sb.Insert(0, "/"); sb.Insert(0, tr.name); tr = tr.parent; }
        return sb.ToString();
    }

    static string Scene(string sub)
    {
        if (string.IsNullOrEmpty(sub)) return "usage: probe scene <nameSub>";
        var gos = UnityEngine.Object.FindObjectsOfType<UnityEngine.GameObject>(true);
        var sb = new StringBuilder(); int c = 0, total = 0;
        foreach (var g in gos)
        {
            if (g == null || g.name == null) continue;
            if (g.name.IndexOf(sub, StringComparison.OrdinalIgnoreCase) < 0) continue;
            total++;
            if (c++ >= 30) continue;
            sb.Append(PathOf(g.transform) + (g.activeInHierarchy ? "" : " [inactive]") + " ; ");
        }
        return total == 0 ? "no GameObject matching " + sub : (total + " go: " + sb.ToString());
    }
}
