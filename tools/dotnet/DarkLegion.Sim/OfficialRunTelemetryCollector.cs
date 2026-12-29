using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>전투 1건에서 비침습적으로 수집된 권위 관측 데이터 (PM-F01, PM-F02, PM-F04, PM-F06).</summary>
    public sealed class OfficialBattleTelemetry
    {
        public int BattleIndex { get; }
        public int Floor { get; }
        public string EncounterId { get; }
        public Tcr1BattleInput Tcr1Input { get; }
        /// <summary>전투 종료 시점 생존 아군 잔존 HP + Shield 합계 (DL-HBE H-COMBAT-01 공식 S_def).</summary>
        public int FinalAliveAlliesSDef { get; }
        /// <summary>전투 종료 시점 생존 아군 수 (DL-HBE H-COMBAT-01 공식 Alive).</summary>
        public int FinalAliveAlliesCount { get; }
        /// <summary>적에게 가한 실제 유효 피해 합계 (초과피해 제외 HP손실 + 적 Shield 파괴, DL-HBE 공식 D_off).</summary>
        public int ActualEnemyEffectiveDamage { get; }
        /// <summary>실제 적 처치 수 (DL-HBE 공식 K).</summary>
        public int ActualEnemyKills { get; }
        /// <summary>전투 중 피크 아군 슬롯 점유 (DL-HBE 참고 SR).</summary>
        public int PeakAllySlotsOccupied { get; }
        /// <summary>희생 손실 횟수 (DL-HBE 참고 L_rm).</summary>
        public int SacrificeCount { get; }
        /// <summary>전투 중 유물 실제 발동 횟수 (PM-F04: 보유와 발동 분리).</summary>
        public IReadOnlyDictionary<string, int> RelicTriggerCounts { get; }
        /// <summary>전투 중 설치→발동 소요 라운드 목록 (PM-F04 함정 세부 지표).</summary>
        public IReadOnlyList<int> TrapRoundsToFire { get; }
        /// <summary>함정 최대 설치 한도(3) 도달 라운드 수 (PM-F04 함정 세부 지표).</summary>
        public int TrapCapReachedRounds { get; }
        /// <summary>BEA 어린 늑대 진화 달성 횟수 (PM-F04: 일반 진화와 분리).</summary>
        public int YoungWolfEvolutionCount { get; }
        /// <summary>ELE 융합 재료 R2 생존 관측 수 / 총 재료 관측 수 (PM-F04).</summary>
        public int EleFusionMaterialR2SurvivedCount { get; }
        public int EleFusionMaterialObservedCount { get; }

        public OfficialBattleTelemetry(
            int battleIndex,
            int floor,
            string encounterId,
            Tcr1BattleInput tcr1Input,
            int finalAliveAlliesSDef,
            int finalAliveAlliesCount,
            int actualEnemyEffectiveDamage,
            int actualEnemyKills,
            int peakAllySlotsOccupied,
            int sacrificeCount,
            IReadOnlyDictionary<string, int> relicTriggerCounts,
            IEnumerable<int> trapRoundsToFire,
            int trapCapReachedRounds,
            int youngWolfEvolutionCount,
            int eleFusionMaterialR2SurvivedCount,
            int eleFusionMaterialObservedCount)
        {
            BattleIndex = battleIndex;
            Floor = floor;
            EncounterId = encounterId ?? string.Empty;
            Tcr1Input = tcr1Input;
            FinalAliveAlliesSDef = finalAliveAlliesSDef;
            FinalAliveAlliesCount = finalAliveAlliesCount;
            ActualEnemyEffectiveDamage = actualEnemyEffectiveDamage;
            ActualEnemyKills = actualEnemyKills;
            PeakAllySlotsOccupied = peakAllySlotsOccupied;
            SacrificeCount = sacrificeCount;
            RelicTriggerCounts = relicTriggerCounts ?? new Dictionary<string, int>(StringComparer.Ordinal);
            TrapRoundsToFire = OfficialSimFreeze.List(trapRoundsToFire);
            TrapCapReachedRounds = trapCapReachedRounds;
            YoungWolfEvolutionCount = youngWolfEvolutionCount;
            EleFusionMaterialR2SurvivedCount = eleFusionMaterialR2SurvivedCount;
            EleFusionMaterialObservedCount = eleFusionMaterialObservedCount;
        }
    }

    /// <summary>런 전체에서 수집된 비침습적 측정 텔레메트리 (PM-F01, PM-F02, PM-F04, PM-F06).</summary>
    public sealed class OfficialRunTelemetry
    {
        public IReadOnlyList<OfficialBattleTelemetry> Battles { get; }
        public Tcr1RunStrategyContext RunStrategyContext { get; }
        public IReadOnlyList<OfficialCardOfferObservation> CardOffers { get; }
        public IReadOnlyDictionary<string, int> EventSelectionsById { get; }
        public IReadOnlyDictionary<string, int> EventDeathsById { get; }
        public int P3ZeroCombatBuffCount { get; }
        public int P3TotalBuffCount { get; }

        public OfficialRunTelemetry(
            IEnumerable<OfficialBattleTelemetry> battles,
            Tcr1RunStrategyContext runStrategyContext,
            IEnumerable<OfficialCardOfferObservation> cardOffers,
            IReadOnlyDictionary<string, int> eventSelectionsById = null,
            IReadOnlyDictionary<string, int> eventDeathsById = null,
            int p3ZeroCombatBuffCount = 0,
            int p3TotalBuffCount = 0)
        {
            Battles = OfficialSimFreeze.List(battles);
            RunStrategyContext = runStrategyContext;
            CardOffers = OfficialSimFreeze.List(cardOffers);
            EventSelectionsById = eventSelectionsById ?? new Dictionary<string, int>(StringComparer.Ordinal);
            EventDeathsById = eventDeathsById ?? new Dictionary<string, int>(StringComparer.Ordinal);
            P3ZeroCombatBuffCount = p3ZeroCombatBuffCount;
            P3TotalBuffCount = p3TotalBuffCount;
        }
    }

    /// <summary>
    /// 단일 전투에 부착되어 Core 상태·RNG·규칙을 전혀 변경하지 않고 실제 피해·반사실 v0..v3·회복·유물 발동을 기록하는 관측자 (PM-F01, PM-F04, PM-F06).
    /// </summary>
    public sealed class OfficialBattleMeasurementCollector : IBattleMeasurementObserver
    {
        private readonly OfficialProductCatalog _catalog;
        private readonly HashSet<string> _trapCardIds;
        private readonly HashSet<string> _directDamageSkillIds;
        private readonly int _battleIndex;
        private readonly int _floor;
        private readonly string _encounterId;
        private readonly IReadOnlyList<string> _startDeckCardIds;

        private readonly List<Tcr1DamageRecord> _damageRecords = new List<Tcr1DamageRecord>();
        private readonly List<Tcr1EnemyAttackRecord> _enemyAttackRecords = new List<Tcr1EnemyAttackRecord>();
        private readonly List<Tcr1HealRecord> _healRecords = new List<Tcr1HealRecord>();
        private readonly Dictionary<string, int> _relicTriggers = new Dictionary<string, int>(StringComparer.Ordinal);

        // 독립 검산용 원시 적 HP/Shield 누적 합계 (DamageRecords 합산과 별도 경로)
        private int _independentEnemyHpLostTotal;
        private int _independentEnemyShieldBrokenTotal;
        private int _cancelledAttacks;
        private int _cancelledExpectedDamage;
        private int _vulnerableAmplification;
        private bool _hasMissingSource;

        public OfficialBattleMeasurementCollector(
            OfficialProductCatalog catalog,
            int battleIndex,
            int floor,
            string encounterId,
            IEnumerable<string> startDeckCardIds)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _battleIndex = battleIndex;
            _floor = floor;
            _encounterId = encounterId ?? string.Empty;
            _startDeckCardIds = OfficialSimFreeze.List(startDeckCardIds);
            _trapCardIds = new HashSet<string>(
                catalog.OfficialCardIds.Where(id => catalog.Cards.Get(id)?.Trap != null),
                StringComparer.Ordinal);
            _directDamageSkillIds = BuildDirectDamageSkillIds(catalog);
        }

        public static HashSet<string> BuildDirectDamageSkillIds(OfficialProductCatalog catalog)
        {
            var effs = catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef)
                .ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef))
            {
                if (row.Str("kind") != "Skill") continue;
                string id = row.Str("id");
                if (catalog.Cards.Get(id)?.Trap != null) continue;
                string eid = row.Str("effectId");
                if (!string.IsNullOrEmpty(eid) && effs.TryGetValue(eid, out var ef)
                    && string.Equals(ef.Str("kind"), "Damage", StringComparison.Ordinal))
                {
                    set.Add(id);
                }
            }
            return set;
        }

        public void OnDamageApplied(in BattleDamageMeasurement m)
        {
            int preHpClamped = m.PreHp > 0 ? m.PreHp : 0;
            int postHpClamped = m.PostHp > 0 ? m.PostHp : 0;
            int actualHpLost = preHpClamped - postHpClamped;
            int actualShieldBroken = Math.Max(0, m.PreShield - m.PostShield);

            // 1. 적이 받은 피해 -> D(c) 및 독립 적 피해 합계 기록
            if (m.TargetIsEnemy)
            {
                _independentEnemyHpLostTotal += actualHpLost;
                _independentEnemyShieldBrokenTotal += actualShieldBroken;

                if (actualHpLost > 0 || actualShieldBroken > 0)
                {
                    Tcr1Category cat = ResolveCategory(m);
                    string sourceId = !string.IsNullOrEmpty(m.AttributionCardId)
                        ? m.AttributionCardId
                        : m.EventSource.ToString();
                    if (string.IsNullOrWhiteSpace(sourceId))
                        _hasMissingSource = true;

                    _damageRecords.Add(new Tcr1DamageRecord(
                        cat,
                        actualHpLost,
                        actualShieldBroken,
                        sourceId,
                        isFifoStatusTick: m.IsStatusTick,
                        statusKind: m.DotType.HasValue ? m.DotType.Value.ToString() : string.Empty));
                }

                // Vulnerable 증폭 참고값 (합계·순위에 미가산, §6.4.5)
                if (m.TargetVulnerable && !m.IsReflect && !m.IsStatusTick && !m.IsExecution)
                {
                    int withoutVuln = DamageCalculator.AttackDamage(new DamageRequest
                    {
                        BaseDamage = m.BaseDamage,
                        Multiplier = m.Multiplier,
                        IsCritical = m.IsCritical,
                        AttackerWeak = m.AttackerWeak,
                        TargetDef = m.TargetBaseDef + m.TargetExtraDef,
                        TargetVulnerable = false,
                        IgnoreDefense = m.IgnoreDefense,
                        PenetrationRate = m.PenetrationRate,
                        FlatReduction = m.FlatReduction
                    });
                    int amp = m.CalculatedDamage - withoutVuln;
                    if (amp > 0) _vulnerableAmplification += amp;
                }
                return;
            }

            // 2. 플레이어 또는 아군 몬스터가 받은 적 공격 -> 공식 4단계 절단 우선 v0..v3 반사실 계산 및 P(c) 기록
            if (m.TargetIsPlayer || m.TargetIsAllyMonster)
            {
                if (m.IsExecution)
                {
                    _enemyAttackRecords.Add(new Tcr1EnemyAttackRecord(
                        v0: 0, v1: 0, v2: 0, v3: 0,
                        preHp: m.PreHp,
                        postHp: m.PostHp,
                        preShield: m.PreShield,
                        postShield: m.PostShield,
                        isExecution: true,
                        targetIsAllyMonster: m.TargetIsAllyMonster,
                        cancelledBeforeExecution: false,
                        bodyCategory: Tcr1Category.Summon));
                    return;
                }

                // 적 공격/적 스킬/적 광역/반격/지속피해 중 실제 실행된 일반 피해 공식 경로
                bool isFormulaHit = !m.IsStatusTick && !m.IsReflect;
                int v0, v1, v2, v3;
                if (isFormulaHit)
                {
                    // 공식 §6.4.5: Weak, 추가 DEF, 고정 감소 3요소만 단계별 적용 (기본피해·원래DEF·Vulnerable·내림·최소1 동일)
                    v0 = DamageCalculator.AttackDamage(new DamageRequest
                    {
                        BaseDamage = m.BaseDamage,
                        Multiplier = m.Multiplier,
                        IsCritical = m.IsCritical,
                        AttackerWeak = false,
                        TargetDef = m.TargetBaseDef,
                        TargetVulnerable = m.TargetVulnerable,
                        IgnoreDefense = m.IgnoreDefense,
                        PenetrationRate = m.PenetrationRate,
                        FlatReduction = 0
                    });
                    v1 = DamageCalculator.AttackDamage(new DamageRequest
                    {
                        BaseDamage = m.BaseDamage,
                        Multiplier = m.Multiplier,
                        IsCritical = m.IsCritical,
                        AttackerWeak = m.AttackerWeak,
                        TargetDef = m.TargetBaseDef,
                        TargetVulnerable = m.TargetVulnerable,
                        IgnoreDefense = m.IgnoreDefense,
                        PenetrationRate = m.PenetrationRate,
                        FlatReduction = 0
                    });
                    v2 = DamageCalculator.AttackDamage(new DamageRequest
                    {
                        BaseDamage = m.BaseDamage,
                        Multiplier = m.Multiplier,
                        IsCritical = m.IsCritical,
                        AttackerWeak = m.AttackerWeak,
                        TargetDef = m.TargetBaseDef + m.TargetExtraDef,
                        TargetVulnerable = m.TargetVulnerable,
                        IgnoreDefense = m.IgnoreDefense,
                        PenetrationRate = m.PenetrationRate,
                        FlatReduction = 0
                    });
                    v3 = m.CalculatedDamage;
                }
                else
                {
                    // 상태 틱·반사 고정 피해: Weak/DEF/고정감소 미적용 -> v0=v1=v2=v3=실제 적용량
                    v0 = v1 = v2 = v3 = m.CalculatedDamage;
                }

                // 플레이어 저주 자해(CUR_001/004)처럼 적이 아닌 원천은 적 공격 P(c)에서 제외
                if (m.SourceTeam == TeamType.Enemy || m.IsEnemyAttack || m.IsStatusTick)
                {
                    _enemyAttackRecords.Add(new Tcr1EnemyAttackRecord(
                        v0: v0,
                        v1: v1,
                        v2: v2,
                        v3: v3,
                        preHp: m.PreHp,
                        postHp: m.PostHp,
                        preShield: m.PreShield,
                        postShield: m.PostShield,
                        isExecution: false,
                        targetIsAllyMonster: m.TargetIsAllyMonster,
                        cancelledBeforeExecution: false,
                        weakCategory: Tcr1Category.Magic,
                        defCategory: Tcr1Category.Magic,
                        fixedRedCategory: Tcr1Category.Other, // RD17-B01은 유물 -> Other (§6.4.5)
                        shieldCategory: Tcr1Category.Magic,
                        bodyCategory: Tcr1Category.Summon));
                }
            }
        }

        public void OnHealApplied(in BattleHealMeasurement m)
        {
            if (m.TargetTeam != TeamType.Player || m.ActualHeal <= 0) return;
            Tcr1Category cat = m.SourceLabel.IndexOf("Relic", StringComparison.OrdinalIgnoreCase) >= 0
                || m.SourceLabel.IndexOf("RD17-", StringComparison.OrdinalIgnoreCase) >= 0
                ? Tcr1Category.Other
                : m.SourceLabel.IndexOf("Monster", StringComparison.OrdinalIgnoreCase) >= 0
                    ? Tcr1Category.Summon
                    : Tcr1Category.Magic;
            _healRecords.Add(new Tcr1HealRecord(cat, m.ActualHeal, string.IsNullOrEmpty(m.SourceLabel) ? "Heal" : m.SourceLabel));
        }

        public void OnRelicTriggered(string relicId, int turn)
        {
            if (string.IsNullOrEmpty(relicId)) return;
            _relicTriggers[relicId] = _relicTriggers.TryGetValue(relicId, out int c) ? c + 1 : 1;
        }

        public void OnEnemyActionCancelled(string enemyId, int expectedDamage, string reason, int turn)
        {
            _cancelledAttacks++;
            if (expectedDamage > 0) _cancelledExpectedDamage += expectedDamage;
        }

        public OfficialBattleTelemetry FinalizeBattle(BattleContext context, OfficialSimBattleRecord battleRecord)
        {
            int aliveCount = 0;
            int aliveSDef = 0;
            if (context != null)
            {
                foreach (var ally in context.Allies)
                {
                    if (ally == null || ally.IsDead || ally.DeathConfirmed || ally.CurrentHP <= 0) continue;
                    aliveCount++;
                    aliveSDef += ally.CurrentHP + ally.Shield;
                }
            }

            int enemyKills = 0;
            int alliesSummoned = 0;
            int sacrificeCount = 0;
            int peakSlots = aliveCount;
            int youngWolfEvo = 0;
            int eleFusionMatObs = 0;
            int eleFusionMatR2 = 0;
            bool hasEmergency = false;
            var trapInstallTurnByOrder = new Dictionary<int, int>();
            var trapRoundsToFire = new List<int>();
            var trapCapRounds = new HashSet<int>();
            int currentTurn = 1;

            if (battleRecord != null && battleRecord.EventLog != null)
            {
                var enemyEntitySeqs = new HashSet<int>();
                var allyEntitySeqs = new HashSet<int>();
                if (context != null)
                {
                    foreach (var a in context.Allies)
                        if (a.EntityId.HasValue) allyEntitySeqs.Add(a.EntityId.Value.Sequence);
                    foreach (var e in context.Enemies)
                        if (e.EntityId.HasValue) enemyEntitySeqs.Add(e.EntityId.Value.Sequence);
                }

                int currentSlots = 0;
                foreach (var ev in battleRecord.EventLog.Events)
                {
                    if (ev.Kind == BattleEventKind.EmergencyStopped)
                        hasEmergency = true;
                    if (ev.Kind == BattleEventKind.ActionExecuted && ev.DetailCode == "EndTurn")
                        currentTurn++;

                    if (ev.Kind == BattleEventKind.UnitSummoned || ev.Kind == BattleEventKind.TokensCreated)
                    {
                        if (ev.Source != BattleEventSource.EnemyAction)
                        {
                            alliesSummoned++;
                            currentSlots++;
                            if (currentSlots > peakSlots) peakSlots = currentSlots;
                        }
                    }
                    else if (ev.Kind == BattleEventKind.SlotReleased && ev.DetailCode != null && ev.DetailCode.StartsWith("Player:", StringComparison.Ordinal))
                    {
                        if (currentSlots > 0) currentSlots--;
                    }
                    else if (ev.Kind == BattleEventKind.Sacrificed)
                    {
                        sacrificeCount++;
                    }
                    else if (ev.Kind == BattleEventKind.UnitDied)
                    {
                        if (ev.Source != BattleEventSource.EnemyAction && ev.Source != BattleEventSource.Sacrifice
                            && (!ev.TargetEntitySequence.HasValue || !allyEntitySeqs.Contains(ev.TargetEntitySequence.Value)))
                        {
                            enemyKills++;
                        }
                    }
                    else if (ev.Kind == BattleEventKind.TrapInstalled && ev.DeltaValue.HasValue)
                    {
                        trapInstallTurnByOrder[ev.DeltaValue.Value] = currentTurn;
                        if (ev.AfterValue.HasValue && ev.AfterValue.Value >= 3)
                            trapCapRounds.Add(currentTurn);
                    }
                    else if (ev.Kind == BattleEventKind.TrapFired && ev.DeltaValue.HasValue)
                    {
                        if (trapInstallTurnByOrder.TryGetValue(ev.DeltaValue.Value, out int instTurn))
                            trapRoundsToFire.Add(Math.Max(0, currentTurn - instTurn));
                    }
                    else if (ev.Kind == BattleEventKind.Evolved && ev.DetailCode != null)
                    {
                        // 어린 늑대(RD15_M_BEA_SM01 / 어린 늑대) 진화 별도 집계 (PM-F04)
                        if (ev.DetailCode.IndexOf("BEA_SM01", StringComparison.OrdinalIgnoreCase) >= 0
                            || ev.DetailCode.IndexOf("BEA_NM01", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            youngWolfEvo++;
                        }
                    }
                    else if (ev.Kind == BattleEventKind.FusionExecuted)
                    {
                        eleFusionMatObs++;
                        if (currentTurn >= 2) eleFusionMatR2++;
                    }
                }
            }

            // 전투 시작 덱 구성 (순수 전략/이행 구간 판정용, PM-F02)
            int startMonsters = 0, startTraps = 0, startDirectDmgSkills = 0;
            foreach (string cid in _startDeckCardIds)
            {
                var def = _catalog.Cards.Get(cid);
                if (def == null) continue;
                if (def.Type == CardType.Monster) startMonsters++;
                else if (_trapCardIds.Contains(cid)) startTraps++;
                else if (_directDamageSkillIds.Contains(cid)) startDirectDmgSkills++;
            }

            var stratCtx = new Tcr1BattleStrategyContext(
                battleIndex: _battleIndex,
                floor: _floor,
                startDeckMonsterCount: startMonsters,
                startDeckTrapCount: startTraps,
                startDeckDirectDamageSkillCount: startDirectDmgSkills,
                alliesOrTokensSummonedCount: alliesSummoned,
                pursuingPureTrap: startTraps > 0 && startDirectDmgSkills == 0,
                pursuingPureMagic: startTraps == 0 && startDirectDmgSkills > 0);

            var tcr1Input = new Tcr1BattleInput(
                battleIndex: _battleIndex,
                encounterId: _encounterId,
                totalEnemyLostHp: _independentEnemyHpLostTotal,
                totalEnemyShieldBroken: _independentEnemyShieldBrokenTotal,
                damageRecords: _damageRecords,
                enemyAttackRecords: _enemyAttackRecords,
                referenceMetrics: new Tcr1ReferenceMetrics(_cancelledAttacks, _vulnerableAmplification, _cancelledExpectedDamage),
                hasEmergencyStop: hasEmergency,
                hasMissingSource: _hasMissingSource,
                hasCompleteCounterfactuals: true,
                healRecords: _healRecords,
                strategyContext: stratCtx);

            return new OfficialBattleTelemetry(
                battleIndex: _battleIndex,
                floor: _floor,
                encounterId: _encounterId,
                tcr1Input: tcr1Input,
                finalAliveAlliesSDef: aliveSDef,
                finalAliveAlliesCount: aliveCount,
                actualEnemyEffectiveDamage: _independentEnemyHpLostTotal + _independentEnemyShieldBrokenTotal,
                actualEnemyKills: enemyKills,
                peakAllySlotsOccupied: peakSlots,
                sacrificeCount: sacrificeCount,
                relicTriggerCounts: new Dictionary<string, int>(_relicTriggers, StringComparer.Ordinal),
                trapRoundsToFire: trapRoundsToFire,
                trapCapReachedRounds: trapCapRounds.Count,
                youngWolfEvolutionCount: youngWolfEvo,
                eleFusionMaterialR2SurvivedCount: eleFusionMatR2,
                eleFusionMaterialObservedCount: eleFusionMatObs);
        }

        private Tcr1Category ResolveCategory(in BattleDamageMeasurement m)
        {
            if (m.EventSource == BattleEventSource.Trap || (!string.IsNullOrEmpty(m.AttributionCardId) && _trapCardIds.Contains(m.AttributionCardId)))
                return Tcr1Category.Trap;
            if (!string.IsNullOrEmpty(m.AttributionCardId) && m.AttributionCardId.StartsWith("RD17-", StringComparison.Ordinal))
                return Tcr1Category.Other;
            switch (m.EventSource)
            {
                case BattleEventSource.DirectAttack:
                case BattleEventSource.Counter:
                case BattleEventSource.Reflect:
                case BattleEventSource.Summon:
                case BattleEventSource.Sacrifice:
                case BattleEventSource.Fusion:
                case BattleEventSource.Evolution:
                    return Tcr1Category.Summon;
                case BattleEventSource.Skill:
                case BattleEventSource.Area:
                case BattleEventSource.StatusTick:
                    return Tcr1Category.Magic;
                default:
                    return Tcr1Category.Other;
            }
        }
    }

    /// <summary>런 전체 비침습 측정 수집기 (OfficialCoreSimulator.RunWithTelemetry에서 사용).</summary>
    internal sealed class OfficialRunTelemetryCollector
    {
        private readonly OfficialProductCatalog _catalog;
        private readonly HashSet<string> _directDamageSkillIds;
        private readonly HashSet<string> _trapIds;
        private readonly List<OfficialBattleTelemetry> _battles = new List<OfficialBattleTelemetry>();
        private readonly List<OfficialCardOfferObservation> _offers = new List<OfficialCardOfferObservation>();
        private readonly Dictionary<string, int> _eventSelections = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _eventDeaths = new Dictionary<string, int>(StringComparer.Ordinal);
        private int _newlyAcquiredMonsters;
        private int _newlyAcquiredDirectDamageSkills;
        private bool _hasDisallowedSkillForPureTrap;

        public OfficialRunTelemetryCollector(OfficialProductCatalog catalog)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _directDamageSkillIds = OfficialBattleMeasurementCollector.BuildDirectDamageSkillIds(catalog);
            _trapIds = new HashSet<string>(
                catalog.OfficialCardIds.Where(id => catalog.Cards.Get(id)?.Trap != null),
                StringComparer.Ordinal);
        }

        public OfficialBattleMeasurementCollector BeginBattle(BattleContext battle, int battleIndex, int floor, string encounterId, IEnumerable<string> startDeckCardIds)
        {
            var collector = new OfficialBattleMeasurementCollector(_catalog, battleIndex, floor, encounterId, startDeckCardIds);
            battle.MeasurementObserver = collector;
            return collector;
        }

        public void EndBattle(OfficialBattleMeasurementCollector collector, BattleContext context, OfficialSimBattleRecord record)
        {
            if (collector == null) return;
            _battles.Add(collector.FinalizeBattle(context, record));
        }

        public void RecordRewardOffers(IEnumerable<string> offeredCardIds, string pickedCardId, string sourceContext)
        {
            if (offeredCardIds == null) return;
            foreach (string cid in offeredCardIds)
            {
                if (string.IsNullOrEmpty(cid)) continue;
                bool picked = string.Equals(cid, pickedCardId, StringComparison.Ordinal);
                _offers.Add(new OfficialCardOfferObservation(cid, wasEligible: true, wasPicked: picked, wasAcquired: picked, sourceContext: sourceContext));
                if (picked) TrackAcquiredCard(cid);
            }
        }

        public void TrackAcquiredCard(string cardId)
        {
            var def = _catalog.Cards.Get(cardId);
            if (def == null) return;
            if (def.Type == CardType.Monster) _newlyAcquiredMonsters++;
            else if (def.Type == CardType.Skill && !_trapIds.Contains(cardId))
            {
                if (_directDamageSkillIds.Contains(cardId)) _newlyAcquiredDirectDamageSkills++;
                if (!Tcr1RunStrategyContext.OfficialPureTrapAllowedSupportSkillIds.Contains(cardId))
                    _hasDisallowedSkillForPureTrap = true;
            }
        }

        public void RecordEventResolution(string eventId, bool causedDeath)
        {
            if (string.IsNullOrEmpty(eventId)) return;
            _eventSelections[eventId] = _eventSelections.TryGetValue(eventId, out int c) ? c + 1 : 1;
            if (causedDeath)
                _eventDeaths[eventId] = _eventDeaths.TryGetValue(eventId, out int d) ? d + 1 : 1;
        }

        public OfficialRunTelemetry Build(OfficialSimResult result)
        {
            int endMonsters = 0;
            int endTotal = 0;
            if (result != null)
            {
                foreach (string cid in result.FinalDeckCardIds)
                {
                    endTotal++;
                    if (_catalog.Cards.Get(cid)?.Type == CardType.Monster) endMonsters++;
                }
            }

            var runCtx = new Tcr1RunStrategyContext(
                _newlyAcquiredMonsters,
                _newlyAcquiredDirectDamageSkills,
                _hasDisallowedSkillForPureTrap,
                endMonsters,
                endTotal,
                _battles.Select(b => b.Tcr1Input.StrategyContext).Where(x => x != null));

            return new OfficialRunTelemetry(_battles, runCtx, _offers, _eventSelections, _eventDeaths);
        }
    }
}
