using System;
using Il2CppSystem.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UI;
using HarmonyLib;

namespace HoboSpellbook;

// 原版书本「神秘」页的页管理器：由 GUISheet 的页签系统调用 Choose/Unchoose/OnUpdate。
// 借壳：普通书页里 Trade(9) 类目不显示（它的页签按钮是隐藏的）→ 把它那个隐藏页签挪过来当「神秘」页签，
// 把 sheet.tradeManager 换成我们这个子类（GUISheetTrade → 类型匹配），GetManagerFromPrimaryCategory(9) 就返回我们。
// 全程不改原版 switch，也不需要派生 GUISheetBasePrimaryManager 直接子类。
public class MysticPageManager : GUISheetTrade
{
    public static SpellBehaviour Owner;
    public static MysticPageManager Instance;
    public const int MysticCategory = 9;   // 原版 Category.Trade（普通书页里不显示，且极少被特判）

    public MysticPageManager(IntPtr ptr) : base(ptr) { }

    public override void OnAwake() { Instance = this; }
    public override bool OnUpdate() { if (Owner != null) Owner.TickMysticPage(); return false; }
    public override void Load() { }
    public override GUISheetBasePrimaryManager.Category GetPrimaryCategory() { return (GUISheetBasePrimaryManager.Category)MysticCategory; }
    public override void Choose() { Instance = this; SpellbookPlugin.L.LogInfo("[Spell] Mgr.Choose"); if (Owner != null) Owner.ShowMysticPage(true); }
    public override void Unchoose() { SpellbookPlugin.L.LogInfo("[Spell] Mgr.Unchoose"); if (Owner != null) Owner.ShowMysticPage(false); }
    // 原版 secondaryMenuImageScroll.InitMenu(manager) 会拿子类目去字典里查槽位：空列表/不存在的 key 会炸。借 DeathShop 的子类目 Shop_DeathItems(1)（它的槽位在场景里一定存在）。
    public override List<GUISheetBasePrimaryManager.SubCategory> GetSubcategories()
    {
        var l = new List<GUISheetBasePrimaryManager.SubCategory>();
        l.Add(GUISheetBasePrimaryManager.SubCategory.Shop_DeathItems);
        return l;
    }
    public override void SetSecondaryCategory(int newIndex) { }
    public override IGUISelectableArea GetRightAreaForInventory() { return null; }
    public override void OnUnchoose() { }
}

// 标题文本：GUISheet.SetPrimaryCategory 末尾写 nameCategoryTxt.text = StringsManager.Get_GUISheet_CategoryName(actualManager.GetPrimaryCategory())
// 我们的页用的是 Trade(9) 类目 → 后置补丁把它改成「神秘」。
[HarmonyPatch(typeof(Core.Strings.StringsManager), "Get_GUISheet_CategoryName")]
public static class PatchCategoryName
{
    public static void Postfix(GUISheetBasePrimaryManager.Category category, ref string __result)
    {
        if ((int)category == MysticPageManager.MysticCategory) __result = "神秘";
    }
}

// GUISheetPrimaryMenu.InitMenu(shownCategories)：普通书页的类目数组里不含 9。
// 后置补丁：把 9 追加进数组（仅当该数组含 Inv(3) 的普通书页），同步 GUISheet.actualPrimCategories，再调一次 InitMenu 让隐藏的 Trade 页签亮出来。
[HarmonyPatch(typeof(GUISheetPrimaryMenu), "InitMenu")]
public static class PatchInitMenu
{
    public static void Postfix(GUISheetPrimaryMenu __instance, Il2CppStructArray<GUISheetBasePrimaryManager.Category> shownCategories)
    {
        try
        {
            if (shownCategories == null) return;
            int n = shownCategories.Length;
            bool normal = false;
            for (int i = 0; i < n; i++) { int c = (int)shownCategories[i]; if (c == MysticPageManager.MysticCategory) return; if (c == 3) normal = true; }
            if (!normal) return;
            var arr = new Il2CppStructArray<GUISheetBasePrimaryManager.Category>(n + 1);
            for (int i = 0; i < n; i++) arr[i] = shownCategories[i];
            arr[n] = (GUISheetBasePrimaryManager.Category)MysticPageManager.MysticCategory;
            var gm = GUIManager.Instance; var sheet = gm != null ? gm.gUISheet : null;
            if (sheet != null) sheet.actualPrimCategories = arr;
            __instance.InitMenu(arr);
        }
        catch (Exception ex) { SpellbookPlugin.L.LogWarning("[Spell] PatchInitMenu: " + ex.Message); }
    }
}


// 诊断：页签点击有没有进到 OnPointerClick（排查「库存页直接点神秘偶尔没反应」）
[HarmonyPatch(typeof(GUISheetPrimaryMenuSlot), "OnPointerClick")]
static class PatchSlotClickLog
{
    static void Prefix(GUISheetPrimaryMenuSlot __instance)
    {
        try { SpellbookPlugin.L.LogInfo("[Spell] tab click cat=" + (int)__instance.primaryCategory); } catch { }
    }
}

// 二级页签/副标题文案（v2.83 小 RE）：原版查 StringsManager.Get_GUISheetSecMenu(SubCategory) 拿子类目名，
// 由 GUISheet.OnSetSecondaryCategory 写进标题牌下的 tmp_SubcategoryDescrTxt（"· 名字 ·"）。
// 我们的页借的是占位子类目 Shop_DeathItems（只有它的槽位一定在 NormalSecondaryMenu 字典里）——
// 现在神秘页把 NormalSecondaryMenu 整块藏了，单子类目时原版也不显示副标题，所以这名平时看不到；
// 仍然兜个后置补丁：当当前页是我们的神秘页时，把它换成我们自己的文案，任何路径都不会露馅。
[HarmonyPatch(typeof(Core.Strings.StringsManager), "Get_GUISheetSecMenu")]
public static class PatchSecMenuName
{
    public const string MysticSubLabel = "法术";
    public static void Postfix(GUISheetBasePrimaryManager.SubCategory subCategory, ref string __result)
    {
        if (subCategory != GUISheetBasePrimaryManager.SubCategory.Shop_DeathItems) return;
        try
        {
            var gm = GUIManager.Instance; var sheet = gm != null ? gm.gUISheet : null;
            var am = sheet != null ? sheet.actualManager : null;
            if (am != null && (int)am.GetPrimaryCategory() == MysticPageManager.MysticCategory) __result = MysticSubLabel;
        }
        catch { }
    }
}
