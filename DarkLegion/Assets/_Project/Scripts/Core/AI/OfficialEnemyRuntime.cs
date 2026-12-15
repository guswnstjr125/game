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
                    Summon(battle, enemy, actor, action.SpawnId);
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

        private void Summon(BattleContext battle, RuntimeEnemy enemy, Actor actor, string id)
        {
            if (actor.SummonAttempts >= actor.SpawnLimit) return;
            actor.SummonAttempts++;
            var def = _catalog.Enemy(id);
            _allocated.TryGetValue(id, out int allocated);
            for (int i = 0; i < actor.SpawnCount && battle.CalculateEnemySummonAllowance(1) > 0; i++)
            {
                if (def.CombatSpawnLimit.HasValue && allocated >= def.CombatSpawnLimit.Value) break;
                if (!CanEnterField(battle, id)) break;
                var minion = CreateEnemy(id);
                minion.SummonedBy = enemy;
                if (!battle.TrySummonEnemy(enemy, minion)) break;
                _allocated[id] = ++allocated;
                actor.SummonSuccesses++;
            }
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
            target.Statuses.Apply(effect.Status, effect.Amount, battle, StatusSource.Of(actor, effect.EffectId));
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
