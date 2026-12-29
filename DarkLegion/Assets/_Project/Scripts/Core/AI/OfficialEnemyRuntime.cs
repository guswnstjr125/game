using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    internal sealed class OfficialEnemyRuntime
    {
        private sealed class Actor
        {
            public int Step;
            public int Phase = 1;
            public bool UsedPhaseTwoArea;
            public bool SelectedPhaseTwoArea;
            public int SummonAttempts;
            public int SummonSuccesses;
            public OfficialCurseSpec Curse;
            public int SpawnCount;
            public int SpawnLimit;
        }

        private readonly OfficialCombatCatalog _catalog;
        private readonly HashSet<RuntimeEnemy> _createdEnemies = new HashSet<RuntimeEnemy>();
        private readonly Dictionary<RuntimeEnemy, Actor> _actors = new Dictionary<RuntimeEnemy, Actor>();
        private readonly Dictionary<string, int> _allocated = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _statusSuccesses = new Dictionary<string, int>(StringComparer.Ordinal);
        private int _nextUnit;
        private int _curseCount;

        internal OfficialEnemyRuntime(OfficialCombatCatalog catalog, OfficialEncounterDef encounter)
        {
            _catalog = catalog;
            foreach (var group in encounter.EnemyIds.Concat(encounter.QueueEnemyIds).GroupBy(id => id))
                _allocated.Add(group.Key, group.Count());
        }

        internal RuntimeEnemy CreateEnemy(string id)
        {
            var def = _catalog.Enemy(id);
            var enemy = new RuntimeEnemy($"{id}:{++_nextUnit}", id, def.Hp, def.Atk, def.Def,
                def.Kind == OfficialEnemyKind.Boss);
            _createdEnemies.Add(enemy);
            return enemy;
        }

        internal bool Owns(RuntimeEnemy enemy) => _createdEnemies.Contains(enemy);

        // 조회 전용 (RD-04 §6.6 카운터 1·3, RD-16 §4·§10 한도). 상태를 바꾸지 않는다.
        internal int AllocatedOf(string id) => _allocated.TryGetValue(id, out int n) ? n : 0;
        internal int SummonAttemptsOf(RuntimeEnemy enemy) => _actors.TryGetValue(enemy, out var a) ? a.SummonAttempts : 0;
        internal int SummonSuccessesOf(RuntimeEnemy enemy) => _actors.TryGetValue(enemy, out var a) ? a.SummonSuccesses : 0;
        internal int EffectSuccessesOf(string effectId) => _statusSuccesses.TryGetValue(effectId, out int n) ? n : 0;
        internal int BattleCurseCount => _curseCount;

        internal void ApplyInitialStatus(RuntimeEnemy enemy, BattleContext battle)
        {
            if (_catalog.Enemy(enemy.DataId).DefensiveTaunt)
                enemy.Statuses.Apply(StatusType.Taunt, 1, battle);
        }

        internal bool CanEnterField(BattleContext battle, string id)
        {
            int? limit = _catalog.Enemy(id).FieldConcurrentLimit;
            return !limit.HasValue || battle.Enemies.Count(e => !e.IsDead && e.DataId == id) < limit.Value;
        }

        private Actor State(RuntimeEnemy enemy)
        {
            if (!_actors.TryGetValue(enemy, out var actor))
                _actors.Add(enemy, actor = new Actor());
            return actor;
        }

        internal int PhaseOf(RuntimeEnemy enemy) =>
            enemy != null && enemy.IsBoss ? (_actors.TryGetValue(enemy, out var actor) ? actor.Phase : 1) : 0;

        internal bool TryAdvancePhase(RuntimeEnemy enemy)
        {
            if (!enemy.IsBoss || enemy.IsDead || enemy.DeathConfirmed) return false;
            var pattern = _catalog.BossPatternOf(enemy.DataId);
            var actor = State(enemy);
            if (pattern.PhaseMode != OfficialBossPhaseMode.TwoPhase || actor.Phase != 1
                || enemy.CurrentHP > pattern.PhaseTransitionHpThreshold) return false;
            actor.Phase = 2;
            return true;
        }

        internal IReadOnlyList<EnemyActionDef> Decide(RuntimeEnemy enemy)
        {
            var actor = State(enemy);
            actor.Step++;
            actor.SelectedPhaseTwoArea = false;
            actor.Curse = null;
            var def = _catalog.Enemy(enemy.DataId);

            var action = new EnemyActionDef
            {
                ActionId = $"{def.Id}:{actor.Step}",
                ActionType = "Attack",
                Value = 1,
                OfficialAttackEffect = def.AttackEffect
            };

            if (enemy.IsBoss)
            {
                var pattern = _catalog.BossPatternOf(enemy.DataId);
                var step = actor.Step <= pattern.Steps.Count ? pattern.Steps[actor.Step - 1] : null;
                var kind = step?.Kind ?? OfficialBossStepKind.BasicAttack;
                switch (kind)
                {
                    case OfficialBossStepKind.BasicAttack:
                        if (actor.Phase == 2 && !actor.UsedPhaseTwoArea)
                        {
                            SetArea(action, pattern.Phase2AreaDamage);
                            actor.SelectedPhaseTwoArea = actor.UsedPhaseTwoArea = true;
                        }
                        break;
                    case OfficialBossStepKind.DirectAttackWithEffect:
                        action.OfficialAttackEffect = step.AttackEffect;
                        break;
                    case OfficialBossStepKind.Summon:
                        SelectSummon(action, actor, step.SpawnEnemyId, step.SpawnCount, step.SpawnCombatLimit);
                        break;
                    case OfficialBossStepKind.CreateCurse:
                        action.ActionType = "AddCurseCard";
                        actor.Curse = step.Curse;
                        break;
                    case OfficialBossStepKind.ExecuteAttack:
                        action.ActionType = "Execution";
                        action.ExecuteThresholdNumerator = step.ExecuteThresholdNum;
                        action.ExecuteThresholdDenominator = step.ExecuteThresholdDen;
                        break;
                    case OfficialBossStepKind.PhaseAoE:
                        if (actor.Phase == step.RequiredPhase || !step.DiscardIfPhasePassed)
                            SetArea(action, step.AreaDamage);
                        break;
                }
                return new[] { action };
            }

            if (actor.Step == 1 && def.SummonEnemyId != null)
                SelectSummon(action, actor, def.SummonEnemyId, def.SummonCount, def.SummonCombatLimit);
            else if (actor.Step == def.CurseActionStep && def.Curse != null)
            {
                action.ActionType = "AddCurseCard";
                actor.Curse = def.Curse;
            }

            action.RepeatCount = action.ActionType == "Attack" ? def.AttackCount : 1;
            return Enumerable.Repeat(action, action.RepeatCount).ToArray();
        }

        private static void SetArea(EnemyActionDef action, int damage)
        {
            action.ActionType = "AoE";
            action.Target = "All";
            action.Value = damage;
        }

        private static void SelectSummon(EnemyActionDef action, Actor actor, string id, int count, int limit)
        {
            action.ActionType = "Summon";
            action.SpawnId = id;
            actor.SpawnCount = count;
            actor.SpawnLimit = limit;
        }

        internal void Undo(RuntimeEnemy enemy)
        {
            var actor = State(enemy);
            actor.Step--;
            if (actor.SelectedPhaseTwoArea) actor.UsedPhaseTwoArea = false;
        }

        internal void Execute(BattleContext battle, RuntimeEnemy enemy, EnemyActionDef action, RuntimeUnit target,
            EnemyIntent intent, int eventSequence)
        {
            var actor = State(enemy);
            switch (action.ActionType)
            {
                case "Summon":
                    SummonMinions(battle, enemy, action.SpawnId, actor.SpawnCount, actor.SpawnLimit);
                    return;
                case "AddCurseCard":
                    var curse = actor.Curse;
                    for (int i = 0; i < curse.CreateCount && _curseCount < curse.BattleSafetyCap
                        && battle.Player != null && !battle.Player.IsDead; i++)
                    {
                        battle.AddOfficialBattleCurse(curse);
                        _curseCount++;
                    }
                    return;
                default:
                    EnemyAi.Execute(battle, enemy, action, target, intent.Scope);
                    battle.Queue.Process();
                    if (action.ActionType == "Attack")
                        ApplyAttackEffect(battle, enemy, target, action.OfficialAttackEffect, intent, eventSequence);
                    return;
            }
        }

        /// <summary>소환 행동 한 번 (`RD-04` §10 M01~M07). 빈 칸이 모자라 버린 소환은 대기열로 보내지 않고 다시 나오지 않는다.</summary>
        internal void SummonMinions(BattleContext battle, RuntimeEnemy enemy, string id, int count, int limit)
        {
            var actor = State(enemy);
            if (actor.SummonAttempts >= limit)
            {
                RecordSummonResult(battle, enemy, id, count, 0, "SpawnLimit");
                return;
            }
            actor.SummonAttempts++;
            var def = _catalog.Enemy(id);
            _allocated.TryGetValue(id, out int allocated);
            int placed = 0;
            string reason = null;
            while (placed < count)
            {
                if (battle.CalculateEnemySummonAllowance(1) <= 0)
                {
                    reason = battle.Field.FreeUnreservedEnemySlotCount <= 0 ? "NoEmptySlot" : "SpawnLimit";
                    break;
                }
                if (def.CombatSpawnLimit.HasValue && allocated >= def.CombatSpawnLimit.Value || !CanEnterField(battle, id))
                {
                    reason = "SpawnLimit";
                    break;
                }
                var minion = CreateEnemy(id);
                minion.SummonedBy = enemy;
                if (!battle.TrySummonEnemy(enemy, minion))
                {
                    reason = "BattleStopped"; // 전투가 끝났거나 멈췄다. 그때까지의 결과는 남긴다.
                    break;
                }
                _allocated[id] = ++allocated;
                actor.SummonSuccesses++;
                placed++;
            }
            RecordSummonResult(battle, enemy, id, count, placed, reason);
        }

        /// <summary>요청 수, 실제 수, 버린 수, 모자란 까닭을 사건 하나로 남긴다 (상세 설계 §6.5.2).</summary>
        private static void RecordSummonResult(BattleContext battle, RuntimeEnemy enemy, string id, int count, int placed, string reason)
        {
            if (!battle.Events.HasActiveJu) return;
            int? cause = battle.Events.CurrentCauseSequence;
            battle.Events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary, BattleEventKind.EnemySummonResolved,
                BattleEventSource.Summon, cause, actorEntityId: enemy.EntityId, deltaValue: count, afterValue: placed,
                detailCode: id + ":" + (count - placed), resolutionReason: reason);
        }

        /// <summary>보스 본체의 행동 단계·페이즈·한도 (`RD-16` §3·§9). 조회 전용이다.</summary>
        internal BossInfoView BossInfoOf(BattleContext battle, RuntimeEnemy boss)
        {
            var pattern = _catalog.BossPatternOf(boss.DataId);
            _actors.TryGetValue(boss, out var actor);
            int step = actor?.Step ?? 0, phase = actor?.Phase ?? 1;
            bool two = pattern.PhaseMode == OfficialBossPhaseMode.TwoPhase;
            // 예고만 하고 아직 실행하지 않은 광역은 쓴 것이 아니다.
            bool pending = battle.IntentEntries.Any(e => e.Enemy == boss && e.Status == IntentExecutionStatus.Pending && e.Def?.ActionType == "AoE");
            int areaStep = 0;
            for (int i = 0; i < pattern.Steps.Count; i++)
                if (pattern.Steps[i].Kind == OfficialBossStepKind.PhaseAoE) areaStep = i + 1;
            bool areaUsed = phase == 1 ? step >= areaStep : actor.UsedPhaseTwoArea;
            int summonLimit = pattern.Steps.Where(s => s.Kind == OfficialBossStepKind.Summon).Sum(s => s.SpawnCombatLimit);
            return new BossInfoView
            {
                Step = step,
                Phase = phase,
                PhaseCount = two ? 2 : 1,
                PhaseHp = two ? pattern.PhaseTransitionHpThreshold : 0,
                AreaLimit = areaStep > 0 ? 1 : 0,
                AreasLeft = areaStep > 0 && (!areaUsed || pending) ? 1 : 0,
                SummonLimit = summonLimit,
                SummonsLeft = System.Math.Max(0, summonLimit - (actor?.SummonAttempts ?? 0)),
                DirectAttackBlocked = !boss.Statuses.Has(StatusType.Taunt) && battle.HasTauntingEnemy
            };
        }

        private void ApplyAttackEffect(BattleContext battle, RuntimeEnemy actor, RuntimeUnit target,
            OfficialAttackEffect effect, EnemyIntent intent, int eventSequence)
        {
            if (effect == null || target == null || target.IsDead || battle.IsBattleEnded || battle.Queue.EmergencyStopped
                || (effect.TargetScope == OfficialEffectTargetScope.AttackTargetMonster && !(target is RuntimeMonster))
                || (effect.FirstAttackOfActionOnly && intent.RepeatIndex != 1)) return;

            _statusSuccesses.TryGetValue(effect.EffectId, out int successes);
            if (effect.CombatSuccessLimit > 0 && successes >= effect.CombatSuccessLimit) return;
            int before = target.Statuses.Stacks(effect.Status);
            var previousMeasured = battle.CurrentMeasurementSource;
            battle.CurrentMeasurementSource = BattleMeasurementSource.OfUnit(actor); // 관측 이름표만 바꾼다. 사건 출처와 규칙은 그대로다.
            try { target.Statuses.Apply(effect.Status, effect.Amount, battle, StatusSource.Of(actor, effect.EffectId)); }
            finally { battle.CurrentMeasurementSource = previousMeasured; }
            if (effect.RequiresActualDurationIncrease && target.Statuses.Stacks(effect.Status) <= before) return;
            _statusSuccesses[effect.EffectId] = successes + 1;

            var floor = effect.FloorEffect;
            if (floor != null)
            {
                string cause = $"Battle:{battle.SessionId}:{battle.Events.ActiveJuId}:{eventSequence}";
                battle.TryInflictFloorDebuff(floor.Id, cause, floor.EffectKind, floor.Value,
                    purifiable: true, applyImmediately: !floor.AppliesFromNextBattle);
            }
        }
    }
}
