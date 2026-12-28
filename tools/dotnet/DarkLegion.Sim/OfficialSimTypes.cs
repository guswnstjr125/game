using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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

    /// <summary>
    /// 불변 합법 명령 값 객체. 정책은 열거된 목록에서만 선택하며,
    /// 실행 어댑터는 <see cref="Key"/>를 기준으로 현재 합법 명령 집합 소속 여부를 다시 검증한다.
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
            PickKeys = pickKeys == null
                ? (IReadOnlyList<string>)Array.Empty<string>()
                : new ReadOnlyCollection<string>(new List<string>(pickKeys));
            AttackerUnitId = attackerUnitId;
            TargetUnitId = targetUnitId;
            ChoiceIndex = choiceIndex;
            TargetId = targetId;
            RemoveCardInstanceId = removeCardInstanceId;
            Generation = generation;
        }

        public bool Equals(OfficialSimCommand other) =>
            other != null && Kind == other.Kind && string.Equals(Key, other.Key, StringComparison.Ordinal);

        public override bool Equals(object obj) => Equals(obj as OfficialSimCommand);
        public override int GetHashCode() => unchecked(((int)Kind * 397) ^ StringComparer.Ordinal.GetHashCode(Key));
        public override string ToString() => Key;
    }

    /// <summary>정책에 전달되는 읽기 전용 런 덱 카드 뷰.</summary>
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

    /// <summary>정책에 전달되는 읽기 전용 전투 스냅샷. 가변 Core 객체를 노출하지 않는다.</summary>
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
        public IReadOnlyList<HandCardView> Hand { get; }
        public IReadOnlyList<SlotView> Allies { get; }
        public IReadOnlyList<SlotView> Enemies { get; }
        public SlotView Boss { get; }
        public IReadOnlyList<InstalledTrapView> Traps { get; }
        public IReadOnlyList<StatusView> PlayerStatuses { get; }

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
            Hand = Array.AsReadOnly(snap.Hand ?? Array.Empty<HandCardView>());
            Allies = Array.AsReadOnly(snap.Allies ?? Array.Empty<SlotView>());
            Enemies = Array.AsReadOnly(snap.Enemies ?? Array.Empty<SlotView>());
            Boss = snap.Boss;
            Traps = Array.AsReadOnly(snap.Traps ?? Array.Empty<InstalledTrapView>());
            PlayerStatuses = Array.AsReadOnly(snap.PlayerStatuses ?? Array.Empty<StatusView>());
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
            CardChoices = cardChoices ?? Array.Empty<string>();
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
            Offers = offers ?? Array.Empty<OfficialSimShopOfferView>();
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
            BuffCandidateIds = buffCandidateIds ?? Array.Empty<string>();
            PurifiableDebuffSequences = purifiableDebuffSequences ?? Array.Empty<int>();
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
        public IReadOnlyList<OfficialEventOptionView> Options { get; }
        public IReadOnlyList<string> CardChoices { get; }

        public OfficialSimEventState(string nodeId, string eventId, int generation, bool needsCardChoice, bool needsIntermediateChoice, bool needsLethalConfirm, bool needsSpecialBattle, bool nodeEffectConfirmed, IReadOnlyList<OfficialEventOptionView> options, IReadOnlyList<string> cardChoices)
        {
            NodeId = nodeId;
            EventId = eventId;
            Generation = generation;
            NeedsCardChoice = needsCardChoice;
            NeedsIntermediateChoice = needsIntermediateChoice;
            NeedsLethalConfirm = needsLethalConfirm;
            NeedsSpecialBattle = needsSpecialBattle;
            NodeEffectConfirmed = nodeEffectConfirmed;
            Options = options ?? Array.Empty<OfficialEventOptionView>();
            CardChoices = cardChoices ?? Array.Empty<string>();
        }
    }

    /// <summary>정책이 의사결정에 사용하는 완전 읽기 전용 시뮬레이션 상태 뷰.</summary>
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
            Deck = deck ?? Array.Empty<OfficialSimCardView>();
            Relics = relics ?? Array.Empty<string>();
            VisitedNodeIds = visitedNodeIds ?? Array.Empty<string>();
            ClearedFloors = clearedFloors ?? Array.Empty<int>();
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
    /// 정책은 읽기 전용 상태 스냅샷(<see cref="OfficialSimState"/>)과 합법 명령 목록만 받고,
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
        /// 기술적 무한 루프 방지용 전투 턴 안전 제한 (공식 게임 규칙의 턴 상한이 아니다).
        /// 도달 시 패배가 아니라 <see cref="OfficialSimOutcome.Unfinished"/>로 분류한다.
        /// </summary>
        public int MaxBattleTurnsSafetyLimit { get; set; } = 200;
        /// <summary>기술적 턴당 행동 수 안전 제한. 도달 시 <see cref="OfficialSimOutcome.Unfinished"/>.</summary>
        public int MaxActionsPerTurnSafetyLimit { get; set; } = 200;
        /// <summary>기술적 런 전체 명령 수 안전 제한. 도달 시 <see cref="OfficialSimOutcome.Unfinished"/>.</summary>
        public int MaxRunCommandsSafetyLimit { get; set; } = 20000;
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
        public int MaxBattleTurnsSafetyLimit { get; set; } = 200;
        public int MaxActionsPerTurnSafetyLimit { get; set; } = 200;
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
        public int CommandsExecuted { get; set; }
        public int EventCount { get; set; }
        public string FinalStateHash { get; set; }
        public string EndReason { get; set; }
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
        public string FinalStateHash { get; set; }
        public List<string> FinalDeckCardIds { get; } = new List<string>();
        public List<string> FinalRelicIds { get; } = new List<string>();
        public List<string> VisitedNodeIds { get; } = new List<string>();
        public List<int> ClearedFloors { get; } = new List<int>();
        public List<OfficialSimBattleRecord> Battles { get; } = new List<OfficialSimBattleRecord>();
        public List<string> CommandTrace { get; } = new List<string>();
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
