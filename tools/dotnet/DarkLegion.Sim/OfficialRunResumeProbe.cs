using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 전체 런을 저장 파일로만 이어 가며 진행하는 검증 도구 (IMP-062 FV-16).
    /// 메모리에 있던 세션을 버리고 <see cref="OfficialRunCheckpointSession.TryResume"/>으로 새로 만든 세션만 다음 명령에 쓴다.
    /// 공식 저장·복원 경로를 부르기만 하고, 저장 형식·검증·거부 규칙은 건드리지 않는다.
    /// </summary>
    internal sealed class OfficialRunResumeProbe
    {
        private readonly SortedDictionary<OfficialRunSavePhase, int> _resumes = new SortedDictionary<OfficialRunSavePhase, int>();
        private readonly List<string> _mismatches = new List<string>();
        private ISaveFileSystem _files;
        private OfficialRunCheckpointStore _store;
        private OfficialProductCatalog _catalog;
        private GameDataLoadResult _eventData;
        private OfficialRunCheckpointSession _replacement;

        /// <summary>저장 단계별로 실제로 이어 간 횟수.</summary>
        public IReadOnlyDictionary<OfficialRunSavePhase, int> ResumesByPhase => _resumes;
        /// <summary>전투를 진행하다 버리고 진입 저장에서 다시 연 횟수.</summary>
        public int InterruptedBattles { get; private set; }
        public int InterruptedSpecialBattles { get; private set; }
        /// <summary>복원 전후가 다른 모든 경우. 비어 있어야 한다.</summary>
        public IReadOnlyList<string> Mismatches => _mismatches;

        internal void Attach(ISaveFileSystem files, OfficialProductCatalog catalog, GameDataLoadResult eventData)
        {
            _files = files;
            _store = new OfficialRunCheckpointStore(OfficialCoreSimulator.VirtualSaveDir, files);
            _catalog = catalog;
            _eventData = eventData;
        }

        /// <summary>끝난 런은 이어 갈 수 없으므로 false다. 정산 대기 단계는 정산 검증이 따로 맡는다.</summary>
        internal bool TryResumeAtBoundary(OfficialRunCheckpointSession current, out OfficialRunCheckpointSession resumed)
        {
            resumed = null;
            if (current.Run.Outcome != RunOutcome.InProgress) return false;
            resumed = Resume(current, "boundary");
            return resumed != null;
        }

        internal OfficialRunCheckpointSession InterruptBattle(OfficialRunCheckpointSession current, BattleContext opened, bool special, out BattleContext battle)
        {
            string entry = current.SavedJson;
            string before = Describe(opened);
            // 한 턴을 실제로 진행해 체력·난수·덱이 바뀐 상태에서 끈다. 이 진행은 저장되지 않아야 한다.
            var session = BattleScreenSession.Open(current.Run, opened);
            session.TryEndTurn();
            session.Close();
            battle = opened;

            var resumed = Resume(current, "battle", entry);
            if (resumed == null) return current;
            if (special)
            {
                var st = resumed.TryEnterSpecialEventBattle(out var start);
                battle = start?.Battle;
                if (st != OfficialCheckpointStatus.Ok || battle == null) Fail(resumed, "special battle re-entry " + st);
                InterruptedSpecialBattles++;
            }
            else
            {
                var st = resumed.TryEnterBattle(out battle);
                if (st != OfficialCheckpointStatus.Ok || battle == null) Fail(resumed, "battle re-entry " + st);
                InterruptedBattles++;
            }
            if (battle == null) { battle = opened; return current; }
            string after = Describe(battle);
            if (!string.Equals(before, after, StringComparison.Ordinal)) Fail(resumed, "battle start differs: " + before + " -> " + after);
            _replacement = resumed;
            return resumed;
        }

        internal OfficialRunCheckpointSession TakeReplacement(OfficialRunCheckpointSession current)
        {
            var next = _replacement ?? current;
            _replacement = null;
            return next;
        }

        private OfficialRunCheckpointSession Resume(OfficialRunCheckpointSession current, string where, string expectedJson = null)
        {
            string disk = _files.Exists(_store.FilePath) ? _files.ReadAllText(_store.FilePath) : null;
            if (!string.Equals(disk, expectedJson ?? current.SavedJson, StringComparison.Ordinal)) Fail(current, where + ": file differs from last saved state");
            var status = OfficialRunCheckpointSession.TryResume(_store, _catalog, out var resumed, out _, out string error, _eventData);
            if (status != OfficialCheckpointStatus.Ok || resumed == null)
            {
                Fail(current, where + ": resume " + status + " " + error);
                return null;
            }
            // 복원한 런을 다시 저장 형식으로 옮겨도 파일과 같아야 한다: 런 ID·칸·난수·보상·상점·이벤트·휴식·덱·유물·골드가 모두 여기에 있다.
            var recaptured = OfficialRunSave.Capture(resumed.Run);
            recaptured.Phase = resumed.Phase;
            if (!string.Equals(OfficialRunSave.ToJson(recaptured), disk, StringComparison.Ordinal)) Fail(current, where + ": restored state differs from file");
            if (!string.Equals(_files.ReadAllText(_store.FilePath), disk, StringComparison.Ordinal)) Fail(current, where + ": resume changed the file");
            _resumes.TryGetValue(resumed.Phase, out int n);
            _resumes[resumed.Phase] = n + 1;
            return resumed;
        }

        private void Fail(OfficialRunCheckpointSession at, string detail) => _mismatches.Add(at.Run?.CurrentNodeId + "/" + at.Phase + ": " + detail);

        /// <summary>다시 연 전투가 처음 연 전투와 같은지 보는 값. 전투 세션 번호는 진입마다 새로 발급되는 것이 계약이다 (RD-19 §3).</summary>
        private static string Describe(BattleContext battle)
        {
            var rng = battle.Random.CaptureState();
            return string.Join("|", new[]
            {
                rng.Seed + "." + rng.S0 + "." + rng.S1 + "." + rng.S2 + "." + rng.S3,
                battle.Player.CurrentHP + "/" + battle.Player.MaxHP.FinalValue,
                string.Join(",", battle.Player.Deck.DrawPile.Concat(battle.Player.Deck.Hand).Select(c => c.InstanceId + ":" + c.CardId)),
                string.Join(",", battle.Enemies.Select(e => e.DataId + ":" + e.CurrentHP)),
                string.Join(",", battle.Relics)
            });
        }
    }
}
