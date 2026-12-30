using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>유물 1종의 적격 기회와 잔여 가치 범위 (RD-21 §14, PM-F08).</summary>
    public sealed class HRelic01Entry
    {
        public string RelicId { get; }
        public string PoolKind { get; }
        public IReadOnlyList<int> EligibleFloors { get; }
        public string LimitScope { get; }
        public int LimitCount { get; }
        public string TriggerEvent { get; }
        public string EffectKind { get; }
        /// <summary>공식 자료의 효과량 그대로다. 효과량이 없는 유물(N08)은 0이다.</summary>
        public int EffectAmount { get; }
        /// <summary>이 유물이 무엇을 기회로 세는가.</summary>
        public string OpportunityUnit { get; }
        /// <summary>발동 기회를 만드는 공식 카드. 카드가 원인이 아닌 유물은 null(해당 없음)이다.</summary>
        public IReadOnlyList<string> EligibleCardIds { get; }
        /// <summary>발동 기회를 만드는 공식 적. 적이 원인이 아닌 유물은 null(해당 없음)이다.</summary>
        public IReadOnlyList<string> EligibleEnemyIds { get; }
        public string EligibilityGround { get; }
        public int? EligibleOfficialCardCount => EligibleCardIds?.Count;
        public int? EligibleOfficialEnemyCount => EligibleEnemyIds?.Count;
        public int AcquisitionFloor { get; }
        /// <summary>획득 뒤에 남은 확정 전투 수.</summary>
        public int DefaultCombatsRemaining { get; }
        /// <summary>그중 이 유물이 발동할 수 있는 적이 나오는 전투 수. 상점 유물은 남은 상점 방문 수다.</summary>
        public int EligibleOpportunityWindows { get; }
        /// <summary>남은 구간의 효과 총량 하한·상한. 전투당 라운드 수처럼 재지 않은 값이 필요하면 null이다.</summary>
        public int? HorizonMinTotal { get; }
        public int? HorizonMaxTotal { get; }
        public string HorizonStatus { get; }

        public HRelic01Entry(
            string relicId, string poolKind, IEnumerable<int> eligibleFloors, string limitScope, int limitCount,
            string triggerEvent, string effectKind, int effectAmount, string opportunityUnit,
            IEnumerable<string> eligibleCardIds, IEnumerable<string> eligibleEnemyIds, string eligibilityGround,
            int acquisitionFloor, int defaultCombatsRemaining, int eligibleOpportunityWindows,
            int? horizonMinTotal, int? horizonMaxTotal, string horizonStatus)
        {
            RelicId = relicId;
            PoolKind = poolKind;
            EligibleFloors = OfficialSimFreeze.List(eligibleFloors);
            LimitScope = limitScope ?? string.Empty;
            LimitCount = limitCount;
            TriggerEvent = triggerEvent ?? string.Empty;
            EffectKind = effectKind ?? string.Empty;
            EffectAmount = effectAmount;
            OpportunityUnit = opportunityUnit;
            EligibleCardIds = eligibleCardIds == null ? null : OfficialSimFreeze.List(eligibleCardIds.OrderBy(x => x, StringComparer.Ordinal));
            EligibleEnemyIds = eligibleEnemyIds == null ? null : OfficialSimFreeze.List(eligibleEnemyIds.OrderBy(x => x, StringComparer.Ordinal));
            EligibilityGround = eligibilityGround;
            AcquisitionFloor = acquisitionFloor;
            DefaultCombatsRemaining = defaultCombatsRemaining;
            EligibleOpportunityWindows = eligibleOpportunityWindows;
            HorizonMinTotal = horizonMinTotal;
            HorizonMaxTotal = horizonMaxTotal;
            HorizonStatus = horizonStatus;
        }
    }

    /// <summary>철 파편(N05) 적격 카드 1장과 근거 (RD-21 §17.2: 41종).</summary>
    public sealed class HRelic01IronShardCard
    {
        public string CardId { get; }
        /// <summary>Skill · Trap · MonsterOnSummon.</summary>
        public string Source { get; }
        public string EffectId { get; }

        public HRelic01IronShardCard(string cardId, string source, string effectId)
        {
            CardId = cardId;
            Source = source;
            EffectId = effectId;
        }
    }

    public sealed class HRelic01Result
    {
        public string FormulaId => "H-RELIC-01";
        public int RelicCount => Relics.Count;
        public int ScannedCardCount { get; }
        public int ScannedEnemyCount { get; }
        /// <summary>실제 공식 전투의 시작 효과에서 읽은 원천 순서.</summary>
        public IReadOnlyList<string> Nbp4ObservedOrder { get; }
        public IReadOnlyList<string> Nbp4Violations { get; }
        public bool Nbp4OrderVerified => Nbp4ObservedOrder.Count > 0 && Nbp4Violations.Count == 0;
        /// <summary>엄폐 3번(95→99, 0→4, 4→8) 뒤 철 파편의 누적 발동 수. 0, 1, 1이어야 한다.</summary>
        public IReadOnlyList<int> DeltaZeroTriggerCounts { get; }
        public bool DeltaZeroLimitNonConsumptionVerified => DeltaZeroTriggerCounts.SequenceEqual(new[] { 0, 1, 1 });
        public IReadOnlyList<HRelic01IronShardCard> IronShardCards { get; }
        public IReadOnlyList<HRelic01Entry> Relics { get; }

        public HRelic01Result(
            int scannedCardCount, int scannedEnemyCount, IEnumerable<string> nbp4ObservedOrder, IEnumerable<string> nbp4Violations,
            IEnumerable<int> deltaZeroTriggerCounts, IEnumerable<HRelic01IronShardCard> ironShardCards, IEnumerable<HRelic01Entry> relics)
        {
            ScannedCardCount = scannedCardCount;
            ScannedEnemyCount = scannedEnemyCount;
            Nbp4ObservedOrder = OfficialSimFreeze.List(nbp4ObservedOrder);
            Nbp4Violations = OfficialSimFreeze.List(nbp4Violations);
            DeltaZeroTriggerCounts = OfficialSimFreeze.List(deltaZeroTriggerCounts);
            IronShardCards = OfficialSimFreeze.List(ironShardCards);
            Relics = OfficialSimFreeze.List(relics);
        }
    }

    /// <summary>RD-15 F-1 식의 지배 쌍 1개 (과거 참고).</summary>
    public sealed class HStat02F1DominancePair
    {
        public string ClassId { get; }
        public int Cost { get; }
        public string DominatorMonsterId { get; }
        public string DominatedMonsterId { get; }
        /// <summary>Traitless: 둘 다 특성이 없다. Contextual: 특성 가치가 식 밖이라 능력치만의 비교다.</summary>
        public string Comparison { get; }

        public HStat02F1DominancePair(string classId, int cost, string dominatorMonsterId, string dominatedMonsterId, string comparison)
        {
            ClassId = classId;
            Cost = cost;
            DominatorMonsterId = dominatorMonsterId;
            DominatedMonsterId = dominatedMonsterId;
            Comparison = comparison;
        }
    }

    public sealed class HEcon01RestOption
    {
        public string Option { get; }
        public int Floor { get; }
        /// <summary>버프는 얻은 칸에 따라 남는 전투 수가 달라 칸마다 적는다. 나머지는 null.</summary>
        public int? Position { get; }
        public bool? Enabled { get; }
        public int GoldCost { get; }
        public int HealRequested { get; }
        public int ActualHeal { get; }
        public int HpAfter { get; }
        /// <summary>얻은 버프가 살아 있는 동안 만날 전투 수의 기댓값 (H-BUFF-01). 버프가 아니면 null.</summary>
        public double? ResidualCombats { get; }
        public string Note { get; }

        public HEcon01RestOption(string option, int floor, int? position, bool? enabled, int healRequested, int actualHeal, int hpAfter, double? residualCombats, string note)
        {
            Option = option;
            Floor = floor;
            Position = position;
            Enabled = enabled;
            GoldCost = 0;
            HealRequested = healRequested;
            ActualHeal = actualHeal;
            HpAfter = hpAfter;
            ResidualCombats = residualCombats;
            Note = note;
        }
    }

    /// <summary>이벤트 선택지의 분기 결과 1개. 비용과 이득을 하나의 점수로 합치지 않는다 (RD-21 §16).</summary>
    public sealed class HEcon01EventOutcome
    {
        public string EventId { get; }
        public int Option { get; }
        /// <summary>분기·중간 선택 경로. 갈라지지 않으면 빈 값.</summary>
        public string Path { get; }
        public double Probability { get; }
        public bool OfferedOnFloor { get; }
        /// <summary>골드·HP·최대 HP·덱 수 조건을 만족하는가.</summary>
        public bool Enabled { get; }
        /// <summary>이 상태값만으로 알 수 없는 조건 (카드·유물 후보, 편성).</summary>
        public IReadOnlyList<string> UnmeasuredConditions { get; }
        public int GoldDelta { get; }
        public int HpDelta { get; }
        public int MaxHpDelta { get; }
        public int HealRequested { get; }
        public int GoldAfter { get; }
        public int HpAfter { get; }
        public int MaxHpAfter { get; }
        /// <summary>대가를 치르다 패배하는가. 패배하면 이득은 없다.</summary>
        public bool Lethal { get; }
        public int ClassCardsGained { get; }
        public int RunCardsRemoved { get; }
        public IReadOnlyList<string> CursesAdded { get; }
        public int RelicsGained { get; }
        public int NodeBuffsGained { get; }
        public string SpecialBattleEncounterId { get; }
        /// <summary>카드·유물·버프의 이후 가치. 공식 환산 규칙이 없어 재지 않는다.</summary>
        public double? ResidualValue => null;
        public string ResidualValueNote => ClassCardsGained + RelicsGained + NodeBuffsGained + CursesAdded.Count + RunCardsRemoved == 0 ? "NOT_APPLICABLE" : "UNMEASURED_NO_OFFICIAL_EXCHANGE_RATE";

        internal HEcon01EventOutcome(
            string eventId, int option, string path, double probability, bool offeredOnFloor, bool enabled, IEnumerable<string> unmeasuredConditions,
            EventLedger ledger, int goldBefore, int hpBefore, int maxHpBefore)
        {
            EventId = eventId;
            Option = option;
            Path = path;
            Probability = probability;
            OfferedOnFloor = offeredOnFloor;
            Enabled = enabled;
            UnmeasuredConditions = OfficialSimFreeze.List(unmeasuredConditions);
            GoldAfter = ledger.Gold;
            HpAfter = ledger.Hp;
            MaxHpAfter = ledger.MaxHp;
            GoldDelta = ledger.Gold - goldBefore;
            HpDelta = ledger.Hp - hpBefore;
            MaxHpDelta = ledger.MaxHp - maxHpBefore;
            HealRequested = ledger.HealRequested;
            Lethal = ledger.Lethal;
            ClassCardsGained = ledger.Cards;
            RunCardsRemoved = ledger.Removed;
            CursesAdded = OfficialSimFreeze.List(ledger.Curses);
            RelicsGained = ledger.Relics;
            NodeBuffsGained = ledger.Buffs;
            SpecialBattleEncounterId = ledger.Encounter;
        }
    }

    internal sealed class EventLedger
    {
        public int Gold, Hp, MaxHp, Deck, HealRequested, Cards, Removed, Relics, Buffs;
        public bool Lethal;
        public string Encounter;
        public readonly List<string> Curses = new List<string>();
    }

    public sealed class HEcon01EventDominance
    {
        public string EventId { get; }
        public int DominatedOption { get; }
        public int DominatingOption { get; }

        public HEcon01EventDominance(string eventId, int dominatedOption, int dominatingOption)
        {
            EventId = eventId;
            DominatedOption = dominatedOption;
            DominatingOption = dominatingOption;
        }
    }

    /// <summary>편성 1종의 실제 Core 전투 1회 (PM-F06).</summary>
    public sealed class HEncounter01LiveRun
    {
        public string EncounterId { get; }
        public string ClassId { get; }
        public string PolicyId { get; }
        public int BattleSeed { get; }
        /// <summary>오류·불법 명령 없이 돌았는가. 편성의 상호작용을 확인했다는 뜻이 아니다.</summary>
        public bool RanWithoutError { get; }
        public string Outcome { get; }
        public int Rounds { get; }
        public int DOff { get; }
        public int K { get; }
        public IReadOnlyList<OfficialEnemyKillObservation> Kills { get; }
        public bool KillsAreUniquePerEntity => Kills.Select(k => k.EnemySequence).Distinct().Count() == Kills.Count;
        /// <summary>이 전투에서 실제로 일어난 상호작용과, 공식 자료에는 있으나 이 전투에서 보지 못한 상호작용.</summary>
        public IReadOnlyList<string> ObservedInteractions { get; }
        public IReadOnlyList<string> UnobservedInteractions { get; }

        public HEncounter01LiveRun(
            string encounterId, string classId, string policyId, int battleSeed, bool ranWithoutError, string outcome, int rounds, int dOff, int k,
            IEnumerable<OfficialEnemyKillObservation> kills, IEnumerable<string> observedInteractions, IEnumerable<string> unobservedInteractions)
        {
            EncounterId = encounterId;
            ClassId = classId;
            PolicyId = policyId;
            BattleSeed = battleSeed;
            RanWithoutError = ranWithoutError;
            Outcome = outcome;
            Rounds = rounds;
            DOff = dOff;
            K = k;
            Kills = OfficialSimFreeze.List(kills);
            ObservedInteractions = OfficialSimFreeze.List(observedInteractions);
            UnobservedInteractions = OfficialSimFreeze.List(unobservedInteractions);
        }
    }

    public static partial class DlHbeEvaluator
    {
        // ---------- 자료 읽기 ----------

        /// <summary>효과 표의 정수는 정수형으로, 다른 표의 정수는 실수형으로 읽힌다. 둘 다 받는다.</summary>
        private static int IntOf(DataRow row, string key) =>
            row != null && row.TryGetRaw(key, out object v) && v != null && !(v is string) ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : 0;

        private static IEnumerable<DataRow> RowsIn(DataRow row, string key) =>
            row.TryGetRaw(key, out object v) && v is System.Collections.IEnumerable seq && !(v is string)
                ? seq.Cast<object>().OfType<IReadOnlyDictionary<string, object>>().Select(d => new DataRow(d))
                : Enumerable.Empty<DataRow>();

        /// <summary>행이 가리키는 효과 ID 전부 (effectId와 effectIds).</summary>
        private static IEnumerable<string> EffectIdsOf(DataRow row)
        {
            if (row.Has("effectId")) yield return row.Str("effectId");
            if (row.TryGetRaw("effectIds", out object v) && v is System.Collections.IEnumerable seq && !(v is string))
                foreach (object id in seq) yield return Convert.ToString(id, CultureInfo.InvariantCulture);
        }

        private static bool AnyNode(object node, Func<IReadOnlyDictionary<string, object>, bool> match)
        {
            if (node is IReadOnlyDictionary<string, object> d) return match(d) || d.Values.Any(v => AnyNode(v, match));
            return node is System.Collections.IEnumerable seq && !(node is string) && seq.Cast<object>().Any(v => AnyNode(v, match));
        }

        private static bool GrantsPoison(DataRow effect)
        {
            bool IsPoisonGrant(Func<string, string> get) =>
                (get("kind") == "ApplyStatus" || get("op") == "ApplyStatus") && (get("statusId") ?? get("status") ?? string.Empty).IndexOf("POISON", StringComparison.OrdinalIgnoreCase) >= 0;
            return IsPoisonGrant(k => effect.Has(k) ? effect.Str(k) : null)
                || (effect.TryGetRaw("branches", out object b) && AnyNode(b, d => IsPoisonGrant(k => d.TryGetValue(k, out object v) ? v as string : null)));
        }

        // ---------- H-RELIC-01 ----------

        /// <summary>
        /// 철 파편 적격 카드 (RD-21 §17.2): Shield를 주는 스킬·함정과, 소환할 때 Shield를 주는 몬스터. 턴 시작 패시브와 사망·처치·진화·융합·부활 반응은 뺀다.
        /// </summary>
        public static IReadOnlyList<HRelic01IronShardCard> FindIronShardCards(OfficialProductCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var effects = catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef).ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            var monsters = catalog.Raw.Schema.RowsOf(SchemaTableNames.AllyMonsterDef).ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            var list = new List<HRelic01IronShardCard>();
            foreach (var card in catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef).OrderBy(r => r.Str("id"), StringComparer.Ordinal))
            {
                string id = card.Str("id"), kind = card.Str("kind");
                var own = EffectIdsOf(card).Where(effects.ContainsKey);
                string hit = null;
                if (kind == "Skill") hit = own.FirstOrDefault(e => EffectMentionsKind(effects[e], "Shield"));
                else if (kind == "Monster")
                    // 희생 소환(NEC_NM13)의 소환 효과는 몬스터 행이 아니라 카드 행에 있다.
                    hit = own.Concat(EffectIdsOf(monsters[card.Str("monsterId")]).Where(effects.ContainsKey))
                        .FirstOrDefault(e => EffectMentionsKind(effects[e], "Shield")
                            && new[] { "OnSummon", "OnSummonOrSelfRevived", "SacrificeSucceeded" }.Contains(effects[e].Str("triggerEvent")));
                if (hit != null) list.Add(new HRelic01IronShardCard(id, kind == "Monster" ? "MonsterOnSummon" : catalog.Cards.Get(id).Trap != null ? "Trap" : "Skill", hit));
            }
            return list;
        }

        public static HRelic01Result EvaluateHRelic01(OfficialProductCatalog catalog, int acquisitionFloor = 1, OfficialCoreSimulator simulator = null)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            if (acquisitionFloor < 1 || acquisitionFloor > 5) throw new ArgumentOutOfRangeException(nameof(acquisitionFloor));
            var sim = simulator ?? new OfficialCoreSimulator(catalog);
            var schema = catalog.Raw.Schema;
            var effects = schema.RowsOf(SchemaTableNames.EffectDef).ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            var monsters = schema.RowsOf(SchemaTableNames.AllyMonsterDef).ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            var cards = schema.RowsOf(SchemaTableNames.CardDef).ToArray();
            var enemies = catalog.Combat.Enemies;
            var ironShard = FindIronShardCards(catalog);

            IEnumerable<DataRow> EffectsOf(DataRow c) =>
                EffectIdsOf(c).Concat(c.Has("monsterId") ? EffectIdsOf(monsters[c.Str("monsterId")]) : Enumerable.Empty<string>()).Where(effects.ContainsKey).Select(e => effects[e]);
            string[] Cards(Func<DataRow, bool> match) => cards.Where(match).Select(c => c.Str("id")).ToArray();
            string[] Mentioning(string classId, params string[] kinds) =>
                Cards(c => (c.Str("classId") == classId || c.Str("classId") == "COM") && EffectsOf(c).Any(e => kinds.Any(k => EffectMentionsKind(e, k))));
            bool IsMonster(DataRow c) => c.Str("kind") == "Monster";
            bool InClass(DataRow c, string code) => c.Str("classId") == "CLASS." + code || c.Str("classId") == "COM";
            bool IsPlayable(DataRow c) => c.Str("kind") != "Curse" || !EffectsOf(c).Any(e => e.Str("triggerEvent") == "OnDraw");

            (string unit, string[] cardIds, string[] enemyIds, string ground) Eligibility(string id)
            {
                switch (id)
                {
                    case RelicIds.StarterCrown: return ("AllyDeathOrSacrifice", Cards(c => IsMonster(c) && InClass(c, "NEC")), null, "아군 몬스터의 죽음·희생이 다음 유료 소환을 할인한다");
                    case RelicIds.StarterCore: return ("ElementTransformOrFusion", Mentioning("CLASS.ELE", "Fuse", "TransformElement"), null, "융합 또는 원소 변환을 일으키는 카드");
                    case RelicIds.StarterToken:
                        return ("EnemyHitToThirdHpOrKill", Cards(c => InClass(c, "BEA") && (IsMonster(c) || OfficialRelicEffects.IsApprovedDirectDamageTrap(c.Str("id")))), null, "직접 공격하는 몬스터와 직접 피해 함정 6종");
                    case RelicIds.StarterScripture: return ("AllyHealOrRevive", Mentioning("CLASS.HOL", "Heal", "Revive"), null, "아군 회복·부활을 일으키는 카드");
                    case RelicIds.NormalBoneCharm: return ("BattleStart", null, null, "전투 시작마다 한 번. 카드·적과 무관하다");
                    case RelicIds.NormalDrySpring: return ("PaidCardPlay", Cards(c => IsPlayable(c) && c.Int("cost") > 0), null, "비용이 1 이상인 쓸 수 있는 카드");
                    case RelicIds.NormalOldMap: return ("CardPlay", Cards(IsPlayable), null, "쓸 수 있는 모든 카드");
                    case RelicIds.NormalThornRing: return ("AllyDirectAttack", Cards(IsMonster), null, "직접 공격하는 아군 몬스터");
                    case RelicIds.NormalIronShard: return ("CardShieldGrant", ironShard.Select(c => c.CardId).ToArray(), null, "RD-21 §17.2: Shield 스킬·함정과 소환 시 Shield 몬스터");
                    case RelicIds.NormalPoisonVial: return ("AllyPoisonGrant", Cards(c => c.Str("kind") != "Curse" && EffectsOf(c).Any(GrantsPoison)), null, "Poison을 거는 카드");
                    case RelicIds.NormalAshPouch: return ("AllyDamageDeath", Cards(IsMonster), null, "피해로 죽을 수 있는 아군 몬스터 (희생 제외)");
                    case RelicIds.NormalShopSeal: return ("ShopRefresh", null, null, "상점 새로고침. 전투와 무관하다");
                    case RelicIds.BossGraveKey: return ("IncomingEnemyFormulaHit", null, enemies.Where(e => e.Atk > 0).Select(e => e.Id).ToArray(), "공식 피해로 때리는 적");
                    case RelicIds.BossAntidoteMoss: return ("AllyPoisonTick", null, enemies.Where(PoisonsAllies).Select(e => e.Id).ToArray(), "Poison을 거는 적");
                    case RelicIds.BossSealPouch: return ("BattleCreatedCur001", null, enemies.Where(CreatesCur001).Select(e => e.Id).ToArray(), "전투 중 CUR_001을 만드는 적");
                    case RelicIds.BossCrownShard: return ("EnemyAreaDamage", null, enemies.Where(HasAreaDamage).Select(e => e.Id).ToArray(), "광역 피해를 주는 적");
                    default: throw new InvalidOperationException("적격 기준이 없는 유물입니다: " + id);
                }
            }

            IEnumerable<OfficialBossStep> StepsOf(OfficialEnemyDef e) => catalog.Combat.BossPatterns.Where(p => p.BossId == e.Id).SelectMany(p => p.Steps);
            bool PoisonsAllies(OfficialEnemyDef e) => e.AttackEffect?.Status == StatusType.Poison || StepsOf(e).Any(s => s.AttackEffect?.Status == StatusType.Poison);
            bool CreatesCur001(OfficialEnemyDef e) => e.Curse?.CardId == "CUR_001" || StepsOf(e).Any(s => s.Curse?.CardId == "CUR_001");
            bool HasAreaDamage(OfficialEnemyDef e) => StepsOf(e).Any(s => s.AreaDamage > 0) || catalog.Combat.BossPatterns.Any(p => p.BossId == e.Id && p.Phase2AreaDamage > 0);

            var combatSlots = catalog.MapSlots.Where(s => s.Kind == "Battle" || s.Kind == "Elite" || s.Kind == "Boss").ToArray();
            HashSet<string> EnemiesIn(string encounterId)
            {
                var enc = catalog.Combat.Encounter(encounterId);
                var ids = new HashSet<string>(enc.EnemyIds.Concat(enc.QueueEnemyIds), StringComparer.Ordinal);
                foreach (var e in ids.Select(catalog.Combat.Enemy).ToArray())
                {
                    if (!string.IsNullOrEmpty(e.SummonEnemyId)) ids.Add(e.SummonEnemyId);
                    foreach (var s in StepsOf(e)) if (!string.IsNullOrEmpty(s.SpawnEnemyId)) ids.Add(s.SpawnEnemyId);
                }
                return ids;
            }

            var entries = new List<HRelic01Entry>();
            foreach (var r in schema.RowsOf(SchemaTableNames.RelicDef).OrderBy(x => x.Str("id"), StringComparer.Ordinal))
            {
                string id = r.Str("id"), kind = r.Str("kind"), scope = r.Str("limitScope");
                int limit = r.Int("limitCount");
                effects.TryGetValue(r.Str("effectId"), out var effect);
                int amount = IntOf(effect, "amount");
                var (unit, cardIds, enemyIds, ground) = Eligibility(id);

                // 시작 유물은 첫 전투부터, 보스 유물은 그 층 보스 뒤부터, 일반 유물은 획득 층의 첫 전투부터다.
                int fromFloor = kind == "Starter" ? 1 : kind == "Boss" ? acquisitionFloor + 1 : acquisitionFloor;
                var combats = combatSlots.Where(s => s.Floor >= fromFloor).ToArray();
                int windows = enemyIds == null ? combats.Length : combats.Count(s => EnemiesIn(s.EncounterId).Overlaps(enemyIds));
                int? min = 0, max;
                string status;
                if (scope == "Visit")
                {
                    windows = catalog.MapSlots.Count(s => s.Kind == "Shop" && s.Floor >= fromFloor);
                    max = windows * limit;
                    status = "COUNTED_IN_FREE_REFRESHES_PER_SHOP_VISIT";
                }
                else if (scope == "Combat")
                {
                    max = windows * limit * amount;
                    if (id == RelicIds.NormalBoneCharm) min = max;
                    status = id == RelicIds.NormalBoneCharm ? "GUARANTEED_EVERY_COMBAT" : "LOWER_BOUND_ZERO_TRIGGER_RATE_UNMEASURED";
                }
                else
                {
                    max = null;
                    status = "UPPER_BOUND_UNMEASURED_ROUNDS_PER_COMBAT";
                }

                entries.Add(new HRelic01Entry(
                    id, kind, ReadIntList(r, "eligibleFloors"), scope, limit, effect?.Str("triggerEvent"), effect?.Str("kind"), amount,
                    unit, cardIds, enemyIds, ground, acquisitionFloor, combats.Length, windows, min, max, status));
            }

            var order = ObserveBattleStartSources(sim);
            return new HRelic01Result(cards.Length, enemies.Count, order.Select(k => k.ToString()), FindNbp4Violations(order), ObserveDeltaZeroTriggers(sim), ironShard, entries);
        }

        // ---------- H-STAT-02: RD-15 F-1 참고 ----------

        /// <summary>
        /// RD-15 F-1 정적 지배: 같은 클래스·비용에서 세 기준 적의 B·N·L 9개가 모두 같거나 크고 하나는 크다. 반올림 전 정확값(교차 곱)으로 비교한다.
        /// </summary>
        public static IReadOnlyList<HStat02F1DominancePair> FindF1FormulaDominance(OfficialProductCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var monsters = catalog.Raw.Schema.RowsOf(SchemaTableNames.AllyMonsterDef).ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            var top = new HashSet<string>(catalog.TopCardIds, StringComparer.Ordinal);
            string TypeOf(DataRow card, DataRow m) => top.Contains(card.Str("id")) ? "Top" : m.Str("kind") == "Fusion" ? "Fusion"
                : m.Has("taunt") || EffectIdsOf(m).Concat(EffectIdsOf(card)).Any() ? "Trait" : "Traitless";
            var rows = catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef).Where(c => c.Str("kind") == "Monster")
                .Select(c => (Card: c, Monster: monsters[c.Str("monsterId")])).Select(x => (x.Card, x.Monster, Type: TypeOf(x.Card, x.Monster)))
                .OrderBy(x => x.Monster.Str("id"), StringComparer.Ordinal).ToArray();
            var pairs = new List<HStat02F1DominancePair>();
            foreach (var x in rows)
                foreach (var y in rows)
                    if (x.Card.Str("classId") == y.Card.Str("classId") && x.Card.Int("cost") == y.Card.Int("cost") && x.Type == y.Type && F1Dominates(x.Monster, y.Monster))
                        pairs.Add(new HStat02F1DominancePair(x.Card.Str("classId"), x.Card.Int("cost"), x.Monster.Str("id"), y.Monster.Str("id"), x.Type == "Traitless" ? "Traitless" : "Contextual"));
            return pairs;
        }

        private static bool F1Dominates(DataRow x, DataRow y)
        {
            bool strict = false;
            foreach (var (a, d) in new[] { (5, 1), (7, 3), (14, 3) })
            {
                var (bx, dx, nx, lx) = F1Of(x, a, d);
                var (by, dy, ny, ly) = F1Of(y, a, d);
                int b = (bx * dy).CompareTo(by * dx);
                if (b < 0 || nx < ny || lx < ly) return false;
                strict |= b > 0 || nx > ny || lx > ly;
            }
            return strict;
        }

        /// <summary>B/1.25를 분수(분자, 분모)로, N과 L을 정수로 돌려준다.</summary>
        internal static (long numerator, long denominator, int n, int l) F1Of(DataRow m, int enemyAtk, int enemyDef)
        {
            int hp = m.Int("hp");
            int taken = Math.Max(1, enemyAtk - m.Int("def")), dealt = Math.Max(1, m.Int("atk") - enemyDef);
            int n = CeilDiv(hp, taken);
            return ((long)enemyAtk * hp + 2L * dealt * taken, taken, n, n * dealt);
        }

        // ---------- H-ENCOUNTER-01: 실제 Core ----------

        /// <summary>공식 편성 25종을 각각 실제 Core 전투로 한 번 돌린다. 밸런스 표본이 아니라 측정 경로 확인이다.</summary>
        public static IReadOnlyList<HEncounter01LiveRun> RunAllEncountersInCore(OfficialCoreSimulator simulator, string classId = "NEC", int battleSeed = ScenarioSeed)
        {
            if (simulator == null) throw new ArgumentNullException(nameof(simulator));
            var statics = EvaluateHEncounter01(simulator.Catalog).Encounters;
            var list = new List<HEncounter01LiveRun>(statics.Count);
            foreach (var enc in statics)
            {
                var policy = OfficialStrategyPolicies.CreateTempo(simulator.Catalog);
                var request = ScenarioRequest(classId, enc.EncounterId, 10);
                request.BattleSeed = battleSeed;
                var res = simulator.RunBattleWithTelemetry(request, policy, out var tel);
                var snap = ExtractCombatHorizonSnapshot(10, res, tel?.Battles.FirstOrDefault(), isFrozenCandidate: false);
                var events = res.Battles.Count > 0 ? res.Battles[0].EventLog.Events.ToArray() : Array.Empty<OfficialBattleEventEntry>();
                var flags = enc.InteractionFlags.ToLookup(f => InteractionObserved(f, events, tel?.Battles.FirstOrDefault()));
                list.Add(new HEncounter01LiveRun(
                    enc.EncounterId, classId, policy.PolicyId, battleSeed, RanWithoutError(res, tel), res.Outcome.ToString(), snap.ActualTerminalRound,
                    snap.Performance.DOff, snap.Performance.K,
                    tel == null ? null : tel.Battles.SelectMany(b => b.EnemyKills).Where(k => k.Round <= 10), flags[true], flags[false]));
            }
            return list;
        }

        private static bool InteractionObserved(string flag, OfficialBattleEventEntry[] events, OfficialBattleTelemetry telemetry)
        {
            string[] parts = flag.Split(new[] { ':' }, 2);
            string arg = parts.Length > 1 ? parts[1] : string.Empty;
            bool Any(BattleEventKind kind, Func<OfficialBattleEventEntry, bool> match) => events.Any(e => e.Kind == kind && match(e));
            bool Has(string detail) => detail != null && detail.IndexOf(arg, StringComparison.Ordinal) >= 0;
            switch (parts[0])
            {
                case "StatusOnHit": return telemetry != null && telemetry.EnemyAppliedStatuses.Any(st => st.ToString() == arg);
                case "FloorDebuff": return Any(BattleEventKind.FloorDebuffPending, e => Has(e.DetailCode));
                case "CurseCreate": return Any(BattleEventKind.CardCreated, e => Has(e.DetailCode));
                case "Summon":
                case "BossSummon": return Any(BattleEventKind.EnemySummonResolved, e => e.AfterValue > 0 && Has(e.DetailCode));
                case "TwoPhase": return Any(BattleEventKind.BossPhaseChanged, e => true);
                // 도발과 처형은 이 사건 기록에 따로 남지 않는다. 확인하지 못한 쪽에 둔다.
                default: return false;
            }
        }

        // ---------- H-ECON-01: 휴식·이벤트 ----------

        /// <summary>휴식의 세 선택지: 회복 floor(0.30×MaxHP), 노드 버프, 층 디버프 정화 (RD-11 §5).</summary>
        public static IReadOnlyList<HEcon01RestOption> EvaluateRestOptions(OfficialProductCatalog catalog, int floor, int hp, int maxHp)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            int request = OfficialRestFlow.CalculateHealRequest(maxHp);
            int actual = ComputeActualHeal(hp, maxHp, request).actualHeal;
            var list = new List<HEcon01RestOption>
            {
                new HEcon01RestOption("Heal", floor, null, request > 0 && hp < maxHp, request, actual, hp + actual, null, "floor(0.30 x MaxHP), capped by missing HP")
            };
            foreach (var node in EvaluateHBuff01(catalog).NodeExposures.Where(n => n.Floor == floor && (n.NodeKind == "Rest" || n.NodeKind == "RestOrEvent")).OrderBy(n => n.Position))
                list.Add(new HEcon01RestOption("NodeBuff", floor, node.Position, true, 0, 0, hp, node.ExpectedCombats, "1 of 3 node buffs; residual = expected combats while active"));
            list.Add(new HEcon01RestOption("PurifyFloorDebuff", floor, null, null, 0, 0, hp, null, "Only floor debuffs; run-deck curses cannot be purified at rest. Availability depends on the run."));
            return list;
        }

        /// <summary>공식 이벤트 8종의 모든 선택지·분기를 자료 순서(조건 → 대가 → 효과)대로 적용한 결과 (RD-21 §18).</summary>
        public static IReadOnlyList<HEcon01EventOutcome> EvaluateEventOutcomes(OfficialProductCatalog catalog, int floor, int gold, int hp, int maxHp, int deckSize)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            if (floor < 1 || floor > 5) throw new ArgumentOutOfRangeException(nameof(floor));
            var list = new List<HEcon01EventOutcome>();
            foreach (var ev in catalog.Raw.Schema.RowsOf(SchemaTableNames.EventDef).OrderBy(r => r.Str("id"), StringComparer.Ordinal))
            {
                bool offered = ReadIntList(ev, "eligibleFloors").Contains(floor);
                foreach (var choice in RowsIn(ev, "choices").OrderBy(c => IntOf(c, "option")))
                {
                    bool enabled = true;
                    var unmeasured = new List<string>();
                    foreach (var cond in RowsIn(choice, "conditions"))
                    {
                        int need = IntOf(cond, "value");
                        switch (cond.Str("op"))
                        {
                            case "CurrentHpAtLeast": enabled &= hp >= need; break;
                            case "MaxHpAtLeast": enabled &= maxHp >= need; break;
                            case "GoldAtLeast": enabled &= gold >= need; break;
                            case "RunDeckAtLeast": enabled &= deckSize >= need; break;
                            default: unmeasured.Add(cond.Str("op")); break;
                        }
                    }
                    var costs = RowsIn(choice, "costs").ToList();
                    foreach (var (probability, path, ops) in ExpandEffects(RowsIn(choice, "effects")))
                    {
                        var ledger = new EventLedger { Gold = gold, Hp = hp, MaxHp = maxHp, Deck = deckSize };
                        foreach (var op in costs.Concat(ops))
                        {
                            if (ledger.Lethal) break;
                            ApplyEventOp(ledger, op, floor);
                        }
                        list.Add(new HEcon01EventOutcome(ev.Str("id"), IntOf(choice, "option"), path, probability, offered, enabled, unmeasured, ledger, gold, hp, maxHp));
                    }
                }
            }
            return list;
        }

        /// <summary>확률 분기와 중간 선택을 펼친다. 중간 선택은 플레이어가 고르므로 확률을 나누지 않는다.</summary>
        private static List<(double Probability, string Path, List<DataRow> Ops)> ExpandEffects(IEnumerable<DataRow> effects)
        {
            var paths = new List<(double Probability, string Path, List<DataRow> Ops)> { (1.0, string.Empty, new List<DataRow>()) };
            foreach (var effect in effects)
            {
                var tails = new List<(double, string, List<DataRow>)>();
                if (effect.Str("op") == "Branch")
                {
                    var outcomes = RowsIn(effect, "outcomes").ToArray();
                    double total = outcomes.Sum(o => IntOf(o, "weight"));
                    for (int i = 0; i < outcomes.Length; i++)
                        foreach (var (p, path, ops) in ExpandEffects(RowsIn(outcomes[i], "effects")))
                            tails.Add((p * IntOf(outcomes[i], "weight") / total, "/branch" + (i + 1).ToString(CultureInfo.InvariantCulture) + path, ops));
                }
                else if (effect.Str("op") == "ChooseOne")
                {
                    effect.TryGetRaw("options", out object raw);
                    int i = 0;
                    foreach (object option in (System.Collections.IEnumerable)raw)
                    {
                        i++;
                        var steps = ((System.Collections.IEnumerable)option).Cast<IReadOnlyDictionary<string, object>>().Select(d => new DataRow(d));
                        foreach (var (p, path, ops) in ExpandEffects(steps)) tails.Add((p, "/choice" + i.ToString(CultureInfo.InvariantCulture) + path, ops));
                    }
                }
                else
                {
                    var ops = new List<DataRow> { effect };
                    if (effect.Str("op") == "SpecialBattle") ops.AddRange(RowsIn(effect, "victoryEffects"));
                    tails.Add((1.0, string.Empty, ops));
                }
                paths = paths.SelectMany(h => tails.Select(t => (h.Probability * t.Item1, h.Path + t.Item2, h.Ops.Concat(t.Item3).ToList()))).ToList();
            }
            return paths;
        }

        private static void ApplyEventOp(EventLedger s, DataRow op, int floor)
        {
            int value = IntOf(op, "value");
            int count = Math.Max(1, IntOf(op, "count"));
            switch (op.Str("op"))
            {
                case "CurrentHpLoss":
                    s.Hp = Math.Max(0, s.Hp - value);
                    s.Lethal = s.Hp == 0;
                    break;
                case "MaxHpDelta":
                    s.MaxHp += value;
                    s.Hp = Math.Min(s.Hp, s.MaxHp);
                    break;
                case "GoldPay": s.Gold -= value; break;
                case "GainGold": s.Gold += op.Has("valueByFloor") ? ReadIntList(op, "valueByFloor")[floor - 1] : value; break;
                case "HealRequest":
                    s.HealRequested += value;
                    s.Hp += ComputeActualHeal(s.Hp, s.MaxHp, value).actualHeal;
                    break;
                case "RemoveRunCard":
                    s.Removed += count;
                    s.Deck -= count;
                    s.Lethal = s.Deck <= 0; // 덱이 비면 즉시 패배다
                    break;
                // 3택1은 후보가 셋이어도 얻는 카드는 1장이다.
                case "ClassCardChoice": s.Cards++; break;
                case "RandomClassCard": s.Cards += count; break;
                case "AddCurse": s.Curses.Add(op.Str("cardId")); break;
                case "GainRelic": s.Relics++; break;
                case "GainNodeBuff": s.Buffs++; break;
                case "SpecialBattle": s.Encounter = op.Str("encounterId").Replace("{floor}", floor.ToString(CultureInfo.InvariantCulture)); break;
                default: throw new InvalidOperationException("모르는 이벤트 효과입니다: " + op.Str("op"));
            }
        }

        /// <summary>
        /// 같은 이벤트에서 현재 층에 실제 제공되고 선택 가능한 선택지들 가운데, 모든 결과가 다른 선택지의 모든 결과보다 낫지 않은 선택지를 찾는다 (EXEC-04 PM-F08-R).
        /// 현재 층에 제공되지 않는 선택지(OfferedOnFloor=false)는 지배 비교에서 제외한다.
        /// 카드 제거는 이득인지 손해인지 덱에 달려 있어 같을 때만 비교하며, 특수 전투가 걸린 결과는 전투 손실을 재지 않았으므로 비교하지 않는다.
        /// </summary>
        public static IReadOnlyList<HEcon01EventDominance> FindDominatedEventOptions(IEnumerable<HEcon01EventOutcome> outcomes)
        {
            int[] Vector(HEcon01EventOutcome o) => new[] { o.Lethal ? 0 : 1, o.GoldAfter, o.HpAfter, o.MaxHpAfter, o.ClassCardsGained, o.RelicsGained, o.NodeBuffsGained, -o.CursesAdded.Count };
            var list = new List<HEcon01EventDominance>();
            foreach (var ev in (outcomes ?? throw new ArgumentNullException(nameof(outcomes))).Where(o => o.OfferedOnFloor && o.Enabled).GroupBy(o => o.EventId).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var options = ev.GroupBy(o => o.Option).OrderBy(g => g.Key).ToArray();
                foreach (var low in options)
                    foreach (var high in options)
                    {
                        if (low.Key == high.Key || low.Concat(high).Any(o => o.SpecialBattleEncounterId != null)) continue;
                        if (low.Concat(high).Select(o => o.RunCardsRemoved).Distinct().Count() != 1) continue;
                        var pairs = low.SelectMany(l => high.Select(h => (L: Vector(l), H: Vector(h)))).ToArray();
                        if (pairs.All(p => p.H.Zip(p.L, (h, l) => h >= l).All(x => x)) && pairs.Any(p => p.H.Zip(p.L, (h, l) => h > l).Any(x => x)))
                            list.Add(new HEcon01EventDominance(ev.Key, low.Key, high.Key));
                    }
            }
            return list;
        }
    }
}
