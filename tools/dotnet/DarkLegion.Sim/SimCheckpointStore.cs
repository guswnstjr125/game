using System;
using System.IO;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// CLI 시뮬레이터 전용 격리 임시 체크포인트 저장소 (LG-05).
    /// 제품 저장 경로 및 공식 Run v4 / Profile v3 저장과 완전히 분리되며,
    /// 시뮬레이터가 만든 임시 디렉터리 내부에서만 <see cref="RunSave"/>/<see cref="SaveJson"/> 왕복을 수행한다.
    /// </summary>
    public sealed class SimCheckpointStore
    {
        public const string CheckpointFileName = "sim_checkpoint.json";
        private readonly string _directory;
        private readonly ISaveFileSystem _files;

        public SimCheckpointStore(string directory, ISaveFileSystem files = null)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("directory is required", nameof(directory));
            _directory = directory;
            _files = files ?? new PhysicalSaveFileSystem();
        }

        private string FilePath => Path.Combine(_directory, CheckpointFileName);

        public bool SaveRun(SaveData save)
        {
            if (save == null) return false;
            try
            {
                string json = SaveJson.Write(save);
                var parsed = SaveJson.Read(json);
                RunSave.Restore(parsed);
                _files.CreateDirectory(_directory);
                string temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                _files.WriteAllText(temp, json);
                if (_files.Exists(FilePath)) _files.Replace(temp, FilePath);
                else _files.Move(temp, FilePath);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException
                || ex is InvalidOperationException || ex is FormatException || ex is ArgumentException)
            {
                return false;
            }
        }

        public SaveData LoadRun()
        {
            if (!_files.Exists(FilePath)) return null;
            string json = _files.ReadAllText(FilePath);
            var save = SaveJson.Read(json);
            RunSave.Restore(save);
            return save;
        }

        public bool ConfirmRewardAndPersist(SaveData pendingSave, int? cardIndex, int? relicIndex)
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
            SaveData next = run.Outcome == RunOutcome.InProgress
                ? RunSave.Capture(run, RunSavePhase.Map)
                : RunSave.CaptureSettlement(run, CreateTerminalSettlement(run));
            return SaveRun(next);
        }

        public static SettlementPendingDTO CreateTerminalSettlement(RunState run)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            if (run.Outcome == RunOutcome.InProgress) throw new InvalidOperationException("an active run cannot be settled");
            return new SettlementPendingDTO
            {
                RunId = run.RunId,
                Outcome = run.Outcome,
                ReachedFloor = run.Floor,
                ReachedStageIndex = run.StageIndex,
                Stats = new MetaStatsDTO()
            };
        }
    }
}
