using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>전투 중 상태를 읽은 위치. 라운드와 그 라운드에서 이미 내린 명령 수다.</summary>
    public readonly struct OfficialBattleObservationPoint
    {
        public int Round { get; }
        public int ActionsTaken { get; }

        public OfficialBattleObservationPoint(int round, int actionsTaken)
        {
            Round = round;
            ActionsTaken = actionsTaken;
        }

        public override string ToString() => "R" + Round + "A" + ActionsTaken;
    }

    public enum OfficialStateRepeatKind
    {
        /// <summary>판과 난수까지 같다. 같은 선택이면 같은 미래가 이어지므로 확정된 반복이다.</summary>
        ExactState = 0,
        /// <summary>판은 같지만 난수가 다르다. 정체 후보로만 기록하며 반복으로 세지 않는다.</summary>
        BoardOnly = 1
    }

    /// <summary>같은 상태가 다시 관측된 기록 1건.</summary>
    public sealed class OfficialStateRepeatRecord
    {
        public OfficialStateRepeatKind Kind { get; }
        public OfficialBattleObservationPoint First { get; }
        public OfficialBattleObservationPoint Again { get; }
        public string StateHash { get; }

        internal OfficialStateRepeatRecord(OfficialStateRepeatKind kind, OfficialBattleObservationPoint first, OfficialBattleObservationPoint again, string stateHash)
        {
            Kind = kind;
            First = first;
            Again = again;
            StateHash = stateHash;
        }
    }

    /// <summary>
    /// 전투 1건의 길이·반복 관측 결과 (FV-05·W16 감지, 판정은 IMP-064 #256).
    /// 장기 전투와 반복 상태는 서로 다른 사실이라 따로 둔다. 어느 쪽도 승패나 종료를 바꾸지 않는다.
    /// </summary>
    public sealed class OfficialBattleProgressRecord
    {
        public int BattleIndex { get; }
        public string NodeId { get; }
        public string EncounterId { get; }
        public int Rounds { get; }
        public OfficialSimOutcome Outcome { get; }
        public bool IsLongBattle => Rounds >= OfficialBattleProgressMonitor.LongBattleRounds;
        public int ObservationCount { get; }
        public int ExactRepeatCount { get; }
        public int BoardOnlyRepeatCount { get; }
        /// <summary>먼저 나온 <see cref="OfficialBattleProgressMonitor.MaxRepeatRecords"/>건. 전체 횟수는 위의 두 값이다.</summary>
        public IReadOnlyList<OfficialStateRepeatRecord> Repeats { get; }
        /// <summary>상태를 읽지 못한 이유. 비어 있지 않으면 "반복 없음"이라고 말할 수 없다.</summary>
        public string ObservationFailure { get; }
        /// <summary>이 전투에서 정책이 보호 조건을 지켰는지.</summary>
        public OfficialPolicyConduct Conduct { get; }
        public bool IsFullyObserved => ObservationFailure.Length == 0 && ObservationCount > 0;

        internal OfficialBattleProgressRecord(int battleIndex, string nodeId, string encounterId, int rounds, OfficialSimOutcome outcome, int observationCount,
            int exactRepeatCount, int boardOnlyRepeatCount, IEnumerable<OfficialStateRepeatRecord> repeats, string observationFailure, OfficialPolicyConduct conduct = null)
        {
            BattleIndex = battleIndex;
            NodeId = nodeId ?? string.Empty;
            EncounterId = encounterId ?? string.Empty;
            Rounds = rounds;
            Outcome = outcome;
            ObservationCount = observationCount;
            ExactRepeatCount = exactRepeatCount;
            BoardOnlyRepeatCount = boardOnlyRepeatCount;
            Repeats = OfficialSimFreeze.List(repeats);
            ObservationFailure = observationFailure ?? string.Empty;
            Conduct = conduct ?? new OfficialPolicyConduct();
        }
    }

    /// <summary>
    /// 전투를 바꾸지 않고 상태 반복을 지켜본다 (IMP-062 W16).
    /// 라운드의 첫 선택 시점마다 읽고, 한 라운드 안에서 명령이 <see cref="DenseActionsThreshold"/>개를 넘으면 그 뒤로는 명령마다 읽는다.
    /// 규칙과 정책이 결정적이므로 라운드를 넘는 순환은 라운드 첫 시점에서, 라운드 안의 순환은 촘촘한 관측에서 드러난다.
    /// </summary>
    public sealed class OfficialBattleProgressMonitor
    {
        /// <summary>장기 전투 경고 기준 (REVISION-DESIGN-01 §6.4.4: 라운드 20 이상의 비율). 패배 조건이 아니다.</summary>
        public const int LongBattleRounds = 20;
        /// <summary>한 라운드에서 이만큼 명령을 내린 뒤부터 명령마다 관측한다.</summary>
        public const int DenseActionsThreshold = 40;
        public const int MaxRepeatRecords = 16;

        private readonly List<OfficialBattleProgressRecord> _battles = new List<OfficialBattleProgressRecord>();
        private readonly Func<BattleContext, OfficialBattleSignatureValue> _signature;
        private Dictionary<string, OfficialBattleObservationPoint> _exact;
        private Dictionary<string, OfficialBattleObservationPoint> _board;
        private List<OfficialStateRepeatRecord> _repeats;
        private int _observations;
        private int _exactRepeats;
        private int _boardRepeats;
        private string _failure;
        private OfficialPolicyConduct _conduct = new OfficialPolicyConduct();

        public OfficialBattleProgressMonitor() : this(OfficialBattleStateSignature.Capture) { }

        internal OfficialBattleProgressMonitor(Func<BattleContext, OfficialBattleSignatureValue> signature) =>
            _signature = signature ?? throw new ArgumentNullException(nameof(signature));

        public IReadOnlyList<OfficialBattleProgressRecord> Battles => _battles;

        internal void BeginBattle()
        {
            _exact = new Dictionary<string, OfficialBattleObservationPoint>(StringComparer.Ordinal);
            _board = new Dictionary<string, OfficialBattleObservationPoint>(StringComparer.Ordinal);
            _repeats = new List<OfficialStateRepeatRecord>();
            _observations = _exactRepeats = _boardRepeats = 0;
            _failure = null;
            _conduct = new OfficialPolicyConduct();
        }

        /// <summary>정책이 고른 직후, 실행하기 전에 부른다.</summary>
        internal void AfterDecision(string policyId, OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal, OfficialSimCommand chosen) =>
            _conduct.Observe(policyId, state, legal, chosen, OfficialPublicCatalogKnowledge.Default);

        /// <summary>정책이 고르기 직전에 부른다.</summary>
        internal void BeforeDecision(BattleContext battle, int actionsTaken)
        {
            if (actionsTaken != 0 && actionsTaken < DenseActionsThreshold) return;
            if (_failure != null) return;
            OfficialBattleSignatureValue value;
            try { value = _signature(battle); }
            catch (Exception ex)
            {
                // 관측 실패는 전투를 멈추지 않지만 "반복 없음"으로 숨기지도 않는다.
                _failure = ex.GetType().Name + ": " + ex.Message;
                return;
            }
            _observations++;
            var here = new OfficialBattleObservationPoint(battle.Turn, actionsTaken);
            if (_exact.TryGetValue(value.ExactHash, out var firstExact))
            {
                _exactRepeats++;
                Add(OfficialStateRepeatKind.ExactState, firstExact, here, value.ExactHash);
                return;
            }
            _exact.Add(value.ExactHash, here);
            if (_board.TryGetValue(value.BoardHash, out var firstBoard))
            {
                _boardRepeats++;
                Add(OfficialStateRepeatKind.BoardOnly, firstBoard, here, value.BoardHash);
                return;
            }
            _board.Add(value.BoardHash, here);
        }

        private void Add(OfficialStateRepeatKind kind, OfficialBattleObservationPoint first, OfficialBattleObservationPoint again, string hash)
        {
            if (_repeats.Count < MaxRepeatRecords) _repeats.Add(new OfficialStateRepeatRecord(kind, first, again, hash));
        }

        internal void EndBattle(int battleIndex, string nodeId, string encounterId, int rounds, OfficialSimOutcome outcome) =>
            _battles.Add(new OfficialBattleProgressRecord(battleIndex, nodeId, encounterId, rounds, outcome, _observations, _exactRepeats, _boardRepeats, _repeats, _failure, _conduct));
    }
}
