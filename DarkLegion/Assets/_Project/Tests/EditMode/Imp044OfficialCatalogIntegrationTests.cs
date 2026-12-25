using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-044 전체 콘텐츠 데이터 제품 통합 집중 검증 (TEST-01~TEST-09, T7-40 / FIX-10B).
    /// 실제 생성된 DarkLegion/OfficialCatalog(16종 JSON, 664행)을 OfficialRequired로 로드하고
    /// Core 정의 변환·효과 195종·적25/인카운터25/보스5·특성·융합7·진화8·보상/풀/유물/이벤트/맵·fail-closed를 검증한다.
    /// </summary>
    [TestFixture]
    public class Imp044OfficialCatalogIntegrationTests
    {
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            Assert.Fail("DarkLegion/OfficialCatalog 디렉터리를 찾을 수 없습니다.");
            return null;
        }

        private static string OfficialCatalogDir() => Path.Combine(RepoRoot(), "DarkLegion", "OfficialCatalog");

        private static OfficialProductCatalog LoadProduct() => OfficialProductCatalog.LoadRequired(OfficialCatalogDir());

        private static RunStartProfile UnlockedAllProfile()
        {
            var meta = new MetaSaveDTO();
            meta.UnlockedClasses.Add("NEC");
            meta.UnlockedClasses.Add("ELE");
            meta.UnlockedClasses.Add("BEA");
            meta.UnlockedClasses.Add("HOL");
            return RunStartProfile.FromMeta(meta);
        }

        // ── TEST-01: 공식 카탈로그 16개 논리 테이블·664행·Ordinal 정렬·복수 effectIds ──

        [Test]
        public void Test01_OfficialCatalog_HasExact16Tables_664Rows_OrdinalIds_AndMultiEffectLinks()
        {
            var gate = OfficialCatalogGate.Validate(OfficialCatalogDir(), OfficialCatalogGateMode.OfficialRequired);
            Assert.IsTrue(gate.IsSuccess, gate.Message);
            Assert.IsFalse(gate.OfficialCatalogAbsent);
            Assert.AreEqual(0, gate.Errors.Count);
            Assert.AreEqual(0, gate.Warnings.Count);

            var counts = gate.Catalog.Schema.TableCounts;
            Assert.AreEqual(16, counts.Count);
            Assert.AreEqual(192, counts[SchemaTableNames.CardDef]);
            Assert.AreEqual(100, counts[SchemaTableNames.AllyMonsterDef]);
            Assert.AreEqual(25, counts[SchemaTableNames.EnemyDef]);
            Assert.AreEqual(25, counts[SchemaTableNames.EncounterDef]);
            Assert.AreEqual(5, counts[SchemaTableNames.BossPatternDef]);
            Assert.AreEqual(209, counts[SchemaTableNames.EffectDef]);
            Assert.AreEqual(16, counts[SchemaTableNames.PoolDef]);
            Assert.AreEqual(4, counts[SchemaTableNames.ClassDef]);
            Assert.AreEqual(8, counts[SchemaTableNames.StatusDef]);
            Assert.AreEqual(16, counts[SchemaTableNames.RelicDef]);
            Assert.AreEqual(8, counts[SchemaTableNames.EvolutionPathDef]);
            Assert.AreEqual(7, counts[SchemaTableNames.FusionRecipeDef]);
            Assert.AreEqual(1, counts[SchemaTableNames.FloorEffectDef]);
            Assert.AreEqual(3, counts[SchemaTableNames.NodeBuffDef]);
            Assert.AreEqual(8, counts[SchemaTableNames.EventDef]);
            Assert.AreEqual(45, counts[SchemaTableNames.MapSlotTemplate]);
            Assert.AreEqual(672, counts.Values.Sum());

            foreach (string table in SchemaTableNames.All)
            {
                var ids = gate.Catalog.Schema.RowsOf(table).Select(r => r.Str("id")).ToList();
                var sorted = ids.OrderBy(x => x, StringComparer.Ordinal).ToList();
                CollectionAssert.AreEqual(sorted, ids, $"{table} ID가 서수 정렬되어 있지 않습니다.");
            }

            // GetEffectLinks는 2번째 이후 effectIds도 순서대로 보존해야 한다
            var nm12Links = gate.Catalog.GetEffectLinks(SchemaTableNames.CardDef, "RD15_C_NEC_NM12");
            Assert.AreEqual(2, nm12Links.Count);
            Assert.AreEqual("Sacrifice", nm12Links[0].TargetId);
            Assert.AreEqual("EFF.MON.NEC.NM12", nm12Links[1].TargetId);

            var tp03Links = gate.Catalog.GetEffectLinks(SchemaTableNames.AllyMonsterDef, "RD15_M_BEA_TP03");
            Assert.AreEqual(2, tp03Links.Count);
            Assert.AreEqual("EFF.MON.BEA.TP03.A", tp03Links[0].TargetId);
            Assert.AreEqual("EFF.MON.BEA.TP03.B", tp03Links[1].TargetId);
        }

        // ── TEST-02: CardDef 192, AllyMonsterDef 100, EffectDef 205 전체 바인딩 및 제품 실행 경로 ──

        [Test]
        public void Test02_Cards192_Monsters100_AndAll205EffectsBoundToExactOwners()
        {
            var product = LoadProduct();
            Assert.AreEqual(192, product.OfficialCardIds.Count);
            Assert.AreEqual(90, product.MonsterCardIds.Count);
            Assert.AreEqual(97, product.SkillCardIds.Count);
            Assert.AreEqual(5, product.CurseCardIds.Count);
            Assert.AreEqual(100, product.AllyMonsterIds.Count);

            // 209종 효과 전체 책임 배정 수량 (RD-18 §6.17: 기존 43[시작 유물 4 포함] + IMP-088 47 + IMP-089 30 + IMP-090 45 + IMP-091 34 + IMP-093 10 = 209)
            Assert.AreEqual(209, product.EffectBindings.Count);
            int existing = product.EffectBindings.Count(b => b.ExecutionOwner.StartsWith("Existing(", StringComparison.Ordinal));
            int imp088 = product.EffectBindings.Count(b => b.ExecutionOwner == "IMP-088");
            int imp089 = product.EffectBindings.Count(b => b.ExecutionOwner == "IMP-089");
            int imp090 = product.EffectBindings.Count(b => b.ExecutionOwner == "IMP-090");
            int imp091 = product.EffectBindings.Count(b => b.ExecutionOwner == "IMP-091");
            Assert.AreEqual(43, existing, "기존 실행 책임 43종(시작 유물 4 포함)");
            Assert.AreEqual(47, imp088, "IMP-088 47종");
            Assert.AreEqual(30, imp089, "IMP-089 30종");
            Assert.AreEqual(45, imp090, "IMP-090 45종");
            Assert.AreEqual(34, imp091, "IMP-091 34종");
            int imp093 = product.EffectBindings.Count(b => b.ExecutionOwner == "IMP-093");
            Assert.AreEqual(10, imp093, "IMP-093 함정 10종");
            Assert.AreEqual(209, existing + imp088 + imp089 + imp090 + imp091 + imp093);

            // 모든 공식 스킬 97종이 CardEffects.For(CardDefinition) 또는 FusionRecipeIds로 실행 가능
            foreach (string skillId in product.SkillCardIds)
            {
                var def = product.Cards.Get(skillId);
                Assert.IsNotNull(def, skillId);
                Assert.IsTrue(def.IsFusionCard || CardEffects.For(def) != null, $"공식 스킬 실행기 없음: {skillId}");
            }

            // 공식 저주 CUR_001은 레거시 문자열 핸들러로 대체되지 않고 공식 OfficialCard를 사용
            var cur001 = product.Cards.Get("CUR_001");
            Assert.IsNotNull(cur001.Official);
            Assert.AreNotSame(CardEffects.For("CUR_001"), CardEffects.For(cur001));
            Assert.IsNull(CardEffects.For(product.Cards.Get("CUR_002")), "사용 불가 저주 CUR_002는 플레이 핸들러 null");

            // Rewards.CanResolve 경계: 공식 카드가 CardPool에서 누락되지 않음
            var necSkill = product.Cards.Get("RD15_C_NEC_SK01");
            Assert.IsNotNull(CardEffects.For(necSkill));
            Assert.IsNull(CardEffects.For("RD15_C_NEC_SK01"), "공식 카드 ID는 레거시 문자열 표에 없어야 함");
        }

        // ── TEST-03: 공식 전투 25 인카운터·25 적·5 보스·성전 압박 연속 전투 연결 ──

        [Test]
        public void Test03_OfficialRunBattle_All25Encounters_BossPatterns_AndCrusadePressureCarryOver()
        {
            var product = LoadProduct();
            Assert.AreEqual(25, product.Combat.Enemies.Count);
            Assert.AreEqual(25, product.Combat.Encounters.Count);
            Assert.AreEqual(5, product.Combat.BossPatterns.Count);

            var start = product.TryStartOfficialRun("IMP044-RUN-COMBAT", 4401, "NEC", UnlockedAllProfile());
            Assert.IsTrue(start.Started);
            var run = start.Run;

            // 25개 공식 인카운터 전부 RunBattle.StartOfficial로 정상 진입 및 적/보스 배치 검증
            foreach (var enc in product.Combat.Encounters)
            {
                var ctx = RunBattle.StartOfficial(run, product, enc.Id, seed: 100);
                Assert.AreEqual(enc.EnemyIds.Count, ctx.Enemies.Count, enc.Id);
                Assert.AreEqual(enc.QueueEnemyIds.Count, ctx.EnemyReserveQueueCount, enc.Id);
                Assert.AreSame(product.Cards, ctx.Cards);
                Assert.AreSame(product.Fusion, ctx.Fusion);
                Assert.AreSame(product.Evolutions, ctx.Evolution);
                if (enc.Kind == OfficialEncounterKind.Boss)
                {
                    Assert.IsTrue(ctx.Enemies.Any(e => e.IsBoss), $"보스 독립 슬롯 확인: {enc.Id}");
                }
                ctx.CloseSession();
            }

            // 영혼 감옥 특수 전투: 해당 층 ENC.F{floor}.N3 연결
            run.Floor = 2;
            var special = RunBattle.StartOfficialSpecialEvent(run, product, seed: 202);
            Assert.AreEqual(NodeKind.Battle, special.BattleNodeKind);
            Assert.AreEqual(product.Combat.Encounter("ENC.F2.N3").EnemyIds.Count, special.Enemies.Count);
            special.CloseSession();

            // 성전 압박(FD.CRUSADE_PRESSURE): 4층 전투에서 획득 → 획득 전투에는 미적용, 같은 층 다음 전투 시작 시 Vulnerable 적용
            run.Floor = 4;
            var b1 = RunBattle.StartOfficial(run, product, "ENC.F4.E1", seed: 404);
            Assert.IsFalse(b1.Player.Statuses.Has(StatusType.Vulnerable));
            b1.TryInflictFloorDebuff("FD.CRUSADE_PRESSURE", "IMP044-CRUSADE-CAUSE",
                FloorDebuffEffectKind.BattleStartPlayerVulnerable, value: 1, purifiable: true, applyImmediately: false);
            Assert.IsFalse(b1.Player.Statuses.Has(StatusType.Vulnerable), "획득한 그 전투에는 성전 압박이 즉시 적용되지 않음");
            // 활성·대기 적 전원 격파로 승리 확정
            int safety = 0;
            while (b1.Outcome == BattleOutcome.None && safety++ < 20)
            {
                var alive = b1.Enemies.Where(e => !e.IsDead).ToArray();
                if (alive.Length == 0) break;
                foreach (var e in alive)
                {
                    b1.Queue.EnqueueMain(new DamageAction
                    {
                        Source = b1.Player,
                        Target = e,
                        BaseDamage = e.CurrentHP + 999,
                        IsDirectAttack = false
                    });
                }
                b1.Queue.Process();
                b1.EvaluateOutcome();
            }
            Assert.AreEqual(BattleOutcome.Victory, b1.Outcome);
            RunBattle.Finish(run, b1);
            Assert.IsTrue(run.FloorDebuffs.Any(d => d.DefinitionId == "FD.CRUSADE_PRESSURE"), "승리 정산 후 성전 압박이 런에 반영되어야 함");

            var b2 = RunBattle.StartOfficial(run, product, "ENC.F4.N1", seed: 405);
            TurnFlow.StartPlayerTurn(b2);
            Assert.IsTrue(b2.Player.Statuses.Has(StatusType.Vulnerable), "같은 층 다음 전투 시작 시 성전 압박 Vulnerable 적용");
            b2.CloseSession();
        }

        // ── TEST-04: 공식 몬스터 특성·융합 7·진화 8·EV/SEED/pathId·NativeElement·RK04 HOL 6 ──

        [Test]
        public void Test04_Traits_Fusion7_Evolution8_ElementForms_Taunt_AndRk04Hol6()
        {
            var product = LoadProduct();

            // Fusion 7 + F10 FusionRecipeIds
            Assert.AreEqual(7, product.Fusion.FixedRecipes.Count());
            foreach (string gk in new[] { "RD15_C_ELE_GK01", "RD15_C_ELE_GK02", "RD15_C_ELE_GK03", "RD15_C_ELE_GK04" })
            {
                var def = product.Cards.Get(gk);
                Assert.IsTrue(def.IsFusionCard, gk);
                Assert.IsTrue(def.FusionRecipeIds.Count >= 1, gk);
                foreach (string rid in def.FusionRecipeIds)
                    Assert.IsTrue(product.Fusion.TryGetRecipe(rid, out _, out _, out _), rid);
            }

            // Evolution 8 + SEED + EV01~07 특성 묶기
            Assert.IsTrue(product.Evolutions.CanEvolve("RD15_C_BEA_SM01"));
            Assert.IsTrue(product.Evolutions.RequiresActivation("RD15_C_BEA_SM01"));
            Assert.IsTrue(product.Evolutions.IsBranching("RD15_C_BEA_SM01"));
            Assert.AreEqual(100, product.Evolutions.TotalWeight("RD15_C_BEA_SM01"));
            Assert.IsTrue(product.Cards.Get("RD15_C_BEA_SS01").ActivatesEvolution);
            for (int i = 1; i <= 7; i++)
            {
                string evId = $"RD15_M_BEA_EV0{i}";
                var evDef = product.Cards.Get(evId);
                Assert.IsNotNull(evDef, evId);
                Assert.IsNotNull(evDef.OfficialMonsterTraits, evId);
                Assert.IsTrue(evDef.OfficialMonsterTraits.Traits.Count >= 1, evId);
            }

            // ELE 최하급 원소 정령 4원소 변환표 + 방어형 도발
            var sm01 = product.Cards.Get("RD15_C_ELE_SM01");
            Assert.IsTrue(sm01.TransformsByElement);
            Assert.AreEqual("RD15_C_ELE_NM05", sm01.ElementForms[ElementKind.Fire]);
            Assert.AreEqual("RD15_C_ELE_NM06", sm01.ElementForms[ElementKind.Water]);
            Assert.AreEqual("RD15_C_ELE_NM07", sm01.ElementForms[ElementKind.Wind]);
            Assert.AreEqual("RD15_C_ELE_NM04", sm01.ElementForms[ElementKind.Earth]);
            Assert.AreEqual(ElementKind.Fire, product.Cards.Get("RD15_C_ELE_NM05").NativeElement);
            Assert.IsTrue(product.Cards.Get("RD15_C_ELE_NM14").DefensiveTaunt);
            Assert.IsTrue(product.Cards.Get("RD15_C_ELE_FS02").DefensiveTaunt);
            Assert.IsTrue(product.Cards.Get("RD15_C_ELE_FS05").DefensiveTaunt);

            // NEC 카드 수준 희생 후속 효과 3종 (NM12, NM13, TP03)
            foreach (string cid in new[] { "RD15_C_NEC_NM12", "RD15_C_NEC_NM13", "RD15_C_NEC_TP03" })
            {
                var def = product.Cards.Get(cid);
                Assert.IsNotNull(def.OfficialMonsterTraits, cid);
                Assert.AreEqual(1, def.OfficialMonsterTraits.CardFollowUps.Count, cid);
            }

            // RK04 자기 부활 특성 적격 HOL 6종 연결 확인
            var holExpected = new[] { "RD15_C_HOL_NM10", "RD15_C_HOL_NM11", "RD15_C_HOL_NM14", "RD15_C_HOL_NM15", "RD15_C_HOL_TP01", "RD15_C_HOL_TP03" };
            foreach (string cid in holExpected)
            {
                var def = product.Cards.Get(cid);
                Assert.IsNotNull(def?.OfficialMonsterTraits, cid);
                Assert.IsTrue(def.OfficialMonsterTraits.HasOwnOnReviveTrait, $"RK04 자기 부활 적격 누락: {cid}");
            }
        }

        // ── TEST-05: 공식 런 시작·보상 풀·TOP 제외·유물 12·이벤트 8·맵 45칸 ──

        [Test]
        public void Test05_OfficialRunStart_Pools_Relics12_Events8_Map45_AndOfficialEventFlow()
        {
            var product = LoadProduct();

            // 시작 구성: 4 클래스, HP 80, Crystal 3, 덱 10, NEU 불가
            Assert.AreEqual(4, product.Classes.Count);
            foreach (string cls in new[] { "NEC", "ELE", "BEA", "HOL" })
            {
                var cfg = product.ClassConfig(cls);
                Assert.AreEqual(3, cfg.BaseCrystal);
                Assert.AreEqual(10, cfg.HandLimit);
                Assert.AreEqual(10, cfg.StartDeckSize);
                Assert.AreEqual(10, cfg.StartDeckCardIds.Count);
            }

            var neuBlocked = product.TryStartOfficialRun("IMP044-NEU", 1, "NEU", UnlockedAllProfile());
            Assert.IsFalse(neuBlocked.Started);
            Assert.AreEqual(RunStartStatus.ClassNotPlayable, neuBlocked.Status);

            var necStart = product.TryStartOfficialRun("IMP044-NEC", 4402, "NEC", RunStartProfile.FromMeta(new MetaSaveDTO()));
            Assert.IsTrue(necStart.Started);
            Assert.AreEqual(80, necStart.Run.MaxHp);
            Assert.AreEqual(3, necStart.Run.StartCrystal);
            Assert.AreEqual(10, necStart.Run.Deck.Count);
            Assert.AreEqual(5, necStart.Run.LastFloor);

            // PoolDef 16종: 클래스 풀 32종, TOP 풀 3종, 교집합 0, 토큰/융합/진화/저주 제외
            Assert.AreEqual(16, product.Pools.Count);
            foreach (string cls in new[] { "NEC", "ELE", "BEA", "HOL" })
            {
                var normalCandidates = product.RewardCards.EligibleFor(cls, BattleRewardKind.Normal, 1);
                var boss3Candidates = product.RewardCards.EligibleFor(cls, BattleRewardKind.Boss, 3);
                Assert.AreEqual(cls == "BEA" ? 38 : 32, normalCandidates.Count, cls); // IMP-093: BEA 함정 6
                Assert.AreEqual(3, boss3Candidates.Count, cls);
                CollectionAssert.AreEquivalent(product.Pools["POOL.TOP." + cls], boss3Candidates.Select(c => c.Id).ToList());
                Assert.IsFalse(normalCandidates.Any(c => product.RewardCards.IsTopCard(c.Id)));
            }
            Assert.AreEqual(27, product.RewardCards.EligibleFor("NEC", BattleRewardKind.Boss, 1).Count); // IMP-093: 공용 함정 4
            Assert.AreEqual(0, product.RewardCards.EligibleFor("NEC", BattleRewardKind.Boss, 5).Count);

            // 유물 16종(시작 4 + 일반 8 + 보스 4), 이벤트 8종, 노드 버프 3종, 층 효과 1종, 맵 45칸
            Assert.AreEqual(16, product.Relics.All.Count);
            Assert.AreEqual(8, product.Events.Count);
            Assert.AreEqual(3, product.NodeBuffIds.Count);
            Assert.AreEqual(1, product.FloorEffectIds.Count);
            Assert.AreEqual(45, product.MapSlots.Count);
            Assert.AreEqual(48, RunMapLayout.EnumerateAllowed().Count);

            // OfficialEventFlow가 레거시 data.Events 없이 공식 EventDef·POOL.CLASS.*로 동작
            var run = necStart.Run;
            run.Floor = 1;
            int eventPos = Enumerable.Range(1, 9).First(p => run.Map.KindAt(1, p) == NodeKind.Event);
            run.StageIndex = eventPos - 1;
            var emptyLegacyData = new GameDataLoadResult();
            var entered = OfficialEventFlow.Enter(run, emptyLegacyData, run.RunId, run.CurrentNodeId);
            Assert.IsTrue(entered.Ok, entered.Reason);
            Assert.IsNotNull(entered.EventId);
            Assert.IsTrue(product.Events.ContainsKey(entered.EventId));
            Assert.IsTrue(product.Events[entered.EventId].IsEligibleOnFloor(1));
        }

        // ── TEST-06: OfficialRequired fail-closed & BattleIdRegistry 부분 초기화 재사용 금지 ──

        [Test]
        public void Test06_FailClosed_OfficialRequired_AndNoPartialRegistryReuse()
        {
            string missingDir = Path.Combine(Path.GetTempPath(), "dl-imp044-missing-" + Guid.NewGuid().ToString("N"));
            Assert.Throws<InvalidOperationException>(() => OfficialProductCatalog.LoadRequired(missingDir));

            // 실패한 RunBattle.StartOfficial은 BattleIdRegistry를 닫고 부분 초기화/통계 오염을 남기지 않음
            var product = LoadProduct();
            var run = product.TryStartOfficialRun("IMP044-FAIL", 4403, "NEC", UnlockedAllProfile()).Run;
            int seqBefore = run.EnsureIdRegistry().NextBattleSessionSequence;

            Assert.Throws<OfficialCombatDataException>(() => RunBattle.StartOfficial(run, product, "ENC.INVALID.99", seed: 1));
            Assert.AreEqual(seqBefore + 1, run.IdRegistry.NextBattleSessionSequence, "실패한 세션 ID는 소비되어 재사용되지 않음");

            // 이후 정상 재시도는 새 세션 ID로 깨끗하게 시작
            var okCtx = RunBattle.StartOfficial(run, product, "ENC.F1.N1", seed: 2);
            Assert.AreEqual(seqBefore + 1, okCtx.SessionId.SessionSequence);
            okCtx.CloseSession();
        }

        // ── TEST-08: T7-40 반복 카드 조합 경고 및 FIX-10B 판정 불가 경고 ──

        [Test]
        public void Test08_T740_RepeatComboWarning_AndFix10B_IndeterminateWarning_NeverRejectLoad()
        {
            var baseFiles = OfficialCatalogLoader.FileNames.ToDictionary(
                name => name,
                name => File.ReadAllText(Path.Combine(OfficialCatalogDir(), name)),
                StringComparer.Ordinal);

            // 1. 정상 공식 카탈로그는 오류 0, 경고 0
            var clean = OfficialCatalogLoader.Load(baseFiles);
            Assert.IsTrue(clean.IsValid);
            Assert.AreEqual(0, clean.Warnings.Count);

            // 2. NonExhaust + Draw + CrystalGain(cost <= crystalGain) → T7-40 경고 (로드 성공 유지)
            var withCombo = MutateOfficialForT740(baseFiles, cost: 1, exhaust: false, removeCrystalAmount: false);
            var resWarn = OfficialCatalogLoader.Load(withCombo);
            Assert.IsTrue(resWarn.IsValid, "T7-40 경고는 로드 거부로 승격되면 안 됨: " + string.Join("; ", resWarn.Errors));
            Assert.IsTrue(resWarn.Warnings.Any(w => w.RecordId == "RD15_C_NEC_SK05" && w.Reason.Contains("T7-40 경고")));

            // 3. 경계값: cost > crystalGain → 경고 없음 (amount=2, cost=3)
            var aboveCost = MutateOfficialForT740(baseFiles, cost: 3, exhaust: false, removeCrystalAmount: false);
            var resSafe = OfficialCatalogLoader.Load(aboveCost);
            Assert.IsTrue(resSafe.IsValid, string.Join("; ", resSafe.Errors));
            Assert.IsFalse(resSafe.Warnings.Any(w => w.RecordId == "RD15_C_NEC_SK05"));

            // 4. Exhaust: true → 경고 제외
            var exhausted = MutateOfficialForT740(baseFiles, cost: 0, exhaust: true, removeCrystalAmount: false);
            var resExh = OfficialCatalogLoader.Load(exhausted);
            Assert.IsTrue(resExh.IsValid, string.Join("; ", resExh.Errors));
            Assert.IsFalse(resExh.Warnings.Any(w => w.RecordId == "RD15_C_NEC_SK05"));

            // 5. FIX-10B: CrystalGain amount 누락 → 판정 불가 별도 경고 (수치 발명 금지, 로드 성공 유지)
            var missingAmt = MutateOfficialForT740(baseFiles, cost: 0, exhaust: false, removeCrystalAmount: true);
            var resIndet = OfficialCatalogLoader.Load(missingAmt);
            Assert.IsTrue(resIndet.IsValid, "FIX-10B 판정 불가 경고도 로드 거부로 승격되면 안 됨: " + string.Join("; ", resIndet.Errors));
            Assert.IsTrue(resIndet.Warnings.Any(w => w.RecordId == "RD15_C_NEC_SK05" && w.Reason.Contains("판정 불가")));
        }

        // ── TEST-09: 기존 레거시 JSON 32종 및 SO 426개 보존, 소비형 아이템 제외 ──

        [Test]
        public void Fix01_RunMapSession_AndBattleScreenSession_RouteOfficialBattleRewardsAndSpecialBattle()
        {
            var product = LoadProduct();
            var mapSession = RunMapSession.NewOfficialRun(product, null, "IMP044-FIX01-MAP", 4410, "NEC", UnlockedAllProfile());
            Assert.AreSame(product, mapSession.Run.OfficialCatalog);
            Assert.AreEqual(80, mapSession.Run.MaxHp);
            Assert.AreEqual(3, mapSession.Run.StartCrystal);
            Assert.AreEqual(10, mapSession.Run.Deck.Count);

            var battle = mapSession.EnterBattle();
            Assert.IsNotNull(battle.Context.OfficialCombat);
            Assert.AreEqual(product.Combat.Encounter("ENC.F1.N1").EnemyIds.Count, battle.Context.Enemies.Count);

            int safety = 0;
            while (battle.Context.Outcome == BattleOutcome.None && safety++ < 20)
            {
                foreach (var e in battle.Context.Enemies.Where(x => !x.IsDead).ToArray())
                {
                    battle.Context.Queue.EnqueueMain(new DamageAction
                    {
                        Source = battle.Context.Player,
                        Target = e,
                        BaseDamage = e.CurrentHP + 999,
                        IsDirectAttack = false
                    });
                }
                battle.Context.Queue.Process();
                battle.Context.EvaluateOutcome();
            }
            var result = mapSession.Result();
            Assert.AreEqual(BattleOutcome.Victory, result.Battle);
            Assert.AreEqual(BattleRewardEconomy.GoldFor(BattleRewardKind.Normal, 1), result.RewardGold);
            Assert.AreEqual(3, result.CardChoices.Length);
            Assert.IsTrue(result.CardChoices.All(id => id.StartsWith("RD15_C_NEC_", StringComparison.Ordinal)));

            // 특수 전투(영혼 감옥) 경로 확인
            int eventPos = Enumerable.Range(1, 9).First(p => mapSession.Run.Map.KindAt(1, p) == NodeKind.Event);
            mapSession.Run.StageIndex = eventPos - 1;
            var special = BattleScreenSession.StartForced(mapSession.Run, null);
            Assert.IsNotNull(special.Context.OfficialCombat);
            Assert.AreEqual(product.Combat.Encounter("ENC.F1.N3").EnemyIds.Count, special.Context.Enemies.Count);
            special.Context.CloseSession();
        }

        [Test]
        public void Fix05_OfficialTutorial_FirstNecEnabled_NonSoftLocking_CompletedAndOtherClassDisabled()
        {
            var product = LoadProduct();

            // 1. 최초 NEC 런 (tutorialEnabled: true) → F1-N1에서 공식 튜토리얼 활성화, RD15_C_NEC_SM01 소환 시 차단 해제
            var necFirst = RunMapSession.NewOfficialRun(product, null, "IMP044-FIX05-NEC1", 4451, "NEC", UnlockedAllProfile(), tutorialEnabled: true);
            Assert.IsTrue(necFirst.Run.TutorialEnabled);
            var battle = necFirst.EnterBattle();
            Assert.IsTrue(battle.Context.IsTutorial);
            Assert.AreEqual(1, battle.TutorialStep);
            Assert.IsTrue(battle.TutorialBlocking);
            Assert.AreEqual("RD15_C_NEC_SM01", battle.Capture().HighlightCardId);
            // FIX-QA-02 #372: 공식 경로 1단계 안내는 사용자 승인 문구 그대로 (카드명·무료 안내 없음)
            Assert.AreEqual("강조된 몬스터 카드를 앞줄에 소환하라.", battle.TutorialMessage);
            Assert.AreEqual(battle.TutorialMessage, battle.Capture().TutorialMessage);
            Assert.AreEqual(3, battle.Context.Player.CurrentCrystal);
            var starter = battle.Context.Player.Deck.Hand.First(c => c.CardId == "RD15_C_NEC_SM01");
            Assert.IsTrue(battle.TrySummon(starter.InstanceId, SlotPosition.Front), "공식 NEC 시작 몬스터 소환이 튜토리얼에서 허용되어야 함");
            Assert.AreEqual(2, battle.Context.Player.CurrentCrystal, "튜토리얼 소환도 실제 비용 1을 소비 (FIX-QA-02 #372)");
            Assert.IsFalse(battle.TutorialBlocking, "소환 후 공식 튜토리얼 차단 해제(소프트락 없음)");
            battle.Context.CloseSession();

            // 2. 완료된 튜토리얼(tutorialEnabled: false 또는 TutorialCompleted: true)은 재실행 금지
            var necDone = RunMapSession.NewOfficialRun(product, null, "IMP044-FIX05-NEC2", 4452, "NEC", UnlockedAllProfile(), tutorialEnabled: false);
            var bDone = necDone.EnterBattle();
            Assert.IsFalse(bDone.Context.IsTutorial);
            Assert.IsFalse(bDone.TutorialBlocking);
            bDone.Context.CloseSession();

            // 3. 다른 클래스(ELE)는 튜토리얼 비활성화
            var eleRun = RunMapSession.NewOfficialRun(product, null, "IMP044-FIX05-ELE", 4453, "ELE", UnlockedAllProfile(), tutorialEnabled: false);
            var bEle = eleRun.EnterBattle();
            Assert.IsFalse(bEle.Context.IsTutorial);
            bEle.Context.CloseSession();
        }

        [Test]
        public void Fix06_OfficialShopFlow_ConsumesOfficialProductCatalogCardsAndRelics()
        {
            var product = LoadProduct();
            var run = product.TryStartOfficialRun("IMP044-FIX06-SHOP", 4460, "NEC", UnlockedAllProfile()).Run;
            run.Floor = 2;
            run.StageIndex = 5; // 2층 P6 = 공식 상점 칸
            Assert.AreEqual(NodeKind.Shop, run.Map.KindAt(2, 6));

            bool ok = OfficialShopFlow.TryEnterOrGetVisit(
                run, run.RunId, run.CurrentNodeId, product.RewardCards, product.Relics,
                out var visit, out var status);
            Assert.IsTrue(ok, $"status={status}");
            Assert.IsNotNull(visit);
            Assert.IsTrue(visit.Offers.Count > 0);
            Assert.IsTrue(visit.Offers.Where(o => o.Kind == OfficialShopItemKind.Card)
                .All(o => o.DefinitionId.StartsWith("RD15_C_", StringComparison.Ordinal) && !product.RewardCards.IsTopCard(o.DefinitionId)),
                "공식 상점 카드 진열은 공식 카드이며 TOP 제외");
            Assert.IsTrue(visit.Offers.Where(o => o.Kind == OfficialShopItemKind.Relic)
                .All(o => product.Relics.TryGet(o.DefinitionId, out _)),
                "공식 상점 유물 진열은 공식 RelicDef 12종 소속");
        }

        [Test]
        public void Fix07_OfficialSaveRoundTrip_ReattachesCleanly_AndLegacySaveRejectedWithoutMutation()
        {
            var product = LoadProduct();

            // 1. 정상 공식 런 저장 → 복원 → AttachOfficialCatalog 성공 (비영속 재연결)
            var officialRun = product.TryStartOfficialRun("IMP044-FIX07-OK", 4470, "NEC", UnlockedAllProfile()).Run;
            var savedOfficial = RunSave.Capture(officialRun, RunSavePhase.Map);
            var restoredOfficial = RunSave.Restore(savedOfficial);
            Assert.IsNull(restoredOfficial.OfficialCatalog, "RD-19: OfficialCatalog는 비영속 참조");
            restoredOfficial.AttachOfficialCatalog(product);
            Assert.AreSame(product, restoredOfficial.OfficialCatalog);

            // 2. 레거시 카드 ID를 담은 기존 저장은 AttachOfficialCatalog에서 거부(잘못된 공식 런 승격 방지)
            var legacyRun = RunFlow.NewRun("IMP044-FIX07-LEG", 4471, "NEC", 80, BattleScreenSession.NecStartDeck, new[] { BattleScreenSession.StartRelicId });
            var savedLegacy = RunSave.Capture(legacyRun, RunSavePhase.Map);
            var restoredLegacy = RunSave.Restore(savedLegacy);
            Assert.Throws<InvalidOperationException>(() => restoredLegacy.AttachOfficialCatalog(product));
            Assert.IsNull(restoredLegacy.OfficialCatalog, "거부 시 부분 연결 없음");
        }

        [Test]
        public void Test09_LegacyDesignData32_AndScriptableObjects426_Preserved_NoConsumablesInOfficial()
        {
            string designDataDir = Path.Combine(RepoRoot(), "DarkLegion", "DesignData");
            int legacyJsonCount = Directory.GetFiles(designDataDir, "*.json", SearchOption.TopDirectoryOnly).Length;
            Assert.AreEqual(32, legacyJsonCount, "레거시 DesignData JSON 32종 보존");

            string generatedDir = Path.Combine(RepoRoot(), "DarkLegion", "Assets", "_Project", "Data", "Generated");
            int soCount = Directory.GetFiles(generatedDir, "*.asset", SearchOption.AllDirectories).Length;
            Assert.AreEqual(426, soCount, "기존 SO 426개 보존");

            Assert.IsFalse(SchemaTableNames.All.Contains("Consumables"), "공식 16개 테이블에 소비형 아이템 시스템 제외 준수");
        }

        private static Dictionary<string, string> MutateOfficialForT740(
            Dictionary<string, string> baseFiles,
            int cost,
            bool exhaust,
            bool removeCrystalAmount)
        {
            var copy = new Dictionary<string, string>(baseFiles, StringComparer.Ordinal);
            // 메모리 사본에서만 RD15_C_NEC_SK05(Draw)에 EFF.NEC.GK04(CrystalGain, amount=2)를 함께 연결 (실제 공식 데이터 불변)
            string cards = copy["CardDef.json"];
            string target = "\"effectId\": \"EFF.NEC.SK05\"";
            Assert.IsTrue(cards.Contains(target));
            int idx = cards.IndexOf("\"id\": \"RD15_C_NEC_SK05\"", StringComparison.Ordinal);
            Assert.Greater(idx, 0);
            int objStart = cards.LastIndexOf('{', idx);
            int objEnd = cards.IndexOf('}', idx);
            string oldObj = cards.Substring(objStart, objEnd - objStart + 1);
            string exhField = exhaust ? ", \"exhaust\": true" : "";
            string newObj = "{\"classId\": \"CLASS.NEC\", \"cost\": " + cost + ", \"displayName\": \"어둠의 탐색\", \"effectIds\": [\"EFF.NEC.SK05\", \"EFF.NEC.GK04\"]" + exhField + ", \"id\": \"RD15_C_NEC_SK05\", \"kind\": \"Skill\"}";
            copy["CardDef.json"] = cards.Substring(0, objStart) + newObj + cards.Substring(objEnd + 1);

            if (removeCrystalAmount)
            {
                string effs = copy["EffectDef.json"];
                int eIdx = effs.IndexOf("\"id\": \"EFF.NEC.GK04\"", StringComparison.Ordinal);
                Assert.Greater(eIdx, 0);
                int eStart = effs.LastIndexOf('{', eIdx);
                int eEnd = effs.IndexOf('}', eIdx);
                string oldEff = effs.Substring(eStart, eEnd - eStart + 1);
                string newEff = oldEff.Replace("\"amount\": 2,", "").Replace("\"amount\": 2", "");
                copy["EffectDef.json"] = effs.Substring(0, eStart) + newEff + effs.Substring(eEnd + 1);
            }

            return copy;
        }
    }
}
