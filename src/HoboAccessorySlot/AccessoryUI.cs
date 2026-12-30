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

// 饰品槽：定义加载 + 面板 UI（从 Plugin.cs 拆出的 partial）
public partial class AccessoryBehaviour : MonoBehaviour
{
    private static string Dir()
    {
        return Path.GetDirectoryName(typeof(AccessoryPlugin).Assembly.Location);
    }

    private static void LoadDefs()
    {
        if (_defsLoaded) return;
        _defsLoaded = true;
        try
        {
            var path = Path.Combine(Dir(), "accessories.txt");
            if (File.Exists(path))
            {
                foreach (var raw in File.ReadAllLines(path))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    var parts = line.Split(';');
                    if (parts.Length < 2) continue;
                    uint id; if (!uint.TryParse(parts[0].Trim(), out id)) continue;
                    var def = new BonusDef { Id = id, Slot = parts[1].Trim().ToLowerInvariant() };
                    for (int k = 2; k < parts.Length; k++)
                    {
                        var tok = parts[k].Trim(); if (tok.Length == 0) continue;
                        int c = tok.IndexOf(':');
                        if (c <= 0) continue;
                        var name = tok.Substring(0, c).Trim();
                        var valStr = tok.Substring(c + 1).Trim();
                        float val; if (!float.TryParse(valStr, NumberStyles.Float, CultureInfo.InvariantCulture, out val)) continue;
                        if (name.Equals("speed", StringComparison.OrdinalIgnoreCase)) def.SpeedPct = val;
                        else
                        {
                            BaseParameter.Type t;
                            try { t = (BaseParameter.Type)Enum.Parse(typeof(BaseParameter.Type), name, true); }
                            catch { L.LogWarning("[Accessory] accessories.txt: unknown param " + name); continue; }
                            def.Params.Add(new ParamBonus { Type = t, Value = val });
                        }
                    }
                    _defs[id] = def;
                }
            }
        }
        catch (Exception ex) { L.LogWarning("[Accessory] LoadDefs failed: " + ex.Message); }
        if (_defs.Count == 0)
        {
            var d1 = new BonusDef { Id = 1301, Slot = "accessory" }; d1.Params.Add(new ParamBonus { Type = BaseParameter.Type.Charism, Value = 1 }); _defs[1301] = d1;
            var d2 = new BonusDef { Id = 1302, Slot = "vehicle" }; d2.Params.Add(new ParamBonus { Type = BaseParameter.Type.Capacity, Value = 3 }); d2.SpeedPct = 10; _defs[1302] = d2;
            L.LogInfo("[Accessory] no accessories.txt -> built-in defs");
        }
        L.LogInfo("[Accessory] defs loaded: " + _defs.Count);
    }

    private static BonusDef DefOf(uint id) { BonusDef d; return _defs.TryGetValue(id, out d) ? d : null; }

    private RectTransform MakeRect(GameObject go, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        => HoboCore.UIFactory.RectOn(go, parent, anchor, pivot, pos, size);

    private Sprite LoadSprite(string file)
        => HoboCore.UIFactory.SpriteFile(Path.Combine(Dir(), file));

    private void CreateUI(GUISheet sheet)
    {
        _uiCreated = true;
        try
        {
            LoadDefs();
            var inv = sheet.invmanager;
            var slider = inv != null ? inv.courageSlider : null;
            if (slider == null) { L.LogWarning("[Accessory] courageSlider is null"); _uiCreated = false; return; }
            var parent = slider.transform;
            if (_ringSprite == null) _ringSprite = LoadSprite("ring.png");
            if (_speedSprite == null) _speedSprite = LoadSprite("speed.png");
            if (_bikeSprite == null) _bikeSprite = LoadSprite("bike.png");

            _ringGo = new GameObject("UB_RingButton");
            _ringRt = MakeRect(_ringGo, parent, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(14f, -6f), new Vector2(38f, 38f));
            var ringImg = _ringGo.AddComponent<Image>();
            ringImg.color = Color.white; ringImg.preserveAspect = true;
            if (_ringSprite != null) ringImg.sprite = _ringSprite; else ringImg.color = new Color(0.86f, 0.72f, 0.35f, 0.95f);

            _panelRt = HoboCore.UIFactory.Panel(parent, "UB_Accessory_Panel", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(14f, -50f), new Vector2(172f, 66f), ColBg);
            _panelGo = _panelRt.gameObject;
            for (int i = 0; i < 4; i++)
            {
                var sgo = new GameObject("UB_Slot_" + i);
                _slotRt[i] = MakeRect(sgo, _panelGo.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f + i * 52f, -11f), new Vector2(44f, 44f));
                var simg = sgo.AddComponent<Image>(); simg.color = ColSlot;
                _slotGo[i] = sgo;
                var ico = new GameObject("UB_SlotIcon_" + i);
                MakeRect(ico, sgo.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 0f), new Vector2(38f, 38f));
                var iimg = ico.AddComponent<Image>(); iimg.color = Color.white; iimg.preserveAspect = true; iimg.sprite = _ringSprite;
                ico.SetActive(false);
                _slotIconGo[i] = ico;
            }
            _panelGo.SetActive(false);

            // vehicle slot: style copied from a vanilla gear slot (same sprite/size)
            Sprite gearSlotSprite = null; Vector2 gearSlotSize = new Vector2(80f, 80f);
            try
            {
                var gs = UnityEngine.Object.FindObjectsOfType<SlotInventoryGear>();
                if (gs != null && gs.Length > 0)
                {
                    var s0 = gs[0];
                    var gi = s0.GetComponent<Image>();
                    if (gi == null) gi = s0.GetComponentInChildren<Image>(true);
                    if (gi != null) { gearSlotSprite = gi.sprite; }
                    var gr = s0.GetComponent<RectTransform>();
                    if (gr != null) gearSlotSize = gr.sizeDelta;
                    L.LogInfo("[Accessory] gear slot sprite=" + (gearSlotSprite != null) + " size=" + gearSlotSize.x + "x" + gearSlotSize.y);
                }
            }
            catch (Exception ex) { L.LogWarning("[Accessory] gear slot probe: " + ex.Message); }
            var vgo = new GameObject("UB_VehicleSlot");
            _slotRt[4] = MakeRect(vgo, parent, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(-8f, -463f), gearSlotSize);
            var vimg = vgo.AddComponent<Image>();
            if (gearSlotSprite != null) { vimg.sprite = gearSlotSprite; vimg.color = Color.white; } else vimg.color = ColSlot;
            _slotGo[4] = vgo;
            var vico = new GameObject("UB_VehicleIcon");
            MakeRect(vico, vgo.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 0f), new Vector2(gearSlotSize.x * 0.72f, gearSlotSize.y * 0.72f));
            var viimg = vico.AddComponent<Image>(); viimg.color = Color.white; viimg.preserveAspect = true; viimg.sprite = _bikeSprite;
            vico.SetActive(false);
            _slotIconGo[4] = vico;

            ApplyUnlockLayout();
            for (int i = 0; i < 5; i++) ApplySlotIcon(i);
            LogRects();
            L.LogInfo("[Accessory] UI created 0.12.0 (parent=" + parent.name + ")");
        }
        catch (Exception ex)
        {
            L.LogError("[Accessory] CreateUI failed: " + ex);
            _uiCreated = false;
        }
    }


}
