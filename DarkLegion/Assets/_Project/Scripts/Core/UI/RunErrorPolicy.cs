namespace DarkLegion.Core
{
    /// <summary>저장 실패 시점 ①~⑦ (RD-20 §11.2). 값은 표의 번호와 같다.</summary>
    public enum RunSavePoint
    {
        StartRun = 1,
        EnterNode = 2,
        VictoryReward = 3,
        ConfirmEffect = 4,
        CompleteNode = 5,
        EndRun = 6,
        Settlement = 7
    }

    /// <summary>POP-01이 알리는 오류 종류 (RD-20 §11.3).</summary>
    public enum RunErrorKind
    {
        SaveFailed,
        SettlementFailed,
        SaveDamaged,
        DefinitionMismatch,
        ContentChanged,
        PreviousVersion,
        UnsupportedVersion,
        SettlementConflict,
        ProfileUnreadable,
        EmergencyStopped,
        /// <summary>현재 칸의 후보를 만들 수 없는 데이터 오류. 기회 소비·노드 완료·버프 차감이 없다 (RD-11 PM-02, RD-12 E03).</summary>
        NodeUnavailable,
        /// <summary>공식 카탈로그를 읽지 못해 타이틀도 열 수 없다.</summary>
        CatalogUnreadable
    }

    /// <summary>POP-01 한 장의 내용. 버튼 허용은 <see cref="RunErrorPolicy"/>가 정한 값 그대로다.</summary>
    public sealed class RunError
    {
        public RunErrorKind Kind { get; }
        public RunSavePoint? Point { get; }
        /// <summary>화면에 보일 진단 코드.</summary>
        public string Code { get; }
        /// <summary>같은 오류에서 실패한 재시도 횟수.</summary>
        public int FailedRetries { get; }
        public bool CanRetrySave { get; }
        public bool CanRetryBattle { get; }
        public bool CanReturnToTitle { get; }
        public bool CanQuit { get; }

        public RunError(RunErrorKind kind, RunSavePoint? point, string code, int failedRetries = 0)
        {
            Kind = kind;
            Point = point;
            Code = string.IsNullOrEmpty(code) ? kind.ToString() : code;
            FailedRetries = failedRetries;
            CanRetrySave = RunErrorPolicy.CanRetrySave(kind);
            CanRetryBattle = kind == RunErrorKind.EmergencyStopped;
            CanReturnToTitle = RunErrorPolicy.CanReturnToTitle(kind, point);
            CanQuit = RunErrorPolicy.CanQuit(kind, point);
        }
    }

    /// <summary>오류별 허용 버튼 (RD-20 §11.2·§11.3). 표를 바꾸려면 공식 문서를 먼저 개정한다.</summary>
    public static class RunErrorPolicy
    {
        public static bool CanRetrySave(RunErrorKind kind) => kind == RunErrorKind.SaveFailed || kind == RunErrorKind.SettlementFailed;

        /// <summary>③④⑥은 확정된 결과가 사라지거나 다른 선택으로 바뀔 수 있어 재시도만 허용한다.</summary>
        public static bool KeepsConfirmedResultOnLeave(RunSavePoint point) =>
            point != RunSavePoint.VictoryReward && point != RunSavePoint.ConfirmEffect && point != RunSavePoint.EndRun;

        public static bool CanReturnToTitle(RunErrorKind kind, RunSavePoint? point) =>
            kind != RunErrorKind.CatalogUnreadable && (!point.HasValue || KeepsConfirmedResultOnLeave(point.Value));

        /// <summary>비상 중단은 전투 재시도와 타이틀로만 허용한다 (§11.3).</summary>
        public static bool CanQuit(RunErrorKind kind, RunSavePoint? point) =>
            kind == RunErrorKind.CatalogUnreadable || kind != RunErrorKind.EmergencyStopped && CanReturnToTitle(kind, point);
    }
}
