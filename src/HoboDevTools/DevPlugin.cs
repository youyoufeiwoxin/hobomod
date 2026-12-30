using System;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Game;
using Game.AI;
using Core.Net;
using UnityEngine;
using UI;
using Invector.vCharacterController;

namespace HoboDevTools;

[BepInPlugin("local.hobomod.devtools", "HoboDevTools", "0.1.0")]
public class DevPlugin : BasePlugin
{
    public const string PluginGuid = "local.hobomod.devtools";
    public const string PluginName = "HoboDevTools";
    public const string PluginVersion = "0.2.0";
    public static ManualLogSource L;
    public override void Load()
    {
        L = Log;
        NpcProbe.EnsurePatched();
        AddComponent<DevBehaviour>();
        L.LogInfo("[Dev] HoboDevTools 0.3.0 loaded: Ctrl+1 lock / Ctrl+2 find npcs / Ctrl+3 sugar / Ctrl+4 Vortex.Bigas4 / Ctrl+5 Trauma2.Libor2 / Ctrl+6 items / Ctrl+7 dump");
    }
}

public class DevBehaviour : MonoBehaviour
{
    static ManualLogSource L => DevPlugin.L;
    bool _lock;
    bool _wasInGame;
    float _nextCheck;
    string _lastCmd = "";
    float _nextPoll;
    static readonly Vector3 SugarFactory = new Vector3(-277.6672f, -62.3f, 116.999f);

    void Update()
    {
        PollCommands();
        bool inGame = PlayerManager.Instance != null;
        if (inGame != _wasInGame) { _wasInGame = inGame; L.LogInfo("[Dev] state inGame=" + inGame); }
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        if (ctrl)
        {
            if (Input.GetKeyDown(KeyCode.Alpha1)) { _lock = !_lock; L.LogInfo("[Dev] stat lock -> " + _lock); if (_lock) LockStats(); }
            if (Input.GetKeyDown(KeyCode.Alpha2)) FindNpcs();
            if (Input.GetKeyDown(KeyCode.Alpha3)) Teleport(SugarFactory);
            if (Input.GetKeyDown(KeyCode.Alpha4)) DriveQuest("Vortex", "Bigas4");
            if (Input.GetKeyDown(KeyCode.Alpha5)) DriveQuest("TotalniTrauma2", "Libor2");
            if (Input.GetKeyDown(KeyCode.Alpha6)) GiveModuleBItems();
            if (Input.GetKeyDown(KeyCode.Alpha7)) { DumpQuest("Vortex"); DumpQuest("TotalniTrauma2"); }
        }
        if (_lock && Time.unscaledTime > _nextCheck) { _nextCheck = Time.unscaledTime + 1f; LockStats(); }
        try { if (Game.KeyManager.GetButtonDownInteract()) { bool cb = false; try { cb = Game.KeyManager.CanBeInteractive(); } catch { } L.LogInfo("[Dev] interact key down; CanBeInteractive=" + cb); } } catch { }
        try { if (Input.GetKeyDown(KeyCode.E)) L.LogInfo("[Dev] KeyDown E (unity input)"); } catch { }
    }

    static void SetParam(BaseParameter.Type t, float value)
    {
        try
        {
            var p = Character.GetParameter(t);
            var pr = p != null ? p.TryCast<ParameterRange>() : null;
            if (pr != null)
            {
                float delta = value - pr.GetValue();
                if (Math.Abs(delta) > 0.01f) pr.ChangeBaseValue(delta, false, false);
            }
        }
        catch (Exception ex) { L.LogWarning("[Dev] SetParam " + t + ": " + ex.Message); }
    }

    static void Fill(BaseParameter.Type t, float pct)
    {
        try { var p = Character.GetParameter(t); var pr = p != null ? p.TryCast<ParameterRange>() : null; if (pr != null) SetParam(t, pr.GetMax() * pct); }
        catch (Exception ex) { L.LogWarning("[Dev] Fill " + t + ": " + ex.Message); }
    }

    static void Zero(BaseParameter.Type t) { SetParam(t, 0f); }

    static void LockStats()
    {
        try
        {
            Fill(BaseParameter.Type.Health, 0.95f);
            Fill(BaseParameter.Type.Food, 0.9f);
            Fill(BaseParameter.Type.Morale, 0.9f);
            Fill(BaseParameter.Type.Freshness, 0.9f);
            Fill(BaseParameter.Type.Warm, 0.95f);
            Fill(BaseParameter.Type.Stamina, 0.95f);
            Zero(BaseParameter.Type.Wet);
            Zero(BaseParameter.Type.Illness);
            Zero(BaseParameter.Type.Toxicity);
            Zero(BaseParameter.Type.Alcohol);
            Zero(BaseParameter.Type.Greatneed);
            Zero(BaseParameter.Type.Smell);
        }
        catch (Exception ex) { L.LogWarning("[Dev] LockStats: " + ex.Message); }
    }

    // 探针：从 plugins/HoboCore/bundles/area_test.bundle 载入测试地块，实例化到玩家头顶 150m，返回坐标（用 tp x y z 跳上去）
    static UnityEngine.AssetBundle _areaBundle; static GameObject _areaGo; static Vector3 _areaPos;
    static string LayerCensus()
    {
        try
        {
            var rs = UnityEngine.Object.FindObjectsOfType<UnityEngine.Renderer>(true);
            var cnt = new int[32]; var sample = new string[32];
            if (rs != null) for (int i = 0; i < rs.Length; i++) { var r = rs[i]; if (r == null) continue; int L = r.gameObject.layer; cnt[L]++; if (sample[L] == null) sample[L] = r.name; }
            var sb = new StringBuilder(); sb.Append("total=" + (rs != null ? rs.Length : -1) + " ");
            for (int L = 0; L < 32; L++) if (cnt[L] > 0) sb.Append("L" + L + "=" + cnt[L] + "(" + sample[L] + ") ");
            return sb.ToString();
        }
        catch (Exception ex) { return "layers ERR " + ex.Message; }
    }

    static string ProbeState()
    {
        var sb = new StringBuilder();
        try { var gp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline; var qp = UnityEngine.QualitySettings.renderPipeline; sb.Append("SRP=" + (gp != null ? gp.name : "null") + " QSRP=" + (qp != null ? qp.name : "null") + " "); } catch (Exception ex) { sb.Append("srpErr " + ex.Message + " "); }
        var cams = UnityEngine.Object.FindObjectsOfType<UnityEngine.Camera>(true);
        if (cams != null) foreach (var c in cams) if (c != null && c.enabled) sb.Append("[cam " + c.name + " pos=" + c.transform.position.ToString("F1") + " fwd=" + c.transform.forward.ToString("F2") + " tgt=" + (c.targetTexture != null ? c.targetTexture.name : "null") + " depth=" + c.depth + " occ=" + c.useOcclusionCulling + " fov=" + c.fieldOfView + "] ");
        foreach (var nm in new string[] { "CubeFront(probe)", "AreaFront(probe)", "AreaTest(probe)" })
        {
            var g = GameObject.Find(nm);
            if (g == null) { sb.Append("[" + nm + " notfound] "); continue; }
            var r = g.GetComponentInChildren<UnityEngine.Renderer>(true);
            string m2 = r != null && r.sharedMaterial != null ? (r.sharedMaterial.name + "/" + (r.sharedMaterial.shader != null ? r.sharedMaterial.shader.name : "noshader")) : "null";
            sb.Append("[" + nm + " active=" + g.activeInHierarchy + " pos=" + g.transform.position.ToString("F1") + " r=" + (r != null ? (r.enabled + "/" + r.isVisible + " mat=" + m2) : "norenderer") + "] ");
            try { UnityEngine.RaycastHit hit; if (UnityEngine.Physics.Raycast(g.transform.position + Vector3.up * 50f, Vector3.down, out hit, 200f)) sb.Append("rayHit=" + hit.collider.name + "@" + hit.point.ToString("F1") + " "); else sb.Append("rayMiss "); } catch (Exception ex) { sb.Append("rayErr=" + ex.Message + " "); }
        }
        return sb.ToString();
    }

    static string CubeFront()
    {
        try
        {
            var cams = UnityEngine.Object.FindObjectsOfType<UnityEngine.Camera>(true);
            UnityEngine.Camera cam = null;
            if (cams != null) foreach (var c in cams) if (c != null && c.enabled && c.name == "Camera") cam = c;
            if (cam == null) return "no cam";
            cam.useOcclusionCulling = false;
            var pos = cam.transform.position + cam.transform.forward * 3f;
            var go = GameObject.CreatePrimitive(UnityEngine.PrimitiveType.Cube);
            go.transform.position = pos;
            go.transform.localScale = new Vector3(1.5f, 1.5f, 1.5f);
            go.name = "CubeFront(probe)";
            var r = go.GetComponent<UnityEngine.Renderer>();
            string mn = r != null && r.sharedMaterial != null ? (r.sharedMaterial.name + "/" + (r.sharedMaterial.shader != null ? r.sharedMaterial.shader.name : "noshader")) : "null";
            return "cubefront at " + pos.ToString("F1") + " mat=" + mn + " camFov=" + cam.fieldOfView + " near=" + cam.nearClipPlane + " far=" + cam.farClipPlane;
        }
        catch (Exception ex) { return "cubefront ERR " + ex.Message; }
    }

    static string BundleFront(string bundle, string asset)
    {
        try
        {
            var plugDir = System.IO.Path.GetDirectoryName(CmdDir());
            var b = UnityEngine.AssetBundle.LoadFromFile(System.IO.Path.Combine(plugDir, "HoboCore", "bundles", bundle));
            if (b == null) return "bundle null " + bundle;
            var prefab = b.LoadAsset<GameObject>(asset);
            if (prefab == null) return "asset null " + asset;
            var cams = UnityEngine.Object.FindObjectsOfType<UnityEngine.Camera>(true);
            UnityEngine.Camera cam = null;
            if (cams != null) foreach (var c in cams) if (c != null && c.enabled && c.name == "Camera") cam = c;
            if (cam == null) return "no cam";
            var pos = cam.transform.position + cam.transform.forward * 3f;
            var go = UnityEngine.Object.Instantiate(prefab, pos, UnityEngine.Quaternion.identity);
            go.name = asset + "(probe)";
            return "spawned " + asset + " at " + pos.ToString("F1") + " scale=" + go.transform.lossyScale.ToString("F2");
        }
        catch (Exception ex) { return "bundlefront ERR " + ex.Message; }
    }

    static string AreaFront()
    {
        try
        {
            if (_areaBundle == null)
            {
                var plugDir = System.IO.Path.GetDirectoryName(CmdDir());
                _areaBundle = UnityEngine.AssetBundle.LoadFromFile(System.IO.Path.Combine(plugDir, "HoboCore", "bundles", "area_test.bundle"));
            }
            if (_areaBundle == null) return "bundle null";
            var prefab = _areaBundle.LoadAsset<GameObject>("AreaTest");
            var cams = UnityEngine.Object.FindObjectsOfType<UnityEngine.Camera>(true);
            UnityEngine.Camera cam = null;
            if (cams != null) foreach (var c in cams) if (c != null && c.enabled && c.name == "Camera") cam = c;
            if (cam == null) return "no cam";
            var pos = cam.transform.position + cam.transform.forward * 4f;
            var go = UnityEngine.Object.Instantiate(prefab, pos, UnityEngine.Quaternion.identity);
            go.transform.localScale = new Vector3(0.15f, 0.15f, 0.15f);
            go.name = "AreaFront(probe)";
            return "areafront at " + pos.ToString("F1");
        }
        catch (Exception ex) { return "areafront ERR " + ex.Message; }
    }

    static string AreaDiag()
    {
        var sb = new StringBuilder();
        var pm = PlayerManager.Instance;
        if (pm != null) sb.Append("player=" + pm.transform.position.ToString("F1") + " ");
        try
        {
            var cams = UnityEngine.Object.FindObjectsOfType<UnityEngine.Camera>(true);
            sb.Append("| cams=" + (cams != null ? cams.Length : -1) + " ");
            if (cams != null) for (int ci = 0; ci < cams.Length; ci++) { var c = cams[ci]; if (c == null) continue; sb.Append("[" + c.name + " en=" + c.enabled + " pos=" + c.transform.position.ToString("F1") + " fwd=" + c.transform.forward.ToString("F2") + " mask=" + c.cullingMask + "] "); }
        }
        catch (Exception ex) { sb.Append("| camErr " + ex.Message + " "); }
        if (_areaGo != null)
        {
            sb.Append("| areaGo active=" + _areaGo.activeInHierarchy + " pos=" + _areaGo.transform.position.ToString("F1") + " layer=" + _areaGo.layer + " ");
            var rs = _areaGo.GetComponentsInChildren<Renderer>(true);
            sb.Append("renderers=" + (rs != null ? rs.Length : -1) + " ");
            if (rs != null) for (int i = 0; i < rs.Length && i < 3; i++)
            {
                var r = rs[i]; if (r == null) continue;
                string matn = "null"; var mat = r.sharedMaterial; if (mat != null) { matn = mat.name + "/" + (mat.shader != null ? mat.shader.name : "noshader"); }
                var mf = r.GetComponent<UnityEngine.MeshFilter>();
                int vc = -1; string mn = "nomf"; int smc = -1; int tlc = -1; if (mf != null && mf.sharedMesh != null) { vc = mf.sharedMesh.vertexCount; mn = mf.sharedMesh.name; smc = mf.sharedMesh.subMeshCount; tlc = mf.sharedMesh.triangles.Length; }
                sb.Append("[" + r.name + " en=" + r.enabled + " layer=" + r.gameObject.layer + " vis=" + r.isVisible + " mat=" + matn + " mesh=" + mn + " v=" + vc + " smc=" + smc + " tris=" + tlc + " mats=" + r.sharedMaterials.Length + " b=" + r.bounds.size.ToString("F0") + "] ");
            }
        }
        else sb.Append("| areaGo null");
        return sb.ToString();
    }

    static string AreaProbe()
    {
        try
        {
            if (_areaBundle == null)
            {
                var plugDir = System.IO.Path.GetDirectoryName(CmdDir());
                var bp = System.IO.Path.Combine(plugDir, "HoboCore", "bundles", "area_test.bundle");
                _areaBundle = UnityEngine.AssetBundle.LoadFromFile(bp);
                if (_areaBundle == null) return "area bundle load failed: " + bp;
            }
            if (_areaGo == null)
            {
                var prefab = _areaBundle.LoadAsset<GameObject>("AreaTest");
                if (prefab == null) return "prefab AreaTest missing in bundle";
                var pm = PlayerManager.Instance;
                _areaPos = (pm != null ? pm.transform.position : Vector3.zero) + new Vector3(0f, 150f, 0f);
                _areaGo = UnityEngine.Object.Instantiate(prefab, _areaPos, UnityEngine.Quaternion.identity);
                _areaGo.name = "AreaTest(probe)";
                UnityEngine.Object.DontDestroyOnLoad(_areaGo);
                L.LogInfo("[Area] spawned at " + _areaPos.x.ToString("F1") + "," + _areaPos.y.ToString("F1") + "," + _areaPos.z.ToString("F1") + " active=" + _areaGo.activeInHierarchy + " children=" + _areaGo.transform.childCount);
            }
            return "area at " + _areaPos.x.ToString("F1") + " " + _areaPos.y.ToString("F1") + " " + _areaPos.z.ToString("F1") + " -> tp " + _areaPos.x.ToString("F1") + " " + (_areaPos.y + 2f).ToString("F1") + " " + _areaPos.z.ToString("F1");
        }
        catch (Exception ex) { return "area ERR " + ex.Message; }
    }

    static string CmdDir() { return System.IO.Path.GetDirectoryName(typeof(DevPlugin).Assembly.Location); }
    void PollCommands()
    {
        if (Time.unscaledTime < _nextPoll) return;
        _nextPoll = Time.unscaledTime + 0.4f;
        try
        {
            var f = System.IO.Path.Combine(CmdDir(), "cmd_in.txt");
            if (!File.Exists(f)) return;
            var txt = File.ReadAllText(f).Trim();
            if (txt.Length == 0) return;
            File.WriteAllText(f, "");
            var sb = new StringBuilder();
            foreach (var raw in txt.Split('\n')) { var c = raw.Trim(); if (c.Length == 0) continue; sb.Append(ExecCmd(c)).Append("\n"); }
            File.AppendAllText(System.IO.Path.Combine(CmdDir(), "cmd_out.txt"), sb.ToString());
            L.LogInfo("[Cmd] " + txt.Replace("\n", " | ") + " => " + sb.ToString().Replace("\n", " | "));
        }
        catch (Exception ex) { L.LogWarning("[Cmd] " + ex.Message); }
    }

    string ExecCmd(string line)
    {
        var p = line.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (p.Length == 0) return "";
        try
        {
            switch (p[0])
            {
                case "lock": _lock = p.Length > 1 && (p[1] == "1" || p[1] == "on" || p[1] == "true"); if (_lock) LockStats(); return "lock=" + _lock;
                case "tp": if (p.Length >= 4) { Teleport(new Vector3(float.Parse(p[1]), float.Parse(p[2]), float.Parse(p[3]))); return "tp ok"; } break;
                case "area": return AreaProbe();
                case "npcprobe": return NpcProbe.Open();
                case "interactos":
                    {
                        try
                        {
                            var igm = UnityEngine.Object.FindObjectOfType<UI.InteractoGlobalManager>();
                            if (igm == null) return "no InteractoGlobalManager";
                            var bt = igm.GetType();
                            var bf = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
                            System.Func<string, object> GM = (n) => { var pp = bt.GetProperty(n, bf); if (pp != null) return pp.GetValue(igm); var ff = bt.GetField(n, bf); return ff != null ? ff.GetValue(igm) : null; };
                            System.Func<object, long> Ptr = (o) => { if (o == null) return 0; var t2 = o.GetType(); var pp2 = t2.GetProperty("Pointer", bf); if (pp2 != null) { try { return ((IntPtr)pp2.GetValue(o)).ToInt64(); } catch { } } var ff2 = t2.GetField("Pointer", bf); if (ff2 != null) { try { return ((IntPtr)ff2.GetValue(o)).ToInt64(); } catch { } } return 0; };
                            var sbx = new StringBuilder();
                            var all = GM("allInteractos"); var near = GM("nearInteractos"); var actual = GM("actualInteracto"); var grp = GM("group"); var camT = GM("myCameraTransform");
                            int allLen = -1; try { var lp = all.GetType().GetProperty("Length"); if (lp == null) lp = all.GetType().GetProperty("Count"); if (lp != null) allLen = (int)lp.GetValue(all); } catch { }
                            int nearN = -1; try { var cp = near.GetType().GetProperty("Count"); if (cp != null) nearN = (int)cp.GetValue(near); } catch { }
                            sbx.Append("all=").Append(allLen).Append(" near=").Append(nearN).Append(" actualIdx=").Append(GM("actualInteractoIndex")).Append(" actual=").Append(actual != null ? actual.GetType().Name : "null").Append(" enabled=").Append(GM("isEnabled")).Append(" camT=").Append(camT != null).Append(" minAngle=").Append(GM("minAngle")).Append(" actualMinAngle=").Append(GM("actualMinAngle"));
                            if (grp != null) { try { var gg = grp as UnityEngine.CullingGroup; if (gg != null) { sbx.Append(" grp.enabled=").Append(gg.enabled).Append(" grp.cam=").Append(gg.targetCamera != null); } else sbx.Append(" grpType=").Append(grp.GetType().Name); } catch (Exception eg) { sbx.Append(" grpERR=").Append(eg.Message); } }
                            if (near != null && nearN > 0 && nearN < 80) { try { var idxp = near.GetType().GetProperty("Item"); var s2 = new StringBuilder(); for (int i = 0; i < nearN; i++) s2.Append(idxp.GetValue(near, new object[] { i })).Append(" "); sbx.Append(" nearIdx=[").Append(s2).Append("]"); } catch { } }
                            int pubIdx = -1;
                            try
                            {
                                var pmX = UnityEngine.Object.FindObjectOfType<Game.Props_Manager>();
                                var insArr = pmX != null ? pmX.allInsides : null;
                                if (insArr != null && insArr.Length > 2 && insArr[2] != null)
                                {
                                    long pubPtr = Ptr(insArr[2]);
                                    var ip = all.GetType().GetProperty("Item");
                                    for (int i = 0; i < allLen; i++) { var o = ip.GetValue(all, new object[] { i }); if (Ptr(o) == pubPtr) { pubIdx = i; break; } }
                                    sbx.Append(" pubIdx=").Append(pubIdx).Append(" pubPtr=").Append(pubPtr.ToString("X")); try { sbx.Append(" IsEmpty=").Append(insArr[2].IsEmpty()); } catch (Exception e7) { sbx.Append(" IsEmptyERR=").Append(e7.Message); } try { sbx.Append(" iconStr=").Append(insArr[2].GetIconString()); } catch (Exception e8) { sbx.Append(" iconStrERR=").Append(e8.Message); } try { var gm2 = UI.GUIManager.Instance; if (gm2 != null) { var gmt = gm2.GetType(); System.Func<string, object> GM2 = (n) => { var pp = gmt.GetProperty(n, bf); if (pp != null) return pp.GetValue(gm2); var ff = gmt.GetField(n, bf); return ff != null ? ff.GetValue(gm2) : null; }; sbx.Append(" isGUIActive=").Append(GM2("isGUIActive")); var nms = new[] { "gUISheet", "gUIDecorate", "gUIConversation", "gUIInside", "gUIBench", "gUIHIO" }; foreach (var nm in nms) { var o2 = GM2(nm); string act = "?"; if (o2 != null) { var pp = o2.GetType().GetProperty("isActive", bf); if (pp != null) act = pp.GetValue(o2).ToString(); } sbx.Append(" ").Append(nm).Append("=").Append(o2 != null ? act : "null"); } } } catch (Exception e6) { sbx.Append(" gmERR=").Append(e6.Message); } try { var ct = camT as UnityEngine.Transform; if (ct != null) { var p3 = insArr[2].GetIconPosition(); var dirv = (p3 - ct.position); sbx.Append(" camPos=").Append(ct.position.x.ToString("F1")).Append(",").Append(ct.position.y.ToString("F1")).Append(",").Append(ct.position.z.ToString("F1")).Append(" dist3d=").Append(dirv.magnitude.ToString("F1")).Append(" dot=").Append(UnityEngine.Vector3.Dot(ct.forward, dirv.normalized).ToString("F2")); } } catch (Exception e5) { sbx.Append(" dotERR=").Append(e5.Message); }
                                    if (pubIdx >= 0) { try { var gg2 = grp as UnityEngine.CullingGroup; if (gg2 != null) { sbx.Append(" vis=").Append(gg2.IsVisible(pubIdx)).Append(" dist=").Append(gg2.GetDistance(pubIdx)); int visN = 0; string firstVis = ""; for (int vi = 0; vi < allLen; vi++) { try { if (gg2.IsVisible(vi)) { visN++; if (visN <= 8) firstVis += vi + " "; } } catch { } } sbx.Append(" visCount=").Append(visN).Append(" [").Append(firstVis).Append("]"); } } catch (Exception e2) { sbx.Append(" visERR=").Append(e2.Message); } }
                                }
                                else sbx.Append(" noPropsManager");
                            }
                            catch (Exception e3) { sbx.Append(" pubERR=").Append(e3.Message); }
                            return sbx.ToString();
                        }
                        catch (Exception ex) { return "interactos ERR " + ex.Message; }
                    }
                case "inside": return NpcInside.Cmd(p);
                case "detail4": { try { var inv = Character.Instance.Inventory; if (inv == null || inv.Count == 0) return "inv empty"; var it = inv[0]; if (it == null) return "inv[0] null"; UI.GUISheetItemDetail.Show(it, 1f); return "detail4 ok id=" + ((int)it.id) + " " + it.title + " count=" + inv.Count; } catch (Exception de) { return "detail4 ERR " + de.Message; } }
                case "detail2": { try { uint di = uint.Parse(p[1]); var it = ItemDatabase.GetItem(di, 1, false, true); var c = GUISheetItemDetail.Content; if (c == null) return "detail2 content null"; c.ShowItem(it, 1f); return "detail2 ok " + di; } catch (Exception de) { return "detail2 ERR " + de.Message; } }
                case "detail": { try { uint di = uint.Parse(p[1]); var it = ItemDatabase.GetItem(di, 1, false, true); if (it == null) return "detail: item null " + di; UI.GUISheetItemDetail.Show(it, 1f); return "detail shown " + di + " type=" + it.GetType().Name + " title=" + it.title; } catch (Exception de) { return "detail ERR " + de.Message; } }
                case "areafront": return AreaFront();
                case "cubefront": return CubeFront();
                case "probestate": return ProbeState();
                case "layers": return LayerCensus();
                case "bundlefront": if (p.Length >= 3) return BundleFront(p[1], p[2]); break;
                case "areadio": return AreaDiag();
                case "pos": { var pm = PlayerManager.Instance; if (pm == null) return "no pm"; var q = pm.transform.position; return "pos=" + q.x + "," + q.y + "," + q.z; }
                case "quest": if (p.Length >= 3) { DriveQuest(p[1], p[2]); return "quest " + p[1] + " -> " + p[2]; } break;
                case "give": if (p.Length >= 2) { uint id = uint.Parse(p[1]); int n = p.Length > 2 ? int.Parse(p[2]) : 1; for (int i = 0; i < n; i++) { var bi = ItemDatabase.GetItem(id, 1, false, true); if (bi != null) Character.Instance.AddItemToInventory(bi, true); } return "give " + id + " x" + n; } break;
                case "gb": if (p.Length >= 3) { Character.Instance.GlobalBools[p[1]] = int.Parse(p[2]); return "gb " + p[1] + "=" + p[2]; } break;
                case "gn": if (p.Length >= 3) { Character.Instance.GlobalNums[p[1]] = int.Parse(p[2]); return "gn " + p[1] + "=" + p[2]; } break;
                case "dump": DumpQuest("Vortex"); DumpQuest("TotalniTrauma2"); return "dumped";
                case "find":
                    {
                        string sub = string.Join(" ", p, 1, p.Length - 1);
                        var trs = UnityEngine.Object.FindObjectsOfType<Transform>(true);
                        var sb = new StringBuilder(); int n = 0;
                        for (int i = 0; i < trs.Length; i++)
                        {
                            var t = trs[i]; if (t == null) continue;
                            if (t.name.IndexOf(sub, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                var q = t.position; sb.Append(t.name).Append("@").Append((int)q.x).Append(",").Append((int)q.y).Append(",").Append((int)q.z).Append(" "); n++;
                                if (n >= 12) break;
                            }
                        }
                        return "find " + sub + ": n=" + n + " " + sb.ToString();
                    }
                case "choose":
                    {
                        int from = 1; if (p.Length > 1 && p[1] == "clear") return "noop";
                        string sub = p.Length > 1 ? string.Join(" ", p, 1, p.Length - 1) : "";
                        var gm = GUIManager.Instance.gUIConversation;
                        if (gm == null) return "no gUIConversation";
                        var rm = gm.reactionManager; if (rm == null) return "no reactionManager";
                        var om = rm.optionManager; if (om == null || om.elements == null) return "no optionManager";
                        var sb = new StringBuilder();
                        for (int i = 0; i < om.elements.Count; i++)
                        {
                            var el = om.elements[i] != null ? om.elements[i].TryCast<GUIConversationScrollListOptionsElement>() : null;
                            if (el == null) continue;
                            string txt = el.txtOptionText != null ? el.txtOptionText.text : "";
                            sb.Append(i).Append(":").Append(txt).Append(" | ");
                            if (txt != null && (sub == "" || txt.IndexOf(sub, StringComparison.OrdinalIgnoreCase) >= 0))
                            { el.ActionAfterPressA(); sb.Append(" <<chosen>>"); return sb.ToString(); }
                        }
                        return "options: " + sb.ToString();
                    }
                case "save": { try { var gm = Game.GameManager.Instance; var ss = gm != null ? gm.saveSystem : null; if (ss == null) return "saveERR no saveSystem"; var wid = ss.backupTarget; ss.SaveAll(wid); return "save requested wid=" + wid.ToString(); } catch (Exception e) { return "saveERR " + e.GetType().Name + " " + e.Message; } }
                case "heal": LockStats(); return "healed";
                case "take": if (p.Length >= 2) { uint id = uint.Parse(p[1]); int n = p.Length > 2 ? int.Parse(p[2]) : 1; for (int i = 0; i < n; i++) { bool del; Character.Instance.RemoveItem(id, 1, true, out del); } return "take " + id + " x" + n; } break;
                case "dumpheads": { try { var gmH2 = GUIManager.Instance; var gim2 = gmH2 != null ? gmH2.GUIInside : null; if (gim2 == null) return "no gUIInside"; var hd2 = gim2.Heads; if (hd2 == null) return "no heads"; var dir2 = Path.Combine(CmdDir(), "heads_dump"); Directory.CreateDirectory(dir2); var sbh2 = new StringBuilder(); var seen = new System.Collections.Generic.HashSet<int>(); int n2 = 0; foreach (var kv in hd2) { var sp = kv.Value; if (sp == null) continue; var tex = sp.texture; if (tex == null) continue; int tid = tex.GetInstanceID(); if (seen.Add(tid)) { try { int tw = tex.width, th = tex.height; var rtv = UnityEngine.RenderTexture.GetTemporary(tw, th, 0, UnityEngine.RenderTextureFormat.ARGB32); UnityEngine.Graphics.Blit(tex, rtv); var prev = UnityEngine.RenderTexture.active; UnityEngine.RenderTexture.active = rtv; var t2 = new UnityEngine.Texture2D(tw, th, UnityEngine.TextureFormat.RGBA32, false); t2.ReadPixels(new UnityEngine.Rect(0, 0, tw, th), 0, 0); t2.Apply(); UnityEngine.RenderTexture.active = prev; UnityEngine.RenderTexture.ReleaseTemporary(rtv); var png = UnityEngine.ImageConversion.EncodeToPNG(t2); if (png != null) { byte[] arr = new byte[png.Length]; for (int i = 0; i < arr.Length; i++) arr[i] = png[i]; File.WriteAllBytes(Path.Combine(dir2, "atlas_" + tid + ".png"), arr); } } catch (Exception e1) { sbh2.Append("pngERR(").Append(tid).Append("):").Append(e1.Message).Append(' '); } } var rr = sp.rect; sbh2.Append((int)kv.Key).Append('\t').Append(kv.Key.ToString()).Append('\t').Append("atlas_" + tid).Append('\t').Append((int)rr.x).Append('\t').Append((int)rr.y).Append('\t').Append((int)rr.width).Append('\t').Append((int)rr.height).Append('\t').Append(tex.width).Append('\t').Append(tex.height).Append('\t').Append(sp.name).Append('\n'); n2++; } File.WriteAllText(Path.Combine(dir2, "heads.tsv"), sbh2.ToString()); return "dumpheads n=" + n2 + " dir=" + dir2; } catch (Exception ex) { return "dumpheads ERR " + ex.Message; } }
                case "heads": { try { var gmH = GUIManager.Instance; var gim = gmH != null ? gmH.GUIInside : null; if (gim == null) return "no gUIInside"; var hd = gim.Heads; var sbh = new StringBuilder(); sbh.Append("count=").Append(hd != null ? hd.Count : -1).Append(" default=").Append(gim.DefaultHead != null ? gim.DefaultHead.name : "null").Append(" | "); if (hd != null) foreach (var kv in hd) { var sp = kv.Value; sbh.Append((int)kv.Key).Append('=').Append(kv.Key).Append(':').Append(sp != null ? sp.name + "(" + (int)sp.rect.width + "x" + (int)sp.rect.height + ")" : "null").Append(' '); } return sbh.ToString(); } catch (Exception ex) { return "heads ERR " + ex.Message; } }
                case "secnames": { try { var sb2 = new StringBuilder(); foreach (GUISheetBasePrimaryManager.SubCategory sc in Enum.GetValues(typeof(GUISheetBasePrimaryManager.SubCategory))) { string nm; try { nm = Core.Strings.StringsManager.Get_GUISheetSecMenu(sc); } catch (Exception e1) { nm = "ERR:" + e1.Message; } sb2.Append((int)sc).Append('=').Append(sc).Append(":\"").Append(nm).Append("\" "); } return sb2.ToString(); } catch (Exception ex) { return "secnames ERR " + ex.Message; } }
                case "sheet":
                    if (p.Length > 1 && (p[1] == "off" || p[1] == "close")) { var gsh = GUIManager.Instance != null ? GUIManager.Instance.gUISheet : null; if (gsh != null) gsh.CloseGUI(); else GUIManager.Instance.CloseGUISheet(); return "sheet closed (CloseGUI)"; }
                    GUIManager.Instance.CreateGUISheet(GUISheetBasePrimaryManager.Category.Inv, 0); return "sheet Inv opened";
                case "rep": if (p.Length >= 3) { var arch = (NPCAttributes.Archetype)Enum.Parse(typeof(NPCAttributes.Archetype), p[1], true); Character.reputations[arch] = int.Parse(p[2]); return "rep " + p[1] + "=" + p[2]; } break;
                case "continue":
                    {
                        var gm = UnityEngine.Object.FindObjectOfType<GUIMenuManager>();
                        if (gm == null || gm.mainManager == null) return "no mainManager";
                        var cc = gm.mainManager.CheckContinueButton();
                        L.LogInfo("[Cmd] CheckContinueButton -> " + cc);
                        gm.mainManager.OnClickContinue();
                        return "continue clicked (check=" + cc + ")";
                    }
                case "state": return "inGame=" + (PlayerManager.Instance != null);
                case "talk":
                    {
                        string sub = p.Length > 1 ? string.Join(" ", p, 1, p.Length - 1) : "";
                        var mbs = UnityEngine.Object.FindObjectsOfType<MonoBehaviour>();
                        var names = new StringBuilder();
                        for (int i = 0; i < mbs.Length; i++)
                        {
                            var mb = mbs[i]; if (mb == null) continue;
                            ITalkable tk = null;
                            try { tk = mb.TryCast<ITalkable>(); } catch { }
                            if (tk == null) continue;
                            string arch = "";
                            try { arch = tk.Archetype().ToString(); } catch { continue; }
                            names.Append(arch).Append(" ");
                            if (sub != "" && arch.IndexOf(sub, StringComparison.OrdinalIgnoreCase) < 0) continue;
                            try
                            {
                                if (UniversalP2PManager.isServer)
                                {
                                    var pl = UniversalP2PManager.activeManager.LocalPlayer;
                                    var res = AIManagerServer.Instance.StartConversation(tk, pl, false);
                                    return "talk(server) " + arch + " -> " + res;
                                }
                                else
                                {
                                    AIManagerClient.Instance.StartConversation(tk);
                                    return "talk(client) " + arch;
                                }
                            }
                            catch (Exception ex2) { return "talk " + arch + " ERR " + ex2.Message; }
                        }
                        return "no talkable for " + sub + " | all: " + names.ToString();
                    }
            }
        }
        catch (Exception ex) { return "ERR " + ex.Message; }
        return "unknown: " + line;
    }

    void FindNpcs()
    {
        try
        {
            Transform[] trs = null; try { trs = UnityEngine.Object.FindObjectsOfType<Transform>(true); } catch { trs = UnityEngine.Object.FindObjectsOfType<Transform>(); }
            var sb = new StringBuilder("[Dev] npc candidates: ");
            int n = 0;
            for (int i = 0; i < trs.Length; i++)
            {
                var t = trs[i]; var nm = t.name;
                if (nm.Contains("Bigas") || nm.Contains("Libor") || nm.Contains("Princ") || nm.Contains("Vanga") || nm.Contains("Honza") || nm.Contains("Bruno"))
                {
                    var p = t.position;
                    sb.Append(nm).Append("@").Append((int)p.x).Append(",").Append((int)p.y).Append(",").Append((int)p.z).Append(" ");
                    if (n == 0) Teleport(p + new Vector3(1.2f, 0f, 1.2f));
                    n++;
                }
            }
            sb.Append("count=").Append(n).Append(" totalTransforms=").Append(trs.Length);
            L.LogInfo(sb.ToString());
        }
        catch (Exception ex) { L.LogWarning("[Dev] FindNpcs: " + ex.Message); }
    }

    void Teleport(Vector3 pos)
    {
        try
        {
            var pm = PlayerManager.Instance;
            if (pm != null)
            {
                pm.transform.position = pos;
                var t = pm.transform;
                L.LogInfo("[Dev] teleported(PlayerManager) to " + pos.x + "," + pos.y + "," + pos.z + " now=" + t.position.x + "," + t.position.y + "," + t.position.z);
            }
            else L.LogWarning("[Dev] PlayerManager.Instance null");
        }
        catch (Exception ex) { L.LogWarning("[Dev] teleport: " + ex.Message); }
    }

    void DriveQuest(string quest, string node)
    {
        try
        {
            HBT_QuestManager.StartQuestFromReward(quest);
            HBT_QuestInfo qi;
            if (HBT_QuestManager.TryGetQuest(quest, out qi) && qi != null)
            {
                FMQ_Node nd;
                if (qi.myQuest.ExistNodeID(node, out nd) && nd != null)
                {
                    qi.inProgressNodes.Clear();
                    qi.inProgressNodes.Add(nd);
                    try { qi.CheckIfIsTrackable(); } catch { }
                    L.LogInfo("[Dev] forced inProgressNodes -> " + node);
                }
                else L.LogWarning("[Dev] node not found: " + node);
            }
            else L.LogWarning("[Dev] quest not found: " + quest);
        }
        catch (Exception ex) { L.LogWarning("[Dev] DriveQuest " + quest + ": " + ex.Message); }
        DumpQuest(quest);
    }

    void DumpQuest(string quest)
    {
        try
        {
            HBT_QuestInfo qi;
            if (HBT_QuestManager.TryGetQuest(quest, out qi) && qi != null)
            {
                var sb = new StringBuilder("[Dev] quest " + quest + " inProgress: ");
                if (qi.inProgressNodes != null) for (int i = 0; i < qi.inProgressNodes.Count; i++) sb.Append(qi.inProgressNodes[i].id).Append(' ');
                sb.Append("| done: ");
                if (qi.doneNodes != null) for (int i = 0; i < qi.doneNodes.Count; i++) sb.Append(qi.doneNodes[i].id).Append(' ');
                L.LogInfo(sb.ToString());
            }
            else L.LogInfo("[Dev] quest " + quest + " not in progress");
        }
        catch (Exception ex) { L.LogWarning("[Dev] DumpQuest " + quest + ": " + ex.Message); }
    }

    void GiveModuleBItems()
    {
        try
        {
            foreach (var id in new uint[] { 1303, 1303, 1300 })
            {
                var bi = ItemDatabase.GetItem(id, 1, false, true);
                if (bi != null) Character.Instance.AddItemToInventory(bi, true);
            }
            L.LogInfo("[Dev] gave 1303 x2 + 1300 x1");
        }
        catch (Exception ex) { L.LogWarning("[Dev] GiveModuleBItems: " + ex.Message); }
    }
}
