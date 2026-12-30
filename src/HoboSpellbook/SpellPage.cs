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

// 法术书「神秘」页（原版书本页签）的 UI 部分：从 SpellPlugin.cs 拆出来的 partial（页面/分区/图标行/悬停点击/借原版贴图）
public partial class SpellBehaviour : MonoBehaviour
{
    // 原版状态页的图标（生命值/能量/饱腹度/士气/温暖/干燥）和属性栏图标（攻击/防御/魅力/寒冷）：按文字找同级的 IconImg / imgParIcon
    void BorrowStatIcons(GUISheet sheet)
    {
        try
        {
            if (sheet.statusesManager != null)
            {
                foreach (var t in AllDesc(sheet.statusesManager.transform))
                {
                    if (t.name != "tmp_nameText") continue;
                    var tmp = t.gameObject.GetComponent<TMP_Text>(); if (tmp == null || string.IsNullOrEmpty(tmp.text)) continue;
                    var par = t.parent; if (par == null) continue;
                    for (int i = 0; i < par.childCount; i++)
                    {
                        var c = par.GetChild(i);
                        if (!c.name.StartsWith("IconImg")) continue;
                        var img = c.gameObject.GetComponent<Image>();
                        if (img != null && img.sprite != null && !_statIcons.ContainsKey(tmp.text)) _statIcons[tmp.text] = img.sprite;
                    }
                }
            }
            if (sheet.invmanager != null)
            {
                foreach (var t in AllDesc(sheet.invmanager.transform))
                {
                    if (t.name != "tmp_Title") continue;
                    var tmp = t.gameObject.GetComponent<TMP_Text>(); if (tmp == null || string.IsNullOrEmpty(tmp.text)) continue;
                    var par = t.parent; if (par == null) continue;
                    for (int i = 0; i < par.childCount; i++)
                    {
                        var c = par.GetChild(i);
                        if (c.name != "imgParIcon") continue;
                        var img = c.gameObject.GetComponent<Image>();
                        if (img != null && img.sprite != null && !_statIcons.ContainsKey(tmp.text)) _statIcons[tmp.text] = img.sprite;
                    }
                }
            }
            L.LogInfo("[Spell] stat icons borrowed: " + string.Join(", ", _statIcons.Keys));
        }
        catch (Exception e) { L.LogWarning("[Spell] BorrowStatIcons: " + e.Message); }
    }

    // 原版怎么画的：借原版库存物品格的底图 + 选中框、制作清单行的白刷条 + 滚动条 + 手写字体（FawnScript SDF）
    void BorrowVanillaSprites(GUISheet sheet)
    {
        try
        {
            if (sheet.inventoryArea != null)
            {
                foreach (var t in AllDesc(sheet.inventoryArea.transform))
                {
                    string n = t.name;
                    if (_invSlotBg == null && n.StartsWith("GUISheetSlotInventory"))
                    {
                        var img = t.gameObject.GetComponent<Image>();
                        if (img != null && img.sprite != null) _invSlotBg = img.sprite;
                    }
                    if (_invSelFrame == null && n == "SelectedImage404")
                    {
                        var img = t.gameObject.GetComponent<Image>();
                        if (img != null && img.sprite != null) _invSelFrame = img.sprite;
                    }
                    if (_invSlotBg != null && _invSelFrame != null) break;
                }
            }
            BorrowStatIcons(sheet);
            _icMana = LoadSprite("ui_stat_mana.png"); _icCd = LoadSprite("ui_stat_cd.png"); _icDur = LoadSprite("ui_stat_dur.png");
            if (sheet.itemDetail != null)
            {
                foreach (var t in AllDesc(sheet.itemDetail.transform))
                {
                    var img = t.gameObject.GetComponent<Image>();
                    if (img != null && img.sprite != null && img.sprite.name != "EMPTY_Atlas_1") { _invDetailFrame = img.sprite; break; }
                }
            }
            if (sheet.craftingManager != null)
            {
                foreach (var t in AllDesc(sheet.craftingManager.transform))
                {
                    string n = t.name;
                    if (_craftFont == null && n == "tmp_nameText")
                    {
                        var tmp = t.gameObject.GetComponent<TMP_Text>();
                        if (tmp != null && tmp.font != null) _craftFont = tmp.font;
                    }
                    else if (_craftRowBg == null && n == "Background")
                    {
                        var img = t.gameObject.GetComponent<Image>();
                        if (img != null && img.sprite != null && img.sprite.name != "EMPTY_Atlas_1") _craftRowBg = img.sprite;
                    }
                    else if (_craftScroll == null && n == "GUIScrollbarCrafting")
                    {
                        var img = t.gameObject.GetComponent<Image>();
                        if (img != null && img.sprite != null) _craftScroll = img.sprite;
                    }
                    else if (_craftHandle == null && n == "Handler")
                    {
                        var img = t.gameObject.GetComponent<Image>();
                        if (img != null && img.sprite != null) _craftHandle = img.sprite;
                    }
                }
            }
            L.LogInfo("[Spell] borrow vanilla: slotBg=" + (_invSlotBg != null ? _invSlotBg.name : "-") + " selFrame=" + (_invSelFrame != null ? _invSelFrame.name : "-") + " rowBg=" + (_craftRowBg != null ? _craftRowBg.name : "-") + " scroll=" + (_craftScroll != null ? _craftScroll.name : "-") + " handle=" + (_craftHandle != null ? _craftHandle.name : "-") + " detail=" + (_invDetailFrame != null ? _invDetailFrame.name + "(" + _invDetailFrame.rect.width.ToString("0") + "x" + _invDetailFrame.rect.height.ToString("0") + ")" : "-") + " font=" + (_craftFont != null ? _craftFont.name : "-"));
        }
        catch (Exception ex) { L.LogWarning("[Spell] BorrowVanillaSprites: " + ex.Message); }
    }

    // 开发用：把原版某页的 UI 层级（RectTransform / Image 的 sprite 名和尺寸 / TMP 文字字号颜色）打进日志，用来照着原版重建我们的页
    GameObject _mouseBarrier; int _barrierKills = 0; bool _barLogged2;
    // 根因修复：书本打开时 EventSystem 下有个全屏不可见的 MouseBarrier(Image raycastTarget=true, Canvas sort 200) 会吃掉第一下点击
    // （包括我们借壳的原版「神秘」页签）—— 点一下后它才自己关掉，所以表现为「直接点神秘不响应、先点别的页签再点就行」。
    // 书本打开期间把它关掉，第一次点击就能落到页签上。
    void NeutralizeMouseBarrier()
    {
        try
        {
            // 不再每帧全场 Find：MouseBarrier 挂在 EventSystem.current 的 Canvas 子物体下，直接按层级取（很便宜）
            var esCur = UnityEngine.EventSystems.EventSystem.current;
            if (esCur != null && !_barLogged2) { _barLogged2 = true; L.LogInfo("[Spell] EventSystem.current=" + esCur.gameObject.name + " root=" + (esCur.transform.parent != null ? esCur.transform.parent.name : "-") + " hasMB=" + (esCur.transform.Find("Canvas/MouseBarrier") != null)); }
            if (esCur != null)
            {
                var mbT = esCur.transform.Find("Canvas/MouseBarrier");
                if (mbT != null) _mouseBarrier = mbT.gameObject;
            }
            if (_mouseBarrier == null) _mouseBarrier = GameObject.Find("MouseBarrier");
            if (_mouseBarrier != null && _mouseBarrier.activeSelf)
            {
                _mouseBarrier.SetActive(false);
                _barrierKills++;
                if (_barrierKills <= 8) L.LogInfo("[Spell] MouseBarrier disabled (book open) #" + _barrierKills + " t=" + Time.unscaledTime.ToString("0.00"));
            }
        }
        catch { }
    }
    int _rayFrames = 0;
    int _barFrames = 0; GameObject _barGo; bool _barPrev; bool _barLogged;
    void PollBarrier()
    {
        if (_barFrames <= 0) return;
        _barFrames--;
        try
        {
            if (_barGo == null && _barLogged == false)
            {
                _barGo = GameObject.Find("MouseBarrier");
                if (_barGo != null)
                {
                    _barLogged = true;
                    var par = _barGo.transform.parent; var sb2 = new StringBuilder();
                    while (par != null) { sb2.Append(par.name).Append("/"); par = par.parent; }
                    var pcv = _barGo.transform.parent != null ? _barGo.transform.parent.GetComponent<Canvas>() : null;
                    L.LogInfo("[Spell] MouseBarrier found path=" + sb2 + " parentCanvas=" + (pcv != null ? ("sort=" + pcv.sortingOrder + " ov=" + pcv.overrideSorting) : "none"));
                }
            }
            bool a = _barGo != null && _barGo.activeInHierarchy;
            if (a != _barPrev) { _barPrev = a; L.LogInfo("[Spell] barrier " + (a ? "ON" : "OFF") + " t=" + Time.unscaledTime.ToString("0.00")); }
        }
        catch { }
    }
    void DumpRay()
    {
        try
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es == null) { L.LogInfo("[Spell] ray: no EventSystem"); return; }
            var ped = new UnityEngine.EventSystems.PointerEventData(es);
            ped.position = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
            var res = new Il2CppSystem.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
            es.RaycastAll(ped, res);
            var sb = new StringBuilder();
            for (int i = 0; i < res.Count && i < 8; i++)
            {
                var g = res[i].gameObject;
                if (g == null) continue;
                string path = g.name; var pt = g.transform.parent; int guard = 0;
                while (pt != null && guard++ < 12) { path = pt.name + "/" + path; pt = pt.parent; }
                var img = g.GetComponent<Image>();
                sb.Append("[").Append(i).Append("] d=").Append(res[i].depth).Append(" ").Append(path)
                  .Append(" layer=").Append(g.layer).Append(" img=").Append(img != null ? ("y ray=" + img.raycastTarget + " sp=" + (img.sprite != null ? img.sprite.name : "-")) : "no")
                  .Append(" | ");
                if (i == 0)
                {
                    try
                    {
                        var comps = g.GetComponents<UnityEngine.Component>();
                        sb.Append(" [0] comps:");
                        for (int k = 0; k < comps.Length && k < 8; k++) sb.Append(" ").Append(comps[k] != null ? comps[k].GetType().Name : "?");
                        var rt = g.transform.TryCast<RectTransform>();
                        if (rt != null) sb.Append(" rect=").Append(rt.rect.width.ToString("0")).Append("x").Append(rt.rect.height.ToString("0")).Append(" active=").Append(g.activeInHierarchy);
                        sb.Append(" || ");
                    }
                    catch (Exception e2) { sb.Append(" compsErr ").Append(e2.Message).Append(" || "); }
                }
            }
            L.LogInfo("[Spell] ray at " + (int)ped.position.x + "," + (int)ped.position.y + " hits=" + res.Count + " : " + sb.ToString());
        }
        catch (Exception e) { L.LogWarning("[Spell] DumpRay: " + e.Message); }
    }

    void DumpUI(string what)
    {
        try
        {
            var gm = GUIManager.Instance; var sheet = gm != null ? gm.gUISheet : null;
            if (sheet == null) { L.LogInfo("[Spell] uidump: no sheet"); return; }
            Transform rootT = null; string rn = "";
            if (what == "statuses" && sheet.statusesManager != null) { rootT = sheet.statusesManager.transform; rn = sheet.statusesManager.name; }
            else if (what == "detail" && sheet.itemDetail != null) { rootT = sheet.itemDetail.transform; rn = sheet.itemDetail.name; }
            else if (what == "grid" && sheet.inventoryArea != null) { rootT = sheet.inventoryArea.transform; rn = sheet.inventoryArea.name; }
            else if (what == "inv" && sheet.invmanager != null) { rootT = sheet.invmanager.transform; rn = sheet.invmanager.name; }
            else if (what == "craft" && sheet.craftingManager != null) { rootT = sheet.craftingManager.transform; rn = sheet.craftingManager.name; }
            else if (what == "diary" && sheet.diaryManager != null) { rootT = sheet.diaryManager.transform; rn = sheet.diaryManager.name; }
            else if (what == "sheet") { rootT = sheet.transform; rn = sheet.name; }
            else if (sheet.actualManager != null) { rootT = sheet.actualManager.transform; rn = sheet.actualManager.name; }
            if (rootT == null) { L.LogInfo("[Spell] uidump: root null for " + what); return; }
            var rt0 = rootT.TryCast<RectTransform>();
            L.LogInfo("[Spell] uidump " + what + " root=" + rn + " children=" + rootT.childCount + " size=" + (rt0 != null ? rt0.rect.width + "x" + rt0.rect.height : "?"));
            int count = 0;
            DumpNode(rootT, 0, ref count);
            L.LogInfo("[Spell] uidump end n=" + count);
        }
        catch (Exception ex) { L.LogWarning("[Spell] DumpUI: " + ex.Message); }
    }
    void DumpNode(Transform t, int d, ref int count)
    {
        if (t == null || count > 900) return;
        count++;
        var rt = t.TryCast<RectTransform>();
        string line = "[Spell] U " + new string(' ', d) + t.name + (t.gameObject.activeSelf ? "" : " (off)");
        if (rt != null) line += " pos=" + rt.anchoredPosition.x.ToString("0.#") + "," + rt.anchoredPosition.y.ToString("0.#") + " size=" + rt.rect.width.ToString("0.#") + "x" + rt.rect.height.ToString("0.#") + " anc=" + rt.anchorMin.x.ToString("0.#") + "," + rt.anchorMin.y.ToString("0.#") + "-" + rt.anchorMax.x.ToString("0.#") + "," + rt.anchorMax.y.ToString("0.#");
        var img = t.gameObject.GetComponent<Image>();
        if (img != null)
        {
            var sp = img.sprite;
            line += " | IMG sp=" + (sp != null ? sp.name + "(" + sp.rect.width.ToString("0") + "x" + sp.rect.height.ToString("0") + ")" : "null") + " col=" + img.color.r.ToString("0.##") + "," + img.color.g.ToString("0.##") + "," + img.color.b.ToString("0.##") + "," + img.color.a.ToString("0.##") + " type=" + img.type + " ray=" + img.raycastTarget;
        }
        var tmp = t.gameObject.GetComponent<TMPro.TMP_Text>();
        if (tmp != null)
        {
            string tx = tmp.text != null ? tmp.text.Replace("\n", " ") : "";
            if (tx.Length > 24) tx = tx.Substring(0, 24);
            line += " | TXT \"" + tx + "\" fs=" + tmp.fontSize.ToString("0.#") + " col=" + tmp.color.r.ToString("0.##") + "," + tmp.color.g.ToString("0.##") + "," + tmp.color.b.ToString("0.##") + " al=" + tmp.alignment + " font=" + (tmp.font != null ? tmp.font.name : "?");
        }
        L.LogInfo(line);
        if (d >= 9) return;
        for (int i = 0; i < t.childCount; i++) DumpNode(t.GetChild(i), d + 1, ref count);
    }

    void DumpTabs()
    {
        try
        {
            var gm = GUIManager.Instance; var sheet = gm != null ? gm.gUISheet : null;
            if (sheet == null) { L.LogInfo("[Spell] tabs: no sheet"); return; }
            var pm = sheet.primaryMenu;
            if (pm == null) { L.LogInfo("[Spell] tabs: no primaryMenu"); return; }
            var cats = pm.shownCategories;
            var slots = pm.menuImgs;
            L.LogInfo("[Spell] tabs: catCount=" + (cats != null ? cats.Length : -1) + " slotCount=" + (slots != null ? slots.Length : -1));
            if (cats != null) { var sb = new StringBuilder(); for (int i = 0; i < cats.Length; i++) sb.Append((int)cats[i]).Append(" "); L.LogInfo("[Spell] tabs inner cats=" + sb.ToString()); }
            if (slots != null)
            {
                for (int i = 0; i < slots.Length; i++)
                {
                    var sl = slots[i]; if (sl == null) continue;
                    var rt = sl.transform.TryCast<RectTransform>();
                    L.LogInfo("[Spell] tab[" + i + "] cat=" + (int)sl.primaryCategory + " active=" + sl.gameObject.activeSelf + " pos=" + (rt != null ? V3(rt.position) : "?") + " aPos=" + (rt != null ? (rt.anchoredPosition.x.ToString("F1") + "," + rt.anchoredPosition.y.ToString("F1")) : "?") + " size=" + (rt != null ? (rt.rect.width.ToString("F1") + "x" + rt.rect.height.ToString("F1")) : "?") + " parent=" + (rt != null && rt.parent != null ? rt.parent.name : "?") + " anchor=" + (rt != null ? (rt.anchorMin.x + "," + rt.anchorMin.y) : "?"));
                }
            }
        }
        catch (Exception ex) { L.LogWarning("[Spell] DumpTabs: " + ex.Message); }
    }

    void BuildSpellBookUI(GUISheet sheet)
    {
        try
        {
            BorrowVanillaSprites(sheet);
            var inv = sheet.invmanager;
            var slider = inv != null ? inv.courageSlider : null;
            if (slider == null) return;
            var parent = slider.transform;

            _spPanelGo = new GameObject("UB_SpellPage");
            _spPanelGo.AddComponent<RectTransform>();
            _spPanelRt = _spPanelGo.GetComponent<RectTransform>();
            _spPanelGo.transform.SetParent(parent, false);
            _spPanelRt.anchorMin = new Vector2(0f, 0f); _spPanelRt.anchorMax = new Vector2(0f, 0f); _spPanelRt.pivot = new Vector2(0f, 1f);
            _spPanelRt.sizeDelta = new Vector2(1476f, 928f);
            _spPanelRt.anchoredPosition = new Vector2(-900.3f, 73f);
            // 透明底板：打开时隐藏原版当前页内容，直接露出原版书本本身（不再自己画书页）

            // 墨条：墨心在 646x169 图片的 (280,67.7)，图心 (323,84.5) → 墨心相对图心 = (-43,-16.8)px
            const float IX = 34.6f, IY = 13.5f;
            var hdr = NewRectGo("Hdr");
            var hrt = hdr.GetComponent<RectTransform>(); hrt.SetParent(_spPanelGo.transform, false);
            CenterRt(hrt); hrt.anchoredPosition = new Vector2(-379f + IX, 384f - IY); hrt.sizeDelta = new Vector2(520f, 136f);
            var himg = hdr.AddComponent<Image>(); himg.sprite = LoadSprite("ui_book_header.png"); himg.color = Color.white; himg.raycastTarget = false;
            var title = MakeText(_spPanelGo.transform, "Title", 44f, new Color(0.95f, 0.92f, 0.85f, 1f), new Vector2(-379f, 384f), new Vector2(300f, 60f));
            title.text = "神秘"; title.alignment = TextAlignmentOptions.Center;

            var hdr2 = NewRectGo("Hdr2");
            var hrt2 = hdr2.GetComponent<RectTransform>(); hrt2.SetParent(_spPanelGo.transform, false);
            CenterRt(hrt2); hrt2.anchoredPosition = new Vector2(369f + IX, 384f - IY); hrt2.sizeDelta = new Vector2(480f, 125f);
            var himg2 = hdr2.AddComponent<Image>(); himg2.sprite = LoadSprite("ui_book_header.png"); himg2.color = Color.white; himg2.raycastTarget = false;
            var title2 = MakeText(_spPanelGo.transform, "Title2", 40f, new Color(0.95f, 0.92f, 0.85f, 1f), new Vector2(369f, 384f), new Vector2(300f, 60f));
            title2.text = "法术轮盘"; title2.alignment = TextAlignmentOptions.Center;

            // 左页分区标签（法术库 / 药水配方）：原版二级页签风格 —— 借原版 GUISheetSecondaryImageMenuSlot 的卡面贴图（普通/选中）+ 图标 + 下方小字
            BuildSections();
            try
            {
                var secMenu = sheet.secondaryMenuImageScroll;
                if (secMenu != null && secMenu.slots != null)
                {
                    for (int k = 0; k < secMenu.slots.Count; k++)
                    {
                        var s0 = secMenu.slots[k];
                        if (s0 != null && s0.background_Sprite_Normal != null) { _secTabNormal = s0.background_Sprite_Normal; _secTabChoosed = s0.background_Sprite_Choosed; break; }
                    }
                }
                L.LogInfo("[Spell] section tab sprites normal=" + (_secTabNormal != null) + " choosed=" + (_secTabChoosed != null));
            }
            catch (Exception e5) { L.LogWarning("[Spell] section tab sprites: " + e5.Message); }
            _secTabRt = new RectTransform[_sections.Count]; _secTabBg = new Image[_sections.Count]; _secTabTxt = new TextMeshProUGUI[_sections.Count]; _secTabIcon = new Image[_sections.Count];
            for (int si2 = 0; si2 < _sections.Count; si2++)
            {
                float tx = -416f + si2 * 74f;   // 两张卡居中于左页中线 x=-379
                _secTabRt[si2] = MakeRt(new GameObject("SecTab" + si2), _spPanelGo.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(tx, 318f), new Vector2(62f, 62f));
                _secTabBg[si2] = _secTabRt[si2].gameObject.AddComponent<Image>(); _secTabBg[si2].raycastTarget = false;
                _secTabBg[si2].sprite = _secTabNormal != null ? _secTabNormal : White();
                _secTabBg[si2].color = _secTabNormal != null ? Color.white : new Color(0.80f, 0.72f, 0.58f, 1f);
                var icoGo = new GameObject("I");
                var icoRt = MakeRt(icoGo, _secTabRt[si2], new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 1f), new Vector2(44f, 44f));
                _secTabIcon[si2] = icoGo.AddComponent<Image>(); _secTabIcon[si2].raycastTarget = false;
                var sp = _sections[si2].Count() > 0 && _sections[si2].Icon != null ? _sections[si2].Icon(0) : null;
                _secTabIcon[si2].sprite = sp != null ? sp : LoadSprite("spell_calm.png");
                _secTabTxt[si2] = MakeText(_spPanelGo.transform, "SecCap" + si2, 18f, new Color(0.28f, 0.22f, 0.16f, 1f), new Vector2(tx, 280f), new Vector2(96f, 22f));
                _secTabTxt[si2].text = _sections[si2].Title; _secTabTxt[si2].alignment = TextAlignmentOptions.Center;
            }

            // 列表式行（仿原版制作清单，图二）：行高 58、46px 图标、37px 原版手写字体黑字、选中行一条原版白刷条（无分隔线）
            for (int i = 0; i < LibVisRows; i++)
            {
                var rg = new GameObject("LibRow" + i);
                _spRowRt[i] = MakeRt(rg, _spPanelGo.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-379f, 236f - i * 58f), new Vector2(520f, 58f));
                var rowSp = _craftRowBg != null ? _craftRowBg : LoadSprite("ui_row_bg.png");
                var rbg = rg.AddComponent<Image>(); rbg.sprite = rowSp != null ? rowSp : White(); rbg.color = new Color(1f, 1f, 1f, 0f); rbg.raycastTarget = false;
                _spRowBg[i] = rbg;
                var ig = new GameObject("Ico");
                MakeRt(ig, rg.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-226f, -3f), new Vector2(46f, 46f));
                var ii = ig.AddComponent<Image>(); ii.raycastTarget = false; ii.enabled = false; _spRowIcon[i] = ii;
                var nt = MakeText(rg.transform, "N", 37f, new Color(0f, 0f, 0f, 1f), new Vector2(0f, 0f), new Vector2(350f, 50f));
                nt.alignment = TextAlignmentOptions.Left; nt.text = ""; _spRowTxt[i] = nt;
                rg.SetActive(false);
            }

            // 库存式格子（仿原版 Inv 物品格，图一）：7 列 x 4 行，75px 格按 0.9 缩到 68px（步距 74）+ 原版格底图 + 原版选中框
            for (int i = 0; i < GridVis; i++)
            {
                int gc = i % GridCols, gr = i / GridCols;
                var cg = new GameObject("LibCell" + i);
                _spGCell[i] = MakeRt(cg, _spPanelGo.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-379f + (gc - 3) * 74f, 236f - gr * 74f), new Vector2(68f, 68f));
                var bimg = cg.AddComponent<Image>(); bimg.sprite = _invSlotBg != null ? _invSlotBg : White(); bimg.color = _invSlotBg != null ? new Color(0.84f, 0.84f, 0.84f, 1f) : new Color(0.9f, 0.88f, 0.84f, 1f); bimg.raycastTarget = false;
                var ig = new GameObject("I");
                MakeRt(ig, cg.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(68f, 68f));
                var gimg = ig.AddComponent<Image>(); gimg.raycastTarget = false; gimg.enabled = false; _spGIcon[i] = gimg;
                var fg = new GameObject("F");
                MakeRt(fg, cg.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(64f, 64f));
                var fimg = fg.AddComponent<Image>(); fimg.sprite = _invSelFrame; fimg.raycastTarget = false; fimg.enabled = false; _spGFrame[i] = fimg;
                cg.SetActive(false);
            }

            var ga = NewRectGo("GridArea");
            var grt = ga.GetComponent<RectTransform>(); grt.SetParent(_spPanelGo.transform, false);
            CenterRt(grt); grt.anchoredPosition = new Vector2(-379f, 110f); grt.sizeDelta = new Vector2(580f, 330f);
            _spGridRt = grt;

            // 原版滚动条（列表/格子共用；装得下就隐藏，同原版）：GUI_atlas_3_75 九宫格 + GUI_atlas_3_74 圆滑块
            _spScrollRt = MakeRt(new GameObject("Scrollbar"), _spPanelGo.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-101f, 120f), new Vector2(32f, 290f));
            var sbImg = _spScrollRt.gameObject.AddComponent<Image>(); sbImg.sprite = _craftScroll != null ? _craftScroll : White();
            if (_craftScroll != null) sbImg.type = Image.Type.Sliced;
            sbImg.color = Color.white; sbImg.raycastTarget = false;
            _spScrollHandleRt = MakeRt(new GameObject("Handle"), _spScrollRt, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, -11f), new Vector2(22f, 22f));
            var hImg = _spScrollHandleRt.gameObject.AddComponent<Image>(); hImg.sprite = _craftHandle != null ? _craftHandle : Circle(); hImg.color = Color.white; hImg.raycastTarget = false;
            _spScrollRt.gameObject.SetActive(false);

            // 详情卡（仿原版物品详情框 ItemDetail9：664×404 棕框 GUI_atlas_3_22；标题 40px 深棕、正文 29px、大图标）
            var det = NewRectGo("DetailFrame");
            var detRt = det.GetComponent<RectTransform>(); detRt.SetParent(_spPanelGo.transform, false);
            CenterRt(detRt); detRt.anchoredPosition = new Vector2(-379f, -228f); detRt.sizeDelta = new Vector2(640f, 390f);
            var detImg = det.AddComponent<Image>(); detImg.sprite = _invDetailFrame != null ? _invDetailFrame : White(); detImg.color = Color.white; detImg.raycastTarget = false;
            var dtIcoGo = new GameObject("DTitleIcon");
            var dtIcoRt = MakeRt(dtIcoGo, _spPanelGo.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-644f, -81f), new Vector2(40f, 40f));
            _spDTIcon = dtIcoGo.AddComponent<Image>(); _spDTIcon.raycastTarget = false; _spDTIcon.enabled = false;
            _spDName = MakeText(_spPanelGo.transform, "DName", 40f, new Color(0.3f, 0.26f, 0.2f, 1f), new Vector2(-423f, -80f), new Vector2(400f, 56f));
            _spDName.alignment = TextAlignmentOptions.Left; _spDName.text = "法术库";
            try { _spDName.fontStyle = FontStyles.Bold; } catch { }
            _spDCost = MakeText(_spPanelGo.transform, "DCost", 26f, new Color(0.25f, 0.23f, 0.21f, 1f), new Vector2(-471f, -168f), new Vector2(340f, 100f));
            _spDCost.alignment = TextAlignmentOptions.TopLeft; _spDCost.text = "";
            _spDHint = MakeText(_spPanelGo.transform, "DHint", 25f, new Color(0.25f, 0.23f, 0.21f, 1f), new Vector2(-189f, -253f), new Vector2(215f, 270f));
            _spDHint.alignment = TextAlignmentOptions.TopLeft; _spDHint.text = "把鼠标移到法术格上查看详情";
            // 右侧数值行：图标 30×30 在 (-297, cy)，文字 26px 左对齐（中心 (-189, cy)，宽 175）
            for (int i = 0; i < _spStatRt.Length; i++)
            {
                var sg = new GameObject("StatRow" + i);
                _spStatRt[i] = MakeRt(sg, _spPanelGo.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-279f, -146f), new Vector2(30f, 30f));
                var sgi = new GameObject("I");
                MakeRt(sgi, sg.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(30f, 30f));
                _spStatIcon[i] = sgi.AddComponent<Image>(); _spStatIcon[i].raycastTarget = false;
                _spStatTxt[i] = MakeText(sg.transform, "T", 26f, new Color(0.3f, 0.28f, 0.26f, 1f), new Vector2(99f, 0f), new Vector2(157f, 34f));
                _spStatTxt[i].alignment = TextAlignmentOptions.Left; _spStatTxt[i].text = "";
                sg.SetActive(false);
            }
            var ico = NewRectGo("DIcon");
            var icort = ico.GetComponent<RectTransform>(); icort.SetParent(_spPanelGo.transform, false);
            CenterRt(icort); icort.anchoredPosition = new Vector2(-588f, -290f); icort.sizeDelta = new Vector2(140f, 140f);
            _spDIcon = ico.AddComponent<Image>(); _spDIcon.raycastTarget = false; _spDIcon.enabled = false;

            // 右页：轮盘
            var rngo = NewRectGo("Ring");
            var rnrt = rngo.GetComponent<RectTransform>(); rnrt.SetParent(_spPanelGo.transform, false);
            CenterRt(rnrt); rnrt.anchoredPosition = new Vector2(369f, -20f); rnrt.sizeDelta = new Vector2(566f, 566f);
            var rnimg = rngo.AddComponent<Image>(); rnimg.sprite = LoadSprite("ui_magic_ring.png"); rnimg.color = Color.white; rnimg.raycastTarget = false;
            _spCenterTxt = MakeText(_spPanelGo.transform, "Center", 24f, new Color(0.3f, 0.25f, 0.2f, 1f), new Vector2(369f, -20f), new Vector2(220f, 30f));
            _spCenterTxt.text = "魔力";
            for (int j = 0; j < 8; j++)
            {
                float a = (90f - 45f * j) * Mathf.Deg2Rad;
                Vector2 pos = new Vector2(369f + Mathf.Cos(a) * 230f, -20f + Mathf.Sin(a) * 230f);
                var sg = new GameObject("Slot" + j);
                _spSlotRt[j] = MakeRt(sg, _spPanelGo.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), pos, new Vector2(104f, 104f));
                var sbg = sg.AddComponent<Image>(); sbg.sprite = Circle(); sbg.color = new Color(0.78f, 0.72f, 0.6f, 1f); sbg.raycastTarget = false;
                _spSlotBg[j] = sbg;
                var ig2 = new GameObject("Ico");
                MakeRt(ig2, sg.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(80f, 80f));
                var ii2 = ig2.AddComponent<Image>(); ii2.raycastTarget = false; _spSlotIcon[j] = ii2;
            }
            _spHint = MakeText(_spPanelGo.transform, "Hint", 15f, new Color(0.42f, 0.36f, 0.3f, 1f), new Vector2(-498f, -384f), new Vector2(300f, 24f));
            _spHint.alignment = TextAlignmentOptions.Left;
            _spHint.text = "点法术 → 点右侧轮盘格放入";
            try { _spPanelGo.transform.SetParent(sheet.transform, true); _spPanelGo.transform.SetAsLastSibling(); } catch (Exception ex4) { L.LogWarning("[Spell] reparent: " + ex4.Message); }
            _spPanelGo.SetActive(false);
            _spUIInit = true;
            InstallMysticTab(sheet);
            L.LogInfo("[Spell] spell page UI built");
        }
        catch (Exception ex) { L.LogWarning("[Spell] BuildSpellBookUI: " + ex.Message); }
    }

    // 真页签：借普通书页里隐藏的 Trade(9) 页签按钮当「神秘」——挪到 Crafting(5) 后面、换图标；把 sheet.tradeManager 换成我们的 MysticPageManager。
    // 切页由原版 GUISheet.SetPrimaryCategory 完成：调我们的 Choose/Unchoose；标题由 PatchCategoryName 提供；类目显示由 PatchInitMenu 追加 10。
    void InstallMysticTab(GUISheet sheet)
    {
        try
        {
            if (sheet == null) return;
            var pm = sheet.primaryMenu; if (pm == null || pm.menuImgs == null) return;
            if (_mysticSlot != null) return;
            GUISheetPrimaryMenuSlot craft = null, king = null, death = null;
            var old = pm.menuImgs;
            for (int i = 0; i < old.Length; i++)
            {
                var sl = old[i]; if (sl == null) continue;
                int c = (int)sl.primaryCategory;
                if (c == 5) craft = sl; else if (c == 11) king = sl; else if (c == MysticPageManager.MysticCategory) death = sl;
            }
            if (craft == null || death == null) { L.LogWarning("[Spell] InstallMysticTab: craft/death slot missing craft=" + (craft != null) + " death=" + (death != null)); return; }
            var crt = craft.transform.TryCast<RectTransform>();
            var drt = death.transform.TryCast<RectTransform>();
            float step = 96f;
            if (crt != null && drt != null)
            {
                drt.anchoredPosition = new Vector2(crt.anchoredPosition.x + step, crt.anchoredPosition.y);
                _tabBaseX = drt.anchoredPosition.x;
            }
            try
            {
                var sp = LoadSprite("spell_calm.png");
                if (sp != null) { death.icon_Sprite_A = sp; death.icon_Sprite_B = sp; try { death.Actualize(); } catch (Exception e3) { L.LogWarning("[Spell] slot Actualize: " + e3.Message); } }
            }
            catch (Exception e2) { L.LogWarning("[Spell] slot icon: " + e2.Message); }
            if (king != null)
            {
                var krt = king.transform.TryCast<RectTransform>();
                if (krt != null) { _kingRt = krt; _kingBaseX = krt.anchoredPosition.x + step; krt.anchoredPosition = new Vector2(krt.anchoredPosition.x + step, krt.anchoredPosition.y); }
            }
            _mysticSlot = death; _mysticSlotRt = drt;
            if (!Il2CppInterop.Runtime.Injection.ClassInjector.IsTypeRegisteredInIl2Cpp<MysticPageManager>())
                Il2CppInterop.Runtime.Injection.ClassInjector.RegisterTypeInIl2Cpp<MysticPageManager>();
            var mgrGo = new GameObject("UB_MysticPageManager");
            mgrGo.transform.SetParent(sheet.transform, false);
            _mgr = mgrGo.AddComponent<MysticPageManager>();
            MysticPageManager.Owner = this; MysticPageManager.Instance = _mgr;
            sheet.tradeManager = _mgr;
            L.LogInfo("[Spell] InstallMysticTab: repurposed Trade slot -> 神秘, mgr=" + (_mgr != null) + " x=" + _tabBaseX);
        }
        catch (Exception ex) { L.LogWarning("[Spell] InstallMysticTab: " + ex.GetType().Name + " " + ex.Message); }
    }

    public void ShowMysticPage(bool on)
    {
        _spPanelOpen = on;
        if (on) { try { RefreshSpellPage(); } catch { } }
        L.LogInfo("[Spell] ShowMysticPage " + on);
    }
    public void TickMysticPage() { }

    // 左页分区注册：新内容（图鉴/手册…）写一个 MysticSection 加进来即可
    void BuildSections()
    {
        _sections.Clear();
        AlchemyBook.EnsureLoaded();
        var specs = new List<SectionSpecDef>();
        try
        {
            var dir = Path.GetDirectoryName(typeof(SpellbookPlugin).Assembly.Location);
            var spj = Path.GetFullPath(Path.Combine(dir, "..", "HoboCore", "data", "sections.json"));
            if (File.Exists(spj))
            {
                var opt = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
                var sf = JsonSerializer.Deserialize<SectionFileDef>(File.ReadAllText(spj), opt);
                if (sf != null && sf.sections != null) specs = sf.sections;
            }
        }
        catch (Exception e) { L.LogWarning("[Spell] sections.json: " + e.Message); }
        foreach (var spec in specs) AddSectionFromSpec(spec);
        if (_sections.Count == 0)
        {
            AddSectionFromSpec(new SectionSpecDef { id = "spells", title = "法术库", layout = "grid", source = "spells" });
            AddSectionFromSpec(new SectionSpecDef { id = "recipes", title = "药水配方", layout = "list", source = "recipes" });
        }
    }

    // sections.json 的一条 → 运行时 MysticSection（source: spells / recipes / entries）
    void AddSectionFromSpec(SectionSpecDef sp)
    {
        var src = (sp.source ?? "").ToLowerInvariant();
        if (src == "spells")
        {
            _sections.Add(new MysticSection
            {
                Id = string.IsNullOrEmpty(sp.id) ? "spells" : sp.id, Title = string.IsNullOrEmpty(sp.title) ? "法术库" : sp.title, Layout = string.IsNullOrEmpty(sp.layout) ? "grid" : sp.layout,
                Count = () => Spells.Length,
                Icon = (i) => LoadSprite(Spells[i].IconFile),
                Name = (i) => Spells[i].Name + (IsLearned(i) ? "" : "（未学）"),
                Line1 = (i) => "",
                Text = (i) => "",
                Stats = (i) =>
                {
                    var l = new List<MysticStat>();
                    if (!IsLearned(i)) { l.Add(new MysticStat { Text = "还没学会，暂时无法施放，也不能装入轮盘" }); return l; }
                    l.Add(new MysticStat { Icon = _icMana, Text = "魔力 " + (int)Spells[i].Cost });
                    l.Add(new MysticStat { Icon = _icCd, Text = "冷却 " + Spells[i].Cooldown.ToString("0") + " 秒" });
                    foreach (var raw in (Spells[i].Hint ?? "").Split('·'))
                    {
                        var seg = raw.Trim(); if (seg.Length == 0) continue;
                        Sprite ic = null;
                        if (seg.StartsWith("持续")) ic = _icDur;
                        else if (seg.StartsWith("士气")) ic = StatIcon("士气");
                        else if (seg.StartsWith("抗寒") || seg.StartsWith("寒冷")) ic = StatIcon("寒冷");
                        else if (seg.StartsWith("生命")) ic = StatIcon("生命值");
                        else if (seg.StartsWith("饱食")) ic = StatIcon("饱腹度");
                        else if (seg.StartsWith("防御")) ic = StatIcon("防御");
                        else if (seg.StartsWith("攻击")) ic = StatIcon("攻击");
                        l.Add(new MysticStat { Icon = ic, Text = seg });
                    }
                    return l;
                },
                IsDimmed = (i) => !IsLearned(i),
                OnClick = (i) => { if (!IsLearned(i)) { if (_spSelected == i) _spSelected = -1; return; } _spSelected = (_spSelected == i) ? -1 : i; },
            });
        }
        else if (src == "recipes")
        {
            _sections.Add(new MysticSection
            {
                Id = string.IsNullOrEmpty(sp.id) ? "recipes" : sp.id, Title = string.IsNullOrEmpty(sp.title) ? "药水配方" : sp.title, Layout = string.IsNullOrEmpty(sp.layout) ? "list" : sp.layout,
                Count = () => AlchemyBook.KnownCount(),
                Icon = (i) => { var r = AlchemyBook.KnownAt(i); if (r == null) return null; try { var it = Game.ItemDatabase.GetItem(r.result, 1, false, true); return it != null ? it.icon : null; } catch { return null; } },
                Name = (i) => { var r = AlchemyBook.KnownAt(i); if (r == null) return ""; try { var it = Game.ItemDatabase.GetItem(r.result, 1, false, true); if (it != null && !string.IsNullOrEmpty(it.title)) return it.title; } catch { } return "#" + r.result; },
                Line1 = (i) => { var r = AlchemyBook.KnownAt(i); return r != null ? "配方\n" + AlchemyBook.MaterialsText(r) : ""; },
                Text = (i) => "",
                Stats = (i) =>
                {
                    var l = new List<MysticStat>();
                    var r = AlchemyBook.KnownAt(i); if (r == null) return l;
                    if (!string.IsNullOrEmpty(r.func)) l.Add(new MysticStat { Text = r.func });
                    if (r.dur > 0f) l.Add(new MysticStat { Icon = _icDur, Text = "持续 " + r.dur.ToString("0") + " 秒" });
                    l.Add(new MysticStat { Text = "来源：" + (AlchemyBook.TaughtByTeacher(r.result) ? "卡雷尔那儿学的" : (r.result == 1341 ? "祖传的方子" : "自己试出来的")) });
                    return l;
                },
                IsDimmed = null,
                OnClick = (i) => { _spSelected = (_spSelected == i) ? -1 : i; },
            });
        }
        else if (src == "entries")
        {
            var es = sp.entries ?? new List<SectionEntryDef>();
            _sections.Add(new MysticSection
            {
                Id = string.IsNullOrEmpty(sp.id) ? "entries" : sp.id, Title = sp.title ?? "", Layout = string.IsNullOrEmpty(sp.layout) ? "list" : sp.layout,
                Count = () => es.Count,
                Icon = (i) => { try { return i >= 0 && i < es.Count && !string.IsNullOrEmpty(es[i].icon) ? LoadSprite(es[i].icon) : null; } catch { return null; } },
                Name = (i) => i >= 0 && i < es.Count ? (es[i].name ?? "") : "",
                Line1 = (i) => i >= 0 && i < es.Count ? (es[i].line1 ?? "") : "",
                Text = (i) => i >= 0 && i < es.Count ? (es[i].text ?? "") : "",
                IsDimmed = null,
                OnClick = (i) => { _spSelected = (_spSelected == i) ? -1 : i; },
            });
        }
    }

    Sprite StatIcon(string key) { Sprite sp; return _statIcons.TryGetValue(key, out sp) ? sp : null; }

    void RenderStats(List<MysticStat> rows)
    {
        try
        {
            int n = rows != null ? Mathf.Min(rows.Count, _spStatRt.Length) : 0;
            var hs = new float[_spStatRt.Length];
            float total = 0f;
            for (int i = 0; i < n; i++)
            {
                var st = rows[i];
                float w = 0f; string tx = st.Text ?? "";
                foreach (char ch in tx) w += (ch > 0x2E80 ? 26f : 13f);
                int lines = Mathf.Max(1, Mathf.CeilToInt(w / 157f));
                hs[i] = lines * 32f + 4f;
                total += hs[i] + 4f;
            }
            float yTop = -228f + total / 2f - 4f;
            for (int i = 0; i < _spStatRt.Length; i++)
            {
                bool has = i < n && _spStatRt[i] != null;
                if (_spStatRt[i] != null && _spStatRt[i].gameObject.activeSelf != has) _spStatRt[i].gameObject.SetActive(has);
                if (!has) continue;
                var st = rows[i];
                bool hasIcon = st.Icon != null;
                if (_spStatIcon[i] != null) { _spStatIcon[i].enabled = hasIcon; if (hasIcon) _spStatIcon[i].sprite = st.Icon; }
                var txt = _spStatTxt[i]; txt.text = st.Text ?? "";
                float rowH = hs[i];
                float cy = yTop - rowH / 2f;
                _spStatRt[i].anchoredPosition = new Vector2(-279f, cy);
                txt.rectTransform.sizeDelta = new Vector2(157f, rowH);
                yTop -= rowH + 4f;
            }
        }
        catch { }
    }

    void SetSpellDetail(int idx)
    {
        try
        {
            if (_spDName == null || _sections.Count == 0) return;
            _secIdx = Mathf.Clamp(_secIdx, 0, _sections.Count - 1);
            var sec = _sections[_secIdx];
            int n = sec.Count();
            if (idx >= 0 && idx < n)
            {
                _spDName.text = sec.Name != null ? sec.Name(idx) : "";
                if (_spDTIcon != null) { var tsi = sec.Icon != null ? sec.Icon(idx) : null; _spDTIcon.enabled = tsi != null && !(sec.IsDimmed != null && sec.IsDimmed(idx)); if (_spDTIcon.enabled) _spDTIcon.sprite = tsi; }
                _spDCost.text = sec.Line1 != null ? sec.Line1(idx) : "";
                _spDHint.text = sec.Text != null ? sec.Text(idx) : "";
                RenderStats(sec.Stats != null ? sec.Stats(idx) : null);
                if (_spDIcon != null)
                {
                    _spDIcon.enabled = true; _spDIcon.sprite = sec.Icon != null ? sec.Icon(idx) : null;
                    _spDIcon.color = (sec.IsDimmed != null && sec.IsDimmed(idx)) ? new Color(0.45f, 0.45f, 0.45f, 0.55f) : Color.white;
                }
            }
            else
            {
                _spDName.text = sec.Title;
                if (_spDTIcon != null) _spDTIcon.enabled = false;
                RenderStats(null);
                if (_secIdx == 1 && n == 0) { _spDCost.text = "还没学会任何配方——自己下锅试着配，或者找人学。"; _spDHint.text = ""; }
                else { _spDCost.text = _secIdx == 0 ? "把鼠标移到法术格上看详情" : "把鼠标移到配方上看详情"; _spDHint.text = ""; }
                if (_spDIcon != null) { _spDIcon.enabled = false; _spDIcon.color = Color.white; }
            }
        }
        catch { }
    }

    int LibMaxScroll()
    {
        if (_sections.Count == 0) return 0;
        var sec = _sections[Mathf.Clamp(_secIdx, 0, _sections.Count - 1)];
        int n = sec.Count();
        if (sec.Layout == "grid") return Mathf.Max(0, Mathf.CeilToInt(n / (float)GridVis) - 1);
        return Mathf.Max(0, n - LibVisRows);
    }

    // 鼠标落在左页第几条（按当前分区的排版：格子 / 清单行）
    int LibHit(Vector2 mp, Camera cam)
    {
        if (_sections.Count == 0) return -1;
        var sec = _sections[Mathf.Clamp(_secIdx, 0, _sections.Count - 1)];
        int n = sec.Count();
        if (sec.Layout == "grid")
        {
            for (int i = 0; i < GridVis; i++)
            {
                if (_spGCell[i] == null || !_spGCell[i].gameObject.activeSelf) continue;
                if (Hit(_spGCell[i], mp, cam)) { int si = _spLibScroll * GridVis + i; if (si < n) return si; break; }
            }
        }
        else
        {
            for (int i = 0; i < LibVisRows; i++)
            {
                if (_spRowRt[i] == null || !_spRowRt[i].gameObject.activeSelf) continue;
                if (Hit(_spRowRt[i], mp, cam)) { int si = _spLibScroll + i; if (si < n) return si; break; }
            }
        }
        return -1;
    }

    void RefreshSpellPage()
    {
        try
        {
            if (_sections.Count == 0) return;
            _secIdx = Mathf.Clamp(_secIdx, 0, _sections.Count - 1);
            var sec = _sections[_secIdx];
            int n = sec.Count();
            bool grid = sec.Layout == "grid";
            for (int s2 = 0; s2 < _secTabBg.Length; s2++)
                if (_secTabBg[s2] != null)
                {
                    bool sel = s2 == _secIdx;
                    if (_secTabNormal != null) { _secTabBg[s2].sprite = sel && _secTabChoosed != null ? _secTabChoosed : _secTabNormal; _secTabBg[s2].color = Color.white; }
                    else _secTabBg[s2].color = sel ? new Color(0.93f, 0.75f, 0.30f, 0.95f) : new Color(0.55f, 0.47f, 0.36f, 1f);
                    if (_secTabTxt[s2] != null) _secTabTxt[s2].color = sel ? new Color(0.42f, 0.26f, 0.08f, 1f) : new Color(0.28f, 0.22f, 0.16f, 1f);
                }
            int maxs = LibMaxScroll();
            _spLibScroll = Mathf.Clamp(_spLibScroll, 0, maxs);
            if (grid)
            {
                for (int i = 0; i < 12; i++) { if (_spRowRt[i] != null && _spRowRt[i].gameObject.activeSelf) _spRowRt[i].gameObject.SetActive(false); if (_spRowLine[i] != null) _spRowLine[i].enabled = false; }
                for (int i = 0; i < GridVis; i++)
                {
                    int si = _spLibScroll * GridVis + i;
                    bool has = si < n;
                    if (_spGCell[i] != null && !_spGCell[i].gameObject.activeSelf) _spGCell[i].gameObject.SetActive(true);   // 空槽也画（原版库存空格照样显示）
                    if (_spGIcon[i] != null)
                    {
                        _spGIcon[i].enabled = has;
                        if (has)
                        {
                            bool dim = sec.IsDimmed != null && sec.IsDimmed(si);
                            _spGIcon[i].sprite = sec.Icon != null ? sec.Icon(si) : null;
                            _spGIcon[i].color = dim ? new Color(0.72f, 0.72f, 0.72f, 0.85f) : Color.white;
                        }
                    }
                    if (_spGFrame[i] != null) _spGFrame[i].enabled = has && ((si == _spSelected) || (si == _spHoverRow));
                }
            }
            else
            {
                for (int i = 0; i < GridVis; i++) if (_spGCell[i] != null && _spGCell[i].gameObject.activeSelf) _spGCell[i].gameObject.SetActive(false);
                for (int i = 0; i < LibVisRows; i++)
                {
                    int si = _spLibScroll + i;
                    bool has = si < n;
                    if (_spRowRt[i] != null && _spRowRt[i].gameObject.activeSelf != has) _spRowRt[i].gameObject.SetActive(has);
                    if (_spRowLine[i] != null) _spRowLine[i].enabled = false;
                    if (!has) continue;
                    bool dim = sec.IsDimmed != null && sec.IsDimmed(si);
                    if (_spRowIcon[i] != null) { _spRowIcon[i].enabled = true; _spRowIcon[i].sprite = sec.Icon != null ? sec.Icon(si) : null; _spRowIcon[i].color = dim ? new Color(0.55f, 0.55f, 0.55f, 0.6f) : Color.white; }
                    if (_spRowTxt[i] != null) { _spRowTxt[i].text = sec.Name != null ? sec.Name(si) : ""; _spRowTxt[i].color = dim ? new Color(0.45f, 0.42f, 0.4f, 1f) : new Color(0f, 0f, 0f, 1f); }
                    if (_spRowBg[i] != null) _spRowBg[i].color = (si == _spSelected) ? new Color(1f, 1f, 1f, 1f) : (si == _spHoverRow ? new Color(1f, 1f, 1f, 0.55f) : new Color(1f, 1f, 1f, 0f));
                }
            }
            if (_spScrollRt != null)
            {
                bool show = maxs > 0;
                if (_spScrollRt.gameObject.activeSelf != show) _spScrollRt.gameObject.SetActive(show);
                if (show && _spScrollHandleRt != null)
                {
                    float f = Mathf.Clamp01(_spLibScroll / (float)maxs);
                    _spScrollHandleRt.anchoredPosition = new Vector2(0f, -11f - 256f * f);
                }
            }
            for (int j = 0; j < 8; j++)
            {
                int si = _slotSpell[j];
                bool hasSp = si >= 0 && IsLearned(si);   // 槽里是未学法术时按空位显示
                if (_spSlotIcon[j] != null) { if (hasSp) { _spSlotIcon[j].enabled = true; _spSlotIcon[j].sprite = LoadSprite(Spells[si].IconFile); _spSlotIcon[j].color = Color.white; } else { _spSlotIcon[j].enabled = false; } }
                if (_spSlotBg[j] != null) _spSlotBg[j].color = (j == _spHoverSlot) ? new Color(0.88f, 0.72f, 0.32f, 1f) : (hasSp ? new Color(0.62f, 0.54f, 0.4f, 1f) : new Color(0.8f, 0.75f, 0.64f, 0.9f));
            }
            if (_spCenterTxt != null) _spCenterTxt.text = "魔力 " + Mathf.FloorToInt(_mana) + "/100";
            SetSpellDetail(_spHoverRow >= 0 ? _spHoverRow : (_spSelected >= 0 ? _spSelected : -1));
        }
        catch { }
    }

    void ScrollLib(int d)
    {
        int ns = Mathf.Clamp(_spLibScroll + d, 0, LibMaxScroll());
        if (ns != _spLibScroll) { _spLibScroll = ns; _spHoverRow = -1; RefreshSpellPage(); }
    }

    void ApplyPageVisibility(GUISheet sheet)
    {
        try
        {
            if (_spPanelOpen && _hiddenKids == null)
            {
                _hiddenKids = new System.Collections.Generic.List<GameObject>();
                for (int i = 0; i < sheet.transform.childCount; i++)
                {
                    var c = sheet.transform.GetChild(i).gameObject;
                    if (c == _spPanelGo) continue;
                    string n = c.name;
                    if (n == "PrimaryMenu" || n == "PrimaryCategoryInfo" || n == "MainBackground" || n == "BackgroundRightSite" || n == "Bariera") continue;
                    if (!c.activeSelf) continue;
                    c.SetActive(false);
                    _hiddenKids.Add(c);
                }
                var am = sheet.ActualManager;
                if (am != null && am.gameObject != null && am.gameObject.activeSelf) { am.gameObject.SetActive(false); _hiddenKids.Add(am.gameObject); }
                L.LogInfo("[Spell] hide kids n=" + _hiddenKids.Count);
            }
            else if (!_spPanelOpen && _hiddenKids != null)
            {
                for (int i = 0; i < _hiddenKids.Count; i++) if (_hiddenKids[i] != null) _hiddenKids[i].SetActive(true);
                _hiddenKids = null;
                L.LogInfo("[Spell] show kids");
            }
        }
        catch (Exception e) { L.LogWarning("[Spell] ApplyPageVisibility: " + e.Message); }
    }

    float _pendingTabT = -1f; Vector2 _pendingTabPos;
    // 根因修复：开书时原版 EventSystem/Canvas/MouseBarrier（全屏不可见 Image）会吃掉第一下点击（原版页签也一样中招）。
    // 这里记住按下那一刻的鼠标位置，接下来若干帧按矩形自己命中主页面签直接切页（开书动画里页签可能还没激活/面板还没就绪）。
    // 幂等：原版 OnPointerClick 若也触发，SetPrimaryCategory 会因「当前已是该页」直接返回。
    void TryPendingTabClick(GUISheet sheet)
    {
        try
        {
            if (Input.GetMouseButtonDown(0)) { _pendingTabT = Time.unscaledTime; _pendingTabPos = Input.mousePosition; }
            if (_pendingTabT < 0f || Time.unscaledTime - _pendingTabT > 0.8f) return;
            if (sheet == null || sheet.primaryMenu == null || sheet.primaryMenu.menuImgs == null) return;
            var pms = sheet.primaryMenu.menuImgs;
            for (int i = 0; i < pms.Length; i++)
            {
                var pmsl = pms[i]; if (pmsl == null || !pmsl.gameObject.activeInHierarchy) continue;
                var pmrt = pmsl.transform.TryCast<RectTransform>(); if (pmrt == null) continue;
                if (!Hit(pmrt, _pendingTabPos, FindCam(pmrt))) continue;
                _pendingTabT = -1f;
                int pcat = (int)pmsl.primaryCategory;
                try
                {
                    var am0 = sheet.actualManager;
                    if (am0 != null && (int)am0.GetPrimaryCategory() == pcat) return;
                    sheet.SetPrimaryCategory((GUISheetBasePrimaryManager.Category)pcat, 0);
                    L.LogInfo("[Spell] manual tab click cat=" + pcat + " active=" + sheet.isActive);
                }
                catch (Exception e1) { L.LogWarning("[Spell] manual tab: " + e1.Message); }
                return;
            }
        }
        catch { }
    }

    void UpdateSpellBook(GUISheet sheet)
    {
        if (!_spUIInit) { BuildSpellBookUI(sheet); if (!_spUIInit) return; }
        NeutralizeMouseBarrier();
        ApplyPageVisibility(sheet);
        if (_spPanelGo != null && _spPanelGo.activeSelf != _spPanelOpen) { _spPanelGo.SetActive(_spPanelOpen); if (_spPanelOpen) RefreshSpellPage(); }
        Vector2 mp = Input.mousePosition;
        Camera cam = _spPanelRt != null ? FindCam(_spPanelRt) : null;
        if (_spPanelOpen)
        {
            int hr = LibHit(mp, cam), hs2 = -1;
            for (int j = 0; j < 8; j++) if (Hit(_spSlotRt[j], mp, cam)) { hs2 = j; break; }
            if (hr != _spHoverRow || hs2 != _spHoverSlot) { _spHoverRow = hr; _spHoverSlot = hs2; RefreshSpellPage(); }
            try
            {
                float wy = Input.mouseScrollDelta.y;
                if (Mathf.Abs(wy) > 0.01f && _spGridRt != null && Hit(_spGridRt, mp, cam)) ScrollLib(wy > 0 ? -1 : 1);
            }
            catch { }
        }
        else if (_spHoverRow != -1 || _spHoverSlot != -1) { _spHoverRow = -1; _spHoverSlot = -1; }
        if (Input.GetMouseButtonDown(0) && _spPanelOpen)
        {
            if (_spArrowUpRt != null && Hit(_spArrowUpRt, mp, cam)) { ScrollLib(-1); L.LogInfo("[Spell] lib scroll " + _spLibScroll); return; }
            if (_spArrowDownRt != null && Hit(_spArrowDownRt, mp, cam)) { ScrollLib(1); L.LogInfo("[Spell] lib scroll " + _spLibScroll); return; }
            for (int s2 = 0; s2 < _secTabRt.Length; s2++)
                if (_secTabRt[s2] != null && Hit(_secTabRt[s2], mp, cam)) { if (_secIdx != s2) { _secIdx = s2; _spLibScroll = 0; _spSelected = -1; _spHoverRow = -1; RefreshSpellPage(); L.LogInfo("[Spell] section -> " + _sections[s2].Id); } return; }
            {
                int hsel = LibHit(mp, cam);
                if (hsel >= 0)
                {
                    var sec = _sections[_secIdx];
                    if (sec.OnClick != null) sec.OnClick(hsel); else _spSelected = (hsel == _spSelected) ? -1 : hsel;
                    RefreshSpellPage(); L.LogInfo("[Spell] page select " + _spSelected); return;
                }
            }
            if (_secIdx == 0) { for (int j = 0; j < 8; j++) if (Hit(_spSlotRt[j], mp, cam)) { PageClickSlot(j); return; } }
        }
    }

    void PageClickSlot(int j)
    {
        if (_spSelected < 0) { if (_slotSpell[j] >= 0) { _slotSpell[j] = -1; SaveState(); RefreshSpellPage(); L.LogInfo("[Spell] page clear slot " + j); } return; }
        if (!IsLearned(_spSelected)) { L.LogInfo("[Spell] page slot blocked (未学) " + Spells[_spSelected].Name); return; }
        int sel = _spSelected, k = -1;
        for (int i = 0; i < 8; i++) if (_slotSpell[i] == sel) { k = i; break; }
        int old = _slotSpell[j];
        _slotSpell[j] = sel;
        if (k >= 0 && k != j) _slotSpell[k] = old;
        SaveState(); RefreshSpellPage();
        L.LogInfo("[Spell] page slot " + j + " <- " + Spells[sel].Name);
        if (_wheelGo != null && _wheelOpen) UpdateWheelVisual();
    }


}
