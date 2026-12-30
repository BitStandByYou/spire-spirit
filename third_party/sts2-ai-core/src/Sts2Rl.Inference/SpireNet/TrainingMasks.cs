using System;
using System.Collections.Generic;
using System.Text.Json;
using static Sts2Rl.Inference.SpireNet.SpireNetSchema;

namespace Sts2Rl.Inference.SpireNet;

/// <summary>Vocabulary ids and switches of the masks a network was trained and measured with (<c>training_masks</c> of an .snm file).</summary>
public sealed class TrainingMaskIds
{
    public bool CommitSelect { get; init; }
    public bool PotionDiscard { get; init; }
    public bool RelicBeforeCard { get; init; }
    public required HashSet<int> PotExemptCombat { get; init; }
    public required HashSet<int> PotExemptNonCombat { get; init; }
    public required HashSet<int> PotExemptNonCombatFull { get; init; }
    public required HashSet<int> CardRelics { get; init; }
    public required HashSet<int> CardKeys { get; init; }
    public required HashSet<int> GoldRelics { get; init; }
    public required HashSet<int> BeneficialEnchants { get; init; }
    public required HashSet<int> FreeRest { get; init; }
    public int EntropicBrew { get; init; }
    public int RelicKey { get; init; }
    public int GoldKey { get; init; }
    public int PotionKey { get; init; }
    public int Ectoplasm { get; init; }
    public int AltSkip { get; init; }
    public int AltSacrifice { get; init; }
    public int AltReroll { get; init; }
    public int MiniatureTent { get; init; }
    public int PotionBelt { get; init; }
    public int ArchitectEvent { get; init; }
    public int ArchitectDialogue { get; init; }

    internal static TrainingMaskIds? Read(JsonElement meta)
    {
        if (!meta.TryGetProperty("training_masks", out JsonElement m)) return null;
        HashSet<int> Set(string k)
        {
            var s = new HashSet<int>();
            foreach (JsonElement e in m.GetProperty(k).EnumerateArray()) s.Add(e.GetInt32());
            return s;
        }
        int Id(string k) => m.GetProperty(k).GetInt32();
        bool Flag(string k) => m.GetProperty(k).GetBoolean();
        return new TrainingMaskIds
        {
            CommitSelect = Flag("commit_select"),
            PotionDiscard = Flag("potion_discard"),
            RelicBeforeCard = Flag("relic_before_card"),
            PotExemptCombat = Set("pot_exempt_combat"),
            PotExemptNonCombat = Set("pot_exempt_non_combat"),
            PotExemptNonCombatFull = Set("pot_exempt_non_combat_full"),
            CardRelics = Set("card_relics"),
            CardKeys = Set("card_keys"),
            GoldRelics = Set("gold_relics"),
            BeneficialEnchants = Set("beneficial_enchants"),
            FreeRest = Set("free_rest"),
            EntropicBrew = Id("entropic_brew"),
            RelicKey = Id("relic_key"),
            GoldKey = Id("gold_key"),
            PotionKey = Id("potion_key"),
            Ectoplasm = Id("ectoplasm"),
            AltSkip = Id("alt_skip"),
            AltSacrifice = Id("alt_sacrifice"),
            AltReroll = Id("alt_reroll"),
            MiniatureTent = Id("miniature_tent"),
            PotionBelt = Id("potion_belt"),
            ArchitectEvent = Id("architect_event"),
            ArchitectDialogue = Id("architect_dialogue"),
        };
    }
}

/// <summary>
/// The masks of training (port of <c>spire/cycle.py CycleBan</c> for one seat, <c>rules_mode = "free"</c>): moves that would close a menu
/// loop, that throw a potion away for nothing, that leave an upgrade / enchant prompt without a choice, and that take a reward in an
/// order that is never better. Observe a frame before inference, record the chosen move afterwards.
/// </summary>
public sealed class TrainingMasks
{
    private const int Slots = 6; // bans a frame can hold (tokenize.CYCLE_BAN_SLOTS)

    private const int GActingSeat = 5, GSelMax = 28, GSelCount = 29, GEventId = 31;
    private const int KindCombat = 2, KindReward = 4, KindEvent = 6, KindTreasure = 9, KindConfirm = 10, KindBundle = 11;
    private const int VerbUsePotion = 4, VerbDiscardPotion = 5, VerbConfirm = 8, VerbCancel = 9, VerbChooseOption = 11, VerbProceed = 13;
    private const int ColVerb = 0, ColSrcTable = 2, ColSrcRow = 3;
    private const int OptKind = 0, OptSeat = 1, OptKey = 3, OptFlags = 4, OptRefTable = 7, OptRefRow = 8;
    private const int OptEvent = 1, OptRest = 2, OptReward = 3, OptCardAlt = 5;
    private const int OptBlocked = 1 | 64; // LOCKED | WAS_CHOSEN
    private const int RelSeat = 0, RelZone = 1, RelId = 3;
    private const int PotSeat = 0, PotZone = 1, PotId = 3;
    private const int SeatPotionSlots = 9;
    private const int CardZone = 0, CardEnchant = 12, ZonePreviewCards = 9;

    private readonly TrainingMaskIds _ids;
    private readonly List<(UInt128 Key, int Action)> _path = new();
    private readonly Dictionary<UInt128, int> _positions = new();
    private readonly Dictionary<UInt128, List<int>> _bans = new();
    private readonly HashSet<UInt128> _seenCardRewards = new();
    private readonly HashSet<(UInt128 Key, int Action)> _cardRewardOpeners = new();
    private SpireNetRoomKey? _room;
    private UInt128? _key;
    private int? _rewardCardCount;

    public TrainingMasks(TrainingMaskIds ids) => _ids = ids;

    public void Reset()
    {
        _path.Clear();
        _positions.Clear();
        _bans.Clear();
        _seenCardRewards.Clear();
        _cardRewardOpeners.Clear();
        _room = null;
        _key = null;
        _rewardCardCount = null;
    }

    /// <summary>The rows that may not be played on this frame; at least one row always stays legal.</summary>
    public int[] Observe(SpireNetFrame frame, SpireNetModel model, int episode)
        => Observe(frame, SpireNetTokenizer.Encode(frame, model), episode);

    internal int[] Observe(SpireNetFrame f, SpireNetSample sample, int episode)
    {
        SpireNetRoomKey room = SpireNetCycleGuard.ExtractRoomKey(f, episode);
        if (_room != room)
        {
            Reset();
            _room = room;
        }
        int kind = f.Kind, n = f.NActions;
        bool menu = kind is KindMap or KindCardSelect or KindReward or KindCardReward or KindEvent or KindShop or KindRest
            or KindTreasure or KindConfirm or KindBundle;
        if (!menu || f.GetGlobal(GInCombat) != 0)
        {
            _rewardCardCount = null;
            _path.Clear();
            _positions.Clear();
            _key = null;
            List<int> only = _ids.PotionDiscard ? PotionDiscards(f) : new List<int>();
            if (only.Count > Slots) only.RemoveRange(Slots, only.Count - Slots);
            return only.Count < n ? only.ToArray() : Array.Empty<int>();
        }
        if (kind == KindReward) _rewardCardCount = CountCardPacks(f);
        else if (kind != KindCardReward) _rewardCardCount = null;

        UInt128 key = StateKey(sample);
        _key = key;
        if (kind == KindCardReward)
        {
            // Looking at another pack is progress, so leaving the reward screen for a pack may be tried again after a new one was seen.
            if (_path.Count > 0) _cardRewardOpeners.Add(_path[^1]);
            if (_seenCardRewards.Add(key) && _seenCardRewards.Count >= 2)
            {
                foreach ((UInt128 openerKey, int openerAction) in _cardRewardOpeners)
                {
                    if (_bans.TryGetValue(openerKey, out List<int>? b)) b.Remove(openerAction);
                }
            }
        }
        if (_positions.TryGetValue(key, out int index))
        {
            int action = _path[index].Action;
            if (!_bans.TryGetValue(key, out List<int>? b)) _bans[key] = b = new List<int>();
            if (!b.Contains(action) && b.Count < Slots) b.Add(action);
            for (int i = index; i < _path.Count; i++) _positions.Remove(_path[i].Key);
            _path.RemoveRange(index, _path.Count - index);
        }
        List<int> banned = _bans.TryGetValue(key, out List<int>? have) ? have : new List<int>();
        List<int> potions = _ids.PotionDiscard ? PotionDiscards(f) : new List<int>();

        // First what would leave the prompt or close a loop, then the order of rewards, then potions thrown away. A later kind never
        // displaces an earlier one, and one row always stays.
        var merged = new List<int>();
        if (_ids.CommitSelect) merged.AddRange(CancelRows(f));
        foreach (int a in banned) if (!merged.Contains(a)) merged.Add(a);
        if (merged.Count > Slots) merged.RemoveRange(Slots, merged.Count - Slots);
        if (merged.Count > 0 && merged.Count == n) return Array.Empty<int>();
        if (_ids.RelicBeforeCard)
        {
            List<int> rows = RelicFirst(f, merged);
            if (rows.Count > 0 && merged.Count + rows.Count < n)
            {
                foreach (int a in rows) if (merged.Count < Slots) merged.Add(a);
            }
        }
        int cap = Math.Min(Slots, Math.Max(0, n - 1));
        foreach (int a in NeverBetter(f, merged)) if (!merged.Contains(a) && merged.Count < cap) merged.Add(a);
        foreach (int a in potions) if (!merged.Contains(a) && merged.Count < cap) merged.Add(a);
        return merged.ToArray();
    }

    /// <summary>The move that was made on the frame observed last.</summary>
    public void Record(SpireNetFrame f, int action)
    {
        if (AdvancesArchitect(f, action))
        {
            _path.Clear();
            _positions.Clear();
            _key = null;
        }
        if (_key is { } key && !_positions.ContainsKey(key))
        {
            _positions[key] = _path.Count;
            _path.Add((key, action));
        }
        _key = null;
    }

    /// <summary>
    /// The rows closed on a card pack that belongs to the reward screen observed last, without what was learned from earlier visits.
    /// Changes nothing.
    /// </summary>
    public int[] CardPackBans(SpireNetFrame f) => NeverBetter(f, new List<int>()).ToArray();

    private static UInt128 StateKey(SpireNetSample s)
    {
        ulong a = 0x9E3779B97F4A7C15UL, b = 0xC2B2AE3D27D4EB4FUL;
        void Mix(int v)
        {
            a = (a ^ (uint)v) * 0x100000001B3UL;
            a ^= a >> 29;
            b = ulong.RotateLeft(b + ((uint)v * 0x87C37B91114253D5UL), 31) * 0x4CF5AD432745937FUL;
        }
        Mix(s.NTokens);
        Mix(s.NKids);
        Mix(s.NVars);
        Mix(s.NActions);
        foreach (int v in s.Types) Mix(v);
        foreach (short v in s.Raw) Mix(v);
        foreach (int v in s.Rel) Mix(v);
        foreach (int v in s.Edges) Mix(v);
        foreach (int v in s.Cond) Mix(v);
        return new UInt128(a, b);
    }

    private static int Verb(SpireNetFrame f, int a) => f.GetCell(TActions, a, ColVerb);

    /// <summary>The option row an action chooses, -1 when it is no choice of an option.</summary>
    private static int Option(SpireNetFrame f, int a)
    {
        if (Verb(f, a) != VerbChooseOption || f.GetCell(TActions, a, ColSrcTable) != TOptions) return -1;
        int o = f.GetCell(TActions, a, ColSrcRow);
        return o >= 0 && o < f.RowCounts[TOptions] ? o : -1;
    }

    private static bool Owns(SpireNetFrame f, HashSet<int> ids)
    {
        if (ids.Count == 0) return false;
        int seat = f.GetGlobal(GActingSeat);
        for (int r = 0; r < f.RowCounts[TRelics]; r++)
        {
            if (f.GetCell(TRelics, r, RelZone) == ItemZoneOwned && f.GetCell(TRelics, r, RelSeat) == seat
                && ids.Contains(f.GetCell(TRelics, r, RelId))) return true;
        }
        return false;
    }

    private static bool Owns(SpireNetFrame f, int id) => id > 0 && Owns(f, new HashSet<int> { id });

    private static bool PotionSlotsFull(SpireNetFrame f)
    {
        int seat = f.GetGlobal(GActingSeat), owned = 0;
        for (int p = 0; p < f.RowCounts[TPotions]; p++)
        {
            if (f.GetCell(TPotions, p, PotZone) == ItemZoneOwned && f.GetCell(TPotions, p, PotSeat) == seat) owned++;
        }
        return owned >= f.GetCell(TSeats, Math.Min(seat, f.RowCounts[TSeats] - 1), SeatPotionSlots);
    }

    private List<int> PotionDiscards(SpireNetFrame f)
    {
        var none = new List<int>();
        var rows = new List<int>();
        for (int a = 0; a < f.NActions; a++) if (Verb(f, a) == VerbDiscardPotion) rows.Add(a);
        if (rows.Count == 0 || rows.Count >= f.NActions || f.RowCounts[TSeats] == 0) return none;
        int kind = f.Kind;
        bool combat = kind == KindCombat;
        if (Owns(f, combat ? _ids.PotExemptCombat : _ids.PotExemptNonCombat)) return none;
        if (PotionSlotsFull(f))
        {
            if (!combat && Owns(f, _ids.PotExemptNonCombatFull)) return none;
            if (kind is KindCombat or KindEvent) return none;
            if (kind is KindReward or KindShop)
            {
                for (int p = 0; p < f.RowCounts[TPotions]; p++) if (f.GetCell(TPotions, p, PotZone) == ItemZoneOffer) return none;
                for (int o = 0; o < f.RowCounts[TOptions]; o++) if (f.GetCell(TOptions, o, OptRefTable) == TPotions) return none;
            }
        }
        // An Entropic Brew that can be drunk fills a slot that was cleared for it.
        var brews = new HashSet<int>();
        if (_ids.EntropicBrew > 0)
        {
            for (int a = 0; a < f.NActions; a++)
            {
                int src = f.GetCell(TActions, a, ColSrcRow);
                if (Verb(f, a) == VerbUsePotion && f.GetCell(TActions, a, ColSrcTable) == TPotions && src >= 0 && src < f.RowCounts[TPotions]
                    && f.GetCell(TPotions, src, PotId) == _ids.EntropicBrew) brews.Add(src);
            }
        }
        if (brews.Count == 0) return rows;
        if (brews.Count >= 2) return none;
        List<int> lone = rows.FindAll(a => f.GetCell(TActions, a, ColSrcTable) == TPotions && brews.Contains(f.GetCell(TActions, a, ColSrcRow)));
        return lone.Count < rows.Count ? lone : rows;
    }

    private int CountCardPacks(SpireNetFrame f)
    {
        int seat = f.GetGlobal(GActingSeat), n = 0;
        for (int o = 0; o < f.RowCounts[TOptions]; o++)
        {
            int of = f.GetCell(TOptions, o, OptSeat);
            if (f.GetCell(TOptions, o, OptKind) == OptReward && (f.GetCell(TOptions, o, OptFlags) & OptBlocked) == 0 && (of < 0 || of == seat)
                && _ids.CardKeys.Contains(f.GetCell(TOptions, o, OptKey))) n++;
        }
        return n;
    }

    private List<int> CancelRows(SpireNetFrame f)
    {
        var rows = new List<int>();
        int sub = f.GetGlobal(GKindSub);
        if (f.Kind != KindCardSelect || sub is not (CardSelectSubDeckUpgrade or CardSelectSubDeckEnchant)) return rows;
        for (int a = 0; a < f.NActions; a++) if (Verb(f, a) == VerbCancel) rows.Add(a);
        if (sub == CardSelectSubDeckEnchant && f.GetGlobal(GSelMax) > 1 && f.GetGlobal(GSelCount) < f.GetGlobal(GSelMax))
        {
            bool good = _ids.BeneficialEnchants.Contains(f.GetGlobal(GSelEnchantId));
            for (int c = 0; !good && c < f.RowCounts[TCards]; c++)
            {
                good = f.GetCell(TCards, c, CardZone) == ZonePreviewCards && _ids.BeneficialEnchants.Contains(f.GetCell(TCards, c, CardEnchant));
            }
            if (good)
            {
                var confirm = new List<int>();
                for (int a = 0; a < f.NActions; a++) if (Verb(f, a) == VerbConfirm) confirm.Add(a);
                if (confirm.Count > 0 && rows.Count + confirm.Count < f.NActions) rows.AddRange(confirm);
            }
        }
        return rows.Count < f.NActions ? rows : new List<int>();
    }

    /// <summary>Card and gold rewards while a relic that pays for taking them lies on the same screen.</summary>
    private List<int> RelicFirst(SpireNetFrame f, List<int> excluded)
    {
        var none = new List<int>();
        int n = f.NActions, left = n - excluded.Count;
        if (f.Kind != KindReward || n <= 1 || left <= 1 || f.RowCounts[TOptions] == 0 || f.RowCounts[TRelics] == 0) return none;
        bool gold = _ids.GoldRelics.Count > 0 && _ids.GoldKey >= 0 && !Owns(f, _ids.Ectoplasm);
        bool cardRelic = false, goldRelic = false;
        List<int> cards = new(), golds = new();
        for (int a = 0; a < n; a++)
        {
            int o = excluded.Contains(a) ? -1 : Option(f, a);
            if (o < 0 || f.GetCell(TOptions, o, OptKind) != OptReward || (f.GetCell(TOptions, o, OptFlags) & OptBlocked) != 0) continue;
            int key = f.GetCell(TOptions, o, OptKey);
            if (_ids.CardKeys.Contains(key)) cards.Add(a);
            else if (gold && key == _ids.GoldKey) golds.Add(a);
            else if (OfferedRelic(f, o, key) is int relic and >= 0)
            {
                cardRelic |= _ids.CardRelics.Contains(relic);
                goldRelic |= gold && _ids.GoldRelics.Contains(relic);
            }
        }
        var rows = new List<int>();
        if (cardRelic) rows.AddRange(cards);
        if (goldRelic) rows.AddRange(golds);
        return rows.Count > 0 && rows.Count < left ? rows : none;
    }

    private int OfferedRelic(SpireNetFrame f, int option, int key)
    {
        if ((_ids.RelicKey >= 0 && key != _ids.RelicKey) || f.GetCell(TOptions, option, OptRefTable) != TRelics) return -1;
        int r = f.GetCell(TOptions, option, OptRefRow);
        return r >= 0 && r < f.RowCounts[TRelics] && f.GetCell(TRelics, r, RelZone) == ItemZoneOffer ? f.GetCell(TRelics, r, RelId) : -1;
    }

    /// <summary>Moves with a free alternative on the same screen.</summary>
    private List<int> NeverBetter(SpireNetFrame f, List<int> excluded)
    {
        var none = new List<int>();
        int n = f.NActions, left = n - excluded.Count, kind = f.Kind;
        if (n <= 1 || left <= 1 || f.RowCounts[TOptions] == 0) return none;
        var rows = new List<int>();
        if (kind == KindCardReward)
        {
            List<int> skip = new(), sacrifice = new(), reroll = new();
            for (int a = 0; a < n; a++)
            {
                int o = excluded.Contains(a) ? -1 : Option(f, a);
                if (o < 0 || f.GetCell(TOptions, o, OptKind) != OptCardAlt || (f.GetCell(TOptions, o, OptFlags) & OptBlocked) != 0) continue;
                int key = f.GetCell(TOptions, o, OptKey);
                if (_ids.AltReroll > 0 && key == _ids.AltReroll) reroll.Add(a);
                else if (_ids.AltSacrifice > 0 && key == _ids.AltSacrifice) sacrifice.Add(a);
                else if (_ids.AltSkip > 0 && key == _ids.AltSkip) skip.Add(a);
            }
            if (reroll.Count > 0) rows.AddRange(sacrifice);
            if (_rewardCardCount == 1 && (sacrifice.Count > 0 || reroll.Count > 0)) rows.AddRange(skip);
        }
        else if (kind == KindRest)
        {
            if (_ids.FreeRest.Count == 0 || !Owns(f, _ids.MiniatureTent)) return none;
            bool free = false;
            for (int a = 0; a < n; a++)
            {
                if (excluded.Contains(a)) continue;
                if (Verb(f, a) == VerbProceed) rows.Add(a);
                int o = Option(f, a);
                free |= o >= 0 && f.GetCell(TOptions, o, OptKind) == OptRest && (f.GetCell(TOptions, o, OptFlags) & OptBlocked) == 0
                    && _ids.FreeRest.Contains(f.GetCell(TOptions, o, OptKey));
            }
            if (!free) return none;
        }
        else if (kind == KindReward)
        {
            if (_ids.PotionBelt <= 0 || f.RowCounts[TSeats] == 0 || f.RowCounts[TRelics] == 0 || !PotionSlotsFull(f)) return none;
            bool belt = false;
            var offered = new List<int>();
            for (int a = 0; a < n; a++)
            {
                if (excluded.Contains(a)) continue;
                if (Verb(f, a) == VerbDiscardPotion) rows.Add(a);
                int o = Option(f, a);
                if (o < 0 || f.GetCell(TOptions, o, OptKind) != OptReward || (f.GetCell(TOptions, o, OptFlags) & OptBlocked) != 0) continue;
                int key = f.GetCell(TOptions, o, OptKey);
                if (_ids.PotionKey > 0 && key == _ids.PotionKey) offered.Add(a);
                else belt |= OfferedRelic(f, o, key) == _ids.PotionBelt;
            }
            if (!belt) return none;
            rows.AddRange(offered);
        }
        return rows.Count > 0 && rows.Count < left ? rows : none;
    }

    private bool AdvancesArchitect(SpireNetFrame f, int action)
    {
        if (_ids.ArchitectEvent < 0 || _ids.ArchitectDialogue < 0 || f.Kind != KindEvent || f.GetGlobal(GEventId) != _ids.ArchitectEvent) return false;
        int o = Option(f, action);
        return o >= 0 && f.GetCell(TOptions, o, OptKind) == OptEvent && f.GetCell(TOptions, o, OptKey) == _ids.ArchitectDialogue;
    }
}
