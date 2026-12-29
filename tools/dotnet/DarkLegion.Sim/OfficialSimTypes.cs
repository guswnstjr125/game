using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>공식 시뮬레이터 실행 범위.</summary>
    public enum OfficialSimScope
    {
        SingleBattle = 0,
        UpToFloor = 1,
        FullRun = 2
    }

    /// <summary>공식 시뮬레이터가 정책에 노출하는 현재 세션 단계.</summary>
    public enum OfficialSimPhase
    {
        Map = 0,
        Battle = 1,
        BattleChoice = 2,
        BattleReward = 3,
        Shop = 4,
        Rest = 5,
        Event = 6,
        EventCardChoice = 7,
        EventIntermediateChoice = 8,
        EventLethalConfirm = 9,
        EventSpecialBattleReward = 10,
        Terminal = 11
    }

    /// <summary>
    /// 공식 시뮬레이터 실행 결과 분류 (IMP-060).
    /// 공식 승리·패배·포기, 범위 완료, 안전 제한 미종료, 불법 명령, 시뮬레이션 오류(<see cref="BattleOutcomeClassification.SimulationError"/>),
    /// 선택 대기 및 진행 중 상태를 엄격히 구분한다.
    /// </summary>
    public enum OfficialSimOutcome
    {
        InProgress = 0,
        AwaitingChoice = 1,
        Victory = 2,
        Defeat = 3,
        Forfeited = 4,
        ScopeCompleted = 5,
        Unfinished = 6,
        IllegalCommand = 7,
        SimulationError = 8
    }

    /// <summary>공식 Core 규칙 경계에서 열거·실행할 수 있는 합법 명령 종류.</summary>
    public enum OfficialSimCommandKind
    {
        EnterNode = 0,
        PlayCard = 1,
        Attack = 2,
        AutoAttackStep = 3,
        AutoAttackAll = 4,
        EndTurn = 5,
        ResolveDiscard = 6,
        Forfeit = 7,
        ConfirmRewardCard = 8,
        SkipRewardCard = 9,
        CompleteNode = 10,
        ShopBuyOffer = 11,
        ShopRefresh = 12,
        ShopRemoveCard = 13,
        ShopConfirmLethalRemove = 14,
        ShopCancelLethalRemove = 15,
        ShopLeave = 16,
        RestHeal = 17,
        RestAcquireBuff = 18,
        RestPurifyDebuff = 19,
        EventSelectOption = 20,
        EventChooseCard = 21,
        EventSkipCard = 22,
        EventIntermediateChoice = 23,
        EventConfirmLethal = 24,
        EventCancelLethal = 25,
        ConfirmSpecialRewardCard = 26,
        SkipSpecialRewardCard = 27
    }

    internal static class OfficialSimFreeze
    {
        public static IReadOnlyList<T> List<T>(IEnumerable<T> source)
        {
            if (source == null) return Array.AsReadOnly(Array.Empty<T>());
            T[] copy = source.ToArray();
            return Array.AsReadOnly(copy);
        }
    }

    /// <summary>
    /// 불변 합법 명령 값 객체 (PM-F05/PM-F06).
    /// 정책은 열거된 목록에서만 선택하며, 실행 경계는 현재 공식 상태에서 열거된 정식 명령과
    /// 모든 실행 인자(종류·키·인스턴스·카드·입력유형·선택경로·공격자·대상·선택번호·대상ID·제거ID·세대)를
    /// 완전 대조한 뒤 검증된 정식 명령 객체만 실행한다.
    /// </summary>
    public sealed class OfficialSimCommand : IEquatable<OfficialSimCommand>
    {
        public OfficialSimCommandKind Kind { get; }
        public string Key { get; }
        public int CardInstanceId { get; }
        public string CardId { get; }
        public CardInputType CardInputType { get; }
        public IReadOnlyList<string> PickKeys { get; }
        public string AttackerUnitId { get; }
        public string TargetUnitId { get; }
        public int? ChoiceIndex { get; }
        public string TargetId { get; }
        public int? RemoveCardInstanceId { get; }
        public int Generation { get; }

        public OfficialSimCommand(
            OfficialSimCommandKind kind,
            string key,
            int cardInstanceId = 0,
            string cardId = null,
            CardInputType cardInputType = CardInputType.None,
            IReadOnlyList<string> pickKeys = null,
            string attackerUnitId = null,
            string targetUnitId = null,
            int? choiceIndex = null,
            string targetId = null,
            int? removeCardInstanceId = null,
            int generation = 0)
        {
            Kind = kind;
            Key = key ?? throw new ArgumentNullException(nameof(key));
            CardInstanceId = cardInstanceId;
            CardId = cardId;
            CardInputType = cardInputType;
            PickKeys = OfficialSimFreeze.List(pickKeys);
            AttackerUnitId = attackerUnitId;
            TargetUnitId = targetUnitId;
            ChoiceIndex = choiceIndex;
            TargetId = targetId;
            RemoveCardInstanceId = removeCardInstanceId;
            Generation = generation;
        }

        public bool Equals(OfficialSimCommand other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other == null) return false;
            if (Kind != other.Kind
                || !string.Equals(Key, other.Key, StringComparison.Ordinal)
                || CardInstanceId != other.CardInstanceId
                || !string.Equals(CardId, other.CardId, StringComparison.Ordinal)
                || CardInputType != other.CardInputType
                || !string.Equals(AttackerUnitId, other.AttackerUnitId, StringComparison.Ordinal)
                || !string.Equals(TargetUnitId, other.TargetUnitId, StringComparison.Ordinal)
                || ChoiceIndex != other.ChoiceIndex
                || !string.Equals(TargetId, other.TargetId, StringComparison.Ordinal)
                || RemoveCardInstanceId != other.RemoveCardInstanceId
                || Generation != other.Generation)
            {
                return false;
            }

            if (PickKeys.Count != other.PickKeys.Count) return false;
            for (int i = 0; i < PickKeys.Count; i++)
            {
                if (!string.Equals(PickKeys[i], other.PickKeys[i], StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        public override bool Equals(object obj) => Equals(obj as OfficialSimCommand);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Kind;
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(Key);
                hash = (hash * 397) ^ CardInstanceId;
                hash = (hash * 397) ^ (CardId != null ? StringComparer.Ordinal.GetHashCode(CardId) : 0);
                hash = (hash * 397) ^ (int)CardInputType;
                hash = (hash * 397) ^ PickKeys.Count;
                for (int i = 0; i < PickKeys.Count; i++)
                    hash = (hash * 397) ^ (PickKeys[i] != null ? StringComparer.Ordinal.GetHashCode(PickKeys[i]) : 0);
                hash = (hash * 397) ^ (AttackerUnitId != null ? StringComparer.Ordinal.GetHashCode(AttackerUnitId) : 0);
                hash = (hash * 397) ^ (TargetUnitId != null ? StringComparer.Ordinal.GetHashCode(TargetUnitId) : 0);
                hash = (hash * 397) ^ (ChoiceIndex.HasValue ? ChoiceIndex.Value : -1);
                hash = (hash * 397) ^ (TargetId != null ? StringComparer.Ordinal.GetHashCode(TargetId) : 0);
                hash = (hash * 397) ^ (RemoveCardInstanceId.HasValue ? RemoveCardInstanceId.Value : -1);
                hash = (hash * 397) ^ Generation;
                return hash;
            }
        }

        public override string ToString() => Key;
    }

    /// <summary>정책에 전달되는 완전 불변 런 덱 카드 뷰.</summary>
    public sealed class OfficialSimCardView
    {
        public int InstanceId { get; }
        public string CardId { get; }

        public OfficialSimCardView(int instanceId, string cardId)
        {
            InstanceId = instanceId;
            CardId = cardId;
        }
    }

    /// <summary>정책에 전달되는 완전 불변 상태이상 뷰 (Core 가변 <see cref="StatusView"/> 대체).</summary>
    public sealed class OfficialSimStatusView
    {
        public string OfficialId { get; }
        public string TextKey { get; }
        public string Name { get; }
        public int Amount { get; }

        public OfficialSimStatusView(string officialId, string textKey, string name, int amount)
        {
            OfficialId = officialId;
            TextKey = textKey;
            Name = name;
            Amount = amount;
        }

        internal static OfficialSimStatusView FromCore(StatusView src) =>
            src == null ? null : new OfficialSimStatusView(src.OfficialId, src.TextKey, src.Name, src.Amount);
    }

    /// <summary>정책에 전달되는 완전 불변 손패 카드 뷰 (Core 가변 <see cref="HandCardView"/> 대체).</summary>
    public sealed class OfficialSimHandCardView
    {
        public int InstanceId { get; }
        public string CardId { get; }
        public CardType Type { get; }
        public int Cost { get; }
        public int BaseCost { get; }
        public bool IsDiscounted => Cost < BaseCost;
        public bool Playable { get; }
        public bool NeedsTarget { get; }
        public bool TopDirectUsed { get; }
        public bool Selectable { get; }
        public CardPick Pick { get; }
        public CardInputType Input { get; }
        public bool Heals { get; }
        public string BlockedReason { get; }
        public string BlockedReasonKey { get; }

        public OfficialSimHandCardView(
            int instanceId,
            string cardId,
            CardType type,
            int cost,
            int baseCost,
            bool playable,
            bool needsTarget,
            bool topDirectUsed,
            bool selectable,
            CardPick pick,
            CardInputType input,
            bool heals,
            string blockedReason,
            string blockedReasonKey)
        {
            InstanceId = instanceId;
            CardId = cardId;
            Type = type;
            Cost = cost;
            BaseCost = baseCost;
            Playable = playable;
            NeedsTarget = needsTarget;
            TopDirectUsed = topDirectUsed;
            Selectable = selectable;
            Pick = pick;
            Input = input;
            Heals = heals;
            BlockedReason = blockedReason;
            BlockedReasonKey = blockedReasonKey;
        }

        internal static OfficialSimHandCardView FromCore(HandCardView src) =>
            src == null
                ? null
                : new OfficialSimHandCardView(
                    src.InstanceId,
                    src.CardId,
                    src.Type,
                    src.Cost,
                    src.BaseCost,
                    src.Playable,
                    src.NeedsTarget,
                    src.TopDirectUsed,
                    src.Selectable,
                    src.Pick,
                    src.Input,
                    src.Heals,
                    src.BlockedReason,
                    src.BlockedReasonKey);
    }

    /// <summary>정책에 전달되는 완전 불변 함정 효과 단계 뷰.</summary>
    public sealed class OfficialSimTrapEffectView
    {
        public TrapStepKind Kind { get; }
        public int Amount { get; }
        public string StatusId { get; }
        public bool AllEnemies { get; }

        public OfficialSimTrapEffectView(TrapStepKind kind, int amount, string statusId, bool allEnemies)
        {
            Kind = kind;
            Amount = amount;
            StatusId = statusId;
            AllEnemies = allEnemies;
        }

        internal static OfficialSimTrapEffectView FromCore(TrapEffectView src) =>
            src == null ? null : new OfficialSimTrapEffectView(src.Kind, src.Amount, src.StatusId, src.AllEnemies);
    }

    /// <summary>정책에 전달되는 완전 불변 설치 함정 뷰 (Core 가변 <see cref="InstalledTrapView"/> 대체).</summary>
    public sealed class OfficialSimTrapView
    {
        public int Order { get; }
        public string CardId { get; }
        public TrapCondition Condition { get; }
        public string ConditionStatusId { get; }
        public IReadOnlyList<OfficialSimTrapEffectView> Effects { get; }
        public int? RoundsLeft { get; }

        public OfficialSimTrapView(
            int order,
            string cardId,
            TrapCondition condition,
            string conditionStatusId,
            IEnumerable<OfficialSimTrapEffectView> effects,
            int? roundsLeft)
        {
            Order = order;
            CardId = cardId;
            Condition = condition;
            ConditionStatusId = conditionStatusId;
            Effects = OfficialSimFreeze.List(effects);
            RoundsLeft = roundsLeft;
        }

        internal static OfficialSimTrapView FromCore(InstalledTrapView src) =>
            src == null
                ? null
                : new OfficialSimTrapView(
                    src.Order,
                    src.CardId,
                    src.Condition,
                    src.ConditionStatusId,
                    (src.Effects ?? Array.Empty<TrapEffectView>()).Select(OfficialSimTrapEffectView.FromCore),
                    src.RoundsLeft);
    }

    /// <summary>정책에 전달되는 완전 불변 적 예고 뷰 (Core 가변 <see cref="IntentView"/> 대체).</summary>
    public sealed class OfficialSimIntentView
    {
        public IntentAction Action { get; }
        public string TargetUnitId { get; }
        public string TargetDataId { get; }
        public bool TargetsPlayer { get; }
        public IReadOnlyList<string> AreaUnitIds { get; }
        public int Damage { get; }
        public bool DamageKnown { get; }
        public int Repeat { get; }
        public int PlayerDamage { get; }
        public int SummonRequest { get; }
        public string StatusId { get; }
        public int StatusAmount { get; }
        public bool CanChange { get; }
        public bool WillRetarget { get; }
        public bool Blocked { get; }
        public bool ExecuteRisk { get; }
        public IReadOnlyList<int> Traps { get; }

        public OfficialSimIntentView(
            IntentAction action,
            string targetUnitId,
            string targetDataId,
            bool targetsPlayer,
            IEnumerable<string> areaUnitIds,
            int damage,
            bool damageKnown,
            int repeat,
            int playerDamage,
            int summonRequest,
            string statusId,
            int statusAmount,
            bool canChange,
            bool willRetarget,
            bool blocked,
            bool executeRisk,
            IEnumerable<int> traps)
        {
            Action = action;
            TargetUnitId = targetUnitId;
            TargetDataId = targetDataId;
            TargetsPlayer = targetsPlayer;
            AreaUnitIds = OfficialSimFreeze.List(areaUnitIds);
            Damage = damage;
            DamageKnown = damageKnown;
            Repeat = repeat;
            PlayerDamage = playerDamage;
            SummonRequest = summonRequest;
            StatusId = statusId;
            StatusAmount = statusAmount;
            CanChange = canChange;
            WillRetarget = willRetarget;
            Blocked = blocked;
            ExecuteRisk = executeRisk;
            Traps = OfficialSimFreeze.List(traps);
        }

        internal static OfficialSimIntentView FromCore(IntentView src) =>
            src == null
                ? null
                : new OfficialSimIntentView(
                    src.Action,
                    src.TargetUnitId,
                    src.TargetDataId,
                    src.TargetsPlayer,
                    src.AreaUnitIds,
                    src.Damage,
                    src.DamageKnown,
                    src.Repeat,
                    src.PlayerDamage,
                    src.SummonRequest,
                    src.StatusId,
                    src.StatusAmount,
                    src.CanChange,
                    src.WillRetarget,
                    src.Blocked,
                    src.ExecuteRisk,
                    src.Traps);
    }

    /// <summary>정책에 전달되는 완전 불변 보스 정보 뷰.</summary>
    public sealed class OfficialSimBossInfoView
    {
        public int Step { get; }
        public int Phase { get; }
        public int PhaseCount { get; }
        public int PhaseHp { get; }
        public int AreasLeft { get; }
        public int AreaLimit { get; }
        public int SummonsLeft { get; }
        public int SummonLimit { get; }
        public bool DirectAttackBlocked { get; }

        public OfficialSimBossInfoView(int step, int phase, int phaseCount, int phaseHp, int areasLeft, int areaLimit, int summonsLeft, int summonLimit, bool directAttackBlocked)
        {
            Step = step;
            Phase = phase;
            PhaseCount = phaseCount;
            PhaseHp = phaseHp;
            AreasLeft = areasLeft;
            AreaLimit = areaLimit;
            SummonsLeft = summonsLeft;
            SummonLimit = summonLimit;
            DirectAttackBlocked = directAttackBlocked;
        }

        internal static OfficialSimBossInfoView FromCore(BossInfoView src) =>
            src == null
                ? null
                : new OfficialSimBossInfoView(
                    src.Step,
                    src.Phase,
                    src.PhaseCount,
                    src.PhaseHp,
                    src.AreasLeft,
                    src.AreaLimit,
                    src.SummonsLeft,
                    src.SummonLimit,
                    src.DirectAttackBlocked);
    }

    /// <summary>정책에 전달되는 완전 불변 진화 진행도 뷰.</summary>
    public sealed class OfficialSimEvolutionView
    {
        public int Progress { get; }
        public int Required { get; }
        public IReadOnlyList<string> Next { get; }
        public bool NeedsSeed { get; }

        public OfficialSimEvolutionView(int progress, int required, IEnumerable<string> next, bool needsSeed)
        {
            Progress = progress;
            Required = required;
            Next = OfficialSimFreeze.List(next);
            NeedsSeed = needsSeed;
        }

        internal static OfficialSimEvolutionView FromCore(EvolutionView src) =>
            src == null ? null : new OfficialSimEvolutionView(src.Progress, src.Required, src.Next, src.NeedsSeed);
    }

    /// <summary>정책에 전달되는 완전 불변 전장 슬롯 뷰 (Core 가변 <see cref="SlotView"/> 대체).</summary>
    public sealed class OfficialSimSlotView
    {
        public SlotPosition Position { get; }
        public bool Occupied { get; }
        public bool Hidden { get; }
        public string UnitId { get; }
        public string DataId { get; }
        public int Hp { get; }
        public int MaxHp { get; }
        public int Atk { get; }
        public int Def { get; }
        public int Shield { get; }
        public IntentKind Intent { get; }
        public string IntentLabel { get; }
        public OfficialSimEvolutionView Evolution { get; }
        public bool FusionResult { get; }
        public ElementKind? Element { get; }
        public OfficialSimIntentView IntentInfo { get; }
        public OfficialSimBossInfoView BossInfo { get; }
        public AttackReadiness Readiness { get; }
        public int AttacksLeft { get; }
        public int ExecuteAuraTurns { get; }
        public IReadOnlyList<OfficialSimStatusView> Statuses { get; }

        public OfficialSimSlotView(
            SlotPosition position,
            bool occupied,
            bool hidden,
            string unitId,
            string dataId,
            int hp,
            int maxHp,
            int atk,
            int def,
            int shield,
            IntentKind intent,
            string intentLabel,
            OfficialSimEvolutionView evolution,
            bool fusionResult,
            ElementKind? element,
            OfficialSimIntentView intentInfo,
            OfficialSimBossInfoView bossInfo,
            AttackReadiness readiness,
            int attacksLeft,
            int executeAuraTurns,
            IEnumerable<OfficialSimStatusView> statuses)
        {
            Position = position;
            Occupied = occupied;
            Hidden = hidden;
            UnitId = unitId;
            DataId = dataId;
            Hp = hp;
            MaxHp = maxHp;
            Atk = atk;
            Def = def;
            Shield = shield;
            Intent = intent;
            IntentLabel = intentLabel;
            Evolution = evolution;
            FusionResult = fusionResult;
            Element = element;
            IntentInfo = intentInfo;
            BossInfo = bossInfo;
            Readiness = readiness;
            AttacksLeft = attacksLeft;
            ExecuteAuraTurns = executeAuraTurns;
            Statuses = OfficialSimFreeze.List(statuses);
        }

        internal static OfficialSimSlotView FromCore(SlotView src) =>
            src == null
                ? null
                : new OfficialSimSlotView(
                    src.Position,
                    src.Occupied,
                    src.Hidden,
                    src.UnitId,
                    src.DataId,
                    src.Hp,
                    src.MaxHp,
                    src.Atk,
                    src.Def,
                    src.Shield,
                    src.Intent,
                    src.IntentLabel,
                    OfficialSimEvolutionView.FromCore(src.Evolution),
                    src.FusionResult,
                    src.Element,
                    OfficialSimIntentView.FromCore(src.IntentInfo),
                    OfficialSimBossInfoView.FromCore(src.BossInfo),
                    src.Readiness,
                    src.AttacksLeft,
                    src.ExecuteAuraTurns,
                    (src.Statuses ?? Array.Empty<StatusView>()).Select(OfficialSimStatusView.FromCore));
    }

    /// <summary>정책에 전달되는 완전 불변 이벤트 선택지 뷰 (Core 가변 <see cref="OfficialEventOptionView"/> 대체).</summary>
    public sealed class OfficialSimEventOptionView
    {
        public int Option { get; }
        public bool Enabled { get; }
        public string Reason { get; }

        public OfficialSimEventOptionView(int option, bool enabled, string reason)
        {
            Option = option;
            Enabled = enabled;
            Reason = reason;
        }

        internal static OfficialSimEventOptionView FromCore(OfficialEventOptionView src) =>
            src == null ? null : new OfficialSimEventOptionView(src.Option, src.Enabled, src.Reason);
    }

    /// <summary>정책에 전달되는 완전 읽기 전용 전투 스냅샷. 가변 Core 객체와 가변 뷰를 일절 노출하지 않는다.</summary>
    public sealed class OfficialSimBattleState
    {
        public string EncounterId { get; }
        public int Turn { get; }
        public BattleState State { get; }
        public BattleOutcome Outcome { get; }
        public int PlayerHp { get; }
        public int PlayerMaxHp { get; }
        public int PlayerShield { get; }
        public int Crystal { get; }
        public int NextTurnCrystal { get; }
        public int DrawCount { get; }
        public int DiscardCount { get; }
        public int ExhaustCount { get; }
        public bool BossBattle { get; }
        public int? QueuedEnemyCount { get; }
        public int IncomingDamage { get; }
        public int AttacksLeft { get; }
        public AutoAttackStop AutoAttackBlock { get; }
        public bool WaitingDiscard { get; }
        public BattleChoiceId? PendingChoiceId { get; }
        public IReadOnlyList<OfficialSimHandCardView> Hand { get; }
        public IReadOnlyList<OfficialSimSlotView> Allies { get; }
        public IReadOnlyList<OfficialSimSlotView> Enemies { get; }
        public OfficialSimSlotView Boss { get; }
        public IReadOnlyList<OfficialSimTrapView> Traps { get; }
        public IReadOnlyList<OfficialSimStatusView> PlayerStatuses { get; }

        internal OfficialSimBattleState(string encounterId, BattleScreenSnapshot snap)
        {
            EncounterId = encounterId;
            Turn = snap.Turn;
            State = snap.State;
            Outcome = snap.Outcome;
            PlayerHp = snap.Hp;
            PlayerMaxHp = snap.MaxHp;
            PlayerShield = snap.PlayerShield;
            Crystal = snap.Crystal;
            NextTurnCrystal = snap.NextTurnCrystal;
            DrawCount = snap.DrawCount;
            DiscardCount = snap.DiscardCount;
            ExhaustCount = snap.ExhaustCount;
            BossBattle = snap.BossBattle;
            QueuedEnemyCount = snap.QueuedEnemyCount;
            IncomingDamage = snap.IncomingDamage;
            AttacksLeft = snap.AttacksLeft;
            AutoAttackBlock = snap.AutoAttackBlock;
            WaitingDiscard = snap.WaitingDiscard;
            PendingChoiceId = snap.ChoiceRequestId;
            Hand = OfficialSimFreeze.List((snap.Hand ?? Array.Empty<HandCardView>()).Select(OfficialSimHandCardView.FromCore));
            Allies = OfficialSimFreeze.List((snap.Allies ?? Array.Empty<SlotView>()).Select(OfficialSimSlotView.FromCore));
            Enemies = OfficialSimFreeze.List((snap.Enemies ?? Array.Empty<SlotView>()).Select(OfficialSimSlotView.FromCore));
            Boss = OfficialSimSlotView.FromCore(snap.Boss);
            Traps = OfficialSimFreeze.List((snap.Traps ?? Array.Empty<InstalledTrapView>()).Select(OfficialSimTrapView.FromCore));
            PlayerStatuses = OfficialSimFreeze.List((snap.PlayerStatuses ?? Array.Empty<StatusView>()).Select(OfficialSimStatusView.FromCore));
        }
    }

    public sealed class OfficialSimRewardState
    {
        public string NodeId { get; }
        public int Gold { get; }
        public bool CanSkipCard { get; }
        public bool IsTopMandatory { get; }
        public IReadOnlyList<string> CardChoices { get; }
        public string AutoRelicId { get; }

        public OfficialSimRewardState(string nodeId, int gold, bool canSkipCard, bool isTopMandatory, IReadOnlyList<string> cardChoices, string autoRelicId)
        {
            NodeId = nodeId;
            Gold = gold;
            CanSkipCard = canSkipCard;
            IsTopMandatory = isTopMandatory;
            CardChoices = OfficialSimFreeze.List(cardChoices);
            AutoRelicId = autoRelicId;
        }
    }

    public sealed class OfficialSimShopOfferView
    {
        public string OfferId { get; }
        public int Slot { get; }
        public OfficialShopItemKind Kind { get; }
        public string DefinitionId { get; }
        public int Price { get; }
        public bool Sold { get; }

        public OfficialSimShopOfferView(string offerId, int slot, OfficialShopItemKind kind, string definitionId, int price, bool sold)
        {
            OfferId = offerId;
            Slot = slot;
            Kind = kind;
            DefinitionId = definitionId;
            Price = price;
            Sold = sold;
        }
    }

    public sealed class OfficialSimShopState
    {
        public string NodeId { get; }
        public int Generation { get; }
        public bool RemovalUsed { get; }
        public bool HasPendingLethalRemoval { get; }
        public int PendingRemovalGeneration { get; }
        public int? PendingRemovalCardInstanceId { get; }
        public IReadOnlyList<OfficialSimShopOfferView> Offers { get; }

        public OfficialSimShopState(string nodeId, int generation, bool removalUsed, bool hasPendingLethalRemoval, int pendingRemovalGeneration, int? pendingRemovalCardInstanceId, IReadOnlyList<OfficialSimShopOfferView> offers)
        {
            NodeId = nodeId;
            Generation = generation;
            RemovalUsed = removalUsed;
            HasPendingLethalRemoval = hasPendingLethalRemoval;
            PendingRemovalGeneration = pendingRemovalGeneration;
            PendingRemovalCardInstanceId = pendingRemovalCardInstanceId;
            Offers = OfficialSimFreeze.List(offers);
        }
    }

    public sealed class OfficialSimRestState
    {
        public string NodeId { get; }
        public bool CanHeal { get; }
        public int HealActual { get; }
        public IReadOnlyList<string> BuffCandidateIds { get; }
        public IReadOnlyList<int> PurifiableDebuffSequences { get; }
        public bool Consumed { get; }

        public OfficialSimRestState(string nodeId, bool canHeal, int healActual, IReadOnlyList<string> buffCandidateIds, IReadOnlyList<int> purifiableDebuffSequences, bool consumed)
        {
            NodeId = nodeId;
            CanHeal = canHeal;
            HealActual = healActual;
            BuffCandidateIds = OfficialSimFreeze.List(buffCandidateIds);
            PurifiableDebuffSequences = OfficialSimFreeze.List(purifiableDebuffSequences);
            Consumed = consumed;
        }
    }

    public sealed class OfficialSimEventState
    {
        public string NodeId { get; }
        public string EventId { get; }
        public int Generation { get; }
        public bool NeedsCardChoice { get; }
        public bool NeedsIntermediateChoice { get; }
        public bool NeedsLethalConfirm { get; }
        public bool NeedsSpecialBattle { get; }
        public bool NodeEffectConfirmed { get; }
        public IReadOnlyList<OfficialSimEventOptionView> Options { get; }
        public IReadOnlyList<string> CardChoices { get; }

        public OfficialSimEventState(
            string nodeId,
            string eventId,
            int generation,
            bool needsCardChoice,
            bool needsIntermediateChoice,
            bool needsLethalConfirm,
            bool needsSpecialBattle,
            bool nodeEffectConfirmed,
            IReadOnlyList<OfficialSimEventOptionView> options,
            IReadOnlyList<string> cardChoices)
        {
            NodeId = nodeId;
            EventId = eventId;
            Generation = generation;
            NeedsCardChoice = needsCardChoice;
            NeedsIntermediateChoice = needsIntermediateChoice;
            NeedsLethalConfirm = needsLethalConfirm;
            NeedsSpecialBattle = needsSpecialBattle;
            NodeEffectConfirmed = nodeEffectConfirmed;
            Options = OfficialSimFreeze.List(options);
            CardChoices = OfficialSimFreeze.List(cardChoices);
        }
    }

    /// <summary>정책이 의사결정에 사용하는 완전 읽기 전용 시뮬레이션 상태 뷰 (PM-F06).</summary>
    public sealed class OfficialSimState
    {
        public OfficialSimPhase Phase { get; }
        public string ClassId { get; }
        public long Seed { get; }
        public string ContentFingerprint { get; }
        public int Floor { get; }
        public int Node { get; }
        public string CurrentNodeId { get; }
        public NodeKind CurrentNodeKind { get; }
        public int Hp { get; }
        public int MaxHp { get; }
        public int Gold { get; }
        public RunOutcome RunOutcome { get; }
        public IReadOnlyList<OfficialSimCardView> Deck { get; }
        public IReadOnlyList<string> Relics { get; }
        public IReadOnlyList<string> VisitedNodeIds { get; }
        public IReadOnlyList<int> ClearedFloors { get; }
        public OfficialSimBattleState Battle { get; }
        public OfficialSimRewardState Reward { get; }
        public OfficialSimShopState Shop { get; }
        public OfficialSimRestState Rest { get; }
        public OfficialSimEventState Event { get; }

        public OfficialSimState(
            OfficialSimPhase phase,
            string classId,
            long seed,
            string contentFingerprint,
            int floor,
            int node,
            string currentNodeId,
            NodeKind currentNodeKind,
            int hp,
            int maxHp,
            int gold,
            RunOutcome runOutcome,
            IReadOnlyList<OfficialSimCardView> deck,
            IReadOnlyList<string> relics,
            IReadOnlyList<string> visitedNodeIds,
            IReadOnlyList<int> clearedFloors,
            OfficialSimBattleState battle = null,
            OfficialSimRewardState reward = null,
            OfficialSimShopState shop = null,
            OfficialSimRestState rest = null,
            OfficialSimEventState ev = null)
        {
            Phase = phase;
            ClassId = classId;
            Seed = seed;
            ContentFingerprint = contentFingerprint;
            Floor = floor;
            Node = node;
            CurrentNodeId = currentNodeId;
            CurrentNodeKind = currentNodeKind;
            Hp = hp;
            MaxHp = maxHp;
            Gold = gold;
            RunOutcome = runOutcome;
            Deck = OfficialSimFreeze.List(deck);
            Relics = OfficialSimFreeze.List(relics);
            VisitedNodeIds = OfficialSimFreeze.List(visitedNodeIds);
            ClearedFloors = OfficialSimFreeze.List(clearedFloors);
            Battle = battle;
            Reward = reward;
            Shop = shop;
            Rest = rest;
            Event = ev;
        }
    }

    /// <summary>정책 런 시작 메타데이터. Core RNG와 분리된 정책 전용 시드를 제공한다.</summary>
    public sealed class OfficialSimRunContext
    {
        public string ClassId { get; }
        public long RunSeed { get; }
        public long PolicySeed { get; }
        public string ContentFingerprint { get; }
        public OfficialSimScope Scope { get; }
        public int MaxFloor { get; }

        public OfficialSimRunContext(string classId, long runSeed, long policySeed, string contentFingerprint, OfficialSimScope scope, int maxFloor)
        {
            ClassId = classId;
            RunSeed = runSeed;
            PolicySeed = policySeed;
            ContentFingerprint = contentFingerprint;
            Scope = scope;
            MaxFloor = maxFloor;
        }
    }

    public sealed class OfficialSimBattleContext
    {
        public string EncounterId { get; }
        public int Floor { get; }
        public int Node { get; }
        public NodeKind Kind { get; }
        public int BattleSeed { get; }

        public OfficialSimBattleContext(string encounterId, int floor, int node, NodeKind kind, int battleSeed)
        {
            EncounterId = encounterId;
            Floor = floor;
            Node = node;
            Kind = kind;
            BattleSeed = battleSeed;
        }
    }

    /// <summary>
    /// 후속 IMP-061A 독립 봇 정책 3종 및 시험 정책이 공통으로 구현하는 공식 시뮬레이터 정책 인터페이스 (IMP-060).
    /// 정책은 완전 읽기 전용 상태 스냅샷(<see cref="OfficialSimState"/>)과 불변 합법 명령 목록만 받고,
    /// Core 상태·RNG·자원·승패를 직접 변경할 수 없다.
    /// </summary>
    public interface IOfficialSimulationPolicy
    {
        string PolicyId { get; }
        string PolicyVersion { get; }
        void BeginRun(OfficialSimRunContext context);
        void BeginBattle(OfficialSimBattleContext context);
        OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands);
    }

    /// <summary>공식 런 시뮬레이션 실행 입력.</summary>
    public sealed class OfficialSimRequest
    {
        public string ClassId { get; set; } = "NEC";
        public long Seed { get; set; } = 2026L;
        public long? PolicySeed { get; set; }
        public OfficialSimScope Scope { get; set; } = OfficialSimScope.FullRun;
        public int MaxFloor { get; set; } = 5;
        public bool RecordCommandTrace { get; set; } = true;
        /// <summary>
        /// 공식 명령 실행 경계별 중간 상태 스냅샷 기록 여부 (IMP-061A EXEC-02 PM-F02).
        /// 활성화 여부는 게임 실행 결과·RNG·정책 선택에 일절 영향을 주지 않는다.
        /// </summary>
        public bool RecordBoundaryStates { get; set; } = false;
        /// <summary>
        /// 기술적 무한 루프 방지용 전투 턴 안전 제한 (공식 게임 규칙의 턴 상한이 아니다).
        /// 도달 시 패배가 아니라 <see cref="OfficialSimOutcome.Unfinished"/>로 분류한다.
        /// </summary>
        public int MaxBattleTurnsSafetyLimit { get; set; } = 200;
        /// <summary>기술적 턴당 행동 수 안전 제한. 도달 시 <see cref="OfficialSimOutcome.Unfinished"/>.</summary>
        public int MaxActionsPerTurnSafetyLimit { get; set; } = 200;
        /// <summary>기술적 런 전체 명령 수 안전 제한. 도달 시 <see cref="OfficialSimOutcome.Unfinished"/>.</summary>
        public int MaxRunCommandsSafetyLimit { get; set; } = 20000;
        /// <summary>
        /// 선택적 인메모리 저장소 주입(시험 전용). null이면 격리된 새 <see cref="SimMemoryFileSystem"/>을 사용한다.
        /// 디스크 파일 시스템을 사용하지 않는다.
        /// </summary>
        public SimMemoryFileSystem MemoryFileSystem { get; set; }
    }

    /// <summary>공식 단일 전투 시뮬레이션 실행 입력.</summary>
    public sealed class OfficialBattleSimRequest
    {
        public string ClassId { get; set; } = "NEC";
        public string EncounterId { get; set; } = "ENC.F1.N1";
        public long RunSeed { get; set; } = 2026L;
        public int BattleSeed { get; set; } = 2026;
        public long? PolicySeed { get; set; }
        public bool RecordCommandTrace { get; set; } = true;
        /// <summary>공식 명령 실행 경계별 중간 상태 스냅샷 기록 여부 (PM-F02).</summary>
        public bool RecordBoundaryStates { get; set; } = false;
        public int MaxBattleTurnsSafetyLimit { get; set; } = 200;
        public int MaxActionsPerTurnSafetyLimit { get; set; } = 200;
    }

    /// <summary>
    /// 자동 공격 1회 호출(<see cref="OfficialSimCommandKind.AutoAttackStep"/> 또는 <see cref="OfficialSimCommandKind.AutoAttackAll"/>)과
    /// 실제 Core <c>Attack</c> JU 구간 사이의 불변 관측 기록 (IMP-061A EXEC-05 PM-F04-02).
    /// 요약 수치(<c>AutoAttackSteps</c>, <c>LastAutoAttackStop</c>)를 자기 복사가 아니라 Core <c>EventLog.Batches</c> 및
    /// <c>ExecutedCommands</c>와 독립 교차 검증할 수 있는 근거로 제공한다.
    /// </summary>
    public sealed class OfficialAutoAttackInvocationRecord
    {
        public int CommandIndex { get; }
        public bool IsAutoAll { get; }
        public int StepCount { get; }
        public AutoAttackStop StopReason { get; }
        public int FirstJuSequence { get; }
        public int LastJuSequence { get; }

        public OfficialAutoAttackInvocationRecord(
            int commandIndex,
            bool isAutoAll,
            int stepCount,
            AutoAttackStop stopReason,
            int firstJuSequence,
            int lastJuSequence)
        {
            CommandIndex = commandIndex;
            IsAutoAll = isAutoAll;
            StepCount = stepCount;
            StopReason = stopReason;
            FirstJuSequence = firstJuSequence;
            LastJuSequence = lastJuSequence;
        }
    }

    /// <summary>전투 1건의 공식 실행 기록.</summary>
    public sealed class OfficialSimBattleRecord
    {
        public string EncounterId { get; set; }
        public int Floor { get; set; }
        public int Node { get; set; }
        public NodeKind Kind { get; set; }
        public BattleOutcome CoreOutcome { get; set; }
        public OfficialSimOutcome SimOutcome { get; set; }
        public string Classification { get; set; }
        public int Turns { get; set; }
        public int HpStart { get; set; }
        public int HpEnd { get; set; }
        public int TrapsInstalled { get; set; }
        public int TrapsFired { get; set; }
        public int AutoAttackSteps { get; set; }
        public AutoAttackStop LastAutoAttackStop { get; set; }
        /// <summary>실제 실행된 자동 공격 호출별 Core Attack JU 구간 관측 기록 (EXEC-05 PM-F04-02).</summary>
        public List<OfficialAutoAttackInvocationRecord> AutoAttackTrace { get; } = new List<OfficialAutoAttackInvocationRecord>();
        public int CommandsExecuted { get; set; }
        public int EventCount { get; set; }
        /// <summary>실제 발생한 공식 전투 이벤트의 내용·인자·순서 불변 기록 (PM-F01).</summary>
        public OfficialBattleEventLog EventLog { get; set; }
        public long BattleRngConsumed { get; set; }
        /// <summary>전투 개시 직후(1턴 시작 정착 시점)의 구조화 전투 스냅샷 (EXEC-05 PM-F04-02 HpStart/Floor/Kind 독립 검증용).</summary>
        public OfficialBattleStateSnapshot InitialBattleSnapshot { get; set; }
        /// <summary>보고·식별용 요약 SHA-256 해시. 실제 상태 동등성 판정은 <see cref="FinalBattleSnapshot"/> 비교를 사용한다 (PM-F07).</summary>
        public string FinalStateHash { get; set; }
        /// <summary>결정적 상태 동등성 비교용 구조화 전투 스냅샷 (PM-F07).</summary>
        public OfficialBattleStateSnapshot FinalBattleSnapshot { get; set; }
        public string EndReason { get; set; }
        /// <summary>이 전투가 끝난다고 판정한 지점의 불변 근거 (EXEC-06 PM-F05-01).</summary>
        public OfficialTerminationEvidence Termination { get; set; }
    }

    /// <summary>공식 시뮬레이션 실행 결과 및 재현 근거.</summary>
    public sealed class OfficialSimResult
    {
        public string ClassId { get; set; }
        public long Seed { get; set; }
        public long PolicySeed { get; set; }
        public string PolicyId { get; set; }
        public string PolicyVersion { get; set; }
        public string ContentFingerprint { get; set; }
        public OfficialSimScope Scope { get; set; }
        public int MaxFloor { get; set; }
        /// <summary>단독 전투(<see cref="OfficialCoreSimulator.RunBattle"/>) 실행 여부 (EXEC-03 R01 수명주기 구분용).</summary>
        public bool IsStandaloneBattle { get; set; }
        public OfficialSimOutcome Outcome { get; set; }
        /// <summary>
        /// <see cref="BattleOutcomeClassification"/> 계약 문자열.
        /// <see cref="OfficialSimOutcome.SimulationError"/>일 때 반드시 <see cref="BattleOutcomeClassification.SimulationError"/>(<c>simulation_error</c>)다.
        /// </summary>
        public string Classification { get; set; }
        public string EndReason { get; set; }
        public string ErrorCode { get; set; }
        public string ErrorDetail { get; set; }
        public int FloorReached { get; set; }
        public int NodesCompleted { get; set; }
        public string FinalNodeId { get; set; }
        public int FinalHp { get; set; }
        public int FinalMaxHp { get; set; }
        public int FinalGold { get; set; }
        public int CommandsExecuted { get; set; }
        public int IllegalCommandAttempts { get; set; }
        /// <summary>보고·식별용 요약 SHA-256 해시. 실제 상태 동등성 비교는 <see cref="FinalRunSnapshot"/> 또는 <see cref="FinalBattleSnapshot"/>을 사용한다 (PM-F07).</summary>
        public string FinalStateHash { get; set; }
        /// <summary>공식 런 저장(v4) 직렬화 및 비전투 진행 상태를 포함한 결정적 런 상태 스냅샷 (PM-F07).</summary>
        public OfficialRunStateSnapshot FinalRunSnapshot { get; set; }
        /// <summary>단일 전투 실행의 결정적 전투 상태 스냅샷 (PM-F07).</summary>
        public OfficialBattleStateSnapshot FinalBattleSnapshot { get; set; }
        public List<string> FinalDeckCardIds { get; } = new List<string>();
        public List<string> FinalRelicIds { get; } = new List<string>();
        public List<string> VisitedNodeIds { get; } = new List<string>();
        public List<int> ClearedFloors { get; } = new List<int>();
        public List<OfficialSimBattleRecord> Battles { get; } = new List<OfficialSimBattleRecord>();
        public List<string> CommandTrace { get; } = new List<string>();
        /// <summary>실행된 공식 명령 전체 인자 불변 기록 (PM-F02 명령-상태 대응 검증용).</summary>
        public List<OfficialSimCommand> ExecutedCommands { get; } = new List<OfficialSimCommand>();
        /// <summary>공식 명령 실행 경계별 중간 상태 스냅샷 기록 (PM-F02).</summary>
        public List<OfficialBoundaryStateRecord> BoundaryStates { get; } = new List<OfficialBoundaryStateRecord>();
        public bool BoundaryStatesRecorded { get; set; }
        /// <summary>실행을 시작할 때 요청에서 복사한 실제 적용 설정 (EXEC-06 PM-F05-01).</summary>
        public OfficialAppliedExecutionSettings AppliedSettings { get; set; }
        /// <summary>실행이 끝난다고 판정한 지점의 불변 근거 (EXEC-06 PM-F05-01).</summary>
        public OfficialTerminationEvidence Termination { get; set; }
        /// <summary>실제 실행한 모든 명령의 실행 근거. 관측 설정과 무관하게 명령 순서대로 기록한다 (EXEC-06 PM-F05-02).</summary>
        public List<OfficialCommandExecutionRecord> CommandExecutions { get; } = new List<OfficialCommandExecutionRecord>();
    }

    /// <summary>
    /// 닫힌 공식 <see cref="JudgmentEventBatch"/> 1건의 불변 배치 경계·메타데이터 관측 기록 (IMP-061A EXEC-03 R04).
    /// 단순 평탄화로 실행 경계(JU 입력·RNG 소비 범위·정착 결과·이벤트 구간)를 유실하지 않는다.
    /// </summary>
    public sealed class OfficialBattleEventBatchRecord
    {
        public int BatchIndex { get; }
        public string RunId { get; }
        public int SessionSequence { get; }
        public int BattleSeed { get; }
        public int JuSequence { get; }
        public string InputActionKind { get; }
        public int? InputActorEntitySequence { get; }
        public int? InputTargetEntitySequence { get; }
        public int? InputCardInstanceId { get; }
        public string DataVersion { get; }
        public long RngConsumedStart { get; }
        public long RngConsumedEnd { get; }
        public long RngConsumedDelta => RngConsumedEnd - RngConsumedStart;
        public JudgmentResultCode ResultCode { get; }
        public int EventStartIndex { get; }
        public int EventCount { get; }

        public OfficialBattleEventBatchRecord(
            int batchIndex,
            string runId,
            int sessionSequence,
            int battleSeed,
            int juSequence,
            string inputActionKind,
            int? inputActorEntitySequence,
            int? inputTargetEntitySequence,
            int? inputCardInstanceId,
            string dataVersion,
            long rngConsumedStart,
            long rngConsumedEnd,
            JudgmentResultCode resultCode,
            int eventStartIndex,
            int eventCount)
        {
            BatchIndex = batchIndex;
            RunId = runId ?? string.Empty;
            SessionSequence = sessionSequence;
            BattleSeed = battleSeed;
            JuSequence = juSequence;
            InputActionKind = inputActionKind ?? string.Empty;
            InputActorEntitySequence = inputActorEntitySequence;
            InputTargetEntitySequence = inputTargetEntitySequence;
            InputCardInstanceId = inputCardInstanceId;
            DataVersion = dataVersion ?? string.Empty;
            RngConsumedStart = rngConsumedStart;
            RngConsumedEnd = rngConsumedEnd;
            ResultCode = resultCode;
            EventStartIndex = eventStartIndex;
            EventCount = eventCount;
        }

        public static OfficialBattleEventBatchRecord FromCore(int batchIndex, int eventStartIndex, JudgmentEventBatch batch)
        {
            if (batch == null) throw new ArgumentNullException(nameof(batch));
            return new OfficialBattleEventBatchRecord(
                batchIndex: batchIndex,
                runId: batch.RunId.Value,
                sessionSequence: batch.SessionId.SessionSequence,
                battleSeed: batch.BattleSeed,
                juSequence: batch.JuId.Sequence,
                inputActionKind: batch.Input != null ? batch.Input.ActionKind : string.Empty,
                inputActorEntitySequence: batch.Input != null && batch.Input.ActorEntityId.HasValue ? batch.Input.ActorEntityId.Value.Sequence : (int?)null,
                inputTargetEntitySequence: batch.Input != null && batch.Input.TargetEntityId.HasValue ? batch.Input.TargetEntityId.Value.Sequence : (int?)null,
                inputCardInstanceId: batch.Input != null ? batch.Input.CardInstanceId : (int?)null,
                dataVersion: batch.DataVersion,
                rngConsumedStart: batch.RngConsumedStart,
                rngConsumedEnd: batch.RngConsumedEnd,
                resultCode: batch.ResultCode,
                eventStartIndex: eventStartIndex,
                eventCount: batch.Events != null ? batch.Events.Count : 0);
        }
    }

    /// <summary>
    /// 실제 발생한 공식 <see cref="BattleEventRecord"/> 1건의 불변 관측 기록 (IMP-061A EXEC-02 PM-F01 / EXEC-03 R04).
    /// 객체 주소·시스템 시각·프로세스 ID 등 비의미적 환경 값을 담지 않으며,
    /// 공식 이벤트의 모든 의미 있는 식별자·대상·출처·수치·코드·순서 및 소속 배치 인덱스를 그대로 보존한다.
    /// </summary>
    public sealed class OfficialBattleEventEntry
    {
        public int EventIndex { get; }
        public int BatchIndex { get; }
        public string RunId { get; }
        public int SessionSequence { get; }
        public int JuSequence { get; }
        public int Sequence { get; }
        public int? CauseSequence { get; }
        public int RootSequence { get; }
        public BattleEventStage Stage { get; }
        public BattleEventKind Kind { get; }
        public BattleEventSource Source { get; }
        public int? ActorEntitySequence { get; }
        public int? TargetEntitySequence { get; }
        public int? CardInstanceId { get; }
        public int? DeltaValue { get; }
        public int? AfterValue { get; }
        public string DetailCode { get; }
        public string IntentId { get; }
        public string ResolutionReason { get; }
        public int? RemainingReserve { get; }

        public OfficialBattleEventEntry(
            int eventIndex,
            string runId,
            int sessionSequence,
            int juSequence,
            int sequence,
            int? causeSequence,
            int rootSequence,
            BattleEventStage stage,
            BattleEventKind kind,
            BattleEventSource source,
            int? actorEntitySequence,
            int? targetEntitySequence,
            int? cardInstanceId,
            int? deltaValue,
            int? afterValue,
            string detailCode,
            string intentId,
            string resolutionReason,
            int? remainingReserve,
            int batchIndex = 0)
        {
            EventIndex = eventIndex;
            BatchIndex = batchIndex;
            RunId = runId ?? string.Empty;
            SessionSequence = sessionSequence;
            JuSequence = juSequence;
            Sequence = sequence;
            CauseSequence = causeSequence;
            RootSequence = rootSequence;
            Stage = stage;
            Kind = kind;
            Source = source;
            ActorEntitySequence = actorEntitySequence;
            TargetEntitySequence = targetEntitySequence;
            CardInstanceId = cardInstanceId;
            DeltaValue = deltaValue;
            AfterValue = afterValue;
            DetailCode = detailCode ?? string.Empty;
            IntentId = intentId;
            ResolutionReason = resolutionReason;
            RemainingReserve = remainingReserve;
        }

        public static OfficialBattleEventEntry FromCore(int eventIndex, BattleEventRecord record, int batchIndex = 0)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            return new OfficialBattleEventEntry(
                eventIndex: eventIndex,
                runId: record.RunId.Value,
                sessionSequence: record.SessionId.SessionSequence,
                juSequence: record.JuId.Sequence,
                sequence: record.Sequence,
                causeSequence: record.CauseSequence,
                rootSequence: record.RootSequence,
                stage: record.Stage,
                kind: record.Kind,
                source: record.Source,
                actorEntitySequence: record.ActorEntityId.HasValue ? record.ActorEntityId.Value.Sequence : (int?)null,
                targetEntitySequence: record.TargetEntityId.HasValue ? record.TargetEntityId.Value.Sequence : (int?)null,
                cardInstanceId: record.CardInstanceId,
                deltaValue: record.DeltaValue,
                afterValue: record.AfterValue,
                detailCode: record.DetailCode,
                intentId: record.IntentId,
                resolutionReason: record.ResolutionReason,
                remainingReserve: record.RemainingReserve,
                batchIndex: batchIndex);
        }
    }

    /// <summary>전투 1건에서 실제 발생한 공식 이벤트·배치 목록의 불변 순서 보존 관측 기록 (PM-F01 / EXEC-03 R04).</summary>
    public sealed class OfficialBattleEventLog
    {
        public IReadOnlyList<OfficialBattleEventEntry> Events { get; }
        public IReadOnlyList<OfficialBattleEventBatchRecord> Batches { get; }
        public int BatchCount { get; }
        public int SourceBatchCount { get; }
        public int SourceEventCount { get; }
        public bool HasBatchMetadata { get; }
        public bool IsComparable { get; }
        public string UncomparableReason { get; }
        /// <summary>
        /// Core Sink에서 옮겨 적은 시점의 이벤트·배치 전체 내용 지문 (EXEC-06 PM-F05-03).
        /// 대상·수치·상세 코드처럼 결과 안에 두 번째 원본이 없는 값이 기록 뒤에 바뀌었는지 확인한다. Core에서 만들지 않은 기록이면 null이다.
        /// </summary>
        public string SourceContentHash { get; }

        public OfficialBattleEventLog(
            IEnumerable<OfficialBattleEventEntry> events,
            int batchCount,
            bool isComparable = true,
            string uncomparableReason = null)
        {
            Events = OfficialSimFreeze.List(events);
            Batches = Array.AsReadOnly(Array.Empty<OfficialBattleEventBatchRecord>());
            BatchCount = batchCount;
            SourceBatchCount = batchCount;
            SourceEventCount = Events.Count;
            HasBatchMetadata = false;
            IsComparable = isComparable;
            UncomparableReason = uncomparableReason;
        }

        public OfficialBattleEventLog(
            IEnumerable<OfficialBattleEventEntry> events,
            IEnumerable<OfficialBattleEventBatchRecord> batches,
            int sourceBatchCount,
            int sourceEventCount,
            bool isComparable = true,
            string uncomparableReason = null,
            string sourceContentHash = null)
        {
            SourceContentHash = sourceContentHash;
            Events = OfficialSimFreeze.List(events);
            Batches = OfficialSimFreeze.List(batches);
            BatchCount = Batches.Count;
            SourceBatchCount = sourceBatchCount;
            SourceEventCount = sourceEventCount;
            HasBatchMetadata = true;
            IsComparable = isComparable;
            UncomparableReason = uncomparableReason;
        }

        public static OfficialBattleEventLog FromSink(
            RecordingBattleEventSink sink,
            int? expectedCoreJuCount = null,
            int? expectedCoreEventCount = null,
            bool hasActiveJu = false,
            Exception sinkException = null)
        {
            if (sink == null)
                return new OfficialBattleEventLog(
                    Array.Empty<OfficialBattleEventEntry>(),
                    Array.Empty<OfficialBattleEventBatchRecord>(),
                    expectedCoreJuCount ?? 0,
                    expectedCoreEventCount ?? 0,
                    isComparable: false,
                    uncomparableReason: "EVENT_SINK_NULL");

            var batches = sink.SnapshotBatches();
            var batchRecords = new List<OfficialBattleEventBatchRecord>(batches.Count);
            var list = new List<OfficialBattleEventEntry>();
            int index = 0;

            if (sinkException != null)
                return new OfficialBattleEventLog(list, batchRecords, expectedCoreJuCount ?? batches.Count, expectedCoreEventCount ?? 0, isComparable: false, uncomparableReason: "SINK_DELIVERY_EXCEPTION:" + sinkException.GetType().Name);
            if (hasActiveJu)
                return new OfficialBattleEventLog(list, batchRecords, expectedCoreJuCount ?? batches.Count, expectedCoreEventCount ?? 0, isComparable: false, uncomparableReason: "UNSETTLED_ACTIVE_JU");

            for (int b = 0; b < batches.Count; b++)
            {
                var batch = batches[b];
                if (batch == null)
                    return new OfficialBattleEventLog(list, batchRecords, expectedCoreJuCount ?? batches.Count, expectedCoreEventCount ?? index, isComparable: false, uncomparableReason: $"EVENT_BATCH_NULL_AT_{b}");
                if (batch.Events == null)
                    return new OfficialBattleEventLog(list, batchRecords, expectedCoreJuCount ?? batches.Count, expectedCoreEventCount ?? index, isComparable: false, uncomparableReason: $"EVENT_BATCH_LIST_NULL_AT_{b}");
                if (!Enum.IsDefined(typeof(JudgmentResultCode), batch.ResultCode))
                    return new OfficialBattleEventLog(list, batchRecords, expectedCoreJuCount ?? batches.Count, expectedCoreEventCount ?? index, isComparable: false, uncomparableReason: $"UNKNOWN_BATCH_RESULT_CODE_{(int)batch.ResultCode}_AT_{b}");

                int startIndex = index;
                for (int e = 0; e < batch.Events.Count; e++)
                {
                    var rec = batch.Events[e];
                    if (rec == null)
                        return new OfficialBattleEventLog(list, batchRecords, expectedCoreJuCount ?? batches.Count, expectedCoreEventCount ?? index, isComparable: false, uncomparableReason: $"EVENT_RECORD_NULL_AT_{index}");
                    if (!Enum.IsDefined(typeof(BattleEventKind), rec.Kind))
                        return new OfficialBattleEventLog(list, batchRecords, expectedCoreJuCount ?? batches.Count, expectedCoreEventCount ?? index, isComparable: false, uncomparableReason: $"UNKNOWN_EVENT_KIND_{(int)rec.Kind}_AT_{index}");
                    if (!Enum.IsDefined(typeof(BattleEventStage), rec.Stage))
                        return new OfficialBattleEventLog(list, batchRecords, expectedCoreJuCount ?? batches.Count, expectedCoreEventCount ?? index, isComparable: false, uncomparableReason: $"UNKNOWN_EVENT_STAGE_{(int)rec.Stage}_AT_{index}");
                    if (!Enum.IsDefined(typeof(BattleEventSource), rec.Source))
                        return new OfficialBattleEventLog(list, batchRecords, expectedCoreJuCount ?? batches.Count, expectedCoreEventCount ?? index, isComparable: false, uncomparableReason: $"UNKNOWN_EVENT_SOURCE_{(int)rec.Source}_AT_{index}");

                    list.Add(OfficialBattleEventEntry.FromCore(index, rec, batchIndex: b));
                    index++;
                }

                batchRecords.Add(OfficialBattleEventBatchRecord.FromCore(b, startIndex, batch));
            }

            int srcBatchCount = expectedCoreJuCount ?? batches.Count;
            int srcEventCount = expectedCoreEventCount ?? list.Count;

            if (expectedCoreJuCount.HasValue && batchRecords.Count != expectedCoreJuCount.Value)
                return new OfficialBattleEventLog(list, batchRecords, srcBatchCount, srcEventCount, isComparable: false, uncomparableReason: $"BATCH_COUNT_MISMATCH_VS_CORE(captured={batchRecords.Count},core={expectedCoreJuCount.Value})");
            if (expectedCoreEventCount.HasValue && list.Count != expectedCoreEventCount.Value)
                return new OfficialBattleEventLog(list, batchRecords, srcBatchCount, srcEventCount, isComparable: false, uncomparableReason: $"EVENT_COUNT_MISMATCH_VS_CORE(captured={list.Count},core={expectedCoreEventCount.Value})");

            return new OfficialBattleEventLog(list, batchRecords, srcBatchCount, srcEventCount, isComparable: true, sourceContentHash: OfficialStateComparer.ComputeEventLogContentHash(list, batchRecords));
        }
    }

    /// <summary>공식 명령 실행 경계 종류 (PM-F02).</summary>
    public enum OfficialBoundaryKind
    {
        RunInitial = 0,
        BeforeRunCommand = 1,
        AfterRunCommand = 2,
        BattleInitial = 3,
        BeforeBattleCommand = 4,
        AfterBattleCommand = 5,
        BattleFinal = 6,
        RunFinal = 7
    }

    /// <summary>
    /// 공식 명령 실행 경계 1건의 불변 상태 관측 기록 (IMP-061A EXEC-02 PM-F02).
    /// 런타임 Core 객체 참조를 보관하지 않고 <see cref="OfficialStateComparer"/>가 캡처한 불변 스냅샷만 보관한다.
    /// </summary>
    public sealed class OfficialBoundaryStateRecord
    {
        public int Sequence { get; }
        public int CommandIndex { get; }
        public OfficialSimCommand Command { get; }
        public OfficialSimPhase Phase { get; }
        public string NodeId { get; }
        public string EncounterId { get; }
        public int BattleIndex { get; }
        public OfficialBoundaryKind BoundaryKind { get; }
        /// <summary>실행 후 경계(<c>After*</c>, <c>BattleFinal</c>, <c>RunFinal</c>)에서의 공식 실행 결과 분류 (EXEC-03 R03).</summary>
        public OfficialSimOutcome? ExecutionOutcome { get; }
        public OfficialRunStateSnapshot RunSnapshot { get; }
        public OfficialBattleStateSnapshot BattleSnapshot { get; }
        public bool IsComparable { get; }
        public string UncomparableReason { get; }

        public OfficialBoundaryStateRecord(
            int sequence,
            int commandIndex,
            OfficialSimCommand command,
            OfficialSimPhase phase,
            string nodeId,
            string encounterId,
            int battleIndex,
            OfficialBoundaryKind boundaryKind,
            OfficialRunStateSnapshot runSnapshot = null,
            OfficialBattleStateSnapshot battleSnapshot = null,
            bool? isComparableOverride = null,
            string uncomparableReasonOverride = null,
            OfficialSimOutcome? executionOutcome = null)
        {
            Sequence = sequence;
            CommandIndex = commandIndex;
            Command = command;
            Phase = phase;
            NodeId = nodeId ?? string.Empty;
            EncounterId = encounterId ?? string.Empty;
            BattleIndex = battleIndex;
            BoundaryKind = boundaryKind;
            ExecutionOutcome = executionOutcome;
            RunSnapshot = runSnapshot;
            BattleSnapshot = battleSnapshot;

            if (isComparableOverride.HasValue)
            {
                IsComparable = isComparableOverride.Value;
                UncomparableReason = uncomparableReasonOverride;
            }
            else if (runSnapshot != null && battleSnapshot != null)
            {
                IsComparable = false;
                UncomparableReason = "AMBIGUOUS_DUAL_SNAPSHOT";
            }
            else if (runSnapshot != null)
            {
                IsComparable = runSnapshot.IsComparable;
                UncomparableReason = runSnapshot.UncomparableReason;
            }
            else if (battleSnapshot != null)
            {
                IsComparable = battleSnapshot.IsComparable;
                UncomparableReason = battleSnapshot.UncomparableReason;
            }
            else
            {
                IsComparable = false;
                UncomparableReason = uncomparableReasonOverride ?? "MISSING_SNAPSHOT";
            }
        }
    }

    /// <summary>자동 공격 1회 실행 결과 (FV-01 수동 재현 검증용).</summary>
    public sealed class OfficialAutoAttackRunResult
    {
        public AutoAttackStop StopReason { get; set; }
        public int TurnBefore { get; set; }
        public int TurnAfter { get; set; }
        public BattleState StateAfter { get; set; }
        public BattleOutcome OutcomeAfter { get; set; }
        public bool HitSafetyCap { get; set; }
        public List<(string AttackerUnitId, string TargetUnitId)> ExecutedPairs { get; } = new List<(string, string)>();
    }
}
