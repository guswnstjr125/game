namespace DarkLegion.Core
{
    /// <summary>
    /// 원소 부여 규칙 (`RD-15` ELE·원소 부여 R3-A, `RD-21` DEC-03, `RD-07` A-08).
    /// 최하급 원소 정령(<see cref="CardDefinition.ElementForms"/>)은 선택한 하급 정령으로 1회 변환한다.
    /// 그 밖의 살아 있는 아군 몬스터(융합 결과·토큰 포함)는 개체당 원소 강화 1회만 받고, 고유 원소 정령은 그 원소로만 강화한다.
    /// 변환한 라운드에는 후속 강화할 수 없다. 원소 상성·신규 원소 속성은 없다.
    /// </summary>
    internal static class ElementRules
    {
        public const string ElementClass = "ELE";

        /// <summary>
        /// ① 검증: 원소 부여 카드가 아니면 원소 선택을 받지 않는다. 원소 부여 카드는 ELE 스킬 정의, 정의된 원소, 부여 가능한 아군 대상이어야 한다.
        /// 거부는 상태·난수·사건 변화 0이다.
        /// </summary>
        internal static PlayResult Validate(BattleContext ctx, CardPlay play)
        {
            if (!play.Def.ImbuesElement) return play.Element.HasValue ? PlayResult.InvalidTarget : PlayResult.Ok;
            if (play.Def.Class != ElementClass || (play.Def.Type != CardType.Skill && play.Def.Type != CardType.Action))
                return PlayResult.InvalidDefinition;
            if (!play.Element.HasValue || !System.Enum.IsDefined(typeof(ElementKind), play.Element.Value)) return PlayResult.InvalidTarget;
            return play.Target is RuntimeMonster m && CanImbue(ctx, m, play.Element.Value) ? PlayResult.Ok : PlayResult.InvalidTarget;
        }

        /// <summary>원소 강화로 더하는 값 (`RD-15` R3-A 강화표): 불 ATK+1 / 물 Shield+4 / 바람 ATK+1·Shield+2 / 땅 DEF+1.</summary>
        internal static (int attack, int defense, int shield) EnhancementOf(ElementKind element) =>
            element == ElementKind.Fire ? (1, 0, 0) : element == ElementKind.Water ? (0, 0, 4) : element == ElementKind.Wind ? (1, 0, 2) : (0, 1, 0);

        /// <summary>이 개체에 이 원소로 부여할 수 있는가. ① 검증과 실행 직전 재검증이 같은 기준을 쓴다.</summary>
        internal static bool CanImbue(BattleContext ctx, RuntimeMonster m, ElementKind element)
        {
            if (m == null || m.IsDead || !m.EntityId.HasValue || !ctx.Allies.Contains(m) || !ctx.Field.PositionOf(m).HasValue) return false;
            var def = ctx.Cards?.Get(m.DataId);
            if (def != null && def.TransformsByElement)
                return def.ElementForms.TryGetValue(element, out var form) && ctx.Cards.Get(form)?.Type == CardType.Monster;
            if (m.ElementEnhancement.HasValue) return false;
            if (m.ElementTransformedRound == ctx.Turn) return false;
            if (def?.NativeElement is ElementKind native && native != element) return false;
            return true;
        }
    }

    /// <summary>
    /// 원소 부여 Main (`RD-15` 원소 부여). 실행 직전 대상의 생존·동일 개체·부여 가능 여부를 다시 확인하며, 무효면 아무것도 바꾸지 않는다
    /// (비용·카드 이동은 사용 시점에 확정, 환불 없음). 난수를 쓰지 않는다.
    /// </summary>
    internal sealed class ElementImbueAction : BattleAction
    {
        public RuntimeMonster Target;
        public BattleEntityId? ExpectedEntityId;
        public ElementKind Element;
        public RuntimeCard SourceCard;

        public override BattleActionType Type => BattleActionType.ApplyStatus;

        public override void Execute(BattleContext context)
        {
            var m = Target;
            if (m == null || !m.EntityId.HasValue || !m.EntityId.Equals(ExpectedEntityId) || !ElementRules.CanImbue(context, m, Element)) return;
            var def = context.Cards?.Get(m.DataId);
            if (def != null && def.TransformsByElement) Transform(context, m, context.Cards.Get(def.ElementForms[Element]));
            else Enhance(context, m);
        }

        /// <summary>
        /// 단일 개체 변환 (`RD-15` 원소 부여·변환·성장 공통 처리): 같은 전장 개체 ID·슬롯·등장 순서·상태·Shield·강화·공격 기록을 유지하고
        /// 새 정의 기본값을 적용한다(현재 HP = min(기존, 새 최대)). 소환 특성은 다시 발동하지 않는다. 이전 정의의 구독은 해제하고(RD-10 S03) 새 정의의 나머지 특성을 연결한다.
        /// 연결 카드 인스턴스에 현재 하급 형태를 보존한다(`RD-07` A-08): 사망 뒤 그 형태로 순환하고 실제 재소환 비용은 형태의 비용이다.
        /// </summary>
        private void Transform(BattleContext context, RuntimeMonster m, CardDefinition form)
        {
            string from = m.DataId;
            m.ChangeDefinition(form.Id, form.Hp, form.Atk, form.Def);
            m.Level = form.Level;
            m.Tags.Remove("Soulbound");
            if (form.Soulbound) m.Tags.Add("Soulbound");
            var registry = context.Ids.EvolveEntity(m.EntityId.Value, m.StaticDefinitionId);
            if (!registry.IsValid) throw new System.InvalidOperationException("transforming entity is not registered: " + registry.Reason);
            context.Triggers.ReleaseSource(m, livingOnly: false, definitionId: from);
            OfficialMonsterTraitRuntime.OnTransformed(context, m, form);
            m.ElementTransformedRound = context.Turn;
            m.SourceCard?.SetBattleForm(form.Id, form.Cost);
            Record(context, BattleEventKind.ElementTransformed, m, $"{from}>{form.Id}:{Element}");
            OfficialRelicEffects.OnElementTransformed(context);
        }

        /// <summary>원소 강화 1회 (<see cref="ElementRules.EnhancementOf"/>). 정의는 바꾸지 않는다.</summary>
        private void Enhance(BattleContext context, RuntimeMonster m)
        {
            var (attack, defense, shield) = ElementRules.EnhancementOf(Element);
            m.Attack.AdditiveModifier += attack;
            m.Defense.AdditiveModifier += defense;
            if (defense != 0) m.MeasurementContext?.NotifyStateChange(m, BattleStateChangeKind.PermanentDefenseGained, null, 0, defense, "ElementImbue:" + Element);
            if (shield > 0) m.Statuses.Apply(StatusType.Shield, shield, context);
            m.ElementEnhancement = Element;
            Record(context, BattleEventKind.ElementEnhanced, m, Element.ToString());
        }

        private void Record(BattleContext context, BattleEventKind kind, RuntimeMonster m, string detail)
        {
            var events = context.Events;
            if (!events.HasActiveJu) return;
            int? cause = CauseEventSequence ?? events.CurrentCauseSequence;
            events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary, kind,
                BattleEventSource.Skill, cause, targetEntityId: m.EntityId, cardInstanceId: SourceCard?.InstanceId, detailCode: detail);
        }

        public override string ToString() => $"ImbueElement {Target?.UnitId}:{Element}";
    }
}
