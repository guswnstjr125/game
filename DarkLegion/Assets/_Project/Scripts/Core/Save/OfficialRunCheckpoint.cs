using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>공식 런 체크포인트 저장·이어하기 결과 (IMP-047, `RD-19` §3·§9).</summary>
    public enum OfficialCheckpointStatus
    {
        Ok = 0,
        /// <summary>공식 체크포인트 파일이 없다.</summary>
        NoCheckpoint = 1,
        /// <summary>진행 중인 공식 런이 이미 있다. 새 런으로 덮지 않는다 (`RD-19` §3).</summary>
        ActiveRunExists = 2,
        /// <summary>정산 대기 런이다. 플레이 가능한 런으로 복원하지 않는다. 정산·복구는 IMP-048.</summary>
        SettlementPending = 3,
        /// <summary>파일을 읽을 수 없거나 형식이 손상됐다. 파일을 지우거나 고치지 않는다 (`RD-19` §9).</summary>
        CheckpointUnreadable = 4,
        /// <summary>레거시 RunSave v1/v2 형식이다. 변환하지 않는다 (`RD-19` §10).</summary>
        LegacyFormat = 5,
        /// <summary>지원하지 않는 SaveVersion이다.</summary>
        UnsupportedVersion = 6,
        /// <summary>형식은 맞지만 상태 검증(ID·칸 상태·정의 ID 등)이 복원을 거부했다.</summary>
        RestoreRejected = 7,
        /// <summary>이번 저장이 실패했다. 직전 정상본은 그대로이고, 같은 상태의 <see cref="OfficialRunCheckpointSession.RetrySave"/>만 허용한다.</summary>
        SaveFailed = 8,
        /// <summary>앞선 저장 실패가 해결되지 않아 다음 진행을 받지 않는다.</summary>
        SaveBlocked = 9,
        /// <summary>끝난 런이거나 정산 대기라 진행 입력을 받지 않는다.</summary>
        NotPlayable = 10,
        /// <summary>공식 흐름이 요청을 거부했다. 상태를 바꾸지 않았고 저장하지 않았다.</summary>
        ActionRejected = 11,
        InvalidRequest = 12,
        /// <summary>공식 런 시작이 거부됐다 (클래스 잠김, 정산 대기 등).</summary>
        StartRejected = 13,
        /// <summary>저장할 것이 없다 (저장 실패 상태가 아니다).</summary>
        NothingToRetry = 14
    }

    /// <summary>
    /// 공식 런 체크포인트 파일 (IMP-047, D-01). 레거시 <see cref="SaveFileStore.RunFileName"/>과 분리된 한 슬롯이며,
    /// <see cref="OfficialRunSave"/> v4 JSON만 읽고 쓴다 (IMP-049A `01` D-103). 이전 공식 런 파일 <see cref="PreviousVersionFileName"/>(v3)은 미지원 저장으로 분류하고 원문을 보존한다 (`01` D-104). 쓰기는 IMP-046 원자적 쓰기(<see cref="SaveFileStore.AtomicWrite"/>)를 그대로 쓴다.
    /// 레거시 파일을 읽거나 변환하지 않고, 손상 파일을 지우거나 초기화하지 않는다 (`RD-19` §9·§10).
    /// </summary>
    public sealed class OfficialRunCheckpointStore
    {
        public const string FileName = "official_run_v4.json";

        /// <summary>이전 공식 런 저장 v3 파일 이름. 읽어 복원하거나 변환·삭제하지 않는다 (`01` D-104, `RD-19` §10).</summary>
        public const string PreviousVersionFileName = "official_run_v3.json";

        private readonly string _directory;
        private readonly ISaveFileSystem _files;

        public OfficialRunCheckpointStore(string directory, ISaveFileSystem files = null)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("directory is required", nameof(directory));
            _directory = directory;
            _files = files ?? new PhysicalSaveFileSystem();
        }

        public string FilePath => Path.Combine(_directory, FileName);

        /// <summary>이전 공식 런 v3 파일 경로.</summary>
        public string PreviousVersionFilePath => Path.Combine(_directory, PreviousVersionFileName);

        public bool HasCheckpoint
        {
            get { lock (SaveFileStore.SaveWriteLock) return _files.Exists(FilePath); }
        }

        /// <summary>
        /// 체크포인트를 원자적으로 교체한다. <paramref name="expectedJson"/>은 이 호출자가 마지막으로 확인한 파일 내용이다 (없으면 null).
        /// 파일이 그와 다르면 오래된 체크포인트의 재확정이므로 쓰지 않는다 (CHECKPOINT_MISMATCH). 실패하면 기존 파일은 그대로다.
        /// 같은 쓰기 잠금 안에서, 최초 v4 생성이면 이전 v3 파일이 없을 때만 쓰고(PREVIOUS_VERSION_PRESENT, `01` D-104),
        /// 기존 v4 교체면 같은 RunId의 체크포인트만 쓴다(RUN_MISMATCH, `RD-19` §3 단일 런 슬롯) (IMP-049A FIX-01 F02).
        /// </summary>
        public bool TryReplace(string expectedJson, string json, OfficialProductCatalog official, out SaveFileStore.CheckpointDiagnostic failure)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            if (official == null) throw new ArgumentNullException(nameof(official));
            lock (SaveFileStore.SaveWriteLock)
            {
                string stage = "CompareCheckpoint";
                try
                {
                    bool exists = _files.Exists(FilePath);
                    string current = exists ? _files.ReadAllText(FilePath) : null;
                    if (!string.Equals(current, expectedJson, StringComparison.Ordinal))
                    {
                        failure = new SaveFileStore.CheckpointDiagnostic { Code = "CHECKPOINT_MISMATCH", Stage = stage };
                        return false;
                    }
                    if (current == null)
                    {
                        stage = "CheckPreviousVersion";
                        if (_files.Exists(PreviousVersionFilePath))
                        {
                            failure = new SaveFileStore.CheckpointDiagnostic { Code = "PREVIOUS_VERSION_PRESENT", Stage = stage };
                            return false;
                        }
                    }
                    else if (IsOtherRun(current, json, official))
                    {
                        failure = new SaveFileStore.CheckpointDiagnostic { Code = "RUN_MISMATCH", Stage = "CompareRun" };
                        return false;
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is ArgumentException)
                {
                    failure = new SaveFileStore.CheckpointDiagnostic { Code = "SAVE_READ_FAILED", Stage = stage, ExceptionType = ex.GetType().Name };
                    return false;
                }
                return SaveFileStore.AtomicWrite(_files, _directory, FilePath, () => json, contents => ValidateContents(contents, official), out failure);
            }
        }

        /// <summary>
        /// 파일을 읽어 공식 v4 체크포인트로 분류한다. 파일을 바꾸지 않는다.
        /// v4 파일이 없고 이전 v3 파일이 있으면 <see cref="OfficialCheckpointStatus.UnsupportedVersion"/>이다: 그 런을 없는 것으로 보고 새 런을 열지 않는다 (`01` D-104).
        /// </summary>
        public OfficialCheckpointStatus TryLoad(OfficialProductCatalog official, out OfficialRunSaveDTO dto, out string json, out string error)
        {
            if (official == null) throw new ArgumentNullException(nameof(official));
            dto = null;
            json = null;
            error = null;
            lock (SaveFileStore.SaveWriteLock)
            {
                try
                {
                    if (!_files.Exists(FilePath))
                    {
                        if (!_files.Exists(PreviousVersionFilePath)) return OfficialCheckpointStatus.NoCheckpoint;
                        error = PreviousVersionFileName + " is an unsupported official run save (v3); it is kept and not converted";
                        return OfficialCheckpointStatus.UnsupportedVersion;
                    }
                    json = _files.ReadAllText(FilePath);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is ArgumentException || ex is FormatException)
                {
                    error = ex.GetType().Name;
                    return OfficialCheckpointStatus.CheckpointUnreadable;
                }
            }
            return Classify(json, official, out dto, out error);
        }

        /// <summary>앱 시작 시 이 경로의 미확정 임시 파일만 정리한다. 확정 파일과 레거시 파일은 건드리지 않는다.</summary>
        public void CleanupTemporaryFiles()
        {
            lock (SaveFileStore.SaveWriteLock)
            {
                foreach (string path in _files.GetFiles(_directory, "*.tmp"))
                    if (SaveFileStore.IsSaveTemporaryFile(Path.GetFileName(path), FileName))
                        SaveFileStore.TryDelete(_files, path);
            }
        }

        /// <summary>
        /// 실제 디스크의 공식 프로필 v3 파일에 일치하는 영수증(RunId·Outcome·EndNodeId·Performance)이 저장됐는지
        /// 같은 <see cref="SaveFileStore.SaveWriteLock"/> 안에서 확인한 뒤에만 정산 대기(SettlementPending) 공식 런 파일을 제거한다 (IMP-048 FIX-01).
        /// 공식 런 저장 v4 스키마를 바꾸지 않으며, 파일이 이미 없으면 멱등 성공이다.
        /// expectedJson 누락·불일치, 프로필 미반영 또는 불일치 시 런 파일을 보존하고 거부한다.
        /// </summary>
        internal bool TryFinalizeSettledRun(
            string expectedJson,
            RunSettlementTarget verifiedTarget,
            OfficialProfileFileStore profileStore,
            OfficialProductCatalog official,
            out SaveFileStore.CheckpointDiagnostic failure)
        {
            failure = null;
            if (string.IsNullOrWhiteSpace(expectedJson) || verifiedTarget == null || profileStore == null || official == null)
            {
                failure = new SaveFileStore.CheckpointDiagnostic { Code = "INVALID_FINALIZE_REQUEST", Stage = "VerifySettledRun" };
                return false;
            }
            lock (SaveFileStore.SaveWriteLock)
            {
                string stage = "VerifyProfileReceipt";
                try
                {
                    if (profileStore.TryLoad(out var persistedProfile, out _, out _) != OfficialProfileStoreStatus.Ok
                        || persistedProfile == null
                        || !persistedProfile.TryGetApplied(verifiedTarget.Key, out var persistedApplied)
                        || persistedApplied == null)
                    {
                        failure = new SaveFileStore.CheckpointDiagnostic { Code = "PROFILE_RECEIPT_NOT_PERSISTED", Stage = stage };
                        return false;
                    }
                    if (!persistedApplied.Performance.Equals(verifiedTarget.RecordDiff.Performance))
                    {
                        failure = new SaveFileStore.CheckpointDiagnostic { Code = "PROFILE_RECEIPT_MISMATCH", Stage = stage };
                        return false;
                    }

                    stage = "VerifySettledRun";
                    if (!_files.Exists(FilePath)) return true;
                    string current = _files.ReadAllText(FilePath);
                    if (!string.Equals(current, expectedJson, StringComparison.Ordinal))
                    {
                        failure = new SaveFileStore.CheckpointDiagnostic { Code = "CHECKPOINT_MISMATCH", Stage = stage };
                        return false;
                    }
                    if (Classify(current, official, out var dto, out _) != OfficialCheckpointStatus.Ok
                        || dto.Phase != OfficialRunSavePhase.SettlementPending
                        || dto.Settlement == null
                        || !string.Equals(dto.RunId, verifiedTarget.Key.RunId, StringComparison.Ordinal)
                        || !string.Equals(dto.Settlement.RunId, verifiedTarget.Key.RunId, StringComparison.Ordinal)
                        || dto.Settlement.Outcome != verifiedTarget.Key.Outcome
                        || !string.Equals(dto.Settlement.EndNodeId, verifiedTarget.Key.EndNodeId, StringComparison.Ordinal))
                    {
                        failure = new SaveFileStore.CheckpointDiagnostic { Code = "NOT_SETTLEMENT_PENDING", Stage = stage };
                        return false;
                    }
                    var settlementPerf = new RunSettlementPerformance(
                        dto.Settlement.CompletedNodeIds.Count,
                        dto.Settlement.ActivePlayMilliseconds,
                        dto.Settlement.EnemyKillCount,
                        dto.Settlement.BossKills.Count);
                    if (!settlementPerf.Equals(verifiedTarget.RecordDiff.Performance))
                    {
                        failure = new SaveFileStore.CheckpointDiagnostic { Code = "SETTLEMENT_PERFORMANCE_MISMATCH", Stage = stage };
                        return false;
                    }
                    stage = "DeleteSettledRun";
                    _files.Delete(FilePath);
                    return true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is ArgumentException || ex is FormatException)
                {
                    failure = new SaveFileStore.CheckpointDiagnostic { Code = "RUN_FINALIZE_FAILED", Stage = stage, ExceptionType = ex.GetType().Name };
                    return false;
                }
            }
        }

        internal static OfficialCheckpointStatus Classify(string json, OfficialProductCatalog official, out OfficialRunSaveDTO dto, out string error)
        {
            dto = null;
            error = null;
            object parsed;
            try { parsed = Json.ParseExactIntegers(json); }
            catch (FormatException ex) { error = ex.Message; return OfficialCheckpointStatus.CheckpointUnreadable; }
            var root = parsed as Dictionary<string, object>;
            if (root == null || !root.TryGetValue("SaveVersion", out object raw) || !TryInt(raw, out long version))
            {
                error = "SaveVersion is missing";
                return OfficialCheckpointStatus.CheckpointUnreadable;
            }
            if (version == 1 || version == 2)
            {
                error = "legacy RunSave v" + version.ToString(CultureInfo.InvariantCulture) + " is not converted";
                return OfficialCheckpointStatus.LegacyFormat;
            }
            if (version != OfficialRunSave.CurrentVersion)
            {
                error = "unsupported SaveVersion " + version.ToString(CultureInfo.InvariantCulture);
                return OfficialCheckpointStatus.UnsupportedVersion;
            }
            if (!OfficialRunSave.TryFromJson(json, out var read, out error)) return OfficialCheckpointStatus.CheckpointUnreadable;
            if (!OfficialRunSave.Validate(read, official, out var errors))
            {
                error = string.Join("; ", errors);
                return OfficialCheckpointStatus.RestoreRejected;
            }
            dto = read;
            return OfficialCheckpointStatus.Ok;
        }

        private static bool TryInt(object raw, out long value)
        {
            switch (raw)
            {
                case int i: value = i; return true;
                case long l: value = l; return true;
                default: value = 0; return false;
            }
        }

        /// <summary>
        /// 두 체크포인트가 모두 유효하고 RunId가 다르면 true. 어느 한쪽이 유효하지 않으면 false를 돌려 원자적 쓰기의 기존 검증(<see cref="SaveFileStore.AtomicWrite"/>)이 거부하게 둔다.
        /// </summary>
        private static bool IsOtherRun(string current, string json, OfficialProductCatalog official)
        {
            try
            {
                return Classify(current, official, out var existing, out _) == OfficialCheckpointStatus.Ok
                    && Classify(json, official, out var next, out _) == OfficialCheckpointStatus.Ok
                    && !string.Equals(existing.RunId, next.RunId, StringComparison.Ordinal);
            }
            catch (Exception ex) when (ex is FormatException || ex is InvalidOperationException || ex is ArgumentException || ex is OverflowException)
            {
                return false;
            }
        }

        private static void ValidateContents(string contents, OfficialProductCatalog official)
        {
            if (Classify(contents, official, out _, out string error) != OfficialCheckpointStatus.Ok)
                throw new FormatException("official checkpoint rejected: " + error);
        }
    }

    /// <summary>
    /// 공식 MVP 런의 자동 체크포인트 세션 (IMP-047, `RD-19` §3·§5·§7·§9, `RD-11`, `RD-12`, `RD-13`).
    /// 공식 흐름 한 단계를 실행한 뒤 그 확정 상태를 <see cref="OfficialRunSave"/> v4로 저장하고, 저장이 끝나야 결과(후보·전투)를 돌려준다.
    /// <list type="bullet">
    /// <item>저장이 실패하면 직전 정상본이 남고 세션은 <see cref="IsSaveBlocked"/>가 된다. <see cref="RetrySave"/>가 같은 확정 상태를 다시 쓸 뿐 비용·보상·효과·난수를 다시 실행하지 않는다.</item>
    /// <item>전투는 진입 체크포인트만 저장한다. 다시 열면 새 전투 세션 ID로 같은 시드의 전투를 만든다. 전투 중간 상태는 저장하지 않는다.</item>
    /// <item>런이 끝나면 종료를 확정하고 정산 대상을 SettlementPending으로 저장한다. 실제 프로필 정산은 IMP-048.</item>
    /// </list>
    /// UI·화면 전환·오류 안내는 IMP-057B/056A 책임이다.
    /// </summary>
    public sealed class OfficialRunCheckpointSession
    {
        private readonly OfficialRunCheckpointStore _store;
        private readonly OfficialProductCatalog _official;
        private readonly GameDataLoadResult _eventData;
        private string _savedJson;
        private bool _blocked;
        private bool _settledFinalized;
        private string _pendingJson;
        private OfficialRunSavePhase _pendingPhase;
        private OfficialRunSavePhase? _pendingRequested;

        internal string StoreFilePath => _store.FilePath;

        internal void MarkSettledAndFinalized()
        {
            _settledFinalized = true;
            _blocked = false;
            _pendingJson = null;
            _pendingRequested = null;
            CloseActiveBattle();
        }

        private OfficialRunCheckpointSession(OfficialRunCheckpointStore store, OfficialProductCatalog official, GameDataLoadResult eventData, RunState run)
        {
            _store = store;
            _official = official;
            _eventData = eventData ?? new GameDataLoadResult();
            Run = run;
        }

        /// <summary>현재 런 상태. 저장 실패 중이면 확정됐지만 아직 저장되지 않은 상태다.</summary>
        public RunState Run { get; private set; }

        /// <summary>마지막으로 저장에 성공한 체크포인트의 단계.</summary>
        public OfficialRunSavePhase Phase { get; private set; }

        /// <summary>마지막으로 저장에 성공한 체크포인트 JSON (디스크 파일과 같다).</summary>
        public string SavedJson => _savedJson;

        public bool IsSaveBlocked => _blocked;

        public bool IsPlayable => !_settledFinalized && !IsSaveBlocked && Run != null && Run.Outcome == RunOutcome.InProgress && Phase != OfficialRunSavePhase.SettlementPending;

        /// <summary>마지막 저장 실패 진단. 성공하면 null.</summary>
        public SaveFileStore.CheckpointDiagnostic LastSaveFailure { get; private set; }

        /// <summary>공식 흐름이 거부했을 때 그 상태 값 (진단용).</summary>
        public string LastActionStatus { get; private set; }

        /// <summary>진입 체크포인트 저장에 성공한 뒤 열린 전투. 체크포인트로 돌아가면 null이다.</summary>
        public BattleContext ActiveBattle { get; private set; }

        // ===== 시작 · 이어하기 =====

        /// <summary>
        /// 새 공식 런을 시작하고 시작 체크포인트(Map)를 저장한다. 공식 체크포인트가 이미 있으면(진행 중·정산 대기·손상) 시작하지 않는다 (`RD-19` §3).
        /// 저장이 실패하면 <see cref="OfficialCheckpointStatus.SaveFailed"/>와 저장 대기 세션을 돌려준다. 이 세션은 <see cref="RetrySave"/>만 받는다.
        /// </summary>
        public static OfficialCheckpointStatus TryStartNew(
            OfficialRunCheckpointStore store,
            OfficialProductCatalog official,
            string runId,
            long seed,
            string classId,
            RunStartProfile profile,
            out OfficialRunCheckpointSession session,
            GameDataLoadResult eventData = null)
        {
            session = null;
            if (store == null || official == null || profile == null) return OfficialCheckpointStatus.InvalidRequest;
            // v4 체크포인트 또는 이전 v3 파일이 있으면 새 런으로 덮거나 우회하지 않는다 (`RD-19` §3·§10, `01` D-104)
            var existing = store.TryLoad(official, out var dto, out _, out _);
            if (existing == OfficialCheckpointStatus.Ok)
                return dto.Phase == OfficialRunSavePhase.SettlementPending ? OfficialCheckpointStatus.SettlementPending : OfficialCheckpointStatus.ActiveRunExists;
            if (existing != OfficialCheckpointStatus.NoCheckpoint) return existing;
            if (store.HasCheckpoint) return OfficialCheckpointStatus.ActiveRunExists;
            var started = official.TryStartOfficialRun(runId, seed, classId, profile, tutorialEnabled: false);
            if (!started.Started || started.Run == null) return OfficialCheckpointStatus.StartRejected;
            session = new OfficialRunCheckpointSession(store, official, eventData, started.Run);
            return session.Commit(OfficialRunSavePhase.Map);
        }

        /// <summary>
        /// 공식 체크포인트에서 이어한다. 정산 대기 런은 플레이 가능한 세션을 만들지 않고 <paramref name="settlementPending"/>으로 돌려준다 (IMP-048).
        /// 레거시·손상·미지원·검증 실패는 거부하며 파일을 바꾸지 않는다.
        /// </summary>
        public static OfficialCheckpointStatus TryResume(
            OfficialRunCheckpointStore store,
            OfficialProductCatalog official,
            out OfficialRunCheckpointSession session,
            out OfficialRunSaveDTO settlementPending,
            out string error,
            GameDataLoadResult eventData = null)
        {
            session = null;
            settlementPending = null;
            error = null;
            if (store == null || official == null) return OfficialCheckpointStatus.InvalidRequest;
            var status = store.TryLoad(official, out var dto, out string json, out error);
            if (status != OfficialCheckpointStatus.Ok) return status;
            if (dto.Phase == OfficialRunSavePhase.SettlementPending)
            {
                settlementPending = dto;
                return OfficialCheckpointStatus.SettlementPending;
            }
            if (!OfficialRunSave.TryRestore(dto, official, out var run, out var errors))
            {
                error = string.Join("; ", errors);
                return OfficialCheckpointStatus.RestoreRejected;
            }
            session = new OfficialRunCheckpointSession(store, official, eventData, run)
            {
                Phase = dto.Phase,
                _savedJson = json
            };
            return OfficialCheckpointStatus.Ok;
        }

        /// <summary>
        /// 저장 실패로 멈춘 같은 확정 상태를 다시 쓴다 (`RD-19` §9). 공식 흐름·난수·비용을 다시 실행하지 않는다.
        /// </summary>
        public OfficialCheckpointStatus RetrySave()
        {
            if (_settledFinalized) return OfficialCheckpointStatus.NotPlayable;
            if (!_blocked) return OfficialCheckpointStatus.NothingToRetry;
            // 캡처까지 끝난 같은 JSON을 다시 쓴다. 캡처 단계에서 멈췄으면 같은 런 상태를 다시 캡처할 뿐 흐름을 실행하지 않는다.
            if (_pendingJson == null) return Commit(_pendingRequested);
            DiscardExternalMutation();
            return Write(_pendingJson, _pendingPhase);
        }

        /// <summary>
        /// 저장 실패 중 <see cref="Run"/>을 직접 바꾼 경우(세션 밖 흐름 호출) 그 변경은 확정 상태가 아니다.
        /// 재시도 전에 메모리 상태를 저장 대기 중인 확정 JSON으로 되돌려, 다음 체크포인트에 섞여 저장되지 않게 한다 (CHECK-04).
        /// </summary>
        private void DiscardExternalMutation()
        {
            string current = null;
            try
            {
                var dto = OfficialRunSave.Capture(Run);
                dto.Phase = _pendingPhase;
                current = OfficialRunSave.ToJson(dto);
            }
            catch (Exception ex) when (ex is FormatException || ex is InvalidOperationException || ex is ArgumentException) { }
            if (string.Equals(current, _pendingJson, StringComparison.Ordinal)) return;
            if (OfficialRunSave.TryFromJson(_pendingJson, out var pending, out _) && OfficialRunSave.TryRestore(pending, _official, out var confirmed, out _))
            {
                CloseActiveBattle();
                Run = confirmed;
                LastActionStatus = "ExternalMutationDiscarded";
            }
        }

        /// <summary>저장이 끝난 현재 칸의 고정 전투 보상 후보. 저장 실패 중이면 공개하지 않는다.</summary>
        public bool TryGetRevealedReward(out FixedBattleReward offer)
        {
            offer = null;
            return !IsSaveBlocked && Run != null && Run.TryGetFixedBattleReward(Run.CurrentNodeId, out offer);
        }

        /// <summary>
        /// 마지막 정상 체크포인트로 돌아간다 (비상 중단·연출 중 종료, `RD-19` §3, `RD-02`). 패배가 아니며 진행 중 전투의 결과와 보상은 버린다.
        /// 저장 실패 중에는 쓰지 않는다 (같은 상태 재시도만 허용).
        /// </summary>
        public OfficialCheckpointStatus TryReturnToCheckpoint()
        {
            if (_settledFinalized) return OfficialCheckpointStatus.NotPlayable;
            if (IsSaveBlocked) return OfficialCheckpointStatus.SaveBlocked;
            if (_savedJson == null) return OfficialCheckpointStatus.NoCheckpoint;
            if (Phase == OfficialRunSavePhase.SettlementPending) return OfficialCheckpointStatus.NotPlayable;
            if (!OfficialRunSave.TryFromJson(_savedJson, out var dto, out string error)
                || !OfficialRunSave.TryRestore(dto, _official, out var run, out _))
            {
                LastActionStatus = error;
                return OfficialCheckpointStatus.RestoreRejected;
            }
            CloseActiveBattle();
            Run = run;
            return OfficialCheckpointStatus.Ok;
        }

        // ===== 전투 =====

        /// <summary>
        /// 현재 전투 칸(일반·정예·보스)의 공식 전투를 열고 진입 체크포인트(BattleEntry)를 저장한다. 저장에 성공해야 전투를 돌려준다.
        /// 진입마다 새 전투 세션 ID가 발급되고, 전투 시드는 노드 시드라 같은 체크포인트·같은 입력이면 같은 결과다 (`RD-19` §3·§5).
        /// </summary>
        public OfficialCheckpointStatus TryEnterBattle(out BattleContext battle)
        {
            battle = null;
            var gate = Gate();
            if (gate != OfficialCheckpointStatus.Ok) return gate;
            var kind = CurrentKind();
            if (!IsCombat(kind) || Run.IsNodeCompleted(Run.CurrentNodeId) || Run.TryGetFixedBattleReward(Run.CurrentNodeId, out _))
                return Reject("NotBattleNode");
            CloseActiveBattle();
            BattleContext started;
            try { started = RunBattle.StartOfficial(Run, _official); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is OfficialCombatDataException || ex is ArgumentException)
            {
                return Reject("BattleInitializationFailed:" + ex.GetType().Name);
            }
            var status = Commit(OfficialRunSavePhase.BattleEntry);
            if (status != OfficialCheckpointStatus.Ok)
            {
                CloseSessionQuietly(started);
                return status;
            }
            ActiveBattle = battle = started;
            return OfficialCheckpointStatus.Ok;
        }

        /// <summary>
        /// 영혼 감옥 강제 전투 대기 중인 이벤트 칸에서 특수 전투를 연다. 첫 진입 체크포인트는 이 세션의 저장으로 확보한다 (`RD-12` §8, IMP-076).
        /// </summary>
        public OfficialCheckpointStatus TryEnterSpecialEventBattle(SpecialEventBattleRequest request, out SpecialEventBattleStart start)
        {
            start = null;
            var gate = Gate();
            if (gate != OfficialCheckpointStatus.Ok) return gate;
            if (request == null) return OfficialCheckpointStatus.InvalidRequest;
            CloseActiveBattle();
            OfficialCheckpointStatus secured = OfficialCheckpointStatus.Ok;
            var result = SpecialEventBattle.TryStart(Run, _eventData, request,
                _ => (secured = Commit(OfficialRunSavePhase.BattleEntry)) == OfficialCheckpointStatus.Ok, out var started);
            if (result != SpecialEventBattleStatus.Started)
                return secured != OfficialCheckpointStatus.Ok ? secured : Reject(result.ToString());
            // 진입 뒤 상태(다음 전투 세션 번호)를 다시 저장해, 이 시도 뒤 중단돼도 같은 세션 ID를 재발급하지 않는다 (`RD-19` §5).
            var status = Commit(OfficialRunSavePhase.BattleEntry);
            if (status != OfficialCheckpointStatus.Ok) { CloseSessionQuietly(started.Battle); return status; }
            ActiveBattle = started.Battle;
            start = started;
            return OfficialCheckpointStatus.Ok;
        }

        /// <summary>현재 이벤트 칸의 확정된 강제 전투 정보로 특수 전투 진입을 요청한다.</summary>
        public OfficialCheckpointStatus TryEnterSpecialEventBattle(out SpecialEventBattleStart start)
        {
            start = null;
            var session = Run == null ? null : OfficialEventFlow.FindSession(Run, Run.CurrentNodeId);
            if (session == null) return Gate() != OfficialCheckpointStatus.Ok ? Gate() : Reject("EventNotEntered");
            return TryEnterSpecialEventBattle(new SpecialEventBattleRequest
            {
                RunId = Run.RunId,
                NodeId = Run.CurrentNodeId,
                Floor = Run.Floor,
                EventId = session.EventId,
                EncounterId = session.EncounterId,
                BattleExecutionId = session.BattleExecutionId
            }, out start);
        }

        /// <summary>
        /// 끝난 특수 이벤트 전투를 이벤트 전용 경로로 처리한다 (`RD-12` §8, IMP-076).
        /// 승리: <see cref="OfficialEventFlow.ApplySpecialBattleVictory(RunState, GameDataLoadResult, string, string, int?, bool, OfficialSpecialBattleResult, BattleContext)"/>로
        /// 체크포인트에 고정된 후보에서 카드를 고르거나 건너뛰어 보상을 1회 확정(효과 ①)하고 저장한다. 카드 선택이 없으면 상태를 바꾸지 않고 후보만 돌려준다.
        /// 확정이 거부되면 전투 정산도 되돌리고(진입 체크포인트) 진행을 허용하지 않는다. 패배: 종료를 확정하고 SettlementPending을 저장한다.
        /// </summary>
        public OfficialCheckpointStatus TryFinishSpecialEventBattle(BattleContext battle, int? cardIndex, bool skipCard, out OfficialEventResult result)
        {
            result = null;
            var gate = Gate();
            if (gate != OfficialCheckpointStatus.Ok) return gate;
            if (battle == null || !ReferenceEquals(battle, ActiveBattle) || !OfficialEventFlow.IsSpecialBattleSession(Run, battle))
                return OfficialCheckpointStatus.InvalidRequest;
            if (battle.IsAbandoned || battle.Queue.EmergencyStopped || battle.Outcome == BattleOutcome.EmergencyStopped)
                return Reject("EmergencyStopped");
            if (battle.Outcome != BattleOutcome.Victory && battle.Outcome != BattleOutcome.Defeat) return Reject("BattleNotEnded");
            var session = OfficialEventFlow.FindSession(Run, Run.CurrentNodeId);
            if (session == null || session.SpecialCheckpoint == null) return Reject("NoSpecialCheckpoint");

            if (battle.Outcome == BattleOutcome.Victory && !skipCard && !cardIndex.HasValue)
            {
                // 카드 선택 대기: 확정 전 상태라 저장하지 않는다. 후보는 진입 체크포인트에 고정된 목록이다.
                result = new OfficialEventResult
                {
                    Ok = true,
                    EventId = session.EventId,
                    Generation = session.Generation,
                    NeedsCardChoice = true,
                    CardChoices = new List<string>(session.SpecialCheckpoint.VictoryCards),
                    EncounterId = session.EncounterId,
                    BattleExecutionId = session.BattleExecutionId
                };
                return Reject("CardChoiceRequired");
            }

            RunBattle.Finish(Run, battle);
            if (battle.Outcome == BattleOutcome.Defeat)
            {
                ActiveBattle = null;
                return Commit(null);
            }
            var applied = OfficialEventFlow.ApplySpecialBattleVictory(Run, _eventData, Run.RunId, Run.CurrentNodeId, cardIndex, skipCard,
                new OfficialSpecialBattleResult
                {
                    RunId = Run.RunId,
                    NodeId = Run.CurrentNodeId,
                    EncounterId = session.EncounterId,
                    ExecutionId = session.BattleExecutionId,
                    Outcome = OfficialSpecialBattleOutcome.Victory
                }, battle);
            if (applied == null || !applied.Ok)
            {
                string reason = "SpecialRewardRejected:" + (applied?.Reason ?? "null");
                TryReturnToCheckpoint();
                return Reject(reason);
            }
            ActiveBattle = null;
            var status = Commit(null);
            if (status == OfficialCheckpointStatus.Ok) result = applied;
            return status;
        }

        /// <summary>
        /// 끝난 전투를 런에 정산하고 다음 체크포인트를 저장한다.
        /// 승리: 보상 후보를 고정하고 RewardPending 저장 뒤에 <paramref name="offer"/>를 돌려준다. 5층 최종 보스 승리는 보상 없이 효과 ①만 남는다.
        /// 패배: 종료를 확정하고 SettlementPending을 저장한다. 비상 중단은 <see cref="TryReturnToCheckpoint"/>로 처리한다.
        /// </summary>
        public OfficialCheckpointStatus TryFinishBattle(BattleContext battle, out FixedBattleReward offer)
        {
            offer = null;
            var gate = Gate();
            if (gate != OfficialCheckpointStatus.Ok) return gate;
            if (battle == null || !ReferenceEquals(battle, ActiveBattle)) return OfficialCheckpointStatus.InvalidRequest;
            if (battle.IsAbandoned || battle.Queue.EmergencyStopped || battle.Outcome == BattleOutcome.EmergencyStopped)
                return Reject("EmergencyStopped");
            if (battle.Outcome != BattleOutcome.Victory && battle.Outcome != BattleOutcome.Defeat) return Reject("BattleNotEnded");
            // 특수 이벤트 전투는 일반 전투 보상 경로를 쓰지 않는다 (`RD-12` §8): TryFinishSpecialEventBattle
            if (OfficialEventFlow.IsSpecialBattleSession(Run, battle)) return Reject("SpecialEventBattle");

            var kind = CurrentKind();
            RunBattle.Finish(Run, battle);
            ActiveBattle = null;
            FixedBattleReward generated = null;
            if (Run.Outcome == RunOutcome.InProgress && battle.Outcome == BattleOutcome.Victory && !Run.HasConfirmedNodeEffect(Run.CurrentNodeId)
                && !BattleRewards.TryGenerateOrGetFromSettledBattle(Run, battle, RewardKindOf(kind), _official.RewardCards, _official.Relics, out generated, out var rs))
            {
                // 보상 생성이 거부되면 승리를 정상 종료로 처리하지 않는다: 진입 체크포인트로 되돌리고 진행을 허용하지 않는다
                string reason = "RewardRejected:" + rs;
                TryReturnToCheckpoint();
                return Reject(reason);
            }
            var status = Commit(generated != null ? OfficialRunSavePhase.RewardPending : (OfficialRunSavePhase?)null);
            if (status == OfficialCheckpointStatus.Ok) offer = generated;
            return status;
        }

        /// <summary>전투 중 런 포기 (`RD-05` §13.6). 종료를 확정하고 SettlementPending을 저장한다.</summary>
        public OfficialCheckpointStatus TryForfeit()
        {
            var gate = Gate();
            if (gate != OfficialCheckpointStatus.Ok) return gate;
            if (ActiveBattle != null && !ActiveBattle.IsSessionClosed)
            {
                if (RunBattle.Forfeit(Run, ActiveBattle) != BattleAbandonStatus.Accepted) return Reject("BattleForfeitRejected");
                ActiveBattle = null;
            }
            else RunFlow.Forfeit(Run);
            return Commit(null);
        }

        // ===== 보상 · 노드 완료 =====

        /// <summary>고정된 전투 보상을 확정한다(효과 ①). 저장 뒤에도 노드는 완료하지 않는다 (②는 <see cref="TryCompleteNode"/>).</summary>
        public OfficialCheckpointStatus TryConfirmReward(int? cardIndex)
        {
            var gate = Gate();
            if (gate != OfficialCheckpointStatus.Ok) return gate;
            if (!Run.TryGetFixedBattleReward(Run.CurrentNodeId, out var offer) || offer.Confirmed) return Reject("NoPendingReward");
            return Act(() => BattleRewards.TryConfirm(Run, Run.RunId, offer, cardIndex, _official.Relics, out var s) ? null : s.ToString());
        }

        /// <summary>
        /// 효과 ①이 확정된 현재 칸을 완료한다(②). 층 이동·층 회복·버프 정리·5층 최종 승리는 기존 <see cref="RunProgression.TryCompleteNode"/>가 한 번만 한다.
        /// </summary>
        public OfficialCheckpointStatus TryCompleteNode(out NodeCompletionResult result)
        {
            result = null;
            var gate = Gate();
            if (gate != OfficialCheckpointStatus.Ok) return gate;
            NodeCompletionResult done = null;
            var status = Act(() => RunProgression.TryCompleteNode(Run, Run.RunId, Run.CurrentNodeId, out done) ? null : done.Status.ToString());
            if (status == OfficialCheckpointStatus.Ok) result = done;
            return status;
        }

        // ===== 상점 =====

        public OfficialCheckpointStatus TryEnterShop(out OfficialShopVisit visit)
        {
            visit = null;
            OfficialShopVisit entered = null;
            var status = GatedAct(() => OfficialShopFlow.TryEnterOrGetVisit(Run, Run.RunId, Run.CurrentNodeId, _official.RewardCards, _official.Relics, out entered, out var s) ? null : s.ToString());
            if (status == OfficialCheckpointStatus.Ok) visit = entered;
            return status;
        }

        public OfficialCheckpointStatus TryBuyShopOffer(string offerId, out OfficialShopBuyResult result)
        {
            result = null;
            OfficialShopBuyResult bought = null;
            var status = GatedShopAct(visit => OfficialShopFlow.TryBuyOffer(Run, Run.RunId, Run.CurrentNodeId, visit.VisitId, visit.Generation, offerId, _official.Relics, out bought, out var s) ? null : s.ToString());
            if (status == OfficialCheckpointStatus.Ok) result = bought;
            return status;
        }

        public OfficialCheckpointStatus TryRefreshShop(out OfficialShopRefreshResult result)
        {
            result = null;
            OfficialShopRefreshResult refreshed = null;
            var status = GatedShopAct(visit => OfficialShopFlow.TryRefresh(Run, Run.RunId, Run.CurrentNodeId, visit.VisitId, visit.Generation, _official.RewardCards, _official.Relics, out refreshed, out var s) ? null : s.ToString());
            if (status == OfficialCheckpointStatus.Ok) result = refreshed;
            return status;
        }

        /// <summary>공식 카드 제거 거래. 마지막 카드 제거로 정상 패배가 확정되면 SettlementPending으로 저장한다.</summary>
        public OfficialCheckpointStatus TryRemoveShopCard(int cardInstanceId, out OfficialShopRemoveResult result, bool confirmLethalRemoval = false, int confirmationGeneration = 0)
        {
            result = null;
            OfficialShopRemoveResult removed = null;
            var status = GatedShopAct(visit => OfficialShopFlow.TryRemoveCard(Run, Run.RunId, Run.CurrentNodeId, visit.VisitId, cardInstanceId, out removed, out var s, confirmLethalRemoval, confirmationGeneration) ? null : s.ToString());
            // 마지막 카드 제거 확인 요청은 비용 확정 전 상태라 저장하지 않고, 확인에 필요한 세대만 돌려준다.
            if (status == OfficialCheckpointStatus.Ok || (removed != null && removed.NeedsLethalConfirmation)) result = removed;
            return status;
        }

        /// <summary>마지막 카드 제거 확인을 취소한다. 확정 전 상태라 저장하지 않으며, 규칙이 돌려주는 값은 언제나 거부(<c>Cancelled</c>)다.</summary>
        public OfficialCheckpointStatus TryCancelShopRemoval() => GatedShopAct(visit =>
        {
            OfficialShopFlow.TryCancelPendingRemoval(Run, Run.RunId, Run.CurrentNodeId, visit.VisitId, out var s);
            return s.ToString();
        });

        public OfficialCheckpointStatus TryLeaveShop() =>
            GatedShopAct(visit => OfficialShopFlow.TryLeaveShop(Run, Run.RunId, Run.CurrentNodeId, visit.VisitId, out var s) ? null : s.ToString());

        // ===== 휴식 =====

        public OfficialCheckpointStatus TryEnterRest(out OfficialRestSession session)
        {
            session = null;
            OfficialRestSession entered = null;
            var status = GatedAct(() => OfficialRestFlow.TryEnterOrGetSession(Run, Run.RunId, Run.CurrentNodeId, out entered, out var s) ? null : s.ToString());
            if (status == OfficialCheckpointStatus.Ok) session = entered;
            return status;
        }

        public OfficialCheckpointStatus TryRestHeal(out OfficialRestHealResult result)
        {
            result = null;
            OfficialRestHealResult healed = null;
            var status = GatedRestAct(rest => OfficialRestFlow.TryHeal(Run, Run.RunId, Run.CurrentNodeId, rest.SessionId, out healed, out var s) ? null : s.ToString());
            if (status == OfficialCheckpointStatus.Ok) result = healed;
            return status;
        }

        public OfficialCheckpointStatus TryRestAcquireBuff(string buffDefinitionId, out OfficialRestBuffResult result)
        {
            result = null;
            OfficialRestBuffResult acquired = null;
            var status = GatedRestAct(rest => OfficialRestFlow.TryAcquireBuff(Run, Run.RunId, Run.CurrentNodeId, rest.SessionId, buffDefinitionId, out acquired, out var s) ? null : s.ToString());
            if (status == OfficialCheckpointStatus.Ok) result = acquired;
            return status;
        }

        public OfficialCheckpointStatus TryRestPurifyFloorDebuff(int targetInstanceSequence, out OfficialRestPurifyResult result)
        {
            result = null;
            OfficialRestPurifyResult purified = null;
            var status = GatedRestAct(rest => OfficialRestFlow.TryPurifyFloorDebuff(Run, Run.RunId, Run.CurrentNodeId, rest.SessionId, targetInstanceSequence, out purified, out var s) ? null : s.ToString());
            if (status == OfficialCheckpointStatus.Ok) result = purified;
            return status;
        }

        // ===== 이벤트 =====

        public OfficialCheckpointStatus TryEnterEvent(out OfficialEventResult result) =>
            EventAct(() => OfficialEventFlow.Enter(Run, _eventData, Run.RunId, Run.CurrentNodeId), out result);

        /// <summary>이벤트 선택(중간 선택·치명 확인 대기·강제 전투 대기 포함)을 확정하고 그 상태를 저장한다.</summary>
        public OfficialCheckpointStatus TrySelectEvent(OfficialEventRequest request, out OfficialEventResult result)
        {
            result = null;
            if (request == null) return OfficialCheckpointStatus.InvalidRequest;
            return EventAct(() => OfficialEventFlow.Select(Run, _eventData, request), out result);
        }

        public OfficialCheckpointStatus TryConfirmEventLethal(int generation, out OfficialEventResult result) =>
            EventAct(() => OfficialEventFlow.ConfirmLethal(Run, _eventData, Run.RunId, Run.CurrentNodeId, generation), out result);

        public OfficialCheckpointStatus TryCancelEvent(out OfficialEventResult result) =>
            EventAct(() => OfficialEventFlow.Cancel(Run, _eventData, Run.RunId, Run.CurrentNodeId), out result);

        // ===== 내부 =====

        private OfficialCheckpointStatus EventAct(Func<OfficialEventResult> action, out OfficialEventResult result)
        {
            result = null;
            OfficialEventResult r = null;
            var status = GatedAct(() =>
            {
                r = action();
                return r != null && r.Ok ? null : (r?.Reason ?? "EventRejected");
            });
            if (status == OfficialCheckpointStatus.Ok || (status == OfficialCheckpointStatus.ActionRejected && r != null && r.NeedsLethalConfirm))
                result = r;
            return status;
        }

        private OfficialCheckpointStatus GatedShopAct(Func<OfficialShopVisit, string> action)
        {
            var gate = Gate();
            if (gate != OfficialCheckpointStatus.Ok) return gate;
            if (!Run.TryGetOfficialShopVisit(Run.CurrentNodeId, out var visit) || visit.Closed) return Reject("ShopNotOpen");
            return Act(() => action(visit));
        }

        private OfficialCheckpointStatus GatedRestAct(Func<OfficialRestSession, string> action)
        {
            var gate = Gate();
            if (gate != OfficialCheckpointStatus.Ok) return gate;
            if (!Run.TryGetOfficialRestSession(Run.CurrentNodeId, out var rest) || rest.Consumed) return Reject("RestNotOpen");
            return Act(() => action(rest));
        }

        private OfficialCheckpointStatus GatedAct(Func<string> action)
        {
            var gate = Gate();
            return gate != OfficialCheckpointStatus.Ok ? gate : Act(action);
        }

        /// <summary>공식 흐름 한 단계를 실행한다. 거부(오류 문자열)면 저장하지 않는다. 예외면 마지막 정상 체크포인트로 되돌린다.</summary>
        private OfficialCheckpointStatus Act(Func<string> action)
        {
            string rejected;
            try { rejected = action(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException || ex is FormatException || ex is KeyNotFoundException)
            {
                LastActionStatus = "ActionFailed:" + ex.GetType().Name;
                TryReturnToCheckpoint();
                return OfficialCheckpointStatus.ActionRejected;
            }
            if (rejected != null) return Reject(rejected);
            LastActionStatus = null;
            return Commit(null);
        }

        private OfficialCheckpointStatus Gate()
        {
            if (IsSaveBlocked) return OfficialCheckpointStatus.SaveBlocked;
            if (!IsPlayable) return OfficialCheckpointStatus.NotPlayable;
            return OfficialCheckpointStatus.Ok;
        }

        private OfficialCheckpointStatus Reject(string reason)
        {
            LastActionStatus = reason;
            return OfficialCheckpointStatus.ActionRejected;
        }

        /// <summary>
        /// 현재 런 상태를 캡처해 저장한다. 런이 끝났으면 종료를 확정(<see cref="RunEndFlow.TryConfirmEnd"/>)하고 SettlementPending으로 저장한다.
        /// 단계를 지정하지 않으면 현재 칸 상태와 맞는 단계를 고른다.
        /// </summary>
        private OfficialCheckpointStatus Commit(OfficialRunSavePhase? requested)
        {
            if (Run.Outcome != RunOutcome.InProgress)
            {
                var end = RunEndFlow.TryConfirmEnd(Run, Run.RunId, out _);
                if (end != RunEndStatus.Confirmed && end != RunEndStatus.AlreadyConfirmed)
                    return Block(requested, "END_CONFIRM_FAILED:" + end);
                requested = OfficialRunSavePhase.SettlementPending;
            }

            OfficialRunSaveDTO dto;
            try { dto = OfficialRunSave.Capture(Run); }
            catch (Exception ex) when (ex is FormatException || ex is InvalidOperationException || ex is ArgumentException)
            {
                return Block(requested, "CAPTURE_FAILED:" + ex.GetType().Name);
            }
            var phases = requested.HasValue ? new[] { requested.Value } : InferredPhases;
            IReadOnlyList<string> errors = null;
            foreach (var phase in phases)
            {
                dto.Phase = phase;
                if (OfficialRunSave.Validate(dto, _official, out errors))
                    return Write(OfficialRunSave.ToJson(dto), phase);
            }
            return Block(requested, "CAPTURE_INVALID: " + string.Join("; ", errors ?? Array.Empty<string>()));
        }

        /// <summary>
        /// 저장 단계 추론 순서. Map이 BattleEntry보다 먼저다: 전투 칸의 진입 체크포인트는 <see cref="TryEnterBattle"/>가 명시하고,
        /// 추론에서 BattleEntry가 되는 것은 Map이 거부되는 이벤트 강제 전투 대기뿐이다.
        /// </summary>
        private static readonly OfficialRunSavePhase[] InferredPhases =
        {
            OfficialRunSavePhase.RewardPending,
            OfficialRunSavePhase.ShopOpen,
            OfficialRunSavePhase.RestPending,
            OfficialRunSavePhase.EventPending,
            OfficialRunSavePhase.Map,
            OfficialRunSavePhase.BattleEntry
        };

        private OfficialCheckpointStatus Write(string json, OfficialRunSavePhase phase)
        {
            if (json == null) return OfficialCheckpointStatus.SaveFailed;
            if (_store.TryReplace(_savedJson, json, _official, out var failure))
            {
                _savedJson = json;
                Phase = phase;
                _blocked = false;
                _pendingJson = null;
                _pendingRequested = null;
                LastSaveFailure = null;
                return OfficialCheckpointStatus.Ok;
            }
            _blocked = true;
            _pendingJson = json;
            _pendingPhase = phase;
            LastSaveFailure = failure;
            return OfficialCheckpointStatus.SaveFailed;
        }

        /// <summary>캡처·종료 확정 단계에서 멈췄다: 쓸 JSON이 없으므로 진행만 막는다. 재시도는 같은 런 상태를 다시 캡처한다.</summary>
        private OfficialCheckpointStatus Block(OfficialRunSavePhase? requested, string code)
        {
            _blocked = true;
            _pendingJson = null;
            _pendingRequested = requested;
            LastSaveFailure = new SaveFileStore.CheckpointDiagnostic { Code = code, Stage = "Capture" };
            return OfficialCheckpointStatus.SaveFailed;
        }

        private NodeKind CurrentKind() => Run.Map.KindAt(Run.Floor, Run.Node);

        private static bool IsCombat(NodeKind kind) => kind == NodeKind.Battle || kind == NodeKind.Elite || kind == NodeKind.Boss;

        private static BattleRewardKind RewardKindOf(NodeKind kind) =>
            kind == NodeKind.Elite ? BattleRewardKind.Elite : kind == NodeKind.Boss ? BattleRewardKind.Boss : BattleRewardKind.Normal;

        private void CloseActiveBattle()
        {
            if (ActiveBattle != null) CloseSessionQuietly(ActiveBattle);
            ActiveBattle = null;
        }

        private static void CloseSessionQuietly(BattleContext battle)
        {
            if (battle == null || battle.IsSessionClosed) return;
            try { battle.CloseSession(); }
            catch (InvalidOperationException) { }
        }
    }
}
