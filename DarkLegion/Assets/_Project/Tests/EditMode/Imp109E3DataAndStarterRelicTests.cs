using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-109 (BALANCE-IMPLEMENTATION-01): E3 밸런스 수치·시작 유물 4종·피의 의식·48조합·저장 지문·부정 스키마 8종 계약 테스트.
    /// 커버리지: TP-01~07, TP-14, TP-15, TP-17, TP-20~24, TP-28, TP-29 B.
    /// </summary>
    [Category("IMP_109")]
    public sealed class Imp109E3DataAndStarterRelicTests
    {
        private static OfficialProductCatalog _catalog;
        private static string _catalogDir;
        private readonly List<string> _tempDirs = new List<string>();

        [OneTimeSetUp]
        public void Init()
        {
            if (_catalog != null) return;
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog")))
                dir = dir.Parent;
            Assert.IsNotNull(dir, "DarkLegion/OfficialCatalog 폴더를 찾을 수 없습니다.");
            _catalogDir = Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog");
            _catalog = OfficialProductCatalog.LoadRequired(_catalogDir);
        }

        [TearDown]
        public void Cleanup()
        {
            foreach (var d in _tempDirs)
                if (Directory.Exists(d)) Directory.Delete(d, true);
            _tempDirs.Clear();
        }

        private string NewTempDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "dl-imp109-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            _tempDirs.Add(d);
            return d;
        }

        private static RunStartProfile AllUnlockedProfile()
        {
            var meta = MetaSaveDTO.New();
            foreach (var c in new[] { "NEC", "ELE", "BEA", "HOL" })
                if (!meta.UnlockedClasses.Contains(c)) meta.UnlockedClasses.Add(c);
            return RunStartProfile.FromMeta(meta);
        }

        private static BattleContext OpenBattle(string classCode, string encounterId = "ENC.F1.N3", int seed = 109)
        {
            var start = _catalog.TryStartOfficialRun("IMP109-" + Guid.NewGuid().ToString("N"), 5000 + seed, classCode, AllUnlockedProfile());
            Assert.IsTrue(start.Started, classCode);
            var ctx = RunBattle.StartOfficial(start.Run, _catalog, encounterId, seed);
            ctx.StartPlayerTurn();
            ctx.Player.CurrentCrystal = 9;
            return ctx;
        }

        private static RuntimeCard GiveHand(BattleContext ctx, string cardId)
        {
            var card = ctx.Cards.Get(cardId).CreateCard(ctx.Player.Deck.NextInstanceId());
            Assert.IsTrue(ctx.Player.Deck.AddToHand(card), cardId);
            return card;
        }

        private static RuntimeMonster PlaceAlly(BattleContext ctx, string cardId, SlotPosition slot)
        {
            var card = GiveHand(ctx, cardId);
            int prevCrystal = ctx.Player.CurrentCrystal;
            ctx.Player.CurrentCrystal = 9;
            var res = CardPlayer.Play(ctx, new CardPlay { Card = card, Position = slot });
            Assert.AreEqual(PlayResult.Ok, res, "PlaceAlly " + cardId);
            ctx.Player.CurrentCrystal = prevCrystal;
            return ctx.Allies.Single(a => a.SourceCard == card);
        }

        private static void DealDirectDamage(BattleContext ctx, RuntimeUnit source, RuntimeUnit target, int damage, bool direct = true, bool counter = false, bool tick = false)
        {
            ctx.ExecuteJudgment(new JudgmentInputRecord("TestDamage", source?.EntityId, target.EntityId, null), b =>
            {
                b.Queue.EnqueueMain(new DamageAction
                {
                    Source = source,
                    Target = target,
                    BaseDamage = damage,
                    IsDirectAttack = direct,
                    IsAttack = direct && source is RuntimeMonster,
                    IsCounter = counter,
                    IsStatusTick = tick,
                    IgnoreDefense = true
                });
            }, JudgmentInputKind.System);
        }

        // =====================================================================
        // TP-01 & TP-02: E3 승인 수치 56개(미고정 7건 포함) + 보스 편성 5개
        // =====================================================================

        [Test]
        public void TP01_All56ApprovedE3ValuesAnd7NonHardcodedRows()
        {
            var expectedEnemies = new (string id, int hp, int atk, int def)[]
            {
                ("RD16-N11", 8, 2, 0), ("RD16-N12", 10, 3, 0), ("RD16-N13", 8, 2, 1), ("RD16-L1", 16, 3, 1), ("RD16-B1", 28, 3, 1),
                ("RD16-N21", 14, 4, 0), ("RD16-N22", 16, 7, 1), ("RD16-N23", 19, 8, 0), ("RD16-L2", 27, 4, 0), ("RD16-B2", 35, 8, 1),
                ("RD16-N31", 17, 4, 0), ("RD16-N32", 18, 7, 1), ("RD16-N33", 13, 8, 0), ("RD16-L3", 22, 7, 1), ("RD16-B3", 40, 9, 1),
                ("RD16-N41", 18, 8, 1), ("RD16-N42", 17, 4, 0), ("RD16-N43", 21, 10, 0), ("RD16-L4", 27, 9, 1), ("RD16-B4", 42, 10, 1),
                ("RD16-N51", 23, 7, 1), ("RD16-N52", 20, 8, 0), ("RD16-N53", 27, 4, 1), ("RD16-L5", 32, 4, 1), ("RD16-B5", 55, 10, 1),
            };
            foreach (var (id, hp, atk, def) in expectedEnemies)
            {
                var e = _catalog.Combat.Enemy(id);
                Assert.AreEqual((hp, atk, def), (e.Hp, e.Atk, e.Def), id);
            }

            // 아군 9종 (검사기 미고정 5종 NEC_TP01~03, ELE_TP03, BEA_TP03 포함)
            var allyRows = _catalog.Raw.Schema.RowsOf(SchemaTableNames.AllyMonsterDef)
                .ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            var expectedAllies = new (string id, int hp, int atk, int def)[]
            {
                ("RD15_M_HOL_NM01", 6, 3, 0), ("RD15_M_HOL_NM02", 7, 2, 0), ("RD15_M_HOL_NM14", 9, 2, 1), ("RD15_M_HOL_TP03", 15, 4, 0),
                ("RD15_M_NEC_TP01", 15, 4, 1), ("RD15_M_NEC_TP02", 16, 4, 2), ("RD15_M_NEC_TP03", 17, 6, 1),
                ("RD15_M_ELE_TP03", 17, 5, 2), ("RD15_M_BEA_TP03", 16, 7, 1),
            };
            foreach (var (id, hp, atk, def) in expectedAllies)
            {
                var r = allyRows[id];
                Assert.AreEqual((hp, atk, def), (r.Int("hp"), r.Int("atk"), r.Int("def")), id);
            }

            // 효과 3종 (미고정 2종 NEC.TP01.A, NEC.BLOOD_MARK 포함)
            var effRows = _catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef)
                .ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            Assert.AreEqual(3, effRows["EFF.MON.HOL.TP03.A"].Int("amount"));
            Assert.AreEqual(1, effRows["EFF.MON.NEC.TP01.A"].Int("amount"));
            Assert.IsTrue(effRows["EFF.NEC.BLOOD_MARK"].TryGetRaw("branches", out var rawBranches));
            var step0 = (IReadOnlyDictionary<string, object>)((IReadOnlyList<object>)((IReadOnlyDictionary<string, object>)((IReadOnlyList<object>)rawBranches)[0])["steps"])[0];
            var followUp = (IReadOnlyDictionary<string, object>)step0["followUp"];
            Assert.AreEqual(2, Convert.ToInt32(followUp["amount"]));
        }

        [Test]
        public void TP02_BossEncounters_F1F2OneMinion_F3F5TwoMinions_EmptyQueue()
        {
            var expected = new Dictionary<string, string[]>
            {
                ["ENC.F1.B1"] = new[] { "RD16-B1", "RD16-N13" },
                ["ENC.F2.B1"] = new[] { "RD16-B2", "RD16-N21" },
                ["ENC.F3.B1"] = new[] { "RD16-B3", "RD16-N31", "RD16-N33" },
                ["ENC.F4.B1"] = new[] { "RD16-B4", "RD16-N42", "RD16-N43" },
                ["ENC.F5.B1"] = new[] { "RD16-B5", "RD16-N51", "RD16-N52" },
            };
            foreach (var kv in expected)
            {
                var enc = _catalog.Combat.Encounter(kv.Key);
                CollectionAssert.AreEqual(kv.Value, enc.EnemyIds, kv.Key);
                Assert.AreEqual(0, enc.QueueEnemyIds.Count, kv.Key + " queue must be empty");
            }
        }

        // =====================================================================
        // TP-03, TP-04, TP-05: 고정 시작 유물 지급·중복 방지·풀 제외
        // =====================================================================

        [Test]
        public void TP03_FixedStarterRelicPerClassAcrossSeeds_NoRandomNormalRelic()
        {
            var expected = new[] { ("NEC", RelicIds.StarterCrown), ("ELE", RelicIds.StarterCore), ("BEA", RelicIds.StarterToken), ("HOL", RelicIds.StarterScripture) };
            foreach (var (cls, relicId) in expected)
            {
                for (long seed = 1001; seed <= 1015; seed++)
                {
                    var start = _catalog.TryStartOfficialRun($"RUN-{cls}-{seed}", seed, cls, AllUnlockedProfile());
                    Assert.IsTrue(start.Started, cls);
                    CollectionAssert.AreEqual(new[] { relicId }, start.Run.Relics, $"{cls} seed={seed}");
                    Assert.AreEqual(1, start.Run.OwnedRelicRecords.Count);
                    Assert.AreEqual(RelicAcquireChannel.RunStart, start.Run.OwnedRelicRecords[0].Source);
                    Assert.AreEqual(0, start.Run.Relics.Count(id => !RelicIds.IsStarter(id)), "일반 유물 무작위 지급 금지");
                }
            }
        }

        [Test]
        public void TP04_StarterRelicNoDuplicateAcrossSaveResumeFloorAndRestart()
        {
            var store = new OfficialRunCheckpointStore(NewTempDir());
            Assert.AreEqual(OfficialCheckpointStatus.Ok,
                OfficialRunCheckpointSession.TryStartNew(store, _catalog, "RUN-TP04", 7777L, "NEC", AllUnlockedProfile(), out var session));
            CollectionAssert.AreEqual(new[] { RelicIds.StarterCrown }, session.Run.Relics);

            // 중복 RunStart 지급 차단 (같은 키는 DuplicateGrantKey, 새 키는 AlreadyOwned)
            Assert.IsFalse(RelicAcquisition.TryGrant(session.Run, _catalog.Relics, RelicIds.StarterCrown,
                RelicAcquireChannel.RunStart, "RunStart", out _, out var dupKeyStatus));
            Assert.AreEqual(RelicAcquireStatus.DuplicateGrantKey, dupKeyStatus);
            Assert.IsFalse(RelicAcquisition.TryGrant(session.Run, _catalog.Relics, RelicIds.StarterCrown,
                RelicAcquireChannel.RunStart, "RunStart:SecondAttempt", out _, out var dupOwnedStatus));
            Assert.AreEqual(RelicAcquireStatus.AlreadyOwned, dupOwnedStatus);

            // 저장 후 이어하기 복원 시 재지급 없음
            var fresh = new OfficialRunCheckpointStore(Path.GetDirectoryName(store.FilePath));
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(fresh, _catalog, out var resumed, out _, out _));
            CollectionAssert.AreEqual(new[] { RelicIds.StarterCrown }, resumed.Run.Relics);
            Assert.AreEqual(1, resumed.Run.OwnedRelicRecords.Count);

            // 상점 후보에 시작 유물이 없으며 상점·이벤트에 유물 판매/제거 기능이 없다
            var shopCands = RelicAcquisition.GetCandidates(resumed.Run, _catalog.Relics, RelicAcquireChannel.Shop, 1).Candidates;
            Assert.IsFalse(shopCands.Any(d => RelicIds.IsStarter(d.Id)), "상점에 시작 유물 판매 상품 없음");
        }

        [Test]
        public void TP05_StarterRelicsExcludedFromAllFourChannels_NormalPool8BossPool4Preserved()
        {
            var start = _catalog.TryStartOfficialRun("RUN-TP05", 5050L, "NEC", AllUnlockedProfile());
            Assert.IsTrue(start.Started);
            var run = start.Run;
            var normal = new[]
            {
                RelicIds.NormalBoneCharm, RelicIds.NormalDrySpring, RelicIds.NormalOldMap, RelicIds.NormalThornRing,
                RelicIds.NormalIronShard, RelicIds.NormalPoisonVial, RelicIds.NormalAshPouch, RelicIds.NormalShopSeal,
            };
            // 1~4층 보스가 주는 유물 (RD-17 §3). 5층 보스는 유물을 주지 않는다.
            var boss = new[]
            {
                new[] { RelicIds.BossGraveKey, RelicIds.BossAntidoteMoss, RelicIds.BossSealPouch, RelicIds.BossCrownShard },
                new[] { RelicIds.BossGraveKey, RelicIds.BossSealPouch, RelicIds.BossCrownShard },
                new[] { RelicIds.BossGraveKey, RelicIds.BossCrownShard },
                new[] { RelicIds.BossGraveKey, RelicIds.BossCrownShard },
            };

            // 채널 4개 × 1~5층: 후보가 정확히 이 목록이다. 후보가 없어도 되는 곳은 5층 보스 하나뿐이다.
            var channels = new[] { RelicAcquireChannel.EliteReward, RelicAcquireChannel.BossReward, RelicAcquireChannel.Shop, RelicAcquireChannel.Event };
            var filled = new List<(RelicAcquireChannel ch, int floor, string[] ids)>();
            foreach (var ch in channels)
            {
                for (int floor = 1; floor <= 5; floor++)
                {
                    var found = RelicAcquisition.GetCandidates(run, _catalog.Relics, ch, floor);
                    if (ch == RelicAcquireChannel.BossReward && floor == 5)
                    {
                        Assert.AreEqual((RelicAcquireStatus.FloorIneligible, 0), (found.Status, found.Candidates.Count), "5층 보스");
                        continue;
                    }
                    var ids = ch == RelicAcquireChannel.BossReward ? boss[floor - 1] : normal;
                    Assert.AreEqual(RelicAcquireStatus.Ok, found.Status, $"{ch} F{floor}");
                    CollectionAssert.AreEqual(ids, found.Candidates.Select(d => d.Id).ToArray(), $"{ch} F{floor}");
                    filled.Add((ch, floor, ids));
                }
            }
            Assert.AreEqual(19, filled.Count);

            // 제품의 추첨을 고정 시드로 1,000회 돌린다. 매번 후보 하나가 나오고, 일반 8종과 보스 4종이 모두 나온다.
            var rng = new BattleRandom(109005);
            var drawn = new HashSet<string>();
            for (int i = 0; i < 1000; i++)
            {
                var (ch, floor, ids) = filled[i % filled.Count];
                var rolled = RelicAcquisition.RollCandidate(run, _catalog.Relics, ch, rng, floor);
                Assert.AreEqual(RelicAcquireStatus.Ok, rolled.Status, $"{ch} F{floor}");
                CollectionAssert.Contains(ids, rolled.Selected.Id, $"{ch} F{floor}");
                drawn.Add(rolled.Selected.Id);
            }
            CollectionAssert.AreEquivalent(normal.Concat(boss[0]), drawn);

            // 직접 요청하면 이미 가진 것이든 아니든 ChannelMismatch로 거부하고 런은 그대로다
            foreach (var ch in channels)
            {
                foreach (var sid in new[] { RelicIds.StarterCrown, RelicIds.StarterCore, RelicIds.StarterToken, RelicIds.StarterScripture })
                {
                    Assert.IsFalse(RelicAcquisition.TryGrant(run, _catalog.Relics, sid, ch, $"BAD:{ch}:{sid}", out _, out var st, 1));
                    Assert.AreEqual(RelicAcquireStatus.ChannelMismatch, st, $"{ch}/{sid}");
                }
            }
            CollectionAssert.AreEqual(new[] { RelicIds.StarterCrown }, run.Relics);
        }

        // =====================================================================
        // TP-14: 피의 의식 (고정 피해 2, 적 직접 공격·반격 사망만, 희생 미발동)
        // =====================================================================

        [Test]
        public void TP14_BloodMark_FixedDamage2_DirectAttackAndCounterOnly_NotSacrifice()
        {
            // 1) 적 직접 공격으로 사망 시 고정 피해 2 (아군 ATK=0으로 반격을 제거해 피의 의식 피해 2만 단독 측정)
            var ctx = OpenBattle("NEC", "ENC.F2.N1", 141);
            var ally = PlaceAlly(ctx, "RD15_C_NEC_SM01", SlotPosition.Front);
            ally.Attack.BaseValue = 0;
            var enemy = ctx.Enemies[0];
            var mark = GiveHand(ctx, "RD15_C_NEC_SS01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = mark, Target = ally }));
            int hpBefore = enemy.CurrentHP;
            DealDirectDamage(ctx, enemy, ally, 99, direct: true);
            Assert.IsTrue(ally.IsDead);
            Assert.AreEqual(hpBefore - 2, enemy.CurrentHP, "피의 의식 적 직접 공격 사망 시 고정 피해 2");

            // 2) 희생 사망 시 미발동
            var ctx2 = OpenBattle("NEC", "ENC.F2.N1", 142);
            var ally2 = PlaceAlly(ctx2, "RD15_C_NEC_SM01", SlotPosition.Front);
            var enemy2 = ctx2.Enemies[0];
            var mark2 = GiveHand(ctx2, "RD15_C_NEC_SS01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx2, new CardPlay { Card = mark2, Target = ally2 }));
            int hpBefore2 = enemy2.CurrentHP;
            var sac = GiveHand(ctx2, "RD15_C_NEC_GK01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx2, new CardPlay { Card = sac, Target = ally2, Sacrifices = new[] { ally2 } }));
            Assert.IsTrue(ally2.IsDead);
            Assert.AreEqual(hpBefore2, enemy2.CurrentHP, "피의 의식은 희생 사망으로 발동하지 않는다");
        }

        // =====================================================================
        // TP-15: 함정 10종 보존 & 시작 유물 4종 × 기존 유물 12종 = 48조합 무한 연쇄 0건
        // =====================================================================

        [Test]
        public void TP15_Traps10Preserved_AndAll48RelicCombinationsNoInfiniteLoop()
        {
            // 함정 10종 유지 확인
            var trapCards = _catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef)
                .Where(r => r.Str("id").Contains("_TR")).ToList();
            Assert.AreEqual(10, trapCards.Count, "공식 함정 카드 10종 유지");

            var classes = new[] { "NEC", "ELE", "BEA", "HOL" };
            var existing12 = new[]
            {
                RelicIds.NormalBoneCharm, RelicIds.NormalDrySpring, RelicIds.NormalOldMap, RelicIds.NormalThornRing,
                RelicIds.NormalIronShard, RelicIds.NormalPoisonVial, RelicIds.NormalAshPouch, RelicIds.NormalShopSeal,
                RelicIds.BossGraveKey, RelicIds.BossAntidoteMoss, RelicIds.BossSealPouch, RelicIds.BossCrownShard,
            };

            int combos = 0;
            foreach (var cls in classes)
            {
                foreach (var extra in existing12)
                {
                    combos++;
                    string at = cls + "+" + extra;
                    var start = _catalog.TryStartOfficialRun($"COMBO-{combos}", 1500 + combos, cls, AllUnlockedProfile());
                    Assert.IsTrue(start.Started);
                    var ch = RelicIds.IsBoss(extra) ? RelicAcquireChannel.BossReward : RelicAcquireChannel.EliteReward;
                    Assert.IsTrue(RelicAcquisition.TryGrant(start.Run, _catalog.Relics, extra, ch, "COMBO:" + combos, out _, out _, 1));

                    var ctx = RunBattle.StartOfficial(start.Run, _catalog, "ENC.F1.N3", 1500 + combos);
                    ctx.StartPlayerTurn();
                    ctx.Player.CurrentCrystal = 9;
                    var ally = PlaceAlly(ctx, $"RD15_C_{cls}_SM01", SlotPosition.Front);
                    if (cls == "NEC")
                    {
                        var sac = GiveHand(ctx, "RD15_C_NEC_GK01");
                        Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = sac, Target = ally, Sacrifices = new[] { ally } }), at);
                        PlaceAlly(ctx, "RD15_C_NEC_NM03", SlotPosition.Front); // 예약한 할인을 쓴다
                    }
                    else if (cls == "ELE")
                    {
                        var imbue = GiveHand(ctx, "RD15_C_ELE_SS01");
                        Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = imbue, Target = ally, Element = ElementKind.Fire }), at);
                    }
                    else if (cls == "BEA")
                    {
                        DealDirectDamage(ctx, ally, ctx.Enemies[0], ctx.Enemies[0].CurrentHP, direct: true);
                    }
                    else if (cls == "HOL")
                    {
                        DealDirectDamage(ctx, ctx.Enemies[0], ally, 3, direct: true);
                        var light = GiveHand(ctx, "RD15_C_HOL_SS01");
                        Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = light, Target = ally }), at);
                    }
                    Assert.IsTrue(ctx.OfficialRelics.IsUsed(RelicIds.StarterForClass(cls)), at + " 시작 유물이 발동했다");
                    ctx.EndPlayerTurn();
                    Assert.IsFalse(ctx.Queue.EmergencyStopped, at + " 무한 연쇄/비상 중단 금지");
                }
            }
            Assert.AreEqual(48, combos);
        }

        // =====================================================================
        // TP-17: 저장 버전/필드 유지, Fingerprint 결정성 및 구 판본 차단 + 원본 보존
        // =====================================================================

        [Test]
        public void TP17_SaveDtosUnchanged_FingerprintDeterministic_BlocksOldSavePreservingBytes()
        {
            Assert.AreEqual(4, OfficialRunSave.CurrentVersion);
            Assert.AreEqual(3, OfficialProfileSave.CurrentVersion);
            Assert.AreEqual(64, _catalog.ContentFingerprint.Length, "DLCF1 SHA-256 64자리 16진 지문");
            var reloaded = OfficialProductCatalog.LoadRequired(_catalogDir);
            Assert.AreEqual(_catalog.ContentFingerprint, reloaded.ContentFingerprint, "동일 데이터 지문 결정성");

            string dir = NewTempDir();
            var store = new OfficialRunCheckpointStore(dir);
            Assert.AreEqual(OfficialCheckpointStatus.Ok,
                OfficialRunCheckpointSession.TryStartNew(store, _catalog, "RUN-TP17", 1717L, "HOL", AllUnlockedProfile(), out _));

            byte[] originalBytes = File.ReadAllBytes(store.FilePath);
            string json = File.ReadAllText(store.FilePath);
            string tamperedJson = json.Replace(_catalog.ContentFingerprint, new string('0', 64));
            Assert.AreNotEqual(json, tamperedJson);
            File.WriteAllText(store.FilePath, tamperedJson);
            byte[] oldSaveBytes = File.ReadAllBytes(store.FilePath);

            var reader = new OfficialRunCheckpointStore(dir);
            var status = OfficialRunCheckpointSession.TryResume(reader, _catalog, out var resumed, out _, out _);
            Assert.AreEqual(OfficialCheckpointStatus.RestoreRejected, status, "구 판본 지문 런 복원 차단");
            Assert.IsNull(resumed);
            CollectionAssert.AreEqual(oldSaveBytes, File.ReadAllBytes(store.FilePath), "차단된 저장 파일 원본 바이트 보존");
            Assert.IsTrue(originalBytes.Length > 0);
        }

        // =====================================================================
        // TP-29 B: 공식 데이터가 승인한 그대로다. Git 이력 없이 돈다 (기준 커밋 대조는 tools/check_imp109_baseline.py)
        // =====================================================================

        /// <summary>
        /// 공식 JSON 16종의 내용 전체를 판본 지문 하나로 고정한다 (`RD-19` §10).
        /// 데이터를 바꾸기로 결정했으면 그 승인 근거를 여기에 적고 값을 새로 넣는다. 지문이 바뀌면 그 전에 저장한 런은 이어할 수 없다.
        /// IMP-064 EXEC-03 BAL-01: 3층 HP L3 22 · N32 18 · N33 13.
        /// IMP-064 EXEC-03 BAL-02: NEC_SK08·ELE_SK05·HOL_SK03 비용 1, BEA_SK01 피해 6.
        /// </summary>
        [Test]
        public void TP29_OfficialCatalog_IsExactlyTheApprovedContent()
        {
            Assert.AreEqual(672, SchemaTableNames.All.Sum(t => _catalog.Raw.Schema.RowsOf(t).Count));
            Assert.AreEqual("e6f0945dc151cd5fa0f573ec0f21f76afeb0a9e63f49aebebca2f0c01e78fef4", _catalog.ContentFingerprint);
        }

        // =====================================================================
        // TP-20: NEC 망자의 왕관 (RD17-S01) 경계 전수
        // =====================================================================

        [Test]
        public void TP20_Crown_DeathSacrificeToken_DiscountAndFailureBoundaries()
        {
            // 1) 피해 사망 -> 비용 2 몬스터를 1에 소환, 다음 몬스터는 원래 비용
            var ctx = OpenBattle("NEC", "ENC.F1.N3", 201);
            var victim = PlaceAlly(ctx, "RD15_C_NEC_SM01", SlotPosition.Front);
            DealDirectDamage(ctx, ctx.Enemies[0], victim, 99, direct: true);
            Assert.IsTrue(victim.IsDead);
            var mon2 = GiveHand(ctx, "RD15_C_NEC_NM03"); // 비용 2
            var mon1 = GiveHand(ctx, "RD15_C_NEC_SM01"); // 비용 1
            var skill = GiveHand(ctx, "RD15_C_COM_SS01"); // 스킬(할인 미적용)
            Assert.AreEqual(1, CardPlayer.ResolveCost(ctx, mon2), "비용 2 -> 1 할인");
            Assert.AreEqual(0, CardPlayer.ResolveCost(ctx, mon1), "비용 1 -> 0 할인");
            Assert.AreEqual(1, CardPlayer.ResolveCost(ctx, skill), "스킬 카드는 할인 안 됨");

            // 크리스탈 부족으로 실패 시 예약 보존
            ctx.Player.CurrentCrystal = 0;
            Assert.AreEqual(PlayResult.NotEnoughCrystal, CardPlayer.Play(ctx, new CardPlay { Card = mon2, Position = SlotPosition.Front }));
            Assert.AreEqual(1, CardPlayer.ResolveCost(ctx, mon2), "실패 시 할인 예약 유지");

            // 실제 소환 성공 시 소비 -> 다음 몬스터 원래 비용
            ctx.Player.CurrentCrystal = 5;
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = mon2, Position = SlotPosition.Front }));
            Assert.AreEqual(4, ctx.Player.CurrentCrystal);
            Assert.AreEqual(1, CardPlayer.ResolveCost(ctx, mon1), "소비 후 다음 몬스터 원래 비용");

            // 이미 소비 후 추가 사망은 재발동 불가 (전투당 1회)
            DealDirectDamage(ctx, ctx.Enemies[0], ctx.Allies[0], 99, direct: true);
            Assert.AreEqual(1, CardPlayer.ResolveCost(ctx, mon1));

            // 2) 비용 1 -> 0 소환은 메마른 샘(N02)을 발동시키지 않음
            var startN02 = _catalog.TryStartOfficialRun("RUN-TP20-N02", 202, "NEC", AllUnlockedProfile());
            Assert.IsTrue(RelicAcquisition.TryGrant(startN02.Run, _catalog.Relics, RelicIds.NormalDrySpring, RelicAcquireChannel.EliteReward, "N02", out _, out _, 1));
            var ctxN02 = RunBattle.StartOfficial(startN02.Run, _catalog, "ENC.F1.N3", 202);
            ctxN02.StartPlayerTurn();
            var v2 = PlaceAlly(ctxN02, "RD15_C_NEC_SM01", SlotPosition.Front);
            DealDirectDamage(ctxN02, ctxN02.Enemies[0], v2, 99, direct: true);
            var freeMon = GiveHand(ctxN02, "RD15_C_NEC_SM01"); // 비용 1 -> 0
            ctxN02.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctxN02, new CardPlay { Card = freeMon, Position = SlotPosition.Front }));
            Assert.AreEqual(3, ctxN02.Player.CurrentCrystal, "0 지불 소환은 메마른 샘 미발동");

            // 3) 토큰 피해 사망 & 토큰 희생 사망 모두 발동
            foreach (bool bySacrifice in new[] { false, true })
            {
                var ctxT = OpenBattle("NEC", "ENC.F1.N3", bySacrifice ? 203 : 204);
                var token = new RuntimeMonster("TOK1", "RD15_M_NEC_TK01", 3, 1, 0, null, isToken: true);
                Assert.AreEqual(SummonResult.Placed, ctxT.Field.TrySummonAlly(token, SlotPosition.Front, ctxT));
                ctxT.Queue.Process();
                if (bySacrifice)
                {
                    var sacCard = GiveHand(ctxT, "RD15_C_NEC_GK01");
                    Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctxT, new CardPlay { Card = sacCard, Target = token, Sacrifices = new[] { token } }));
                }
                else
                {
                    DealDirectDamage(ctxT, ctxT.Enemies[0], token, 99, direct: true);
                }
                var m = GiveHand(ctxT, "RD15_C_NEC_NM03");
                Assert.AreEqual(1, CardPlayer.ResolveCost(ctxT, m), $"토큰 {(bySacrifice ? "희생" : "피해")} 사망 시 왕관 발동");
            }

            // 4) 소환 카드 자체 희생으로 왕관이 처음 발동되면 그 소환이 아닌 다음 유료 소환 할인
            var ctxSelf = OpenBattle("NEC", "ENC.F1.N3", 205);
            var fodder = PlaceAlly(ctxSelf, "RD15_C_NEC_SM01", SlotPosition.Front);
            var nm12 = GiveHand(ctxSelf, "RD15_C_NEC_NM12"); // 비용 2, 선택 희생 0~1
            ctxSelf.Player.CurrentCrystal = 5;
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctxSelf, new CardPlay { Card = nm12, Position = SlotPosition.Middle, Sacrifices = new[] { fodder } }));
            Assert.AreEqual(3, ctxSelf.Player.CurrentCrystal, "자기 희생 소환은 원래 비용(2) 지불");
            var nextMon = GiveHand(ctxSelf, "RD15_C_NEC_NM03");
            Assert.AreEqual(1, CardPlayer.ResolveCost(ctxSelf, nextMon), "다음 유료 소환에 할인 적용");
        }

        // =====================================================================
        // TP-21: ELE 원소의 핵 (RD17-S02) 경계 전수
        // =====================================================================

        [Test]
        public void TP21_Core_TransformAndFusionNextTurnOnly_BurnExcluded_ResetOnEnd()
        {
            // 1) 원소 변환 성공 -> 이번 턴 그대로, 다음 턴 4, 그다음 턴 3
            var ctx = OpenBattle("ELE", "ENC.F1.N3", 211);
            var elem = PlaceAlly(ctx, "RD15_C_ELE_SM01", SlotPosition.Front);
            var imbue = GiveHand(ctx, "RD15_C_ELE_SS01");
            int cBefore = ctx.Player.CurrentCrystal;
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = imbue, Target = elem, Element = ElementKind.Fire }));
            Assert.AreEqual(cBefore - 1, ctx.Player.CurrentCrystal, "발동 턴 즉시 지급 금지");
            Assert.AreEqual(1, ctx.Player.NextTurnCrystal);

            // 같은 전투에서 추가 변환·융합해도 중복 예약 없음
            var elem2 = PlaceAlly(ctx, "RD15_C_ELE_SM01", SlotPosition.Middle);
            var imbue2 = GiveHand(ctx, "RD15_C_ELE_SS01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = imbue2, Target = elem2, Element = ElementKind.Water }));
            Assert.AreEqual(1, ctx.Player.NextTurnCrystal, "전투당 1회 중복 예약 방지");

            // 다음 턴 4, 그다음 턴 3
            ctx.EndPlayerTurn();
            ctx.StartPlayerTurn();
            Assert.AreEqual(4, ctx.Player.CurrentCrystal, "다음 턴 Crystal 4");
            ctx.EndPlayerTurn();
            ctx.StartPlayerTurn();
            Assert.AreEqual(3, ctx.Player.CurrentCrystal, "그다음 턴 Crystal 3");

            // 2) 화상 부여 및 원소 강화(비변환)는 미발동
            var ctxNo = OpenBattle("ELE", "ENC.F1.N3", 212);
            var fire = PlaceAlly(ctxNo, "RD15_C_ELE_NM05", SlotPosition.Front); // 이미 불 정령 -> 원소 부여 시 변환 아닌 강화
            var enh = GiveHand(ctxNo, "RD15_C_ELE_SS01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctxNo, new CardPlay { Card = enh, Target = fire, Element = ElementKind.Fire }));
            ctxNo.Enemies[0].Statuses.Apply(StatusType.Burn, 2, ctxNo);
            Assert.AreEqual(0, ctxNo.Player.NextTurnCrystal, "화상·원소 강화는 미발동");
        }

        // =====================================================================
        // TP-22: BEA 사냥꾼의 증표 (RD17-S03) 경계 전수
        // =====================================================================

        [Test]
        public void TP22_Token_OneThirdIntegerBoundary_DirectTrap6_DiscountInstanceLifecycle()
        {
            // 1) 정수 1/3 경계: ENC.F3.E1의 RD16-L3(MaxHP 22) -> 8 미발동 / 7 발동; ENC.F4.N1의 RD16-N41(MaxHP 20) -> 7 미발동 / 6 발동
            var ctx = OpenBattle("BEA", "ENC.F3.E1", 221);
            var ally = PlaceAlly(ctx, "RD15_C_BEA_SM01", SlotPosition.Front);
            ally.MaxHP.BaseValue = 100; ally.CurrentHP = 100; // 반격에 죽지 않도록 테스트 아군 HP 확보
            var enemy = ctx.Enemies.Single(e => e.DataId == "RD16-L3");
            Assert.AreEqual(22, enemy.MaxHP.FinalValue);
            int hand0 = ctx.Player.Deck.Hand.Count;
            // Shield에만 피해 -> 미발동
            enemy.Statuses.Apply(StatusType.Shield, 20, ctx);
            DealDirectDamage(ctx, ally, enemy, 5, direct: true);
            Assert.AreEqual(hand0, ctx.Player.Deck.Hand.Count, "Shield만 타격 시 미발동");
            enemy.Shield = 0;

            // 반격 / 독 / 화상은 미발동
            DealDirectDamage(ctx, ally, enemy, 18, direct: false, counter: true);
            Assert.AreEqual(hand0, ctx.Player.Deck.Hand.Count, "반격 피해 미발동");
            enemy.CurrentHP = 22;

            // 22 -> 8 (3*8=24 > 22) 미발동
            DealDirectDamage(ctx, ally, enemy, 14, direct: true);
            Assert.AreEqual(8, enemy.CurrentHP);
            Assert.AreEqual(hand0, ctx.Player.Deck.Hand.Count, "8/22 미발동");

            // 8 -> 7 (3*7=21 <= 22) 발동!
            DealDirectDamage(ctx, ally, enemy, 1, direct: true);
            Assert.AreEqual(7, enemy.CurrentHP);
            Assert.AreEqual(hand0 + 1, ctx.Player.Deck.Hand.Count, "7/22 발동");
            var discounted = ctx.Player.Deck.Hand[ctx.Player.Deck.Hand.Count - 1];
            Assert.AreEqual(1, discounted.CombatCostDiscount, "뽑힌 개체만 할인 1");

            // MaxHP 18 경계 (RD16-N41, EXEC-04 4층 HP): 7 미발동 / 6 발동 (3*7=21 > 18, 3*6=18 <= 18)
            var ctx20 = OpenBattle("BEA", "ENC.F4.N1", 224);
            var ally20 = PlaceAlly(ctx20, "RD15_C_BEA_SM01", SlotPosition.Front);
            ally20.MaxHP.BaseValue = 100; ally20.CurrentHP = 100;
            var enemy20 = ctx20.Enemies.Single(e => e.DataId == "RD16-N41");
            Assert.AreEqual(18, enemy20.MaxHP.FinalValue);
            int h20 = ctx20.Player.Deck.Hand.Count;
            DealDirectDamage(ctx20, ally20, enemy20, 11, direct: true); // 18 -> 7
            Assert.AreEqual(7, enemy20.CurrentHP);
            Assert.AreEqual(h20, ctx20.Player.Deck.Hand.Count, "7/18 미발동");
            DealDirectDamage(ctx20, ally20, enemy20, 1, direct: true); // 7 -> 6
            Assert.AreEqual(6, enemy20.CurrentHP);
            Assert.AreEqual(h20 + 1, ctx20.Player.Deck.Hand.Count, "6/18 발동");

            // 같은 CardId의 다른 카드는 할인 없음
            var twin = GiveHand(ctx, discounted.CardId);
            Assert.AreEqual(0, twin.CombatCostDiscount, "동명 타 개체 할인 없음");

            // 버렸다가 다시 뽑아도 할인 유지; SetBattleForm 후에도 유지
            ctx.Player.Deck.DiscardFromHand(discounted);
            Assert.AreEqual(1, discounted.CombatCostDiscount, "버림 후 할인 유지");
            discounted.SetBattleForm("RD15_C_ELE_NM05", 2);
            Assert.AreEqual(1, discounted.CombatCostDiscount, "형태 변경 후에도 할인 유지");
            Assert.AreEqual(1, CardPlayer.ResolveCost(ctx, discounted));

            // 2) 직접 피해 함정 6종 승인 및 비적격 독침 함정(TR02) 제외 확인
            var approved6 = new[] { "RD15_C_BEA_TR01", "RD15_C_BEA_TR03", "RD15_C_BEA_TR05", "RD15_C_BEA_TR06", "RD15_C_COM_TR01", "RD15_C_COM_TR03" };
            foreach (var tid in approved6) Assert.IsTrue(OfficialRelicEffects.IsApprovedDirectDamageTrap(tid), tid);
            Assert.IsFalse(OfficialRelicEffects.IsApprovedDirectDamageTrap("RD15_C_BEA_TR02"));

            // 3) 손패 10장(드로우 실패) 시 한도 보존 -> 비운 뒤 다시 발동
            var ctxFull = OpenBattle("BEA", "ENC.F1.N3", 222);
            var allyF = PlaceAlly(ctxFull, "RD15_C_BEA_SM01", SlotPosition.Front);
            allyF.MaxHP.BaseValue = 100; allyF.CurrentHP = 100;
            while (ctxFull.Player.Deck.Hand.Count < RuntimeDeck.HandLimit) GiveHand(ctxFull, "RD15_C_COM_SS01");
            DealDirectDamage(ctxFull, allyF, ctxFull.Enemies[0], 7, direct: true); // 8 -> 1 (<= 1/3)
            Assert.AreEqual(RuntimeDeck.HandLimit, ctxFull.Player.Deck.Hand.Count);
            ctxFull.Player.Deck.DiscardFromHand(ctxFull.Player.Deck.Hand[0]);
            Assert.AreEqual(9, ctxFull.Player.Deck.Hand.Count);
            // 이미 1/3 이하인 적에게 실제 HP 피해 1 (처치, 두 번째 적 생존) -> 한도 보존되어 발동!
            DealDirectDamage(ctxFull, allyF, ctxFull.Enemies[0], 1, direct: true);
            Assert.AreEqual(10, ctxFull.Player.Deck.Hand.Count, "드로우 실패로 보존된 한도가 다음 조건에서 발동");

            // 4) 마지막 적 처치(승리 확정) 시 드로우 금지
            var ctxWin = OpenBattle("BEA", "ENC.F1.N1", 223);
            var allyW = PlaceAlly(ctxWin, "RD15_C_BEA_SM01", SlotPosition.Front);
            int hw = ctxWin.Player.Deck.Hand.Count;
            DealDirectDamage(ctxWin, allyW, ctxWin.Enemies[0], 99, direct: true);
            Assert.AreEqual(BattleOutcome.Victory, ctxWin.Outcome);
            Assert.AreEqual(hw, ctxWin.Player.Deck.Hand.Count, "마지막 적 처치 승리 확정 시 드로우 금지");
        }

        // =====================================================================
        // TP-23: HOL 구원의 성서 (RD17-S04) 경계 전수
        // =====================================================================

        [Test]
        public void TP23_Scripture_MultiHealOrder_TieByEntityId_CannotHeal_OverflowCap_NoRecursion()
        {
            // 1) 다중 회복(나누는 은총: 각 4) A(9/15), B(4/9) -> A=13, B=8 후 결손 최대 A가 +2HP/+2Shield => A 15/15 Shield 2 (+성역 기사 회복 특성 TP03.B Shield 3 = 5), B 8/9
            var ctx = OpenBattle("HOL", "ENC.F1.N3", 231);
            var a = PlaceAlly(ctx, "RD15_C_HOL_TP03", SlotPosition.Front); // MaxHP 15 (TP03.B: 회복 시 Shield 3)
            var b = PlaceAlly(ctx, "RD15_C_HOL_NM14", SlotPosition.Middle); // MaxHP 9
            a.Shield = 0; b.Shield = 0;
            a.CurrentHP = 9; // 결손 6 -> 회복4 후 13 (결손 2)
            b.CurrentHP = 4; // 결손 5 -> 회복4 후 8 (결손 1)
            var hk03 = GiveHand(ctx, "RD15_C_HOL_HK03"); // 나누는 은총
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctx, new CardPlay { Card = hk03, Target = a, SelectedAttackerOrAlly = b }));
            Assert.AreEqual((15, 5), (a.CurrentHP, a.Shield), "다중 회복 전체 완료 후 결손 큰 A가 HP+2, 성서 초과 Shield+2 + TP03.B Shield+3 = 5");
            Assert.AreEqual(8, b.CurrentHP, "B는 추가 회복 대상이 아니므로 8 유지");

            // 2) 동률 시 칸 순서가 아닌 개체 발급 순서(EntityId.Sequence) 우선
            var ctxTie = OpenBattle("HOL", "ENC.F1.N3", 232);
            var firstSpawned = PlaceAlly(ctxTie, "RD15_C_HOL_NM01", SlotPosition.Back);  // 먼저 등장, 뒷칸
            var secondSpawned = PlaceAlly(ctxTie, "RD15_C_HOL_NM01", SlotPosition.Front); // 나중 등장, 앞칸
            firstSpawned.CurrentHP = 2;  // 결손 4
            secondSpawned.CurrentHP = 2; // 결손 4
            var third = PlaceAlly(ctxTie, "RD15_C_HOL_NM02", SlotPosition.Middle);
            third.CurrentHP = 3; // 회복 대상 -> 7 만피
            var light = GiveHand(ctxTie, "RD15_C_HOL_SS01"); // 신성한 빛 (+4)
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctxTie, new CardPlay { Card = light, Target = third }));
            Assert.AreEqual(6, firstSpawned.CurrentHP, "원래 대상이 만피여도 다친 다른 아군 중 먼저 등장한 개체 우선 (PD-03 A)");
            Assert.AreEqual(2, secondSpawned.CurrentHP);

            // 3) 회복 불가(CannotHeal) 아군 제외 + 다음 적격 대상 선정 + Shield 상한 99 + 철 파편(N05) 미연동
            var startN05 = _catalog.TryStartOfficialRun("RUN-TP23-N05", 233, "HOL", AllUnlockedProfile());
            Assert.IsTrue(RelicAcquisition.TryGrant(startN05.Run, _catalog.Relics, RelicIds.NormalIronShard, RelicAcquireChannel.EliteReward, "N05", out _, out _, 1));
            var ctxC = RunBattle.StartOfficial(startN05.Run, _catalog, "ENC.F1.N3", 233);
            ctxC.StartPlayerTurn();
            ctxC.Player.CurrentCrystal = 9;
            var blocked = PlaceAlly(ctxC, "RD15_C_HOL_NM04", SlotPosition.Front); // MaxHP 9
            var okAlly = PlaceAlly(ctxC, "RD15_C_HOL_NM01", SlotPosition.Middle); // MaxHP 6
            blocked.CurrentHP = 1; // 결손 8이지만 CannotHeal
            blocked.Flags.CannotHeal = true;
            okAlly.CurrentHP = 5; // 결손 1 -> HP+1, Shield+3 (철 파편 미적용!)
            okAlly.Shield = 97; // 97 + 3 -> 99 캡!
            var h = PlaceAlly(ctxC, "RD15_C_HOL_SM01", SlotPosition.Back);
            h.CurrentHP = 2; // 신성한 빛으로 6 만피
            var cardH = GiveHand(ctxC, "RD15_C_HOL_SS01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctxC, new CardPlay { Card = cardH, Target = h }));
            Assert.AreEqual((1, 0), (blocked.CurrentHP, blocked.Shield), "CannotHeal 아군은 HP도 Shield도 얻지 않는다");
            Assert.AreEqual((6, 99), (okAlly.CurrentHP, okAlly.Shield), "다음 적격 대상 회복 + 초과 Shield 상한 99");

            // 4) 적격 생존 아군 모두 만피 -> 원래 회복 대상 중 먼저 등장한 적격 아군에게 Shield 4
            var ctxFull = OpenBattle("HOL", "ENC.F1.N3", 234);
            var m1 = PlaceAlly(ctxFull, "RD15_C_HOL_NM01", SlotPosition.Front);
            m1.CurrentHP = 5; // 신성한 빛(+4)으로 6 만피
            var lFull = GiveHand(ctxFull, "RD15_C_HOL_SS01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctxFull, new CardPlay { Card = lFull, Target = m1 }));
            Assert.AreEqual((6, 4), (m1.CurrentHP, m1.Shield), "모두 만피 -> 원래 대상 Shield 4");

            // 5) 성역 기사(TP03.B: 다른 아군 회복 시 Shield 3) 반응 정상 동작 + 성서 자기 재귀 없음
            var ctxRec = OpenBattle("HOL", "ENC.F1.N3", 235);
            var tp03 = PlaceAlly(ctxRec, "RD15_C_HOL_TP03", SlotPosition.Front); // MaxHP 15
            var other = PlaceAlly(ctxRec, "RD15_C_HOL_NM04", SlotPosition.Middle); // MaxHP 9
            tp03.Shield = 0;
            tp03.CurrentHP = 14; // 신성한 빛(+4) -> 15 만피 (자기 회복은 TP03.B 미발동)
            other.CurrentHP = 2; // 결손 7 -> 성서가 other를 +4 회복(2 -> 6) -> TP03.B 발동(+3 Shield), 성서 재귀 없음!
            var lRec = GiveHand(ctxRec, "RD15_C_HOL_SS01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(ctxRec, new CardPlay { Card = lRec, Target = tp03 }));
            Assert.AreEqual(15, tp03.CurrentHP);
            Assert.AreEqual(6, other.CurrentHP, "성서 1회 회복(+4)만 적용, 자기 재귀 금지");
            Assert.AreEqual(3, tp03.Shield, "성서가 다른 아군(other)을 회복할 때 성역 기사 TP03.B 반응(Shield 3) 정상 동작");
        }

        // =====================================================================
        // TP-24 & TP-28: 시작 유물 틀린 데이터 8종 C# 검사기 거부 + 등록표 589
        // =====================================================================

        [Test]
        public void TP24_TP28_CSharpValidatorsRejectAll8StarterRelicViolations()
        {
            var reg = Imp039bEleCardDataContractTests.OfficialRegistry();
            foreach (var id in new[] { "RD17-S01", "RD17-S02", "RD17-S03", "RD17-S04" })
                Assert.AreEqual(StaticContentKind.Relic, reg[id], id);
            foreach (var id in new[] { "EFF.RELIC.S01", "EFF.RELIC.S02", "EFF.RELIC.S03", "EFF.RELIC.S04" })
                Assert.AreEqual(StaticContentKind.Effect, reg[id], id);

            string stagingDir = Path.Combine(Path.GetDirectoryName(_catalogDir), "CatalogStaging");
            CatalogStagingDocument ReadDoc(string name)
            {
                var raw = Imp038ClassStartDeckDataContractTests.ReadWorkbook(Path.Combine(stagingDir, name));
                if (name == "relics.xlsx")
                    foreach (var row in raw.Values.SelectMany(x => x))
                        foreach (var k in row.Keys.ToList())
                            if (row[k] is IList<object> l && l.Count > 0 && l.All(v => v is string s && int.TryParse(s, out _)))
                                row[k] = l.Select(v => (object)(double)int.Parse((string)v)).ToList();
                var map = raw.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<DataRow>)kv.Value.Select(r => new DataRow(r)).ToList(), StringComparer.Ordinal);
                return new CatalogStagingDocument(name, map);
            }

            // C# DataSchemaValidator 전체 카탈로그 8종 부정 데이터 거부
            Dictionary<string, List<DataRow>> BaseFull() => Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();
            DataRow With(DataRow r, string k, object v)
            {
                var d = r.Columns.ToDictionary(c => c, c => r.TryGetRaw(c, out var val) ? val : null, StringComparer.Ordinal);
                if (v == null) d.Remove(k); else d[k] = v;
                return new DataRow(d);
            }
            void Replace(Dictionary<string, List<DataRow>> t, string tbl, string id, Func<DataRow, DataRow> fn)
            {
                int idx = t[tbl].FindIndex(r => r.Str("id") == id);
                t[tbl][idx] = fn(t[tbl][idx]);
            }

            var cases = new (string name, Action<Dictionary<string, List<DataRow>>> mutate)[]
            {
                ("1_missing_startRelicId", t => Replace(t, SchemaTableNames.ClassDef, "CLASS.NEC", r => With(r, "startRelicId", null))),
                ("2_unknown_relic_id", t => Replace(t, SchemaTableNames.ClassDef, "CLASS.NEC", r => With(r, "startRelicId", "RD17-S99"))),
                ("3_normal_relic_as_starter", t => Replace(t, SchemaTableNames.ClassDef, "CLASS.NEC", r => With(r, "startRelicId", "RD17-N01"))),
                ("4_duplicate_starter_across_classes", t => Replace(t, SchemaTableNames.ClassDef, "CLASS.ELE", r => With(r, "startRelicId", "RD17-S01"))),
                ("5_starter_with_poolId", t => Replace(t, SchemaTableNames.RelicDef, "RD17-S01", r => With(r, "poolId", "POOL.RELIC.NORMAL"))),
                ("6_starter_with_eligibleFloors", t => Replace(t, SchemaTableNames.RelicDef, "RD17-S01", r => With(r, "eligibleFloors", new object[] { 1.0, 2.0 }))),
                ("7_starter_in_normal_pool", t => Replace(t, SchemaTableNames.PoolDef, "POOL.RELIC.NORMAL", r =>
                {
                    r.TryGetRaw("entries", out var cur);
                    var next = ((IEnumerable<object>)cur).ToList();
                    next.Add("RD17-S01");
                    return With(r, "entries", next);
                })),
                ("8_unlinked_starter_relic", t => Replace(t, SchemaTableNames.ClassDef, "CLASS.HOL", r => With(r, "startRelicId", "RD17-S02"))),
            };

            Assert.IsTrue(DataSchemaValidator.Validate(new GameData(DataSchemaValidationTests.Sheets(BaseFull()))).IsValid);
            foreach (var (name, mutate) in cases)
            {
                var t = BaseFull();
                mutate(t);
                var res = DataSchemaValidator.Validate(new GameData(DataSchemaValidationTests.Sheets(t)));
                Assert.IsFalse(res.IsValid, "DataSchemaValidator가 부정 사례를 통과시켰습니다: " + name);
            }

            // C# CatalogStagingValidator 전체 17개 파일 0 pending / 1045 resolved 확인
            var allDocs = Directory.GetFiles(stagingDir, "*.xlsx").OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => ReadDoc(Path.GetFileName(p))).ToArray();
            var fullSt = CatalogStagingValidator.Validate(allDocs, reg);
            Assert.IsTrue(fullSt.IsValid, string.Join(" | ", fullSt.Errors.Select(e => e.ToString())));
            Assert.AreEqual(0, fullSt.PendingExternalReferences.Count);
            Assert.AreEqual(1045, fullSt.ResolvedInternalReferenceCount);
        }
    }
}
