using System;
using System.Collections.Generic;
using UnityEngine;
using Game;
using HarmonyLib;

namespace HoboAlchemy;

/// <summary>《克拉肯之后》原版补全——三天通缉：
/// 玩家把莫伊泽那批克拉肯给了费伦茨（MoiserZasilkaNedorucena=1）→ 莫伊泽翻脸。
/// Day 1–3：① 街头只要被警察看见（15m 内）就找借口抓进监狱（原版 prison 机制）；② 每天第一次上街被莫伊泽的打手揍一顿。
/// Day 4 起：UB_KK_MoiserOpen=1，莫伊泽同意见面（对话由 HoboEX 的 JSON 选项接）。
/// 状态全存 GlobalNum/GlobalBool：UB_KKStartDay（起始日）、UB_KKThugDay（哪天已打过）、UB_KK_Bounty、UB_KK_MoiserOpen、UB_KK_Done。</summary>
public static class KrakenAfter
{
    const float CheckInterval = 0.5f;
    const float PoliceRadius = 15f;
    const float RearmAfterRelease = 20f;   // 出狱后 20 秒内不再抓（免得站狱门口连抓）
    static float _next;
    static float _releaseAt = -999f;
    static bool _wasInPrison;
    static readonly List<Game.ITalkable> _police = new List<Game.ITalkable>();
    static float _nextScan;

    static readonly string[] PoliceArch = {
        "Specific_PorucikHajek", "NPC_M_PolicajtUniversal", "Specific_NPC_PolicajtRukavicka",
        "Inside_PolicistaVeSluzbe", "Specific_MartinSoucek", "Specific_PolicistaKvapil" };

    static int GB(string k) { try { return Character.Instance.GetGlobalBool(k); } catch { return 0; } }
    static void SetGB(string k, int v)
    {
        try
        {
            var ch = Character.Instance;
            ch.ChangeGlobalBool(k, v, true);
            if (ch.GetGlobalBool(k) != v)
            {
                var d = ch.GlobalBools;
                if (d != null) { if (d.ContainsKey(k)) d[k] = v; else d.Add(k, v); }
            }
            int chk = ch.GetGlobalBool(k);
            if (chk != v) AlchemyPlugin.L.LogWarning("[Alchemy] KK SetGB " + k + "=" + v + " -> read " + chk);
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] KK SetGB err " + k + ": " + e.Message); }
    }
    static int GN(string k) { try { return Character.Instance.GetGlobalNum(k); } catch { return 0; } }
    static void SetGN(string k, int v)
    {
        try
        {
            var ch = Character.Instance;
            ch.SetGlobalNum(k, v, true);
            if (ch.GetGlobalNum(k) != v)
            {
                var d = ch.GlobalNums;
                if (d != null) { if (d.ContainsKey(k)) d[k] = v; else d.Add(k, v); }
            }
            int chk = ch.GetGlobalNum(k);
            if (chk != v) AlchemyPlugin.L.LogWarning("[Alchemy] KK SetGN " + k + "=" + v + " -> read " + chk);
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] KK SetGN err " + k + ": " + e.Message); }
    }

    public static bool IsPolice(string arch)
    {
        if (string.IsNullOrEmpty(arch)) return false;
        for (int i = 0; i < PoliceArch.Length; i++) if (arch == PoliceArch[i]) return true;
        return false;
    }

    public static int Day() { try { return GameTime.instance != null ? GameTime.instance.dayOfTime24 : 0; } catch { return 0; } }
    public static int DayOffset() { if (GB("UB_KK_Bounty") == 0) return -1; return Day() - GN("UB_KKStartDay"); }

    public static void SetStartDay(int d) { SetGN("UB_KKStartDay", d); }


    // 莫伊泽线（你把克拉肯送到了：MoiserZasilkaDorucena=1）→ 两天后「那批货成了」UB_MK_Open=1
    static void MoiserLineTick()
    {
        if (GB("UB_MK_Done") != 0) return;
        if (GB("MoiserZasilkaDorucena") == 0) return;
        int day = Day(); if (day <= 0) return;
        int s = GN("UB_MK_StartDay");
        if (s == 0) { SetGN("UB_MK_StartDay", day); return; }
        if (GB("UB_MK_Open") != 0) return;
        if (day - s >= 2)
        {
            SetGB("UB_MK_Open", 1);
            try { Game.HBT_QuestManager.StartQuestFromReward("UB_MK_Goods"); } catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] MK start quest err: " + e.Message); }
            AlchemyPlugin.L.LogInfo("[Alchemy] MK 莫伊泽线：两天后那批货成了 (UB_MK_Open=1)");
        }
    }

    public static string MoiserState()
    {
        return "mk: dorucena=" + GB("MoiserZasilkaDorucena") + " start=" + GN("UB_MK_StartDay") + " open=" + GB("UB_MK_Open")
            + " done=" + GB("UB_MK_Done") + " courier=" + GB("UB_MK_Courier") + " pkg=" + GB("UB_MK_Pkg")
            + " trip=" + GN("UB_MK_Trip") + " above=" + GB("UB_MK_Above");
    }
    public static void ForceMoiserOpen() { SetGB("UB_MK_Open", 1); }

    public static void ForceShare()
    {
        SetGB("UB_KK_Share", 1);
        SetGN("UB_KK_ShareDay", Math.Max(0, Day() - 1));
    }
    public static void ForceStart(int off) { SetGN("UB_KKStartDay", Day() - off); SetGB("UB_KK_Bounty", 1); }
    public static void StopBounty() { SetGB("UB_KK_Done", 1); }


    // 分账协议（UB_KK_Share=1）：每天结算一次，150 克朗进账（离线最多补到 7 天）
    static void ShareDividend()
    {
        if (GB("UB_KK_Share") == 0) return;
        int day = Day(); if (day <= 0) return;
        int last = GN("UB_KK_ShareDay");
        if (last == 0) last = day - 1;   // 刚签下来的第一天：先结一天
        if (day <= last) return;
        int days = day - last; if (days > 7) days = 7;
        int amount = 150 * days;
        try
        {
            var ch = Character.Instance;
            ch.ChangeGlobalNum("CASH", amount, true);
            SetGN("UB_KK_ShareDay", day);
            try { UI.BigNotificationManager.ShowText("UB_KK_SHARE", "分账到账了：+" + amount + " 克朗"); } catch { }
            AlchemyPlugin.L.LogInfo("[Alchemy] KK 分账到账 +" + amount + " 克朗 (days=" + days + ")");
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] KK share err: " + e.Message); }
    }

    public static string State()
    {
        var pm = PlayerManager.Instance;
        string loc = pm != null ? ((int)pm.location).ToString() : "?";
        int pol = 0; try { pol = _police.Count; } catch { }
        return "day=" + Day() + " start=" + GN("UB_KKStartDay") + " off=" + DayOffset()
            + " ned=" + GB("MoiserZasilkaNedorucena") + " bounty=" + GB("UB_KK_Bounty") + " open=" + GB("UB_KK_MoiserOpen")
            + " done=" + GB("UB_KK_Done") + " thugDay=" + GN("UB_KK_ThugDay") + " loc=" + loc + " policeCached=" + pol;
    }

    public static void Tick()
    {
        if (Time.time < _next) return;
        _next = Time.time + CheckInterval;
        try
        {
            ShareDividend();
            MoiserLineTick();
            // 启动检测：拿到克拉肯给了费伦茨（Nedorucena=1），还没结束
            if (GB("UB_KK_Done") == 0 && GB("MoiserZasilkaNedorucena") != 0 && GB("UB_KK_Bounty") == 0)
            {
                int d0 = Day();
                if (d0 > 0)
                {
                    SetGN("UB_KKStartDay", d0);
                    SetGB("UB_KK_Bounty", 1);
                    try { Game.HBT_QuestManager.StartQuestFromReward("UB_KK_Bounty"); } catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] KK start quest err: " + e.Message); }
                    AlchemyPlugin.L.LogInfo("[Alchemy] KK 三天通缉开始 day=" + d0);
                }
            }
            if (GB("UB_KK_Bounty") == 0 || GB("UB_KK_Done") != 0) return;

            int off = DayOffset();
            if (off < 0) return;
            if (off > 3)
            {
                if (GB("UB_KK_MoiserOpen") == 0)
                {
                    SetGB("UB_KK_MoiserOpen", 1);
                    AlchemyPlugin.L.LogInfo("[Alchemy] KK 三天已过 -> 莫伊泽同意见面 (UB_KK_MoiserOpen=1)");
                }
                return;
            }
            if (off <= 0) return;

            var pm = PlayerManager.Instance; if (pm == null) return;
            int loc = (int)pm.location;
            bool inPrison = loc == 1;            // MapLocation.Location.Prison
            bool onStreet = loc == 0;            // NULL = 街上
            if (inPrison) { _wasInPrison = true; return; }
            if (_wasInPrison) { _wasInPrison = false; _releaseAt = Time.time; }

            if (!onStreet) return;

            // 打手：每天第一次上街揍一顿
            int day = Day();
            if (GN("UB_KK_ThugDay") != day)
            {
                SetGN("UB_KK_ThugDay", day);
                ThugBeat();
            }

            // 警察：街上被看见就逮（出狱后 20 秒内不再抓）
            if (Time.time - _releaseAt > RearmAfterRelease && PoliceNearby(PoliceRadius))
            {
                AlchemyPlugin.L.LogInfo("[Alchemy] KK 警察在街上看见主角 -> 逮捕");
                Arrest();
            }
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] KK tick err: " + e.Message); }
    }

    static bool PoliceNearby(float radius)
    {
        if (Time.time >= _nextScan)
        {
            _nextScan = Time.time + 3f;
            _police.Clear();
            try
            {
                var all = UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.MonoBehaviour>());
                if (all != null)
                {
                    for (int i = 0; i < all.Length; i++)
                    {
                        var mb = all[i]; if (mb == null) continue;
                        Game.ITalkable tk = null;
                        try { tk = mb.TryCast<Game.ITalkable>(); } catch { }
                        if (tk == null) continue;
                        string nm = ""; try { nm = tk.Archetype().ToString(); } catch { }
                        if (IsPolice(nm)) _police.Add(tk);
                    }
                }
            }
            catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] KK scan err: " + e.Message); }
        }
        if (_police.Count == 0) return false;
        Vector3 me;
        try { me = Character.Instance.transform.position; } catch { return false; }
        float r2 = radius * radius;
        for (int i = 0; i < _police.Count; i++)
        {
            var tk = _police[i]; if (tk == null) continue;
            try
            {
                var go = tk.GetGameObject();
                if (go == null) continue;
                if ((go.transform.position - me).sqrMagnitude <= r2) return true;
            }
            catch { }
        }
        return false;
    }

    public static void Arrest()
    {
        var ch = Character.Instance;
        try { UI.BigNotificationManager.ShowText("UB_KK_ARREST", "警察把你拦下了：「那批克拉肯，是你偷的吧。」"); } catch { }
        try
        {
            if (ch.prisonTimer != null) ch.StopCoroutine(ch.prisonTimer);
            ch.currentCrimeType = Character.CrimeType.Medium;
            var cfg = GameConfiguration.goldenConfig;
            int secs = cfg != null ? cfg.timeInPrisonMedium_RS : 120;
            ch.portFromPrison.timer = secs;
            try { ch.morale.ChangeBaseValue(cfg.moraleInPrisonMedium, true); } catch { }
            try { ch.grit.ChangeBaseValue(-ch.grit.GetValue(), true); } catch { }
            ch.prisonTimer = ch.StartCoroutine(ch.PrisonTimer());
            PlayerManager.Instance.ChangeLocation(MapLocation.Location.Prison, false);
            AlchemyPlugin.L.LogInfo("[Alchemy] KK 逮捕 -> 监狱 " + secs + "s");
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] KK arrest err: " + e.Message); }
    }

    public static void ThugBeat()
    {
        var ch = Character.Instance;
        try { UI.BigNotificationManager.ShowText("UB_KK_THUG", "莫伊泽的打手把你堵在巷子里揍了一顿。"); } catch { }
        try
        {
            var hp = ch.health; float cur = hp.GetValue();
            float loss = Math.Min(25f, Math.Max(0f, cur - 5f));
            if (loss > 0f) hp.ChangeBaseValue(-loss, true);
            AlchemyPlugin.L.LogInfo("[Alchemy] KK 打手揍了一顿 hp -" + loss);
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] KK thug hp err: " + e.Message); }
        try
        {
            int cash = 0; try { cash = ch.cash; } catch { }
            int take = Math.Min(200, Math.Max(0, cash));
            if (take > 0) ch.ChangeGlobalNum("CASH", -take, true);
            AlchemyPlugin.L.LogInfo("[Alchemy] KK 打手拿走 " + take + " 克朗");
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] KK thug cash err: " + e.Message); }
    }

    // 皮条客线前置：统计原版《罪犯的娱乐活动》FetchSlapky（帮莱奥什找姑娘）完成次数 → GlobalNum UB_PG_SlapkyDone
    public static int SlapkyDone() { return GN("UB_PG_SlapkyDone"); }
    public static void OnSlapkyDone()
    {
        int n = GN("UB_PG_SlapkyDone") + 1;
        SetGN("UB_PG_SlapkyDone", n);
        AlchemyPlugin.L.LogInfo("[Alchemy] FetchSlapky 完成次数 -> " + n);
    }
}

// 原版 FetchSlapky 每次成功完成 → 记一次（QuestFinal_MakeItDone 是通关收尾的静态入口）
[HarmonyPatch(typeof(Game.HBT_QuestManager), "QuestFinal_MakeItDone")]
static class PatchFetchSlapkyDone
{
    static void Prefix(Game.HBT_QuestInfo __0, bool __1)
    {
        try
        {
            if (!__1 || __0 == null || __0.myQuest == null) return;
            if (__0.myQuest.questID == "FetchSlapky") KrakenAfter.OnSlapkyDone();
        }
        catch (Exception e) { AlchemyPlugin.L.LogWarning("[Alchemy] SlapkyDone patch err: " + e.Message); }
    }
}

