using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// 새 런 시작 판정 결과와 이유 키 (`RD-13` §2 C01: 화면은 개방 가능·조건 미달·후속 개발을 구분할 수 있는 이유 키를 받는다).
    /// <see cref="Started"/> 외의 값은 런·저장·난수·기록을 바꾸지 않은 거부다.
    /// </summary>
    public enum RunStartStatus
    {
        Started,
        /// <summary>프로필이나 런 슬롯을 읽을 수 없다. 읽기 실패를 신규 프로필로 대체하지 않는다 (C01).</summary>
        ProfileUnavailable,
        /// <summary>정산 대기 런이 있다. 새 런으로 덮어쓸 수 없다 (`RD-13` S02, `RD-19` §3).</summary>
        PendingSettlement,
        /// <summary>런 ID가 비어 있다.</summary>
        InvalidRunId,
        /// <summary>진행 중 슬롯 또는 정산 키로 이미 쓰인 런 ID다 (`RD-03` §4 새 실행 수명, S02 정산 키).</summary>
        RunIdInUse,
        /// <summary>클래스 정의가 없다.</summary>
        UnknownClass,
        /// <summary>정의는 있으나 현재 릴리스에서 플레이할 수 없다 (MVP의 NEU, C03).</summary>
        ClassNotPlayable,
        /// <summary>프로필의 개방 자격이 없다 (조건 미달).</summary>
        ClassLocked
    }

    public sealed class RunStartResult
    {
        public RunStartStatus Status { get; }
        /// <summary><see cref="RunStartStatus.Started"/>일 때만 새 런. 거부면 null.</summary>
        public RunState Run { get; }
        public bool Started => Status == RunStartStatus.Started;

        internal RunStartResult(RunStartStatus status, RunState run)
        {
            Status = status;
            Run = run;
        }
    }

    /// <summary>
    /// 런 시작에 필요한 프로필·런 슬롯 상태의 읽기 전용 스냅샷 (IMP-028 프로필 조회 인터페이스).
    /// 만든 뒤의 프로필 변경과 분리되며, 이 객체로는 프로필을 바꿀 수 없다. 해금 갱신은 IMP-034A, 정산 처리는 IMP-033A 책임이다.
    /// </summary>
    public sealed class RunStartProfile
    {
        private static readonly string[] None = new string[0];

        private readonly HashSet<string> _unlockedClasses;

        /// <summary>프로필과 런 슬롯을 모두 읽었다. false면 어떤 시작도 허용하지 않는다.</summary>
        public bool IsAvailable { get; }
        /// <summary>정산 대기(<see cref="RunSavePhase.SettlementPending"/>) 슬롯의 런 ID. 없거나 슬롯에 런 ID가 없으면 null.</summary>
        public string PendingSettlementRunId { get; }
        /// <summary>슬롯 단계가 정산 대기다. 런 ID 누락과 무관하게 단계로 판정한다.</summary>
        public bool HasPendingSettlement { get; }
        /// <summary>진행 중 슬롯의 런 ID. 없으면 null.</summary>
        public string ActiveRunId { get; }
        /// <summary>프로필에 정산이 반영된 마지막 런 ID (정산 키). 없으면 null.</summary>
        public string LastSettledRunId { get; }
        /// <summary>시작 시 런에 고정되는 카드 해금 스냅샷.</summary>
        public IReadOnlyList<string> UnlockedCards { get; }
        /// <summary>시작 시 런에 고정되는 유물 해금 스냅샷.</summary>
        public IReadOnlyList<string> UnlockedRelics { get; }

        private RunStartProfile(bool available, IEnumerable<string> unlockedClasses, bool hasPendingSettlement, string pendingSettlementRunId,
            string activeRunId, string lastSettledRunId, IEnumerable<string> unlockedCards, IEnumerable<string> unlockedRelics)
        {
            IsAvailable = available;
            _unlockedClasses = new HashSet<string>(unlockedClasses ?? None, StringComparer.Ordinal);
            HasPendingSettlement = hasPendingSettlement;
            PendingSettlementRunId = pendingSettlementRunId;
            ActiveRunId = activeRunId;
            LastSettledRunId = lastSettledRunId;
            UnlockedCards = Array.AsReadOnly((unlockedCards ?? None).ToArray());
            UnlockedRelics = Array.AsReadOnly((unlockedRelics ?? None).ToArray());
        }

        /// <summary>
        /// 프로필의 클래스 개방 기록을 조회한다 (`RD-13` C01: 신규 프로필은 NEC만). NEU 기록은 조건 달성 표시이며
        /// 플레이 가능 여부는 <see cref="ClassSelectionFlow.CheckStart"/>가 따로 판정한다 (C03).
        /// 조회할 수 없는 프로필은 어떤 클래스도 개방으로 보고하지 않는다.
        /// </summary>
        public bool IsClassUnlocked(string classId) =>
            IsAvailable && classId != null && (classId == "NEC" || _unlockedClasses.Contains(classId));

        /// <summary>메모리의 프로필과 (있으면) 런 슬롯에서 스냅샷을 만든다. 원본을 바꾸지 않는다.</summary>
        public static RunStartProfile FromMeta(MetaSaveDTO meta, SaveData runSlot = null)
        {
            if (meta == null) return Unavailable();
            bool pending = runSlot != null && runSlot.Phase == RunSavePhase.SettlementPending;
            return new RunStartProfile(true, meta.UnlockedClasses, pending,
                pending ? runSlot.RunId : null,
                runSlot != null && !pending ? runSlot.RunId : null,
                meta.LastSettledRunId,
                meta.UnlockedCards, meta.UnlockedRelics);
        }

        /// <summary>읽을 수 없는 프로필·슬롯. 모든 시작 요청을 <see cref="RunStartStatus.ProfileUnavailable"/>로 거부한다.</summary>
        public static RunStartProfile Unavailable() => new RunStartProfile(false, None, false, null, null, null, None, None);

        /// <summary>런 빌드용 분리 사본. 스냅샷의 해금 목록만 담는다.</summary>
        internal MetaSaveDTO DetachedUnlocks() => new MetaSaveDTO
        {
            UnlockedClasses = _unlockedClasses.OrderBy(id => id, StringComparer.Ordinal).ToList(),
            UnlockedCards = UnlockedCards.ToList(),
            UnlockedRelics = UnlockedRelics.ToList()
        };
    }
}
