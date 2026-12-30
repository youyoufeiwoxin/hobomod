using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Game;
using UI;
using UnityEngine;
using UnityEngine.UI;

namespace HoboSpellbook;

// 法术书的 dev 命令通道（spell_cmd.txt → PollTestCmd）
public partial class SpellBehaviour : MonoBehaviour
{
    // ------------------------------------------------------------------ test hook
    void PollTestCmd()
    {
        if (Time.unscaledTime < _nextCmdPoll) return;
        _nextCmdPoll = Time.unscaledTime + 0.3f;
        try
        {
            var f = Path.Combine(_dir, "spell_cmd.txt");
            if (!File.Exists(f)) return;
            var txt = File.ReadAllText(f).Trim();
            if (txt.Length == 0) return;
            File.WriteAllText(f, "");
            foreach (var raw in txt.Split('\n'))
            {
                var c = raw.Trim(); if (c.Length == 0) continue;
                var p = c.Split(' ');
                try
                {
                    if (p[0] == "cast") { int idx = p.Length > 1 ? int.Parse(p[1]) : 0; bool ok = Cast(idx); L.LogInfo("[Spell] cmd cast " + idx + " -> " + ok); }
                    else if (p[0] == "mana") { _mana = float.Parse(p[1], CultureInfo.InvariantCulture); L.LogInfo("[Spell] cmd mana=" + _mana); }
                    else if (p[0] == "wheel") { if (p.Length > 1 && p[1] == "open") { OpenWheel(); } else { CloseWheel(); } L.LogInfo("[Spell] cmd wheel -> " + _wheelOpen + " hov=" + _hover); }
                    else if (p[0] == "hover") { _hover = p.Length > 1 ? int.Parse(p[1]) : -1; UpdateWheelVisual(); L.LogInfo("[Spell] cmd hover " + _hover); }
                    else if (p[0] == "hud") { DumpHud(); }
                    else if (p[0] == "tabs") { DumpTabs(); }
                    else if (p[0] == "uidump") { DumpUI(p.Length > 1 ? p[1] : ""); }
                    else if (p[0] == "ray") { _rayFrames = p.Length > 1 ? int.Parse(p[1]) : 240; L.LogInfo("[Spell] ray diag armed " + _rayFrames); }
                    else if (p[0] == "bar") { _barFrames = p.Length > 1 ? int.Parse(p[1]) : 600; _barGo = null; L.LogInfo("[Spell] barrier watch armed " + _barFrames); }
                    else if (p[0] == "bookart") { DumpBookArt(); }
                    else if (p[0] == "spreadinfo") { SpreadInfo(); }
                    else if (p[0] == "kids") { DumpSheetKids(); }
                    else if (p[0] == "dumploc") { DumpLoc(); }
                    else if (p[0] == "dumpquesttr") { DumpQuestTr(); }
                    else if (p[0] == "dumpgolden") { DumpGolden(); }
                    else if (p[0] == "trpath")
                    {
                        try { string f1, f2, f3; Game.HBT_QuestTranslationManager.GetTranslatedPath(p[1], out f1, out f2, out f3); L.LogInfo("[Spell] trpath " + p[1] + " name=" + f1 + " path=" + f2 + " default=" + f3); }
                        catch (Exception ex) { L.LogWarning("[Spell] trpath: " + ex.Message); }
                    }
                    else if (p[0] == "tr")
                    {
                        try { var tt = Game.HBT_QuestTranslationManager.GetTextQuestTitle(p[1], ""); L.LogInfo("[Spell] TR " + p[1] + " => " + tt); }
                        catch (Exception ex) { L.LogWarning("[Spell] tr: " + ex.Message); }
                    }
                    else if (p[0] == "trall")
                    {
                        try
                        {
                            var sb = new StringBuilder(); int nq = 0, ns = 0;
                            foreach (var rl in File.ReadAllLines(Path.Combine(_dir, "tr_ids.txt")))
                            {
                                var id = rl.Trim(); if (id.Length == 0) continue;
                                try
                                {
                                    var qt = Game.HBT_QuestTranslationManager.GetTranslationOfQuest(id);
                                    if (qt == null || qt.translatedStrings == null || qt.translatedStrings.translated == null) continue;
                                    nq++; sb.Append("###Q ").Append(id).AppendLine();
                                    foreach (var kv in qt.translatedStrings.translated) { sb.Append(kv.Key).Append('\t').Append((kv.Value ?? "").Replace("\n", " ").Replace("\t", " ")).AppendLine(); ns++; }
                                }
                                catch { }
                            }
                            File.WriteAllText(Path.Combine(_dir, "quest_tr_all.txt"), sb.ToString());
                            L.LogInfo("[Spell] trall q=" + nq + " s=" + ns);
                        }
                        catch (Exception ex) { L.LogWarning("[Spell] trall: " + ex.Message); }
                    }
                    else if (p[0] == "trfile")
                    {
                        try
                        {
                            var idsf = Path.Combine(_dir, "tr_ids.txt");
                            var outp = Path.Combine(_dir, "tr_titles.txt");
                            var sb = new StringBuilder(); int ok = 0, bad = 0;
                            foreach (var rline in File.ReadAllLines(idsf))
                            {
                                var id = rline.Trim(); if (id.Length == 0) continue;
                                try { var tt = Game.HBT_QuestTranslationManager.GetTextQuestTitle(id, ""); if (string.IsNullOrEmpty(tt)) bad++; else ok++; sb.Append(id).Append('\t').Append(tt.Replace("\n", " ").Replace("\t", " ")).AppendLine(); }
                                catch { bad++; }
                            }
                            File.WriteAllText(outp, sb.ToString());
                            L.LogInfo("[Spell] trfile ok=" + ok + " bad=" + bad);
                        }
                        catch (Exception ex) { L.LogWarning("[Spell] trfile: " + ex.Message); }
                    }
                    else if (p[0] == "npcnames")
                    {
                        try
                        {
                            var sb = new StringBuilder(); int n = 0;
                            foreach (var av in Enum.GetValues(typeof(NPCAttributes.Archetype)))
                            {
                                try { var nm = Core.Strings.StringsManager.GetNameArchetype((NPCAttributes.Archetype)av); if (!string.IsNullOrEmpty(nm)) { sb.Append(av.ToString()).Append('\t').Append(nm.Replace("\n", " ")).AppendLine(); n++; } } catch { }
                            }
                            File.WriteAllText(Path.Combine(_dir, "npc_names.txt"), sb.ToString());
                            L.LogInfo("[Spell] npcnames n=" + n);
                        }
                        catch (Exception ex) { L.LogWarning("[Spell] npcnames: " + ex.Message); }
                    }
                    else if (p[0] == "pickcat") { var __s = GUIManager.Instance.gUISheet; if (__s != null) { __s.SetPrimaryCategory((GUISheetBasePrimaryManager.Category)int.Parse(p[1]), 0); L.LogInfo("[Spell] pickcat " + p[1]); } }
                    else if (p[0] == "state")
                    {
                        L.LogInfo("[Spell] cmd state: mana=" + _mana.ToString("F1", CultureInfo.InvariantCulture) + " cd=" + _cd[0].ToString("F1", CultureInfo.InvariantCulture) + "," + _cd[1].ToString("F1", CultureInfo.InvariantCulture) + "," + _cd[2].ToString("F1", CultureInfo.InvariantCulture) + "," + _cd[3].ToString("F1", CultureInfo.InvariantCulture) + " mods=" + _mods.Count + " anchor=" + (_hasAnchor ? _anchor.ToString() : "none") + " wheel=" + _wheelOpen + " hover=" + _hover + " ts=" + Time.timeScale + " cam=" + (_cam != null && !_cam.enabled ? "off" : "on"));
                    }
                    else L.LogInfo("[Spell] cmd unknown: " + c);
                }
                catch (Exception ex) { L.LogWarning("[Spell] cmd err: " + ex.Message + " | " + ex.StackTrace); }
            }
        }
        catch (Exception ex) { L.LogWarning("[Spell] PollTestCmd: " + ex.Message); }
    }


}
