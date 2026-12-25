using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>① 검증을 통과한 융합 선택의 불변 사본 (`RD-09` F01·F06). 실행 Main은 이 사본만 재검증한다.</summary>
    internal sealed class FusionSelection
    {
        public FusionMode Mode;
        public string RecipeId;
        public CardDefinition Result;
        /// <summary>전장 재료와 선택 시점 개체 ID (같은 개체인지 재검증, `RD08-V05`와 같은 생애 기준).</summary>
        public readonly List<(RuntimeMonster Unit, BattleEntityId? EntityId)> FieldMaterials = new List<(RuntimeMonster, BattleEntityId?)>();
        public readonly List<RuntimeCard> HandMaterials = new List<RuntimeCard>();
        /// <summary>전장 융합 결과의 공식 소환 시 특성 사전 선택 적 (IMP-090 F14 FS07). 없으면 null.</summary>
        public RuntimeEnemy SummonTarget;
        public BattleEntityId? SummonTargetId;
    }

    /// <summary>
    /// ELE 융합 공통 규칙 (`RD-09` §3·§4, IMP-025A). 융합 카드(<see cref="CardDefinition.FusionRecipeIds"/>)의 사용 요청을
    /// ① 검증하고, 실행 Main에서 같은 조건을 다시 확인한다. 거부는 상태·사건·난수 변화 0이다 (F04).
    /// 레거시 영구 융합(<see cref="FusionSystem"/>·런 FusionHistory)은 이 경로를 쓰지 않는다 (IP-01 §65 별도 검토).
    /// </summary>
    internal static class FusionRules
    {
        internal const string MaterialReason = "FusionMaterial";
        private const int MaterialCount = 2;

        /// <summary>① 융합 검증. 융합 카드가 아니면 융합 요청을 받지 않는다. 통과하면 <see cref="CardPlay.FusionSelection"/>을 채운다.</summary>
        internal static PlayResult Validate(BattleContext ctx, CardPlay play)
        {
            var request = play.Fusion;
            if (!play.Def.IsFusionCard) return request != null ? PlayResult.InvalidTarget : PlayResult.Ok;
            if (!ClassAbilityRules.Allows(play.Def.Class, ClassAbility.Fusion)) return PlayResult.InvalidDefinition;
            if (play.Def.Type != CardType.Skill && play.Def.Type != CardType.Action) return PlayResult.InvalidDefinition;
            if (request == null || play.Position.HasValue || play.ChosenCard != null
                || play.SelectedAttackerOrAlly != null || (play.ReviveTargets != null && play.ReviveTargets.Count > 0))
                return PlayResult.InvalidTarget;
            if (request.RecipeId == null || !play.Def.FusionRecipeIds.Contains(request.RecipeId)
                || ctx.Fusion == null || !ctx.Fusion.TryGetRecipe(request.RecipeId, out var a, out var b, out var resultId))
                return PlayResult.InvalidTarget;
            var result = ctx.Cards?.Get(resultId);
            if (result == null || result.Type != CardType.Monster) return PlayResult.InvalidTarget;

            var selection = new FusionSelection { Mode = request.Mode, RecipeId = request.RecipeId, Result = result };
            // IMP-090: 전장 결과가 소환 시 지정 적 특성(F14 등)을 가지면 사전 선택 적이 필수, 그 밖은 대상을 받지 않는다.
            if (request.Mode == FusionMode.Field && OfficialMonsterTraitRuntime.PreselectionOf(result) == OfficialTraitPreselection.Enemy)
            {
                if (!(play.Target is RuntimeEnemy chosen) || !ctx.Enemies.Contains(chosen) || !ctx.IsValidLiveUnit(chosen, true))
                    return PlayResult.InvalidTarget;
                selection.SummonTarget = chosen;
                selection.SummonTargetId = chosen.EntityId;
            }
            else if (play.Target != null) return PlayResult.InvalidTarget;
            var definitions = new List<string>();
            switch (request.Mode)
            {
                case FusionMode.Field:
                    if (request.HandMaterials != null && request.HandMaterials.Count > 0) return PlayResult.InvalidTarget;
                    if (request.FieldMaterials == null || request.FieldMaterials.Count != MaterialCount) return PlayResult.InvalidTarget;
                    foreach (var m in request.FieldMaterials)
                    {
                        if (m == null || selection.FieldMaterials.Any(x => ReferenceEquals(x.Unit, m))
                            || !IsFieldMaterial(ctx, m, m.EntityId)) return PlayResult.InvalidTarget;
                        selection.FieldMaterials.Add((m, m.EntityId));
                        definitions.Add(m.DataId);
                    }
                    break;
                case FusionMode.Hand:
                    if (request.FieldMaterials != null && request.FieldMaterials.Count > 0) return PlayResult.InvalidTarget;
                    if (request.HandMaterials == null || request.HandMaterials.Count != MaterialCount) return PlayResult.InvalidTarget;
                    // F03: 손패 융합은 ① 시점 아군 전장 만석이 필수다 (F47).
                    if (ctx.Field.AutoAllySlot().HasValue) return PlayResult.InvalidTarget;
                    foreach (var card in request.HandMaterials)
                    {
                        if (card == null || ReferenceEquals(card, play.Card) || selection.HandMaterials.Contains(card)
                            || !IsHandMaterial(ctx, card)) return PlayResult.InvalidTarget;
                        selection.HandMaterials.Add(card);
                        definitions.Add(card.CardId);
                    }
                    break;
                default:
                    return PlayResult.InvalidTarget;
            }
            if (!SameDefinitions(definitions, a, b)) return PlayResult.InvalidTarget;
            play.FusionSelection = selection;
            return PlayResult.Ok;
        }

        /// <summary>실행 직전 일괄 재검증 (F06). 실패하면 사유, 통과하면 null.</summary>
        internal static string Revalidate(BattleContext ctx, FusionSelection selection)
        {
            if (selection.Mode == FusionMode.Field)
            {
                foreach (var (unit, id) in selection.FieldMaterials)
                    if (!IsFieldMaterial(ctx, unit, id)) return "MaterialLost";
                return null;
            }
            foreach (var card in selection.HandMaterials)
                if (!IsHandMaterial(ctx, card)) return "MaterialLost";
            return null;
        }

        /// <summary>전장 재료: 전장에 있는 살아 있는 같은 개체(선택 시점 ID), 사망 확정 전, 융합 결과 아님 (F02·U09-2).</summary>
        private static bool IsFieldMaterial(BattleContext ctx, RuntimeMonster m, BattleEntityId? expected)
        {
            if (m == null || m.IsDead || m.DeathConfirmed || m.IsFusionResult) return false;
            if (!expected.HasValue || !m.EntityId.HasValue || !m.EntityId.Value.Equals(expected.Value)) return false;
            if (!ctx.Allies.Contains(m) || !ctx.Field.PositionOf(m).HasValue || !ctx.IsValidLiveUnit(m, requireTargetable: false)) return false;
            return m.SourceCard == null || (m.SourceCard.OwnerDeck == ctx.Player.Deck && m.SourceCard.Zone == CardZone.OnField);
        }

        /// <summary>손패 재료: 손패의 몬스터 카드 인스턴스. 결과 카드·임시 카드 제외 (F03·U09-2).</summary>
        private static bool IsHandMaterial(BattleContext ctx, RuntimeCard card)
        {
            if (card == null || card.IsBattleFusionResult || card.IsTemporary || !ctx.Player.Deck.ContainsInHand(card)) return false;
            var def = ctx.Cards?.Get(card.CardId);
            return def != null && def.Type == CardType.Monster;
        }

        private static bool SameDefinitions(List<string> picked, string a, string b) =>
            picked.Count == MaterialCount
            && ((picked[0] == a && picked[1] == b) || (picked[0] == b && picked[1] == a));
    }

    /// <summary>
    /// 융합 Main (`RD-09` F06~F10): 재료·목적지 일괄 재검증 → 재료 전부 제거(사망·희생 아님) → 결과 1개 생성.
    /// 재검증 실패는 효과 전체를 건너뛴다 (부분 소비·환불·대체 선택·난수 없음). 재료 제거와 결과 생성 사이에 다른 효과가 끼지 않는다.
    /// </summary>
    internal sealed class FusionAction : BattleAction
    {
        public FusionSelection Selection;
        public RuntimeCard FusionCard;

        public override BattleActionType Type => BattleActionType.Summon;

        public override void Execute(BattleContext context)
        {
            var events = context.Events;
            int? cause = CauseEventSequence ?? events.CurrentCauseSequence;
            var stage = cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary;
            string failure = FusionRules.Revalidate(context, Selection) ?? ResultPlacementFailure(context);
            if (failure != null)
            {
                if (events.HasActiveJu)
                    events.RecordEvent(stage, BattleEventKind.FusionSkipped, BattleEventSource.Fusion, cause,
                        cardInstanceId: FusionCard?.InstanceId, detailCode: Selection.RecipeId, resolutionReason: failure);
                return;
            }
            int? executed = events.HasActiveJu
                ? events.RecordEvent(stage, BattleEventKind.FusionExecuted, BattleEventSource.Fusion, cause,
                    cardInstanceId: FusionCard?.InstanceId, detailCode: $"{Selection.RecipeId}:{Selection.Mode}").Sequence
                : (int?)null;
            if (executed.HasValue) events.PushCause(executed.Value);
            try
            {
                if (Selection.Mode == FusionMode.Field) ExecuteField(context);
                else ExecuteHand(context);
            }
            finally
            {
                if (executed.HasValue) events.PopCause(executed.Value);
            }
        }

        /// <summary>
        /// 재료를 제거하기 전에 전장 결과 배치 조건을 본다 (FIX-QA-06 `PM-F04`): 결과 칸이 될 첫 재료 칸에 다른 요청의 예약이 없어야 한다.
        /// 실패는 기존 건너뜀 계약(재료·카드 변화 0)으로 처리한다.
        /// </summary>
        private string ResultPlacementFailure(BattleContext context)
        {
            if (Selection.Mode != FusionMode.Field) return null;
            if (context.IsBattleEnded || context.IsSessionClosed || !context.Ids.IsActive) return "BattleEnded";
            foreach (var material in Selection.FieldMaterials)
            {
                var pos = context.Field.PositionOf(material.Unit);
                if (pos.HasValue && context.Field.IsAllySlotReserved(pos.Value)) return "ResultSlotReserved";
            }
            return null;
        }

        private void ExecuteField(BattleContext context)
        {
            var events = context.Events;
            var deck = context.Player.Deck;
            // 재료는 RD-04 슬롯 순서대로 제거한다. 첫 재료 칸을 해제 즉시 이 Main의 결과 배치용으로 확보한다 (F02·F07).
            var ordered = Selection.FieldMaterials.Select(x => x.Unit)
                .OrderBy(m => (int)context.Field.PositionOf(m).Value).ToList();
            AllyReservationToken? reserved = null;
            foreach (var m in ordered)
            {
                var entityId = m.EntityId;
                context.Field.Remove(m, out var released, out _);
                context.RetireUnitAndReleaseSources(m);
                context.Allies.Remove(m);
                int? removedSeq = Record(context, BattleEventKind.FusionMaterialRemoved, target: entityId,
                    card: m.SourceCard?.InstanceId, detail: released?.ToString(), reason: FusionRules.MaterialReason);
                if (m.SourceCard != null) ExhaustMaterialCard(context, deck, m.SourceCard, removedSeq);
                if (!reserved.HasValue && released.HasValue
                    && context.Field.TryReserveReleasedAllySlot(context, released.Value, AllyReservationKind.FieldFusion, this, out var token))
                {
                    reserved = token;
                    Record(context, BattleEventKind.AllySummonSlotReserved, detail: released.Value.ToString(), reason: "Fusion");
                }
            }
            if (!reserved.HasValue)
            {
                // 재료 제거 뒤 결과 칸을 잡지 못한 내부 실패: 성공 사건·트리거 없이 비상 중단한다 (EX-08, 임의 복구·롤백 없음).
                context.Queue.EmergencyCleanup("validated fusion material slot could not be reserved");
                return;
            }
            var resultSlot = reserved.Value.Slot;

            // R3-C: 결과는 새 개체·결과 정의의 최대 HP, 재료의 강화·상태·공격 소비를 승계하지 않는다. 연결 카드 없음 (L01).
            var result = MonsterFactory.FromCard(context, Selection.Result, null);
            result.IsFusionResult = true;
            OfficialMonsterTraitRuntime.Preselect(result, Selection.SummonTarget, Selection.SummonTargetId);
            // 소비 사건은 실제 예약 소비 시점(ID·슬롯 등록, 예약 기록 제거 직후)에 기록한다 (FIX-QA-06 EXEC-03 `PM-FIX-02`).
            // 정상 경로 순서(소비 → 배치 → 결과 생성)는 같고, 소비 뒤 특성 구독 예외에서도 실제 소비와 사건이 일치한다.
            var placed = context.Field.TryPlaceAlly(context, result, resultSlot, reserved, this, BattleEntityOrigin.FusionResult,
                onReservationConsumed: consumed =>
                    Record(context, BattleEventKind.AllySummonSlotConsumed, target: result.EntityId, detail: consumed.ToString(), reason: "Fusion"));
            if (placed != AllyPlacementFailure.None)
            {
                // 재료 제거 뒤 결과 배치 실패: 소유 예약 정리, FusionResultCreated·성공 트리거 없이 비상 중단 (EX-08, `PM-F04`).
                context.Field.TryReleaseAllyReservation(context, reserved.Value, AllyReservationKind.FieldFusion, this);
                if (placed != AllyPlacementFailure.CommitFailed)
                    context.Queue.EmergencyCleanup($"fusion result placement rejected after material removal: {placed}");
                return;
            }
            int? summonSeq = Record(context, BattleEventKind.UnitSummoned, target: result.EntityId, detail: resultSlot.ToString(),
                source: BattleEventSource.Summon);
            Record(context, BattleEventKind.FusionResultCreated, target: result.EntityId, detail: Selection.Result.Id);
            if (summonSeq.HasValue) context.Events.PushCause(summonSeq.Value);
            try
            {
                // F10: 실제 배치의 일반 등장 효과 1회.
                MonsterEffects.ResetExtraActions(context, result);
                context.Triggers.RaiseAllySummoned(context, result);
            }
            finally
            {
                if (summonSeq.HasValue) context.Events.PopCause(summonSeq.Value);
            }
            context.Triggers.RaiseAllyFused(context, result);
            OfficialRelicEffects.OnAllyFused(context);
        }

        private void ExecuteHand(BattleContext context)
        {
            var deck = context.Player.Deck;
            // F09: 재료를 먼저 옮겨 손패 상한 안에 결과를 둔다.
            foreach (var card in Selection.HandMaterials)
            {
                int? removedSeq = Record(context, BattleEventKind.FusionMaterialRemoved, card: card.InstanceId, reason: FusionRules.MaterialReason);
                ExhaustMaterialCard(context, deck, card, removedSeq);
            }
            // L01: 런 카드가 아닌 전투 생성 결과 카드. 손패 생성에는 등장 효과가 없다 (F10).
            var result = Selection.Result.CreateCard(deck.NextInstanceId(), upgraded: false);
            result.IsBattleFusionResult = true;
            result.FromFusion = true;
            result.CreationEffectId = Selection.RecipeId;
            result.BattleCardId = context.Ids.IssueBattleCard(new StaticContentId(StaticContentKind.Card, Selection.Result.Id), result.InstanceId);
            deck.AddToHand(result);
            Record(context, BattleEventKind.FusionResultCreated, card: result.InstanceId, detail: $"{Selection.Result.Id}>{result.Zone}");
            context.Triggers.RaiseAllyFused(context, null);
            OfficialRelicEffects.OnAllyFused(context);
        }

        private void ExhaustMaterialCard(BattleContext context, RuntimeDeck deck, RuntimeCard card, int? cause)
        {
            if (!deck.ExhaustAsFusionMaterial(card, out var from))
                throw new System.InvalidOperationException("validated fusion material card could not be moved");
            Record(context, BattleEventKind.CardMoved, card: card.InstanceId, detail: $"{from}>{card.Zone}",
                reason: FusionRules.MaterialReason, cause: cause);
        }

        private int? Record(BattleContext context, BattleEventKind kind, BattleEntityId? target = null, int? card = null,
            string detail = null, string reason = null, BattleEventSource source = BattleEventSource.Fusion, int? cause = null)
        {
            var events = context.Events;
            if (!events.HasActiveJu) return null;
            int? c = cause ?? events.CurrentCauseSequence;
            return events.RecordEvent(c.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary, kind, source, c,
                targetEntityId: target, cardInstanceId: card, detailCode: detail, resolutionReason: reason).Sequence;
        }

        public override string ToString() => $"Fusion {Selection?.RecipeId} ({Selection?.Mode})";
    }
}
