using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HoboCore;

/// <summary>UGUI/TMP 公共组件库：面板（Image 底）、文本（TextMeshProUGUI，必须放子物体）、点击命中检测。
/// 字体用游戏 HUD 的 TMP 字体资源（HUDManager.Instance.hudMainManager.cashText.font）。</summary>
public static class UIFactory
{
    static TMP_FontAsset _font; static Material _fontMat; static bool _fontTried;

    public static void EnsureFont()
    {
        if (_fontTried) return; _fontTried = true;
        try
        {
            var hud = UI.HUDManager.Instance; var hm = hud != null ? hud.hudMainManager : null;
            if (hm != null && hm.cashText != null) { _font = hm.cashText.font; _fontMat = hm.cashText.fontSharedMaterial; }
        }
        catch (Exception e) { Core.Init(); Core.Log.LogWarning("[UIFactory] font: " + e.Message); }
    }

    public static Canvas NewCanvas(string name, int order = 32750)
    {
        Core.Init();
        var go = new GameObject(name);
        var cv = go.AddComponent<Canvas>(); cv.renderMode = RenderMode.ScreenSpaceOverlay; cv.sortingOrder = order;
        go.AddComponent<CanvasScaler>(); go.AddComponent<GraphicRaycaster>();
        return cv;
    }

    public static RectTransform Rect(Transform parent, string name, float w, float h, float x, float y)
    {
        var go = new GameObject(name);
        go.AddComponent<RectTransform>();
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f); rt.anchorMax = new Vector2(0.5f, 0.5f); rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(w, h); rt.anchoredPosition = new Vector2(x, y);
        return rt;
    }

    public static Image Bg(RectTransform rt, Color c)
    {
        if (rt == null) return null;
        var img = rt.gameObject.AddComponent<Image>();
        if (img != null) { img.color = c; img.raycastTarget = false; }
        return img;
    }

    /// <summary>文本放到子物体（同一 GameObject 上已有 Image 时 AddComponent&lt;TextMeshProUGUI&gt;() 会返回 null）。</summary>
    public static TextMeshProUGUI Text(RectTransform parent, string s, int size, Color col, TextAlignmentOptions align = TextAlignmentOptions.Center)
    {
        EnsureFont();
        var go = new GameObject("txt");
        go.transform.SetParent(parent, false);
        var crt = go.AddComponent<RectTransform>();
        crt.anchorMin = Vector2.zero; crt.anchorMax = Vector2.one; crt.offsetMin = Vector2.zero; crt.offsetMax = Vector2.zero;
        var t = go.AddComponent<TextMeshProUGUI>();
        if (t == null) return null;
        t.fontSize = size; t.color = col; t.alignment = align; t.text = s; t.raycastTarget = false;
        if (_font != null) t.font = _font;
        if (_fontMat != null) t.fontSharedMaterial = _fontMat;
        return t;
    }

    public static bool Hit(RectTransform rt, Vector2 screenPos) => rt != null && RectTransformUtility.RectangleContainsScreenPoint(rt, screenPos, null);

    // ---------- 原版风格 UI 套件（v2.22）：PNG 精灵 / 缩放画布 / 图片底 / 原版通知 / 原版交互对象 ----------
    static readonly Dictionary<string, Sprite> _spriteCache = new Dictionary<string, Sprite>();

    /// <summary>从磁盘 PNG 读一张精灵（按路径缓存）。</summary>
    public static Sprite SpriteFile(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        Sprite sp;
        if (_spriteCache.TryGetValue(path, out sp)) return sp;
        try
        {
            if (!File.Exists(path)) { Core.Log.LogWarning("[UIFactory] no sprite file " + path); return null; }
            var bytes = File.ReadAllBytes(path);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.LoadImage(bytes);
            tex.wrapMode = TextureWrapMode.Clamp;
            sp = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            _spriteCache[path] = sp;
        }
        catch (Exception e) { Core.Log.LogWarning("[UIFactory] sprite " + path + ": " + e.Message); }
        return sp;
    }

    /// <summary>新建按参考分辨率等比缩放的 Canvas（默认 1920×1080、按宽匹配，与游戏书本页同缩放）。</summary>
    public static Canvas NewScaledCanvas(string name, int order, float refW = 1920f, float refH = 1080f, float match = 0f)
    {
        var cv = NewCanvas(name, order);
        var sc = cv.GetComponent<CanvasScaler>();
        if (sc != null)
        {
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            sc.referenceResolution = new Vector2(refW, refH);
            sc.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            sc.matchWidthOrHeight = match;
        }
        return cv;
    }

    /// <summary>给 RectTransform 挂一张 Image（精灵 + 颜色）。</summary>
    public static Image Img(RectTransform rt, Sprite sp, Color c)
    {
        if (rt == null) return null;
        var img = rt.gameObject.AddComponent<Image>();
        if (img != null) { img.sprite = sp; img.color = c; img.raycastTarget = false; }
        return img;
    }

    /// <summary>原版入包小通知：物品图标 + 「名字 +N」绿字（NotificationManager.RecieveItem）。</summary>
    public static void NotifyItem(Game.BaseItem item)
    {
        try
        {
            if (item == null) return;
            var hm = UI.HUDManager.Instance;
            var nm = hm != null ? hm.NotifManager : null;
            if (nm == null) nm = UnityEngine.Object.FindObjectOfType<UI.NotificationManager>();
            if (nm != null) nm.RecieveItem(item);
            else Core.Log.LogWarning("[UIFactory] NotifyItem: no NotificationManager");
        }
        catch (Exception e) { Core.Log.LogWarning("[UIFactory] NotifyItem: " + e.Message); }
    }

    /// <summary>注册一个原版交互对象（世界 E 图标 + 屏幕下方「[E] 使用」提示），按下时回调 onPress。helpKey 157 = GUIInteractoHelp_Use。</summary>
    public static Game.GenericInteracto AddInteracto(Vector3 pos, uint helpKey, Action onPress)
    {
        try
        {
            Il2CppSystem.Action act = onPress;
            var gi = new Game.GenericInteracto(pos, act, helpKey, Game.BaseInteracto.CategoryInteracto.Generic, Game.BaseInteracto.TypeInteracto.Generic);
            UI.InteractoGlobalManager.AddGenericInteracto(gi);
            return gi;
        }
        catch (Exception e) { Core.Log.LogWarning("[UIFactory] AddInteracto: " + e.Message); return null; }
    }

    public static void RemoveInteracto(Game.GenericInteracto gi)
    {
        try { if (gi != null) UI.InteractoGlobalManager.RemoveGenericInteracto(gi); }
        catch (Exception e) { Core.Log.LogWarning("[UIFactory] RemoveInteracto: " + e.Message); }
    }

    // ---------- P2 §9：通用组件（Panel / Button / Slot / 锚点矩形）—— 2026-12-30 ----------
    /// <summary>给已有 GameObject 挂 RectTransform 并按锚点/枢轴定位（自定义锚点用）。</summary>
    public static RectTransform RectOn(GameObject go, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = anchor; rt.anchorMax = anchor; rt.pivot = pivot;
        rt.anchoredPosition = pos; rt.sizeDelta = size;
        return rt;
    }

    /// <summary>新建一个矩形节点（锚点/枢轴自定义）。</summary>
    public static RectTransform RectAnchored(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        => RectOn(new GameObject(name), parent, anchor, pivot, pos, size);

    /// <summary>面板：矩形 + Image 底（纯色，可选 sprite；不挡点击）。</summary>
    public static RectTransform Panel(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size, Color color, Sprite sprite = null)
    {
        var rt = RectAnchored(parent, name, anchor, pivot, pos, size);
        var img = rt.gameObject.AddComponent<Image>();
        if (img != null) { img.color = color; img.raycastTarget = false; if (sprite != null) img.sprite = sprite; }
        return rt;
    }

    /// <summary>按钮：矩形 + Image + Button，onClick 回调（不换图；要图标自己再挂 Sprite）。</summary>
    public static RectTransform Button(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size, Color color, Action onClick)
    {
        var rt = Panel(parent, name, anchor, pivot, pos, size, color);
        var img = rt.GetComponent<Image>();
        if (img != null) img.raycastTarget = true;
        var btn = rt.gameObject.AddComponent<Button>();
        if (btn != null && onClick != null) btn.onClick.AddListener(onClick);
        return rt;
    }

    /// <summary>格子：方形底 + 可选图标子物体（preserveAspect）。iconImg 返回图标 Image（没图标时为 null）。</summary>
    public static RectTransform Slot(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 pos, float size, Color bg, Sprite icon, out Image iconImg)
    {
        var rt = Panel(parent, name, anchor, pivot, pos, new Vector2(size, size), bg);
        iconImg = null;
        if (icon != null)
        {
            var irt = RectAnchored(rt.transform, name + "_icon", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(size * 0.86f, size * 0.86f));
            iconImg = irt.gameObject.AddComponent<Image>();
            if (iconImg != null) { iconImg.color = Color.white; iconImg.preserveAspect = true; iconImg.sprite = icon; iconImg.raycastTarget = false; }
        }
        return rt;
    }

    /// <summary>新建一个只带 RectTransform 的空节点（锚点由调用方自己设；Spellbook 书页用）。</summary>
    public static RectTransform RectGo(string name)
    {
        var go = new GameObject(name);
        return go.AddComponent<RectTransform>();
    }

    /// <summary>居中定位文本（anchors=0.5,pivot=0.5 + anchoredPosition + sizeDelta）。font 为 null 时用 HUD 字体。</summary>
    public static TextMeshProUGUI TextAt(Transform parent, string name, float size, Color col, Vector2 pos, Vector2 sizeDelta, TMP_FontAsset font = null, Material fontMat = null)
    {
        EnsureFont();
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rt = go.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f); rt.anchorMax = new Vector2(0.5f, 0.5f); rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos; rt.sizeDelta = sizeDelta;
        var t = go.AddComponent<TextMeshProUGUI>();
        if (t == null) return null;
        t.fontSize = size; t.color = col; t.alignment = TextAlignmentOptions.Center; t.raycastTarget = false; t.text = "";
        if (font != null) t.font = font;
        else { if (_font != null) t.font = _font; if (_fontMat != null) t.fontSharedMaterial = _fontMat; }
        if (fontMat != null) t.fontSharedMaterial = fontMat;
        return t;
    }
}
