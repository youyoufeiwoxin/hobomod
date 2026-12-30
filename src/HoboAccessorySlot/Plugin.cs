using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Game;
using UI;
using UnityEngine;
using UnityEngine.UI;
using Invector.vCharacterController;

namespace HoboAccessorySlot;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public class AccessoryPlugin : BasePlugin
{
    public const string PluginGuid = "local.hobomod.accessoryslot";
    public const string PluginName = "HoboAccessorySlot";
    public const string PluginVersion = "0.13.0";
    public static ManualLogSource L;
    public override void Load()
    {
        L = base.Log;
        AddComponent<AccessoryBehaviour>();
        L.LogInfo("[Accessory] plugin loaded 0.13.0 (unlockable 4th accessory slot via UB_Trio_Recovered)");
    }
}

public class ParamBonus { public BaseParameter.Type Type; public float Value; }
public class BonusDef { public uint Id; public string Slot; public readonly List<ParamBonus> Params = new List<ParamBonus>(); public float SpeedPct; }

public partial class AccessoryBehaviour : MonoBehaviour
{
    private static ManualLogSource L => AccessoryPlugin.L;
    private GameObject _ringGo, _panelGo;
    private RectTransform _ringRt, _panelRt;
    private readonly GameObject[] _slotGo = new GameObject[5];
    private readonly RectTransform[] _slotRt = new RectTransform[5];
    private readonly GameObject[] _slotIconGo = new GameObject[5];
    private readonly bool[] _equipped = new bool[5];
    private readonly uint[] _slotItem = new uint[5];
    private const int VehicleSlot = 4;
    private bool _extraSlotUnlocked;
    private int _hoverSlot = -1;
    private bool _panelOpen, _uiCreated, _stateLoaded;
    private Sprite _ringSprite, _bikeSprite, _speedSprite;
    private static float _fwWalk, _fwRun, _fwSprint, _swWalk, _swRun, _swSprint;
    private static bool _speedApplied;
    private static readonly Color ColBg = new Color(0.16f, 0.14f, 0.12f, 0.96f);
    private static readonly Color ColSlot = new Color(0.30f, 0.27f, 0.23f, 1f);

    private static readonly Dictionary<uint, BonusDef> _defs = new Dictionary<uint, BonusDef>();
    private static bool _defsLoaded;
    private static DateTime _defsStamp;
    private static DateTime _lastDefsCheck;
    private static bool _defsStampInit;

    private string StateString() { return _slotItem[0] + "," + _slotItem[1] + "," + _slotItem[2] + "," + _slotItem[3] + "," + _slotItem[4]; }
    private void ApplyUnlockLayout()
    {
        try
        {
            if (_panelRt != null) _panelRt.sizeDelta = new Vector2(_extraSlotUnlocked ? 224f : 172f, 66f);
            if (_slotGo[3] != null) _slotGo[3].SetActive(_extraSlotUnlocked);
        }
        catch (Exception ex) { L.LogWarning("[Accessory] ApplyUnlockLayout: " + ex.Message); }
    }
    private void DoUnlockCheck()
    {
        try
        {
            bool unlocked = false;
            var d = Character.Instance.GlobalBools;
            if (d != null && d.ContainsKey("UB_Trio_Recovered")) unlocked = d["UB_Trio_Recovered"] != 0;
            if (unlocked != _extraSlotUnlocked)
            {
                _extraSlotUnlocked = unlocked;
                ApplyUnlockLayout();
                L.LogInfo("[Accessory] 4th accessory slot unlocked -> " + unlocked);
            }
        }
        catch (Exception ex) { L.LogWarning("[Accessory] DoUnlockCheck: " + ex.Message); }
    }

    private string _lastCenters;
    private float _nextCentersCheck;
    private void LogRects()
    {
        try
        {
            var sb = new System.Text.StringBuilder("[Accessory] centers: ");
            var all = new RectTransform[] { _ringRt, _slotRt[0], _slotRt[1], _slotRt[2], _slotRt[3], _slotRt[4] };
            var names = new string[] { "ring", "s0", "s1", "s2", "s3", "veh" };
            for (int i = 0; i < all.Length; i++)
            {
                var rt = all[i]; if (rt == null) continue;
                var rc = rt.rect;
                var q0 = rt.TransformPoint(new Vector3(rc.xMin, rc.yMin, 0));
                var q1 = rt.TransformPoint(new Vector3(rc.xMax, rc.yMax, 0));
                int cx = (int)((q0.x + q1.x) / 2f);
                int cy = Screen.height - (int)((q0.y + q1.y) / 2f);
                sb.Append(names[i]).Append("=").Append(cx).Append(",").Append(cy).Append("(").Append((int)Mathf.Abs(q1.x - q0.x)).Append("x").Append((int)Mathf.Abs(q1.y - q0.y)).Append(") ");
            }
            var line = sb.ToString();
            if (line != _lastCenters) { _lastCenters = line; L.LogInfo(line); }
        }
        catch (Exception ex) { L.LogWarning("[Accessory] LogRects failed: " + ex.Message); }
    }
    private void GiveTestItems()
    {
        try
        {
            foreach (var d in _defs.Values)
            {
                var bi = ItemDatabase.GetItem(d.Id, 1, false, true);
                if (bi != null) Character.Instance.AddItemToInventory(bi, true);
            }
            L.LogInfo("[Accessory] F9: test items given");
        }
        catch (Exception ex) { L.LogWarning("[Accessory] GiveTestItems failed: " + ex.Message); }
    }
    private void AutoEquipAll()
    {
        for (int i = 0; i < 5; i++) { if (i == 3 && !_extraSlotUnlocked) continue; if (_slotItem[i] == 0) ToggleSlot(i); }
        L.LogInfo("[Accessory] F10: auto equip done -> " + StateString());
    }
    private static void ReloadDefs()
    {
        _defs.Clear(); _defsLoaded = false; LoadDefs();
        try { _defsStamp = File.GetLastWriteTimeUtc(Path.Combine(Dir(), "accessories.txt")); _defsStampInit = true; } catch { }
        L.LogInfo("[Accessory] defs reloaded");
    }
    private static void CheckDefsReload()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastDefsCheck).TotalMilliseconds < 1000) return;
        _lastDefsCheck = now;
        try
        {
            var f = Path.Combine(Dir(), "accessories.txt");
            if (!File.Exists(f)) return;
            var t = File.GetLastWriteTimeUtc(f);
            if (!_defsStampInit) { _defsStamp = t; _defsStampInit = true; return; }
            if (t != _defsStamp) { L.LogInfo("[Accessory] accessories.txt changed -> reload"); ReloadDefs(); }
        }
        catch { }
    }

    private bool Hit(RectTransform rt, Vector2 mp, Camera cam)
    {
        if (rt == null) return false;
        try
        {
            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, mp, cam, out local)) return false;
            var rc = rt.rect;
            bool inside = local.x >= rc.xMin && local.x <= rc.xMax && local.y >= rc.yMin && local.y <= rc.yMax;
            return inside;
        }
        catch (Exception ex) { L.LogWarning("[Accessory] Hit: " + ex.Message); }
        return false;
    }

    private Camera FindCam(Transform t)
    {
        while (t != null)
        {
            var c = t.GetComponent<Canvas>();
            if (c != null) return c.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.worldCamera;
            t = t.parent;
        }
        return null;
    }

    private void ApplySlotIcon(int i)
    {
        var ico = _slotIconGo[i]; if (ico == null) return;
        if (_slotItem[i] == 0) { ico.SetActive(false); return; }
        try
        {
            var img = ico.GetComponent<Image>();
            if (img != null)
            {
                var bi = ItemDatabase.GetItem(_slotItem[i], 1, false, true);
                if (bi != null && bi.icon != null) img.sprite = bi.icon;
            }
        }
        catch (Exception ex) { L.LogWarning("[Accessory] ApplySlotIcon: " + ex.Message); }
        ico.SetActive(true);
    }

    // 跨存档：每个存档一个文件 slots_state_<worldGUID>.txt（以前是全局 slots_state.txt）。
    private static string _saveKey = "";
    private static string SaveKey() { return HoboCore.SaveScope.WorldKey(); }
    private static string StatePath() { return Path.Combine(Dir(), "slots_state_" + SaveKey() + ".txt"); }
    private void SaveState()
    {
        try { File.WriteAllText(StatePath(), StateString()); }
        catch (Exception ex) { L.LogWarning("[Accessory] SaveState failed: " + ex.Message); }
    }

    private void LoadState()
    {
        _stateLoaded = true;
        try
        {
            LoadDefs();
            var path = StatePath();
            if (File.Exists(path))
            {
                var parts = File.ReadAllText(path).Trim().Split(',');
                bool oldFormat = parts.Length <= 4;
                for (int i = 0; i < parts.Length; i++)
                {
                    int id; if (!int.TryParse(parts[i].Trim(), out id) || id == 0) continue;
                    int target = (oldFormat && i == 3) ? 4 : i;
                    if (target < 5) _slotItem[target] = (uint)id;
                }
            }
            else
            {
                // 旧版全局 slots_state.txt 一次性迁移到当前存档文件
                var legacy = Path.Combine(Dir(), "slots_state.txt");
                if (File.Exists(legacy)) { try { File.Copy(legacy, path, true); File.Delete(legacy); L.LogInfo("[Accessory] migrated legacy slots_state.txt -> " + Path.GetFileName(path)); var parts = File.ReadAllText(path).Trim().Split(','); for (int i = 0; i < parts.Length; i++) { int id; if (!int.TryParse(parts[i].Trim(), out id) || id == 0) continue; int target = (parts.Length <= 4 && i == 3) ? 4 : i; if (target < 5) _slotItem[target] = (uint)id; } } catch { } }
            }
            L.LogInfo("[Accessory] state (" + Path.GetFileName(path) + ") -> " + StateString());
            for (int i = 0; i < 5; i++)
            {
                if (_slotItem[i] == 0) continue;
                _equipped[i] = true;
                ApplySlotIcon(i);
                ApplyEffect(DefOf(_slotItem[i]));
                try { int cnt = Character.Instance.GetCountOfItemFromInventory(_slotItem[i]); if (cnt > 0) { bool del; Character.Instance.RemoveItem(_slotItem[i], 1, true, out del); L.LogInfo("[Accessory] load: removed duplicate from inventory id=" + _slotItem[i] + " cnt=" + cnt); } } catch { }
            }
        }
        catch (Exception ex) { L.LogWarning("[Accessory] LoadState failed: " + ex.Message); }
    }

    private void Update()
    {
        bool sheetOn = false;
        GUISheet sheet = null;
        try { var inst = GUIManager.Instance; sheet = inst != null ? inst.gUISheet : null; sheetOn = sheet != null && sheet.isActive; } catch { }

        if (!sheetOn)
        {
            if (_panelOpen) { _panelOpen = false; if (_panelGo != null) _panelGo.SetActive(false); }
            return;
        }
        if (_ringGo == null) _uiCreated = false;
        if (!_uiCreated) CreateUI(sheet);
        if (_ringRt == null) return;
        if (!_stateLoaded) LoadState();
        DoUnlockCheck();
        CheckDefsReload();
        if (Time.unscaledTime > _nextCentersCheck) { _nextCentersCheck = Time.unscaledTime + 0.3f; LogRects(); }
        if (Input.GetKeyDown(KeyCode.F9)) GiveTestItems();
        if (Input.GetKeyDown(KeyCode.F10)) AutoEquipAll();
        if (Input.GetKeyDown(KeyCode.F11)) { L.LogInfo("[Accessory] state: " + StateString() + " defs=" + _defs.Count); }
        if (Input.GetKeyDown(KeyCode.F12)) ReloadDefs();

        Vector2 mp = Input.mousePosition;
        Camera cam = FindCam(_ringRt);
        if (Input.GetMouseButtonDown(0)) L.LogInfo("[Accessory] click mp=" + (int)mp.x + "," + (int)mp.y + " ringHit=" + Hit(_ringRt, mp, cam) + " panel=" + _panelOpen + " hover=" + _hoverSlot);
        int hoverSlot = -1;
        for (int i = 0; i < 5; i++)
        {
            if (i < 4 && !_panelOpen) continue;
            if (i == 3 && !_extraSlotUnlocked) continue;
            if (_slotRt[i] != null && Hit(_slotRt[i], mp, cam)) { hoverSlot = i; break; }
        }
        if (hoverSlot != _hoverSlot)
        {
            _hoverSlot = hoverSlot;
            uint hid = hoverSlot >= 0 ? _slotItem[hoverSlot] : 0;
            SetDelta(hid != 0, hid);
            SetHoverDetail(hid != 0, hid);
        }
        if (!Input.GetMouseButtonDown(0)) return;
        if (Hit(_ringRt, mp, cam)) { TogglePanel(); return; }
        for (int i = 0; i < 5; i++)
        {
            if (i < 4 && !_panelOpen) continue;
            if (i == 3 && !_extraSlotUnlocked) continue;
            if (_slotRt[i] != null && Hit(_slotRt[i], mp, cam)) { ToggleSlot(i); return; }
        }
    }

    private void SetHoverDetail(bool on, uint id)
    {
        try
        {
            if (on && id != 0)
            {
                var def = DefOf(id);
                var item = ItemDatabase.GetItem(id, 1, false, true);
                // v2.82: 原版 GUISheetItemDetailContent.ShowItem 在 gUISheet.isActive 时会读 gUISheet.actualManager（0x138），
                // 它是 null 就直接抛 NRE。GUIManager.CloseGUISheet() 只把 actualManager 置 null、不清 isActive，
                // 所以关过书（或任何走 CloseGUISheet 的地方）后 isActive 可能还是 true 而 actualManager 是 null —— 这时跳过原版 Show。
                var gsh = GUIManager.Instance != null ? GUIManager.Instance.gUISheet : null;
                if (gsh != null && gsh.isActive && gsh.actualManager == null)
                {
                    L.LogInfo("[Accessory] hover detail skipped (sheet active, actualManager null) id=" + id);
                    return;
                }
                GUISheetItemDetail.Show(item, 1f);
                var c = GUISheetItemDetail.Content;
                if (c != null)
                {
                    if (c.gearGameObject != null) { c.gearGameObject.SetActive(true); c.gearGameObject.transform.localScale = Vector3.one; }
                    int row = 0;
                    if (c.parametersGear != null)
                    {
                        if (def != null)
                        {
                            foreach (var pb in def.Params)
                            {
                                if (row >= c.parametersGear.Length) break;
                                var bp = Character.GetParameter(pb.Type);
                                var par = bp != null ? bp.TryCast<ParameterNormal>() : null;
                                var valStr = (pb.Value >= 0 ? "+" : "") + pb.Value.ToString("0.#", CultureInfo.InvariantCulture);
                                if (par != null) c.parametersGear[row].SetValues(par, pb.Value, true);
                                else c.parametersGear[row].SetValues(pb.Type.ToString(), valStr, null, true);
                                row++;
                            }
                            if (def.SpeedPct > 0 && row < c.parametersGear.Length)
                            {
                                c.parametersGear[row].SetValues("移速", "+" + def.SpeedPct.ToString("0.#", CultureInfo.InvariantCulture) + "%", _speedSprite, true);
                                row++;
                            }
                        }
                        for (int k = row; k < c.parametersGear.Length; k++) c.parametersGear[k].SetActivity(false);
                    }
                    if (c.parametersPermanentGear != null) for (int k = 0; k < c.parametersPermanentGear.Length; k++) c.parametersPermanentGear[k].SetActivity(false);
                    if (c.tmpSmellTitle != null) c.tmpSmellTitle.text = "";
                    if (c.tmpSmellPercent != null) c.tmpSmellPercent.text = "";
                    if (c.gearImgSmell != null) c.gearImgSmell.gameObject.SetActive(false);
                    if (c.gearDurabilitySlider != null) c.gearDurabilitySlider.gameObject.SetActive(false);
                    L.LogInfo("[Accessory] hover detail shown id=" + id + " rows=" + row + " def=" + (def != null));
                }
            }
            else
            {
                GUISheetItemDetail.Hide();
                try { var cc = GUISheetItemDetail.Content; if (cc != null) { if (cc.gearImgSmell != null) cc.gearImgSmell.gameObject.SetActive(true); if (cc.gearDurabilitySlider != null) cc.gearDurabilitySlider.gameObject.SetActive(true); } } catch { }
            }
        }
        catch (Exception ex) { L.LogWarning("[Accessory] SetHoverDetail failed: " + ex.Message); }
    }

    private void SetDelta(bool show, uint id)
    {
        try
        {
            var inv = GUIManager.Instance.gUISheet.invmanager;
            inv.dictFinalValues.Clear();
            if (show)
            {
                var def = DefOf(id);
                if (def != null) foreach (var pb in def.Params) inv.dictFinalValues[pb.Type] = pb.Value;
            }
            inv.ActualizeDeltas();
        }
        catch (Exception ex) { L.LogWarning("[Accessory] SetDelta failed: " + ex.Message); }
    }

    private void TogglePanel()
    {
        _panelOpen = !_panelOpen;
        if (_panelGo != null) _panelGo.SetActive(_panelOpen);
        if (_panelOpen) { Canvas.ForceUpdateCanvases(); LogRects(); }
        L.LogInfo("[Accessory] panel -> " + _panelOpen);
    }

    private bool IsEquipped(uint id) { for (int k = 0; k < 5; k++) if (_slotItem[k] == id) return true; return false; }

    private static vThirdPersonMotor FindMotor()
    {
        try { var c = UnityEngine.Object.FindObjectOfType<vThirdPersonController>(); return c != null ? c.TryCast<vThirdPersonMotor>() : null; } catch { return null; }
    }
    private static void ApplySpeed(float pct)
    {
        if (_speedApplied) return;
        try
        {
            var m = FindMotor(); if (m == null) { L.LogWarning("[Accessory] vThirdPersonMotor not found"); return; }
            float mult = 1f + pct / 100f;
            var a = m.freeSpeed; var b = m.strafeSpeed;
            if (a != null) { _fwWalk = a.walkSpeed; _fwRun = a.runningSpeed; _fwSprint = a.sprintSpeed; a.walkSpeed = _fwWalk * mult; a.runningSpeed = _fwRun * mult; a.sprintSpeed = _fwSprint * mult; }
            if (b != null) { _swWalk = b.walkSpeed; _swRun = b.runningSpeed; _swSprint = b.sprintSpeed; b.walkSpeed = _swWalk * mult; b.runningSpeed = _swRun * mult; b.sprintSpeed = _swSprint * mult; }
            _speedApplied = true;
            L.LogInfo("[Accessory] speed +" + pct + "% applied: free walk " + _fwWalk + "->" + (a != null ? a.walkSpeed : -1f));
        }
        catch (Exception ex) { L.LogWarning("[Accessory] ApplySpeed failed: " + ex.Message); }
    }
    private static void RemoveSpeed()
    {
        if (!_speedApplied) return;
        try
        {
            var m = FindMotor(); if (m != null)
            {
                var a = m.freeSpeed; var b = m.strafeSpeed;
                if (a != null) { a.walkSpeed = _fwWalk; a.runningSpeed = _fwRun; a.sprintSpeed = _fwSprint; }
                if (b != null) { b.walkSpeed = _swWalk; b.runningSpeed = _swRun; b.sprintSpeed = _swSprint; }
            }
            _speedApplied = false;
            L.LogInfo("[Accessory] speed bonus removed");
        }
        catch (Exception ex) { L.LogWarning("[Accessory] RemoveSpeed failed: " + ex.Message); }
    }
    private static void ApplyEffect(BonusDef def)
    {
        if (def == null) return;
        foreach (var pb in def.Params)
        {
            var p = Character.GetParameter(pb.Type);
            if (p != null) p.ChangeBaseValue(pb.Value, false, false);
        }
        if (def.SpeedPct > 0) ApplySpeed(def.SpeedPct);
        L.LogInfo("[Accessory] effect applied id=" + def.Id + " params=" + def.Params.Count + " speed=" + def.SpeedPct);
    }
    private static void RemoveEffect(BonusDef def)
    {
        if (def == null) return;
        foreach (var pb in def.Params)
        {
            var p = Character.GetParameter(pb.Type);
            if (p != null) p.ChangeBaseValue(-pb.Value, false, false);
        }
        if (def.SpeedPct > 0) RemoveSpeed();
        L.LogInfo("[Accessory] effect removed id=" + def.Id);
    }

    private void ToggleSlot(int i)
    {
        bool isVehicle = i == 4;
        if (_slotItem[i] != 0)
        {
            uint id = _slotItem[i];
            _slotItem[i] = 0; _equipped[i] = false;
            RemoveEffect(DefOf(id));
            try { var bi = ItemDatabase.GetItem(id, 1, false, true); Character.Instance.AddItemToInventory(bi, true); } catch (Exception ex) { L.LogWarning("[Accessory] AddItemToInventory failed: " + ex.Message); }
            if (_slotIconGo[i] != null) _slotIconGo[i].SetActive(false);
            SaveState();
            L.LogInfo("[Accessory] slot " + i + " unequipped id=" + id);
            return;
        }
        string kind = isVehicle ? "vehicle" : "accessory";
        BonusDef want = null; int owned = 0;
        foreach (var d in _defs.Values)
        {
            if (!string.Equals(d.Slot, kind, StringComparison.OrdinalIgnoreCase)) continue;
            int cnt = 0;
            try { cnt = Character.Instance.GetCountOfItemFromInventory(d.Id); } catch (Exception ex) { L.LogError("[Accessory] inventory check failed: " + ex.Message); }
            if (cnt > 0 && !IsEquipped(d.Id)) { want = d; owned = cnt; break; }
        }
        if (want == null) { L.LogInfo("[Accessory] slot " + i + " click: no " + kind + " item in inventory"); return; }
        _slotItem[i] = want.Id; _equipped[i] = true;
        try { bool del; Character.Instance.RemoveItem(want.Id, 1, true, out del); L.LogInfo("[Accessory] removed from inventory id=" + want.Id + " del=" + del); } catch (Exception ex) { L.LogWarning("[Accessory] RemoveItem failed: " + ex.Message); }
        ApplyEffect(want);
        ApplySlotIcon(i);
        SaveState();
        L.LogInfo("[Accessory] slot " + i + " equipped id=" + want.Id + " (owned=" + owned + ")");
    }
}
