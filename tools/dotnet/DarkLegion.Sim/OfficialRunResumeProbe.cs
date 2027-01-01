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
    /// 복원에 실패하면 <see cref="Failure"/>를 남긴다. 시뮬레이터는 그 런의 검증을 거기서 멈추고, 메모리에 남은 세션으로 이어 가지 않는다.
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
        /// <summary>복원하지 못한 경계와 원인. null이면 모든 경계에서 복원했다.</summary>
        public string Failure { get; private set; }

        /// <summary>시험 전용: 복원 직전에 저장 파일을 바꾼다.</summary>
        internal Action<ISaveFileSystem, string, OfficialRunSavePhase> BeforeResume { get; set; }
        /// <summary>시험 전용: 다시 연 전투를 비교 직전에 바꾼다.</summary>
        internal Action<BattleContext> AfterReentry { get; set; }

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
            var before = Describe(opened);
            // 한 턴을 실제로 진행해 체력·난수·덱이 바뀐 상태에서 끈다. 이 진행은 저장되지 않아야 한다.
            var session = BattleScreenSession.Open(current.Run, opened);
            session.TryEndTurn();
            session.Close();
            battle = null;

            var resumed = Resume(current, "battle", entry);
            if (resumed == null) return current;
            if (special)
            {
                var st = resumed.TryEnterSpecialEventBattle(out var start);
                battle = start?.Battle;
                if (st != OfficialCheckpointStatus.Ok || battle == null) Stop(resumed, "special battle re-entry " + st);
                InterruptedSpecialBattles++;
            }
            else
            {
                var st = resumed.TryEnterBattle(out battle);
                if (st != OfficialCheckpointStatus.Ok || battle == null) Stop(resumed, "battle re-entry " + st);
                InterruptedBattles++;
            }
            if (Failure != null) { battle = null; return current; }
            AfterReentry?.Invoke(battle);
            foreach (string difference in Compare(before, Describe(battle))) Fail(resumed, "battle start differs: " + difference);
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
            BeforeResume?.Invoke(_files, _store.FilePath, current.Phase);
            string disk = _files.Exists(_store.FilePath) ? _files.ReadAllText(_store.FilePath) : null;
            if (!string.Equals(disk, expectedJson ?? current.SavedJson, StringComparison.Ordinal)) Fail(current, where + ": file differs from last saved state");
            var status = OfficialRunCheckpointSession.TryResume(_store, _catalog, out var resumed, out _, out string error, _eventData);
            if (status != OfficialCheckpointStatus.Ok || resumed == null)
            {
                Stop(current, where + ": resume " + status + " " + error);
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

        private void Stop(OfficialRunCheckpointSession at, string detail)
        {
            Fail(at, detail);
            Failure ??= _mismatches[_mismatches.Count - 1];
        }

        private void Fail(OfficialRunCheckpointSession at, string detail) => _mismatches.Add(at.Run?.CurrentNodeId + "/" + at.Phase + ": " + detail);

        /// <summary>
        /// 다시 연 전투가 처음 연 전투와 같은지 보는 값. 이름마다 따로 두어 무엇이 달라졌는지 드러낸다.
        /// 화면에 보이는 값은 직접 적고, 나머지 실행 상태는 전체 서명으로 마저 대조한다.
        /// 서명은 번호를 순서로 바꿔 적으므로 카드 인스턴스 번호처럼 그대로여야 하는 값은 위쪽에서 직접 비교한다.
        /// 전투 세션 번호는 진입마다 새로 발급되는 것이 계약이다 (RD-19 §3).
        /// </summary>
        internal static IReadOnlyDictionary<string, string> Describe(BattleContext battle)
        {
            var rng = battle.Random.CaptureState();
            var player = battle.Player;
            var signature = OfficialBattleStateSignature.Capture(battle);
            string Statuses(RuntimeUnit unit) => string.Join("+", ((StatusType[])Enum.GetValues(typeof(StatusType))).Where(unit.Statuses.Has).Select(s => s + ":" + unit.Statuses.Stacks(s)));
            string Cards(IEnumerable<RuntimeCard> pile) => string.Join(",", pile.Select(c => c.InstanceId + ":" + c.CardId));
            string Unit(RuntimeUnit unit) => unit.DataId + " HP" + unit.CurrentHP + "/" + unit.MaxHP.FinalValue + " ATK" + unit.Attack.FinalValue + " DEF" + unit.EffectiveDefense + " S" + unit.Shield;
            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["turn"] = battle.Turn.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["rng"] = rng.Seed + "." + rng.S0 + "." + rng.S1 + "." + rng.S2 + "." + rng.S3,
                ["player.hp"] = player.CurrentHP + "/" + player.MaxHP.FinalValue,
                ["player.shield"] = player.Shield.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["player.crystal"] = player.CurrentCrystal.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["player.statuses"] = Statuses(player),
                ["draw"] = Cards(player.Deck.DrawPile),
                ["hand"] = Cards(player.Deck.Hand),
                ["discard"] = Cards(player.Deck.DiscardPile),
                ["enemies"] = string.Join(",", battle.Enemies.Select(Unit)),
                ["enemies.statuses"] = string.Join(",", battle.Enemies.Select(Statuses)),
                ["allies"] = string.Join(",", battle.Allies.Select(Unit)),
                ["allies.statuses"] = string.Join(",", battle.Allies.Select(Statuses)),
                ["relics"] = string.Join(",", battle.Relics),
                ["signature"] = signature.ExactHash
            };
        }

        internal static IReadOnlyList<string> Compare(IReadOnlyDictionary<string, string> before, IReadOnlyDictionary<string, string> after) =>
            before.Where(p => !string.Equals(p.Value, after[p.Key], StringComparison.Ordinal)).Select(p => p.Key + " " + p.Value + " -> " + after[p.Key]).ToArray();
    }
}
