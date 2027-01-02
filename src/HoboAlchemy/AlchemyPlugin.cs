using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HoboCore;
using HCore = HoboCore.Core;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UI;
using Game;

namespace HoboAlchemy;

[BepInPlugin(GUID, NAME, VERSION)]
public class AlchemyPlugin : BasePlugin
{
    public const string GUID = "local.hobomod.alchemy";
    public const string NAME = "HoboAlchemy";
    public const string VERSION = "0.1.0";
    public static ManualLogSource L;
    public override void Load()
    {
        L = base.Log;
        HCore.Init();
        L.LogInfo("[Alchemy] plugin loaded " + VERSION);
        try { var h = new HarmonyLib.Harmony(GUID); HoboCore.HookRegistry.ApplyAll(h, typeof(AlchemyPlugin).Assembly); L.LogInfo("[Alchemy] harmony patched: " + HoboCore.HookRegistry.Status()); }
        catch (Exception e) { L.LogWarning("[Alchemy] harmony patch failed: " + e.Message); }
        AddComponent<AlchemyBehaviour>();
    }
}

public class MatDef { public uint id { get; set; } public string name { get; set; } }
public class RecipeDef { public uint a { get; set; } public uint b { get; set; } public uint c { get; set; } public uint result { get; set; } public string note { get; set; } }
public class AlchemyDb { public List<MatDef> materials { get; set; } public List<RecipeDef> recipes { get; set; } public uint fail { get; set; } }
public class FurnitureDef { public uint id { get; set; } public uint templateId { get; set; } public string title { get; set; } public string description { get; set; } public string bundle { get; set; } public string prefab { get; set; } public string fix { get; set; } }
public class FurnitureDb { public List<FurnitureDef> furniture { get; set; } }

public static class ManaFile
{
    public const float BrewManaCost = 25f;
    static Func<float, bool> _spend;
    static Func<float> _cur;
    static float _nextHook;
    public static string Path => System.IO.Path.Combine(BepInEx.Paths.PluginPath, "HoboSpellbook", "spells_state.txt");
    static void Hook()
    {
        if (Time.unscaledTime < _nextHook) return;
        _nextHook = Time.unscaledTime + 2f;
        try
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.GetName().Name != "HoboSpellbook") continue;
                var t = a.GetType("HoboSpellbook.ManaApi"); if (t == null) continue;
                var f = t.GetField("TrySpend"); var c = t.GetField("Current");
                if (f != null) _spend = f.GetValue(null) as Func<float, bool>;
                if (c != null) _cur = c.GetValue(null) as Func<float>;
            }
        }
        catch { }
    }
    public static float Read()
    {
        if (_cur == null) Hook();
        if (_cur != null) { try { return _cur(); } catch { _cur = null; } }
        try { foreach (var l in File.ReadAllLines(Path)) if (l.StartsWith("mana=")) return float.Parse(l.Substring(5), System.Globalization.CultureInfo.InvariantCulture); } catch { }
        return 0f;
    }
    public static bool TrySpend(float cost)
    {
        if (_spend == null) Hook();
        if (_spend != null) { try { return _spend(cost); } catch { _spend = null; } }
        try
        {
            var lines = File.ReadAllLines(Path); bool found = false;
            for (int i = 0; i < lines.Length; i++) if (lines[i].StartsWith("mana="))
            { float m = float.Parse(lines[i].Substring(5), System.Globalization.CultureInfo.InvariantCulture); if (m + 0.01f < cost) return false; lines[i] = "mana=" + (m - cost).ToString("F1", System.Globalization.CultureInfo.InvariantCulture); found = true; break; }
            if (!found) return false;
            File.WriteAllLines(Path, lines); return true;
        }
        catch { return false; }
    }
}
public class AlchemyBehaviour : MonoBehaviour
{
    public AlchemyBehaviour(IntPtr ptr) : base(ptr) { }

    AlchemyDb _db;
    public static AlchemyBehaviour Inst;
    public AlchemyDb Db => _db;
    public bool KnowsRecipe(uint result) => _known.Contains(result);
    public void LearnRecipe(uint result) { if (_known.Add(result)) { SaveKnown(); Log("learned recipe " + result); } }
    bool _registered, _uiBuilt, _open;
    int[] _slot = new int[3];
    readonly HashSet<uint> _known = new HashSet<uint>();

    GameObject _canvasGo;
    RectTransform _panelRt, _dimRt;
    RectTransform[] _slotRt = new RectTransform[3];
    Image[] _slotInner = new Image[3];
    Image[] _slotIcon = new Image[3];
    TextMeshProUGUI[] _slotNameTxt = new TextMeshProUGUI[3];
    TextMeshProUGUI _resultTxt, _brewTxt, _barTxt, _hintTxt;
    RectTransform _brewRt, _hintRt;
    Image _barFill, _brewImg, _hintBg;
    Sprite _spWhite;
    string _uiDir;

    GameObject _cauldronPrefab;
    GameObject _spawnedCauldron;

    // ---- 搅拌（原版 E 交互：平时 E=使用开页 → 点熬制后页面关、E 变「搅拌」→ 按 3 次 E 出药）----
    const int StirNeed = 3;
    bool _pending, _stirring;
    int _stirDone;
    uint _pa, _pb, _pc;
    float _stirT, _stirDur, _stirA0, _stirA1, _ladleAngle, _stirVisual, _stirAim;
    float _stirHold = -1f;
    Transform _rigRoot, _ladlePivot, _ladleTf, _cauldronCache, _brewTf;
    Material _brewMat;
    Game.GenericInteracto _interacto;
    Transform _interactoRoot;
    float _nextInteracto;
    int _handledE = -1;
    float _nextFind;
    string _helpUse, _helpStir;
    string _hudMsg = "";
    float _hudUntil;


    void Log(string s) { AlchemyPlugin.L.LogInfo("[Alchemy] " + s); }

    void Update() { Feature.Safe("alchemy", UpdateInner); }
    float _nextTry; int _errLog;
    void UpdateInner()
    {
        try
        {
            Inst = this;
            HoboCore.Dev.Tick();
            PotionEffects.Tick();
            KrakenAfter.Tick();
            EnsureCommands();
            if (!_registered && Time.time >= _nextTry) { _nextTry = Time.time + 1f; TryRegister(); }
            if (_db == null && Time.time >= _nextTry) { _nextTry = Time.time + 1f; _db = JsonData.Get<AlchemyDb>("alchemy.json"); if (_db != null) { LoadKnown(); Log("db loaded: " + _db.materials.Count + " mats, " + _db.recipes.Count + " recipes"); } }
            if (!_uiBuilt && _db != null) BuildUI();
            if (_db != null && Time.time >= _nextKnownSync) { _nextKnownSync = Time.time + 1.5f; SyncKnown(); }

            UpdateInteracto();
            if (_open && Input.GetKeyDown(KeyCode.E) && _handledE != Time.frameCount) { _handledE = Time.frameCount; SetPanel(false); }
            if (Input.GetKeyDown(KeyCode.F8)) SetPanel(!_open);
            if (_open && Input.GetMouseButtonDown(0)) HandleClick();
            UpdateStir();
        }
        catch (Exception e) { Log("Update ERR: " + e.Message); if (_errLog++ < 3) Log("stack: " + e.StackTrace); }
    }

    // ---------- 注册家具 ----------
    Texture2D MakePbr(float r, float g, float b, float a)
    {
        var t = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) t.SetPixel(x, y, new Color(r, g, b, a));
        t.Apply();
        return t;
    }

    void FixCauldronPrefab(GameObject prefab)
    {
        try {
            var uber = Shader.Find("Render Pipeline/UberLit");
            var rs = prefab.GetComponentsInChildren<Renderer>(true);
            int swapped = 0;
            if (uber != null) {
                foreach (var r in rs) {
                    var mats = r.sharedMaterials;
                    foreach (var m in mats) {
                        if (m == null || m.shader == null) continue;
                        if (m.shader.name != "Standard") continue;
                        float metallic = 0f, smooth = 0.2f;
                        try { metallic = m.GetFloat("_Metallic"); smooth = m.GetFloat("_Glossiness"); } catch { }
                        m.shader = uber;
                        m.SetColor("_CBuffer", Color.white);
                        m.SetTexture("_PBRMap", MakePbr(metallic, 1f, 0f, smooth));
                        swapped++;
                    }
                }
            }
            var addSh = Shader.Find("Legacy Shaders/Particles/Additive");
            int swappedFx = 0;
            if (addSh != null) {
                foreach (var r in rs) {
                    var mats2 = r.sharedMaterials;
                    foreach (var m in mats2) {
                        if (m == null || m.shader == null) continue;
                        if (m.shader.name != "Sprites/Default") continue;
                        var tx = m.mainTexture;
                        m.shader = addSh;
                        if (tx != null) m.SetTexture("_MainTex", tx);
                        m.SetColor("_TintColor", new Color(0.6f, 0.6f, 0.6f, 0.6f));
                        swappedFx++;
                    }
                }
            }
            Log("FixCauldronPrefab: uber=" + (uber != null) + " renderers=" + rs.Length + " swapped=" + swapped + " fxAdditive=" + swappedFx);
            try {
                foreach (var r in rs) {
                    if (r == null || r.name != "Cauldron_Brew") continue;
                    var bm = r.sharedMaterial;
                    if (bm != null) { bm.SetFloat("_Stir", 0f); _brewMat = bm; }
                    Log("FixCauldronPrefab: brew mat=" + (bm != null ? bm.shader.name : "null"));
                }
            } catch (Exception ex) { Log("FixCauldronPrefab brew ERR " + ex.Message); }
        } catch (Exception ex) { Log("FixCauldronPrefab shader ERR " + ex.Message); }
        try {
            var bc = prefab.GetComponent<BoxCollider>();
            if (bc == null) bc = prefab.AddComponent<BoxCollider>();
            bc.center = new Vector3(0f, 0f, 0.5f);
            bc.size = new Vector3(1.25f, 1.25f, 1.05f);
            Log("FixCauldronPrefab: BoxCollider added center=" + bc.center + " size=" + bc.size);
        } catch (Exception ex) { Log("FixCauldronPrefab collider ERR " + ex.Message); }
        try {
            var hm = prefab.GetComponent<HideoutInteriorModel>();
            if (hm == null) hm = prefab.AddComponent<HideoutInteriorModel>();
            Log("FixCauldronPrefab: HideoutInteriorModel=" + (hm != null));
        } catch (Exception ex) { Log("FixCauldronPrefab model ERR " + ex.Message); }
    }

    void TryRegister()
    {
        if (ItemDatabase.items == null) return;
        var db = JsonData.Get<FurnitureDb>("furniture.json");
        if (db == null || db.furniture == null || db.furniture.Count == 0)
        {
            // 没有 furniture.json：退回老行为（硬编码炼药锅）
            var pf0 = BundleLoader.LoadGameObject("cauldron.bundle", "Cauldron");
            _cauldronPrefab = pf0;
            if (pf0 == null) { Log("prefab 'Cauldron' not found in bundle"); _registered = true; return; }
            FixCauldronPrefab(pf0);
            var it0 = Registry.RegisterHideoutClone(1400, 472, "炼药锅", "万加给的那口旧锅。把药材丢进去，添把火，架上熬。");
            if (it0 == null) { _registered = true; return; }
            Registry.SetHideoutModel(it0, pf0);
            _registered = true;
            Log("registered 1400 炼药锅 with cauldron.bundle/Cauldron (fallback, no furniture.json)");
            return;
        }
        foreach (var f in db.furniture)
        {
            GameObject prefab = null;
            if (!string.IsNullOrEmpty(f.bundle) && !string.IsNullOrEmpty(f.prefab))
            {
                prefab = BundleLoader.LoadGameObject(f.bundle, f.prefab);
                if (prefab == null) { Log("furniture " + f.id + ": prefab '" + f.prefab + "' not found in " + f.bundle); continue; }
                if (f.fix == "cauldron") FixCauldronPrefab(prefab);
                if (f.fix == "cauldron" || f.id == 1400) _cauldronPrefab = prefab;
            }
            var item = Registry.RegisterHideoutClone(f.id, f.templateId, f.title, f.description);
            if (item == null) continue;
            if (prefab != null) Registry.SetHideoutModel(item, prefab);
            Log("registered furniture " + f.id + " " + f.title + " (template " + f.templateId + ", prefab " + (prefab != null ? (f.bundle + "/" + f.prefab) : "none") + ")");
        }
        _registered = true;
    }

    // ---------- 页面（原版书本页风格：左书页 788×947 + 墨条 + 羊皮纸格 + 原版橙色进度条） ----------
    string UiPath(string name)
    {
        if (_uiDir == null)
        {
            try { _uiDir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(AlchemyPlugin).Assembly.Location), "ui"); }
            catch { _uiDir = "ui"; }
        }
        return System.IO.Path.Combine(_uiDir, name);
    }

    void BuildUI()
    {
        var canvas = HoboCore.UIFactory.NewScaledCanvas("AlchemyCanvas", 32750, 1920f, 1080f, 0f);
        _canvasGo = canvas.gameObject;
        _spWhite = HoboCore.UIFactory.SpriteFile(UiPath("white.png"));

        // 模态遮罩
        {
            var dimGo = new GameObject("dim");
            dimGo.AddComponent<RectTransform>();
            dimGo.transform.SetParent(_canvasGo.transform, false);
            _dimRt = dimGo.GetComponent<RectTransform>();
            _dimRt.anchorMin = Vector2.zero; _dimRt.anchorMax = Vector2.one; _dimRt.offsetMin = Vector2.zero; _dimRt.offsetMax = Vector2.zero;
            var di = dimGo.AddComponent<Image>();
            di.sprite = _spWhite; di.color = new Color(0f, 0f, 0f, 0.42f); di.raycastTarget = false;
        }

        // 左书页底图（原版 GUI_atlas_3_7，788×947）
        _panelRt = HoboCore.UIFactory.Rect(_canvasGo.transform, "page", 788f, 947f, 0f, 0f);
        HoboCore.UIFactory.Img(_panelRt, HoboCore.UIFactory.SpriteFile(UiPath("page_left.png")), Color.white);

        // 标题墨条（原版 GUI_atlas_6_23，646×169 → 显示 520×136；墨心对齐 (0,380)）
        var hdr = HoboCore.UIFactory.Rect(_panelRt, "hdr", 520f, 136f, 29.4f, 367f);
        HoboCore.UIFactory.Img(hdr, HoboCore.UIFactory.SpriteFile(UiPath("ink_header.png")), Color.white);
        var title = HoboCore.UIFactory.Rect(_panelRt, "title", 420f, 60f, 0f, 380f);
        HoboCore.UIFactory.Text(title, "炼药锅", 44, new Color(0.95f, 0.92f, 0.85f, 1f));

        // 小标题行
        var lbL = HoboCore.UIFactory.Rect(_panelRt, "lbL", 220f, 30f, -210f, 296f);
        HoboCore.UIFactory.Text(lbL, "药材", 24, new Color(0.28f, 0.22f, 0.16f, 1f), TextAlignmentOptions.Left);
        var lbR = HoboCore.UIFactory.Rect(_panelRt, "lbR", 220f, 30f, 210f, 296f);
        HoboCore.UIFactory.Text(lbR, "魔力 " + ManaFile.BrewManaCost.ToString("F0"), 22, new Color(0.3f, 0.25f, 0.2f, 1f), TextAlignmentOptions.Right);

        // 3 个药材格（描边 + 羊皮纸内底 + 物品图标 + 名字）
        for (int i = 0; i < 3; i++)
        {
            float x = -150f + i * 150f;
            _slotRt[i] = HoboCore.UIFactory.Rect(_panelRt, "slot" + i, 100f, 100f, x, 170f);
            var border = HoboCore.UIFactory.Rect(_slotRt[i], "border", 100f, 100f, 0f, 0f);
            HoboCore.UIFactory.Img(border, _spWhite, new Color(0.55f, 0.47f, 0.36f, 1f));
            var inner = HoboCore.UIFactory.Rect(_slotRt[i], "inner", 92f, 92f, 0f, 0f);
            _slotInner[i] = HoboCore.UIFactory.Img(inner, _spWhite, new Color(0.96f, 0.94f, 0.88f, 1f));
            var icoRt = HoboCore.UIFactory.Rect(_slotRt[i], "icon", 76f, 76f, 0f, 0f);
            _slotIcon[i] = HoboCore.UIFactory.Img(icoRt, null, Color.white);
            if (_slotIcon[i] != null) _slotIcon[i].enabled = false;
            var nt = HoboCore.UIFactory.Rect(_panelRt, "sname" + i, 150f, 28f, x, 104f);
            _slotNameTxt[i] = HoboCore.UIFactory.Text(nt, "-", 20, new Color(0.25f, 0.2f, 0.14f, 1f));
        }

        // 熬制按钮：墨条 300×78（墨心落在 (0,-10)）
        _brewRt = HoboCore.UIFactory.Rect(_panelRt, "brew", 300f, 78f, 16.9f, -17.5f);
        _brewImg = HoboCore.UIFactory.Img(_brewRt, HoboCore.UIFactory.SpriteFile(UiPath("ink_header.png")), Color.white);
        var btxtRt = HoboCore.UIFactory.Rect(_brewRt, "brewtxt", 300f, 60f, -16.9f, 7.5f);
        _brewTxt = HoboCore.UIFactory.Text(btxtRt, "熬 制", 32, new Color(0.95f, 0.92f, 0.85f, 1f));

        // 原版经验条：底 GUI_atlas_3_47 + 橙填充 GUI_atlas_3_46
        var barBg = HoboCore.UIFactory.Rect(_panelRt, "barBg", 212f, 21f, 0f, -86f);
        HoboCore.UIFactory.Img(barBg, HoboCore.UIFactory.SpriteFile(UiPath("bar_bg.png")), Color.white);
        var barFill = HoboCore.UIFactory.Rect(_panelRt, "barFill", 206f, 13f, 0f, -86f);
        _barFill = HoboCore.UIFactory.Img(barFill, HoboCore.UIFactory.SpriteFile(UiPath("bar_fill.png")), Color.white);
        if (_barFill != null) { _barFill.type = Image.Type.Filled; _barFill.fillMethod = Image.FillMethod.Horizontal; _barFill.fillAmount = 0f; }
        var barTxt = HoboCore.UIFactory.Rect(_panelRt, "barTxt", 200f, 26f, 0f, -112f);
        _barTxt = HoboCore.UIFactory.Text(barTxt, "0 / 3", 20, new Color(0.3f, 0.25f, 0.2f, 1f));

        // 结果 / 状态文字
        var res = HoboCore.UIFactory.Rect(_panelRt, "result", 680f, 44f, 0f, -158f);
        _resultTxt = HoboCore.UIFactory.Text(res, "", 24, new Color(0.25f, 0.2f, 0.14f, 1f));

        // 底部提示行
        var hint = HoboCore.UIFactory.Rect(_panelRt, "hint", 720f, 26f, 0f, -408f);
        HoboCore.UIFactory.Text(hint, "点药材格换材料 · 点熬制后按 E 搅拌 3 次", 19, new Color(0.3f, 0.25f, 0.2f, 1f));

        // 屏幕下方的搅拌提示条（墨条 + 暖白字；待搅/搅拌中显示）
        _hintRt = HoboCore.UIFactory.Rect(_canvasGo.transform, "stirhint", 420f, 110f, 0f, -430f);
        _hintBg = HoboCore.UIFactory.Img(_hintRt, HoboCore.UIFactory.SpriteFile(UiPath("ink_header.png")), Color.white);
        var ht = HoboCore.UIFactory.Rect(_hintRt, "stirhinttxt", 420f, 60f, 0f, 4f);
        _hintTxt = HoboCore.UIFactory.Text(ht, "", 26, new Color(0.95f, 0.92f, 0.85f, 1f));

        _panelRt.gameObject.SetActive(false);
        _dimRt.gameObject.SetActive(false);
        _hintRt.gameObject.SetActive(false);
        _uiBuilt = true;
    }

    void HandleClick()
    {
        Vector2 mp = Input.mousePosition;
        for (int i = 0; i < 3; i++)
            if (HoboCore.UIFactory.Hit(_slotRt[i], mp)) { _slot[i] = (_slot[i] + 1) % Math.Max(1, _db.materials.Count); RefreshUI(); return; }
        if (HoboCore.UIFactory.Hit(_brewRt, mp)) { Brew(); return; }
    }

    void RefreshUI()
    {
        for (int i = 0; i < 3; i++)
        {
            if (_db == null || _db.materials.Count == 0) { if (_slotNameTxt[i] != null) _slotNameTxt[i].text = "-"; continue; }
            var m = _db.materials[_slot[i] % _db.materials.Count];
            if (_slotNameTxt[i] != null) _slotNameTxt[i].text = m.name;
            if (_slotIcon[i] != null)
            {
                Sprite ic = null;
                try { var bi = ItemDatabase.GetItem(m.id, 1, false, true); if (bi != null) ic = bi.icon; } catch { }
                _slotIcon[i].sprite = ic; _slotIcon[i].enabled = ic != null;
            }
        }
    }
    void SetResult(string s) { if (_resultTxt != null) _resultTxt.text = s; Log(s); }
    void ShowHud(string s) { _hudMsg = s; _hudUntil = Time.time + 4.5f; }

    // ---------- 熬制 ----------
    static string Key(uint a, uint b, uint c)
    {
        var arr = new uint[] { a, b, c }; Array.Sort(arr); return arr[0] + "," + arr[1] + "," + arr[2];
    }

    bool _cmds;
    void EnsureCommands()
    {
        if (_cmds) return; _cmds = true;
        HoboCore.Dev.Register("alchemy", args =>
        {
            var p = args.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length == 0) return "usage: alchemy open|close|brew a b c|give id [n]|state";
            switch (p[0])
            {
                case "open": SetPanel(true); return "open=" + _open;
                case "close": SetPanel(false); return "open=false";
                case "pick": {
                    try {
                        if (p.Length < 4) return "need 3 ids";
                        for (int i = 0; i < 3; i++) { uint want; if (!uint.TryParse(p[i + 1], out want)) return "bad id"; int idx = -1; for (int k = 0; k < _db.materials.Count; k++) if (_db.materials[k].id == want) { idx = k; break; } if (idx < 0) return "unknown mat " + want; _slot[i] = idx; }
                        RefreshUI(); return "picked " + _slot[0] + "," + _slot[1] + "," + _slot[2];
                    } catch (Exception ex) { return "pickERR " + ex.Message; }
                }
                case "clickbrew": { try { Brew(); return "brew clicked pending=" + _pending + " open=" + _open; } catch (Exception ex) { return "clickbrewERR " + ex.GetType().Name + " " + ex.Message; } }
                case "stir": {
                    try {
                        if (!_pending) return "not pending";
                        if (_stirring) return "stirring";
                        var root = FindCauldron(); if (root == null) return "no cauldron";
                        EnsureRig(root);
                        if (_ladlePivot == null) return "no ladle rig";
                        StartStir();
                        return "stir start done=" + _stirDone + " target=" + _stirA1.ToString("F0");
                    } catch (Exception ex) { return "stirERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "swirl": {
                    try {
                        var root = FindCauldron(); if (root == null) return "no cauldron";
                        EnsureRig(root);
                        float a2 = p.Length > 1 ? float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture) : 1f;
                        _stirHold = a2; if (a2 >= 0f) _stirVisual = a2;
                        return "liquid stir=" + a2 + " mat=" + (_brewMat != null ? _brewMat.shader.name + " _Stir=" + _brewMat.GetFloat("_Stir").ToString("F2") : "null") + " brew=" + BrewDiag(root);
                    } catch (Exception ex) { return "swirlERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "lq": {
                    try {
                        var root = FindCauldron(); if (root == null) return "no cauldron";
                        EnsureRig(root);
                        if (_brewMat == null) return "no brew mat";
                        float r2 = p.Length > 1 ? float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture) : 1f;
                        float g2 = p.Length > 2 ? float.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture) : 0.2f;
                        float b2 = p.Length > 3 ? float.Parse(p[3], System.Globalization.CultureInfo.InvariantCulture) : 0.2f;
                        _brewMat.SetColor("_Color", new Color(r2, g2, b2, 1f));
                        _brewMat.SetColor("_Color2", new Color(r2, g2, b2, 1f));
                        _brewMat.SetColor("_SwirlColor", new Color(r2, g2, b2, 1f));
                        return "lq color=" + _brewMat.GetColor("_Color").ToString("F2") + " shader=" + _brewMat.shader.name;
                    } catch (Exception ex) { return "lqERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "lqz": {
                    try {
                        var root = FindCauldron(); if (root == null) return "no cauldron";
                        EnsureRig(root);
                        if (_brewTf == null) return "no brew tf";
                        if (p.Length > 1) { float z2 = float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture); _brewTf.localPosition = new Vector3(0f, 0f, z2); }
                        return "brew localPos=" + _brewTf.localPosition.ToString("F2") + " worldPos=" + _brewTf.position.ToString("F2") + " scale=" + _brewTf.lossyScale.ToString("F2") + " active=" + _brewTf.gameObject.activeInHierarchy;
                    } catch (Exception ex) { return "lqzERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "hide": {
                    try {
                        var root = FindCauldron(); if (root == null) return "no cauldron";
                        if (p.Length < 2) return "usage: hide <childname> [0|1]";
                        bool en = p.Length < 3 || p[2] != "0";
                        int hits = 0; var sb = new System.Text.StringBuilder();
                        foreach (var r in root.GetComponentsInChildren<Renderer>(true)) { if (r != null && r.name == p[1]) { r.enabled = en; hits++; sb.Append(r.name + "=" + r.enabled + " "); } }
                        return "hide " + p[1] + " hits=" + hits + " " + sb;
                    } catch (Exception ex) { return "hideERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "interacto": return "interacto=" + (_interacto != null) + " root=" + (_interactoRoot != null ? _interactoRoot.name : "null");
                case "pstate": return "open=" + _open + " pending=" + _pending + " done=" + _stirDone + " stirring=" + _stirring + " rig=" + (_ladlePivot != null) + " stir=" + _stirVisual.ToString("F2") + " aim=" + _stirAim.ToString("F2") + " angle=" + _ladleAngle.ToString("F0") + " brewMat=" + (_brewMat != null ? _brewMat.shader.name : "null") + " hud=" + (_hintTxt != null ? _hintTxt.text : "");
                case "spawn": {
                    try {
                        if (_cauldronPrefab == null) return "no prefab";
                        var pm = PlayerManager.Instance; if (pm == null) return "no pm";
                        var pos = pm.transform.position + pm.transform.forward * 1.8f;
                        var go = UnityEngine.Object.Instantiate(_cauldronPrefab, pos, _cauldronPrefab.transform.rotation);
                        if (go != null) { go.name = "CauldronSpawned"; _spawnedCauldron = go; }
                        if (go != null) { foreach (var psx3 in go.GetComponentsInChildren<ParticleSystem>(true)) { try { if (!psx3.isPlaying) psx3.Play(); } catch { } } }
                        var sb = new System.Text.StringBuilder();
                        if (go != null) for (int i = 0; i < go.transform.childCount; i++) { var ch = go.transform.GetChild(i); sb.Append(ch.name + " "); }
                        return "spawned at " + pos.x.ToString("F2") + "," + pos.y.ToString("F2") + "," + pos.z.ToString("F2") + " children=[" + sb + "]";
                    } catch (Exception ex) { return "spawnERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "gfx": {
                    try {
                        var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
                        var ub = Shader.Find("Render Pipeline/UberLit");
                        var st = Shader.Find("Standard");
                        return "rp=" + (rp != null ? rp.name : "null") + " uberLit=" + (ub != null ? ub.name : "null") + " standard=" + (st != null ? st.name : "null");
                    } catch (Exception ex) { return "gfxERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "fixps": {
                    try {
                        var g = _spawnedCauldron; if (g == null) return "no spawned";
                        var sh = Shader.Find("Legacy Shaders/Particles/Additive");
                        if (sh == null) return "no legacy additive shader";
                        int cnt2 = 0; var sb2 = new System.Text.StringBuilder();
                        foreach (var pr in g.GetComponentsInChildren<ParticleSystemRenderer>(true)) {
                            var pm = pr.sharedMaterial; if (pm == null) continue;
                            var tx = pm.mainTexture;
                            pm.shader = sh;
                            if (tx != null) pm.SetTexture("_MainTex", tx);
                            pm.SetColor("_TintColor", new Color(0.6f, 0.6f, 0.6f, 0.6f));
                            cnt2++; sb2.Append(pr.name + " ");
                        }
                        return "fixps " + cnt2 + " " + sb2;
                    } catch (Exception ex) { return "fixpsERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "playpop": {
                    try {
                        var g = _spawnedCauldron; if (g == null) return "no spawned";
                        var sb3 = new System.Text.StringBuilder();
                        foreach (var psx2 in g.GetComponentsInChildren<ParticleSystem>(true)) { psx2.Play(); sb3.Append(psx2.name + "=" + psx2.isPlaying + " "); }
                        return "played " + sb3;
                    } catch (Exception ex) { return "playpopERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "fixmat": {
                    try {
                        var g = _spawnedCauldron; if (g == null) return "no spawned";
                        var ub = Shader.Find("Render Pipeline/UberLit"); if (ub == null) return "no UberLit shader";
                        int cnt = 0; var sb = new System.Text.StringBuilder();
                        foreach (var r in g.GetComponentsInChildren<Renderer>(true)) { foreach (var m in r.materials) { if (m != null && m.shader != null && m.shader.name == "Standard") { m.shader = ub; cnt++; } } }
                        return "swapped " + cnt + " materials";
                    } catch (Exception ex) { return "fixmatERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "cstate": {
                    try {
                        var g = _spawnedCauldron; if (g == null) return "no spawned cauldron";
                        var sb = new System.Text.StringBuilder();
                        sb.Append("pos=" + g.transform.position.ToString("F2") + " scale=" + g.transform.lossyScale.ToString("F2") + " rot=" + g.transform.eulerAngles.ToString("F0") + " active=" + g.activeInHierarchy);
                        var rs = g.GetComponentsInChildren<Renderer>(true);
                        sb.Append(" renderers=" + rs.Length);
                        for (int i = 0; i < rs.Length && i < 20; i++) { var r = rs[i]; sb.Append(" | " + r.name + " b=" + r.bounds.size.ToString("F2") + (r.enabled ? " on" : " off") + (r.isVisible ? " vis" : " inv") + " " + (r.sharedMaterial != null ? r.sharedMaterial.shader.name : "noshader")); }
                        var pss = g.GetComponentsInChildren<ParticleSystem>(true);
                        sb.Append(" PS=" + pss.Length);
                        for (int i = 0; i < pss.Length; i++) { var psx = pss[i]; var psr = psx.GetComponent<ParticleSystemRenderer>(); sb.Append(" [" + psx.name + " playing=" + psx.isPlaying + " cnt=" + psx.particleCount + (psr != null ? " rvis=" + psr.isVisible + " mat=" + (psr.sharedMaterial != null ? psr.sharedMaterial.shader.name : "none") : "") + "]"); }
                        return sb.ToString();
                    } catch (Exception ex) { return "cstateERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "despawn": { try { if (_spawnedCauldron != null) UnityEngine.Object.Destroy(_spawnedCauldron); _spawnedCauldron = null; return "despawned"; } catch (Exception ex) { return "despawnERR " + ex.Message; } }
                case "flash": { try { Character.Instance.UseFlashlight(); return "flashed"; } catch (Exception ex) { return "flashERR " + ex.GetType().Name + " " + ex.Message; } }
                case "time": {
                    try {
                        var gt = GameTime.Instance; if (gt == null) return "no GameTime";
                        if (p.Length >= 2) { int h; if (int.TryParse(p[1], out h)) { int day = gt.Minutes / 1440; gt.SetTime(day * 1440 + h * 60); } }
                        return "minutes=" + gt.Minutes + " hour=" + ((gt.Minutes % 1440) / 60);
                    } catch (Exception ex) { return "timeERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "brew": if (p.Length < 4) return "need a b c"; uint x, y, z; if (!uint.TryParse(p[1], out x) || !uint.TryParse(p[2], out y) || !uint.TryParse(p[3], out z)) return "bad ids"; BrewIds(x, y, z); return _resultTxt != null ? _resultTxt.text : "?";
                case "give": if (p.Length < 2) return "need id"; uint gid; int n = 1; if (!uint.TryParse(p[1], out gid)) return "bad id"; if (p.Length >= 3) int.TryParse(p[2], out n);
                    for (int i = 0; i < Math.Max(1, n); i++) { var gi = ItemDatabase.GetItem(gid, 1, false, true); Character.Instance.AddItemToInventory(gi, true); } return "gave " + gid + " x" + n;
                case "hooks": return HoboCore.HookRegistry.Status();
                case "learn": { if (p.Length < 2) return "need id|all"; if (p[1] == "all") { foreach (var r in _db.recipes) _known.Add(r.result); SaveKnown(); return "learned all known=" + _known.Count; } uint lid; if (!uint.TryParse(p[1], out lid)) return "bad id"; _known.Add(lid); SaveKnown(); return "learned " + lid + " known=" + _known.Count; }
                case "drink": { uint did; if (p.Length >= 2 && uint.TryParse(p[1], out did)) { Character.Instance.ConsumeItem(did); return "drank " + did + " fx=" + PotionEffects.Status(); } return "need id"; }
                case "teacher": {
                    if (p.Length >= 3 && p[1] == "trace") { int a; if (!int.TryParse(p[2], out a)) return "bad arch"; TeacherNpc.NoteTrace(a); return "traces=" + TeacherNpc.TraceCount(); }
                    if (p.Length >= 3 && p[1] == "trust") { int t; if (!int.TryParse(p[2], out t)) return "bad n"; TeacherNpc.AddTrust(t - TeacherNpc.Trust()); return "trust=" + TeacherNpc.Trust(); }
                    if (p.Length >= 3 && p[1] == "pat") { int v; if (!int.TryParse(p[2], out v)) return "bad n"; TeacherNpc.DevSetPatience(v); return "pat=" + TeacherNpc.PatienceCur() + "/" + TeacherNpc.PatienceMax(); }
                    if (p.Length >= 3 && p[1] == "stage") { int v; if (!int.TryParse(p[2], out v)) return "bad n"; TeacherNpc.DevSetStage(v); return "stage=" + TeacherNpc.Stage(); }
                    return "cash=" + (Character.Instance != null ? Character.Instance.cash : -1) + " stage=" + TeacherNpc.Stage() + " trust=" + TeacherNpc.Trust() + " taught=" + TeacherNpc.TaughtCount() + " pat=" + TeacherNpc.PatienceCur() + "/" + TeacherNpc.PatienceMax() + " traces=" + TeacherNpc.TraceCount() + " errand=" + TeacherNpc.ErrandId() + " drank=" + TeacherNpc.ErrandDrank();
                }
                case "state": return "reg=" + _registered + " db=" + (_db != null) + " mats=" + (_db != null ? _db.materials.Count : 0) + " recipes=" + (_db != null ? _db.recipes.Count : 0) + " known=" + _known.Count + " mana=" + ManaFile.Read().ToString("F1") + " fx=" + PotionEffects.Status();
                case "use": { uint uid; if (p.Length >= 2 && uint.TryParse(p[1], out uid)) { PotionEffects.OnConsumed(uid); return "use " + uid + " fx=" + PotionEffects.Status(); } return "need id"; }
                case "fx": return PotionEffects.Status();
                case "npcs": {
                    try {
                        var all = UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.MonoBehaviour>());
                        var dict = new Dictionary<string, int>();
                        for (int i = 0; i < all.Length; i++) {
                            var mb = all[i]; if (mb == null) continue;
                            Game.ITalkable tk = null; try { tk = mb.TryCast<Game.ITalkable>(); } catch { }
                            if (tk == null) continue;
                            string nm = "?"; try { nm = tk.Archetype().ToString(); } catch { }
                            dict[nm] = dict.ContainsKey(nm) ? dict[nm] + 1 : 1;
                        }
                        var sb = new System.Text.StringBuilder();
                        foreach (var kv in dict) sb.Append(kv.Key + "x" + kv.Value + " ");
                        return "types=" + dict.Count + " " + sb.ToString();
                    } catch (Exception ex) { return "npcsERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "pg": {
                    try {
                        if (p.Length >= 3 && p[1] == "slapky") { int v; if (!int.TryParse(p[2], out v)) return "bad n"; var ch = Character.Instance; ch.SetGlobalNum("UB_PG_SlapkyDone", v, true); if (ch.GetGlobalNum("UB_PG_SlapkyDone") != v) { var d = ch.GlobalNums; if (d != null) { if (d.ContainsKey("UB_PG_SlapkyDone")) d["UB_PG_SlapkyDone"] = v; else d.Add("UB_PG_SlapkyDone", v); } } }
                        return "slapkyDone=" + KrakenAfter.SlapkyDone() + " | " + KrakenAfter.State();
                    } catch (Exception ex) { return "pgERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "kk": {
                    try {
                        if (p.Length < 2) return KrakenAfter.State();
                        switch (p[1]) {
                            case "start": { int off = p.Length >= 3 ? int.Parse(p[2]) : 1; KrakenAfter.ForceStart(off); return "kk start off=" + off + " | " + KrakenAfter.State(); }
                            case "stop": KrakenAfter.StopBounty(); return "kk stop | " + KrakenAfter.State();
                            case "arrest": KrakenAfter.Arrest(); return "kk arrest called | " + KrakenAfter.State();
                            case "thug": KrakenAfter.ThugBeat(); return "kk thug called | " + KrakenAfter.State();
                            case "share": KrakenAfter.ForceShare(); return "kk share on | " + KrakenAfter.State();
                            case "mk": return KrakenAfter.MoiserState();
                            case "mkopen": KrakenAfter.ForceMoiserOpen(); return "mk open | " + KrakenAfter.MoiserState();
                            default: return KrakenAfter.State();
                        }
                    } catch (Exception ex) { return "kkERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "bins": {
                    try {
                        var bins = PotionEffects.AllBins();
                        var sb = new System.Text.StringBuilder();
                        for (int i = 0; i < bins.Count && i < 8; i++) { var b = bins[i]; sb.Append(i + ":sh=" + (b.shrapnels != null ? b.shrapnels.Count : -1) + ",g=" + (b.garbages != null ? b.garbages.Count : -1) + ",gen=" + b.garbagesGenerated + " "); }
                        return "bins=" + bins.Count + " " + sb.ToString();
                    } catch (Exception ex) { return "binsERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "genbin": {
                    try {
                        int idx; if (p.Length < 2 || !int.TryParse(p[1], out idx)) return "need idx";
                        var bins = PotionEffects.AllBins();
                        if (idx < 0 || idx >= bins.Count) return "bad idx n=" + bins.Count;
                        var b = bins[idx];
                        uint seed = p.Length >= 3 ? uint.Parse(p[2]) : 12345u;
                        b.Generate(seed);
                        return "genbin " + idx + " sh=" + (b.shrapnels != null ? b.shrapnels.Count : -1) + " g=" + (b.garbages != null ? b.garbages.Count : -1) + " cg=" + b.COUNTGARBAGES + " cs=" + b.COUNTSHRAPNELS;
                    } catch (Exception ex) { return "genbinERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "pat": {
                    try {
                        int dv; if (p.Length < 2 || !int.TryParse(p[1], out dv)) return "need delta";
                        var cv = UI.GUIManager.Instance.GUIConversation;
                        var ac = cv != null ? cv.activeConversation : null;
                        if (ac == null) return "no active conversation";
                        int before = ac.myNPC.GetPatiencePoints();
                        ac.ChangePatiencePoints(dv);
                        return "pat before=" + before + " after=" + ac.myNPC.GetPatiencePoints();
                    } catch (Exception ex) { return "patERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "failsteal": {
                    try {
                        var cv = UI.GUIManager.Instance.GUIConversation;
                        var op = cv.opportunityManager;
                        op.scrollItemTable.MoveNextFromStealing(true);
                        return "failsteal called";
                    } catch (Exception ex) { return "failstealERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "choose": {
                    try {
                        var cv = UI.GUIManager.Instance.GUIConversation;
                        var op = cv.opportunityManager;
                        var tb = op.scrollItemTable;
                        tb.OnChooseElement();
                        return "choose ok sel=" + tb.selectedSlotIndex + " slots=" + tb.slots.Count + " stealSlider=" + (tb.stealSlider != null ? tb.stealSlider.gameObject.activeInHierarchy.ToString() : "null");
                    } catch (Exception ex) { return "chooseERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "showopp": {
                    try {
                        int gt; if (p.Length < 2 || !int.TryParse(p[1], out gt)) return "need gametype";
                        var cv = UI.GUIManager.Instance.GUIConversation;
                        var op = cv.opportunityManager;
                        op.ShowOpportunity((UI.MiniGameContent.GameType)gt);
                        return "showopp " + gt + " -> type=" + (int)op.currentType + " items=" + (op.possibleItems != null ? op.possibleItems.Count : -1) + " active=" + op.gameObject.activeInHierarchy;
                    } catch (Exception ex) { return "showoppERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "opp": {
                    try {
                        var cv = UI.GUIManager.Instance.GUIConversation;
                        var op = cv != null ? cv.opportunityManager : null;
                        if (op == null) return "no opp";
                        var tb = op.scrollItemTable;
                        return "oppActive=" + op.gameObject.activeInHierarchy + " items=" + (op.possibleItems != null ? op.possibleItems.Count : -1)
                            + " type=" + (int)op.currentType + " tb=" + (tb != null ? tb.gameObject.activeInHierarchy.ToString() : "null")
                            + " stealGame=" + (tb != null ? tb.isStealGame.ToString() : "?") + " text=" + (tb != null && tb.tmp_GameText != null ? tb.tmp_GameText.text : "")
                            + (tb != null && tb.stealSlider != null ? " sv=" + tb.stealSlider.actualValueRS.ToString("F2") + " sm=" + tb.stealSlider.maxCountSeconds.ToString("F2") + " sa=" + tb.stealSlider.gameObject.activeInHierarchy : "");
                    } catch (Exception ex) { return "oppERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "pix": {
                    try {
                        var cv = UI.GUIManager.Instance.GUIConversation;
                        var op = cv != null ? cv.opportunityManager : null;
                        if (op == null) return "no opp";
                        op.ChooseItem();
                        return "choose ok items=" + (op.possibleItems != null ? op.possibleItems.Count : -1);
                    } catch (Exception ex) { return "pixERR " + ex.GetType().Name + " " + ex.Message; }
                }
                case "mg": {
                    try {
                        var mg = UI.MiniGameContent.LastActiveMinigame;
                        if (mg == null) return "mg=null";
                        return "mg type=" + (int)mg.gameType + " slider=" + (mg.mySlider != null ? mg.mySlider.value.ToString("F2") : "null") + " push=" + mg.isPushToTheEnd;
                    } catch (Exception ex) { return "mgERR " + ex.Message; }
                }
                case "closetalk": { try { UI.GUIManager.Instance.CloseGUIConversation(); return "closed"; } catch (Exception ex) { return "closeERR " + ex.Message; } }
                case "talkarch": {
                    try {
                        if (p.Length < 2) return "need archetype";
                        var all = UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.MonoBehaviour>());
                        for (int i = 0; i < all.Length; i++) {
                            var mb = all[i]; if (mb == null) continue;
                            Game.ITalkable tk = null; try { tk = mb.TryCast<Game.ITalkable>(); } catch { }
                            if (tk == null) continue;
                            string nm = "?"; try { nm = tk.Archetype().ToString(); } catch { }
                            if (nm == p[1]) { UI.GUIManager.Instance.CreateGUIConversation(tk, false, false, false); return "talk " + nm; }
                        }
                        return "no talkable " + p[1];
                    } catch (Exception ex) { return "talkERR " + ex.GetType().Name + " " + ex.Message; }
                }

                case "talk": {
                    try {
                        int idx2; if (p.Length < 2 || !int.TryParse(p[1], out idx2)) return "need idx";
                        var all = UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.MonoBehaviour>());
                        int hits = 0; Game.ITalkable pick = null;
                        for (int i = 0; i < all.Length; i++) {
                            var mb = all[i]; if (mb == null) continue;
                            Game.ITalkable tk = null; try { tk = mb.TryCast<Game.ITalkable>(); } catch { }
                            if (tk == null) continue;
                            if (hits == idx2) { pick = tk; break; }
                            hits++;
                        }
                        if (pick == null) return "no talkable at " + idx2;
                        var arch = pick.Archetype();
                        UI.GUIManager.Instance.CreateGUIConversation(pick, false, false, true);
                        return "talk " + arch;
                    } catch (Exception ex) { return "talkERR " + ex.GetType().Name + " " + ex.Message + " @ " + ex.StackTrace; }
                }
                case "scansteal": {
                    if (p.Length < 2) return "need archetype";
                    Game.NPCAttributes.Archetype arch;
                    if (!Enum.TryParse<Game.NPCAttributes.Archetype>(p[1], out arch)) return "bad archetype";
                    var map = Game.ConversationManager.GetConversationFromFile(arch);
                    if (map == null) return "no tree";
                    int cnt = map.opts != null ? map.opts.Count : 0, hits = 0; string first = "";
                    for (int i = 0; i < cnt; i++) { var o = map.opts[i]; if (o == null) continue; int gt = (int)o.gameType; if (gt == 9 || gt == 15) { hits++; first += "[gt=" + gt + " ntype=" + (int)o.nType + " idx=" + o.index + "]"; } }
                    return "arch=" + arch + " opts=" + cnt + " steal=" + hits + " " + first;
                }
            }
            return "unknown sub: " + p[0];
        });
    }

    // ---------- 页面开关 / 找锅 ----------
    void SetPanel(bool on)
    {
        _open = on;
        if (_panelRt != null) _panelRt.gameObject.SetActive(on);
        if (_dimRt != null) _dimRt.gameObject.SetActive(on);
        if (on)
        {
            RefreshUI();
            if (_resultTxt != null) _resultTxt.text = _pending ? ("正在熬：按 E 搅拌 (" + _stirDone + "/" + StirNeed + ")") : "";
            Log("panel open");
        }
    }

    // 原版交互对象：靠近锅出现世界里的 E 图标 + 屏幕下方「[E] 使用」，按下回调开/关页面
    void UpdateInteracto()
    {
        if (Time.time >= _nextInteracto)
        {
            _nextInteracto = Time.time + 0.5f;
            Transform root = FindCauldron();
            if (root != _interactoRoot)
            {
                if (_interacto != null) { HoboCore.UIFactory.RemoveInteracto(_interacto); _interacto = null; }
                _interactoRoot = root;
                _helpUse = null; _helpStir = null;
                if (root != null)
                {
                    var pos = root.position + Vector3.up * 1.45f;
                    _interacto = HoboCore.UIFactory.AddInteracto(pos, 157u, OnInteractPressed);
                    Log("interacto " + (_interacto != null ? "registered" : "failed") + " at " + pos.ToString("F2"));
                    BuildHelpStrings();
                }
            }
        }
        ApplyInteractoHelp();
    }

    // 按 E：平时开/关页面；点了熬制（pending）之后每按一次搅一次，动画播完才计数
    void OnInteractPressed()
    {
        if (_handledE == Time.frameCount) return;
        if (!Input.GetKeyDown(KeyCode.E)) return;   // 只认 E 键：鼠标点页面也会触发游戏的 Interact
        _handledE = Time.frameCount;
        if (_pending)
        {
            if (_stirring) return;                  // 搅拌动画没播完，连按无效
            var root = FindCauldron();
            if (root == null) return;
            EnsureRig(root);
            if (_ladlePivot != null) StartStir();
            return;
        }
        SetPanel(!_open);
    }

    // 原版交互提示（"[E] 使用"）把动词换成「搅拌」——原版字符串表没有搅拌的 key
    void BuildHelpStrings()
    {
        try
        {
            if (_interacto == null) return;
            string s = _interacto.interactoHelpString;
            if (string.IsNullOrEmpty(s)) { _interacto.LanguageChanged(); s = _interacto.interactoHelpString; }
            if (string.IsNullOrEmpty(s)) return;
            string useWord = null;
            try { useWord = Core.Strings.StringsManager.Get(157u); } catch { }
            string stir = s;
            if (!string.IsNullOrEmpty(useWord) && s.Contains(useWord)) stir = s.Replace(useWord, "搅拌");
            else stir = s.TrimEnd() + " 搅拌";
            _helpUse = s; _helpStir = stir;
            Log("help: use=[" + s + "] stir=[" + stir + "]");
        }
        catch (Exception ex) { Log("BuildHelpStrings ERR " + ex.Message); }
    }

    // 状态切换后让原版提示条重读文字（InteractoHelp 只在 actualInteracto 变化时才 Set）
    void ApplyInteractoHelp()
    {
        if (_interacto == null) return;
        try
        {
            if (_helpUse == null || _helpStir == null) BuildHelpStrings();
            if (_helpUse == null) return;
            string want = _pending ? _helpStir : _helpUse;
            if (_interacto.interactoHelpString != want)
            {
                _interacto.interactoHelpString = want;
                var gm = UI.InteractoGlobalManager.Instance;
                if (gm != null && gm.interactoHelp != null && gm.actualInteracto != null) gm.interactoHelp.Set(gm.actualInteracto);
            }
        }
        catch { }
    }

    Transform FindCauldron()
    {
        try
        {
            if (_spawnedCauldron != null) return _spawnedCauldron.transform;
            if (Time.time < _nextFind) return _cauldronCache != null ? _cauldronCache : null;
            _nextFind = Time.time + 1f;
            var b = GameObject.Find("Cauldron_Brew");
            _cauldronCache = b != null ? b.transform.root : null;
            return _cauldronCache;
        }
        catch { return null; }
    }

    bool NearPlayer(Transform root, float maxDist = 3.2f)
    {
        try
        {
            var pm = PlayerManager.Instance;
            if (pm == null || root == null) return false;
            Vector3 c = root.position + Vector3.up * 0.4f;
            return Vector3.Distance(pm.transform.position, c) <= maxDist;
        }
        catch { return false; }
    }

    // ---------- 搅拌：木勺绕锅心公转 + 药汤（液面 shader） ----------
    void EnsureRig(Transform root)
    {
        if (root == null) { _rigRoot = null; _ladlePivot = null; return; }
        if (_rigRoot == root && _ladlePivot != null) return;
        _rigRoot = root; _ladlePivot = null; _ladleTf = null;
        try
        {
            Transform ladle = null, brewTf = null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == null) continue;
                if (ladle == null && t.name == "Cauldron_Ladle") ladle = t;
                else if (brewTf == null && t.name == "Cauldron_Brew") brewTf = t;
            }
            if (ladle != null)
            {
                var pivGo = new GameObject("CauldronStirPivot");
                var piv = pivGo.transform;
                piv.SetParent(root, false);
                piv.localPosition = new Vector3(0f, 0f, 0.705f);
                piv.localRotation = Quaternion.identity;
                piv.localScale = Vector3.one;
                ladle.SetParent(piv, true);
                var lp = ladle.localPosition;
                ladle.localPosition = new Vector3(lp.x - 0.115f, lp.y + 0.032f, lp.z);
                _ladlePivot = piv; _ladleTf = ladle;
                Log("rig: ladle " + lp.ToString("F3") + " -> " + ladle.localPosition.ToString("F3"));
            }
            if (brewTf != null)
            {
                _brewTf = brewTf;
                var br = brewTf.GetComponent<Renderer>();
                _brewMat = br != null ? br.sharedMaterial : null;
                int vc = -1;
                try { var mf = brewTf.GetComponent<MeshFilter>(); if (mf != null && mf.sharedMesh != null) vc = mf.sharedMesh.vertexCount; } catch { }
                if (_brewMat != null) { _brewMat.SetFloat("_Stir", 0f); Log("rig: liquid mat=" + _brewMat.shader.name + " verts=" + vc); }
            }
        }
        catch (Exception ex) { Log("EnsureRig ERR " + ex.GetType().Name + " " + ex.Message); }
    }

    string BrewDiag(Transform root)
    {
        try {
            foreach (var rr in root.GetComponentsInChildren<Renderer>(true)) if (rr != null && rr.name == "Cauldron_Brew") return rr.bounds.center.ToString("F3") + "/" + rr.bounds.size.ToString("F2") + " en=" + rr.enabled;
            return "none";
        } catch (Exception ex) { return "ERR " + ex.Message; }
    }

    void StartStir()
    {
        _stirring = true; _stirT = 0f; _stirDur = 1.05f;
        _stirA0 = _ladleAngle; _stirA1 = _ladleAngle + 360f * 1.25f;
        Log("stir start #" + (_stirDone + 1) + " -> " + _stirA1.ToString("F0"));
    }

    void UpdateStir()
    {
        float dt = Time.deltaTime;

        if (_stirring)
        {
            _stirT += dt;
            float u = Mathf.Clamp01(_stirT / _stirDur);
            float e = 0.5f - 0.5f * Mathf.Cos(u * Mathf.PI);
            _ladleAngle = Mathf.Lerp(_stirA0, _stirA1, e);
            if (_ladlePivot != null) _ladlePivot.localRotation = Quaternion.Euler(0f, 0f, _ladleAngle);
            if (u >= 1f)
            {
                _stirring = false;
                _stirDone++;
                if (_stirDone >= StirNeed) FinishStir();
                else
                {
                    _stirAim = 0.12f + 0.10f * _stirDone;
                }
            }
        }

        // 液面 shader：_Stir 控制漩涡/中心下凹的强度
        if (_brewMat != null)
        {
            float target = _stirHold >= 0f ? _stirHold : (_pending ? Mathf.Max(_stirAim, (_stirring ? 0.55f + 0.15f * _stirDone : 0f)) : 0f);
            _stirVisual += (target - _stirVisual) * Mathf.Min(1f, dt * 5f);
            if (Mathf.Abs(target - _stirVisual) < 0.002f) _stirVisual = target;
            try { _brewMat.SetFloat("_Stir", Mathf.Clamp01(_stirVisual)); } catch { }
        }

        if (_barFill != null) _barFill.fillAmount = Mathf.Clamp01(_stirDone / (float)StirNeed);
        if (_barTxt != null) { string bt = _stirDone + " / " + StirNeed; if (_barTxt.text != bt) _barTxt.text = bt; }

        if (_hintRt != null)
        {
            string t = (!_open && !_pending && Time.time < _hudUntil) ? _hudMsg : "";
            bool show = !string.IsNullOrEmpty(t);
            if (_hintRt.gameObject.activeSelf != show) _hintRt.gameObject.SetActive(show);
            if (show && _hintTxt.text != t) _hintTxt.text = t;
        }
    }

    void FinishStir()
    {
        _pending = false; _stirring = false;
        uint a = _pa, b = _pb, c = _pc; _pa = 0; _pb = 0; _pc = 0;
        _stirDone = 0;
        _stirAim = 0f;
        Log("stir done -> brew " + a + "," + b + "," + c);
        BrewIds(a, b, c);
    }

    void Brew()
    {
        if (_db == null || _db.materials.Count == 0) { SetResult("没有配方数据"); return; }
        uint a = _db.materials[_slot[0] % _db.materials.Count].id;
        uint b = _db.materials[_slot[1] % _db.materials.Count].id;
        uint c = _db.materials[_slot[2] % _db.materials.Count].id;
        // 先查魔力 / 材料（真正扣除留到搅拌完）
        if (ManaFile.Read() + 0.01f < ManaFile.BrewManaCost) { SetResult("魔力不足：需要 " + ManaFile.BrewManaCost + "，现在 " + ManaFile.Read().ToString("F0")); return; }
        var need = new Dictionary<uint, int>();
        foreach (var id in new[] { a, b, c }) { if (!need.ContainsKey(id)) need[id] = 0; need[id]++; }
        foreach (var kv in need)
        {
            int have = 0;
            try { have = Character.Instance.GetCountOfItemFromInventory(kv.Key); } catch (Exception e) { SetResult("查背包失败: " + e.Message); return; }
            if (have < kv.Value) { SetResult("材料不足：还差 " + (kv.Value - have) + " 份"); return; }
        }
        _pa = a; _pb = b; _pc = c;
        _pending = true; _stirDone = 0; _stirring = false;
        _stirAim = 0.12f;
        { var rr = FindCauldron(); if (rr != null) EnsureRig(rr); }
        SetPanel(false);
        Log("pending: " + a + "," + b + "," + c);
    }

    void BrewIds(uint a, uint b, uint c)
    {
        // 需要的材料数量
        var need = new Dictionary<uint, int>();
        foreach (var id in new[] { a, b, c }) { if (!need.ContainsKey(id)) need[id] = 0; need[id]++; }
        foreach (var kv in need)
        {
            int have = 0;
            try { have = Character.Instance.GetCountOfItemFromInventory(kv.Key); } catch (Exception e) { SetResult("查背包失败: " + e.Message); return; }
            if (have < kv.Value) { SetResult("材料不够: #" + kv.Key + " 需要 " + kv.Value + "，有 " + have); return; }
        }
        // 炼药消耗魔力（读/写 HoboSpellbook 的 spells_state.txt）
        if (!ManaFile.TrySpend(ManaFile.BrewManaCost)) { SetResult("魔力不足：需要 " + ManaFile.BrewManaCost + "，当前 " + ManaFile.Read().ToString("F0")); return; }
        // 扣材料
        foreach (var kv in need)
            for (int i = 0; i < kv.Value; i++)
            {
                try { bool del; Character.Instance.RemoveItem(kv.Key, 1, true, out del); }
                catch (Exception e) { SetResult("扣材料失败: " + e.Message); return; }
            }
        // 找配方
        uint res = _db.fail;
        string k = Key(a, b, c);
        foreach (var r in _db.recipes)
            if (Key(r.a, r.b, r.c) == k) { res = r.result; break; }
        // 给产物
        try
        {
            var bi = ItemDatabase.GetItem(res, 1, false, true);
            Character.Instance.AddItemToInventory(bi, true);
            try { HoboCore.UIFactory.NotifyItem(bi); } catch (Exception e) { Log("notify ERR " + e.Message); }
            bool ok = res != _db.fail;
            if (ok) { _known.Add(res); SaveKnown(); SetResult("熬好了。"); }
            else SetResult("熬出一锅不明药水……");
        }
        catch (Exception e) { SetResult("产出失败: " + e.Message); }
        RefreshUI();
    }

    // 跨存档：药水配方知识存 per-save 文件 alchemy_known_<worldGUID>.json（和法术书同一个 GUID 键）。
    float _nextKnownSync; string _knownKey = "";
    static string SaveKeyAl() { return HoboCore.SaveScope.WorldKey(); }
    void SaveKnown() { try { StateFile.Save("alchemy_known_" + SaveKeyAl() + ".json", _known.ToList()); } catch { } }
    void LoadKnown()
    {
        try
        {
            string key = SaveKeyAl(); _knownKey = key;
            var l = StateFile.Load<System.Collections.Generic.List<uint>>("alchemy_known_" + key + ".json");
            _known.Clear(); if (l != null) foreach (var x in l) _known.Add(x);
            if (_known.Count == 0)
            {
                var legacy = StateFile.Load<System.Collections.Generic.List<uint>>("alchemy_known.json");
                if (legacy != null && legacy.Count > 0) { foreach (var x in legacy) _known.Add(x); SaveKnown(); StateFile.Save("alchemy_known.json", new List<uint>()); Log("migrated legacy alchemy_known.json -> " + key); }
            }
        }
        catch (Exception e) { Log("LoadKnown err: " + e.Message); }
    }
    void SyncKnown() { try { string k = SaveKeyAl(); if (k != _knownKey) { _knownKey = k; LoadKnown(); } } catch { } }

}
