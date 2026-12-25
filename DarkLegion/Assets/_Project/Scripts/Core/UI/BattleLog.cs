using System;
using System.Collections.Generic;
using System.Globalization;

namespace DarkLegion.Core
{
    /// <summary>기록 문장에 채울 값 하나. 이름은 정의 ID로만 들고, 글자로 바꾸는 일은 화면이 한다.</summary>
    public readonly struct BattleLogArg
    {
        public string Name { get; }
        /// <summary>공식 정의 ID. 화면이 이름으로 바꾼다.</summary>
        public string DefinitionId { get; }
        /// <summary>다른 문구의 키. 화면이 그 문장으로 바꾼다.</summary>
        public string TextKey { get; }
        public string Text { get; }

        BattleLogArg(string name, string definitionId, string textKey, string text)
        {
            Name = name; DefinitionId = definitionId; TextKey = textKey; Text = text;
        }

        internal static BattleLogArg Of(string name, string definitionId) => new BattleLogArg(name, definitionId ?? "", null, null);
        internal static BattleLogArg Key(string name, string key) => new BattleLogArg(name, null, key, null);
        internal static BattleLogArg Number(string name, int value) => new BattleLogArg(name, null, null, value.ToString(CultureInfo.InvariantCulture));
        internal static BattleLogArg Change(string name, int value) =>
            new BattleLogArg(name, null, null, (value > 0 ? "+" : "") + value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>전투 기록 한 줄. 사건 하나가 한 줄이다. 라운드 구분선만 사건이 없다.</summary>
    public sealed class BattleLogLine
    {
        public int Round { get; internal set; }
        /// <summary>이 줄을 만든 판정 단위의 순번. 같은 입력에서 나온 줄끼리 같다.</summary>
        public int JudgmentSequence { get; internal set; }
        /// <summary>사건 순번. 라운드 구분선은 null.</summary>
        public int? EventSequence { get; internal set; }
        public BattleEventKind? Kind { get; internal set; }
        /// <summary>원인을 따라 들어간 깊이. 0이면 원인 줄이 없다.</summary>
        public int Depth { get; internal set; }
        /// <summary>전체 자동 공격이 한 공격인지.</summary>
        public bool Automatic { get; internal set; }
        public string Key { get; internal set; }
        internal string StarterChange { get; set; }
        public IReadOnlyList<BattleLogArg> Args { get; internal set; }
        /// <summary>관련 유닛. 화면이 이 줄에 올렸을 때 강조한다. 없으면 null.</summary>
        public string ActorUnitId { get; internal set; }
        public string TargetUnitId { get; internal set; }
        public bool IsRound => !Kind.HasValue;
    }

    /// <summary>판정 단위 하나를 기록으로 바꾼 결과. 줄과 숨긴 사건을 더하면 그 판정 단위의 사건 수와 같다.</summary>
    public sealed class BattleLogGroup
    {
        public int JudgmentSequence { get; internal set; }
        public int EventCount { get; internal set; }
        public IReadOnlyList<BattleLogLine> Lines { get; internal set; }
        /// <summary>줄로 보이지 않는 사건의 순번 (<see cref="BattleLog.IsBookkeeping"/>, 피해 줄에 합친 흡수).</summary>
        public IReadOnlyList<int> Hidden { get; internal set; }
    }

    /// <summary>
    /// 전투 기록 (PNL-02, RV-20-07, RC-UI32). 정착한 사건 목록만 읽어 줄로 바꾼다.
    /// 상태와 난수를 바꾸지 않고 저장하지 않는다. 최근 <see cref="Limit"/>줄만 메모리에 둔다.
    /// 대기 적의 종류와 순서, 추첨 값은 줄에 넣지 않는다.
    /// </summary>
    public sealed class BattleLog : IBattleEventSink
    {
        public const int Limit = 300;
        const int DiagnosticLimit = 20;
        const string PlayerKey = "log.player";

        readonly BattleContext _battle;
        readonly IBattleEventSink _next;
        readonly List<BattleLogLine> _lines = new List<BattleLogLine>();
        readonly List<JudgmentEventBatch> _recent = new List<JudgmentEventBatch>();
        readonly Dictionary<BattleEntityId, string> _units = new Dictionary<BattleEntityId, string>();
        readonly Dictionary<int, string> _cards = new Dictionary<int, string>();
        readonly Dictionary<string, string> _intents = new Dictionary<string, string>(StringComparer.Ordinal);
        int _round;

        /// <summary>지금까지 만든 줄 수. 지운 줄도 센다. 화면은 이 값이 바뀔 때만 다시 그린다.</summary>
        public int Total { get; private set; }
        /// <summary>오래된 순.</summary>
        public IReadOnlyList<BattleLogLine> Lines => _lines;
        /// <summary>마지막으로 받은 판정 단위.</summary>
        public BattleLogGroup Last { get; private set; }
        /// <summary>개발 진단용. 최근 판정 단위의 사건을 고치지 않고 오래된 순으로 둔다 (RV-20-07). 제품 화면은 읽지 않는다.</summary>
        internal IReadOnlyList<JudgmentEventBatch> RecentJudgments => _recent;
        /// <summary>켜져 있는 동안 정착한 직접 공격은 전체 자동 공격으로 적는다.</summary>
        internal bool Automatic { get; set; }

        /// <param name="next">먼저 연결돼 있던 수신부. 같은 사건을 이어서 받는다.</param>
        public BattleLog(BattleContext battle, IBattleEventSink next = null)
        {
            _battle = battle ?? throw new ArgumentNullException(nameof(battle));
            _next = next;
        }

        public void OnJudgmentSettled(JudgmentEventBatch batch)
        {
            try { Add(batch); }
            finally { _next?.OnJudgmentSettled(batch); }
        }

        void Add(JudgmentEventBatch batch)
        {
            if (batch == null) return;
            _recent.Add(batch);
            if (_recent.Count > DiagnosticLimit) _recent.RemoveAt(0);
            int before = _lines.Count;
            if (_battle.Turn > 0 && _battle.Turn != _round)
            {
                _round = _battle.Turn;
                _lines.Add(new BattleLogLine
                {
                    Round = _round, JudgmentSequence = batch.JuId.Sequence, Key = "log.round",
                    Args = new[] { BattleLogArg.Number("round", _round) }
                });
            }
            Last = Describe(batch);
            _lines.AddRange(Last.Lines);
            Total += _lines.Count - before;
            if (_lines.Count > Limit) _lines.RemoveRange(0, _lines.Count - Limit);
        }

        /// <summary>
        /// 게임에서 일어난 일이 아니라 처리 과정을 남긴 사건. 줄로 보이지 않는다.
        /// 진단 사건은 제품 화면이 읽지 않고, 카드 이동과 칸 예약은 그 원인이 되는 사건의 줄이 이미 말한다.
        /// </summary>
        public static bool IsBookkeeping(BattleEventKind kind)
        {
            switch (kind)
            {
                case BattleEventKind.JuStarted:
                case BattleEventKind.Settled:
                case BattleEventKind.Diagnostic:
                case BattleEventKind.SlotReleased:
                case BattleEventKind.CardMoved:
                case BattleEventKind.AllySummonSlotReserved:
                case BattleEventKind.AllySummonSlotConsumed:
                case BattleEventKind.AllySummonSlotReleased:
                    return true;
                default:
                    return false;
            }
        }

        BattleLogGroup Describe(JudgmentEventBatch batch)
        {
            ReadNames(batch);
            var lines = new List<BattleLogLine>();
            var hidden = new List<int>();
            var depths = new Dictionary<int, int>();
            for (int i = 0; i < batch.Events.Count; i++)
            {
                var e = batch.Events[i];
                int depth = e.CauseSequence.HasValue && depths.TryGetValue(e.CauseSequence.Value, out int parent) ? parent : 0;
                var line = LineOf(batch.Events, i);
                if (line == null)
                {
                    hidden.Add(e.Sequence);
                    depths[e.Sequence] = depth; // 숨긴 사건 아래의 줄은 그 위의 보이는 원인에 붙는다.
                }
                else
                {
                    line.Round = _round;
                    line.JudgmentSequence = batch.JuId.Sequence;
                    line.EventSequence = e.Sequence;
                    line.Kind = e.Kind;
                    line.Depth = depth;
                    line.ActorUnitId = UnitIdOf(e.ActorEntityId);
                    line.TargetUnitId = UnitIdOf(e.TargetEntityId);
                    lines.Add(line);
                    depths[e.Sequence] = depth + 1;
                }
                // 이름은 그 사건 시점의 것이다. 진화·변환 뒤의 줄부터 새 이름을 쓴다.
                if ((e.Kind == BattleEventKind.Evolved || e.Kind == BattleEventKind.ElementTransformed) && e.TargetEntityId.HasValue)
                    _units[e.TargetEntityId.Value] = Between(e.DetailCode, '>', ':');
            }
            return new BattleLogGroup { JudgmentSequence = batch.JuId.Sequence, EventCount = batch.Events.Count, Lines = lines, Hidden = hidden };
        }

        BattleLogLine LineOf(IReadOnlyList<BattleEventRecord> events, int index)
        {
            var e = events[index];
            if (IsBookkeeping(e.Kind)) return null;
            string detail = e.DetailCode;
            switch (e.Kind)
            {
                case BattleEventKind.ActionExecuted:
                    // 시작 유물 발동과 직접 공격 선언만 공개한다. 큐 내부 동작 이름은 숨긴다.
                    if (e.Source == BattleEventSource.Trigger && RelicIds.IsStarter(detail))
                    {
                        var effect = Line("log.card", BattleLogArg.Of("card", detail));
                        effect.StarterChange = BattleLogArg.Change("amount", e.DeltaValue ?? 0).Text;
                        return effect;
                    }
                    if (e.Source != BattleEventSource.DirectAttack) return null;
                    var attack = Line("log.attack", Unit("actor", e.ActorEntityId), Unit("target", e.TargetEntityId));
                    attack.Automatic = Automatic;
                    return attack;
                case BattleEventKind.DamageApplied:
                    return Line("log.damage", Unit("target", e.TargetEntityId), BattleLogArg.Number("amount", -(e.DeltaValue ?? 0)),
                        BattleLogArg.Number("absorbed", AbsorbedBefore(events, index)));
                case BattleEventKind.StatusChanged:
                    return StatusLine(events, index);
                case BattleEventKind.UnitDied:
                    return Line("log.death", Unit("target", e.TargetEntityId));
                case BattleEventKind.UnitSummoned:
                    return e.RemainingReserve.HasValue
                        ? Line("log.reinforce", Unit("target", e.TargetEntityId), BattleLogArg.Number("count", e.RemainingReserve.Value))
                        : Line("log.summon", Unit("target", e.TargetEntityId));
                case BattleEventKind.EnemyActionResolved:
                    return EnemyActionLine(e);
                case BattleEventKind.EmergencyStopped:
                    return Line("log.stopped");
                case BattleEventKind.IntentFixed:
                    return Line("log.intent", Unit("actor", e.ActorEntityId), Action(e.IntentId));
                case BattleEventKind.EnemyTargetChanged:
                    return Line("log.retarget", Unit("actor", e.ActorEntityId), Unit("target", e.TargetEntityId));
                case BattleEventKind.BossPhaseChanged:
                    return Line("log.phase", Unit("actor", e.ActorEntityId), BattleLogArg.Number("phase", IntAfter(detail, ':')));
                case BattleEventKind.CardsDrawn:
                    return Line("log.draw", BattleLogArg.Number("count", e.AfterValue ?? 0));
                case BattleEventKind.DeckRecycled:
                    return Line("log.recycle", BattleLogArg.Number("count", e.AfterValue ?? 0));
                case BattleEventKind.HandOverflow:
                    return Line("log.overflow", Card(e));
                case BattleEventKind.TokensCreated:
                    return Line("log.token", BattleLogArg.Of("target", Before(detail, ':')), BattleLogArg.Number("count", e.AfterValue ?? 0));
                case BattleEventKind.EchoReserved: return Line("log.echo_reserved", Card(e));
                case BattleEventKind.EchoExecuted: return Line("log.echo", Card(e));
                case BattleEventKind.CardCreated: return Line("log.card_created", Card(e));
                case BattleEventKind.CardRemoved: return Line("log.card_removed", Card(e));
                case BattleEventKind.CardUsed: return Line("log.card", Card(e));
                case BattleEventKind.CrystalChanged:
                    return Line("log.crystal", BattleLogArg.Change("amount", e.DeltaValue ?? 0), BattleLogArg.Number("after", e.AfterValue ?? 0));
                case BattleEventKind.Sacrificed: return Line("log.sacrifice", Unit("target", e.TargetEntityId));
                case BattleEventKind.SacrificeSkipped: return Line("log.sacrifice_skipped", Unit("target", e.TargetEntityId));
                case BattleEventKind.AllySummonFailed: return Line("log.summon_failed", Card(e));
                case BattleEventKind.Healed:
                    return Line("log.heal", Unit("target", e.TargetEntityId), BattleLogArg.Number("amount", e.DeltaValue ?? 0));
                case BattleEventKind.Revived: return Line("log.revive", Unit("target", e.TargetEntityId));
                case BattleEventKind.ReviveFailed: return Line("log.revive_failed", Card(e));
                case BattleEventKind.DeathMarkAdded: return Line("log.mark_added", Card(e));
                case BattleEventKind.DeathMarkRemoved: return Line("log.mark_removed", Card(e));
                case BattleEventKind.FusionExecuted: return Line("log.fusion", Card(e));
                case BattleEventKind.FusionSkipped: return Line("log.fusion_skipped", Card(e));
                case BattleEventKind.FusionMaterialRemoved:
                    return Line("log.fusion_material", e.TargetEntityId.HasValue ? Unit("target", e.TargetEntityId) : BattleLogArg.Of("target", CardOf(e)));
                case BattleEventKind.FusionResultCreated:
                    return Line("log.fusion_result", BattleLogArg.Of("target", Before(detail, '>')));
                case BattleEventKind.EvolutionProgressed:
                    return Line("log.evolution_progress", Unit("target", e.TargetEntityId), BattleLogArg.Number("amount", e.AfterValue ?? 0));
                case BattleEventKind.Evolved:
                    return Line("log.evolved", BattleLogArg.Of("before", Before(detail, '>')), BattleLogArg.Of("after", Between(detail, '>', ':')));
                case BattleEventKind.EvolutionActivated: return Line("log.evolution_activated", Unit("target", e.TargetEntityId));
                case BattleEventKind.ElementTransformed:
                    return Line("log.element_changed", BattleLogArg.Of("before", Before(detail, '>')), BattleLogArg.Of("after", Between(detail, '>', ':')));
                case BattleEventKind.ElementEnhanced: return Line("log.element_enhanced", Unit("target", e.TargetEntityId));
                case BattleEventKind.NodeBuffApplied: return Line("log.node_buff", BattleLogArg.Of("name", Before(detail, '#')));
                case BattleEventKind.FloorDebuffPending: return Line("log.floor_debuff", BattleLogArg.Of("name", Before(detail, ':')));
                case BattleEventKind.BossDebuffApplied: return Line("log.boss_debuff", BattleLogArg.Of("name", Before(detail, ':')));
                case BattleEventKind.BossDebuffExpired: return Line("log.boss_debuff_ended", BattleLogArg.Of("name", detail));
                case BattleEventKind.EnemySummonResolved:
                    return EnemySummonLine(e);
                case BattleEventKind.TrapInstalled: return Line("log.trap_installed", Card(e));
                case BattleEventKind.TrapFired: return Line("log.trap", Card(e));
                case BattleEventKind.TrapRemoved:
                    // 발동해서 떠난 것은 바로 앞의 발동 줄이 말한다.
                    return e.ResolutionReason == TrapRemovalReason.Fired.ToString() ? null : Line("log.trap_removed", Card(e));
                default:
                    // 문구를 정하지 않은 새 사건도 조용히 사라지지 않는다. 화면이 [MISSING:키]로 보인다.
                    return Line("log.event." + e.Kind);
            }
        }

        /// <summary>보스 소환 결과 (RD-20 §9.1). 수와 까닭은 Core가 사건에 적은 값 그대로다.</summary>
        BattleLogLine EnemySummonLine(BattleEventRecord e)
        {
            int requested = e.DeltaValue ?? 0, actual = e.AfterValue ?? 0;
            var actor = Unit("actor", e.ActorEntityId);
            if (actual == 0 && e.ResolutionReason == "NoEmptySlot") return Line("log.enemy_summon_no_slot", actor);
            if (actual == 0 && e.ResolutionReason == "SpawnLimit") return Line("log.enemy_summon_limit", actor);
            return actual < requested
                ? Line("log.enemy_summon_partial", actor, BattleLogArg.Number("requested", requested), BattleLogArg.Number("count", actual))
                : Line("log.enemy_summon", actor, BattleLogArg.Number("count", actual));
        }

        BattleLogLine EnemyActionLine(BattleEventRecord e)
        {
            if (e.ResolutionReason == "Blocked") return Line("log.enemy_blocked", Unit("actor", e.ActorEntityId));
            if (e.ResolutionReason == "NoTarget") return Line("log.enemy_no_target", Unit("actor", e.ActorEntityId));
            if (!e.TargetEntityId.HasValue) return Line("log.enemy_action", Unit("actor", e.ActorEntityId), Action(e.IntentId));
            return CategoryOf(e.IntentId) == IntentCategory.DirectAttack.ToString()
                ? Line("log.attack", Unit("actor", e.ActorEntityId), Unit("target", e.TargetEntityId))
                : Line("log.enemy_action_on", Unit("actor", e.ActorEntityId), Unit("target", e.TargetEntityId), Action(e.IntentId));
        }

        /// <summary>상세 코드는 "정의#수명번호:사유"다. 막은 피해는 피해 줄의 흡수량으로, 값이 그대로인 갱신은 보이지 않는다.</summary>
        BattleLogLine StatusLine(IReadOnlyList<BattleEventRecord> events, int index)
        {
            var e = events[index];
            int delta = e.DeltaValue ?? 0;
            if (delta == 0 || IsAbsorb(e) && DamageAfter(events, index)) return null;
            string id = Before(e.DetailCode, '#');
            var target = Unit("target", e.TargetEntityId);
            if (id.StartsWith("AtkBuff:", StringComparison.Ordinal)) return Line("log.attack_bonus", target, BattleLogArg.Change("amount", delta));
            if (id.StartsWith("DefBuff:", StringComparison.Ordinal)) return Line("log.defense_bonus", target, BattleLogArg.Change("amount", delta));
            var status = !Enum.TryParse(id, out StatusType type) ? BattleLogArg.Of("status", id)
                : type == StatusType.Taunt ? BattleLogArg.Key("status", StatusView.TauntTextKey)
                : BattleLogArg.Of("status", StatusView.OfficialIdOf(type));
            return Line("log.status", target, status, BattleLogArg.Change("amount", delta));
        }

        static bool IsAbsorb(BattleEventRecord e) =>
            e.Kind == BattleEventKind.StatusChanged && e.DetailCode.StartsWith("Shield#", StringComparison.Ordinal) && e.DetailCode.Contains(":Absorb");

        static bool DamageAfter(IReadOnlyList<BattleEventRecord> events, int index)
        {
            for (int i = index + 1; i < events.Count; i++)
                if (Nullable.Equals(events[i].TargetEntityId, events[index].TargetEntityId))
                {
                    if (events[i].Kind == BattleEventKind.DamageApplied) return true;
                    if (IsAbsorb(events[i])) return false;
                }
            return false;
        }

        static int AbsorbedBefore(IReadOnlyList<BattleEventRecord> events, int index)
        {
            for (int i = index - 1; i >= 0; i--)
            {
                if (!Nullable.Equals(events[i].TargetEntityId, events[index].TargetEntityId)) continue;
                if (events[i].Kind == BattleEventKind.DamageApplied) return 0;
                if (IsAbsorb(events[i])) return -(events[i].DeltaValue ?? 0);
            }
            return 0;
        }

        // ===== 이름 =====

        /// <summary>죽거나 떠난 유닛과 카드도 이름이 남도록 정착할 때 적어 둔다.</summary>
        void ReadNames(JudgmentEventBatch batch)
        {
            foreach (var e in batch.Events)
            {
                // 한 판정 단위 안에서 모습이 바뀐 유닛은 바뀌기 전 이름으로 시작한다.
                if ((e.Kind == BattleEventKind.Evolved || e.Kind == BattleEventKind.ElementTransformed)
                    && e.TargetEntityId.HasValue && !_units.ContainsKey(e.TargetEntityId.Value))
                    _units[e.TargetEntityId.Value] = Before(e.DetailCode, '>');
                if (e.Kind == BattleEventKind.IntentFixed && e.IntentId != null)
                    _intents[e.IntentId] = e.DetailCode.Substring(e.DetailCode.LastIndexOf(':') + 1);
            }
            var deck = _battle.Player?.Deck;
            if (deck == null) return;
            foreach (var pile in new[] { deck.DrawPile, deck.Hand, deck.DiscardPile, deck.ExhaustPile, deck.OnField, deck.Destroyed, deck.InUse })
                foreach (var card in pile) _cards[card.InstanceId] = card.CardId;
            foreach (var trap in _battle.Traps.Installed) _cards[trap.Card.InstanceId] = trap.Card.CardId;
        }

        BattleLogArg Unit(string name, BattleEntityId? id)
        {
            if (!id.HasValue) return BattleLogArg.Of(name, null);
            if (Nullable.Equals(id, _battle.Player?.EntityId)) return BattleLogArg.Key(name, PlayerKey);
            if (!_units.TryGetValue(id.Value, out string definition))
                _units[id.Value] = definition = _battle.Ids.TryGetEntity(id.Value, out var record) ? record.DefinitionId.Value : id.Value.ToString();
            return BattleLogArg.Of(name, definition);
        }

        string UnitIdOf(BattleEntityId? id) => id.HasValue && _battle.Ids.TryGetEntity(id.Value, out var record) ? record.Unit?.UnitId : null;

        BattleLogArg Card(BattleEventRecord e) => BattleLogArg.Of("card", CardOf(e));

        /// <summary>덱에 없는 사본·토큰 카드는 사건이 적은 카드 ID를 쓴다.</summary>
        string CardOf(BattleEventRecord e)
        {
            if (e.CardInstanceId.HasValue && _cards.TryGetValue(e.CardInstanceId.Value, out string id)) return id;
            string detail = e.DetailCode;
            switch (e.Kind)
            {
                case BattleEventKind.CardCreated:
                    int start = detail.IndexOf(':');
                    id = Before(Before(start < 0 ? detail : detail.Substring(start + 1), '>'), ':');
                    break;
                case BattleEventKind.TrapFired:
                    id = Before(detail, ':');
                    break;
                case BattleEventKind.CardUsed:
                case BattleEventKind.CardRemoved:
                case BattleEventKind.EchoReserved:
                case BattleEventKind.EchoExecuted:
                case BattleEventKind.TrapInstalled:
                case BattleEventKind.TrapRemoved:
                    id = detail;
                    break;
                default:
                    return "";
            }
            if (e.CardInstanceId.HasValue) _cards[e.CardInstanceId.Value] = id;
            return id;
        }

        string CategoryOf(string intentId) => intentId != null && _intents.TryGetValue(intentId, out string category) ? category : null;

        BattleLogArg Action(string intentId) =>
            BattleLogArg.Key("action", "log.action." + (CategoryOf(intentId) ?? IntentCategory.OtherSpecial.ToString()));

        static BattleLogLine Line(string key, params BattleLogArg[] args) => new BattleLogLine { Key = key, Args = args };

        static string Before(string text, char mark)
        {
            int at = text.IndexOf(mark);
            return at < 0 ? text : text.Substring(0, at);
        }

        static string Between(string text, char from, char to)
        {
            int at = text.IndexOf(from);
            return Before(at < 0 ? text : text.Substring(at + 1), to);
        }

        static int IntAfter(string text, char mark) =>
            int.TryParse(text.Substring(text.IndexOf(mark) + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0;
    }
}
