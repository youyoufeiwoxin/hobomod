using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Logging;
using Game;
using HarmonyLib;

namespace HoboAlchemy;

/// <summary>炼药老师「卡雷尔」：躲在 Pub 酒吧里的魔法师，其实是外来评估这座城地下魔法界的人。
/// 阶段（per-save teacher_stage_&lt;guid&gt;.json）：
///  0 陌生人 → 1 念咒 → 2 酒面结冰「你会魔法」(+5 信任) → 3 草药 383 (+5 信任 → 10，进跑腿期)
///  4 跑腿期：只派小差事（一次一个、交完再派下一个），信任到 30 → 摊牌
///  5 调查期：5 处魔法痕迹（教堂 / 万加 / 扎奇 / 穆勒教授 / 马蒂），摸到 3 处 → 汇报
///  6 教学：教第 n+1 个配方要 信任 ≥ 30+7n；教满 2 个 → 试炼（自己熬一瓶 1343）→ 7
///  7 试炼期（交 1343，+15 信任）→ 8 继续教学
/// 信任值 = 原版 Character.reputations[3100] 那条 X/100；耐心上限 = 原版 Character.GetMaxPatiencePoint = min(信任, 90)。
/// 耐心自己存一份（teacher_patience_&lt;guid&gt;.json）：每 30 游戏分钟回 1 点；接差事扣耐心；进对话同步到原版 talkable 让原版那个沙漏数字显示。</summary>
public static class TeacherNpc
{
    public const int ArchId = 3100;
    public const string NpcName = "卡雷尔";
    public const uint HerbId = 383;
    public const uint BrewPotionId = 1343;   // 铁胃药（学徒试炼：自己熬一瓶来）
    public const uint TestPotionId = 1350;   // 不明药水（试药那趟差事，他给的）
    public const int RevealTrust = 30;       // 摊牌门槛（跑腿期信任到 30）
    public const int NeedTraces = 3;         // 魔法痕迹摸到几处可以汇报
    public const int RegenMinutes = 30;      // 耐心：每 30 游戏分钟回 1 点

    // 阶段
    public const int S_WHO = 0, S_MUTTER = 1, S_MAGIC = 2, S_HERB = 3, S_ERRAND = 4, S_INVEST = 5, S_TEACH = 6, S_TRIAL = 7, S_TEACH2 = 8;

    // 选项 id
    public const string OptWho = "TCH_WHO", OptMutter = "TCH_MUTTER", OptMagic = "TCH_MAGIC", OptAskHerb = "TCH_ASKHERB", OptGiveHerb = "TCH_HERB";
    public const string OptTeach = "UB_TCH_TEACH", OptDone = "TCH_DONE", OptBye = "TCH_BYE", OptWhy = "TCH_WHY";
    public const string OptAskBrew = "TCH_ASKBREW", OptGiveBrew = "TCH_BREW";
    public const string OptReveal = "TCH_REVEAL", OptReport = "TCH_REPORT", OptHint = "TCH_HINT", OptProgress = "TCH_PROG";
    public const string OptWork = "TCH_WORK", OptDeliver = "TCH_DELIVER", OptRemind = "TCH_REMIND";

    static ManualLogSource L => AlchemyPlugin.L;
    static string Key() { return HoboCore.SaveScope.WorldKey(); }

    // ---------- 存档 ----------
    public class PatienceState { public int cur { get; set; } public int at { get; set; } }
    public class ErrandState { public int id { get; set; } public int last { get; set; } public bool drank { get; set; } }

    static string StageFile() { return "teacher_stage_" + Key() + ".json"; }
    static string StageVerFile() { return "teacher_stagev2_" + Key() + ".json"; }
    static string TaughtFile() { return "teacher_taught_" + Key() + ".json"; }
    static string ErrandFile() { return "teacher_errand_" + Key() + ".json"; }
    static string PatienceFile() { return "teacher_patience_" + Key() + ".json"; }
    static string TraceFile() { return "teacher_traces_" + Key() + ".json"; }

    public static int Stage()
    {
        int v = 0;
        try { v = HoboCore.StateFile.Load<int>(StageFile(), 0); } catch { }
        try
        {
            if (HoboCore.StateFile.Load<int>(StageVerFile(), 0) == 0)
            {
                int nv = (v >= 4 && v <= 6) ? v + 2 : v;   // v2.88 旧档：4/5/6=教学/试炼/继续教学 → 6/7/8
                if (nv != v) { SetStage(nv); L.LogInfo("[Teacher] stage migrated " + v + " -> " + nv); }
                HoboCore.StateFile.Save(StageVerFile(), 1);
                v = nv;
            }
        }
        catch { }
        return v;
    }
    static void SetStage(int v) { try { HoboCore.StateFile.Save(StageFile(), v); } catch (Exception e) { L.LogWarning("[Teacher] SetStage: " + e.Message); } }

    // 「从卡雷尔这儿学的」配方 id 列表（per-save；法术书配方详情里标来源用）
    static void RecordTaught(uint result)
    {
        try
        {
            var l = HoboCore.StateFile.Load<List<uint>>(TaughtFile());
            if (l == null) l = new List<uint>();
            if (l.Contains(result)) return;
            l.Add(result);
            HoboCore.StateFile.Save(TaughtFile(), l);
        }
        catch (Exception e) { L.LogWarning("[Teacher] RecordTaught: " + e.Message); }
    }
    public static int TaughtCount()
    {
        try { var l = HoboCore.StateFile.Load<List<uint>>(TaughtFile()); return l != null ? l.Count : 0; }
        catch { return 0; }
    }

    // 立绘：原版 GUIInsideManager.heads 是 Archetype → Sprite 的字典，没有 3100 → 借 Hobo_Dedek(11) 那张老头立绘。
    public const int HeadSourceArch = 11;
    public static void EnsureHead(UI.GUIInsideManager gim)
    {
        try
        {
            if (gim == null) return;
            var heads = gim.Heads;
            if (heads == null) return;
            if (heads.ContainsKey((NPCAttributes.Archetype)ArchId)) return;
            UnityEngine.Sprite sp = null;
            if (heads.ContainsKey((NPCAttributes.Archetype)HeadSourceArch)) sp = heads[(NPCAttributes.Archetype)HeadSourceArch];
            if (sp == null) return;
            heads[(NPCAttributes.Archetype)ArchId] = sp;
            L.LogInfo("[Teacher] head sprite for 3100 <- " + sp.name);
        }
        catch (Exception e) { L.LogWarning("[Teacher] head: " + e.Message); }
    }

    // ---------- 信任值（原版 Character.reputations[3100]） ----------
    // 来源：你会魔法 +5 / 草药 383 +5 / 小差事 +2~+4 / 每教一个配方 +5 / 学徒试炼 +15。摊牌、汇报不加。
    public static int Trust()
    {
        try { int v = 0; if (Character.GetReputation((NPCAttributes.Archetype)ArchId, out v)) return v; } catch { }
        return 0;
    }
    public static int TrustNeed(int taught) { int n = 30 + 7 * taught; return n > 100 ? 100 : n; }
    public static void AddTrust(int delta)
    {
        try
        {
            if (delta == 0) return;
            EnsureReputation();
            int cur = Trust();
            int nv = cur + delta; if (nv < 0) nv = 0; if (nv > 100) nv = 100;
            if (nv == cur) return;
            bool ok = Character.ChangeReputation((NPCAttributes.Archetype)ArchId, nv - cur);
            L.LogInfo("[Teacher] trust " + cur + " -> " + nv + " (" + (delta > 0 ? "+" : "") + delta + ") ok=" + ok);
            try { var gm = UI.GUIManager.Instance; var gc = gm != null ? gm.gUIConversation : null; if (gc != null) gc.ActualizeReputationSlider(nv - cur); } catch { }
        }
        catch (Exception e) { L.LogWarning("[Teacher] AddTrust: " + e.Message); }
    }
    // 旧存档/旧进度没有信任值 → 按阶段与已教配方数把下限补齐（不重复加）
    public static void EnsureTrustFloor()
    {
        try
        {
            int st = Stage(); int taught = TaughtCount();
            int floor = 0;
            if (st >= S_HERB) floor += 5;      // 你会魔法
            if (st >= S_ERRAND) floor += 5;    // 草药
            if (st >= S_TEACH2) floor += 15;   // 学徒试炼
            floor += 5 * taught;
            if (floor > 100) floor = 100;
            int cur = Trust();
            if (cur < floor) AddTrust(floor - cur);
        }
        catch (Exception e) { L.LogWarning("[Teacher] EnsureTrustFloor: " + e.Message); }
    }

    // ---------- 耐心值（上限 = 原版 min(信任, 90)） ----------
    static int NowMin() { try { var gt = GameTime.Instance; return gt != null ? gt.Minutes : 0; } catch { return 0; } }
    public static int PatienceMax() { int t = Trust(); return t < 90 ? t : 90; }
    public static int PatienceCur()
    {
        int mx = PatienceMax();
        try
        {
            var ps = HoboCore.StateFile.Load<PatienceState>(PatienceFile(), null);
            if (ps == null) return mx;
            int now = NowMin();
            int cur = ps.cur;
            if (now > ps.at)
            {
                int d = now - ps.at;
                int gain = d / RegenMinutes;
                if (gain > 0) { cur += gain; ps.at += gain * RegenMinutes; }
            }
            if (cur > mx) { cur = mx; ps.at = now; }
            if (cur < 0) cur = 0;
            if (cur != ps.cur) { ps.cur = cur; HoboCore.StateFile.Save(PatienceFile(), ps); }
            return cur;
        }
        catch { return mx; }
    }
    static void SavePatience(int cur)
    {
        try { HoboCore.StateFile.Save(PatienceFile(), new PatienceState { cur = cur, at = NowMin() }); } catch { }
    }
    static void SpendPatience(int cost)
    {
        int cur = PatienceCur() - cost; if (cur < 0) cur = 0;
        SavePatience(cur);
        try
        {
            var gm = UI.GUIManager.Instance; var gc = gm != null ? gm.gUIConversation : null;
            var npc = gc != null ? gc.ActualNPC : null;
            if (npc != null) { npc.SetPatiencePoints(cur); gc.ChangeBT(-cost); }
        }
        catch (Exception e) { L.LogWarning("[Teacher] patience ui: " + e.Message); }
    }
    // 进对话时把我们的耐心值同步到原版 talkable（沙漏数字读的是它）
    public static void SyncPatience(ConversationActive conv)
    {
        try
        {
            var npc = conv != null ? conv.myNPC : null;
            if (npc == null) return;
            var ins = npc.TryCast<Game.InsiderNPC>();
            if (ins == null || (int)ins.archetype != ArchId) return;
            int cur = PatienceCur();
            npc.SetPatiencePoints(cur);
        }
        catch (Exception e) { L.LogWarning("[Teacher] SyncPatience: " + e.Message); }
    }

    // ---------- 魔法痕迹（5 处，和原版那几个 NPC 谈过就算摸到） ----------
    // 188 马蒂（撒旦教团祭坛）/ 148 扎奇（「最后一饮」的权杖）/ 117 万加（占卜师）/ 27 布里安神父（教堂）/ 39 穆勒教授（魔像传说）
    public static readonly int[] TraceArch = new int[] { 188, 148, 117, 27, 39 };
    public static readonly string[] TraceName = new string[] { "马蒂的祭坛", "扎奇的权杖", "万加", "布里安神父", "穆勒教授的魔像" };
    static int TraceIndex(int arch) { for (int i = 0; i < TraceArch.Length; i++) if (TraceArch[i] == arch) return i; return -1; }
    public static int TraceCount() { try { var l = HoboCore.StateFile.Load<List<int>>(TraceFile()); return l != null ? l.Count : 0; } catch { return 0; } }
    public static void NoteTrace(int arch)
    {
        try
        {
            int i = TraceIndex(arch); if (i < 0) return;
            var l = HoboCore.StateFile.Load<List<int>>(TraceFile());
            if (l == null) l = new List<int>();
            if (l.Contains(arch)) return;
            l.Add(arch);
            HoboCore.StateFile.Save(TraceFile(), l);
            L.LogInfo("[Teacher] trace found #" + (i + 1) + " " + TraceName[i] + " (arch " + arch + ") -> " + l.Count + "/" + TraceArch.Length);
        }
        catch (Exception e) { L.LogWarning("[Teacher] NoteTrace: " + e.Message); }
    }
    public static void OnConsumed(uint id)
    {
        try
        {
            if (id != TestPotionId) return;
            var es = HoboCore.StateFile.Load<ErrandState>(ErrandFile(), null);
            if (es == null || es.id != 3 || es.drank) return;
            es.drank = true;
            HoboCore.StateFile.Save(ErrandFile(), es);
            L.LogInfo("[Teacher] test potion drunk (errand 3)    ");
        }
        catch (Exception e) { L.LogWarning("[Teacher] OnConsumed: " + e.Message); }
    }

    // ---------- 小差事（可重复，一次一个） ----------
    public class ErrandDef { public int id; public string ask; public string giveText; public string done; public uint[] items; public int cost; public int money; public int trust; public uint needKnown; }
    public static readonly ErrandDef[] Errands = new ErrandDef[]
    {
        new ErrandDef { id = 1, cost = 3, money = 120, trust = 2, items = new uint[] { 402, 403 },
            ask = "……这城的人扔东西，跟扔命一样。去翻翻垃圾箱，给我弄一件「史诗级的垃圾」回来。……别问拿来干什么。",
            giveText = "（把翻来的东西递过去）",
            done = "……嗯。……你们管这个叫史诗。……行了，拿着。" },
        new ErrandDef { id = 2, cost = 3, money = 420, trust = 2, items = new uint[] { 384 },
            ask = "……给我逮只耗子来。活的死的都行。……别问。",
            giveText = "（把耗子递过去）",
            done = "……嗯。……比我想的肥。……行了。" },
        new ErrandDef { id = 3, cost = 4, money = 40, trust = 3, items = null,
            ask = "……我这儿有瓶东西，自己不敢尝。你替我喝一口，喝完回来告诉我是什么味儿。",
            giveText = "（把空瓶子放下）喝完了。",
            done = "……什么味儿？……嗯。……行了，这瓶你喝都喝了，也算替我试过了。" },
        new ErrandDef { id = 4, cost = 3, money = 220, trust = 2, items = new uint[] { 506 },
            ask = "……夜里熬东西不能点灯。酒馆里的人从窗户看得出来。弄根蜡烛来。",
            giveText = "（把蜡烛递过去）",
            done = "……行。……晚上能看点东西了。" },
        new ErrandDef { id = 5, cost = 3, money = 40, trust = 2, items = new uint[] { 383 },
            ask = "……再弄株草药来。上回那株，用完了。",
            giveText = "（把草药递过去）",
            done = "……嗯。……行了。" },
        new ErrandDef { id = 6, cost = 4, money = 200, trust = 3, items = new uint[] { 1309, 1310 },
            ask = "……城东那个看水晶球的女人，摊上有几样东西不是哄游客的。给我带一件回来——护身符什么的，我瞧瞧本地的手艺。",
            giveText = "（把护身符递过去）",
            done = "……木头或者骨头。……嗯。……手艺还凑合。……行，钱拿着。" },
        new ErrandDef { id = 7, cost = 5, money = 140, trust = 4, items = new uint[] { 1343 }, needKnown = 1343,
            ask = "……把你学会的那方熬出来一瓶，我验验你的火候。",
            giveText = "（把自己熬的药递过去）",
            done = "……嗯。……成色有了。……行了。" },
    };
    public static void DevSetStage(int v) { SetStage(v); }
    public static void DevSetPatience(int v) { SavePatience(v); }
    public static int ErrandId() { try { var e = HoboCore.StateFile.Load<ErrandState>(ErrandFile(), null); return e != null ? e.id : 0; } catch { return 0; } }
    public static bool ErrandDrank() { try { var e = HoboCore.StateFile.Load<ErrandState>(ErrandFile(), null); return e != null && e.drank; } catch { return false; } }
    public static ErrandDef DefBy(int id) { for (int i = 0; i < Errands.Length; i++) if (Errands[i].id == id) return Errands[i]; return null; }
    static bool Knows(uint id) { try { var b = AlchemyBehaviour.Inst; return b != null && b.KnowsRecipe(id); } catch { return false; } }
    static ErrandDef NextErrand(ErrandState es)
    {
        int last = es != null ? es.last : 0;
        for (int k = 1; k <= Errands.Length; k++)
        {
            int idx = -1;
            for (int i = 0; i < Errands.Length; i++) if (Errands[i].id == last) { idx = i; break; }
            var d = Errands[(idx + k) % Errands.Length];
            if (d.needKnown != 0 && !Knows(d.needKnown)) continue;
            return d;
        }
        return null;
    }
    static bool CanDeliver(ErrandDef d, ErrandState es)
    {
        if (d == null) return false;
        if (d.id == 3) return es != null && es.drank;
        if (d.items != null) { for (int i = 0; i < d.items.Length; i++) if (CountOf(d.items[i]) > 0) return true; }
        return false;
    }
    static int CountOf(uint id) { try { return Character.Instance.GetCountOfItemFromInventory(id); } catch { return 0; } }

    static void AcceptErrand()
    {
        try
        {
            var es = HoboCore.StateFile.Load<ErrandState>(ErrandFile(), null);
            if (es == null) es = new ErrandState();
            if (es.id != 0) return;
            var d = NextErrand(es); if (d == null) return;
            int pat = PatienceCur();
            if (pat < d.cost) { L.LogInfo("[Teacher] errand refused: patience " + pat + " < " + d.cost); return; }
            SpendPatience(d.cost);
            es.id = d.id; es.last = d.id; es.drank = false;
            HoboCore.StateFile.Save(ErrandFile(), es);
            if (d.id == 3)
            {
                try { var bi = ItemDatabase.GetItem(TestPotionId, 1, false, true); if (bi != null) Character.Instance.AddItemToInventory(bi, true); } catch (Exception ee) { L.LogWarning("[Teacher] give test potion: " + ee.Message); }
            }
            L.LogInfo("[Teacher] errand accepted #" + d.id + " cost=" + d.cost + " patience " + pat + "->" + PatienceCur());
        }
        catch (Exception e) { L.LogWarning("[Teacher] AcceptErrand: " + e.Message); }
    }
    static void DeliverErrand()
    {
        try
        {
            var es = HoboCore.StateFile.Load<ErrandState>(ErrandFile(), null);
            if (es == null || es.id == 0) return;
            var d = DefBy(es.id); if (d == null) return;
            if (!CanDeliver(d, es)) { L.LogInfo("[Teacher] deliver: not ready #" + es.id); return; }
            if (d.items != null)
            {
                for (int i = 0; i < d.items.Length; i++)
                {
                    if (CountOf(d.items[i]) <= 0) continue;
                    try { bool del; Character.Instance.RemoveItem(d.items[i], 1, true, out del); } catch (Exception ee) { L.LogWarning("[Teacher] take errand item: " + ee.Message); }
                    break;
                }
            }
            AddTrust(d.trust);
            try { Character.Instance.cash += d.money; } catch (Exception ee) { L.LogWarning("[Teacher] pay: " + ee.Message); }
            L.LogInfo("[Teacher] errand done #" + d.id + " money=" + d.money + " trust=" + d.trust);
            es.id = 0; es.drank = false;
            HoboCore.StateFile.Save(ErrandFile(), es);
        }
        catch (Exception e) { L.LogWarning("[Teacher] DeliverErrand: " + e.Message); }
    }

    // ---------- 世界注入（v2.87 不变） ----------
    public static void EnsureInjected(Game.Inside inside)
    {
        try
        {
            if (inside == null) return;
            PlaceOfInterest.PlaceType pt;
            try { pt = inside.MyPlaceType; } catch { return; }
            if (pt != PlaceOfInterest.PlaceType.Pub) return;
            EnsureTrustFloor();
            var ar = inside.Archetypes;
            if (ar == null) { ar = new Il2CppSystem.Collections.Generic.List<NPCAttributes.Archetype>(); inside.Archetypes = ar; }
            for (int k = 0; k < ar.Count; k++) if ((int)ar[k] == ArchId) return;
            ar.Add((NPCAttributes.Archetype)ArchId);
            inside.Archetypes = ar;
            EnsureReputation();
            L.LogInfo("[Teacher] injected arch 3100 into Pub inside (count=" + inside.Archetypes.Count + ")");
        }
        catch (Exception e) { L.LogWarning("[Teacher] inject: " + e.Message); }
    }

    static bool _archetypeInfoOk; static bool _dictWarned;
    public static void EnsureReputation()
    {
        try
        {
            if (Character.reputations == null) return;
            var key = (NPCAttributes.Archetype)ArchId;
            if (!Character.reputations.ContainsKey(key)) Character.reputations[key] = 0;
        }
        catch (Exception e) { L.LogWarning("[Teacher] EnsureReputation: " + e.Message); }
    }

    public static void EnsureArchetypeInfo()
    {
        try
        {
            var sbf = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            object raw = null;
            var f = typeof(Game.ArchetypesManager).GetField("archetypes", sbf);
            if (f != null) raw = f.GetValue(null);
            if (raw == null) { var pr = typeof(Game.ArchetypesManager).GetProperty("archetypes", sbf); if (pr != null) raw = pr.GetValue(null); }
            var dict = raw as Il2CppSystem.Collections.Generic.Dictionary<NPCAttributes.Archetype, Game.ArchetypeInfo>;
            if (dict == null) { if (!_dictWarned) { _dictWarned = true; L.LogWarning("[Teacher] EnsureArchetypeInfo: dict null raw=" + (raw != null ? raw.GetType().FullName : "null")); } return; }
            if (dict.ContainsKey((NPCAttributes.Archetype)ArchId)) { _archetypeInfoOk = true; return; }
            Game.ArchetypeInfo src = null;
            try { if (dict.ContainsKey((NPCAttributes.Archetype)5)) src = dict[(NPCAttributes.Archetype)5]; } catch { }
            if (src == null) { foreach (var kv in dict) { src = kv.Value; if (src != null) break; } }
            if (src == null) return;
            var info = new Game.ArchetypeInfo();
            info.voiceType = src.voiceType; info.voiceIndex = src.voiceIndex; info.defaultBT = src.defaultBT;
            info.shopTable = src.shopTable; info.sellTable = src.sellTable; info.beggingPrimTable = src.beggingPrimTable; info.beggingSecondTable = src.beggingSecondTable;
            info.pricePercentSell = src.pricePercentSell; info.pricePercentShop = src.pricePercentShop;
            info.isRandom = src.isRandom; info.randomMin = src.randomMin; info.randomMax = src.randomMax; info.differentMinMax = src.differentMinMax;
            info.defense = src.defense; info.strength = src.strength; info.criticalChance = src.criticalChance;
            dict[(NPCAttributes.Archetype)ArchId] = info;
            _archetypeInfoOk = true;
            L.LogInfo("[Teacher] archetype info registered for 3100 (clone of 5)");
        }
        catch (Exception e) { L.LogWarning("[Teacher] EnsureArchetypeInfo: " + e.Message); }
    }

    public static void EnsureWorld()
    {
        try
        {
            var pm = UnityEngine.Object.FindObjectOfType<Game.Props_Manager>();
            var arr = pm != null ? pm.allInsides : null;
            int n = 0;
            if (arr != null)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    var ins = arr[i]; if (ins == null) continue;
                    PlaceOfInterest.PlaceType pt; try { pt = ins.MyPlaceType; } catch { continue; }
                    if (pt != PlaceOfInterest.PlaceType.Pub) continue;
                    EnsureInjected(ins); n++;
                }
            }
            EnsureArchetypeInfo();
            EnsureReputation();
            L.LogInfo("[Teacher] EnsureWorld: pub insides=" + n + " archetypeInfo=" + _archetypeInfoOk);
        }
        catch (Exception e) { L.LogWarning("[Teacher] EnsureWorld: " + e.Message); }
    }

    // ---------- FMC 地图 ----------
    static FMC_Reaction MkReact(string id, string text)
    {
        var r = new FMC_Reaction();
        r.id = id; r.rat = 1; r.qv = -1; r.hasExit = !string.IsNullOrEmpty(text);
        if (!string.IsNullOrEmpty(text)) r.t = text;
        r.nextIndxs = new Il2CppSystem.Collections.Generic.List<int>();
        return r;
    }
    static FMC_Option MkOpt(string id, string text, bool last, string col2)
    {
        var o = new FMC_Option(text, false, false);
        o.id = id; o.rat = 1; o.qv = -1;
        o.nextIndxs = new Il2CppSystem.Collections.Generic.List<int>();
        if (last) { o.isLast = true; if (!string.IsNullOrEmpty(col2)) o.col2 = col2; }
        return o;
    }
    static int AddReact(Il2CppSystem.Collections.Generic.List<FMC_Reaction> rs, string id, string text)
    {
        var r = MkReact(id, text); rs.Add(r); return rs.Count - 1;
    }
    static int AddOpt(Il2CppSystem.Collections.Generic.List<FMC_Option> os, string id, string text, int reactIdx)
    {
        var o = MkOpt(id, text, false, null); o.nextIndxs.Add(reactIdx); os.Add(o); return os.Count - 1;
    }
    const string HintText = "……教堂那位神父，布里安。……城东看水晶球的女人，万加。……还有「最后一饮」地窖里供着的那根权杖——去问扎奇。……城外的魔像传说，去问穆勒教授。……再有就是后巷那帮拜撒旦的，马蒂。……凑够三处，回来告诉我。";

    public static FMC_Map GetMap()
    {
        try
        {
            EnsureTrustFloor();   // 存档回滚/旧档：信任值不够阶段下限时补上
            var beh = AlchemyBehaviour.Inst;
            var db = beh != null ? beh.Db : null;
            int total = 0, known = 0; uint nextId = 0; string nextNote = "";
            if (db != null && db.recipes != null)
            {
                total = db.recipes.Count;
                for (int i = 0; i < db.recipes.Count; i++)
                {
                    var rc = db.recipes[i];
                    if (beh.KnowsRecipe(rc.result)) known++;
                    else if (nextId == 0) { nextId = rc.result; nextNote = rc.note ?? ("配方 " + rc.result); }
                }
            }
            bool hasNext = nextId != 0;
            int stage = Stage(); if (stage < 0) stage = 0; if (stage > S_TEACH2) stage = S_TEACH2;
            int taught = TaughtCount();
            int trust = Trust();
            int need = TrustNeed(taught);
            bool hasHerb = CountOf(HerbId) > 0;
            bool hasBrew = CountOf(BrewPotionId) > 0;
            int pat = PatienceCur();
            int traces = TraceCount();
            var es = HoboCore.StateFile.Load<ErrandState>(ErrandFile(), null);
            int eid = es != null ? es.id : 0;

            var map = new FMC_Map();
            map.isHobo = false; map.archetype = (NPCAttributes.Archetype)ArchId; map.title = NpcName;
            var reacts = new Il2CppSystem.Collections.Generic.List<FMC_Reaction>();
            var opts = new Il2CppSystem.Collections.Generic.List<FMC_Option>();
            var root = new FMC_Reaction();
            root.id = "TCH_ROOT"; root.check = true; root.hardCheck = true; root.rat = 1; root.qv = -1;
            root.nextIndxs = new Il2CppSystem.Collections.Generic.List<int>();
            reacts.Add(root); // 0

            string rootText = null;
            string optId = null, optText = null, reactId = null, reactText = null;
            switch (stage)
            {
                case S_WHO:
                    optId = OptWho; optText = "你是哪位？";
                    reactId = "TCH_R_WHO0"; reactText = "喝你的酒。……一个糟老头子，有什么好问的。";
                    break;
                case S_MUTTER:
                    rootText = "他盯着面前的酒杯，嘴唇动了动。杯里的酒面，晃了一下。";
                    optId = OptMutter; optText = "你刚才念的什么？";
                    reactId = "TCH_R_MUTTER"; reactText = "……没什么。你听错了。";
                    break;
                case S_MAGIC:
                    rootText = "杯子里的酒结了一层薄冰，还冒着白气。";
                    optId = OptMagic; optText = "你会魔法。";
                    reactId = "TCH_R_MAGIC"; reactText = "……小声点。会一点。你要是嘴不严，我这条命就没了。……想学？拿株草药来。别声张。";
                    break;
                case S_HERB:
                    if (hasHerb)
                    {
                        rootText = "……草药呢？";
                        optId = OptGiveHerb; optText = "草药，带来了。";
                        reactId = "TCH_R_HERB"; reactText = "成色还行。……不过想学，光一株草可不够。……先替我跑几天腿吧。";
                    }
                    else
                    {
                        rootText = "……还没弄来？";
                        optId = OptAskHerb; optText = "草药去哪儿找？";
                        reactId = "TCH_R_ASKHERB"; reactText = "垃圾桶、草药铺子，随你找。别声张。";
                    }
                    break;
                case S_ERRAND:
                    if (trust >= RevealTrust)
                    {
                        rootText = "……行了。你坐下。……有些话，我该跟你说了。";
                        optId = OptReveal; optText = "你到底是什么人？";
                        reactId = "TCH_R_REVEAL"; reactText = "……我不是来喝酒的。……上头派我来看这座城——底下到底有多少人碰过那玩意儿，用到了什么地步。……我一个外乡人，自己在街上问这些，活不过两天。……所以我要一双腿。……这城里的魔法痕迹，替我摸清三处，回来告诉我。……办好了，方子的事，我教你。";
                    }
                    else rootText = "……来了。";
                    break;
                case S_INVEST:
                    rootText = "……查得怎么样了？";
                    if (traces >= NeedTraces)
                    {
                        optId = OptReport; optText = "我摸清三处了。";
                        reactId = "TCH_R_REPORT"; reactText = "……三处。……嗯。……比我想的快。……行，这份差事你办得不错。……坐吧。方子的事，从今天起。";
                    }
                    else if (traces > 0)
                    {
                        optId = OptProgress; optText = "我摸到 " + traces + " 处了。";
                        reactId = "TCH_R_PROG"; reactText = "……还差 " + (NeedTraces - traces) + " 处。……再去。";
                    }
                    {
                        int hi = AddReact(reacts, "TCH_R_HINT", HintText);
                        AddOpt(opts, OptHint, "那些痕迹都在什么地方？", hi);
                    }
                    break;
                case S_TRIAL:
                    if (hasBrew)
                    {
                        rootText = "……熬出来了？";
                        optId = OptGiveBrew; optText = "铁胃药，熬好了。";
                        reactId = "TCH_R_BREW"; reactText = "……嗯。手没抖。……行了，接着学吧。";
                    }
                    else
                    {
                        rootText = "……药呢？";
                        optId = OptAskBrew; optText = "怎么熬？";
                        reactId = "TCH_R_ASKBREW"; reactText = "两株草药，一味调料。……三样丢进锅，火候自己看。……别熬糊了。";
                    }
                    break;
                default:   // S_TEACH / S_TEACH2
                    rootText = "……坐下吧。";
                    if (!hasNext)
                    {
                        optId = OptDone; optText = "还有别的方子吗？";
                        reactId = "TCH_R_DONE"; reactText = "该教的都教了......剩下的路，你自己走。";
                    }
                    else if (trust < need)
                    {
                        optId = OptTeach; optText = "教我炼药。";
                        reactId = "TCH_R_TRUST"; reactText = "……方子我这儿有。可你我的交情，还没到那一步。（信任值 " + trust + "/100，还差 " + (need - trust) + "）……替我多跑几趟活。";
                    }
                    else if (stage == S_TEACH && taught == 2)
                    {
                        optId = OptTeach; optText = "教我炼药。";
                        reactId = "TCH_R_GATE"; reactText = "……停。……方子记在脑子里，手不动，等于没学。……把我教你的那一方熬出来——一瓶【铁胃药】，熬好了拿来。……别拿半吊子糊弄我。";
                    }
                    else
                    {
                        optId = OptTeach; optText = "教我炼药。";
                        reactId = "TCH_R_TEACH"; reactText = "拿好这一方：" + nextNote + "。药材自己凑，火候自己看。熬坏了，别来找我。";
                    }
                    break;
            }
            if (!string.IsNullOrEmpty(rootText)) root.t = rootText;

            int rAIdx = -1;
            if (!string.IsNullOrEmpty(optId) && !string.IsNullOrEmpty(reactId))
            {
                rAIdx = AddReact(reacts, reactId, reactText);
                AddOpt(opts, optId, optText, rAIdx);
            }

            // 小差事（stage >= 跑腿期）
            if (stage >= S_ERRAND)
            {
                if (eid == 0)
                {
                    var nd = NextErrand(es);
                    bool affordable = nd != null && pat >= nd.cost;
                    int ri = AddReact(reacts, "TCH_R_WORK", affordable ? nd.ask : "……今天没那个兴致。……改天吧。");
                    AddOpt(opts, OptWork, "有什么要跑的腿？", ri);
                }
                else
                {
                    var d = DefBy(eid);
                    if (d != null)
                    {
                        if (CanDeliver(d, es))
                        {
                            int ri = AddReact(reacts, "TCH_R_DELIVER", d.done);
                            AddOpt(opts, OptDeliver, d.giveText, ri);
                        }
                        int ri2 = AddReact(reacts, "TCH_R_REMIND", d.ask);
                        AddOpt(opts, OptRemind, "要什么来着？", ri2);
                    }
                }
            }

            // 闲聊（跑腿期起）
            if (stage >= S_ERRAND)
            {
                int why = AddReact(reacts, "TCH_R_WHY", "……这条街上，没人会多看一眼一个醉老头子。……二十年前，城那边的人可不这么想。……问那么多干什么。");
                AddOpt(opts, OptWhy, "你为什么躲在这儿？", why);
            }

            var oBye = MkOpt(OptBye, "[离开]", true, "#bb786b");
            opts.Add(oBye);
            int byeIdx = opts.Count - 1;

            for (int oi = 0; oi < opts.Count; oi++) root.nextIndxs.Add(oi);
            for (int ri = 1; ri < reacts.Count; ri++) reacts[ri].nextIndxs.Add(byeIdx);

            map.reacts = reacts; map.opts = opts; map.firstIndx = 0;
            try { map.AfterDeserialize(); } catch (Exception ex) { L.LogWarning("[Teacher] AfterDeserialize: " + ex.Message); }
            L.LogInfo("[Teacher] map built: stage=" + stage + " trust=" + trust + "/" + need + " taught=" + taught + " known=" + known + " next=" + nextId + " pat=" + pat + "/" + PatienceMax() + " traces=" + traces + " errand=" + eid + " opts=" + opts.Count);
            return map;
        }
        catch (Exception e)
        {
            L.LogWarning("[Teacher] GetMap ERR: " + e);
            var m = new FMC_Map(); m.isHobo = false; m.archetype = (NPCAttributes.Archetype)ArchId; m.title = NpcName;
            m.reacts = new Il2CppSystem.Collections.Generic.List<FMC_Reaction>();
            m.opts = new Il2CppSystem.Collections.Generic.List<FMC_Option>();
            return m;
        }
    }

    public static void OnSelect(FMC_Option myOption)
    {
        try
        {
            if (myOption == null) return;
            string id = myOption.id; int st = Stage();
            if (id == OptWho && st == S_WHO) { SetStage(S_MUTTER); L.LogInfo("[Teacher] stage 0 -> 1"); return; }
            if (id == OptMutter && st == S_MUTTER) { SetStage(S_MAGIC); L.LogInfo("[Teacher] stage 1 -> 2"); return; }
            if (id == OptMagic && st == S_MAGIC) { SetStage(S_HERB); AddTrust(5); L.LogInfo("[Teacher] stage 2 -> 3 (ask herb)"); return; }
            if (id == OptGiveHerb)
            {
                int cnt = CountOf(HerbId);
                if (cnt <= 0) { L.LogInfo("[Teacher] give: no herb"); return; }
                try { bool del; Character.Instance.RemoveItem(HerbId, 1, true, out del); } catch (Exception ee) { L.LogWarning("[Teacher] take herb: " + ee.Message); }
                if (st == S_HERB)
                {
                    SetStage(S_ERRAND);
                    AddTrust(5);
                    SavePatience(PatienceMax());
                    L.LogInfo("[Teacher] stage 3 -> 4 (herb " + cnt + "->" + (cnt - 1) + "), errand phase, patience=" + PatienceCur() + "/" + PatienceMax());
                }
                return;
            }
            if (id == OptReveal)
            {
                if (st == S_ERRAND && Trust() >= RevealTrust) { SetStage(S_INVEST); L.LogInfo("[Teacher] stage 4 -> 5 (reveal, investigate)"); }
                return;
            }
            if (id == OptReport)
            {
                if (st == S_INVEST && TraceCount() >= NeedTraces) { SetStage(S_TEACH); L.LogInfo("[Teacher] stage 5 -> 6 (report, teaching unlocked) traces=" + TraceCount()); }
                return;
            }
            if (id == OptTeach)
            {
                if (st != S_TEACH && st != S_TEACH2) { L.LogInfo("[Teacher] teach blocked (stage=" + st + ")"); return; }
                var beh = AlchemyBehaviour.Inst; var db = beh != null ? beh.Db : null;
                if (beh == null || db == null || db.recipes == null) return;
                int taughtNow = TaughtCount();
                int needNow = TrustNeed(taughtNow);
                if (Trust() < needNow) { L.LogInfo("[Teacher] teach blocked by trust: trust=" + Trust() + " need=" + needNow + " taught=" + taughtNow); return; }
                if (st == S_TEACH && taughtNow == 2) { SetStage(S_TRIAL); L.LogInfo("[Teacher] stage 6 -> 7 (brew trial: 铁胃药 1343)"); return; }
                for (int i = 0; i < db.recipes.Count; i++)
                {
                    var rc = db.recipes[i];
                    if (!beh.KnowsRecipe(rc.result)) { beh.LearnRecipe(rc.result); RecordTaught(rc.result); AddTrust(5); L.LogInfo("[Teacher] taught recipe result=" + rc.result + " (" + rc.note + ")"); break; }
                }
                return;
            }
            if (id == OptGiveBrew)
            {
                int cnt2 = CountOf(BrewPotionId);
                if (cnt2 <= 0) { L.LogInfo("[Teacher] give brew: none"); return; }
                try { bool del; Character.Instance.RemoveItem(BrewPotionId, 1, true, out del); } catch (Exception ee) { L.LogWarning("[Teacher] take brew: " + ee.Message); }
                if (st == S_TRIAL) { SetStage(S_TEACH2); AddTrust(15); L.LogInfo("[Teacher] stage 7 -> 8 (铁胃药 " + cnt2 + "->" + (cnt2 - 1) + ")"); }
                return;
            }
            if (id == OptWork) { AcceptErrand(); return; }
            if (id == OptDeliver) { DeliverErrand(); return; }
        }
        catch (Exception e) { L.LogWarning("[Teacher] OnSelect: " + e.Message); }
    }
}

[HarmonyPatch(typeof(ConversationManager), "GetConversationFromFile")]
public static class PatchTeacherMap
{
    public static bool Prefix(NPCAttributes.Archetype archetype, ref FMC_Map __result)
    {
        if ((int)archetype != TeacherNpc.ArchId) return true;
        try { var gm = UI.GUIManager.Instance; TeacherNpc.EnsureHead(gm != null ? gm.GUIInside : null); } catch { }
        __result = TeacherNpc.GetMap();
        return false;
    }
}

[HarmonyPatch(typeof(Core.Strings.StringsManager), "GetNameArchetype")]
public static class PatchTeacherName
{
    public static void Postfix(NPCAttributes.Archetype arch, ref string __result)
    {
        if ((int)arch == TeacherNpc.ArchId) __result = TeacherNpc.NpcName;
    }
}

[HarmonyPatch(typeof(UI.GUIInsideManager), "SetInside")]
public static class PatchTeacherInside
{
    public static void Prefix(UI.GUIInsideManager __instance, Game.Inside ins) { TeacherNpc.EnsureInjected(ins); TeacherNpc.EnsureHead(__instance); }
}

[HarmonyPatch(typeof(UI.GUIInsideManager), "OnAwake")]
public static class PatchTeacherHead
{
    public static void Postfix(UI.GUIInsideManager __instance) { TeacherNpc.EnsureHead(__instance); }
}

[HarmonyPatch(typeof(ConversationActive), "SelectOption")]
public static class PatchTeacherTeach
{
    public static void Postfix(FMC_Option myOption) { TeacherNpc.OnSelect(myOption); }
}

[HarmonyPatch(typeof(Game.ArchetypesManager), "LoadArchetypesInGames")]
public static class PatchTeacherArchetypeInfo
{
    public static void Postfix() { TeacherNpc.EnsureArchetypeInfo(); }
}

[HarmonyPatch(typeof(Game.Inside), "GetInsiders")]
public static class PatchTeacherInsiders
{
    public static void Prefix(Game.Inside __instance) { TeacherNpc.EnsureInjected(__instance); }
}

[HarmonyPatch(typeof(Game.Props_Manager), "Instance_OnSceneEntered")]
public static class PatchTeacherWorld2
{
    public static void Postfix() { TeacherNpc.EnsureWorld(); }
}

// 魔法痕迹：和那 5 个原版 NPC 谈上话就记一笔（ConversationActive.InitConversation 管所有对话）
[HarmonyPatch(typeof(ConversationActive), "InitConversation")]
public static class PatchTeacherTrace
{
    public static void Postfix(ConversationActive __instance)
    {
        try
        {
            var npc = __instance != null ? __instance.myNPC : null;
            if (npc == null) return;
            var ins = npc.TryCast<Game.InsiderNPC>();
            if (ins == null) return;
            TeacherNpc.NoteTrace((int)ins.archetype);
        }
        catch { }
    }
}

// 耐心：进对话前把我们的值塞给原版 talkable（沙漏数字读的就是它），对话开始后再刷新一次显示
[HarmonyPatch(typeof(UI.GUIConversationManager), "StartConversation")]
public static class PatchTeacherConvStart
{
    public static void Prefix(ConversationActive _activeConversation) { TeacherNpc.SyncPatience(_activeConversation); }
    public static void Postfix(UI.GUIConversationManager __instance, ConversationActive _activeConversation)
    {
        TeacherNpc.SyncPatience(_activeConversation);
        try { if (__instance != null) __instance.ChangeBT(0); } catch { }
    }
}

// 喝下他给的 1350 不明药水 → 记「试药」那趟差事可以交了
[HarmonyPatch(typeof(Character), "ConsumeItem", new Type[] { typeof(uint) })]
public static class PatchTeacherConsumeId
{
    public static void Postfix(uint itemID) { try { TeacherNpc.OnConsumed(itemID); } catch { } }
}
[HarmonyPatch(typeof(Character), "ConsumeItem", new Type[] { typeof(Consumable) })]
public static class PatchTeacherConsumeObj
{
    public static void Postfix(Consumable consItem) { try { if (consItem != null) TeacherNpc.OnConsumed(consItem.id); } catch { } }
}
