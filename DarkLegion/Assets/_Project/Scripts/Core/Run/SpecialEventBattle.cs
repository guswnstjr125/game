using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>특수 이벤트 전투 진입 결과 (IMP-076).</summary>
    public enum SpecialEventBattleStatus
    {
        Started = 0,
        InvalidRequest = 1,
        RunNotInProgress = 2,
        RunIdMismatch = 3,
        NodeIdMismatch = 4,
        FloorMismatch = 5,
        NotEventNode = 6,
        EventNotEntered = 7,
        EventMismatch = 8,
        NoPendingBattle = 9,
        EncounterMismatch = 10,
        ExecutionIdMismatch = 11,
        EncounterUnavailable = 12,
        CheckpointFailed = 13,
        CheckpointMismatch = 14,
        InitializationFailed = 15,
        /// <summary>현재 실행이 정상 승패로 끝났다. 정산·보상 처리 전에는 새 실행으로 덮지 않는다.</summary>
        AttemptAlreadyEnded = 16,
        /// <summary>현재 실행이 판정·큐 처리 중이라 닫을 수 없다.</summary>
        AttemptInProgress = 17
    }

    /// <summary>특수 이벤트 전투 진입 요청. 값은 <see cref="OfficialEventFlow"/>의 이벤트 결과에서 그대로 가져온다.</summary>
    public sealed class SpecialEventBattleRequest
    {
        public string RunId;
        public string NodeId;
        public int Floor;
        public string EventId;
        public string EncounterId;
        public string BattleExecutionId;
    }

    /// <summary>
    /// 특수 전투 진입 체크포인트의 Core 계약 (`RD-12` §8, `RD-19` §2·§5). 선택 확정 뒤의 런 상태, 고정 인카운터·시드·승리 후보를 담는다.
    /// 디스크 저장 형식과 복원은 IMP-045A/047/049A 책임이다.
    /// </summary>
    public sealed class SpecialEventBattleCheckpoint
    {
        public string RunId { get; }
        public string NodeId { get; }
        public int Floor { get; }
        public int StageIndex { get; }
        public string EventId { get; }
        public string EncounterId { get; }
        /// <summary>같은 이벤트 노드 아래의 특수 전투 ID. 재진입해도 같다.</summary>
        public string BattleExecutionId { get; }
        /// <summary>이미 확정·소비된 이벤트 선택 키. 재진입에서 다시 적용하지 않는다.</summary>
        public string SelectionKey { get; }
        public int EncounterSourceFloor { get; }
        public int EncounterSourcePosition { get; }
        public string EncounterVariant { get; }
        public bool IncludesSecondWave { get; }
        public int BattleSeed { get; }
        public IReadOnlyList<string> VictoryCards { get; }
        public int CurrentHp { get; }
        public int MaxHp { get; }
        public int Gold { get; }
        public int FusionCharge { get; }
        public string DeckSignature { get; }
        public string RelicSignature { get; }

        internal SpecialEventBattleCheckpoint(RunState run, string eventId, string encounterId, string battleExecutionId,
            Encounter encounter, bool includesSecondWave, int battleSeed, IEnumerable<string> victoryCards)
            : this(run, eventId, encounterId, battleExecutionId, encounter.Floor, encounter.Node, encounter.Variant, includesSecondWave, battleSeed, victoryCards)
        {
        }

        /// <summary>공식 편성 체크포인트: 편성은 공식 ID(`ENC.F{층}.N3`) 하나로 정해지고 변형·Wave 추첨이 없다 (IMP-047 FIX-01).</summary>
        internal SpecialEventBattleCheckpoint(RunState run, string eventId, string encounterId, string battleExecutionId,
            int sourceFloor, int sourcePosition, string variant, bool includesSecondWave, int battleSeed, IEnumerable<string> victoryCards)
        {
            RunId = run.RunId;
            NodeId = run.CurrentNodeId;
            Floor = run.Floor;
            StageIndex = run.StageIndex;
            EventId = eventId;
            EncounterId = encounterId;
            BattleExecutionId = battleExecutionId;
            SelectionKey = "Event:" + NodeId + ":" + eventId + ":Opt1";
            EncounterSourceFloor = sourceFloor;
            EncounterSourcePosition = sourcePosition;
            EncounterVariant = variant;
            IncludesSecondWave = includesSecondWave;
            BattleSeed = battleSeed;
            VictoryCards = new List<string>(victoryCards).AsReadOnly();
            CurrentHp = run.CurrentHp;
            MaxHp = run.MaxHp;
            Gold = run.Gold;
            FusionCharge = run.FusionCharge;
            DeckSignature = DeckOf(run);
            RelicSignature = RelicsOf(run);
        }

        internal bool Matches(RunState run) =>
            string.Equals(RunId, run.RunId, StringComparison.Ordinal)
            && string.Equals(NodeId, run.CurrentNodeId, StringComparison.Ordinal)
            && Floor == run.Floor
            && StageIndex == run.StageIndex
            && CurrentHp == run.CurrentHp
            && MaxHp == run.MaxHp
            && Gold == run.Gold
            && FusionCharge == run.FusionCharge
            && string.Equals(DeckSignature, DeckOf(run), StringComparison.Ordinal)
            && string.Equals(RelicSignature, RelicsOf(run), StringComparison.Ordinal);

        private static string DeckOf(RunState run) =>
            string.Join(",", run.Deck.Select(c => c.InstanceId + ":" + c.CardId));

        private static string RelicsOf(RunState run) => string.Join(",", run.Relics);
    }

    /// <summary>특수 이벤트 전투 진입 성공 결과.</summary>
    public sealed class SpecialEventBattleStart
    {
        public SpecialEventBattleCheckpoint Checkpoint { get; }
        public BattleContext Battle { get; }
        /// <summary>같은 이벤트 노드 아래의 특수 전투 ID (재진입해도 같다).</summary>
        public string BattleExecutionId { get; }
        /// <summary>이번 진입의 전투 세션 ID. 진입마다 새로 발급된다 (`RD-19` §2).</summary>
        public BattleSessionId AttemptSessionId { get; }
        /// <summary>1부터 시작하는 진입 순번.</summary>
        public int Attempt { get; }

        internal SpecialEventBattleStart(SpecialEventBattleCheckpoint checkpoint, BattleContext battle, string battleExecutionId, int attempt)
        {
            Checkpoint = checkpoint;
            Battle = battle;
            BattleExecutionId = battleExecutionId;
            AttemptSessionId = battle.SessionId;
            Attempt = attempt;
        }
    }

    /// <summary>
    /// IMP-076 이벤트 특수 전투 (`RD-12` §7.2·§8, `RD-21` §18, `RD-22` §9.1).
    /// 선택 확정 → 같은 이벤트 노드 아래 특수 전투 ID → 진입 체크포인트 → 새 전투 세션 → 판정별 처리 순서다.
    /// 별도 맵 노드를 만들지 않고 진행도를 바꾸지 않는다. 승리 보상은 <see cref="OfficialEventFlow.ApplySpecialBattleVictory(RunState, GameDataLoadResult, string, string, int?, bool, OfficialSpecialBattleResult, BattleContext)"/>와
    /// <see cref="BattleRewards"/>가 1회 처리한다.
    /// </summary>
    public static class SpecialEventBattle
    {
        public const string SoulPrisonEventId = "EVT_SOUL_PRISON";

        /// <summary>
        /// `ENC.F{층}.N3`은 그 층 경로 순서상 세 번째 일반 전투 편성이고, 고정 일반 전투 칸 1·2·7 중 P7이다 (`RD-18` §5).
        /// 공식 편성 데이터 연결 전까지 같은 층 P7 편성 행을 쓴다 (데이터 연결은 IMP-043B).
        /// </summary>
        public const int EncounterSourcePosition = 7;

        /// <summary>Core 단독 실행용 체크포인트 확보. 디스크 저장은 하지 않는다 (실제 저장은 IMP-045A/047).</summary>
        public static readonly Func<SpecialEventBattleCheckpoint, bool> CoreOnlyCheckpoint = _ => true;

        public static string EncounterIdFor(int floor) => "ENC.F" + floor + ".N3";

        /// <summary>공식 체크포인트의 편성 변형 표식. 공식 편성은 ID 하나로 정해진다.</summary>
        public const string OfficialEncounterVariant = "OFFICIAL";

        /// <summary>공식 카탈로그에 그 층의 특수 전투 공식 편성이 있는가 (`RD-18` §5).</summary>
        public static bool HasOfficialEncounter(OfficialProductCatalog official, int floor)
        {
            string id = EncounterIdFor(floor);
            return official?.Combat?.Encounters != null && official.Combat.Encounters.Any(e => string.Equals(e.Id, id, StringComparison.Ordinal));
        }

        public static bool TryGetCheckpoint(RunState run, string nodeId, out SpecialEventBattleCheckpoint checkpoint)
        {
            checkpoint = null;
            var session = OfficialEventFlow.FindSession(run, nodeId);
            if (session == null || session.SpecialCheckpoint == null) return false;
            checkpoint = session.SpecialCheckpoint;
            return true;
        }

        /// <summary>
        /// 강제 전투 대기 중인 영혼 감옥 이벤트 노드에서 공식 특수 전투를 연다.
        /// 첫 진입은 체크포인트를 만들고 <paramref name="secureCheckpoint"/>로 확보한 뒤에만 전투를 만든다. 확보 실패·예외는 진입 거부이고 상태를 바꾸지 않는다.
        /// 재진입(비상 중단·비정상 종료 뒤)은 같은 체크포인트·특수 전투 ID·후보·시드로 새 전투 세션을 연다. 이전 세션은 닫히고 결과로 인정되지 않는다.
        /// 전투 초기화가 실패하면 체크포인트와 강제 전투 대기를 그대로 두고 실행을 등록하지 않는다.
        /// </summary>
        public static SpecialEventBattleStatus TryStart(
            RunState run,
            GameDataLoadResult data,
            SpecialEventBattleRequest request,
            Func<SpecialEventBattleCheckpoint, bool> secureCheckpoint,
            out SpecialEventBattleStart start)
        {
            start = null;
            if (run == null || data == null || request == null) return SpecialEventBattleStatus.InvalidRequest;
            if (run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0) return SpecialEventBattleStatus.RunNotInProgress;
            if (string.IsNullOrWhiteSpace(request.RunId) || !string.Equals(request.RunId, run.RunId, StringComparison.Ordinal))
                return SpecialEventBattleStatus.RunIdMismatch;
            if (string.IsNullOrWhiteSpace(request.NodeId) || !string.Equals(request.NodeId, run.CurrentNodeId, StringComparison.Ordinal))
                return SpecialEventBattleStatus.NodeIdMismatch;
            if (request.Floor != run.Floor) return SpecialEventBattleStatus.FloorMismatch;
            if (!OfficialEventFlow.IsEventNode(run)) return SpecialEventBattleStatus.NotEventNode;

            string nodeId = run.CurrentNodeId;
            var session = OfficialEventFlow.FindSession(run, nodeId);
            if (session == null) return SpecialEventBattleStatus.EventNotEntered;
            if (!string.Equals(session.EventId, SoulPrisonEventId, StringComparison.Ordinal)
                || !string.Equals(request.EventId, session.EventId, StringComparison.Ordinal))
                return SpecialEventBattleStatus.EventMismatch;
            if (!session.BattlePending
                || session.BattleRewardsDone
                || !run.HasPendingForcedBattle(nodeId)
                || run.HasConfirmedNodeEffect(nodeId)
                || run.IsNodeCompleted(nodeId))
                return SpecialEventBattleStatus.NoPendingBattle;

            string encounterId = EncounterIdFor(run.Floor);
            if (!string.Equals(request.EncounterId, encounterId, StringComparison.Ordinal)
                || !string.Equals(session.EncounterId, encounterId, StringComparison.Ordinal))
                return SpecialEventBattleStatus.EncounterMismatch;
            if (string.IsNullOrWhiteSpace(request.BattleExecutionId)
                || string.IsNullOrWhiteSpace(session.BattleExecutionId)
                || !string.Equals(request.BattleExecutionId, session.BattleExecutionId, StringComparison.Ordinal))
                return SpecialEventBattleStatus.ExecutionIdMismatch;
            if (run.HasConfirmedBattleExecution(session.BattleExecutionId)) return SpecialEventBattleStatus.NoPendingBattle;

            var previous = session.ActiveSpecialBattle;
            if (previous != null
                && !previous.IsAbandoned
                && !previous.Queue.EmergencyStopped
                && (previous.Outcome == BattleOutcome.Victory || previous.Outcome == BattleOutcome.Defeat))
                return SpecialEventBattleStatus.AttemptAlreadyEnded;

            var checkpoint = session.SpecialCheckpoint;
            var official = run.OfficialCatalog;
            Encounter encounter = null;
            if (official != null)
            {
                // 공식 런: 공식 편성·카드·전투 초기화 경로만 쓴다. 레거시 편성으로 대체하지 않는다 (IMP-047 FIX-01, `RD-18` §5)
                if (!HasOfficialEncounter(official, run.Floor)) return SpecialEventBattleStatus.EncounterUnavailable;
                if (checkpoint == null)
                {
                    var candidate = new SpecialEventBattleCheckpoint(run, session.EventId, encounterId, session.BattleExecutionId,
                        run.Floor, EncounterSourcePosition, OfficialEncounterVariant, false, run.NodeSeed, session.VictoryCards);
                    if (!TrySecure(secureCheckpoint, candidate)) return SpecialEventBattleStatus.CheckpointFailed;
                    session.SpecialCheckpoint = checkpoint = candidate;
                }
                else if (!checkpoint.Matches(run) || !string.Equals(checkpoint.EncounterId, encounterId, StringComparison.Ordinal))
                    return SpecialEventBattleStatus.CheckpointMismatch;
            }
            else if (checkpoint == null)
            {
                var variants = data.Encounters.Variants(run.Floor, EncounterSourcePosition);
                if (variants.Count == 0) return SpecialEventBattleStatus.EncounterUnavailable;
                int seed = run.NodeSeed;
                var preview = new BattleRandom(seed);
                encounter = variants.Count > 1 && preview.Chance(0.5) ? variants[1] : variants[0];
                bool secondWave = encounter.Waves.Count > 1 && preview.Chance(0.5);
                var candidate = new SpecialEventBattleCheckpoint(run, session.EventId, encounterId, session.BattleExecutionId,
                    encounter, secondWave, seed, session.VictoryCards);
                if (!TrySecure(secureCheckpoint, candidate)) return SpecialEventBattleStatus.CheckpointFailed;
                session.SpecialCheckpoint = checkpoint = candidate;
            }
            else
            {
                if (!checkpoint.Matches(run)) return SpecialEventBattleStatus.CheckpointMismatch;
                encounter = data.Encounters.Variants(checkpoint.EncounterSourceFloor, checkpoint.EncounterSourcePosition)
                    .FirstOrDefault(e => string.Equals(e.Variant, checkpoint.EncounterVariant, StringComparison.Ordinal));
                if (encounter == null) return SpecialEventBattleStatus.InitializationFailed;
            }

            BattleContext battle;
            try
            {
                battle = official != null
                    ? RunBattle.StartOfficialSpecialEvent(run, official, checkpoint.BattleSeed)
                    : RunBattle.StartSpecialEvent(run, data, encounter, checkpoint.IncludesSecondWave, checkpoint.BattleSeed);
            }
            catch (Exception)
            {
                return SpecialEventBattleStatus.InitializationFailed;
            }

            if (previous != null && !previous.IsSessionClosed)
            {
                try
                {
                    previous.CloseSession();
                }
                catch (InvalidOperationException)
                {
                    battle.CloseSession();
                    return SpecialEventBattleStatus.AttemptInProgress;
                }
            }

            session.SpecialAttempts++;
            session.ActiveSpecialBattle = battle;
            session.SpecialAttemptSessionKeys.Add(battle.SessionId.ToString());
            session.BattleAborted = false;
            start = new SpecialEventBattleStart(checkpoint, battle, session.BattleExecutionId, session.SpecialAttempts);
            return SpecialEventBattleStatus.Started;
        }

        private static bool TrySecure(Func<SpecialEventBattleCheckpoint, bool> secureCheckpoint, SpecialEventBattleCheckpoint candidate)
        {
            if (secureCheckpoint == null) return false;
            try
            {
                return secureCheckpoint(candidate);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
