using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>전투 화면 입력 (`37` §2.1). 화면은 이 목록으로 잠그고, 통과한 입력만 Core를 부른다.</summary>
    public enum BattleScreenInput
    {
        Summon,
        PlaySkillOrAction,
        Sacrifice,
        Fusion,
        ToggleCommand,
        SetAttackTarget,
        Move,
        EndTurn,
        Attack,
        Inspect,
        ChooseDiscard,
        ChooseReplace
    }

    /// <summary>
    /// 효과가 플레이어의 선택을 기다리는 상태 (GUI-08). 선택을 마치기 전에는 다른 입력·턴 종료가 막힌다.
    /// 둘 다 효과의 일부라 취소가 없다 (D-63 버리기, `09` §3.2 "선택 필수").
    /// </summary>
    public enum BattleChoiceMode
    {
        None,
        /// <summary>손패에서 버릴 카드 (기회 포착, D-63).</summary>
        Discard,
        /// <summary>토큰을 놓을 칸이 없어 교체할 Front 아군 (`09` §3).</summary>
        Replace
    }

    /// <summary>
    /// 페이즈별 입력 잠금. Main Phase 밖에서는 `37` §2.1 표대로 막고, 커맨드·턴 종료만 Command Phase에서도 연다.
    /// 상세 보기는 항상. 버릴 카드·토큰 교체는 Core가 그 상태로 들어갈 때만 (`09` §3.2, D-63).
    /// </summary>
    public static class BattleScreenRules
    {
        /// <summary>2턴 팁이 닫히는 시간 (`37` §3, 단계 4·5).</summary>
        public const int TipDismissSeconds = 3;

        public static bool PhaseAllows(BattleScreenInput input, BattleState state)
        {
            switch (input)
            {
                case BattleScreenInput.Inspect:
                    return true;
                case BattleScreenInput.Sacrifice:
                    // RD08-S01·T8-20: 전장 몬스터를 골라 희생하는 독립 입력은 없다. 희생은 카드 사용 JU 안에서만 일어난다.
                    return false;
                case BattleScreenInput.Summon:
                case BattleScreenInput.PlaySkillOrAction:
                case BattleScreenInput.Fusion:
                case BattleScreenInput.Move:
                    return state == BattleState.PlayerPhase;
                case BattleScreenInput.ToggleCommand:
                case BattleScreenInput.SetAttackTarget:
                case BattleScreenInput.EndTurn:
                case BattleScreenInput.Attack:
                    return state == BattleState.PlayerPhase || state == BattleState.CommandPhase;
                case BattleScreenInput.ChooseDiscard:
                    return state == BattleState.WaitingDiscard;
                case BattleScreenInput.ChooseReplace:
                    return state == BattleState.WaitingReplace;
                default:
                    return false;
            }
        }

        /// <summary>의도 종류 아이콘의 글자 (D-28). 그림이 없어도 종류만 보인다.</summary>
        public static string IntentLabel(IntentKind kind)
        {
            switch (kind)
            {
                case IntentKind.SingleAttack: return "단일 공격";
                case IntentKind.AoE: return "광역 공격";
                case IntentKind.Buff: return "방어·버프";
                case IntentKind.Debuff: return "디버프";
                case IntentKind.Summon: return "소환";
                case IntentKind.Special: return "특수";
                default: return "";
            }
        }

        public static string CommandLabel(UnitCommand command)
        {
            return command == UnitCommand.Defend ? "방어" : "공격";
        }
    }

    /// <summary>손패 한 장. 사용 불가면 화면이 어둡게 둔다 (`37` §2.1).</summary>
    public sealed class HandCardView
    {
        public int InstanceId;
        public string CardId;
        public CardType Type;
        public int Cost;
        /// <summary>할인 전 카드 기본 비용. <see cref="Cost"/>와 비교해 할인 표시를 결정한다.</summary>
        public int BaseCost;
        public bool IsDiscounted => Cost < BaseCost;
        public bool Upgraded;
        public bool Playable;
        public bool NeedsTarget;
        /// <summary>이번 전투에서 직접 사용을 완료한 TOP 개체인지 (`RD-07` RD07-TP01).</summary>
        public bool TopDirectUsed;
        /// <summary>버릴 카드 선택 대기에서 고를 수 있다 (GUI-08).</summary>
        public bool Selectable;
        /// <summary>쓰기 전에 카드 1장을 골라야 한다 (GUI-09). 후보는 <see cref="BattleScreenSession.CardChoices"/>.</summary>
        public CardPick Pick;
        /// <summary>공식 카드의 입력 유형 (§7.6). 공식 전투가 아니면 None이다.</summary>
        public CardInputType Input;
        /// <summary>고른 아군을 회복하는 공식 카드인지.</summary>
        public bool Heals;
        /// <summary>쓸 수 없는 까닭. 쓸 수 있거나 다른 이유로 잠긴 동안이면 null.</summary>
        public string BlockedReason;
        /// <summary>공식 문구 키로 표시해야 하는 차단 사유(예: `ui.card.top_already_used`). 없으면 null.</summary>
        public string BlockedReasonKey;
    }

    /// <summary>버린 더미 등 더미 조회 한 줄 (`RD-20` §6.1, `RD-07` RD07-TP04).</summary>
    public sealed class PileCardView
    {
        public int InstanceId;
        public string CardId;
        public bool TopDirectUsed;
        public bool Revivable;
        /// <summary>사용 완료 TOP이면 `ui.card.top_used_revivable` 또는 `ui.card.top_used_non_revivable`. 일반/미사용이면 null.</summary>
        public string TopStatusTextKey;
    }

    /// <summary>아군 3칸·적 5칸 (`37` §2.1).</summary>
    public sealed class SlotView
    {
        public SlotPosition Position;
        public bool Occupied;
        /// <summary>적 Ex1·Ex2가 비어 있으면 숨긴다.</summary>
        public bool Hidden;
        public string UnitId;
        public string DataId;
        public int Hp;
        public int MaxHp;
        public int Atk;
        public int Def;
        public int Shield;
        public UnitCommand Command;
        public string CommandLabel;
        public IntentKind Intent;
        public string IntentLabel;
        /// <summary>진화할 수 있는 아군의 진행도. 진화하지 않으면 null.</summary>
        public EvolutionView Evolution;
        /// <summary>융합으로 나온 몬스터인지.</summary>
        public bool FusionResult;
        /// <summary>이미 받은 원소 강화. 없으면 null.</summary>
        public ElementKind? Element;
        /// <summary>적의 이번 라운드 예고. 아군은 null.</summary>
        public IntentView IntentInfo;
        /// <summary>보스 본체 전용 값. 보스가 아니면 null.</summary>
        public BossInfoView BossInfo;
        /// <summary>아군 몬스터의 공격 가능 상태와 남은 횟수.</summary>
        public AttackReadiness Readiness;
        public int AttacksLeft;
        public int ExecuteAuraTurns;
        public string AttackTargetId;
        /// <summary>토큰 교체 대기에서 고를 수 있는 아군 (Front, GUI-08).</summary>
        public bool Selectable;
        public StatusView[] Statuses = new StatusView[0];
    }

    /// <summary>아군 하나의 진화 진행도 (DC-UI-BTL-07). 진화는 라운드 끝에 저절로 일어나므로 입력은 없다.</summary>
    public sealed class EvolutionView
    {
        public int Progress { get; internal set; }
        public int Required { get; internal set; }
        /// <summary>다음 단계가 될 수 있는 몬스터 정의 ID. 갈래가 있으면 여럿이다.</summary>
        public IReadOnlyList<string> Next { get; internal set; }
        /// <summary>먼저 씨앗 카드로 활성화해야 진행도가 쌓이는지.</summary>
        public bool NeedsSeed { get; internal set; }
    }

    public sealed class StatusView
    {
        /// <summary>공식 StatusDef ID. 공식 상태가 아닌 도발은 null이다. 화면 이름은 이 ID로 찾는다.</summary>
        public string OfficialId;
        /// <summary>공식 문구 키로 이름을 찾는 표시. 공식 전투의 도발만 쓴다. 있고 없음뿐이라 <see cref="Amount"/>는 0이다.</summary>
        public string TextKey;
        public string Name;
        public int Amount;

        /// <summary>공식 데이터의 도발은 방어형뿐이다 (<c>taunt = Defensive</c>).</summary>
        public const string TauntTextKey = "keyword.TauntDefensive.name";

        public static string OfficialIdOf(StatusType type) =>
            type == StatusType.Taunt ? null : "STATUS_" + type.ToString().ToUpperInvariant();
    }

    /// <summary>융합 창에 보여줄 비용·예상 결과 (`37` §2.1). 확인 전에 난수를 굴리지 않는다.</summary>
    public sealed class FusionPreview
    {
        public int Cost;
        public string ResultCardId;
        public bool Random;
        public bool CanConfirm;
        public FusionError Error;
    }

    /// <summary>전투 화면이 그릴 값. Core 상태를 읽기만 한다.</summary>
    public sealed class BattleScreenSnapshot
    {
        public int Floor;
        public int Node;
        public int Turn;
        public int MaxTurn;
        public int Hp;
        public int MaxHp;
        public int PlayerShield;
        public int Crystal;
        /// <summary>다음 플레이어 턴 시작에 더해질 예약 크리스탈 (`RD-20` §6.1, `RuntimePlayer.NextTurnCrystal` 단일 출처).</summary>
        public int NextTurnCrystal;
        public int FusionCharge;
        /// <summary>성소에서 받은 무료 융합이 남아 있다 (충전을 쓰지 않는다, D-62).</summary>
        public bool FreeFusion;
        public int DrawCount;
        public int DiscardCount;
        public int ExhaustCount;
        public bool EndTurnEnabled;
        public bool FusionEnabled;
        public bool SacrificeEnabled;
        public BattleOutcome Outcome;
        public BattleState State;
        /// <summary>0이면 안내 문구 없음. 1~5는 `37` §3.</summary>
        public int TutorialStep;
        public string TutorialMessage;
        public bool TutorialBlocking;
        public string HighlightCardId;
        public string HighlightCardId2;
        public SlotPosition? HighlightAllySlot;
        public bool HighlightSacrifice;
        public bool HighlightIntents;
        public bool HighlightCommands;
        public bool WaitingDiscard;
        public bool WaitingReplace;
        /// <summary>지금 기다리는 선택과 그 안내 (GUI-08). None이면 안내는 null.</summary>
        public BattleChoiceMode Choice;
        public BattleChoiceId? ChoiceRequestId;
        public string ChoicePrompt;
        public int PendingDiscards;
        /// <summary>선택 대기 때문에 턴 종료가 막힌 이유. 막히지 않았거나 다른 이유면 null.</summary>
        public string EndTurnBlockedReason;
        public HandCardView[] Hand = new HandCardView[0];
        /// <summary>설치한 함정, 설치 순서. 공식 전투가 아니면 비어 있다.</summary>
        public InstalledTrapView[] Traps = new InstalledTrapView[0];
        public SlotView[] Allies = new SlotView[BattleField.AllySlotCount];
        public SlotView[] Enemies = new SlotView[BattleField.EnemySlotCount];
        /// <summary>보스전인지. 보스 본체는 적 4칸과 다른 자리를 쓴다 (DC-UI-BTL-03).</summary>
        public bool BossBattle;
        /// <summary>보스 본체. 보스전이 아니거나 본체가 쓰러졌으면 null.</summary>
        public SlotView Boss;
        /// <summary>일반·정예전에서 아직 나오지 않은 적의 수. 보스전은 해당 없음(null)이다. 종류와 순서는 담지 않는다 (DC-ENM-09).</summary>
        public int? QueuedEnemyCount;
        /// <summary>지금 예고대로면 플레이어가 받을 예상 피해 합계. 막힐 행동은 뺀다.</summary>
        public int IncomingDamage;
        /// <summary>지금 공격할 수 있는 아군들의 남은 공격 횟수 합계.</summary>
        public int AttacksLeft;
        /// <summary>지금 쓸 수 있는 손패 수.</summary>
        public int PlayableCards;
        /// <summary>전체 자동 공격을 시작할 수 없는 까닭. 시작할 수 있으면 None.</summary>
        public AutoAttackStop AutoAttackBlock;
        /// <summary>유물의 발동 한도 (획득 순), 노드 버프, 층 디버프.</summary>
        public IReadOnlyList<RelicUseView> Relics = new RelicUseView[0];
        public IReadOnlyList<RunBuffView> NodeBuffs = new RunBuffView[0];
        public IReadOnlyList<RunBuffView> FloorDebuffs = new RunBuffView[0];
        public StatusView[] PlayerStatuses = new StatusView[0];
        public string[] DrawPile = new string[0];
        public string[] DiscardPile = new string[0];
        public PileCardView[] DiscardPileEntries = new PileCardView[0];
        public string[] ExhaustPile = new string[0];
    }

    /// <summary>
    /// 전투 화면의 입력과 표시 (`27` BattleViewModel, `37` §2.1·§3).
    /// 전투 규칙은 다시 만들지 않고 <see cref="BattleContext"/>를 부른다.
    /// 1층 노드 1 안내 전투는 1~3단계에서 안내한 입력만 받고, 그 동안 턴 종료·융합을 잠근다.
    /// </summary>
    public sealed class BattleScreenSession
    {
        /// <summary>`18` §2 NEC 시작 덱 10장.</summary>
        public static readonly string[] NecStartDeck =
        {
            "NEC_MON_001", "NEC_MON_002", "NEC_MON_003", "NEC_MON_004", "NEC_SKL_001",
            "NEC_SKL_003", "NEC_ACT_001", "NEU_MON_001", "NEU_MON_003", "NEU_ACT_001"
        };

        public const int StartHp = 80;
        public const string StartRelicId = "REL_BLOOD_CHALICE";

        const string ShardId = "NEU_MON_001";
        const string BoneId = "NEC_MON_001";
        const string GhoulId = "NEC_MON_002";
        const string OfficialNecStarterId = "RD15_C_NEC_SM01";
        bool IsOfficialTutorial => Context != null && Context.IsTutorial && Context.UsesOfficialCombat;

        enum Guide
        {
            Off,
            Shard,
            Legion,
            Open,
            TipIntent,
            TipCommand,
            TipsDone
        }

        readonly RunState _run;
        Guide _guide;
        float _tipSeconds;
        bool _busy;
        bool _paused;
        bool _finished;
        bool _settledByRunSession;
        bool _faulted;
        static int _serial;
        readonly UiReadModelChannel<BattleScreenSnapshot> _readModel;

        public BattleContext Context { get; }
        public RunState Run => _run;
        /// <summary>이 전투의 기록 (PNL-02). 공식 전투가 아니면 null. 저장하지 않고 전투와 함께 사라진다.</summary>
        public BattleLog Log { get; }

        BattleScreenSession(RunState run, BattleContext context)
        {
            _run = run;
            Context = context;
            // 레거시 전투에는 기록 화면이 없다. 이미 연결된 수신부가 있으면 이어서 넘긴다.
            if (context.UsesOfficialCombat) context.EventSink = Log = new BattleLog(context, context.EventSink);
            _guide = context.IsTutorial ? Guide.Shard : Guide.Off;
            _readModel = new UiReadModelChannel<BattleScreenSnapshot>("Battle#" + System.Threading.Interlocked.Increment(ref _serial), Capture);
        }

        /// <summary>화면이 바인딩하는 읽기 모델 (IMP-050A 계약). 세션의 열림·닫힘도 여기 하나로 정한다.</summary>
        public IUiReadModelSource<BattleScreenSnapshot> ReadModel => _readModel;

        /// <summary>타이틀이 없을 때 1층 노드 1. 시작 덱·피의 잔·HP 80 (`18` §2, D-32).</summary>
        public static BattleScreenSession StartFirstNecBattle(GameDataLoadResult data, long seed, bool tutorialEnabled)
        {
            var run = RunFlow.NewRun("RUN-1", seed, "NEC", StartHp, NecStartDeck, new[] { StartRelicId }, tutorialEnabled);
            return Start(run, data);
        }

        public static BattleScreenSession Start(RunState run, GameDataLoadResult data)
        {
            return Start(run, data, forced: false);
        }

        public static BattleScreenSession StartForced(RunState run, GameDataLoadResult data)
        {
            return Start(run, data, forced: true);
        }

        static BattleScreenSession Start(RunState run, GameDataLoadResult data, bool forced)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            BattleContext context;
            if (run.OfficialCatalog != null)
            {
                // IMP-044 FIX-01: 공식 런은 항상 공식 전투 진입점을 사용하며 레거시로 자동 대체하지 않는다.
                context = forced
                    ? RunBattle.StartOfficialSpecialEvent(run, run.OfficialCatalog, run.NodeSeed)
                    : RunBattle.StartOfficial(run, run.OfficialCatalog);
            }
            else
            {
                if (data == null) throw new ArgumentNullException(nameof(data));
                context = forced ? RunBattle.StartForced(run, data) : RunBattle.Start(run, data);
            }
            var session = new BattleScreenSession(run, context);
            session.BeginPlayerTurn();
            return session;
        }

        /// <summary>
        /// 공식 런 세션이 진입 저장까지 끝낸 전투를 연다 (IMP-057B). 런 정산은 그 세션의 종료 명령이 맡으므로 여기서는 하지 않는다.
        /// </summary>
        public static BattleScreenSession Open(RunState run, BattleContext context)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            if (context == null) throw new ArgumentNullException(nameof(context));
            var session = new BattleScreenSession(run, context) { _settledByRunSession = true };
            session.BeginPlayerTurn();
            return session;
        }

        public int TutorialStep
        {
            get
            {
                switch (_guide)
                {
                    case Guide.Shard: return 1;
                    // 단계 2(추출→직접 희생)는 RD08-S01·D06으로 진행할 수 없어 건너뛴다 (IMP-024A, 사용자 결정 2026-12-11).
                    case Guide.Legion: return 3;
                    case Guide.TipIntent: return 4;
                    case Guide.TipCommand: return 5;
                    default: return 0;
                }
            }
        }

        public string TutorialMessage
        {
            get
            {
                switch (_guide)
                {
                    case Guide.Shard:
                        // 공식 경로는 사용자 승인 문구 (FIX-QA-02 #372). 레거시 경로는 기존 문구 유지.
                        if (IsOfficialTutorial) return "강조된 몬스터 카드를 앞줄에 소환하라.";
                        return "지옥에서 힘은 대가로 얻는다. 먼저 수정 골렘 파편을 소환하라. 비용은 없다.";
                    case Guide.Legion:
                        return "Crystal로 군단을 세워라. 뼈 병사와 굶주린 구울을 소환하라.";
                    case Guide.TipIntent:
                        return "적 머리 위 아이콘은 이번 턴 적이 할 행동의 종류다. 공격이 오면 대비하라.";
                    case Guide.TipCommand:
                        return "몬스터를 누르면 공격과 방어를 바꿀 수 있다. 방어하면 이번 턴 Shield를 얻는다.";
                    default:
                        return null;
                }
            }
        }

        public bool TutorialBlocking =>
            _guide == Guide.Shard || _guide == Guide.Legion;

        /// <summary>큐 비상 중단이 Outcome에 아직 반영되지 않았으면 즉시 동기화한다 (IMP-006).</summary>
        void SyncEmergencyOutcome()
        {
            if (Context.Queue.EmergencyStopped && Context.Outcome != BattleOutcome.EmergencyStopped)
                Context.EvaluateOutcome();
        }

        /// <summary>
        /// 일시정지 차단 사유 (RD-02 §3·§5·§7, FIX-QA-01 #371). 소유자는 일시정지 메뉴다.
        /// 일시정지 동안 전투 상태를 바꾸는 입력은 모두 거부하고 조회만 남긴다. 다른 잠금(선택 대기·튜토리얼·종료)은 건드리지 않는다.
        /// </summary>
        public bool Paused => _paused;

        public void Pause() => _paused = true;

        public void Resume() => _paused = false;

        /// <summary>화면이 이 전투를 떠났다. 닫힌 세션은 모든 명령을 거부하고 다시 열리지 않는다 (IMP-050B, RD-02 §8).</summary>
        public bool IsClosed => _readModel.IsClosed;

        public void Close() => _readModel.CloseSession();

        /// <summary>명령 처리 중 예외가 났다. 정착을 확인할 수 없으므로 이 세션의 잠금을 풀지 않고 판정도 다시 실행하지 않는다 (RD-02 §7).</summary>
        public bool Faulted => _faulted;

        /// <summary>Core 정착 상태로 본 입력 상태 (RD-20 §12.1). 카드·대상 선택과 연출은 화면이 덧씌운다.</summary>
        public UiInputState InputState
        {
            get
            {
                if (IsClosed) return UiInputState.Transitioning;
                if (_faulted) return UiInputState.Presenting;
                bool enemy = Context.State == BattleState.EnemyPhase;
                if (_busy) return enemy ? UiInputState.EnemyActing : UiInputState.Resolving;
                if (Context.Outcome != BattleOutcome.None || Context.Queue.EmergencyStopped) return UiInputState.Settled;
                if (enemy) return UiInputState.EnemyActing;
                switch (Context.State)
                {
                    case BattleState.WaitingDiscard:
                    case BattleState.WaitingReplace:
                        return UiInputState.ChoicePending;
                    case BattleState.PlayerPhase:
                    case BattleState.CommandPhase:
                        return Context.ActiveChoice != null ? UiInputState.ChoicePending : UiInputState.Ready;
                    default:
                        return UiInputState.Resolving;
                }
            }
        }

        public bool Allows(BattleScreenInput input)
        {
            if (IsClosed) return false;
            if (_busy || _faulted) return input == BattleScreenInput.Inspect;
            if (_paused && input != BattleScreenInput.Inspect) return false;
            SyncEmergencyOutcome();
            if (Context.Outcome != BattleOutcome.None) return input == BattleScreenInput.Inspect;
            if (Context.BlocksNormalInput && input != BattleScreenInput.Inspect
                && !(input == BattleScreenInput.ChooseDiscard && Context.State == BattleState.WaitingDiscard)
                && !(input == BattleScreenInput.ChooseReplace && Context.State == BattleState.WaitingReplace)) return false;
            if (!BattleScreenRules.PhaseAllows(input, Context.State)) return false;
            if (!TutorialBlocking) return true;
            switch (_guide)
            {
                case Guide.Shard:
                case Guide.Legion:
                    return input == BattleScreenInput.Summon || input == BattleScreenInput.Inspect;
                default:
                    return false;
            }
        }

        public BattleScreenSnapshot Capture()
        {
            SyncEmergencyOutcome();
            var player = Context.Player;
            var deck = player.Deck;
            var snap = new BattleScreenSnapshot
            {
                Floor = _run.Floor,
                Node = _run.Node,
                Turn = Context.Turn,
                // 제품 전투는 턴 제한 없음 (F26). 0 = 무제한 표시.
                MaxTurn = 0,
                Hp = player.CurrentHP,
                MaxHp = player.MaxHP.FinalValue,
                PlayerShield = player.Shield,
                Crystal = player.CurrentCrystal,
                NextTurnCrystal = player.NextTurnCrystal,
                FusionCharge = player.FusionCharge,
                DrawCount = deck.DrawPile.Count,
                DiscardCount = deck.DiscardPile.Count,
                ExhaustCount = deck.ExhaustPile.Count,
                EndTurnEnabled = Allows(BattleScreenInput.EndTurn),
                FreeFusion = player.FreeFusionAvailable,
                FusionEnabled = !Context.UsesOfficialCombat && Allows(BattleScreenInput.Fusion) && (player.FusionCharge > 0 || player.FreeFusionAvailable),
                SacrificeEnabled = Allows(BattleScreenInput.Sacrifice) && LivingAlly(null) != null,
                Outcome = Context.Outcome,
                State = Context.State,
                TutorialStep = TutorialStep,
                TutorialMessage = TutorialMessage,
                TutorialBlocking = TutorialBlocking,
                ChoiceRequestId = Context.ActiveChoice?.Id,
                WaitingDiscard = Context.State == BattleState.WaitingDiscard,
                WaitingReplace = Context.State == BattleState.WaitingReplace,
                Hand = deck.Hand.Select(ViewOf).ToArray(),
                Traps = InstalledTrapView.Of(Context),
                PlayerStatuses = StatusesOf(player),
                DrawPile = Ids(deck.DrawPile),
                DiscardPile = Ids(deck.DiscardPile),
                DiscardPileEntries = deck.DiscardPile.Select(DiscardViewOf).ToArray(),
                ExhaustPile = Ids(deck.ExhaustPile)
            };
            FillHighlight(snap);
            for (int i = 0; i < BattleField.AllySlotCount; i++)
                snap.Allies[i] = ViewSlot(TeamType.Player, (SlotPosition)i);
            for (int i = 0; i < BattleField.EnemySlotCount; i++)
                snap.Enemies[i] = ViewSlot(TeamType.Enemy, (SlotPosition)i);
            var boss = Context.Field.Boss;
            snap.BossBattle = boss != null || Context.BattleNodeKind == NodeKind.Boss;
            if (boss != null && !boss.IsDead)
            {
                snap.Boss = ViewUnit(boss, new SlotView { Occupied = true });
                if (Context.OfficialCombat != null) snap.Boss.BossInfo = Context.OfficialCombat.BossInfoOf(Context, boss);
            }
            if (!snap.BossBattle) snap.QueuedEnemyCount = Context.EnemyReserveQueueCount;
            snap.IncomingDamage = Context.PreviewIncomingDamage();
            snap.AttacksLeft = Context.Allies.Where(Context.CanStillAttack).Sum(a => a.RemainingAttacks);
            snap.PlayableCards = snap.Hand.Count(c => c.Playable);
            snap.AutoAttackBlock = NextAutoAttack(null).Stop;
            snap.Relics = RunSummaryView.RelicsOf(_run, Context);
            snap.NodeBuffs = RunSummaryView.NodeBuffsOf(_run);
            snap.FloorDebuffs = RunSummaryView.FloorDebuffsOf(_run);
            FillChoice(snap);
            return snap;
        }

        /// <summary>선택 대기 안내와 고를 수 있는 대상 (GUI-08). 결과 화면에서는 대기가 없다.</summary>
        void FillChoice(BattleScreenSnapshot snap)
        {
            if (Context.Outcome != BattleOutcome.None) return;
            if (Context.State == BattleState.WaitingDiscard)
            {
                snap.Choice = BattleChoiceMode.Discard;
                snap.PendingDiscards = Context.PendingDiscards;
                snap.ChoicePrompt = "버릴 카드를 손패에서 " + Context.PendingDiscards + "장 고르세요. (기회 포착)";
                snap.EndTurnBlockedReason = "버릴 카드를 먼저 고르세요.";
            }
            else if (Context.State == BattleState.WaitingReplace)
            {
                snap.Choice = BattleChoiceMode.Replace;
                snap.ChoicePrompt = "토큰을 놓을 빈 칸이 없습니다. 교체할 Front 아군을 고르세요.";
                snap.EndTurnBlockedReason = "교체할 Front 아군을 먼저 고르세요.";
                var front = Context.Field.At(TeamType.Player, SlotPosition.Front) as RuntimeMonster;
                snap.Allies[(int)SlotPosition.Front].Selectable = front != null && !front.IsDead;
            }
        }

        /// <summary>고른 카드가 필요한 카드(<see cref="CardPick"/>)의 후보. 고를 필요가 없거나 손패에 없으면 빈 배열 (GUI-09).</summary>
        public HandCardView[] CardChoices(int instanceId)
        {
            var card = FindHand(instanceId);
            return card == null ? new HandCardView[0] : Candidates(card).Select(ChoiceView).ToArray();
        }

        /// <summary>고른 카드와 함께 쓴다 (묘지 도굴·연금술). 후보가 아니면 아무것도 바꾸지 않는다 (GUI-09).</summary>
        public bool TryPlayWithCard(int instanceId, int chosenInstanceId)
        {
            if (!Allows(BattleScreenInput.PlaySkillOrAction)) return false;
            var card = FindHand(instanceId);
            if (card == null || !TutorialPlay(card.CardId, null)) return false;
            var chosen = Candidates(card).FirstOrDefault(c => c.InstanceId == chosenInstanceId);
            if (chosen == null) return false;
            return Commit(() => Context.PlayCard(card, null, null, chosen) == PlayResult.Ok, null);
        }

        IEnumerable<RuntimeCard> Candidates(RuntimeCard card)
        {
            var def = Context.Cards?.Get(card.CardId);
            var handler = def != null ? CardEffects.For(def) : CardEffects.For(card.CardId);
            var deck = Context.Player.Deck;
            switch (handler == null ? CardPick.None : handler.Pick)
            {
                case CardPick.DiscardMonster:
                    return deck.DiscardPile.Where(c => !c.TopDirectUsedInBattle && IsMonsterCard(c));
                case CardPick.DiscardOriginalMonster:
                    return deck.DiscardPile.Where(c => !c.TopDirectUsedInBattle && IsMonsterCard(c) && c.IsFromRunDeck && !c.IsTemporary && !c.IsBattleFusionResult);
                case CardPick.HandMonster:
                    return deck.Hand.Where(c => c != card && IsMonsterCard(c));
                default:
                    return Enumerable.Empty<RuntimeCard>();
            }
        }

        bool IsMonsterCard(RuntimeCard card) => Context.Cards?.Get(card.CardId)?.Type == CardType.Monster;

        HandCardView ChoiceView(RuntimeCard card)
        {
            var def = Context.Cards?.Get(card.CardId);
            return new HandCardView
            {
                InstanceId = card.InstanceId,
                CardId = card.CardId,
                Type = def == null ? CardType.Skill : def.Type,
                Cost = CardPlayer.ResolveCost(Context, card),
                BaseCost = card.Cost,
                TopDirectUsed = card.TopDirectUsedInBattle,
                Upgraded = card.Upgraded,
                Selectable = true
            };
        }

        public bool TrySummon(int instanceId, SlotPosition slot)
        {
            if (!Allows(BattleScreenInput.Summon)) return false;
            var card = FindHand(instanceId);
            var def = card == null ? null : Context.Cards?.Get(card.CardId);
            if (def == null || def.Type != CardType.Monster || !TutorialCard(card.CardId)) return false;
            return Commit(() => Context.PlayCard(card, null, slot) == PlayResult.Ok, AfterSummon);
        }

        public bool TryPlay(int instanceId, string targetUnitId)
        {
            if (!Allows(BattleScreenInput.PlaySkillOrAction)) return false;
            var card = FindHand(instanceId);
            var def = card == null ? null : Context.Cards?.Get(card.CardId);
            if (def == null || def.Type == CardType.Monster
                || (def.Type == CardType.Curse && CardEffects.For(def) == null) || !TutorialPlay(card.CardId, targetUnitId))
                return false;
            var target = FindUnit(targetUnitId);
            // RD08-V02: 부활 카드는 사망 개체의 카드(최신 생애의 사망 표식)를 사전 선택 대상으로 넘긴다. 이전 생애 개체는 거부된다.
            if (CardEffects.For(def)?.ReviveMax > 0)
            {
                if (!(target is RuntimeMonster corpse) || !Context.CanReviveAlly(corpse)) return false;
                return Commit(() => Context.PlayCard(new CardPlay { Card = card, ReviveTargets = new[] { corpse.SourceCard } }) == PlayResult.Ok, () => { });
            }
            return Commit(() => Context.PlayCard(card, target) == PlayResult.Ok, () => { });
        }

        /// <summary>공식 카드 한 장의 입력을 시작한다. 모으는 동안 전투는 바뀌지 않는다. 지금 쓸 수 없는 카드면 null.</summary>
        public CardInputFlow BeginCard(int instanceId)
        {
            var card = FindHand(instanceId);
            return card == null || !Context.UsesOfficialCombat || !ViewOf(card).Playable ? null : new CardInputFlow(Context, card);
        }

        /// <summary>모은 선택으로 카드를 쓴다. 비용과 효과는 여기서 한 번만 처리된다.</summary>
        public bool TryPlay(CardInputFlow input)
        {
            if (input == null || FindHand(input.Card.InstanceId) != input.Card || !input.Ready) return false;
            bool summon = Context.Cards.Get(input.Card.CardId).Type == CardType.Monster;
            if (!Allows(summon ? BattleScreenInput.Summon : BattleScreenInput.PlaySkillOrAction) || !TutorialCard(input.Card.CardId)) return false;
            return Commit(() => Context.PlayCard(input.ToPlay()) == PlayResult.Ok, summon ? AfterSummon : (Action)null);
        }

        /// <summary>아군 하나로 적 하나를 직접 공격한다 (DC-BTL-01). 거부되면 아무것도 바뀌지 않는다.</summary>
        public bool TryAttack(string allyId, string enemyId)
        {
            var ally = LivingAlly(allyId);
            var enemy = FindUnit(enemyId) as RuntimeEnemy;
            return ally != null && enemy != null && Attack(ally, enemy);
        }

        bool Attack(RuntimeMonster ally, RuntimeEnemy enemy) =>
            Allows(BattleScreenInput.Attack) && Commit(() => Context.TryAttack(ally, enemy).Accepted, null);

        /// <summary>이 아군이 이 적을 공격하면 어떻게 되는지. 아군이나 적이 없으면 null.</summary>
        public AttackPreview PreviewAttack(string allyId, string enemyId)
        {
            var ally = LivingAlly(allyId);
            var enemy = FindUnit(enemyId) as RuntimeEnemy;
            return ally == null || enemy == null ? null : Context.PreviewAttack(ally, enemy);
        }

        /// <summary>자동 공격의 다음 공격 또는 멈춘 까닭. 아무것도 바꾸지 않는다.</summary>
        public AutoAttackStep NextAutoAttack(string previousAllyId)
        {
            if (IsClosed) return new AutoAttackStep(AutoAttackStop.SessionClosed);
            if (_faulted || _paused || _busy || TutorialBlocking) return new AutoAttackStep(AutoAttackStop.Busy);
            return AutoAttackPlanner.Next(Context, FindUnit(previousAllyId) as RuntimeMonster);
        }

        /// <summary>자동 공격을 한 번 진행한다. 공격 한 번은 개별 공격 한 번과 같은 명령이다.</summary>
        public AutoAttackStep StepAutoAttack(string previousAllyId)
        {
            var step = NextAutoAttack(previousAllyId);
            if (step.Stop != AutoAttackStop.None) return step;
            if (Log != null) Log.Automatic = true;
            try { return Attack(step.Attacker, step.Target) ? step : new AutoAttackStep(AutoAttackStop.Busy); }
            finally { if (Log != null) Log.Automatic = false; }
        }

        /// <summary>공통 희생 Crystal은 없다 (RD08-D06). 기존 화면 호환을 위해 항상 0.</summary>
        public int SacrificeGain(string unitId) => 0;

        /// <summary>전장 몬스터 직접 희생 입력은 없다 (RD08-S01·T8-20). 항상 거부하며 상태를 바꾸지 않는다.</summary>
        public bool TrySacrifice(string unitId) => false;

        public FusionPreview PreviewFusion(int instanceA, int instanceB)
        {
            var preview = new FusionPreview { Error = FusionError.NotInHand };
            var a = FindHand(instanceA);
            var b = FindHand(instanceB);
            if (a == null || b == null) return preview;
            var da = Context.Cards?.Get(a.CardId);
            var db = Context.Cards?.Get(b.CardId);
            if (da != null && db != null && da.Type == CardType.Monster && db.Type == CardType.Monster
                && da.Level == db.Level && a != b)
            {
                preview.Cost = FusionSystem.CostFor(da.Level);
                if (Context.Fusion != null && Context.Fusion.TryGetFixed(a.CardId, b.CardId, out _, out var result))
                    preview.ResultCardId = result;
                else
                    preview.Random = true;
            }
            var error = FusionSystem.Validate(Context, a, b);
            // 공식 융합은 융합 카드로만 한다. 레거시 영구 융합은 공식 전투에서 부르지 않는다.
            if (error == FusionError.None && (Context.UsesOfficialCombat || !Allows(BattleScreenInput.Fusion))) error = FusionError.InvalidPhase;
            preview.Error = error;
            preview.CanConfirm = error == FusionError.None;
            return preview;
        }

        public bool TryFuse(int instanceA, int instanceB)
        {
            if (!PreviewFusion(instanceA, instanceB).CanConfirm) return false;
            var a = FindHand(instanceA);
            var b = FindHand(instanceB);
            return Commit(() => Context.Fuse(a, b).Ok, null);
        }

        public bool ToggleCommand(string unitId)
        {
            if (!Allows(BattleScreenInput.ToggleCommand)) return false;
            var ally = LivingAlly(unitId);
            if (ally == null) return false;
            var next = ally.Command == UnitCommand.Attack ? UnitCommand.Defend : UnitCommand.Attack;
            return Execute(() => Context.SetCommand(ally, next));
        }

        public bool TrySetAttackTarget(string allyId, string enemyId)
        {
            if (!Allows(BattleScreenInput.SetAttackTarget)) return false;
            var ally = LivingAlly(allyId);
            var enemy = FindUnit(enemyId) as RuntimeEnemy;
            if (ally == null || enemy == null) return false;
            return Execute(() => Context.SetAttackTarget(ally, enemy));
        }

        public bool TryMove(string unitId, SlotPosition to)
        {
            if (!Allows(BattleScreenInput.Move)) return false;
            var ally = LivingAlly(unitId);
            if (ally == null) return false;
            return Commit(() => Context.TryMoveAlly(ally, to), null);
        }

        public bool TryEndTurn()
        {
            if (!Allows(BattleScreenInput.EndTurn)) return false;
            return Execute(() =>
            {
                // 공식 전투의 턴 종료는 공격을 만들지 않는다 (DC-BTL-03). 레거시 전투만 방어·일괄 공격을 먼저 실행한다.
                var outcome = Context.UsesOfficialCombat ? Context.EndPlayerTurnOnly() : Context.EndPlayerTurn();
                if (outcome == BattleOutcome.None && Context.Outcome == BattleOutcome.None) BeginPlayerTurn();
                else Settle();
                return true;
            });
        }

        public bool TryDiscard(int instanceId) => TryDiscard(instanceId, Context.ActiveChoice?.Id);

        public bool TryDiscard(int instanceId, BattleChoiceId? requestId)
        {
            if (!Nullable.Equals(requestId, Context.ActiveChoice?.Id) || !Allows(BattleScreenInput.ChooseDiscard)) return false;
            var card = FindHand(instanceId);
            if (card == null) return false;
            return Execute(() =>
            {
                bool ok = Context.ResolveDiscard(card);
                if (ok) Settle();
                return ok;
            });
        }

        public bool TryReplace(string unitId) => TryReplace(unitId, Context.ActiveChoice?.Id);

        public bool TryReplace(string unitId, BattleChoiceId? requestId)
        {
            if (!Nullable.Equals(requestId, Context.ActiveChoice?.Id) || !Allows(BattleScreenInput.ChooseReplace)) return false;
            var ally = FindUnit(unitId);
            if (ally == null) return false;
            return Commit(() => Context.Field.ResolveReplace(ally, Context), null);
        }

        /// <summary>팁을 누른다 (`37` §3). 4 다음은 5, 5 다음은 안내 끝.</summary>
        public bool DismissTip()
        {
            if (IsClosed) return false;
            if (_guide == Guide.TipIntent)
            {
                _guide = Guide.TipCommand;
                _tipSeconds = 0;
                return true;
            }
            if (_guide == Guide.TipCommand)
            {
                _guide = Guide.TipsDone;
                _tipSeconds = 0;
                return true;
            }
            return false;
        }

        /// <summary>팁이 떠 있는 동안만 쌓인다. <see cref="BattleScreenRules.TipDismissSeconds"/>초면 닫힌다.</summary>
        public void AdvanceTipClock(float seconds)
        {
            if (_guide != Guide.TipIntent && _guide != Guide.TipCommand) return;
            if (seconds <= 0 || IsClosed) return;
            _tipSeconds += seconds;
            if (_tipSeconds >= BattleScreenRules.TipDismissSeconds) DismissTip();
        }

        void BeginPlayerTurn()
        {
            if (Context.Outcome != BattleOutcome.None)
            {
                Settle();
                return;
            }
            Context.StartPlayerTurn();
            Settle();
            if (Context.Outcome != BattleOutcome.None) return;
            if (_guide == Guide.Open && Context.Turn == 2)
            {
                _guide = Guide.TipIntent;
                _tipSeconds = 0;
            }
        }

        bool Commit(Func<bool> act, Action after)
        {
            return Execute(() =>
            {
                if (!act()) return false;
                Context.Queue.Process();
                SyncEmergencyOutcome();
                // FIX-006-02: 비상 중단이 확정되면 튜토리얼·정상 후속 콜백을 실행하지 않는다.
                // act() 자체는 성공했으므로 true를 유지하되, after로 정상 진행을 이어가지 않는다.
                if (Context.Outcome != BattleOutcome.EmergencyStopped) after?.Invoke();
                Settle();
                return true;
            });
        }

        /// <summary>명령 하나를 잠그고 실행한다. 후속 처리와 정산까지 끝나야 잠금을 풀고, 예외가 나면 풀지 않는다 (IMP-050B).</summary>
        bool Execute(Func<bool> command)
        {
            _busy = true;
            try
            {
                return command();
            }
            catch
            {
                _faulted = true;
                throw;
            }
            finally
            {
                _busy = false;
            }
        }

        void AfterSummon()
        {
            if (IsOfficialTutorial)
            {
                if (_guide == Guide.Shard && OnField(OfficialNecStarterId)) _guide = Guide.Open;
                return;
            }
            if (_guide == Guide.Shard && OnField(ShardId)) _guide = Guide.Legion;
            if (_guide == Guide.Legion && OnField(BoneId) && OnField(GhoulId)) _guide = Guide.Open;
        }

        public void Settle()
        {
            SyncEmergencyOutcome();
            if (_finished || Context.Outcome == BattleOutcome.None) return;
            if (!_settledByRunSession) RunBattle.Finish(_run, Context);
            _finished = true;
        }

        bool TutorialCard(string cardId)
        {
            if (IsOfficialTutorial)
                return _guide == Guide.Shard ? cardId == OfficialNecStarterId : !TutorialBlocking;
            if (_guide == Guide.Shard) return cardId == ShardId;
            if (_guide == Guide.Legion) return (cardId == BoneId || cardId == GhoulId) && !OnField(cardId);
            return !TutorialBlocking;
        }

        bool TutorialPlay(string cardId, string targetUnitId) => !TutorialBlocking;

        bool OnField(string dataId)
        {
            return Context.Allies.Any(a => !a.IsDead && a.DataId == dataId);
        }

        RuntimeCard FindHand(int instanceId)
        {
            return Context.Player.Deck.Hand.FirstOrDefault(c => c.InstanceId == instanceId);
        }

        RuntimeUnit FindUnit(string unitId)
        {
            if (string.IsNullOrEmpty(unitId)) return null;
            RuntimeUnit ally = Context.Allies.FirstOrDefault(a => a.UnitId == unitId);
            if (ally != null) return ally;
            RuntimeUnit corpse = Context.Graveyard.FirstOrDefault(a => a.UnitId == unitId);
            if (corpse != null) return corpse;
            return Context.Enemies.FirstOrDefault(e => e.UnitId == unitId);
        }

        RuntimeMonster LivingAlly(string unitId)
        {
            if (unitId == null)
            {
                return Context.Allies.FirstOrDefault(a => !a.IsDead && !a.IsSoulbound);
            }
            var ally = FindUnit(unitId) as RuntimeMonster;
            if (ally == null || ally.IsDead) return null;
            return ally;
        }

        PileCardView DiscardViewOf(RuntimeCard card)
        {
            bool topUsed = Context.IsTopCard(card) && card.TopDirectUsedInBattle;
            bool revivable = topUsed
                && Context.CanReviveCard(card)
                && ClassAbilityRules.Allows(Context.Player?.ClassId, ClassAbility.Revive);
            return new PileCardView
            {
                InstanceId = card.InstanceId,
                CardId = card.CardId,
                TopDirectUsed = topUsed,
                Revivable = revivable,
                TopStatusTextKey = !topUsed ? null : revivable ? CardInputFlow.TopUsedRevivableKey : CardInputFlow.TopUsedNonRevivableKey
            };
        }

        HandCardView ViewOf(RuntimeCard card)
        {
            var def = Context.Cards?.Get(card.CardId);
            var handler = def != null ? CardEffects.For(def) : CardEffects.For(card.CardId);
            var target = handler == null ? CardTarget.None : handler.Target;
            bool monster = def != null && def.Type == CardType.Monster;
            bool topAlreadyUsed = Context.IsTopCard(card) && card.TopDirectUsedInBattle;
            int cost = CardPlayer.ResolveCost(Context, card);
            bool playable = false;
            if (Context.Outcome == BattleOutcome.None && def != null && !topAlreadyUsed && (def.Type != CardType.Curse || handler != null)
                && Context.Player.CurrentCrystal >= cost)
            {
                if (monster)
                    playable = Allows(BattleScreenInput.Summon) && TutorialCard(card.CardId) && Context.Field.AutoAllySlot().HasValue;
                else if (Allows(BattleScreenInput.PlaySkillOrAction) && TutorialPlay(card.CardId, null))
                    playable = TargetAvailable(target) && (handler == null || handler.Pick == CardPick.None || Candidates(card).Any());
            }
            string reason = null;
            string reasonKey = null;
            var input = CardInputType.None;
            if (Context.UsesOfficialCombat)
            {
                var flow = new CardInputFlow(Context, card);
                input = flow.Type;
                bool open = Context.Outcome == BattleOutcome.None && TutorialCard(card.CardId)
                    && Allows(monster ? BattleScreenInput.Summon : BattleScreenInput.PlaySkillOrAction);
                if (open)
                {
                    reason = flow.BlockedReason();
                    if (topAlreadyUsed) reasonKey = CardInputFlow.TopAlreadyUsedKey;
                }
                playable = open && reason == null;
            }
            else if (topAlreadyUsed)
            {
                reason = "이번 전투에서 이미 직접 사용한 카드입니다";
                reasonKey = CardInputFlow.TopAlreadyUsedKey;
            }
            return new HandCardView
            {
                Input = input,
                Heals = Context.UsesOfficialCombat && handler?.HealAmount > 0,
                BlockedReason = reason,
                BlockedReasonKey = reasonKey,
                Selectable = Context.Outcome == BattleOutcome.None && Context.State == BattleState.WaitingDiscard,
                Pick = handler == null ? CardPick.None : handler.Pick,
                InstanceId = card.InstanceId,
                CardId = card.CardId,
                Type = def == null ? CardType.Skill : def.Type,
                Cost = cost,
                BaseCost = card.Cost,
                TopDirectUsed = topAlreadyUsed,
                Upgraded = card.Upgraded,
                Playable = playable,
                NeedsTarget = target == CardTarget.SelectedEnemy || target == CardTarget.SelectedAlly || target == CardTarget.AdjacentAlly || target == CardTarget.GraveyardAlly
            };
        }

        bool TargetAvailable(CardTarget target)
        {
            switch (target)
            {
                case CardTarget.None:
                case CardTarget.OptionalAlly:
                    return true;
                case CardTarget.SelectedEnemy:
                    return Context.Enemies.Any(e => e.IsTargetable);
                case CardTarget.SelectedAlly:
                    return Context.Allies.Any(a => a.IsTargetable);
                case CardTarget.AdjacentAlly:
                    return Context.Field.AutoAllySlot().HasValue && Context.Allies.Any(a => a.IsTargetable);
                case CardTarget.GraveyardAlly:
                    return Context.Graveyard.OfType<RuntimeMonster>().Any(Context.CanReviveAlly);
                default:
                    return false;
            }
        }

        SlotView ViewSlot(TeamType team, SlotPosition pos)
        {
            var unit = Context.Field.At(team, pos);
            bool extra = team == TeamType.Enemy && (pos == SlotPosition.Extra1 || pos == SlotPosition.Extra2);
            var view = new SlotView
            {
                Position = pos,
                Hidden = extra && unit == null,
                Occupied = unit != null && !unit.IsDead
            };
            return unit == null ? view : ViewUnit(unit, view);
        }

        SlotView ViewUnit(RuntimeUnit unit, SlotView view)
        {
            view.UnitId = unit.UnitId;
            view.DataId = unit.DataId;
            view.Hp = unit.CurrentHP;
            view.MaxHp = unit.MaxHP.FinalValue;
            view.Def = unit.EffectiveDefense;
            view.Shield = unit.Shield;
            view.Statuses = StatusesOf(unit);
            if (unit is RuntimeMonster monster)
            {
                view.Atk = Context.EffectiveAttack(monster);
                view.Command = monster.Command;
                view.CommandLabel = BattleScreenRules.CommandLabel(monster.Command);
                view.AttackTargetId = monster.AttackTarget == null ? null : monster.AttackTarget.UnitId;
                view.AttacksLeft = monster.RemainingAttacks;
                view.FusionResult = monster.IsFusionResult;
                view.Element = monster.ElementEnhancement;
                var evolution = Context.Evolution;
                if (evolution != null && !monster.IsToken && evolution.CanEvolve(monster.DataId) && EvolutionRules.HasAuthority(Context, monster.DataId))
                    view.Evolution = new EvolutionView
                    {
                        Progress = monster.EvolutionProgress, Required = evolution.RequiredRounds(monster.DataId), Next = evolution.NextForms(monster.DataId),
                        NeedsSeed = evolution.RequiresActivation(monster.DataId) && !monster.EvolutionActivated
                    };
                view.Readiness = !monster.Statuses.CanDirectAttack ? AttackReadiness.Blocked
                    : !monster.CanBasicAttack(Context.Turn) ? AttackReadiness.Waiting
                    : monster.RemainingAttacks > 0 ? AttackReadiness.Ready : AttackReadiness.Done;
            }
            else if (unit is RuntimeEnemy enemy)
            {
                view.Atk = enemy.Attack.FinalValue;
                view.ExecuteAuraTurns = enemy.ExecuteAuraTurns;
                view.Intent = Context.IntentOf(enemy);
                view.IntentLabel = BattleScreenRules.IntentLabel(view.Intent);
                view.IntentInfo = IntentView.Of(Context, enemy);
            }
            return view;
        }

        void FillHighlight(BattleScreenSnapshot snap)
        {
            switch (_guide)
            {
                case Guide.Shard:
                    snap.HighlightCardId = IsOfficialTutorial ? OfficialNecStarterId : ShardId;
                    snap.HighlightAllySlot = SlotPosition.Front;
                    break;
                case Guide.Legion:
                    snap.HighlightCardId = BoneId;
                    snap.HighlightCardId2 = GhoulId;
                    break;
                case Guide.TipIntent:
                    snap.HighlightIntents = true;
                    break;
                case Guide.TipCommand:
                    snap.HighlightCommands = true;
                    break;
            }
        }

        SlotPosition? SlotOf(string dataId)
        {
            var unit = Context.Allies.FirstOrDefault(a => !a.IsDead && a.DataId == dataId);
            return unit == null ? (SlotPosition?)null : Context.Field.PositionOf(unit);
        }

        StatusView[] StatusesOf(RuntimeUnit unit)
        {
            var list = new List<StatusView>();
            foreach (StatusType type in Enum.GetValues(typeof(StatusType)))
            {
                if (type == StatusType.Shield) continue;
                if (type == StatusType.Taunt && Context.UsesOfficialCombat)
                {
                    // 아군 도발은 상태가 아니라 카드 정의에 있다. 적과 같은 표시를 쓴다 (RD-20 §6.2).
                    if (unit.Statuses.Has(type) || unit is RuntimeMonster monster && MonsterEffects.HasTaunt(Context, monster))
                        list.Add(new StatusView { TextKey = StatusView.TauntTextKey, Name = type.ToString() });
                    continue;
                }
                int amount = unit.Statuses.Stacks(type);
                if (amount > 0) list.Add(new StatusView { OfficialId = StatusView.OfficialIdOf(type), Name = type.ToString(), Amount = amount });
            }
            return list.ToArray();
        }

        /// <summary>더미 목록은 카드 ID 순이다. 뽑을 순서는 보여 주지 않는다 (`37` §2.1 장수·목록).</summary>
        static string[] Ids(IReadOnlyList<RuntimeCard> cards)
        {
            return cards.Select(c => c.CardId).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        }
    }
}
