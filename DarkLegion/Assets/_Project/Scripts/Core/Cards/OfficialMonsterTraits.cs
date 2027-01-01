using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>공식 몬스터 특성의 발동 시점 (IMP-090 RT90-02, `RD-18` §6.3·§6.5·§6.11).</summary>
    public enum OfficialTraitTrigger
    {
        OnSummon,
        AfterDirectAttack,
        OnAttack,
        AfterDirectAttackReceived,
        OnDeath,
        OtherAllyDied,
        OnKill,
        PlayerTurnStart,
        SacrificeSucceeded,
        OtherAllySacrificed,
        FusionResultPlaced,
        OtherAllyEvolved, OnSelfRevived, OtherAllyRevived, OnSummonOrSelfRevived, OtherAllyActualHealed
    }

    /// <summary>특성 효과 종류. 단일 kind 6종·Draw와 Composite 2형태(F14·F15)만 받는다.</summary>
    public enum OfficialTraitKind { Shield, ApplyStatus, Damage, CreateToken, AllyAtkAdd, ExtraAttack, Draw, SummonDamageThenBurn, FusionResultBundle, Heal, RemoveStatus, EvolutionOrRevivalBundle }

    public enum OfficialTraitScope
    {
        Self, EnemyOne, OtherAllyOne, DirectAttackTarget, DirectAttacker, AllOtherAllyMonsters, AllEnemyMonsters,
        EarliestAppearedEnemy, EarliestOtherLivingAlly, EarliestLivingEnemyMonster, FirstEmptyAllySlot, EmptyAllySlots,
        PlayerHand, SummonedMonster, PreselectedEnemy, PlacedFusionResult, EvolvedAlly, RevivedAlly,
        EarliestOtherLivingActiveIncompleteAlly, OptionalSelectedOtherHealableAlly, OptionalSelectedOtherPoisonedAlly,
        MostDamagedOtherHealableAllyTieByOrder, OtherLivingAllyMonsters, EarliestLivingEnemy
    }

    public enum OfficialTraitFilter { None, SurvivingTargetOnly, SurvivingSelfAndAttacker, AnyEnemyHasBurn, TokenOnly, OwnDirectAttackDamage, SkillDamageFormula, FixedShieldable }

    /// <summary>소환 사용 요청이 받는 사전 선택 (`RD-15` R3-B "소환 시 대상은 사전 입력으로 검증").</summary>
    public enum OfficialTraitPreselection { None, Enemy, OtherAlly, HealableAlly, PoisonedAlly }

    /// <summary>
    /// IMP-091 인수 인터페이스 (RT90-AC-08): BEA·HOL 특성처럼 IMP-090 배정 밖의 효과를 같은 묶기 경로에 붙인다.
    /// 처리하지 않는 효과면 null을 돌려준다. 받는 쪽이 없으면 묶기는 실패한다 (fail-closed, 레거시 대체 없음).
    /// </summary>
    public interface IOfficialMonsterTraitFamily
    {
        string WorkId { get; }
        IOfficialMonsterTraitExtension TryBind(DataRow effect, Func<string, string, DataRow> lookup);
    }

    /// <summary>확장 특성 1개. 배치된 개체마다 한 번 <see cref="Attach"/>된다 (중복 등록 없음).</summary>
    public interface IOfficialMonsterTraitExtension
    {
        string EffectId { get; }
        void Attach(BattleContext ctx, RuntimeMonster owner);
    }

    /// <summary>공식 몬스터 특성 1개의 실행 정의. 수치·대상·한도는 공식 EffectDef 행 그대로다.</summary>
    public sealed class OfficialMonsterTrait
    {
        public string EffectId { get; }
        public OfficialTraitTrigger Trigger { get; }
        public OfficialTraitKind Kind { get; }
        public OfficialTraitScope Scope { get; }
        public OfficialTraitFilter Filter { get; }
        public StatusType? Status { get; }
        public int Amount { get; }
        public int AmountPerSacrifice { get; }
        /// <summary>개체별 라운드 성공 한도 (`limitScope: Round`). 0이면 없음.</summary>
        public int RoundLimit { get; }
        /// <summary>개체별 전투 성공 한도. 0이면 없음.</summary>
        public int EntityCombatLimit { get; }
        /// <summary>원본 카드 인스턴스 + 효과 ID별 전투 성공 한도. 0이면 없음.</summary>
        public int OriginalCardCombatLimit { get; }
        public OfficialTokenDefinition Token { get; }
        /// <summary>F14 (FS07): 기본 피해 → 생존 시 Burn.</summary>
        public int FollowUpBurn { get; }
        /// <summary>F15 (TP03.B): 최대 HP·ATK·Shield.</summary>
        public int BundleMaxHp { get; }
        public int BundleAtk { get; }
        public int BundleShield { get; }
        /// <summary>IMP-082 TK03 실행 형태를 재사용하는 직접 공격 후 특성. 그 밖은 null.</summary>
        internal OfficialAllyAttackTrait AttackTrait { get; }
        /// <summary>IMP-091 등 확장이 만든 특성. IMP-090 특성은 null.</summary>
        public IOfficialMonsterTraitExtension Extension { get; }
        public string WorkId { get; }
        /// <summary>공식 행의 원래 `triggerEvent` (예: `AfterOtherAllyDied`).</summary>
        public string RawTrigger { get; }

        internal string LimitShareKey { get; }
        internal string CountKey => LimitShareKey ?? EffectId;

        internal bool HasLimit => RoundLimit > 0 || EntityCombatLimit > 0 || OriginalCardCombatLimit > 0;

        private OfficialMonsterTrait(string effectId, OfficialTraitTrigger trigger, OfficialTraitKind kind, OfficialTraitScope scope,
            OfficialTraitFilter filter, StatusType? status, int amount, int amountPerSacrifice, int roundLimit, int entityCombatLimit,
            int originalCardCombatLimit, OfficialTokenDefinition token, int followUpBurn, int bundleMaxHp, int bundleAtk, int bundleShield,
            string rawTrigger, string shareKey = null, string workId = OfficialMonsterTraits.WorkId)
        {
            EffectId = effectId; Trigger = trigger; Kind = kind; Scope = scope; Filter = filter; Status = status; Amount = amount;
            AmountPerSacrifice = amountPerSacrifice; RoundLimit = roundLimit; EntityCombatLimit = entityCombatLimit;
            OriginalCardCombatLimit = originalCardCombatLimit; Token = token; FollowUpBurn = followUpBurn;
            BundleMaxHp = bundleMaxHp; BundleAtk = bundleAtk; BundleShield = bundleShield; RawTrigger = rawTrigger;
            WorkId = workId;
            LimitShareKey = shareKey;
            if (trigger == OfficialTraitTrigger.AfterDirectAttack)
                AttackTrait = new OfficialAllyAttackTrait(effectId, status.Value, amount, roundLimit);
        }

        internal static OfficialMonsterTrait FromBeaHolRow(DataRow row)
        {
            const string table = SchemaTableNames.EffectDef;
            string kind = row.Str("kind");
            string trigger = row.Str("triggerEvent");
            int Value(string field) => row.ContainsColumn(field) ? OfficialRows.PositiveInt(row, table, field) : 0;
            var steps = kind == "Composite"
                ? OfficialRows.List(new DataRow((IReadOnlyDictionary<string, object>)OfficialRows.List(row, "branches")[0]), "steps")
                : null;
            int BundleAmount(int step) => steps == null ? 0 :
                OfficialRows.PositiveInt(new DataRow((IReadOnlyDictionary<string, object>)steps[step]), table, "amount");
            string statusId = OfficialRows.OptionalString(row, "statusId");
            StatusType? status = statusId == "STATUS_POISON" ? StatusType.Poison :
                statusId == "STATUS_WEAK" ? (StatusType?)StatusType.Weak : null;
            return new OfficialMonsterTrait(row.Str("id"), Enum.Parse<OfficialTraitTrigger>(trigger),
                kind == "Composite" ? OfficialTraitKind.EvolutionOrRevivalBundle : Enum.Parse<OfficialTraitKind>(kind),
                Enum.Parse<OfficialTraitScope>(row.Str("targetScope")), OfficialTraitFilter.None, status,
                Value("amount"), 0, Value("limitCount"), Value("entityCombatLimit"), Value("originalCardCombatLimit"),
                null, 0, 0, BundleAmount(0), BundleAmount(1), trigger, OfficialRows.OptionalString(row, "limitShareKey"),
                OfficialBeaHolMonsterTraitFamily.Id);
        }

        private OfficialMonsterTrait(IOfficialMonsterTraitExtension extension, string workId)
        {
            EffectId = extension.EffectId;
            Extension = extension;
            WorkId = workId;
        }

        internal static OfficialMonsterTrait FromExtension(IOfficialMonsterTraitExtension extension, string workId) =>
            new OfficialMonsterTrait(extension, workId);

        /// <summary>
        /// 공식 EffectDef 1행을 읽는다. IMP-090이 받는 형태(트리거·kind·대상·조건·한도·성공 규칙의 조합)가 아니면 예외로 거부한다.
        /// </summary>
        public static OfficialMonsterTrait FromRow(DataRow effect, Func<string, string, DataRow> lookup)
        {
            const string t = SchemaTableNames.EffectDef;
            if (effect == null) throw new OfficialCombatDataException(t, "", "id", "EffectDef 행이 없습니다");
            if (lookup == null) throw new ArgumentNullException(nameof(lookup));
            string id = effect.Str("id");
            string kindText = OfficialRows.RequiredString(effect, t, "kind");
            string rawTrigger = OfficialRows.RequiredString(effect, t, "triggerEvent");
            var trigger = ParseTrigger(id, rawTrigger);
            var scope = ParseEnum<OfficialTraitScope>(id, "targetScope", OfficialRows.RequiredString(effect, t, "targetScope"));
            string filterText = OfficialRows.OptionalString(effect, "sourceFilter");
            string success = OfficialRows.OptionalString(effect, "successRule");
            string mode = OfficialRows.OptionalString(effect, "applicationMode");
            if (mode != null && mode != "Grant") throw Fail(id, "applicationMode", "Grant만 지원합니다");

            int roundLimit = 0;
            string limitScope = OfficialRows.OptionalString(effect, "limitScope");
            if (limitScope != null)
            {
                if (limitScope != "Round") throw Fail(id, "limitScope", "Round만 지원합니다");
                roundLimit = OfficialRows.PositiveInt(effect, t, "limitCount");
            }
            else if (Has(effect, "limitCount")) throw Fail(id, "limitCount", "limitScope 없는 limitCount");
            int entityLimit = Has(effect, "entityCombatLimit") ? OfficialRows.PositiveInt(effect, t, "entityCombatLimit") : 0;
            int cardLimit = Has(effect, "originalCardCombatLimit") ? OfficialRows.PositiveInt(effect, t, "originalCardCombatLimit") : 0;
            if ((roundLimit > 0 || entityLimit > 0 || cardLimit > 0) && success == null)
                throw Fail(id, "successRule", "한도가 있는 특성은 성공 규칙이 필요합니다");

            StatusType? status = null;
            string statusId = OfficialRows.OptionalString(effect, "statusId");
            if (statusId != null) status = OfficialRows.Status(lookup, statusId);

            var filter = OfficialTraitFilter.None;
            int amount = 0, perSacrifice = 0, burn = 0, maxHp = 0, atk = 0, shield = 0;
            OfficialTokenDefinition token = null;
            OfficialTraitKind kind;
            switch (kindText)
            {
                case "Shield":
                    kind = OfficialTraitKind.Shield;
                    amount = OfficialRows.PositiveInt(effect, t, "amount");
                    if (filterText == "AnyEnemyHasBurn") filter = OfficialTraitFilter.AnyEnemyHasBurn;
                    else if (filterText != null && filterText != "ShieldAbsorbAndExpire") throw Fail(id, "sourceFilter", "Shield 조건이 아닙니다");
                    Require(id, success == null || success == "ActualShieldGainAtLeastOne", "successRule");
                    Require(id, Allowed(trigger, scope,
                        (OfficialTraitTrigger.OnSummon, OfficialTraitScope.Self), (OfficialTraitTrigger.OnSummon, OfficialTraitScope.OtherAllyOne),
                        (OfficialTraitTrigger.OnSummon, OfficialTraitScope.AllOtherAllyMonsters), (OfficialTraitTrigger.OnSummon, OfficialTraitScope.EarliestOtherLivingAlly),
                        (OfficialTraitTrigger.PlayerTurnStart, OfficialTraitScope.Self), (OfficialTraitTrigger.PlayerTurnStart, OfficialTraitScope.EarliestOtherLivingAlly),
                        (OfficialTraitTrigger.OtherAllyDied, OfficialTraitScope.Self), (OfficialTraitTrigger.FusionResultPlaced, OfficialTraitScope.PlacedFusionResult),
                        (OfficialTraitTrigger.SacrificeSucceeded, OfficialTraitScope.SummonedMonster)), "triggerEvent·targetScope");
                    Require(id, filter != OfficialTraitFilter.AnyEnemyHasBurn || (trigger == OfficialTraitTrigger.OnSummon && scope == OfficialTraitScope.Self), "sourceFilter");
                    break;
                case "ApplyStatus":
                    kind = OfficialTraitKind.ApplyStatus;
                    amount = OfficialRows.PositiveInt(effect, t, "amount");
                    if (!status.HasValue || (status != StatusType.Burn && status != StatusType.Poison && status != StatusType.Weak))
                        throw Fail(id, "statusId", "Burn·Poison·Weak만 지원합니다");
                    Require(id, success == null || success == "Actual" + status + "GainAtLeastOne", "successRule");
                    if (trigger == OfficialTraitTrigger.AfterDirectAttack)
                    {
                        // IMP-082 TK03 실행 형태 (D-03 B): 직접 공격 후 생존 상대, 라운드 한도, 실제 스택 증가 성공만 받는다.
                        Require(id, scope == OfficialTraitScope.DirectAttackTarget && filterText == "SurvivingTargetOnly" && roundLimit > 0
                            && entityLimit == 0 && cardLimit == 0 && success != null, "TK03 형태");
                        filter = OfficialTraitFilter.SurvivingTargetOnly;
                    }
                    else if (trigger == OfficialTraitTrigger.AfterDirectAttackReceived)
                    {
                        Require(id, scope == OfficialTraitScope.DirectAttacker && filterText == "SurvivingSelfAndAttacker", "AfterDirectAttackReceived 형태");
                        filter = OfficialTraitFilter.SurvivingSelfAndAttacker;
                    }
                    else
                    {
                        Require(id, filterText == null, "sourceFilter");
                        Require(id, Allowed(trigger, scope,
                            (OfficialTraitTrigger.OnSummon, OfficialTraitScope.EnemyOne), (OfficialTraitTrigger.OnSummon, OfficialTraitScope.AllEnemyMonsters),
                            (OfficialTraitTrigger.OnAttack, OfficialTraitScope.DirectAttackTarget), (OfficialTraitTrigger.OnDeath, OfficialTraitScope.EarliestAppearedEnemy),
                            (OfficialTraitTrigger.FusionResultPlaced, OfficialTraitScope.AllEnemyMonsters),
                            (OfficialTraitTrigger.OtherAllySacrificed, OfficialTraitScope.AllEnemyMonsters)), "triggerEvent·targetScope");
                    }
                    break;
                case "Damage":
                    kind = OfficialTraitKind.Damage;
                    if (trigger == OfficialTraitTrigger.SacrificeSucceeded)
                    {
                        Require(id, scope == OfficialTraitScope.PreselectedEnemy && filterText == "FixedShieldable" && !Has(effect, "amount"), "희생 후속 피해 형태");
                        perSacrifice = OfficialRows.PositiveInt(effect, t, "amountPerSacrifice");
                        filter = OfficialTraitFilter.FixedShieldable;
                    }
                    else
                    {
                        Require(id, trigger == OfficialTraitTrigger.OnSummon && filterText == "SkillDamageFormula"
                            && (scope == OfficialTraitScope.EarliestLivingEnemyMonster || scope == OfficialTraitScope.AllEnemyMonsters), "소환 시 피해 형태");
                        amount = OfficialRows.PositiveInt(effect, t, "amount");
                        filter = OfficialTraitFilter.SkillDamageFormula;
                    }
                    Require(id, success == null, "successRule");
                    break;
                case "CreateToken":
                    kind = OfficialTraitKind.CreateToken;
                    amount = OfficialRows.PositiveInt(effect, t, "amount");
                    Require(id, filterText == null && (success == null || success == "TokenCreated"), "sourceFilter·successRule");
                    Require(id, (trigger == OfficialTraitTrigger.OnDeath || trigger == OfficialTraitTrigger.OnSummon || trigger == OfficialTraitTrigger.PlayerTurnStart)
                        && ((scope == OfficialTraitScope.FirstEmptyAllySlot && amount == 1) || scope == OfficialTraitScope.EmptyAllySlots), "triggerEvent·targetScope");
                    token = OfficialTokenDefinition.FromRow(
                        lookup(SchemaTableNames.AllyMonsterDef, OfficialRows.RequiredString(effect, t, "tokenId"))
                            ?? throw Fail(id, "tokenId", "토큰 AllyMonsterDef가 없습니다"), lookup);
                    break;
                case "AllyAtkAdd":
                    kind = OfficialTraitKind.AllyAtkAdd;
                    amount = OfficialRows.PositiveInt(effect, t, "amount");
                    if (filterText == "TokenOnly") filter = OfficialTraitFilter.TokenOnly;
                    else Require(id, filterText == null, "sourceFilter");
                    Require(id, success == null || success == "ActualAtkGainAtLeastOne", "successRule");
                    Require(id, scope == OfficialTraitScope.Self && (trigger == OfficialTraitTrigger.OtherAllyDied
                        || (trigger == OfficialTraitTrigger.OtherAllySacrificed && filter == OfficialTraitFilter.None)), "triggerEvent·targetScope");
                    break;
                case "ExtraAttack":
                    kind = OfficialTraitKind.ExtraAttack;
                    amount = OfficialRows.PositiveInt(effect, t, "amount");
                    Require(id, trigger == OfficialTraitTrigger.OnKill && scope == OfficialTraitScope.Self && filterText == "OwnDirectAttackDamage"
                        && success == "ExtraAttackGranted" && roundLimit > 0, "처치 시 추가 공격 형태 (FS03)");
                    filter = OfficialTraitFilter.OwnDirectAttackDamage;
                    break;
                case "Draw":
                    kind = OfficialTraitKind.Draw;
                    amount = OfficialRows.PositiveInt(effect, t, "amount");
                    Require(id, trigger == OfficialTraitTrigger.SacrificeSucceeded && scope == OfficialTraitScope.PlayerHand && filterText == null && success == null, "희생 후속 드로우 형태");
                    break;
                case "Composite":
                    var branches = OfficialRows.List(effect, "branches");
                    if (branches == null || branches.Count != 1) throw Fail(id, "branches", "분기 1개가 필요합니다");
                    var branch = OfficialRows.Map(branches[0]) ?? throw Fail(id, "branches", "분기 형식");
                    var steps = OfficialRows.Value(branch, "steps") as IReadOnlyList<object>;
                    var when = OfficialRows.Map(OfficialRows.Value(branch, "when"));
                    if (steps == null || when == null || when.Count != 0) throw Fail(id, "branches", "steps·when 형식");
                    string target = OfficialRows.Text(branch, "target");
                    if (target == "MonsterSummonSequence")
                    {
                        // F14 (FS07): 지정 적 기본 피해 → 같은 대상이 생존하면 Burn.
                        kind = OfficialTraitKind.SummonDamageThenBurn;
                        Require(id, trigger == OfficialTraitTrigger.OnSummon && scope == OfficialTraitScope.EnemyOne && filterText == null
                            && success == null && steps.Count == 2 && OfficialRows.Value(branch, "limit") == null, "F14 형태");
                        var d = Step(id, steps[0], "Damage", "op", "to", "amount", "mode");
                        var b = Step(id, steps[1], "ApplyStatus", "op", "to", "statusId", "amount", "after");
                        Require(id, OfficialRows.Text(d, "to") == "SelectedEnemy" && OfficialRows.Text(d, "mode") == "SkillDamageFormula"
                            && OfficialRows.Text(b, "to") == "SelectedEnemy" && OfficialRows.Text(b, "after") == "Survived", "F14 단계");
                        amount = OfficialRows.PositiveInt(d, id, "amount");
                        burn = OfficialRows.PositiveInt(b, id, "amount");
                        status = OfficialRows.Status(lookup, OfficialRows.Text(b, "statusId"));
                        Require(id, status == StatusType.Burn, "F14 statusId");
                        filter = OfficialTraitFilter.SkillDamageFormula;
                    }
                    else if (target == "FusionResultBundle")
                    {
                        // F15 (TP03.B): 융합 결과 최대 HP(현재 HP 유지) → ATK → Shield. 같은 결과 개체 중복 없음.
                        kind = OfficialTraitKind.FusionResultBundle;
                        Require(id, trigger == OfficialTraitTrigger.FusionResultPlaced && scope == OfficialTraitScope.PlacedFusionResult
                            && filterText == null && success == "BundleTargetBuffed" && entityLimit > 0 && roundLimit == 0 && cardLimit == 0
                            && OfficialRows.Text(branch, "limit") == "OncePerEntity" && steps.Count == 3, "F15 형태");
                        var h = Step(id, steps[0], "MaxHpAdd", "op", "to", "amount", "duration");
                        var a = Step(id, steps[1], "AllyAtkAdd", "op", "to", "amount", "duration");
                        var s = Step(id, steps[2], "Shield", "op", "to", "amount");
                        Require(id, new[] { h, a, s }.All(m => OfficialRows.Text(m, "to") == "PlacedFusionResult")
                            && OfficialRows.Text(h, "duration") == "EntityOrBattleEnd" && OfficialRows.Text(a, "duration") == "EntityOrBattleEnd", "F15 단계");
                        maxHp = OfficialRows.PositiveInt(h, id, "amount");
                        atk = OfficialRows.PositiveInt(a, id, "amount");
                        shield = OfficialRows.PositiveInt(s, id, "amount");
                    }
                    else throw Fail(id, "branches", "IMP-090 Composite 형태(F14·F15)가 아닙니다");
                    break;
                default:
                    throw Fail(id, "kind", "IMP-090 특성 kind가 아닙니다");
            }
            if (kind != OfficialTraitKind.ApplyStatus && kind != OfficialTraitKind.SummonDamageThenBurn && statusId != null)
                throw Fail(id, "statusId", "상태 효과가 아닙니다");
            if (kind != OfficialTraitKind.CreateToken && Has(effect, "tokenId")) throw Fail(id, "tokenId", "토큰 효과가 아닙니다");
            return new OfficialMonsterTrait(id, trigger, kind, scope, filter, status, amount, perSacrifice, roundLimit, entityLimit, cardLimit,
                token, burn, maxHp, atk, shield, rawTrigger);
        }

        private static OfficialTraitTrigger ParseTrigger(string id, string raw)
        {
            // `AfterOtherAllyDied`(NEC.NM09 "다른 아군 사망 후")는 다른 아군 사망 칸 해제 시점과 같은 사건이다 (RD-05 F08 3).
            if (raw == "AfterOtherAllyDied") return OfficialTraitTrigger.OtherAllyDied;
            return ParseEnum<OfficialTraitTrigger>(id, "triggerEvent", raw);
        }

        private static T ParseEnum<T>(string id, string field, string text) where T : struct =>
            Enum.TryParse(text, false, out T v) && Enum.IsDefined(typeof(T), v) ? v : throw Fail(id, field, text + "은(는) IMP-090 값이 아닙니다");

        private static IReadOnlyDictionary<string, object> Step(string id, object raw, string op, params string[] keys)
        {
            var m = OfficialRows.Map(raw) ?? throw Fail(id, "branches", "단계 형식");
            if (OfficialRows.Text(m, "op") != op || m.Count != keys.Length || keys.Any(k => !m.ContainsKey(k)))
                throw Fail(id, "branches", op + " 단계 형식");
            return m;
        }

        private static bool Allowed(OfficialTraitTrigger trigger, OfficialTraitScope scope, params (OfficialTraitTrigger, OfficialTraitScope)[] shapes) =>
            shapes.Contains((trigger, scope));

        private static void Require(string id, bool ok, string field)
        {
            if (!ok) throw Fail(id, field, "IMP-090 특성 형태가 아닙니다");
        }

        private static bool Has(DataRow row, string field) => row.ContainsColumn(field) && row.TryGetRaw(field, out object v) && v != null && !(v is string s && s.Length == 0);

        private static OfficialCombatDataException Fail(string id, string field, string reason) =>
            new OfficialCombatDataException(SchemaTableNames.EffectDef, id ?? "", field, reason);
    }

    /// <summary>
    /// 몬스터 정의 1개의 특성 묶음 (RT90-01). 같은 사건의 특성은 배열 순서로 실행한다.
    /// 카드 수준 희생 후속(`CardDef.effectIds`의 `Sacrifice` 뒤 효과)은 몬스터 특성과 분리해 <see cref="CardFollowUps"/>에 둔다 (IMP-088 카드/특성 분리).
    /// </summary>
    public sealed class OfficialMonsterTraitBundle
    {
        public string MonsterId { get; }
        public IReadOnlyList<OfficialMonsterTrait> Traits { get; }
        public IReadOnlyList<OfficialMonsterTrait> CardFollowUps { get; }
        internal OfficialAllyAttackTrait AttackTrait { get; }
        internal OfficialTraitPreselection Preselection { get; }
        /// <summary>Official RK04 eligibility: other-ally revival effects do not qualify.</summary>
        public bool HasOwnOnReviveTrait => Traits.Any(trait => trait.Trigger == OfficialTraitTrigger.OnSelfRevived
            || trait.Trigger == OfficialTraitTrigger.OnSummonOrSelfRevived);

        internal OfficialMonsterTraitBundle(string monsterId, IReadOnlyList<OfficialMonsterTrait> traits, IReadOnlyList<OfficialMonsterTrait> followUps)
        {
            MonsterId = monsterId;
            Traits = traits;
            CardFollowUps = followUps;
            var attack = traits.Where(x => x.AttackTrait != null).ToList();
            if (attack.Count > 1)
                throw new OfficialCombatDataException(SchemaTableNames.AllyMonsterDef, monsterId, "effectIds", "직접 공격 후 특성은 개체당 1개입니다");
            AttackTrait = attack.Count == 1 ? attack[0].AttackTrait : null;
            var all = traits.Concat(followUps).Where(x => x.Extension == null).ToList();
            bool enemy = all.Any(x => (x.Trigger == OfficialTraitTrigger.OnSummon && x.Scope == OfficialTraitScope.EnemyOne) || x.Scope == OfficialTraitScope.PreselectedEnemy);
            bool ally = all.Any(x => x.Scope == OfficialTraitScope.OtherAllyOne);
            if (enemy && ally)
                throw new OfficialCombatDataException(SchemaTableNames.AllyMonsterDef, monsterId, "effectIds", "적·아군 사전 선택을 함께 받는 특성 묶음은 지원하지 않습니다");
            Preselection = enemy ? OfficialTraitPreselection.Enemy : ally ? OfficialTraitPreselection.OtherAlly :
                all.Any(x => x.Scope == OfficialTraitScope.OptionalSelectedOtherHealableAlly) ? OfficialTraitPreselection.HealableAlly :
                all.Any(x => x.Scope == OfficialTraitScope.OptionalSelectedOtherPoisonedAlly) ? OfficialTraitPreselection.PoisonedAlly :
                OfficialTraitPreselection.None;
        }

        /// <summary>카드 수준 희생 후속 효과를 더한 새 묶음 (`CardDef` kind Monster, `effectIds` = `Sacrifice` 다음 후속).</summary>
        public OfficialMonsterTraitBundle WithCard(DataRow card, Func<string, string, DataRow> lookup)
        {
            const string t = SchemaTableNames.CardDef;
            if (card == null) throw new OfficialCombatDataException(t, "", "id", "CardDef 행이 없습니다");
            string id = card.Str("id");
            if (card.Str("kind") != "Monster" || OfficialRows.OptionalString(card, "monsterId") != MonsterId)
                throw new OfficialCombatDataException(t, id, "monsterId", "이 몬스터의 카드가 아닙니다");
            var ids = (OfficialRows.List(card, "effectIds") ?? Array.Empty<object>()).Select(x => x as string).ToList();
            if (OfficialRows.OptionalString(card, "effectId") != null)
                throw new OfficialCombatDataException(t, id, "effectId", "몬스터 카드 단일 effectId는 IMP-090 형태가 아닙니다");
            if (ids.Count == 0) return this;
            if (ids[0] != "Sacrifice" || ids.Count < 2 || ids.Skip(1).Any(x => string.IsNullOrEmpty(x) || x == "Sacrifice"))
                throw new OfficialCombatDataException(t, id, "effectIds", "Sacrifice 뒤 희생 후속 효과만 받습니다");
            var follow = new List<OfficialMonsterTrait>();
            foreach (string effectId in ids.Skip(1))
            {
                if (!OfficialMonsterTraits.AssignedEffectIds.Contains(effectId) || follow.Any(x => x.EffectId == effectId))
                    throw new OfficialCombatDataException(t, id, "effectIds", effectId + "은(는) IMP-090 희생 후속 효과가 아닙니다");
                var trait = OfficialMonsterTrait.FromRow(lookup(SchemaTableNames.EffectDef, effectId)
                    ?? throw new OfficialCombatDataException(SchemaTableNames.EffectDef, effectId, "id", "EffectDef가 없습니다"), lookup);
                if (trait.Trigger != OfficialTraitTrigger.SacrificeSucceeded)
                    throw new OfficialCombatDataException(t, id, "effectIds", effectId + "은(는) 희생 후속(SacrificeSucceeded)이 아닙니다");
                follow.Add(trait);
            }
            return new OfficialMonsterTraitBundle(MonsterId, Traits, CardFollowUps.Concat(follow).ToList().AsReadOnly());
        }
    }

    /// <summary>
    /// 공식 몬스터 특성 묶기 API (RT90-01, IMP-044 인수 인터페이스 RT90-AC-08).
    /// IMP-044는 `AllyMonsterDef` 변환 때 <see cref="Bind"/>(필요하면 <see cref="OfficialMonsterTraitBundle.WithCard"/>)로 묶음을 만들고
    /// <see cref="AttachTo"/>로 몬스터 카드 정의에 붙인다. 실행은 <see cref="OfficialMonsterTraitRuntime"/>이 기존 TriggerBus·큐 경로로 한다.
    /// </summary>
    public static class OfficialMonsterTraits
    {
        public const string WorkId = "IMP-090";

        /// <summary>`RD-18` §6.17 IMP-090 주 구현 45종 (C 43 + D 2).</summary>
        public static readonly IReadOnlyCollection<string> AssignedEffectIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "EFF.MON.COM.G10", "EFF.MON.COM.G11", "EFF.MON.COM.G26", "EFF.MON.COM.G12",
            "EFF.MON.ELE.NM05", "EFF.MON.ELE.NM06", "EFF.MON.ELE.NM07", "EFF.MON.ELE.NM08", "EFF.MON.ELE.NM09", "EFF.MON.ELE.NM10",
            "EFF.MON.ELE.NM11", "EFF.MON.ELE.NM12", "EFF.MON.ELE.NM13", "EFF.MON.ELE.NM15",
            "EFF.MON.ELE.TP01.A", "EFF.MON.ELE.TP01.B", "EFF.MON.ELE.TP02.A", "EFF.MON.ELE.TP02.B", "EFF.MON.ELE.TP03.A", "EFF.MON.ELE.TP03.B",
            "EFF.MON.ELE.FS01.A", "EFF.MON.ELE.FS01.B", "EFF.MON.ELE.FS02", "EFF.MON.ELE.FS03", "EFF.MON.ELE.FS04", "EFF.MON.ELE.FS05",
            "EFF.MON.ELE.FS06", "EFF.MON.ELE.FS07",
            "EFF.MON.NEC.NM05", "EFF.MON.NEC.NM06", "EFF.MON.NEC.NM07", "EFF.MON.NEC.NM08", "EFF.MON.NEC.NM09", "EFF.MON.NEC.NM10",
            "EFF.MON.NEC.NM11", "EFF.MON.NEC.NM12", "EFF.MON.NEC.NM13", "EFF.MON.NEC.NM14", "EFF.MON.NEC.NM15",
            "EFF.MON.NEC.TP01.A", "EFF.MON.NEC.TP01.B", "EFF.MON.NEC.TP02.A", "EFF.MON.NEC.TP02.B", "EFF.MON.NEC.TP03.A", "EFF.MON.NEC.TP03.B",
        };

        /// <summary>
        /// `AllyMonsterDef` 1행의 특성(`effectId` 또는 `effectIds`, 배열 순서)을 묶는다. IMP-090 배정이 아니면 확장에 묻고,
        /// 받는 쪽이 없으면 예외로 거부한다 (fail-closed). 특성이 없는 정의는 빈 묶음이다.
        /// </summary>
        public static OfficialMonsterTraitBundle Bind(DataRow monster, Func<string, string, DataRow> lookup,
            IReadOnlyList<IOfficialMonsterTraitFamily> families = null)
        {
            const string t = SchemaTableNames.AllyMonsterDef;
            if (monster == null) throw new OfficialCombatDataException(t, "", "id", "AllyMonsterDef 행이 없습니다");
            if (lookup == null) throw new ArgumentNullException(nameof(lookup));
            string id = monster.Str("id");
            string kind = monster.Str("kind");
            if ((id.StartsWith("RD15_M_BEA_", StringComparison.Ordinal) || id.StartsWith("RD15_M_HOL_", StringComparison.Ordinal))
                && families?.Any(family => family is OfficialBeaHolMonsterTraitFamily) == true)
            {
                var errors = new List<DataValidationError>();
                MonsterTraitSchema.ValidateMonsterAttributes(id, monster, errors);
                if (errors.Count > 0)
                    throw new OfficialCombatDataException(t, id, "effectIds", errors[0].ToString());
            }
            if (kind != "Normal" && kind != "Fusion" && kind != "Evolution")
                throw new OfficialCombatDataException(t, id, "kind", "Normal·Fusion·Evolution 몬스터만 묶습니다 (토큰은 OfficialTokenDefinition)");
            string single = OfficialRows.OptionalString(monster, "effectId");
            var many = OfficialRows.List(monster, "effectIds");
            if (single != null && many != null) throw new OfficialCombatDataException(t, id, "effectIds", "effectId와 effectIds를 함께 쓸 수 없습니다");
            var ids = single != null ? new List<string> { single } : (many ?? Array.Empty<object>()).Select(x => x as string).ToList();
            if (ids.Any(string.IsNullOrEmpty) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
                throw new OfficialCombatDataException(t, id, "effectIds", "빈 값·중복 특성");
            var traits = new List<OfficialMonsterTrait>();
            foreach (string effectId in ids)
            {
                var row = lookup(SchemaTableNames.EffectDef, effectId)
                    ?? throw new OfficialCombatDataException(SchemaTableNames.EffectDef, effectId, "id", "EffectDef가 없습니다");
                if (AssignedEffectIds.Contains(effectId))
                {
                    var trait = OfficialMonsterTrait.FromRow(row, lookup);
                    if (trait.Trigger == OfficialTraitTrigger.SacrificeSucceeded)
                        throw new OfficialCombatDataException(t, id, "effectIds", effectId + "은(는) 카드 수준 희생 후속입니다 (WithCard)");
                    traits.Add(trait);
                    continue;
                }
                OfficialMonsterTrait extended = null;
                foreach (var family in families ?? Array.Empty<IOfficialMonsterTraitFamily>())
                {
                    var ext = family?.TryBind(row, lookup);
                    if (ext == null) continue;
                    if (ext.EffectId != effectId) throw new OfficialCombatDataException(t, id, "effectIds", "확장 특성 ID 불일치: " + effectId);
                    if (ext is OfficialBeaHolMonsterTraitFamily.Binding binding)
                    {
                        var code = effectId.Split('.');
                        if (id != $"RD15_M_{code[2]}_{code[3]}" || monster.Str("classId") != "CLASS." + code[2]
                            || kind != (code[3].StartsWith("EV", StringComparison.Ordinal) ? "Evolution" : "Normal"))
                            throw new OfficialCombatDataException(t, id, "effectIds", "BEA·HOL 공식 특성 소유자 불일치");
                        extended = binding.Trait;
                    }
                    else extended = OfficialMonsterTrait.FromExtension(ext, family.WorkId);
                    break;
                }
                traits.Add(extended ?? throw new OfficialCombatDataException(t, id, "effectIds", effectId + "은(는) 지원하지 않는 특성입니다"));
            }
            return new OfficialMonsterTraitBundle(id, traits.AsReadOnly(), Array.Empty<OfficialMonsterTrait>());
        }

        /// <summary>몬스터 카드 정의에 묶음을 붙인다. 다른 공식 실행 정의를 가진 카드·몬스터가 아닌 카드는 거부한다.</summary>
        public static void AttachTo(CardDefinition def, OfficialMonsterTraitBundle bundle)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));
            if (bundle == null) throw new ArgumentNullException(nameof(bundle));
            if (def.Type != CardType.Monster || def.Official != null || def.OfficialComposite != null || def.OfficialMonsterTraits != null)
                throw new OfficialCombatDataException(SchemaTableNames.CardDef, def.Id ?? "", "kind", "특성을 붙일 수 없는 카드 정의입니다");
            def.OfficialMonsterTraits = bundle;
        }
    }

    /// <summary>배치된 개체 1기의 특성 상태: 묶음·사전 선택·개체별 한도. 새 개체(재소환·부활·토큰)는 새 상태다.</summary>
    internal sealed class OfficialMonsterTraitState
    {
        internal OfficialMonsterTraitBundle Bundle;
        internal BattleEntityId? AttachedEntityId;
        internal RuntimeUnit PreselectedTarget;
        internal BattleEntityId? PreselectedTargetId;
        private readonly Dictionary<string, (int Round, int RoundCount, int CombatCount)> _counts =
            new Dictionary<string, (int, int, int)>(StringComparer.Ordinal);

        internal OfficialMonsterTraitState(OfficialMonsterTraitBundle bundle) => Bundle = bundle;

        internal (int Round, int RoundCount, int CombatCount) Count(string effectId) =>
            _counts.TryGetValue(effectId, out var c) ? c : (0, 0, 0);

        internal void Consume(string effectId, int round)
        {
            var c = Count(effectId);
            _counts[effectId] = (round, c.Round == round ? c.RoundCount + 1 : 1, c.CombatCount + 1);
        }
    }

    /// <summary>전투 범위 원장: 원본 카드 한도와 F15 중복 키. 새 전투 세션이면 새 원장이다 (저장·복원 없음, RD-19).</summary>
    internal sealed class OfficialMonsterTraitLedger
    {
        internal readonly BattleSessionId Session;
        internal readonly Dictionary<(string Key, string EffectId), int> OriginalCard = new Dictionary<(string, string), int>();
        internal readonly HashSet<(string EffectId, BattleEntityId Result)> BundledResults = new HashSet<(string, BattleEntityId)>();

        internal OfficialMonsterTraitLedger(BattleSessionId session) => Session = session;
    }

    public sealed partial class BattleContext
    {
        private OfficialMonsterTraitLedger _monsterTraitLedger;

        internal OfficialMonsterTraitLedger MonsterTraitLedger =>
            _monsterTraitLedger != null && _monsterTraitLedger.Session.Equals(SessionId)
                ? _monsterTraitLedger
                : (_monsterTraitLedger = new OfficialMonsterTraitLedger(SessionId));
    }

    /// <summary>
    /// 공식 몬스터 특성 실행 (RT90-02~05). 등록은 개체 배치 때 1회(<see cref="OnPlaced"/>)와 정의가 바뀔 때, 실행은 Trigger 큐 액션이며
    /// 실행 직전에 출처·대상·한도를 다시 확인한다. 한도는 실제 성공 때만 소비한다. 구독 해제는 기존 사망·퇴역 경로만 한다.
    /// </summary>
    internal static class OfficialMonsterTraitRuntime
    {
        internal static OfficialTraitPreselection PreselectionOf(CardDefinition def) =>
            def?.OfficialMonsterTraits?.Preselection ?? OfficialTraitPreselection.None;

        internal static bool HasSacrificeFollowUps(CardDefinition def) =>
            def?.OfficialMonsterTraits != null && def.OfficialMonsterTraits.CardFollowUps.Count > 0;

        /// <summary><see cref="MonsterFactory.FromCard"/>: 정의의 묶음으로 개체 상태를 만들고 특성을 선언한다 (BLOOD_MARK 무특성 판정과 일치).</summary>
        internal static void Prepare(RuntimeMonster monster, CardDefinition def)
        {
            var bundle = def?.OfficialMonsterTraits;
            if (monster == null || bundle == null) return;
            monster.OfficialTraitState = new OfficialMonsterTraitState(bundle);
            OfficialCardRuntime.DeclareMonsterTraits(monster, bundle.Traits.Select(x => x.EffectId));
            monster.OfficialAttackTrait = bundle.AttackTrait;
        }

        internal static void OnEvolved(BattleContext ctx, RuntimeMonster monster, CardDefinition definition)
        {
            if (Rebind(monster, definition)) OnPlaced(ctx, monster);
        }

        /// <summary>
        /// 원소 변환 (`RD-15` 원소 부여): 새 정의의 특성으로 바꾸되 소환이 아니므로 소환 시 특성은 발동도 등록도 하지 않는다.
        /// 공격·피격·턴 시작 특성은 묶음에서 읽히고, 그 밖의 반응 특성은 여기서 등록한다. 이전 정의의 구독은 부르는 쪽이 먼저 해제한다.
        /// </summary>
        internal static void OnTransformed(BattleContext ctx, RuntimeMonster monster, CardDefinition definition)
        {
            if (!Rebind(monster, definition) || !monster.EntityId.HasValue) return;
            var state = monster.OfficialTraitState;
            state.AttachedEntityId = monster.EntityId;
            foreach (var trait in state.Bundle.Traits)
                if (trait.Trigger != OfficialTraitTrigger.OnSummon) Attach(ctx, monster, trait);
        }

        /// <summary>개체의 특성 묶음·선언·공격 특성을 새 정의로 바꾼다. 특성을 다시 등록해야 하면 true.</summary>
        private static bool Rebind(RuntimeMonster monster, CardDefinition definition)
        {
            var next = definition.OfficialMonsterTraits;
            var state = monster.OfficialTraitState;
            if (state == null && next == null) return false;
            monster.OfficialDeclaredTraits.Clear();
            monster.OfficialAttackTrait = null;
            monster.OfficialTraitRound = 0;
            monster.OfficialTraitRoundSuccesses = 0;
            if (next == null)
            {
                monster.OfficialTraitState = null;
                return false;
            }
            if (state == null)
            {
                Prepare(monster, definition);
            }
            else
            {
                state.Bundle = next;
                state.AttachedEntityId = null;
                state.PreselectedTarget = null;
                state.PreselectedTargetId = null;
                OfficialCardRuntime.DeclareMonsterTraits(monster, next.Traits.Select(x => x.EffectId));
                monster.OfficialAttackTrait = next.AttackTrait;
            }
            return true;
        }

        internal static bool IsSelectableAlly(BattleContext ctx, RuntimeMonster ally, OfficialTraitPreselection selection) =>
            IsLiveFieldAlly(ctx, ally) && ally.IsTargetable && (selection == OfficialTraitPreselection.HealableAlly
                ? CanHeal(ally)
                : ally.Statuses.Stacks(StatusType.Poison) > 0);

        private static bool CanHeal(RuntimeMonster ally) => !ally.Flags.CannotHeal && ally.CurrentHP < ally.MaxHP.FinalValue;

        /// <summary>소환 사용 요청의 사전 선택을 개체에 고정한다 (실행 때 같은 개체인지 다시 확인, 재지정 없음).</summary>
        internal static void Preselect(RuntimeMonster monster, RuntimeUnit target) => Preselect(monster, target, target?.EntityId);

        /// <summary>선택 시점의 개체 ID로 고정한다 (전장 융합은 ① 검증 때의 ID).</summary>
        internal static void Preselect(RuntimeMonster monster, RuntimeUnit target, BattleEntityId? expectedId)
        {
            var state = monster?.OfficialTraitState;
            if (state == null || target == null) return;
            state.PreselectedTarget = target;
            state.PreselectedTargetId = expectedId;
        }

        /// <summary>전장 배치(소환·융합 결과·부활·토큰) 직후 1회: 이 개체의 특성 구독을 배열 순서로 등록한다.</summary>
        internal static void OnPlaced(BattleContext ctx, RuntimeMonster m)
        {
            var state = m?.OfficialTraitState;
            if (state == null || !m.EntityId.HasValue || state.AttachedEntityId.HasValue) return;
            state.AttachedEntityId = m.EntityId;
            foreach (var trait in state.Bundle.Traits)
                Attach(ctx, m, trait);
        }

        internal static void Attach(BattleContext ctx, RuntimeMonster m, OfficialMonsterTrait trait)
        {
            if (trait.Extension != null)
            {
                trait.Extension.Attach(ctx, m);
                return;
            }
            var captured = trait;
            switch (trait.Trigger)
            {
                case OfficialTraitTrigger.OnSummonOrSelfRevived:
                case OfficialTraitTrigger.OnSummon:
                    ctx.Triggers.Register(TriggerEventKind.AllySummoned, TriggerEffectClass.Other, m,
                        (x, info) => ReferenceEquals(info.Subject, m) ? Action(x, m, captured, y => ResolveOnSummon(y, m, captured)) : null);
                    if (trait.Trigger == OfficialTraitTrigger.OnSummonOrSelfRevived)
                        RegisterReaction(ctx, m, trait, TriggerEventKind.AllyRevived, self: true);
                    break;
                case OfficialTraitTrigger.OnSelfRevived:
                    RegisterReaction(ctx, m, trait, TriggerEventKind.AllyRevived, self: true);
                    break;
                case OfficialTraitTrigger.OtherAllyRevived:
                    RegisterReaction(ctx, m, trait, TriggerEventKind.AllyRevived, self: false);
                    break;
                case OfficialTraitTrigger.OtherAllyEvolved:
                    RegisterReaction(ctx, m, trait, TriggerEventKind.AllyEvolved, self: false);
                    break;
                case OfficialTraitTrigger.OtherAllyActualHealed:
                    RegisterReaction(ctx, m, trait, TriggerEventKind.AllyActualHealed, self: false);
                    break;
                case OfficialTraitTrigger.OnDeath:
                    ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, m,
                        (x, info) => Reaction(x, m, captured, y => ResolveOnDeath(y, m, captured), ownerMustLive: false));
                    break;
                case OfficialTraitTrigger.OtherAllyDied:
                    ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, m,
                        (x, info) => IsOtherAlly(m, info.Subject) && (captured.Filter != OfficialTraitFilter.TokenOnly || ((RuntimeMonster)info.Subject).IsToken)
                            ? Reaction(x, m, captured, y => ResolveSelf(y, m, captured)) : null);
                    break;
                case OfficialTraitTrigger.OtherAllySacrificed:
                    ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, m,
                        (x, info) => info.IsSacrifice && IsOtherAlly(m, info.Subject) ? Reaction(x, m, captured, y => ResolveSacrificed(y, m, captured)) : null);
                    break;
                case OfficialTraitTrigger.OnKill:
                    ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, m,
                        (x, info) => IsOwnDirectAttackKill(x, m, info) ? Action(x, m, captured, y => captured.Kind == OfficialTraitKind.ExtraAttack
                            ? GrantExtraAttack(y, m, captured) : ResolveSelf(y, m, captured)) : null);
                    break;
                case OfficialTraitTrigger.FusionResultPlaced:
                    ctx.Triggers.Register(TriggerEventKind.AllyFused, TriggerEffectClass.Other, m, (x, info) =>
                    {
                        if (!(info.Subject is RuntimeMonster result) || ReferenceEquals(result, m) || !result.IsFusionResult || !result.EntityId.HasValue) return null;
                        var resultId = result.EntityId.Value;
                        return Reaction(x, m, captured, y => ResolveFusionPlaced(y, m, captured, result, resultId));
                    });
                    break;
                // AfterDirectAttack(TK03 형태)·OnAttack·AfterDirectAttackReceived: DamageAction 직접 공격 B1 (OnDirectAttack).
                // PlayerTurnStart: TurnFlow (OnPlayerTurnStart). SacrificeSucceeded: 희생 카드 후속 단계 (OnSacrificeSucceeded).
            }
        }

        private static void RegisterReaction(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait,
            TriggerEventKind kind, bool self)
        {
            ctx.Triggers.Register(kind, TriggerEffectClass.Other, owner, (battle, info) =>
            {
                if (!(info.Subject is RuntimeMonster subject) || !subject.EntityId.HasValue
                    || !(self ? ReferenceEquals(subject, owner) : IsOtherAlly(owner, subject)))
                    return null;
                var subjectId = subject.EntityId.Value;
                return Reaction(battle, owner, trait, current =>
                    subject.EntityId.Equals(subjectId) && IsLiveFieldAlly(current, subject)
                    && ResolveReaction(current, owner, trait, subject, subjectId));
            });
        }

        private static bool ResolveReaction(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait,
            RuntimeMonster subject, BattleEntityId subjectId)
        {
            if (trait.Kind == OfficialTraitKind.EvolutionOrRevivalBundle)
            {
                var key = (trait.EffectId, subjectId);
                bool revival = trait.Trigger == OfficialTraitTrigger.OtherAllyRevived;
                if (revival && ctx.MonsterTraitLedger.BundledResults.Contains(key)) return false;
                bool attack = ctx.TryModifyAttack(subject, trait.BundleAtk);
                int before = subject.Statuses.Stacks(StatusType.Shield);
                subject.Statuses.Apply(StatusType.Shield, trait.BundleShield, ctx);
                bool applied = attack || subject.Statuses.Stacks(StatusType.Shield) > before;
                if (applied && revival) ctx.MonsterTraitLedger.BundledResults.Add(key);
                return applied;
            }
            if (trait.Scope == OfficialTraitScope.EvolvedAlly || trait.Scope == OfficialTraitScope.RevivedAlly)
                return Shield(ctx, owner, trait, new List<RuntimeMonster> { subject });
            if (trait.Scope == OfficialTraitScope.EarliestLivingEnemy)
            {
                var enemy = ctx.Enemies.Where(e => !e.DeathConfirmed && ctx.IsValidLiveUnit(e, requireTargetable: true))
                    .OrderBy(e => e.EntityId.Value.Sequence).FirstOrDefault();
                if (enemy == null) return false;
                var damage = new DamageAction { Source = owner, Target = enemy, BaseDamage = trait.Amount, IgnoreAttackerWeak = true,
                    EventSource = BattleEventSource.Trigger, AttributionCardId = trait.EffectId };
                damage.Execute(ctx);
                return damage.Applied;
            }
            return ResolveOnSummon(ctx, owner, trait);
        }

        // ---------- 시점 훅 ----------

        /// <summary>
        /// 직접 공격 B1 뒤, 사망 확정 전 (`DamageAction`, TK03 등록과 같은 자리). 반격·반사·광역·지속·처형 피해는 부르지 않는다.
        /// 아군 공격자의 OnAttack, 적 직접 공격을 받은 아군의 AfterDirectAttackReceived를 등록한다.
        /// </summary>
        internal static void OnDirectAttack(BattleContext ctx, RuntimeUnit attacker, RuntimeUnit target, bool targetWillDie, bool attackerWillDie, int? cause)
        {
            // OnAttack: 사망 확정되는 대상에는 적용할 것이 없으므로 등록하지 않는다 (진단 잡음 없음).
            if (attacker is RuntimeMonster owner && owner.Team == TeamType.Player && owner.OfficialTraitState != null && target != null && !targetWillDie)
            {
                var targetId = target.EntityId;
                foreach (var trait in owner.OfficialTraitState.Bundle.Traits.Where(x => x.Extension == null && x.Trigger == OfficialTraitTrigger.OnAttack))
                {
                    var captured = trait;
                    Enqueue(ctx, owner, Action(ctx, owner, captured, y =>
                        IsLiveEnemy(y, target, targetId, captured.EffectId) && ApplyStatus(y, owner, captured, target, captured.Amount)), cause);
                }
            }
            if (target is RuntimeMonster victim && victim.Team == TeamType.Player && victim.OfficialTraitState != null
                && attacker is RuntimeEnemy enemy && !targetWillDie && !attackerWillDie)
            {
                var enemyId = enemy.EntityId;
                foreach (var trait in victim.OfficialTraitState.Bundle.Traits.Where(x => x.Extension == null && x.Trigger == OfficialTraitTrigger.AfterDirectAttackReceived))
                {
                    var captured = trait;
                    if (!Available(ctx, victim, captured)) continue;
                    Enqueue(ctx, victim, Action(ctx, victim, captured, y =>
                        IsLiveEnemy(y, enemy, enemyId, captured.EffectId) && ApplyStatus(y, victim, captured, enemy, captured.Amount)), cause,
                        OwnOrigin(victim)); // 지금 출처는 때린 적이다. 이 효과의 원천은 맞은 몬스터다.
                }
            }
        }

        /// <summary>플레이어 턴 시작 (TurnFlow, 기존 몬스터 턴 시작 효과 뒤): 살아 있는 개체를 등장 순서로, 특성은 배열 순서로 등록한다.</summary>
        internal static void OnPlayerTurnStart(BattleContext ctx)
        {
            var owners = ctx.Allies.Where(a => a.OfficialTraitState != null && ctx.IsValidLiveUnit(a, requireTargetable: false)
                    && ctx.Field.PositionOf(a).HasValue)
                .OrderBy(a => a.EntityId.Value.Sequence).ToList();
            foreach (var owner in owners)
                foreach (var trait in owner.OfficialTraitState.Bundle.Traits.Where(x => x.Extension == null && x.Trigger == OfficialTraitTrigger.PlayerTurnStart))
                {
                    var captured = trait;
                    if (!Available(ctx, owner, captured)) continue;
                    Enqueue(ctx, owner, Action(ctx, owner, captured, y => ResolvePlayerTurnStart(y, owner, captured)), null);
                }
        }

        /// <summary>
        /// 희생 몬스터 카드의 후속 단계 (희생 Main·소환 Main과 그 Death·Trigger 처리 뒤). 실제 희생 0 또는 실제 소환 실패면 없음.
        /// 카드 후속 효과를 카드 `effectIds` 순서로 처리한 뒤, 소환된 개체의 OtherAllySacrificed 특성을 자기 카드의 실제 희생 수만큼 처리한다
        /// (`RD-15` R3-B 공포의 군주 "자기 효과에 의한 유효한 다른 아군 희생도 동일 증가 한도에서 처리").
        /// </summary>
        internal static void OnSacrificeSucceeded(BattleContext ctx, CardPlay play)
        {
            var owner = play.Summoned;
            var state = owner?.OfficialTraitState;
            if (state == null || play.ActualSacrifices < 1) return;
            if (!owner.EntityId.HasValue || !ctx.IsValidLiveUnit(owner, requireTargetable: false) || !ctx.Field.PositionOf(owner).HasValue)
            {
                ctx.RecordDiagnostic("TraitSkipped:SacrificeFollowUp:NotSummoned", owner);
                return;
            }
            foreach (var trait in state.Bundle.CardFollowUps)
                Run(ctx, owner, trait, y => ResolveSacrificeFollowUp(y, owner, trait, play));
            for (int i = 0; i < play.ActualSacrifices; i++)
                foreach (var trait in state.Bundle.Traits.Where(x => x.Extension == null && x.Trigger == OfficialTraitTrigger.OtherAllySacrificed))
                    Run(ctx, owner, trait, y => ResolveSacrificed(y, owner, trait));
        }

        // ---------- 실행 ----------

        private static BattleAction Action(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait, Func<BattleContext, bool> resolve,
            bool ownerMustLive = true)
        {
            if (!Available(ctx, owner, trait)) return null;
            var ownerId = owner.EntityId;
            var bundle = owner.OfficialTraitState.Bundle;
            return new EffectAction(BattleActionType.Trigger, trait.EffectId, x =>
            {
                if (!ReferenceEquals(bundle, owner.OfficialTraitState?.Bundle)) return;
                if (ownerMustLive && !IsLiveFieldAlly(x, owner)) return;
                if (ownerMustLive && !Equals(ownerId, owner.EntityId)) return;
                Run(x, owner, trait, resolve);
            });
        }

        /// <summary>
        /// 전장 반응(사망·다른 아군 사망·희생·진화·융합 배치·부활·회복). 그 일을 일으킨 카드·적·유물이 아니라 반응한 몬스터가 원천이다
        /// (`RD-10` §10, `RD-21` §17.2). 소환 시 특성과 카드의 희생 후속은 카드가 원천이므로 <see cref="Action"/>을 쓴다.
        /// </summary>
        private static BattleAction Reaction(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait, Func<BattleContext, bool> resolve,
            bool ownerMustLive = true)
        {
            var action = Action(ctx, owner, trait, resolve, ownerMustLive);
            if (action != null) action.Origin = OwnOrigin(owner);
            return action;
        }

        /// <summary>직접 등록 액션: 출처가 같은 개체로 살아 있어야 실행한다 (TriggerBus를 거치지 않는 시점 훅).</summary>
        private static void Enqueue(BattleContext ctx, RuntimeMonster owner, BattleAction action, int? cause, StatusOrigin origin = null)
        {
            if (action == null) return;
            var ownerId = owner.EntityId;
            action.CauseEventSequence = cause;
            action.Origin = origin;
            action.QualificationSource = owner;
            action.ExecutionQualification = x => !owner.IsDead && Equals(ownerId, owner.EntityId);
            ctx.Queue.EnqueueTrigger(action);
        }

        /// <summary>실행 직전 한도 재확인 → 해결 → 실제 성공이면 모든 한도를 같은 성공으로 1 소비한다.</summary>
        private static void Run(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait, Func<BattleContext, bool> resolve)
        {
            if (!Available(ctx, owner, trait))
            {
                ctx.RecordDiagnostic($"TraitSkipped:{trait.EffectId}:LimitReached", owner);
                return;
            }
            var previousMeasured = ctx.CurrentMeasurementSource;
            ctx.CurrentMeasurementSource = BattleMeasurementSource.OfUnit(owner); // 관측 이름표만 바꾼다.
            // 소환 시 특성처럼 카드가 원천이면 그대로 둔다. 전장 반응은 등록할 때 이미 자기 원천을 밝힌다 (Reaction).
            // 아무도 밝히지 않았을 때는 이 몬스터가 원천이다 (RD-10 §10).
            var previousOrigin = ctx.CurrentOrigin;
            if (previousOrigin == null) ctx.CurrentOrigin = OwnOrigin(owner);
            try
            {
                if (resolve(ctx)) Consume(ctx, owner, trait);
            }
            finally
            {
                ctx.CurrentMeasurementSource = previousMeasured;
                ctx.CurrentOrigin = previousOrigin;
            }
        }

        private static StatusOrigin OwnOrigin(RuntimeMonster owner) => new StatusOrigin { Source = BattleEventSource.Trigger, Actor = owner };

        internal static bool Available(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait)
        {
            if (!trait.HasLimit) return true;
            var state = owner.OfficialTraitState;
            var c = state.Count(trait.CountKey);
            if (trait.RoundLimit > 0 && c.Round == ctx.Turn && c.RoundCount >= trait.RoundLimit) return false;
            if (trait.EntityCombatLimit > 0 && c.CombatCount >= trait.EntityCombatLimit) return false;
            if (trait.OriginalCardCombatLimit > 0
                && ctx.MonsterTraitLedger.OriginalCard.TryGetValue(OriginalCardKey(owner, trait), out int used) && used >= trait.OriginalCardCombatLimit)
                return false;
            return true;
        }

        /// <summary>한도가 있는 특성의 남은 횟수. <see cref="Available"/>이 보는 값과 같은 기록을 읽기만 한다.</summary>
        internal static List<TraitLimitView> LimitsOf(BattleContext ctx, RuntimeMonster owner)
        {
            var limits = new List<TraitLimitView>();
            void Add(TraitLimitView trait, TraitLimitScope scope, int max, int used)
            {
                if (max > 0) limits.Add(new TraitLimitView
                {
                    EffectId = trait.EffectId, Trigger = trait.Trigger, Kind = trait.Kind, Target = trait.Target, Status = trait.Status, TokenOnly = trait.TokenOnly,
                    Scope = scope, Max = max, Remaining = Math.Max(0, max - used)
                });
            }
            // 직접 공격 후 특성의 라운드 성공은 개체에 따로 센다 (EnqueueAfterDirectAttackTrait).
            int attacks = owner.OfficialTraitRound == ctx.Turn ? owner.OfficialTraitRoundSuccesses : 0;
            var state = owner.OfficialTraitState;
            if (state == null)
            {
                var attack = owner.OfficialAttackTrait;
                if (attack != null) Add(Attack(attack), TraitLimitScope.Round, attack.RoundLimit, attacks);
                return limits;
            }
            foreach (var trait in state.Bundle.Traits)
            {
                if (!trait.HasLimit) continue;
                var c = state.Count(trait.CountKey);
                int card = 0;
                if (trait.OriginalCardCombatLimit > 0) ctx.MonsterTraitLedger.OriginalCard.TryGetValue(OriginalCardKey(owner, trait), out card);
                var shown = trait.AttackTrait != null ? Attack(trait.AttackTrait) : new TraitLimitView
                {
                    EffectId = trait.EffectId, Trigger = trait.Trigger, Kind = trait.Kind, Target = trait.Scope, Status = trait.Status, TokenOnly = trait.Filter == OfficialTraitFilter.TokenOnly
                };
                Add(shown, TraitLimitScope.Round, trait.RoundLimit, trait.AttackTrait != null ? attacks : c.Round == ctx.Turn ? c.RoundCount : 0);
                Add(shown, TraitLimitScope.Entity, trait.EntityCombatLimit, c.CombatCount);
                Add(shown, TraitLimitScope.OriginalCard, trait.OriginalCardCombatLimit, card);
            }
            return limits;

            TraitLimitView Attack(OfficialAllyAttackTrait attack) => new TraitLimitView
            {
                EffectId = attack.EffectId, Trigger = OfficialTraitTrigger.AfterDirectAttack, Kind = OfficialTraitKind.ApplyStatus, Target = OfficialTraitScope.DirectAttackTarget, Status = attack.Status
            };
        }

        private static void Consume(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait)
        {
            if (!trait.HasLimit) return;
            owner.OfficialTraitState.Consume(trait.CountKey, ctx.Turn);
            if (trait.OriginalCardCombatLimit > 0)
            {
                var key = OriginalCardKey(owner, trait);
                ctx.MonsterTraitLedger.OriginalCard.TryGetValue(key, out int used);
                ctx.MonsterTraitLedger.OriginalCard[key] = used + 1;
            }
        }

        /// <summary>원본 카드 인스턴스 + 효과 ID (사망·부활·재소환에도 유지). 카드 없는 개체는 그 개체가 키다.</summary>
        private static (string, string) OriginalCardKey(RuntimeMonster owner, OfficialMonsterTrait trait) =>
            (owner.SourceCard != null ? "C" + owner.SourceCard.InstanceId : "E" + owner.EntityId, trait.EffectId);

        private static bool ResolveOnSummon(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait)
        {
            switch (trait.Kind)
            {
                case OfficialTraitKind.Heal:
                    return Heal(ctx, owner, trait);
                case OfficialTraitKind.RemoveStatus:
                    var target = AllyTargets(ctx, owner, trait).SingleOrDefault();
                    if (target == null) return false;
                    target.Statuses.Remove(trait.Status.Value);
                    return true;
                case OfficialTraitKind.Shield:
                    if (trait.Filter == OfficialTraitFilter.AnyEnemyHasBurn
                        && !ctx.Enemies.Any(e => ctx.IsValidLiveUnit(e, requireTargetable: false) && e.Statuses.Stacks(StatusType.Burn) > 0))
                        return Skip(ctx, owner, trait, "NoBurnedEnemy");
                    return Shield(ctx, owner, trait, AllyTargets(ctx, owner, trait));
                case OfficialTraitKind.ApplyStatus:
                    if (trait.Scope == OfficialTraitScope.EnemyOne)
                    {
                        var state = owner.OfficialTraitState;
                        var enemy = state.PreselectedTarget as RuntimeEnemy;
                        return enemy != null && IsLiveEnemy(ctx, enemy, state.PreselectedTargetId, trait.EffectId)
                            && ApplyStatus(ctx, owner, trait, enemy, trait.Amount);
                    }
                    return ApplyStatusAll(ctx, owner, trait, OfficialCardRuntime.LockedEnemyMonsters(ctx));
                case OfficialTraitKind.Damage:
                    return SkillDamage(ctx, owner, trait);
                case OfficialTraitKind.CreateToken:
                    return CreateTokens(ctx, owner, trait);
                case OfficialTraitKind.SummonDamageThenBurn:
                    return SummonDamageThenBurn(ctx, owner, trait);
                default:
                    return false;
            }
        }

        private static bool ResolveOnDeath(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait)
        {
            if (trait.Kind == OfficialTraitKind.CreateToken) return CreateTokens(ctx, owner, trait);
            // EarliestAppearedEnemy: 실행 시점 유효 적 중 가장 먼저 등장한 적 (보스 본체 포함).
            var enemy = ctx.Enemies.Where(e => ctx.IsValidLiveUnit(e, requireTargetable: true) && !e.DeathConfirmed)
                .OrderBy(e => e.EntityId.Value.Sequence).FirstOrDefault();
            return enemy == null ? Skip(ctx, owner, trait, "NoCandidate") : ApplyStatus(ctx, owner, trait, enemy, trait.Amount);
        }

        private static bool ResolveSelf(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait)
        {
            if (!IsLiveFieldAlly(ctx, owner)) return false;
            if (trait.Kind == OfficialTraitKind.AllyAtkAdd) return ctx.TryModifyAttack(owner, trait.Amount);
            return Shield(ctx, owner, trait, new List<RuntimeMonster> { owner });
        }

        private static bool ResolveSacrificed(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait) =>
            trait.Kind == OfficialTraitKind.AllyAtkAdd
                ? IsLiveFieldAlly(ctx, owner) && ctx.TryModifyAttack(owner, trait.Amount)
                : ApplyStatusAll(ctx, owner, trait, OfficialCardRuntime.LockedEnemyMonsters(ctx));

        private static bool ResolvePlayerTurnStart(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait) =>
            ResolveOnSummon(ctx, owner, trait);

        private static bool Heal(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait)
        {
            bool healed = false;
            foreach (var ally in AllyTargets(ctx, owner, trait))
                if (IsLiveFieldAlly(ctx, ally))
                    healed |= ctx.Heal(ally, trait.Amount, CardEffects.HealSrc(owner)) > 0;
            return healed;
        }

        private static bool ResolveSacrificeFollowUp(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait, CardPlay play)
        {
            switch (trait.Kind)
            {
                case OfficialTraitKind.Draw:
                    return ctx.Player.Deck.Draw(trait.Amount).Count > 0;
                case OfficialTraitKind.Shield:
                    return IsLiveFieldAlly(ctx, owner) && Shield(ctx, owner, trait, new List<RuntimeMonster> { owner });
                case OfficialTraitKind.Damage:
                    // 사전 지정 적에게 실제 희생 수 × amountPerSacrifice 고정 피해 1건 (DEF·Weak·Vulnerable 무시, Shield 흡수). 이탈하면 미적용, 재지정 없음.
                    var state = owner.OfficialTraitState;
                    var enemy = state.PreselectedTarget as RuntimeEnemy;
                    if (enemy == null || !IsLiveEnemy(ctx, enemy, state.PreselectedTargetId, trait.EffectId)) return false;
                    new DamageAction
                    {
                        Source = owner, Target = enemy, BaseDamage = trait.AmountPerSacrifice * play.ActualSacrifices,
                        IsStatusTick = true, EventSource = BattleEventSource.Trigger, AttributionCardId = trait.EffectId
                    }.Execute(ctx);
                    return true;
                default:
                    return false;
            }
        }

        private static bool ResolveFusionPlaced(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait, RuntimeMonster result, BattleEntityId resultId)
        {
            if (trait.Kind == OfficialTraitKind.ApplyStatus) return ApplyStatusAll(ctx, owner, trait, OfficialCardRuntime.LockedEnemyMonsters(ctx));
            if (!Equals(result.EntityId, resultId) || !IsLiveFieldAlly(ctx, result))
            {
                ctx.RecordInvalidTarget(trait.EffectId, result, expectedTargetId: resultId);
                return false;
            }
            if (trait.Kind == OfficialTraitKind.Shield) return Shield(ctx, owner, trait, new List<RuntimeMonster> { result });
            // F15: 같은 결과 개체에는 전투 중 1회 (여러 소유자 공유). 중복은 소비 없음.
            var key = (trait.EffectId, resultId);
            if (ctx.MonsterTraitLedger.BundledResults.Contains(key)) return Skip(ctx, owner, trait, "DuplicateResult");
            ctx.MonsterTraitLedger.BundledResults.Add(key);
            result.MaxHP.AdditiveModifier += trait.BundleMaxHp; // 현재 HP는 늘리지 않는다
            ctx.TryModifyAttack(result, trait.BundleAtk);
            result.Statuses.Apply(StatusType.Shield, trait.BundleShield, ctx); // Shield 상한에 걸려도 성공
            return true;
        }

        // ---------- 효과 ----------

        private static bool Shield(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait, List<RuntimeMonster> targets)
        {
            if (targets.Count == 0) return Skip(ctx, owner, trait, "NoCandidate");
            bool gained = false;
            foreach (var ally in targets)
            {
                int before = ally.Statuses.Stacks(StatusType.Shield);
                ally.Statuses.Apply(StatusType.Shield, trait.Amount, ctx);
                gained |= ally.Statuses.Stacks(StatusType.Shield) > before;
            }
            return gained;
        }

        private static bool ApplyStatus(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait, RuntimeUnit target, int amount)
        {
            var status = trait.Status.Value;
            int before = target.Statuses.Stacks(status);
            target.Statuses.Apply(status, amount, ctx, StatusSource.Of(owner, trait.EffectId));
            return target.Statuses.Stacks(status) > before;
        }

        private static bool ApplyStatusAll(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait, List<RuntimeEnemy> locked)
        {
            if (locked.Count == 0) return Skip(ctx, owner, trait, "NoCandidate");
            bool gained = false;
            foreach (var e in locked)
            {
                if (!ctx.IsValidLiveUnit(e, requireTargetable: false))
                {
                    ctx.RecordInvalidTarget(trait.EffectId, e);
                    continue;
                }
                gained |= ApplyStatus(ctx, owner, trait, e, trait.Amount);
            }
            return gained;
        }

        /// <summary>몬스터 능력 피해 (`SkillDamageFormula`): 기본 피해 − DEF·Vulnerable 적용, 출처의 Weak는 적용하지 않는다. 공격이 아니다.</summary>
        private static bool SkillDamage(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait)
        {
            var locked = OfficialCardRuntime.LockedEnemyMonsters(ctx);
            if (locked.Count == 0) return Skip(ctx, owner, trait, "NoCandidate");
            if (trait.Scope == OfficialTraitScope.EarliestLivingEnemyMonster)
            {
                new DamageAction { Source = owner, Target = locked[0], BaseDamage = trait.Amount, IgnoreAttackerWeak = true,
                    EventSource = BattleEventSource.Trigger, AttributionCardId = trait.EffectId }.Execute(ctx);
                return true;
            }
            new DamageGroupAction(locked.Select(e => new DamageGroupHit
            {
                Source = owner, Target = e, BaseDamage = trait.Amount, IsArea = true, IgnoreAttackerWeak = true,
                EventSource = BattleEventSource.Area, AttributionCardId = trait.EffectId
            }).ToList()).Execute(ctx);
            return true;
        }

        /// <summary>F14: 사전 지정 적 기본 피해 → 같은 대상이 실제 피해 사건 뒤 생존하면 Burn. 대상이 이탈했으면 전체 미적용.</summary>
        private static bool SummonDamageThenBurn(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait)
        {
            var state = owner.OfficialTraitState;
            var enemy = state.PreselectedTarget as RuntimeEnemy;
            var expected = state.PreselectedTargetId;
            if (enemy == null || !IsLiveEnemy(ctx, enemy, expected, trait.EffectId)) return false;
            var damage = new DamageAction { Source = owner, Target = enemy, BaseDamage = trait.Amount, IgnoreAttackerWeak = true,
                EventSource = BattleEventSource.Trigger, AttributionCardId = trait.EffectId };
            bool negated = enemy.Flags.Invincible;
            damage.Execute(ctx);
            if (negated || enemy.DeathConfirmed || !Equals(expected, enemy.EntityId) || !ctx.IsValidLiveUnit(enemy, requireTargetable: false)) return true;
            enemy.Statuses.Apply(StatusType.Burn, trait.FollowUpBurn, ctx, StatusSource.Of(owner, trait.EffectId));
            return true;
        }

        private static bool CreateTokens(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait)
        {
            if (!ctx.Field.AutoAllySlot().HasValue) return Skip(ctx, owner, trait, "NoEmptySlot");
            bool consumeOnCreate = trait.HasLimit;
            bool consumed = false;
            OfficialCompositeRuntime.CreateTokensFirstEmpty(ctx, trait.EffectId, trait.Token, trait.Amount, 0, _ =>
            {
                // `TokenCreated`: 실제로 배치된 때만 1 소비한다 (같은 발동의 여러 기는 한 번).
                if (!consumeOnCreate || consumed) return;
                consumed = true;
                Consume(ctx, owner, trait);
            });
            return false; // 소비는 배치 콜백에서 한다
        }

        private static bool GrantExtraAttack(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait)
        {
            if (!IsLiveFieldAlly(ctx, owner)) return false;
            owner.BonusAttacksThisTurn += trait.Amount;
            return true;
        }

        // ---------- 대상 ----------

        private static List<RuntimeMonster> AllyTargets(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait)
        {
            var others = ctx.Allies.Where(a => !ReferenceEquals(a, owner) && IsLiveFieldAlly(ctx, a))
                .OrderBy(a => a.EntityId.Value.Sequence).ToList();
            switch (trait.Scope)
            {
                case OfficialTraitScope.Self:
                    return IsLiveFieldAlly(ctx, owner) ? new List<RuntimeMonster> { owner } : new List<RuntimeMonster>();
                case OfficialTraitScope.OtherLivingAllyMonsters:
                case OfficialTraitScope.AllOtherAllyMonsters:
                    return others;
                case OfficialTraitScope.EarliestOtherLivingAlly:
                    return others.Take(1).ToList();
                case OfficialTraitScope.MostDamagedOtherHealableAllyTieByOrder:
                    return others.Where(CanHeal).OrderByDescending(a => a.MaxHP.FinalValue - a.CurrentHP).Take(1).ToList();
                case OfficialTraitScope.EarliestOtherLivingActiveIncompleteAlly:
                    return others.Where(a => OfficialSkillRuntime.IsActiveIncomplete(ctx, a)).Take(1).ToList();
                case OfficialTraitScope.OptionalSelectedOtherHealableAlly:
                case OfficialTraitScope.OptionalSelectedOtherPoisonedAlly:
                case OfficialTraitScope.OtherAllyOne:
                    var state = owner.OfficialTraitState;
                    var ally = state.PreselectedTarget as RuntimeMonster;
                    if (ally == null) return new List<RuntimeMonster>();
                    if (ReferenceEquals(ally, owner) || !Equals(state.PreselectedTargetId, ally.EntityId) || !IsLiveFieldAlly(ctx, ally))
                    {
                        ctx.RecordInvalidTarget(trait.EffectId, ally, expectedTargetId: state.PreselectedTargetId);
                        return new List<RuntimeMonster>();
                    }
                    if (trait.Scope == OfficialTraitScope.OptionalSelectedOtherHealableAlly
                        && !IsSelectableAlly(ctx, ally, OfficialTraitPreselection.HealableAlly))
                        return new List<RuntimeMonster>();
                    if (trait.Scope == OfficialTraitScope.OptionalSelectedOtherPoisonedAlly
                        && !IsSelectableAlly(ctx, ally, OfficialTraitPreselection.PoisonedAlly))
                        return new List<RuntimeMonster>();
                    return new List<RuntimeMonster> { ally };
                default:
                    return new List<RuntimeMonster>();
            }
        }

        private static bool IsOtherAlly(RuntimeMonster owner, RuntimeUnit subject) =>
            subject is RuntimeMonster other && !ReferenceEquals(other, owner) && other.Team == TeamType.Player;

        private static bool IsLiveFieldAlly(BattleContext ctx, RuntimeMonster m) =>
            m != null && !m.DeathConfirmed && ctx.IsValidLiveUnit(m, requireTargetable: false) && ctx.Allies.Contains(m) && ctx.Field.PositionOf(m).HasValue;

        private static bool IsLiveEnemy(BattleContext ctx, RuntimeUnit unit, BattleEntityId? expected, string effectId)
        {
            if (unit is RuntimeEnemy e && Equals(expected, e.EntityId) && !e.DeathConfirmed && ctx.IsValidLiveUnit(e, requireTargetable: false)
                && ctx.Enemies.Contains(e))
                return true;
            ctx.RecordInvalidTarget(effectId, unit, expectedTargetId: expected);
            return false;
        }

        /// <summary>처치 효과 조건 `OwnDirectAttackDamage`: 처치 원인 피해 사건이 이 개체의 직접 공격 B1이다 (반격·스킬·지속·사망 효과·희생 제외).</summary>
        private static bool IsOwnDirectAttackKill(BattleContext ctx, RuntimeMonster owner, TriggerEventInfo info)
        {
            var record = info.DeathRecord;
            if (info.IsSacrifice || record == null || record.Kind != DeathKind.Damage || !record.CauseDamageEventSequence.HasValue) return false;
            var cause = ctx.Events.FindActiveEvent(record.CauseDamageEventSequence.Value);
            return cause != null && cause.Kind == BattleEventKind.DamageApplied && cause.Source == BattleEventSource.DirectAttack
                && owner.EntityId.HasValue && Equals(cause.ActorEntityId, owner.EntityId);
        }

        private static bool Skip(BattleContext ctx, RuntimeMonster owner, OfficialMonsterTrait trait, string reason)
        {
            ctx.RecordDiagnostic($"TraitSkipped:{trait.EffectId}:{reason}", owner);
            return false;
        }
    }
}
