using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Game;
using Invector.vCharacterController;

namespace HoboAlchemy;

/// <summary>9 种药水的规则型效果（1349 醒酒灵/1350 不明药水走纯数值，不在这里）。
/// 1341 隐身 / 1342 千杯不醉 / 1343 铁胃 / 1344 回光返照 / 1345 猫眼 / 1346 疾风 / 1347 力大无穷 / 1348 幸运星
/// 喝药（Character.ConsumeItem）时启动计时；Tick() 每帧调用。</summary>
public static class PotionEffects
{
    public const float Duration = 90f;
    public const uint Stealth = 1341, Sober = 1342, IronStomach = 1343, LastBreath = 1344, CatEye = 1345, Gale = 1346, Mighty = 1347, Lucky = 1348, Spirit = 1351, TrueInvis = 1352;

    static readonly Dictionary<uint, float> _until = new Dictionary<uint, float>();
    static float _capBoost; static bool _lightSaved; static Color _origLight;
    static vThirdPersonController _galeCtrl; static float _galeWalk, _galeRun, _galeSprint;
    static float _baseIllness, _baseTox;

    public static bool Active(uint id) => _until.TryGetValue(id, out var t) && Time.time < t;

    public static void OnConsumed(uint id)
    {
        if (id < Stealth || id > TrueInvis) return;  // 1349/1350 走纯数值；1351 降灵药
        _until[id] = Time.time + Duration;
        AlchemyPlugin.L.LogInfo("[Alchemy] potion effect ON #" + id + " for " + Duration + "s");
        try
        {
            if (id == Mighty) { Character.Instance.capacity.ChangeBaseValue(30f, false); _capBoost += 30f; }
            if (id == CatEye) { if (!_lightSaved) { _origLight = RenderSettings.ambientLight; _lightSaved = true; } RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.60f); }
            if (id == IronStomach) { _baseIllness = Character.Instance.illness.GetValue(); _baseTox = Character.Instance.toxicity.GetValue(); }
            if (id == Gale) { var c = UnityEngine.Object.FindObjectOfType<vThirdPersonController>(); if (c != null) { _galeCtrl = c; var fs = c.freeSpeed; _galeWalk = fs.walkSpeed; _galeRun = fs.runningSpeed; _galeSprint = fs.sprintSpeed; fs.walkSpeed = _galeWalk * 1.35f; fs.runningSpeed = _galeRun * 1.35f; fs.sprintSpeed = _galeSprint * 1.35f; AlchemyPlugin.L.LogInfo("[Alchemy] 疾风 speed x1.35 walk=" + fs.walkSpeed + " run=" + fs.runningSpeed + " sprint=" + fs.sprintSpeed); } }
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] potion start err: " + e.Message); }
    }

    public static void Tick()
    {
        // 到期
        if (_until.Count > 0)
        {
            var expired = new List<uint>();
            foreach (var kv in _until) if (Time.time >= kv.Value) expired.Add(kv.Key);
            foreach (var id in expired)
            {
                _until.Remove(id);
                AlchemyPlugin.L.LogInfo("[Alchemy] potion effect OFF #" + id);
                try
                {
                    if (id == Mighty && _capBoost > 0f) { Character.Instance.capacity.ChangeBaseValue(-_capBoost, false); _capBoost = 0f; }
                    if (id == CatEye && _lightSaved) { RenderSettings.ambientLight = _origLight; _lightSaved = false; }
                    if (id == Gale && _galeCtrl != null && _galeWalk > 0f) { var fs = _galeCtrl.freeSpeed; fs.walkSpeed = _galeWalk; fs.runningSpeed = _galeRun; fs.sprintSpeed = _galeSprint; _galeWalk = 0f; _galeCtrl = null; AlchemyPlugin.L.LogInfo("[Alchemy] 疾风 speed restored"); }
                }
                catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] potion end err: " + e.Message); }
            }
        }
        try
        {
            // 1342 千杯不醉：醉意压回 0
            if (Active(Sober))
            {
                var al = Character.Instance.alcohol;
                float v = al.GetValue();
                if (v > 0.01f) al.ChangeBaseValue(-v, false);
            }
            // 1343 铁胃：疾病/毒性不回涨（回到服药时的基线）
            if (Active(IronStomach))
            {
                var il = Character.Instance.illness; float iv = il.GetValue();
                if (iv > _baseIllness + 0.01f) il.ChangeBaseValue(_baseIllness - iv, false);
                var tx = Character.Instance.toxicity; float tv = tx.GetValue();
                if (tv > _baseTox + 0.01f) tx.ChangeBaseValue(_baseTox - tv, false);
            }
            // 1345 猫眼：保持环境光
            if (Active(CatEye) && _lightSaved) RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.60f);
            SpiritTick();
            LuckyTick();
            InvisTick();
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] potion tick err: " + e.Message); }
    }

    /// <summary>回光返照：被 Character.Die() 调到时若生效中 → 消耗掉效果、把血补回一点、拦下这次死亡。</summary>
    public static bool TryLastBreath(Character ch)
    {
        if (!Active(LastBreath)) return false;
        _until.Remove(LastBreath);
        try { var h = ch.health; float v = h.GetValue(); if (v <= 0f) h.ChangeBaseValue(15f - v, false); } catch { }
        AlchemyPlugin.L.LogInfo("[Alchemy] 回光返照 triggered -> death blocked");
        return true;
    }

    // 降灵药 1351：小游戏生效中 → 自动以 excellent 结束
    static float _spiritNext;
    public static void SpiritTick()
    {
        if (!Active(Spirit) || Time.time < _spiritNext) return;
        _spiritNext = Time.time + 0.5f;
        try
        {
            var mg = UI.MiniGameContent.LastActiveMinigame;
            if (mg != null) { mg.TryStopMinigame(UI.MiniGameContent.Result.excellent); AlchemyPlugin.L.LogInfo("[Alchemy] 降灵药 auto-QTE -> excellent"); }
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] spirit tick err: " + e.Message); }
    }

    // 所有垃圾桶（RubbishBin 不是 UnityEngine.Object，不能用 FindObjectsOfType；走 NetSyncManagerLocker.Instance.allLockers）
    public static List<Game.RubbishBin> AllBins()
    {
        var res = new List<Game.RubbishBin>();
        try
        {
            var ns = Core.Net.NetSyncManagerLocker.Instance;
            if (ns == null) return res;
            var all = ns.allLockers;
            if (all == null) return res;
            foreach (var kv in all)
            {
                var l = kv.Value; if (l == null) continue;
                var b = l.TryCast<Game.RubbishBin>();
                if (b != null) res.Add(b);
            }
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] all bins err: " + e.Message); }
        return res;
    }

    // 幸运星 1348：扫到的垃圾桶，garbages 砍掉 1/3（COUNTGARBAGES 同步），每只桶只处理一次
    static readonly HashSet<long> _luckyTrimmed = new HashSet<long>();
    static float _luckyNext;
    public static void LuckyTick()
    {
        if (!Active(Lucky) || Time.time < _luckyNext) return;
        _luckyNext = Time.time + 1.0f;
        try
        {
            var bins = AllBins();
            foreach (var b in bins)
            {
                if (b == null) continue;
                long id = b.Pointer.ToInt64();
                if (_luckyTrimmed.Contains(id)) continue;
                _luckyTrimmed.Add(id);
                var g = b.garbages; if (g == null) continue;
                int n = g.Count; int remove = n / 3;
                for (int i = 0; i < remove; i++) g.RemoveAt(g.Count - 1);
                try { b.COUNTGARBAGES = g.Count; } catch { }
                AlchemyPlugin.L.LogInfo("[Alchemy] 幸运星 trash trimmed " + n + " -> " + g.Count);
            }
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] lucky tick err: " + e.Message); }
    }

    // 幸运星 1348：垃圾桶生成时把 shrapnels（扎手/臭的坏格）砍掉 2/3 → 手气好一点
    public static void LuckyTrimShrapnels(Game.RubbishBin b)
    {
        if (!Active(Lucky) || b == null) return;
        try
        {
            var sh = b.shrapnels;
            if (sh == null) return;
            int n = sh.Count; if (n <= 0) return;
            int keep = n / 3;
            for (int i = sh.Count - 1; i >= keep; i--) sh.RemoveAt(i);
            try { b.COUNTSHRAPNELS = (uint)sh.Count; } catch { }
            try { b.GenerateGarbages(); } catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] lucky regen garbages err: " + e.Message); }
            AlchemyPlugin.L.LogInfo("[Alchemy] 幸运星 shrapnels " + n + " -> " + sh.Count);
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] lucky shrapnel err: " + e.Message); }
    }

    // 1352 隐着身子：偷窃小游戏滑条快掉到 0（要 bad 被抓）时把滑条抬回去 → 不限时
    static float _invisNext;
    public static void InvisTick()
    {
        if (!Active(TrueInvis) || Time.time < _invisNext) return;
        _invisNext = Time.time + 0.2f;
        try
        {
            var mg = UI.MiniGameContent.LastActiveMinigame;
            if (mg != null && (((int)mg.gameType) == 9 || ((int)mg.gameType) == 15) && mg.mySlider != null)  // 9=stealingRand 15=stealing100
            {
                if (mg.mySlider.value < 0.25f) { mg.mySlider.value = 0.6f; AlchemyPlugin.L.LogInfo("[Alchemy] 隐身: minigame slider reset -> 0.6"); }
            }
            // 这个版本偷窃是嵌在选物表里的 NPCStealSlider：把倒计时顶回上限 → 不限时
            var cv = UI.GUIManager.Instance != null ? UI.GUIManager.Instance.GUIConversation : null;
            var op = cv != null ? cv.opportunityManager : null;
            var tb = op != null ? op.scrollItemTable : null;
            if (tb != null && tb.isStealGame && tb.stealSlider != null && tb.stealSlider.gameObject.activeInHierarchy)
            {
                float mx = tb.stealSlider.maxCountSeconds;
                if (mx > 0f && tb.stealSlider.actualValueRS < mx * 0.7f)
                {
                    tb.stealSlider.actualValueRS = mx;
                    AlchemyPlugin.L.LogInfo("[Alchemy] 隐身: stealSlider reset -> " + mx);
                }
            }
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] invis tick err: " + e.Message); }
    }

    // 1352 隐身药水：对话一开就跳到偷窃选物（直接调 GUIConversationOpportunityManager.ShowOpportunity，不经过对话）
    public static void TryJumpToSteal(UI.GUIConversationManager conv)
    {
        if (!Active(TrueInvis)) return;
        var ac = conv != null ? conv.activeConversation : null;
        if (ac == null) { AlchemyPlugin.L.LogInfo("[Alchemy] 隐身: activeConversation null"); return; }
        FMC_Option opt = FindStealOption(ac.currentOptions);
        if (opt == null)
        {
            try { var map = ConversationManager.actualConversationTree; if (map != null) opt = FindStealOption(map.opts); } catch { }
        }
        int gt = 9;  // stealingRand
        if (opt != null) { gt = (int)opt.gameType; ac.currentNodeGameOption = opt; }
        try
        {
            var op = conv.opportunityManager;
            if (op == null) { AlchemyPlugin.L.LogInfo("[Alchemy] 隐身: opportunityManager null"); return; }
            try { conv.reactionManager.Hide(); } catch { }
            op.ShowOpportunity((UI.MiniGameContent.GameType)gt);
            AlchemyPlugin.L.LogInfo("[Alchemy] 隐身 -> 直接跳到偷窃选物 type=" + gt + " items=" + (op.possibleItems != null ? op.possibleItems.Count : -1) + " active=" + op.gameObject.activeInHierarchy);
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] 隐身 跳偷窃 err: " + e.Message); }
    }

    static FMC_Option FindStealOption(Il2CppSystem.Collections.Generic.List<FMC_Option> opts)
    {
        if (opts == null) return null;
        try
        {
            for (int i = 0; i < opts.Count; i++)
            {
                var o = opts[i]; if (o == null) continue;
                int gt = (int)o.gameType;
                if (gt == 9 || gt == 15) return o;  // stealingRand / stealing100
            }
        }
        catch { }
        return null;
    }

    public static string Status()
    {
        var parts = new List<string>();
        foreach (var kv in _until) if (Time.time < kv.Value) parts.Add("#" + kv.Key + " " + (int)(kv.Value - Time.time) + "s");
        return parts.Count == 0 ? "none" : string.Join(", ", parts);
    }
}

[HarmonyPatch(typeof(Character), "ConsumeItem", new Type[] { typeof(uint) })]
static class PatchConsumeItemId
{
    static void Postfix(uint itemID) { try { PotionEffects.OnConsumed(itemID); } catch { } }
}

[HarmonyPatch(typeof(Character), "ConsumeItem", new Type[] { typeof(Consumable) })]
static class PatchConsumeItemObj
{
    static void Postfix(Consumable consItem) { try { if (consItem != null) PotionEffects.OnConsumed(consItem.id); } catch { } }
}

[HarmonyPatch(typeof(Character), "Die")]
static class PatchDie
{
    static bool Prefix(Character __instance)
    {
        try { if (PotionEffects.TryLastBreath(__instance)) return false; } catch { }
        return true;
    }
}

[HarmonyPatch(typeof(UI.MiniGameContent), "TryStopMinigame")]
static class PatchMinigameStop
{
    static void Prefix(ref UI.MiniGameContent.Result __0)
    {
        try
        {
            if (PotionEffects.Active(PotionEffects.Spirit)) __0 = UI.MiniGameContent.Result.excellent;
            else if (PotionEffects.Active(PotionEffects.Lucky) && __0 == UI.MiniGameContent.Result.good) __0 = UI.MiniGameContent.Result.excellent;  // 幸运星：good→excellent
        }
        catch { }
    }
}

// 1341 没味的药水 / 1352 隐身药水：偷窃小游戏结果 bad（原版 = 被抓/被当贼）在生效期间改成 good，失手也不会被当成贼
[HarmonyPatch(typeof(UI.GUIConversationManager.MinigameConversationListener), "OnMiniGameResult")]
static class PatchMiniGameResult
{
    static void Prefix(UI.GUIConversationManager.MinigameConversationListener __instance, ref UI.MiniGameContent.Result result)
    {
        try
        {
            if (__instance != null && __instance.myType == Skill.Type.Stealing && result == UI.MiniGameContent.Result.bad && (PotionEffects.Active(PotionEffects.Stealth) || PotionEffects.Active(PotionEffects.TrueInvis)))
            {
                result = UI.MiniGameContent.Result.good;
                AlchemyPlugin.L.LogInfo("[Alchemy] 隐身: 偷窃 bad -> good");
            }
        }
        catch { }
    }
}

// 1341 / 1352：这个版本的偷窃是选物表里的倒计时滑条，滑条归零时 MoveNextFromStealing(true) 判失手；生效期间把失手翻成不算失手
[HarmonyPatch(typeof(UI.GUIConversationOpportunityScrollItemTable), "MoveNextFromStealing")]
static class PatchStealSliderFail
{
    static void Prefix(ref bool __0)
    {
        try
        {
            if (__0 && (PotionEffects.Active(PotionEffects.Stealth) || PotionEffects.Active(PotionEffects.TrueInvis)))
            {
                __0 = false;
                AlchemyPlugin.L.LogInfo("[Alchemy] 隐身: 偷窃失手 -> 不算失手");
            }
        }
        catch { }
    }
}

// 1352 隐身药水（真隐身）：对话一开就直接跳到偷窃选物界面（绕过对话树）
[HarmonyPatch(typeof(UI.GUIConversationManager), "StartConversation")]
static class PatchStartConversation
{
    static void Postfix(UI.GUIConversationManager __instance, bool __result)
    {
        try { if (PotionEffects.Active(PotionEffects.TrueInvis)) { AlchemyPlugin.L.LogInfo("[Alchemy] StartConversation result=" + __result + " fx=" + PotionEffects.Status()); if (__result) PotionEffects.TryJumpToSteal(__instance); } }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] startconv postfix err: " + e.Message); }
    }
}

// 幸运星 1348：垃圾桶生成（RubbishBin.Generate）后把坏格 shrapnels 砍掉 2/3
[HarmonyPatch(typeof(Game.RubbishBin), "Generate")]
static class PatchRubbishGenerate
{
    static void Postfix(Game.RubbishBin __instance)
    {
        try { PotionEffects.LuckyTrimShrapnels(__instance); } catch { }
    }
}

// 1341 没味的药水（心理隐身）：NPC 懒得理你 —— 对话里惹怒/冒犯带来的耐心下降、声望下降、变生气都无视
[HarmonyPatch(typeof(Game.ConversationActive), "ChangePatiencePoints")]
static class PatchStealthPatience
{
    static bool Prefix(int value)
    {
        try { if (value < 0 && PotionEffects.Active(PotionEffects.Stealth)) { AlchemyPlugin.L.LogInfo("[Alchemy] 心理隐身: 无视耐心 -" + (-value)); return false; } } catch { }
        return true;
    }
}

[HarmonyPatch(typeof(Game.ConversationActive), "ChangeReputation")]
static class PatchStealthReputation
{
    static bool Prefix(int val)
    {
        try { if (val < 0 && PotionEffects.Active(PotionEffects.Stealth)) { AlchemyPlugin.L.LogInfo("[Alchemy] 心理隐身: 无视声望 " + val); return false; } } catch { }
        return true;
    }
}

[HarmonyPatch(typeof(Game.ConversationActive), "ChangeAngry")]
static class PatchStealthAngry
{
    static bool Prefix(bool _angry)
    {
        try { if (_angry && PotionEffects.Active(PotionEffects.Stealth)) { AlchemyPlugin.L.LogInfo("[Alchemy] 心理隐身: 无视惹怒"); return false; } } catch { }
        return true;
    }
}

[HarmonyPatch(typeof(Game.ConversationActive), "ChangeBullied")]
static class PatchStealthBullied
{
    static bool Prefix(bool _bullied)
    {
        try { if (_bullied && PotionEffects.Active(PotionEffects.Stealth)) { AlchemyPlugin.L.LogInfo("[Alchemy] 心理隐身: 无视被欺负"); return false; } } catch { }
        return true;
    }
}
