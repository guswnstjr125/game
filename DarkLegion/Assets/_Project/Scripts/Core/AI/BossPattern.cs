using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DarkLegion.Core
{
    /// <summary>
    /// 보스 턴 사이클 한 줄 (`14_보스_패턴.xlsx` Boss_TurnCycle). 임포터가 Excel JSON에서 만든다.
    /// Damage 칸은 SingleAttack·LifeSteal에서는 보스 ATK와 같은 값이라(D-05) 실행은 현재 ATK로 하고,
    /// AoE에서는 고정 피해다 (`22` "광역 6").
    /// </summary>
    public sealed class BossStep
    {
        public int Phase { get; }
        public int TurnIndex { get; }
        public string Action { get; }
        public int Damage { get; }
        public string StatusEffect { get; }
        public string TargetRule { get; }
        public bool EnqueueTwice { get; }
        public string Note { get; }
        /// <summary>Y면 그 페이즈의 첫 T0에서만 실행한다 (`01` D-79). 빈 칸·N은 false.</summary>
        public bool OnceOnPhaseEnter { get; }
        /// <summary>Execute·ExecuteAura의 즉사 비율(%). 칸이 없으면 0.</summary>
        public int ThresholdPct { get; }
        /// <summary>AddCurseCard가 넣는 저주 ID. 칸이 없으면 빈 문자열.</summary>
        public string CurseId { get; }

        public BossStep(int phase, int turnIndex, string action, int damage, string statusEffect, string targetRule, bool enqueueTwice, string note = null, bool onceOnPhaseEnter = false, int thresholdPct = 0, string curseId = null)
        {
            Phase = phase;
            TurnIndex = turnIndex;
            Action = action;
            Damage = damage;
            StatusEffect = statusEffect ?? "";
            TargetRule = targetRule ?? "";
            EnqueueTwice = enqueueTwice;
            Note = note ?? "";
            OnceOnPhaseEnter = onceOnPhaseEnter;
            ThresholdPct = thresholdPct;
            CurseId = curseId ?? "";
        }

        private static readonly Regex Number = new Regex(@"(\d+)");
        private static readonly Regex SpawnNote = new Regex(@"^([A-Z]+_\d+)\s*×\s*(\d+)");

        /// <summary>
        /// 실행용 행동으로 바꾼다. EnqueueTwice면 같은 행동 2개 (대상은 실행할 때마다 다시 고른다, `12` §6.3).
        /// 소환 Note "GHO_001 ×1"은 보스와 같은 층의 적 ID(ENE_1F_GHO_001)로 읽는다.
        /// </summary>
        public IEnumerable<EnemyActionDef> ToActions(string bossEnemyId)
        {
            var list = new List<EnemyActionDef>();
            string id = $"{bossEnemyId}:P{Phase}T{TurnIndex}:{Action}";
            switch (Action)
            {
                case "SingleAttack":
                    list.Add(new EnemyActionDef { ActionId = id, ActionType = "Attack", Value = 1, Target = TargetRule });
                    break;
                case "LifeSteal":
                {
                    var m = Number.Match(StatusEffect);
                    list.Add(new EnemyActionDef
                    {
                        ActionId = id, ActionType = "LifeSteal", Value = 1, Target = TargetRule,
                        DrainRatio = m.Success ? int.Parse(m.Value) / 100.0 : 0.5
                    });
                    break;
                }
                case "AoE":
                    list.Add(new EnemyActionDef { ActionId = id, ActionType = "AoE", Value = Damage, Target = "All" });
                    break;
                case "ApplyWeak":
                case "ApplyBurn":
                case "ApplyBind":
                case "ApplyVulnerable":
                {
                    var m = Number.Match(StatusEffect);
                    list.Add(new EnemyActionDef
                    {
                        ActionId = id, ActionType = "ApplyStatus", Status = Action.Substring("Apply".Length),
                        Duration = m.Success ? int.Parse(m.Value) : 1, Target = TargetRule
                    });
                    break;
                }
                case "Summon":
                {
                    var m = SpawnNote.Match(Note);
                    int cut = bossEnemyId.IndexOf("BOS_", System.StringComparison.Ordinal);
                    string prefix = cut >= 0 ? bossEnemyId.Substring(0, cut) : "";
                    int count = m.Success ? int.Parse(m.Groups[2].Value) : 1;
                    for (int i = 0; i < count; i++)
                    {
                        list.Add(new EnemyActionDef { ActionId = id, ActionType = "Summon", SpawnId = m.Success ? prefix + m.Groups[1].Value : "", Target = "EnemySlot" });
                    }
                    break;
                }
                case "AddCurseCard":
                    list.Add(new EnemyActionDef { ActionId = id, ActionType = Action, Target = TargetRule, CurseId = CurseId });
                    break;
                case "ExecuteAura":
                {
                    var duration = Regex.Match(StatusEffect, @"(\d+)\s*턴");
                    list.Add(new EnemyActionDef { ActionId = id, ActionType = Action,
                        Value = ThresholdPct, Duration = duration.Success ? int.Parse(duration.Groups[1].Value) : 0 });
                    break;
                }
                case "Execute":
                    list.Add(new EnemyActionDef { ActionId = id, ActionType = Action, Value = ThresholdPct, Target = TargetRule });
                    break;
                default:
                    list.Add(new EnemyActionDef { ActionId = id, ActionType = Action, Value = Damage, Target = TargetRule });
                    break;
            }
            if (EnqueueTwice) list.AddRange(list.ToList());
            return list;
        }
    }

    /// <summary>적 ID → 보스 턴 사이클 (`14` Boss_TurnCycle).</summary>
    public sealed class BossPatternCatalog
    {
        private readonly Dictionary<string, List<BossStep>> _steps = new Dictionary<string, List<BossStep>>();

        public void Add(string bossEnemyId, params BossStep[] steps) => _steps[bossEnemyId] = steps.ToList();

        /// <summary>턴 사이클이 있는 보스의 적 ID.</summary>
        public IEnumerable<string> Ids => _steps.Keys;

        public IReadOnlyList<BossStep> Get(string bossEnemyId) => _steps.TryGetValue(bossEnemyId, out var s) ? s : null;
    }

    /// <summary>
    /// 보스 행동 결정 (`22`, `12` §6, `01` D-28·D-65).
    /// - 페이즈: 의도를 정할 때(플레이어 턴 시작)의 HP로 판정. HP ≤ 20% → 3, ≤ 50% → 2, 그 외 1. 한 번 올라간 페이즈는 내려가지 않는다.
    /// - 새 페이즈에 들어가면 사이클은 T0부터. 사이클 길이 = 그 페이즈의 TurnIndex 최댓값 + 1.
    /// - 같은 TurnIndex 줄이 여럿이면 표 순서대로 모두 실행한다 (2층 Phase 3).
    /// - `OnceOnPhaseEnter` 행은 그 페이즈의 첫 T0에서만 실행한다 (D-79).
    /// - Bind·Stun이면 행동 없음, 사이클은 진행하지 않는다 (D-55 #4와 같은 규칙).
    /// </summary>
    public sealed class BossBrain
    {
        public const int Phase2HpPct = 50;
        public const int Phase3HpPct = 20;

        private readonly string _bossId;
        private readonly List<BossStep> _steps;
        private int _cycleIndex;
        private int _prevCycleIndex;
        private bool _onceConsumed;
        private bool _prevOnceConsumed;
        // 공식 5층 보스 방식 (RD16 §9): "PhaseAoE" 단계가 있는 패턴만. 페이즈는 피해 묶음 뒤 1회 전환, 패턴 위치는 초기화하지 않는다.
        private readonly bool _official;
        private readonly int _areaDamage;
        private bool _area1Used, _area2Used, _prevArea1Used, _prevArea2Used;

        public int Phase { get; private set; } = 1;

        public BossBrain(string bossEnemyId, IEnumerable<BossStep> steps)
        {
            _bossId = bossEnemyId;
            _steps = steps.ToList();
            var area = _steps.FirstOrDefault(s => s.Action == "PhaseAoE");
            _official = area != null;
            _areaDamage = area?.Damage ?? 0;
        }

        /// <summary>공식 페이즈 2 경계 (`RD16 §9`): 현재 HP × 2 ≤ 최대 HP, 전투당 1회, 사망 시 전환 없음. 전환하면 true.</summary>
        public bool TryAdvancePhase(RuntimeEnemy self)
        {
            if (!_official || Phase >= 2 || self.IsDead || self.CurrentHP <= 0) return false;
            if (self.CurrentHP * 2 > self.MaxHP.FinalValue) return false;
            Phase = 2;
            return true;
        }

        public static int PhaseForHp(int currentHp, int maxHp)
        {
            if (currentHp * 100 <= maxHp * Phase3HpPct) return 3;
            if (currentHp * 100 <= maxHp * Phase2HpPct) return 2;
            return 1;
        }

        /// <summary>이번 턴 행동 목록. 페이즈가 바뀌면 phaseChanged에 새 페이즈를 넣는다.</summary>
        public IReadOnlyList<EnemyActionDef> Decide(RuntimeEnemy self, out int? phaseChanged)
        {
            phaseChanged = null;
            int target = _official ? Phase : PhaseForHp(self.CurrentHP, self.MaxHP.FinalValue);
            if (target > Phase)
            {
                Phase = target;
                _cycleIndex = 0;
                _onceConsumed = false;
                phaseChanged = target;
            }
            _prevCycleIndex = _cycleIndex;
            _prevOnceConsumed = _onceConsumed;
            _prevArea1Used = _area1Used;
            _prevArea2Used = _area2Used;
            if (!self.Statuses.CanUseAbility) return null;

            int tablePhase = _official ? 1 : Phase;
            var phaseSteps = _steps.Where(s => s.Phase == tablePhase).ToList();
            if (phaseSteps.Count == 0) return null;
            int length = phaseSteps.Max(s => s.TurnIndex) + 1;
            int index = _cycleIndex % length;
            _cycleIndex++;
            IEnumerable<BossStep> chosen = phaseSteps.Where(s => s.TurnIndex == index);
            if (index == 0)
            {
                // 그 페이즈의 첫 T0에서만. 소환이 칸 부족으로 무효여도 이 결정을 했으면 기회는 쓴 것이다 (D-79).
                if (_onceConsumed) chosen = chosen.Where(s => !s.OnceOnPhaseEnter);
                _onceConsumed = true;
            }
            if (!_official) return chosen.SelectMany(s => s.ToActions(_bossId)).ToList();
            var result = new List<EnemyActionDef>();
            foreach (var s in chosen)
            {
                if (s.Action == "PhaseAoE" || s.Action == "SingleAttack")
                {
                    // 광역 자리: 페이즈 1은 광역 단계에서, 페이즈 2는 소환이 아닌 다음 기본 공격 하나를 대체 (RD16 §9). 단계는 늘리지 않는다.
                    bool area = false;
                    if (Phase == 1 && !_area1Used && s.Action == "PhaseAoE") { _area1Used = true; area = true; }
                    else if (Phase == 2 && !_area2Used) { _area2Used = true; area = true; }
                    if (area)
                    {
                        result.Add(new EnemyActionDef { ActionId = $"{_bossId}:P{Phase}:Area", ActionType = "AoE", Value = _areaDamage, Target = "All" });
                        continue;
                    }
                    if (s.Action == "PhaseAoE")
                    {
                        result.Add(new EnemyActionDef { ActionId = $"{_bossId}:P{Phase}T{s.TurnIndex}:SingleAttack", ActionType = "Attack", Value = 1, Target = s.TargetRule });
                        continue;
                    }
                }
                result.AddRange(s.ToActions(_bossId));
            }
            return result;
        }

        /// <summary>확정한 행동을 실행하지 못했을 때(그 사이 Bind·Stun) 사이클 위치를 결정 전으로 되돌린다.</summary>
        public void UndoLastDecision()
        {
            _cycleIndex = _prevCycleIndex;
            _onceConsumed = _prevOnceConsumed;
            _area1Used = _prevArea1Used;
            _area2Used = _prevArea2Used;
        }
    }
}
