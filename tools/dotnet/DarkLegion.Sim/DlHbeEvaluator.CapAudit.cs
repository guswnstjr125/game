using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 상한 1개를 실제 Core로 밀어 본 관측 (H-SYNERGY-02, PM-F07). 상한보다 많이 시도해야 상한이 실제로 막았다고 말할 수 있다.
    /// </summary>
    public sealed class HSynergy02CapObservation
    {
        public string CapId { get; }
        public int OfficialLimit { get; }
        public int Attempted { get; }
        public int ObservedMaximum { get; }
        /// <summary>연쇄 상한처럼 넘으면 전투를 비상 중단해야 하는 항목인가.</summary>
        public bool MustEmergencyStop { get; }
        public bool EmergencyStopped { get; }
        public string Source { get; }

        public HSynergy02CapObservation(string capId, int officialLimit, int attempted, int observedMaximum, string source, bool mustEmergencyStop = false, bool emergencyStopped = false)
        {
            CapId = capId;
            OfficialLimit = officialLimit;
            Attempted = attempted;
            ObservedMaximum = observedMaximum;
            Source = source;
            MustEmergencyStop = mustEmergencyStop;
            EmergencyStopped = emergencyStopped;
        }
    }

    public static partial class DlHbeEvaluator
    {
        public const string CapHand = "HAND", CapFieldSlots = "ALLY_FIELD_SLOTS", CapTraps = "INSTALLED_TRAPS", CapShield = "SHIELD",
            CapBurn = "BURN", CapPoison = "POISON", CapQueue = "ACTION_QUEUE", CapTriggerDepth = "TRIGGER_DEPTH", CapExecute = "EXECUTE_PER_PROCESS",
            CapStarterRelic = "STARTER_RELIC_PER_COMBAT";

        /// <summary>관측이 상한을 어긴 항목. 상한까지 밀지 못했거나, 멈춰야 할 연쇄가 멈추지 않은 것도 통과로 치지 않는다.</summary>
        public static IReadOnlyList<string> FindCapViolations(IEnumerable<HSynergy02CapObservation> observations)
        {
            var list = new List<string>();
            foreach (var o in observations ?? throw new ArgumentNullException(nameof(observations)))
            {
                if (o.ObservedMaximum > o.OfficialLimit) list.Add($"CAP_EXCEEDED:{o.CapId}={o.ObservedMaximum}>{o.OfficialLimit}");
                if (o.Attempted <= o.OfficialLimit) list.Add($"CAP_NOT_EXERCISED:{o.CapId}(attempted={o.Attempted},limit={o.OfficialLimit})");
                if (o.MustEmergencyStop && !o.EmergencyStopped) list.Add($"CHAIN_NOT_STOPPED:{o.CapId}");
            }
            return list;
        }

        /// <summary>연쇄 상한 확인용 행동. 실행될 때마다 자신을 다시 넣는다. 게임 규칙이 아니라 Core 큐를 미는 도구다.</summary>
        private sealed class RepeatingAction : BattleAction
        {
            private readonly Action<BattleContext, RepeatingAction> _body;
            public RepeatingAction(Action<BattleContext, RepeatingAction> body) => _body = body;
            public override BattleActionType Type => BattleActionType.Trigger;
            public override void Execute(BattleContext context) => _body(context, this);
        }

        /// <summary>공식 카드 정의로 만든 빈 전투. 상한·한도 감사만 쓴다.</summary>
        private static BattleContext AuditBattle(OfficialProductCatalog catalog, IEnumerable<string> relics = null, int deckSize = 0)
        {
            const string filler = CardPrefix + "NEC_SM01";
            var battle = new BattleContext(ScenarioSeed) { Cards = catalog.Cards, EnemyKits = new EnemyKitCatalog() };
            var deck = Enumerable.Range(1, deckSize).Select(i => catalog.Cards.Get(filler).CreateCard(i));
            battle.Player = new RuntimePlayer("P", OfficialClassStartConfig.OfficialStartHp, new RuntimeDeck(deck, battle.Random));
            battle.EventSink = new RecordingBattleEventSink();
            foreach (string r in relics ?? Array.Empty<string>()) battle.Relics.Add(r);
            OfficialRelicEffects.Attach(battle);
            return battle;
        }

        private static PlayResult AuditPlay(BattleContext battle, string cardId, int instanceId, RuntimeUnit target = null)
        {
            var card = battle.Cards.Get(cardId).CreateCard(instanceId);
            card.IsFromRunDeck = true;
            if (!battle.Player.Deck.AddToHand(card)) throw new InvalidOperationException("감사 전투의 손패가 가득 찼습니다: " + cardId);
            battle.Player.CurrentCrystal += card.Cost;
            var result = battle.PlayCard(card, target);
            if (result != PlayResult.Ok) battle.Player.Deck.DiscardFromHand(card);
            return result;
        }

        /// <summary>각 상한을 공식 값보다 많이 밀어 넣고 Core가 실제로 도달한 최댓값을 잰다.</summary>
        public static IReadOnlyList<HSynergy02CapObservation> ObserveRuntimeCaps(OfficialCoreSimulator simulator)
        {
            if (simulator == null) throw new ArgumentNullException(nameof(simulator));
            var catalog = simulator.Catalog;
            var list = new List<HSynergy02CapObservation>();

            const int handLimit = 10, slotLimit = 4, trapLimit = 3, shieldLimit = 99, dotLimit = 20;

            var hand = AuditBattle(catalog, deckSize: handLimit + 5);
            hand.Player.Deck.Draw(handLimit + 5);
            list.Add(new HSynergy02CapObservation(CapHand, handLimit, handLimit + 5, hand.Player.Deck.Hand.Count, "RuntimeDeck.Draw"));

            var field = AuditBattle(catalog);
            for (int i = 0; i <= slotLimit; i++)
            {
                field.Field.TrySummonAlly(new RuntimeMonster("A" + i, CardPrefix + "NEC_SM01", 6, 2, 0, null, false), null, field);
                field.Queue.Process();
            }
            list.Add(new HSynergy02CapObservation(CapFieldSlots, slotLimit, slotLimit + 1, field.Allies.Count(a => !a.IsDead), "BattleField.TrySummonAlly"));

            var traps = AuditBattle(catalog);
            traps.StartPlayerTurn();
            for (int i = 0; i <= trapLimit; i++) AuditPlay(traps, CardPrefix + "COM_TR01", 100 + i);
            list.Add(new HSynergy02CapObservation(CapTraps, trapLimit, trapLimit + 1, traps.Traps.Installed.Count, "BattleContext.PlayCard(trap)"));

            foreach (var (id, status, limit) in new[] { (CapShield, StatusType.Shield, shieldLimit), (CapBurn, StatusType.Burn, dotLimit), (CapPoison, StatusType.Poison, dotLimit) })
            {
                var b = AuditBattle(catalog);
                var ally = new RuntimeMonster("A", CardPrefix + "NEC_SM01", 6, 2, 0, null, false);
                b.Field.TrySummonAlly(ally, null, b);
                b.Queue.Process();
                for (int i = 0; i < 2; i++) ally.Statuses.Apply(status, limit, b);
                list.Add(new HSynergy02CapObservation(id, limit, limit * 2, status == StatusType.Shield ? ally.Shield : ally.Statuses.Stacks(status), "StatusContainer.Apply"));
            }

            list.Add(ObserveChain(catalog, CapQueue, BattleLimits.MaxQueueCount, (ctx, count) =>
            {
                int queued = 0;
                while (queued <= BattleLimits.MaxQueueCount && ctx.Queue.TryEnqueueMain(new RepeatingAction((c, a) => { }))) queued++;
                return (BattleLimits.MaxQueueCount + 1, queued);
            }));
            list.Add(ObserveChain(catalog, CapTriggerDepth, BattleLimits.MaxTriggerDepth, (ctx, count) =>
            {
                int deepest = 0;
                Action<BattleContext, RepeatingAction> body = null;
                // 깊이는 효과가 효과를 낳을 때마다 1씩 는다. 처리 도중 다시 Process해 한 번의 비우기 한도에 먼저 걸리지 않게 한다.
                body = (c, a) =>
                {
                    deepest = Math.Max(deepest, c.Queue.CurrentTriggerDepth);
                    if (c.Queue.EnqueueTrigger(new RepeatingAction(body))) c.Queue.Process();
                };
                ctx.Queue.EnqueueTrigger(new RepeatingAction(body));
                ctx.Queue.Process();
                return (deepest + 1, deepest);
            }));
            list.Add(ObserveChain(catalog, CapExecute, BattleLimits.MaxExecutePerProcess, (ctx, count) =>
            {
                int executed = 0;
                Action<BattleContext, RepeatingAction> body = null;
                body = (c, a) => { executed++; c.Queue.EnqueueMain(new RepeatingAction(body)); };
                ctx.Queue.EnqueueMain(new RepeatingAction(body));
                ctx.Queue.Process();
                return (executed + 1, executed);
            }));

            // 구원의 성서(S04)는 회복이 회복을 부를 수 있는 유일한 시작 유물이다. 기회가 두 번 이상인 전투에서 한 번만 발동해야 한다.
            var holy = GimmickScenarios().Single(s => s.ClassId == "HOL");
            var policy = new ScriptedScenarioPolicy(holy.Script);
            simulator.RunScenarioBattle(ScenarioRequest("HOL", holy.EncounterId, holy.MaxTurns), policy, run => ReplaceDeck(run, holy.Deck), out var tel);
            var bt = tel.Battles.Single();
            int fired = bt.RelicTriggerCounts.TryGetValue(RelicIds.StarterScripture, out int n) ? n : 0;
            list.Add(new HSynergy02CapObservation(CapStarterRelic, 1, bt.Gimmicks.Revives, fired, "RD17-S04 in " + holy.EncounterId));
            return list;
        }

        private static HSynergy02CapObservation ObserveChain(OfficialProductCatalog catalog, string id, int limit, Func<BattleContext, int, (int Attempted, int Observed)> push)
        {
            var ctx = AuditBattle(catalog);
            var (attempted, observed) = push(ctx, limit);
            return new HSynergy02CapObservation(id, limit, attempted, observed, "QueueProcessor", mustEmergencyStop: true, emergencyStopped: ctx.Queue.EmergencyStopped);
        }

        // ---------- H-RELIC-01: NBP4 순서·Δ=0 한도 ----------

        /// <summary>전투 시작 효과의 공식 순서 NBP4: 층 유지 효과 → 노드 버프 → 유물 (RD-21 §7). 셋이 모두 있어야 순서를 확인한 것이다.</summary>
        public static IReadOnlyList<string> FindNbp4Violations(IEnumerable<BattleMeasurementSourceKind> battleStartSources)
        {
            var seen = (battleStartSources ?? throw new ArgumentNullException(nameof(battleStartSources))).ToArray();
            var order = new[] { BattleMeasurementSourceKind.FloorDebuff, BattleMeasurementSourceKind.NodeBuff, BattleMeasurementSourceKind.Relic };
            var issues = order.Where(k => !seen.Contains(k)).Select(k => "NBP4_STAGE_NOT_OBSERVED:" + k).ToList();
            for (int i = 1; i < order.Length; i++)
                if (seen.Contains(order[i - 1]) && seen.Contains(order[i]) && Array.LastIndexOf(seen, order[i - 1]) > Array.IndexOf(seen, order[i]))
                    issues.Add($"NBP4_ORDER_VIOLATED:{order[i]} before {order[i - 1]}");
            return issues;
        }

        /// <summary>플레이어가 받은 상태의 원천과 유물 발동만 적는다.</summary>
        private sealed class SourceRecorder : IBattleMeasurementObserver
        {
            public readonly List<BattleMeasurementSourceKind> PlayerGrants = new List<BattleMeasurementSourceKind>();
            public readonly List<string> Relics = new List<string>();
            public void OnDamageApplied(in BattleDamageMeasurement measurement) { }
            public void OnHealApplied(in BattleHealMeasurement measurement) { }
            public void OnRelicTriggered(string relicId, int turn) => Relics.Add(relicId);
            public void OnRelicOpportunity(string relicId, int turn) { }
            public void OnStateChanged(in BattleStateChange c)
            {
                if (c.Kind == BattleStateChangeKind.StatusChanged && c.UnitIsPlayer && c.After > c.Before) PlayerGrants.Add(c.Source.Kind);
            }
            public void OnEventRecorded(BattleEventRecord record, int turn) { }
            public void OnEnemyActionCancelled(string enemyId, int expectedDamage, string reason, int turn) { }
        }

        /// <summary>성전 압박·플레이어 Shield 버프·뼈 부적을 함께 가진 실제 공식 전투를 열어 전투 시작 효과의 원천 순서를 읽는다.</summary>
        public static IReadOnlyList<BattleMeasurementSourceKind> ObserveBattleStartSources(OfficialCoreSimulator simulator)
        {
            if (simulator == null) throw new ArgumentNullException(nameof(simulator));
            var recorder = new SourceRecorder();
            simulator.OpenScenarioBattle(ScenarioRequest("NEC", "ENC.F1.N1", 1), run =>
            {
                if (!RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, "FD.CRUSADE_PRESSURE", "dlhbe-nbp4-audit", out _, out var result))
                    throw new InvalidOperationException("성전 압박을 갖추지 못했습니다: " + result);
                var buff = NodeBuffDefinition.OfficialPlayerShield;
                run.NodeBuffs.Add(new RunNodeBuff(
                    run.EnsureIdRegistry().IssueNodeBuff(new StaticContentId(StaticContentKind.NodeBuff, buff.Id)), buff.Id, buff.EffectKind, buff.Value,
                    remainingNodes: 1, acquiredNodeId: "dlhbe-previous-node", acquiredFloor: run.Floor, acquisitionOrder: run.NextNodeBuffAcquisitionOrder++));
                run.Relics.Add(RelicIds.NormalBoneCharm);
            }, recorder);
            return recorder.PlayerGrants;
        }

        /// <summary>
        /// 철 파편(N05)으로 ΔShield = 0이면 라운드 한도를 쓰지 않는지 본다 (RD-21 §17.2 경계 7·11).
        /// 엄폐 4로 95→99가 되면 더할 자리가 없어 발동하지 않고, 같은 라운드의 다음 엄폐에서 한 번 발동하고, 그다음에는 발동하지 않아야 한다.
        /// </summary>
        public static IReadOnlyList<int> ObserveDeltaZeroTriggers(OfficialCoreSimulator simulator)
        {
            if (simulator == null) throw new ArgumentNullException(nameof(simulator));
            const string cover = CardPrefix + "COM_SS02";
            var battle = AuditBattle(simulator.Catalog, new[] { RelicIds.NormalIronShard });
            var recorder = new SourceRecorder();
            battle.MeasurementObserver = recorder;
            var full = new RuntimeMonster("A1", CardPrefix + "NEC_SM01", 6, 2, 0, null, false);
            var empty = new RuntimeMonster("A2", CardPrefix + "NEC_SM01", 6, 2, 0, null, false);
            foreach (var m in new[] { full, empty }) { battle.Field.TrySummonAlly(m, null, battle); battle.Queue.Process(); }
            battle.StartPlayerTurn();
            full.Statuses.Apply(StatusType.Shield, StatusContainer.MaxShield - 4, battle);
            var counts = new List<int>();
            int id = 200;
            foreach (var target in new[] { full, empty, empty })
            {
                if (AuditPlay(battle, cover, id++, target) != PlayResult.Ok) throw new InvalidOperationException("엄폐를 쓰지 못했습니다.");
                counts.Add(recorder.Relics.Count(r => r == RelicIds.NormalIronShard));
            }
            return counts;
        }
    }
}
