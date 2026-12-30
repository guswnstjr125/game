using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// RD-21 §20.3 항목 하나를 이루는 측정값 1개 (EXEC-03 PM-F04). 분자·분모를 그대로 두어 값을 다시 계산할 수 있게 한다.
    /// 재지 않은 값은 0이 아니라 null이고 이유를 적는다.
    /// </summary>
    public sealed class Rd21Measurement
    {
        public string Id { get; }
        public string Label { get; }
        /// <summary>값이 나온 관측 자료.</summary>
        public string ObservationSource { get; }
        public long? Numerator { get; }
        public long? Denominator { get; }
        /// <summary>표본에는 있었지만 자격이 없어 분모에서 뺀 수.</summary>
        public long Excluded { get; }
        public double? Value { get; }
        public OfficialMetricStatus Status { get; }
        public string UnmeasuredReason { get; }

        private Rd21Measurement(string id, string label, string source, long? numerator, long? denominator, long excluded, double? value,
            OfficialMetricStatus status, string unmeasuredReason)
        {
            Id = id;
            Label = label;
            ObservationSource = source;
            Numerator = numerator;
            Denominator = denominator;
            Excluded = excluded;
            Value = value;
            Status = status;
            UnmeasuredReason = unmeasuredReason ?? string.Empty;
        }

        /// <summary>분자 ÷ 분모. 분모가 0이면 재지 못한 것이다.</summary>
        internal static Rd21Measurement Ratio(string id, string label, string source, long numerator, long denominator, long excluded = 0) =>
            denominator > 0
                ? new Rd21Measurement(id, label, source, numerator, denominator, excluded, (double)numerator / denominator, OfficialMetricStatus.Computed, null)
                : new Rd21Measurement(id, label, source, numerator, 0, excluded, null, OfficialMetricStatus.Unmeasured, "NO_ELIGIBLE_SAMPLE");

        /// <summary>비율이 아닌 값(평균·지수). 표본 수를 분모 칸에 적는다.</summary>
        internal static Rd21Measurement Scalar(string id, string label, string source, double? value, long sample, string reasonWhenNull) =>
            value.HasValue
                ? new Rd21Measurement(id, label, source, null, sample, 0, value, OfficialMetricStatus.Computed, null)
                : new Rd21Measurement(id, label, source, null, sample, 0, null, OfficialMetricStatus.Unmeasured, reasonWhenNull);

        internal static Rd21Measurement Unmeasured(string id, string label, string reason) =>
            new Rd21Measurement(id, label, "none", null, null, 0, null, OfficialMetricStatus.Unmeasured, reason);

        internal Rd21Measurement AsInvalid(string reason) => Status == OfficialMetricStatus.Computed
            ? new Rd21Measurement(Id, Label, ObservationSource, Numerator, Denominator, Excluded, Value, OfficialMetricStatus.InvalidMeasurement, reason)
            : this;
    }

    public static partial class OfficialStatisticsEngine
    {
        private const string FromResult = "OfficialSimResult";
        private const string FromEventLog = "Core BattleEventLog";
        private const string FromTelemetry = "OfficialRunTelemetry";

        internal sealed class Rd21Inputs
        {
            public OfficialPopulationSummary Population;
            public ProcessedRunRecord[] Accepted;
            public IReadOnlyList<MultiDimensionalStatSlice> ByClass;
            public IReadOnlyList<FloorStatSlice> ByFloor;
            public IReadOnlyList<BossStatSlice> ByBoss;
            public IReadOnlyList<CardContributionStat> ByCard;
            public IReadOnlyList<RelicStatEntry> ByRelic;
            public DiversityMetrics StrategyDiversity;
            public Tcr1AggregateSummary Tcr1;
            public StartingRelicContributionReport StartingRelic;
            public IReadOnlyList<CrnComparisonReport> Crn;
            public OfficialHumanPlayObservation[] Human;
            public OfficialSampleReport Sample;
            public OfficialProductCatalog Catalog;
        }

        internal static IReadOnlyList<Rd21MeasurementItemStatus> BuildRd21Items16(Rd21Inputs x)
        {
            var pop = x.Population;
            int excluded = pop.Errors + pop.IllegalCommands + pop.Rejected + pop.Tcr1InvalidatedRuns + pop.FixtureExcludedRuns;
            var battles = x.Accepted.Where(p => p.Input.Telemetry != null)
                .SelectMany(p => p.Input.Telemetry.Battles.Select(b => (Run: p, Battle: b))).ToArray();
            var records = x.Accepted.SelectMany(p => p.Input.Result.Battles).ToArray();
            var events = x.Accepted.Where(p => p.Input.Telemetry != null).SelectMany(p => p.Input.Telemetry.Events).ToArray();

            Rd21MeasurementItemStatus Item(int number, string name, string downstream, bool judgeable, string judgeReason, params Rd21Measurement[] rows)
            {
                if (!pop.IsMeasurementValid) rows = rows.Select(r => r.AsInvalid("MEASUREMENT_INVALIDATED")).ToArray();
                return new Rd21MeasurementItemStatus(number, "M" + number.ToString("D2", CultureInfo.InvariantCulture), name,
                    "RD-21 §20.3 " + (char)('①' + number - 1), rows, excluded, judgeable && x.Sample.IsSatisfied && pop.IsMeasurementValid,
                    x.Sample.IsSatisfied || !judgeable ? judgeReason : "OFFICIAL_SAMPLE_NOT_SATISFIED; " + judgeReason, downstream);
            }

            int CountEvents(BattleEventKind kind) => records.Where(b => b.EventLog != null).Sum(b => b.EventLog.Events.Count(e => e.Kind == kind));
            int recycled = records.Count(b => b.EventLog != null && b.EventLog.Events.Any(e => e.Kind == BattleEventKind.DeckRecycled));
            int overflowed = records.Count(b => b.EventLog != null && b.EventLog.Events.Any(e => e.Kind == BattleEventKind.HandOverflow));
            int logged = records.Count(b => b.EventLog != null);
            int topUses = 0, topRepeats = 0;
            foreach (var b in records.Where(b => b.EventLog != null))
            {
                var used = b.EventLog.Events.Where(e => e.Kind == BattleEventKind.CardUsed && e.CardInstanceId.HasValue && IsTopCard(e.DetailCode, x.Catalog))
                    .GroupBy(e => e.CardInstanceId.Value).ToArray();
                topUses += used.Sum(g => g.Count());
                topRepeats += used.Sum(g => g.Count() - 1);
            }

            var bossRows = x.ByBoss.Select(b => Rd21Measurement.Ratio("M04." + b.EncounterId, $"{b.Floor}층 보스 실패율", FromResult,
                b.Failures, b.Wins + b.Failures, b.Unfinished)).ToList();
            var b4 = battles.Where(t => t.Battle.EncounterId == "ENC.F4.B1").ToArray();
            var b4Executed = b4.Where(t => t.Battle.Tcr1Input.EnemyAttackRecords.Any(a => a.IsExecution)).ToArray();
            bossRows.Add(Rd21Measurement.Ratio("M04.B4_EXECUTION", "4층 보스: 처형이 일어난 전투의 실패율", FromTelemetry,
                b4Executed.Count(t => t.Battle.Tcr1Input.BattleWon == false), b4Executed.Length, b4.Length - b4Executed.Length));
            var b5 = records.Where(b => b.EncounterId == "ENC.F5.B1" && b.EventLog != null).ToArray();
            var b5Phase2 = b5.Where(b => b.EventLog.Events.Any(e => e.Kind == BattleEventKind.BossPhaseChanged)).ToArray();
            bossRows.Add(Rd21Measurement.Ratio("M04.B5_AOE_PHASE", "5층 보스: 광역 구간(2페이즈)에 들어간 전투의 실패율", FromEventLog,
                b5Phase2.Count(b => b.SimOutcome == OfficialSimOutcome.Defeat || b.SimOutcome == OfficialSimOutcome.Forfeited), b5Phase2.Length, b5.Length - b5Phase2.Length));
            var minionBosses = x.ByBoss.Where(b => b.Floor >= 3).ToArray();
            bossRows.Add(Rd21Measurement.Ratio("M04.F3_F5_TWO_MINIONS", "3~5층 보스(시작 하수인 2기) 실패율", FromResult,
                minionBosses.Sum(b => b.Failures), minionBosses.Sum(b => b.Wins + b.Failures), minionBosses.Sum(b => b.Unfinished)));

            Rd21Measurement Relic(string id) => x.ByRelic.Where(r => r.RelicId == id).Select(r => Rd21Measurement.Ratio(
                "M07." + id, $"{id} 발동 전투 ÷ 발동 가능 전투 (획득 뒤)", FromTelemetry, r.TriggeredBattles, r.OpportunityBattles, r.PreAcquisitionBattles + r.UntriggerableBattles)).Single();
            var relicRows = new List<Rd21Measurement>
            {
                Rd21Measurement.Ratio("M07.ALL", "전체 유물 발동 전투 ÷ 발동 가능 전투 (획득 뒤)", FromTelemetry,
                    x.ByRelic.Sum(r => (long)r.TriggeredBattles), x.ByRelic.Sum(r => (long)r.OpportunityBattles),
                    x.ByRelic.Sum(r => (long)r.PreAcquisitionBattles + r.UntriggerableBattles))
            };
            relicRows.AddRange(x.ByRelic.Select(r => r.RelicId).OrderBy(id => id, StringComparer.Ordinal).Select(Relic));
            CountBossPoolDepletion(x, out int depleted, out int bossRewards);
            relicRows.Add(Rd21Measurement.Ratio("M07.BOSS_POOL_DEPLETED", "보스 유물 풀이 모두 보유로 소진된 채 이긴 1~4층 보스전", FromTelemetry, depleted, bossRewards));

            int wolves = battles.Sum(t => t.Battle.YoungWolfEvolutionCount), red = battles.Sum(t => t.Battle.YoungWolfRedCount), fielded = battles.Sum(t => t.Battle.YoungWolfFieldedCount);
            var pureMagic = x.Tcr1.Strategies.Single(s => s.Strategy == Tcr1StrategyClass.PureMagic);

            int longFinished = records.Count(b => b.Turns >= 20), stuck = records.Count(b => b.Turns >= 20 && b.SimOutcome == OfficialSimOutcome.Unfinished);
            int validRuns = x.Accepted.Length;
            int executed = pop.ExecutedRuns;

            var eventIds = x.Catalog.Raw.Schema.RowsOf(SchemaTableNames.EventDef).Select(r => r.Str("id")).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            var eventRows = new List<Rd21Measurement>();
            foreach (string id in eventIds)
            {
                var seen = events.Where(e => e.EventId == id).ToArray();
                int chosen = seen.Count(e => e.SelectedOption.HasValue);
                eventRows.Add(Rd21Measurement.Ratio($"M13.{id}.SELECT", $"{id} 선택 ÷ 조우", FromTelemetry, chosen, seen.Length));
                eventRows.Add(Rd21Measurement.Ratio($"M13.{id}.DEATH", $"{id} 사망 ÷ 선택", FromTelemetry, seen.Count(e => e.CausedDeath), chosen, seen.Length - chosen));
            }
            int p3Zero = x.Accepted.Where(p => p.Input.Telemetry != null).Sum(p => p.Input.Telemetry.P3ZeroCombatBuffCount);
            int p3All = x.Accepted.Where(p => p.Input.Telemetry != null).Sum(p => p.Input.Telemetry.P3TotalBuffCount);
            int p3Open = x.Accepted.Where(p => p.Input.Telemetry != null).Sum(p => p.Input.Telemetry.NodeBuffs.Count(b => b.AcquiredNode == 3 && !b.Resolved));
            eventRows.Add(Rd21Measurement.Ratio("M13.P3_ZERO_COMBAT", "3번 노드에서 얻은 버프 중 전투 0회에 적용된 비율", FromTelemetry, p3Zero, p3All, p3Open));

            Rd21Measurement Gimmick(string cls, string id, string label, Func<OfficialGimmickCounts, bool> used)
            {
                var own = battles.Where(t => t.Run.ClassKey == cls).ToArray();
                return Rd21Measurement.Ratio("M14." + id, label, FromTelemetry, own.Count(t => used(t.Battle.Gimmicks)), own.Length);
            }

            var sensitivity = x.Crn.Where(c => c.MetricName.StartsWith("ENEMY_ATK_SENSITIVITY", StringComparison.Ordinal) && c.ValidPairCount >= 2)
                .OrderBy(c => c.MetricName, StringComparer.Ordinal).ThenBy(c => c.GroupBLabel, StringComparer.Ordinal)
                .Select(c => Rd21Measurement.Scalar("M15." + c.MetricName + "." + c.GroupBLabel, "적 공격력 변형 대응 차이", "CrnComparisonReport",
                    c.MeanDifference, c.ValidPairCount, "NO_PAIRS")).ToArray();
            if (sensitivity.Length == 0)
                sensitivity = new[] { Rd21Measurement.Unmeasured("M15.ENEMY_ATK_SENSITIVITY", "적 공격력 변형 대응 차이 (RD16-N51 포함)", "NO_CRN_VARIANT_RUNS_SUPPLIED") };

            return new[]
            {
                Item(1, "전체 45노드 런 완료율 (승률과 분리)", "MS-08 #254/#256", true, "NO_FIXED_THRESHOLD",
                    Rd21Measurement.Ratio("M01.COMPLETION", "45노드 완료 런 ÷ 적격 전체 런", FromResult, pop.FullRun45NodeCompletedRuns, pop.EligibleFullRuns, pop.ScopedRuns + pop.StandaloneBattles + pop.TechnicalIncompletions)),
                Item(2, "클래스별 승률 (개별 30~45% 잠정 목표)", "MS-08 #256", true, "TARGET_30_45_PER_CLASS",
                    OfficialClasses.Select(c =>
                    {
                        var s = x.ByClass.FirstOrDefault(v => v.Key == c);
                        return Rd21Measurement.Ratio("M02." + c, c + " 승률", FromResult, s?.Wins ?? 0, s?.EligibleFullRuns ?? 0, s == null ? 0 : s.TotalRuns - s.EligibleFullRuns);
                    }).ToArray()),
                Item(3, "층별 생존율 (1~5층)", "MS-08 #254/#256", true, "NO_FIXED_THRESHOLD",
                    x.ByFloor.Select(f => Rd21Measurement.Ratio($"M03.F{f.Floor}", $"{f.Floor}층 생존 런 ÷ 도달 런", FromResult, f.ReachedRuns - f.DefeatedOnFloorRuns, f.ReachedRuns)).ToArray()),
                Item(4, "보스별 실패율 (B1~B5)", "MS-08 #254/#256", true, "NO_FIXED_THRESHOLD", bossRows.ToArray()),
                Item(5, "덱 순환·손패 초과·TOP 사용 및 부활 연계", "MS-08 #254/#256", false, "OBSERVATION_ONLY",
                    Rd21Measurement.Ratio("M05.RECYCLE", "덱이 순환한 전투", FromEventLog, recycled, logged),
                    Rd21Measurement.Ratio("M05.OVERFLOW", "손패 초과가 난 전투", FromEventLog, overflowed, logged),
                    Rd21Measurement.Ratio("M05.TOP_REPEAT", "같은 TOP 개체의 전투당 두 번째 이후 직접 사용 (0이어야 함)", FromEventLog, topRepeats, topUses),
                    Rd21Measurement.Ratio("M05.REVIVE", "전투당 부활 수", FromEventLog, CountEvents(BattleEventKind.Revived), logged)),
                Item(6, "카드 선택률 및 관찰 ΔWinRate", "MS-08 #256", false, "OBSERVATIONAL_NOT_CAUSAL",
                    Rd21Measurement.Ratio("M06.PICK", "선택 ÷ 적격 제시", FromTelemetry, x.ByCard.Sum(c => (long)c.PickedCount), x.ByCard.Sum(c => (long)c.EligibleOfferCount),
                        x.ByCard.Sum(c => (long)c.OfferedCount - c.EligibleOfferCount)),
                    Rd21Measurement.Ratio("M06.DELTA_COMPUTABLE", "ΔWinRate를 계산할 수 있는 카드 ÷ 공식 카드", FromTelemetry, x.ByCard.Count(c => c.IsObservationalDeltaComputable), x.ByCard.Count)),
                Item(7, "유물 실발동률 (획득 뒤, 발동 가능 전투만)", "MS-08 #256", false, "OBSERVATION_ONLY", relicRows.ToArray()),
                Item(8, "시작 유물 4종 기여도 (G0/G1/G2 및 CI)", "MS-08 #256 2단계 대응 측정", false, x.StartingRelic.Status,
                    x.StartingRelic.IsPairedExperiment
                        ? x.StartingRelic.Classes.Select(c => Rd21Measurement.Scalar("M08.DELTA_W." + c.ClassId, c.ClassId + " ΔW(G2−G0)", "StartingRelicPairedSeedObservation", c.DeltaWG2MinusG0, c.WilsonG2.Trials, "NO_PAIRS"))
                            .Concat(new[] { Rd21Measurement.Scalar("M08.RATIO", "최대 ÷ 최소", "StartingRelicPairedSeedObservation", x.StartingRelic.RatioMaxOverMin, x.StartingRelic.PairedSeedCount, x.StartingRelic.Status) }).ToArray()
                        : new[] { Rd21Measurement.Unmeasured("M08.RATIO", "최대 ÷ 최소", x.StartingRelic.Status) }),
                Item(9, "어린 늑대 진화 도달률 및 90/10 분기", "MS-08 #254/#256", true, "DESIGN_SPLIT_90_10",
                    Rd21Measurement.Ratio("M09.EVOLVED", "진화한 어린 늑대 ÷ 전장에 나온 어린 늑대", FromTelemetry, wolves, fielded),
                    Rd21Measurement.Ratio("M09.FOREST", "숲 늑대 ÷ 어린 늑대 진화 (설계 90%)", FromTelemetry, wolves - red, wolves),
                    Rd21Measurement.Ratio("M09.RED", "붉은 늑대 ÷ 어린 늑대 진화 (설계 10%)", FromTelemetry, red, wolves)),
                Item(10, "ELE 융합 재료 R2 생존율 및 화상·순수 마법", "MS-08 #254/#256", false, "OBSERVATION_ONLY",
                    Rd21Measurement.Ratio("M10.R2_SURVIVAL", "2라운드 시작에 살아 있는 재료 ÷ 2라운드까지 관측한 재료", FromTelemetry,
                        battles.Sum(t => t.Battle.EleFusionMaterialR2SurvivedCount), battles.Sum(t => t.Battle.EleFusionMaterialObservedCount), battles.Sum(t => t.Battle.EleFusionMaterialIneligibleCount)),
                    Rd21Measurement.Ratio("M10.PURE_MAGIC_WIN", "순수 마법 런 승률", FromTelemetry, pureMagic.Wins, pureMagic.EligibleFullRuns, pureMagic.Forfeits + pureMagic.ScopedOrStandaloneRuns),
                    Rd21Measurement.Unmeasured("M10.BURN_SURVIVAL", "화상 전략 생존율", "NO_OFFICIAL_BURN_STRATEGY_CLASSIFICATION")),
                Item(11, "시너지 과성장 (H-SYNERGY-01/02 연계)", "MS-08 #256", false, "SEE_DL_HBE_H_SYNERGY_01_02",
                    Rd21Measurement.Unmeasured("M11.SYNERGY_LIFT", "합법 경로 4가지의 결합 증분", "RUN_SAMPLE_HAS_NO_FOUR_PATH_CONTROL")),
                Item(12, "장기전 R20+·미종료 경보·오류율", "MS-08 #254/#256", true, "UNFINISHED_ALERT_ABOVE_0_1_PERCENT",
                    Rd21Measurement.Ratio("M12.R20_PLUS", "20라운드 이상 전투 (통계, 경보 기준 없음)", FromResult, longFinished, records.Length),
                    Rd21Measurement.Ratio("M12.R20_UNFINISHED", "20라운드 이상이며 끝나지 않은 전투 (0.1% 초과 경보)", FromResult, stuck, records.Length),
                    Rd21Measurement.Ratio("M12.UNFINISHED_RUNS", "끝나지 않은 런", FromResult, pop.TechnicalIncompletions, validRuns),
                    Rd21Measurement.Ratio("M12.ERROR_RATE", "오류·무효 런 ÷ 실행 런 (0 초과 즉시 차단)", FromResult, pop.Errors + pop.IllegalCommands + pop.Tcr1InvalidatedRuns, executed),
                    Rd21Measurement.Ratio("M12.EMERGENCY_STOP", "연쇄 상한으로 비상 중단된 전투", FromEventLog, records.Count(b => b.EventLog != null && b.EventLog.Events.Any(e => e.Kind == BattleEventKind.EmergencyStopped)), logged)),
                Item(13, "이벤트 8종 선택률·사망률 (P3 포함)", "MS-08 #254/#256", false, "OBSERVATION_ONLY", eventRows.ToArray()),
                Item(14, "전략 다양성 (H_norm < 0.70 / HHI)", "MS-08 #256", true, "H_NORM_ALERT_BELOW_0_70",
                    Rd21Measurement.Scalar("M14.H_NORM", "정규화 Shannon Entropy", "TCR-1", x.StrategyDiversity.NormalizedEntropy, x.StrategyDiversity.TotalObservations, x.StrategyDiversity.UncomputableReason ?? "NOT_COMPUTABLE"),
                    Rd21Measurement.Scalar("M14.HHI", "집중도 HHI", "TCR-1", x.StrategyDiversity.Hhi, x.StrategyDiversity.TotalObservations, x.StrategyDiversity.UncomputableReason ?? "NOT_COMPUTABLE"),
                    Gimmick("NEC", "NEC_SACRIFICE", "NEC 희생이 일어난 전투", g => g.Sacrifices > 0),
                    Gimmick("ELE", "ELE_FUSION", "ELE 융합이 일어난 전투", g => g.Fusions > 0),
                    Gimmick("BEA", "BEA_EVOLUTION", "BEA 진화가 일어난 전투", g => g.Evolutions > 0),
                    Gimmick("HOL", "HOL_REVIVE", "HOL 부활이 일어난 전투", g => g.Revives > 0),
                    Rd21Measurement.Unmeasured("M14.THIN_DECK", "얇은 덱 대 정상 성장", "NO_OFFICIAL_THIN_DECK_BOUNDARY")),
                Item(15, "공격력 민감도 및 개별 적 영향 (RD16-N51 포함)", "MS-08 #256", false, "STATIC_PART_IN_DL_HBE_H_STAT_02_H_ENEMY_01", sensitivity),
                Item(16, "인간 플레이테스트·재미 검증·활성 시간", "MS-08 #396 / MS-12 #261·#262", false, "HUMAN_SAMPLE_MINIMUM_16_EXPERIENCED_4_NOVICE", HumanRows(x.Human))
            };
        }

        private static bool IsTopCard(string detailCode, OfficialProductCatalog catalog)
        {
            if (string.IsNullOrEmpty(detailCode)) return false;
            string id = detailCode.Split(':')[0];
            return id.IndexOf("_TP", StringComparison.Ordinal) > 0 && catalog.OfficialCardIds.Contains(id);
        }

        /// <summary>이긴 1~4층 보스전마다 그 층에서 나올 수 있는 보스 유물(RD-21 §17.5)을 이미 모두 가졌는지 본다.</summary>
        private static void CountBossPoolDepletion(Rd21Inputs x, out int depleted, out int rewards)
        {
            depleted = 0;
            rewards = 0;
            var pools = Enumerable.Range(1, 4).ToDictionary(f => f, f => x.Catalog.Raw.Schema.RowsOf(SchemaTableNames.RelicDef)
                .Where(r => r.Str("kind") == "Boss" && OfficialRows.List(r, "eligibleFloors").Any(v => Convert.ToInt32(v, CultureInfo.InvariantCulture) == f))
                .Select(r => r.Str("id")).ToArray());
            foreach (var b in x.Accepted.Where(p => p.Input.Telemetry != null).SelectMany(p => p.Input.Telemetry.Battles))
            {
                if (!b.Tcr1Input.IsBossBattle || b.Tcr1Input.BattleWon != true || !pools.TryGetValue(b.Floor, out var pool)) continue;
                rewards++;
                if (pool.All(id => b.RelicIdsAtStart.Contains(id))) depleted++;
            }
        }

        private static Rd21Measurement[] HumanRows(OfficialHumanPlayObservation[] human)
        {
            const string source = "OfficialHumanPlayObservation";
            var rows = new List<Rd21Measurement>();
            foreach (var (tier, id, label) in new[]
            {
                (OfficialHumanSkillTier.NoviceUnder3Runs, "NOVICE", "신규(3런 미만)"),
                (OfficialHumanSkillTier.ExperiencedAtLeast3F5Clears, "EXPERIENCED", "숙련(5층 3회 이상)")
            })
            {
                var own = human.Where(h => h.SkillTier == tier).ToArray();
                double? Mean(Func<OfficialHumanPlayObservation, double> f) => own.Length > 0 ? own.Average(f) : (double?)null;
                rows.Add(Rd21Measurement.Ratio($"M16.{id}.F5_CLEAR", label + " 5층 클리어", source, own.Count(h => h.ClearedFloor5), own.Length));
                rows.Add(Rd21Measurement.Ratio($"M16.{id}.F1_BOSS", label + " 1층 보스 도달", source, own.Count(h => h.ReachedFloor1Boss), own.Length));
                rows.Add(Rd21Measurement.Scalar($"M16.{id}.BATTLE_MS", label + " 활성 전투 시간(ms)", source, Mean(h => h.ActiveBattleTimeMs), own.Length, "HUMAN_PLAYTEST_NOT_RUN"));
                rows.Add(Rd21Measurement.Scalar($"M16.{id}.NON_BATTLE_MS", label + " 활성 비전투 시간(ms)", source, Mean(h => h.ActiveNonBattleTimeMs), own.Length, "HUMAN_PLAYTEST_NOT_RUN"));
            }
            return rows.ToArray();
        }

        // ---------- 유물·함정 (PM-F04 A~C) ----------

        /// <summary>
        /// 유물마다 획득한 뒤의 전투만 본다. 획득 전 전투와 조건이 한 번도 생기지 않은 전투는 따로 세고 발동률의 분모에 넣지 않는다.
        /// 상점 인장(RD17-N08)은 전투가 아니라 보유한 채 실행한 상점 새로고침이 기회다.
        /// </summary>
        internal static IReadOnlyList<RelicStatEntry> BuildRelicStats(
            ProcessedRunRecord[] accepted, ProcessedRunRecord[] acceptedFullRuns, OfficialProductCatalog catalog)
        {
            var list = new List<RelicStatEntry>();
            foreach (var row in catalog.Raw.Schema.RowsOf(SchemaTableNames.RelicDef).OrderBy(r => r.Str("id"), StringComparer.Ordinal))
            {
                string id = row.Str("id");
                int owned = 0, before = 0, opportunity = 0, triggered = 0, triggers = 0;
                foreach (var p in accepted)
                {
                    var t = p.Input.Telemetry;
                    if (t == null) continue;
                    bool everOwned = p.Input.Result.FinalRelicIds.Contains(id) || t.Battles.Any(b => b.RelicIdsAtStart.Contains(id));
                    if (!everOwned) continue;
                    foreach (var b in t.Battles)
                    {
                        if (!b.RelicIdsAtStart.Contains(id)) { before++; continue; }
                        owned++;
                        b.RelicTriggerCounts.TryGetValue(id, out int n);
                        triggers += n;
                        if (id == RelicIds.NormalShopSeal) continue;
                        if (n > 0) triggered++;
                        if (n > 0 || b.RelicOpportunityIds.Contains(id)) opportunity++;
                    }
                    if (id != RelicIds.NormalShopSeal) continue;
                    opportunity += t.ShopSealOpportunities;
                    triggered += t.ShopSealTriggers;
                    triggers += t.ShopSealTriggers;
                }
                list.Add(new RelicStatEntry(id, row.Str("kind"),
                    acceptedFullRuns.Count(p => p.Input.Result.FinalRelicIds.Contains(id)),
                    acceptedFullRuns.Count(p => p.Validation.IsFullRunVictory && p.Input.Result.FinalRelicIds.Contains(id)),
                    triggers, owned, before, opportunity, triggered,
                    id == RelicIds.NormalShopSeal ? "ShopRefresh" : "Battle"));
            }
            return list;
        }

        /// <summary>함정마다 자기 설치·발동만 센다. 설치 한도 도달은 함정별과 전장 전체를 나눠 적는다.</summary>
        internal static IReadOnlyList<TrapStatEntry> BuildTrapStats(
            ProcessedRunRecord[] accepted, ProcessedRunRecord[] acceptedFullRuns, CardDefinition[] officialTrapCards)
        {
            var observed = accepted.Where(p => p.Input.Telemetry != null).SelectMany(p => p.Input.Telemetry.Battles).ToArray();
            var list = new List<TrapStatEntry>(officialTrapCards.Length);
            foreach (var card in officialTrapCards)
            {
                var own = observed.SelectMany(b => b.Traps).Where(t => t.CardId == card.Id).ToArray();
                var rounds = own.Where(t => t.RoundsToFire.HasValue).Select(t => t.RoundsToFire.Value).ToArray();
                long contribution = 0;
                foreach (var b in observed)
                {
                    contribution += b.Tcr1Input.DamageRecords.Where(d => d.Category == Tcr1Category.Trap && d.SourceId == card.Id).Sum(d => (long)d.EnemyHpLost + d.EnemyShieldBroken);
                    foreach (var a in b.Tcr1Input.EnemyAttackRecords)
                        foreach (var part in new[] { a.WeakAllocations, a.DefAllocations, a.FixedRedAllocations, a.ShieldAllocations })
                            if (part != null) contribution += part.Where(s => s.Category == Tcr1Category.Trap && s.SourceId == card.Id).Sum(s => (long)s.Amount);
                }
                int realAcquiredCount = 0;
                int endDeckCopies = 0;
                int removedAfterAcq = 0;
                foreach (var p in accepted)
                {
                    int endCopies = p.Input.Result.FinalDeckCardIds.Count(c => c == card.Id);
                    endDeckCopies += endCopies;
                    var tel = p.Input.Telemetry;
                    if (tel != null)
                    {
                        var acqs = tel.CardAcquisitions.Where(a => a.CardId == card.Id).ToArray();
                        realAcquiredCount += acqs.Length;
                        if (acqs.Length > 0)
                        {
                            var removedIds = new HashSet<int>(tel.CardRemovals.Select(rm => rm.InstanceId));
                            int removedExplicit = acqs.Count(a => removedIds.Contains(a.InstanceId));
                            removedAfterAcq += removedExplicit > 0 ? removedExplicit : Math.Max(0, acqs.Length - endCopies);
                        }
                    }
                    else
                    {
                        realAcquiredCount += endCopies;
                    }
                }
                list.Add(new TrapStatEntry(
                    card.Id, card.Class,
                    realAcquiredCount,
                    own.Length, rounds.Length,
                    own.Count(t => !t.FiredRound.HasValue),
                    own.Count(t => t.RemovalReason == "Expired"),
                    rounds.Length > 0 ? rounds.Average() : (double?)null,
                    own.Sum(t => t.CapReachedRounds),
                    acceptedFullRuns.Count(p => p.Input.Result.FinalDeckCardIds.Contains(card.Id)),
                    acceptedFullRuns.Count(p => p.Validation.IsFullRunVictory && p.Input.Result.FinalDeckCardIds.Contains(card.Id)),
                    contribution,
                    endDeckCopyCount: endDeckCopies,
                    removedAfterAcquisitionCount: removedAfterAcq));
            }
            return list;
        }

        internal static TrapFieldSummary BuildTrapFieldSummary(ProcessedRunRecord[] accepted)
        {
            var observed = accepted.Where(p => p.Input.Telemetry != null).SelectMany(p => p.Input.Telemetry.Battles).ToArray();
            return new TrapFieldSummary(observed.Length, observed.Count(b => b.Traps.Count > 0), observed.Sum(b => b.Rounds), observed.Sum(b => b.TrapCapReachedRounds));
        }

        // ---------- TCR-1 전략별 집계 (PM-F02) ----------

        internal static Tcr1AggregateSummary BuildTcr1Summary(List<ProcessedRunRecord> processed)
        {
            var observed = processed.Where(p => p.Tcr1 != null).ToArray();
            var valid = observed.Where(p => p.Tcr1.IsValid && !p.IsTcr1Invalidated && p.Validation.IsAcceptedForOfficialStats && !p.IsFixtureExcluded).ToArray();
            var strategies = new List<Tcr1StrategyReport>();
            foreach (Tcr1StrategyClass strategy in Enum.GetValues(typeof(Tcr1StrategyClass)))
            {
                var own = valid.Where(p => p.Tcr1.StrategyClass == strategy).ToArray();
                // 포기한 런과 범위 제한 런은 따로 적고 성립 분모에 넣지 않는다 (§6.4.5 집계와 판정).
                var full = own.Where(p => p.Validation.IsFullRunEligible).ToArray();
                var eligible = full.Where(p => p.Input.Result.Outcome != OfficialSimOutcome.Forfeited).ToArray();
                strategies.Add(new Tcr1StrategyReport(strategy, eligible.Length, eligible.Count(p => p.Validation.IsFullRunVictory),
                    full.Length - eligible.Length, own.Length - full.Length,
                    eligible.Select(p => p.Tcr1).ToArray()));
            }
            int excludedRuns = observed.Count(p => p.Tcr1.IsValid) - valid.Length;
            return new Tcr1AggregateSummary(
                observed.Length, valid.Length, observed.Count(p => !p.Tcr1.IsValid || p.IsTcr1Invalidated), excludedRuns,
                strategies, valid.Select(p => p.Tcr1).ToArray());
        }
    }
}
