using System;
using System.Collections.Generic;
using System.Globalization;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 시뮬레이터가 실제로 평가하는 기술적 안전 한도 종류 (IMP-061A EXEC-06 PM-F05-01).
    /// 어느 것도 공식 게임 규칙의 상한이 아니며, 도달하면 <see cref="OfficialSimOutcome.Unfinished"/>로만 끝난다.
    /// </summary>
    public enum OfficialSafetyCapKind
    {
        None = 0,
        /// <summary>전투 턴 한도. <c>현재 턴 &gt; 한도</c>이면 도달.</summary>
        BattleTurn = 1,
        /// <summary>한 턴의 명령 수 한도. <c>이번 턴에 실행한 명령 수 &gt;= 한도</c>이면 도달.</summary>
        ActionsPerTurn = 2,
        /// <summary>런 단계 명령 수 한도. <c>다음 런 명령의 순번 &gt; 한도</c>이면 도달.</summary>
        RunCommands = 3,
        /// <summary>전체 자동 공격 1회의 단계 수 한도. <c>실행한 단계 수 &gt;= 한도</c>이고 다음 공격이 남아 있으면 도달.</summary>
        AutoAttackSteps = 4
    }

    /// <summary>
    /// 실행을 시작할 때 요청에서 한 번 복사한 실제 적용 설정 (EXEC-06 PM-F05-01).
    /// 실행 루프는 요청 객체가 아니라 이 불변 기록만 읽으므로, 요청을 나중에 바꿔도 기록과 실행이 어긋나지 않는다.
    /// 요청값과 적용값이 다를 수 있는 항목은 정책 시드뿐이며 둘을 따로 보존한다.
    /// </summary>
    public sealed class OfficialAppliedExecutionSettings
    {
        public bool IsStandaloneBattle { get; }
        public string ClassId { get; }
        public long Seed { get; }
        public OfficialSimScope Scope { get; }
        public int MaxFloor { get; }
        /// <summary>단독 전투가 요청한 인카운터. 런 실행이면 null.</summary>
        public string EncounterId { get; }
        /// <summary>단독 전투가 요청한 전투 시드. 런 실행이면 null.</summary>
        public int? BattleSeed { get; }
        public string PolicyId { get; }
        public string PolicyVersion { get; }
        /// <summary>요청이 직접 지정한 정책 시드. null이면 <see cref="AppliedPolicySeed"/>는 공식 파생값이다.</summary>
        public long? RequestedPolicySeed { get; }
        public long AppliedPolicySeed { get; }
        public string ContentFingerprint { get; }
        public int BattleTurnLimit { get; }
        public int ActionsPerTurnLimit { get; }
        /// <summary>런 단계 명령 수 한도. 단독 전투에는 이 한도가 없으므로 null.</summary>
        public int? RunCommandLimit { get; }
        public int AutoAttackStepLimit { get; }
        public bool RecordCommandTrace { get; }
        public bool RecordBoundaryStates { get; }

        public OfficialAppliedExecutionSettings(
            bool isStandaloneBattle,
            string classId,
            long seed,
            OfficialSimScope scope,
            int maxFloor,
            string encounterId,
            int? battleSeed,
            string policyId,
            string policyVersion,
            long? requestedPolicySeed,
            long appliedPolicySeed,
            string contentFingerprint,
            int battleTurnLimit,
            int actionsPerTurnLimit,
            int? runCommandLimit,
            int autoAttackStepLimit,
            bool recordCommandTrace,
            bool recordBoundaryStates)
        {
            IsStandaloneBattle = isStandaloneBattle;
            ClassId = classId;
            Seed = seed;
            Scope = scope;
            MaxFloor = maxFloor;
            EncounterId = encounterId;
            BattleSeed = battleSeed;
            PolicyId = policyId;
            PolicyVersion = policyVersion;
            RequestedPolicySeed = requestedPolicySeed;
            AppliedPolicySeed = appliedPolicySeed;
            ContentFingerprint = contentFingerprint;
            BattleTurnLimit = battleTurnLimit;
            ActionsPerTurnLimit = actionsPerTurnLimit;
            RunCommandLimit = runCommandLimit;
            AutoAttackStepLimit = autoAttackStepLimit;
            RecordCommandTrace = recordCommandTrace;
            RecordBoundaryStates = recordBoundaryStates;
        }

        internal static OfficialAppliedExecutionSettings ForRun(
            OfficialSimRequest request,
            IOfficialSimulationPolicy policy,
            string contentFingerprint,
            int autoAttackStepLimit)
        {
            string policyId = policy.PolicyId;
            return new OfficialAppliedExecutionSettings(
                isStandaloneBattle: false,
                classId: request.ClassId,
                seed: request.Seed,
                scope: request.Scope,
                maxFloor: request.MaxFloor,
                encounterId: null,
                battleSeed: null,
                policyId: policyId,
                policyVersion: policy.PolicyVersion,
                requestedPolicySeed: request.PolicySeed,
                appliedPolicySeed: request.PolicySeed ?? OfficialCoreSimulator.DerivePolicySeed(request.Seed, request.ClassId, policyId),
                contentFingerprint: contentFingerprint,
                battleTurnLimit: request.MaxBattleTurnsSafetyLimit,
                actionsPerTurnLimit: request.MaxActionsPerTurnSafetyLimit,
                runCommandLimit: request.MaxRunCommandsSafetyLimit,
                autoAttackStepLimit: autoAttackStepLimit,
                recordCommandTrace: request.RecordCommandTrace,
                recordBoundaryStates: request.RecordBoundaryStates);
        }

        internal static OfficialAppliedExecutionSettings ForBattle(
            OfficialBattleSimRequest request,
            IOfficialSimulationPolicy policy,
            string contentFingerprint,
            int autoAttackStepLimit)
        {
            string policyId = policy.PolicyId;
            return new OfficialAppliedExecutionSettings(
                isStandaloneBattle: true,
                classId: request.ClassId,
                seed: request.RunSeed,
                scope: OfficialSimScope.SingleBattle,
                maxFloor: 1,
                encounterId: request.EncounterId,
                battleSeed: request.BattleSeed,
                policyId: policyId,
                policyVersion: policy.PolicyVersion,
                requestedPolicySeed: request.PolicySeed,
                appliedPolicySeed: request.PolicySeed ?? OfficialCoreSimulator.DerivePolicySeed(request.RunSeed, request.ClassId, policyId),
                contentFingerprint: contentFingerprint,
                battleTurnLimit: request.MaxBattleTurnsSafetyLimit,
                actionsPerTurnLimit: request.MaxActionsPerTurnSafetyLimit,
                runCommandLimit: null,
                autoAttackStepLimit: autoAttackStepLimit,
                recordCommandTrace: request.RecordCommandTrace,
                recordBoundaryStates: request.RecordBoundaryStates);
        }

        /// <summary>해당 한도 종류에 실제 적용된 값. 그 한도가 없는 실행이면 null.</summary>
        public int? LimitFor(OfficialSafetyCapKind kind)
        {
            switch (kind)
            {
                case OfficialSafetyCapKind.BattleTurn: return BattleTurnLimit;
                case OfficialSafetyCapKind.ActionsPerTurn: return ActionsPerTurnLimit;
                case OfficialSafetyCapKind.RunCommands: return RunCommandLimit;
                case OfficialSafetyCapKind.AutoAttackSteps: return AutoAttackStepLimit;
                default: return null;
            }
        }
    }

    /// <summary>
    /// 전투 또는 런이 끝난다고 판정한 바로 그 지점에서 만든 종료 근거 (EXEC-06 PM-F05-01).
    /// 안전 한도 종료면 비교에 실제로 쓴 한도값과 카운터를 함께 보존한다. 결과 요약에서 복사하지 않는다.
    /// </summary>
    public sealed class OfficialTerminationEvidence
    {
        public OfficialSimOutcome Outcome { get; }
        public string Reason { get; }
        public OfficialSafetyCapKind CapKind { get; }
        /// <summary>종료 비교에 쓴 한도값. 안전 한도 종료가 아니면 null.</summary>
        public int? AppliedLimit { get; }
        /// <summary>종료 비교에 쓴 카운터 값. 안전 한도 종료가 아니면 null.</summary>
        public int? ObservedCounter { get; }
        /// <summary>판정 시점까지 실행된 명령 수(전역).</summary>
        public int CommandIndex { get; }
        /// <summary>종료를 판정한 전투의 인덱스. 런 단계에서 판정했으면 -1.</summary>
        public int OriginBattleIndex { get; }
        /// <summary>판정 시점의 전투 턴. 런 단계에서 판정했으면 null.</summary>
        public int? Turn { get; }

        public OfficialTerminationEvidence(
            OfficialSimOutcome outcome,
            string reason,
            OfficialSafetyCapKind capKind,
            int? appliedLimit,
            int? observedCounter,
            int commandIndex,
            int originBattleIndex,
            int? turn)
        {
            Outcome = outcome;
            Reason = reason;
            CapKind = capKind;
            AppliedLimit = appliedLimit;
            ObservedCounter = observedCounter;
            CommandIndex = commandIndex;
            OriginBattleIndex = originBattleIndex;
            Turn = turn;
        }

        /// <summary>안전 한도 종류와 값으로 정해지는 공식 종료 사유 문자열. 생성과 검증이 같은 규칙을 쓴다.</summary>
        internal static string CapReason(OfficialSafetyCapKind kind, int limit)
        {
            switch (kind)
            {
                case OfficialSafetyCapKind.BattleTurn: return "TurnSafetyCap:" + limit.ToString(CultureInfo.InvariantCulture);
                case OfficialSafetyCapKind.ActionsPerTurn: return "ActionSafetyCap:" + limit.ToString(CultureInfo.InvariantCulture);
                case OfficialSafetyCapKind.RunCommands: return "RunCommandSafetyCap";
                case OfficialSafetyCapKind.AutoAttackSteps: return "AutoAttackSafetyCap";
                default: return null;
            }
        }

        /// <summary>실행 루프의 비교 연산자와 같은 도달 판정.</summary>
        internal static bool IsCapReached(OfficialSafetyCapKind kind, int limit, int counter)
        {
            switch (kind)
            {
                case OfficialSafetyCapKind.BattleTurn:
                case OfficialSafetyCapKind.RunCommands:
                    return counter > limit;
                case OfficialSafetyCapKind.ActionsPerTurn:
                case OfficialSafetyCapKind.AutoAttackSteps:
                    return counter >= limit;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// 실제 실행한 공식 명령 1건의 실행 근거 (EXEC-06 PM-F05-02).
    /// 관측(<c>RecordCommandTrace</c>·<c>RecordBoundaryStates</c>) 설정과 무관하게 항상 기록한다.
    /// JU 구간은 명령 실행 전후의 Core <c>NextJuSequence</c>로, 정지 사유는 실행 직후 Core에 다시 물어 얻는다.
    /// </summary>
    public sealed class OfficialCommandExecutionRecord
    {
        /// <summary>결과 전체에서 1부터 시작하는 전역 명령 순번. 런 명령과 전투 명령이 함께 센다.</summary>
        public int CommandIndex { get; }
        /// <summary>권위 합법 명령 목록과 대조를 마치고 실제로 실행한 정식 명령.</summary>
        public OfficialSimCommand Command { get; }
        /// <summary>소속 전투 인덱스. 런 단계 명령이면 -1.</summary>
        public int BattleIndex { get; }
        /// <summary>소속 전투의 Core 세션 번호. 런 단계 명령이면 0.</summary>
        public int SessionSequence { get; }
        public string NodeId { get; }
        /// <summary>명령 실행 직전의 전투 턴. 런 단계 명령이면 0.</summary>
        public int Turn { get; }
        /// <summary>그 턴에서 몇 번째 명령인지(1부터). 런 단계 명령이면 0.</summary>
        public int ActionOrdinal { get; }
        /// <summary>이 명령이 만든 첫 Core JU 번호. JU가 없으면 0.</summary>
        public int FirstJuSequence { get; }
        /// <summary>이 명령이 만든 마지막 Core JU 번호. JU가 없으면 0.</summary>
        public int LastJuSequence { get; }
        /// <summary>이 명령이 실행기에서 성공시킨 자동 공격 단계 수.</summary>
        public int AutoAttackSteps { get; }
        /// <summary>실행 직후 Core가 답한 자동 공격 정지 사유(공격이 더 가능하면 None). 런 단계 명령이면 null.</summary>
        public AutoAttackStop? AutoAttackBlockAfter { get; }
        /// <summary>실행기가 돌려준 결과. 실행 도중 예외로 끝나 결과를 받지 못했으면 null.</summary>
        public OfficialSimOutcome? ExecutionOutcome { get; }
        /// <summary>이 런 명령이 연 전투의 인덱스. 전투를 열지 않았으면 -1.</summary>
        public int OpenedBattleIndex { get; }
        /// <summary>이 런 명령이 연 전투의 공식 인카운터. 전투를 열지 않았으면 null.</summary>
        public string OpenedEncounterId { get; }
        /// <summary>이 런 명령이 끝난 직후 런에 등록된 마지막 카드 번호. 앞 명령의 값보다 크면 그 사이 번호가 이 명령이 만든 카드다. 전투 명령이거나 끝나지 못한 명령이면 null.</summary>
        public int? LastCardSequence { get; }

        public OfficialCommandExecutionRecord(
            int commandIndex,
            OfficialSimCommand command,
            int battleIndex,
            int sessionSequence,
            string nodeId,
            int turn,
            int actionOrdinal,
            int firstJuSequence,
            int lastJuSequence,
            int autoAttackSteps,
            AutoAttackStop? autoAttackBlockAfter,
            OfficialSimOutcome? executionOutcome,
            int openedBattleIndex = -1,
            string openedEncounterId = null,
            int? lastCardSequence = null)
        {
            CommandIndex = commandIndex;
            Command = command;
            BattleIndex = battleIndex;
            SessionSequence = sessionSequence;
            NodeId = nodeId ?? string.Empty;
            Turn = turn;
            ActionOrdinal = actionOrdinal;
            FirstJuSequence = firstJuSequence;
            LastJuSequence = lastJuSequence;
            AutoAttackSteps = autoAttackSteps;
            AutoAttackBlockAfter = autoAttackBlockAfter;
            ExecutionOutcome = executionOutcome;
            OpenedBattleIndex = openedBattleIndex;
            OpenedEncounterId = openedEncounterId;
            LastCardSequence = lastCardSequence;
        }

        internal static OfficialCommandExecutionRecord StartedRunCommand(int commandIndex, OfficialSimCommand command, string nodeId) =>
            new OfficialCommandExecutionRecord(commandIndex, command, -1, 0, nodeId, 0, 0, 0, 0, 0, null, null);
    }
}
