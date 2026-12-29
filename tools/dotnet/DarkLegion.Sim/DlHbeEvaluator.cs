using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// DL-HBE v1 공식 17산식 및 5Gate 평가 엔진 (EXEC-02 PM-F06~F09 반영).
    /// 모든 전투 성과 벡터, 동일 예산 비교, 시너지 4경로, 4클래스 기믹, 층별/상점 경제는
    /// 실제 Core <see cref="OfficialProductCatalog"/>·<see cref="BattleRewardEconomy"/>·<see cref="DamageCalculator"/>·<see cref="OfficialCoreSimulator"/>에서 산출한다.
    /// </summary>
    public static class DlHbeEvaluator
    {
        public static readonly IReadOnlyList<DlHbeFormulaMetadata> OfficialFormulaCatalog = Array.AsReadOnly(new[]
        {
            new DlHbeFormulaMetadata("H-STAT-01", DlHbeGateId.G1, "RD-21 §4.1", "Damage/Hits", "OfficialCatalog (100 Allies x 25 Enemies)", false, false),
            new DlHbeFormulaMetadata("H-STAT-02", DlHbeGateId.G1, "RD-21 §4.2", "DeltaDamage/DeltaHits", "OfficialCatalog (100 Allies x 25 Enemies + E51 F-1 Ref)", false, false),
            new DlHbeFormulaMetadata("H-COMBAT-01", DlHbeGateId.G2, "RD-21 §5, §7", "Vector(P*, R*)", "Core BattleContext via OfficialCoreSimulator + Non-invasive Observer", true, false),
            new DlHbeFormulaMetadata("H-EFFECT-01", DlHbeGateId.G2, "RD-21 §6", "HP/Shield", "Core DamageCalculator + Status Cap Rules", true, false),
            new DlHbeFormulaMetadata("H-CLASS-01", DlHbeGateId.G2, "RD-21 §7, §12", "ContractProfile+LiveGimmick", "OfficialProductCatalog + Live Core Battle Verification", true, false),
            new DlHbeFormulaMetadata("H-ENEMY-01", DlHbeGateId.G2, "RD-21 §8, §13", "ETV Vector / EliteDelta", "OfficialCombatCatalog (25 Enemies) + 100 Allies", false, false),
            new DlHbeFormulaMetadata("H-BOSS-01", DlHbeGateId.G2, "RD-21 §9, §13", "10-Step Pattern Profile", "OfficialCombatCatalog (5 Bosses, 50 Steps)", false, false),
            new DlHbeFormulaMetadata("H-ENCOUNTER-01", DlHbeGateId.G2, "RD-21 §10, §13", "HP(Base+Queue+Summon)/DPT/Actions", "OfficialCombatCatalog (25 Encounters)", false, false),
            new DlHbeFormulaMetadata("H-BUDGET-01", DlHbeGateId.G3, "RD-21 §8~§10", "Pareto Frontier (Win>Ongoing>Loss + 7D)", "Real Core Legal Paths under Crystal Budget b", true, false),
            new DlHbeFormulaMetadata("H-SYNERGY-01", DlHbeGateId.G3, "RD-21 §15", "Raw Component Interaction Delta", "Real Core 4 Legal Paths (Empty, A, B, A+B)", true, false),
            new DlHbeFormulaMetadata("H-SYNERGY-02", DlHbeGateId.G3, "RD-21 §15", "Invariant/Candidate Count", "OfficialCatalog (192 Cards) + Core Caps", true, false),
            new DlHbeFormulaMetadata("H-RELIC-01", DlHbeGateId.G4, "RD-21 §14", "EligibleCount/RelicHorizon", "OfficialCatalog (16 Relics x 192 Cards x 25 Enemies)", true, false),
            new DlHbeFormulaMetadata("H-BUFF-01", DlHbeGateId.G4, "RD-21 §14", "ExpectedCombats/ZeroProb", "OfficialCatalog (3 NodeBuffs x 45 MapSlots)", false, false),
            new DlHbeFormulaMetadata("H-CURSE-01", DlHbeGateId.G4, "RD-21 §14", "HandTax/Draws/Lifecycle", "OfficialCatalog (5 Curses CUR_001..005)", false, false),
            new DlHbeFormulaMetadata("H-FLOOR-01", DlHbeGateId.G4, "RD-21 §16", "FloorVec vs SupplyVec(40..400G, P6 88..376G)", "OfficialCatalog E3 + Core BattleRewardEconomy", true, false),
            new DlHbeFormulaMetadata("H-ECON-01", DlHbeGateId.G4, "RD-21 §16", "Gold/HP + 45-Node Shop Feasibility", "Core BattleRewardEconomy + Shop Budget Contract", true, false),
            new DlHbeFormulaMetadata("H-RUN-01", DlHbeGateId.G5, "RD-21 §20", "WinRate/Wilson/CRN/Entropy/HHI", "OfficialStatisticsReport (FullRun Measurement)", true, true)
        });

        // ---------- Gate 1: H-STAT-01 & H-STAT-02 ----------

        public static (int dOut, int dIn, int nHits, int kHits) ComputeStatPair(int allyHp, int allyAtk, int allyDef, int enemyHp, int enemyAtk, int enemyDef)
        {
            int dOut = Math.Max(1, allyAtk - enemyDef);
            int dIn = Math.Max(1, enemyAtk - allyDef);
            int nHits = CeilDiv(allyHp, dIn);
            int kHits = CeilDiv(enemyHp, dOut);
            return (dOut, dIn, nHits, kHits);
        }

        public static HStat01Result EvaluateHStat01(OfficialProductCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var allies = catalog.Raw.Schema.RowsOf(SchemaTableNames.AllyMonsterDef)
                .OrderBy(r => r.Str("id"), StringComparer.Ordinal).ToArray();
            var enemies = catalog.Combat.Enemies
                .OrderBy(e => e.Id, StringComparer.Ordinal).ToArray();

            var pairs = new List<HStat01PairRow>(allies.Length * enemies.Length);
            foreach (var a in allies)
            {
                string aid = a.Str("id"), cls = a.Str("classId");
                int aHp = a.Int("hp"), aAtk = a.Int("atk"), aDef = a.Int("def");
                foreach (var e in enemies)
                {
                    var (dOut, dIn, nHits, kHits) = ComputeStatPair(aHp, aAtk, aDef, e.Hp, e.Atk, e.Def);
                    pairs.Add(new HStat01PairRow(aid, cls, e.Id, e.Kind, e.Floor, dOut, dIn, nHits, kHits));
                }
            }
            return new HStat01Result(allies.Length, enemies.Length, pairs);
        }

        public static HStat02Result EvaluateHStat02(OfficialProductCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var allies = catalog.Raw.Schema.RowsOf(SchemaTableNames.AllyMonsterDef)
                .OrderBy(r => r.Str("id"), StringComparer.Ordinal).ToArray();
            var enemies = catalog.Combat.Enemies
                .OrderBy(e => e.Id, StringComparer.Ordinal).ToArray();

            var rows = new List<HStat02PairSensitivity>(allies.Length * enemies.Length);
            int minOutLocked = 0, minInLocked = 0;

            foreach (var a in allies)
            {
                string aid = a.Str("id");
                int hp = a.Int("hp"), atk = a.Int("atk"), def = a.Int("def");
                foreach (var e in enemies)
                {
                    var baseVal = ComputeStatPair(hp, atk, def, e.Hp, e.Atk, e.Def);
                    var hpP = DeltaFor(hp, atk, def, e, "HP", +1, baseVal);
                    var hpM = DeltaFor(hp, atk, def, e, "HP", -1, baseVal);
                    var atkP = DeltaFor(hp, atk, def, e, "ATK", +1, baseVal);
                    var atkM = DeltaFor(hp, atk, def, e, "ATK", -1, baseVal);
                    var defP = DeltaFor(hp, atk, def, e, "DEF", +1, baseVal);
                    var defM = DeltaFor(hp, atk, def, e, "DEF", -1, baseVal);

                    bool outLocked = baseVal.dOut == 1 && atkP.DeltaDOut == 0;
                    bool inLocked = baseVal.dIn == 1 && defP.DeltaDIn == 0;
                    if (outLocked) minOutLocked++;
                    if (inLocked) minInLocked++;

                    rows.Add(new HStat02PairSensitivity(aid, e.Id, outLocked, inLocked, hpP, hpM, atkP, atkM, defP, defM));
                }
            }

            var cardByMonster = new Dictionary<string, DataRow>(StringComparer.Ordinal);
            foreach (var c in catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef))
                if (c.Str("kind") == "Monster") cardByMonster[c.Str("monsterId")] = c;

            var realDominance = new List<HStat02DominanceAnomaly>();
            var realF1Dominance = new List<HStat02DominanceAnomaly>();
            var legacyF1E51Dominance = new List<HStat02DominanceAnomaly>();
            var f1Enemies = enemies.Where(e => e.Floor == 1).ToArray();

            var grouped = allies
                .Where(a => cardByMonster.ContainsKey(a.Str("id")))
                .GroupBy(a => a.Str("classId") + "|" + cardByMonster[a.Str("id")].Int("cost"), StringComparer.Ordinal);

            foreach (var grp in grouped)
            {
                var arr = grp.ToArray();
                for (int i = 0; i < arr.Length; i++)
                {
                    for (int j = 0; j < arr.Length; j++)
                    {
                        if (i == j) continue;
                        var x = arr[i];
                        var y = arr[j];
                        if (StrictlyDominatesAcrossEnemies(x, y, enemies))
                            realDominance.Add(new HStat02DominanceAnomaly(x.Str("id"), y.Str("id"), "RealEnemies25"));
                        if (StrictlyDominatesAcrossEnemies(x, y, f1Enemies))
                            realF1Dominance.Add(new HStat02DominanceAnomaly(x.Str("id"), y.Str("id"), "RealFloor1Enemies"));
                        // PM-F08: RD-21 §6·§11 공식 F-1 레거시 참고선 = 가상 적 E51(ATK 5, DEF 1, HP 20)
                        if (StrictlyDominatesAgainstE51(x, y))
                            legacyF1E51Dominance.Add(new HStat02DominanceAnomaly(x.Str("id"), y.Str("id"), "LegacyF1_E51_ATK5_DEF1_ReferenceOnly"));
                    }
                }
            }

            return new HStat02Result(minOutLocked, minInLocked, rows, realDominance, realF1Dominance, legacyF1E51Dominance);
        }

        private static bool StrictlyDominatesAgainstE51(DataRow x, DataRow y)
        {
            var vx = ComputeStatPair(x.Int("hp"), x.Int("atk"), x.Int("def"), 20, 5, 1);
            var vy = ComputeStatPair(y.Int("hp"), y.Int("atk"), y.Int("def"), 20, 5, 1);
            bool ge = vx.nHits >= vy.nHits && vx.dOut >= vy.dOut && vx.kHits <= vy.kHits;
            bool gt = vx.nHits > vy.nHits || vx.dOut > vy.dOut || vx.kHits < vy.kHits;
            return ge && gt;
        }

        private static HStat02SensitivityDelta DeltaFor(
            int hp, int atk, int def, OfficialEnemyDef e, string stat, int step,
            (int dOut, int dIn, int nHits, int kHits) b)
        {
            int nhp = hp, natk = atk, ndef = def;
            bool clamped = false;
            if (stat == "HP") { int raw = hp + step; if (raw < 1) { nhp = 1; clamped = true; } else nhp = raw; }
            else if (stat == "ATK") { int raw = atk + step; if (raw < 0) { natk = 0; clamped = true; } else natk = raw; }
            else if (stat == "DEF") { int raw = def + step; if (raw < 0) { ndef = 0; clamped = true; } else ndef = raw; }
            var nv = ComputeStatPair(nhp, natk, ndef, e.Hp, e.Atk, e.Def);
            return new HStat02SensitivityDelta(stat, step, clamped, nv.dOut - b.dOut, nv.dIn - b.dIn, nv.nHits - b.nHits, nv.kHits - b.kHits);
        }

        private static bool StrictlyDominatesAcrossEnemies(DataRow x, DataRow y, OfficialEnemyDef[] enemies)
        {
            int xHp = x.Int("hp"), xAtk = x.Int("atk"), xDef = x.Int("def");
            int yHp = y.Int("hp"), yAtk = y.Int("atk"), yDef = y.Int("def");
            bool strictlyBetterSomewhere = false;
            foreach (var e in enemies)
            {
                var vx = ComputeStatPair(xHp, xAtk, xDef, e.Hp, e.Atk, e.Def);
                var vy = ComputeStatPair(yHp, yAtk, yDef, e.Hp, e.Atk, e.Def);
                if (vx.nHits < vy.nHits || vx.kHits > vy.kHits) return false;
                if (vx.nHits > vy.nHits || vx.kHits < vy.kHits) strictlyBetterSomewhere = true;
            }
            return strictlyBetterSomewhere;
        }

        // ---------- Gate 2: H-COMBAT-01 (PM-F06 실제 Core 권위 상태·비침습 관측 기반 P*/R*) ----------

        public static HCombat01Result EvaluateHCombat01(
            OfficialCoreSimulator simulator,
            string classId,
            string encounterId,
            IOfficialSimulationPolicy policy,
            long runSeed = 2026L,
            int battleSeed = 2026)
        {
            if (simulator == null) throw new ArgumentNullException(nameof(simulator));
            if (policy == null) throw new ArgumentNullException(nameof(policy));

            var fullUpTo10 = simulator.RunBattleWithTelemetry(new OfficialBattleSimRequest
            {
                ClassId = classId,
                EncounterId = encounterId,
                RunSeed = runSeed,
                BattleSeed = battleSeed,
                RecordCommandTrace = true,
                RecordBoundaryStates = false,
                MaxBattleTurnsSafetyLimit = 10,
                MaxActionsPerTurnSafetyLimit = 200
            }, policy, out var telemetry10);

            var fullBattle = fullUpTo10.Battles.FirstOrDefault();
            int terminalRound = fullBattle != null ? fullBattle.Turns : 0;
            bool endedWithin10 = fullUpTo10.Outcome == OfficialSimOutcome.Victory
                || fullUpTo10.Outcome == OfficialSimOutcome.Defeat
                || fullUpTo10.Outcome == OfficialSimOutcome.Forfeited;

            var snapshots = new List<HCombat01HorizonSnapshot>(HCombat01Result.OfficialHorizons.Length);
            HCombat01HorizonSnapshot frozenTerminal = null;

            foreach (int h in HCombat01Result.OfficialHorizons)
            {
                if (endedWithin10 && terminalRound <= h && frozenTerminal != null)
                {
                    snapshots.Add(new HCombat01HorizonSnapshot(
                        h, frozenFromEarlyExit: true, actualTerminalRound: terminalRound,
                        frozenTerminal.Performance, frozenTerminal.Resource, frozenTerminal.Auxiliary));
                    continue;
                }

                OfficialSimResult res;
                OfficialRunTelemetry tel;
                if (h == 10 || (endedWithin10 && terminalRound <= h))
                {
                    res = fullUpTo10;
                    tel = telemetry10;
                }
                else
                {
                    res = simulator.RunBattleWithTelemetry(new OfficialBattleSimRequest
                    {
                        ClassId = classId,
                        EncounterId = encounterId,
                        RunSeed = runSeed,
                        BattleSeed = battleSeed,
                        RecordCommandTrace = true,
                        RecordBoundaryStates = false,
                        MaxBattleTurnsSafetyLimit = h,
                        MaxActionsPerTurnSafetyLimit = 200
                    }, policy, out tel);
                }

                var snap = ExtractCombatHorizonSnapshot(h, res, tel?.Battles.FirstOrDefault(), endedWithin10 && terminalRound <= h);
                snapshots.Add(snap);
                if (endedWithin10 && terminalRound <= h && frozenTerminal == null)
                    frozenTerminal = snap;
            }

            return new HCombat01Result(classId, encounterId, policy.PolicyId, battleSeed, snapshots);
        }

        private static HCombat01HorizonSnapshot ExtractCombatHorizonSnapshot(
            int horizon, OfficialSimResult res, OfficialBattleTelemetry bt, bool isFrozenCandidate)
        {
            var battle = res.Battles.FirstOrDefault();
            DlHbeOutcomeRank rank = res.Outcome == OfficialSimOutcome.Victory
                ? DlHbeOutcomeRank.Win
                : (res.Outcome == OfficialSimOutcome.Defeat || res.Outcome == OfficialSimOutcome.Forfeited)
                    ? DlHbeOutcomeRank.Loss
                    : DlHbeOutcomeRank.Ongoing;

            // PM-F06: D_off, K, S_def(생존 아군 잔존 HP+Shield), Alive, L_rm, SR 모두 비침습 Core 텔레메트리에서 직접 취득
            int dOff = bt != null ? bt.ActualEnemyEffectiveDamage : 0;
            int kCount = bt != null ? bt.ActualEnemyKills : 0;
            int sDef = bt != null ? bt.FinalAliveAlliesSDef : 0;
            int aliveAllies = bt != null ? bt.FinalAliveAlliesCount : 0;
            int lRm = bt != null ? bt.SacrificeCount : 0;
            int sr = bt != null ? bt.PeakAllySlotsOccupied : 0;

            int cCr = 0, cCard = 0, cEx = 0, sb = 0;
            if (battle != null && battle.EventLog != null)
            {
                foreach (var ev in battle.EventLog.Events)
                {
                    if (ev.Kind == BattleEventKind.CrystalChanged && ev.DeltaValue.HasValue && ev.DeltaValue.Value < 0)
                        cCr += Math.Abs(ev.DeltaValue.Value);
                    else if (ev.Kind == BattleEventKind.CardUsed)
                        cCard++;
                    else if (ev.Kind == BattleEventKind.CardMoved && ev.DetailCode != null && ev.DetailCode.IndexOf("Exhaust", StringComparison.OrdinalIgnoreCase) >= 0)
                        cEx++;
                    else if (ev.Kind == BattleEventKind.AllySummonFailed)
                        sb++;
                }
            }

            int sPl = Math.Max(0, battle != null ? battle.HpEnd : res.FinalHp);
            int actualRound = battle != null ? battle.Turns : 0;

            return new HCombat01HorizonSnapshot(
                horizon,
                frozenFromEarlyExit: isFrozenCandidate && actualRound < horizon,
                actualTerminalRound: actualRound,
                new DlHbePerformanceVector(rank, dOff, kCount, sDef, aliveAllies, sPl),
                new DlHbeResourceVector(cCr, cCard),
                new DlHbeAuxiliaryMetrics(cEx, lRm, sr, sb, actualRound));
        }

        // ---------- Gate 2: H-EFFECT-01 ----------

        public static int ComputeCumulativeBurnDamage(int initialStacks, int ticks)
        {
            if (initialStacks <= 0 || ticks <= 0) return 0;
            int capped = Math.Min(20, initialStacks);
            int sum = 0;
            for (int t = 0; t < ticks; t++)
                sum += DamageCalculator.TickDamage(Math.Max(0, capped - t));
            return sum;
        }

        public static int ComputeCumulativePoisonDamage(int initialStacks, int ticks)
        {
            if (initialStacks <= 0 || ticks <= 0) return 0;
            return ticks * DamageCalculator.TickDamage(Math.Min(20, initialStacks));
        }

        public static (int actualHeal, int overheal) ComputeActualHeal(int currentHp, int maxHp, int requestedHeal)
        {
            if (requestedHeal <= 0 || currentHp >= maxHp)
                return (0, Math.Max(0, requestedHeal));
            int actual = Math.Min(maxHp - currentHp, requestedHeal);
            return (actual, requestedHeal - actual);
        }

        public static HEffect01Result EvaluateHEffect01(
            DamageRequest normalRequest, DamageRequest zeroAtkCounterRequest, DamageRequest positiveAtkCounterRequest,
            int reflectAmount, int incomingDamageToShield, int targetShield, int targetHp, int executionTargetHp,
            int healCurrentHp, int healMaxHp, int healRequested,
            int burnInitialStacks, int burnTicks, int poisonInitialStacks, int poisonTicks)
        {
            int normalDmg = DamageCalculator.AttackDamage(normalRequest);
            int counterZero = DamageCalculator.CounterDamage(zeroAtkCounterRequest);
            int counterPos = DamageCalculator.CounterDamage(positiveAtkCounterRequest);
            int reflectDmg = DamageCalculator.ReflectDamage(reflectAmount);
            var (shieldAfter, hpAfter) = DamageCalculator.ApplyToShieldAndHp(incomingDamageToShield, targetShield, targetHp, ignoreShield: false);
            var (_, execHpAfter) = DamageCalculator.ApplyToShieldAndHp(executionTargetHp, targetShield, executionTargetHp, ignoreShield: true);
            var (actualHeal, overheal) = ComputeActualHeal(healCurrentHp, healMaxHp, healRequested);

            return new HEffect01Result(
                normalDmg, counterZero, counterPos, reflectDmg,
                targetShield - shieldAfter, targetHp - hpAfter,
                executionTargetHp - execHpAfter, 0,
                actualHeal, overheal,
                ComputeCumulativeBurnDamage(burnInitialStacks, burnTicks),
                ComputeCumulativePoisonDamage(poisonInitialStacks, poisonTicks));
        }

        // ---------- Gate 2: H-CLASS-01 (PM-F06 4클래스 실제 Core 전투 기믹 검증 포함) ----------

        public static HClass01Result EvaluateHClass01(OfficialProductCatalog catalog, OfficialCoreSimulator simulator = null)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var sim = simulator ?? new OfficialCoreSimulator(catalog);
            var profiles = new List<HClass01ClassProfile>(4);
            var topSet = new HashSet<string>(catalog.TopCardIds, StringComparer.Ordinal);

            foreach (string code in new[] { "BEA", "ELE", "HOL", "NEC" })
            {
                var cfg = catalog.Classes[code];
                string fullClassId = "CLASS." + code;
                var classCards = catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef)
                    .Where(r => string.Equals(r.Str("classId"), fullClassId, StringComparison.Ordinal))
                    .Select(r => r.Str("id")).ToArray();
                int topCount = classCards.Count(id => topSet.Contains(id));

                // 실제 Core 전투 실행(BOT-SYNERGY)으로 클래스 기믹 작동 확인
                var liveRes = sim.RunBattleWithTelemetry(new OfficialBattleSimRequest
                {
                    ClassId = code,
                    EncounterId = "ENC.F1.N1",
                    RunSeed = 2026L,
                    BattleSeed = 2026,
                    MaxBattleTurnsSafetyLimit = 15
                }, OfficialStrategyPolicies.CreateSynergy(catalog), out var liveTel);

                var bt = liveTel?.Battles.FirstOrDefault();
                bool liveOk = liveRes != null && liveRes.Outcome != OfficialSimOutcome.SimulationError
                    && liveRes.Outcome != OfficialSimOutcome.IllegalCommand && bt != null && bt.Tcr1Input.HasCompleteCounterfactuals;
                string liveEvidence = liveOk
                    ? $"CoreBattle(ENC.F1.N1,BOT-SYNERGY):outcome={liveRes.Outcome},DOff={bt.ActualEnemyEffectiveDamage},SDef={bt.FinalAliveAlliesSDef},Alive={bt.FinalAliveAlliesCount},RelicTriggers={bt.RelicTriggerCounts.Values.Sum()}"
                    : "LIVE_CHECK_FAILED";

                string summary;
                switch (code)
                {
                    case "NEC": summary = "Sacrifice vs Damage death separated; StarterRelic RD17-S01 cost reduction; TOP-C2 verified."; break;
                    case "ELE": summary = "7 Fusion recipes (field/hand material survival); Element Imbue; StarterRelic RD17-S02 crystal gain."; break;
                    case "BEA": summary = "8 Evolution paths (auto-heal=0, Young Wolf 90/10 branching); 6 class traps; StarterRelic RD17-S03 draw."; break;
                    default: summary = "Full-HP Shield +3; Revive reference point (not summon); StarterRelic RD17-S04 heal."; break;
                }

                profiles.Add(new HClass01ClassProfile(
                    code, cfg.StartRelicId, cfg.BaseCrystal, cfg.HandLimit, cfg.StartDeckSize,
                    classCards.Length, topCount, summary, topCount > 0, liveOk, liveEvidence));
            }

            int fusionCount = catalog.Raw.Schema.RowsOf(SchemaTableNames.FusionRecipeDef).Count();
            int evoCount = catalog.Raw.Schema.RowsOf(SchemaTableNames.EvolutionPathDef).Count();
            int trapCount = catalog.OfficialCardIds.Count(id => catalog.Cards.Get(id)?.Trap != null);

            return new HClass01Result(profiles, fusionCount, evoCount, trapCount);
        }

        // ---------- Gate 2: H-ENEMY-01, H-BOSS-01, H-ENCOUNTER-01 ----------

        public static HEnemy01Result EvaluateHEnemy01(OfficialProductCatalog catalog, HStat01Result stat01 = null)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            stat01 = stat01 ?? EvaluateHStat01(catalog);
            var pairsByEnemy = stat01.Pairs.GroupBy(p => p.EnemyId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);

            var rows = new List<HEnemy01EtvRow>(catalog.Combat.Enemies.Count);
            foreach (var e in catalog.Combat.Enemies.OrderBy(x => x.Floor).ThenBy(x => (int)x.Kind).ThenBy(x => x.Id, StringComparer.Ordinal))
            {
                var ep = pairsByEnemy[e.Id];
                rows.Add(new HEnemy01EtvRow(
                    e.Id, e.Kind, e.Floor, e.Hp, e.Atk, e.Def, e.AttackCount, e.Atk * e.AttackCount,
                    e.AttackEffect != null ? $"{e.AttackEffect.Status}:{e.AttackEffect.Amount}" : "None",
                    !string.IsNullOrEmpty(e.SummonEnemyId) ? $"{e.SummonEnemyId}x{e.SummonCount}(cap={e.SummonCombatLimit})" : "None",
                    ep.Average(p => (double)p.KHits),
                    ep.Count(p => p.NHits <= 2) / (double)ep.Length));
            }

            var deltas = new List<HEnemy01EliteDeltaRow>(5);
            for (int f = 1; f <= 5; f++)
            {
                var normals = rows.Where(r => r.Floor == f && r.Kind == OfficialEnemyKind.Normal).ToArray();
                var elites = rows.Where(r => r.Floor == f && r.Kind == OfficialEnemyKind.Elite).ToArray();
                if (normals.Length == 0 || elites.Length == 0) continue;
                foreach (var el in elites)
                {
                    deltas.Add(new HEnemy01EliteDeltaRow(
                        f, el.EnemyId,
                        el.Hp - normals.Average(n => n.Hp),
                        el.Atk - normals.Average(n => n.Atk),
                        el.Def - normals.Average(n => n.Def),
                        el.DptNom - normals.Average(n => n.DptNom),
                        el.MeanKHits - normals.Average(n => n.MeanKHits),
                        el.ShareNLeq2 - normals.Average(n => n.ShareNLeq2)));
                }
            }
            return new HEnemy01Result(rows, deltas);
        }

        public static HBoss01Result EvaluateHBoss01(OfficialProductCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var list = new List<HBoss01BossProfile>(catalog.Combat.BossPatterns.Count);
            foreach (var bp in catalog.Combat.BossPatterns.OrderBy(p => p.Id, StringComparer.Ordinal))
            {
                var bossDef = catalog.Combat.Enemy(bp.BossId);
                var steps = bp.Steps.OrderBy(s => s.Step).Select(s => new HBoss01StepProfile(
                    s.Step, s.Kind, s.ActionClass, s.RangeType, s.AreaDamage, s.SpawnEnemyId, s.SpawnCount,
                    s.Kind == OfficialBossStepKind.ExecuteAttack, s.Curse != null)).ToArray();
                list.Add(new HBoss01BossProfile(
                    bp.Id, bp.BossId, bossDef.Floor, bossDef.Hp, bossDef.Atk, bossDef.Def,
                    bp.PhaseMode, bp.PhaseTransitionHpThreshold, bp.Phase2AreaDamage,
                    steps.Where(s => s.IsExecute).Select(s => s.Step).ToArray(), steps));
            }
            return new HBoss01Result(list);
        }

        public static HEncounter01Result EvaluateHEncounter01(OfficialProductCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var rows = new List<HEncounter01Row>(catalog.Combat.Encounters.Count);
            foreach (var enc in catalog.Combat.Encounters.OrderBy(e => e.Floor).ThenBy(e => (int)e.Kind).ThenBy(e => e.Id, StringComparer.Ordinal))
            {
                var initialEnemies = enc.EnemyIds.Select(id => catalog.Combat.Enemy(id)).ToArray();
                var queueEnemies = enc.QueueEnemyIds.Select(id => catalog.Combat.Enemy(id)).ToArray();

                int totalHpBase = initialEnemies.Sum(e => e.Hp);
                int queueHp = queueEnemies.Sum(e => e.Hp);
                int totalHpSummon = queueHp;
                int initDpt = initialEnemies.Sum(e => e.Atk * e.AttackCount);
                var flags = new SortedSet<string>(StringComparer.Ordinal);
                int peakActions = initialEnemies.Sum(e => e.AttackCount);

                foreach (var e in initialEnemies.Concat(queueEnemies))
                {
                    if (e.DefensiveTaunt) flags.Add("DefensiveTaunt");
                    if (e.AttackEffect != null)
                    {
                        flags.Add("StatusOnHit:" + e.AttackEffect.Status);
                        if (e.AttackEffect.FloorEffect != null) flags.Add("FloorDebuff:" + e.AttackEffect.FloorEffect.Id);
                    }
                    if (e.Curse != null) flags.Add("CurseCreate:" + e.Curse.CardId);
                    if (!string.IsNullOrEmpty(e.SummonEnemyId))
                    {
                        flags.Add("Summon:" + e.SummonEnemyId);
                        var spawned = catalog.Combat.Enemy(e.SummonEnemyId);
                        int cap = e.SummonCombatLimit > 0 ? e.SummonCombatLimit : e.SummonCount;
                        totalHpSummon += spawned.Hp * cap;
                        int potentialSlots = Math.Min(4, initialEnemies.Length + e.SummonCount);
                        peakActions = Math.Max(peakActions, initialEnemies.Sum(x => x.AttackCount) + Math.Max(0, potentialSlots - initialEnemies.Length) * spawned.AttackCount);
                    }
                    if (e.Kind == OfficialEnemyKind.Boss)
                    {
                        var bp = catalog.Combat.BossPatterns.FirstOrDefault(p => p.BossId == e.Id);
                        if (bp != null)
                        {
                            if (bp.PhaseMode == OfficialBossPhaseMode.TwoPhase) flags.Add("TwoPhase");
                            foreach (var st in bp.Steps)
                            {
                                if (st.Kind == OfficialBossStepKind.ExecuteAttack) flags.Add("Execute");
                                if (st.Curse != null) flags.Add("CurseCreate:" + st.Curse.CardId);
                                if (!string.IsNullOrEmpty(st.SpawnEnemyId))
                                {
                                    flags.Add("BossSummon:" + st.SpawnEnemyId);
                                    var sp = catalog.Combat.Enemy(st.SpawnEnemyId);
                                    totalHpSummon += sp.Hp * (st.SpawnCombatLimit > 0 ? st.SpawnCombatLimit : st.SpawnCount);
                                }
                            }
                        }
                    }
                }

                rows.Add(new HEncounter01Row(enc.Id, enc.Kind, enc.Floor, totalHpBase, queueHp, totalHpSummon, initDpt, peakActions, queueEnemies.Length, flags));
            }
            return new HEncounter01Result(rows);
        }

        // ---------- Gate 3: H-BUDGET-01 & H-SYNERGY-01 (PM-F07 실제 Core 경로 + 동률 포함 비열세 회수) ----------

        public static bool Dominates(DlHbeBudgetCandidate a, DlHbeBudgetCandidate b)
        {
            if (a == null || b == null) return false;
            if (a.Performance.Res != b.Performance.Res)
                return a.Performance.Res > b.Performance.Res;

            int a1 = a.Performance.DOff, b1 = b.Performance.DOff;
            int a2 = a.Performance.K, b2 = b.Performance.K;
            int a3 = a.Performance.SDef, b3 = b.Performance.SDef;
            int a4 = a.Performance.Alive, b4 = b.Performance.Alive;
            int a5 = a.Performance.SPl, b5 = b.Performance.SPl;
            int a6 = -a.Resource.CCr, b6 = -b.Resource.CCr;
            int a7 = -a.Resource.CCard, b7 = -b.Resource.CCard;

            bool allGe = a1 >= b1 && a2 >= b2 && a3 >= b3 && a4 >= b4 && a5 >= b5 && a6 >= b6 && a7 >= b7;
            if (!allGe) return false;
            return a1 > b1 || a2 > b2 || a3 > b3 || a4 > b4 || a5 > b5 || a6 > b6 || a7 > b7;
        }

        public static bool HasIdenticalParetoVector(DlHbeBudgetCandidate a, DlHbeBudgetCandidate b)
        {
            if (a == null || b == null) return false;
            return a.Performance.Res == b.Performance.Res
                && a.Performance.DOff == b.Performance.DOff
                && a.Performance.K == b.Performance.K
                && a.Performance.SDef == b.Performance.SDef
                && a.Performance.Alive == b.Performance.Alive
                && a.Performance.SPl == b.Performance.SPl
                && a.Resource.CCr == b.Resource.CCr
                && a.Resource.CCard == b.Resource.CCard;
        }

        public static DlHbeParetoFrontier ComputeParetoFrontier(
            int crystalBudget, int horizon, IEnumerable<DlHbeBudgetCandidate> candidates,
            bool isExhaustiveOverAllLegalPaths, string searchCompletenessNote = null)
        {
            var all = (candidates ?? Array.Empty<DlHbeBudgetCandidate>()).Where(c => c != null && c.Horizon == horizon).ToArray();
            var eligible = all.Where(c => c.IsLegalPath && c.Resource.CCr >= 0 && c.Resource.CCr <= crystalBudget).ToArray();
            int excluded = all.Length - eligible.Length;

            var nondom = new List<DlHbeBudgetCandidate>();
            for (int i = 0; i < eligible.Length; i++)
            {
                bool dominated = false;
                for (int j = 0; j < eligible.Length; j++)
                {
                    if (i == j) continue;
                    if (Dominates(eligible[j], eligible[i])) { dominated = true; break; }
                }
                if (!dominated) nondom.Add(eligible[i]);
            }

            var ordered = nondom
                .OrderByDescending(c => (int)c.Performance.Res)
                .ThenByDescending(c => c.Performance.DOff)
                .ThenByDescending(c => c.Performance.K)
                .ThenByDescending(c => c.Performance.SDef)
                .ThenByDescending(c => c.Performance.Alive)
                .ThenByDescending(c => c.Performance.SPl)
                .ThenBy(c => c.Resource.CCr)
                .ThenBy(c => c.Resource.CCard)
                .ThenBy(c => c.PathId, StringComparer.Ordinal)
                .ThenBy(c => c.SlotPlacementSignature, StringComparer.Ordinal)
                .ToArray();

            string note = searchCompletenessNote ?? (isExhaustiveOverAllLegalPaths
                ? "Exhaustive over all enumerated legal paths within budget."
                : "Bounded candidate subset evaluated; NOT claimed as exhaustive over all legal action trees.");

            return new DlHbeParetoFrontier(crystalBudget, horizon, all.Length, eligible.Length, excluded, ordered, isExhaustiveOverAllLegalPaths, note);
        }

        /// <summary>
        /// 공식 allow c vs ban c 다중 경계 Pareto 비교 및 h_loss / h_pay 판정 (RD-21 §10, PM-F07).
        /// 공식 비열세 조건에는 엄격 우위뿐 아니라 동률(동일 벡터 또는 ban 전선에 비지배)도 정확히 포함한다.
        /// </summary>
        public static HBudget01Result EvaluateHBudget01(
            string targetCardId, int crystalBudget, IEnumerable<DlHbeBudgetCandidate> candidates,
            bool isExhaustiveSearch, string completenessDisclosure = null, int[] horizons = null,
            bool evaluatedViaRealCorePaths = false)
        {
            var all = (candidates ?? Array.Empty<DlHbeBudgetCandidate>()).Where(c => c != null).ToArray();
            var evalHorizons = (horizons != null && horizons.Length > 0 ? horizons : HCombat01Result.OfficialHorizons)
                .Distinct().OrderBy(x => x).ToArray();

            var allowMap = new Dictionary<int, DlHbeParetoFrontier>();
            var banMap = new Dictionary<int, DlHbeParetoFrontier>();
            int? hLoss = null;
            int? hPay = null;

            foreach (int h in evalHorizons)
            {
                var hCands = all.Where(c => c.Horizon == h).ToArray();
                var allowF = ComputeParetoFrontier(crystalBudget, h, hCands, isExhaustiveSearch, completenessDisclosure);
                var banF = ComputeParetoFrontier(crystalBudget, h, hCands.Where(c => !c.ContainsTargetCard), isExhaustiveSearch, completenessDisclosure);
                allowMap[h] = allowF;
                banMap[h] = banF;

                var targetOnlyF = ComputeParetoFrontier(crystalBudget, h, hCands.Where(c => c.ContainsTargetCard), isExhaustiveSearch, completenessDisclosure);
                if (targetOnlyF.Nondominated.Count == 0 || banF.Nondominated.Count == 0)
                    continue;

                var targetPaths = allowF.Nondominated.Where(c => c.ContainsTargetCard).ToArray();
                bool dominatedByBanAtHorizon = targetPaths.Length == 0;

                bool hasInitialCostOrDip = dominatedByBanAtHorizon || targetOnlyF.Nondominated.Any(tp =>
                    banF.Nondominated.Any(bp =>
                        tp.Resource.CCr > bp.Resource.CCr
                        || tp.Resource.CCard > bp.Resource.CCard
                        || tp.Performance.DOff < bp.Performance.DOff
                        || tp.Performance.SPl < bp.Performance.SPl));

                // PM-F07: 최초 비열세(동률 포함: allow 전선에 생존하며 ban 전선의 어떤 항목에도 지배당하지 않고 최소 1개 항목에 우위 또는 동률)
                bool achievesNonInferiorOrSuperior = targetPaths.Any(tp =>
                    !banF.Nondominated.Any(bp => Dominates(bp, tp))
                    && banF.Nondominated.Any(bp => Dominates(tp, bp) || HasIdenticalParetoVector(tp, bp)));

                if (!hLoss.HasValue && hasInitialCostOrDip)
                    hLoss = h;

                if (hLoss.HasValue && !hPay.HasValue && h > hLoss.Value && achievesNonInferiorOrSuperior)
                    hPay = h;
            }

            DlHbePaybackStatus paybackStatus;
            if (!hLoss.HasValue) paybackStatus = DlHbePaybackStatus.NoInitialLoss;
            else if (hPay.HasValue) paybackStatus = DlHbePaybackStatus.Recovered;
            else if (evalHorizons.Length > 0 && evalHorizons[evalHorizons.Length - 1] < 10) paybackStatus = DlHbePaybackStatus.UnobservedBeyondHorizon;
            else paybackStatus = DlHbePaybackStatus.UnrecoveredWithinHorizon;

            return new HBudget01Result(
                targetCardId, crystalBudget,
                new ReadOnlyDictionary<int, DlHbeParetoFrontier>(allowMap),
                new ReadOnlyDictionary<int, DlHbeParetoFrontier>(banMap),
                hLoss, hPay, paybackStatus, isExhaustiveSearch,
                completenessDisclosure ?? (isExhaustiveSearch ? "Exhaustive search" : "Bounded candidate search (disclosed, not full tree)"),
                evaluatedViaRealCorePaths);
        }

        /// <summary>
        /// 실제 Core 전투(<see cref="OfficialBattleSessionAdapter"/>)의 동일 초기 상태·Crystal 예산에서
        /// 공식 카드의 allow vs ban 합법 행동 경로를 직접 실행해 H-BUDGET-01을 평가한다 (PM-F07).
        /// </summary>
        public static HBudget01Result EvaluateHBudget01FromCore(
            OfficialCoreSimulator simulator,
            string classId = "NEC",
            string encounterId = "ENC.F1.N1",
            int crystalBudget = 3,
            long runSeed = 2026L,
            int battleSeed = 2026)
        {
            if (simulator == null) throw new ArgumentNullException(nameof(simulator));
            // 초기 손패에서 1장(공식 카드)을 타깃 카드로 확정
            var probeAdapter = simulator.OpenBattle(new OfficialBattleSimRequest { ClassId = classId, EncounterId = encounterId, RunSeed = runSeed, BattleSeed = battleSeed });
            var initPlayable = probeAdapter.GetLegalCommands(includeForfeit: false)
                .Where(c => c.Kind == OfficialSimCommandKind.PlayCard && !string.IsNullOrEmpty(c.CardId))
                .OrderBy(c => c.Key, StringComparer.Ordinal)
                .ToArray();
            string targetCardId = initPlayable.Length > 0 ? initPlayable[0].CardId : simulator.Catalog.Classes[classId].StartDeckCardIds[0];

            var candidates = new List<DlHbeBudgetCandidate>();
            int[] horizons = { 1, 3, 5 };
            foreach (int h in horizons)
            {
                // Allow 경로: 타깃 카드를 우선 허용하는 합법 정책 (예산 내)
                candidates.Add(RunBudgetCorePath(
                    simulator, classId, encounterId, runSeed, battleSeed, h, crystalBudget,
                    pathId: $"core_allow_{targetCardId}_h{h}",
                    containsTargetCard: true,
                    targetCardId: targetCardId,
                    banTargetCard: false,
                    preferTargetCard: true));

                // Ban 경로 1: 타깃 카드 사용 금지 (다른 합법 카드 + 공격)
                candidates.Add(RunBudgetCorePath(
                    simulator, classId, encounterId, runSeed, battleSeed, h, crystalBudget,
                    pathId: $"core_ban_{targetCardId}_h{h}",
                    containsTargetCard: false,
                    targetCardId: targetCardId,
                    banTargetCard: true,
                    preferTargetCard: false));

                // Ban 경로 2: 0 Crystal 패스 대조군 (초기 턴 즉시 종료)
                candidates.Add(RunBudgetCorePath(
                    simulator, classId, encounterId, runSeed, battleSeed, h, maxCrystalTurn1: 0,
                    pathId: $"core_pass_0cr_h{h}",
                    containsTargetCard: false,
                    targetCardId: targetCardId,
                    banTargetCard: true,
                    preferTargetCard: false));
            }

            return EvaluateHBudget01(
                targetCardId, crystalBudget, candidates,
                isExhaustiveSearch: false,
                completenessDisclosure: $"Real Core BattleContext allow/ban evaluation for {targetCardId} on {classId}/{encounterId} (seed={battleSeed}, budget={crystalBudget}); bounded representative paths.",
                horizons: horizons,
                evaluatedViaRealCorePaths: true);
        }

        private static DlHbeBudgetCandidate RunBudgetCorePath(
            OfficialCoreSimulator sim, string classId, string encounterId, long runSeed, int battleSeed,
            int horizon, int maxCrystalTurn1, string pathId, bool containsTargetCard,
            string targetCardId, bool banTargetCard, bool preferTargetCard)
        {
            var policy = new ConstrainedBudgetCorePolicy(targetCardId, banTargetCard, preferTargetCard, maxCrystalTurn1);
            var res = sim.RunBattleWithTelemetry(new OfficialBattleSimRequest
            {
                ClassId = classId,
                EncounterId = encounterId,
                RunSeed = runSeed,
                BattleSeed = battleSeed,
                MaxBattleTurnsSafetyLimit = horizon,
                MaxActionsPerTurnSafetyLimit = 100
            }, policy, out var tel);

            var snap = ExtractCombatHorizonSnapshot(horizon, res, tel?.Battles.FirstOrDefault(), isFrozenCandidate: false);
            bool actuallyPlayedTarget = res.CommandExecutions.Any(ce => ce.Command != null && ce.Command.Kind == OfficialSimCommandKind.PlayCard && ce.Command.CardId == targetCardId);
            return new DlHbeBudgetCandidate(
                pathId, horizon,
                isLegalPath: res.Outcome != OfficialSimOutcome.IllegalCommand && res.Outcome != OfficialSimOutcome.SimulationError,
                containsTargetCard: containsTargetCard && actuallyPlayedTarget,
                performance: snap.Performance,
                resource: new DlHbeResourceVector(policy.Turn1CrystalSpent, snap.Resource.CCard),
                auxiliary: snap.Auxiliary,
                slotPlacementSignature: policy.SlotSignature);
        }

        private sealed class ConstrainedBudgetCorePolicy : IOfficialSimulationPolicy
        {
            private readonly string _targetCardId;
            private readonly bool _banTarget;
            private readonly bool _preferTarget;
            private readonly int _turn1CrystalBudget;
            public int Turn1CrystalSpent { get; private set; }
            public string SlotSignature { get; private set; } = string.Empty;

            public string PolicyId => "dlhbe-budget-path";
            public string PolicyVersion => "1.0";

            public ConstrainedBudgetCorePolicy(string targetCardId, bool banTarget, bool preferTarget, int turn1CrystalBudget)
            {
                _targetCardId = targetCardId;
                _banTarget = banTarget;
                _preferTarget = preferTarget;
                _turn1CrystalBudget = turn1CrystalBudget;
            }

            public void BeginRun(OfficialSimRunContext context) { }
            public void BeginBattle(OfficialSimBattleContext context) { Turn1CrystalSpent = 0; SlotSignature = string.Empty; }

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands)
            {
                var nonForfeit = legalCommands.Where(c => c.Kind != OfficialSimCommandKind.Forfeit).ToArray();
                int turn = state.Battle != null ? state.Battle.Turn : 1;

                var cardCmds = nonForfeit.Where(c => c.Kind == OfficialSimCommandKind.PlayCard).ToArray();
                if (cardCmds.Length > 0 && state.Battle != null)
                {
                    var candidates = cardCmds.Where(c =>
                    {
                        if (_banTarget && string.Equals(c.CardId, _targetCardId, StringComparison.Ordinal)) return false;
                        var hc = state.Battle.Hand.FirstOrDefault(h => h.InstanceId == c.CardInstanceId);
                        int cost = hc != null ? hc.Cost : 0;
                        if (turn == 1 && Turn1CrystalSpent + cost > _turn1CrystalBudget) return false;
                        return true;
                    }).ToArray();

                    if (candidates.Length > 0)
                    {
                        OfficialSimCommand chosen = null;
                        if (_preferTarget)
                            chosen = candidates.FirstOrDefault(c => string.Equals(c.CardId, _targetCardId, StringComparison.Ordinal));
                        chosen = chosen ?? candidates.OrderBy(c => c.Key, StringComparer.Ordinal).First();
                        var hc = state.Battle.Hand.FirstOrDefault(h => h.InstanceId == chosen.CardInstanceId);
                        if (turn == 1 && hc != null) Turn1CrystalSpent += hc.Cost;
                        SlotSignature += (SlotSignature.Length > 0 ? ">" : "") + chosen.CardId;
                        return chosen;
                    }
                }

                var autoAtk = nonForfeit.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.AutoAttackAll || c.Kind == OfficialSimCommandKind.Attack);
                if (autoAtk != null) return autoAtk;
                return nonForfeit.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.EndTurn) ?? nonForfeit[0];
            }
        }

        public static HSynergy01Result EvaluateHSynergy01(
            string cardA, string cardB, int horizon, int crystalBudget,
            DlHbeBudgetCandidate pathEmpty, DlHbeBudgetCandidate pathA,
            DlHbeBudgetCandidate pathB, DlHbeBudgetCandidate pathAB,
            bool evaluatedViaRealCorePaths = false)
        {
            if (pathEmpty == null || pathA == null || pathB == null || pathAB == null)
                return new HSynergy01Result(cardA, cardB, horizon, crystalBudget, false, "MISSING_ONE_OR_MORE_OF_4_PATHS", null, null, null, null, null, null, null, "UNDEFINED", evaluatedViaRealCorePaths);

            string tuple = $"({pathEmpty.Performance.Res},{pathA.Performance.Res},{pathB.Performance.Res},{pathAB.Performance.Res})";
            if (!pathEmpty.IsLegalPath || !pathA.IsLegalPath || !pathB.IsLegalPath || !pathAB.IsLegalPath)
                return new HSynergy01Result(cardA, cardB, horizon, crystalBudget, false, "ILLEGAL_PATH_AMONG_4_PATHS", null, null, null, null, null, null, null, tuple, evaluatedViaRealCorePaths);
            if (pathEmpty.Resource.CCr > crystalBudget || pathA.Resource.CCr > crystalBudget || pathB.Resource.CCr > crystalBudget || pathAB.Resource.CCr > crystalBudget)
                return new HSynergy01Result(cardA, cardB, horizon, crystalBudget, false, "BUDGET_EXCEEDED_AMONG_4_PATHS", null, null, null, null, null, null, null, tuple, evaluatedViaRealCorePaths);
            if (pathEmpty.Horizon != horizon || pathA.Horizon != horizon || pathB.Horizon != horizon || pathAB.Horizon != horizon)
                return new HSynergy01Result(cardA, cardB, horizon, crystalBudget, false, "HORIZON_MISMATCH_AMONG_4_PATHS", null, null, null, null, null, null, null, tuple, evaluatedViaRealCorePaths);

            return new HSynergy01Result(
                cardA, cardB, horizon, crystalBudget, true, null,
                pathAB.Performance.DOff - pathA.Performance.DOff - pathB.Performance.DOff + pathEmpty.Performance.DOff,
                pathAB.Performance.K - pathA.Performance.K - pathB.Performance.K + pathEmpty.Performance.K,
                pathAB.Performance.SDef - pathA.Performance.SDef - pathB.Performance.SDef + pathEmpty.Performance.SDef,
                pathAB.Performance.Alive - pathA.Performance.Alive - pathB.Performance.Alive + pathEmpty.Performance.Alive,
                pathAB.Performance.SPl - pathA.Performance.SPl - pathB.Performance.SPl + pathEmpty.Performance.SPl,
                pathAB.Resource.CCr - pathA.Resource.CCr - pathB.Resource.CCr + pathEmpty.Resource.CCr,
                pathAB.Resource.CCard - pathA.Resource.CCard - pathB.Resource.CCard + pathEmpty.Resource.CCard,
                tuple,
                evaluatedViaRealCorePaths);
        }

        /// <summary>
        /// 실제 Core 전투의 동일 초기 상태에서 공식 4경로(∅, A, B, A∪B)를 실행해 H-SYNERGY-01을 계산한다 (PM-F07).
        /// </summary>
        public static HSynergy01Result EvaluateHSynergy01FromCore(
            OfficialCoreSimulator simulator,
            string classId = "NEC",
            string encounterId = "ENC.F1.N1",
            int crystalBudget = 3,
            long runSeed = 2026L,
            int battleSeed = 2026)
        {
            if (simulator == null) throw new ArgumentNullException(nameof(simulator));
            var probe = simulator.OpenBattle(new OfficialBattleSimRequest { ClassId = classId, EncounterId = encounterId, RunSeed = runSeed, BattleSeed = battleSeed });
            var snap = probe.CaptureState();
            var playableHand = snap.Battle.Hand
                .Where(h => h.Playable)
                .OrderBy(h => h.Cost).ThenBy(h => h.InstanceId)
                .ToArray();

            // 동일 예산(<= crystalBudget) 내에 2장 모두 사용 가능한 실제 공식 카드 쌍 선정
            OfficialSimHandCardView cardA = null, cardB = null;
            for (int i = 0; i < playableHand.Length && cardA == null; i++)
            {
                for (int j = i + 1; j < playableHand.Length; j++)
                {
                    if (playableHand[i].Cost + playableHand[j].Cost <= crystalBudget)
                    {
                        cardA = playableHand[i];
                        cardB = playableHand[j];
                        break;
                    }
                }
            }
            if (cardA == null || cardB == null)
            {
                return new HSynergy01Result("NONE", "NONE", 1, crystalBudget, false, "NO_LEGAL_PAIR_WITHIN_BUDGET_IN_INITIAL_HAND", null, null, null, null, null, null, null, "UNDEFINED", true);
            }

            var pEmpty = RunExactCardSetCorePath(simulator, classId, encounterId, runSeed, battleSeed, 1, Array.Empty<int>(), "core_empty");
            var pA = RunExactCardSetCorePath(simulator, classId, encounterId, runSeed, battleSeed, 1, new[] { cardA.InstanceId }, "core_A");
            var pB = RunExactCardSetCorePath(simulator, classId, encounterId, runSeed, battleSeed, 1, new[] { cardB.InstanceId }, "core_B");
            var pAB = RunExactCardSetCorePath(simulator, classId, encounterId, runSeed, battleSeed, 1, new[] { cardA.InstanceId, cardB.InstanceId }, "core_AB");

            return EvaluateHSynergy01(cardA.CardId, cardB.CardId, 1, crystalBudget, pEmpty, pA, pB, pAB, evaluatedViaRealCorePaths: true);
        }

        private static DlHbeBudgetCandidate RunExactCardSetCorePath(
            OfficialCoreSimulator sim, string classId, string encounterId, long runSeed, int battleSeed,
            int horizon, int[] targetInstanceIds, string pathId)
        {
            var policy = new ExactCardSetTurn1Policy(targetInstanceIds);
            var res = sim.RunBattleWithTelemetry(new OfficialBattleSimRequest
            {
                ClassId = classId,
                EncounterId = encounterId,
                RunSeed = runSeed,
                BattleSeed = battleSeed,
                MaxBattleTurnsSafetyLimit = horizon,
                MaxActionsPerTurnSafetyLimit = 100
            }, policy, out var tel);

            var snap = ExtractCombatHorizonSnapshot(horizon, res, tel?.Battles.FirstOrDefault(), isFrozenCandidate: false);
            bool allPlayed = policy.PlayedAllRequested;
            return new DlHbeBudgetCandidate(
                pathId, horizon,
                isLegalPath: allPlayed && res.Outcome != OfficialSimOutcome.IllegalCommand && res.Outcome != OfficialSimOutcome.SimulationError,
                containsTargetCard: targetInstanceIds.Length > 0,
                performance: snap.Performance,
                resource: new DlHbeResourceVector(policy.CrystalSpent, snap.Resource.CCard),
                auxiliary: snap.Auxiliary);
        }

        private sealed class ExactCardSetTurn1Policy : IOfficialSimulationPolicy
        {
            private readonly int[] _sequence;
            private int _nextIdx;
            public int CrystalSpent { get; private set; }
            public bool PlayedAllRequested => _nextIdx >= _sequence.Length;
            public string PolicyId => "dlhbe-synergy-exact";
            public string PolicyVersion => "1.0";

            public ExactCardSetTurn1Policy(int[] sequence) => _sequence = sequence ?? Array.Empty<int>();
            public void BeginRun(OfficialSimRunContext context) { }
            public void BeginBattle(OfficialSimBattleContext context) { _nextIdx = 0; CrystalSpent = 0; }

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands)
            {
                var nonForfeit = legalCommands.Where(c => c.Kind != OfficialSimCommandKind.Forfeit).ToArray();
                if (state.Battle != null && state.Battle.Turn == 1 && _nextIdx < _sequence.Length)
                {
                    int targetInst = _sequence[_nextIdx];
                    var cmd = nonForfeit.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.PlayCard && c.CardInstanceId == targetInst);
                    if (cmd != null)
                    {
                        var hc = state.Battle.Hand.FirstOrDefault(h => h.InstanceId == targetInst);
                        if (hc != null) CrystalSpent += hc.Cost;
                        _nextIdx++;
                        return cmd;
                    }
                }
                return nonForfeit.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.EndTurn) ?? nonForfeit[0];
            }
        }

        // ---------- Gate 3: H-SYNERGY-02 ----------

        public static HSynergy02Result EvaluateHSynergy02(OfficialProductCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var effs = catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef)
                .ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            var cards = catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef)
                .OrderBy(r => r.Str("id"), StringComparer.Ordinal).ToArray();

            var costZero = new List<string>();
            var drawPos = new List<string>();
            var crystalPos = new List<string>();
            var loopRisk = new List<string>();
            var violations = new List<string>();

            foreach (var c in cards)
            {
                string id = c.Str("id");
                int cost = c.Int("cost");
                bool exhaust = c.Bool("exhaust");
                string effId = c.Str("effectId");
                effs.TryGetValue(effId ?? "", out var eff);

                bool isCostZero = cost == 0 && c.Str("kind") != "Curse";
                bool hasDraw = EffectMentionsKind(eff, "Draw");
                bool hasCrystal = EffectMentionsKind(eff, "CrystalGain") || EffectMentionsKind(eff, "CrystalRefund");

                if (isCostZero) costZero.Add(id);
                if (hasDraw) drawPos.Add(id);
                if (hasCrystal) crystalPos.Add(id);
                if (isCostZero && hasDraw && hasCrystal && !exhaust)
                    loopRisk.Add(id);
            }

            foreach (var kv in catalog.Classes)
                if (kv.Value.HandLimit != 10) violations.Add($"CLASS_HAND_LIMIT_MISMATCH:{kv.Key}={kv.Value.HandLimit}");

            return new HSynergy02Result(cards.Length, costZero, drawPos, crystalPos, loopRisk, violations);
        }

        private static bool EffectMentionsKind(DataRow eff, string kindName)
        {
            if (eff == null) return false;
            if (string.Equals(eff.Str("kind"), kindName, StringComparison.Ordinal)) return true;
            if (eff.TryGetRaw("branches", out object br) && br != null)
                return ObjectTreeContainsKind(br, kindName);
            return false;
        }

        private static bool ObjectTreeContainsKind(object node, string kindName)
        {
            if (node == null) return false;
            if (node is string s) return string.Equals(s, kindName, StringComparison.Ordinal);
            if (node is IReadOnlyDictionary<string, object> roDict)
            {
                foreach (var kv in roDict)
                {
                    if ((string.Equals(kv.Key, "kind", StringComparison.Ordinal) || string.Equals(kv.Key, "effectKind", StringComparison.Ordinal))
                        && kv.Value is string ks && string.Equals(ks, kindName, StringComparison.Ordinal))
                        return true;
                    if (ObjectTreeContainsKind(kv.Value, kindName)) return true;
                }
                return false;
            }
            if (node is IDictionary<string, object> dict)
            {
                foreach (var kv in dict)
                {
                    if ((string.Equals(kv.Key, "kind", StringComparison.Ordinal) || string.Equals(kv.Key, "effectKind", StringComparison.Ordinal))
                        && kv.Value is string ks && string.Equals(ks, kindName, StringComparison.Ordinal))
                        return true;
                    if (ObjectTreeContainsKind(kv.Value, kindName)) return true;
                }
                return false;
            }
            if (node is System.Collections.IEnumerable seq)
            {
                foreach (object item in seq)
                    if (ObjectTreeContainsKind(item, kindName)) return true;
            }
            return false;
        }

        // ---------- Gate 4: H-RELIC-01 (PM-F08 적격성 + 획득 층별 잔여 전투 계산) ----------

        public static HRelic01Result EvaluateHRelic01(OfficialProductCatalog catalog, int acquisitionFloor = 1)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            int acqFloor = Math.Max(1, Math.Min(5, acquisitionFloor));
            var effs = catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef)
                .ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            var cards = catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef).ToArray();
            var monstersById = catalog.Raw.Schema.RowsOf(SchemaTableNames.AllyMonsterDef)
                .ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            var enemies = catalog.Combat.Enemies;

            // PM-F08: RD17-N05(철 파편) 적격 카드 선스캔 (RD-21 §14: 스킬 + 함정 TR02 + 몬스터 OnSummon Shield, TurnStart 패시브 제외)
            int n05EligibleCards = 0;
            foreach (var c in cards)
            {
                string kind = c.Str("kind");
                if (kind == "Curse") continue;
                if (kind == "Skill")
                {
                    string eid = c.Str("effectId");
                    if (!string.IsNullOrEmpty(eid) && effs.TryGetValue(eid, out var ef) && EffectMentionsKind(ef, "Shield"))
                        n05EligibleCards++;
                }
                else if (kind == "Monster")
                {
                    string mid = c.Str("monsterId");
                    if (!string.IsNullOrEmpty(mid) && monstersById.TryGetValue(mid, out var mRow))
                    {
                        string meid = mRow.Str("effectId");
                        if (!string.IsNullOrEmpty(meid) && effs.TryGetValue(meid, out var mef)
                            && EffectMentionsKind(mef, "Shield")
                            && !string.Equals(mef.Str("triggerEvent"), "TurnStart", StringComparison.Ordinal))
                        {
                            n05EligibleCards++;
                        }
                    }
                }
            }

            int poisonEnemies = enemies.Count(e => e.AttackEffect != null && e.AttackEffect.Status == StatusType.Poison);
            int cur001Enemies = enemies.Count(e => e.Curse != null && e.Curse.CardId == "CUR_001")
                + catalog.Combat.BossPatterns.Count(bp => bp.Steps.Any(s => s.Curse != null && s.Curse.CardId == "CUR_001"));
            int aoeEnemies = catalog.Combat.BossPatterns.Count(bp => bp.Phase2AreaDamage > 0 || bp.Steps.Any(s => s.AreaDamage > 0));

            // 45노드 맵 기준 획득 층 이후 잔여 전투 수 (층당 5전투, 보스 유물은 해당 층 보스 이후이므로 다음 층부터)
            int remainingCombatsFromStartOfFloor = catalog.MapSlots.Count(s => s.Floor >= acqFloor && (s.Kind == "Battle" || s.Kind == "Elite" || s.Kind == "Boss"));
            int remainingCombatsAfterFloorBoss = catalog.MapSlots.Count(s => s.Floor > acqFloor && (s.Kind == "Battle" || s.Kind == "Elite" || s.Kind == "Boss"));

            var entries = new List<HRelic01Entry>();
            foreach (var r in catalog.Raw.Schema.RowsOf(SchemaTableNames.RelicDef).OrderBy(x => x.Str("id"), StringComparer.Ordinal))
            {
                string id = r.Str("id"), kind = r.Str("kind"), limitScope = r.Str("limitScope");
                int limitCount = r.Int("limitCount");
                string effId = r.Str("effectId");
                effs.TryGetValue(effId ?? "", out var ef);
                string trigger = ef != null ? ef.Str("triggerEvent") : string.Empty;
                string effKind = ef != null ? ef.Str("kind") : string.Empty;
                int amount = ef != null ? ef.Int("amount") : 0;
                if (amount == 0) amount = 1;

                var floors = ReadIntList(r, "eligibleFloors");
                int eligibleCards = id == "RD17-N05" ? n05EligibleCards : cards.Length;
                int eligibleEnemies = id == "RD17-B02" ? poisonEnemies
                    : id == "RD17-B03" ? cur001Enemies
                    : id == "RD17-B04" ? aoeEnemies
                    : enemies.Count;

                int combats = kind == "Starter" ? 25
                    : kind == "Boss" ? remainingCombatsAfterFloorBoss
                    : remainingCombatsFromStartOfFloor;
                int minTriggersPerCombat = (id == "RD17-B02" || id == "RD17-B03" || id == "RD17-B04") ? 0 : 1;
                int maxTriggersPerCombat = string.Equals(limitScope, "Round", StringComparison.Ordinal) ? 5 : Math.Max(1, limitCount);

                entries.Add(new HRelic01Entry(
                    id, kind, floors, limitScope, limitCount, trigger, effKind, amount,
                    eligibleCards, eligibleEnemies, acqFloor, combats,
                    combats * minTriggersPerCombat * amount, combats * maxTriggersPerCombat * amount));
            }

            bool deltaZeroContract = catalog.Raw.Schema.RowsOf(SchemaTableNames.RelicDef)
                .All(r => !string.IsNullOrEmpty(r.Str("successRule")) || r.Str("kind") == "Normal" || r.Str("kind") == "Boss" || r.Str("kind") == "Starter");

            return new HRelic01Result(cards.Length, enemies.Count, true, deltaZeroContract, entries);
        }

        // ---------- Gate 4: H-BUFF-01 ----------

        public static HBuff01Result EvaluateHBuff01(OfficialProductCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var byFloor = catalog.MapSlots.GroupBy(s => s.Floor)
                .ToDictionary(g => g.Key, g => g.OrderBy(s => s.Position).ToArray());

            var exposures = new List<HBuff01NodeExposure>(catalog.MapSlots.Count);
            foreach (var slot in catalog.MapSlots.OrderBy(s => s.Floor).ThenBy(s => s.Position))
            {
                var floorSlots = byFloor[slot.Floor];
                int c1 = CountCombatsInWindow(floorSlots, slot.Position, 1);
                int c2 = CountCombatsInWindow(floorSlots, slot.Position, 2);
                int c3 = CountCombatsInWindow(floorSlots, slot.Position, 3);
                double expected = (HBuff01Result.Prob1Node * c1) + (HBuff01Result.Prob2Nodes * c2) + (HBuff01Result.Prob3Nodes * c3);
                double zeroProb = (c1 == 0 ? HBuff01Result.Prob1Node : 0.0)
                    + (c2 == 0 ? HBuff01Result.Prob2Nodes : 0.0)
                    + (c3 == 0 ? HBuff01Result.Prob3Nodes : 0.0);
                exposures.Add(new HBuff01NodeExposure(slot.Floor, slot.Position, slot.Kind, c1, c2, c3, expected, zeroProb));
            }
            return new HBuff01Result(catalog.NodeBuffIds, exposures);
        }

        private static int CountCombatsInWindow(OfficialMapSlotDef[] floorSlots, int currentPosition, int durationNodes)
        {
            int count = 0;
            for (int step = 1; step <= durationNodes; step++)
            {
                var next = floorSlots.FirstOrDefault(s => s.Position == currentPosition + step);
                if (next == null) break;
                if (next.Kind == "Battle" || next.Kind == "Elite" || next.Kind == "Boss") count++;
            }
            return count;
        }

        // ---------- Gate 4: H-CURSE-01 (PM-F08 전투 생성 CUR_001 vs 런 덱 편입 CUR_002~005 구분) ----------

        public static HCurse01Result EvaluateHCurse01(OfficialProductCatalog catalog, int referenceDeckSize = 10, int drawsPerCombat = 15)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var effs = catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef)
                .ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            var curses = catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef)
                .Where(r => r.Str("kind") == "Curse")
                .OrderBy(r => r.Str("id"), StringComparer.Ordinal).ToArray();

            double? handTax = referenceDeckSize > 0 ? 1.0 / referenceDeckSize : (double?)null;
            double? expectedDraws = referenceDeckSize > 0 ? (double)drawsPerCombat / referenceDeckSize : (double?)null;

            var entries = new List<HCurse01Entry>(curses.Length);
            foreach (var c in curses)
            {
                string id = c.Str("id");
                HCurseLifecycleKind lifecycle = string.Equals(id, SchemaInvariants.BattleGeneratedCurseId, StringComparison.Ordinal)
                    ? HCurseLifecycleKind.BattleGeneratedAutoRemoved
                    : HCurseLifecycleKind.RunDeckPermanentUntilRemoved;
                string effId = c.Str("effectId");
                effs.TryGetValue(effId ?? "", out var ef);
                bool isOnDraw = ef != null && string.Equals(ef.Str("triggerEvent"), "OnDraw", StringComparison.Ordinal);
                string onDrawDesc = isOnDraw ? $"{ef.Str("kind")}({ef.Int("amount")},{ef.Str("statusId") ?? "HP"})" : "None";
                entries.Add(new HCurse01Entry(id, lifecycle, onDrawDesc, c.Int("cost"), !isOnDraw, c.Bool("exhaust"), c.Bool("ethereal"), referenceDeckSize, handTax, expectedDraws));
            }
            return new HCurse01Result(entries);
        }

        // ---------- Gate 4: H-FLOOR-01 (PM-F08 Core BattleRewardEconomy 직접 연결: 40/100/180/280/400G, P6 88/164/260/376G) ----------

        public static HFloor01Result EvaluateHFloor01(OfficialProductCatalog catalog, HEncounter01Result enc01 = null)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            enc01 = enc01 ?? EvaluateHEncounter01(catalog);

            var rows = new List<HFloor01Row>(5);
            int cumGold = 0;
            int cumDrafts = 0;
            int cumRelics = 1; // 클래스 고정 시작 유물 1개

            for (int f = 1; f <= 5; f++)
            {
                var floorEncs = enc01.Encounters.Where(e => e.Floor == f).ToArray();
                // RD-21 §16: 층별 평균 편성 HP = 초기 배치 + 대기열 HP 합계 평균 (20.4 / 42.6 / 59.2 / 70.6 / 84.0)
                double meanHp = floorEncs.Average(e => (double)e.TotalHpBasePlusQueue);
                double meanDpt = floorEncs.Average(e => (double)e.InitDpt);

                var boss = catalog.Combat.Enemies.First(e => e.Floor == f && e.Kind == OfficialEnemyKind.Boss);
                var bp = catalog.Combat.BossPatterns.First(p => p.BossId == boss.Id);
                string gimmick = bp.PhaseMode == OfficialBossPhaseMode.TwoPhase
                    ? $"TwoPhase(HP<={bp.PhaseTransitionHpThreshold},AoE={bp.Phase2AreaDamage})"
                    : bp.Steps.Any(s => s.Kind == OfficialBossStepKind.ExecuteAttack)
                        ? "Execute(Steps 3/6/9)"
                        : bp.Steps.Any(s => s.Curse != null)
                            ? "CurseCreation"
                            : bp.Steps.Any(s => !string.IsNullOrEmpty(s.SpawnEnemyId))
                                ? "Summon"
                                : "StatusDirectAttack";

                // P6 상점 도착 골드: 이전 층 누적 확정 골드 + 해당 층 P1(Normal), P2(Normal), P5(Elite) 확정 전투 골드
                bool hasShopAtP6 = catalog.MapSlots.Any(s => s.Floor == f && s.Position == 6 && s.Kind == "Shop");
                int? shopArrivalP6 = hasShopAtP6
                    ? cumGold + (2 * BattleRewardEconomy.GoldFor(BattleRewardKind.Normal, f)) + BattleRewardEconomy.GoldFor(BattleRewardKind.Elite, f)
                    : (int?)null;

                int floorGold = BattleRewardEconomy.FloorBaselineSupply(f);
                cumGold += floorGold;
                cumDrafts += 5;
                cumRelics += 2;

                rows.Add(new HFloor01Row(
                    f, meanHp, meanDpt, boss.Id, boss.Hp, gimmick,
                    floorGold, cumGold, shopArrivalP6, cumDrafts, cumRelics,
                    topUnlockedOnFloor: f >= 3,
                    floorHealRule: f < 5 ? "FloorTransitionFullRestoreAndRest30Pct" : "NoFloorTransitionRestoreRest30PctOnly"));
            }

            return new HFloor01Result(rows);
        }

        // ---------- Gate 4: H-ECON-01 (PM-F08 단일 거래 + 45노드 공식 상점 도착 경제 통합) ----------

        public static HEcon01TransitionResult EvaluateHEcon01(
            int goldBefore, int goldIn, int goldOut, int hpBefore, int maxHp, int healRequested,
            int shopCardsCount, int shopRelicsCount, int shopBuffsCount, int shopRemovesCount,
            OfficialProductCatalog catalog = null)
        {
            int goldAfter = goldBefore + goldIn - goldOut;
            var (actualHeal, _) = ComputeActualHeal(hpBefore, maxHp, healRequested);
            int hpAfter = Math.Min(maxHp, hpBefore + actualHeal);
            int shopTotalCost =
                (HEcon01TransitionResult.ShopCardPrice * shopCardsCount)
                + (HEcon01TransitionResult.ShopRelicPrice * shopRelicsCount)
                + (HEcon01TransitionResult.ShopBuffPrice * shopBuffsCount)
                + (HEcon01TransitionResult.ShopRemovePrice * shopRemovesCount);

            var arrivals = new List<HEcon01ShopArrivalCheck>();
            int total45Gold = 0;
            if (catalog != null)
            {
                var floorCurve = EvaluateHFloor01(catalog);
                total45Gold = floorCurve.Floors.Last().CumulativeGoldEstimate;
                foreach (var fl in floorCurve.Floors)
                    if (fl.ShopArrivalGoldP6.HasValue) arrivals.Add(new HEcon01ShopArrivalCheck(fl.Floor, fl.ShopArrivalGoldP6.Value));
            }
            else
            {
                int cum = 0;
                for (int f = 1; f <= 5; f++)
                {
                    if (f >= 2)
                        arrivals.Add(new HEcon01ShopArrivalCheck(f, cum + 2 * BattleRewardEconomy.GoldFor(BattleRewardKind.Normal, f) + BattleRewardEconomy.GoldFor(BattleRewardKind.Elite, f)));
                    cum += BattleRewardEconomy.FloorBaselineSupply(f);
                }
                total45Gold = cum;
            }

            return new HEcon01TransitionResult(
                goldBefore, goldIn, goldOut, goldAfter, hpBefore, maxHp, healRequested, actualHeal, hpAfter,
                shopTotalCost, total45Gold, arrivals);
        }

        // ---------- Gate 5: H-RUN-01 & Legacy B/E/P Reference ----------

        public static HRun01Result EvaluateHRun01(OfficialStatisticsReport statsReport, CrnComparisonReport primaryCrnReport = null)
        {
            bool officialFullScale = statsReport != null && statsReport.IsOfficialLargeScaleMeasurement && statsReport.Population.IsMeasurementValid;
            bool humanDone = statsReport != null && statsReport.IncludesHumanPlaytest;

            DlHbeGateExecutionStatus status;
            string note;
            if (statsReport == null)
            {
                status = DlHbeGateExecutionStatus.OfficialMeasurementPending;
                note = "Gate 5 H-RUN-01 calculator implemented; awaiting official large-scale run measurement and human playtest.";
            }
            else if (!statsReport.Population.IsMeasurementValid)
            {
                status = DlHbeGateExecutionStatus.UncomputableOrFailed;
                note = "Measurement invalid due to error/rejection/missing/duplicate/unplanned/fixture/TCR-1 mismatch.";
            }
            else if (!officialFullScale)
            {
                status = DlHbeGateExecutionStatus.OfficialMeasurementPending;
                note = "Functional simulation integration verified; official 60,000-run balance measurement and human playtest remain pending downstream tasks.";
            }
            else if (!humanDone)
            {
                status = DlHbeGateExecutionStatus.HumanPlaytestPending;
                note = "Official automated measurement completed; human playtest and fun evaluation remain pending.";
            }
            else
            {
                status = DlHbeGateExecutionStatus.FunctionallyVerified;
                note = "Both automated measurement and human playtest inputs present.";
            }

            return new HRun01Result(statsReport, primaryCrnReport, status, officialFullScale, humanDone, note);
        }

        public static LegacyBepReferenceScore ComputeLegacyBepReference(string cardId, double baseValue, int crystalCost, double efficiencyWeight = 1.0)
        {
            double? e = crystalCost > 0 ? baseValue / crystalCost : (double?)null;
            double? p = e.HasValue ? e.Value * efficiencyWeight : (double?)null;
            return new LegacyBepReferenceScore(cardId, baseValue, e, p);
        }

        // ---------- 전체 17산식·5Gate 통합 평가 보고 (PM-F06~F08 실제 Core 경로) ----------

        public static DlHbeFullEvaluationReport EvaluateAllStaticGates(
            OfficialProductCatalog catalog,
            OfficialCoreSimulator simulator = null,
            OfficialStatisticsReport optionalGate5Stats = null,
            CrnComparisonReport optionalCrn = null)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var sim = simulator ?? new OfficialCoreSimulator(catalog);

            var stat01 = EvaluateHStat01(catalog);
            var stat02 = EvaluateHStat02(catalog);
            var combat01 = EvaluateHCombat01(sim, "NEC", "ENC.F1.N1", OfficialStrategyPolicies.CreateTempo(catalog), 2026L, 2026);
            var effect01 = EvaluateHEffect01(
                new DamageRequest { BaseDamage = 10, Multiplier = 1.0, TargetDef = 2 },
                new DamageRequest { BaseDamage = 0, Multiplier = 1.0, TargetDef = 0 },
                new DamageRequest { BaseDamage = 6, Multiplier = 1.0, TargetDef = 1 },
                4, 10, 6, 20, 15, 75, 80, 10, 5, 3, 4, 3);
            var class01 = EvaluateHClass01(catalog, sim);
            var enemy01 = EvaluateHEnemy01(catalog, stat01);
            var boss01 = EvaluateHBoss01(catalog);
            var enc01 = EvaluateHEncounter01(catalog);

            // PM-F07: SAMPLE_CARD/수동 숫자 제거 -> 실제 Core BattleContext 경로 실행
            var budget01 = EvaluateHBudget01FromCore(sim, "NEC", "ENC.F1.N1", 3, 2026L, 2026);
            var syn01 = EvaluateHSynergy01FromCore(sim, "NEC", "ENC.F1.N1", 3, 2026L, 2026);
            var syn02 = EvaluateHSynergy02(catalog);

            var relic01 = EvaluateHRelic01(catalog, acquisitionFloor: 1);
            var buff01 = EvaluateHBuff01(catalog);
            var curse01 = EvaluateHCurse01(catalog);
            var floor01 = EvaluateHFloor01(catalog, enc01);
            var econ01 = EvaluateHEcon01(88, 0, 85, 60, 80, 24, 0, 1, 1, 0, catalog);
            var run01 = EvaluateHRun01(optionalGate5Stats, optionalCrn);

            var gates = new[]
            {
                new DlHbeGateSummary(DlHbeGateId.G1, new[] { "H-STAT-01", "H-STAT-02" }, DlHbeGateExecutionStatus.Implemented, DlHbeGateExecutionStatus.StaticEvaluationCompleted, "100 allies x 25 real enemies = 2,500 pairs + E51 F-1 reference evaluated."),
                new DlHbeGateSummary(DlHbeGateId.G2, new[] { "H-COMBAT-01", "H-EFFECT-01", "H-CLASS-01", "H-ENEMY-01", "H-BOSS-01", "H-ENCOUNTER-01" }, DlHbeGateExecutionStatus.Implemented, DlHbeGateExecutionStatus.StaticEvaluationCompleted, "Core BattleContext/Observer P*(D_off,K,S_def,Alive,S_pl), 4-class live gimmicks, 25 enemies, 5 bosses, 25 encounters evaluated."),
                new DlHbeGateSummary(DlHbeGateId.G3, new[] { "H-BUDGET-01", "H-SYNERGY-01", "H-SYNERGY-02" }, DlHbeGateExecutionStatus.Implemented, DlHbeGateExecutionStatus.StaticEvaluationCompleted, "Real Core allow/ban 7D Pareto, real Core 4-path synergy, 192-card loop/cap audit evaluated."),
                new DlHbeGateSummary(DlHbeGateId.G4, new[] { "H-RELIC-01", "H-BUFF-01", "H-CURSE-01", "H-FLOOR-01", "H-ECON-01" }, DlHbeGateExecutionStatus.Implemented, DlHbeGateExecutionStatus.StaticEvaluationCompleted, "16 relics, 3 node buffs x 45 nodes, 5 curses lifecycle, 5-floor E3 + BattleRewardEconomy (40..400G, P6 88..376G) evaluated."),
                new DlHbeGateSummary(DlHbeGateId.G5, new[] { "H-RUN-01" }, DlHbeGateExecutionStatus.Implemented, run01.Gate5Status, run01.StatusNote)
            };

            return new DlHbeFullEvaluationReport(
                catalog.ContentFingerprint, OfficialFormulaCatalog, gates,
                stat01, stat02, combat01, effect01, class01, enemy01, boss01, enc01,
                budget01, syn01, syn02, relic01, buff01, curse01, floor01, econ01, run01);
        }

        // ---------- PM-F09: 17산식·5Gate 전체 상세 결정적 JSON 직렬화 ----------

        public static string ToCanonicalJson(DlHbeFullEvaluationReport report)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));
            using (var ms = new MemoryStream())
            {
                using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
                {
                    w.WriteStartObject();
                    w.WriteString("schemaVersion", report.SchemaVersion);
                    w.WriteString("contentFingerprint", report.ContentFingerprint);
                    w.WriteBoolean("isStaticEvaluation", report.IsStaticEvaluation);
                    w.WriteBoolean("representsActualProductWinRate", report.RepresentsActualProductWinRate);
                    w.WriteNumber("formulaCount", report.FormulaCatalog.Count);
                    w.WriteNumber("gateCount", report.Gates.Count);

                    w.WritePropertyName("gates");
                    w.WriteStartArray();
                    foreach (var g in report.Gates)
                    {
                        w.WriteStartObject();
                        w.WriteString("gate", g.Gate.ToString());
                        w.WriteString("implementationStatus", g.ImplementationStatus.ToString());
                        w.WriteString("evaluationStatus", g.EvaluationStatus.ToString());
                        w.WritePropertyName("formulaIds");
                        w.WriteStartArray();
                        foreach (string fid in g.FormulaIds) w.WriteStringValue(fid);
                        w.WriteEndArray();
                        w.WriteString("note", g.Note);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();

                    // 17개 산식 상세 결과 전체 포함 (PM-F09)
                    w.WritePropertyName("formulas");
                    w.WriteStartObject();

                    // 1. H-STAT-01
                    w.WritePropertyName("H-STAT-01");
                    w.WriteStartObject();
                    w.WriteNumber("allyCount", report.HStat01.AllyCount);
                    w.WriteNumber("enemyCount", report.HStat01.EnemyCount);
                    w.WriteNumber("pairCount", report.HStat01.PairCount);
                    w.WriteBoolean("usesRealOfficialEnemiesOnly", report.HStat01.UsesRealOfficialEnemiesOnly);
                    w.WriteEndObject();

                    // 2. H-STAT-02
                    w.WritePropertyName("H-STAT-02");
                    w.WriteStartObject();
                    w.WriteNumber("evaluatedRowCount", report.HStat02.EvaluatedRowCount);
                    w.WriteNumber("minDamage1OutLockedPairs", report.HStat02.MinDamage1OutLockedPairs);
                    w.WriteNumber("minDamage1InLockedPairs", report.HStat02.MinDamage1InLockedPairs);
                    w.WriteNumber("realEnemyDominanceAnomalies", report.HStat02.RealEnemyDominanceAnomalies.Count);
                    w.WriteNumber("realFloor1EnemyDominance", report.HStat02.RealFloor1EnemyDominance.Count);
                    w.WriteNumber("legacyF1E51ReferenceDominance", report.HStat02.LegacyF1ReferenceDominance.Count);
                    w.WriteEndObject();

                    // 3. H-COMBAT-01
                    w.WritePropertyName("H-COMBAT-01");
                    w.WriteStartObject();
                    w.WriteString("classId", report.HCombat01.ClassId);
                    w.WriteString("encounterId", report.HCombat01.EncounterId);
                    w.WriteString("policyId", report.HCombat01.PolicyId);
                    w.WriteNumber("battleSeed", report.HCombat01.BattleSeed);
                    w.WritePropertyName("horizons");
                    w.WriteStartArray();
                    foreach (var hs in report.HCombat01.Horizons)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("horizon", hs.Horizon);
                        w.WriteBoolean("frozenFromEarlyExit", hs.FrozenFromEarlyExit);
                        w.WriteNumber("actualTerminalRound", hs.ActualTerminalRound);
                        w.WriteString("res", hs.Performance.Res.ToString());
                        w.WriteNumber("dOff", hs.Performance.DOff);
                        w.WriteNumber("k", hs.Performance.K);
                        w.WriteNumber("sDef", hs.Performance.SDef);
                        w.WriteNumber("alive", hs.Performance.Alive);
                        w.WriteNumber("sPl", hs.Performance.SPl);
                        w.WriteNumber("cCr", hs.Resource.CCr);
                        w.WriteNumber("cCard", hs.Resource.CCard);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();

                    // 4. H-EFFECT-01
                    w.WritePropertyName("H-EFFECT-01");
                    w.WriteStartObject();
                    w.WriteNumber("normalAttackDamage", report.HEffect01.NormalAttackDamage);
                    w.WriteNumber("counterZeroAtkDamage", report.HEffect01.CounterZeroAtkDamage);
                    w.WriteNumber("counterPositiveAtkDamage", report.HEffect01.CounterPositiveAtkDamage);
                    w.WriteNumber("fixedReflectDamage", report.HEffect01.FixedReflectDamage);
                    w.WriteNumber("shieldAbsorbed", report.HEffect01.ShieldAbsorbed);
                    w.WriteNumber("executionLostHp", report.HEffect01.ExecutionLostHp);
                    w.WriteNumber("actualHeal", report.HEffect01.ActualHeal);
                    w.WriteNumber("cumulativeBurnDamage", report.HEffect01.CumulativeBurnDamage);
                    w.WriteNumber("cumulativePoisonDamage", report.HEffect01.CumulativePoisonDamage);
                    w.WriteEndObject();

                    // 5. H-CLASS-01
                    w.WritePropertyName("H-CLASS-01");
                    w.WriteStartObject();
                    w.WriteNumber("totalFusionRecipes", report.HClass01.TotalFusionRecipes);
                    w.WriteNumber("totalEvolutionPaths", report.HClass01.TotalEvolutionPaths);
                    w.WriteNumber("totalOfficialTraps", report.HClass01.TotalOfficialTraps);
                    w.WritePropertyName("classes");
                    w.WriteStartArray();
                    foreach (var cl in report.HClass01.Classes)
                    {
                        w.WriteStartObject();
                        w.WriteString("classId", cl.ClassId);
                        w.WriteString("startRelicId", cl.StartRelicId);
                        w.WriteBoolean("topC2ContractVerified", cl.TopC2ContractVerified);
                        w.WriteBoolean("coreLiveGimmickVerified", cl.CoreLiveGimmickVerified);
                        w.WriteString("coreLiveGimmickEvidence", cl.CoreLiveGimmickEvidence);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();

                    // 6. H-ENEMY-01
                    w.WritePropertyName("H-ENEMY-01");
                    w.WriteStartObject();
                    w.WriteNumber("enemyCount", report.HEnemy01.Enemies.Count);
                    w.WriteNumber("eliteDeltaCount", report.HEnemy01.EliteDeltas.Count);
                    w.WriteEndObject();

                    // 7. H-BOSS-01
                    w.WritePropertyName("H-BOSS-01");
                    w.WriteStartObject();
                    w.WriteNumber("bossCount", report.HBoss01.Bosses.Count);
                    w.WritePropertyName("bosses");
                    w.WriteStartArray();
                    foreach (var b in report.HBoss01.Bosses)
                    {
                        w.WriteStartObject();
                        w.WriteString("bossId", b.BossId);
                        w.WriteNumber("floor", b.Floor);
                        w.WriteNumber("hp", b.Hp);
                        w.WriteString("phaseMode", b.PhaseMode.ToString());
                        w.WriteNumber("stepCount", b.Steps.Count);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();

                    // 8. H-ENCOUNTER-01
                    w.WritePropertyName("H-ENCOUNTER-01");
                    w.WriteStartObject();
                    w.WriteNumber("encounterCount", report.HEncounter01.Encounters.Count);
                    w.WriteString("r10StallWatchNote", report.HEncounter01.R10StallWatchNote);
                    w.WriteEndObject();

                    // 9. H-BUDGET-01
                    w.WritePropertyName("H-BUDGET-01");
                    w.WriteStartObject();
                    w.WriteString("targetCardId", report.HBudget01.TargetCardId);
                    w.WriteNumber("crystalBudget", report.HBudget01.CrystalBudget);
                    w.WriteBoolean("evaluatedViaRealCorePaths", report.HBudget01.EvaluatedViaRealCorePaths);
                    if (report.HBudget01.HLoss.HasValue) w.WriteNumber("hLoss", report.HBudget01.HLoss.Value); else w.WriteNull("hLoss");
                    if (report.HBudget01.HPay.HasValue) w.WriteNumber("hPay", report.HBudget01.HPay.Value); else w.WriteNull("hPay");
                    w.WriteString("paybackStatus", report.HBudget01.PaybackStatus.ToString());
                    w.WriteBoolean("isExhaustiveSearch", report.HBudget01.IsExhaustiveSearch);
                    w.WriteEndObject();

                    // 10. H-SYNERGY-01
                    w.WritePropertyName("H-SYNERGY-01");
                    w.WriteStartObject();
                    w.WriteString("cardA", report.HSynergy01.CardA);
                    w.WriteString("cardB", report.HSynergy01.CardB);
                    w.WriteBoolean("evaluatedViaRealCorePaths", report.HSynergy01.EvaluatedViaRealCorePaths);
                    w.WriteBoolean("isDefined", report.HSynergy01.IsDefined);
                    w.WriteString("outcomeRankTuple", report.HSynergy01.OutcomeRankTuple);
                    if (report.HSynergy01.InteractionDOff.HasValue) w.WriteNumber("interactionDOff", report.HSynergy01.InteractionDOff.Value); else w.WriteNull("interactionDOff");
                    if (report.HSynergy01.InteractionSDef.HasValue) w.WriteNumber("interactionSDef", report.HSynergy01.InteractionSDef.Value); else w.WriteNull("interactionSDef");
                    w.WriteEndObject();

                    // 11. H-SYNERGY-02
                    w.WritePropertyName("H-SYNERGY-02");
                    w.WriteStartObject();
                    w.WriteNumber("scannedCardCount", report.HSynergy02.ScannedCardCount);
                    w.WriteNumber("costZeroCards", report.HSynergy02.CostZeroCards.Count);
                    w.WriteNumber("staticLoopRiskCandidates", report.HSynergy02.StaticLoopRiskCandidates.Count);
                    w.WriteNumber("runtimeCapViolations", report.HSynergy02.RuntimeCapViolations.Count);
                    w.WriteEndObject();

                    // 12. H-RELIC-01
                    w.WritePropertyName("H-RELIC-01");
                    w.WriteStartObject();
                    w.WriteNumber("relicCount", report.HRelic01.RelicCount);
                    w.WriteNumber("scannedCardCount", report.HRelic01.ScannedCardCount);
                    w.WriteNumber("scannedEnemyCount", report.HRelic01.ScannedEnemyCount);
                    w.WriteBoolean("nbp4OrderVerified", report.HRelic01.Nbp4OrderVerified);
                    w.WriteBoolean("deltaZeroLimitNonConsumptionVerified", report.HRelic01.DeltaZeroLimitNonConsumptionVerified);
                    w.WriteEndObject();

                    // 13. H-BUFF-01
                    w.WritePropertyName("H-BUFF-01");
                    w.WriteStartObject();
                    w.WriteNumber("officialNodeBuffCount", report.HBuff01.OfficialNodeBuffIds.Count);
                    w.WriteNumber("evaluatedNodeCount", report.HBuff01.NodeExposures.Count);
                    w.WriteEndObject();

                    // 14. H-CURSE-01
                    w.WritePropertyName("H-CURSE-01");
                    w.WriteStartObject();
                    w.WriteNumber("curseCount", report.HCurse01.Curses.Count);
                    w.WritePropertyName("curses");
                    w.WriteStartArray();
                    foreach (var c in report.HCurse01.Curses)
                    {
                        w.WriteStartObject();
                        w.WriteString("curseId", c.CurseId);
                        w.WriteString("lifecycleKind", c.LifecycleKind.ToString());
                        w.WriteBoolean("entersPermanentRunDeck", c.EntersPermanentRunDeck);
                        w.WriteBoolean("restPurifyAllowed", c.RestPurifyAllowed);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();

                    // 15. H-FLOOR-01
                    w.WritePropertyName("H-FLOOR-01");
                    w.WriteStartArray();
                    foreach (var f in report.HFloor01.Floors)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("floor", f.Floor);
                        w.WriteNumber("meanEncounterHp", f.MeanEncounterHp);
                        w.WriteNumber("meanInitDpt", f.MeanInitDpt);
                        w.WriteString("bossId", f.BossId);
                        w.WriteNumber("bossHp", f.BossHp);
                        w.WriteNumber("floorConfirmedBattleGold", f.FloorConfirmedBattleGold);
                        w.WriteNumber("cumulativeGold", f.CumulativeGoldEstimate);
                        if (f.ShopArrivalGoldP6.HasValue) w.WriteNumber("shopArrivalGoldP6", f.ShopArrivalGoldP6.Value); else w.WriteNull("shopArrivalGoldP6");
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();

                    // 16. H-ECON-01
                    w.WritePropertyName("H-ECON-01");
                    w.WriteStartObject();
                    w.WriteNumber("total45NodeConfirmedBattleGold", report.HEcon01.Total45NodeConfirmedBattleGold);
                    w.WritePropertyName("officialShopArrivals");
                    w.WriteStartArray();
                    foreach (var a in report.HEcon01.OfficialShopArrivals)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("floor", a.Floor);
                        w.WriteNumber("arrivalGoldP6", a.ArrivalGoldP6);
                        w.WriteBoolean("canBuyRelicAndBuff85G", a.CanBuyRelicAndBuff85G);
                        w.WriteBoolean("canBuyRelicAndRemove90G", a.CanBuyRelicAndRemove90G);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();

                    // 17. H-RUN-01
                    w.WritePropertyName("H-RUN-01");
                    w.WriteStartObject();
                    w.WriteString("gate5Status", report.HRun01.Gate5Status.ToString());
                    w.WriteBoolean("officialFullScaleMeasurementCompleted", report.HRun01.OfficialFullScaleMeasurementCompleted);
                    w.WriteBoolean("humanPlaytestCompleted", report.HRun01.HumanPlaytestCompleted);
                    w.WriteString("statusNote", report.HRun01.StatusNote);
                    w.WriteEndObject();

                    w.WriteEndObject(); // formulas
                    w.WriteEndObject();
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static int CeilDiv(int num, int den) => (num + den - 1) / den;

        private static IReadOnlyList<int> ReadIntList(DataRow row, string key)
        {
            if (row == null || !row.TryGetRaw(key, out object val) || val == null)
                return Array.Empty<int>();
            var list = new List<int>();
            if (val is System.Collections.IEnumerable seq && !(val is string))
            {
                foreach (object item in seq)
                    if (item != null && int.TryParse(item.ToString(), out int n)) list.Add(n);
            }
            return list;
        }
    }
}
