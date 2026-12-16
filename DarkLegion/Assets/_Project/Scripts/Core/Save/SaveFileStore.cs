using System;
using System.IO;
using System.Linq;
using System.Text;

namespace DarkLegion.Core
{
    public sealed class UnsupportedRunSaveVersionException : InvalidOperationException
    {
        public int Version { get; }
        public UnsupportedRunSaveVersionException(int version) : base("unsupported run save version " + version) { Version = version; }
    }

    /// <summary>저장 동작을 테스트에서 교체할 수 있게 하는 파일 시스템 표면.</summary>
    public interface ISaveFileSystem
    {
        void CreateDirectory(string path);
        bool Exists(string path);
        string ReadAllText(string path);
        void WriteAllText(string path, string contents);
        void Move(string source, string destination);
        void Replace(string source, string destination);
        void Delete(string path);
        string[] GetFiles(string path, string pattern);
    }

    public sealed class PhysicalSaveFileSystem : ISaveFileSystem
    {
        public void CreateDirectory(string path) => Directory.CreateDirectory(path);
        public bool Exists(string path) => File.Exists(path);
        private static readonly UTF8Encoding SaveEncoding = new UTF8Encoding(false, true);

        public string ReadAllText(string path)
        {
            var bytes = File.ReadAllBytes(path);
            int start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            try { return SaveEncoding.GetString(bytes, start, bytes.Length - start); }
            catch (DecoderFallbackException ex) { throw new FormatException("invalid UTF-8 in save file", ex); }
        }
        public void WriteAllText(string path, string contents) => File.WriteAllText(path, contents, SaveEncoding);
        public void Move(string source, string destination) => File.Move(source, destination);
        public void Replace(string source, string destination) => File.Replace(source, destination, null);
        public void Delete(string path) => File.Delete(path);
        public string[] GetFiles(string path, string pattern) => Directory.Exists(path) ? Directory.GetFiles(path, pattern) : Array.Empty<string>();
    }

    /// <summary>
    /// 단일 런 슬롯 및 메타 파일. 파일을 같은 디렉터리의 임시 파일에 완전히 쓴 뒤 Move/Replace 한 번으로 확정한다.
    /// Unity 경로는 호출자가 persistentDataPath/SaveData를 전달한다 (UI 연결은 별도 작업).
    /// </summary>
    public sealed class SaveFileStore
    {
        public const string RunFileName = "save_slot_0.json";
        public const string MetaFileName = "meta.json";
        private readonly string _directory;
        private readonly ISaveFileSystem _files;
        public sealed class CheckpointDiagnostic
        {
            public string Code { get; internal set; }
            public string Stage { get; internal set; }
            public string ExceptionType { get; internal set; }
        }

        public CheckpointDiagnostic LastCheckpointDiagnostic { get; private set; }

        private void RecordCheckpointDiagnostic(string code, string stage, Exception exception = null)
        {
            LastCheckpointDiagnostic = new CheckpointDiagnostic { Code = code, Stage = stage, ExceptionType = exception?.GetType().Name };
        }

        private void ClearCheckpointDiagnostic() => LastCheckpointDiagnostic = null;

        public SaveFileStore(string directory, ISaveFileSystem files = null)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("directory is required", nameof(directory));
            _directory = directory;
            _files = files ?? new PhysicalSaveFileSystem();
        }

        public bool HasRunSlot => _files.Exists(Path.Combine(_directory, RunFileName));

        public void DeleteSettledRun()
        {
            lock (SaveWriteLock)
            {
                var run = LoadRun();
                if (run == null) return;
                if (run.Phase != RunSavePhase.SettlementPending || LoadMeta().LastSettledRunId != run.RunId)
                    throw new InvalidOperationException("정산된 런만 삭제할 수 있습니다.");
                _files.Delete(Path.Combine(_directory, RunFileName));
            }
        }

        /// <summary>D-85: 진행 중 슬롯을 새 런으로 교체한다. 정산과 메타 파일에는 손대지 않는다.</summary>
        public bool ReplaceActiveRun(SaveData expected, SaveData next)
        {
            if (expected == null || expected.Phase == RunSavePhase.SettlementPending ||
                next == null || next.Phase != RunSavePhase.Map || next.RunId == expected.RunId)
                return false;
            return ReplaceCheckpoint(expected, next);
        }

        public bool SaveRun(SaveData save) => SaveRun(save, out _);

        public bool SaveRun(SaveData save, out CheckpointDiagnostic failure) =>
            SaveFile(RunFileName, () => SaveJson.Write(save), ValidateRunFile, out failure);
        public SaveData LoadRun()
        {
            string path = Path.Combine(_directory, RunFileName);
            if (!_files.Exists(path)) return null;
            string json = _files.ReadAllText(path);
            var save = ReadRunFile(json);
            if (save.TutorialCompleted && !ReconcileTutorialCompletion(save)) throw new InvalidOperationException("tutorial meta reconciliation failed");
            return save;
        }
        public bool SaveMeta(MetaSaveDTO meta) => SaveMeta(meta, out _);

        public bool SaveMeta(MetaSaveDTO meta, out CheckpointDiagnostic failure) =>
            SaveFile(MetaFileName, () => MetaSaveJson.Write(meta), ValidateMetaFile, out failure);

        private static SaveData ReadRunFile(string json)
        {
            int version = SaveJson.ReadVersion(json);
            if (!RunSave.SupportsVersion(version)) throw new UnsupportedRunSaveVersionException(version);
            var save = SaveJson.Read(json);
            RunSave.Restore(save);
            return save;
        }

        private static void ValidateRunFile(string json) => ReadRunFile(json);

        private static void ValidateMetaFile(string json)
        {
            // 기존 v0 읽기 호환은 유지하되 파일을 새 버전으로 덮어쓰지 않는다.
            if (SaveJson.ReadVersion(json) == 0) throw new InvalidOperationException("legacy meta file is protected");
            MetaSaveJson.Read(json);
        }
        public MetaSaveDTO LoadMeta() => _files.Exists(Path.Combine(_directory, MetaFileName))
            ? MetaSaveJson.Read(_files.ReadAllText(Path.Combine(_directory, MetaFileName))) : MetaSaveDTO.New();

        /// <summary>메타 해금을 재화 차감과 같은 원자 저장으로 확정한다.</summary>
        public MetaUnlockResult PurchaseUnlockAndPersist(string unlockId)
        {
            lock (SaveWriteLock)
            {
                MetaSaveDTO meta;
                try { meta = LoadMeta(); }
                catch (InvalidOperationException) { return MetaUnlockResult.SaveFailed; }
                catch (FormatException) { return MetaUnlockResult.SaveFailed; }
                var result = MetaProgression.PurchaseUnlock(meta, unlockId);
                if (result != MetaUnlockResult.Purchased) return result;
                return SaveMeta(meta) ? MetaUnlockResult.Purchased : MetaUnlockResult.SaveFailed;
            }
        }

        /// <summary>종료한 5층 런의 고정 정산을 만든다. 정산 대기 저장 뒤 ApplySettlement로 한 번만 반영한다.</summary>
        /// <summary>
        /// 런 시작용 프로필 조회 (IMP-028). 프로필과 런 슬롯을 읽기만 하고 쓰지 않는다 (튜토리얼 보정·정산 완료·삭제 없음).
        /// 메타 파일이 없으면 신규 프로필이다. 어느 파일이든 읽을 수 없으면 신규 프로필로 대체하지 않고
        /// <see cref="RunStartProfile.Unavailable"/>을 돌려준다 (`RD-13` C01).
        /// </summary>
        public RunStartProfile ReadRunStartProfile()
        {
            try
            {
                var meta = LoadMeta();
                string runPath = Path.Combine(_directory, RunFileName);
                var slot = _files.Exists(runPath) ? ReadRunFile(_files.ReadAllText(runPath)) : null;
                return RunStartProfile.FromMeta(meta, slot);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is FormatException || ex is ArgumentException
                || ex is OverflowException || ex is InvalidCastException || ex is System.Collections.Generic.KeyNotFoundException
                || ex is IOException || ex is UnauthorizedAccessException)
            {
                return RunStartProfile.Unavailable();
            }
        }

        public SettlementPendingDTO CreateSettlement(RunState run) => MetaProgression.CreateSettlement(run, LoadMeta());

        /// <summary>`14` §3: 복구한 런에서 안내 전투 완료가 확인되면 전역 플래그를 멱등 반영한다.</summary>
        public bool ReconcileTutorialCompletion(SaveData runSave)
        {
            if (runSave == null) return false;
            if (!runSave.TutorialCompleted) return true;
            MetaSaveDTO meta;
            try { meta = LoadMeta(); }
            catch (InvalidOperationException) { return false; }
            catch (FormatException) { return false; }
            if (meta.TutorialDone) return true;
            meta.TutorialDone = true;
            return SaveMeta(meta);
        }

        /// <summary>
        /// D-67: 확정 전 런을 별도 복원본에서 변경해 다음 상태를 만든 뒤 슬롯을 한 번 교체한다.
        /// 쓰기 실패 시 기존 RewardPending 슬롯을 유지하므로 재시작해도 지급이 중복되지 않는다.
        /// </summary>
        public bool ConfirmRewardAndPersist(SaveData pendingSave, int? cardIndex, int? relicIndex, SettlementPendingDTO settlement = null)
        {
            if (pendingSave == null || pendingSave.Phase != RunSavePhase.RewardPending || pendingSave.Reward?.Event != null) return false;
            RunState run;
            try { run = RunSave.Restore(pendingSave); }
            catch (InvalidOperationException) { return false; }
            var reward = RunSave.RestoreReward(pendingSave.Reward);
            string targetNodeId = string.IsNullOrWhiteSpace(reward.NodeId) ? run.CurrentNodeId : reward.NodeId;
            if (!string.Equals(targetNodeId, run.CurrentNodeId, StringComparison.Ordinal)) return false;
            if (!RewardFlow.Confirm(run, reward, cardIndex, relicIndex)) return false;
            if (!RunProgression.TryCompleteNode(run, run.RunId, targetNodeId, out _)) return false;
            SaveData next;
            if (run.Outcome == RunOutcome.InProgress) next = RunSave.Capture(run, RunSavePhase.Map);
            else
            {
                if (settlement == null) return false;
                try { next = RunSave.CaptureSettlement(run, settlement); }
                catch (InvalidOperationException) { return false; }
            }
            return ReplaceCheckpoint(pendingSave, next);
        }

        public bool SaveEventResult(RunState run, EventPendingDTO result, SettlementPendingDTO settlement = null)
        {
            if (run == null || result == null) return false;
            if (run.Outcome != RunOutcome.InProgress)
            {
                if (settlement == null) return false;
                try { return SaveRun(RunSave.CaptureSettlement(run, settlement)); }
                catch (InvalidOperationException) { return false; }
            }
            try { return SaveRun(RunSave.CaptureEventPending(run, result)); }
            catch (InvalidOperationException) { return false; }
        }

        /// <summary>이벤트 [계속] 또는 강제 전투 진입을 이벤트 결과 저장에서 다음 단계로 원자 전환한다.</summary>
        public bool ContinueEventAndPersist(SaveData eventSave, SettlementPendingDTO settlement = null)
        {
            if (eventSave == null || eventSave.Phase != RunSavePhase.RewardPending || eventSave.Reward?.Event == null || eventSave.Reward.Event.Phase != EventScreenPhase.Result) return false;
            RunState run;
            try { run = RunSave.Restore(eventSave); }
            catch (InvalidOperationException) { return false; }
            var eventResult = eventSave.Reward.Event;
            SaveData next;
            if (eventResult.Result.ForcedBattle)
            {
                next = RunSave.CaptureForcedBattleEntry(run, eventResult);
            }
            else
            {
                string targetNodeId = string.IsNullOrWhiteSpace(eventResult.Result.NodeId) ? run.CurrentNodeId : eventResult.Result.NodeId;
                RunProgression.RecordProductEffectConfirmation(run, targetNodeId, $"Event:{targetNodeId}:RestoredResult", "Event");
                if (!RunProgression.TryCompleteNode(run, run.RunId, targetNodeId, out _)) return false;
                if (run.Outcome == RunOutcome.InProgress) next = RunSave.Capture(run, RunSavePhase.Map);
                else
                {
                    if (settlement == null) return false;
                    try { next = RunSave.CaptureSettlement(run, settlement); }
                    catch (InvalidOperationException) { return false; }
                }
            }
            return ReplaceCheckpoint(eventSave, next);
        }

        public bool SaveRestResult(RunState run, RestScreenResult result)
        {
            try { return SaveRun(RunSave.CaptureRest(run, result)); }
            catch (InvalidOperationException) { return false; }
        }

        /// <summary>D-84: 결과 저장 뒤 한 번만 노드를 넘기고 다음 위치를 교체 저장한다.</summary>
        public bool ContinueRestAndPersist(SaveData restSave, SettlementPendingDTO settlement = null)
        {
            if (restSave == null || restSave.Phase != RunSavePhase.RestPending) return false;
            RunState run;
            try { run = RunSave.Restore(restSave); }
            catch (InvalidOperationException) { return false; }
            if (restSave.Rest == null) return false;
            string targetNodeId = string.IsNullOrWhiteSpace(restSave.Rest.NodeId) ? run.CurrentNodeId : restSave.Rest.NodeId;
            RunProgression.RecordProductEffectConfirmation(run, targetNodeId, $"Rest:{targetNodeId}:RestoredResult", "Rest");
            if (!RunProgression.TryCompleteNode(run, run.RunId, targetNodeId, out _)) return false;
            SaveData next;
            if (run.Outcome == RunOutcome.InProgress) next = RunSave.Capture(run, RunSavePhase.Map);
            else
            {
                if (settlement == null) return false;
                try { next = RunSave.CaptureSettlement(run, settlement); }
                catch (InvalidOperationException) { return false; }
            }
            return ReplaceCheckpoint(restSave, next);
        }

        /// <summary>D-67: 지급과 LastSettledRunId를 같은 meta.json 교체로 확정한다.</summary>
        public bool ApplySettlement(SettlementPendingDTO settlement)
        {
            if (settlement == null || string.IsNullOrWhiteSpace(settlement.RunId) || settlement.Outcome == RunOutcome.InProgress) return false;
            MetaSaveDTO meta;
            try { meta = LoadMeta(); }
            catch (InvalidOperationException) { return false; }
            catch (FormatException) { return false; }
            if (meta.LastSettledRunId == settlement.RunId) return true;
            try
            {
                checked { meta.MetaSoul += settlement.MetaSoul; meta.MetaSigil += settlement.MetaSigil; }
                var current = meta.Stats ?? (meta.Stats = new MetaStatsDTO());
                var delta = settlement.Stats ?? new MetaStatsDTO();
                for (int i = 0; i < 5; i++) current.FloorClearCount[i] = checked(current.FloorClearCount[i] + delta.FloorClearCount[i]);
                current.TotalSacrifice = checked(current.TotalSacrifice + delta.TotalSacrifice);
                current.TotalFusion = checked(current.TotalFusion + delta.TotalFusion);
                current.TotalExecuteKill = checked(current.TotalExecuteKill + delta.TotalExecuteKill);
                current.TotalBurnDamage = checked(current.TotalBurnDamage + delta.TotalBurnDamage);
                current.TotalPoisonDamage = checked(current.TotalPoisonDamage + delta.TotalPoisonDamage);
                foreach (var pair in delta.ClassWins) current.ClassWins[pair.Key] = checked((current.ClassWins.TryGetValue(pair.Key, out int count) ? count : 0) + pair.Value);
                if (delta.LastClass != null) current.LastClass = delta.LastClass;
                foreach (string id in settlement.NewAchievements ?? Enumerable.Empty<string>()) meta.AchievementFlags[id] = true;
                meta.LastSettledRunId = settlement.RunId;
                meta.LastSettlement = new SettlementReceiptDTO { RunId = settlement.RunId, Outcome = settlement.Outcome, MetaSoul = settlement.MetaSoul, MetaSigil = settlement.MetaSigil, NewAchievements = (settlement.NewAchievements ?? new System.Collections.Generic.List<string>()).ToList() };
                return SaveMeta(meta);
            }
            catch (OverflowException) { return false; }
        }

        /// <summary>런 종료를 정산 대기 슬롯로 먼저 저장한 뒤 메타 보상을 멱등 반영한다.</summary>
        public bool SettleRunAndPersist(RunState run)
        {
            if (run == null || run.Outcome == RunOutcome.InProgress) return false;
            if (HasRunSlot)
            {
                SaveData existing;
                try { existing = LoadRun(); }
                catch (InvalidOperationException) { return false; }
                catch (FormatException) { return false; }
                if (existing.RunId != run.RunId) return false;
                if (existing.Phase == RunSavePhase.SettlementPending) return ApplySettlement(existing.Settlement);
                try
                {
                    SettlementPendingDTO existingRunSettlement = CreateSettlement(run);
                    return ReplaceCheckpoint(existing, RunSave.CaptureSettlement(run, existingRunSettlement))
                        && ApplySettlement(existingRunSettlement);
                }
                catch (InvalidOperationException) { return false; }
                catch (FormatException) { return false; }
            }
            SettlementPendingDTO settlement;
            SaveData pending;
            try
            {
                settlement = CreateSettlement(run);
                pending = RunSave.CaptureSettlement(run, settlement);
            }
            catch (InvalidOperationException) { return false; }
            catch (FormatException) { return false; }
            if (!SaveRun(pending)) return false;
            return ApplySettlement(settlement);
        }

        /// <summary>앱 시작 시 미확정 임시 파일만 정리한다. 확정 슬롯은 건드리지 않는다.</summary>
        public void CleanupTemporaryFiles()
        {
            lock (SaveWriteLock)
            {
                foreach (string path in _files.GetFiles(_directory, "*.tmp"))
                {
                    string name = Path.GetFileName(path);
                    if (IsSaveTemporaryFile(name, RunFileName) || IsSaveTemporaryFile(name, MetaFileName))
                        TryDelete(path);
                }
            }
        }

        internal static bool IsSaveTemporaryFile(string name, string fileName)
        {
            if (name == fileName + ".tmp") return true;
            return name.Length == fileName.Length + 37 && name.StartsWith(fileName + ".", StringComparison.Ordinal)
                && name.EndsWith(".tmp", StringComparison.Ordinal)
                && Guid.TryParseExact(name.Substring(fileName.Length + 1, 32), "N", out _);
        }

        internal static readonly object SaveWriteLock = new object();

        public bool EnterShopAndPersist(SaveData expected, GameDataLoadResult data) =>
            UpdateMapAndPersist(expected, run => ShopFlow.Enter(run, data));

        public bool VisitFusionSanctuaryAndPersist(SaveData expected) =>
            UpdateMapAndPersist(expected, SanctuaryFlow.Visit);

        public bool BuyShopItemAndPersist(SaveData expected, GameDataLoadResult data, int slot) =>
            UpdateMapAndPersist(expected, run => ShopFlow.Buy(run, data, slot));

        public bool RefreshShopAndPersist(SaveData expected, GameDataLoadResult data) =>
            UpdateMapAndPersist(expected, run => ShopFlow.Refresh(run, data));

        public bool RemoveShopCardAndPersist(SaveData expected, GameDataLoadResult data, int instanceId) =>
            UpdateMapAndPersist(expected, run => ShopFlow.RemoveCard(run, data, instanceId));

        public bool LeaveShopAndPersist(SaveData expected) =>
            UpdateMapAndPersist(expected, ShopFlow.Leave);

        public bool UseConsumableAndPersist(SaveData expected, GameDataLoadResult data, int slot, int? targetCard = null) =>
            UpdateMapAndPersist(expected, run => ConsumableFlow.Use(run, data, slot, targetCard));

        private bool UpdateMapAndPersist(SaveData expected, Func<RunState, bool> update)
        {
            ClearCheckpointDiagnostic();
            if (expected == null) { RecordCheckpointDiagnostic("EXPECTED_CHECKPOINT_MISSING", "UpdateMapAndPersist"); return false; }
            if (expected.Phase != RunSavePhase.Map) { RecordCheckpointDiagnostic("INVALID_RUN_PHASE", "UpdateMapAndPersist"); return false; }
            string stage = "Restore";
            try
            {
                var run = RunSave.Restore(expected);
                stage = "Action";
                if (run.Stage1Build) { RecordCheckpointDiagnostic("STAGE_ONE_REJECTED", stage); return false; }
                if (!update(run)) { RecordCheckpointDiagnostic("ACTION_REJECTED", stage); return false; }
                stage = "Capture";
                return ReplaceCheckpoint(expected, RunSave.Capture(run, RunSavePhase.Map));
            }
            catch (InvalidOperationException ex) { RecordCheckpointDiagnostic(stage == "Restore" ? "RESTORE_FAILED" : stage == "Action" ? "ACTION_FAILED" : "CAPTURE_FAILED", stage, ex); return false; }
        }
        private bool ReplaceCheckpoint(SaveData expected, SaveData next)
        {
            lock (SaveWriteLock)
                return ReplaceCheckpointLocked(expected, next);
        }

        private bool ReplaceCheckpointLocked(SaveData expected, SaveData next)
        {
            string path = Path.Combine(_directory, RunFileName);
            string stage = "CheckSlot";
            try
            {
                if (!_files.Exists(path)) { RecordCheckpointDiagnostic("CHECKPOINT_MISSING", "ReplaceCheckpointLocked"); return false; }
                stage = "ReadSlot";
                var current = SaveJson.Read(_files.ReadAllText(path));
                stage = "CompareCheckpoint";
                if (!string.Equals(SaveJson.Write(current), SaveJson.Write(expected), StringComparison.Ordinal))
                { RecordCheckpointDiagnostic("CHECKPOINT_MISMATCH", "ReplaceCheckpointLocked"); return false; }
                stage = "SaveRun";
                return SaveRun(next);
            }
            catch (IOException ex) { RecordCheckpointDiagnostic("SAVE_READ_FAILED", stage, ex); return false; }
            catch (UnauthorizedAccessException ex) { RecordCheckpointDiagnostic("SAVE_READ_FAILED", stage, ex); return false; }
            catch (FormatException ex) { RecordCheckpointDiagnostic("SAVE_READ_FAILED", stage, ex); return false; }
            catch (InvalidOperationException ex) { RecordCheckpointDiagnostic("SAVE_READ_FAILED", stage, ex); return false; }
            catch (ArgumentException ex) { RecordCheckpointDiagnostic("SAVE_READ_FAILED", stage, ex); return false; }
        }

        private bool SaveFile(string fileName, Func<string> serialize, Action<string> validate, out CheckpointDiagnostic failure)
        {
            lock (SaveWriteLock)
            {
                ClearCheckpointDiagnostic();
                bool saved = AtomicWrite(_files, _directory, Path.Combine(_directory, fileName), serialize, validate, out failure);
                LastCheckpointDiagnostic = failure;
                return saved;
            }
        }

        /// <summary>
        /// IMP-046 원자적 쓰기: 직렬화·검증 → 기존 대상 검증 → 임시 파일 → 교체. 실패하면 원본을 그대로 둔다.
        /// 공식 체크포인트 경로(IMP-047 <see cref="OfficialRunCheckpointStore"/>)가 같은 절차를 쓰도록 공유한다. 호출자는 <see cref="SaveWriteLock"/>을 잡는다.
        /// </summary>
        internal static bool AtomicWrite(ISaveFileSystem files, string directory, string path, Func<string> serialize, Action<string> validate, out CheckpointDiagnostic failure)
        {
            failure = null;
            string temp = null;
            string stage = "Serialize";
            string code = "SAVE_SERIALIZE_FAILED";
            try
            {
                string contents = serialize();
                validate(contents);

                stage = "CheckDestination";
                code = "SAVE_READ_FAILED";
                bool replace = files.Exists(path);
                if (replace) validate(files.ReadAllText(path));

                code = "SAVE_WRITE_FAILED";
                stage = "CreateDirectory";
                files.CreateDirectory(directory);
                stage = "WriteTemporary";
                temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                files.WriteAllText(temp, contents);
                if (replace) { stage = "ReplaceFile"; files.Replace(temp, path); }
                else { stage = "MoveFile"; files.Move(temp, path); }
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is NotSupportedException || ex is InvalidOperationException || ex is FormatException ||
                ex is ArgumentException || ex is OverflowException || (stage == "Serialize" && ex is NullReferenceException))
            {
                failure = new CheckpointDiagnostic { Code = code, Stage = stage, ExceptionType = ex.GetType().Name };
                if (temp != null) TryDelete(files, temp);
                return false;
            }
        }

        private void TryDelete(string path) => TryDelete(_files, path);

        internal static void TryDelete(ISaveFileSystem files, string path)
        {
            try { if (files.Exists(path)) files.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (NotSupportedException) { }
        }
    }
}
