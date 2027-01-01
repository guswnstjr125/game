using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>한 시점의 전투 상태 서명 (IMP-062 W16). 두 값을 나눠 둔다: 판 전체와, 판 전체 + 난수 상태.</summary>
    public sealed class OfficialBattleSignatureValue
    {
        /// <summary>난수를 뺀 판 상태. 같아도 앞으로의 뽑기가 다를 수 있으므로 반복의 확정 근거가 아니다.</summary>
        public string BoardHash { get; }
        /// <summary>판 상태와 난수 상태를 합친 값. 같으면 같은 선택에 같은 미래가 이어진다.</summary>
        public string ExactHash { get; }
        /// <summary>해시 전 원문. 시험과 원인 분석에만 쓴다.</summary>
        internal string BoardText { get; }

        internal OfficialBattleSignatureValue(string boardText, string rngText)
        {
            BoardText = boardText;
            BoardHash = OfficialStateComparer.ComputeSha256(boardText);
            ExactHash = OfficialStateComparer.ComputeSha256(boardText + "|rng=" + rngText);
        }
    }

    /// <summary>
    /// 전투가 같은 상태로 되돌아왔는지 판정하는 서명 (IMP-062, FV-05·W16).
    ///
    /// 결과 해시(<see cref="OfficialStateComparer.CaptureBattle"/>)는 이 용도로 쓸 수 없다.
    /// 그 해시는 두 실행이 완전히 같은지 비교하는 값이라 라운드 번호·소비한 난수 수·발급 번호를 담는다.
    /// 그래서 진짜 반복에서도 값이 늘 다르고, 반대로 적의 다음 행동 단계와 특성 잔여 횟수는 담지 않는다.
    ///
    /// 여기서는 전투 객체를 필드 단위로 모두 읽고, 아래 <see cref="Rules"/>에 이유를 적은 것만 빼거나 바꾼다.
    /// 규칙에 없는 새 필드는 저절로 포함된다. 빠뜨려서 다른 상태를 같다고 하는 쪽이 더 위험하기 때문이다.
    /// 읽기만 하며 규칙·난수·결과·기존 해시를 바꾸지 않는다.
    /// </summary>
    internal static class OfficialBattleStateSignature
    {
        /// <summary>한 번의 서명에서 방문할 수 있는 객체 수. 넘으면 관측 실패로 드러낸다.</summary>
        internal const int MaxVisitedObjects = 50_000;

        private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        internal sealed class Rule
        {
            /// <summary>이 필드를 그대로 담지 않는 이유.</summary>
            public string Reason;
            /// <summary>null이면 제외한다.</summary>
            public Action<Walk, object, object> Write;
        }

        private sealed class FieldPlan
        {
            public string Name;
            public FieldInfo Field;
            public Rule Rule;
        }

        private static readonly ConcurrentDictionary<Type, FieldPlan[]> Plans = new ConcurrentDictionary<Type, FieldPlan[]>();

        /// <summary>실행 중 바뀌지 않는 데이터 정의. 정의 ID만 적는다.</summary>
        internal static readonly IReadOnlyCollection<string> DefinitionTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            nameof(CardDefinition), nameof(TrapDefinition), nameof(OfficialMonsterTrait), nameof(OfficialMonsterTraitBundle),
            nameof(OfficialAllyAttackTrait), nameof(OfficialAttackEffect), nameof(OfficialCurseSpec), nameof(CardCatalog), nameof(FusionCatalog),
            nameof(EvolutionCatalog), nameof(EnemyKitCatalog), nameof(BossPatternCatalog), nameof(OfficialCombatCatalog), nameof(OfficialCatalog),
            nameof(OfficialProductCatalog)
        };

        internal static readonly IReadOnlyDictionary<string, Rule> Rules = BuildRules();

        public static OfficialBattleSignatureValue Capture(BattleContext battle)
        {
            if (battle == null) throw new ArgumentNullException(nameof(battle));
            if (battle.OfficialCombat == null)
                throw new NotSupportedException("공식 전투가 아니다: 레거시 적 행동표의 상태는 서명이 담지 않는다");
            var rng = battle.Random.CaptureState();
            var walk = new Walk(battle);
            walk.Visit(battle);
            return new OfficialBattleSignatureValue(walk.Text, string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}.{3}", rng.S0, rng.S1, rng.S2, rng.S3));
        }

        /// <summary>서명이 읽는 타입의 필드 이름 전체. 상속한 필드도 담는다.</summary>
        internal static IEnumerable<(string DeclaringType, string Name)> FieldsOf(Type type)
        {
            for (var t = type; t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(InstanceFields))
                    yield return (t.Name, NameOf(f));
        }

        private static string NameOf(FieldInfo field)
        {
            string name = field.Name;
            return name.Length > 0 && name[0] == '<' && name.EndsWith(">k__BackingField", StringComparison.Ordinal)
                ? name.Substring(1, name.IndexOf('>') - 1)
                : name;
        }

        private static FieldPlan[] PlanOf(Type type) => Plans.GetOrAdd(type, key =>
        {
            var plans = new List<FieldPlan>();
            for (var t = key; t != null && t != typeof(object); t = t.BaseType)
            {
                foreach (var f in t.GetFields(InstanceFields))
                {
                    string name = NameOf(f);
                    Rules.TryGetValue(t.Name + "." + name, out var rule);
                    if (rule != null && rule.Write == null) continue;
                    plans.Add(new FieldPlan { Name = t.Name + "." + name, Field = f, Rule = rule });
                }
            }
            return plans.OrderBy(p => p.Name, StringComparer.Ordinal).ToArray();
        });

        /// <summary>서명 한 번의 작업 상태. 같은 객체는 처음 만난 순서 번호로 다시 가리킨다.</summary>
        internal sealed class Walk
        {
            private StringBuilder _sb = new StringBuilder(32 * 1024);
            private readonly Dictionary<object, int> _seen = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<int, int> _entityRank = new Dictionary<int, int>();
            private readonly Dictionary<int, int> _cardRank = new Dictionary<int, int>();

            public BattleContext Battle { get; }
            public int Turn => Battle.Turn;
            public string Text => _sb.ToString();

            public Walk(BattleContext battle)
            {
                Battle = battle;
                // 발급 번호는 계속 커지지만 규칙이 쓰는 것은 번호의 앞뒤뿐이다 (같은 조건이면 먼저 나온 개체부터).
                // 그래서 지금 전투에 남은 개체·카드 안의 순위로 바꾼다.
                var units = new List<RuntimeUnit>();
                if (battle.Player != null) units.Add(battle.Player);
                units.AddRange(battle.Allies);
                units.AddRange(battle.Enemies);
                units.AddRange(RevivableDead(battle));
                foreach (int seq in units.Where(u => u.EntityId.HasValue).Select(u => u.EntityId.Value.Sequence).Distinct().OrderBy(x => x))
                    _entityRank.Add(seq, _entityRank.Count + 1);
                var deck = battle.Player?.Deck;
                if (deck != null)
                {
                    var cards = deck.DrawPile.Concat(deck.Hand).Concat(deck.DiscardPile).Concat(deck.ExhaustPile).Concat(deck.OnField).Concat(deck.InUse)
                        .Concat(battle.Traps.Installed.Select(t => t.Card)).Concat(deck.Destroyed.Where(c => c.IsFromRunDeck))
                        .Concat(battle.Allies.Select(a => a.SourceCard).Where(c => c != null));
                    foreach (int id in cards.Select(c => c.InstanceId).Distinct().OrderBy(x => x))
                        _cardRank.Add(id, _cardRank.Count + 1);
                }
            }

            public bool Knows(BattleEntityId id) => _entityRank.ContainsKey(id.Sequence);
            public void Raw(string text) => _sb.Append(text);
            public void Int(long value) => _sb.Append(value.ToString(CultureInfo.InvariantCulture));
            public void Entity(BattleEntityId id) => _sb.Append(_entityRank.TryGetValue(id.Sequence, out int rank) ? "u" + rank.ToString(CultureInfo.InvariantCulture) : "u?");
            public string CardRank(int instanceId) => _cardRank.TryGetValue(instanceId, out int rank) ? "c" + rank.ToString(CultureInfo.InvariantCulture) : "c?";

            public void Sorted(IEnumerable<string> parts)
            {
                _sb.Append('{');
                foreach (string p in parts.OrderBy(x => x, StringComparer.Ordinal)) _sb.Append(p).Append(',');
                _sb.Append('}');
            }

            private string Render(object value)
            {
                var outer = _sb;
                _sb = new StringBuilder();
                try
                {
                    Visit(value);
                    return _sb.ToString();
                }
                finally { _sb = outer; }
            }

            public void Visit(object value)
            {
                switch (value)
                {
                    case null: _sb.Append('-'); return;
                    case string s: _sb.Append('"').Append(s.Replace("\"", "\\\"")).Append('"'); return;
                    case bool b: _sb.Append(b ? '1' : '0'); return;
                    case float f: _sb.Append(f.ToString("R", CultureInfo.InvariantCulture)); return;
                    case double d: _sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); return;
                    case BattleEntityId id: Entity(id); return;
                    // 실행마다 새로 발급되는 번호다. 있는지 없는지만 상태다.
                    case BattleSessionId _:
                    case JudgmentUnitId _:
                    case BattleChoiceId _:
                    case BattleCardInstanceId _: _sb.Append('#'); return;
                    case Delegate del: VisitDelegate(del); return;
                }
                var type = value.GetType();
                if (type.IsEnum || type.IsPrimitive) { _sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture)); return; }
                if (DefinitionTypes.Contains(type.Name)) { _sb.Append(type.Name).Append(':').Append(DefinitionId(value, type)); return; }
                if (!type.IsValueType)
                {
                    if (_seen.TryGetValue(value, out int ordinal)) { _sb.Append('@').Append(ordinal.ToString(CultureInfo.InvariantCulture)); return; }
                    if (_seen.Count >= MaxVisitedObjects) throw new InvalidOperationException("전투 상태가 서명 한도보다 크다: " + type.Name);
                    _seen.Add(value, _seen.Count + 1);
                }
                if (value is IDictionary map) { VisitMap(map); return; }
                if (value is IEnumerable items) { VisitItems(items, type); return; }
                _sb.Append(type.Name).Append('(');
                foreach (var plan in PlanOf(type))
                {
                    _sb.Append(plan.Name, plan.Name.IndexOf('.') + 1, plan.Name.Length - plan.Name.IndexOf('.') - 1).Append('=');
                    object field = plan.Field.GetValue(value);
                    if (plan.Rule != null) plan.Rule.Write(this, value, field);
                    else Visit(field);
                    _sb.Append(';');
                }
                _sb.Append(')');
            }

            private void VisitMap(IDictionary map)
            {
                var rows = new List<string>();
                bool byReference = false;
                foreach (DictionaryEntry e in map)
                {
                    byReference |= !(e.Key is string) && !e.Key.GetType().IsValueType;
                    rows.Add(Render(e.Key) + ":" + Render(e.Value));
                }
                if (byReference) _sb.Append('{').Append(string.Join(",", rows)).Append('}');
                else Sorted(rows);
            }

            private void VisitItems(IEnumerable items, Type type)
            {
                bool isSet = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(HashSet<>);
                if (isSet && (type.GetGenericArguments()[0].IsValueType || type.GetGenericArguments()[0] == typeof(string)))
                {
                    Sorted(items.Cast<object>().Select(Render).ToArray());
                    return;
                }
                _sb.Append('[');
                foreach (object item in items) { Visit(item); _sb.Append(','); }
                _sb.Append(']');
            }

            private void VisitDelegate(Delegate del)
            {
                foreach (var one in del.GetInvocationList())
                {
                    _sb.Append(one.Method.DeclaringType?.Name).Append('.').Append(one.Method.Name);
                    // 람다가 붙잡은 값도 앞으로의 결과를 바꾸는 상태다.
                    if (one.Target != null && one.Target.GetType().Name.StartsWith("<>c__DisplayClass", StringComparison.Ordinal)) Visit(one.Target);
                    _sb.Append('+');
                }
            }

            private static string DefinitionId(object value, Type type)
            {
                foreach (string name in new[] { "Id", "EffectId", "CardId", "MonsterId", "CurseId" })
                {
                    const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                    object id = type.GetProperty(name, any)?.GetValue(value) ?? type.GetField(name, any)?.GetValue(value);
                    if (id != null) return id.ToString();
                }
                return string.Empty;
            }
        }

        /// <summary>죽은 개체 중 다시 전투에 영향을 줄 수 있는 것: 부활 표식이 지금 카드와 이어진 몬스터.</summary>
        private static IEnumerable<RuntimeUnit> RevivableDead(BattleContext battle) =>
            battle.Graveyard.OfType<RuntimeMonster>().Where(m => !m.IsToken && m.EntityId.HasValue && m.SourceCard?.DeathMark != null
                && m.SourceCard.DeathMark.LastEntityId.HasValue && m.SourceCard.DeathMark.LastEntityId.Value.Equals(m.EntityId.Value));

        private static IReadOnlyDictionary<string, Rule> BuildRules()
        {
            var rules = new Dictionary<string, Rule>(StringComparer.Ordinal);
            void Skip(string type, string reason, params string[] names)
            {
                foreach (string n in names) rules.Add(type + "." + n, new Rule { Reason = reason });
            }
            void Map<TOwner, TValue>(string type, string name, string reason, Action<Walk, TOwner, TValue> write) =>
                rules.Add(type + "." + name, new Rule { Reason = reason, Write = (w, owner, value) => write(w, (TOwner)owner, (TValue)value) });
            // 규칙은 그 값이 "이번 라운드인가"만 본다.
            void ThisRound(string type, params string[] names)
            {
                foreach (string n in names)
                    rules.Add(type + "." + n, new Rule
                    {
                        Reason = "규칙은 이번 라운드인지만 본다. 라운드 번호 자체는 계속 커진다",
                        Write = (w, _, value) => w.Raw(value == null ? "-" : (int)value >= w.Turn ? "now" : "past")
                    });
            }

            const string serial = "발급 번호는 계속 커지며 규칙은 값 자체를 쓰지 않는다";
            const string record = "기록·통계·측정용이며 이후 전투 진행이 읽지 않는다";
            const string wiring = "고정된 연결이며 전투 중 바뀌는 상태가 아니다";
            const string settled = "한 번의 판정 안에서만 살아 있고 명령 사이에는 비어 있다";
            const string view = "같은 목록의 읽기 전용 보기다";

            // ---- BattleContext ----
            string b = nameof(BattleContext);
            Skip(b, serial, "_choiceSequence", "_lastIntentId", "_spawnIndex", "_nextUnitNameSequence", "_nextDamageGroupId", "_nextBossDebuffSequence", "Ids");
            Skip(b, record, "Events", "_measurementObserver", "CurrentMeasurementSource", "MetaSacrifices", "MetaExecuteKills", "MetaBurnDamage", "MetaPoisonDamage",
                "MetaPlayerDirectDamage", "MetaChaliceTickDamage", "MetaPlayerHeal", "MetaPlayerOverheal", "MetaTokenSummons", "MetaRevives", "MetaUnattributedDamage",
                "MetaCardDamage", "MetaNonSacrificeAllyDeaths", "MetaBossKilledOnFirstTurn", "MetaCardsPlayed", "MetaZeroCostCardsPlayed", "PendingRunKills",
                "_officialTokenCreations", "RunSettlementApplied");
            Skip(b, wiring, "DataVersion", "BossPhaseChanged", "Cards", "EnemyKits", "Fusion", "Evolution", "BossPatterns");
            Skip(b, settled, "CurrentOrigin", "_activeJuDeathRecords", "_activeJuDeathByEntity", "_activeJuDeadUnits");
            Skip(b, "난수는 판 상태와 나눠 따로 비교한다", "Random");
            Skip(b, "원인마다 새로 만든 문자열을 모아 같은 원인만 거른다. 새 원인은 이 목록과 같을 수 없다", "_processedFloorDebuffCauseIds");
            Skip(b, "레거시 적 행동표 전용이며 공식 전투에서는 비어 있다 (공식 전투가 아니면 서명을 만들지 않는다)", "_bossCurseExecutions", "_brains", "_bossBrains");
            Skip(b, "대기열과 같은 개체를 담은 찾기용 집합이다", "_enemyReserveSet");
            Map<BattleContext, int>(b, "Turn", "첫 라운드인지만 규칙이 본다. 번호 자체는 계속 커진다", (w, _, turn) => w.Raw(turn <= 1 ? "first" : "later"));
            Map<BattleContext, Dictionary<string, (int round, int count)>>(b, "_compositeRoundSuccess", "이번 라운드의 성공 횟수만 유효하다",
                (w, _, map) => w.Sorted(map.Where(p => p.Value.round == w.Turn).Select(p => p.Key + ":" + p.Value.count)));
            Map<BattleContext, Dictionary<string, OfficialRoundEvolutionRegistration>>(b, "_roundEvolutionRegistrations", "이번 라운드에 등록한 것만 유효하다",
                (w, _, map) => w.Sorted(map.Where(p => p.Value.Round == w.Turn).Select(p => p.Key + ":" + p.Value.DrawAmount + ":" + p.Value.Triggered)));
            Map<BattleContext, Queue<(CardDefinition Definition, int OriginalId, int Round)>>(b, "_echoReservations", "남은 라운드 수로 바꾼다", (w, _, queue) =>
            {
                foreach (var e in queue) w.Raw(e.Definition?.Id + ":" + w.CardRank(e.OriginalId) + ":" + (e.Round - w.Turn) + ",");
            });
            Map<BattleContext, List<(RuntimeUnit unit, int draw, int turn)>>(b, "_deathDrawWatchers", "이번 라운드의 감시만 유효하다", (w, _, list) =>
            {
                foreach (var e in list.Where(x => x.turn == w.Turn)) { w.Visit(e.unit); w.Raw(":" + e.draw + ","); }
            });
            Map<BattleContext, List<RuntimeUnit>>(b, "Graveyard", "다시 나올 수 없는 죽은 개체는 계속 쌓이기만 한다. 부활할 수 있는 개체와 보스 처치 여부만 남긴다", (w, battle, list) =>
            {
                w.Raw(list.OfType<RuntimeEnemy>().Any(e => e.IsBoss) ? "boss|" : "|");
                foreach (var unit in RevivableDead(battle)) { w.Visit(unit); w.Raw(","); }
            });
            Map<BattleContext, HashSet<BattleEntityId>>(b, "_damageDeaths", "지금 전투에 영향을 줄 수 있는 개체의 것만 남긴다", (w, _, set) =>
            {
                foreach (var id in set.Where(w.Knows).OrderBy(x => x.Sequence)) { w.Entity(id); w.Raw(","); }
            });
            Map<BattleContext, int>(b, "_totalSpawnedNonBossEnemies", "일반·정예 전투의 남은 소환 예산이다. 보스전 규칙은 이 수를 보지 않는다",
                (w, battle, n) => w.Raw(battle.Field.Boss != null ? "-" : n.ToString(CultureInfo.InvariantCulture)));
            Map<BattleContext, HashSet<int>>(b, "ArchangelRevivalUsedCards", "카드 번호를 순위로 바꾼다", (w, _, set) => w.Sorted(set.Select(w.CardRank)));
            ThisRound(b, "_playerPhaseEndedOnTurn", "_roundEndedOnTurn");

            // ---- 적 행동 ----
            string er = nameof(OfficialEnemyRuntime);
            Skip(er, serial, "_nextUnit");
            Skip(er, wiring, "_catalog");
            Skip(er, "이 전투가 만든 적인지 확인하는 집합이며 죽은 적도 계속 남는다", "_createdEnemies");
            rules.Add(er + "._actors", new Rule { Reason = "살아 있는 적의 행동 단계만 남기고, 행동표가 끝난 뒤의 단계는 하나로 본다", Write = (w, owner, value) => WriteActors(w, (IDictionary)value) });
            Map<OfficialEnemyRuntime, Dictionary<string, int>>(er, "_allocated", "전투당 등장 한도가 있는 적의 수만 규칙이 본다", (w, _, map) =>
            {
                var catalog = CatalogOf(w.Battle);
                w.Sorted(map.Where(p => catalog.Enemy(p.Key).CombatSpawnLimit.HasValue).Select(p => p.Key + ":" + Math.Min(p.Value, catalog.Enemy(p.Key).CombatSpawnLimit.Value)));
            });
            Map<OfficialEnemyRuntime, Dictionary<string, int>>(er, "_statusSuccesses", "전투당 성공 한도가 있는 효과만, 한도까지만 규칙이 본다", (w, _, map) =>
            {
                var limits = EffectLimits(w.Battle);
                w.Sorted(map.Where(p => limits.ContainsKey(p.Key)).Select(p => p.Key + ":" + Math.Min(p.Value, limits[p.Key])));
            });
            string intent = nameof(EnemyIntent);
            Skip(intent, serial, "IntentId");
            Skip(intent, "행동 단계 번호를 담은 이름이다. 행동 내용은 나머지 필드에 있다", "ActionId");
            Skip(nameof(EnemyActionDef), "행동 단계 번호를 담은 이름이다. 행동 내용은 나머지 필드에 있다", "ActionId");
            ThisRound(intent, "Round");

            // ---- 개체 ----
            string u = nameof(RuntimeUnit);
            Skip(u, "번호가 섞인 이름이다. 같은 개체인지는 만난 순서로 가린다", "UnitId");
            Skip(u, record, "MeasurementContext", "_measuredHpReason");
            Skip(u, settled, "DeathEventSequence");
            ThisRound(u, "SpawnRound");
            Skip(nameof(RuntimePlayer), wiring, "CrystalSpent");
            string m = nameof(RuntimeMonster);
            ThisRound(m, "EvolutionActivatedRound", "LastEvolutionCheckRound", "ElementTransformedRound", "RevivedRound");
            Map<RuntimeMonster, int>(m, "OfficialTraitRoundSuccesses", "이번 라운드의 성공 횟수만 유효하다",
                (w, owner, n) => w.Int(owner.OfficialTraitRound == w.Turn ? n : 0));
            Skip(m, "성공 횟수가 이번 라운드 것인지 가릴 때만 쓴다", "OfficialTraitRound");
            Map<RuntimeMonster, Dictionary<string, BattleEntityId>>(m, "OfficialGrantedTraits", "지금 이 개체에 준 특성만 유효하다",
                (w, owner, map) => w.Sorted(map.Where(p => owner.EntityId.HasValue && p.Value.Equals(owner.EntityId.Value)).Select(p => p.Key)));
            Map<RuntimeMonster, HashSet<string>>(m, "OfficialOncePerEntity", "지금 이 개체의 사용 기록만 남기고 개체 번호를 뺀다", (w, owner, set) =>
            {
                string own = owner.EntityId.HasValue ? "@" + owner.EntityId.Value.Sequence.ToString(CultureInfo.InvariantCulture) : null;
                w.Sorted(set.Where(k => own != null && (k.EndsWith(own, StringComparison.Ordinal) || k.Contains(own + "#"))).Select(k => k.Replace(own, "@self")));
            });
            string ts = nameof(OfficialMonsterTraitState);
            Map<OfficialMonsterTraitState, Dictionary<string, (int Round, int RoundCount, int CombatCount)>>(ts, "_counts", "한도가 있는 특성만, 그 한도가 보는 횟수만 남긴다", (w, state, map) =>
                w.Sorted(state.Bundle.Traits.Where(t => t.HasLimit && map.ContainsKey(t.CountKey)).Select(t =>
                {
                    var c = map[t.CountKey];
                    int round = t.RoundLimit > 0 && c.Round == w.Turn ? c.RoundCount : 0;
                    int combat = t.EntityCombatLimit > 0 ? Math.Min(c.CombatCount, t.EntityCombatLimit) : 0;
                    return t.CountKey + ":" + round + ":" + combat;
                }).Where(x => !x.EndsWith(":0:0", StringComparison.Ordinal)).Distinct()));
            string ledger = nameof(OfficialMonsterTraitLedger);
            Map<OfficialMonsterTraitLedger, Dictionary<(string Key, string EffectId), int>>(ledger, "OriginalCard", "카드 번호를 순위로 바꾸고, 사라진 토큰의 기록은 뺀다", (w, _, map) =>
            {
                var tokens = w.Battle.Allies.Where(a => a.SourceCard == null && a.EntityId.HasValue).ToDictionary(a => "E" + a.EntityId, a => a.EntityId.Value);
                var rows = new List<string>();
                foreach (var p in map)
                {
                    string key = p.Key.Key;
                    if (key.StartsWith("C", StringComparison.Ordinal)) rows.Add(w.CardRank(int.Parse(key.Substring(1), CultureInfo.InvariantCulture)) + ":" + p.Key.EffectId + ":" + p.Value);
                    else if (tokens.TryGetValue(key, out var id)) rows.Add("t" + w.Battle.Allies.FindIndex(a => a.EntityId.Equals(id)) + ":" + p.Key.EffectId + ":" + p.Value);
                }
                w.Sorted(rows);
            });
            Map<OfficialMonsterTraitLedger, HashSet<(string EffectId, BattleEntityId Result)>>(ledger, "BundledResults", "지금 전투에 남은 개체의 것만 유효하다", (w, _, set) =>
            {
                foreach (var e in set.Where(x => w.Knows(x.Result)).OrderBy(x => x.EffectId, StringComparer.Ordinal).ThenBy(x => x.Result.Sequence)) { w.Raw(e.EffectId + ":"); w.Entity(e.Result); w.Raw(","); }
            });
            string enemy = nameof(RuntimeEnemy);
            Map<RuntimeEnemy, int>(enemy, "_executeAuraStartTurn", "켠 라운드인지만 규칙이 본다",
                (w, owner, start) => w.Raw(owner.ExecuteAuraTurns > 0 && start >= w.Turn ? "now" : "past"));
            string st = nameof(StatusContainer);
            Skip(st, "갱신인지 재부여인지 가리는 번호다. 걸린 상태와 수치는 따로 담는다", "_lifetimes", "_lastLifetime");
            Skip(st, record, "_dotAttribution", "_pendingDotSource", "_lastDotRecordOrder", "_measuredPoisonBonus");
            Skip("TimedAttackBuff", serial, "Key");

            // ---- 덱 ----
            string d = nameof(RuntimeDeck);
            Skip(d, serial, "_highestIssuedInstanceId", "_instanceIds", "ShuffleCount", "MinNextInstanceId");
            Skip(d, view, "DrawPile", "Hand", "DiscardPile", "ExhaustPile", "OnField", "Destroyed", "InUse");
            Skip(d, wiring, "DrawResolved", "HandOverflow", "EchoUseFinished", "DeathMarkCleared", "TemporaryCardRemoved", "KeywordCardMoved", "DrawnToHand", "ReserveRunInstanceId", "EnteredDiscard");
            Skip(d, "난수는 판 상태와 나눠 따로 비교한다", "_random");
            Map<RuntimeDeck, List<RuntimeCard>>(d, "_destroyed", "파괴한 카드는 돌아오지 않는다. 런 덱에서 사라지는 카드만 남긴다",
                (w, _, list) => w.Sorted(list.Where(c => c.IsFromRunDeck).Select(c => w.CardRank(c.InstanceId))));
            string card = nameof(RuntimeCard);
            Map<RuntimeCard, int>(card, "InstanceId", "번호를 순위로 바꾼다", (w, _, id) => w.Raw(w.CardRank(id)));
            Map<RuntimeCard, int?>(card, "EchoOriginalInstanceId", "번호를 순위로 바꾼다", (w, _, id) => w.Raw(id.HasValue ? w.CardRank(id.Value) : "-"));
            Skip(card, settled, "KeywordUseSequence");
            Skip(nameof(CardDeathMark), serial, "DeathEventSequence");

            // ---- 함정·칸·구독·큐 ----
            Skip(nameof(TrapZone), serial, "_lastInstallSeq");
            Skip(nameof(TrapZone), view, "Installed");
            Skip(nameof(InstalledTrap), serial, "InstallSeq");
            Map<InstalledTrap, int>(nameof(InstalledTrap), "InstalledRound", "기한이 있는 함정만 남은 라운드가 의미를 가진다",
                (w, trap, _) => w.Raw(trap.RoundsLeft(w.Turn)?.ToString(CultureInfo.InvariantCulture) ?? "-"));
            Skip(nameof(BattleField), serial, "_lastAllyReservationId", "_reservedSlotReleaseCauses");
            Map<BattleField, Dictionary<RuntimeMonster, ulong>>(nameof(BattleField), "_queuedAllySummons", "예약 번호를 뺀다", (w, _, map) =>
            {
                foreach (var unit in map.Keys) { w.Visit(unit); w.Raw(","); }
            });
            Skip("AllyReservationRecord", serial, "Id");
            Skip(nameof(TriggerBus), serial, "_nextOrdinal");
            Skip(nameof(TriggerBus), wiring, "_idRegistry");
            Map<TriggerBus, List<TriggerSubscription>>(nameof(TriggerBus), "_subscriptions", "이미 죽어 처리까지 끝난 개체의 구독은 다시 발동하지 않는다", (w, _, list) =>
            {
                foreach (var s in list.Where(x => x.Source == null || !(x.Source.IsDead && x.Source.DeathResolved))) { w.Visit(s); w.Raw(","); }
            });
            Skip(nameof(TriggerSubscription), "등록 순서는 목록 순서로 이미 담긴다", "Ordinal");
            Skip(nameof(TriggerSubscription), wiring, "Owner");
            Skip(nameof(QueueProcessor), record, "_executeAttempts", "Log", "TotalEnqueued", "TotalExecuted");
            Skip(nameof(BossBattleDebuff), serial, "Sequence");
            Skip(nameof(BossBattleDebuff), record, "AppliedTurn");
            Skip(nameof(PendingFloorDebuffCandidate), record, "CauseId");
            return rules;
        }

        private static readonly FieldInfo RuntimeCatalog = typeof(OfficialEnemyRuntime).GetField("_catalog", BindingFlags.Instance | BindingFlags.NonPublic);

        private static OfficialCombatCatalog CatalogOf(BattleContext battle) => (OfficialCombatCatalog)RuntimeCatalog.GetValue(battle.OfficialCombat);

        private static void WriteActors(Walk w, IDictionary actors)
        {
            var catalog = CatalogOf(w.Battle);
            foreach (var enemy in w.Battle.Enemies.Where(e => !e.IsDead))
            {
                w.Visit(enemy);
                w.Raw(":");
                object actor = actors.Contains(enemy) ? actors[enemy] : null;
                if (actor == null) { w.Raw("-,"); continue; }
                foreach (var f in actor.GetType().GetFields(InstanceFields).OrderBy(x => x.Name, StringComparer.Ordinal))
                {
                    w.Raw(f.Name + "=");
                    object value = f.GetValue(actor);
                    if (f.Name == "Step")
                    {
                        // 행동표가 끝나면 기본 공격만 이어진다. 그 뒤의 단계 번호는 커지기만 한다.
                        int last = enemy.IsBoss ? catalog.BossPatternOf(enemy.DataId).Steps.Count : Math.Max(1, catalog.Enemy(enemy.DataId).CurseActionStep);
                        w.Int(Math.Min((int)value, last + 1));
                    }
                    else w.Visit(value);
                    w.Raw(";");
                }
                w.Raw(",");
            }
        }

        private static Dictionary<string, int> EffectLimits(BattleContext battle)
        {
            var catalog = CatalogOf(battle);
            var limits = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var enemy in battle.Enemies.Concat(battle.Graveyard.OfType<RuntimeEnemy>()))
            {
                var effects = new List<OfficialAttackEffect> { catalog.Enemy(enemy.DataId).AttackEffect };
                if (enemy.IsBoss) effects.AddRange(catalog.BossPatternOf(enemy.DataId).Steps.Select(s => s.AttackEffect));
                foreach (var e in effects)
                    if (e != null && e.CombatSuccessLimit > 0) limits[e.EffectId] = e.CombatSuccessLimit;
            }
            return limits;
        }
    }
}
