using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Game;
using UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Invector.vCamera;

namespace HoboSpellbook;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public class SpellbookPlugin : BasePlugin
{
    public const string PluginGuid = "local.hobomod.spellbook";
    public const string PluginName = "HoboSpellbook";
    public const string PluginVersion = "0.3.0";
    public static ManualLogSource L;
    public override void Load()
    {
        L = base.Log;
        AddComponent<SpellBehaviour>();
        try { var hh = new HarmonyLib.Harmony(PluginGuid); HoboCore.HookRegistry.ApplyAll(hh, typeof(SpellbookPlugin).Assembly); L.LogInfo("[Spell] harmony patched (mystic tab)"); } catch (Exception e) { L.LogWarning("[Spell] harmony patch failed: " + e.Message); }
        L.LogInfo("[Spell] plugin loaded 0.3.0 (8-slot ring wheel, camera lock, HUD mana arc)");
    }
}

public static class ManaApi
{
    public static Func<float, bool> TrySpend;
    public static Func<float> Current;
}

public class SpellEffectDef
{
    public string type { get; set; }     // tempstat | addstat | zero | teleportanchor
    public string stat { get; set; }     // BaseParameter.Type 名字（Morale/WarmResistance/Health/Food/Defense/Attack/Alcohol/Toxicity…）
    public float amount { get; set; }
    public float seconds { get; set; }
    public List<string> stats { get; set; }
}
public class SpellDef
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string IconFile { get; set; }
    public string Hint { get; set; }      // 详情右侧的功能行（按 · 拆段；士气/抗寒/生命/饱食/防御/攻击/持续 自动配图标）
    public float Cost { get; set; }
    public float Cooldown { get; set; }
    public string LearnFlag { get; set; } // 已学门槛：Character.GetGlobalBool(flag) != 0；null=默认已学
    public SpellEffectDef Effect { get; set; }
}
public class SpellFileDef { public List<SpellDef> spells { get; set; } }

public partial class SpellBehaviour : MonoBehaviour
{
    static ManualLogSource L => SpellbookPlugin.L;
    const float MaxMana = 100f;
    const float RegenPerSec = 0.15f;  // 用户：呼吸回蓝不能过快（原 1/s）
    const int SlotCount = 8;

    // 法术表来自 HoboCore/data/spells.json（热重载）：新法术 = 改 JSON，不用改 C#（效果类型见 SpellEffectDef）
    static SpellDef[] Spells = new SpellDef[0];
    static bool _spellsLoaded; static DateTime _spellsMtime = DateTime.MinValue;
    static string SpellsPath()
    {
        var dir = Path.GetDirectoryName(typeof(SpellbookPlugin).Assembly.Location);
        return Path.GetFullPath(Path.Combine(dir, "..", "HoboCore", "data", "spells.json"));
    }
    float _nextSpellsCheck;
    // 走 HoboCore.JsonData（按 mtime 热重载 + 解析失败回退上一次合法数据），1 秒看一次。
    SpellFileDef _spellsDef;
    void EnsureSpells()
    {
        if (Time.unscaledTime < _nextSpellsCheck) return;
        _nextSpellsCheck = Time.unscaledTime + 1f;
        try
        {
            var def = HoboCore.JsonData.Get<SpellFileDef>("spells.json");
            if (def != null && def.spells != null && def.spells.Count > 0 && !ReferenceEquals(def, _spellsDef))
            {
                _spellsDef = def;
                Spells = def.spells.ToArray();
                if (_cd.Length < Spells.Length) { var n = new float[Spells.Length]; Array.Copy(_cd, n, Mathf.Min(_cd.Length, n.Length)); _cd = n; }
                L.LogInfo("[Spell] spells.json loaded: " + Spells.Length);
            }
        }
        catch (Exception e) { L.LogWarning("[Spell] spells.json: " + e.Message); }
    }

    static bool IsLearned(int idx)
    {
        if (idx < 0 || idx >= Spells.Length) return false;
        var flag = Spells[idx].LearnFlag;
        if (string.IsNullOrEmpty(flag)) return true;
        try { return Character.Instance.GetGlobalBool(flag) != 0; }
        catch { return false; }
    }

    string _dir;
    bool _loaded;
    float _mana = MaxMana;
    float _nextSave;
    float _nextCmdPoll;
    float[] _cd = new float[8];

    struct TempMod { public BaseParameter.Type Type; public float Val; public float Expire; }
    readonly List<TempMod> _mods = new List<TempMod>();

    bool _hasAnchor;
    Vector3 _anchor;
    int _lastPotionCount = -1;

    // wheel
    bool _wheelOpen;
    int _hover = -1;
    bool _tsChanged; float _tsWas;
    vFirstPersonCamera _cam;
    GameObject _wheelGo;
    readonly GameObject[] _slotGo = new GameObject[SlotCount];
    readonly Image[] _slotBg = new Image[SlotCount];
    readonly Image[] _slotIcon = new Image[SlotCount];
    readonly int[] _slotSpell = new int[SlotCount];
    GameObject _wedgeGo;
    TextMeshProUGUI _centerTxt, _nameTxt, _hintTxt;
    static TMP_FontAsset _font;
    static Material _fontMat;

    // hud mana arc
    GameObject _arcGo;
    Image _arcImg;
    float _arcStart, _arcEnd = 1f;
    bool _hudDumped;
    // hot-tunable UI (ui_tuning.txt)
    float _dbgNext;
    bool _tuneLoaded;
    // spell page in inventory book
    bool _spUIInit, _spPanelOpen;
    GUISheetPrimaryMenuSlot _mysticSlot; RectTransform _mysticSlotRt; MysticPageManager _mgr;
    int _spSelected = -1;
    GameObject _spBtnGo, _spPanelGo;
    RectTransform _spBtnRt, _spPanelRt;
    readonly RectTransform[] _spRowRt = new RectTransform[12];
    readonly Image[] _spRowBg = new Image[12];
    readonly Image[] _spRowIcon = new Image[12];
    readonly TextMeshProUGUI[] _spRowTxt = new TextMeshProUGUI[12];
    readonly Image[] _spRowLine = new Image[12];
    // 照原版画：运行时从原版库存页/制作页借贴图和字体
    Sprite _invSlotBg, _invSelFrame, _craftRowBg, _craftScroll, _craftHandle, _invDetailFrame;
    Image _spDTIcon;
    // 右侧数值行（图标 + 文字，最多 6 行）：法术=魔力/冷却/效果；图标：3 个自己画的 SD 图标 + 从原版状态页/属性栏借的
    readonly RectTransform[] _spStatRt = new RectTransform[6];
    readonly Image[] _spStatIcon = new Image[6];
    readonly TextMeshProUGUI[] _spStatTxt = new TextMeshProUGUI[6];
    Sprite _icMana, _icCd, _icDur;
    readonly Dictionary<string, Sprite> _statIcons = new Dictionary<string, Sprite>();
    TMP_FontAsset _craftFont;
    readonly RectTransform[] _spGCell = new RectTransform[28];
    readonly Image[] _spGIcon = new Image[28];
    readonly Image[] _spGFrame = new Image[28];
    RectTransform _spScrollRt, _spScrollHandleRt;
    const int GridCols = 7, GridVisRows = 4, GridVis = 28;
    RectTransform _spGridRt, _spArrowUpRt, _spArrowDownRt;
    TextMeshProUGUI _spPageTxt;
    int _spLibScroll = 0;
    const int LibCols = 1, LibVisRows = 5;   // 列表式：1 列、5 行可见
    readonly RectTransform[] _spSlotRt = new RectTransform[8];
    readonly Image[] _spSlotBg = new Image[8];
    readonly Image[] _spSlotIcon = new Image[8];
    TextMeshProUGUI _spHint;
    TextMeshProUGUI _spCenterTxt;
    TextMeshProUGUI _spDName, _spDCost, _spDHint;
    Image _spDIcon;
    GameObject _hiddenPageGo;
    System.Collections.Generic.List<GameObject> _hiddenKids;
    int _spHoverRow = -1, _spHoverSlot = -1;
    // 左页分区（法术库 / 药水配方库 / …）：见 MysticSections.cs；新内容往 _sections 里加即可
    readonly List<MysticSection> _sections = new List<MysticSection>();
    int _secIdx = 0;
    RectTransform[] _secTabRt; Image[] _secTabBg; TextMeshProUGUI[] _secTabTxt; Image[] _secTabIcon;
    Sprite _secTabNormal, _secTabChoosed;
    bool _titleOverridden; string _savedCat = "", _savedSub = "";
    GameObject _tabGo; RectTransform _tabRt;
    RectTransform _kingRt; float _kingBaseX = 678.5f; float _tabBaseX = 0f;
    DateTime _tuneStamp;
    float _nextTuneCheck;
    float _arcSize = 200f, _arcRotZ = 22f, _arcOx = 0f, _arcOy = 0f, _arcShow = 1f, _arcSpan = 196f;
    float _wheelRadius = 205f, _wheelSlot = 104f, _wheelIcon = 76f, _wheelCenter = 150f, _wheelDim = 0.42f;
    Vector3 _arcCenter;
    RectTransform _arcRt;
    GameObject _arcFrameGo;
    RectTransform _arcFrameRt;
    Image _arcFrameImg;

    // sprites
    readonly Dictionary<string, Sprite> _sprites = new Dictionary<string, Sprite>();
    Sprite _white, _circle;

    // 每个存档一个文件：用当前存档的 world GUID（SaveSystem.backupTarget，和存档文件名一致）做后缀，换存档不会串。
    string _stateKey = "";
    string SaveKey() { return HoboCore.SaveScope.WorldKey(); }
    string StatePath() { return Path.Combine(_dir, "spells_state_" + (_stateKey.Length > 0 ? _stateKey : SaveKey()) + ".txt"); }

    // ------------------------------------------------------------------ sprites
    Sprite LoadSprite(string file)
    {
        Sprite sp;
        if (_sprites.TryGetValue(file, out sp)) return sp;
        try
        {
            var path = Path.Combine(_dir, file);
            if (!File.Exists(path)) { L.LogWarning("[Spell] sprite not found: " + path); _sprites[file] = null; return null; }
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(path))) { L.LogWarning("[Spell] sprite load failed: " + file); return null; }
            sp = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            _sprites[file] = sp;
            return sp;
        }
        catch (Exception ex) { L.LogWarning("[Spell] LoadSprite " + file + ": " + ex.Message); return null; }
    }
    Sprite White() { if (_white == null) _white = LoadSprite("ui_white.png"); return _white; }
    Sprite Circle() { if (_circle == null) _circle = LoadSprite("ui_circle.png"); return _circle; }

    static RectTransform CenterRt(RectTransform rt)
    {
        rt.anchorMin = new Vector2(0.5f, 0.5f); rt.anchorMax = new Vector2(0.5f, 0.5f); rt.pivot = new Vector2(0.5f, 0.5f);
        return rt;
    }
    static GameObject NewRectGo(string name)
    {
        var go = new GameObject(name);
        go.AddComponent<RectTransform>();
        return go;
    }
    Vector2 SlotPos(int i)
    {
        float a = (90f - 45f * i) * Mathf.Deg2Rad;
        return new Vector2(Mathf.Cos(a) * _wheelRadius, Mathf.Sin(a) * _wheelRadius);
    }

    TextMeshProUGUI MakeText(Transform parent, string name, float size, Color col, Vector2 pos, Vector2 sz)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        CenterRt(rt); rt.anchoredPosition = pos; rt.sizeDelta = sz;
        var t = go.AddComponent<TextMeshProUGUI>();
        t.fontSize = size; t.color = col; t.alignment = TextAlignmentOptions.Center;
        t.raycastTarget = false; t.text = "";
        try
        {
            if (_font == null)
            {
                var hud = HUDManager.Instance;
                var hm = hud != null ? hud.hudMainManager : null;
                if (hm != null && hm.cashText != null) { _font = hm.cashText.font; _fontMat = hm.cashText.fontSharedMaterial; }
            }
            if (_craftFont != null) t.font = _craftFont;
            else { if (_font != null) t.font = _font; if (_fontMat != null) t.fontSharedMaterial = _fontMat; }
        }
        catch (Exception ex) { L.LogWarning("[Spell] GrabFont: " + ex.Message); }
        return t;
    }

    // ------------------------------------------------------------------ state
    void InitSlots()
    {
        for (int i = 0; i < SlotCount; i++) _slotSpell[i] = -1;
        _slotSpell[0] = 0; _slotSpell[2] = 1; _slotSpell[4] = 2; _slotSpell[6] = 3;
    }

    // 跨存档：每个存档一个状态文件 spells_state_<worldGUID>.txt（以前是一个全局 spells_state.txt）。
    // 注：试过存 Character.GlobalNums（游戏存档里），实测 SaveAll 后重启没恢复回来 → 改回文件但按存档 GUID 隔离。
    bool _legacyMigrated;
    void ApplyState(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim(); if (line.Length == 0) continue;
            var kv = line.Split('='); if (kv.Length < 2) continue;
            var k = kv[0].Trim(); var v = kv[1].Trim();
            if (k == "mana") { float f; if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) _mana = Mathf.Clamp(f, 0f, MaxMana); }
            else if (k == "wheel")
            {
                var ws = v.Split(',');
                for (int i = 0; i < 8 && i < ws.Length; i++) { int si; if (int.TryParse(ws[i].Trim(), out si)) _slotSpell[i] = si; }
            }
            else if (k == "anchor")
            {
                var xyz = v.Split(',');
                if (xyz.Length == 3)
                {
                    float x, y, z;
                    if (float.TryParse(xyz[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
                        float.TryParse(xyz[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y) &&
                        float.TryParse(xyz[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z))
                    { _anchor = new Vector3(x, y, z); _hasAnchor = true; }
                }
            }
        }
    }

    void LoadState()
    {
        _loaded = true;
        InitSlots();
        _mana = MaxMana;
        try
        {
            string key = SaveKey(); _stateKey = key;
            string sp = StatePath();
            if (File.Exists(sp)) ApplyState(File.ReadAllText(sp));
            else
            {
                // 旧版全局 spells_state.txt（没有存档隔离）只在没有存档文件时兜底迁一次，然后删掉
                string legacy = Path.Combine(_dir, "spells_state.txt");
                if (File.Exists(legacy)) { ApplyState(File.ReadAllText(legacy)); try { File.Delete(legacy); } catch { } L.LogInfo("[Spell] migrated legacy spells_state.txt -> " + Path.GetFileName(sp)); }
            }
        }
        catch (Exception ex) { L.LogWarning("[Spell] LoadState: " + ex.Message); }
        L.LogInfo("[Spell] state loaded (save " + _stateKey + "): mana=" + _mana.ToString("F1", CultureInfo.InvariantCulture) + " anchor=" + (_hasAnchor ? _anchor.ToString() : "none"));
    }

    void SaveState()
    {
        try
        {
            var sb = new StringBuilder();
            sb.Append("mana=").AppendLine(_mana.ToString("F1", CultureInfo.InvariantCulture));
            if (_hasAnchor) sb.Append("anchor=").Append(_anchor.x.ToString("F2", CultureInfo.InvariantCulture)).Append(",").Append(_anchor.y.ToString("F2", CultureInfo.InvariantCulture)).Append(",").AppendLine(_anchor.z.ToString("F2", CultureInfo.InvariantCulture));
            sb.Append("wheel="); for (int i = 0; i < 8; i++) { if (i > 0) sb.Append(","); sb.Append(_slotSpell[i]); } sb.AppendLine();
            File.WriteAllText(StatePath(), sb.ToString());
        }
        catch (Exception ex) { L.LogWarning("[Spell] SaveState: " + ex.Message); }
    }

    // 每 5 秒：如果换存档了（GUID 变了）→ 从新存档的文件重新读；否则写回当前存档的文件。
    void SyncOrSaveState()
    {
        try
        {
            string key = SaveKey();
            if (key != _stateKey) { L.LogInfo("[Spell] save switch " + _stateKey + " -> " + key); LoadState(); return; }
            SaveState();
        }
        catch { SaveState(); }
    }

    // ------------------------------------------------------------------ HUD mana arc (clone of health arc)
    static string V3(Vector3 v) { return v.x.ToString("F1", CultureInfo.InvariantCulture) + "," + v.y.ToString("F1", CultureInfo.InvariantCulture) + "," + v.z.ToString("F1", CultureInfo.InvariantCulture); }

    void LogImgInfo(string tag, Image img)
    {
        try
        {
            if (img == null) { L.LogInfo("[Spell] hud " + tag + " = null"); return; }
            var rt = img.transform.TryCast<RectTransform>();
            var wc = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
            rt.GetWorldCorners(wc);
            L.LogInfo("[Spell] hud " + tag + " pos=" + V3(rt.position) + " wc0=" + V3(wc[0]) + " wc2=" + V3(wc[2]) + " size=" + rt.rect.width.ToString("F1", CultureInfo.InvariantCulture) + "x" + rt.rect.height.ToString("F1", CultureInfo.InvariantCulture) + " anchor=" + rt.anchorMin.x.ToString("F2", CultureInfo.InvariantCulture) + "," + rt.anchorMin.y.ToString("F2", CultureInfo.InvariantCulture) + " pivot=" + rt.pivot.x.ToString("F2", CultureInfo.InvariantCulture) + "," + rt.pivot.y.ToString("F2", CultureInfo.InvariantCulture) + " rotZ=" + rt.localEulerAngles.z.ToString("F1", CultureInfo.InvariantCulture) + " type=" + (int)img.type + " fillMethod=" + (int)img.fillMethod + " fillOrigin=" + img.fillOrigin + " fillAmt=" + img.fillAmount.ToString("F3", CultureInfo.InvariantCulture) + " cw=" + img.fillClockwise + " color=" + img.color.r.ToString("F2", CultureInfo.InvariantCulture) + "," + img.color.g.ToString("F2", CultureInfo.InvariantCulture) + "," + img.color.b.ToString("F2", CultureInfo.InvariantCulture) + " sprite=" + (img.sprite != null ? img.sprite.name : "null"));
        }
        catch (Exception ex) { L.LogWarning("[Spell] LogImgInfo " + tag + ": " + ex.Message); }
    }

    void LogTrInfo(string tag, Transform t)
    {
        try
        {
            if (t == null) { L.LogInfo("[Spell] hud " + tag + " = null"); return; }
            var rt = t.TryCast<RectTransform>();
            if (rt == null) { L.LogInfo("[Spell] hud " + tag + " no RectTransform"); return; }
            L.LogInfo("[Spell] hud " + tag + " pos=" + V3(rt.position) + " size=" + rt.rect.width.ToString("F1", CultureInfo.InvariantCulture) + "x" + rt.rect.height.ToString("F1", CultureInfo.InvariantCulture) + " rotZ=" + rt.localEulerAngles.z.ToString("F1", CultureInfo.InvariantCulture));
        }
        catch (Exception ex) { L.LogWarning("[Spell] LogTrInfo: " + ex.Message); }
    }

    void DumpHud()
    {
        try
        {
            var hud = HUDManager.Instance; if (hud == null) { L.LogInfo("[Spell] hud: HUDManager null"); return; }
            var hm = hud.hudMainManager; if (hm == null) return;
            var hrt = hm.GetComponent<RectTransform>();
            L.LogInfo("[Spell] hud HUDMain rect=" + hrt.rect.width.ToString("F0", CultureInfo.InvariantCulture) + "x" + hrt.rect.height.ToString("F0", CultureInfo.InvariantCulture) + " pos=" + V3(hrt.position) + " scale=" + hrt.localScale.x.ToString("F2", CultureInfo.InvariantCulture) + " canvasScale=" + hud.m_HUD_Canvas.scaleFactor.ToString("F2", CultureInfo.InvariantCulture));
            LogImgInfo("imgHealth", hm.imgHealth);
            LogImgInfo("imgWet", hm.imgWet);
            LogImgInfo("imgStamina", hm.imgStamina);
            LogImgInfo("imgBackgroundStamina", hm.imgBackgroundStamina);
            LogTrInfo("courageSlider", hm.courageSlider != null ? hm.courageSlider.transform : null);
            LogTrInfo("temperatureSlider", hm.temperatureSlider != null ? hm.temperatureSlider.transform : null);
        }
        catch (Exception ex) { L.LogWarning("[Spell] DumpHud: " + ex.Message); }
    }

    void TryBuildArc()
    {
        if (_arcGo != null) return;
        try
        {
            var hud = HUDManager.Instance; if (hud == null) return;
            var hm = hud.hudMainManager; if (hm == null) return;
            if (!_hudDumped) { _hudDumped = true; if (HoboCore.Core.Verbose) DumpHud(); }   // 默认安静；dev 命令 hud 仍可随时打
            var tcs = hm.temperatureSlider != null ? hm.temperatureSlider.transform : null;
            if (tcs == null) return;
            Vector3 center = tcs.position;
            _arcCenter = center;
            _arcGo = NewRectGo("UB_ManaArc");
            _arcGo.transform.SetParent(hm.transform, false);
            var rt = _arcGo.GetComponent<RectTransform>();
            _arcRt = rt;
            rt.anchorMin = new Vector2(0.5f, 0.5f); rt.anchorMax = new Vector2(0.5f, 0.5f); rt.pivot = new Vector2(0.5f, 0.5f);
            var img = _arcGo.AddComponent<Image>();
            img.sprite = LoadSprite("ui_mana_fill_20.png");
            img.type = Image.Type.Simple;
            img.color = Color.white;
            img.raycastTarget = false;
            _arcImg = img;
            _arcFrameGo = NewRectGo("UB_ManaArcFrame");
            _arcFrameGo.transform.SetParent(hm.transform, false);
            _arcFrameRt = _arcFrameGo.GetComponent<RectTransform>();
            _arcFrameRt.anchorMin = new Vector2(0.5f, 0.5f); _arcFrameRt.anchorMax = new Vector2(0.5f, 0.5f); _arcFrameRt.pivot = new Vector2(0.5f, 0.5f);
            var fimg = _arcFrameGo.AddComponent<Image>();
            fimg.sprite = LoadSprite("ui_mana_arc_frame.png");
            fimg.color = Color.white; fimg.raycastTarget = false;
            _arcFrameImg = fimg;
            ApplyArcTune();
            try
            {
                var tt = hm.temperatureText;
                if (tt != null)
                {
                    var trt = tt.transform.TryCast<RectTransform>();
                    if (trt != null)
                    {
                        var ap = trt.anchoredPosition;
                        trt.anchoredPosition = new Vector2(ap.x + 30f, ap.y);
                        L.LogInfo("[Spell] temperatureText shifted +30 from " + ap.x.ToString("F1", CultureInfo.InvariantCulture));
                    }
                }
            }
            catch (Exception ex3) { L.LogWarning("[Spell] shift tempText: " + ex3.Message); }
            L.LogInfo("[Spell] mana arc built rot=" + rt.localEulerAngles.z.ToString("F1", CultureInfo.InvariantCulture) + " pos=" + V3(rt.position));
        }
        catch (Exception ex) { L.LogWarning("[Spell] TryBuildArc: " + ex.Message); }
    }

    int _arcStep = -1;
    void UpdateArc()
    {
        if (_arcGo == null) TryBuildArc();
        if (_arcGo == null || _arcImg == null) return;
        try
        {
            float frac = Mathf.Clamp01(_mana / MaxMana);
            int step = Mathf.RoundToInt(frac * 20f);
            if (step != _arcStep)
            {
                _arcStep = step;
                if (step <= 0) { _arcImg.enabled = false; }
                else { _arcImg.enabled = true; _arcImg.sprite = LoadSprite("ui_mana_fill_" + step.ToString("00") + ".png"); }
            }
        }
        catch (Exception ex) { L.LogWarning("[Spell] UpdateArc: " + ex.Message); }
    }

    // ------------------------------------------------------------------ wheel UI
    void BuildWheel()
    {
        if (_wheelGo != null) return;
        _wheelGo = NewRectGo("UB_SpellWheel");
        UnityEngine.Object.DontDestroyOnLoad(_wheelGo);
        var canvas = _wheelGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32760;
        var rootRt = _wheelGo.GetComponent<RectTransform>();
        rootRt.anchorMin = Vector2.zero; rootRt.anchorMax = Vector2.one; rootRt.offsetMin = Vector2.zero; rootRt.offsetMax = Vector2.zero;
        var cg = _wheelGo.AddComponent<CanvasGroup>(); cg.blocksRaycasts = false; cg.interactable = false;

        var dim = NewRectGo("Dim");
        dim.transform.SetParent(_wheelGo.transform, false);
        var drt = dim.GetComponent<RectTransform>();
        drt.anchorMin = Vector2.zero; drt.anchorMax = Vector2.one; drt.offsetMin = Vector2.zero; drt.offsetMax = Vector2.zero;
        var dimImg = dim.AddComponent<Image>(); dimImg.sprite = White(); dimImg.color = new Color(0f, 0f, 0f, _wheelDim); dimImg.raycastTarget = false;

        // ring backdrop
        var ring = NewRectGo("Ring");
        ring.transform.SetParent(_wheelGo.transform, false);
        var rrt = ring.GetComponent<RectTransform>(); CenterRt(rrt); rrt.anchoredPosition = Vector2.zero; rrt.sizeDelta = new Vector2(560f, 560f);
        var rimg = ring.AddComponent<Image>(); rimg.sprite = LoadSprite("ui_wheel_ring.png"); rimg.color = Color.white; rimg.raycastTarget = false;

        // hover wedge
        _wedgeGo = NewRectGo("Wedge");
        _wedgeGo.transform.SetParent(_wheelGo.transform, false);
        var wrt = _wedgeGo.GetComponent<RectTransform>(); CenterRt(wrt); wrt.anchoredPosition = Vector2.zero; wrt.sizeDelta = new Vector2(560f, 560f);
        var wimg = _wedgeGo.AddComponent<Image>(); wimg.sprite = LoadSprite("ui_wheel_wedge.png"); wimg.color = Color.white; wimg.raycastTarget = false;
        _wedgeGo.SetActive(false);

        var cgo = NewRectGo("Center");
        cgo.transform.SetParent(_wheelGo.transform, false);
        var crt = cgo.GetComponent<RectTransform>(); CenterRt(crt); crt.anchoredPosition = Vector2.zero; crt.sizeDelta = new Vector2(_wheelCenter, _wheelCenter);
        var cimg = cgo.AddComponent<Image>(); cimg.sprite = Circle(); cimg.color = new Color(0.10f, 0.08f, 0.10f, 0.96f); cimg.raycastTarget = false;

        _centerTxt = MakeText(cgo.transform, "ManaTxt", 38f, Color.white, new Vector2(0f, 6f), new Vector2(146f, 50f));
        var small = MakeText(cgo.transform, "ManaSmall", 18f, new Color(0.78f, 0.72f, 0.95f, 1f), new Vector2(0f, -38f), new Vector2(146f, 26f));
        small.text = "魔力";

        _nameTxt = MakeText(_wheelGo.transform, "SpellName", 40f, new Color(1f, 0.9f, 0.6f, 1f), new Vector2(0f, 120f), new Vector2(900f, 50f));
        _hintTxt = MakeText(_wheelGo.transform, "SpellHint", 24f, new Color(0.85f, 0.85f, 0.85f, 1f), new Vector2(0f, 84f), new Vector2(1000f, 30f));

        for (int i = 0; i < SlotCount; i++)
        {
            var sgo = NewRectGo("Slot" + i);
            sgo.transform.SetParent(_wheelGo.transform, false);
            var rt = sgo.GetComponent<RectTransform>(); CenterRt(rt);
            rt.anchoredPosition = SlotPos(i); rt.sizeDelta = new Vector2(_wheelSlot, _wheelSlot);
            var img = sgo.AddComponent<Image>(); img.sprite = Circle(); img.color = new Color(0.16f, 0.14f, 0.12f, 0.96f); img.raycastTarget = false;
            _slotGo[i] = sgo; _slotBg[i] = img;

            var igo = NewRectGo("Icon");
            igo.transform.SetParent(sgo.transform, false);
            var irt = igo.GetComponent<RectTransform>(); CenterRt(irt); irt.anchoredPosition = Vector2.zero; irt.sizeDelta = new Vector2(_wheelIcon, _wheelIcon);
            var iimg = igo.AddComponent<Image>(); iimg.raycastTarget = false;
            _slotIcon[i] = iimg;
        }
        _wheelGo.SetActive(false);
        L.LogInfo("[Spell] wheel built (8 slots, ring art)");
    }

    void UpdateWheelVisual()
    {
        if (_wheelGo == null) return;
        _centerTxt.text = Mathf.FloorToInt(_mana) + "/100";
        int hs = _hover;
        int hidx = (hs >= 0 && hs < SlotCount) ? _slotSpell[hs] : -1;
        bool hLearned = hidx >= 0 && IsLearned(hidx);
        var sp = hLearned ? Spells[hidx] : null;
        _nameTxt.text = sp != null ? sp.Name : (hidx >= 0 && !hLearned ? "（未学）" : (hs >= 0 ? "（空位）" : ""));
        _hintTxt.text = sp != null ? (sp.Hint + "   ·   " + (int)sp.Cost + " 蓝") : (hidx >= 0 && !hLearned ? "还没学会这个法术" : (hs >= 0 ? "这个位置还没有放法术" : "指向法术 · 松开 V 施放"));
        for (int i = 0; i < SlotCount; i++)
        {
            int spi = _slotSpell[i];
            bool on = i == hs;
            bool has = spi >= 0 && IsLearned(spi);   // 未学的法术当空位显示
            bool can = has && _mana >= Spells[spi].Cost && _cd[spi] <= 0f;
            if (on) _slotBg[i].color = has ? (can ? new Color(0.55f, 0.42f, 0.15f, 1f) : new Color(0.45f, 0.18f, 0.15f, 1f)) : new Color(0.25f, 0.23f, 0.20f, 0.9f);
            else _slotBg[i].color = has ? new Color(0.16f, 0.14f, 0.12f, 0.95f) : new Color(0.13f, 0.12f, 0.11f, 0.55f);
            var ic = _slotIcon[i];
            if (ic != null)
            {
                if (has) { ic.sprite = LoadSprite(Spells[spi].IconFile); ic.color = on ? Color.white : (can ? new Color(1f, 1f, 1f, 0.8f) : new Color(0.5f, 0.5f, 0.5f, 0.6f)); ic.enabled = true; }
                else ic.enabled = false;
            }
            _slotGo[i].transform.localScale = on ? new Vector3(1.12f, 1.12f, 1f) : Vector3.one;
        }
        if (_wedgeGo != null)
        {
            bool show = hs >= 0 && _slotSpell[hs] >= 0 && IsLearned(_slotSpell[hs]);
            _wedgeGo.SetActive(show);
            if (show) _wedgeGo.transform.localEulerAngles = new Vector3(0f, 0f, -45f * hs);
        }
    }

    void OpenWheel()
    {
        try { if (_wheelGo == null) BuildWheel(); } catch (Exception ex) { L.LogWarning("[Spell] BuildWheel: " + ex.ToString()); }
        _wheelOpen = true; _hover = -1;
        if (_wheelGo != null) _wheelGo.SetActive(true);
        UpdateWheelVisual();
        try
        {
            _tsWas = Time.timeScale; if (Time.timeScale > 0f) { Time.timeScale = 0f; _tsChanged = true; }
            _cam = UnityEngine.Object.FindObjectOfType<vFirstPersonCamera>();
            if (_cam != null) _cam.enabled = false;
        }
        catch (Exception ex) { L.LogWarning("[Spell] OpenWheel freeze: " + ex.Message); }
    }

    void CloseWheel()
    {
        _wheelOpen = false; _hover = -1;
        if (_wheelGo != null) _wheelGo.SetActive(false);
        try
        {
            if (_tsChanged) { Time.timeScale = _tsWas; _tsChanged = false; }
            if (_cam != null) { _cam.enabled = true; _cam = null; }
        }
        catch (Exception ex) { L.LogWarning("[Spell] CloseWheel unfreeze: " + ex.Message); }
    }

    void HandleWheel()
    {
        try
        {
            if (!_wheelOpen)
            {
                bool blocked = false;
                try
                {
                    var gm = GUIManager.Instance;
                    blocked = gm != null && (gm.isGUIActive || (gm.gUIConversation != null && gm.gUIConversation.gameObject.activeInHierarchy));
                }
                catch { }
                if (!blocked && Input.GetKeyDown(KeyCode.V)) OpenWheel();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape)) { CloseWheel(); return; }

            Vector2 mp = Input.mousePosition;
            float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;
            float dx = mp.x - cx, dy = mp.y - cy;
            float dist = Mathf.Sqrt(dx * dx + dy * dy);
            int hov = -1;
            if (dist > 40f)
            {
                float ang = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
                int k = Mathf.RoundToInt((90f - ang) / 45f);
                hov = ((k % SlotCount) + SlotCount) % SlotCount;
            }
            _hover = hov;
            UpdateWheelVisual();

            if (Input.GetKeyUp(KeyCode.V))
            {
                if (_hover >= 0)
                {
                    int spi = _slotSpell[_hover];
                    if (spi >= 0) Cast(spi);
                }
                CloseWheel();
            }
        }
        catch (Exception ex) { L.LogWarning("[Spell] HandleWheel: " + ex.Message); }
    }

    // ------------------------------------------------------------------ spells
    static void ApplyTemp(BaseParameter.Type t, float val, float dur, List<TempMod> mods)
    {
        var p = Character.GetParameter(t);
        if (p == null) return;
        p.ChangeBaseValue(val, false, false);
        mods.Add(new TempMod { Type = t, Val = val, Expire = Time.time + dur });
    }

    void UpdateMods()
    {
        for (int i = _mods.Count - 1; i >= 0; i--)
        {
            if (Time.time >= _mods[i].Expire)
            {
                try
                {
                    var p = Character.GetParameter(_mods[i].Type);
                    if (p != null) p.ChangeBaseValue(-_mods[i].Val, false, false);
                }
                catch (Exception ex) { L.LogWarning("[Spell] revert: " + ex.Message); }
                L.LogInfo("[Spell] temp buff expired on " + _mods[i].Type);
                _mods.RemoveAt(i);
            }
        }
    }

    static void ZeroRange(BaseParameter.Type t)
    {
        try
        {
            var p = Character.GetParameter(t);
            if (p == null) return;
            float cur = p.value;
            if (cur > 0.001f) p.ChangeBaseValue(-cur, false, false);
        }
        catch (Exception ex) { L.LogWarning("[Spell] ZeroRange " + t + ": " + ex.Message); }
    }

    bool Cast(int spellIdx)
    {
        if (spellIdx < 0 || spellIdx >= Spells.Length) return false;
        var sp = Spells[spellIdx];
        if (!IsLearned(spellIdx)) { L.LogInfo("[Spell] " + sp.Name + " 未学会（" + sp.LearnFlag + "=0），无法施放"); return false; }
        if (_cd[spellIdx] > 0f) { L.LogInfo("[Spell] " + sp.Name + " on cooldown " + _cd[spellIdx].ToString("F1", CultureInfo.InvariantCulture)); return false; }
        if (_mana < sp.Cost) { L.LogInfo("[Spell] " + sp.Name + " not enough mana (" + _mana.ToString("F1", CultureInfo.InvariantCulture) + " < " + sp.Cost + ")"); return false; }
        bool ok = false;
        try
        {
            var e = sp.Effect;
            if (e != null)
            {
                var et = (e.type ?? "").ToLowerInvariant();
                if (et == "tempstat")
                {
                    BaseParameter.Type t; if (Enum.TryParse<BaseParameter.Type>(e.stat, true, out t)) { ApplyTemp(t, e.amount, e.seconds, _mods); ok = true; }
                }
                else if (et == "addstat")
                {
                    BaseParameter.Type t; if (Enum.TryParse<BaseParameter.Type>(e.stat, true, out t)) { var par = Character.GetParameter(t); if (par != null) { par.ChangeBaseValue(e.amount, false, false); ok = true; } }
                }
                else if (et == "zero")
                {
                    if (e.stats != null) foreach (var sn in e.stats) { BaseParameter.Type t; if (Enum.TryParse<BaseParameter.Type>(sn, true, out t)) { ZeroRange(t); ok = true; } }
                }
                else if (et == "teleportanchor")
                {
                    var cur = PlayerManager.Instance.transform.position;
                    if (!_hasAnchor) { _anchor = cur; _hasAnchor = true; ok = true; L.LogInfo("[Spell] anchor set " + cur.x.ToString("F1") + "," + cur.y.ToString("F1") + "," + cur.z.ToString("F1")); }
                    else
                    {
                        var dest = _anchor; _anchor = cur;
                        PlayerManager.Instance.transform.position = dest;
                        ok = true;
                        L.LogInfo("[Spell] teleport to anchor " + dest.x.ToString("F1") + "," + dest.y.ToString("F1") + "," + dest.z.ToString("F1"));
                    }
                }
            }
        }
        catch (Exception ex) { L.LogWarning("[Spell] Cast " + sp.Name + ": " + ex.Message); ok = false; }
        if (!ok) return false;
        _mana -= sp.Cost;
        _cd[spellIdx] = sp.Cooldown;
        SaveState();
        L.LogInfo("[Spell] cast " + sp.Name + " (cost " + sp.Cost + ") -> mana=" + _mana.ToString("F1", CultureInfo.InvariantCulture));
        return true;
    }

    void CheckPotion()
    {
        try
        {
            int cnt = Character.Instance.GetCountOfItemFromInventory(1313u);
            if (_lastPotionCount >= 0 && cnt < _lastPotionCount)
            {
                _mana = Mathf.Min(MaxMana, _mana + 50f);
                L.LogInfo("[Spell] mana potion (1313) consumed -> +50, mana=" + _mana.ToString("F1", CultureInfo.InvariantCulture));
                SaveState();
            }
            _lastPotionCount = cnt;
        }
        catch { }
    }

    // ------------------------------------------------------------------ hot tuning
    string TuningPath() { return Path.Combine(_dir, "ui_tuning.txt"); }

    void LoadTuning()
    {
        _arcSize = 200f; _arcRotZ = 22f; _arcOx = 0f; _arcOy = 0f; _arcShow = 1f; _arcSpan = 196f;
        _wheelRadius = 205f; _wheelSlot = 104f; _wheelIcon = 76f; _wheelCenter = 150f; _wheelDim = 0.42f;
        try
        {
            var f = TuningPath();
            if (File.Exists(f))
            {
                foreach (var raw in File.ReadAllLines(f))
                {
                    var line = raw.Trim(); if (line.Length == 0 || line.StartsWith("#")) continue;
                    var kv = line.Split('='); if (kv.Length < 2) continue;
                    var k = kv[0].Trim().ToLowerInvariant(); float v;
                    if (!float.TryParse(kv[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) continue;
                    switch (k)
                    {
                        case "arc.size": _arcSize = v; break;
                        case "arc.rotz": _arcRotZ = v; break;
                        case "arc.ox": _arcOx = v; break;
                        case "arc.oy": _arcOy = v; break;
                        case "arc.show": _arcShow = v; break;
                        case "arc.span": _arcSpan = v; break;
                        case "wheel.radius": _wheelRadius = v; break;
                        case "wheel.slot": _wheelSlot = v; break;
                        case "wheel.icon": _wheelIcon = v; break;
                        case "wheel.center": _wheelCenter = v; break;
                        case "wheel.dim": _wheelDim = v; break;
                    }
                }
            }
        }
        catch (Exception ex) { L.LogWarning("[Spell] LoadTuning: " + ex.Message); }
    }

    void CheckTuning()
    {
        if (Time.unscaledTime < _nextTuneCheck) return;
        _nextTuneCheck = Time.unscaledTime + 0.4f;
        try
        {
            var f = TuningPath();
            if (!File.Exists(f)) { if (!_tuneLoaded) { _tuneLoaded = true; LoadTuning(); } return; }
            var st = File.GetLastWriteTimeUtc(f);
            if (_tuneLoaded && st == _tuneStamp) return;
            bool first = !_tuneLoaded;
            _tuneLoaded = true; _tuneStamp = st;
            LoadTuning();
            ApplyTuning(first);
        }
        catch (Exception ex) { L.LogWarning("[Spell] CheckTuning: " + ex.Message); }
    }

    void ApplyTuning(bool first)
    {
        ApplyArcTune();
        _sprites.Clear(); _white = null; _circle = null;
        _arcStep = -1;
        if (_arcFrameImg != null) _arcFrameImg.sprite = LoadSprite("ui_mana_arc_frame.png");
        if (!first && _wheelGo != null)
        {
            if (_wheelOpen) CloseWheel();
            try { UnityEngine.Object.Destroy(_wheelGo); } catch { }
            _wheelGo = null;
        }
        L.LogInfo("[Spell] tuning reloaded: arc.size=" + _arcSize.ToString("F1", CultureInfo.InvariantCulture) + " rot=" + _arcRotZ.ToString("F1", CultureInfo.InvariantCulture) + " ox=" + _arcOx.ToString("F1", CultureInfo.InvariantCulture) + " oy=" + _arcOy.ToString("F1", CultureInfo.InvariantCulture) + " show=" + _arcShow + " | wheel.r=" + _wheelRadius.ToString("F1", CultureInfo.InvariantCulture) + " slot=" + _wheelSlot.ToString("F1", CultureInfo.InvariantCulture) + " icon=" + _wheelIcon.ToString("F1", CultureInfo.InvariantCulture) + " center=" + _wheelCenter.ToString("F1", CultureInfo.InvariantCulture));
    }

    void ApplyArcTune()
    {
        try
        {
            if (_arcGo == null || _arcRt == null) return;
            Vector2 sz = new Vector2(_arcSize, _arcSize);
            Vector3 p = new Vector3(_arcCenter.x + _arcOx, _arcCenter.y + _arcOy, _arcCenter.z);
            Quaternion q = Quaternion.Euler(0f, 0f, _arcRotZ);
            _arcRt.sizeDelta = sz; _arcRt.position = p; _arcRt.localRotation = q;
            _arcGo.SetActive(_arcShow > 0.5f);
            if (_arcFrameGo != null && _arcFrameRt != null)
            {
                _arcFrameRt.sizeDelta = sz; _arcFrameRt.position = p; _arcFrameRt.localRotation = q;
                _arcFrameGo.SetActive(_arcShow > 0.5f);
            }
        }
        catch (Exception ex) { L.LogWarning("[Spell] ApplyArcTune: " + ex.Message); }
    }

    // ------------------------------------------------------------------ spell page (inventory book)
    RectTransform MakeRt(GameObject go, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        go.transform.SetParent(parent, false);
        var rt = go.transform.TryCast<RectTransform>();
        if (rt == null) rt = go.AddComponent<RectTransform>();
        rt.anchorMin = anchor; rt.anchorMax = anchor; rt.pivot = pivot; rt.anchoredPosition = pos; rt.sizeDelta = size;
        return rt;
    }
    bool Hit(RectTransform rt, Vector2 mp, Camera cam)
    {
        if (rt == null) return false;
        try
        {
            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, mp, cam, out local)) return false;
            var rc = rt.rect;
            return local.x >= rc.xMin && local.x <= rc.xMax && local.y >= rc.yMin && local.y <= rc.yMax;
        }
        catch { return false; }
    }
    Camera FindCam(Transform t)
    {
        while (t != null)
        {
            var c = t.GetComponent<Canvas>();
            if (c != null) return c.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.worldCamera;
            t = t.parent;
        }
        return null;
    }

    void DumpGolden()
    {
        try
        {
            var all = Game.HBT_QuestTranslationManager.goldenTranslations;
            if (all == null) { L.LogInfo("[Spell] dumpgolden null"); return; }
            var sb = new StringBuilder();
            sb.Append("LANG ").Append(all.language).AppendLine();
            int nq = 0, ns = 0;
            if (all.quests != null)
            {
                foreach (var qkv in all.quests)
                {
                    nq++; sb.Append("###Q ").Append(qkv.Key).AppendLine();
                    var qtr = qkv.Value;
                    if (qtr != null && qtr.translatedStrings != null && qtr.translatedStrings.translated != null)
                        foreach (var t in qtr.translatedStrings.translated) { sb.Append(t.Key).Append('\t').Append((t.Value ?? "").Replace("\n", " ").Replace("\t", " ")).AppendLine(); ns++; }
                }
            }
            File.WriteAllText(Path.Combine(_dir, "quest_tr_golden.txt"), sb.ToString());
            L.LogInfo("[Spell] dumpgolden lang=" + all.language + " quests=" + nq + " strings=" + ns);
        }
        catch (Exception ex) { L.LogWarning("[Spell] dumpgolden: " + ex.Message); }
    }

    void DumpQuestTr()
    {
        try
        {
            var dt = Game.HBT_QuestTranslationManager.dictionaryTranslations;
            if (dt == null) { L.LogInfo("[Spell] dumpquesttr: null"); return; }
            var sb = new StringBuilder();
            int nl = 0, nq = 0, ns = 0;
            foreach (var langkv in dt)
            {
                sb.Append("===LANG ").Append(langkv.Key).AppendLine();
                var all = langkv.Value;
                if (all != null && all.quests != null)
                {
                    foreach (var qkv in all.quests)
                    {
                        nq++;
                        sb.Append("###Q ").Append(qkv.Key).AppendLine();
                        var qtr = qkv.Value;
                        if (qtr != null && qtr.translatedStrings != null && qtr.translatedStrings.translated != null)
                        {
                            foreach (var t in qtr.translatedStrings.translated)
                            {
                                sb.Append(t.Key).Append('\t').Append((t.Value ?? "").Replace("\n", " ").Replace("\t", " ")).AppendLine(); ns++;
                            }
                        }
                    }
                }
                nl++;
            }
            File.WriteAllText(Path.Combine(_dir, "quest_tr_dump.txt"), sb.ToString());
            L.LogInfo("[Spell] dumpquesttr langs=" + nl + " quests=" + nq + " strings=" + ns);
        }
        catch (Exception ex) { L.LogWarning("[Spell] dumpquesttr: " + ex.Message); }
    }

    void DumpLoc()
    {
        try
        {
            var sm = Core.Strings.StringsManager.strings_items;
            if (sm == null) { L.LogInfo("[Spell] dumploc: sums null"); return; }
            var d = sm.translatedInt;
            if (d == null) { L.LogInfo("[Spell] dumploc: dict null"); return; }
            var sb = new StringBuilder();
            int n = 0;
            foreach (var kv in d) { sb.Append(kv.Key).Append('\t').Append((kv.Value ?? "").Replace("\n", " ")).Append('\n'); n++; }
            File.WriteAllText(Path.Combine(_dir, "loc_items.txt"), sb.ToString());
            L.LogInfo("[Spell] dumploc items n=" + n);
            try {
                var sg = Core.Strings.StringsManager.strings_gui;
                if (sg != null && sg.translatedInt != null) {
                    var sb2 = new StringBuilder(); int n2 = 0;
                    foreach (var kv in sg.translatedInt) { sb2.Append(kv.Key).Append('\t').Append((kv.Value ?? "").Replace("\n", " ")).Append('\n'); n2++; }
                    File.WriteAllText(Path.Combine(_dir, "loc_gui.txt"), sb2.ToString());
                    L.LogInfo("[Spell] dumploc gui n=" + n2);
                }
            } catch (Exception ex2) { L.LogWarning("[Spell] dumploc gui: " + ex2.Message); }
        }
        catch (Exception ex) { L.LogWarning("[Spell] dumploc: " + ex.Message); }
    }

    void DumpSheetKids()
    {
        try
        {
            var gm = GUIManager.Instance; var sheet = gm != null ? gm.gUISheet : null;
            if (sheet == null) return;
            L.LogInfo("[Spell] kids: sheet=" + sheet.name + " children=" + sheet.transform.childCount);
            for (int i = 0; i < sheet.transform.childCount; i++)
            {
                var c = sheet.transform.GetChild(i);
                L.LogInfo("[Spell] kid[" + i + "] " + c.name + " active=" + c.gameObject.activeSelf + " kids=" + c.childCount);
            }
            try { var am = sheet.ActualManager; if (am != null) { var t = am.transform; int d = 0; while (t != null && d < 4) { L.LogInfo("[Spell] ActualManager type=" + am.GetType().Name + " go=" + t.name + " kids=" + t.childCount + " parent=" + (t.parent != null ? t.parent.name : "-")); t = t.parent; d++; } } } catch { }
            try { var im = sheet.invmanager; if (im != null) { var t = im.transform; L.LogInfo("[Spell] invmanager type=" + im.GetType().Name + " go=" + t.name + " kids=" + t.childCount + " parent=" + (t.parent != null ? t.parent.name : "-")); } } catch { }
        }
        catch (Exception ex) { L.LogWarning("[Spell] DumpSheetKids: " + ex.Message); }
    }

    void SpreadInfo()
    {
        try
        {
            var gm = GUIManager.Instance; var sheet = gm != null ? gm.gUISheet : null;
            if (sheet == null) return;
            var imgs = sheet.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < imgs.Length; i++)
            {
                var im = imgs[i]; if (im == null || im.sprite == null) continue;
                if (im.sprite.name.IndexOf("201") < 0) continue;
                var rt = im.transform.TryCast<RectTransform>();
                string path = im.name; var t = im.transform.parent; int d = 0;
                while (t != null && d < 6) { path = t.name + "/" + path; t = t.parent; d++; }
                L.LogInfo("[Spell] spreadinfo: " + path + " activeSelf=" + im.gameObject.activeSelf + " activeInH=" + im.gameObject.activeInHierarchy + " pos=" + (rt != null ? V3(rt.position) : "?") + " size=" + (rt != null ? (rt.rect.width.ToString("F0") + "x" + rt.rect.height.ToString("F0")) : "?"));
            }
            try { var am = sheet.ActualManager; L.LogInfo("[Spell] spreadinfo ActualManager=" + (am != null ? am.name : "null") + " active=" + (am != null ? am.gameObject.activeSelf.ToString() : "-")); } catch { }
        }
        catch (Exception ex) { L.LogWarning("[Spell] SpreadInfo: " + ex.Message); }
    }

    void DumpBookArt()
    {
        try
        {
            var gm = GUIManager.Instance; var sheet = gm != null ? gm.gUISheet : null;
            if (sheet == null) { L.LogInfo("[Spell] bookart: no sheet"); return; }
            var imgs = sheet.GetComponentsInChildren<Image>(true);
            int n = 0;
            for (int i = 0; i < imgs.Length && n < 160; i++)
            {
                var im = imgs[i]; if (im == null) continue;
                var rt = im.transform.TryCast<RectTransform>(); if (rt == null) continue;
                float w = rt.rect.width, h = rt.rect.height;
                if (w < 400f && h < 400f) continue;
                if (im.sprite == null) continue;
                n++;
                L.LogInfo("[Spell] bookart [" + i + "] name=" + im.name + " sprite=" + im.sprite.name + " size=" + w.ToString("F0") + "x" + h.ToString("F0") + " pos=" + V3(rt.position) + " active=" + im.gameObject.activeInHierarchy);
            }
            L.LogInfo("[Spell] bookart count=" + n);
        }
        catch (Exception ex) { L.LogWarning("[Spell] DumpBookArt: " + ex.Message); }
    }

    // 收集 root 下所有 Transform（广度不限，封顶 6000）
    static List<Transform> AllDesc(Transform root)
    {
        var l = new List<Transform>();
        var st = new Stack<Transform>();
        st.Push(root);
        while (st.Count > 0 && l.Count < 6000)
        {
            var t = st.Pop(); l.Add(t);
            for (int i = 0; i < t.childCount; i++) st.Push(t.GetChild(i));
        }
        return l;
    }

    // ------------------------------------------------------------------ loop
    void LateUpdate()
    {
        try
        {
            var gm = GUIManager.Instance; var sh = gm != null ? gm.gUISheet : null;
            if (sh != null && sh.isActive) NeutralizeMouseBarrier();   // 帧末再关一次原版 MouseBarrier（开书动画里可能会被游戏重新打开）
            if (sh != null && sh.isActive && _mysticSlotRt != null && _tabBaseX > 0f)
            {
                var tp = _mysticSlotRt.anchoredPosition;
                if (Mathf.Abs(tp.x - _tabBaseX) > 1f) _mysticSlotRt.anchoredPosition = new Vector2(_tabBaseX, tp.y);
            }
            if (sh != null && sh.isActive && sh.primaryMenu != null && sh.primaryMenu.menuImgs != null)
            {
                var arr = sh.primaryMenu.menuImgs;
                for (int i = 0; i < arr.Length; i++)
                {
                    var sl = arr[i]; if (sl == null) continue;
                    if ((int)sl.primaryCategory != 11) continue;
                    var rt = sl.transform.TryCast<RectTransform>(); if (rt == null) break;
                    var p = rt.anchoredPosition;
                    if (p.x < _kingBaseX - 5f) { rt.anchoredPosition = new Vector2(_kingBaseX, p.y); _kingRt = rt; }
                    break;
                }
            }
        }
        catch { }
    }

    bool TrySpendMana(float cost)
    {
        if (_mana + 0.01f < cost) return false;
        _mana -= cost;
        SaveState();
        L.LogInfo("[Spell] mana -" + cost.ToString("F1", CultureInfo.InvariantCulture) + " -> " + _mana.ToString("F1", CultureInfo.InvariantCulture));
        return true;
    }

    void Update()
    {
        try
        {
            if (_dir == null) _dir = Path.GetDirectoryName(typeof(SpellbookPlugin).Assembly.Location);
            bool inGame = false;
            try { inGame = PlayerManager.Instance != null && Character.Instance != null; } catch { }
            if (!inGame) { if (_wheelOpen) CloseWheel(); return; }

            EnsureSpells();
            CheckTuning();
            if (!_loaded) { _loaded = true; LoadState(); }
            ManaApi.TrySpend = TrySpendMana; ManaApi.Current = () => _mana;
            try { var __gm = GUIManager.Instance; var __sh = __gm != null ? __gm.gUISheet : null; bool __on = __sh != null && __sh.isActive; if (__sh != null) TryPendingTabClick(__sh); if (__on) UpdateSpellBook(__sh); else { if (_spPanelOpen) { _spPanelOpen = false; } if (_spPanelGo != null && _spPanelGo.activeSelf) _spPanelGo.SetActive(false); } } catch (Exception exb) { L.LogWarning("[Spell] bookui: " + exb.Message); }
            float dt = Time.unscaledDeltaTime;
            for (int i = 0; i < _cd.Length; i++) if (_cd[i] > 0f) _cd[i] = Mathf.Max(0f, _cd[i] - dt);
            _mana = Mathf.Min(MaxMana, _mana + RegenPerSec * dt);
            UpdateMods();
            CheckPotion();
            PollTestCmd();
            if (_rayFrames > 0) { _rayFrames--; try { if (Input.GetMouseButtonDown(0)) DumpRay(); } catch { } }
            PollBarrier();
            HandleWheel();
            UpdateArc();
            if (Time.unscaledTime > _nextSave) { _nextSave = Time.unscaledTime + 5f; SyncOrSaveState(); }
        }
        catch (Exception ex) { L.LogWarning("[Spell] Update: " + ex.Message); }
    }
}
