using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-007 런타임 데이터 및 ID 수명 계약 검증 (`RD-01` §4.3, `RD-02` §8, `RD-03` §4·§10, `RD-04` `RD04-S03~S06`, `RD-18` §4·§9~11, `RD-19` §5·§9).
    /// 신규 ID·수명 레지스트리와 실제 Core 경로(RunState·BattleContext·BattleField·RuntimeDeck·RuntimeUnit)를 함께 검증한다.
    /// </summary>
    [Category("Stage1")]
    public class RuntimeIdLifecycleTests
    {
        private static GameDataLoadResult Data => StageOneBattleSim.Loaded();

        [Test]
        public void StaticRunBattleIds_AreDistinctAndRejectEmptyOrMismatchedKinds()
        {
            // 정적 ID 종류 구분: 같은 문자열이라도 종류가 다르면 별개
            var cardStatic = new StaticContentId(StaticContentKind.Card, "RD15_C_G01");
            var monsterStatic = new StaticContentId(StaticContentKind.AllyMonster, "RD15_C_G01");
            Assert.AreNotEqual(cardStatic, monsterStatic);

            // 빈 ID·공백·잘못된 열거형 거부
            Assert.Throws<ArgumentException>(() => new StaticContentId(StaticContentKind.Card, ""));
            Assert.Throws<ArgumentException>(() => new StaticContentId(StaticContentKind.Card, "   "));
            Assert.Throws<ArgumentOutOfRangeException>(() => new StaticContentId((StaticContentKind)999, "X"));
            Assert.Throws<ArgumentException>(() => new RunLifetimeId(""));
            Assert.Throws<ArgumentException>(() => new RunLifetimeId(null));
            Assert.Throws<ArgumentOutOfRangeException>(() => new RunInstanceId(new RunLifetimeId("R1"), RunInstanceKind.Card, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BattleSessionId(new RunLifetimeId("R1"), 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BattleEntityId(new BattleSessionId(new RunLifetimeId("R1"), 1), 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BattleCardInstanceId(new BattleSessionId(new RunLifetimeId("R1"), 1), 0));

            // 기존 런타임 생성자도 빈 ID·0 이하 인스턴스 ID 거부
            Assert.Throws<ArgumentOutOfRangeException>(() => new RuntimeCard(0, "NEC_MON_001", 1));
            Assert.Throws<ArgumentException>(() => new RuntimeCard(1, "  ", 1));
            Assert.Throws<ArgumentException>(() => new RuntimeEnemy("", "ENE_1F_GHO_001", 10, 3, 0, false));
            Assert.Throws<ArgumentException>(() => new RuntimeEnemy("E1", "", 10, 3, 0, false));
            var run = new RunState { RunId = "R-EMPTY" };
            Assert.Throws<ArgumentException>(() => run.AddCard(""));

            // 런 레지스트리에서 정적 종류 불일치 발급 및 검증 종류 불일치 거부
            var reg = new RunIdRegistry(new RunLifetimeId("R1"));
            Assert.Throws<ArgumentException>(() => reg.IssueCard(new StaticContentId(StaticContentKind.Relic, "RD17-N01")));
            Assert.Throws<ArgumentException>(() => reg.IssueNodeBuff(new StaticContentId(StaticContentKind.Status, "Burn")));
            Assert.Throws<ArgumentException>(() => reg.IssueMapNode(new StaticContentId(StaticContentKind.Card, "C1")));

            var cardId = reg.IssueCard(new StaticContentId(StaticContentKind.Card, "RD15_C_G01"));
            var mismatch = reg.Validate(cardId, RunInstanceKind.NodeBuff);
            Assert.IsFalse(mismatch.IsValid);
            Assert.AreEqual(IdValidationError.KindMismatch, mismatch.Error);
        }

        [Test]
        public void DeterministicAllocation_UniquePerInstance_AndRetiredIdsNeverReused()
        {
            var regA = new RunIdRegistry(new RunLifetimeId("RUN-DET"));
            var regB = new RunIdRegistry(new RunLifetimeId("RUN-DET"));

            var cardDef = new StaticContentId(StaticContentKind.Card, "RD15_C_G01");
            var buffDef = new StaticContentId(StaticContentKind.NodeBuff, "NB.ALLY_ATK");
            var nodeTemplate = new StaticContentId(StaticContentKind.MapSlotTemplate, "NODE.F1.P1");

            // 같은 카드·버프 정의라도 인스턴스마다 고유 ID 발급, 두 런에서 결정적 동일 순서
            var a1 = regA.IssueCard(cardDef);
            var a2 = regA.IssueCard(cardDef);
            var b1 = regB.IssueCard(cardDef);
            var b2 = regB.IssueCard(cardDef);
            Assert.AreNotEqual(a1, a2);
            Assert.AreEqual(a1, b1);
            Assert.AreEqual(a2, b2);

            var nb1 = regA.IssueNodeBuff(buffDef);
            var nb2 = regA.IssueNodeBuff(buffDef);
            Assert.AreNotEqual(nb1, nb2);

            var mapNode = regA.IssueMapNode(nodeTemplate);
            Assert.AreEqual(RunInstanceKind.MapNode, mapNode.Kind);
            Assert.AreEqual(1, mapNode.Sequence);

            // 폐기 후 재할당 금지 및 폐기 ID 참조 거부
            Assert.IsTrue(regA.Retire(a1).IsValid);
            var retiredCheck = regA.Validate(a1, RunInstanceKind.Card);
            Assert.IsFalse(retiredCheck.IsValid);
            Assert.AreEqual(IdValidationError.RetiredOrRemoved, retiredCheck.Error);

            var a3 = regA.IssueCard(cardDef);
            Assert.AreEqual(3, a3.Sequence);
            Assert.AreNotEqual(a1, a3);
            Assert.IsTrue(regA.Validate(a2, RunInstanceKind.Card).IsValid);
            Assert.IsTrue(regA.Validate(a3, RunInstanceKind.Card).IsValid);

            // RuntimeDeck.NextInstanceId 역시 폐기/제거된 카드 ID를 재사용하지 않는다
            var c1 = new RuntimeCard(1, "NEC_MON_001", 1);
            var deck = new RuntimeDeck(new[] { c1 }, new BattleRandom(1), shuffle: false);
            int next1 = deck.NextInstanceId();
            int next2 = deck.NextInstanceId();
            Assert.AreEqual(2, next1);
            Assert.AreEqual(3, next2);
        }

        [Test]
        public void EntityLifecycleContracts_NewIdOnSpawnResummonReviveFusionToken_SameIdOnEvolveAndMove()
        {
            var runReg = new RunIdRegistry(new RunLifetimeId("RUN-LIFE"));
            var battle = runReg.BeginBattleSession();

            var wolfDef = new StaticContentId(StaticContentKind.AllyMonster, "RD15_M_BEA_01");
            var alphaWolfDef = new StaticContentId(StaticContentKind.AllyMonster, "RD15_M_BEA_01_EVO");
            var fusionDef = new StaticContentId(StaticContentKind.AllyMonster, "RD15_M_ELE_FUS01");
            var tokenDef = new StaticContentId(StaticContentKind.Token, "RD15_M_NEC_TOK01");
            var curseDef = new StaticContentId(StaticContentKind.Card, "CUR_001");

            // 1) 일반 소환 → 신규 ID
            var summoned = battle.IssueEntity(wolfDef, BattleEntityOrigin.NormalSummon, sourceCardInstanceId: 10, slot: SlotPosition.Front);
            // 2) 자리 이동 → 동일 ID 유지 (`RD04-S05`)
            Assert.IsTrue(battle.RecordMove(summoned, SlotPosition.Middle).IsValid);
            Assert.IsTrue(battle.TryGetEntity(summoned, out var rec));
            Assert.AreEqual(SlotPosition.Middle, rec.Slot);
            // 3) 진화 → 동일 전장 개체 ID 유지, 정의 ID만 갱신 (`RD-18` §10·§12)
            Assert.IsTrue(battle.EvolveEntity(summoned, alphaWolfDef).IsValid);
            Assert.AreEqual(alphaWolfDef, rec.DefinitionId);
            Assert.AreEqual(summoned, rec.Id);
            // 잘못된 정적 종류로 진화 거부
            Assert.AreEqual(IdValidationError.KindMismatch, battle.EvolveEntity(summoned, curseDef).Error);

            // 4) 사망/제거 후 슬롯 재사용 및 재소환 → 신규 ID (`RD04-S03`)
            Assert.IsTrue(battle.RetireEntity(summoned).IsValid);
            var resummoned = battle.IssueEntity(wolfDef, BattleEntityOrigin.Resummon, sourceCardInstanceId: 10, slot: SlotPosition.Middle);
            Assert.AreNotEqual(summoned, resummoned);
            Assert.AreEqual(IdValidationError.RetiredOrRemoved, battle.ValidateEntityReference(summoned).Error);

            // 5) 부활 → 신규 ID (`RD-18` §10·§12)
            Assert.IsTrue(battle.RetireEntity(resummoned).IsValid);
            var revived = battle.IssueEntity(wolfDef, BattleEntityOrigin.Revive, sourceCardInstanceId: 10, slot: SlotPosition.Middle);
            Assert.AreNotEqual(resummoned, revived);

            // 6) 융합 결과 → 신규 ID
            var fused = battle.IssueEntity(fusionDef, BattleEntityOrigin.FusionResult, sourceCardInstanceId: 20, slot: SlotPosition.Back);
            Assert.AreNotEqual(revived, fused);

            // 7) 토큰 생성 → 신규 ID (원본 런 카드 참조 불가)
            Assert.Throws<ArgumentException>(() => battle.IssueEntity(tokenDef, BattleEntityOrigin.Token, sourceCardInstanceId: 1));
            var token = battle.IssueEntity(tokenDef, BattleEntityOrigin.Token, slot: SlotPosition.Front);
            Assert.AreNotEqual(fused, token);

            // 8) 전투 생성 저주 → 신규 전투 카드 인스턴스 ID
            var curse1 = battle.IssueBattleCard(curseDef);
            var curse2 = battle.IssueBattleCard(curseDef);
            Assert.AreNotEqual(curse1, curse2);
            Assert.IsTrue(battle.ValidateBattleCardReference(curse1).IsValid);

            // 모든 발급 개체 ID가 고유함
            var allIds = new[] { summoned, resummoned, revived, fused, token };
            Assert.AreEqual(allIds.Length, allIds.Distinct().Count());
        }

        [Test]
        public void BattleSessions_AreIsolated_AndRejectStaleUnregisteredDeadOrCrossSessionReferences()
        {
            var run1 = new RunIdRegistry(new RunLifetimeId("RUN-1"));
            var run2 = new RunIdRegistry(new RunLifetimeId("RUN-2"));

            var session1 = run1.BeginBattleSession();
            var session2 = run1.BeginBattleSession(); // 동일 런 내 전투 재시작 → 새 전투 수명
            var otherRunSession = run2.BeginBattleSession();

            Assert.AreNotEqual(session1.SessionId, session2.SessionId);
            Assert.AreEqual(1, session1.SessionId.SessionSequence);
            Assert.AreEqual(2, session2.SessionId.SessionSequence);

            var enemyDef = new StaticContentId(StaticContentKind.Enemy, "RD16-N001");
            var e1 = session1.IssueEntity(enemyDef, BattleEntityOrigin.EnemySpawn, slot: SlotPosition.Front);
            var eOtherRun = otherRunSession.IssueEntity(enemyDef, BattleEntityOrigin.EnemySpawn, slot: SlotPosition.Front);
            var unregistered = new BattleEntityId(session1.SessionId, 999);

            // 타 세션 참조 거부
            Assert.AreEqual(IdValidationError.BattleSessionMismatch, session2.ValidateEntityReference(e1).Error);
            // 타 런 참조 거부
            Assert.AreEqual(IdValidationError.RunLifetimeMismatch, session1.ValidateEntityReference(eOtherRun).Error);
            // 미등록 참조 거부
            Assert.AreEqual(IdValidationError.NotRegistered, session1.ValidateEntityReference(unregistered).Error);
            // 기본값(빈 ID) 거부
            Assert.AreEqual(IdValidationError.EmptyOrInvalidFormat, session1.ValidateEntityReference(default).Error);

            // 세션 종료 후 기존 참조 및 신규 발급 차단 (`RD-02` §8)
            session1.EndSession();
            Assert.AreEqual(IdValidationError.RetiredOrRemoved, session1.ValidateEntityReference(e1).Error);
            Assert.Throws<InvalidOperationException>(() => session1.IssueEntity(enemyDef, BattleEntityOrigin.EnemySpawn));
        }

        [Test]
        public void RestoreContract_PreservesExistingIds_PreventsCollisions_AndRejectsDuplicates()
        {
            var runId = new RunLifetimeId("RUN-RESTORE");
            var original = new RunIdRegistry(runId);
            var c1 = original.IssueCard(new StaticContentId(StaticContentKind.Card, "RD15_C_G01"));
            var c2 = original.IssueCard(new StaticContentId(StaticContentKind.Card, "RD15_C_G01"));
            var r1 = original.IssueRelic(new StaticContentId(StaticContentKind.Relic, "RD17-N01"));
            var nb1 = original.IssueNodeBuff(new StaticContentId(StaticContentKind.NodeBuff, "NB.ALLY_ATK"));
            var n1 = original.IssueMapNode(new StaticContentId(StaticContentKind.MapSlotTemplate, "NODE.F1.P1"));
            Assert.IsTrue(original.Retire(c1).IsValid);
            var firstBattle = original.BeginBattleSession();
            firstBattle.EndSession();

            var snapshot = original.SnapshotRecords();

            // 정상 복원: 기존 ID 재발급 없이 보존, 획득 순서 유지, 다음 발급 충돌 없음 (`RD-19` §5)
            var ok = RunIdRegistry.TryRestore(
                runId,
                snapshot,
                original.NextCardSequence,
                original.NextRelicSequence,
                original.NextNodeBuffSequence,
                original.NextMapNodeSequence,
                original.NextBattleSessionSequence,
                out var restored);
            Assert.IsTrue(ok.IsValid, ok.Reason);
            Assert.IsNotNull(restored);
            Assert.AreEqual(IdValidationError.RetiredOrRemoved, restored.Validate(c1, RunInstanceKind.Card).Error);
            Assert.IsTrue(restored.Validate(c2, RunInstanceKind.Card).IsValid);
            Assert.IsTrue(restored.Validate(r1, RunInstanceKind.Relic).IsValid);
            Assert.IsTrue(restored.Validate(nb1, RunInstanceKind.NodeBuff).IsValid);
            Assert.IsTrue(restored.Validate(n1, RunInstanceKind.MapNode).IsValid);

            var c3 = restored.IssueCard(new StaticContentId(StaticContentKind.Card, "RD15_C_G02"));
            Assert.AreEqual(3, c3.Sequence, "복원 후 신규 카드 ID가 기존/폐기 ID와 충돌하면 안 된다");
            var restartedBattle = restored.BeginBattleSession();
            Assert.AreNotEqual(firstBattle.SessionId, restartedBattle.SessionId, "복원 후 전투 재시작은 새 전투 세션 ID를 발급한다");

            // 중복 인스턴스 ID 복원 거부 (`RD-19` §9)
            var duplicateRecords = snapshot.Concat(new[] { snapshot[0] }).ToList();
            var dupResult = RunIdRegistry.TryRestore(runId, duplicateRecords, 3, 2, 2, 2, 2, out var dupReg);
            Assert.IsFalse(dupResult.IsValid);
            Assert.AreEqual(IdValidationError.DuplicateId, dupResult.Error);
            Assert.IsNull(dupReg);

            // 카운터 역행/충돌 거부
            var collisionResult = RunIdRegistry.TryRestore(runId, snapshot, nextCardSequence: 2, 2, 2, 2, 2, out var colReg);
            Assert.IsFalse(collisionResult.IsValid);
            Assert.AreEqual(IdValidationError.CounterCollision, collisionResult.Error);
            Assert.IsNull(colReg);

            // 타 런 소속 레코드 복원 거부
            var foreign = new RunInstanceRecord(
                new RunInstanceId(new RunLifetimeId("OTHER-RUN"), RunInstanceKind.Card, 1),
                new StaticContentId(StaticContentKind.Card, "RD15_C_G01"));
            var foreignResult = RunIdRegistry.TryRestore(runId, new[] { foreign }, 2, 1, 1, 1, 1, out _);
            Assert.IsFalse(foreignResult.IsValid);
            Assert.AreEqual(IdValidationError.RunLifetimeMismatch, foreignResult.Error);
        }

        [Test]
        public void RealCorePath_RunBattleStartRestartMoveReviveSlotReuseCurseAndCrossSessionRejection()
        {
            var run = RunFlow.NewRun("RUN-WIRE", 42L, "NEC", 80, StageOneBattleSim.NecStartDeck,
                new[] { "REL_BLOOD_CHALICE" }, tutorialEnabled: false, mode: RunMode.FiveFloors);

            // 런 시작 덱의 모든 카드가 런 레지스트리에 등록되어 고유 InstanceId를 유지한다
            Assert.IsNotNull(run.IdRegistry);
            Assert.AreEqual(run.Deck.Count, run.Deck.Select(c => c.InstanceId).Distinct().Count());
            foreach (var c in run.Deck)
            {
                var id = new RunInstanceId(run.IdRegistry.RunId, RunInstanceKind.Card, c.InstanceId);
                Assert.IsTrue(run.IdRegistry.Validate(id, RunInstanceKind.Card).IsValid);
            }

            // 같은 노드에서 전투 2회 시작(체크포인트 재시작 모사) → 서로 다른 BattleSessionId
            var battle1 = RunBattle.Start(run, Data);
            var battle2 = RunBattle.Start(run, Data);
            Assert.AreNotEqual(battle1.SessionId, battle2.SessionId);
            Assert.IsTrue(battle1.Player.EntityId.HasValue);
            Assert.IsTrue(battle2.Player.EntityId.HasValue);
            Assert.AreNotEqual(battle1.Player.EntityId.Value, battle2.Player.EntityId.Value);

            // 카드 영역 이동 동안 RuntimeCard.InstanceId 유지
            battle1.StartPlayerTurn();
            var movedCard = battle1.Player.Deck.Hand[0];
            int originalCardInstanceId = movedCard.InstanceId;
            battle1.Player.Deck.DiscardFromHand(movedCard);
            Assert.AreEqual(originalCardInstanceId, movedCard.InstanceId);
            Assert.AreEqual(CardZone.DiscardPile, movedCard.Zone);
            battle1.Player.Deck.ReturnToHand(movedCard);
            Assert.AreEqual(originalCardInstanceId, movedCard.InstanceId);

            // 아군 소환 → 이동 시 동일 EntityId 유지 (`RD04-S05`)
            var sourceCard = new RuntimeCard(battle1.Player.Deck.NextInstanceId(), "NEC_MON_001", 1);
            battle1.Player.Deck.AddToHand(sourceCard);
            battle1.Player.Deck.MoveAfterUse(sourceCard, isMonster: true);
            var ally = new RuntimeMonster("A1", "NEC_MON_001", 10, 3, 0, sourceCard);
            Assert.AreEqual(SummonResult.Placed, battle1.Field.TrySummonAlly(ally, SlotPosition.Front, battle1));
            battle1.Queue.Process();
            Assert.IsTrue(ally.EntityId.HasValue);
            var summonedEntityId = ally.EntityId.Value;
            Assert.IsTrue(battle1.Ids.ValidateUnitReference(ally, requireTargetable: true).IsValid);

            Assert.IsTrue(battle1.TryMoveAlly(ally, SlotPosition.Middle));
            battle1.Queue.Process();
            Assert.AreEqual(summonedEntityId, ally.EntityId.Value, "자리 이동 후에도 전장 개체 ID는 유지되어야 한다");

            // 타 세션 적을 현재 전투 공격 대상으로 지정 시 거부 (`RD-02` §8, `RD04-S06`)
            var foreignEnemy = battle2.Enemies[0];
            Assert.IsFalse(battle1.TryAttack(ally, foreignEnemy).Accepted);
            Assert.AreEqual(IdValidationError.BattleSessionMismatch, battle1.Ids.ValidateUnitReference(foreignEnemy).Error);
            // 타 세션 유닛을 현재 전장에 강제 배치 시도 시 거부
            Assert.Throws<InvalidOperationException>(() => battle1.Field.PlaceEnemy(battle2.Enemies[0], SlotPosition.Extra1, battle1));

            // 사망 후 기존 EntityId 폐기 및 명령 거부 (`RD-04` `RD04-S06`)
            battle1.Queue.EnqueueMain(new DamageAction { Target = ally, BaseDamage = 50 });
            battle1.Queue.Process();
            Assert.IsTrue(ally.IsDead);
            Assert.AreEqual(IdValidationError.RetiredOrRemoved, battle1.Ids.ValidateEntityReference(summonedEntityId).Error);
            Assert.IsFalse(battle1.TryAttack(ally, battle1.Enemies[0]).Accepted);

            // 실제 부활 경로(불사의 촛불 `REL_RARE_001`): 사망 시 이전 EntityId 폐기 + 부활 개체는 신규 EntityId 발급 (`RD-18` §10·§12)
            var reviveRun = RunFlow.NewRun("RUN-REVIVE", 77L, "NEC", 80, StageOneBattleSim.NecStartDeck,
                new[] { "REL_RARE_001" }, tutorialEnabled: false, mode: RunMode.FiveFloors);
            var reviveBattle = RunBattle.Start(reviveRun, Data);
            reviveBattle.StartPlayerTurn();
            var reviveCard = new RuntimeCard(reviveBattle.Player.Deck.NextInstanceId(), "NEC_MON_001", 1);
            reviveBattle.Player.Deck.AddToHand(reviveCard);
            reviveBattle.Player.Deck.MoveAfterUse(reviveCard, isMonster: true);
            var revivableAlly = new RuntimeMonster("A_REV", "NEC_MON_001", 6, 3, 0, reviveCard);
            Assert.AreEqual(SummonResult.Placed, reviveBattle.Field.TrySummonAlly(revivableAlly, SlotPosition.Front, reviveBattle));
            reviveBattle.Queue.Process();
            var beforeDeathEntityId = revivableAlly.EntityId.Value;

            reviveBattle.Queue.EnqueueMain(new DamageAction { Target = revivableAlly, BaseDamage = 20 });
            reviveBattle.Queue.Process();
            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 놓는다 (RD08-Z03).
            Assert.IsTrue(revivableAlly.IsDead);
            var revivedAlly = reviveBattle.Allies.Single(a => !a.IsDead && ReferenceEquals(a.SourceCard, reviveCard));
            Assert.IsTrue(revivedAlly.EntityId.HasValue, "불사의 촛불로 부활해야 한다");
            Assert.AreNotEqual(beforeDeathEntityId, revivedAlly.EntityId.Value, "부활한 개체는 새 전장 개체 ID를 받아야 한다");
            Assert.AreEqual(IdValidationError.RetiredOrRemoved, reviveBattle.Ids.ValidateEntityReference(beforeDeathEntityId).Error);
            Assert.IsTrue(reviveBattle.Ids.ValidateUnitReference(revivedAlly, requireTargetable: true).IsValid);
            Assert.IsFalse(reviveBattle.Ids.ValidateUnitReference(revivableAlly, requireTargetable: true).IsValid, "이전 사망 개체 참조는 무효");

            // 슬롯 재사용 시 신규 EntityId 발급 (`RD04-S03`)
            var token = new RuntimeMonster("T1", "NEC_TOK_001", 3, 1, 0, sourceCard: null, isToken: true);
            Assert.AreEqual(SummonResult.Placed, battle1.Field.TrySummonAlly(token, SlotPosition.Front, battle1));
            battle1.Queue.Process();
            var tokenId = token.EntityId.Value;
            battle1.Queue.EnqueueMain(new RemoveTokenAction { Token = token });
            battle1.Queue.Process();
            Assert.AreEqual(IdValidationError.RetiredOrRemoved, battle1.Ids.ValidateEntityReference(tokenId).Error);

            var token2 = new RuntimeMonster("T2", "NEC_TOK_001", 3, 1, 0, sourceCard: null, isToken: true);
            Assert.AreEqual(SummonResult.Placed, battle1.Field.TrySummonAlly(token2, SlotPosition.Front, battle1));
            battle1.Queue.Process();
            Assert.AreNotEqual(tokenId, token2.EntityId.Value);

            // 실제 전투 생성 저주 카드 경로(5층 보스 `AddCurseCard`) → BattleCardInstanceId 발급 및 세션 검증
            var bossRun = RunFlow.NewRun("RUN-CURSE", 7L, "NEC", 80, StageOneBattleSim.NecStartDeck,
                Array.Empty<string>(), tutorialEnabled: false, mode: RunMode.FiveFloors);
            for (int i = 0; i < 44; i++) RunFlow.CompleteNode(bossRun);
            var bossBattle = RunBattle.Start(bossRun, Data);
            var boss = bossBattle.Enemies.Single(e => e.DataId == "ENE_5F_BOS_001");
            var curseStep = Data.BossPatterns.Get(boss.DataId).Single(s => s.Action == "AddCurseCard");
            bossBattle.BeginTurn();
            EnemyAi.Execute(bossBattle, boss, curseStep.ToActions(boss.DataId).Single());
            bossBattle.Queue.Process();
            var curseCard = bossBattle.Player.Deck.DrawPile.Single(c => c.CardId == "CUR_001");
            Assert.IsTrue(curseCard.BattleCardId.HasValue);
            Assert.IsTrue(bossBattle.Ids.ValidateBattleCardReference(curseCard.BattleCardId.Value).IsValid);
            Assert.AreEqual(IdValidationError.RunLifetimeMismatch, battle2.Ids.ValidateBattleCardReference(curseCard.BattleCardId.Value).Error);

            // 전투 종료 정산 시 세션 종료 → 이후 참조 거부
            battle1.EvaluateOutcome(playerHp: 0, livingEnemies: 1);
            RunBattle.Finish(run, battle1);
            Assert.IsFalse(battle1.Ids.IsActive);
            Assert.AreEqual(IdValidationError.RetiredOrRemoved, battle1.Ids.ValidateUnitReference(token2).Error);
        }

        [Test]
        public void UnregisteredAndEndedSessionEntities_AreRejectedAcrossAllInputs_WithZeroStateMutation()
        {
            var run = RunFlow.NewRun("RUN-UNREG", 99L, "NEC", 80, StageOneBattleSim.NecStartDeck,
                Array.Empty<string>(), tutorialEnabled: false, mode: RunMode.FiveFloors);
            var ctx = RunBattle.Start(run, Data);
            ctx.StartPlayerTurn();

            // 정상 등록된 아군 1기
            var validCard = new RuntimeCard(ctx.Player.Deck.NextInstanceId(), "NEC_MON_001", 1);
            ctx.Player.Deck.AddToHand(validCard);
            ctx.Player.Deck.MoveAfterUse(validCard, isMonster: true);
            var registeredAlly = new RuntimeMonster("A_REG", "NEC_MON_001", 10, 3, 0, validCard);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(registeredAlly, SlotPosition.Front, ctx));
            ctx.Queue.Process();
            var registeredEnemy = ctx.Enemies[0];

            // 미등록 개체(EntityId == null)를 강제로 Allies/Enemies 목록에 끼워 넣어도 4개 입력 경로가 모두 거부해야 한다 (`RD04-S06`)
            var unregAlly = new RuntimeMonster("A_UNREG", "NEC_MON_001", 10, 3, 0, sourceCard: null);
            var unregEnemy = new RuntimeEnemy("E_UNREG", "ENE_1F_GHO_001", 10, 3, 0, isBoss: false);
            ctx.Allies.Add(unregAlly);
            ctx.Enemies.Add(unregEnemy);
            Assert.IsFalse(unregAlly.EntityId.HasValue);
            Assert.IsFalse(unregEnemy.EntityId.HasValue);

            int crystalBefore = ctx.Player.CurrentCrystal;

            Assert.IsFalse(ctx.TryAttack(unregAlly, registeredEnemy).Accepted);
            Assert.AreEqual(0, unregAlly.AttacksConsumedThisTurn, "미등록 아군 공격 거부 시 상태 변경 0");

            Assert.IsFalse(ctx.TryAttack(registeredAlly, unregEnemy).Accepted);
            Assert.AreEqual(0, registeredAlly.AttacksConsumedThisTurn, "미등록 적 공격 거부 시 상태 변경 0");

            // IMP-024A: 직접 희생 API 제거 (RD08-S01). 미등록 아군을 고른 희생 카드는 ① 거부, 변화 0.
            Assert.AreNotEqual(PlayResult.Ok, SacrificeTestSupport.SacrificeByBloodRite(ctx, unregAlly, topUpCrystal: false));
            Assert.IsFalse(unregAlly.IsDead, "희생 거부 시 상태 변경 0");
            Assert.AreEqual(crystalBefore, ctx.Player.CurrentCrystal);

            Assert.IsFalse(ctx.TryMoveAlly(unregAlly, SlotPosition.Middle));
            Assert.IsNull(ctx.Field.PositionOf(unregAlly));

            // 세션 종료 후에는 정상 등록됐던 아군·적에 대해서도 입력 경로가 모두 거부되고 상태 변화가 없다 (`RD-02` §8)
            ctx.Ids.EndSession();
            Assert.IsFalse(ctx.TryAttack(registeredAlly, registeredEnemy).Accepted);
            Assert.AreEqual(0, registeredAlly.AttacksConsumedThisTurn);
            Assert.AreNotEqual(PlayResult.Ok, SacrificeTestSupport.SacrificeByBloodRite(ctx, registeredAlly, topUpCrystal: false));
            Assert.IsFalse(registeredAlly.IsDead);
            Assert.IsFalse(ctx.TryMoveAlly(registeredAlly, SlotPosition.Middle));
            Assert.AreEqual(SlotPosition.Front, ctx.Field.PositionOf(registeredAlly));
        }

        [Test]
        public void RunDeckAndIdRegistry_StaySynchronizedAcrossAddRemoveAndEventRemoval()
        {
            var run = RunFlow.NewRun("RUN-SYNC", 123L, "NEC", 80, StageOneBattleSim.NecStartDeck,
                Array.Empty<string>(), tutorialEnabled: false, mode: RunMode.FiveFloors);
            int initialCount = run.Deck.Count;
            var added = run.AddCard("NEC_MON_001");
            var addedId = new RunInstanceId(run.IdRegistry.RunId, RunInstanceKind.Card, added.InstanceId);
            Assert.IsTrue(run.IdRegistry.Validate(addedId, RunInstanceKind.Card).IsValid);

            // 직접 제거 시 덱과 레지스트리가 함께 폐기 상태로 전환되고 재발급되지 않는다
            Assert.IsTrue(run.RemoveCard(added));
            Assert.IsFalse(run.Deck.Contains(added));
            Assert.AreEqual(IdValidationError.RetiredOrRemoved, run.IdRegistry.Validate(addedId, RunInstanceKind.Card).Error);
            var afterRemove = run.AddCard("NEC_MON_001");
            Assert.Greater(afterRemove.InstanceId, added.InstanceId);
            Assert.AreEqual(initialCount + 1, run.Deck.Count);

            // 공식 이벤트 카드 제거(잊힌 신전 선택지 2) 경로에서도 덱과 레지스트리가 함께 폐기 상태로 동기화된다 (LG-04)
            run.InitializeMap();
            int evtStage = -1;
            for (int i = 0; i < 9; i++) { if (run.Map.KindAt(1, i + 1) == NodeKind.Event) { evtStage = i; break; } }
            run.StageIndex = evtStage;
            run.NodeEventIds[run.CurrentNodeId] = "EVT_FORGOTTEN_SHRINE";
            Assert.IsTrue(OfficialEventFlow.Enter(run, Data, run.RunId, run.CurrentNodeId).Ok);
            var removeCandidate = run.Deck[0];
            var removeId = new RunInstanceId(run.IdRegistry.RunId, RunInstanceKind.Card, removeCandidate.InstanceId);
            Assert.IsTrue(run.IdRegistry.Validate(removeId, RunInstanceKind.Card).IsValid);
            var evtRes = OfficialEventFlow.Select(run, Data, new OfficialEventRequest
            {
                RunId = run.RunId,
                NodeId = run.CurrentNodeId,
                Option = 2,
                RemoveInstanceId = removeCandidate.InstanceId
            });
            Assert.IsTrue(evtRes.Ok, evtRes.Reason);
            Assert.IsFalse(run.Deck.Any(c => c.InstanceId == removeCandidate.InstanceId));
            Assert.AreEqual(IdValidationError.RetiredOrRemoved, run.IdRegistry.Validate(removeId, RunInstanceKind.Card).Error);
        }
    }
}
