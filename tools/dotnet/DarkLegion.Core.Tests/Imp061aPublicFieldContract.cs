using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Sim;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// 공개 필드별 의미 검증 계약표 (IMP-061A EXEC-06 PM-F05-03).
    /// 한 줄이 한 필드다: 필드|분류|의미|권위 원본|허용 범위·null·순서|검증.
    /// 검증 칸은 실행으로 확인하는 약속이다.
    ///   S:코드        단독 검증이 모든 위치의 변조를 거부하고, 그 진단 코드가 나온다. 양쪽을 똑같이 바꿔도 거부한다.
    ///   P:코드:사유   일부 위치에서만 단독 검증이 가능하다. 나머지는 비교 검증이 거부한다.
    ///   O:코드:사유   결과 안에 다른 근거가 없어 원본 요청과 대조해야만 확인된다. 한쪽 변조는 비교 검증이 거부한다.
    ///   R:코드        요청 필드. 결과를 바뀐 요청과 대조하면 그 코드가 나온다.
    ///   V             판정 필드. 같은 이름의 단언을 정상·손상·오류 결과에서 실행한다.
    /// </summary>
    internal static class Imp061aPublicFieldContract
    {
        public sealed class Row
        {
            public string Type, Field, Kind, Meaning, Authority, Range, Check, Code, Reason;
        }

        public sealed class TypeInfo
        {
            public Type Type;
            public string Creation, Lifecycle, Downstream;
            public string Rows;
        }

        public static readonly string[] Kinds = { "요청", "원본", "요약", "비교", "진단", "계산" };

        private static TypeInfo T<TRecord>(string creation, string lifecycle, string downstream, string rows) =>
            new TypeInfo { Type = typeof(TRecord), Creation = creation, Lifecycle = lifecycle, Downstream = downstream, Rows = rows };

        public static readonly TypeInfo[] Types =
        {
            T<OfficialSimResult>("Run·RunBattle이 시작할 때 만들고 종료 처리에서 채운다", "실행 1회가 소유, 종료 후 읽기 전용으로 쓴다", "UsageKind가 Rejected가 아닐 때만", @"
ClassId|요약|실행한 클래스|적용 설정, 최종 저장 StartClass, 런 ID|비어 있지 않음|S:AppliedSettingsMismatchResult.ClassId
Seed|요약|런 시드|적용 설정, 최종 저장 RngSeed, 런 ID|모든 정수|S:AppliedSettingsMismatchResult.Seed
PolicySeed|요약|정책에 준 시드|적용 설정의 적용값과 공식 파생식|모든 정수|S:AppliedSettingsMismatchResult.PolicySeed
PolicyId|요약|실행한 정책|적용 설정, 정책 시드 파생식|비어 있지 않음|S:AppliedSettingsMismatchResult.PolicyId
PolicyVersion|요약|정책 판|적용 설정|비어 있지 않음|S:AppliedSettingsMismatchResult.PolicyVersion
ContentFingerprint|요약|공식 콘텐츠 지문|적용 설정, 최종 저장 ContentFingerprint|64자리 16진|S:AppliedSettingsMismatchResult.ContentFingerprint
Scope|요약|실행 범위|적용 설정|정의된 열거값|S:AppliedSettingsMismatchResult.Scope
MaxFloor|요약|범위의 마지막 층|적용 설정|1~5|S:AppliedSettingsMismatchResult.MaxFloor
IsStandaloneBattle|요약|단독 전투 여부|적용 설정|참·거짓|S:AppliedSettingsMismatchResult.IsStandaloneBattle
Outcome|요약|최종 결과|종료 근거, 마지막 명령 결과, 저장 Outcome·정산|종료 상태만|S:TerminationOutcomeMismatch
Classification|요약|결과 분류 이름|Outcome의 공식 분류표|Outcome과 일대일|S:ClassificationMismatchOutcome
EndReason|요약|종료 사유|종료 근거, 최종 스냅샷 SimEndReason|비어 있지 않음|S:TerminationReasonMismatch
ErrorCode|진단|실행 오류 코드|오류 종료 경로|오류일 때만 값, 나머지는 null|S:NormalOutcomeCarriesErrorCode
ErrorDetail|진단|오류 상세|오류 종료 경로|오류일 때만 값, 나머지는 null|S:NormalOutcomeCarriesErrorDetail
FloorReached|요약|끝난 층|최종 저장 Floor 또는 전투 스냅샷|1~5|S:FloorReachedMismatch
NodesCompleted|요약|완료한 칸 수|저장 VisitedNodeIds|0 이상|S:NodesCompletedMismatch
FinalNodeId|요약|끝난 칸|저장 CurrentNodeId, 정산 EndNodeId|F층-N칸|S:FinalNodeIdMismatch
FinalHp|요약|최종 체력|최종 저장 또는 전투 스냅샷|0 이상|S:FinalHpMismatch
FinalMaxHp|요약|최종 최대 체력|최종 저장 또는 전투 스냅샷|1 이상|S:FinalMaxHpMismatch
FinalGold|요약|최종 골드|최종 저장 Gold|0 이상|S:FinalGoldMismatch
CommandsExecuted|요약|실행한 명령 수|명령 실행 기록 수|0 이상|S:CommandExecutionCountMismatch
IllegalCommandAttempts|진단|거부된 명령 수|불법 명령 종료 경로|불법 종료만 1, 나머지 0|S:NonIllegalOutcomeWithIllegalAttempts
FinalStateHash|요약|최종 상태 지문|최종 스냅샷 SummaryHash|64자리 16진|S:FinalStateHashMismatch
FinalRunSnapshot|원본|최종 런 상태|Core RunState·저장 세션|필수|S:RunSnapshot
FinalBattleSnapshot|원본|단독 전투의 최종 상태|Core BattleContext|단독 전투만 필수, 런은 null|S:MissingFinalBattleSnapshot
FinalDeckCardIds|요약|최종 덱|저장 덱, 정산 FinalDeck|순서 보존|S:FinalDeckCardIdsMismatch
FinalRelicIds|요약|최종 유물|저장 유물, 정산 FinalRelicIds|순서 보존|S:FinalRelicIdsMismatch
VisitedNodeIds|요약|완료한 칸 목록|저장 VisitedNodeIds, 정산 CompletedNodeIds|완료 순서 보존|S:VisitedNodeIds
ClearedFloors|요약|완료한 층|저장 VisitedNodeIds의 9번 칸|오름차순|S:ClearedFloors
Battles|원본|전투 기록 목록|EnterNode 명령, 저장 세션 등록기, 완료한 전투 칸|발생 순서|S:OpenedBattleCountMismatch
CommandTrace|요약|명령 키 목록|명령 실행 기록|실행 순서, 기록을 끄면 빈 목록|S:CommandTraceCountMismatchSettings
ExecutedCommands|요약|정식 명령 목록|명령 실행 기록|실행 순서, 두 기록을 모두 끄면 빈 목록|S:ExecutedCommandsCountMismatchSettings
BoundaryStates|원본|경계별 상태|실행 루프의 전후 상태|발생 순서, 관측을 끄면 빈 목록|S:Boundary:
BoundaryStatesRecorded|요약|경계 관측 여부|적용 설정|참·거짓|S:AppliedSettingsMismatchResult.RecordBoundaryStates
AppliedSettings|원본|실제 적용 설정|요청·정책·카탈로그|필수|S:AppliedSettingsMissing
Termination|원본|종료 판정 근거|종료를 판정한 분기|필수|S:TerminationEvidenceMissing
CommandExecutions|원본|명령별 실행 근거|실행 루프와 Core JU 번호|실행 순서, 관측과 무관하게 항상 기록|S:CommandExecutionCountMismatch"),

            T<OfficialSimBattleRecord>("전투가 끝난 직후 만든다", "결과가 소유, 전투 1건", "소속 결과가 유효할 때만", @"
EncounterId|요약|전투 편성|전투를 연 명령 기록, 단독은 적용 설정, 런은 공식 카탈로그|비어 있지 않음|S:EncounterIdMismatch
Floor|요약|전투 층|전투 스냅샷 Floor, 전투 시드|1~5|S:FloorMismatchSnapshot
Node|요약|전투 칸|명령 기록의 칸, 전투 시드|1~9|S:NodeIdMismatchBattle
Kind|요약|칸 종류|전투 스냅샷 Kind, 공식 맵|정의된 열거값|S:KindMismatch
CoreOutcome|요약|Core 전투 결과|전투 스냅샷 Outcome|정의된 열거값|S:CoreOutcomeMismatchSnapshot
SimOutcome|요약|시뮬레이터 전투 결과|종료 근거, 마지막 명령 결과|종료 상태만|S:TerminationOutcomeMismatch
Classification|요약|결과 분류 이름|SimOutcome의 공식 분류표|SimOutcome과 일대일|S:ClassificationMismatch
Turns|요약|끝난 턴|전투 스냅샷 Turn, 턴 종료 명령 이력|1 이상|S:TurnsMismatchEndTurnHistory
HpStart|요약|시작 체력|시작 스냅샷|0 이상|S:HpStartMismatchInitialSnapshot
HpEnd|요약|끝 체력|최종 스냅샷|정수|S:HpEndMismatchSnapshot
TrapsInstalled|요약|함정 설치 수|이벤트 기록|0 이상|S:TrapsInstalledMismatchEventLog
TrapsFired|요약|함정 발동 수|이벤트 기록|0 이상|S:TrapsFiredMismatchEventLog
AutoAttackSteps|요약|자동 공격 단계 합|호출 기록 합|0 이상|S:AutoAttackStepsMismatchTrace
LastAutoAttackStop|요약|마지막 자동 공격 정지 사유|마지막 호출 기록|호출이 없으면 None|S:LastAutoAttackStopMismatchTrace
AutoAttackTrace|원본|자동 공격 호출 목록|명령 실행 기록과 일대일|명령 순서|S:InvocationMissing
CommandsExecuted|요약|전투에서 실행한 명령 수|그 전투 소유의 명령 기록 수|0 이상|S:CommandsExecutedMismatchLedger
EventCount|요약|이벤트 수|이벤트 기록|0 이상|S:EventCountMismatch
EventLog|원본|이벤트·JU 기록|Core Sink|필수|S:EventLogNull
BattleRngConsumed|요약|전투 난수 소비량|최종 스냅샷 Consumed|0 이상|S:BattleRngConsumedMismatchSnapshot
InitialBattleSnapshot|원본|시작 상태|Core BattleContext|필수|S:MissingInitialBattleSnapshot
FinalStateHash|요약|최종 상태 지문|최종 스냅샷 SummaryHash|64자리 16진|S:FinalStateHashMismatchSnapshot
FinalBattleSnapshot|원본|최종 상태|Core BattleContext|필수|S:MissingFinalBattleSnapshot
EndReason|요약|전투 종료 사유|종료 근거|비어 있지 않음|S:TerminationReasonMismatch
Termination|원본|전투 종료 판정 근거|종료를 판정한 분기|필수|S:TerminationEvidenceMissing"),

            T<OfficialAppliedExecutionSettings>("실행 시작 시 요청에서 한 번 복사한다", "결과가 소유, 불변. 요청을 나중에 바꿔도 변하지 않는다", "결과를 요청과 연결할 때", @"
IsStandaloneBattle|원본|단독 전투 실행 여부|호출한 실행 진입점|참·거짓|S:AppliedSettingsMismatchResult.IsStandaloneBattle
ClassId|원본|적용 클래스|요청 ClassId|비어 있지 않음|S:AppliedSettingsMismatchResult.ClassId
Seed|원본|적용 런 시드|요청 Seed·RunSeed|모든 정수|S:AppliedSettingsMismatchResult.Seed
Scope|원본|적용 범위|요청 Scope, 단독은 SingleBattle|정의된 열거값|S:AppliedSettingsMismatchResult.Scope
MaxFloor|원본|적용 마지막 층|요청 MaxFloor, 단독은 1|1~5|S:AppliedSettingsMismatchResult.MaxFloor
EncounterId|원본|요청한 단독 전투 편성|요청 EncounterId|단독만 값, 런은 null|S:EncounterId
BattleSeed|원본|요청한 단독 전투 시드|요청 BattleSeed|단독만 값, 런은 null|S:BattleSeed
PolicyId|원본|적용 정책|정책 객체|비어 있지 않음|S:AppliedSettingsMismatchResult.PolicyId
PolicyVersion|원본|적용 정책 판|정책 객체|비어 있지 않음|S:AppliedSettingsMismatchResult.PolicyVersion
RequestedPolicySeed|원본|직접 지정한 정책 시드|요청 PolicySeed|지정하지 않으면 null|S:AppliedPolicySeedMismatchDerivation
AppliedPolicySeed|원본|실제 정책 시드|지정값 또는 공식 파생식|모든 정수|S:AppliedPolicySeedMismatchDerivation
ContentFingerprint|원본|적용 콘텐츠 지문|공식 카탈로그|64자리 16진|S:AppliedSettingsMismatchResult.ContentFingerprint
BattleTurnLimit|원본|전투 턴 한도|요청 MaxBattleTurnsSafetyLimit|0 이상|O:BattleTurnLimit:닿지 않은 한도는 실행 흔적을 남기지 않는다. 닿았거나 넘은 한도는 CAP 시험이 단독으로 거부한다
ActionsPerTurnLimit|원본|한 턴 명령 한도|요청 MaxActionsPerTurnSafetyLimit|0 이상|O:ActionsPerTurnLimit:닿지 않은 한도는 실행 흔적을 남기지 않는다. 닿았거나 넘은 한도는 CAP 시험이 단독으로 거부한다
RunCommandLimit|원본|런 명령 한도|요청 MaxRunCommandsSafetyLimit|0 이상, 단독 전투는 null|O:RunCommandLimit:닿지 않은 한도는 실행 흔적을 남기지 않는다. 닿았거나 넘은 한도는 CAP 시험이 단독으로 거부한다
AutoAttackStepLimit|원본|전체 자동 공격 단계 한도|실행기 상수|1 이상|O:AutoAttackStepLimit:닿지 않은 한도는 실행 흔적을 남기지 않는다. 닿았거나 넘은 한도는 CAP 시험이 단독으로 거부한다
RecordCommandTrace|원본|명령 키 기록 여부|요청 RecordCommandTrace|참·거짓|S:CommandTraceCountMismatchSettings
RecordBoundaryStates|원본|경계 관측 여부|요청 RecordBoundaryStates|참·거짓|S:AppliedSettingsMismatchResult.RecordBoundaryStates"),

            T<OfficialTerminationEvidence>("종료를 판정한 분기에서 그때의 값으로 만든다", "결과와 전투 기록이 소유, 불변", "미완료 원인 분석", @"
Outcome|원본|판정한 결과|종료 분기, 마지막 명령 결과|종료 상태만|S:TerminationOutcomeMismatch
Reason|원본|판정한 사유|종료 분기, 한도 종류별 공식 문구|비어 있지 않음|S:TerminationReasonMismatch
CapKind|원본|닿은 한도 종류|한도 비교 분기|미완료만 값, 나머지 None|S:TerminationCap
AppliedLimit|원본|비교에 쓴 한도|적용 설정|한도 종료만 값, 나머지 null|S:TerminationCapValuesIncomplete
ObservedCounter|원본|비교에 쓴 카운터|명령 기록과 전투 스냅샷에서 다시 센 값|한도 종료만 값, 나머지 null|S:TerminationCapValuesIncomplete
CommandIndex|원본|판정 시점까지의 명령 수|명령 실행 기록|0 이상|S:TerminationCommandIndexMismatch
OriginBattleIndex|원본|판정한 전투|마지막 전투 기록|런 단계는 -1|S:Termination
Turn|원본|판정 시점의 턴|전투 스냅샷 Turn|런 단계는 null|S:Termination"),

            T<OfficialCommandExecutionRecord>("명령을 실행한 직후 만든다. 런 명령은 시작할 때 자리를 잡는다", "결과가 소유, 불변. 관측 설정과 무관", "명령별 분석의 기준 기록", @"
CommandIndex|원본|전역 명령 순번|실행 루프 카운터|1부터 연속|S:IndexMismatch
Command|원본|실행한 정식 명령|합법 명령 목록과 대조한 명령|필수|S:CommandExecution
BattleIndex|원본|소속 전투|열려 있던 전투|런 명령은 -1|S:CommandsExecutedMismatchLedger
SessionSequence|원본|소속 전투 세션|Core SessionId, JU 기록|런 명령은 0|S:SessionSequence
NodeId|원본|실행한 칸|RunState CurrentNodeId, 전투 기록|F층-N칸|S:NodeIdMismatch
Turn|원본|실행 직전 턴|Core Turn, 턴 종료 이력|런 명령은 0|S:TurnMismatchEndTurnHistory
ActionOrdinal|원본|그 턴의 몇 번째 명령인지|실행 루프 카운터|1부터 연속, 런 명령은 0|S:ActionOrdinalMismatch
FirstJuSequence|원본|만든 첫 JU|Core NextJuSequence|JU가 없으면 0|S:JuRangeNotContiguous
LastJuSequence|원본|만든 마지막 JU|Core NextJuSequence|JU가 없으면 0|S:JuRangeNotContiguous
AutoAttackSteps|원본|성공한 자동 공격 단계|실행기 카운터, Attack JU 수|자동 공격이 아니면 0|S:AutoAttackSteps
AutoAttackBlockAfter|원본|실행 직후 Core의 자동 공격 답|Core NextAutoAttack|런 명령은 null|P:CoreAutoAttackBlock:공격 뒤가 아닌 명령에서는 값이 쓰이지 않고 결과 안에 두 번째 근거도 없다. 전체 자동 공격의 정지 사유와 모순되는 값은 모두 거부한다
ExecutionOutcome|원본|실행기가 돌려준 결과|실행기 반환값, 경계 기록|예외로 끝난 오류 실행만 null|S:CoreAutoAttackBlockContradictsOutcome
OpenedBattleIndex|원본|이 명령이 연 전투|전투 기록 추가 여부|열지 않으면 -1|S:OpenedBattle
OpenedEncounterId|원본|연 전투의 편성|전투 진입 시 확정한 편성|열지 않으면 null|S:OpenedBattle
LastCardSequence|원본|런에 등록된 마지막 카드 번호|RunState IdRegistry, 저장의 카드 번호 기록|전투 명령·끝나지 못한 명령은 null|S:CardSequence"),

            T<OfficialAutoAttackInvocationRecord>("자동 공격 명령이 끝난 직후 실행기가 만든다", "전투 기록이 소유, 불변", "자동 공격 분석", @"
CommandIndex|원본|호출한 명령|명령 실행 기록|그 전투의 자동 공격 명령만|S:InvocationMissing
IsAutoAll|원본|전체 자동 공격 여부|명령 종류|Step은 거짓, All은 참|S:IsAutoAllMismatchCommand
StepCount|원본|성공 단계 수|명령 기록, Attack JU 수|1 이상|S:StepCountMismatchExecutor
StopReason|원본|정지 사유|실행 직후 Core의 답, 한도 종료는 StopRequested|정의된 열거값|S:StopReasonMismatchCore
FirstJuSequence|원본|첫 공격 JU|명령 기록의 JU 구간|1 이상|S:JuRangeMismatchCommand
LastJuSequence|원본|마지막 공격 JU|명령 기록의 JU 구간|첫 JU 이상|S:JuRangeMismatchCommand"),

            T<OfficialBoundaryStateRecord>("명령 전후와 시작·종료 지점에서 만든다", "결과가 소유, 불변. 관측을 켤 때만", "재현성 비교. 통계에는 쓰지 않는다", @"
Sequence|원본|경계 순번|기록 순서|0부터 연속|S:SequenceMismatch
CommandIndex|원본|경계의 명령 순번|명령 실행 기록|0 이상|S:Boundary
Command|원본|경계의 명령|명령 실행 기록|전후 경계만 값|S:Boundary
Phase|원본|경계의 단계|스냅샷의 저장 단계·전투 상태, 명령 종류|정의된 열거값|S:PhaseMismatch
NodeId|원본|경계의 칸|런 스냅샷 CurrentNodeId, 명령 기록|F층-N칸|S:NodeId
EncounterId|원본|경계의 전투 편성|전투 기록|런 경계는 빈 문자열|S:Boundary
BattleIndex|원본|경계의 전투|명령 실행 기록|런 경계는 -1|S:Boundary
BoundaryKind|원본|경계 종류|실행 루프 위치|8종|S:Boundary
ExecutionOutcome|원본|명령·종료 결과|명령 실행 기록, 스냅샷 SimOutcome|시작·직전 경계는 null, 직후·종료 경계는 필수|S:ExecutionOutcome
RunSnapshot|원본|런 상태|Core RunState·저장 세션|런 경계만 값|S:Boundary
BattleSnapshot|원본|전투 상태|Core BattleContext|전투 경계만 값|S:Boundary
IsComparable|진단|비교 가능 여부|상태 관측 성공 여부|참·거짓|S:Boundary
UncomparableReason|진단|비교할 수 없는 까닭|상태 관측 실패 내용|비교 가능하면 null|S:ComparableBoundaryCarriesUncomparableReason"),

            T<OfficialSimCommand>("합법 명령 열거기가 만든다", "값 객체, 불변", "명령별 분석", @"
Kind|원본|명령 종류|명령 실행 기록|정의된 열거값|S:CommandMismatchExecutedCommands
Key|원본|명령 고유 키|명령 실행 기록, 명령 키 목록|비어 있지 않음|S:CommandTraceKeyMismatch
CardInstanceId|원본|쓴 카드 번호|명령 실행 기록, JU 입력|카드 명령만 값, 나머지 0|S:CommandMismatchExecutedCommands
CardId|원본|쓴 카드 종류|명령 실행 기록|카드 명령만 값|S:CommandMismatchExecutedCommands
CardInputType|원본|카드 입력 방식|명령 실행 기록|정의된 열거값|S:CommandMismatchExecutedCommands
PickKeys|원본|고른 대상 목록|명령 실행 기록|고른 순서|S:CommandMismatchExecutedCommands
AttackerUnitId|원본|공격자|명령 실행 기록|공격 명령만 값|S:CommandMismatchExecutedCommands
TargetUnitId|원본|공격 대상|명령 실행 기록|공격 명령만 값|S:CommandMismatchExecutedCommands
ChoiceIndex|원본|고른 선택지|명령 실행 기록|선택 명령만 값|S:CommandMismatchExecutedCommands
TargetId|원본|상점·보상 등의 대상|명령 실행 기록|해당 명령만 값|S:CommandMismatchExecutedCommands
RemoveCardInstanceId|원본|제거할 카드|명령 실행 기록|제거 명령만 값|S:CommandMismatchExecutedCommands
Generation|원본|치명 확인 세대|명령 실행 기록|해당 명령만 값, 나머지 0|S:CommandMismatchExecutedCommands"),

            T<OfficialBattleEventLog>("전투가 끝난 뒤 Core Sink에서 옮긴다", "전투 기록이 소유, 불변", "이벤트 분석", @"
Events|원본|이벤트 목록|Core Sink, 내용 지문|발생 순서|S:SourceContentHashMismatch
Batches|원본|JU 목록|Core Sink, 내용 지문, 명령별 JU 구간|JU 순서|S:SourceContentHashMismatch
BatchCount|요약|JU 수|Batches|0 이상|S:BatchListCountMismatch
SourceBatchCount|원본|Core가 만든 JU 수|Core NextJuSequence|0 이상|S:SourceBatchCountMismatch
SourceEventCount|원본|Core가 만든 이벤트 수|Core NextEventSequence|0 이상|S:SourceEventCountMismatch
HasBatchMetadata|진단|JU 정보 포함 여부|생성 경로|실제 실행은 참|S:EventLogMissingBatchMetadata
IsComparable|진단|비교 가능 여부|수집 성공 여부|참·거짓|S:EventLogUncomparable
UncomparableReason|진단|비교할 수 없는 까닭|수집 실패 내용|비교 가능하면 null|S:ComparableLogCarriesUncomparableReason
SourceContentHash|원본|수집 시점의 전체 내용 지문|Core Sink에서 옮긴 직후 계산|64자리 16진, 실제 실행은 필수|S:SourceContentHashMismatch"),

            T<OfficialBattleEventBatchRecord>("Core JudgmentEventBatch를 옮긴다", "이벤트 기록이 소유, 불변", "JU 분석", @"
BatchIndex|원본|목록 위치|목록 순서|0부터 연속|S:BatchIndexMismatch
RunId|원본|소속 런|저장 RunId, 실행 런 ID|비어 있지 않음|S:RunId
SessionSequence|원본|소속 전투 세션|저장 세션 등록기 순서|1부터|S:SessionSequence
BattleSeed|원본|전투 시드|런은 공식 칸 시드 함수, 단독은 요청|정수|S:BattleSeedMismatchAuthority
JuSequence|원본|JU 번호|Core 카운터|1부터 연속|S:JuSequenceNonContiguous
InputActionKind|원본|입력 종류|그 JU를 소유한 명령, 턴 종료 사슬|공식 입력 이름|S:Judg
InputActorEntitySequence|원본|행위자|입력 종류별 필수 여부, 내용 지문|카드·공격만 값|S:SourceContentHashMismatch
InputTargetEntitySequence|원본|대상|입력 종류별 필수 여부, 내용 지문|공격은 필수, 카드는 선택|S:SourceContentHashMismatch
InputCardInstanceId|원본|쓴 카드|카드 명령의 카드 번호|카드만 값|S:SourceContentHashMismatch
DataVersion|원본|판정 데이터 판|같은 전투의 다른 JU, 내용 지문|전투 안에서 한 값|S:DataVersionInconsistent
RngConsumedStart|원본|시작 난수 소비량|앞 JU의 끝 값|0 이상, 이어짐|S:Rng
RngConsumedEnd|원본|끝 난수 소비량|뒤 JU의 시작 값, 최종 소비량|시작 이상|S:Rng
RngConsumedDelta|계산|JU의 난수 소비량|RngConsumedEnd - RngConsumedStart|0 이상|V
ResultCode|원본|JU 결과|전투 결과, 마지막 JU 여부|정의된 열거값|S:ResultCodeMismatchBattle
EventStartIndex|원본|첫 이벤트 위치|이벤트 목록|이어짐|S:EventStartIndexMismatch
EventCount|원본|이벤트 수|이벤트 목록|2 이상|S:BatchEventCountSumMismatch"),

            T<OfficialBattleEventEntry>("Core BattleEventRecord를 옮긴다", "이벤트 기록이 소유, 불변", "이벤트 분석", @"
EventIndex|원본|목록 위치|목록 순서|0부터 연속|S:EventIndexMismatch
BatchIndex|원본|소속 JU 위치|JU의 이벤트 구간|0 이상|S:BatchIndexMismatch
RunId|원본|소속 런|소속 JU|비어 있지 않음|S:RunIdMismatchBatch
SessionSequence|원본|소속 세션|소속 JU|1부터|S:SessionSequenceMismatchBatch
JuSequence|원본|소속 JU|소속 JU|1부터|S:JuSequenceMismatchBatch
Sequence|원본|이벤트 번호|Core 카운터|1부터 연속|S:SequenceNonContiguous
CauseSequence|원본|원인 이벤트|같은 JU의 앞선 이벤트|원인이 없으면 null|S:SourceContentHashMismatch
RootSequence|원본|뿌리 이벤트|원인의 뿌리, 없으면 자신|1 이상|S:RootMismatch
Stage|원본|이벤트 단계|종류·원인과의 공식 관계, 내용 지문|정의된 열거값|S:SourceContentHashMismatch
Kind|원본|이벤트 종류|JU 시작·정산 위치, 내용 지문|정의된 열거값|S:SourceContentHashMismatch
Source|원본|이벤트 출처|내용 지문|정의된 열거값|S:SourceContentHashMismatch
ActorEntitySequence|원본|행위자|내용 지문|없으면 null|S:SourceContentHashMismatch
TargetEntitySequence|원본|대상|내용 지문|없으면 null|S:SourceContentHashMismatch
CardInstanceId|원본|관련 카드|내용 지문|없으면 null|S:SourceContentHashMismatch
DeltaValue|원본|변화량|내용 지문|없으면 null|S:SourceContentHashMismatch
AfterValue|원본|변화 뒤 값|내용 지문|없으면 null|S:SourceContentHashMismatch
DetailCode|원본|상세 코드|내용 지문|없으면 빈 문자열|S:SourceContentHashMismatch
IntentId|원본|적 의도|내용 지문|없으면 null|S:SourceContentHashMismatch
ResolutionReason|원본|해결 사유|내용 지문|없으면 null|S:SourceContentHashMismatch
RemainingReserve|원본|남은 예약 수|내용 지문|없으면 null|S:SourceContentHashMismatch"),

            T<OfficialRunStateSnapshot>("CaptureRun이 Core 상태를 읽어 만든다", "결과와 경계 기록이 소유, 불변", "상태 비교", @"
Sections|원본|구역별 상태|Core RunState·저장 직렬화|고정된 구역 순서|S:CanonicalTextMismatchSections
OfficialSaveJson|요약|공식 저장 JSON|같은 스냅샷의 저장 구역|공식 저장 v4 형식|S:OfficialSaveJsonMismatchSection
CanonicalText|요약|구역을 이은 글|Sections|구역 순서|S:CanonicalTextMismatchSections
SummaryHash|요약|상태 지문|CanonicalText|64자리 16진|S:SummaryHashMismatchCanonicalText
IsComparable|진단|비교 가능 여부|상태 관측 성공 여부|참·거짓|S:Uncomparable
UncomparableReason|진단|비교할 수 없는 까닭|상태 관측 실패 내용|비교 가능하면 null|S:ComparableSnapshotCarriesUncomparableReason"),

            T<OfficialBattleStateSnapshot>("CaptureBattle이 Core 상태를 읽어 만든다", "결과·전투·경계 기록이 소유, 불변", "상태 비교", @"
Sections|원본|구역별 상태|Core BattleContext|고정된 구역 순서|S:CanonicalTextMismatchSections
CanonicalText|요약|구역을 이은 글|Sections|구역 순서|S:CanonicalTextMismatchSections
SummaryHash|요약|상태 지문|CanonicalText|64자리 16진|S:SummaryHashMismatchCanonicalText
IsComparable|진단|비교 가능 여부|상태 관측 성공 여부|참·거짓|S:Uncomparable
UncomparableReason|진단|비교할 수 없는 까닭|상태 관측 실패 내용|비교 가능하면 null|S:ComparableSnapshotCarriesUncomparableReason"),

            T<OfficialSimRequest>("호출자가 만든다", "호출자가 소유, 실행 시작 때 한 번만 읽는다", "결과를 요청과 연결할 때", @"
ClassId|요청|클래스|호출자|공식 클래스|R:ClassId
Seed|요청|런 시드|호출자|모든 정수|R:Seed
PolicySeed|요청|정책 시드 직접 지정|호출자|null이면 공식 파생식|R:RequestedPolicySeed
Scope|요청|실행 범위|호출자|정의된 열거값|R:Scope
MaxFloor|요청|마지막 층|호출자|1~5, 벗어나면 예외|R:MaxFloor
RecordCommandTrace|요청|명령 키 기록|호출자|참·거짓|R:RecordCommandTrace
RecordBoundaryStates|요청|경계 관측|호출자|참·거짓|R:RecordBoundaryStates
MaxBattleTurnsSafetyLimit|요청|전투 턴 한도|호출자|0 이상, 기본 200|R:BattleTurnLimit
MaxActionsPerTurnSafetyLimit|요청|한 턴 명령 한도|호출자|0 이상, 기본 200|R:ActionsPerTurnLimit
MaxRunCommandsSafetyLimit|요청|런 명령 한도|호출자|0 이상, 기본 20000|R:RunCommandLimit
MemoryFileSystem|요청|시험용 저장 장치|호출자|null이면 새 메모리 장치|V"),

            T<OfficialBattleSimRequest>("호출자가 만든다", "호출자가 소유, 실행 시작 때 한 번만 읽는다", "결과를 요청과 연결할 때", @"
ClassId|요청|클래스|호출자|공식 클래스|R:ClassId
EncounterId|요청|전투 편성|호출자|공식 편성|R:EncounterId
RunSeed|요청|런 시드|호출자|모든 정수|R:Seed
BattleSeed|요청|전투 시드|호출자|정수|R:BattleSeed
PolicySeed|요청|정책 시드 직접 지정|호출자|null이면 공식 파생식|R:RequestedPolicySeed
RecordCommandTrace|요청|명령 키 기록|호출자|참·거짓|R:RecordCommandTrace
RecordBoundaryStates|요청|경계 관측|호출자|참·거짓|R:RecordBoundaryStates
MaxBattleTurnsSafetyLimit|요청|전투 턴 한도|호출자|0 이상, 기본 200|R:BattleTurnLimit
MaxActionsPerTurnSafetyLimit|요청|한 턴 명령 한도|호출자|0 이상, 기본 200|R:ActionsPerTurnLimit"),

            T<OfficialStateComparisonResult>("CompareRun·CompareBattle이 만든다", "호출자가 소유, 불변", "재현성 비교", @"
IsEquivalent|비교|두 상태가 같은지|Differences|비교 가능할 때만 참|V
IsComparable|진단|비교 가능 여부|두 스냅샷의 IsComparable|참·거짓|V
Differences|비교|차이 목록|구역별 대조|발견 순서|V
SummaryHashA|비교|왼쪽 상태 지문|왼쪽 스냅샷|null 가능|V
SummaryHashB|비교|오른쪽 상태 지문|오른쪽 스냅샷|null 가능|V"),

            T<OfficialEventLogComparisonResult>("CompareEventLogs가 만든다", "호출자가 소유, 불변", "재현성 비교", @"
IsComparable|진단|비교 가능 여부|두 기록의 유효성|참·거짓|V
IsEquivalent|비교|두 기록이 같은지|Differences|비교 가능할 때만 참|V
EventCountA|비교|왼쪽 이벤트 수|왼쪽 기록|기록이 없으면 -1|V
EventCountB|비교|오른쪽 이벤트 수|오른쪽 기록|기록이 없으면 -1|V
Differences|비교|차이 목록|이벤트별 대조|발견 순서|V"),

            T<OfficialBoundaryTraceComparisonResult>("CompareBoundaryStates가 만든다", "호출자가 소유, 불변", "재현성 비교", @"
IsComparable|진단|비교 가능 여부|두 경계 기록의 유효성|참·거짓|V
IsEquivalent|비교|두 기록이 같은지|Differences|비교 가능할 때만 참|V
CountA|비교|왼쪽 경계 수|왼쪽 기록|0 이상|V
CountB|비교|오른쪽 경계 수|오른쪽 기록|0 이상|V
UncomparableCountA|진단|왼쪽 비교 불가 수|왼쪽 기록|0 이상|V
UncomparableCountB|진단|오른쪽 비교 불가 수|오른쪽 기록|0 이상|V
Differences|비교|차이 목록|경계별 대조|발견 순서|V"),

            T<OfficialRecordValidationResult>("ValidateEventLog·ValidateBoundaryTrace·ValidateSimResultAgainstRequest가 만든다", "호출자가 소유, 불변", "기록 유효성", @"
Status|진단|검증 상태|Issues와 관측 여부|정의된 열거값|V
IsValid|계산|유효 여부|Status|참·거짓|V
IsComparable|진단|비교 가능 여부|검증 중 발견한 손상|참·거짓|V
Issues|진단|진단 코드 목록|검증 규칙|발견 순서|V"),

            T<OfficialSimValidationResult>("ValidateSimResult가 만든다", "호출자가 소유, 불변", "모든 후속 활용의 관문", @"
Status|진단|검증 상태|Issues, 결과 종류, 관측 여부|정의된 열거값|V
TerminationKind|요약|종료 종류|Outcome|정의된 열거값|V
IsValid|계산|정상 유효 결과인지|Status, IsNormalExecution|참·거짓|V
IsNormalExecution|요약|오류·불법·비종료가 아닌지|Outcome|참·거짓|V
IsStructurallyValid|요약|진단이 하나도 없는지|Issues|참·거짓|V
IsFullRunVictory|요약|전체 런 승리인지|공식 저장의 마지막 칸·정산|유효할 때만 참|V
IsStandaloneBattleVictory|요약|단독 전투 승리인지|단독 전투 결과|유효할 때만 참|V
IsNormalStatsEligible|계산|통계 필요조건|IsValid, IsStructurallyValid|미완료·단독도 참이므로 UsageKind와 함께 쓴다|V
UsageKind|요약|활용 용도|Outcome, 단독 여부, Scope|유효하지 않으면 Rejected|V
IsRecordingActive|요약|경계 관측 여부|BoundaryStatesRecorded|참·거짓|V
IsComparable|진단|비교 가능 여부|필수 기록 존재 여부|참·거짓|V
Issues|진단|진단 코드 목록|검증 규칙|발견 순서, 최대 64건|V"),

            T<OfficialSimComparisonResult>("CompareSimResults가 만든다", "호출자가 소유, 불변", "재현성 판정", @"
Mode|요약|비교 방식|호출한 비교 메서드|정의된 열거값|V
IsComparable|진단|비교 가능 여부|두 검증 결과|참·거짓|V
IsNormalReproducibilityPass|비교|정상 재현성 통과|두 검증이 유효하고 차이 0건|진단 방식에서는 항상 거짓|V
IsDiagnosticEquivalent|비교|진단상 같은지|두 검증이 손상 없고 차이 0건|참·거짓|V
IsEquivalent|계산|정상 재현성 통과|IsNormalReproducibilityPass|참·거짓|V
ValidationA|원본|왼쪽 검증 결과|ValidateSimResult|필수|V
ValidationB|원본|오른쪽 검증 결과|ValidateSimResult|필수|V
Differences|비교|차이와 양쪽 진단|필드별 대조, 두 검증의 Issues|발견 순서, 최대 64건|V"),
        };

        public static List<Row> Parse(string typeName, string rows)
        {
            var list = new List<Row>();
            foreach (var line in rows.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0))
            {
                var c = line.Split('|');
                if (c.Length != 6) throw new FormatException(typeName + ": 칸 수가 6이 아니다: " + line);
                var check = c[5].Split(new[] { ':' }, 3);
                list.Add(new Row
                {
                    Type = typeName, Field = c[0], Kind = c[1], Meaning = c[2], Authority = c[3], Range = c[4],
                    Check = check[0], Code = check.Length > 1 ? c[5].Substring(2, (check[0] == "S" || check[0] == "R" ? c[5].Length : c[5].IndexOf(':', 2)) - 2) : null,
                    Reason = check[0] == "P" || check[0] == "O" ? c[5].Substring(c[5].IndexOf(':', 2) + 1) : null
                });
            }
            return list;
        }

        /// <summary>
        /// 계약표와 실제 공개 타입을 대조한다. 미분류·중복·없는 필드·권위 원본 누락·검증 연결 누락을 각각 다른 코드로 알린다.
        /// </summary>
        public static List<string> Audit(IEnumerable<TypeInfo> types, IEnumerable<Type> requiredTypes, ISet<string> verdictAssertions)
        {
            var issues = new List<string>();
            var byType = types.GroupBy(x => x.Type).ToList();
            issues.AddRange(byType.Where(g => g.Count() > 1).Select(g => "DuplicateType:" + g.Key.Name));
            issues.AddRange(requiredTypes.Where(t => byType.All(g => g.Key != t)).Select(t => "UnclassifiedType:" + t.Name));
            foreach (var info in byType.Select(g => g.First()))
            {
                string name = info.Type.Name;
                if (new[] { info.Creation, info.Lifecycle, info.Downstream }.Any(string.IsNullOrWhiteSpace)) issues.Add("MissingTypeContract:" + name);
                foreach (var f in info.Type.GetFields(BindingFlags.Public | BindingFlags.Instance)) issues.Add("PublicFieldNotAllowed:" + name + "." + f.Name);
                var actual = info.Type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToHashSet();
                var rows = Parse(name, info.Rows);
                foreach (var dup in rows.GroupBy(r => r.Field).Where(g => g.Count() > 1)) issues.Add("DuplicateField:" + name + "." + dup.Key);
                foreach (var missing in actual.Except(rows.Select(r => r.Field))) issues.Add("UnclassifiedField:" + name + "." + missing);
                foreach (var gone in rows.Select(r => r.Field).Except(actual)) issues.Add("UnknownField:" + name + "." + gone);
                foreach (var r in rows)
                {
                    string id = name + "." + r.Field;
                    if (!Kinds.Contains(r.Kind)) issues.Add("UnknownKind:" + id);
                    if (string.IsNullOrWhiteSpace(r.Meaning) || string.IsNullOrWhiteSpace(r.Range)) issues.Add("MissingMeaning:" + id);
                    if (string.IsNullOrWhiteSpace(r.Authority)) issues.Add("MissingAuthority:" + id);
                    if (!new[] { "S", "P", "O", "R", "V" }.Contains(r.Check)) issues.Add("MissingCheck:" + id);
                    else if (r.Check != "V" && string.IsNullOrWhiteSpace(r.Code)) issues.Add("MissingDiagnosticCode:" + id);
                    if ((r.Check == "P" || r.Check == "O") && string.IsNullOrWhiteSpace(r.Reason)) issues.Add("MissingReason:" + id);
                    if (r.Check == "V" && !verdictAssertions.Contains(id)) issues.Add("MissingAssertion:" + id);
                }
            }
            return issues;
        }
    }
}
