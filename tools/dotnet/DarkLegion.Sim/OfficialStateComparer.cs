using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>필수 내부 상태 조회 실패 원인 분류 (PM-F07-A).</summary>
    public enum OfficialStateInspectionErrorKind
    {
        MissingField = 0,
        TypeMismatch = 1,
        NullTarget = 2,
        UnexpectedNull = 3,
        UnsupportedStructure = 4,
        ReadError = 5
    }

    /// <summary>
    /// 결정적 상태 캡처 중 필수 상태 필드 조회가 실패했을 때 발생하는 명시적 검증 오류 (PM-F07-A).
    /// 정상 기본값(0·false·null·빈 목록)으로 은폐하거나 게임 패배·정책 오류로 오분류하지 않는다.
    /// </summary>
    public sealed class OfficialStateInspectionException : InvalidOperationException
    {
        public OfficialStateInspectionErrorKind ErrorKind { get; }
        public string MemberLabel { get; }

        public OfficialStateInspectionException(
            OfficialStateInspectionErrorKind errorKind,
            string memberLabel,
            string message,
            Exception inner = null)
            : base(message, inner)
        {
            ErrorKind = errorKind;
            MemberLabel = memberLabel ?? string.Empty;
        }
    }

    /// <summary>
    /// 결정적 상태 동등성 비교 결과 (PM-F07).
    /// 보고·식별용 요약 해시(<see cref="SummaryHashA"/>/<see cref="SummaryHashB"/>)와
    /// 구조화 필드별 동등성 비교(<see cref="IsEquivalent"/>·<see cref="Differences"/>)를 엄격히 분리한다.
    /// 한쪽 이상이 비교 불가능(<see cref="IsComparable"/>==false)하면 <see cref="IsEquivalent"/>는 항상 false다.
    /// </summary>
    public sealed class OfficialStateComparisonResult
    {
        public bool IsEquivalent { get; }
        public bool IsComparable { get; }
        public IReadOnlyList<string> Differences { get; }
        public string SummaryHashA { get; }
        public string SummaryHashB { get; }

        public OfficialStateComparisonResult(
            bool isEquivalent,
            IEnumerable<string> differences,
            string summaryHashA,
            string summaryHashB,
            bool isComparable = true)
        {
            IsComparable = isComparable;
            IsEquivalent = isComparable && isEquivalent;
            Differences = OfficialSimFreeze.List(differences);
            SummaryHashA = summaryHashA ?? string.Empty;
            SummaryHashB = summaryHashB ?? string.Empty;
        }
    }

    /// <summary>
    /// 전투 중 결과에 영향을 주는 전체 Core 상태의 결정적 정규화 스냅샷 (PM-F07).
    /// Core 규칙이나 DTO를 변경하지 않고 시뮬레이터 계층에서 읽기 전용으로 캡처한다.
    /// 비교 불가능 경계(비-WaitingDiscard 일반 ActiveChoice, 미처리 실행 큐 액션, 활성 JU 중 캡처, 조회 실패)는
    /// <see cref="IsComparable"/>=false 및 <see cref="UncomparableReason"/>으로 명시하며 정상 동등 PASS를 차단한다.
    /// </summary>
    public sealed class OfficialBattleStateSnapshot
    {
        public IReadOnlyList<KeyValuePair<string, string>> Sections { get; }
        public string CanonicalText { get; }
        /// <summary>보고·식별용 요약 SHA-256 해시.</summary>
        public string SummaryHash { get; }
        public bool IsComparable { get; }
        public string UncomparableReason { get; }

        internal OfficialBattleStateSnapshot(
            IReadOnlyList<KeyValuePair<string, string>> sections,
            string canonicalText,
            string summaryHash,
            bool isComparable = true,
            string uncomparableReason = null)
        {
            Sections = OfficialSimFreeze.List(sections);
            CanonicalText = canonicalText ?? string.Empty;
            SummaryHash = summaryHash ?? string.Empty;
            IsComparable = isComparable;
            UncomparableReason = uncomparableReason;
        }

        internal static OfficialBattleStateSnapshot CreateUncomparableFailure(string reason, string detail)
        {
            var sections = new[]
            {
                new KeyValuePair<string, string>("InspectionError", (reason ?? "INSPECTION_FAILED") + ":" + (detail ?? ""))
            };
            string canonical = "InspectionError=" + sections[0].Value;
            return new OfficialBattleStateSnapshot(
                sections,
                canonical,
                OfficialStateComparer.ComputeSha256(canonical),
                isComparable: false,
                uncomparableReason: reason ?? "INSPECTION_FAILED");
        }
    }

    /// <summary>
    /// 공식 런 저장(v4) 직렬화(<see cref="OfficialRunSave.Capture"/>·<see cref="OfficialRunSave.ToJson"/>)를 재사용하고
    /// 미저장 진행 대기 상태(상점 치명 제거 대기, 이벤트 치명/카드 선택 대기, 특수 전투 보상 대기)까지 포함한 결정적 런 상태 스냅샷 (PM-F07).
    /// </summary>
    public sealed class OfficialRunStateSnapshot
    {
        public IReadOnlyList<KeyValuePair<string, string>> Sections { get; }
        public string OfficialSaveJson { get; }
        public string CanonicalText { get; }
        /// <summary>보고·식별용 요약 SHA-256 해시.</summary>
        public string SummaryHash { get; }
        public bool IsComparable { get; }
        public string UncomparableReason { get; }

        internal OfficialRunStateSnapshot(
            IReadOnlyList<KeyValuePair<string, string>> sections,
            string officialSaveJson,
            string canonicalText,
            string summaryHash,
            bool isComparable = true,
            string uncomparableReason = null)
        {
            Sections = OfficialSimFreeze.List(sections);
            OfficialSaveJson = officialSaveJson ?? string.Empty;
            CanonicalText = canonicalText ?? string.Empty;
            SummaryHash = summaryHash ?? string.Empty;
            IsComparable = isComparable;
            UncomparableReason = uncomparableReason;
        }
    }

    /// <summary>
    /// 공식 Core 전투·런 상태의 결정적 스냅샷 캡처 및 구조화 동등성 비교기 (PM-F07 / EXEC-03 F07-A~D).
    /// <list type="bullet">
    /// <item>F07-A: 필수 비공개 필드 조회 실패(필드 미존재·타입 불일치·예기치 않은 null·지원 불가 구조)를 기본값으로 은폐하지 않고 <see cref="OfficialStateInspectionException"/> 또는 비교 불가 상태로 명시 차단한다.</item>
    /// <item>F07-B: 공식 <c>WaitingDiscard</c> 선택은 <see cref="BattleContext.QueryChoice{T}"/> 후보와 메타를 완전 비교하고, 비지원 일반 <c>BattleChoiceRequest&lt;T&gt;</c>는 비교 불가로 차단한다. 아군 슬롯 예약은 종류·소유자 의미·대기 소환 맵까지 비교한다.</item>
    /// <item>F07-C: 정상 공식 비교 경계(<see cref="BattleContext.IsStableBoundary"/>)에서는 실행 큐가 항상 비어 있어야 하며, 대기 액션·처리 중·활성 JU 경계 위반은 비교 불가로 차단한다.</item>
    /// <item>F07-D: <c>_enemyReserveQueue</c>와 <c>_pendingWaves</c>의 모든 대기 적은 <see cref="FormatUnit"/>을 재사용해 전체 런타임 상태(능력치 수정자·상태이상·플래그·태그·소환자 등)와 FIFO/웨이브 순서를 보존 비교한다.</item>
    /// </list>
    /// </summary>
    public static class OfficialStateComparer
    {
        private const BindingFlags InstanceAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags InstanceNonPublic = BindingFlags.Instance | BindingFlags.NonPublic;

        // F07-A: 필수 비공개 Core 필드/프로퍼티를 정적 초기화 시 엄격 검증한다 (누락·타입 불일치 은폐 금지).
        private static readonly FieldInfo StatusNormalShieldField =
            RequireField(typeof(StatusContainer), "_normalShield", typeof(int), InstanceNonPublic);
        private static readonly FieldInfo StatusEnemyPhaseShieldField =
            RequireField(typeof(StatusContainer), "_enemyPhaseShield", typeof(int), InstanceNonPublic);
        private static readonly FieldInfo StatusSkipNextExpiryField =
            RequireField(typeof(StatusContainer), "_skipNextExpiry", typeof(HashSet<StatusType>), InstanceNonPublic);
        private static readonly FieldInfo StatusAttackBuffsField =
            RequireField(typeof(StatusContainer), "_attackBuffs", typeof(IList), InstanceNonPublic);
        private static readonly FieldInfo StatusDefenseBuffsField =
            RequireField(typeof(StatusContainer), "_defenseBuffs", typeof(IList), InstanceNonPublic);

        private static readonly FieldInfo BattleReserveQueueField =
            RequireField(typeof(BattleContext), "_enemyReserveQueue", typeof(Queue<RuntimeEnemy>), InstanceNonPublic);
        private static readonly FieldInfo BattlePendingWavesField =
            RequireField(typeof(BattleContext), "_pendingWaves", typeof(List<RuntimeEnemy[]>), InstanceNonPublic);
        private static readonly FieldInfo BattlePendingChoiceField =
            RequireField(typeof(BattleContext), "_pendingChoice", typeof(Delegate), InstanceNonPublic);
        private static readonly FieldInfo BattleOfficialRelicsField =
            RequireField(typeof(BattleContext), "OfficialRelics", typeof(object), InstanceNonPublic);

        private static readonly FieldInfo PlayerCorruptChaliceBurnField =
            RequireField(typeof(RuntimePlayer), "CorruptChaliceBurn", typeof(int), InstanceAny);
        private static readonly PropertyInfo EnemyCounterDamageProp =
            RequireProperty(typeof(RuntimeEnemy), "CounterDamage", typeof(int), InstanceAny);
        private static readonly FieldInfo EnemyTempDefenseField =
            RequireField(typeof(RuntimeEnemy), "_temporaryDefense", typeof(int), InstanceNonPublic);
        private static readonly FieldInfo EnemyDefenseTurnsField =
            RequireField(typeof(RuntimeEnemy), "_defenseTurns", typeof(int), InstanceNonPublic);

        private static readonly FieldInfo FieldAllyReservationsField =
            RequireField(typeof(BattleField), "_allyReservations", typeof(Array), InstanceNonPublic);
        private static readonly FieldInfo FieldQueuedAllySummonsField =
            RequireField(typeof(BattleField), "_queuedAllySummons", typeof(Dictionary<RuntimeMonster, ulong>), InstanceNonPublic);

        private static readonly string[] OfficialRelicBoolFieldNames =
        {
            "S01Used", "S02Used", "S03Used", "S04Used", "S01DiscountReserved", "ApplyingS04",
            "N01Used", "N02Used", "N03Used", "N04Used", "N05Used", "N06Used", "N07Used",
            "B01Used", "B02Used", "B03Used", "B04Used", "PendingN04", "PendingB01"
        };

        private static readonly StatusType[] AllStatusTypes =
            Enum.GetValues(typeof(StatusType)).Cast<StatusType>().OrderBy(s => (int)s).ToArray();

        // ---------- F07-A 엄격 필드 조회기 (단위 테스트에서도 직접 검증 가능) ----------

        internal static FieldInfo RequireField(Type declaringType, string fieldName, Type expectedType, BindingFlags flags = InstanceAny)
        {
            if (declaringType == null)
                throw new OfficialStateInspectionException(OfficialStateInspectionErrorKind.NullTarget, fieldName, "declaringType is null");
            string label = declaringType.Name + "." + fieldName;
            var fi = declaringType.GetField(fieldName, flags);
            if (fi == null)
                throw new OfficialStateInspectionException(
                    OfficialStateInspectionErrorKind.MissingField,
                    label,
                    $"필수 Core 필드 '{label}'를 찾을 수 없습니다.");
            if (expectedType != null && !expectedType.IsAssignableFrom(fi.FieldType))
                throw new OfficialStateInspectionException(
                    OfficialStateInspectionErrorKind.TypeMismatch,
                    label,
                    $"필수 Core 필드 '{label}' 타입 불일치: 기대={expectedType.Name}, 실제={fi.FieldType.Name}");
            return fi;
        }

        internal static PropertyInfo RequireProperty(Type declaringType, string propName, Type expectedType, BindingFlags flags = InstanceAny)
        {
            if (declaringType == null)
                throw new OfficialStateInspectionException(OfficialStateInspectionErrorKind.NullTarget, propName, "declaringType is null");
            string label = declaringType.Name + "." + propName;
            var pi = declaringType.GetProperty(propName, flags);
            if (pi == null)
                throw new OfficialStateInspectionException(
                    OfficialStateInspectionErrorKind.MissingField,
                    label,
                    $"필수 Core 프로퍼티 '{label}'를 찾을 수 없습니다.");
            if (expectedType != null && !expectedType.IsAssignableFrom(pi.PropertyType))
                throw new OfficialStateInspectionException(
                    OfficialStateInspectionErrorKind.TypeMismatch,
                    label,
                    $"필수 Core 프로퍼티 '{label}' 타입 불일치: 기대={expectedType.Name}, 실제={pi.PropertyType.Name}");
            return pi;
        }

        internal static T ReadRequiredField<T>(object target, string fieldName, bool allowNullValue = false, BindingFlags flags = InstanceAny)
        {
            if (target == null)
                throw new OfficialStateInspectionException(OfficialStateInspectionErrorKind.NullTarget, fieldName, $"대상 객체가 null입니다: {fieldName}");
            var fi = RequireField(target.GetType(), fieldName, typeof(T), flags);
            return ReadRequiredField<T>(fi, target, allowNullValue);
        }

        internal static T ReadRequiredField<T>(FieldInfo field, object target, bool allowNullValue = false)
        {
            string label = field != null ? (field.DeclaringType?.Name + "." + field.Name) : "<null-field>";
            if (field == null)
                throw new OfficialStateInspectionException(OfficialStateInspectionErrorKind.MissingField, label, "필수 FieldInfo가 null입니다.");
            if (target == null)
                throw new OfficialStateInspectionException(OfficialStateInspectionErrorKind.NullTarget, label, $"대상 객체가 null입니다: {label}");

            object raw;
            try
            {
                raw = field.GetValue(target);
            }
            catch (Exception ex)
            {
                throw new OfficialStateInspectionException(OfficialStateInspectionErrorKind.ReadError, label, $"필수 필드 '{label}' 조회 실패: {ex.Message}", ex);
            }

            if (raw == null)
            {
                if (allowNullValue && !typeof(T).IsValueType) return default;
                throw new OfficialStateInspectionException(
                    OfficialStateInspectionErrorKind.UnexpectedNull,
                    label,
                    $"필수 필드 '{label}' 값이 null입니다 (정상 null 비허용 필드).");
            }
            if (!(raw is T typed))
                throw new OfficialStateInspectionException(
                    OfficialStateInspectionErrorKind.TypeMismatch,
                    label,
                    $"필수 필드 '{label}' 런타임 타입 불일치: 기대={typeof(T).Name}, 실제={raw.GetType().Name}");
            return typed;
        }

        internal static T ReadRequiredProperty<T>(PropertyInfo prop, object target, bool allowNullValue = false)
        {
            string label = prop != null ? (prop.DeclaringType?.Name + "." + prop.Name) : "<null-prop>";
            if (prop == null)
                throw new OfficialStateInspectionException(OfficialStateInspectionErrorKind.MissingField, label, "필수 PropertyInfo가 null입니다.");
            if (target == null)
                throw new OfficialStateInspectionException(OfficialStateInspectionErrorKind.NullTarget, label, $"대상 객체가 null입니다: {label}");

            object raw;
            try
            {
                raw = prop.GetValue(target);
            }
            catch (Exception ex)
            {
                throw new OfficialStateInspectionException(OfficialStateInspectionErrorKind.ReadError, label, $"필수 프로퍼티 '{label}' 조회 실패: {ex.Message}", ex);
            }

            if (raw == null)
            {
                if (allowNullValue && !typeof(T).IsValueType) return default;
                throw new OfficialStateInspectionException(
                    OfficialStateInspectionErrorKind.UnexpectedNull,
                    label,
                    $"필수 프로퍼티 '{label}' 값이 null입니다 (정상 null 비허용).");
            }
            if (!(raw is T typed))
                throw new OfficialStateInspectionException(
                    OfficialStateInspectionErrorKind.TypeMismatch,
                    label,
                    $"필수 프로퍼티 '{label}' 런타임 타입 불일치: 기대={typeof(T).Name}, 실제={raw.GetType().Name}");
            return typed;
        }

        // ---------- 전투 스냅샷 캡처 ----------

        /// <summary>전투 <see cref="BattleContext"/>의 결정적 전체 상태를 읽기 전용으로 캡처한다 (RNG/상태 소비 0).</summary>
        public static OfficialBattleStateSnapshot CaptureBattle(BattleContext ctx)
        {
            if (ctx == null)
            {
                var empty = new[] { new KeyValuePair<string, string>("Battle", "NULL") };
                return new OfficialBattleStateSnapshot(empty, "Battle=NULL", ComputeSha256("Battle=NULL"), isComparable: true);
            }

            var uncomparableReasons = new List<string>();
            var sections = new List<KeyValuePair<string, string>>();
            var rng = ctx.Random.CaptureState();

            // F07-C: 공식 비교 경계 불변 조건 검증 (정상 안정 경계에서는 Main·Death·Trigger 큐가 모두 비어 있다)
            bool hasPendingActions = ctx.Queue.HasPendingActions;
            bool isQueueProcessing = ctx.Queue.IsProcessing;
            bool hasActiveJu = ctx.Events.HasActiveJu;
            if (hasPendingActions)
                uncomparableReasons.Add($"UNSTABLE_BOUNDARY_PENDING_QUEUE_ACTIONS(Main={ctx.Queue.MainCount},Death={ctx.Queue.DeathCount},Trigger={ctx.Queue.TriggerCount})");
            if (isQueueProcessing)
                uncomparableReasons.Add("UNSTABLE_BOUNDARY_QUEUE_PROCESSING");
            if (hasActiveJu)
                uncomparableReasons.Add("UNSTABLE_BOUNDARY_ACTIVE_JUDGMENT");

            sections.Add(new KeyValuePair<string, string>("Meta", string.Join(";",
                "Turn=" + Inv(ctx.Turn),
                "State=" + ctx.State,
                "Outcome=" + ctx.Outcome,
                "Floor=" + Inv(ctx.BattleFloor),
                "Kind=" + ctx.BattleNodeKind,
                "Abandoned=" + Bool(ctx.IsAbandoned),
                "Emergency=" + Bool(ctx.Queue.EmergencyStopped),
                "StableBoundary=" + Bool(ctx.IsStableBoundary),
                "QueuePending=" + Bool(hasPendingActions),
                "QueueCounts=" + Inv(ctx.Queue.MainCount) + "/" + Inv(ctx.Queue.DeathCount) + "/" + Inv(ctx.Queue.TriggerCount),
                "QueueProcessing=" + Bool(isQueueProcessing),
                "ActiveJu=" + Bool(hasActiveJu),
                "PendingDiscards=" + Inv(ctx.PendingDiscards))));

            sections.Add(new KeyValuePair<string, string>("Choice", FormatChoice(ctx, uncomparableReasons)));

            sections.Add(new KeyValuePair<string, string>("Rng", string.Join(";",
                "Seed=" + Inv(rng.Seed),
                "S0=" + rng.S0.ToString(CultureInfo.InvariantCulture),
                "S1=" + rng.S1.ToString(CultureInfo.InvariantCulture),
                "S2=" + rng.S2.ToString(CultureInfo.InvariantCulture),
                "S3=" + rng.S3.ToString(CultureInfo.InvariantCulture),
                "Consumed=" + Inv(rng.ConsumedCount))));

            sections.Add(new KeyValuePair<string, string>("PlayerResources", ctx.Player == null
                ? "NULL"
                : string.Join(";",
                    "Crystal=" + Inv(ctx.Player.CurrentCrystal),
                    "NextTurnCrystal=" + Inv(ctx.Player.NextTurnCrystal),
                    "FusionCharge=" + Inv(ctx.Player.FusionCharge),
                    "FreeFusion=" + Bool(ctx.Player.FreeFusionAvailable),
                    "CorruptChaliceBurn=" + Inv(ReadRequiredField<int>(PlayerCorruptChaliceBurnField, ctx.Player)))));

            sections.Add(new KeyValuePair<string, string>("PlayerUnit", ctx.Player == null ? "NULL" : FormatUnit(ctx, ctx.Player)));
            sections.Add(new KeyValuePair<string, string>("Allies", string.Join("|", ctx.Allies.Select(a => FormatUnit(ctx, a)))));
            sections.Add(new KeyValuePair<string, string>("Enemies", string.Join("|", ctx.Enemies.Select(e => FormatUnit(ctx, e)))));
            sections.Add(new KeyValuePair<string, string>("Boss", ctx.Field?.Boss == null ? "NONE" : FormatUnit(ctx, ctx.Field.Boss)));
            sections.Add(new KeyValuePair<string, string>("FieldReservations", FormatFieldReservations(ctx.Field)));
            sections.Add(new KeyValuePair<string, string>("EnemyReserves", FormatEnemyReserves(ctx)));

            var deck = ctx.Player?.Deck;
            sections.Add(new KeyValuePair<string, string>("Deck.Hand", deck == null ? "NULL" : FormatCards(deck.Hand)));
            sections.Add(new KeyValuePair<string, string>("Deck.Draw", deck == null ? "NULL" : FormatCards(deck.DrawPile)));
            sections.Add(new KeyValuePair<string, string>("Deck.Discard", deck == null ? "NULL" : FormatCards(deck.DiscardPile)));
            sections.Add(new KeyValuePair<string, string>("Deck.Exhaust", deck == null ? "NULL" : FormatCards(deck.ExhaustPile)));

            sections.Add(new KeyValuePair<string, string>("Traps", FormatTraps(ctx)));
            sections.Add(new KeyValuePair<string, string>("Relics", FormatRelics(ctx)));
            sections.Add(new KeyValuePair<string, string>("PendingFloorDebuffs", FormatPendingFloorDebuffs(ctx)));

            string canonical = string.Join("\n", sections.Select(kv => kv.Key + "=" + kv.Value));
            bool isComparable = uncomparableReasons.Count == 0;
            string reason = isComparable ? null : string.Join("|", uncomparableReasons);
            return new OfficialBattleStateSnapshot(sections, canonical, ComputeSha256(canonical), isComparable, reason);
        }

        /// <summary>
        /// 런 상태 <see cref="RunState"/>의 결정적 전체 상태를 캡처한다 (PM-F07).
        /// 공식 <see cref="OfficialRunSave.Capture"/> / <see cref="OfficialRunSave.ToJson"/>을 재사용하고,
        /// 미저장 확인 대기 상태(상점 치명 제거, 이벤트 치명/카드 대기, 특수 전투 보상)까지 함께 기록한다.
        /// </summary>
        public static OfficialRunStateSnapshot CaptureRun(
            RunState run,
            OfficialRunSavePhase savePhase,
            OfficialSimOutcome outcome,
            string endReason,
            int pendingEventLethalGeneration = 0,
            IReadOnlyList<string> pendingSpecialCards = null,
            IReadOnlyList<string> pendingEventCardChoices = null)
        {
            if (run == null)
            {
                var empty = new[]
                {
                    new KeyValuePair<string, string>("Run", "NULL"),
                    new KeyValuePair<string, string>("Outcome", outcome + ":" + (endReason ?? ""))
                };
                string text = string.Join("\n", empty.Select(kv => kv.Key + "=" + kv.Value));
                return new OfficialRunStateSnapshot(empty, string.Empty, text, ComputeSha256(text));
            }

            var dto = OfficialRunSave.Capture(run, savePhase);
            // 비결정적 실행 시간 메타데이터만 0으로 정규화(헤드리스 시뮬레이터에서는 0이지만 명시적으로 고정)
            if (dto.Statistics != null) dto.Statistics.ActivePlayMilliseconds = 0;
            if (dto.Settlement != null) dto.Settlement.ActivePlayMilliseconds = 0;

            string saveJson = OfficialRunSave.ToJson(dto);

            // 미저장 인메모리 비전투 대기 상태(치명 확인 대기·특수 전투 카드 대기·이벤트 카드 선택 대기)
            string pendingShopLethal = "NONE";
            if (!string.IsNullOrEmpty(run.CurrentNodeId)
                && run.TryGetOfficialShopVisit(run.CurrentNodeId, out var visit)
                && visit != null
                && visit.HasPendingLethalRemoval)
            {
                pendingShopLethal = string.Join(";",
                    "Gen=" + Inv(visit.PendingRemovalGeneration),
                    "CardInstanceId=" + (visit.PendingRemovalCardInstanceId.HasValue ? Inv(visit.PendingRemovalCardInstanceId.Value) : "null"),
                    "CardId=" + (visit.PendingRemovalCardId ?? ""));
            }

            var sections = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("SimOutcome", outcome.ToString()),
                new KeyValuePair<string, string>("SimEndReason", endReason ?? string.Empty),
                new KeyValuePair<string, string>("SavePhase", savePhase.ToString()),
                new KeyValuePair<string, string>("PendingShopLethal", pendingShopLethal),
                new KeyValuePair<string, string>("PendingEventLethalGen", Inv(pendingEventLethalGeneration)),
                new KeyValuePair<string, string>("PendingEventCardChoices", pendingEventCardChoices == null ? "" : string.Join(",", pendingEventCardChoices)),
                new KeyValuePair<string, string>("PendingSpecialCards", pendingSpecialCards == null ? "" : string.Join(",", pendingSpecialCards)),
                new KeyValuePair<string, string>("OfficialRunSaveV4Json", saveJson)
            };

            string canonical = string.Join("\n", sections.Select(kv => kv.Key + "=" + kv.Value));
            return new OfficialRunStateSnapshot(sections, saveJson, canonical, ComputeSha256(canonical));
        }

        /// <summary>
        /// 두 전투 스냅샷의 모든 섹션을 구조적으로 비교하여 불일치 항목 전체를 반환한다.
        /// 한쪽 이상이 비교 불가능(<see cref="OfficialBattleStateSnapshot.IsComparable"/>==false)하면
        /// 두 스냅샷의 문자열이 같더라도 절대 동등(PASS)으로 처리하지 않고 <see cref="OfficialStateComparisonResult.IsEquivalent"/>=false를 반환한다.
        /// </summary>
        public static OfficialStateComparisonResult CompareBattle(OfficialBattleStateSnapshot a, OfficialBattleStateSnapshot b)
        {
            if (a == null && b == null) return new OfficialStateComparisonResult(true, Array.Empty<string>(), string.Empty, string.Empty);
            if (a == null || b == null) return new OfficialStateComparisonResult(false, new[] { "SnapshotNullMismatch" }, a?.SummaryHash, b?.SummaryHash);
            return CompareSections(a.Sections, b.Sections, a.SummaryHash, b.SummaryHash, a.IsComparable, a.UncomparableReason, b.IsComparable, b.UncomparableReason);
        }

        /// <summary>두 런 스냅샷의 모든 섹션을 구조적으로 비교하여 불일치 항목 전체를 반환한다.</summary>
        public static OfficialStateComparisonResult CompareRun(OfficialRunStateSnapshot a, OfficialRunStateSnapshot b)
        {
            if (a == null && b == null) return new OfficialStateComparisonResult(true, Array.Empty<string>(), string.Empty, string.Empty);
            if (a == null || b == null) return new OfficialStateComparisonResult(false, new[] { "SnapshotNullMismatch" }, a?.SummaryHash, b?.SummaryHash);
            return CompareSections(a.Sections, b.Sections, a.SummaryHash, b.SummaryHash, a.IsComparable, a.UncomparableReason, b.IsComparable, b.UncomparableReason);
        }

        private static OfficialStateComparisonResult CompareSections(
            IReadOnlyList<KeyValuePair<string, string>> a,
            IReadOnlyList<KeyValuePair<string, string>> b,
            string hashA,
            string hashB,
            bool comparableA,
            string reasonA,
            bool comparableB,
            string reasonB)
        {
            var diffs = new List<string>();
            if (!comparableA) diffs.Add("UncomparableStateA:" + (reasonA ?? "UNKNOWN"));
            if (!comparableB) diffs.Add("UncomparableStateB:" + (reasonB ?? "UNKNOWN"));

            int max = Math.Max(a.Count, b.Count);
            for (int i = 0; i < max; i++)
            {
                if (i >= a.Count)
                {
                    diffs.Add("MissingInA:" + b[i].Key);
                    continue;
                }
                if (i >= b.Count)
                {
                    diffs.Add("MissingInB:" + a[i].Key);
                    continue;
                }
                if (!string.Equals(a[i].Key, b[i].Key, StringComparison.Ordinal))
                {
                    diffs.Add("SectionOrderMismatch:" + a[i].Key + " vs " + b[i].Key);
                    continue;
                }
                if (!string.Equals(a[i].Value, b[i].Value, StringComparison.Ordinal))
                {
                    string previewA = Truncate(a[i].Value, 160);
                    string previewB = Truncate(b[i].Value, 160);
                    diffs.Add($"{a[i].Key}: A=[{previewA}] != B=[{previewB}]");
                }
            }
            bool bothComparable = comparableA && comparableB;
            return new OfficialStateComparisonResult(bothComparable && diffs.Count == 0, diffs, hashA, hashB, bothComparable);
        }

        // ---------- F07-B: 활성 선택 및 후보 비교 + 비지원 선택 비교 불가 처리 ----------

        private static string FormatChoice(BattleContext ctx, List<string> uncomparableReasons)
        {
            // _pendingChoice는 JU 실행 중에만 존재하고 안정 경계에서 항상 null이다(정상 null 허용).
            var pendingDelegate = ReadRequiredField<Delegate>(BattlePendingChoiceField, ctx, allowNullValue: true);
            bool hasPendingDelegate = pendingDelegate != null;
            if (hasPendingDelegate)
                uncomparableReasons.Add("UNSTABLE_BOUNDARY_PENDING_CHOICE");

            var active = ctx.ActiveChoice;
            if (active == null)
                return "Active=0;PendingDelegate=" + Bool(hasPendingDelegate);

            // 공식 시뮬레이터에서 유일하게 도달 가능한 활성 선택: WaitingDiscard (BattleChoiceRequest<RuntimeCard>, IsLegacy=true)
            if (ctx.State == BattleState.WaitingDiscard && active is BattleChoiceRequest<RuntimeCard> discardReq)
            {
                bool isLegacy = ReadRequiredProperty<bool>(
                    RequireProperty(discardReq.GetType(), "IsLegacy", typeof(bool), InstanceAny),
                    discardReq);
                if (isLegacy)
                {
                    var validCards = ctx.Player?.Deck != null
                        ? ctx.QueryChoice<RuntimeCard>(discardReq.Id, ctx.Player.Deck.Hand)
                            .OrderBy(c => c.InstanceId)
                            .Select(c => Inv(c.InstanceId) + ":" + c.CardId)
                            .ToArray()
                        : Array.Empty<string>();
                    return string.Join(";",
                        "Active=1",
                        "Kind=WaitingDiscard",
                        "Seq=" + Inv(active.Id.Sequence),
                        "OpeningJu=" + Inv(active.OpeningJudgment.Sequence),
                        "IsLegacy=1",
                        "PendingDiscards=" + Inv(ctx.PendingDiscards),
                        "Candidates=[" + string.Join(",", validCards) + "]",
                        "PendingDelegate=" + Bool(hasPendingDelegate));
                }
            }

            // WaitingDiscard 이외의 일반 BattleChoiceRequest<T>:
            // Validate/Continue 델리게이트 내부 의미는 결정적 비교 대상이 아니므로(참조 주소 비교 금지),
            // 메타를 기록하되 비교 불가능으로 명시해 잘못된 동등성 PASS를 차단한다 (F07-B).
            uncomparableReasons.Add("UNCOMPARABLE_GENERIC_ACTIVE_CHOICE:" + active.GetType().Name);
            return string.Join(";",
                "Active=1",
                "Kind=UncomparableGenericChoice",
                "Seq=" + Inv(active.Id.Sequence),
                "OpeningJu=" + Inv(active.OpeningJudgment.Sequence),
                "Type=" + active.GetType().FullName,
                "PendingDelegate=" + Bool(hasPendingDelegate));
        }

        // ---------- 유닛·상태·카드·함정·유물·예약·대기열 포맷터 ----------

        private static string FormatUnit(BattleContext ctx, RuntimeUnit u)
        {
            var slot = ctx.Field != null ? ctx.Field.PositionOf(u) : null;
            int normalShield = ReadRequiredField<int>(StatusNormalShieldField, u.Statuses);
            int enemyPhaseShield = ReadRequiredField<int>(StatusEnemyPhaseShieldField, u.Statuses);

            var parts = new List<string>
            {
                "Id=" + u.UnitId,
                "Data=" + u.DataId,
                "Team=" + u.Team,
                "Slot=" + (slot.HasValue ? slot.Value.ToString() : "None"),
                "HP=" + Inv(u.CurrentHP),
                "MaxHP=" + FormatStat(u.MaxHP),
                "Atk=" + FormatStat(u.Attack),
                "Def=" + FormatStat(u.Defense),
                "EffDef=" + Inv(u.EffectiveDefense),
                "PosDef=" + Inv(u.PositionDefBonus),
                "Shield=" + Inv(u.Shield) + "(" + Inv(normalShield) + "+" + Inv(enemyPhaseShield) + ")",
                "Dead=" + Bool(u.IsDead),
                "Spawn=" + Inv(u.SpawnRound),
                "Flags=" + FormatFlags(u.Flags),
                "Tags=" + string.Join(",", u.Tags),
                "Statuses=" + FormatStatuses(u.Statuses)
            };

            if (u is RuntimeMonster m)
            {
                parts.Add("Monster=" + string.Join(",",
                    "Token=" + Bool(m.IsToken),
                    "Fusion=" + Bool(m.IsFusionResult),
                    "Lvl=" + Inv(m.Level),
                    "RemAtk=" + Inv(m.RemainingAttacks),
                    "CanAtk=" + Bool(m.CanBasicAttack(ctx.Turn)),
                    "InhMulti=" + Inv(m.InherentMultiAttackBonus),
                    "BonusAtk=" + Inv(m.BonusAttacksThisTurn),
                    "ConsumedAtk=" + Inv(m.AttacksConsumedThisTurn),
                    "ImmAtk=" + Bool(m.HasImmediateAttack),
                    "RevRound=" + (m.RevivedRound.HasValue ? Inv(m.RevivedRound.Value) : "null"),
                    "Growth=" + Inv(m.GrowthStacks),
                    "EvoStage=" + Inv(m.EvolutionStage),
                    "EvoProg=" + Inv(m.EvolutionProgress),
                    "EvoAct=" + Bool(m.EvolutionActivated),
                    "HasEvo=" + Bool(m.HasEvolved),
                    "Elem=" + (m.ElementEnhancement.HasValue ? m.ElementEnhancement.Value.ToString() : "null"),
                    "ElemRound=" + (m.ElementTransformedRound.HasValue ? Inv(m.ElementTransformedRound.Value) : "null"),
                    "ArchRev=" + Bool(m.ArchangelRevivalUsed),
                    "SrcCard=" + (m.SourceCard != null ? Inv(m.SourceCard.InstanceId) : "null")));
            }
            else if (u is RuntimeEnemy e)
            {
                parts.Add("Enemy=" + string.Join(",",
                    "Boss=" + Bool(e.IsBoss),
                    "ExecAura=" + Inv(e.ExecuteAuraTurns),
                    "Counter=" + Inv(ReadRequiredProperty<int>(EnemyCounterDamageProp, e)),
                    "TmpDef=" + Inv(ReadRequiredField<int>(EnemyTempDefenseField, e)),
                    "DefTurns=" + Inv(ReadRequiredField<int>(EnemyDefenseTurnsField, e)),
                    "SummonedBy=" + (e.SummonedBy != null ? e.SummonedBy.UnitId : "null")));
            }

            return string.Join(";", parts);
        }

        private static string FormatStat(RuntimeStat s) =>
            string.Format(
                CultureInfo.InvariantCulture,
                "{0}/{1}/{2:R}/{3}",
                s.BaseValue,
                s.AdditiveModifier,
                s.MultiplicativeModifier,
                s.FinalValue);

        private static string FormatFlags(RuntimeBattleFlags f) =>
            string.Concat(
                Bool(f.Invincible),
                Bool(f.Untargetable),
                Bool(f.Silenced),
                Bool(f.Frozen),
                Bool(f.CannotHeal),
                Bool(f.CannotDraw));

        private static string FormatStatuses(StatusContainer statuses)
        {
            var skipSet = ReadRequiredField<HashSet<StatusType>>(StatusSkipNextExpiryField, statuses, allowNullValue: false);
            var entries = new List<string>();
            foreach (var type in AllStatusTypes)
            {
                int val = statuses.Stacks(type);
                int life = statuses.LifetimeKey(type);
                bool skip = skipSet.Contains(type);
                if (val != 0 || life != 0 || skip)
                    entries.Add($"{type}:{Inv(val)}#{Inv(life)}:{Bool(skip)}");
            }
            var atkList = ReadRequiredField<IList>(StatusAttackBuffsField, statuses, allowNullValue: false);
            var defList = ReadRequiredField<IList>(StatusDefenseBuffsField, statuses, allowNullValue: false);
            string atkBuffs = FormatTimedBuffs(atkList);
            string defBuffs = FormatTimedBuffs(defList);
            return "[" + string.Join(",", entries) + "]"
                + "/AtkBuffs(" + Inv(statuses.TimedAttackBonus) + ")=" + atkBuffs
                + "/DefBuffs(" + Inv(statuses.TimedDefenseBonus) + ")=" + defBuffs;
        }

        private static string FormatTimedBuffs(IList list)
        {
            var items = new List<string>();
            foreach (var item in list)
            {
                if (item == null)
                    throw new OfficialStateInspectionException(OfficialStateInspectionErrorKind.UnexpectedNull, "TimedAttackBuff", "기간형 버프 항목이 null입니다.");
                string defId = ReadRequiredField<string>(item, "DefinitionId", allowNullValue: true) ?? "";
                int amt = ReadRequiredField<int>(item, "Amount");
                int rounds = ReadRequiredField<int>(item, "Rounds");
                bool skip = ReadRequiredField<bool>(item, "SkipNextExpiry");
                int key = ReadRequiredField<int>(item, "Key");
                items.Add($"{defId}#{Inv(key)}:{Inv(amt)}x{Inv(rounds)}:{Bool(skip)}");
            }
            return "[" + string.Join(",", items) + "]";
        }

        private static string FormatCards(IReadOnlyList<RuntimeCard> cards)
        {
            if (cards == null) return "";
            return string.Join("|", cards.Select(c => string.Join(":",
                Inv(c.InstanceId),
                c.CardId,
                c.OriginalCardId,
                Inv(c.Cost),
                Inv(c.CombatCostDiscount),
                Bool(c.TopDirectUsedInBattle),
                Bool(c.IsEthereal),
                Bool(c.ExhaustOnUse),
                Bool(c.HasEcho),
                c.EchoOriginalInstanceId.HasValue ? Inv(c.EchoOriginalInstanceId.Value) : "-",
                Bool(c.FromFusion),
                Bool(c.IsFromRunDeck),
                Bool(c.IsBattleFusionResult),
                c.Zone.ToString(),
                c.DeathMark != null ? c.DeathMark.ToString() : "-")));
        }

        private static string FormatTraps(BattleContext ctx)
        {
            if (ctx.Traps == null) return "NULL";
            return string.Join("|", ctx.Traps.Installed.Select(t => string.Join(":",
                Inv(t.InstallSeq),
                Inv(t.Card.InstanceId),
                t.Card.CardId,
                Inv(t.InstalledRound),
                t.Definition.EffectId,
                t.Definition.Condition.ToString(),
                t.Definition.ConditionStatus.HasValue ? t.Definition.ConditionStatus.Value.ToString() : "-",
                t.Definition.Scope ?? "",
                t.Definition.ExpireRounds.HasValue ? Inv(t.Definition.ExpireRounds.Value) : "-",
                t.RoundsLeft(ctx.Turn).HasValue ? Inv(t.RoundsLeft(ctx.Turn).Value) : "-")));
        }

        private static string FormatRelics(BattleContext ctx)
        {
            // CloseSession() 이후에는 OfficialRelics가 정상적으로 null이므로 allowNullValue: true
            object state = ReadRequiredField<object>(BattleOfficialRelicsField, ctx, allowNullValue: true);
            string baseRelics = string.Join(",", ctx.Relics);
            if (state == null) return "List=[" + baseRelics + "];State=NULL";

            var flags = new List<string>();
            foreach (string name in OfficialRelicBoolFieldNames)
            {
                if (ReadRequiredField<bool>(state, name)) flags.Add(name);
            }
            var pendingN03 = ReadRequiredField<Action>(state, "PendingN03", allowNullValue: true);
            if (pendingN03 != null) flags.Add("PendingN03");

            var shieldTargets = ReadRequiredField<List<RuntimeUnit>>(state, "PendingShieldTargets", allowNullValue: false);
            var shieldIds = shieldTargets.Select(u => u != null ? u.UnitId : "<null>").ToArray();
            var pendingS04 = ReadRequiredField<List<RuntimeMonster>>(state, "PendingS04Originals", allowNullValue: false);
            var s04Ids = pendingS04.Select(m => m != null ? m.UnitId : "<null>").ToArray();

            return "List=[" + baseRelics + "];Flags=[" + string.Join(",", flags) + "];PendingShield=[" + string.Join(",", shieldIds) + "];PendingS04=[" + string.Join(",", s04Ids) + "]";
        }

        // ---------- F07-D: 적 대기열 및 대기 웨이브 전체 상태 + 순서 비교 ----------

        private static string FormatEnemyReserves(BattleContext ctx)
        {
            var reserveQueue = ReadRequiredField<Queue<RuntimeEnemy>>(BattleReserveQueueField, ctx, allowNullValue: false);
            var queueItems = new List<string>();
            foreach (var e in reserveQueue)
            {
                if (e == null)
                    throw new OfficialStateInspectionException(OfficialStateInspectionErrorKind.UnexpectedNull, "BattleContext._enemyReserveQueue", "적 대기열 항목이 null입니다.");
                // F07-D: 기존 FormatUnit을 재사용해 능력치 수정자·상태이상·플래그·태그·소환자 등 모든 RuntimeEnemy 상태를 FIFO 순서대로 비교
                queueItems.Add("{" + FormatUnit(ctx, e) + "}");
            }

            var pendingWaves = ReadRequiredField<List<RuntimeEnemy[]>>(BattlePendingWavesField, ctx, allowNullValue: false);
            var waveItems = new List<string>();
            foreach (var arr in pendingWaves)
            {
                if (arr == null)
                    throw new OfficialStateInspectionException(OfficialStateInspectionErrorKind.UnexpectedNull, "BattleContext._pendingWaves", "대기 웨이브 배열이 null입니다.");
                var members = new List<string>(arr.Length);
                foreach (var e in arr)
                {
                    if (e == null)
                        throw new OfficialStateInspectionException(OfficialStateInspectionErrorKind.UnexpectedNull, "BattleContext._pendingWaves", "대기 웨이브 적 개체가 null입니다.");
                    members.Add("{" + FormatUnit(ctx, e) + "}");
                }
                waveItems.Add("[" + string.Join(",", members) + "]");
            }

            return string.Join(";",
                "Spawned=" + Inv(ctx.TotalSpawnedNonBossEnemies),
                "QueueCount=" + Inv(ctx.EnemyReserveQueueCount),
                "PendingReserveCount=" + Inv(ctx.PendingReserveEnemyCount),
                "PendingWaveCount=" + Inv(ctx.PendingWaveCount),
                "Queue=[" + string.Join(",", queueItems) + "]",
                "Waves=[" + string.Join(",", waveItems) + "]");
        }

        // ---------- F07-B: 아군·적 슬롯 예약 상태 비교 (적 예약은 공개 Core API 우선 사용) ----------

        private static string FormatFieldReservations(BattleField field)
        {
            if (field == null) return "NULL";

            var allyArr = ReadRequiredField<Array>(FieldAllyReservationsField, field, allowNullValue: false);
            if (allyArr.Length != BattleField.AllySlotCount)
                throw new OfficialStateInspectionException(
                    OfficialStateInspectionErrorKind.UnsupportedStructure,
                    "BattleField._allyReservations",
                    $"예상 슬롯 수({BattleField.AllySlotCount})와 다릅니다: {allyArr.Length}");

            var allyRes = new List<string>(allyArr.Length);
            for (int i = 0; i < allyArr.Length; i++)
            {
                var rec = allyArr.GetValue(i);
                if (rec == null)
                {
                    allyRes.Add("-");
                    continue;
                }
                // F07-B: 예약 슬롯 번호뿐 아니라 예약 종류(Kind)·예약 ID·소유자 의미(런타임 참조 주소 미사용)를 결정적으로 기록
                ulong resId = ReadRequiredField<ulong>(rec, "Id");
                object kindVal = ReadRequiredField<object>(rec, "Kind");
                object owner = ReadRequiredField<object>(rec, "Owner", allowNullValue: true);
                string ownerDesc = DescribeReservationOwner(owner);
                allyRes.Add($"{Inv(i)}:{kindVal}#{resId.ToString(CultureInfo.InvariantCulture)}:{ownerDesc}");
            }

            var queuedSummons = ReadRequiredField<Dictionary<RuntimeMonster, ulong>>(FieldQueuedAllySummonsField, field, allowNullValue: false);
            var queuedDesc = queuedSummons
                .OrderBy(kv => kv.Key != null ? kv.Key.UnitId : "", StringComparer.Ordinal)
                .ThenBy(kv => kv.Value)
                .Select(kv => $"{(kv.Key != null ? kv.Key.UnitId : "<null>")}#{kv.Value.ToString(CultureInfo.InvariantCulture)}")
                .ToArray();

            // 공개 Core API 우선 사용: BattleField.ReservedEnemySlots (해제 순서 보존)
            var enemyRes = field.ReservedEnemySlots.Select(slot => slot.ToString()).ToArray();

            return "AllyRes=[" + string.Join(",", allyRes) + "];QueuedAllySummons=[" + string.Join(",", queuedDesc) + "];EnemyRes=[" + string.Join(",", enemyRes) + "]";
        }

        private static string DescribeReservationOwner(object owner)
        {
            if (owner == null) return "none";
            if (owner is SummonAction summon)
                return "SummonAction(" + (summon.Unit != null ? summon.Unit.UnitId + ":" + summon.Unit.DataId : "null") + ")";
            return owner.GetType().Name;
        }

        private static string FormatPendingFloorDebuffs(BattleContext ctx)
        {
            var list = ctx.PendingFloorDebuffCandidates;
            if (list == null || list.Count == 0) return "[]";
            return "[" + string.Join(",", list.Select(c => $"{c.DefinitionId}:{Inv(c.Floor)}:{c.SourceKind}:{c.CauseId}")) + "]";
        }

        private static string Inv(int v) => v.ToString(CultureInfo.InvariantCulture);
        private static string Inv(long v) => v.ToString(CultureInfo.InvariantCulture);
        private static string Bool(bool v) => v ? "1" : "0";
        private static string Truncate(string s, int max) =>
            string.IsNullOrEmpty(s) || s.Length <= max ? (s ?? string.Empty) : s.Substring(0, max) + "...";

        internal static string ComputeSha256(string text)
        {
            byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text ?? string.Empty));
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++) sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        // ---------- IMP-061A EXEC-02 PM-F01: 실제 공식 이벤트 내용·인자·순서 비교 ----------

        public static OfficialEventLogComparisonResult CompareEventLogs(OfficialBattleEventLog a, OfficialBattleEventLog b)
        {
            var diffs = new List<string>();
            if (a == null || b == null)
            {
                diffs.Add($"EventLogMissing: a={(a == null ? "NULL" : "OK")}, b={(b == null ? "NULL" : "OK")}");
                return new OfficialEventLogComparisonResult(false, false, a?.Events.Count ?? -1, b?.Events.Count ?? -1, diffs);
            }
            if (!a.IsComparable || !b.IsComparable)
            {
                diffs.Add($"EventLogUncomparable: a=({a.IsComparable}:{a.UncomparableReason ?? "-"}), b=({b.IsComparable}:{b.UncomparableReason ?? "-"})");
                return new OfficialEventLogComparisonResult(false, false, a.Events.Count, b.Events.Count, diffs);
            }

            if (a.BatchCount != b.BatchCount)
                diffs.Add($"EventBatchCount: a={a.BatchCount} vs b={b.BatchCount}");
            if (a.Events.Count != b.Events.Count)
                diffs.Add($"EventCount: a={a.Events.Count} vs b={b.Events.Count}");

            int min = Math.Min(a.Events.Count, b.Events.Count);
            const int maxRecordedDiffs = 64;
            int totalFieldDiffs = 0;

            for (int i = 0; i < min; i++)
            {
                var ea = a.Events[i];
                var eb = b.Events[i];
                if (ea == null || eb == null)
                {
                    diffs.Add($"Event[{i}]Null: a={(ea == null ? "NULL" : "OK")}, b={(eb == null ? "NULL" : "OK")}");
                    return new OfficialEventLogComparisonResult(false, false, a.Events.Count, b.Events.Count, diffs);
                }
                if (!Enum.IsDefined(typeof(BattleEventKind), ea.Kind) || !Enum.IsDefined(typeof(BattleEventKind), eb.Kind)
                    || !Enum.IsDefined(typeof(BattleEventStage), ea.Stage) || !Enum.IsDefined(typeof(BattleEventStage), eb.Stage)
                    || !Enum.IsDefined(typeof(BattleEventSource), ea.Source) || !Enum.IsDefined(typeof(BattleEventSource), eb.Source))
                {
                    diffs.Add($"Event[{i}]UnknownEnum: a=({(int)ea.Kind}/{(int)ea.Stage}/{(int)ea.Source}), b=({(int)eb.Kind}/{(int)eb.Stage}/{(int)eb.Source})");
                    return new OfficialEventLogComparisonResult(false, false, a.Events.Count, b.Events.Count, diffs);
                }

                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "Kind", ea.Kind.ToString(), eb.Kind.ToString());
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "Stage", ea.Stage.ToString(), eb.Stage.ToString());
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "Source", ea.Source.ToString(), eb.Source.ToString());
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "RunId", ea.RunId, eb.RunId);
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "SessionSequence", Inv(ea.SessionSequence), Inv(eb.SessionSequence));
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "JuSequence", Inv(ea.JuSequence), Inv(eb.JuSequence));
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "Sequence", Inv(ea.Sequence), Inv(eb.Sequence));
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "CauseSequence", NullableInv(ea.CauseSequence), NullableInv(eb.CauseSequence));
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "RootSequence", Inv(ea.RootSequence), Inv(eb.RootSequence));
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "ActorEntitySequence", NullableInv(ea.ActorEntitySequence), NullableInv(eb.ActorEntitySequence));
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "TargetEntitySequence", NullableInv(ea.TargetEntitySequence), NullableInv(eb.TargetEntitySequence));
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "CardInstanceId", NullableInv(ea.CardInstanceId), NullableInv(eb.CardInstanceId));
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "DeltaValue", NullableInv(ea.DeltaValue), NullableInv(eb.DeltaValue));
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "AfterValue", NullableInv(ea.AfterValue), NullableInv(eb.AfterValue));
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "RemainingReserve", NullableInv(ea.RemainingReserve), NullableInv(eb.RemainingReserve));
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "DetailCode", ea.DetailCode ?? string.Empty, eb.DetailCode ?? string.Empty);
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "IntentId", ea.IntentId ?? "<null>", eb.IntentId ?? "<null>");
                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "ResolutionReason", ea.ResolutionReason ?? "<null>", eb.ResolutionReason ?? "<null>");
            }

            if (totalFieldDiffs > maxRecordedDiffs)
                diffs.Add($"AdditionalEventFieldDiffsOmitted={totalFieldDiffs - maxRecordedDiffs}");

            return new OfficialEventLogComparisonResult(true, diffs.Count == 0, a.Events.Count, b.Events.Count, diffs);
        }

        private static void CompareEventField(
            List<string> diffs,
            ref int totalDiffs,
            int maxRecorded,
            int index,
            string field,
            string valA,
            string valB)
        {
            if (string.Equals(valA, valB, StringComparison.Ordinal)) return;
            totalDiffs++;
            if (diffs.Count < maxRecorded)
                diffs.Add($"Event[{index}].{field}: a={valA} vs b={valB}");
        }

        private static string NullableInv(int? v) => v.HasValue ? Inv(v.Value) : "<null>";

        // ---------- IMP-061A EXEC-02 PM-F02: 공식 명령 실행 경계별 중간 상태 비교 ----------

        public static OfficialBoundaryTraceComparisonResult CompareBoundaryStates(
            IReadOnlyList<OfficialBoundaryStateRecord> a,
            IReadOnlyList<OfficialBoundaryStateRecord> b,
            int expectedCommandsA = -1,
            int expectedCommandsB = -1)
        {
            var diffs = new List<string>();
            if (a == null || b == null)
            {
                diffs.Add($"BoundaryTraceMissing: a={(a == null ? "NULL" : "OK")}, b={(b == null ? "NULL" : "OK")}");
                return new OfficialBoundaryTraceComparisonResult(false, false, a?.Count ?? -1, b?.Count ?? -1, 0, 0, diffs);
            }
            if (a.Count == 0 || b.Count == 0)
            {
                diffs.Add($"BoundaryTraceEmpty: a={a.Count}, b={b.Count}");
                return new OfficialBoundaryTraceComparisonResult(false, false, a.Count, b.Count, 0, 0, diffs);
            }

            int uncompA = CountAndRecordUncomparable(a, "a", diffs);
            int uncompB = CountAndRecordUncomparable(b, "b", diffs);
            if (uncompA > 0 || uncompB > 0)
            {
                return new OfficialBoundaryTraceComparisonResult(false, false, a.Count, b.Count, uncompA, uncompB, diffs);
            }

            if (expectedCommandsA >= 0) ValidateBoundaryCoverage(a, "a", expectedCommandsA, diffs);
            if (expectedCommandsB >= 0) ValidateBoundaryCoverage(b, "b", expectedCommandsB, diffs);

            if (a.Count != b.Count)
                diffs.Add($"BoundaryCount: a={a.Count} vs b={b.Count}");

            int min = Math.Min(a.Count, b.Count);
            const int maxRecordedDiffs = 64;
            for (int i = 0; i < min; i++)
            {
                var ra = a[i];
                var rb = b[i];

                if (ra.Sequence != i || rb.Sequence != i)
                    AddBounded(diffs, maxRecordedDiffs, $"Boundary[{i}].Sequence: expected={i}, a={ra.Sequence}, b={rb.Sequence}");
                if (ra.CommandIndex != rb.CommandIndex)
                    AddBounded(diffs, maxRecordedDiffs, $"Boundary[{i}].CommandIndex: a={ra.CommandIndex} vs b={rb.CommandIndex}");
                if (ra.BoundaryKind != rb.BoundaryKind)
                    AddBounded(diffs, maxRecordedDiffs, $"Boundary[{i}].BoundaryKind: a={ra.BoundaryKind} vs b={rb.BoundaryKind}");
                if (ra.Phase != rb.Phase)
                    AddBounded(diffs, maxRecordedDiffs, $"Boundary[{i}].Phase: a={ra.Phase} vs b={rb.Phase}");
                if (!string.Equals(ra.NodeId, rb.NodeId, StringComparison.Ordinal))
                    AddBounded(diffs, maxRecordedDiffs, $"Boundary[{i}].NodeId: a={ra.NodeId} vs b={rb.NodeId}");
                if (!string.Equals(ra.EncounterId, rb.EncounterId, StringComparison.Ordinal))
                    AddBounded(diffs, maxRecordedDiffs, $"Boundary[{i}].EncounterId: a={ra.EncounterId} vs b={rb.EncounterId}");
                if (ra.BattleIndex != rb.BattleIndex)
                    AddBounded(diffs, maxRecordedDiffs, $"Boundary[{i}].BattleIndex: a={ra.BattleIndex} vs b={rb.BattleIndex}");

                bool cmdEqual = ra.Command == null ? rb.Command == null : ra.Command.Equals(rb.Command);
                if (!cmdEqual)
                    AddBounded(diffs, maxRecordedDiffs, $"Boundary[{i}].Command: a={(ra.Command?.Key ?? "<null>")} vs b={(rb.Command?.Key ?? "<null>")}");

                bool aIsRun = ra.RunSnapshot != null;
                bool bIsRun = rb.RunSnapshot != null;
                if (aIsRun != bIsRun)
                {
                    AddBounded(diffs, maxRecordedDiffs, $"Boundary[{i}].SnapshotType: a={(aIsRun ? "Run" : "Battle")} vs b={(bIsRun ? "Run" : "Battle")}");
                    continue;
                }

                if (aIsRun)
                {
                    var cmp = CompareRun(ra.RunSnapshot, rb.RunSnapshot);
                    if (!cmp.IsComparable)
                    {
                        AddBounded(diffs, maxRecordedDiffs, $"Boundary[{i}].RunUncomparable: {string.Join("; ", cmp.Differences)}");
                        return new OfficialBoundaryTraceComparisonResult(false, false, a.Count, b.Count, uncompA + 1, uncompB, diffs);
                    }
                    if (!cmp.IsEquivalent)
                        AddBounded(diffs, maxRecordedDiffs, $"Boundary[{i}]({ra.BoundaryKind},cmd#{ra.CommandIndex},{ra.Command?.Key ?? "-"}).RunStateDiff: {string.Join(" | ", cmp.Differences.Take(4))}");
                }
                else
                {
                    var cmp = CompareBattle(ra.BattleSnapshot, rb.BattleSnapshot);
                    if (!cmp.IsComparable)
                    {
                        AddBounded(diffs, maxRecordedDiffs, $"Boundary[{i}].BattleUncomparable: {string.Join("; ", cmp.Differences)}");
                        return new OfficialBoundaryTraceComparisonResult(false, false, a.Count, b.Count, uncompA + 1, uncompB, diffs);
                    }
                    if (!cmp.IsEquivalent)
                        AddBounded(diffs, maxRecordedDiffs, $"Boundary[{i}]({ra.BoundaryKind},cmd#{ra.CommandIndex},{ra.Command?.Key ?? "-"}).BattleStateDiff: {string.Join(" | ", cmp.Differences.Take(4))}");
                }
            }

            return new OfficialBoundaryTraceComparisonResult(true, diffs.Count == 0, a.Count, b.Count, uncompA, uncompB, diffs);
        }

        private static int CountAndRecordUncomparable(IReadOnlyList<OfficialBoundaryStateRecord> list, string side, List<string> diffs)
        {
            int count = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (r == null)
                {
                    count++;
                    AddBounded(diffs, 64, $"BoundaryUncomparable[{side}][{i}]: NULL_RECORD");
                }
                else if (!r.IsComparable || (r.RunSnapshot == null && r.BattleSnapshot == null))
                {
                    count++;
                    AddBounded(diffs, 64, $"BoundaryUncomparable[{side}][{i}]({r.BoundaryKind},cmd#{r.CommandIndex}): {r.UncomparableReason ?? "UNCOMPARABLE"}");
                }
            }
            return count;
        }

        private static void ValidateBoundaryCoverage(IReadOnlyList<OfficialBoundaryStateRecord> list, string side, int expectedCommands, List<string> diffs)
        {
            var beforeSeen = new HashSet<int>();
            var afterSeen = new HashSet<int>();
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (r == null) continue;
                if (r.BoundaryKind == OfficialBoundaryKind.BeforeRunCommand || r.BoundaryKind == OfficialBoundaryKind.BeforeBattleCommand)
                    beforeSeen.Add(r.CommandIndex);
                else if (r.BoundaryKind == OfficialBoundaryKind.AfterRunCommand || r.BoundaryKind == OfficialBoundaryKind.AfterBattleCommand)
                    afterSeen.Add(r.CommandIndex);
            }
            for (int cmd = 1; cmd <= expectedCommands; cmd++)
            {
                if (!beforeSeen.Contains(cmd))
                    AddBounded(diffs, 64, $"MissingBeforeBoundary[{side}]: cmd#{cmd}");
                if (!afterSeen.Contains(cmd))
                    AddBounded(diffs, 64, $"MissingAfterBoundary[{side}]: cmd#{cmd}");
            }
        }

        private static void AddBounded(List<string> diffs, int max, string message)
        {
            if (diffs.Count < max) diffs.Add(message);
        }
    }

    /// <summary>PM-F01 이벤트 내용·인자·순서 비교 결과.</summary>
    public sealed class OfficialEventLogComparisonResult
    {
        public bool IsComparable { get; }
        public bool IsEquivalent { get; }
        public int EventCountA { get; }
        public int EventCountB { get; }
        public IReadOnlyList<string> Differences { get; }

        public OfficialEventLogComparisonResult(
            bool isComparable,
            bool isEquivalent,
            int eventCountA,
            int eventCountB,
            IEnumerable<string> differences)
        {
            IsComparable = isComparable;
            IsEquivalent = isComparable && isEquivalent;
            EventCountA = eventCountA;
            EventCountB = eventCountB;
            Differences = OfficialSimFreeze.List(differences);
        }
    }

    /// <summary>PM-F02 공식 명령 실행 경계별 중간 상태 비교 결과.</summary>
    public sealed class OfficialBoundaryTraceComparisonResult
    {
        public bool IsComparable { get; }
        public bool IsEquivalent { get; }
        public int CountA { get; }
        public int CountB { get; }
        public int UncomparableCountA { get; }
        public int UncomparableCountB { get; }
        public IReadOnlyList<string> Differences { get; }

        public OfficialBoundaryTraceComparisonResult(
            bool isComparable,
            bool isEquivalent,
            int countA,
            int countB,
            int uncomparableCountA,
            int uncomparableCountB,
            IEnumerable<string> differences)
        {
            IsComparable = isComparable;
            IsEquivalent = isComparable && isEquivalent;
            CountA = countA;
            CountB = countB;
            UncomparableCountA = uncomparableCountA;
            UncomparableCountB = uncomparableCountB;
            Differences = OfficialSimFreeze.List(differences);
        }
    }
}
