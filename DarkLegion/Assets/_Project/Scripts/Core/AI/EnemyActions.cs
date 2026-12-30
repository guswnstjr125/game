using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DarkLegion.Core
{
    /// <summary>적 의도 아이콘 6종 (D-28·D-48·D-52). None = 이번 턴 행동 없음.</summary>
    public enum IntentKind
    {
        None,
        SingleAttack,
        AoE,
        Buff,
        Debuff,
        Summon,
        Special
    }

    /// <summary>
    /// 적 행동 한 줄 (`10` Enemy_Actions, D-61). 임포터가 Excel JSON에서 만든다.
    /// ApplyStatus의 수치(스택·턴)는 Duration 칸, Summon의 소환 적 ID는 SpawnId.
    /// </summary>
    public sealed class EnemyActionDef
    {
        public string ActionId;
        public string Condition = "";
        public double Chance = 1;
        public string ActionType;
        public double Value;
        public string Status = "";
        public int Duration;
        public string SecondaryStatus;
        public int SecondaryDuration;
        public int RepeatCount = 1;
        public float PenetrationRate;
        public string Target;
        public string SpawnId;
        public string CurseId;
        internal OfficialAttackEffect OfficialAttackEffect;
        internal int ExecuteThresholdNumerator = 1;
        internal int ExecuteThresholdDenominator = 2;
        /// <summary>흡혈 회복 비율 (Note "피해의 N% 회복"). 기본 0.5.</summary>
        public double DrainRatio = 0.5;

        /// <summary>모든 필드가 값이므로 얕은 복사로 완전한 사본이 된다 (예고 보호용, `RD06-I01`).</summary>
        internal EnemyActionDef Clone() => (EnemyActionDef)MemberwiseClone();
    }

    /// <summary>적 ID → 행동표, 소환용 기본 스탯.</summary>
    public sealed class EnemyKitCatalog
    {
        private readonly Dictionary<string, List<EnemyActionDef>> _kits = new Dictionary<string, List<EnemyActionDef>>();
        private readonly Dictionary<string, (int hp, int atk, int def)> _spawn = new Dictionary<string, (int, int, int)>();

        public void Add(string enemyId, params EnemyActionDef[] actions)
        {
            foreach (var a in actions)
            {
                if (a.ActionType == "Summon" && string.IsNullOrEmpty(a.SpawnId)) a.SpawnId = a.Status;
            }
            _kits[enemyId] = actions.ToList();
        }

        /// <summary>행동표가 있는 적 ID.</summary>
        public IEnumerable<string> Ids => _kits.Keys;

        public IReadOnlyList<EnemyActionDef> Get(string enemyId) => _kits.TryGetValue(enemyId, out var k) ? k : null;

        public void SetSpawnStats(string enemyId, int hp, int atk, int def) => _spawn[enemyId] = (hp, atk, def);

        public (int hp, int atk, int def)? SpawnStats(string enemyId) => _spawn.TryGetValue(enemyId, out var s) ? s : ((int, int, int)?)null;
    }

    /// <summary>
    /// 적 행동표 → EnemyBrain(D-55) 연결, 조건 판정, 의도 분류, 실행.
    /// 대상은 실행 시점에 고른다 (D-28). 아군이 Taunt면 단일 대상 행동은 그 아군 (`11` Taunt).
    /// 단일 공격은 아군이 하나도 없을 때만 플레이어, 광역은 아군 전체 + 플레이어 (D-29).
    /// </summary>
    public static class EnemyAi
    {
        public static EnemyBrain BuildBrain(IReadOnlyList<EnemyActionDef> defs)
        {
            return new EnemyBrain(defs.Where(d => d.Condition != "Passive:OnKill").Select(d => new EnemyActionOption(
                d.ActionId,
                ConditionFor(d),
                d.Chance) { Tag = d }));
        }

        /// <summary>행동표 조건 + 소환은 비예약 빈 적 칸과 일반·정예 소환 예산(`RD04-Q12`, `RD-04` §13)이 있어야 참.</summary>
        private static System.Func<RuntimeEnemy, BattleContext, bool> ConditionFor(EnemyActionDef d)
        {
            bool summon = d.ActionType == "Summon";
            if (string.IsNullOrEmpty(d.Condition) && !summon) return null;
            return (self, ctx) => (!summon || ctx.CalculateEnemySummonAllowance(1) > 0) && (string.IsNullOrEmpty(d.Condition) || Check(d.Condition, self, ctx));
        }

        /// <summary>
        /// 한 턴 행동 묶음의 아이콘 (D-52): 하나면 그 행동의 아이콘, 여럿이면 피해가 있는 행동 우선(광역 > 단일), 피해가 없으면 첫 행동.
        /// </summary>
        public static IntentKind KindOf(IReadOnlyList<EnemyActionDef> actions)
        {
            if (actions == null || actions.Count == 0) return IntentKind.None;
            if (actions.Count == 1) return KindOf(actions[0]);
            var kinds = actions.Select(KindOf).ToList();
            if (kinds.Contains(IntentKind.AoE)) return IntentKind.AoE;
            if (kinds.Contains(IntentKind.SingleAttack)) return IntentKind.SingleAttack;
            return kinds[0];
        }

        public static IntentKind KindOf(EnemyActionDef d)
        {
            switch (d.ActionType)
            {
                case "Attack":
                case "Execute":
                case "Execution":
                    return IntentKind.SingleAttack;
                case "Attack+Status":
                    return IntentKind.Special; // 피해 + 디버프, 두 칸에 걸치면 특수 (`21` §8, D-52)
                case "AoE":
                case "AoE+SelfDeath":
                    return IntentKind.AoE;
                case "LifeSteal":
                    return IntentKind.Special; // D-48
                case "GainShield":
                case "SelfHeal":
                case "ModifyDef":
                case "GainCounter":
                    return IntentKind.Buff;
                case "ApplyStatus":
                    return d.Target == "Self" ? IntentKind.Buff : IntentKind.Debuff;
                case "CrystalDrain":
                case "RemoveShield":
                case "AddCurseCard":
                    return IntentKind.Debuff; // D-48
                case "Summon":
                    return IntentKind.Summon;
                default:
                    return IntentKind.Special;
            }
        }

        // ---------- 조건 (`21` §1.1, Enemy_Actions Condition) ----------

        private static readonly Regex Cmp = new Regex(@"^Self\.(HpPct|Hp|SummonCount)(<=|>=|<|>)(\d+)$");
        private static readonly Regex AnyHpPct = new Regex(@"^AnyTarget\.HpPct<=(\d+)$");
        private static readonly Regex AnyNo = new Regex(@"^AnyTarget\.NoStatus\((\w+)\)$");
        private static readonly Regex AnyAtLeast = new Regex(@"^AnyTarget\.Status\((\w+)\)>=(\d+)$");
        private static readonly Regex SelfNo = new Regex(@"^Self\.NoStatus\((\w+)\)$");

        public static bool Check(string cond, RuntimeEnemy self, BattleContext ctx)
        {
            Match m;
            if ((m = Cmp.Match(cond)).Success)
            {
                double v;
                switch (m.Groups[1].Value)
                {
                    case "HpPct": v = 100.0 * self.CurrentHP / self.MaxHP.FinalValue; break;
                    case "Hp": v = self.CurrentHP; break;
                    default: v = ctx.Enemies.Count(e => !e.IsDead && e.SummonedBy == self); break;
                }
                double n = double.Parse(m.Groups[3].Value);
                switch (m.Groups[2].Value)
                {
                    case "<": return v < n;
                    case "<=": return v <= n;
                    case ">": return v > n;
                    default: return v >= n;
                }
            }
            if ((m = AnyHpPct.Match(cond)).Success) return PlayerSide(ctx).Any(u => AtOrBelowHpPct(u, int.Parse(m.Groups[1].Value)));
            if ((m = AnyNo.Match(cond)).Success) return PlayerSide(ctx).Any(u => !u.Statuses.Has(Parse(m.Groups[1].Value)));
            if ((m = AnyAtLeast.Match(cond)).Success) return PlayerSide(ctx).Any(u => u.Statuses.Stacks(Parse(m.Groups[1].Value)) >= int.Parse(m.Groups[2].Value));
            if ((m = SelfNo.Match(cond)).Success) return !self.Statuses.Has(Parse(m.Groups[1].Value));
            if (cond == "Self.NoShield") return self.Shield == 0;
            ctx.Log($"[AI] unknown condition '{cond}' → false");
            return false;
        }

        private static bool AtOrBelowHpPct(RuntimeUnit unit, int pct) => unit.CurrentHP * 100 <= unit.MaxHP.FinalValue * pct;

        private static StatusType Parse(string s) => (StatusType)System.Enum.Parse(typeof(StatusType), s);

        /// <summary>플레이어 편의 대상 후보: 살아 있는 아군 몬스터, 없으면 플레이어.</summary>
        private static List<RuntimeUnit> PlayerSide(BattleContext ctx)
        {
            var allies = ctx.Allies.Where(a => a.IsTargetable).Cast<RuntimeUnit>().ToList();
            if (allies.Count == 0 && ctx.Player != null) allies.Add(ctx.Player);
            return allies;
        }

        // ---------- 예고 분류·대상 (`RD-06` §6·§7·§12) ----------

        /// <summary>행동 분류 (`RD06-§12`). 직접 공격은 `Attack`뿐이다 (IMP-013).</summary>
        public static IntentCategory CategoryOf(EnemyActionDef d)
        {
            switch (d.ActionType)
            {
                case "Attack":
                case "Execution": return IntentCategory.DirectAttack;
                case "Attack+Status":
                case "Execute":
                case "LifeSteal": return IntentCategory.SingleSpecial;
                case "AoE":
                case "AoE+SelfDeath": return IntentCategory.FullArea; // 기존 All = 아군 + 플레이어 (W01)
                case "ApplyStatus":
                    return d.Target == "Self" ? IntentCategory.Buff : d.Target == "All" ? IntentCategory.FullArea : IntentCategory.StatusApply;
                case "GainShield":
                case "SelfHeal":
                case "ModifyDef":
                case "GainCounter": return IntentCategory.Buff;
                case "CrystalDrain":
                case "RemoveShield":
                case "AddCurseCard": return IntentCategory.PlayerOnly;
                case "Summon": return IntentCategory.Summon;
                default: return IntentCategory.OtherSpecial;
            }
        }

        /// <summary>범위 유형 (`RD06-§12`). 현재 데이터의 광역(`AoE`·`All`)은 아군 몬스터 + 플레이어라 전체 광역이다 (W01).</summary>
        public static IntentScope ScopeOf(EnemyActionDef d)
        {
            switch (CategoryOf(d))
            {
                case IntentCategory.DirectAttack:
                case IntentCategory.SingleSpecial:
                case IntentCategory.StatusApply: return IntentScope.SingleTarget;
                case IntentCategory.MonsterArea: return IntentScope.MonsterArea;
                case IntentCategory.FullArea: return IntentScope.FullArea;
                case IntentCategory.PlayerOnly: return IntentScope.PlayerOnly;
                default: return IntentScope.Self;
            }
        }

        /// <summary>예고 값: 상태 종류·스택(기간). 실행과 같은 해석이다 (`ApplyStatus`는 0이면 1).</summary>
        internal static (StatusType? status, int stacks, StatusType? secondary, int secondaryStacks) StatusOf(EnemyActionDef d)
        {
            if (d.ActionType != "Attack+Status" && d.ActionType != "ApplyStatus") return (null, 0, null, 0);
            if (string.IsNullOrEmpty(d.Status)) return (null, 0, null, 0);
            int stacks = d.ActionType == "ApplyStatus" && d.Duration <= 0 ? 1 : d.Duration;
            StatusType? second = null;
            int secondStacks = 0;
            if (d.ActionType == "ApplyStatus" && !string.IsNullOrEmpty(d.SecondaryStatus))
            {
                second = Parse(d.SecondaryStatus);
                secondStacks = d.SecondaryDuration;
            }
            return (Parse(d.Status), stacks, second, secondStacks);
        }

        /// <summary>소환 행동 한 번의 요청 수 N. 행동표에는 N 열이 없고 실행이 행동 한 번에 1체만 시도한다 (복수는 `RepeatCount`).</summary>
        public const int SummonRequestPerAction = 1;

        /// <summary>
        /// 범위 안 예상 대상 (`RD06-§12`). 몬스터 광역은 대상 측 몬스터만, 전체 광역은 그 측 본체를 더한다.
        /// 대상 지정 가능한 개체만이며 등장 순서다. 조회 전용: 상태·난수 불변.
        /// </summary>
        public static List<RuntimeUnit> AreaTargetsOf(BattleContext ctx, IntentScope scope)
        {
            var list = ctx.Allies.Where(a => a != null && a.IsTargetable).Cast<RuntimeUnit>().OrderBy(Appearance).ToList();
            if (scope == IntentScope.FullArea && ctx.Player != null) list.Add(ctx.Player);
            return list;
        }

        /// <summary>
        /// 현재 상태 기준 예상 피해·광역 대상·소환 수 (`RD06-§9.2`·I03). 실행과 같은 피해 계산(<see cref="DamageAction.CalculateDamage"/>)을
        /// 쓰되 큐·사건·난수·상태를 건드리지 않는다. 실행·재선택은 IMP-016B.
        /// </summary>
        internal static void Preview(BattleContext ctx, RuntimeEnemy self, EnemyActionDef d, BattleEntityId? target, IntentScope scope,
            List<IntentExpectedHit> hits, List<BattleEntityId> area, out int summons)
        {
            summons = 0;
            RuntimeUnit planned = null;
            if (target.HasValue) planned = Candidates(ctx, self, d).FirstOrDefault(u => u.EntityId.Equals(target));
            switch (d.ActionType)
            {
                case "Attack":
                case "Attack+Status":
                case "LifeSteal":
                    if (planned != null)
                        hits.Add(new IntentExpectedHit(planned.EntityId ?? default(BattleEntityId), new DamageAction
                        {
                            Source = self, Target = planned, BaseDamage = self.Attack.FinalValue, Multiplier = d.Value,
                            PenetrationRate = d.ActionType == "Attack" ? d.PenetrationRate : 0,
                            IsEnemyAttack = true, IsDirectAttack = IsDirectAttackDef(d)
                        }, ctx));
                    break;
                case "Execute":
                    if (planned != null)
                        hits.Add(new IntentExpectedHit(planned.EntityId ?? default(BattleEntityId), AtOrBelowHpPct(planned, (int)d.Value) ? planned.CurrentHP : 0));
                    break;
                case "Execution":
                    if (planned != null)
                        hits.Add(CanExecuteMonster(planned, d)
                            ? new IntentExpectedHit(planned.EntityId ?? default(BattleEntityId), planned.CurrentHP)
                            : new IntentExpectedHit(planned.EntityId ?? default(BattleEntityId), new DamageAction { Source = self, Target = planned, BaseDamage = self.Attack.FinalValue, Multiplier = d.Value, PenetrationRate = d.PenetrationRate, IsEnemyAttack = true, IsDirectAttack = true }, ctx));
                    break;
                case "AoE":
                case "AoE+SelfDeath":
                    foreach (var t in AreaTargetsOf(ctx, scope))
                    {
                        area.Add(t.EntityId ?? default(BattleEntityId));
                        hits.Add(new IntentExpectedHit(t.EntityId ?? default(BattleEntityId), new DamageAction
                        {
                            Source = self, Target = t, BaseDamage = (int)d.Value, IsEnemyAttack = true
                        }, ctx));
                    }
                    break;
                case "ApplyStatus":
                    if (scope == IntentScope.FullArea || scope == IntentScope.MonsterArea)
                        area.AddRange(AreaTargetsOf(ctx, scope).Select(t => t.EntityId ?? default(BattleEntityId)));
                    break;
                case "RemoveShield":
                    area.AddRange(AllTargets(ctx).Select(t => t.EntityId ?? default(BattleEntityId)));
                    break;
                case "Summon":
                    summons = ctx.CalculateEnemySummonAllowance(SummonRequestPerAction);
                    break;
            }
        }

        /// <summary>예고에 대상 개체 ID를 확정하는 단일 대상 행동인가 (`RD06-I01`).</summary>
        public static bool HasSingleTarget(EnemyActionDef d)
        {
            switch (d.ActionType)
            {
                case "Attack":
                case "Attack+Status":
                case "Execute":
                case "Execution":
                case "LifeSteal": return true;
                case "ApplyStatus": return d.Target != "Self" && d.Target != "All";
                default: return false;
            }
        }

        /// <summary>직접 공격 행동 (Bind 제한·도발·보스 본체 제한 대상). 처형은 특수 직접 공격이다 (`RD16 §8`).</summary>
        public static bool IsDirectAttackDef(EnemyActionDef d) => d.ActionType == "Attack" || d.ActionType == "Execution";

        private static int Appearance(RuntimeUnit u) => u.EntityId?.Sequence ?? int.MaxValue;

        /// <summary>
        /// 후보 (§6 필터 1~4). 직접 공격만 3·4(보스 본체 제한·도발)를 받고 특수 행동은 1·2만 받는다 (`RD06-F02`).
        /// 조회는 상태·난수를 바꾸지 않는다 (`RD06-F03`). 등장 순서로 정렬한다 (`RD06-A04`).
        /// </summary>
        internal static List<RuntimeUnit> Candidates(BattleContext ctx, RuntimeEnemy self, EnemyActionDef d)
        {
            bool direct = IsDirectAttackDef(d);
            var list = ctx.Allies.Where(a => a != null && a.IsTargetable).Cast<RuntimeUnit>().OrderBy(Appearance).ToList();
            bool includePlayer = true;
            if (direct && self.IsBoss && ctx.Allies.Any(a => a != null && !a.IsDead)) includePlayer = false; // 필터 3 (RD04-T03)
            if (direct)
            {
                var taunts = list.Where(u => MonsterEffects.HasTaunt(ctx, (RuntimeMonster)u)).ToList();
                if (taunts.Count > 0) { list = taunts; includePlayer = false; } // 필터 4
            }
            if (includePlayer && ctx.Player != null) list.Add(ctx.Player);
            return list.OrderBy(Appearance).ToList(); // 등장 순서 (RD06-A04)
        }

        /// <summary>
        /// 대상 규칙 선택 (§7). 후보는 §6 필터 1~4 뒤의 등장 순서 목록이다.
        /// 기본 "몬스터 우선"(등장 순서), 최저 HP·최저 HP 비율(정수 교차 곱 비교)·최고 ATK(유효 ATK)는 동률 시 등장 순서,
        /// "PlayerDirect"는 후보에 플레이어가 있을 때 플레이어, "Random"은 후보 전체에서 Core 난수 정확히 1회.
        /// 후보가 없으면 null("대상 없음", 난수 미사용). 규칙에 없는 숨은 선호는 두지 않는다 (`RD06-A02·F04`).
        /// 난수를 쓸 수 있으므로 예고 확정 때만 호출한다 (조회 경로는 호출하지 않는다, `RD06-§13.1`).
        /// </summary>
        internal static RuntimeUnit ChooseTarget(BattleContext ctx, RuntimeEnemy self, EnemyActionDef d)
        {
            var candidates = Candidates(ctx, self, d);
            if (candidates.Count == 0) return null;
            if (d.Target == "Random")
            {
                int index = (int)(ctx.Random.NextFloat() * candidates.Count);
                return candidates[System.Math.Min(index, candidates.Count - 1)];
            }
            var monsters = candidates.Where(u => !(u is RuntimePlayer)).ToList();
            if (d.Target == "PlayerDirect") return candidates.FirstOrDefault(u => u is RuntimePlayer) ?? monsters[0];
            if (monsters.Count == 0) return candidates[0];
            switch (d.Target)
            {
                case "LowestHp": return monsters.OrderBy(m => m.CurrentHP).ThenBy(Appearance).First();
                case "LowestHpPct":
                    return monsters.OrderBy(m => m, Comparer<RuntimeUnit>.Create((a, b) =>
                        ((long)a.CurrentHP * b.MaxHP.FinalValue).CompareTo((long)b.CurrentHP * a.MaxHP.FinalValue)))
                        .ThenBy(Appearance).First();
                case "HighestAtk":
                    return monsters.OrderByDescending(m => m is RuntimeMonster rm ? ctx.EffectiveAttack(rm) : m.Attack.FinalValue)
                        .ThenBy(Appearance).First();
                default: return monsters[0];
            }
        }

        // ---------- 대상 (기존) ----------

        /// <summary>
        /// 단일 대상. preferWithout이 있으면 그 상태가 없는 아군을 먼저 고른다 (`12` §7 상태이상 부여 대상 우선).
        /// 일반 적·하수인 경로: 대상 가능 아군이 없으면 플레이어 (F30).
        /// </summary>
        public static RuntimeUnit SingleTarget(BattleContext ctx, string rule, StatusType? preferWithout = null)
        {
            var chosen = PickTargetableAlly(ctx, rule, preferWithout);
            return chosen ?? ctx.Player;
        }

        /// <summary>
        /// 보스 본체 기본 공격 대상 (`RD04-T03` / PM-02).
        /// 살아 있는 아군이 1마리라도 있으면 플레이어는 후보가 아니다(대상 지정 가능 여부와 무관).
        /// 살아 있는 아군은 있으나 유효 대상이 없으면 null(대상 없음). 일반 적 AI는 변경하지 않는다.
        /// </summary>
        public static RuntimeUnit BossBasicAttackTarget(BattleContext ctx, string rule)
        {
            bool livingAlly = ctx.Allies.Any(a => a != null && !a.IsDead);
            var chosen = PickTargetableAlly(ctx, rule, preferWithout: null);
            if (chosen != null) return chosen;
            return livingAlly ? null : ctx.Player;
        }

        private static RuntimeUnit PickTargetableAlly(BattleContext ctx, string rule, StatusType? preferWithout)
        {
            var allies = ctx.Allies.Where(a => a.IsTargetable).ToList();
            if (preferWithout.HasValue)
            {
                var without = allies.Where(a => !a.Statuses.Has(preferWithout.Value)).ToList();
                if (without.Count > 0) allies = without;
            }
            if (allies.Count == 0) return null;
            var taunt = allies.FirstOrDefault(a => MonsterEffects.HasTaunt(ctx, a));
            if (taunt != null) return taunt;
            switch (rule)
            {
                case "LowestHp":
                case "LowestHpPct":
                    return allies.OrderBy(a => rule == "LowestHp" ? a.CurrentHP : (double)a.CurrentHP / a.MaxHP.FinalValue)
                                 .ThenBy(a => (int?)ctx.Field.PositionOf(a) ?? 9).First();
                case "Back":
                    for (int i = BattleField.AllySlotCount - 1; i >= 0; i--)
                    {
                        var u = ctx.Field.At(TeamType.Player, (SlotPosition)i);
                        if (u != null && u.IsTargetable) return u;
                    }
                    return ctx.Field.FrontLine(TeamType.Player);
                default:
                    return ctx.Field.FrontLine(TeamType.Player);
            }
        }

        private static List<RuntimeUnit> AllTargets(BattleContext ctx)
        {
            var list = ctx.Allies.Where(a => a.IsTargetable).Cast<RuntimeUnit>().ToList();
            if (ctx.Player != null) list.Add(ctx.Player);
            return list;
        }

        // ---------- 실행 ----------

        /// <summary>확정된 행동을 실행한다 (Enemy Phase). 효과는 큐에 넣고 처리는 호출하는 쪽.</summary>
        public static void Execute(BattleContext ctx, RuntimeEnemy self, EnemyActionDef d) => Execute(ctx, self, d, null, null);

        /// <summary>
        /// 예고 실행 (`RD06-§10`). <paramref name="target"/>이 있으면 단일 대상 행동은 그 대상으로 실행하고(재선택은 <see cref="ResolveTarget"/>),
        /// <paramref name="scope"/>가 있으면 광역의 범위를 그 값으로 확정한다 (몬스터 광역·전체 광역·플레이어 전용). 없으면 기존 선택·범위.
        /// </summary>
        public static void Execute(BattleContext ctx, RuntimeEnemy self, EnemyActionDef d, RuntimeUnit target, IntentScope? scope) =>
            ctx.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.EnemyAction, Actor = self }, () => ExecuteCore(ctx, self, d, target, scope ?? ScopeOf(d)));

        /// <summary>
        /// 실행 직전 대상 재검증 (`RD06-M01~M03`). 예고 대상이 후보에 있으면 유지(난수 소비 없음), 아니면 같은 규칙으로 재선택한다.
        /// 후보가 없으면 target null("대상 없음") — 다른 행동·플레이어 공격으로 바꾸지 않는다.
        /// </summary>
        internal static (RuntimeUnit target, bool changed, string reason) ResolveTarget(BattleContext ctx, RuntimeEnemy self, EnemyActionDef d, BattleEntityId? planned)
        {
            if (planned.HasValue)
            {
                var keep = Candidates(ctx, self, d).FirstOrDefault(u => u.EntityId.Equals(planned));
                if (keep != null) return (keep, false, null);
            }
            string reason = "NoPlannedTarget";
            if (planned.HasValue)
            {
                RuntimeUnit old = ctx.Allies.FirstOrDefault(a => a != null && a.EntityId.Equals(planned));
                if (old == null && ctx.Player != null && ctx.Player.EntityId.Equals(planned)) old = ctx.Player;
                reason = old == null ? (ctx.DiedByDamage(planned.Value) ? "TargetDied" : "TargetRemoved") : old.IsDead ? "TargetDied" : !old.IsTargetable ? "TargetUntargetable" : d.ActionType == "Attack" ? "Taunt" : "FilterChanged";
            }
            var chosen = ChooseTarget(ctx, self, d);
            return (chosen, chosen != null, reason);
        }

        /// <summary>지금 예고 대상이 처형 조건을 채우고 있는지. 조회 전용이다 (RD-20 §9.2).</summary>
        internal static bool WouldExecute(BattleContext ctx, BattleContext.IntentEntry entry) =>
            entry.Def?.ActionType == "Execution" && entry.Intent.TargetId.HasValue
            && CanExecuteMonster(ctx.Allies.FirstOrDefault(a => entry.Intent.TargetId.Equals(a.EntityId)), entry.Def);

        private static bool CanExecuteMonster(RuntimeUnit target, EnemyActionDef action) =>
            target is RuntimeMonster && MeetsExecution(target.CurrentHP, target.MaxHP.FinalValue, action);

        /// <summary>이 HP가 처형 조건을 채우는지. 함정 예상 조회는 앞 피해를 셈한 HP를 넣는다.</summary>
        internal static bool MeetsExecution(int hp, int maxHp, EnemyActionDef action) =>
            hp > 0 && (long)hp * action.ExecuteThresholdDenominator <= (long)maxHp * action.ExecuteThresholdNumerator;

        private static void ExecuteCore(BattleContext ctx, RuntimeEnemy self, EnemyActionDef d, RuntimeUnit forced, IntentScope scope)
        {
            switch (d.ActionType)
            {
                case "Attack":
                {
                    // 예고 실행은 재검증한 대상(forced)을 쓴다. 직접 호출은 기존 선택 (보스 본체 기본 공격만 RD04-T03).
                    var target = forced ?? (self.IsBoss
                        ? BossBasicAttackTarget(ctx, d.Target)
                        : SingleTarget(ctx, d.Target));
                    if (target != null)
                        Hit(ctx, self, target, d.Value, d.PenetrationRate, isDirectAttack: true, eventSource: BattleEventSource.DirectAttack);
                    break;
                }
                case "Execution":
                {
                    // 공식 처형 (`RD16 §8`): 실행 시점 HP×2 ≤ 최대 HP인 아군 몬스터만. 아니면 같은 단계의 일반 직접 공격. 플레이어는 대상이 아니다.
                    var target = forced ?? (self.IsBoss ? BossBasicAttackTarget(ctx, d.Target) : SingleTarget(ctx, d.Target));
                    if (target == null) break;
                    if (CanExecuteMonster(target, d))
                        ctx.Queue.EnqueueMain(new DamageAction
                        {
                            Source = self, Target = target, BaseDamage = target.CurrentHP, SetHpToZero = true, IgnoreShield = true,
                            IgnoreDefense = true, IsDirectAttack = true, IsEnemyAttack = true,
                            EventSource = BattleEventSource.DirectAttack
                        });
                    else
                        Hit(ctx, self, target, d.Value, d.PenetrationRate, isDirectAttack: true, eventSource: BattleEventSource.DirectAttack);
                    break;
                }
                case "Attack+Status":
                {
                    var t = forced ?? SingleTarget(ctx, d.Target, Parse(d.Status));
                    Hit(ctx, self, t, d.Value, isDirectAttack: false, eventSource: BattleEventSource.EnemyAction);
                    ctx.Queue.EnqueueMain(Fx("EnemyStatus", x =>
                    {
                        if (!t.IsDead) t.Statuses.Apply(Parse(d.Status), d.Duration, x, StatusSource.Of(self, self.DataId));
                    }));
                    break;
                }
                case "AoE":
                case "AoE+SelfDeath":
                    // FIX-014-01: 적·보스 광역 공격을 단일 피해 묶음(DamageGroupAction)으로 실행 (`RD05-W01~W06`·`X05`).
                    if (scope == IntentScope.PlayerOnly)
                        Hit(ctx, self, ctx.Player, d.Value, isDirectAttack: false, eventSource: BattleEventSource.Area).IsArea = true;
                    else
                        ctx.Queue.EnqueueMain(DamageGroupAction.CreateArea(
                            source: self,
                            targetTeam: TeamType.Player,
                            baseDamage: (int)d.Value,
                            includePlayer: scope != IntentScope.MonsterArea,
                            isEnemyAttack: true,
                            eventSource: BattleEventSource.Area));
                    if (d.ActionType == "AoE+SelfDeath")
                    {
                        ctx.Queue.EnqueueMain(Fx("SelfDestruct", x =>
                        {
                            x.ConfirmDeath(
                                self,
                                killer: null,
                                causeEventSequence: x.Events.CurrentCauseSequence,
                                kind: DeathKind.Damage);
                        }));
                    }
                    break;
                case "ApplyStatus":
                {
                    var targets = d.Target == "Self" ? new List<RuntimeUnit> { self }
                        : d.Target == "All" ? AllTargets(ctx)
                        : new List<RuntimeUnit> { forced ?? SingleTarget(ctx, d.Target, Parse(d.Status)) };
                    int amount = d.Duration > 0 ? d.Duration : 1;
                    ctx.Queue.EnqueueMain(Fx("EnemyApplyStatus", x =>
                    {
                        foreach (var t in targets.Where(u => !u.IsDead))
                        {
                            t.Statuses.Apply(Parse(d.Status), amount, x, StatusSource.Of(self, self.DataId));
                            if (!string.IsNullOrEmpty(d.SecondaryStatus))
                                t.Statuses.Apply(Parse(d.SecondaryStatus), d.SecondaryDuration, x, StatusSource.Of(self, self.DataId));
                        }
                    }));
                    break;
                }
                case "ModifyDef":
                    ctx.Queue.EnqueueMain(Fx("EnemyFortify", x => self.Fortify((int)d.Value, d.Duration)));
                    break;
                case "GainCounter":
                    ctx.Queue.EnqueueMain(Fx("EnemyCounter", x => self.CounterDamage = (int)d.Value));
                    break;
                case "SelfHeal":
                    ctx.Queue.EnqueueMain(Fx("EnemySelfHeal", x => x.Heal(self, (int)d.Value, CardEffects.HealSrc(self))));
                    break;
                case "AddCurseCard":
                {
                    int turn = ctx.Turn;
                    ctx.Queue.EnqueueMain(Fx("BossAddCurseCard", x => x.AddBossCurse(self, d.ActionId, turn, d.CurseId)));
                    break;
                }
                case "ExecuteAura":
                    if (self.IsBoss && self.DataId == "ENE_4F_BOS_001")
                        self.ActivateExecuteAura(ctx.Turn, d.Duration, (int)d.Value);
                    break;
                case "Execute":
                {
                    var target = forced ?? SingleTarget(ctx, d.Target);
                    if (target != null && AtOrBelowHpPct(target, (int)d.Value))
                        ctx.Queue.EnqueueMain(new DamageAction
                        {
                            Source = self, Target = target, BaseDamage = target.CurrentHP,
                            IsStatusTick = true, IgnoreShield = true, EventSource = BattleEventSource.EnemyAction
                        });
                    break;
                }
                case "CrystalDrain":
                    ctx.Queue.EnqueueMain(Fx("EnemyCrystalDrain", x => x.Player.NextTurnCrystal -= (int)d.Value));
                    break;
                case "RemoveShield":
                    ctx.Queue.EnqueueMain(Fx("EnemyRemoveShield", x =>
                    {
                        foreach (var target in AllTargets(x)) target.Statuses.Remove(StatusType.Shield);
                    }));
                    break;
                case "GainShield":
                    ctx.Queue.EnqueueMain(Fx("EnemyShield", x => self.Statuses.Apply(StatusType.Shield, (int)d.Value, x)));
                    break;
                case "LifeSteal":
                {
                    var t = forced ?? SingleTarget(ctx, d.Target);
                    var hit = Hit(ctx, self, t, d.Value, isDirectAttack: false, eventSource: BattleEventSource.EnemyAction);
                    // 회복은 실제로 깎인 HP만. HP 4에 피해 8이면 4이고, 0 아래는 넣지 않는다 (32 BOSS-03).
                    ctx.Queue.EnqueueMain(Fx("EnemyDrain", x => x.Heal(self, (int)System.Math.Floor(HpActuallyLost(t, hit.LastDealt) * d.DrainRatio), CardEffects.HealSrc(self))));
                    break;
                }
                case "Summon":
                    // RD04-Q12 / M01·M04·M06 / T6-22: 예산 0 또는 만석이면 소환 0, 행동 유지 및 패턴 진행.
                    ctx.Queue.EnqueueMain(Fx("EnemySummon", x =>
                    {
                        var stats = x.EnemyKits?.SpawnStats(d.SpawnId);
                        if (stats == null) return;
                        var e = new RuntimeEnemy($"{self.UnitId}-S{x.NextSpawnIndex()}", d.SpawnId, stats.Value.hp, stats.Value.atk, stats.Value.def, false) { SummonedBy = self };
                        x.TrySummonEnemy(self, e);
                    }));
                    break;
                default:
                    ctx.Log($"[AI] action type '{d.ActionType}' not implemented yet ({self.DataId})");
                    break;
            }
        }

        /// <summary>LastDealt는 HP가 0 아래로 내려간 몫까지 포함한다. 흡혈은 그 몫을 뺀다.</summary>
        private static int HpActuallyLost(RuntimeUnit target, int lastDealt)
        {
            if (target == null || lastDealt <= 0) return 0;
            if (target.CurrentHP >= 0) return lastDealt;
            int lost = lastDealt + target.CurrentHP;
            return lost > 0 ? lost : 0;
        }

        private static DamageAction Hit(
            BattleContext ctx, RuntimeEnemy self, RuntimeUnit target,
            double multiplier, float penetration = 0,
            bool isDirectAttack = false, BattleEventSource? eventSource = null)
        {
            var hit = new DamageAction
            {
                Source = self,
                Target = target,
                BaseDamage = self.Attack.FinalValue,
                Multiplier = multiplier,
                PenetrationRate = penetration,
                IsEnemyAttack = true,
                IsDirectAttack = isDirectAttack,
                EventSource = eventSource
            };
            ctx.Queue.EnqueueMain(hit);
            return hit;
        }

        private static EffectAction Fx(string label, System.Action<BattleContext> run) => new EffectAction(BattleActionType.Trigger, label, run);
    }
}
