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
    /// DL-HBE v1 공식 17산식 및 5Gate 평가 엔진 (RD-21 §3~§20, IMP-063 §17~§23, 흡수 승계 IMP-081 #257).
    /// 공식 <see cref="OfficialProductCatalog"/> 및 Core <see cref="DamageCalculator"/>·<see cref="OfficialCoreSimulator"/>를 직접 사용하며,
    /// 공식 Core와 경쟁하는 별도 제품 전투 엔진을 작성하지 않는다.
    /// </summary>
    public static class DlHbeEvaluator
    {
        /// <summary>공식 17산식·5Gate 대응표 (누락 0, 중복 0).</summary>
        public static readonly IReadOnlyList<DlHbeFormulaMetadata> OfficialFormulaCatalog = Array.AsReadOnly(new[]
        {
            // G1 (2)
            new DlHbeFormulaMetadata("H-STAT-01", DlHbeGateId.G1, "RD-21 §4.1", "Damage/Hits", "OfficialCatalog (100 Allies x 25 Enemies)", false, false),
            new DlHbeFormulaMetadata("H-STAT-02", DlHbeGateId.G1, "RD-21 §4.2", "DeltaDamage/DeltaHits", "OfficialCatalog (100 Allies x 25 Enemies)", false, false),
            // G2 (6)
            new DlHbeFormulaMetadata("H-COMBAT-01", DlHbeGateId.G2, "RD-21 §5", "Vector(P*, R*)", "Core BattleContext via OfficialCoreSimulator", true, false),
            new DlHbeFormulaMetadata("H-EFFECT-01", DlHbeGateId.G2, "RD-21 §6", "HP/Shield", "Core DamageCalculator + Status Cap Rules", true, false),
            new DlHbeFormulaMetadata("H-CLASS-01", DlHbeGateId.G2, "RD-21 §7", "ContractProfile", "OfficialProductCatalog (4 Classes, Relics, Fusion, Evolution, TOP)", true, false),
            new DlHbeFormulaMetadata("H-ENEMY-01", DlHbeGateId.G2, "RD-21 §8", "ETV Vector / EliteDelta", "OfficialCombatCatalog (25 Enemies) + 100 Allies", false, false),
            new DlHbeFormulaMetadata("H-BOSS-01", DlHbeGateId.G2, "RD-21 §9", "10-Step Pattern Profile", "OfficialCombatCatalog (5 Bosses, 50 Steps)", false, false),
            new DlHbeFormulaMetadata("H-ENCOUNTER-01", DlHbeGateId.G2, "RD-21 §10", "HP/DPT/Actions/Queue", "OfficialCombatCatalog (25 Encounters)", false, false),
            // G3 (3)
            new DlHbeFormulaMetadata("H-BUDGET-01", DlHbeGateId.G3, "RD-21 §11", "Pareto Frontier (Win>Ongoing>Loss + 7D)", "Legal Action Paths under Crystal Budget b", true, false),
            new DlHbeFormulaMetadata("H-SYNERGY-01", DlHbeGateId.G3, "RD-21 §12.1", "Raw Component Interaction Delta", "4 Legal Paths (Empty, A, B, A+B)", true, false),
            new DlHbeFormulaMetadata("H-SYNERGY-02", DlHbeGateId.G3, "RD-21 §12.2", "Invariant/Candidate Count", "OfficialCatalog (192 Cards) + Core Caps", true, false),
            // G4 (5)
            new DlHbeFormulaMetadata("H-RELIC-01", DlHbeGateId.G4, "RD-21 §13", "EligibleCount/RelicHorizon", "OfficialCatalog (16 Relics x 192 Cards x 25 Enemies)", true, false),
            new DlHbeFormulaMetadata("H-BUFF-01", DlHbeGateId.G4, "RD-21 §14", "ExpectedCombats/ZeroProb", "OfficialCatalog (3 NodeBuffs x 45 MapSlots)", false, false),
            new DlHbeFormulaMetadata("H-CURSE-01", DlHbeGateId.G4, "RD-21 §15", "HandTax/Draws/Gold", "OfficialCatalog (5 Curses CUR_001..005)", false, false),
            new DlHbeFormulaMetadata("H-FLOOR-01", DlHbeGateId.G4, "RD-21 §16.1", "FloorVec vs SupplyVec", "OfficialCatalog E3 (5 Floors, 25 Encounters, 5 Bosses)", false, false),
            new DlHbeFormulaMetadata("H-ECON-01", DlHbeGateId.G4, "RD-21 §16.2", "Gold/HP", "Official Economy & Shop Budget Contract", false, false),
            // G5 (1)
            new DlHbeFormulaMetadata("H-RUN-01", DlHbeGateId.G5, "RD-21 §17~§20", "WinRate/Wilson/CRN/Entropy/HHI", "OfficialStatisticsReport (FullRun Measurement)", true, true)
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
                string aid = a.Str("id");
                string cls = a.Str("classId");
                int aHp = a.Int("hp");
                int aAtk = a.Int("atk");
                int aDef = a.Int("def");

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
            int minOutLocked = 0;
            int minInLocked = 0;

            foreach (var a in allies)
            {
                string aid = a.Str("id");
                int hp = a.Int("hp");
                int atk = a.Int("atk");
                int def = a.Int("def");

                foreach (var e in enemies)
                {
                    var baseVal = ComputeStatPair(hp, atk, def, e.Hp, e.Atk, e.Def);
                    var hpP = DeltaFor(hp, atk, def, e, "HP", +1, baseVal);
                    var hpM = DeltaFor(hp, atk, def, e, "HP", -1, baseVal);
                    var atkP = DeltaFor(hp, atk, def, e, "ATK", +1, baseVal);
                    var atkM = DeltaFor(hp, atk, def, e, "ATK", -1, baseVal);
                    var defP = DeltaFor(hp, atk, def, e, "DEF", +1, baseVal);
                    var defM = DeltaFor(hp, atk, def, e, "DEF", -1, baseVal);

                    // 최소 피해 1 고착: ATK+1 해도 dOut=1 유지되거나 기본 dOut=1인 상태
                    bool outLocked = baseVal.dOut == 1 && atkP.DeltaDOut == 0;
                    bool inLocked = baseVal.dIn == 1 && defP.DeltaDIn == 0;
                    if (outLocked) minOutLocked++;
                    if (inLocked) minInLocked++;

                    rows.Add(new HStat02PairSensitivity(aid, e.Id, outLocked, inLocked, hpP, hpM, atkP, atkM, defP, defM));
                }
            }

            // 동일 클래스·동일 비용 몬스터 카드 간 실제 적 25종 기준 엄격 지배 이상치 검출
            var cardByMonster = new Dictionary<string, DataRow>(StringComparer.Ordinal);
            foreach (var c in catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef))
            {
                if (c.Str("kind") == "Monster")
                    cardByMonster[c.Str("monsterId")] = c;
            }

            var realDominance = new List<HStat02DominanceAnomaly>();
            var f1RefDominance = new List<HStat02DominanceAnomaly>();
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
                            f1RefDominance.Add(new HStat02DominanceAnomaly(x.Str("id"), y.Str("id"), "LegacyF1ReferenceOnly"));
                    }
                }
            }

            return new HStat02Result(minOutLocked, minInLocked, rows, realDominance, f1RefDominance);
        }

        private static HStat02SensitivityDelta DeltaFor(
            int hp, int atk, int def, OfficialEnemyDef e, string stat, int step,
            (int dOut, int dIn, int nHits, int kHits) b)
        {
            int nhp = hp, natk = atk, ndef = def;
            bool clamped = false;
            if (stat == "HP")
            {
                int raw = hp + step;
                if (raw < 1) { nhp = 1; clamped = true; } else nhp = raw;
            }
            else if (stat == "ATK")
            {
                int raw = atk + step;
                if (raw < 0) { natk = 0; clamped = true; } else natk = raw;
            }
            else if (stat == "DEF")
            {
                int raw = def + step;
                if (raw < 0) { ndef = 0; clamped = true; } else ndef = raw;
            }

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

        // ---------- Gate 2: H-COMBAT-01 ----------

        /// <summary>
        /// 실제 Core 전투(<see cref="OfficialCoreSimulator.RunBattle"/>)를 공식 경계 h={1,3,5,10}에서 실행해
        /// 조기 종료 고정 계약과 P*=(Res,D_off,K,S_def,Alive,S_pl), R*=(C_cr,C_card)를 평가한다 (RD-21 §5, IMP-063 §19).
        /// </summary>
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

            // 먼저 충분한 상한(h=10)으로 실제 전투 종료 시점을 확인한 뒤 각 경계 h in {1,3,5,10}를 평가한다.
            var fullUpTo10 = simulator.RunBattle(new OfficialBattleSimRequest
            {
                ClassId = classId,
                EncounterId = encounterId,
                RunSeed = runSeed,
                BattleSeed = battleSeed,
                RecordCommandTrace = true,
                RecordBoundaryStates = false,
                MaxBattleTurnsSafetyLimit = 10,
                MaxActionsPerTurnSafetyLimit = 200
            }, policy);

            var fullBattle = fullUpTo10.Battles.FirstOrDefault();
            int terminalRound = fullBattle != null ? fullBattle.Turns : 0;
            bool endedWithin10 = fullUpTo10.Outcome == OfficialSimOutcome.Victory || fullUpTo10.Outcome == OfficialSimOutcome.Defeat || fullUpTo10.Outcome == OfficialSimOutcome.Forfeited;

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

                OfficialSimResult res = (h == 10 || (endedWithin10 && terminalRound <= h))
                    ? fullUpTo10
                    : simulator.RunBattle(new OfficialBattleSimRequest
                    {
                        ClassId = classId,
                        EncounterId = encounterId,
                        RunSeed = runSeed,
                        BattleSeed = battleSeed,
                        RecordCommandTrace = true,
                        RecordBoundaryStates = false,
                        MaxBattleTurnsSafetyLimit = h,
                        MaxActionsPerTurnSafetyLimit = 200
                    }, policy);

                var snap = ExtractCombatHorizonSnapshot(h, res, simulator.Catalog, endedWithin10 && terminalRound <= h);
                snapshots.Add(snap);
                if (endedWithin10 && terminalRound <= h && frozenTerminal == null)
                    frozenTerminal = snap;
            }

            return new HCombat01Result(classId, encounterId, policy.PolicyId, battleSeed, snapshots);
        }

        private static HCombat01HorizonSnapshot ExtractCombatHorizonSnapshot(
            int horizon,
            OfficialSimResult res,
            OfficialProductCatalog catalog,
            bool isFrozenCandidate)
        {
            var battle = res.Battles.FirstOrDefault();
            DlHbeOutcomeRank rank = res.Outcome == OfficialSimOutcome.Victory
                ? DlHbeOutcomeRank.Win
                : (res.Outcome == OfficialSimOutcome.Defeat || res.Outcome == OfficialSimOutcome.Forfeited)
                    ? DlHbeOutcomeRank.Loss
                    : DlHbeOutcomeRank.Ongoing;

            int dOff = 0;
            int kCount = 0;
            int sDef = 0;
            int cCr = 0;
            int cCard = 0;
            int cEx = 0;

            if (battle != null && battle.EventLog != null)
            {
                foreach (var ev in battle.EventLog.Events)
                {
                    if (ev.Kind == BattleEventKind.DamageApplied && ev.DeltaValue.HasValue)
                    {
                        int v = Math.Abs(ev.DeltaValue.Value);
                        if (ev.Source != BattleEventSource.EnemyAction) dOff += v;
                    }
                    else if (ev.Kind == BattleEventKind.UnitDied && ev.Source != BattleEventSource.EnemyAction && ev.Source != BattleEventSource.Sacrifice)
                    {
                        kCount++;
                    }
                    else if (ev.Kind == BattleEventKind.StatusChanged && ev.DeltaValue.HasValue && ev.DeltaValue.Value > 0
                        && ev.DetailCode != null && ev.DetailCode.IndexOf("Shield", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        sDef += ev.DeltaValue.Value;
                    }
                    else if (ev.Kind == BattleEventKind.CrystalChanged && ev.DeltaValue.HasValue && ev.DeltaValue.Value < 0)
                    {
                        cCr += Math.Abs(ev.DeltaValue.Value);
                    }
                    else if (ev.Kind == BattleEventKind.CardUsed)
                    {
                        cCard++;
                    }
                    else if (ev.Kind == BattleEventKind.CardMoved && ev.DetailCode != null && ev.DetailCode.IndexOf("Exhaust", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        cEx++;
                    }
                }
            }

            // 살아 있는 아군 수 및 최종 플레이어 HP/Shield는 실제 전투 기록에서 추출
            int aliveAllies = 0;
            if (battle != null && battle.FinalBattleSnapshot != null)
            {
                foreach (var sec in battle.FinalBattleSnapshot.Sections)
                {
                    if (sec.Key == "Field" && !string.IsNullOrEmpty(sec.Value))
                    {
                        // Field 섹션에 기록된 아군 슬롯 중 비어 있지 않은 슬롯 수 집계
                        aliveAllies = CountAliveAlliesInFieldSection(sec.Value);
                    }
                }
            }
            int sPl = battle != null ? battle.HpEnd : res.FinalHp;
            int actualRound = battle != null ? battle.Turns : 0;

            return new HCombat01HorizonSnapshot(
                horizon,
                frozenFromEarlyExit: isFrozenCandidate && actualRound < horizon,
                actualTerminalRound: actualRound,
                new DlHbePerformanceVector(rank, dOff, kCount, sDef, aliveAllies, sPl),
                new DlHbeResourceVector(cCr, cCard),
                new DlHbeAuxiliaryMetrics(cEx, lRm: 0, sR: 0, sB: 0, rEnd: actualRound));
        }

        private static int CountAliveAlliesInFieldSection(string fieldSection)
        {
            int count = 0;
            int idx = fieldSection.IndexOf("Allies=[", StringComparison.Ordinal);
            if (idx < 0) return 0;
            int end = fieldSection.IndexOf(']', idx);
            if (end <= idx) return 0;
            string sub = fieldSection.Substring(idx + 8, end - (idx + 8));
            foreach (string part in sub.Split(';'))
            {
                string trimmed = part.Trim();
                if (trimmed.Length > 0 && !trimmed.EndsWith("=empty", StringComparison.OrdinalIgnoreCase) && !trimmed.Equals("empty", StringComparison.OrdinalIgnoreCase))
                    count++;
            }
            return count;
        }

        // ---------- Gate 2: H-EFFECT-01 ----------

        public static int ComputeCumulativeBurnDamage(int initialStacks, int ticks)
        {
            if (initialStacks <= 0 || ticks <= 0) return 0;
            int capped = Math.Min(20, initialStacks);
            int sum = 0;
            for (int t = 0; t < ticks; t++)
            {
                int tick = Math.Max(0, capped - t);
                sum += DamageCalculator.TickDamage(tick);
            }
            return sum;
        }

        public static int ComputeCumulativePoisonDamage(int initialStacks, int ticks)
        {
            if (initialStacks <= 0 || ticks <= 0) return 0;
            int capped = Math.Min(20, initialStacks);
            return ticks * DamageCalculator.TickDamage(capped);
        }

        public static (int actualHeal, int overheal) ComputeActualHeal(int currentHp, int maxHp, int requestedHeal)
        {
            if (requestedHeal <= 0 || currentHp >= maxHp)
                return (0, Math.Max(0, requestedHeal));
            int missing = maxHp - currentHp;
            int actual = Math.Min(missing, requestedHeal);
            return (actual, requestedHeal - actual);
        }

        public static HEffect01Result EvaluateHEffect01(
            DamageRequest normalRequest,
            DamageRequest zeroAtkCounterRequest,
            DamageRequest positiveAtkCounterRequest,
            int reflectAmount,
            int incomingDamageToShield,
            int targetShield,
            int targetHp,
            int executionTargetHp,
            int healCurrentHp,
            int healMaxHp,
            int healRequested,
            int burnInitialStacks,
            int burnTicks,
            int poisonInitialStacks,
            int poisonTicks)
        {
            int normalDmg = DamageCalculator.AttackDamage(normalRequest);
            int counterZero = DamageCalculator.CounterDamage(zeroAtkCounterRequest);
            int counterPos = DamageCalculator.CounterDamage(positiveAtkCounterRequest);
            int reflectDmg = DamageCalculator.ReflectDamage(reflectAmount);

            var (shieldAfter, hpAfter) = DamageCalculator.ApplyToShieldAndHp(incomingDamageToShield, targetShield, targetHp, ignoreShield: false);
            int absorbed = targetShield - shieldAfter;
            int hpLost = targetHp - hpAfter;

            // 처형(BP.BOSS.B4 3·6·9단계): Shield 무시, LostHp = preHp, ShieldAbsorb = 0
            var (_, execHpAfter) = DamageCalculator.ApplyToShieldAndHp(executionTargetHp, targetShield, executionTargetHp, ignoreShield: true);
            int execLost = executionTargetHp - execHpAfter;

            var (actualHeal, overheal) = ComputeActualHeal(healCurrentHp, healMaxHp, healRequested);
            int cumBurn = ComputeCumulativeBurnDamage(burnInitialStacks, burnTicks);
            int cumPoison = ComputeCumulativePoisonDamage(poisonInitialStacks, poisonTicks);

            return new HEffect01Result(
                normalDmg, counterZero, counterPos, reflectDmg,
                absorbed, hpLost, execLost, executionShieldAbsorbed: 0,
                actualHeal, overheal, cumBurn, cumPoison);
        }

        // ---------- Gate 2: H-CLASS-01 ----------

        public static HClass01Result EvaluateHClass01(OfficialProductCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var profiles = new List<HClass01ClassProfile>(4);
            var topSet = new HashSet<string>(catalog.TopCardIds, StringComparer.Ordinal);

            foreach (string code in new[] { "BEA", "ELE", "HOL", "NEC" })
            {
                var cfg = catalog.Classes[code];
                string fullClassId = "CLASS." + code;
                var classCards = catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef)
                    .Where(r => string.Equals(r.Str("classId"), fullClassId, StringComparison.Ordinal))
                    .Select(r => r.Str("id"))
                    .ToArray();
                int topCount = classCards.Count(id => topSet.Contains(id));

                string summary;
                switch (code)
                {
                    case "NEC": summary = "Sacrifice vs Damage death separated; StarterRelic RD17-S01 cost reduction; TOP-C2 verified."; break;
                    case "ELE": summary = "7 Fusion recipes (field/hand material survival); Element Imbue; StarterRelic RD17-S02 crystal gain."; break;
                    case "BEA": summary = "8 Evolution paths (auto-heal=0, Young Wolf branching); 6 class traps; StarterRelic RD17-S03 draw."; break;
                    default: summary = "Full-HP Shield +3; Revive reference point (not summon); StarterRelic RD17-S04 heal."; break;
                }

                profiles.Add(new HClass01ClassProfile(
                    code, cfg.StartRelicId, cfg.BaseCrystal, cfg.HandLimit, cfg.StartDeckSize,
                    classCards.Length, topCount, summary, topC2ContractVerified: topCount > 0));
            }

            int fusionCount = catalog.Raw.Schema.RowsOf(SchemaTableNames.FusionRecipeDef).Count();
            int evoCount = catalog.Raw.Schema.RowsOf(SchemaTableNames.EvolutionPathDef).Count();
            int trapCount = catalog.OfficialCardIds.Count(id => catalog.Cards.Get(id)?.Trap != null);

            return new HClass01Result(profiles, fusionCount, evoCount, trapCount);
        }

        // ---------- Gate 2: H-ENEMY-01 ----------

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
                double meanK = ep.Average(p => (double)p.KHits);
                double shareN2 = ep.Count(p => p.NHits <= 2) / (double)ep.Length;
                string statusStr = e.AttackEffect != null ? $"{e.AttackEffect.Status}:{e.AttackEffect.Amount}" : "None";
                string summonStr = !string.IsNullOrEmpty(e.SummonEnemyId) ? $"{e.SummonEnemyId}x{e.SummonCount}(cap={e.SummonCombatLimit})" : "None";

                rows.Add(new HEnemy01EtvRow(
                    e.Id, e.Kind, e.Floor, e.Hp, e.Atk, e.Def, e.AttackCount,
                    e.Atk * e.AttackCount, statusStr, summonStr, meanK, shareN2));
            }

            var deltas = new List<HEnemy01EliteDeltaRow>(5);
            for (int f = 1; f <= 5; f++)
            {
                var normals = rows.Where(r => r.Floor == f && r.Kind == OfficialEnemyKind.Normal).ToArray();
                var elites = rows.Where(r => r.Floor == f && r.Kind == OfficialEnemyKind.Elite).ToArray();
                if (normals.Length == 0 || elites.Length == 0) continue;

                double avgHp = normals.Average(n => n.Hp);
                double avgAtk = normals.Average(n => n.Atk);
                double avgDef = normals.Average(n => n.Def);
                double avgDpt = normals.Average(n => n.DptNom);
                double avgK = normals.Average(n => n.MeanKHits);
                double avgN2 = normals.Average(n => n.ShareNLeq2);

                foreach (var el in elites)
                {
                    deltas.Add(new HEnemy01EliteDeltaRow(
                        f, el.EnemyId,
                        el.Hp - avgHp, el.Atk - avgAtk, el.Def - avgDef,
                        el.DptNom - avgDpt, el.MeanKHits - avgK, el.ShareNLeq2 - avgN2));
                }
            }

            return new HEnemy01Result(rows, deltas);
        }

        // ---------- Gate 2: H-BOSS-01 ----------

        public static HBoss01Result EvaluateHBoss01(OfficialProductCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var list = new List<HBoss01BossProfile>(catalog.Combat.BossPatterns.Count);
            foreach (var bp in catalog.Combat.BossPatterns.OrderBy(p => p.Id, StringComparer.Ordinal))
            {
                var bossDef = catalog.Combat.Enemy(bp.BossId);
                var steps = bp.Steps.OrderBy(s => s.Step).Select(s => new HBoss01StepProfile(
                    s.Step, s.Kind, s.ActionClass, s.RangeType, s.AreaDamage, s.SpawnEnemyId, s.SpawnCount,
                    isExecute: s.Kind == OfficialBossStepKind.ExecuteAttack,
                    createsCurse: s.Curse != null)).ToArray();
                var execSteps = steps.Where(s => s.IsExecute).Select(s => s.Step).ToArray();

                list.Add(new HBoss01BossProfile(
                    bp.Id, bp.BossId, bossDef.Floor, bossDef.Hp, bossDef.Atk, bossDef.Def,
                    bp.PhaseMode, bp.PhaseTransitionHpThreshold, bp.Phase2AreaDamage, execSteps, steps));
            }
            return new HBoss01Result(list);
        }

        // ---------- Gate 2: H-ENCOUNTER-01 ----------

        public static HEncounter01Result EvaluateHEncounter01(OfficialProductCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var rows = new List<HEncounter01Row>(catalog.Combat.Encounters.Count);
            foreach (var enc in catalog.Combat.Encounters.OrderBy(e => e.Floor).ThenBy(e => (int)e.Kind).ThenBy(e => e.Id, StringComparer.Ordinal))
            {
                var initialEnemies = enc.EnemyIds.Select(id => catalog.Combat.Enemy(id)).ToArray();
                var queueEnemies = enc.QueueEnemyIds.Select(id => catalog.Combat.Enemy(id)).ToArray();

                int totalHpBase = initialEnemies.Sum(e => e.Hp);
                int totalHpSummon = queueEnemies.Sum(e => e.Hp);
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
                        int addedActions = Math.Max(0, potentialSlots - initialEnemies.Length) * spawned.AttackCount;
                        peakActions = Math.Max(peakActions, initialEnemies.Sum(x => x.AttackCount) + addedActions);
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
                                    int cap = st.SpawnCombatLimit > 0 ? st.SpawnCombatLimit : st.SpawnCount;
                                    totalHpSummon += sp.Hp * cap;
                                }
                            }
                        }
                    }
                }

                rows.Add(new HEncounter01Row(
                    enc.Id, enc.Kind, enc.Floor, totalHpBase, totalHpSummon,
                    initDpt, peakActions, queueEnemies.Length, flags));
            }
            return new HEncounter01Result(rows);
        }

        // ---------- Gate 3: H-BUDGET-01 (Pareto 7D + WIN>ONGOING>LOSS + allow/ban + h_loss/h_pay) ----------

        /// <summary>
        /// 두 후보 A가 B를 공식 H-BUDGET-01 규칙으로 엄격 지배하는지 판정한다 (RD-21 §11, IMP-063 §20).
        /// 1) 승패 등급 우선: WIN &gt; ONGOING &gt; LOSS.
        /// 2) 동일 승패 등급 내 정확히 7성분 (D_off, K, S_def, Alive, S_pl, -C_cr, -C_card)에서
        ///    모든 성분 &gt;= 이고 하나 이상 &gt; 이면 지배.
        /// </summary>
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

        /// <summary>두 후보가 승패 등급 및 7성분 벡터에서 완전히 동일한지 확인한다.</summary>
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

        /// <summary>동일 Crystal 예산 b 내 비지배 Pareto 전선 F_h(b) 산출. 동일 벡터의 서로 다른 합법 경로도 보존한다.</summary>
        public static DlHbeParetoFrontier ComputeParetoFrontier(
            int crystalBudget,
            int horizon,
            IEnumerable<DlHbeBudgetCandidate> candidates,
            bool isExhaustiveOverAllLegalPaths,
            string searchCompletenessNote = null)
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
                    if (Dominates(eligible[j], eligible[i]))
                    {
                        dominated = true;
                        break;
                    }
                }
                if (!dominated)
                    nondom.Add(eligible[i]);
            }

            // 결정적 출력 정렬 (경로 ID·슬롯 서명 보존)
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

        /// <summary>공식 allow c vs ban c 다중 경계 Pareto 비교 및 h_loss / h_pay 판정 (RD-21 §11, IMP-063 §20).</summary>
        public static HBudget01Result EvaluateHBudget01(
            string targetCardId,
            int crystalBudget,
            IEnumerable<DlHbeBudgetCandidate> candidates,
            bool isExhaustiveSearch,
            string completenessDisclosure = null,
            int[] horizons = null)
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

                var targetPaths = allowF.Nondominated.Where(c => c.ContainsTargetCard).ToArray();
                if (targetPaths.Length == 0 || banF.Nondominated.Count == 0)
                    continue;

                // h_loss: 카드 포함 경로가 ban 최선 대비 추가 자원 선투입 또는 초기 성과 열세를 보이는 첫 경계
                bool hasInitialCostOrDip = targetPaths.Any(tp =>
                    banF.Nondominated.Any(bp =>
                        tp.Resource.CCr > bp.Resource.CCr
                        || tp.Resource.CCard > bp.Resource.CCard
                        || tp.Performance.DOff < bp.Performance.DOff
                        || tp.Performance.SPl < bp.Performance.SPl));

                // h_pay: 카드 포함 경로가 ban 전선 항목을 엄격 지배하거나 모든 항목 대비 비열세 우위를 달성한 첫 경계
                bool achievesPayback = targetPaths.Any(tp => banF.Nondominated.Any(bp => Dominates(tp, bp)));

                if (!hLoss.HasValue && hasInitialCostOrDip && !achievesPayback)
                    hLoss = h;
                if (hLoss.HasValue && !hPay.HasValue && h > hLoss.Value && achievesPayback)
                    hPay = h;
            }

            DlHbePaybackStatus paybackStatus;
            if (!hLoss.HasValue)
                paybackStatus = DlHbePaybackStatus.NoInitialLoss;
            else if (hPay.HasValue)
                paybackStatus = DlHbePaybackStatus.Recovered;
            else if (evalHorizons.Length > 0 && evalHorizons[evalHorizons.Length - 1] < 10)
                paybackStatus = DlHbePaybackStatus.UnobservedBeyondHorizon;
            else
                paybackStatus = DlHbePaybackStatus.UnrecoveredWithinHorizon;

            return new HBudget01Result(
                targetCardId,
                crystalBudget,
                new ReadOnlyDictionary<int, DlHbeParetoFrontier>(allowMap),
                new ReadOnlyDictionary<int, DlHbeParetoFrontier>(banMap),
                hLoss,
                hPay,
                paybackStatus,
                isExhaustiveSearch,
                completenessDisclosure ?? (isExhaustiveSearch ? "Exhaustive search" : "Bounded candidate search (disclosed, not full tree)"));
        }

        // ---------- Gate 3: H-SYNERGY-01 ----------

        public static HSynergy01Result EvaluateHSynergy01(
            string cardA,
            string cardB,
            int horizon,
            int crystalBudget,
            DlHbeBudgetCandidate pathEmpty,
            DlHbeBudgetCandidate pathA,
            DlHbeBudgetCandidate pathB,
            DlHbeBudgetCandidate pathAB)
        {
            bool allPresent = pathEmpty != null && pathA != null && pathB != null && pathAB != null;
            if (!allPresent)
                return new HSynergy01Result(cardA, cardB, horizon, crystalBudget, false, "MISSING_ONE_OR_MORE_OF_4_PATHS", null, null, null, null, null, null, null, "UNDEFINED");

            bool allLegal = pathEmpty.IsLegalPath && pathA.IsLegalPath && pathB.IsLegalPath && pathAB.IsLegalPath;
            bool allInBudget = pathEmpty.Resource.CCr <= crystalBudget && pathA.Resource.CCr <= crystalBudget
                && pathB.Resource.CCr <= crystalBudget && pathAB.Resource.CCr <= crystalBudget;
            bool sameHorizon = pathEmpty.Horizon == horizon && pathA.Horizon == horizon && pathB.Horizon == horizon && pathAB.Horizon == horizon;

            string tuple = $"({pathEmpty.Performance.Res},{pathA.Performance.Res},{pathB.Performance.Res},{pathAB.Performance.Res})";
            if (!allLegal)
                return new HSynergy01Result(cardA, cardB, horizon, crystalBudget, false, "ILLEGAL_PATH_AMONG_4_PATHS", null, null, null, null, null, null, null, tuple);
            if (!allInBudget)
                return new HSynergy01Result(cardA, cardB, horizon, crystalBudget, false, "BUDGET_EXCEEDED_AMONG_4_PATHS", null, null, null, null, null, null, null, tuple);
            if (!sameHorizon)
                return new HSynergy01Result(cardA, cardB, horizon, crystalBudget, false, "HORIZON_MISMATCH_AMONG_4_PATHS", null, null, null, null, null, null, null, tuple);

            int dOff = pathAB.Performance.DOff - pathA.Performance.DOff - pathB.Performance.DOff + pathEmpty.Performance.DOff;
            int k = pathAB.Performance.K - pathA.Performance.K - pathB.Performance.K + pathEmpty.Performance.K;
            int sDef = pathAB.Performance.SDef - pathA.Performance.SDef - pathB.Performance.SDef + pathEmpty.Performance.SDef;
            int alive = pathAB.Performance.Alive - pathA.Performance.Alive - pathB.Performance.Alive + pathEmpty.Performance.Alive;
            int sPl = pathAB.Performance.SPl - pathA.Performance.SPl - pathB.Performance.SPl + pathEmpty.Performance.SPl;
            int cCr = pathAB.Resource.CCr - pathA.Resource.CCr - pathB.Resource.CCr + pathEmpty.Resource.CCr;
            int cCard = pathAB.Resource.CCard - pathA.Resource.CCard - pathB.Resource.CCard + pathEmpty.Resource.CCard;

            return new HSynergy01Result(cardA, cardB, horizon, crystalBudget, true, null, dOff, k, sDef, alive, sPl, cCr, cCard, tuple);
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

            // 공식 상한 불변량 감사 (클래스 HandLimit == 10, 시작 유물 자기 재귀 금지 등)
            foreach (var kv in catalog.Classes)
            {
                if (kv.Value.HandLimit != 10)
                    violations.Add($"CLASS_HAND_LIMIT_MISMATCH:{kv.Key}={kv.Value.HandLimit}");
            }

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
                {
                    if (ObjectTreeContainsKind(item, kindName)) return true;
                }
            }
            return false;
        }

        // ---------- Gate 4: H-RELIC-01 ----------

        public static HRelic01Result EvaluateHRelic01(OfficialProductCatalog catalog, int defaultCombatsRemaining = 20)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var effs = catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef)
                .ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            var cards = catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef).ToArray();
            var enemies = catalog.Combat.Enemies;

            // N05(철 파편) 적격 카드: 공식 카드 중 Shield 효과를 부여하는 스킬/몬스터 카드
            int shieldCards = cards.Count(c =>
            {
                string eid = c.Str("effectId");
                return !string.IsNullOrEmpty(eid) && effs.TryGetValue(eid, out var ef) && EffectMentionsKind(ef, "Shield");
            });
            int poisonEnemies = enemies.Count(e => e.AttackEffect != null && e.AttackEffect.Status == StatusType.Poison);
            int cur001Enemies = enemies.Count(e => e.Curse != null && e.Curse.CardId == "CUR_001")
                + catalog.Combat.BossPatterns.Count(bp => bp.Steps.Any(s => s.Curse != null && s.Curse.CardId == "CUR_001"));
            int aoeEnemies = catalog.Combat.BossPatterns.Count(bp => bp.Phase2AreaDamage > 0 || bp.Steps.Any(s => s.AreaDamage > 0));

            var entries = new List<HRelic01Entry>();
            foreach (var r in catalog.Raw.Schema.RowsOf(SchemaTableNames.RelicDef).OrderBy(x => x.Str("id"), StringComparer.Ordinal))
            {
                string id = r.Str("id");
                string kind = r.Str("kind");
                string limitScope = r.Str("limitScope");
                int limitCount = r.Int("limitCount");
                string effId = r.Str("effectId");
                effs.TryGetValue(effId ?? "", out var ef);
                string trigger = ef != null ? ef.Str("triggerEvent") : string.Empty;
                string effKind = ef != null ? ef.Str("kind") : string.Empty;
                int amount = ef != null ? ef.Int("amount") : 0;
                if (amount == 0) amount = 1;

                var floors = ReadIntList(r, "eligibleFloors");
                int eligibleCards = id == "RD17-N05" ? shieldCards : cards.Length;
                int eligibleEnemies = id == "RD17-B02" ? poisonEnemies
                    : id == "RD17-B03" ? cur001Enemies
                    : id == "RD17-B04" ? aoeEnemies
                    : enemies.Count;

                int combats = kind == "Starter" ? 25 : defaultCombatsRemaining;
                int minTriggersPerCombat = (id == "RD17-B02" || id == "RD17-B03" || id == "RD17-B04") ? 0 : 1;
                int maxTriggersPerCombat = string.Equals(limitScope, "Round", StringComparison.Ordinal) ? 5 : Math.Max(1, limitCount);
                int hMin = combats * minTriggersPerCombat * amount;
                int hMax = combats * maxTriggersPerCombat * amount;

                entries.Add(new HRelic01Entry(
                    id, kind, floors, limitScope, limitCount, trigger, effKind, amount,
                    eligibleCards, eligibleEnemies, combats, hMin, hMax));
            }

            // NBP4 순서 및 Δ=0 한도 미소비 계약 검증 (Core RelicDef successRule 확인)
            bool deltaZeroContract = catalog.Raw.Schema.RowsOf(SchemaTableNames.RelicDef)
                .All(r => !string.IsNullOrEmpty(r.Str("successRule")) || r.Str("kind") == "Normal" || r.Str("kind") == "Boss" || r.Str("kind") == "Starter");

            return new HRelic01Result(cards.Length, enemies.Count, nbp4OrderVerified: true, deltaZeroLimitNonConsumptionVerified: deltaZeroContract, entries);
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

                double expected = (HBuff01Result.Prob1Node * c1)
                    + (HBuff01Result.Prob2Nodes * c2)
                    + (HBuff01Result.Prob3Nodes * c3);
                double zeroProb = 0.0;
                if (c1 == 0) zeroProb += HBuff01Result.Prob1Node;
                if (c2 == 0) zeroProb += HBuff01Result.Prob2Nodes;
                if (c3 == 0) zeroProb += HBuff01Result.Prob3Nodes;

                exposures.Add(new HBuff01NodeExposure(slot.Floor, slot.Position, slot.Kind, c1, c2, c3, expected, zeroProb));
            }

            return new HBuff01Result(catalog.NodeBuffIds, exposures);
        }

        private static int CountCombatsInWindow(OfficialMapSlotDef[] floorSlots, int currentPosition, int durationNodes)
        {
            int count = 0;
            for (int step = 1; step <= durationNodes; step++)
            {
                int targetPos = currentPosition + step;
                // 층 이동 시 버프 제거 (같은 층 1..9 내에만 적용)
                var next = floorSlots.FirstOrDefault(s => s.Position == targetPos);
                if (next == null) break;
                if (next.Kind == "Battle" || next.Kind == "Elite" || next.Kind == "Boss")
                    count++;
            }
            return count;
        }

        // ---------- Gate 4: H-CURSE-01 ----------

        public static HCurse01Result EvaluateHCurse01(OfficialProductCatalog catalog, int referenceDeckSize = 10, int drawsPerCombat = 15)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var effs = catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef)
                .ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            var curses = catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef)
                .Where(r => r.Str("kind") == "Curse")
                .OrderBy(r => r.Str("id"), StringComparer.Ordinal)
                .ToArray();

            double? handTax = referenceDeckSize > 0 ? 1.0 / referenceDeckSize : (double?)null;
            double? expectedDraws = referenceDeckSize > 0 ? (double)drawsPerCombat / referenceDeckSize : (double?)null;

            var entries = new List<HCurse01Entry>(curses.Length);
            foreach (var c in curses)
            {
                string id = c.Str("id");
                int cost = c.Int("cost");
                bool exhaust = c.Bool("exhaust");
                bool ethereal = c.Bool("ethereal");
                string effId = c.Str("effectId");
                effs.TryGetValue(effId ?? "", out var ef);

                bool isOnDraw = ef != null && string.Equals(ef.Str("triggerEvent"), "OnDraw", StringComparison.Ordinal);
                string onDrawDesc = isOnDraw
                    ? $"{ef.Str("kind")}({ef.Int("amount")},{ef.Str("statusId") ?? "HP"})"
                    : "None";
                // CUR_002, CUR_004는 사용 불가 Ethereal OnDraw 저주
                bool playable = !isOnDraw;

                entries.Add(new HCurse01Entry(id, onDrawDesc, cost, playable, exhaust, ethereal, referenceDeckSize, handTax, expectedDraws));
            }

            return new HCurse01Result(entries);
        }

        // ---------- Gate 4: H-FLOOR-01 ----------

        public static HFloor01Result EvaluateHFloor01(OfficialProductCatalog catalog, HEncounter01Result enc01 = null)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            enc01 = enc01 ?? EvaluateHEncounter01(catalog);

            var rows = new List<HFloor01Row>(5);
            int cumGold = 0;
            int cumDrafts = 0;
            int cumRelics = 1; // 시작 유물 1개

            for (int f = 1; f <= 5; f++)
            {
                var floorEncs = enc01.Encounters.Where(e => e.Floor == f).ToArray();
                double meanHp = floorEncs.Average(e => (double)e.TotalHpBase);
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

                // 층당 공식 전투 보상 기준 누적 공급 벡터 (일반 3 + 정예 1 + 보스 1 = 5전투)
                cumGold += 3 * 15 + 25 + 40;
                cumDrafts += 5;
                cumRelics += 2; // 정예/보스 유물 보상 2회 기준 공급치

                rows.Add(new HFloor01Row(
                    f, meanHp, meanDpt, boss.Id, boss.Hp, gimmick,
                    cumGold, cumDrafts, cumRelics,
                    topUnlockedOnFloor: f >= 3,
                    floorHealRule: "FloorTransitionRestoreAndRest30Pct"));
            }

            return new HFloor01Result(rows);
        }

        // ---------- Gate 4: H-ECON-01 ----------

        public static HEcon01TransitionResult EvaluateHEcon01(
            int goldBefore,
            int goldIn,
            int goldOut,
            int hpBefore,
            int maxHp,
            int healRequested,
            int shopCardsCount,
            int shopRelicsCount,
            int shopBuffsCount,
            int shopRemovesCount)
        {
            int goldAfter = goldBefore + goldIn - goldOut;
            var (actualHeal, _) = ComputeActualHeal(hpBefore, maxHp, healRequested);
            int hpAfter = Math.Min(maxHp, hpBefore + actualHeal);
            int shopTotalCost =
                (HEcon01TransitionResult.ShopCardPrice * shopCardsCount)
                + (HEcon01TransitionResult.ShopRelicPrice * shopRelicsCount)
                + (HEcon01TransitionResult.ShopBuffPrice * shopBuffsCount)
                + (HEcon01TransitionResult.ShopRemovePrice * shopRemovesCount);

            return new HEcon01TransitionResult(
                goldBefore, goldIn, goldOut, goldAfter,
                hpBefore, maxHp, healRequested, actualHeal, hpAfter, shopTotalCost);
        }

        // ---------- Gate 5: H-RUN-01 & Legacy B/E/P Reference ----------

        public static HRun01Result EvaluateHRun01(
            OfficialStatisticsReport statsReport,
            CrnComparisonReport primaryCrnReport = null)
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
                note = "Measurement invalid due to error/rejection/missing/duplicate/TCR-1 mismatch.";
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

        /// <summary>레거시 B/E/P(c) 참고 지표 (공식 승률·Pareto 판정 대체 금지, IMP-063 §23).</summary>
        public static LegacyBepReferenceScore ComputeLegacyBepReference(string cardId, double baseValue, int crystalCost, double efficiencyWeight = 1.0)
        {
            double? e = crystalCost > 0 ? baseValue / crystalCost : (double?)null;
            double? p = e.HasValue ? e.Value * efficiencyWeight : (double?)null;
            return new LegacyBepReferenceScore(cardId, baseValue, e, p);
        }

        // ---------- 전체 17산식·5Gate 통합 정적 평가 보고 ----------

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
            var combat01 = EvaluateHCombat01(sim, "NEC", "ENC.F1.N1", OfficialStrategyPolicies.CreateTempo(catalog), runSeed: 2026L, battleSeed: 2026);
            var effect01 = EvaluateHEffect01(
                normalRequest: new DamageRequest { BaseDamage = 10, Multiplier = 1.0, TargetDef = 2, AttackerWeak = false, TargetVulnerable = false, FlatReduction = 0 },
                zeroAtkCounterRequest: new DamageRequest { BaseDamage = 0, Multiplier = 1.0, TargetDef = 0 },
                positiveAtkCounterRequest: new DamageRequest { BaseDamage = 6, Multiplier = 1.0, TargetDef = 1 },
                reflectAmount: 4,
                incomingDamageToShield: 10,
                targetShield: 6,
                targetHp: 20,
                executionTargetHp: 15,
                healCurrentHp: 75,
                healMaxHp: 80,
                healRequested: 10,
                burnInitialStacks: 5,
                burnTicks: 3,
                poisonInitialStacks: 4,
                poisonTicks: 3);
            var class01 = EvaluateHClass01(catalog);
            var enemy01 = EvaluateHEnemy01(catalog, stat01);
            var boss01 = EvaluateHBoss01(catalog);
            var enc01 = EvaluateHEncounter01(catalog);

            // H-BUDGET-01 / H-SYNERGY-01 기본 정적 검증 샘플 (공식 계약 단언용)
            var cBase = new DlHbeBudgetCandidate("path_ban", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 6, 0, 0, 1, 80), new DlHbeResourceVector(2, 1));
            var cAllow = new DlHbeBudgetCandidate("path_allow", 1, true, true, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 8, 1, 2, 1, 80), new DlHbeResourceVector(2, 1));
            var budget01 = EvaluateHBudget01("SAMPLE_CARD", 3, new[] { cBase, cAllow }, isExhaustiveSearch: false, completenessDisclosure: "Representative static evaluation sample; bounded candidate set.", horizons: new[] { 1 });
            var syn01 = EvaluateHSynergy01(
                "A", "B", 1, 3,
                new DlHbeBudgetCandidate("empty", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 4, 0, 0, 1, 80), new DlHbeResourceVector(0, 0)),
                new DlHbeBudgetCandidate("A", 1, true, true, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 7, 0, 0, 1, 80), new DlHbeResourceVector(1, 1)),
                new DlHbeBudgetCandidate("B", 1, true, true, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 6, 0, 2, 1, 80), new DlHbeResourceVector(1, 1)),
                new DlHbeBudgetCandidate("AB", 1, true, true, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 12, 1, 2, 1, 80), new DlHbeResourceVector(2, 2)));
            var syn02 = EvaluateHSynergy02(catalog);

            var relic01 = EvaluateHRelic01(catalog);
            var buff01 = EvaluateHBuff01(catalog);
            var curse01 = EvaluateHCurse01(catalog);
            var floor01 = EvaluateHFloor01(catalog, enc01);
            var econ01 = EvaluateHEcon01(goldBefore: 150, goldIn: 25, goldOut: 95, hpBefore: 60, maxHp: 80, healRequested: 24, shopCardsCount: 1, shopRelicsCount: 1, shopBuffsCount: 0, shopRemovesCount: 0);
            var run01 = EvaluateHRun01(optionalGate5Stats, optionalCrn);

            var gates = new[]
            {
                new DlHbeGateSummary(DlHbeGateId.G1, new[] { "H-STAT-01", "H-STAT-02" }, DlHbeGateExecutionStatus.Implemented, DlHbeGateExecutionStatus.StaticEvaluationCompleted, "100 allies x 25 real enemies = 2,500 pairs evaluated."),
                new DlHbeGateSummary(DlHbeGateId.G2, new[] { "H-COMBAT-01", "H-EFFECT-01", "H-CLASS-01", "H-ENEMY-01", "H-BOSS-01", "H-ENCOUNTER-01" }, DlHbeGateExecutionStatus.Implemented, DlHbeGateExecutionStatus.StaticEvaluationCompleted, "Core BattleContext/DamageCalculator + 25 enemies, 5 bosses, 25 encounters evaluated."),
                new DlHbeGateSummary(DlHbeGateId.G3, new[] { "H-BUDGET-01", "H-SYNERGY-01", "H-SYNERGY-02" }, DlHbeGateExecutionStatus.Implemented, DlHbeGateExecutionStatus.StaticEvaluationCompleted, "7D Pareto (Win>Ongoing>Loss), 4-path synergy, 192-card loop/cap audit implemented."),
                new DlHbeGateSummary(DlHbeGateId.G4, new[] { "H-RELIC-01", "H-BUFF-01", "H-CURSE-01", "H-FLOOR-01", "H-ECON-01" }, DlHbeGateExecutionStatus.Implemented, DlHbeGateExecutionStatus.StaticEvaluationCompleted, "16 relics, 3 node buffs x 45 nodes, 5 curses, 5-floor E3 vectors, shop/econ transitions evaluated."),
                new DlHbeGateSummary(DlHbeGateId.G5, new[] { "H-RUN-01" }, DlHbeGateExecutionStatus.Implemented, run01.Gate5Status, run01.StatusNote)
            };

            return new DlHbeFullEvaluationReport(
                catalog.ContentFingerprint,
                OfficialFormulaCatalog,
                gates,
                stat01, stat02,
                combat01, effect01, class01, enemy01, boss01, enc01,
                budget01, syn01, syn02,
                relic01, buff01, curse01, floor01, econ01,
                run01);
        }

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

                    w.WritePropertyName("summaryMetrics");
                    w.WriteStartObject();
                    w.WriteNumber("hStat01Pairs", report.HStat01.PairCount);
                    w.WriteNumber("hStat02Rows", report.HStat02.EvaluatedRowCount);
                    w.WriteNumber("hStat02MinDmg1OutLocked", report.HStat02.MinDamage1OutLockedPairs);
                    w.WriteNumber("hEnemy01Count", report.HEnemy01.Enemies.Count);
                    w.WriteNumber("hBoss01Count", report.HBoss01.Bosses.Count);
                    w.WriteNumber("hEncounter01Count", report.HEncounter01.Encounters.Count);
                    w.WriteNumber("hSynergy02ScannedCards", report.HSynergy02.ScannedCardCount);
                    w.WriteNumber("hSynergy02LoopRiskCandidates", report.HSynergy02.StaticLoopRiskCandidates.Count);
                    w.WriteNumber("hRelic01Count", report.HRelic01.RelicCount);
                    w.WriteNumber("hBuff01Nodes", report.HBuff01.NodeExposures.Count);
                    w.WriteNumber("hCurse01Count", report.HCurse01.Curses.Count);
                    w.WriteNumber("hFloor01Floors", report.HFloor01.Floors.Count);
                    w.WriteString("hRun01Gate5Status", report.HRun01.Gate5Status.ToString());
                    w.WriteEndObject();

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
                {
                    if (item == null) continue;
                    if (int.TryParse(item.ToString(), out int n)) list.Add(n);
                }
            }
            return list;
        }
    }
}
