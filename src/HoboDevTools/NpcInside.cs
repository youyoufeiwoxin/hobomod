using System;
using System.Text;
using BepInEx.Logging;
using Game;
using HarmonyLib;
using UnityEngine;

namespace HoboDevTools;

/// <summary>Inside（建筑内景）探针 v1（NPC 落地用）：
///   inside list [max] [arch]   —— 列 Props_Manager.allInsides（index pos place archetypes）
///   inside add &lt;idx&gt; [arch]   —— 把 archetype（默认 3100 老陈）加进该内景的 Archetypes 列表
///   inside open &lt;idx&gt;         —— 调 Inside.CreateGUI() 开内景 UI（原版：显示内景 NPC 列表）</summary>
public static class NpcInside
{
    static ManualLogSource L => DevPlugin.L;
    static Game.Props_Manager PM() => UnityEngine.Object.FindObjectOfType<Game.Props_Manager>();

    public static string Cmd(string[] p)
    {
        try
        {
            var pm = PM();
            if (pm == null) return "no Props_Manager";
            var arr = pm.allInsides;
            if (arr == null) return "allInsides null";
            string sub = p.Length > 1 ? p[1] : "list";
            if (sub == "list")
            {
                int max = p.Length > 2 ? int.Parse(p[2]) : 15;
                int filter = p.Length > 3 ? int.Parse(p[3]) : -1;
                var sb = new StringBuilder();
                sb.Append("allInsides=").Append(arr.Length).Append(" :");
                int shown = 0;
                for (int i = 0; i < arr.Length && shown < max; i++)
                {
                    var ins = arr[i]; if (ins == null) continue;
                    if (filter >= 0)
                    {
                        bool has = false;
                        try { var ar = ins.Archetypes; if (ar != null) for (int k = 0; k < ar.Count; k++) if ((int)ar[k] == filter) has = true; } catch { }
                        if (!has) continue;
                    }
                    string ars = "";
                    try { var ar = ins.Archetypes; if (ar != null) for (int k = 0; k < ar.Count; k++) ars += (k > 0 ? "," : "") + (int)ar[k]; } catch { ars = "?"; }
                    var pos = default(Vector3);
                    try { pos = ins.ActualPosition; } catch { }
                    string pt = ""; try { pt = ins.MyPlaceType.ToString(); } catch { }
                    sb.Append("\n  #").Append(i).Append(" pos=").Append(pos.x.ToString("F0")).Append(",").Append(pos.z.ToString("F0")).Append(" place=").Append(pt).Append(" arch=[").Append(ars).Append("]");
                    shown++;
                }
                return sb.ToString();
            }
            if (sub == "add" || sub == "ensure")
            {
                int idx = int.Parse(p[2]);
                int arch = p.Length > 3 ? int.Parse(p[3]) : NpcProbe.ArchId;
                if (idx < 0 || idx >= arr.Length) return "idx out of range 0.." + (arr.Length - 1);
                var ins = arr[idx]; if (ins == null) return "inside null";
                var ar = ins.Archetypes;
                if (ar == null) { ar = new Il2CppSystem.Collections.Generic.List<NPCAttributes.Archetype>(); ins.Archetypes = ar; }
                for (int k = 0; k < ar.Count; k++) if ((int)ar[k] == arch) return "inside #" + idx + " already has arch " + arch + " (count=" + ar.Count + ")";
                ar.Add((NPCAttributes.Archetype)arch);
                ins.Archetypes = ar;
                L.LogInfo("[Inside] #" + idx + " +arch " + arch + " -> count=" + ins.Archetypes.Count);
                return "inside #" + idx + " added arch " + arch + " count=" + ins.Archetypes.Count;
            }
            if (sub == "open")
            {
                int idx = int.Parse(p[2]);
                if (idx < 0 || idx >= arr.Length) return "idx out of range";
                var ins = arr[idx]; if (ins == null) return "inside null";
                L.LogInfo("[Inside] open #" + idx + " calling CreateGUI()");
                ins.CreateGUI();
                return "inside #" + idx + " CreateGUI called";
            }
            if (sub == "get")
            {
                int idx = int.Parse(p[2]);
                uint src = p.Length > 3 ? uint.Parse(p[3]) : 0u;
                if (idx < 0 || idx >= arr.Length) return "idx out of range";
                var ins = arr[idx]; if (ins == null) return "inside null";
                var res = ins.GetInsiders(src);
                if (res == null) return "GetInsiders -> null";
                var sb3 = new StringBuilder();
                sb3.Append("inside #").Append(idx).Append(" GetInsiders(").Append(src).Append(") n=").Append(res.Length);
                for (int k = 0; k < res.Length; k++) { var x = res[k]; sb3.Append("\n  [").Append(k).Append("] ").Append(x == null ? "null" : ((int)x.archetype).ToString() + " " + x.GetType().Name); }
                return sb3.ToString();
            }
            if (sub == "info")
            {
                int idx = int.Parse(p[2]);
                var ins = arr[idx]; if (ins == null) return "inside null";
                var sb4 = new StringBuilder();
                var ap = ins.ActualPosition;
                sb4.Append("ActualPosition=").Append(ap.x.ToString("F2")).Append(",").Append(ap.y.ToString("F2")).Append(",").Append(ap.z.ToString("F2"));
                sb4.Append(" InArea=").Append(ins.InArea);
                var ip = ins.GetIconPosition(); sb4.Append(" iconPos=").Append(ip.x.ToString("F2")).Append(",").Append(ip.y.ToString("F2")).Append(",").Append(ip.z.ToString("F2"));
                var cv = ins.MyCanvas; sb4.Append(" canvas=").Append(cv != null ? cv.transform.position.x.ToString("F1") + "," + cv.transform.position.y.ToString("F1") + "," + cv.transform.position.z.ToString("F1") + " inDist=" + cv.isInDistance : "null");
                var hr = ins.OpeningHours; sb4.Append(" hours=").Append(hr.x).Append("-").Append(hr.y);
                sb4.Append(" wantLock=").Append(ins.WantLock);
                var plm = Game.PlayerManager.Instance; var pp = plm != null ? plm.transform.position : default(Vector3);
                sb4.Append(" player=").Append(pp.x.ToString("F1")).Append(",").Append(pp.y.ToString("F1")).Append(",").Append(pp.z.ToString("F1"));
                sb4.Append(" dist=").Append(Vector3.Distance(pp, ap).ToString("F1"));
                try
                {
                    System.Reflection.MethodInfo mi = null; foreach (var mm in typeof(Game.Inside).GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)) { if (mm.Name == "IsInteractive" && mm.GetParameters().Length == 2) { mi = mm; break; } }
                    if (mi != null)
                    {
                        object[] oa = new object[] { default(Game.BaseLocker.Reason), 0u };
                        bool ok2 = (bool)mi.Invoke(ins, oa);
                        sb4.Append(" isInteractive=").Append(ok2).Append(" reason=").Append(oa[0]);
                    }
                    else sb4.Append(" (no IsInteractive)");
                }
                catch (Exception e9) { sb4.Append(" isiERR=").Append(e9.InnerException != null ? e9.InnerException.Message : e9.Message); }
                return sb4.ToString();
            }
            if (sub == "talk")
            {
                int idx = int.Parse(p[2]);
                int arch = p.Length > 3 ? int.Parse(p[3]) : NpcProbe.ArchId;
                if (idx < 0 || idx >= arr.Length) return "idx out of range";
                var ins = arr[idx]; if (ins == null) return "inside null";
                var res = ins.GetInsiders(0);
                if (res == null) return "GetInsiders null";
                InsiderNPC target = null;
                for (int k = 0; k < res.Length; k++) if (res[k] != null && (int)res[k].archetype == arch) { target = res[k]; break; }
                if (target == null) return "no insider with arch " + arch + " in GetInsiders (n=" + res.Length + ")";
                var tk = target.TryCast<ITalkable>();
                if (tk == null) return "TryCast<ITalkable> null";
                var gm = UI.GUIManager.Instance;
                if (gm == null) return "GUIManager null";
                try { L.LogInfo("[Inside] conv active=" + gm.GUIConversation.IsActive); } catch { }
                L.LogInfo("[Inside] talk #" + idx + " arch " + arch + " -> StartConversation + CreateGUIConversation");
                try { if (gm.GUIConversation != null && gm.GUIConversation.IsActive) { gm.CloseGUIConversation(); gm.GUIConversation.IsActive = false; gm.GUIInside.ClosedConversation(); L.LogInfo("[Inside] auto closetalk before talk"); } } catch (Exception ec) { L.LogWarning("[Inside] auto closetalk: " + ec.Message); }
                try { var gim = gm.GUIInside; if (gim != null) gim.StartConversation(); } catch (Exception ee) { L.LogWarning("[Inside] GUIInside.StartConversation: " + ee.Message); }
                gm.CreateGUIConversation(tk, true, false, false);
                return "inside #" + idx + " talk arch " + arch + " -> CreateGUIConversation called";
            }
            if (sub == "closetalk")
            {
                try { var gm2 = UI.GUIManager.Instance; if (gm2 != null) { string a0 = ""; try { a0 = "active=" + gm2.GUIConversation.IsActive; } catch {} gm2.CloseGUIConversation(); System.Threading.Thread.Sleep(300); string a1 = ""; try { a1 = "active=" + gm2.GUIConversation.IsActive; } catch {} try { if (gm2.GUIConversation.IsActive) gm2.GUIConversation.IsActive = false; } catch (Exception e3) { a1 += " setFAIL:" + e3.Message; } try { gm2.GUIInside.ClosedConversation(); } catch (Exception e4) { a1 += " ccFAIL:" + e4.Message; } return "closetalk called " + a0 + " -> " + a1; } return "closetalk no gm"; }
                catch (Exception e2) { return "closetalk ERR " + e2.Message; }
            }
            if (sub == "ui")
            {
                var gm = UnityEngine.Object.FindObjectOfType<UI.GUIInsideManager>();
                if (gm == null) return "no GUIInsideManager instance";
                var sb = new StringBuilder();
                DumpTree(gm.transform, 0, sb, 0);
                return sb.ToString();
            }
            return "usage: inside list [max] [arch] | inside add <idx> [arch] | inside open <idx>";
        }
        catch (Exception ex) { L.LogWarning("[Inside] " + ex); return "inside ERR " + ex.Message; }
    }

    static void DumpTree(Transform t, int d, StringBuilder sb, int n)
    {
        if (t == null || n > 600 || d > 10) return;
        sb.Append("\n").Append(new string(' ', d * 2)).Append(t.name);
        try { var tmp = t.GetComponent<TMPro.TMP_Text>(); if (tmp != null && !string.IsNullOrEmpty(tmp.text)) sb.Append(" [").Append(tmp.text.Replace("\n", " ")).Append("]"); } catch { }
        for (int i = 0; i < t.childCount; i++) DumpTree(t.GetChild(i), d + 1, sb, n);
    }

    /// <summary>v2.71：自动注入——打开内景时把 archetype 3100 加进该内景的 Archetypes（先只塞 Pub 酒吧）。</summary>
    public static void EnsureInjected(Game.Inside inside)
    {
        try
        {
            if (inside == null) return;
            PlaceOfInterest.PlaceType pt;
            try { pt = inside.MyPlaceType; } catch { return; }
            if (pt != PlaceOfInterest.PlaceType.Pub) return;
            var ar = inside.Archetypes;
            if (ar == null) { ar = new Il2CppSystem.Collections.Generic.List<NPCAttributes.Archetype>(); inside.Archetypes = ar; }
            for (int k = 0; k < ar.Count; k++) if ((int)ar[k] == NpcProbe.ArchId) return;
            ar.Add((NPCAttributes.Archetype)NpcProbe.ArchId);
            inside.Archetypes = ar;
            L.LogInfo("[NpcInside] injected arch " + NpcProbe.ArchId + " into Pub inside (count=" + inside.Archetypes.Count + ")");
        }
        catch (Exception e) { L.LogWarning("[NpcInside] inject: " + e.Message); }
    }
}
