using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>예고의 종류. 화면이 아이콘과 이름을 고르는 데 쓴다 (RD-20 §9.1).</summary>
    public enum IntentAction
    {
        /// <summary>예고가 없다 (실행이 끝났거나 예고 전).</summary>
        None,
        /// <summary>등장한 라운드라 행동하지 않는다 (RV-20-06).</summary>
        Waiting,
        Attack,
        /// <summary>처형 공격. 조건이 맞지 않으면 일반 공격이 된다.</summary>
        Execution,
        Area,
        Summon,
        Curse,
        Status,
        Buff,
        Special,
        /// <summary>예고를 정할 때부터 행동 불가.</summary>
        Disabled
    }

    /// <summary>적 하나의 이번 라운드 예고 (DC-UI-BTL-06). Core 조회 값을 옮기기만 하며 화면은 추측해 채우지 않는다.</summary>
    public sealed class IntentView
    {
        public IntentAction Action;
        /// <summary>단일 대상의 전장 개체. 플레이어면 <see cref="TargetsPlayer"/>만 참이다.</summary>
        public string TargetUnitId;
        public string TargetDataId;
        public bool TargetsPlayer;
        /// <summary>광역의 지금 예상 대상.</summary>
        public string[] AreaUnitIds = new string[0];
        /// <summary>현재 상태 기준 한 번의 예상 피해. 실제 피해는 실행 직전에 정해진다 (P2).</summary>
        public int Damage;
        /// <summary>Core가 예상 피해를 주었다. 대상을 다시 골라야 하면 아직 정해지지 않았으므로 거짓이고, 화면은 0으로 채우지 않는다.</summary>
        public bool DamageKnown = true;
        public int Repeat = 1;
        /// <summary>플레이어가 이 예고 전체로 받을 예상 피해.</summary>
        public int PlayerDamage;
        public int SummonRequest;
        public string StatusId;
        public int StatusAmount;
        /// <summary>실행 직전에 대상이나 수치가 바뀔 수 있다.</summary>
        public bool CanChange;
        /// <summary>예고한 대상이 더는 유효하지 않아 실행 때 다시 고른다.</summary>
        public bool WillRetarget;
        public bool Blocked;
        /// <summary>지금 대상이 처형 조건을 채우고 있다. 처형을 확정하지 않는다 (RD-20 §9.2).</summary>
        public bool ExecuteRisk;
        /// <summary>이 예고대로면 발동할 함정의 설치 순서 번호(1부터), 발동 순서 (DC-TRP-10).</summary>
        public int[] Traps = new int[0];

        internal static IntentView Of(BattleContext battle, RuntimeEnemy enemy)
        {
            var view = new IntentView();
            var entries = battle.IntentEntries.Where(e => e.Enemy == enemy).ToList();
            if (entries.Count == 0)
            {
                view.Action = enemy.SpawnRound >= battle.Turn && !battle.IsBattleEnded ? IntentAction.Waiting : IntentAction.None;
                return view;
            }
            var left = entries.Where(e => e.Status == IntentExecutionStatus.Pending).ToList();
            if (entries[0].Intent.State == IntentState.Disabled)
            {
                view.Action = IntentAction.Disabled;
                return view;
            }
            if (left.Count == 0) return view;
            var installed = battle.Traps.Installed.ToList();
            view.Traps = battle.Traps.PreviewTriggers(enemy.EntityId.Value).Select(t => installed.IndexOf(t) + 1).ToArray();
            var first = left[0];
            view.Action = ActionOf(first);
            view.Repeat = left.Count;
            view.SummonRequest = first.Intent.SummonCount;
            var status = left.Select(e => e.Intent).FirstOrDefault(i => i.StatusKind.HasValue);
            if (status != null)
            {
                view.StatusId = StatusView.OfficialIdOf(status.StatusKind.Value);
                view.StatusAmount = status.StatusStacks;
            }
            var target = first.Intent.TargetId;
            if (target.HasValue)
            {
                var unit = battle.Allies.FirstOrDefault(a => target.Equals(a.EntityId));
                view.TargetsPlayer = target.Equals(battle.Player?.EntityId);
                view.TargetUnitId = unit?.UnitId;
                view.TargetDataId = unit?.DataId;
            }
            foreach (var entry in left)
            {
                var preview = battle.PreviewIntent(entry.Intent.IntentId);
                view.Blocked |= preview.WillBeBlocked;
                if (entry == first)
                {
                    view.Damage = preview.ExpectedHits.Count == 0 ? 0 : preview.ExpectedHits.Max(h => h.Damage);
                    view.WillRetarget = target.HasValue && !preview.TargetStillValid;
                    view.DamageKnown = !view.WillRetarget;
                    view.CanChange = target.HasValue || preview.ExpectedHits.Count > 0 || view.Action == IntentAction.Summon;
                    view.AreaUnitIds = preview.AreaTargets.Select(id => battle.Allies.FirstOrDefault(a => id.Equals(a.EntityId))?.UnitId).Where(id => id != null).ToArray();
                    if (view.Action == IntentAction.Area) view.TargetsPlayer = preview.AreaTargets.Any(id => id.Equals(battle.Player?.EntityId));
                    view.ExecuteRisk = !preview.WillBeBlocked && preview.TargetStillValid && EnemyAi.WouldExecute(battle, first);
                }
                if (!preview.WillBeBlocked)
                    view.PlayerDamage += preview.ExpectedHits.Where(h => h.TargetId.Equals(battle.Player?.EntityId)).Sum(h => h.Damage);
            }
            return view;
        }

        static IntentAction ActionOf(BattleContext.IntentEntry entry)
        {
            if (entry.Def?.ActionType == "Execution") return IntentAction.Execution;
            if (entry.Def?.ActionType == "AddCurseCard") return IntentAction.Curse;
            switch (entry.Intent.Category)
            {
                case IntentCategory.DirectAttack: return IntentAction.Attack;
                case IntentCategory.MonsterArea:
                case IntentCategory.FullArea: return IntentAction.Area;
                case IntentCategory.Summon: return IntentAction.Summon;
                case IntentCategory.StatusApply: return IntentAction.Status;
                case IntentCategory.Buff: return IntentAction.Buff;
                case IntentCategory.Disabled: return IntentAction.Disabled;
                default: return IntentAction.Special;
            }
        }
    }

    /// <summary>능력치가 정의의 기본값과 달라진 까닭 (`RD-20` §6.2).</summary>
    public enum StatPartKind
    {
        Base,
        /// <summary>이번 전투에서 쌓인 증감. 사망 또는 전투 종료까지 남는다.</summary>
        Combat,
        /// <summary>남은 라운드가 있는 효과.</summary>
        Timed,
        NodeBuff,
        Relic,
        Position
    }

    /// <summary>유효 능력치를 이루는 값 하나. 화면은 더하거나 나누지 않고 그대로 보인다.</summary>
    public sealed class StatPartView
    {
        public StatPartKind Kind;
        public int Amount;
        /// <summary>출처의 정의 ID. 모르면 null.</summary>
        public string DefinitionId;
        /// <summary>남은 라운드. 기한이 없으면 null.</summary>
        public int? Rounds;

        internal static List<StatPartView> Of(RuntimeStat stat)
        {
            var parts = new List<StatPartView> { new StatPartView { Kind = StatPartKind.Base, Amount = stat.BaseValue } };
            int combat = stat.FinalValue - stat.BaseValue;
            if (combat != 0) parts.Add(new StatPartView { Kind = StatPartKind.Combat, Amount = combat });
            return parts;
        }
    }

    /// <summary>특성 한도를 세는 단위 (`RD-15` 몬스터 표). 개체 한도와 원본 카드 한도는 다르다.</summary>
    public enum TraitLimitScope
    {
        /// <summary>개체별, 라운드마다 다시 찬다.</summary>
        Round,
        /// <summary>개체별 전투 한도. 새로 소환된 개체는 처음부터 센다.</summary>
        Entity,
        /// <summary>원본 카드별 전투 한도. 재소환·부활해도 이어진다.</summary>
        OriginalCard
    }

    /// <summary>한도가 있는 특성 하나의 남은 횟수 (`RD-20` §6.2 "남은 횟수 / 최대 횟수").</summary>
    public sealed class TraitLimitView
    {
        public string EffectId;
        public OfficialTraitTrigger Trigger;
        public OfficialTraitKind Kind;
        /// <summary>효과를 받는 쪽.</summary>
        public OfficialTraitScope Target;
        /// <summary>상태를 거는 특성이면 그 상태.</summary>
        public StatusType? Status;
        /// <summary>다른 아군의 죽음 가운데 토큰만 세는 특성.</summary>
        public bool TokenOnly;
        public TraitLimitScope Scope;
        public int Remaining;
        public int Max;
    }

    /// <summary>설치한 함정 하나 (DC-UI-BTL-10). 순서가 곧 발동 순서다.</summary>
    public sealed class InstalledTrapView
    {
        /// <summary>1부터. 화면의 칸 번호와 같다.</summary>
        public int Order;
        public string CardId;
        public TrapCondition Condition;
        /// <summary>적에게 부여될 때를 기다리는 상태. 다른 조건이면 null.</summary>
        public string ConditionStatusId;
        public TrapEffectView[] Effects = new TrapEffectView[0];
        /// <summary>남은 라운드. 기한이 없으면 null.</summary>
        public int? RoundsLeft;

        internal static InstalledTrapView[] Of(BattleContext battle) => battle.Traps.Installed.Select((trap, i) => new InstalledTrapView
        {
            Order = i + 1,
            CardId = trap.Card.CardId,
            Condition = trap.Definition.Condition,
            ConditionStatusId = trap.Definition.ConditionStatus.HasValue ? StatusView.OfficialIdOf(trap.Definition.ConditionStatus.Value) : null,
            Effects = trap.Definition.Steps.Select(s => new TrapEffectView
            {
                Kind = s.Kind,
                Amount = s.Amount,
                StatusId = s.Status.HasValue ? StatusView.OfficialIdOf(s.Status.Value) : null,
                AllEnemies = trap.Definition.Scope == TrapDataSchema.ScopeAllEnemies
            }).ToArray(),
            RoundsLeft = trap.RoundsLeft(battle.Turn)
        }).ToArray();
    }

    /// <summary>함정 효과 한 단계. 값은 공식 데이터 그대로다.</summary>
    public sealed class TrapEffectView
    {
        public TrapStepKind Kind;
        public int Amount;
        public string StatusId;
        public bool AllEnemies;
    }

    /// <summary>보스 본체 전용 표시 값 (DC-UI-BTL-03).</summary>
    public sealed class BossInfoView
    {
        public int Step;
        public int Phase;
        public int PhaseCount;
        /// <summary>이 HP 이하가 되면 다음 페이즈다. 한 페이즈뿐이면 0.</summary>
        public int PhaseHp;
        public int AreasLeft;
        /// <summary>이번 페이즈의 전체 광역 한도. 광역이 없는 보스는 0.</summary>
        public int AreaLimit;
        public int SummonsLeft;
        public int SummonLimit;
        /// <summary>도발하는 하수인이 있어 본체를 직접 공격할 수 없다. 스킬은 쓸 수 있다.</summary>
        public bool DirectAttackBlocked;
    }

    /// <summary>아군 몬스터가 이번 라운드에 공격할 수 있는지 (RD-20 §6.2).</summary>
    public enum AttackReadiness
    {
        /// <summary>남은 공격이 있다.</summary>
        Ready,
        /// <summary>소환·부활·융합 배치 라운드라 다음 라운드부터 공격한다.</summary>
        Waiting,
        /// <summary>공격 횟수를 다 썼다.</summary>
        Done,
        /// <summary>속박이나 기절로 직접 공격할 수 없다. 반격은 한다.</summary>
        Blocked
    }
}
