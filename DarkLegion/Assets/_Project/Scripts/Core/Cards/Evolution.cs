using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// 진화 단계·경로 (`RD-09` E01, `RD-18` EvolutionPathDef from·to·weight). 단계별 필요 라운드·결과 정의·활성화 필요 여부는
    /// RD-15 콘텐츠가 공급한다. 공통 레벨 공식이나 성장 수치를 두지 않는다. 경로가 없는 정의는 최종 단계다.
    /// </summary>
    public sealed class EvolutionCatalog
    {
        private readonly Dictionary<string, (int rounds, bool activation)> _stages = new Dictionary<string, (int, bool)>();
        private readonly Dictionary<string, List<(string to, int weight)>> _paths = new Dictionary<string, List<(string, int)>>();

        /// <summary>진화 가능한 단계: 이 단계에서 다음 단계로 가는 데 필요한 생존 라운드(양수)와 활성화 필요 여부 (A-08).</summary>
        public void AddStage(string monsterId, int requiredRounds, bool requiresActivation = false)
        {
            if (string.IsNullOrEmpty(monsterId)) throw new System.ArgumentException("monster id required", nameof(monsterId));
            if (requiredRounds <= 0) throw new System.ArgumentOutOfRangeException(nameof(requiredRounds), "required rounds must be positive");
            _stages[monsterId] = (requiredRounds, requiresActivation);
        }

        /// <summary>진화 경로 (EvolutionPathDef). 같은 출발 단계의 경로는 등록 순서로 가중치 구간을 나눈다.</summary>
        public void AddPath(string fromMonsterId, string toMonsterId, int weight)
        {
            if (string.IsNullOrEmpty(fromMonsterId) || string.IsNullOrEmpty(toMonsterId)) throw new System.ArgumentException("path ids required");
            if (weight <= 0) throw new System.ArgumentOutOfRangeException(nameof(weight), "weight must be positive");
            if (!_paths.TryGetValue(fromMonsterId, out var list)) _paths[fromMonsterId] = list = new List<(string, int)>();
            list.Add((toMonsterId, weight));
        }

        /// <summary>다음 단계가 있는 진화 가능 단계인지. 조회는 난수를 쓰지 않는다.</summary>
        public bool CanEvolve(string monsterId) =>
            monsterId != null && _stages.ContainsKey(monsterId) && _paths.TryGetValue(monsterId, out var list) && list.Count > 0;

        public int RequiredRounds(string monsterId) => _stages.TryGetValue(monsterId ?? "", out var s) ? s.rounds : 0;

        public bool RequiresActivation(string monsterId) => monsterId != null && _stages.TryGetValue(monsterId, out var s) && s.activation;

        public int TotalWeight(string monsterId) =>
            monsterId != null && _paths.TryGetValue(monsterId, out var list) ? list.Sum(p => p.weight) : 0;

        /// <summary>경로가 여럿이면 Core RNG 1회가 필요하다 (A-08: 어린 늑대 첫 전이만).</summary>
        public bool IsBranching(string monsterId) => monsterId != null && _paths.TryGetValue(monsterId, out var list) && list.Count > 1;

        /// <summary>
        /// 추첨 값 roll ∈ [0, 가중치 합)으로 경로를 고르는 순수 함수. 등록 순서대로 누적 구간을 쓴다
        /// (예: 90·10이면 0~89 → 첫 경로, 90~99 → 둘째 경로).
        /// </summary>
        public string SelectPath(string fromMonsterId, int roll)
        {
            if (fromMonsterId == null || !_paths.TryGetValue(fromMonsterId, out var list) || list.Count == 0)
                throw new System.InvalidOperationException($"{fromMonsterId} has no evolution path");
            int total = list.Sum(p => p.weight);
            if (roll < 0 || roll >= total) throw new System.ArgumentOutOfRangeException(nameof(roll));
            int upper = 0;
            foreach (var (to, weight) in list)
            {
                upper += weight;
                if (roll < upper) return to;
            }
            throw new System.InvalidOperationException("unreachable");
        }

        /// <summary>다음 단계가 될 수 있는 정의 ID, 등록 순서. 진화하지 않으면 빈 목록이다.</summary>
        public IReadOnlyList<string> NextForms(string monsterId) =>
            monsterId != null && _paths.TryGetValue(monsterId, out var list) ? list.Select(p => p.to).ToArray() : new string[0];

        internal string OnlyPath(string fromMonsterId) => _paths[fromMonsterId][0].to;
    }

    /// <summary>진화 자격과 단계 9 처리 (`RD-09` E01~E03). 상태를 바꾸지 않는 조회만 담는다.</summary>
    internal static class EvolutionRules
    {
        /// <summary>
        /// 단계 9 후보 (E02): 진화 권한(현재 정의의 소유 클래스 BEA·NEU), 살아 있는 전장 개체, 다음 단계 있음,
        /// 라운드 시작부터 전장에 있었음(소환·부활 라운드 제외), 활성화가 필요하면 라운드 시작 전에 활성화됨, 이번 경계 미판정.
        /// </summary>
        internal static bool IsCandidate(BattleContext ctx, RuntimeMonster m)
        {
            var catalog = ctx.Evolution;
            if (catalog == null || m == null || m.IsDead || m.DeathConfirmed || m.IsToken) return false;
            if (!ctx.Allies.Contains(m) || !ctx.Field.PositionOf(m).HasValue || !m.EntityId.HasValue) return false;
            if (!HasAuthority(ctx, m.DataId) || !catalog.CanEvolve(m.DataId)) return false;
            if (m.SpawnRound >= ctx.Turn || (m.RevivedRound.HasValue && m.RevivedRound.Value >= ctx.Turn)) return false;
            if (catalog.RequiresActivation(m.DataId)
                && !(m.EvolutionActivated && m.EvolutionActivatedRound.HasValue && m.EvolutionActivatedRound.Value < ctx.Turn)) return false;
            return m.LastEvolutionCheckRound != ctx.Turn;
        }

        internal static bool HasAuthority(BattleContext ctx, string dataId)
        {
            var def = ctx.Cards?.Get(dataId);
            return def != null && def.Type == CardType.Monster && ClassAbilityRules.Allows(def.Class, ClassAbility.Evolution);
        }

        /// <summary>활성화 효과를 받을 수 있는지 (A-08): 살아 있는 전장 아군, 활성화 필요 단계, 아직 미활성.</summary>
        internal static bool CanActivate(BattleContext ctx, RuntimeMonster m) =>
            m != null && !m.IsDead && ctx.Allies.Contains(m) && ctx.Field.PositionOf(m).HasValue && ctx.IsValidLiveUnit(m, requireTargetable: false)
            && ctx.Evolution != null && ctx.Evolution.RequiresActivation(m.DataId) && !m.EvolutionActivated && HasAuthority(ctx, m.DataId);

        /// <summary>
        /// 단계 9 진화 처리 (E02·E03). 지속 피해·만료와 파생 처리가 끝난 뒤 후보를 한 번 확정하고 등장 순서대로 개체 Main을 처리한다.
        /// 앞 후보의 Main과 파생 Death·Trigger를 모두 처리한 경계마다 종료 조건을 확인해, 충족되면 새 진화를 등록하지 않는다.
        /// </summary>
        internal static void RunRoundEndPhase(BattleContext ctx)
        {
            if (ctx.Evolution == null || ctx.Queue.EmergencyStopped) return;
            var candidates = ctx.Allies.Where(m => IsCandidate(ctx, m))
                .OrderBy(m => m.EntityId.Value.Sequence)
                .Select(m => (Unit: m, Id: m.EntityId.Value, Stage: m.EvolutionStage))
                .ToList();
            foreach (var (unit, id, stage) in candidates)
            {
                if (ctx.Queue.EmergencyStopped || ctx.IsEndConditionMet()) return;
                ctx.Queue.EnqueueMain(new EvolutionAction { Unit = unit, ExpectedEntityId = id, ExpectedStage = stage });
                ctx.Queue.Process();
            }
        }
    }

    /// <summary>
    /// 개체별 진화 Main (`RD-09` E03, §7). 생존·동일 개체·단계를 다시 확인해 무효 후보는 건너뛴다(난수·사건 없음).
    /// 유효하면 진행도 +1, 임계 도달 시 한 단계만 전이하고 새 진행도 0. 분기 경로만 Core RNG 1회를 쓴다.
    /// </summary>
    internal sealed class EvolutionAction : BattleAction
    {
        public RuntimeMonster Unit;
        public BattleEntityId ExpectedEntityId;
        public int ExpectedStage;

        public override BattleActionType Type => BattleActionType.Trigger;

        public override void Execute(BattleContext context)
        {
            var m = Unit;
            if (m == null || !m.EntityId.HasValue || !m.EntityId.Value.Equals(ExpectedEntityId) || m.EvolutionStage != ExpectedStage
                || !EvolutionRules.IsCandidate(context, m)) return;
            var catalog = context.Evolution;
            string from = m.DataId;
            int before = m.EvolutionProgress;
            m.LastEvolutionCheckRound = context.Turn;
            m.EvolutionProgress = before + 1;
            var events = context.Events;
            int? cause = CauseEventSequence ?? events.CurrentCauseSequence;
            if (events.HasActiveJu)
                events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary, BattleEventKind.EvolutionProgressed,
                    BattleEventSource.Evolution, cause, targetEntityId: m.EntityId, afterValue: m.EvolutionProgress,
                    detailCode: $"{from}:{m.EvolutionStage}:{before}>{m.EvolutionProgress}");
            if (m.EvolutionProgress < catalog.RequiredRounds(from)) return;

            int? roll = null;
            string to;
            if (catalog.IsBranching(from))
            {
                roll = context.Random.Next(0, catalog.TotalWeight(from));
                to = catalog.SelectPath(from, roll.Value);
            }
            else to = catalog.OnlyPath(from);
            var def = context.Cards.Get(to);
            if (def == null || def.Type != CardType.Monster)
                throw new System.InvalidOperationException($"evolution result {to} is not a monster definition");

            // §7: 이전 단계의 고유 능력·오라는 정의 ID로 판정하므로 정의 교체가 곧 제거·새 단계 등록이다 (중복 등록 없음).
            int stageBefore = m.EvolutionStage;
            m.ChangeDefinition(def.Id, def.Hp, def.Atk, def.Def);
            m.Level = def.Level;
            m.Tags.Remove("Soulbound");
            if (def.Soulbound) m.Tags.Add("Soulbound");
            var registry = context.Ids.EvolveEntity(m.EntityId.Value, m.StaticDefinitionId);
            if (!registry.IsValid) throw new System.InvalidOperationException("evolving entity is not registered: " + registry.Reason);
            // RD-10 S03·RD-09 R3-D: 이전 단계 능력의 구독(능력/단계 키 = 이전 정의)을 해제한 뒤 전이 사건을 발행한다.
            context.Triggers.ReleaseSource(m, livingOnly: false, definitionId: from);
            m.EvolutionStage = stageBefore + 1;
            m.EvolutionProgress = 0;
            m.HasEvolved = true;
            OfficialMonsterTraitRuntime.OnEvolved(context, m, def);
            int? evolvedSeq = null;
            if (events.HasActiveJu)
                evolvedSeq = events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary, BattleEventKind.Evolved,
                    BattleEventSource.Evolution, cause, targetEntityId: m.EntityId, afterValue: roll, detailCode: $"{from}>{to}",
                    resolutionReason: $"Stage:{stageBefore}>{m.EvolutionStage};Hp:{m.CurrentHP}/{m.MaxHP.FinalValue}").Sequence;
            if (evolvedSeq.HasValue) events.PushCause(evolvedSeq.Value);
            try
            {
                context.Triggers.RaiseAllyEvolved(context, m);
            }
            finally
            {
                if (evolvedSeq.HasValue) events.PopCause(evolvedSeq.Value);
            }
        }

        public override string ToString() => $"Evolve {Unit?.UnitId}";
    }

    /// <summary>성장 특성 활성화 Main (`RD-09` A-08). 실행 직전 다시 확인하며, 무효면 아무것도 바꾸지 않는다.</summary>
    internal sealed class EvolutionActivationAction : BattleAction
    {
        public RuntimeMonster Target;
        public BattleEntityId? ExpectedEntityId;
        public RuntimeCard SourceCard;

        public override BattleActionType Type => BattleActionType.ApplyStatus;

        public override void Execute(BattleContext context)
        {
            if (Target == null || !Target.EntityId.HasValue || !Target.EntityId.Equals(ExpectedEntityId)
                || !EvolutionRules.CanActivate(context, Target)) return;
            Target.EvolutionActivated = true;
            Target.EvolutionActivatedRound = context.Turn;
            var events = context.Events;
            if (!events.HasActiveJu) return;
            int? cause = CauseEventSequence ?? events.CurrentCauseSequence;
            events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary, BattleEventKind.EvolutionActivated,
                BattleEventSource.Skill, cause, targetEntityId: Target.EntityId, cardInstanceId: SourceCard?.InstanceId, detailCode: Target.DataId);
        }

        public override string ToString() => $"ActivateEvolution {Target?.UnitId}";
    }
}
