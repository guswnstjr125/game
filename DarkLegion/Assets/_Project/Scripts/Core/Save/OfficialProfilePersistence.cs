using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace DarkLegion.Core
{
    /// <summary>공식 프로필 v3 파일 저장·읽기 결과 (IMP-048 D06, `RD-19` §9·§10).</summary>
    public enum OfficialProfileStoreStatus
    {
        Ok = 0,
        NotFound = 1,
        AlreadyExists = 2,
        Unreadable = 3,
        LegacyFormat = 4,
        UnsupportedVersion = 5,
        ValidationRejected = 6,
        SaveFailed = 7,
        /// <summary>디스크의 프로필 파일이 호출자가 마지막으로 확인한 내용과 달라 오래된 상태 덮어쓰기를 차단했다.</summary>
        StaleProfile = 8,
        InvalidRequest = 9
    }

    /// <summary>
    /// 공식 영구 프로필 파일 저장소 (IMP-048 D01·D06, `official_profile_v3.json`).
    /// - IMP-046 <see cref="SaveFileStore.AtomicWrite"/>와 <see cref="SaveFileStore.SaveWriteLock"/>을 재사용한다.
    /// - 레거시 `meta.json` 및 공식 프로필 v2와 분리되며 자동 변환·삭제·덮어쓰기를 하지 않는다.
    /// - 파일 읽기 실패·손상 시 신규 프로필로 대체하지 않으며, 명시적 <see cref="TryCreateNew"/>만 새 파일을 만든다.
    /// </summary>
    public sealed class OfficialProfileFileStore
    {
        public const string FileName = OfficialProfileSave.FileName;

        private readonly string _directory;
        private readonly ISaveFileSystem _files;

        public OfficialProfileFileStore(string directory, ISaveFileSystem files = null)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("directory is required", nameof(directory));
            _directory = directory;
            _files = files ?? new PhysicalSaveFileSystem();
        }

        public string FilePath => Path.Combine(_directory, FileName);

        public bool HasProfile
        {
            get { lock (SaveFileStore.SaveWriteLock) return _files.Exists(FilePath); }
        }

        /// <summary>공식 프로필 v3 파일을 읽고 검증·복원한다. 파일을 변경하거나 신규 생성하지 않는다.</summary>
        public OfficialProfileStoreStatus TryLoad(out PlayerProfileState state, out string json, out string error)
        {
            state = null;
            json = null;
            error = null;
            lock (SaveFileStore.SaveWriteLock)
            {
                try
                {
                    if (!_files.Exists(FilePath)) return OfficialProfileStoreStatus.NotFound;
                    json = _files.ReadAllText(FilePath);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is ArgumentException || ex is FormatException)
                {
                    error = ex.GetType().Name;
                    return OfficialProfileStoreStatus.Unreadable;
                }
            }
            return ClassifyAndRestore(json, out state, out error);
        }

        /// <summary>
        /// 유효한 신규 공식 프로필(NEC만 개방)을 명시적으로 생성·저장한다 (`RD-13` C01, D01·D06).
        /// 파일이 이미 존재하면(읽기 불가·손상 포함) 절대 덮어쓰지 않고 <see cref="OfficialProfileStoreStatus.AlreadyExists"/>를 반환한다.
        /// </summary>
        public OfficialProfileStoreStatus TryCreateNew(
            out PlayerProfileState state,
            out string savedJson,
            out SaveFileStore.CheckpointDiagnostic failure)
        {
            state = null;
            savedJson = null;
            failure = null;
            var fresh = PlayerProfileState.New();
            string candidateJson = OfficialProfileSave.ToJson(OfficialProfileSave.Capture(fresh));

            lock (SaveFileStore.SaveWriteLock)
            {
                try
                {
                    if (_files.Exists(FilePath))
                    {
                        failure = new SaveFileStore.CheckpointDiagnostic { Code = "PROFILE_ALREADY_EXISTS", Stage = "CheckExists" };
                        return OfficialProfileStoreStatus.AlreadyExists;
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is ArgumentException)
                {
                    failure = new SaveFileStore.CheckpointDiagnostic { Code = "PROFILE_CHECK_FAILED", Stage = "CheckExists", ExceptionType = ex.GetType().Name };
                    return OfficialProfileStoreStatus.SaveFailed;
                }

                if (!SaveFileStore.AtomicWrite(_files, _directory, FilePath, () => candidateJson, ValidateContents, out failure))
                    return OfficialProfileStoreStatus.SaveFailed;

                state = fresh;
                savedJson = candidateJson;
                return OfficialProfileStoreStatus.Ok;
            }
        }

        /// <summary>
        /// 기존 유효한 공식 프로필 v3 파일을 후보 프로필 상태로 원자적으로 갱신한다 (IMP-048 FIX-03).
        /// - <paramref name="expectedJson"/>이 비어 있으면 암묵적 신규 생성을 차단한다(<see cref="OfficialProfileStoreStatus.InvalidRequest"/>).
        /// - 기존 파일이 없거나(<see cref="OfficialProfileStoreStatus.NotFound"/>), 손상·v2·레거시·미지원 버전이면 덮어쓰지 않고 보존한다.
        /// - 기존 유효 파일이 <paramref name="expectedJson"/>과 다르면 <see cref="OfficialProfileStoreStatus.StaleProfile"/>로 거부한다.
        /// - 신규 생성은 <see cref="TryCreateNew"/> 또는 <see cref="TryCreateAndOpenNewProfile"/>만 허용한다.
        /// </summary>
        public OfficialProfileStoreStatus TrySave(
            string expectedJson,
            PlayerProfileState candidate,
            out string savedJson,
            out SaveFileStore.CheckpointDiagnostic failure)
        {
            savedJson = null;
            failure = null;
            if (candidate == null)
            {
                failure = new SaveFileStore.CheckpointDiagnostic { Code = "INVALID_PROFILE_STATE", Stage = "Validate" };
                return OfficialProfileStoreStatus.InvalidRequest;
            }
            if (string.IsNullOrWhiteSpace(expectedJson))
            {
                failure = new SaveFileStore.CheckpointDiagnostic { Code = "PROFILE_EXPECTED_REQUIRED", Stage = "CompareProfile" };
                return OfficialProfileStoreStatus.InvalidRequest;
            }

            string candidateJson;
            try
            {
                var dto = OfficialProfileSave.Capture(candidate);
                candidateJson = OfficialProfileSave.ToJson(dto);
            }
            catch (Exception ex) when (ex is OfficialProfileSaveFormatException || ex is FormatException || ex is OverflowException || ex is ArgumentException)
            {
                failure = new SaveFileStore.CheckpointDiagnostic { Code = "PROFILE_VALIDATION_FAILED", Stage = "Validate", ExceptionType = ex.GetType().Name };
                return OfficialProfileStoreStatus.ValidationRejected;
            }

            lock (SaveFileStore.SaveWriteLock)
            {
                string stage = "CompareProfile";
                try
                {
                    if (!_files.Exists(FilePath))
                    {
                        failure = new SaveFileStore.CheckpointDiagnostic { Code = "PROFILE_NOT_FOUND", Stage = stage };
                        return OfficialProfileStoreStatus.NotFound;
                    }
                    string current = _files.ReadAllText(FilePath);
                    var existingStatus = ClassifyAndRestore(current, out _, out _);
                    if (existingStatus != OfficialProfileStoreStatus.Ok)
                    {
                        failure = new SaveFileStore.CheckpointDiagnostic { Code = "PROFILE_EXISTING_INVALID", Stage = stage };
                        return existingStatus;
                    }
                    if (!string.Equals(current, expectedJson, StringComparison.Ordinal))
                    {
                        failure = new SaveFileStore.CheckpointDiagnostic { Code = "PROFILE_STALE_OVERWRITE", Stage = stage };
                        return OfficialProfileStoreStatus.StaleProfile;
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException || ex is ArgumentException || ex is FormatException)
                {
                    failure = new SaveFileStore.CheckpointDiagnostic { Code = "PROFILE_READ_FAILED", Stage = stage, ExceptionType = ex.GetType().Name };
                    return OfficialProfileStoreStatus.SaveFailed;
                }

                if (!SaveFileStore.AtomicWrite(_files, _directory, FilePath, () => candidateJson, ValidateContents, out failure))
                    return OfficialProfileStoreStatus.SaveFailed;

                savedJson = candidateJson;
                return OfficialProfileStoreStatus.Ok;
            }
        }

        /// <summary>
        /// 기존 공식 프로필 v3 파일을 복원해 영구 커밋 경계가 연결된 <see cref="PlayerProfile"/>을 연다 (D06).
        /// 커밋 실패 또는 오래된 상태 감지 시 메모리 <see cref="PlayerProfile.State"/>는 바뀌지 않는다.
        /// </summary>
        public OfficialProfileStoreStatus TryOpenProfile(out PlayerProfile profile, out string error)
        {
            profile = null;
            var status = TryLoad(out var state, out string loadedJson, out error);
            if (status != OfficialProfileStoreStatus.Ok) return status;
            profile = BindProfile(state, loadedJson);
            return OfficialProfileStoreStatus.Ok;
        }

        /// <summary>명시적으로 신규 공식 프로필 v3를 생성·저장하고 커밋 경계가 연결된 <see cref="PlayerProfile"/>을 연다.</summary>
        public OfficialProfileStoreStatus TryCreateAndOpenNewProfile(
            out PlayerProfile profile,
            out SaveFileStore.CheckpointDiagnostic failure)
        {
            profile = null;
            var status = TryCreateNew(out var state, out string savedJson, out failure);
            if (status != OfficialProfileStoreStatus.Ok) return status;
            profile = BindProfile(state, savedJson);
            return OfficialProfileStoreStatus.Ok;
        }

        /// <summary>이 경로의 미확정 프로필 임시 파일만 정리한다. 확정 파일과 레거시 파일은 건드리지 않는다.</summary>
        public void CleanupTemporaryFiles()
        {
            lock (SaveFileStore.SaveWriteLock)
            {
                foreach (string path in _files.GetFiles(_directory, "*.tmp"))
                    if (SaveFileStore.IsSaveTemporaryFile(Path.GetFileName(path), FileName))
                        SaveFileStore.TryDelete(_files, path);
            }
        }

        private PlayerProfile BindProfile(PlayerProfileState initialState, string initialJson)
        {
            string lastSavedJson = initialJson;
            return PlayerProfile.FromRestoredState(initialState, candidate =>
            {
                if (TrySave(lastSavedJson, candidate, out string nextJson, out _) != OfficialProfileStoreStatus.Ok)
                    return false;
                lastSavedJson = nextJson;
                return true;
            });
        }

        internal static OfficialProfileStoreStatus ClassifyAndRestore(string json, out PlayerProfileState state, out string error)
        {
            state = null;
            error = null;
            object parsed;
            try { parsed = Json.ParseExactIntegers(json); }
            catch (FormatException ex) { error = ex.Message; return OfficialProfileStoreStatus.Unreadable; }
            catch (OverflowException ex) { error = ex.Message; return OfficialProfileStoreStatus.Unreadable; }

            var root = parsed as Dictionary<string, object>;
            if (root == null)
            {
                error = "root is not a JSON object";
                return OfficialProfileStoreStatus.Unreadable;
            }
            if (!root.TryGetValue("SaveVersion", out object raw))
            {
                // 레거시 MetaSave v0는 SaveVersion 필드가 없다.
                if (root.ContainsKey("UnlockedClasses") || root.ContainsKey("Soul") || root.ContainsKey("Sigil"))
                {
                    error = "legacy MetaSave v0 is not converted";
                    return OfficialProfileStoreStatus.LegacyFormat;
                }
                error = "SaveVersion is missing";
                return OfficialProfileStoreStatus.Unreadable;
            }
            if (!(raw is long version))
            {
                error = "SaveVersion must be an integer";
                return OfficialProfileStoreStatus.Unreadable;
            }
            if (version == 0 || version == 1)
            {
                error = "legacy MetaSave v" + version.ToString(CultureInfo.InvariantCulture) + " is not converted";
                return OfficialProfileStoreStatus.LegacyFormat;
            }
            if (version != OfficialProfileSave.CurrentVersion)
            {
                error = "unsupported SaveVersion " + version.ToString(CultureInfo.InvariantCulture)
                    + " (expected " + OfficialProfileSave.CurrentVersion.ToString(CultureInfo.InvariantCulture) + ")";
                return OfficialProfileStoreStatus.UnsupportedVersion;
            }
            if (!OfficialProfileSave.TryFromJson(json, out var dto, out error))
                return OfficialProfileStoreStatus.ValidationRejected;
            if (!OfficialProfileSave.TryRestore(dto, out state, out var errors))
            {
                error = string.Join("; ", errors);
                return OfficialProfileStoreStatus.ValidationRejected;
            }
            return OfficialProfileStoreStatus.Ok;
        }

        private static void ValidateContents(string contents)
        {
            if (ClassifyAndRestore(contents, out _, out string error) != OfficialProfileStoreStatus.Ok)
                throw new FormatException("official profile v3 rejected: " + error);
        }
    }

    /// <summary>H01 공식 런 정산 및 중단 복구 결과 (IMP-048 D07·D08, `RD-19` §7 SAVE-P2).</summary>
    public enum OfficialSettlementRecoveryStatus
    {
        Settled = 0,
        NoPendingSettlement = 1,
        RunNotEnded = 2,
        RunCheckpointInvalid = 3,
        ProfileUnavailable = 4,
        ProfileSaveFailed = 5,
        RunFinalizeFailed = 6,
        /// <summary>기존 프로필 영수증과 종료 결과·노드·Performance가 상충한다. 재지급·보정 없이 거부한다.</summary>
        SettlementConflict = 7,
        InvalidRequest = 8
    }

    public sealed class OfficialSettlementRecoveryResult
    {
        public OfficialSettlementRecoveryStatus Status { get; }
        public RunSettlementReceipt Receipt { get; }
        public PlayerProfileState ProfileState { get; }
        /// <summary>프로필에 이미 반영돼 있던 최초 영수증을 재사용해 런 종료만 확정했다 (D08 프로필 저장 후 런 종료 전 중단 복구).</summary>
        public bool ReusedExistingProfileReceipt { get; }
        public string Error { get; }
        public SaveFileStore.CheckpointDiagnostic Failure { get; }

        internal OfficialSettlementRecoveryResult(
            OfficialSettlementRecoveryStatus status,
            RunSettlementReceipt receipt = null,
            PlayerProfileState profileState = null,
            bool reusedExistingProfileReceipt = false,
            string error = null,
            SaveFileStore.CheckpointDiagnostic failure = null)
        {
            Status = status;
            Receipt = receipt;
            ProfileState = profileState;
            ReusedExistingProfileReceipt = reusedExistingProfileReceipt;
            Error = error;
            Failure = failure;
        }
    }

    /// <summary>
    /// H01 공식 런 정산·중단 복구 및 새 런 시작 프로필 조회 경계 (IMP-048 D07·D08, `RD-19` §7 SAVE-P2).
    /// - 프로필 반영 여부는 메모리 플래그가 아니라 실제 저장된 공식 프로필 v3 파일의 영수증과 대조한다.
    /// - 이미 반영된 동일 정산은 최초 영수증을 재사용하고 재지급 없이 런 종료만 확정한다.
    /// - 동일 RunId의 종료 결과·종료 노드·Performance 불일치는 오류(<see cref="OfficialSettlementRecoveryStatus.SettlementConflict"/>)로 거부한다.
    /// - 저장 실패·파일 손상은 정상 패배로 처리하지 않으며, 미완료 정산 중 신규 런 시작을 차단한다.
    /// </summary>
    public static class OfficialSettlementRecovery
    {
        /// <summary>
        /// 디스크의 공식 런(`SettlementPending`)과 공식 프로필 v3 파일을 읽어 정산·복구를 1회 완료한다 (H01 3~10단계).
        /// </summary>
        public static OfficialSettlementRecoveryStatus TrySettlePendingFromFiles(
            OfficialRunCheckpointStore runStore,
            OfficialProfileFileStore profileStore,
            OfficialProductCatalog official,
            out OfficialSettlementRecoveryResult result,
            RunSettlementLedger ledger = null) =>
            SettlePending(runStore, profileStore, official, null, out result, ledger);

        /// <param name="expectedRunJson">
        /// 세션 정산이 이미 검증한 디스크 체크포인트 원문. 다시 읽은 원문이 이와 다르면(검증 뒤 외부 변경) 아무것도 바꾸지 않고
        /// <see cref="OfficialSettlementRecoveryStatus.SettlementConflict"/>로 거부한다 (IMP-049B TEST-19, H03 외부 변경 혼입 방지). null이면 비교하지 않는다.
        /// </param>
        private static OfficialSettlementRecoveryStatus SettlePending(
            OfficialRunCheckpointStore runStore,
            OfficialProfileFileStore profileStore,
            OfficialProductCatalog official,
            string expectedRunJson,
            out OfficialSettlementRecoveryResult result,
            RunSettlementLedger ledger)
        {
            if (runStore == null || profileStore == null || official == null)
            {
                result = new OfficialSettlementRecoveryResult(OfficialSettlementRecoveryStatus.InvalidRequest, error: "store or catalog is null");
                return result.Status;
            }

            // 1. 공식 런 체크포인트 읽기 및 검증
            var runStatus = runStore.TryLoad(official, out var runDto, out string runJson, out string runErr);
            if (runStatus == OfficialCheckpointStatus.NoCheckpoint)
            {
                result = new OfficialSettlementRecoveryResult(OfficialSettlementRecoveryStatus.NoPendingSettlement);
                return result.Status;
            }
            if (runStatus != OfficialCheckpointStatus.Ok)
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.RunCheckpointInvalid,
                    error: $"run checkpoint load failed ({runStatus}): {runErr}");
                return result.Status;
            }
            if (expectedRunJson != null && !string.Equals(runJson, expectedRunJson, StringComparison.Ordinal))
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.SettlementConflict,
                    error: "run checkpoint changed on disk after the session was verified");
                return result.Status;
            }
            if (runDto.Phase != OfficialRunSavePhase.SettlementPending || runDto.Outcome == RunOutcome.InProgress || runDto.Settlement == null)
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.RunNotEnded,
                    error: $"run is not SettlementPending (Phase={runDto.Phase}, Outcome={runDto.Outcome}, HasSettlement={runDto.Settlement != null})");
                return result.Status;
            }

            // 2. 디스크에서 복원한 정산 대상을 권위 데이터로 구성 (비용·보상·난수·실적 재실행 없음, IMP-048 FIX-04)
            if (!OfficialRunSave.TryRestore(runDto, official, out var run, out var restoreErrors))
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.RunCheckpointInvalid,
                    error: "run restore failed: " + string.Join("; ", restoreErrors));
                return result.Status;
            }
            var endStatus = RunEndFlow.TryConfirmEnd(run, run.RunId, out var endConf);
            if (endStatus != RunEndStatus.Confirmed && endStatus != RunEndStatus.AlreadyConfirmed)
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.RunCheckpointInvalid,
                    error: "run end confirm failed: " + endStatus);
                return result.Status;
            }
            var diskTarget = new RunSettlementTarget(run, endConf);
            var dtoPerf = new RunSettlementPerformance(
                runDto.Settlement.CompletedNodeIds.Count,
                runDto.Settlement.ActivePlayMilliseconds,
                runDto.Settlement.EnemyKillCount,
                runDto.Settlement.BossKills.Count);
            if (!string.Equals(diskTarget.Key.RunId, runDto.Settlement.RunId, StringComparison.Ordinal)
                || diskTarget.Key.Outcome != runDto.Settlement.Outcome
                || !string.Equals(diskTarget.Key.EndNodeId, runDto.Settlement.EndNodeId, StringComparison.Ordinal)
                || !diskTarget.RecordDiff.Performance.Equals(dtoPerf))
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.SettlementConflict,
                    error: "restored EndConfirmation does not match persisted Settlement target");
                return result.Status;
            }

            // 외부 메모리 Ledger가 전달된 경우 디스크 정산 대상과 RunId·Outcome·EndNodeId·Performance 일치를 검증한다 (FIX-04).
            RunSettlementReceipt existingLedgerReceipt = null;
            if (ledger != null)
            {
                if (ledger.TryGetReceipt(diskTarget.Key.RunId, out existingLedgerReceipt))
                {
                    if (!existingLedgerReceipt.Key.Equals(diskTarget.Key)
                        || !existingLedgerReceipt.Performance.Equals(diskTarget.RecordDiff.Performance))
                    {
                        result = new OfficialSettlementRecoveryResult(
                            OfficialSettlementRecoveryStatus.SettlementConflict,
                            error: $"external ledger settled receipt conflicts with disk target for RunId '{diskTarget.Key.RunId}'");
                        return result.Status;
                    }
                }
                else if (ledger.HasPendingSettlement)
                {
                    var pending = ledger.PendingTarget;
                    if (pending == null
                        || !pending.Key.Equals(diskTarget.Key)
                        || !pending.RecordDiff.Performance.Equals(diskTarget.RecordDiff.Performance))
                    {
                        result = new OfficialSettlementRecoveryResult(
                            OfficialSettlementRecoveryStatus.SettlementConflict,
                            error: $"external ledger pending target conflicts with disk target for RunId '{diskTarget.Key.RunId}'");
                        return result.Status;
                    }
                }
            }

            // 3. 실제 공식 프로필 v3 파일 읽기 (메모리 Ledger·플래그만으로 판단하지 않음, 읽기 실패 시 신규 생성 금지)
            var profStatus = profileStore.TryLoad(out var profileState, out string profileJson, out string profileErr);
            if (profStatus != OfficialProfileStoreStatus.Ok)
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.ProfileUnavailable,
                    error: $"profile load failed ({profStatus}): {profileErr}");
                return result.Status;
            }

            // 4. 이미 프로필에 반영된 RunId인지 실제 영수증과 대조
            bool reusedExisting = false;
            PlayerProfileState finalProfileState;
            RunSettlementApplication application;

            if (profileState.IsRunSettled(diskTarget.Key.RunId))
            {
                if (!profileState.TryGetApplied(diskTarget.Key, out var existingApplied)
                    || existingApplied == null
                    || !existingApplied.Performance.Equals(diskTarget.RecordDiff.Performance))
                {
                    result = new OfficialSettlementRecoveryResult(
                        OfficialSettlementRecoveryStatus.SettlementConflict,
                        profileState: profileState,
                        error: $"conflicting persisted receipt for RunId '{diskTarget.Key.RunId}'");
                    return result.Status;
                }
                if (existingLedgerReceipt != null
                    && (!SequenceEqualsOrdinal(existingLedgerReceipt.NewUnlockIds, existingApplied.NewUnlockIds)
                        || !SequenceEqualsOrdinal(existingLedgerReceipt.NewAchievementIds, existingApplied.NewAchievementIds)))
                {
                    result = new OfficialSettlementRecoveryResult(
                        OfficialSettlementRecoveryStatus.SettlementConflict,
                        profileState: profileState,
                        error: $"external ledger receipt unlocks/achievements conflict with persisted profile for RunId '{diskTarget.Key.RunId}'");
                    return result.Status;
                }
                reusedExisting = true;
                finalProfileState = profileState;
                application = existingApplied;
            }
            else
            {
                // 5~6. 미반영 정산: 후보 프로필 상태 생성 후 단일 원자 저장 경계에 기록
                var candidate = profileState.Apply(diskTarget, out application);
                if (candidate == null || application == null)
                {
                    result = new OfficialSettlementRecoveryResult(
                        OfficialSettlementRecoveryStatus.SettlementConflict,
                        profileState: profileState,
                        error: $"profile rejected settlement target for RunId '{diskTarget.Key.RunId}'");
                    return result.Status;
                }

                var saveStatus = profileStore.TrySave(profileJson, candidate, out _, out var saveFail);
                if (saveStatus != OfficialProfileStoreStatus.Ok)
                {
                    result = new OfficialSettlementRecoveryResult(
                        OfficialSettlementRecoveryStatus.ProfileSaveFailed,
                        profileState: profileState,
                        error: $"profile save failed ({saveStatus})",
                        failure: saveFail);
                    return result.Status;
                }
                finalProfileState = candidate;
            }

            // 7~9. 실제 저장된 프로필 영수증을 SaveWriteLock 안에서 재검증한 뒤 공식 런 종료 확정 (FIX-01)
            if (!runStore.TryFinalizeSettledRun(runJson, diskTarget, profileStore, official, out var finFail))
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.RunFinalizeFailed,
                    profileState: finalProfileState,
                    reusedExistingProfileReceipt: reusedExisting,
                    error: "run finalize failed after profile persistence",
                    failure: finFail);
                return result.Status;
            }

            var receipt = new RunSettlementReceipt(diskTarget, application);
            if (ledger != null && !ledger.IsRunSettled(diskTarget.Key.RunId))
            {
                if (!ledger.HasPendingSettlement)
                    ledger.SetPending(diskTarget);
                ledger.Complete(receipt);
            }

            result = new OfficialSettlementRecoveryResult(
                OfficialSettlementRecoveryStatus.Settled,
                receipt: receipt,
                profileState: finalProfileState,
                reusedExistingProfileReceipt: reusedExisting);
            return result.Status;
        }

        /// <summary>
        /// 정상 종료 후 <see cref="OfficialRunSavePhase.SettlementPending"/>으로 저장된 체크포인트 세션을 정산 완료한다 (IMP-048 FIX-02).
        /// 전달된 세션의 Store 경로·RunId·마지막 확정 체크포인트 원문·정산 키·Performance가 실제 디스크 체크포인트와 정확히 일치해야 한다.
        /// 불일치 시 프로필 및 런 파일을 변경하지 않고 <see cref="OfficialSettlementRecoveryStatus.SettlementConflict"/>로 거부한다.
        /// </summary>
        public static OfficialSettlementRecoveryStatus TrySettleSession(
            OfficialRunCheckpointSession session,
            OfficialRunCheckpointStore runStore,
            OfficialProfileFileStore profileStore,
            OfficialProductCatalog official,
            out OfficialSettlementRecoveryResult result,
            RunSettlementLedger ledger = null)
        {
            if (session == null || runStore == null || profileStore == null || official == null)
            {
                result = new OfficialSettlementRecoveryResult(OfficialSettlementRecoveryStatus.InvalidRequest, error: "session, store, or catalog is null");
                return result.Status;
            }
            if (session.IsSaveBlocked)
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.RunCheckpointInvalid,
                    error: "run checkpoint save is blocked; retry run save before settling",
                    failure: session.LastSaveFailure);
                return result.Status;
            }
            if (session.Phase != OfficialRunSavePhase.SettlementPending || session.Run == null || string.IsNullOrWhiteSpace(session.SavedJson))
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.RunNotEnded,
                    error: $"session phase is {session.Phase}, not a persisted SettlementPending session");
                return result.Status;
            }
            if (!string.Equals(session.StoreFilePath, runStore.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.SettlementConflict,
                    error: "session belongs to a different checkpoint store");
                return result.Status;
            }

            var diskStatus = runStore.TryLoad(official, out var diskDto, out string diskJson, out string diskErr);
            if (diskStatus == OfficialCheckpointStatus.NoCheckpoint)
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.NoPendingSettlement,
                    error: "no checkpoint exists on disk for this session");
                return result.Status;
            }
            if (diskStatus != OfficialCheckpointStatus.Ok)
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.RunCheckpointInvalid,
                    error: $"disk checkpoint unreadable ({diskStatus}): {diskErr}");
                return result.Status;
            }
            if (diskDto.Phase != OfficialRunSavePhase.SettlementPending
                || diskDto.Settlement == null
                || !string.Equals(session.SavedJson, diskJson, StringComparison.Ordinal)
                || !string.Equals(session.Run.RunId, diskDto.RunId, StringComparison.Ordinal))
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.SettlementConflict,
                    error: "session checkpoint does not match persisted disk checkpoint");
                return result.Status;
            }
            var sessionEnd = session.Run.EndConfirmation;
            if (sessionEnd == null
                || !string.Equals(sessionEnd.SettlementKey.RunId, diskDto.Settlement.RunId, StringComparison.Ordinal)
                || sessionEnd.SettlementKey.Outcome != diskDto.Settlement.Outcome
                || !string.Equals(sessionEnd.SettlementKey.EndNodeId, diskDto.Settlement.EndNodeId, StringComparison.Ordinal))
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.SettlementConflict,
                    error: "session EndConfirmation does not match disk settlement key");
                return result.Status;
            }
            var sessionPerf = RunSettlementPerformance.FromSnapshot(sessionEnd.Snapshot);
            var diskPerf = new RunSettlementPerformance(
                diskDto.Settlement.CompletedNodeIds.Count,
                diskDto.Settlement.ActivePlayMilliseconds,
                diskDto.Settlement.EnemyKillCount,
                diskDto.Settlement.BossKills.Count);
            if (!sessionPerf.Equals(diskPerf))
            {
                result = new OfficialSettlementRecoveryResult(
                    OfficialSettlementRecoveryStatus.SettlementConflict,
                    error: "session Performance does not match disk settlement Performance");
                return result.Status;
            }

            // 검증한 원문으로만 정산한다: 다시 읽는 사이 디스크 대상이 바뀌면 다른 런을 이 세션 이름으로 처리하지 않는다 (IMP-049B TEST-19)
            var status = SettlePending(runStore, profileStore, official, diskJson, out result, ledger);
            if (status == OfficialSettlementRecoveryStatus.Settled)
                session.MarkSettledAndFinalized();
            return status;
        }

        private static bool SequenceEqualsOrdinal(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            return true;
        }

        /// <summary>
        /// 새 공식 런 시작 가능 여부 판단용 읽기 전용 <see cref="RunStartProfile"/>을 실제 파일에서 조회한다 (H01 10단계, TEST-14).
        /// 프로필 또는 런 파일이 손상·읽기 불가면 <see cref="RunStartProfile.Unavailable"/>을 반환해 신규 런을 차단한다.
        /// 런 파일이 <see cref="OfficialRunSavePhase.SettlementPending"/>이면 <see cref="RunStartProfile.HasPendingSettlement"/>가 true가 되어 신규 런을 차단한다.
        /// </summary>
        public static RunStartProfile ReadOfficialRunStartProfile(
            OfficialRunCheckpointStore runStore,
            OfficialProfileFileStore profileStore,
            OfficialProductCatalog official,
            RunSettlementLedger ledger = null)
        {
            if (runStore == null || profileStore == null || official == null)
                return RunStartProfile.Unavailable();
            if (profileStore.TryLoad(out var profileState, out _, out _) != OfficialProfileStoreStatus.Ok)
                return RunStartProfile.Unavailable();

            var runStatus = runStore.TryLoad(official, out var runDto, out _, out _);
            if (runStatus == OfficialCheckpointStatus.NoCheckpoint)
                return RunStartProfile.FromOfficialState(profileState, null, ledger);
            if (runStatus == OfficialCheckpointStatus.Ok)
                return RunStartProfile.FromOfficialState(profileState, runDto, ledger);
            return RunStartProfile.Unavailable();
        }
    }
}
