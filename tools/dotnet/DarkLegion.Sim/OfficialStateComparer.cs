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

        private bool _dtoParsed;
        private bool _dtoParseOk;
        private OfficialRunSaveDTO _cachedDto;
        private string _dtoParseError;

        internal bool TryGetParsedSaveDto(out OfficialRunSaveDTO dto, out string error)
        {
            if (!_dtoParsed)
            {
                _dtoParseOk = !string.IsNullOrWhiteSpace(OfficialSaveJson)
                    && OfficialRunSave.TryFromJson(OfficialSaveJson, out _cachedDto, out _dtoParseError)
                    && _cachedDto != null;
                if (!_dtoParseOk && string.IsNullOrWhiteSpace(OfficialSaveJson))
                    _dtoParseError = "EMPTY_OFFICIAL_SAVE_JSON";
                _dtoParsed = true;
            }
            dto = _cachedDto;
            error = _dtoParseError;
            return _dtoParseOk;
        }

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

        internal static OfficialRunStateSnapshot CreateUncomparableFailure(string reason, string detail)
        {
            var sections = new[]
            {
                new KeyValuePair<string, string>("InspectionError", (reason ?? "INSPECTION_FAILED") + ":" + (detail ?? ""))
            };
            string canonical = "InspectionError=" + sections[0].Value;
            return new OfficialRunStateSnapshot(
                sections,
                string.Empty,
                canonical,
                OfficialStateComparer.ComputeSha256(canonical),
                isComparable: false,
                uncomparableReason: reason ?? "INSPECTION_FAILED");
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
                return new OfficialBattleStateSnapshot(
                    empty,
                    "Battle=NULL",
                    ComputeSha256("Battle=NULL"),
                    isComparable: false,
                    uncomparableReason: "BATTLE_CONTEXT_NULL");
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
                return new OfficialRunStateSnapshot(
                    empty,
                    string.Empty,
                    text,
                    ComputeSha256(text),
                    isComparable: false,
                    uncomparableReason: "RUN_STATE_NULL");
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
            if (a == null && b == null)
                return new OfficialStateComparisonResult(false, new[] { "SnapshotNullBoth" }, string.Empty, string.Empty, isComparable: false);
            if (a == null || b == null)
                return new OfficialStateComparisonResult(false, new[] { a == null ? "SnapshotNullA" : "SnapshotNullB" }, a?.SummaryHash, b?.SummaryHash, isComparable: false);
            return CompareSections(a.Sections, b.Sections, a.SummaryHash, b.SummaryHash, a.IsComparable, a.UncomparableReason, b.IsComparable, b.UncomparableReason);
        }

        /// <summary>두 런 스냅샷의 모든 섹션을 구조적으로 비교하여 불일치 항목 전체를 반환한다.</summary>
        public static OfficialStateComparisonResult CompareRun(OfficialRunStateSnapshot a, OfficialRunStateSnapshot b)
        {
            if (a == null && b == null)
                return new OfficialStateComparisonResult(false, new[] { "SnapshotNullBoth" }, string.Empty, string.Empty, isComparable: false);
            if (a == null || b == null)
                return new OfficialStateComparisonResult(false, new[] { a == null ? "SnapshotNullA" : "SnapshotNullB" }, a?.SummaryHash, b?.SummaryHash, isComparable: false);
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

        // ---------- IMP-061A EXEC-02 PM-F01 / EXEC-03 R04: 실제 공식 이벤트·배치 완전성 검증 및 비교 ----------

        /// <summary>
        /// 단일 전투 이벤트 로그의 독립 유효성 검증 (계층 A, EXEC-03 R04).
        /// 양측 동일 누락·중복·배치 경계 변조·원본 대비 불일치·미정의 Enum·수집 실패를 독립적으로 검출한다.
        /// </summary>
        /// <summary>이벤트·배치의 모든 저장 필드를 순서대로 이은 내용 지문.</summary>
        internal static string ComputeEventLogContentHash(IReadOnlyList<OfficialBattleEventEntry> events, IReadOnlyList<OfficialBattleEventBatchRecord> batches)
        {
            var sb = new StringBuilder(events.Count * 96 + batches.Count * 128);
            void I(long value) => sb.Append(value.ToString(CultureInfo.InvariantCulture)).Append('|');
            void N(int? value) { if (value.HasValue) I(value.Value); else sb.Append("~|"); }
            // 길이를 앞에 적어 구분자가 들어간 문자열끼리 섞이지 않게 한다.
            void S(string value) { if (value == null) sb.Append("~|"); else sb.Append(value.Length).Append(':').Append(value).Append('|'); }
            foreach (var b in batches)
            {
                if (b == null) { sb.Append("null\n"); continue; }
                I(b.BatchIndex); S(b.RunId); I(b.SessionSequence); I(b.BattleSeed); I(b.JuSequence); S(b.InputActionKind);
                N(b.InputActorEntitySequence); N(b.InputTargetEntitySequence); N(b.InputCardInstanceId); S(b.DataVersion);
                I(b.RngConsumedStart); I(b.RngConsumedEnd); I((int)b.ResultCode); I(b.EventStartIndex); I(b.EventCount);
                sb.Append('\n');
            }
            foreach (var e in events)
            {
                if (e == null) { sb.Append("null\n"); continue; }
                I(e.EventIndex); I(e.BatchIndex); S(e.RunId); I(e.SessionSequence); I(e.JuSequence); I(e.Sequence);
                N(e.CauseSequence); I(e.RootSequence); I((int)e.Stage); I((int)e.Kind); I((int)e.Source);
                N(e.ActorEntitySequence); N(e.TargetEntitySequence); N(e.CardInstanceId); N(e.DeltaValue); N(e.AfterValue);
                S(e.DetailCode); S(e.IntentId); S(e.ResolutionReason); N(e.RemainingReserve);
                sb.Append('\n');
            }
            return ComputeSha256(sb.ToString());
        }

        public static OfficialRecordValidationResult ValidateEventLog(
            OfficialBattleEventLog log,
            RecordingBattleEventSink expectedSink = null,
            bool requireBatchMetadata = true,
            bool requireNonEmpty = false,
            long? expectedFinalRngConsumed = null)
        {
            var issues = new List<string>();
            if (log == null)
                return new OfficialRecordValidationResult(OfficialRecordValidationStatus.MissingRequiredRecord, false, new[] { "EventLogNull" });
            if (!log.IsComparable)
                return new OfficialRecordValidationResult(OfficialRecordValidationStatus.UncomparableState, false, new[] { "EventLogUncomparable:" + (log.UncomparableReason ?? "UNKNOWN") });

            if (requireNonEmpty && (log.Events.Count == 0 || log.BatchCount == 0))
                return new OfficialRecordValidationResult(OfficialRecordValidationStatus.MissingRequiredRecord, false, new[] { $"EventLogUnexpectedlyEmpty(batches={log.BatchCount},events={log.Events.Count})" });

            if (requireBatchMetadata && !log.HasBatchMetadata)
                return new OfficialRecordValidationResult(OfficialRecordValidationStatus.InvalidStructure, false, new[] { "EventLogMissingBatchMetadata" });

            bool uncomparable = false;
            const int maxIssues = 64;

            if (log.UncomparableReason != null)
                AddBounded(issues, maxIssues, $"ComparableLogCarriesUncomparableReason:{log.UncomparableReason}");
            if (log.HasBatchMetadata)
            {
                if (log.SourceContentHash == null)
                    AddBounded(issues, maxIssues, "MissingSourceContentHash");
                else if (!string.Equals(log.SourceContentHash, ComputeEventLogContentHash(log.Events, log.Batches), StringComparison.Ordinal))
                    AddBounded(issues, maxIssues, "SourceContentHashMismatch");
            }

            if (log.BatchCount < 0)
                AddBounded(issues, maxIssues, $"NegativeBatchCount:{log.BatchCount}");
            if (log.BatchCount != log.SourceBatchCount)
                AddBounded(issues, maxIssues, $"SourceBatchCountMismatch:recorded={log.BatchCount},source={log.SourceBatchCount}");
            if (log.Events.Count != log.SourceEventCount)
                AddBounded(issues, maxIssues, $"SourceEventCountMismatch:recorded={log.Events.Count},source={log.SourceEventCount}");

            int[] eventToBatch = null;
            if (log.HasBatchMetadata)
            {
                if (log.Batches.Count != log.BatchCount)
                    AddBounded(issues, maxIssues, $"BatchListCountMismatch:Batches={log.Batches.Count},BatchCount={log.BatchCount}");

                eventToBatch = new int[log.Events.Count];
                for (int i = 0; i < eventToBatch.Length; i++) eventToBatch[i] = -1;

                int expectedStart = 0;
                long prevRngEnd = 0;
                for (int b = 0; b < log.Batches.Count; b++)
                {
                    var batch = log.Batches[b];
                    if (batch == null)
                    {
                        uncomparable = true;
                        AddBounded(issues, maxIssues, $"Batch[{b}]Null");
                        continue;
                    }
                    if (batch.BatchIndex != b)
                        AddBounded(issues, maxIssues, $"Batch[{b}].BatchIndexMismatch:{batch.BatchIndex}");
                    if (!Enum.IsDefined(typeof(JudgmentResultCode), batch.ResultCode))
                    {
                        uncomparable = true;
                        AddBounded(issues, maxIssues, $"Batch[{b}].UnknownResultCode:{(int)batch.ResultCode}");
                    }
                    if (batch.JuSequence != b + 1)
                        AddBounded(issues, maxIssues, $"Batch[{b}].JuSequenceNonContiguous:expected={b + 1},actual={batch.JuSequence}");
                    if (batch.EventStartIndex != expectedStart)
                        AddBounded(issues, maxIssues, $"Batch[{b}].EventStartIndexMismatch:expected={expectedStart},actual={batch.EventStartIndex}");
                    if (batch.EventCount < 2)
                        AddBounded(issues, maxIssues, $"Batch[{b}].EventCountTooSmall:{batch.EventCount}");
                    if (batch.RngConsumedStart < 0 || batch.RngConsumedEnd < batch.RngConsumedStart)
                        AddBounded(issues, maxIssues, $"Batch[{b}].InvalidRngRange:{batch.RngConsumedStart}..{batch.RngConsumedEnd}");
                    if (b > 0 && batch.RngConsumedStart < prevRngEnd)
                        AddBounded(issues, maxIssues, $"Batch[{b}].RngRegressed:{batch.RngConsumedStart}<{prevRngEnd}");
                    if (b > 0 && batch.RngConsumedStart > prevRngEnd)
                        AddBounded(issues, maxIssues, $"Batch[{b}].RngConsumedOutsideJudgment:{prevRngEnd}..{batch.RngConsumedStart}");
                    if (log.Batches[0] != null && !string.Equals(batch.DataVersion, log.Batches[0].DataVersion, StringComparison.Ordinal))
                        AddBounded(issues, maxIssues, $"Batch[{b}].DataVersionInconsistent:{batch.DataVersion}");
                    prevRngEnd = batch.RngConsumedEnd;

                    if (batch.EventStartIndex >= 0 && batch.EventCount >= 0 && batch.EventStartIndex + batch.EventCount <= log.Events.Count)
                    {
                        for (int k = 0; k < batch.EventCount; k++)
                            eventToBatch[batch.EventStartIndex + k] = b;

                        if (batch.EventCount >= 1)
                        {
                            var firstEv = log.Events[batch.EventStartIndex];
                            var lastEv = log.Events[batch.EventStartIndex + batch.EventCount - 1];
                            if (firstEv == null || firstEv.Kind != BattleEventKind.JuStarted)
                                AddBounded(issues, maxIssues, $"Batch[{b}].MissingJuStartedAtFirstEvent");
                            if (lastEv == null || lastEv.Kind != BattleEventKind.Settled)
                                AddBounded(issues, maxIssues, $"Batch[{b}].MissingSettledAtLastEvent");
                        }
                    }
                    else
                    {
                        AddBounded(issues, maxIssues, $"Batch[{b}].EventRangeOutOfBounds:start={batch.EventStartIndex},count={batch.EventCount},total={log.Events.Count}");
                    }
                    expectedStart += Math.Max(0, batch.EventCount);
                }

                if (expectedStart != log.Events.Count)
                    AddBounded(issues, maxIssues, $"BatchEventCountSumMismatch:sum={expectedStart},events={log.Events.Count}");
                if (expectedFinalRngConsumed.HasValue && log.Batches.Count > 0 && prevRngEnd > expectedFinalRngConsumed.Value)
                    AddBounded(issues, maxIssues, $"BatchRngExceedsFinalRng:batchEnd={prevRngEnd},final={expectedFinalRngConsumed.Value}");
            }

            for (int i = 0; i < log.Events.Count; i++)
            {
                var ev = log.Events[i];
                if (ev == null)
                {
                    uncomparable = true;
                    AddBounded(issues, maxIssues, $"Event[{i}]Null");
                    continue;
                }
                if (!Enum.IsDefined(typeof(BattleEventKind), ev.Kind)
                    || !Enum.IsDefined(typeof(BattleEventStage), ev.Stage)
                    || !Enum.IsDefined(typeof(BattleEventSource), ev.Source))
                {
                    uncomparable = true;
                    AddBounded(issues, maxIssues, $"Event[{i}]UnknownEnum:kind={(int)ev.Kind},stage={(int)ev.Stage},source={(int)ev.Source}");
                }
                // 공식 인과 규칙(RD01-J05): 원인은 같은 JU의 앞선 이벤트이고 뿌리를 물려주며, 원인이 없으면 자신이 뿌리다.
                if (log.HasBatchMetadata)
                {
                    if (ev.CauseSequence.HasValue)
                    {
                        int causeIndex = ev.CauseSequence.Value - 1;
                        var cause = causeIndex >= 0 && causeIndex < i ? log.Events[causeIndex] : null;
                        if (cause == null || cause.JuSequence != ev.JuSequence)
                            AddBounded(issues, maxIssues, $"Event[{i}].InvalidCause:{ev.CauseSequence.Value}");
                        else if (cause.RootSequence != ev.RootSequence)
                            AddBounded(issues, maxIssues, $"Event[{i}].RootMismatchCause:root={ev.RootSequence},cause={cause.RootSequence}");
                    }
                    else
                    {
                        if (ev.Stage == BattleEventStage.Derived)
                            AddBounded(issues, maxIssues, $"Event[{i}].DerivedWithoutCause");
                        if (ev.RootSequence != ev.Sequence)
                            AddBounded(issues, maxIssues, $"Event[{i}].RootMismatchSelf:{ev.RootSequence}");
                    }
                    if ((ev.Stage == BattleEventStage.Settled) != (ev.Kind == BattleEventKind.Settled))
                        AddBounded(issues, maxIssues, $"Event[{i}].SettledStageMismatchKind:stage={ev.Stage},kind={ev.Kind}");
                }
                if (ev.EventIndex != i)
                    AddBounded(issues, maxIssues, $"Event[{i}].EventIndexMismatch:{ev.EventIndex}");

                if (log.HasBatchMetadata)
                {
                    if (ev.Sequence != i + 1)
                        AddBounded(issues, maxIssues, $"Event[{i}].SequenceNonContiguous:expected={i + 1},actual={ev.Sequence}");
                    int ownerBatchIdx = eventToBatch[i];
                    if (ownerBatchIdx < 0 || ownerBatchIdx >= log.Batches.Count)
                    {
                        AddBounded(issues, maxIssues, $"Event[{i}].OrphanEventNotCoveredByBatch");
                    }
                    else
                    {
                        var ownerBatch = log.Batches[ownerBatchIdx];
                        if (ev.BatchIndex != ownerBatchIdx)
                            AddBounded(issues, maxIssues, $"Event[{i}].BatchIndexMismatch:expected={ownerBatchIdx},actual={ev.BatchIndex}");
                        if (ownerBatch != null)
                        {
                            if (ev.JuSequence != ownerBatch.JuSequence)
                                AddBounded(issues, maxIssues, $"Event[{i}].JuSequenceMismatchBatch:ev={ev.JuSequence},batch={ownerBatch.JuSequence}");
                            if (ev.SessionSequence != ownerBatch.SessionSequence)
                                AddBounded(issues, maxIssues, $"Event[{i}].SessionSequenceMismatchBatch:ev={ev.SessionSequence},batch={ownerBatch.SessionSequence}");
                            if (!string.Equals(ev.RunId, ownerBatch.RunId, StringComparison.Ordinal))
                                AddBounded(issues, maxIssues, $"Event[{i}].RunIdMismatchBatch:ev={ev.RunId},batch={ownerBatch.RunId}");
                        }
                    }
                }
            }

            if (expectedSink != null)
            {
                var sourceLog = OfficialBattleEventLog.FromSink(expectedSink);
                if (!sourceLog.IsComparable)
                {
                    uncomparable = true;
                    AddBounded(issues, maxIssues, "ExpectedSinkUncomparable:" + (sourceLog.UncomparableReason ?? "UNKNOWN"));
                }
                else
                {
                    var sinkCmp = CompareEventLogsRaw(sourceLog, log);
                    if (!sinkCmp.IsComparable) uncomparable = true;
                    foreach (var d in sinkCmp.Differences)
                        AddBounded(issues, maxIssues, "SourceMismatch:" + d);
                }
            }

            if (uncomparable)
                return new OfficialRecordValidationResult(OfficialRecordValidationStatus.UncomparableState, false, issues);
            if (issues.Count > 0)
                return new OfficialRecordValidationResult(OfficialRecordValidationStatus.InvalidStructure, true, issues);
            return new OfficialRecordValidationResult(OfficialRecordValidationStatus.Valid, true, Array.Empty<string>());
        }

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

            // 계층 A: 양측 각 이벤트 로그의 독립 유효성 검증 (양측 동일 누락·중복·배치 변조 검출)
            var valA = ValidateEventLog(a, expectedSink: null, requireBatchMetadata: a.HasBatchMetadata, requireNonEmpty: false);
            var valB = ValidateEventLog(b, expectedSink: null, requireBatchMetadata: b.HasBatchMetadata, requireNonEmpty: false);
            if (!valA.IsComparable || !valB.IsComparable)
            {
                foreach (var issue in valA.Issues) AddBounded(diffs, 64, "InvalidEventLogA:" + issue);
                foreach (var issue in valB.Issues) AddBounded(diffs, 64, "InvalidEventLogB:" + issue);
                return new OfficialEventLogComparisonResult(false, false, a.Events.Count, b.Events.Count, diffs);
            }
            foreach (var issue in valA.Issues) AddBounded(diffs, 64, "InvalidEventLogA:" + issue);
            foreach (var issue in valB.Issues) AddBounded(diffs, 64, "InvalidEventLogB:" + issue);

            // 계층 B: 두 로그의 배치·이벤트 전체 필드 및 순서 비교
            var raw = CompareEventLogsRaw(a, b);
            if (!raw.IsComparable)
            {
                foreach (var d in raw.Differences) AddBounded(diffs, 64, d);
                return new OfficialEventLogComparisonResult(false, false, a.Events.Count, b.Events.Count, diffs);
            }
            foreach (var d in raw.Differences) AddBounded(diffs, 64, d);

            return new OfficialEventLogComparisonResult(true, diffs.Count == 0, a.Events.Count, b.Events.Count, diffs);
        }

        private static OfficialEventLogComparisonResult CompareEventLogsRaw(OfficialBattleEventLog a, OfficialBattleEventLog b)
        {
            var diffs = new List<string>();
            if (a.HasBatchMetadata != b.HasBatchMetadata)
                diffs.Add($"EventHasBatchMetadata: a={a.HasBatchMetadata} vs b={b.HasBatchMetadata}");
            if (a.BatchCount != b.BatchCount)
                diffs.Add($"EventBatchCount: a={a.BatchCount} vs b={b.BatchCount}");
            if (a.SourceBatchCount != b.SourceBatchCount)
                diffs.Add($"EventSourceBatchCount: a={a.SourceBatchCount} vs b={b.SourceBatchCount}");
            if (a.SourceEventCount != b.SourceEventCount)
                diffs.Add($"EventSourceEventCount: a={a.SourceEventCount} vs b={b.SourceEventCount}");
            if (a.Events.Count != b.Events.Count)
                diffs.Add($"EventCount: a={a.Events.Count} vs b={b.Events.Count}");

            const int maxRecordedDiffs = 64;
            int totalFieldDiffs = 0;

            if (a.HasBatchMetadata || b.HasBatchMetadata)
            {
                if (a.Batches.Count != b.Batches.Count)
                    diffs.Add($"EventBatchRecordsCount: a={a.Batches.Count} vs b={b.Batches.Count}");
                int minB = Math.Min(a.Batches.Count, b.Batches.Count);
                for (int i = 0; i < minB; i++)
                {
                    var ba = a.Batches[i];
                    var bb = b.Batches[i];
                    if (ba == null || bb == null)
                    {
                        diffs.Add($"Batch[{i}]Null: a={(ba == null ? "NULL" : "OK")}, b={(bb == null ? "NULL" : "OK")}");
                        return new OfficialEventLogComparisonResult(false, false, a.Events.Count, b.Events.Count, diffs);
                    }
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].BatchIndex", Inv(ba.BatchIndex), Inv(bb.BatchIndex));
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].RunId", ba.RunId, bb.RunId);
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].SessionSequence", Inv(ba.SessionSequence), Inv(bb.SessionSequence));
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].BattleSeed", Inv(ba.BattleSeed), Inv(bb.BattleSeed));
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].JuSequence", Inv(ba.JuSequence), Inv(bb.JuSequence));
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].InputActionKind", ba.InputActionKind, bb.InputActionKind);
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].InputActorEntitySequence", NullableInv(ba.InputActorEntitySequence), NullableInv(bb.InputActorEntitySequence));
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].InputTargetEntitySequence", NullableInv(ba.InputTargetEntitySequence), NullableInv(bb.InputTargetEntitySequence));
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].InputCardInstanceId", NullableInv(ba.InputCardInstanceId), NullableInv(bb.InputCardInstanceId));
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].DataVersion", ba.DataVersion, bb.DataVersion);
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].RngConsumedStart", Inv(ba.RngConsumedStart), Inv(bb.RngConsumedStart));
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].RngConsumedEnd", Inv(ba.RngConsumedEnd), Inv(bb.RngConsumedEnd));
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].ResultCode", ba.ResultCode.ToString(), bb.ResultCode.ToString());
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].EventStartIndex", Inv(ba.EventStartIndex), Inv(bb.EventStartIndex));
                    CompareNamedField(diffs, ref totalFieldDiffs, maxRecordedDiffs, $"Batch[{i}].EventCount", Inv(ba.EventCount), Inv(bb.EventCount));
                }
            }

            int min = Math.Min(a.Events.Count, b.Events.Count);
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

                CompareEventField(diffs, ref totalFieldDiffs, maxRecordedDiffs, i, "BatchIndex", Inv(ea.BatchIndex), Inv(eb.BatchIndex));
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

        private static void CompareNamedField(
            List<string> diffs,
            ref int totalDiffs,
            int maxRecorded,
            string label,
            string valA,
            string valB)
        {
            if (string.Equals(valA, valB, StringComparison.Ordinal)) return;
            totalDiffs++;
            if (diffs.Count < maxRecorded)
                diffs.Add($"{label}: a={valA} vs b={valB}");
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
            CompareNamedField(diffs, ref totalDiffs, maxRecorded, $"Event[{index}].{field}", valA, valB);
        }

        private static string NullableInv(int? v) => v.HasValue ? Inv(v.Value) : "<null>";

        // ---------- IMP-061A EXEC-02 PM-F02 / EXEC-03 R01~R03, R05: 경계 수명주기 상태기계 검증 및 비교 ----------

        /// <summary>
        /// 단일 실행의 공식 명령 경계 기록을 결정적 푸시다운 수명주기 상태기계로 독립 검증한다 (계층 A, EXEC-03 R01~R03, R05).
        /// 초기·최종 경계 필수 존재, 전투별 초기·최종 경계, 중복·역순·인덱스 건너뛰기·잘못된 중첩·소속 오류·
        /// 명령 전체 인자 대응·인접 경계 상태 연속성(<c>Initial==Before[first]</c>, <c>After[i]==Before[i+1]</c>, <c>After[last]==Final</c>)을 검증한다.
        /// </summary>
        public static OfficialRecordValidationResult ValidateBoundaryTrace(
            IReadOnlyList<OfficialBoundaryStateRecord> trace,
            int expectedCommands = -1,
            int expectedBattles = -1,
            IReadOnlyList<OfficialSimCommand> expectedExecutedCommands = null,
            IReadOnlyList<OfficialSimBattleRecord> expectedBattleRecords = null,
            OfficialRunStateSnapshot expectedFinalRunSnapshot = null,
            OfficialBattleStateSnapshot expectedFinalBattleSnapshot = null,
            bool? isStandaloneBattle = null,
            OfficialSimOutcome? expectedFinalOutcome = null)
        {
            var issues = new List<string>();
            if (trace == null)
                return new OfficialRecordValidationResult(OfficialRecordValidationStatus.MissingRequiredRecord, false, new[] { "BoundaryTraceNull" });
            if (trace.Count == 0)
                return new OfficialRecordValidationResult(OfficialRecordValidationStatus.MissingRequiredRecord, false, new[] { "BoundaryTraceEmpty" });

            const int maxIssues = 64;
            bool uncomparable = false;
            bool missingRequired = false;

            for (int i = 0; i < trace.Count; i++)
            {
                var r = trace[i];
                if (r == null)
                {
                    uncomparable = true;
                    AddBounded(issues, maxIssues, $"Boundary[{i}]:NULL_RECORD");
                    continue;
                }
                if (!Enum.IsDefined(typeof(OfficialBoundaryKind), r.BoundaryKind))
                {
                    uncomparable = true;
                    AddBounded(issues, maxIssues, $"Boundary[{i}]:UNKNOWN_BOUNDARY_KIND({(int)r.BoundaryKind})");
                }
                if (!Enum.IsDefined(typeof(OfficialSimPhase), r.Phase))
                {
                    uncomparable = true;
                    AddBounded(issues, maxIssues, $"Boundary[{i}]:UNKNOWN_PHASE({(int)r.Phase})");
                }
                if (r.ExecutionOutcome.HasValue && !Enum.IsDefined(typeof(OfficialSimOutcome), r.ExecutionOutcome.Value))
                {
                    uncomparable = true;
                    AddBounded(issues, maxIssues, $"Boundary[{i}]:UNKNOWN_EXECUTION_OUTCOME({(int)r.ExecutionOutcome.Value})");
                }
                if (!r.IsComparable || (r.RunSnapshot == null && r.BattleSnapshot == null) || (r.RunSnapshot != null && r.BattleSnapshot != null))
                {
                    uncomparable = true;
                    AddBounded(issues, maxIssues, $"Boundary[{i}]({r.BoundaryKind},cmd#{r.CommandIndex}):UNCOMPARABLE({r.UncomparableReason ?? "INVALID_SNAPSHOT"})");
                }
            }
            if (uncomparable)
                return new OfficialRecordValidationResult(OfficialRecordValidationStatus.UncomparableState, false, issues);

            bool standaloneMode;
            if (isStandaloneBattle.HasValue)
            {
                standaloneMode = isStandaloneBattle.Value;
            }
            else if (trace[0].BoundaryKind == OfficialBoundaryKind.BattleInitial)
            {
                standaloneMode = true;
            }
            else if (trace[0].BoundaryKind == OfficialBoundaryKind.RunInitial)
            {
                standaloneMode = false;
            }
            else
            {
                missingRequired = true;
                standaloneMode = trace[0].BattleSnapshot != null && trace[0].RunSnapshot == null;
                AddBounded(issues, maxIssues, $"MissingInitialLifecycleBoundary:first={trace[0].BoundaryKind}");
            }

            bool runStarted = false;
            bool runEnded = false;
            int? activeRunCmdIdx = null;
            OfficialSimCommand activeRunCmd = null;
            bool battleOpenedInCurrentRunCmd = false;

            int? activeBattleIdx = null;
            string activeEncounterId = null;
            string activeBattleNodeId = null;
            int activeBattleCmdCount = 0;
            int? activeBattleCmdIdx = null;
            OfficialSimCommand activeBattleCmd = null;
            OfficialBattleStateSnapshot activeBeforeBattleSnap = null;

            int nextExpectedCmdIdx = 1;
            int nextExpectedBattleIdx = 0;
            var battleCommandCounts = new List<int>();
            var battleInitialSnapshots = new List<OfficialBattleStateSnapshot>();
            var battleFinalSnapshots = new List<OfficialBattleStateSnapshot>();
            var battleFinalOutcomes = new List<OfficialSimOutcome?>();
            var battleEncounterIds = new List<string>();
            var battleNodeIds = new List<string>();
            var battleCommandEntries = new List<List<(int CommandIndex, OfficialSimCommand Command)>>();
            List<(int CommandIndex, OfficialSimCommand Command)> activeBattleCommands = null;

            OfficialRunStateSnapshot lastStableRunSnap = null;
            OfficialBattleStateSnapshot lastStableBattleSnap = null;
            OfficialRunStateSnapshot runFinalSnap = null;
            OfficialSimOutcome? runFinalOutcome = null;

            for (int i = 0; i < trace.Count; i++)
            {
                var r = trace[i];
                if (r.Sequence != i)
                    AddBounded(issues, maxIssues, $"Boundary[{i}].SequenceMismatch:expected={i},actual={r.Sequence}");

                switch (r.BoundaryKind)
                {
                    case OfficialBoundaryKind.RunInitial:
                    {
                        if (standaloneMode)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:UnexpectedRunInitialInStandaloneBattle");
                        if (runStarted)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:DuplicateRunInitial");
                        if (i != 0)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunInitialMustBeFirstRecord");
                        if (r.CommandIndex != 0)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunInitialCommandIndexMustBe0(actual={r.CommandIndex})");
                        if (r.Command != null)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunInitialMustNotCarryCommand");
                        if (r.ExecutionOutcome.HasValue)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunInitialMustNotCarryExecutionOutcome(actual={r.ExecutionOutcome.Value})");
                        if (r.RunSnapshot == null || r.BattleSnapshot != null)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunInitialRequiresRunSnapshotOnly");
                        if (r.BattleIndex != -1 || !string.IsNullOrEmpty(r.EncounterId))
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunInitialInvalidBattleAffiliation(battleIndex={r.BattleIndex},enc={r.EncounterId})");

                        runStarted = true;
                        lastStableRunSnap = r.RunSnapshot;
                        break;
                    }

                    case OfficialBoundaryKind.BeforeRunCommand:
                    {
                        if (standaloneMode)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:UnexpectedBeforeRunCommandInStandaloneBattle");
                        if (!runStarted)
                        {
                            missingRequired = true;
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeRunCommandWithoutRunInitial");
                        }
                        if (runEnded)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeRunCommandAfterRunFinal");
                        if (activeRunCmdIdx.HasValue)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:DuplicateOrUnclosedBeforeRunCommand(prev=cmd#{activeRunCmdIdx.Value},curr=cmd#{r.CommandIndex})");
                        if (activeBattleIdx.HasValue)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeRunCommandInsideActiveBattle(battle#{activeBattleIdx.Value})");
                        if (r.RunSnapshot == null || r.BattleSnapshot != null)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeRunCommandRequiresRunSnapshotOnly");
                        if (r.BattleIndex != -1 || !string.IsNullOrEmpty(r.EncounterId))
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeRunCommandInvalidBattleAffiliation");
                        if (r.Command == null)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeRunCommandMissingCommand");
                        if (r.ExecutionOutcome.HasValue)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeRunCommandMustNotCarryExecutionOutcome(actual={r.ExecutionOutcome.Value})");

                        if (r.CommandIndex != nextExpectedCmdIdx)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeRunCommandIndexMismatch(expected={nextExpectedCmdIdx},actual={r.CommandIndex})");
                        CheckExpectedExecutedCommand(expectedExecutedCommands, r.CommandIndex, r.Command, i, issues, maxIssues);

                        if (lastStableRunSnap != null && r.RunSnapshot != null)
                            CheckRunContinuity(lastStableRunSnap, r.RunSnapshot, $"Boundary[{i}](BeforeRunCommand,cmd#{r.CommandIndex})", issues, maxIssues);

                        activeRunCmdIdx = r.CommandIndex;
                        activeRunCmd = r.Command;
                        battleOpenedInCurrentRunCmd = false;
                        nextExpectedCmdIdx++;
                        break;
                    }

                    case OfficialBoundaryKind.AfterRunCommand:
                    {
                        if (standaloneMode)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:UnexpectedAfterRunCommandInStandaloneBattle");
                        if (runEnded)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterRunCommandAfterRunFinal");
                        if (activeBattleIdx.HasValue)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterRunCommandWithUnclosedBattle(battle#{activeBattleIdx.Value})");
                        if (!activeRunCmdIdx.HasValue)
                        {
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterRunCommandWithoutMatchingBefore(cmd#{r.CommandIndex})");
                        }
                        else
                        {
                            if (r.CommandIndex != activeRunCmdIdx.Value)
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterRunCommandIndexMismatch(expected={activeRunCmdIdx.Value},actual={r.CommandIndex})");
                            if (r.Command == null || !r.Command.Equals(activeRunCmd))
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterRunCommandMismatchBeforeCommand(before={activeRunCmd?.Key ?? "<null>"},after={r.Command?.Key ?? "<null>"})");
                        }
                        if (r.RunSnapshot == null || r.BattleSnapshot != null)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterRunCommandRequiresRunSnapshotOnly");
                        if (!r.ExecutionOutcome.HasValue)
                        {
                            missingRequired = true;
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterRunCommandMissingExecutionOutcome(cmd#{r.CommandIndex})");
                        }
                        else if (r.RunSnapshot != null)
                        {
                            CheckRunExecutionOutcomeMatchesSnapshot(r.ExecutionOutcome.Value, r.RunSnapshot, $"Boundary[{i}](AfterRunCommand,cmd#{r.CommandIndex})", issues, maxIssues);
                        }
                        if (r.BattleIndex != -1 || !string.IsNullOrEmpty(r.EncounterId))
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterRunCommandInvalidBattleAffiliation");

                        activeRunCmdIdx = null;
                        activeRunCmd = null;
                        battleOpenedInCurrentRunCmd = false;
                        lastStableRunSnap = r.RunSnapshot;
                        break;
                    }

                    case OfficialBoundaryKind.BattleInitial:
                    {
                        if (activeBattleIdx.HasValue)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:DuplicateOrNestedBattleInitial(active={activeBattleIdx.Value},new={r.BattleIndex})");
                        if (standaloneMode)
                        {
                            if (nextExpectedBattleIdx > 0)
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:DuplicateBattleInitialInStandaloneBattle");
                            if (i != 0)
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:StandaloneBattleInitialMustBeFirstRecord");
                            if (r.CommandIndex != 0)
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:StandaloneBattleInitialCommandIndexMustBe0(actual={r.CommandIndex})");
                        }
                        else
                        {
                            if (!runStarted || runEnded)
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleInitialOutsideActiveRun");
                            if (!activeRunCmdIdx.HasValue || activeRunCmd == null || activeRunCmd.Kind != OfficialSimCommandKind.EnterNode)
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleInitialMustBeInsideEnterNodeCommand(activeCmd={activeRunCmd?.Kind.ToString() ?? "NONE"})");
                            if (battleOpenedInCurrentRunCmd)
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:MultipleBattlesInsideSingleEnterNode");
                            if (r.CommandIndex != nextExpectedCmdIdx - 1)
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleInitialCommandIndexMismatch(expected={nextExpectedCmdIdx - 1},actual={r.CommandIndex})");
                            battleOpenedInCurrentRunCmd = true;
                        }
                        if (r.Command != null)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleInitialMustNotCarryCommand");
                        if (r.ExecutionOutcome.HasValue)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleInitialMustNotCarryExecutionOutcome(actual={r.ExecutionOutcome.Value})");
                        if (r.BattleSnapshot == null || r.RunSnapshot != null)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleInitialRequiresBattleSnapshotOnly");
                        if (r.BattleIndex != nextExpectedBattleIdx)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleIndexMismatch(expected={nextExpectedBattleIdx},actual={r.BattleIndex})");
                        if (string.IsNullOrEmpty(r.EncounterId))
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleInitialMissingEncounterId");

                        activeBattleIdx = r.BattleIndex;
                        activeEncounterId = r.EncounterId;
                        activeBattleNodeId = r.NodeId;
                        activeBattleCmdCount = 0;
                        activeBattleCmdIdx = null;
                        activeBattleCmd = null;
                        activeBeforeBattleSnap = null;
                        activeBattleCommands = new List<(int CommandIndex, OfficialSimCommand Command)>();
                        battleInitialSnapshots.Add(r.BattleSnapshot);
                        battleCommandEntries.Add(activeBattleCommands);
                        lastStableBattleSnap = r.BattleSnapshot;
                        nextExpectedBattleIdx++;
                        break;
                    }

                    case OfficialBoundaryKind.BeforeBattleCommand:
                    {
                        if (!activeBattleIdx.HasValue)
                        {
                            missingRequired = true;
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeBattleCommandOutsideActiveBattle(cmd#{r.CommandIndex},battle#{r.BattleIndex})");
                        }
                        else
                        {
                            if (r.BattleIndex != activeBattleIdx.Value)
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeBattleCommandWrongBattleIndex(expected={activeBattleIdx.Value},actual={r.BattleIndex})");
                            if (!string.Equals(r.EncounterId, activeEncounterId, StringComparison.Ordinal))
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeBattleCommandWrongEncounterId(expected={activeEncounterId},actual={r.EncounterId})");
                            if (!string.Equals(r.NodeId, activeBattleNodeId, StringComparison.Ordinal))
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeBattleCommandWrongNodeId(expected={activeBattleNodeId},actual={r.NodeId})");
                        }
                        if (activeBattleCmdIdx.HasValue)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:DuplicateOrUnclosedBeforeBattleCommand(prev=cmd#{activeBattleCmdIdx.Value},curr=cmd#{r.CommandIndex})");
                        if (r.BattleSnapshot == null || r.RunSnapshot != null)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeBattleCommandRequiresBattleSnapshotOnly");
                        if (r.Command == null)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeBattleCommandMissingCommand");
                        if (r.ExecutionOutcome.HasValue)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeBattleCommandMustNotCarryExecutionOutcome(actual={r.ExecutionOutcome.Value})");

                        if (r.CommandIndex != nextExpectedCmdIdx)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BeforeBattleCommandIndexMismatch(expected={nextExpectedCmdIdx},actual={r.CommandIndex})");
                        CheckExpectedExecutedCommand(expectedExecutedCommands, r.CommandIndex, r.Command, i, issues, maxIssues);

                        if (lastStableBattleSnap != null && r.BattleSnapshot != null)
                        {
                            var cont = CompareBattle(lastStableBattleSnap, r.BattleSnapshot);
                            if (!cont.IsEquivalent)
                                AddBounded(issues, maxIssues, $"Boundary[{i}](BeforeBattleCommand,cmd#{r.CommandIndex}):BattleStateContinuityBreak({string.Join(" | ", cont.Differences.Take(2))})");
                        }

                        activeBattleCmdIdx = r.CommandIndex;
                        activeBattleCmd = r.Command;
                        activeBeforeBattleSnap = r.BattleSnapshot;
                        activeBattleCmdCount++;
                        if (activeBattleCommands != null)
                            activeBattleCommands.Add((r.CommandIndex, r.Command));
                        nextExpectedCmdIdx++;
                        break;
                    }

                    case OfficialBoundaryKind.AfterBattleCommand:
                    {
                        if (!activeBattleIdx.HasValue)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterBattleCommandOutsideActiveBattle(cmd#{r.CommandIndex})");
                        else
                        {
                            if (r.BattleIndex != activeBattleIdx.Value)
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterBattleCommandWrongBattleIndex(expected={activeBattleIdx.Value},actual={r.BattleIndex})");
                            if (!string.Equals(r.EncounterId, activeEncounterId, StringComparison.Ordinal))
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterBattleCommandWrongEncounterId(expected={activeEncounterId},actual={r.EncounterId})");
                            if (!string.Equals(r.NodeId, activeBattleNodeId, StringComparison.Ordinal))
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterBattleCommandWrongNodeId(expected={activeBattleNodeId},actual={r.NodeId})");
                        }
                        if (!activeBattleCmdIdx.HasValue)
                        {
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterBattleCommandWithoutMatchingBefore(cmd#{r.CommandIndex})");
                        }
                        else
                        {
                            if (r.CommandIndex != activeBattleCmdIdx.Value)
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterBattleCommandIndexMismatch(expected={activeBattleCmdIdx.Value},actual={r.CommandIndex})");
                            if (r.Command == null || !r.Command.Equals(activeBattleCmd))
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterBattleCommandMismatchBeforeCommand(before={activeBattleCmd?.Key ?? "<null>"},after={r.Command?.Key ?? "<null>"})");
                        }
                        if (r.BattleSnapshot == null || r.RunSnapshot != null)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterBattleCommandRequiresBattleSnapshotOnly");
                        if (!r.ExecutionOutcome.HasValue)
                        {
                            missingRequired = true;
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:AfterBattleCommandMissingExecutionOutcome(cmd#{r.CommandIndex})");
                        }
                        else if (r.BattleSnapshot != null)
                        {
                            CheckBattleExecutionOutcomeMatchesSnapshot(r.ExecutionOutcome.Value, r.BattleSnapshot, $"Boundary[{i}](AfterBattleCommand,cmd#{r.CommandIndex})", issues, maxIssues);
                        }

                        if (activeBeforeBattleSnap != null && r.BattleSnapshot != null)
                            CheckBattleMonotonicity(activeBeforeBattleSnap, r.BattleSnapshot, $"Boundary[{i}](AfterBattleCommand,cmd#{r.CommandIndex})", issues, maxIssues);

                        activeBattleCmdIdx = null;
                        activeBattleCmd = null;
                        activeBeforeBattleSnap = null;
                        lastStableBattleSnap = r.BattleSnapshot;
                        break;
                    }

                    case OfficialBoundaryKind.BattleFinal:
                    {
                        if (!activeBattleIdx.HasValue)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleFinalWithoutMatchingBattleInitial(battle#{r.BattleIndex})");
                        else
                        {
                            if (r.BattleIndex != activeBattleIdx.Value)
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleFinalWrongBattleIndex(expected={activeBattleIdx.Value},actual={r.BattleIndex})");
                            if (!string.Equals(r.EncounterId, activeEncounterId, StringComparison.Ordinal))
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleFinalWrongEncounterId(expected={activeEncounterId},actual={r.EncounterId})");
                            if (!string.Equals(r.NodeId, activeBattleNodeId, StringComparison.Ordinal))
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleFinalWrongNodeId(expected={activeBattleNodeId},actual={r.NodeId})");
                        }
                        if (activeBattleCmdIdx.HasValue)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleFinalWithUnclosedBattleCommand(cmd#{activeBattleCmdIdx.Value})");
                        if (r.Command != null)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleFinalMustNotCarryCommand");
                        if (r.BattleSnapshot == null || r.RunSnapshot != null)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleFinalRequiresBattleSnapshotOnly");
                        if (!r.ExecutionOutcome.HasValue)
                        {
                            missingRequired = true;
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleFinalMissingExecutionOutcome(battle#{r.BattleIndex})");
                        }
                        else if (r.BattleSnapshot != null)
                        {
                            CheckBattleExecutionOutcomeMatchesSnapshot(r.ExecutionOutcome.Value, r.BattleSnapshot, $"Boundary[{i}](BattleFinal,battle#{r.BattleIndex})", issues, maxIssues, isFinalBoundary: true);
                        }
                        if (r.CommandIndex != nextExpectedCmdIdx - 1)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:BattleFinalCommandIndexMismatch(expected={nextExpectedCmdIdx - 1},actual={r.CommandIndex})");

                        if (lastStableBattleSnap != null && r.BattleSnapshot != null)
                        {
                            var cont = CompareBattle(lastStableBattleSnap, r.BattleSnapshot);
                            if (!cont.IsEquivalent)
                                AddBounded(issues, maxIssues, $"Boundary[{i}](BattleFinal,battle#{r.BattleIndex}):BattleFinalContinuityBreak({string.Join(" | ", cont.Differences.Take(2))})");
                        }

                        if (activeBattleIdx.HasValue)
                        {
                            battleCommandCounts.Add(activeBattleCmdCount);
                            battleFinalSnapshots.Add(r.BattleSnapshot);
                            battleFinalOutcomes.Add(r.ExecutionOutcome);
                            battleEncounterIds.Add(r.EncounterId);
                            battleNodeIds.Add(r.NodeId);
                        }
                        activeBattleIdx = null;
                        activeEncounterId = null;
                        activeBattleNodeId = null;
                        activeBattleCmdCount = 0;
                        lastStableBattleSnap = null;
                        break;
                    }

                    case OfficialBoundaryKind.RunFinal:
                    {
                        if (standaloneMode)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:UnexpectedRunFinalInStandaloneBattle");
                        if (!runStarted)
                        {
                            missingRequired = true;
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunFinalWithoutRunInitial");
                        }
                        if (runEnded)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:DuplicateRunFinal");
                        if (activeRunCmdIdx.HasValue)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunFinalWithUnclosedRunCommand(cmd#{activeRunCmdIdx.Value})");
                        if (activeBattleIdx.HasValue)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunFinalWithUnclosedBattle(battle#{activeBattleIdx.Value})");
                        if (r.Command != null)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunFinalMustNotCarryCommand");
                        if (r.RunSnapshot == null || r.BattleSnapshot != null)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunFinalRequiresRunSnapshotOnly");
                        if (!r.ExecutionOutcome.HasValue)
                        {
                            missingRequired = true;
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunFinalMissingExecutionOutcome");
                        }
                        else if (r.RunSnapshot != null)
                        {
                            if (r.ExecutionOutcome.Value == OfficialSimOutcome.InProgress || r.ExecutionOutcome.Value == OfficialSimOutcome.AwaitingChoice)
                                AddBounded(issues, maxIssues, $"Boundary[{i}]:RunFinalNonTerminalExecutionOutcome({r.ExecutionOutcome.Value})");
                            CheckRunExecutionOutcomeMatchesSnapshot(r.ExecutionOutcome.Value, r.RunSnapshot, $"Boundary[{i}](RunFinal)", issues, maxIssues);
                        }
                        if (r.Phase != OfficialSimPhase.Terminal)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunFinalPhaseMustBeTerminal(actual={r.Phase})");
                        if (r.BattleIndex != -1 || !string.IsNullOrEmpty(r.EncounterId))
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunFinalInvalidBattleAffiliation");
                        if (r.CommandIndex != nextExpectedCmdIdx - 1)
                            AddBounded(issues, maxIssues, $"Boundary[{i}]:RunFinalCommandIndexMismatch(expected={nextExpectedCmdIdx - 1},actual={r.CommandIndex})");

                        if (lastStableRunSnap != null && r.RunSnapshot != null)
                            CheckRunContinuity(lastStableRunSnap, r.RunSnapshot, $"Boundary[{i}](RunFinal)", issues, maxIssues);

                        runEnded = true;
                        runFinalSnap = r.RunSnapshot;
                        runFinalOutcome = r.ExecutionOutcome;
                        lastStableRunSnap = r.RunSnapshot;
                        break;
                    }
                }
            }

            // 종료 시점 완전성 검사 (R01)
            if (activeBattleCmdIdx.HasValue)
            {
                missingRequired = true;
                AddBounded(issues, maxIssues, $"MissingAfterBattleCommand:cmd#{activeBattleCmdIdx.Value}");
            }
            if (activeBattleIdx.HasValue)
            {
                missingRequired = true;
                AddBounded(issues, maxIssues, $"MissingBattleFinal:battle#{activeBattleIdx.Value}");
            }
            if (activeRunCmdIdx.HasValue)
            {
                missingRequired = true;
                AddBounded(issues, maxIssues, $"MissingAfterRunCommand:cmd#{activeRunCmdIdx.Value}");
            }
            if (standaloneMode)
            {
                if (nextExpectedBattleIdx == 0)
                {
                    missingRequired = true;
                    AddBounded(issues, maxIssues, "MissingBattleInitial");
                }
                if (battleFinalSnapshots.Count != 1)
                {
                    missingRequired = true;
                    AddBounded(issues, maxIssues, $"StandaloneBattleFinalCountMismatch:actual={battleFinalSnapshots.Count}");
                }
                else
                {
                    if (expectedFinalBattleSnapshot != null)
                    {
                        var cmpFinal = CompareBattle(battleFinalSnapshots[0], expectedFinalBattleSnapshot);
                        if (!cmpFinal.IsEquivalent)
                            AddBounded(issues, maxIssues, $"BattleFinalSnapshotMismatchResult:{string.Join(" | ", cmpFinal.Differences.Take(2))}");
                    }
                    if (expectedFinalOutcome.HasValue && battleFinalOutcomes[0].HasValue && battleFinalOutcomes[0].Value != expectedFinalOutcome.Value)
                        AddBounded(issues, maxIssues, $"BattleFinalExecutionOutcomeMismatchResult:boundary={battleFinalOutcomes[0].Value},result={expectedFinalOutcome.Value}");
                }
            }
            else
            {
                if (!runStarted)
                {
                    missingRequired = true;
                    AddBounded(issues, maxIssues, "MissingRunInitial");
                }
                if (!runEnded)
                {
                    missingRequired = true;
                    AddBounded(issues, maxIssues, "MissingRunFinal");
                }
                else
                {
                    if (expectedFinalRunSnapshot != null && runFinalSnap != null)
                    {
                        var cmpFinal = CompareRun(runFinalSnap, expectedFinalRunSnapshot);
                        if (!cmpFinal.IsEquivalent)
                            AddBounded(issues, maxIssues, $"RunFinalSnapshotMismatchResult:{string.Join(" | ", cmpFinal.Differences.Take(2))}");
                    }
                    if (expectedFinalOutcome.HasValue && runFinalOutcome.HasValue && runFinalOutcome.Value != expectedFinalOutcome.Value)
                        AddBounded(issues, maxIssues, $"RunFinalExecutionOutcomeMismatchResult:boundary={runFinalOutcome.Value},result={expectedFinalOutcome.Value}");
                }
            }

            int observedCommands = nextExpectedCmdIdx - 1;
            if (expectedCommands >= 0 && observedCommands != expectedCommands)
            {
                missingRequired = true;
                AddBounded(issues, maxIssues, $"ObservedCommandCountMismatch:observed={observedCommands},expected={expectedCommands}");
            }
            if (expectedExecutedCommands != null && expectedExecutedCommands.Count != observedCommands)
            {
                missingRequired = true;
                AddBounded(issues, maxIssues, $"ExecutedCommandsCountMismatch:executed={expectedExecutedCommands.Count},observed={observedCommands}");
            }
            if (expectedBattles >= 0 && nextExpectedBattleIdx != expectedBattles)
            {
                missingRequired = true;
                AddBounded(issues, maxIssues, $"ObservedBattleCountMismatch:observed={nextExpectedBattleIdx},expected={expectedBattles}");
            }
            if (expectedBattleRecords != null)
            {
                if (battleFinalSnapshots.Count != expectedBattleRecords.Count)
                {
                    missingRequired = true;
                    AddBounded(issues, maxIssues, $"ClosedBattleCountMismatch:closed={battleFinalSnapshots.Count},records={expectedBattleRecords.Count}");
                }
                int minB = Math.Min(battleFinalSnapshots.Count, expectedBattleRecords.Count);
                for (int b = 0; b < minB; b++)
                {
                    var rec = expectedBattleRecords[b];
                    if (rec == null)
                    {
                        AddBounded(issues, maxIssues, $"ExpectedBattleRecord[{b}]Null");
                        continue;
                    }
                    if (!string.Equals(battleEncounterIds[b], rec.EncounterId, StringComparison.Ordinal))
                        AddBounded(issues, maxIssues, $"Battle[{b}].EncounterIdMismatchRecord:boundary={battleEncounterIds[b]},record={rec.EncounterId}");
                    string expectedNodeId = "F" + Inv(rec.Floor) + "-N" + Inv(rec.Node);
                    if (!string.Equals(battleNodeIds[b], expectedNodeId, StringComparison.Ordinal))
                        AddBounded(issues, maxIssues, $"Battle[{b}].NodeIdMismatchRecord:boundary={battleNodeIds[b]},expected={expectedNodeId}");
                    if (battleCommandCounts[b] != rec.CommandsExecuted)
                        AddBounded(issues, maxIssues, $"Battle[{b}].CommandCountMismatchRecord:boundary={battleCommandCounts[b]},record={rec.CommandsExecuted}");
                    if (battleFinalOutcomes[b].HasValue && battleFinalOutcomes[b].Value != rec.SimOutcome)
                        AddBounded(issues, maxIssues, $"Battle[{b}].ExecutionOutcomeMismatchRecord:boundary={battleFinalOutcomes[b].Value},record={rec.SimOutcome}");
                    if (rec.InitialBattleSnapshot != null && b < battleInitialSnapshots.Count)
                    {
                        var cmpInit = CompareBattle(battleInitialSnapshots[b], rec.InitialBattleSnapshot);
                        if (!cmpInit.IsEquivalent)
                            AddBounded(issues, maxIssues, $"Battle[{b}].InitialSnapshotMismatchRecord:{string.Join(" | ", cmpInit.Differences.Take(2))}");
                    }
                    if (rec.FinalBattleSnapshot != null)
                    {
                        var cmpB = CompareBattle(battleFinalSnapshots[b], rec.FinalBattleSnapshot);
                        if (!cmpB.IsEquivalent)
                            AddBounded(issues, maxIssues, $"Battle[{b}].FinalSnapshotMismatchRecord:{string.Join(" | ", cmpB.Differences.Take(2))}");
                    }
                    if (b < battleCommandEntries.Count && rec.AutoAttackTrace != null)
                    {
                        var bCmds = battleCommandEntries[b];
                        var expectedAutoCmds = bCmds
                            .Where(x => x.Command != null && (x.Command.Kind == OfficialSimCommandKind.AutoAttackStep || x.Command.Kind == OfficialSimCommandKind.AutoAttackAll))
                            .ToList();
                        if (expectedAutoCmds.Count != rec.AutoAttackTrace.Count)
                        {
                            AddBounded(issues, maxIssues, $"Battle[{b}].AutoAttackTraceCountMismatchBoundary:trace={rec.AutoAttackTrace.Count},boundary={expectedAutoCmds.Count}");
                        }
                        else
                        {
                            for (int k = 0; k < expectedAutoCmds.Count; k++)
                            {
                                var inv = rec.AutoAttackTrace[k];
                                if (inv == null) continue;
                                var exp = expectedAutoCmds[k];
                                bool expAll = exp.Command.Kind == OfficialSimCommandKind.AutoAttackAll;
                                if (inv.CommandIndex != exp.CommandIndex || inv.IsAutoAll != expAll)
                                    AddBounded(issues, maxIssues, $"Battle[{b}].AutoAttackTrace[{k}]MismatchBoundary(trace=cmd#{inv.CommandIndex}/all={inv.IsAutoAll},boundary=cmd#{exp.CommandIndex}/all={expAll})");
                            }
                        }
                    }
                }
            }

            if (issues.Count > 0)
            {
                var status = missingRequired
                    ? OfficialRecordValidationStatus.MissingRequiredRecord
                    : OfficialRecordValidationStatus.InvalidStructure;
                return new OfficialRecordValidationResult(status, true, issues);
            }
            return new OfficialRecordValidationResult(OfficialRecordValidationStatus.Valid, true, Array.Empty<string>());
        }

        private static void CheckExpectedExecutedCommand(
            IReadOnlyList<OfficialSimCommand> expectedExecutedCommands,
            int commandIndex,
            OfficialSimCommand boundaryCmd,
            int boundaryPos,
            List<string> issues,
            int maxIssues)
        {
            if (expectedExecutedCommands == null) return;
            if (commandIndex < 1 || commandIndex > expectedExecutedCommands.Count)
            {
                AddBounded(issues, maxIssues, $"Boundary[{boundaryPos}]:CommandIndexOutOfExecutedRange(cmd#{commandIndex},executed={expectedExecutedCommands.Count})");
                return;
            }
            var expectedCmd = expectedExecutedCommands[commandIndex - 1];
            if (expectedCmd == null || boundaryCmd == null || !expectedCmd.Equals(boundaryCmd))
            {
                AddBounded(issues, maxIssues, $"Boundary[{boundaryPos}]:CommandMismatchExecutedCommands(cmd#{commandIndex},boundary={boundaryCmd?.Key ?? "<null>"},executed={expectedCmd?.Key ?? "<null>"})");
            }
        }

        private static void CheckRunContinuity(
            OfficialRunStateSnapshot prev,
            OfficialRunStateSnapshot next,
            string label,
            List<string> issues,
            int maxIssues)
        {
            if (!string.Equals(prev.OfficialSaveJson, next.OfficialSaveJson, StringComparison.Ordinal))
            {
                AddBounded(issues, maxIssues, $"{label}:RunStateContinuityBreak(OfficialRunSaveV4JsonChangedBetweenCommands)");
                return;
            }
            string[] invariantKeys = { "SavePhase", "PendingShopLethal", "PendingEventLethalGen", "PendingEventCardChoices", "PendingSpecialCards" };
            foreach (string key in invariantKeys)
            {
                string valPrev = FindSectionValue(prev.Sections, key);
                string valNext = FindSectionValue(next.Sections, key);
                if (!string.Equals(valPrev, valNext, StringComparison.Ordinal))
                    AddBounded(issues, maxIssues, $"{label}:RunStateContinuityBreak({key}:prev={valPrev},next={valNext})");
            }
        }

        private static void CheckBattleMonotonicity(
            OfficialBattleStateSnapshot before,
            OfficialBattleStateSnapshot after,
            string label,
            List<string> issues,
            int maxIssues)
        {
            if (TryParseBattleSectionLong(before.Sections, "Rng", "Consumed=", out long rngBefore)
                && TryParseBattleSectionLong(after.Sections, "Rng", "Consumed=", out long rngAfter)
                && rngAfter < rngBefore)
            {
                AddBounded(issues, maxIssues, $"{label}:BattleRngRegressed(before={rngBefore},after={rngAfter})");
            }
            if (TryParseBattleSectionLong(before.Sections, "Meta", "Turn=", out long turnBefore)
                && TryParseBattleSectionLong(after.Sections, "Meta", "Turn=", out long turnAfter)
                && turnAfter < turnBefore)
            {
                AddBounded(issues, maxIssues, $"{label}:BattleTurnRegressed(before={turnBefore},after={turnAfter})");
            }
        }

        private static void CheckRunExecutionOutcomeMatchesSnapshot(
            OfficialSimOutcome executionOutcome,
            OfficialRunStateSnapshot snapshot,
            string label,
            List<string> issues,
            int maxIssues,
            bool isStandaloneBattleSnapshot = false)
        {
            string snapOutcome = FindSectionValue(snapshot.Sections, "SimOutcome");
            if (!string.Equals(snapOutcome, executionOutcome.ToString(), StringComparison.Ordinal))
            {
                AddBounded(issues, maxIssues, $"{label}:ExecutionOutcomeMismatchRunSnapshot(boundary={executionOutcome},snapshot={snapOutcome})");
            }

            // EXEC05-D03: 섹션 문자열 자기 비교에 그치지 않고 공식 OfficialRunSaveV4Json 권위 상태와 교차 검증한다.
            if (isStandaloneBattleSnapshot) return;
            if (string.IsNullOrWhiteSpace(snapshot.OfficialSaveJson))
            {
                AddBounded(issues, maxIssues, $"{label}:RunSnapshotMissingOfficialSaveJson");
                return;
            }
            if (!snapshot.TryGetParsedSaveDto(out var dto, out var parseErr))
            {
                AddBounded(issues, maxIssues, $"{label}:RunSnapshotInvalidOfficialSaveJson({parseErr ?? "null"})");
                return;
            }
            switch (executionOutcome)
            {
                case OfficialSimOutcome.Victory:
                    if (dto.Outcome != RunOutcome.Victory
                        || dto.Phase != OfficialRunSavePhase.SettlementPending
                        || dto.Floor != RunMapLayout.FloorCount
                        || dto.Settlement == null
                        || dto.Settlement.Outcome != RunOutcome.Victory)
                    {
                        AddBounded(issues, maxIssues, $"{label}:ExecutionOutcomeVictoryMismatchOfficialSave(outcome={dto.Outcome},phase={dto.Phase},floor={dto.Floor},settlement={dto.Settlement?.Outcome.ToString() ?? "null"})");
                    }
                    break;
                case OfficialSimOutcome.Defeat:
                    if (dto.Outcome != RunOutcome.Defeat
                        || dto.Phase != OfficialRunSavePhase.SettlementPending
                        || dto.Settlement == null
                        || dto.Settlement.Outcome != RunOutcome.Defeat)
                    {
                        AddBounded(issues, maxIssues, $"{label}:ExecutionOutcomeDefeatMismatchOfficialSave(outcome={dto.Outcome},phase={dto.Phase},settlement={dto.Settlement?.Outcome.ToString() ?? "null"})");
                    }
                    break;
                case OfficialSimOutcome.Forfeited:
                    if (dto.Outcome != RunOutcome.Forfeit
                        || dto.Phase != OfficialRunSavePhase.SettlementPending
                        || dto.Settlement == null
                        || dto.Settlement.Outcome != RunOutcome.Forfeit)
                    {
                        AddBounded(issues, maxIssues, $"{label}:ExecutionOutcomeForfeitedMismatchOfficialSave(outcome={dto.Outcome},phase={dto.Phase},settlement={dto.Settlement?.Outcome.ToString() ?? "null"})");
                    }
                    break;
                case OfficialSimOutcome.ScopeCompleted:
                case OfficialSimOutcome.Unfinished:
                case OfficialSimOutcome.IllegalCommand:
                case OfficialSimOutcome.InProgress:
                case OfficialSimOutcome.AwaitingChoice:
                    if (dto.Outcome != RunOutcome.InProgress)
                    {
                        AddBounded(issues, maxIssues, $"{label}:ExecutionOutcome{executionOutcome}MismatchOfficialSave(outcome={dto.Outcome},phase={dto.Phase})");
                    }
                    break;
                case OfficialSimOutcome.SimulationError:
                    break;
            }
        }

        private static void CheckBattleExecutionOutcomeMatchesSnapshot(
            OfficialSimOutcome executionOutcome,
            OfficialBattleStateSnapshot snapshot,
            string label,
            List<string> issues,
            int maxIssues,
            bool isFinalBoundary = false)
        {
            if (executionOutcome == OfficialSimOutcome.ScopeCompleted)
            {
                AddBounded(issues, maxIssues, $"{label}:ScopeCompletedInvalidInBattleBoundary");
                return;
            }
            if (isFinalBoundary && (executionOutcome == OfficialSimOutcome.InProgress || executionOutcome == OfficialSimOutcome.AwaitingChoice))
            {
                AddBounded(issues, maxIssues, $"{label}:BattleFinalNonTerminalExecutionOutcome({executionOutcome})");
                return;
            }
            string outcomeToken = ExtractBattleSectionToken(snapshot.Sections, "Meta", "Outcome=");
            string abandonedToken = ExtractBattleSectionToken(snapshot.Sections, "Meta", "Abandoned=");
            string emergencyToken = ExtractBattleSectionToken(snapshot.Sections, "Meta", "Emergency=");
            string stateToken = ExtractBattleSectionToken(snapshot.Sections, "Meta", "State=");
            string choiceActiveToken = ExtractBattleSectionToken(snapshot.Sections, "Choice", "Active=");

            bool abandoned = string.Equals(abandonedToken, "1", StringComparison.Ordinal);
            bool emergency = string.Equals(emergencyToken, "1", StringComparison.Ordinal);

            switch (executionOutcome)
            {
                case OfficialSimOutcome.Victory:
                    if (!string.Equals(outcomeToken, "Victory", StringComparison.Ordinal) || abandoned || emergency)
                        AddBounded(issues, maxIssues, $"{label}:ExecutionOutcomeVictoryMismatchBattleSnapshot(Outcome={outcomeToken},Abandoned={abandonedToken},Emergency={emergencyToken})");
                    break;
                case OfficialSimOutcome.Defeat:
                    if (!string.Equals(outcomeToken, "Defeat", StringComparison.Ordinal) || abandoned || emergency)
                        AddBounded(issues, maxIssues, $"{label}:ExecutionOutcomeDefeatMismatchBattleSnapshot(Outcome={outcomeToken},Abandoned={abandonedToken},Emergency={emergencyToken})");
                    break;
                case OfficialSimOutcome.Forfeited:
                    if (!abandoned || !string.Equals(outcomeToken, "None", StringComparison.Ordinal) || emergency)
                        AddBounded(issues, maxIssues, $"{label}:ExecutionOutcomeForfeitedMismatchBattleSnapshot(Outcome={outcomeToken},Abandoned={abandonedToken},Emergency={emergencyToken})");
                    break;
                case OfficialSimOutcome.InProgress:
                    if (!string.Equals(outcomeToken, "None", StringComparison.Ordinal) || abandoned || emergency)
                        AddBounded(issues, maxIssues, $"{label}:ExecutionOutcomeInProgressMismatchBattleSnapshot(Outcome={outcomeToken},Abandoned={abandonedToken},Emergency={emergencyToken})");
                    break;
                case OfficialSimOutcome.AwaitingChoice:
                    bool isWaiting = string.Equals(stateToken, "WaitingDiscard", StringComparison.Ordinal)
                        || string.Equals(choiceActiveToken, "1", StringComparison.Ordinal);
                    if (!string.Equals(outcomeToken, "None", StringComparison.Ordinal) || abandoned || emergency || !isWaiting)
                        AddBounded(issues, maxIssues, $"{label}:ExecutionOutcomeAwaitingChoiceMismatchBattleSnapshot(Outcome={outcomeToken},State={stateToken},ChoiceActive={choiceActiveToken})");
                    break;
                case OfficialSimOutcome.Unfinished:
                case OfficialSimOutcome.IllegalCommand:
                    if (!string.Equals(outcomeToken, "None", StringComparison.Ordinal) || abandoned || emergency)
                        AddBounded(issues, maxIssues, $"{label}:ExecutionOutcome{executionOutcome}MismatchBattleSnapshot(Outcome={outcomeToken},Abandoned={abandonedToken},Emergency={emergencyToken})");
                    break;
                case OfficialSimOutcome.SimulationError:
                    if ((string.Equals(outcomeToken, "Victory", StringComparison.Ordinal) || string.Equals(outcomeToken, "Defeat", StringComparison.Ordinal))
                        && !emergency && !abandoned)
                    {
                        AddBounded(issues, maxIssues, $"{label}:ExecutionOutcomeSimulationErrorContradictsCleanBattleOutcome(Outcome={outcomeToken},Emergency={emergencyToken})");
                    }
                    break;
            }
        }

        internal static string BattleToken(OfficialBattleStateSnapshot snapshot, string section, string tokenPrefix) =>
            snapshot == null ? string.Empty : ExtractBattleSectionToken(snapshot.Sections, section, tokenPrefix);

        internal static string RunSection(OfficialRunStateSnapshot snapshot, string key) =>
            snapshot == null ? string.Empty : FindSectionValue(snapshot.Sections, key);

        private static string ExtractBattleSectionToken(
            IReadOnlyList<KeyValuePair<string, string>> sections,
            string sectionKey,
            string tokenPrefix)
        {
            string raw = FindSectionValue(sections, sectionKey);
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            int idx = raw.IndexOf(tokenPrefix, StringComparison.Ordinal);
            if (idx < 0) return string.Empty;
            int start = idx + tokenPrefix.Length;
            int end = raw.IndexOf(';', start);
            return end >= 0 ? raw.Substring(start, end - start) : raw.Substring(start);
        }

        private static string FindSectionValue(IReadOnlyList<KeyValuePair<string, string>> sections, string key)
        {
            if (sections == null) return string.Empty;
            for (int i = 0; i < sections.Count; i++)
            {
                if (string.Equals(sections[i].Key, key, StringComparison.Ordinal))
                    return sections[i].Value ?? string.Empty;
            }
            return string.Empty;
        }

        private static bool TryParseBattleSectionLong(
            IReadOnlyList<KeyValuePair<string, string>> sections,
            string sectionKey,
            string tokenPrefix,
            out long value)
        {
            value = 0;
            string sub = ExtractBattleSectionToken(sections, sectionKey, tokenPrefix);
            if (string.IsNullOrEmpty(sub)) return false;
            return long.TryParse(sub, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        public static OfficialBoundaryTraceComparisonResult CompareBoundaryStates(
            IReadOnlyList<OfficialBoundaryStateRecord> a,
            IReadOnlyList<OfficialBoundaryStateRecord> b,
            int expectedCommandsA = -1,
            int expectedCommandsB = -1,
            int expectedBattlesA = -1,
            int expectedBattlesB = -1,
            IReadOnlyList<OfficialSimCommand> expectedExecutedCommandsA = null,
            IReadOnlyList<OfficialSimCommand> expectedExecutedCommandsB = null,
            bool? isStandaloneBattle = null,
            OfficialSimOutcome? expectedFinalOutcomeA = null,
            OfficialSimOutcome? expectedFinalOutcomeB = null)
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

            // 계층 A: 양측 각 경계 기록에 대해 독립 수명주기·완전성·순서·연속성·ExecutionOutcome 검증 수행
            var valA = ValidateBoundaryTrace(a, expectedCommandsA, expectedBattlesA, expectedExecutedCommandsA, isStandaloneBattle: isStandaloneBattle, expectedFinalOutcome: expectedFinalOutcomeA);
            var valB = ValidateBoundaryTrace(b, expectedCommandsB, expectedBattlesB, expectedExecutedCommandsB, isStandaloneBattle: isStandaloneBattle, expectedFinalOutcome: expectedFinalOutcomeB);
            if (!valA.IsComparable || !valB.IsComparable)
            {
                foreach (var issue in valA.Issues) AddBounded(diffs, 64, "InvalidBoundaryA:" + issue);
                foreach (var issue in valB.Issues) AddBounded(diffs, 64, "InvalidBoundaryB:" + issue);
                return new OfficialBoundaryTraceComparisonResult(false, false, a.Count, b.Count, valA.IsComparable ? uncompA : uncompA + 1, valB.IsComparable ? uncompB : uncompB + 1, diffs);
            }

            const int maxRecordedDiffs = 64;
            foreach (var issue in valA.Issues) AddBounded(diffs, maxRecordedDiffs, "InvalidBoundaryA:" + issue);
            foreach (var issue in valB.Issues) AddBounded(diffs, maxRecordedDiffs, "InvalidBoundaryB:" + issue);

            if (a.Count != b.Count)
                AddBounded(diffs, maxRecordedDiffs, $"BoundaryCount: a={a.Count} vs b={b.Count}");

            int min = Math.Min(a.Count, b.Count);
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
                if (ra.ExecutionOutcome != rb.ExecutionOutcome)
                    AddBounded(diffs, maxRecordedDiffs, $"Boundary[{i}].ExecutionOutcome: a={(ra.ExecutionOutcome?.ToString() ?? "<null>")} vs b={(rb.ExecutionOutcome?.ToString() ?? "<null>")}");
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

        /// <summary>공식 <see cref="OfficialSimOutcome"/> 값을 계층 A/C 종료 범주로 분류한다 (PM-F03-02).</summary>
        public static OfficialSimTerminationKind ClassifyTermination(OfficialSimOutcome outcome)
        {
            if (!Enum.IsDefined(typeof(OfficialSimOutcome), outcome)) return OfficialSimTerminationKind.Unknown;
            switch (outcome)
            {
                case OfficialSimOutcome.Victory: return OfficialSimTerminationKind.NormalVictory;
                case OfficialSimOutcome.Defeat: return OfficialSimTerminationKind.NormalDefeat;
                case OfficialSimOutcome.Forfeited: return OfficialSimTerminationKind.NormalForfeit;
                case OfficialSimOutcome.ScopeCompleted: return OfficialSimTerminationKind.NormalScopeCompleted;
                case OfficialSimOutcome.Unfinished: return OfficialSimTerminationKind.NormalUnfinished;
                case OfficialSimOutcome.InProgress:
                case OfficialSimOutcome.AwaitingChoice: return OfficialSimTerminationKind.NonTerminal;
                case OfficialSimOutcome.IllegalCommand: return OfficialSimTerminationKind.IllegalCommand;
                case OfficialSimOutcome.SimulationError: return OfficialSimTerminationKind.SimulationError;
                default: return OfficialSimTerminationKind.Unknown;
            }
        }

        /// <summary>
        /// 단일 <see cref="OfficialSimResult"/> 전체의 독립 유효성 검증 (계층 A, EXEC-03 R01~R05 + EXEC-04 PM-F03-01~05).
        /// 정상 종료·비종료(InProgress/AwaitingChoice)·오류 실행·불법 명령·기록 비활성·필수 기록 누락·구조 오류·비교 불가능 상태를 엄격히 구분한다.
        /// <paramref name="allowErrorOrIllegalTermination"/>가 true이더라도 오류·불법 명령 결과의 <see cref="OfficialSimValidationResult.Status"/>와
        /// <see cref="OfficialSimValidationResult.IsValid"/>는 절대 정상 Valid로 변환되지 않으며, 구조적 진단 유효성(<see cref="OfficialSimValidationResult.IsStructurallyValid"/>)만 별도 판정한다.
        /// </summary>
        public static OfficialSimValidationResult ValidateSimResult(
            OfficialSimResult result,
            bool requireBoundaryStates = true,
            bool allowErrorOrIllegalTermination = false)
        {
            if (result == null)
            {
                return new OfficialSimValidationResult(
                    OfficialRecordValidationStatus.MissingRequiredRecord,
                    terminationKind: OfficialSimTerminationKind.Unknown,
                    isNormalExecution: false,
                    isStructurallyValid: false,
                    isRecordingActive: false,
                    isComparable: false,
                    issues: new[] { "SimResultNull" });
            }

            var issues = new List<string>();
            const int maxIssues = 64;

            var termKind = ClassifyTermination(result.Outcome);
            if (termKind == OfficialSimTerminationKind.Unknown)
            {
                AddBounded(issues, maxIssues, $"UnknownOutcome:{(int)result.Outcome}");
                return new OfficialSimValidationResult(
                    OfficialRecordValidationStatus.UncomparableState,
                    termKind,
                    isNormalExecution: false,
                    isStructurallyValid: false,
                    isRecordingActive: result.BoundaryStatesRecorded,
                    isComparable: false,
                    issues: issues);
            }
            if (!Enum.IsDefined(typeof(OfficialSimScope), result.Scope))
            {
                AddBounded(issues, maxIssues, $"UnknownScope:{(int)result.Scope}");
                return new OfficialSimValidationResult(
                    OfficialRecordValidationStatus.UncomparableState,
                    termKind,
                    isNormalExecution: false,
                    isStructurallyValid: false,
                    isRecordingActive: result.BoundaryStatesRecorded,
                    isComparable: false,
                    issues: issues);
            }

            bool isErrorOutcome = termKind == OfficialSimTerminationKind.SimulationError;
            bool isIllegalOutcome = termKind == OfficialSimTerminationKind.IllegalCommand || result.IllegalCommandAttempts > 0;
            bool isNonTerminal = termKind == OfficialSimTerminationKind.NonTerminal;
            bool isNormalExecution = !isErrorOutcome && !isIllegalOutcome && !isNonTerminal;

            // PM-F03-02: InProgress / AwaitingChoice 비종료 상태는 절대 정상 Valid가 될 수 없다.
            if (isNonTerminal)
            {
                AddBounded(issues, maxIssues, $"NonTerminalOutcome:{result.Outcome}");
                return new OfficialSimValidationResult(
                    OfficialRecordValidationStatus.NonTerminalOutcome,
                    termKind,
                    isNormalExecution: false,
                    isStructurallyValid: false,
                    isRecordingActive: result.BoundaryStatesRecorded,
                    isComparable: false,
                    issues: issues);
            }

            // 실행 식별 정보 및 범위·일관성 검증 (PM-F03-01 / PM-F03-02 / PM-F03-04)
            if (string.IsNullOrWhiteSpace(result.ClassId)) AddBounded(issues, maxIssues, "MissingClassId");
            if (string.IsNullOrWhiteSpace(result.PolicyId)) AddBounded(issues, maxIssues, "MissingPolicyId");
            if (string.IsNullOrWhiteSpace(result.PolicyVersion)) AddBounded(issues, maxIssues, "MissingPolicyVersion");
            if (string.IsNullOrWhiteSpace(result.ContentFingerprint)) AddBounded(issues, maxIssues, "MissingContentFingerprint");
            if (result.MaxFloor < 1 || result.MaxFloor > 5) AddBounded(issues, maxIssues, $"InvalidMaxFloor:{result.MaxFloor}");
            if (result.IsStandaloneBattle && result.Scope != OfficialSimScope.SingleBattle)
                AddBounded(issues, maxIssues, $"StandaloneBattleScopeMismatch:{result.Scope}");
            if (result.CommandsExecuted < 0) AddBounded(issues, maxIssues, $"NegativeCommandsExecuted:{result.CommandsExecuted}");
            if (result.IllegalCommandAttempts < 0) AddBounded(issues, maxIssues, $"NegativeIllegalCommandAttempts:{result.IllegalCommandAttempts}");
            if (result.NodesCompleted < 0) AddBounded(issues, maxIssues, $"NegativeNodesCompleted:{result.NodesCompleted}");
            if (result.FloorReached < 0 || result.FloorReached > 5) AddBounded(issues, maxIssues, $"InvalidFloorReached:{result.FloorReached}");
            if (result.FinalMaxHp < 0) AddBounded(issues, maxIssues, $"NegativeFinalMaxHp:{result.FinalMaxHp}");
            if (result.FinalGold < 0) AddBounded(issues, maxIssues, $"NegativeFinalGold:{result.FinalGold}");

            // 결과 분류·종료 사유·오류 정보 일관성 검증 (PM-F03-02 / PM-F04-03)
            string expectedClassification = OfficialCoreSimulator.ClassificationOf(result.Outcome);
            if (!string.Equals(result.Classification, expectedClassification, StringComparison.Ordinal))
                AddBounded(issues, maxIssues, $"ClassificationMismatchOutcome:expected={expectedClassification},actual={result.Classification ?? "<null>"}");
            if (string.IsNullOrWhiteSpace(result.EndReason))
                AddBounded(issues, maxIssues, "MissingEndReason");
            if (isErrorOutcome)
            {
                if (string.IsNullOrWhiteSpace(result.ErrorCode))
                    AddBounded(issues, maxIssues, "SimulationErrorMissingErrorCode");
                else if (IsReservedNormalEndReason(result.ErrorCode))
                    AddBounded(issues, maxIssues, $"SimulationErrorUsesNormalReasonAsErrorCode:{result.ErrorCode}");
                if (!string.Equals(result.Classification, BattleOutcomeClassification.SimulationError, StringComparison.Ordinal))
                    AddBounded(issues, maxIssues, $"SimulationErrorClassificationMismatch:{result.Classification ?? "<null>"}");
            }
            else if (isNormalExecution)
            {
                if (!string.IsNullOrEmpty(result.ErrorCode))
                    AddBounded(issues, maxIssues, $"NormalOutcomeCarriesErrorCode:{result.ErrorCode}");
                if (!string.IsNullOrEmpty(result.ErrorDetail))
                    AddBounded(issues, maxIssues, $"NormalOutcomeCarriesErrorDetail:{result.ErrorDetail}");
                if (result.IllegalCommandAttempts != 0)
                    AddBounded(issues, maxIssues, $"NormalOutcomeHasIllegalCommandAttempts:{result.IllegalCommandAttempts}");
            }
            if (result.Outcome == OfficialSimOutcome.IllegalCommand)
            {
                if (result.IllegalCommandAttempts <= 0)
                    AddBounded(issues, maxIssues, "IllegalCommandOutcomeWithZeroAttempts");
                if (!string.IsNullOrEmpty(result.ErrorCode))
                    AddBounded(issues, maxIssues, $"IllegalCommandCarriesErrorCode:{result.ErrorCode}");
            }
            if (result.Outcome != OfficialSimOutcome.IllegalCommand && !isErrorOutcome && result.IllegalCommandAttempts > 0)
                AddBounded(issues, maxIssues, $"NonIllegalOutcomeWithIllegalAttempts:outcome={result.Outcome},attempts={result.IllegalCommandAttempts}");

            // 일반 모드에서는 오류·불법 명령 종료를 즉시 실행 오류/불법 명령 상태로 차단한다 (PM-F03-03).
            if (isErrorOutcome && !allowErrorOrIllegalTermination)
            {
                AddBounded(issues, maxIssues, $"ExecutionError:{result.ErrorCode ?? "UNKNOWN"}:{result.ErrorDetail ?? result.EndReason ?? ""}");
                return new OfficialSimValidationResult(
                    OfficialRecordValidationStatus.ExecutionError,
                    termKind,
                    isNormalExecution: false,
                    isStructurallyValid: false,
                    isRecordingActive: result.BoundaryStatesRecorded,
                    isComparable: false,
                    issues: issues,
                    isFullRunVictory: false,
                    isStandaloneBattleVictory: false);
            }
            if (isIllegalOutcome && !allowErrorOrIllegalTermination)
            {
                AddBounded(issues, maxIssues, $"IllegalCommandTermination:attempts={result.IllegalCommandAttempts},reason={result.EndReason ?? ""}");
                return new OfficialSimValidationResult(
                    OfficialRecordValidationStatus.IllegalCommandTermination,
                    termKind,
                    isNormalExecution: false,
                    isStructurallyValid: false,
                    isRecordingActive: result.BoundaryStatesRecorded,
                    isComparable: false,
                    issues: issues,
                    isFullRunVictory: false,
                    isStandaloneBattleVictory: false);
            }

            // 컬렉션 null 원소 안전 검사 (PM-F03-04)
            for (int i = 0; i < result.FinalDeckCardIds.Count; i++)
                if (string.IsNullOrWhiteSpace(result.FinalDeckCardIds[i])) AddBounded(issues, maxIssues, $"FinalDeckCardIds[{i}]NullOrEmpty");
            for (int i = 0; i < result.FinalRelicIds.Count; i++)
                if (string.IsNullOrWhiteSpace(result.FinalRelicIds[i])) AddBounded(issues, maxIssues, $"FinalRelicIds[{i}]NullOrEmpty");
            for (int i = 0; i < result.VisitedNodeIds.Count; i++)
                if (string.IsNullOrWhiteSpace(result.VisitedNodeIds[i])) AddBounded(issues, maxIssues, $"VisitedNodeIds[{i}]NullOrEmpty");
            for (int i = 0; i < result.ClearedFloors.Count; i++)
                if (result.ClearedFloors[i] < 1 || result.ClearedFloors[i] > 5) AddBounded(issues, maxIssues, $"ClearedFloors[{i}]OutOfRange:{result.ClearedFloors[i]}");
            if (!result.IsStandaloneBattle && !isErrorOutcome && result.VisitedNodeIds.Count != result.NodesCompleted)
                AddBounded(issues, maxIssues, $"NodesCompletedMismatchVisitedNodes:NodesCompleted={result.NodesCompleted},Visited={result.VisitedNodeIds.Count}");

            // 최종 스냅샷 필수성·비교 가능성·권위 원본 대조 및 전체 런 승리 판정 (PM-F04-01 / PM-F04-02 / PM-F04-03)
            bool verifiedFullRunVictory = false;
            bool verifiedStandaloneBattleVictory = false;
            OfficialRunSaveDTO parsedRunDto = null;
            OfficialRunSaveDTO parsedStandaloneDto = null;
            int? standaloneSnapPlayerHp = null;

            if (result.IsStandaloneBattle)
            {
                if (result.FinalBattleSnapshot == null)
                    return new OfficialSimValidationResult(OfficialRecordValidationStatus.MissingRequiredRecord, termKind, isNormalExecution, false, result.BoundaryStatesRecorded, false, issues.Concat(new[] { "MissingFinalBattleSnapshot" }), false, false);
                if (!result.FinalBattleSnapshot.IsComparable)
                    return new OfficialSimValidationResult(OfficialRecordValidationStatus.UncomparableState, termKind, isNormalExecution, false, result.BoundaryStatesRecorded, false, issues.Concat(new[] { "UncomparableFinalBattleSnapshot:" + result.FinalBattleSnapshot.UncomparableReason }), false, false);
                ValidateBattleSnapshotIntegrity(result.FinalBattleSnapshot, "FinalBattleSnapshot", issues, maxIssues);
                if (!string.Equals(result.FinalStateHash, result.FinalBattleSnapshot.SummaryHash, StringComparison.Ordinal))
                    AddBounded(issues, maxIssues, $"FinalStateHashMismatchBattleSnapshot:hash={result.FinalStateHash},snap={result.FinalBattleSnapshot.SummaryHash}");
                CheckBattleExecutionOutcomeMatchesSnapshot(result.Outcome, result.FinalBattleSnapshot, "FinalBattleSnapshot", issues, maxIssues, isFinalBoundary: true);

                if (TryParseBattleSectionInt(result.FinalBattleSnapshot.Sections, "PlayerUnit", "HP=", out int snapHp))
                    standaloneSnapPlayerHp = snapHp;
                else
                    AddBounded(issues, maxIssues, "FinalBattleSnapshotMissingPlayerHp");

                if (!isErrorOutcome)
                {
                    if (standaloneSnapPlayerHp.HasValue && result.FinalHp != standaloneSnapPlayerHp.Value)
                        AddBounded(issues, maxIssues, $"FinalHpMismatchBattleSnapshot:result={result.FinalHp},snap={standaloneSnapPlayerHp.Value}");
                    if (TryParseBattlePlayerMaxHpFinal(result.FinalBattleSnapshot.Sections, out int snapMaxHp))
                    {
                        if (result.FinalMaxHp != snapMaxHp)
                            AddBounded(issues, maxIssues, $"FinalMaxHpMismatchBattleSnapshot:result={result.FinalMaxHp},snap={snapMaxHp}");
                    }
                    else
                    {
                        AddBounded(issues, maxIssues, "FinalBattleSnapshotMissingPlayerMaxHp");
                    }
                    if (TryParseBattleSectionInt(result.FinalBattleSnapshot.Sections, "Meta", "Floor=", out int snapFloor))
                    {
                        if (result.FloorReached != snapFloor)
                            AddBounded(issues, maxIssues, $"FloorReachedMismatchBattleSnapshot:result={result.FloorReached},snap={snapFloor}");
                        string expectedStandaloneNode = "F" + Inv(snapFloor) + "-N1";
                        if (!string.Equals(result.FinalNodeId, expectedStandaloneNode, StringComparison.Ordinal))
                            AddBounded(issues, maxIssues, $"FinalNodeIdMismatchBattleSnapshot:result={result.FinalNodeId ?? "<null>"},expected={expectedStandaloneNode}");
                    }
                    else
                    {
                        AddBounded(issues, maxIssues, "FinalBattleSnapshotMissingFloor");
                    }
                    int expectedStandaloneNodes = result.Outcome == OfficialSimOutcome.Victory ? 1 : 0;
                    if (result.NodesCompleted != expectedStandaloneNodes)
                        AddBounded(issues, maxIssues, $"StandaloneNodesCompletedMismatchOutcome:result={result.NodesCompleted},expected={expectedStandaloneNodes}");
                    if (result.VisitedNodeIds.Count != 0)
                        AddBounded(issues, maxIssues, $"StandaloneBattleMustHaveEmptyVisitedNodeIds:count={result.VisitedNodeIds.Count}");
                    if (result.ClearedFloors.Count != 0)
                        AddBounded(issues, maxIssues, $"StandaloneBattleMustHaveEmptyClearedFloors:count={result.ClearedFloors.Count}");
                    if (result.FinalRunSnapshot == null)
                    {
                        AddBounded(issues, maxIssues, "StandaloneBattleMissingRunSummarySnapshot");
                    }
                    else if (!result.FinalRunSnapshot.IsComparable)
                    {
                        return new OfficialSimValidationResult(OfficialRecordValidationStatus.UncomparableState, termKind, isNormalExecution, false, result.BoundaryStatesRecorded, false, issues.Concat(new[] { "UncomparableStandaloneRunSnapshot:" + result.FinalRunSnapshot.UncomparableReason }), false, false);
                    }
                    else
                    {
                        ValidateRunSnapshotIntegrity(result.FinalRunSnapshot, "StandaloneRunSnapshot", issues, maxIssues);
                        if (result.FinalRunSnapshot.TryGetParsedSaveDto(out var stDto, out var stErr))
                        {
                            parsedStandaloneDto = stDto;
                            ValidateStandaloneRunSummaryAgainstSave(result, stDto, issues, maxIssues);
                        }
                        else
                        {
                            AddBounded(issues, maxIssues, $"StandaloneRunSnapshotInvalidSaveJson:{stErr ?? "null"}");
                        }
                    }
                    if (result.Outcome == OfficialSimOutcome.Victory)
                        verifiedStandaloneBattleVictory = true;
                }
            }
            else
            {
                if (result.FinalRunSnapshot == null)
                    return new OfficialSimValidationResult(OfficialRecordValidationStatus.MissingRequiredRecord, termKind, isNormalExecution, false, result.BoundaryStatesRecorded, false, issues.Concat(new[] { "MissingFinalRunSnapshot" }), false, false);
                if (!result.FinalRunSnapshot.IsComparable)
                    return new OfficialSimValidationResult(OfficialRecordValidationStatus.UncomparableState, termKind, isNormalExecution, false, result.BoundaryStatesRecorded, false, issues.Concat(new[] { "UncomparableFinalRunSnapshot:" + result.FinalRunSnapshot.UncomparableReason }), false, false);
                ValidateRunSnapshotIntegrity(result.FinalRunSnapshot, "FinalRunSnapshot", issues, maxIssues);
                if (!string.Equals(result.FinalStateHash, result.FinalRunSnapshot.SummaryHash, StringComparison.Ordinal))
                    AddBounded(issues, maxIssues, $"FinalStateHashMismatchRunSnapshot:hash={result.FinalStateHash},snap={result.FinalRunSnapshot.SummaryHash}");
                CheckRunExecutionOutcomeMatchesSnapshot(result.Outcome, result.FinalRunSnapshot, "FinalRunSnapshot", issues, maxIssues);

                if (!result.FinalRunSnapshot.TryGetParsedSaveDto(out parsedRunDto, out var parseErr))
                {
                    AddBounded(issues, maxIssues, $"FinalRunSnapshotInvalidOfficialSaveJson:{parseErr ?? "null"}");
                }
                else
                {
                    ValidateRunSummaryAgainstOfficialSave(result, parsedRunDto, result.FinalRunSnapshot, isErrorOutcome, out verifiedFullRunVictory, issues, maxIssues);
                }
            }

            // 명령 목록 null·개수·키 일치 검사 (PM-F03-04)
            for (int i = 0; i < result.ExecutedCommands.Count; i++)
            {
                if (result.ExecutedCommands[i] == null)
                {
                    return new OfficialSimValidationResult(
                        OfficialRecordValidationStatus.MissingRequiredRecord,
                        termKind,
                        isNormalExecution,
                        isStructurallyValid: false,
                        isRecordingActive: result.BoundaryStatesRecorded,
                        isComparable: false,
                        issues: issues.Concat(new[] { $"ExecutedCommands[{i}]Null" }),
                        isFullRunVictory: false,
                        isStandaloneBattleVictory: false);
                }
            }
            if ((result.BoundaryStatesRecorded || result.CommandTrace.Count > 0 || result.ExecutedCommands.Count > 0)
                && result.ExecutedCommands.Count != result.CommandsExecuted)
            {
                AddBounded(issues, maxIssues, $"ExecutedCommandsCountMismatch:executed={result.ExecutedCommands.Count},CommandsExecuted={result.CommandsExecuted}");
            }
            if (result.CommandTrace.Count > 0)
            {
                if (result.CommandTrace.Count != result.ExecutedCommands.Count)
                {
                    AddBounded(issues, maxIssues, $"CommandTraceCountMismatch:trace={result.CommandTrace.Count},executed={result.ExecutedCommands.Count}");
                }
                else
                {
                    for (int i = 0; i < result.CommandTrace.Count; i++)
                    {
                        if (result.CommandTrace[i] == null || !string.Equals(result.CommandTrace[i], result.ExecutedCommands[i]?.Key, StringComparison.Ordinal))
                            AddBounded(issues, maxIssues, $"CommandTraceKeyMismatch[{i}]:trace={result.CommandTrace[i] ?? "<null>"},executed={result.ExecutedCommands[i]?.Key ?? "<null>"}");
                    }
                }
            }

            // 전투 레코드 전수 검증 + 권위 원본 교차 검증 + null 전투 레코드 즉시 비교 불가 차단 (PM-F03-04 / PM-F04-02 / PM-F04-03 / EXEC05-D06)
            if (result.IsStandaloneBattle && !isErrorOutcome && result.Battles.Count != 1)
                AddBounded(issues, maxIssues, $"StandaloneBattleRecordCountInvalid:{result.Battles.Count}");

            var seenBattleSessions = new HashSet<int>();
            int totalBattleCommands = 0;
            int totalAutoAttackInvocations = 0;

            RunMapLayout runMapLayout = null;
            if (!result.IsStandaloneBattle && parsedRunDto?.Map?.MidRestPositions != null && parsedRunDto.Map.MidRestPositions.Count == RunMapLayout.FloorCount)
            {
                try { runMapLayout = RunMapLayout.FromMidRestPositions(parsedRunDto.Map.MidRestPositions); }
                catch (ArgumentException) { AddBounded(issues, maxIssues, "FinalRunSnapshotInvalidMidRestPositions"); }
            }

            for (int b = 0; b < result.Battles.Count; b++)
            {
                var battle = result.Battles[b];
                if (battle == null)
                {
                    return new OfficialSimValidationResult(
                        OfficialRecordValidationStatus.MissingRequiredRecord,
                        termKind,
                        isNormalExecution,
                        isStructurallyValid: false,
                        isRecordingActive: result.BoundaryStatesRecorded,
                        isComparable: false,
                        issues: issues.Concat(new[] { $"Battle[{b}]Null" }),
                        isFullRunVictory: false,
                        isStandaloneBattleVictory: false);
                }
                if (string.IsNullOrWhiteSpace(battle.EncounterId)) AddBounded(issues, maxIssues, $"Battle[{b}]MissingEncounterId");
                if (battle.Floor < 1 || battle.Floor > 5) AddBounded(issues, maxIssues, $"Battle[{b}]InvalidFloor:{battle.Floor}");
                if (battle.Node < 1 || battle.Node > 9) AddBounded(issues, maxIssues, $"Battle[{b}]InvalidNode:{battle.Node}");
                if (result.IsStandaloneBattle && battle.Node != 1) AddBounded(issues, maxIssues, $"Battle[{b}]StandaloneNodeMustBe1:{battle.Node}");
                if (!Enum.IsDefined(typeof(NodeKind), battle.Kind)) AddBounded(issues, maxIssues, $"Battle[{b}]UnknownNodeKind:{(int)battle.Kind}");
                if (!Enum.IsDefined(typeof(BattleOutcome), battle.CoreOutcome)) AddBounded(issues, maxIssues, $"Battle[{b}]UnknownCoreOutcome:{(int)battle.CoreOutcome}");
                if (!Enum.IsDefined(typeof(OfficialSimOutcome), battle.SimOutcome)) AddBounded(issues, maxIssues, $"Battle[{b}]UnknownSimOutcome:{(int)battle.SimOutcome}");
                else
                {
                    string expectedBattleClass = OfficialCoreSimulator.ClassificationOf(battle.SimOutcome);
                    if (!string.Equals(battle.Classification, expectedBattleClass, StringComparison.Ordinal))
                        AddBounded(issues, maxIssues, $"Battle[{b}]ClassificationMismatch:expected={expectedBattleClass},actual={battle.Classification ?? "<null>"}");
                }
                if (!Enum.IsDefined(typeof(AutoAttackStop), battle.LastAutoAttackStop)) AddBounded(issues, maxIssues, $"Battle[{b}]UnknownLastAutoAttackStop:{(int)battle.LastAutoAttackStop}");
                if (battle.Turns < 0) AddBounded(issues, maxIssues, $"Battle[{b}]NegativeTurns:{battle.Turns}");
                if (battle.HpStart < 0) AddBounded(issues, maxIssues, $"Battle[{b}]NegativeHpStart:{battle.HpStart}");
                if (battle.TrapsInstalled < 0 || battle.TrapsFired < 0) AddBounded(issues, maxIssues, $"Battle[{b}]NegativeTrapCount");
                if (battle.AutoAttackSteps < 0) AddBounded(issues, maxIssues, $"Battle[{b}]NegativeAutoAttackSteps");
                if (battle.CommandsExecuted < 0) AddBounded(issues, maxIssues, $"Battle[{b}]NegativeCommandsExecuted");
                if (battle.BattleRngConsumed < 0) AddBounded(issues, maxIssues, $"Battle[{b}]NegativeBattleRngConsumed");

                if (battle.FinalBattleSnapshot == null)
                {
                    return new OfficialSimValidationResult(OfficialRecordValidationStatus.MissingRequiredRecord, termKind, isNormalExecution, false, result.BoundaryStatesRecorded, false, issues.Concat(new[] { $"Battle[{b}]MissingFinalBattleSnapshot" }), false, false);
                }
                if (!battle.FinalBattleSnapshot.IsComparable)
                {
                    return new OfficialSimValidationResult(OfficialRecordValidationStatus.UncomparableState, termKind, isNormalExecution, false, result.BoundaryStatesRecorded, false, issues.Concat(new[] { $"Battle[{b}]UncomparableFinalSnapshot:" + battle.FinalBattleSnapshot.UncomparableReason }), false, false);
                }
                ValidateBattleSnapshotIntegrity(battle.FinalBattleSnapshot, $"Battle[{b}].FinalBattleSnapshot", issues, maxIssues);
                if (!string.Equals(battle.FinalStateHash, battle.FinalBattleSnapshot.SummaryHash, StringComparison.Ordinal))
                    AddBounded(issues, maxIssues, $"Battle[{b}]FinalStateHashMismatchSnapshot:hash={battle.FinalStateHash},snap={battle.FinalBattleSnapshot.SummaryHash}");

                if (battle.InitialBattleSnapshot == null)
                {
                    AddBounded(issues, maxIssues, $"Battle[{b}]MissingInitialBattleSnapshot");
                }
                else if (!battle.InitialBattleSnapshot.IsComparable)
                {
                    return new OfficialSimValidationResult(OfficialRecordValidationStatus.UncomparableState, termKind, isNormalExecution, false, result.BoundaryStatesRecorded, false, issues.Concat(new[] { $"Battle[{b}]UncomparableInitialSnapshot:" + battle.InitialBattleSnapshot.UncomparableReason }), false, false);
                }
                else
                {
                    ValidateBattleSnapshotIntegrity(battle.InitialBattleSnapshot, $"Battle[{b}].InitialBattleSnapshot", issues, maxIssues);
                }

                var evVal = ValidateEventLog(
                    battle.EventLog,
                    expectedSink: null,
                    requireBatchMetadata: true,
                    requireNonEmpty: true,
                    expectedFinalRngConsumed: battle.BattleRngConsumed);
                if (!evVal.IsComparable)
                {
                    return new OfficialSimValidationResult(
                        evVal.Status,
                        termKind,
                        isNormalExecution,
                        isStructurallyValid: false,
                        isRecordingActive: result.BoundaryStatesRecorded,
                        isComparable: false,
                        issues: issues.Concat(evVal.Issues.Select(x => $"Battle[{b}].EventLog:{x}")),
                        isFullRunVictory: false,
                        isStandaloneBattleVictory: false);
                }
                foreach (var issue in evVal.Issues)
                    AddBounded(issues, maxIssues, $"Battle[{b}].EventLog:{issue}");
                if (battle.EventLog != null && battle.EventCount != battle.EventLog.Events.Count)
                    AddBounded(issues, maxIssues, $"Battle[{b}].EventCountMismatch:EventCount={battle.EventCount},Log={battle.EventLog.Events.Count}");

                // PM-F04-02 & PM-F04-03 & EXEC05-D06: 전투 레코드 요약 전체를 FinalBattleSnapshot / InitialBattleSnapshot / EventLog / AutoAttackTrace와 독립 대조
                ValidateBattleSummaryAgainstAuthorities(
                    battle,
                    b,
                    result.IsStandaloneBattle,
                    runMapLayout,
                    seenBattleSessions,
                    issues,
                    maxIssues);

                totalBattleCommands += Math.Max(0, battle.CommandsExecuted);
                totalAutoAttackInvocations += battle.AutoAttackTrace.Count;

                if (result.IsStandaloneBattle && b == 0)
                {
                    var cmpSolo = CompareBattle(result.FinalBattleSnapshot, battle.FinalBattleSnapshot);
                    if (!cmpSolo.IsEquivalent)
                        AddBounded(issues, maxIssues, $"StandaloneFinalBattleSnapshotMismatchBattle0:{string.Join(" | ", cmpSolo.Differences.Take(2))}");
                    if (result.Outcome != battle.SimOutcome)
                        AddBounded(issues, maxIssues, $"StandaloneOutcomeMismatchBattle0:result={result.Outcome},battle0={battle.SimOutcome}");
                    if (!string.Equals(result.EndReason, battle.EndReason, StringComparison.Ordinal))
                        AddBounded(issues, maxIssues, $"StandaloneEndReasonMismatchBattle0:result={result.EndReason},battle0={battle.EndReason}");
                    if (result.CommandsExecuted != battle.CommandsExecuted)
                        AddBounded(issues, maxIssues, $"StandaloneCommandsExecutedMismatchBattle0:result={result.CommandsExecuted},battle0={battle.CommandsExecuted}");
                }
            }

            // PM-F04-03: 최상위 종료 사유 의미적 정합성 검증
            ValidateResultEndReasonSemantics(result, parsedRunDto, standaloneSnapPlayerHp, issues, maxIssues);

            // EXEC05-D06: ExecutedCommands와 전투 명령·자동공격 호출 총수 교차 검증
            if (result.ExecutedCommands.Count > 0 && !isErrorOutcome)
            {
                bool lastBattleForfeited = result.IsStandaloneBattle
                    ? result.Outcome == OfficialSimOutcome.Forfeited
                    : (result.Battles.Count > 0 && result.Battles[result.Battles.Count - 1] != null && result.Battles[result.Battles.Count - 1].SimOutcome == OfficialSimOutcome.Forfeited);

                int executedBattleCmds = 0;
                int executedAutoCmds = 0;
                for (int i = 0; i < result.ExecutedCommands.Count; i++)
                {
                    var cmd = result.ExecutedCommands[i];
                    if (cmd == null) continue;
                    if (IsBattleOnlyCommand(cmd.Kind))
                    {
                        executedBattleCmds++;
                        if (cmd.Kind == OfficialSimCommandKind.AutoAttackStep || cmd.Kind == OfficialSimCommandKind.AutoAttackAll)
                            executedAutoCmds++;
                    }
                    else if (cmd.Kind == OfficialSimCommandKind.Forfeit && lastBattleForfeited && i == result.ExecutedCommands.Count - 1)
                    {
                        executedBattleCmds++;
                    }
                }
                if (totalBattleCommands != executedBattleCmds)
                    AddBounded(issues, maxIssues, $"BattleCommandsExecutedSumMismatchExecutedCommands:battles={totalBattleCommands},executed={executedBattleCmds}");
                if (totalAutoAttackInvocations != executedAutoCmds)
                    AddBounded(issues, maxIssues, $"BattleAutoAttackTraceCountMismatchExecutedCommands:trace={totalAutoAttackInvocations},executed={executedAutoCmds}");
            }

            // EXEC-06 PM-F05-01/02: 적용 설정·명령 실행 기록·종료 근거를 요약·Core JU·공식 저장과 대조한다. 관측 설정과 무관하게 수행한다.
            OfficialExecutionProvenanceValidator.Validate(result, result.IsStandaloneBattle ? parsedStandaloneDto : parsedRunDto, issues, maxIssues);
            var usageKind = UsageKindOf(result);

            if (!result.BoundaryStatesRecorded)
            {
                if (result.BoundaryStates.Count > 0)
                {
                    AddBounded(issues, maxIssues, $"BoundaryStatesPresentWhileRecordingDisabled:count={result.BoundaryStates.Count}");
                    return new OfficialSimValidationResult(OfficialRecordValidationStatus.InvalidStructure, termKind, isNormalExecution, false, false, false, issues, false, false);
                }
                if (requireBoundaryStates)
                {
                    AddBounded(issues, maxIssues, "BoundaryRecordingDisabled");
                    return new OfficialSimValidationResult(OfficialRecordValidationStatus.RecordingDisabled, termKind, isNormalExecution, false, false, false, issues, false, false);
                }
                return FinalizeValidationOutcome(termKind, isNormalExecution, isErrorOutcome, isIllegalOutcome, isRecordingActive: false, boundaryStatus: OfficialRecordValidationStatus.Valid, verifiedFullRunVictory: verifiedFullRunVictory, verifiedStandaloneBattleVictory: verifiedStandaloneBattleVictory, usageKind: usageKind, issues: issues);
            }

            var bVal = ValidateBoundaryTrace(
                result.BoundaryStates,
                expectedCommands: result.CommandsExecuted,
                expectedBattles: result.Battles.Count,
                expectedExecutedCommands: result.ExecutedCommands,
                expectedBattleRecords: result.Battles,
                expectedFinalRunSnapshot: result.IsStandaloneBattle ? null : result.FinalRunSnapshot,
                expectedFinalBattleSnapshot: result.IsStandaloneBattle ? result.FinalBattleSnapshot : null,
                isStandaloneBattle: result.IsStandaloneBattle,
                expectedFinalOutcome: result.Outcome);

            foreach (var issue in bVal.Issues)
                AddBounded(issues, maxIssues, "Boundary:" + issue);

            if (!bVal.IsComparable)
            {
                return new OfficialSimValidationResult(bVal.Status, termKind, isNormalExecution, false, true, false, issues, false, false);
            }

            return FinalizeValidationOutcome(termKind, isNormalExecution, isErrorOutcome, isIllegalOutcome, isRecordingActive: true, boundaryStatus: bVal.Status, verifiedFullRunVictory: verifiedFullRunVictory, verifiedStandaloneBattleVictory: verifiedStandaloneBattleVictory, usageKind: usageKind, issues: issues);
        }

        private static OfficialSimValidationResult FinalizeValidationOutcome(
            OfficialSimTerminationKind termKind,
            bool isNormalExecution,
            bool isErrorOutcome,
            bool isIllegalOutcome,
            bool isRecordingActive,
            OfficialRecordValidationStatus boundaryStatus,
            bool verifiedFullRunVictory,
            bool verifiedStandaloneBattleVictory,
            OfficialSimUsageKind usageKind,
            List<string> issues)
        {
            bool structurallyValid = boundaryStatus == OfficialRecordValidationStatus.Valid && issues.Count == 0;
            // PM-F03-03: 오류·불법 명령 종료는 진단 모드에서도 절대 Status=Valid로 변환하지 않는다!
            if (isErrorOutcome)
            {
                var errStatus = structurallyValid ? OfficialRecordValidationStatus.ExecutionError
                    : (boundaryStatus != OfficialRecordValidationStatus.Valid ? boundaryStatus : OfficialRecordValidationStatus.InvalidStructure);
                return new OfficialSimValidationResult(
                    errStatus,
                    termKind,
                    isNormalExecution: false,
                    isStructurallyValid: structurallyValid,
                    isRecordingActive: isRecordingActive,
                    isComparable: structurallyValid,
                    issues: issues,
                    isFullRunVictory: false,
                    isStandaloneBattleVictory: false,
                    usageKind: usageKind);
            }
            if (isIllegalOutcome)
            {
                var illStatus = structurallyValid ? OfficialRecordValidationStatus.IllegalCommandTermination
                    : (boundaryStatus != OfficialRecordValidationStatus.Valid ? boundaryStatus : OfficialRecordValidationStatus.InvalidStructure);
                return new OfficialSimValidationResult(
                    illStatus,
                    termKind,
                    isNormalExecution: false,
                    isStructurallyValid: structurallyValid,
                    isRecordingActive: isRecordingActive,
                    isComparable: structurallyValid,
                    issues: issues,
                    isFullRunVictory: false,
                    isStandaloneBattleVictory: false,
                    usageKind: usageKind);
            }
            if (!structurallyValid)
            {
                var failStatus = boundaryStatus != OfficialRecordValidationStatus.Valid
                    ? boundaryStatus
                    : OfficialRecordValidationStatus.InvalidStructure;
                return new OfficialSimValidationResult(
                    failStatus,
                    termKind,
                    isNormalExecution: isNormalExecution,
                    isStructurallyValid: false,
                    isRecordingActive: isRecordingActive,
                    isComparable: true,
                    issues: issues,
                    isFullRunVictory: false,
                    isStandaloneBattleVictory: false);
            }
            // PM-F04-01: 전체 런 승리와 단독 전투 승리는 오직 정상 유효 실행 + 권위 상태 검증 통과 시에만 true다.
            return new OfficialSimValidationResult(
                OfficialRecordValidationStatus.Valid,
                termKind,
                isNormalExecution: true,
                isStructurallyValid: true,
                isRecordingActive: isRecordingActive,
                isComparable: true,
                issues: issues,
                isFullRunVictory: verifiedFullRunVictory,
                isStandaloneBattleVictory: verifiedStandaloneBattleVictory,
                usageKind: usageKind);
        }

        /// <summary>검증을 통과한 결과를 후속 소비자가 어떤 용도로 쓸 수 있는지 분류한다 (EXEC-06 §22). 통과하지 못하면 항상 Rejected다.</summary>
        private static OfficialSimUsageKind UsageKindOf(OfficialSimResult result)
        {
            switch (result.Outcome)
            {
                case OfficialSimOutcome.SimulationError: return OfficialSimUsageKind.ErrorDiagnostic;
                case OfficialSimOutcome.IllegalCommand: return OfficialSimUsageKind.IllegalCommandDiagnostic;
                case OfficialSimOutcome.Unfinished: return OfficialSimUsageKind.TechnicalIncompletion;
                case OfficialSimOutcome.Victory:
                case OfficialSimOutcome.Defeat:
                case OfficialSimOutcome.Forfeited:
                case OfficialSimOutcome.ScopeCompleted:
                    if (result.IsStandaloneBattle) return OfficialSimUsageKind.StandaloneBattle;
                    return result.Scope == OfficialSimScope.FullRun ? OfficialSimUsageKind.FullRun : OfficialSimUsageKind.ScopedRun;
                default: return OfficialSimUsageKind.Rejected;
            }
        }

        /// <summary>
        /// 결과의 적용 설정을 호출자가 가진 원본 런 요청·정책·공식 카탈로그와 대조한다 (EXEC-06 PM-F05-01).
        /// 도달하지 않은 한도·정책 버전처럼 결과 안에 다른 권위 원본이 없는 값은 이 대조로만 확인할 수 있다.
        /// </summary>
        public static OfficialRecordValidationResult ValidateSimResultAgainstRequest(
            OfficialSimResult result,
            OfficialSimRequest request,
            IOfficialSimulationPolicy policy,
            OfficialProductCatalog catalog)
            => ValidateSimResultAgainstRequest(result, request, policy, catalog, null);

        /// <summary>
        /// 결과의 적용 설정을 호출자가 가진 원본 런 요청·정책·공식 카탈로그·자동 공격 안전 상한과 대조한다 (EXEC-04 PM-F03-R).
        /// </summary>
        public static OfficialRecordValidationResult ValidateSimResultAgainstRequest(
            OfficialSimResult result,
            OfficialSimRequest request,
            IOfficialSimulationPolicy policy,
            OfficialProductCatalog catalog,
            int? expectedAutoAttackStepLimit)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            int limit = expectedAutoAttackStepLimit ?? OfficialBattleSessionAdapter.AutoAttackStepSafetyLimit;
            return ValidateOrigin(result, OfficialAppliedExecutionSettings.ForRun(request, policy, catalog.ContentFingerprint, limit), catalog);
        }

        /// <summary>결과의 적용 설정을 원본 단독 전투 요청·정책·공식 카탈로그와 대조한다 (EXEC-06 PM-F05-01).</summary>
        public static OfficialRecordValidationResult ValidateSimResultAgainstRequest(
            OfficialSimResult result,
            OfficialBattleSimRequest request,
            IOfficialSimulationPolicy policy,
            OfficialProductCatalog catalog)
            => ValidateSimResultAgainstRequest(result, request, policy, catalog, null);

        /// <summary>결과의 적용 설정을 원본 단독 전투 요청·정책·공식 카탈로그·자동 공격 안전 상한과 대조한다 (EXEC-04 PM-F03-R).</summary>
        public static OfficialRecordValidationResult ValidateSimResultAgainstRequest(
            OfficialSimResult result,
            OfficialBattleSimRequest request,
            IOfficialSimulationPolicy policy,
            OfficialProductCatalog catalog,
            int? expectedAutoAttackStepLimit)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            int limit = expectedAutoAttackStepLimit ?? OfficialBattleSessionAdapter.AutoAttackStepSafetyLimit;
            return ValidateOrigin(result, OfficialAppliedExecutionSettings.ForBattle(request, policy, catalog.ContentFingerprint, limit), catalog);
        }

        private static OfficialRecordValidationResult ValidateOrigin(OfficialSimResult result, OfficialAppliedExecutionSettings expected, OfficialProductCatalog catalog)
        {
            if (result == null)
                return new OfficialRecordValidationResult(OfficialRecordValidationStatus.MissingRequiredRecord, false, new[] { "SimResultNull" });
            var issues = new List<string>();
            OfficialExecutionProvenanceValidator.ValidateOrigin(result, expected, catalog, issues);
            return new OfficialRecordValidationResult(
                issues.Count == 0 ? OfficialRecordValidationStatus.Valid : OfficialRecordValidationStatus.InvalidStructure,
                isComparable: result.AppliedSettings != null,
                issues: issues);
        }

        // ---------- EXEC-05 PM-F04-01/02/03 권위 원본 대조 및 종료 사유 의미 정합성 검증기 ----------

        private static bool IsBattleOnlyCommand(OfficialSimCommandKind kind) =>
            kind == OfficialSimCommandKind.PlayCard
            || kind == OfficialSimCommandKind.Attack
            || kind == OfficialSimCommandKind.AutoAttackStep
            || kind == OfficialSimCommandKind.AutoAttackAll
            || kind == OfficialSimCommandKind.EndTurn
            || kind == OfficialSimCommandKind.ResolveDiscard;

        private static void ValidateRunSnapshotIntegrity(
            OfficialRunStateSnapshot snap,
            string label,
            List<string> issues,
            int maxIssues)
        {
            if (snap.UncomparableReason != null)
                AddBounded(issues, maxIssues, $"{label}:ComparableSnapshotCarriesUncomparableReason:{snap.UncomparableReason}");
            string expectedCanonical = string.Join("\n", snap.Sections.Select(kv => kv.Key + "=" + kv.Value));
            if (!string.Equals(snap.CanonicalText, expectedCanonical, StringComparison.Ordinal))
                AddBounded(issues, maxIssues, $"{label}:CanonicalTextMismatchSections");
            string expectedHash = ComputeSha256(snap.CanonicalText);
            if (!string.Equals(snap.SummaryHash, expectedHash, StringComparison.Ordinal))
                AddBounded(issues, maxIssues, $"{label}:SummaryHashMismatchCanonicalText");
            string sectionJson = FindSectionValue(snap.Sections, "OfficialRunSaveV4Json");
            if (!string.Equals(snap.OfficialSaveJson, sectionJson, StringComparison.Ordinal))
                AddBounded(issues, maxIssues, $"{label}:OfficialSaveJsonMismatchSection");
        }

        private static void ValidateBattleSnapshotIntegrity(
            OfficialBattleStateSnapshot snap,
            string label,
            List<string> issues,
            int maxIssues)
        {
            if (snap.UncomparableReason != null)
                AddBounded(issues, maxIssues, $"{label}:ComparableSnapshotCarriesUncomparableReason:{snap.UncomparableReason}");
            string expectedCanonical = string.Join("\n", snap.Sections.Select(kv => kv.Key + "=" + kv.Value));
            if (!string.Equals(snap.CanonicalText, expectedCanonical, StringComparison.Ordinal))
                AddBounded(issues, maxIssues, $"{label}:CanonicalTextMismatchSections");
            string expectedHash = ComputeSha256(snap.CanonicalText);
            if (!string.Equals(snap.SummaryHash, expectedHash, StringComparison.Ordinal))
                AddBounded(issues, maxIssues, $"{label}:SummaryHashMismatchCanonicalText");
        }

        private static void ValidateStandaloneRunSummaryAgainstSave(
            OfficialSimResult result,
            OfficialRunSaveDTO dto,
            List<string> issues,
            int maxIssues)
        {
            if (!string.Equals(result.ClassId, dto.StartClass, StringComparison.Ordinal))
                AddBounded(issues, maxIssues, $"ClassIdMismatchStandaloneRunSnapshot:result={result.ClassId},save={dto.StartClass}");
            if (result.Seed != dto.RngSeed)
                AddBounded(issues, maxIssues, $"SeedMismatchStandaloneRunSnapshot:result={result.Seed},save={dto.RngSeed}");
            if (!string.Equals(result.ContentFingerprint, dto.ContentFingerprint, StringComparison.Ordinal))
                AddBounded(issues, maxIssues, $"ContentFingerprintMismatchStandaloneRunSnapshot:result={result.ContentFingerprint},save={dto.ContentFingerprint}");
            if (result.FinalGold != dto.Gold)
                AddBounded(issues, maxIssues, $"FinalGoldMismatchStandaloneRunSnapshot:result={result.FinalGold},save={dto.Gold}");
            var saveDeck = dto.Deck != null ? dto.Deck.Select(c => c?.CardId).ToList() : new List<string>();
            if (!StringSequenceMatches(result.FinalDeckCardIds, saveDeck))
                AddBounded(issues, maxIssues, $"FinalDeckCardIdsMismatchStandaloneRunSnapshot:resultCount={result.FinalDeckCardIds.Count},saveCount={saveDeck.Count}");
            var saveRelics = dto.Relics ?? new List<string>();
            if (!StringSequenceMatches(result.FinalRelicIds, saveRelics))
                AddBounded(issues, maxIssues, $"FinalRelicIdsMismatchStandaloneRunSnapshot:resultCount={result.FinalRelicIds.Count},saveCount={saveRelics.Count}");
        }

        private static void ValidateRunSummaryAgainstOfficialSave(
            OfficialSimResult result,
            OfficialRunSaveDTO dto,
            OfficialRunStateSnapshot snap,
            bool isErrorOutcome,
            out bool verifiedFullRunVictory,
            List<string> issues,
            int maxIssues)
        {
            verifiedFullRunVictory = false;

            // 실행 식별 및 요약 13개 필드 권위 OfficialRunSaveDTO 대조 (PM-F04-02)
            if (!string.Equals(result.ClassId, dto.StartClass, StringComparison.Ordinal))
                AddBounded(issues, maxIssues, $"ClassIdMismatchRunSnapshot:result={result.ClassId},save={dto.StartClass}");
            if (result.Seed != dto.RngSeed)
                AddBounded(issues, maxIssues, $"SeedMismatchRunSnapshot:result={result.Seed},save={dto.RngSeed}");
            if (!string.Equals(result.ContentFingerprint, dto.ContentFingerprint, StringComparison.Ordinal))
                AddBounded(issues, maxIssues, $"ContentFingerprintMismatchRunSnapshot:result={result.ContentFingerprint},save={dto.ContentFingerprint}");
            if (result.FinalHp != dto.CurrentHp)
                AddBounded(issues, maxIssues, $"FinalHpMismatchRunSnapshot:result={result.FinalHp},save={dto.CurrentHp}");
            if (result.FinalMaxHp != dto.MaxHp)
                AddBounded(issues, maxIssues, $"FinalMaxHpMismatchRunSnapshot:result={result.FinalMaxHp},save={dto.MaxHp}");
            if (result.FinalGold != dto.Gold)
                AddBounded(issues, maxIssues, $"FinalGoldMismatchRunSnapshot:result={result.FinalGold},save={dto.Gold}");
            if (result.FloorReached != dto.Floor)
                AddBounded(issues, maxIssues, $"FloorReachedMismatchRunSnapshot:result={result.FloorReached},save={dto.Floor}");

            string saveNodeId = dto.Map != null ? dto.Map.CurrentNodeId : null;
            string expectedComputedNodeId = (dto.Floor >= 1 && dto.Floor <= RunMapLayout.FloorCount && dto.StageIndex >= 0 && dto.StageIndex < RunMap.NodesPerFloor)
                ? RunState.NodeId(dto.Floor, dto.StageIndex + 1)
                : null;
            if (!string.Equals(result.FinalNodeId, saveNodeId, StringComparison.Ordinal)
                || (expectedComputedNodeId != null && !string.Equals(result.FinalNodeId, expectedComputedNodeId, StringComparison.Ordinal)))
            {
                AddBounded(issues, maxIssues, $"FinalNodeIdMismatchRunSnapshot:result={result.FinalNodeId ?? "<null>"},save={saveNodeId ?? "<null>"},computed={expectedComputedNodeId ?? "<null>"}");
            }

            var saveVisited = dto.Map?.VisitedNodeIds ?? new List<string>();
            if (result.NodesCompleted != saveVisited.Count)
                AddBounded(issues, maxIssues, $"NodesCompletedMismatchRunSnapshot:result={result.NodesCompleted},save={saveVisited.Count}");
            if (!StringSequenceMatches(result.VisitedNodeIds, saveVisited))
                AddBounded(issues, maxIssues, $"VisitedNodeIdsMismatchRunSnapshot:resultCount={result.VisitedNodeIds.Count},saveCount={saveVisited.Count}");
            if (HasDuplicateStrings(result.VisitedNodeIds))
                AddBounded(issues, maxIssues, "VisitedNodeIdsContainsDuplicate");

            var expectedClearedFloors = new List<int>();
            for (int f = 1; f <= RunMapLayout.FloorCount; f++)
            {
                if (saveVisited.Contains("F" + Inv(f) + "-N9"))
                    expectedClearedFloors.Add(f);
            }
            if (!IntSequenceMatches(result.ClearedFloors, expectedClearedFloors))
                AddBounded(issues, maxIssues, $"ClearedFloorsMismatchRunSnapshot:result=[{string.Join(",", result.ClearedFloors)}],save=[{string.Join(",", expectedClearedFloors)}]");

            var saveDeck = dto.Deck != null ? dto.Deck.Select(c => c?.CardId).ToList() : new List<string>();
            if (!StringSequenceMatches(result.FinalDeckCardIds, saveDeck))
                AddBounded(issues, maxIssues, $"FinalDeckCardIdsMismatchRunSnapshot:resultCount={result.FinalDeckCardIds.Count},saveCount={saveDeck.Count}");

            var saveRelics = dto.Relics ?? new List<string>();
            if (!StringSequenceMatches(result.FinalRelicIds, saveRelics))
                AddBounded(issues, maxIssues, $"FinalRelicIdsMismatchRunSnapshot:resultCount={result.FinalRelicIds.Count},saveCount={saveRelics.Count}");

            string snapSavePhase = FindSectionValue(snap.Sections, "SavePhase");
            if (!string.Equals(snapSavePhase, dto.Phase.ToString(), StringComparison.Ordinal))
                AddBounded(issues, maxIssues, $"FinalRunSnapshotSavePhaseMismatch:section={snapSavePhase},save={dto.Phase}");

            string snapEndReason = FindSectionValue(snap.Sections, "SimEndReason");
            if (!string.Equals(snapEndReason, result.EndReason ?? string.Empty, StringComparison.Ordinal))
                AddBounded(issues, maxIssues, $"FinalRunSnapshotEndReasonMismatch:result={result.EndReason ?? "<null>"},snap={snapEndReason}");

            if (isErrorOutcome) return;

            // PM-F04-01: 전체 런 승리 및 범위 완료의 공식 권위 상태 검증
            if (result.Outcome == OfficialSimOutcome.Victory)
            {
                bool scopeAllowsFinalFloor = result.Scope == OfficialSimScope.FullRun
                    || (result.Scope == OfficialSimScope.UpToFloor && result.MaxFloor == RunMapLayout.FloorCount);
                if (!scopeAllowsFinalFloor || result.MaxFloor != RunMapLayout.FloorCount)
                    AddBounded(issues, maxIssues, $"FullRunVictoryInvalidForScope:scope={result.Scope},maxFloor={result.MaxFloor}");

                string finalBossNodeId = RunState.NodeId(RunMapLayout.FloorCount, RunMap.NodesPerFloor); // "F5-N9"
                string finalBossProgressionKey = (dto.RunId ?? string.Empty) + ":" + finalBossNodeId;
                bool hasFinalBossVisited = saveVisited.Contains(finalBossNodeId);
                bool hasFinalBossProgression = dto.CompletedNodeProgressionKeys != null && dto.CompletedNodeProgressionKeys.Contains(finalBossProgressionKey);
                bool hasValidSettlement = dto.Phase == OfficialRunSavePhase.SettlementPending
                    && dto.Settlement != null
                    && dto.Settlement.Outcome == RunOutcome.Victory
                    && string.Equals(dto.Settlement.EndNodeId, finalBossNodeId, StringComparison.Ordinal);

                if (dto.Outcome != RunOutcome.Victory)
                    AddBounded(issues, maxIssues, $"FullRunVictoryAuthorityViolation:SaveOutcome={dto.Outcome}");
                if (dto.Floor != RunMapLayout.FloorCount || dto.StageIndex != RunMap.NodesPerFloor - 1 || !string.Equals(saveNodeId, finalBossNodeId, StringComparison.Ordinal))
                    AddBounded(issues, maxIssues, $"FullRunVictoryAuthorityViolation:Position=F{dto.Floor}-N{dto.StageIndex + 1}({saveNodeId ?? "null"})");
                if (!hasFinalBossVisited || !hasFinalBossProgression)
                    AddBounded(issues, maxIssues, $"FullRunVictoryAuthorityViolation:FinalBossCompletionMissing(visited={hasFinalBossVisited},prog={hasFinalBossProgression})");
                if (!hasValidSettlement)
                    AddBounded(issues, maxIssues, $"FullRunVictoryAuthorityViolation:SettlementInvalid(phase={dto.Phase},settlementOutcome={dto.Settlement?.Outcome.ToString() ?? "null"},endNode={dto.Settlement?.EndNodeId ?? "null"})");

                if (scopeAllowsFinalFloor
                    && result.MaxFloor == RunMapLayout.FloorCount
                    && dto.Outcome == RunOutcome.Victory
                    && dto.Floor == RunMapLayout.FloorCount
                    && dto.StageIndex == RunMap.NodesPerFloor - 1
                    && string.Equals(saveNodeId, finalBossNodeId, StringComparison.Ordinal)
                    && hasFinalBossVisited
                    && hasFinalBossProgression
                    && hasValidSettlement)
                {
                    verifiedFullRunVictory = true;
                }
            }
            else if (result.Outcome == OfficialSimOutcome.ScopeCompleted)
            {
                if (result.Scope == OfficialSimScope.FullRun)
                    AddBounded(issues, maxIssues, "ScopeCompletedInvalidForFullRunScope");
                else if (result.Scope == OfficialSimScope.SingleBattle)
                {
                    if (result.Battles.Count < 1 || saveVisited.Count < 1)
                        AddBounded(issues, maxIssues, $"SingleBattleScopeCompletionNotReached:battles={result.Battles.Count},visited={saveVisited.Count}");
                }
                else if (result.Scope == OfficialSimScope.UpToFloor)
                {
                    if (result.MaxFloor >= RunMapLayout.FloorCount || dto.Floor <= result.MaxFloor)
                        AddBounded(issues, maxIssues, $"UpToFloorScopeCompletionNotReached:floor={dto.Floor},maxFloor={result.MaxFloor}");
                }
            }
        }

        private static void ValidateBattleSummaryAgainstAuthorities(
            OfficialSimBattleRecord battle,
            int battleIndex,
            bool isStandaloneBattle,
            RunMapLayout runMapLayout,
            HashSet<int> seenBattleSessions,
            List<string> issues,
            int maxIssues)
        {
            string prefix = $"Battle[{battleIndex}]";
            var finalSnap = battle.FinalBattleSnapshot;

            // 1. FinalBattleSnapshot 권위 대조 (Floor, Kind, CoreOutcome, SimOutcome, Turns, HpEnd, BattleRngConsumed)
            if (TryParseBattleSectionInt(finalSnap.Sections, "Meta", "Floor=", out int snapFloor))
            {
                if (battle.Floor != snapFloor)
                    AddBounded(issues, maxIssues, $"{prefix}FloorMismatchSnapshot:record={battle.Floor},snap={snapFloor}");
            }
            else AddBounded(issues, maxIssues, $"{prefix}FinalSnapshotMissingFloor");

            // 특수 이벤트 전투는 공식 맵 노드 종류가 Event이고 Core BattleContext.BattleNodeKind는 Battle이다.
            NodeKind? authoritativeMapKind = (!isStandaloneBattle && runMapLayout != null && battle.Floor >= 1 && battle.Floor <= RunMapLayout.FloorCount && battle.Node >= 1 && battle.Node <= RunMap.NodesPerFloor)
                ? runMapLayout.KindAt(battle.Floor, battle.Node)
                : (NodeKind?)null;
            if (authoritativeMapKind.HasValue && battle.Kind != authoritativeMapKind.Value)
                AddBounded(issues, maxIssues, $"{prefix}KindMismatchOfficialMap:record={battle.Kind},map={authoritativeMapKind.Value}");

            NodeKind expectedCoreBattleKind = authoritativeMapKind.HasValue
                ? (authoritativeMapKind.Value == NodeKind.Event ? NodeKind.Battle : authoritativeMapKind.Value)
                : (battle.Kind == NodeKind.Event && !isStandaloneBattle ? NodeKind.Battle : battle.Kind);

            string snapKindText = ExtractBattleSectionToken(finalSnap.Sections, "Meta", "Kind=");
            if (Enum.TryParse<NodeKind>(snapKindText, out var snapKind) && Enum.IsDefined(typeof(NodeKind), snapKind))
            {
                if (snapKind != expectedCoreBattleKind)
                    AddBounded(issues, maxIssues, $"{prefix}KindMismatchSnapshot:expectedCore={expectedCoreBattleKind},record={battle.Kind},snap={snapKind}");
            }
            else AddBounded(issues, maxIssues, $"{prefix}FinalSnapshotInvalidKind:{snapKindText}");

            string snapOutcomeText = ExtractBattleSectionToken(finalSnap.Sections, "Meta", "Outcome=");
            if (Enum.TryParse<BattleOutcome>(snapOutcomeText, out var snapCoreOutcome) && Enum.IsDefined(typeof(BattleOutcome), snapCoreOutcome))
            {
                if (battle.CoreOutcome != snapCoreOutcome)
                    AddBounded(issues, maxIssues, $"{prefix}CoreOutcomeMismatchSnapshot:record={battle.CoreOutcome},snap={snapCoreOutcome}");
            }
            else AddBounded(issues, maxIssues, $"{prefix}FinalSnapshotInvalidOutcome:{snapOutcomeText}");

            if (TryParseBattleSectionInt(finalSnap.Sections, "Meta", "Turn=", out int snapTurn))
            {
                if (battle.Turns != snapTurn)
                    AddBounded(issues, maxIssues, $"{prefix}TurnsMismatchSnapshot:record={battle.Turns},snap={snapTurn}");
            }
            else AddBounded(issues, maxIssues, $"{prefix}FinalSnapshotMissingTurn");

            if (TryParseBattleSectionLong(finalSnap.Sections, "Rng", "Consumed=", out long snapRng))
            {
                if (battle.BattleRngConsumed != snapRng)
                    AddBounded(issues, maxIssues, $"{prefix}BattleRngConsumedMismatchSnapshot:record={battle.BattleRngConsumed},snap={snapRng}");
            }
            else AddBounded(issues, maxIssues, $"{prefix}FinalSnapshotMissingRngConsumed");

            int? snapPlayerHp = null;
            if (TryParseBattleSectionInt(finalSnap.Sections, "PlayerUnit", "HP=", out int parsedHpEnd))
            {
                snapPlayerHp = parsedHpEnd;
                bool settledToRun = !isStandaloneBattle && (battle.SimOutcome == OfficialSimOutcome.Victory || battle.SimOutcome == OfficialSimOutcome.Defeat);
                int expectedHpEnd = settledToRun ? Math.Max(0, parsedHpEnd) : parsedHpEnd;
                if (battle.HpEnd != expectedHpEnd)
                    AddBounded(issues, maxIssues, $"{prefix}HpEndMismatchSnapshot:record={battle.HpEnd},snap={expectedHpEnd}");
            }
            else AddBounded(issues, maxIssues, $"{prefix}FinalSnapshotMissingPlayerHp");

            if (Enum.IsDefined(typeof(OfficialSimOutcome), battle.SimOutcome))
            {
                CheckBattleExecutionOutcomeMatchesSnapshot(battle.SimOutcome, finalSnap, prefix, issues, maxIssues, isFinalBoundary: true);
            }

            // 2. InitialBattleSnapshot 권위 대조 (Floor, Kind, Turn==1, HpStart)
            if (battle.InitialBattleSnapshot != null)
            {
                var initSnap = battle.InitialBattleSnapshot;
                if (TryParseBattleSectionInt(initSnap.Sections, "Meta", "Floor=", out int initFloor) && initFloor != battle.Floor)
                    AddBounded(issues, maxIssues, $"{prefix}InitialSnapshotFloorMismatch:record={battle.Floor},init={initFloor}");
                string initKindText = ExtractBattleSectionToken(initSnap.Sections, "Meta", "Kind=");
                if (Enum.TryParse<NodeKind>(initKindText, out var initKind) && initKind != expectedCoreBattleKind)
                    AddBounded(issues, maxIssues, $"{prefix}InitialSnapshotKindMismatch:expectedCore={expectedCoreBattleKind},record={battle.Kind},init={initKind}");
                if (TryParseBattleSectionInt(initSnap.Sections, "Meta", "Turn=", out int initTurn) && initTurn != 1)
                    AddBounded(issues, maxIssues, $"{prefix}InitialSnapshotTurnMustBe1:actual={initTurn}");
                if (TryParseBattleSectionInt(initSnap.Sections, "PlayerUnit", "HP=", out int initHp))
                {
                    int expectedInitHp = initHp;
                    if (!isStandaloneBattle && battle.EventLog != null && battle.EventLog.Batches.Count > 0)
                    {
                        // RunNodeBattle은 Open(JU#1) 직전 run.CurrentHp를 기록하므로 JU#1 중 플레이어 HP 변화가 있으면 보정해 대조한다.
                        expectedInitHp = initHp - ComputeJu1PlayerHpDelta(battle.EventLog, initSnap, initHp);
                    }
                    if (battle.HpStart != expectedInitHp)
                        AddBounded(issues, maxIssues, $"{prefix}HpStartMismatchInitialSnapshot:record={battle.HpStart},expected={expectedInitHp}");
                }
                else
                {
                    AddBounded(issues, maxIssues, $"{prefix}InitialSnapshotMissingPlayerHp");
                }
            }

            // 3. EventLog 권위 대조 (TrapsInstalled, TrapsFired, SessionSequence 고유성, AutoAttackTrace ↔ Core Attack JU)
            if (battle.EventLog != null && battle.EventLog.IsComparable)
            {
                int evTrapsInstalled = 0;
                int evTrapsFired = 0;
                for (int i = 0; i < battle.EventLog.Events.Count; i++)
                {
                    var ev = battle.EventLog.Events[i];
                    if (ev == null) continue;
                    if (ev.Kind == BattleEventKind.TrapInstalled) evTrapsInstalled++;
                    else if (ev.Kind == BattleEventKind.TrapFired) evTrapsFired++;
                }
                if (battle.TrapsInstalled != evTrapsInstalled)
                    AddBounded(issues, maxIssues, $"{prefix}TrapsInstalledMismatchEventLog:record={battle.TrapsInstalled},events={evTrapsInstalled}");
                if (battle.TrapsFired != evTrapsFired)
                    AddBounded(issues, maxIssues, $"{prefix}TrapsFiredMismatchEventLog:record={battle.TrapsFired},events={evTrapsFired}");

                if (battle.EventLog.Batches.Count > 0 && battle.EventLog.Batches[0] != null)
                {
                    int sessionSeq = battle.EventLog.Batches[0].SessionSequence;
                    if (!seenBattleSessions.Add(sessionSeq))
                        AddBounded(issues, maxIssues, $"{prefix}DuplicateBattleSessionSequence:{sessionSeq}");
                    for (int bi = 1; bi < battle.EventLog.Batches.Count; bi++)
                    {
                        var bb = battle.EventLog.Batches[bi];
                        if (bb != null && bb.SessionSequence != sessionSeq)
                            AddBounded(issues, maxIssues, $"{prefix}InconsistentSessionSequenceInBattle:batch[{bi}]={bb.SessionSequence},expected={sessionSeq}");
                    }
                }

                // AutoAttackTrace ↔ Core Attack JU 배치 교차 검증
                int traceStepSum = 0;
                int prevCmdIdx = 0;
                int prevLastJu = 0;
                AutoAttackStop expectedLastStop = AutoAttackStop.None;
                for (int k = 0; k < battle.AutoAttackTrace.Count; k++)
                {
                    var inv = battle.AutoAttackTrace[k];
                    if (inv == null)
                    {
                        AddBounded(issues, maxIssues, $"{prefix}AutoAttackTrace[{k}]Null");
                        continue;
                    }
                    if (!Enum.IsDefined(typeof(AutoAttackStop), inv.StopReason))
                        AddBounded(issues, maxIssues, $"{prefix}AutoAttackTrace[{k}]UnknownStopReason:{(int)inv.StopReason}");
                    if (inv.StepCount < 0)
                        AddBounded(issues, maxIssues, $"{prefix}AutoAttackTrace[{k}]NegativeStepCount:{inv.StepCount}");
                    if (inv.CommandIndex <= prevCmdIdx)
                        AddBounded(issues, maxIssues, $"{prefix}AutoAttackTrace[{k}]NonMonotonicCommandIndex:prev={prevCmdIdx},curr={inv.CommandIndex}");
                    prevCmdIdx = inv.CommandIndex;
                    if (!inv.IsAutoAll && inv.StepCount > 1)
                        AddBounded(issues, maxIssues, $"{prefix}AutoAttackTrace[{k}]StepCommandExceeds1:{inv.StepCount}");
                    if (inv.IsAutoAll && inv.StopReason == AutoAttackStop.None)
                        AddBounded(issues, maxIssues, $"{prefix}AutoAttackTrace[{k}]AutoAllMissingStopReason");
                    if (inv.StepCount > 0)
                    {
                        if (inv.FirstJuSequence < 2 || inv.LastJuSequence < inv.FirstJuSequence || (inv.LastJuSequence - inv.FirstJuSequence + 1) != inv.StepCount)
                        {
                            AddBounded(issues, maxIssues, $"{prefix}AutoAttackTrace[{k}]InvalidJuRange:{inv.FirstJuSequence}..{inv.LastJuSequence}(steps={inv.StepCount})");
                        }
                        else
                        {
                            if (inv.FirstJuSequence <= prevLastJu)
                                AddBounded(issues, maxIssues, $"{prefix}AutoAttackTrace[{k}]OverlappingJuRange:first={inv.FirstJuSequence},prevLast={prevLastJu}");
                            prevLastJu = inv.LastJuSequence;
                            for (int ju = inv.FirstJuSequence; ju <= inv.LastJuSequence; ju++)
                            {
                                int batchIdx = ju - 1;
                                if (batchIdx < 0 || batchIdx >= battle.EventLog.Batches.Count || battle.EventLog.Batches[batchIdx] == null)
                                {
                                    AddBounded(issues, maxIssues, $"{prefix}AutoAttackTrace[{k}]MissingCoreJuBatch:{ju}");
                                }
                                else if (!string.Equals(battle.EventLog.Batches[batchIdx].InputActionKind, "Attack", StringComparison.Ordinal))
                                {
                                    AddBounded(issues, maxIssues, $"{prefix}AutoAttackTrace[{k}]NonAttackCoreJuBatch:ju={ju},kind={battle.EventLog.Batches[batchIdx].InputActionKind}");
                                }
                            }
                        }
                    }
                    else if (inv.FirstJuSequence != 0 || inv.LastJuSequence != 0)
                    {
                        AddBounded(issues, maxIssues, $"{prefix}AutoAttackTrace[{k}]ZeroStepsWithNonZeroJuRange:{inv.FirstJuSequence}..{inv.LastJuSequence}");
                    }
                    traceStepSum += Math.Max(0, inv.StepCount);
                    expectedLastStop = inv.StopReason;
                }
                if (battle.AutoAttackSteps != traceStepSum)
                    AddBounded(issues, maxIssues, $"{prefix}AutoAttackStepsMismatchTrace:record={battle.AutoAttackSteps},trace={traceStepSum}");
                if (battle.LastAutoAttackStop != expectedLastStop)
                    AddBounded(issues, maxIssues, $"{prefix}LastAutoAttackStopMismatchTrace:record={battle.LastAutoAttackStop},trace={expectedLastStop}");
            }

            // 4. 전투 종료 사유 의미적 정합성 검증 (PM-F04-03)
            ValidateBattleEndReasonSemantics(battle, snapPlayerHp, prefix, issues, maxIssues);
        }

        /// <summary>
        /// 첫 처리 단위에서 생긴 플레이어 HP 변화. 공식 전투는 적이 먼저 번호를 받으므로 플레이어 번호는 1이 아니다.
        /// 시작 상태의 적이 아닌 대상만 세고, 마지막 기록의 HP가 시작 상태와 맞지 않으면 플레이어의 기록이 아니므로 보정하지 않는다.
        /// DeltaValue는 피해가 음수, 회복이 양수다.
        /// </summary>
        private static int ComputeJu1PlayerHpDelta(OfficialBattleEventLog log, OfficialBattleStateSnapshot initial, int initialHp)
        {
            if (log == null || log.Batches.Count == 0 || log.Batches[0] == null) return 0;
            string enemyText = initial.Sections.Where(s => s.Key == "Enemies").Select(s => s.Value).FirstOrDefault() ?? "";
            var enemies = new HashSet<int>();
            foreach (string enemy in enemyText.Split('|'))
            {
                string id = enemy.Split(';')[0];
                if (int.TryParse(id.Substring(id.LastIndexOf(':') + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sequence)) enemies.Add(sequence);
            }
            var b0 = log.Batches[0];
            int delta = 0;
            int? lastHp = null;
            int end = Math.Min(log.Events.Count, b0.EventStartIndex + b0.EventCount);
            for (int i = Math.Max(0, b0.EventStartIndex); i < end; i++)
            {
                var ev = log.Events[i];
                if (ev == null || !ev.TargetEntitySequence.HasValue || enemies.Contains(ev.TargetEntitySequence.Value) || !ev.DeltaValue.HasValue) continue;
                if (ev.Kind != BattleEventKind.DamageApplied && ev.Kind != BattleEventKind.Healed) continue;
                delta += ev.DeltaValue.Value;
                lastHp = ev.AfterValue;
            }
            return lastHp == initialHp ? delta : 0;
        }

        private static bool IsReservedNormalEndReason(string reason)
        {
            if (string.IsNullOrWhiteSpace(reason)) return false;
            switch (reason)
            {
                case "OfficialRunVictory":
                case "BattleVictory":
                case "HPDepleted":
                case "RulesDefeat":
                case "Forfeited":
                case "ForfeitedInBattle":
                case "SingleBattleCompleted":
                case "ReachedTargetFloor":
                case "RunCommandSafetyCap":
                case "AutoAttackSafetyCap":
                    return true;
                default:
                    return reason.StartsWith("TurnSafetyCap:", StringComparison.Ordinal)
                        || reason.StartsWith("ActionSafetyCap:", StringComparison.Ordinal);
            }
        }

        private static bool IsValidPositiveCapReason(string reason, string prefix)
        {
            if (string.IsNullOrEmpty(reason) || !reason.StartsWith(prefix, StringComparison.Ordinal)) return false;
            string suffix = reason.Substring(prefix.Length);
            return int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cap) && cap >= 0;
        }

        private static bool IsValidIllegalEndReason(string reason, bool isStandaloneBattle)
        {
            if (string.IsNullOrWhiteSpace(reason)) return false;
            if (string.Equals(reason, "NullCommand", StringComparison.Ordinal)) return true;
            if (!isStandaloneBattle && reason.StartsWith("IllegalRunCommand:", StringComparison.Ordinal) && reason.Length > "IllegalRunCommand:".Length) return true;
            if (reason.StartsWith("IllegalBattleCommand:", StringComparison.Ordinal) && reason.Length > "IllegalBattleCommand:".Length) return true;
            if (reason.StartsWith("NotInAuthoritativeLegalCommands:", StringComparison.Ordinal) && reason.Length > "NotInAuthoritativeLegalCommands:".Length) return true;
            if (reason.StartsWith("NotInAllowedLegalCommands:", StringComparison.Ordinal) && reason.Length > "NotInAllowedLegalCommands:".Length) return true;
            return false;
        }

        private static void ValidateResultEndReasonSemantics(
            OfficialSimResult result,
            OfficialRunSaveDTO runDto,
            int? standaloneSnapPlayerHp,
            List<string> issues,
            int maxIssues)
        {
            string reason = result.EndReason;
            if (string.IsNullOrWhiteSpace(reason)) return; // MissingEndReason 이미 기록됨

            switch (result.Outcome)
            {
                case OfficialSimOutcome.Victory:
                    if (result.IsStandaloneBattle)
                    {
                        if (!string.Equals(reason, "BattleVictory", StringComparison.Ordinal))
                            AddBounded(issues, maxIssues, $"EndReasonMismatchStandaloneVictory:actual={reason}");
                    }
                    else
                    {
                        if (!string.Equals(reason, "OfficialRunVictory", StringComparison.Ordinal))
                            AddBounded(issues, maxIssues, $"EndReasonMismatchOfficialRunVictory:actual={reason}");
                    }
                    break;

                case OfficialSimOutcome.Defeat:
                    if (string.Equals(reason, "HPDepleted", StringComparison.Ordinal))
                    {
                        int? authHp = result.IsStandaloneBattle ? standaloneSnapPlayerHp : runDto?.CurrentHp;
                        if (authHp.HasValue && authHp.Value > 0)
                            AddBounded(issues, maxIssues, $"EndReasonHPDepletedContradictsPositiveHp:hp={authHp.Value}");
                    }
                    else if (string.Equals(reason, "RulesDefeat", StringComparison.Ordinal))
                    {
                        int? authHp = result.IsStandaloneBattle ? standaloneSnapPlayerHp : runDto?.CurrentHp;
                        if (authHp.HasValue && authHp.Value <= 0)
                            AddBounded(issues, maxIssues, $"EndReasonRulesDefeatContradictsZeroHp:hp={authHp.Value}");
                    }
                    else
                    {
                        AddBounded(issues, maxIssues, $"EndReasonMismatchDefeat:actual={reason}");
                    }
                    break;

                case OfficialSimOutcome.Forfeited:
                    if (result.IsStandaloneBattle)
                    {
                        if (!string.Equals(reason, "Forfeited", StringComparison.Ordinal))
                            AddBounded(issues, maxIssues, $"EndReasonMismatchStandaloneForfeit:actual={reason}");
                    }
                    else
                    {
                        bool lastBattleForfeited = result.Battles.Count > 0 && result.Battles[result.Battles.Count - 1] != null
                            && result.Battles[result.Battles.Count - 1].SimOutcome == OfficialSimOutcome.Forfeited;
                        string expectedForfeit = lastBattleForfeited ? "ForfeitedInBattle" : "Forfeited";
                        if (!string.Equals(reason, expectedForfeit, StringComparison.Ordinal))
                            AddBounded(issues, maxIssues, $"EndReasonMismatchRunForfeit:expected={expectedForfeit},actual={reason}");
                    }
                    break;

                case OfficialSimOutcome.ScopeCompleted:
                    if (result.IsStandaloneBattle)
                    {
                        AddBounded(issues, maxIssues, $"ScopeCompletedInvalidInStandaloneBattle:reason={reason}");
                    }
                    else if (result.Scope == OfficialSimScope.SingleBattle)
                    {
                        if (!string.Equals(reason, "SingleBattleCompleted", StringComparison.Ordinal))
                            AddBounded(issues, maxIssues, $"EndReasonMismatchSingleBattleScope:actual={reason}");
                    }
                    else if (result.Scope == OfficialSimScope.UpToFloor)
                    {
                        if (!string.Equals(reason, "ReachedTargetFloor", StringComparison.Ordinal))
                            AddBounded(issues, maxIssues, $"EndReasonMismatchUpToFloorScope:actual={reason}");
                    }
                    else
                    {
                        AddBounded(issues, maxIssues, $"EndReasonScopeCompletedInvalidForScope:scope={result.Scope},reason={reason}");
                    }
                    break;

                case OfficialSimOutcome.Unfinished:
                    bool validUnfinished = (!result.IsStandaloneBattle && string.Equals(reason, "RunCommandSafetyCap", StringComparison.Ordinal))
                        || string.Equals(reason, "AutoAttackSafetyCap", StringComparison.Ordinal)
                        || IsValidPositiveCapReason(reason, "TurnSafetyCap:")
                        || IsValidPositiveCapReason(reason, "ActionSafetyCap:");
                    if (!validUnfinished)
                        AddBounded(issues, maxIssues, $"EndReasonMismatchUnfinished:actual={reason}");
                    break;

                case OfficialSimOutcome.IllegalCommand:
                    if (!IsValidIllegalEndReason(reason, result.IsStandaloneBattle))
                        AddBounded(issues, maxIssues, $"EndReasonMismatchIllegalCommand:actual={reason}");
                    break;

                case OfficialSimOutcome.SimulationError:
                    if (IsReservedNormalEndReason(reason))
                        AddBounded(issues, maxIssues, $"EndReasonSimulationErrorUsesNormalReason:{reason}");
                    break;
            }
        }

        private static void ValidateBattleEndReasonSemantics(
            OfficialSimBattleRecord battle,
            int? snapPlayerHp,
            string prefix,
            List<string> issues,
            int maxIssues)
        {
            string reason = battle.EndReason;
            if (string.IsNullOrWhiteSpace(reason))
            {
                AddBounded(issues, maxIssues, $"{prefix}MissingEndReason");
                return;
            }
            switch (battle.SimOutcome)
            {
                case OfficialSimOutcome.Victory:
                    if (!string.Equals(reason, "BattleVictory", StringComparison.Ordinal))
                        AddBounded(issues, maxIssues, $"{prefix}EndReasonMismatchBattleVictory:actual={reason}");
                    break;
                case OfficialSimOutcome.Defeat:
                    if (string.Equals(reason, "HPDepleted", StringComparison.Ordinal))
                    {
                        if (snapPlayerHp.HasValue && snapPlayerHp.Value > 0)
                            AddBounded(issues, maxIssues, $"{prefix}EndReasonHPDepletedContradictsPositiveHp:hp={snapPlayerHp.Value}");
                    }
                    else if (string.Equals(reason, "RulesDefeat", StringComparison.Ordinal))
                    {
                        if (snapPlayerHp.HasValue && snapPlayerHp.Value <= 0)
                            AddBounded(issues, maxIssues, $"{prefix}EndReasonRulesDefeatContradictsZeroHp:hp={snapPlayerHp.Value}");
                    }
                    else
                    {
                        AddBounded(issues, maxIssues, $"{prefix}EndReasonMismatchBattleDefeat:actual={reason}");
                    }
                    break;
                case OfficialSimOutcome.Forfeited:
                    if (!string.Equals(reason, "Forfeited", StringComparison.Ordinal))
                        AddBounded(issues, maxIssues, $"{prefix}EndReasonMismatchBattleForfeit:actual={reason}");
                    break;
                case OfficialSimOutcome.Unfinished:
                    bool validBattleUnfin = string.Equals(reason, "AutoAttackSafetyCap", StringComparison.Ordinal)
                        || IsValidPositiveCapReason(reason, "TurnSafetyCap:")
                        || IsValidPositiveCapReason(reason, "ActionSafetyCap:");
                    if (!validBattleUnfin)
                        AddBounded(issues, maxIssues, $"{prefix}EndReasonMismatchBattleUnfinished:actual={reason}");
                    break;
                case OfficialSimOutcome.IllegalCommand:
                    if (!IsValidIllegalEndReason(reason, isStandaloneBattle: true))
                        AddBounded(issues, maxIssues, $"{prefix}EndReasonMismatchBattleIllegalCommand:actual={reason}");
                    break;
                case OfficialSimOutcome.SimulationError:
                    if (IsReservedNormalEndReason(reason))
                        AddBounded(issues, maxIssues, $"{prefix}EndReasonSimulationErrorUsesNormalReason:{reason}");
                    break;
                default:
                    AddBounded(issues, maxIssues, $"{prefix}InvalidSettledBattleSimOutcome:{battle.SimOutcome}");
                    break;
            }
        }

        private static bool TryParseBattleSectionInt(
            IReadOnlyList<KeyValuePair<string, string>> sections,
            string sectionKey,
            string tokenPrefix,
            out int value)
        {
            value = 0;
            string sub = ExtractBattleSectionToken(sections, sectionKey, tokenPrefix);
            if (string.IsNullOrEmpty(sub)) return false;
            return int.TryParse(sub, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryParseBattlePlayerMaxHpFinal(
            IReadOnlyList<KeyValuePair<string, string>> sections,
            out int maxHpFinal)
        {
            maxHpFinal = 0;
            string raw = ExtractBattleSectionToken(sections, "PlayerUnit", "MaxHP=");
            if (string.IsNullOrEmpty(raw)) return false;
            int lastSlash = raw.LastIndexOf('/');
            if (lastSlash < 0 || lastSlash >= raw.Length - 1) return false;
            return int.TryParse(raw.Substring(lastSlash + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out maxHpFinal);
        }

        private static bool StringSequenceMatches(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private static bool IntSequenceMatches(IReadOnlyList<int> a, IReadOnlyList<int> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        private static bool HasDuplicateStrings(IReadOnlyList<string> list)
        {
            if (list == null || list.Count <= 1) return false;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                if (!seen.Add(list[i] ?? string.Empty)) return true;
            }
            return false;
        }

        /// <summary>
        /// 두 <see cref="OfficialSimResult"/>에 대해 계층 A(독립 단일 실행 유효성)와 계층 B(결정적 일치)를 통합 검증한다 (EXEC-03 R01~R10 + EXEC-04 PM-F03-01~05).
        /// 정상 재현성 모드(<see cref="OfficialSimComparisonMode.NormalReproducibility"/>)에서는 한쪽이라도 오류·불법 명령·비종료·비교 불가·구조 오류·기록 비활성 상태이면
        /// 절대 PASS(<see cref="OfficialSimComparisonResult.IsEquivalent"/> / <see cref="OfficialSimComparisonResult.IsNormalReproducibilityPass"/>)를 반환하지 않는다.
        /// 오류·불법 명령의 진단 비교는 <see cref="CompareSimResultsForDiagnostics"/>를 사용하며, 진단 동등성(<see cref="OfficialSimComparisonResult.IsDiagnosticEquivalent"/>)은
        /// 정상 재현성 PASS와 엄격히 분리된다.
        /// </summary>
        public static OfficialSimComparisonResult CompareSimResults(
            OfficialSimResult a,
            OfficialSimResult b,
            bool requireBoundaryStates = true,
            bool allowErrorOrIllegalTermination = false)
        {
            var mode = allowErrorOrIllegalTermination
                ? OfficialSimComparisonMode.Diagnostic
                : OfficialSimComparisonMode.NormalReproducibility;
            return CompareSimResultsCore(a, b, requireBoundaryStates, mode);
        }

        /// <summary>오류·불법 명령 실행 기록의 진단 목적 비교 전용 진입점 (PM-F03-03). 정상 재현성 PASS는 항상 false다.</summary>
        public static OfficialSimComparisonResult CompareSimResultsForDiagnostics(
            OfficialSimResult a,
            OfficialSimResult b,
            bool requireBoundaryStates = true)
        {
            return CompareSimResultsCore(a, b, requireBoundaryStates, OfficialSimComparisonMode.Diagnostic);
        }

        private static OfficialSimComparisonResult CompareSimResultsCore(
            OfficialSimResult a,
            OfficialSimResult b,
            bool requireBoundaryStates,
            OfficialSimComparisonMode mode)
        {
            bool diagnosticMode = mode == OfficialSimComparisonMode.Diagnostic;
            var valA = ValidateSimResult(a, requireBoundaryStates, allowErrorOrIllegalTermination: diagnosticMode);
            var valB = ValidateSimResult(b, requireBoundaryStates, allowErrorOrIllegalTermination: diagnosticMode);
            var diffs = new List<string>();
            const int maxDiffs = 64;

            if (!valA.IsValid)
            {
                if (valA.Issues.Count > 0)
                    foreach (var issue in valA.Issues) AddBounded(diffs, maxDiffs, $"RunA[{valA.Status}]:{issue}");
                else if (!diagnosticMode)
                    AddBounded(diffs, maxDiffs, $"RunA[{valA.Status}]:NotEligibleForNormalReproducibility");
            }
            if (!valB.IsValid)
            {
                if (valB.Issues.Count > 0)
                    foreach (var issue in valB.Issues) AddBounded(diffs, maxDiffs, $"RunB[{valB.Status}]:{issue}");
                else if (!diagnosticMode)
                    AddBounded(diffs, maxDiffs, $"RunB[{valB.Status}]:NotEligibleForNormalReproducibility");
            }

            // PM-F03-04: 비교 불가·null·구조 손상 입력 시 안전하게 조기 종료하여 null 역참조 예외 0건을 보장한다.
            if (!valA.IsComparable || !valB.IsComparable || a == null || b == null)
            {
                return new OfficialSimComparisonResult(mode, false, false, false, valA, valB, diffs);
            }

            // PM-F03-01: 전체 실행 식별 정보 비교 (PolicyVersion, ContentFingerprint, PolicySeed 포함!)
            if (a.IsStandaloneBattle != b.IsStandaloneBattle) AddBounded(diffs, maxDiffs, $"IsStandaloneBattle: a={a.IsStandaloneBattle} vs b={b.IsStandaloneBattle}");
            if (!string.Equals(a.ClassId, b.ClassId, StringComparison.Ordinal)) AddBounded(diffs, maxDiffs, $"ClassId: a={a.ClassId} vs b={b.ClassId}");
            if (a.Seed != b.Seed) AddBounded(diffs, maxDiffs, $"Seed: a={a.Seed} vs b={b.Seed}");
            if (a.PolicySeed != b.PolicySeed) AddBounded(diffs, maxDiffs, $"PolicySeed: a={a.PolicySeed} vs b={b.PolicySeed}");
            if (!string.Equals(a.PolicyId, b.PolicyId, StringComparison.Ordinal)) AddBounded(diffs, maxDiffs, $"PolicyId: a={a.PolicyId} vs b={b.PolicyId}");
            if (!string.Equals(a.PolicyVersion, b.PolicyVersion, StringComparison.Ordinal)) AddBounded(diffs, maxDiffs, $"PolicyVersion: a={a.PolicyVersion} vs b={b.PolicyVersion}");
            if (!string.Equals(a.ContentFingerprint, b.ContentFingerprint, StringComparison.Ordinal)) AddBounded(diffs, maxDiffs, $"ContentFingerprint: a={a.ContentFingerprint} vs b={b.ContentFingerprint}");
            if (a.Scope != b.Scope) AddBounded(diffs, maxDiffs, $"Scope: a={a.Scope} vs b={b.Scope}");
            if (a.MaxFloor != b.MaxFloor) AddBounded(diffs, maxDiffs, $"MaxFloor: a={a.MaxFloor} vs b={b.MaxFloor}");

            // 결과 분류·요약·진단 정보 전체 비교 (EXEC04-D01)
            if (a.Outcome != b.Outcome) AddBounded(diffs, maxDiffs, $"Outcome: a={a.Outcome} vs b={b.Outcome}");
            if (!string.Equals(a.Classification, b.Classification, StringComparison.Ordinal)) AddBounded(diffs, maxDiffs, $"Classification: a={a.Classification} vs b={b.Classification}");
            if (!string.Equals(a.EndReason, b.EndReason, StringComparison.Ordinal)) AddBounded(diffs, maxDiffs, $"EndReason: a={a.EndReason} vs b={b.EndReason}");
            if (!string.Equals(a.ErrorCode, b.ErrorCode, StringComparison.Ordinal)) AddBounded(diffs, maxDiffs, $"ErrorCode: a={a.ErrorCode} vs b={b.ErrorCode}");
            if (!string.Equals(a.ErrorDetail, b.ErrorDetail, StringComparison.Ordinal)) AddBounded(diffs, maxDiffs, $"ErrorDetail: a={a.ErrorDetail} vs b={b.ErrorDetail}");
            if (a.FloorReached != b.FloorReached) AddBounded(diffs, maxDiffs, $"FloorReached: a={a.FloorReached} vs b={b.FloorReached}");
            if (a.NodesCompleted != b.NodesCompleted) AddBounded(diffs, maxDiffs, $"NodesCompleted: a={a.NodesCompleted} vs b={b.NodesCompleted}");
            if (!string.Equals(a.FinalNodeId, b.FinalNodeId, StringComparison.Ordinal)) AddBounded(diffs, maxDiffs, $"FinalNodeId: a={a.FinalNodeId} vs b={b.FinalNodeId}");
            if (a.FinalHp != b.FinalHp) AddBounded(diffs, maxDiffs, $"FinalHp: a={a.FinalHp} vs b={b.FinalHp}");
            if (a.FinalMaxHp != b.FinalMaxHp) AddBounded(diffs, maxDiffs, $"FinalMaxHp: a={a.FinalMaxHp} vs b={b.FinalMaxHp}");
            if (a.FinalGold != b.FinalGold) AddBounded(diffs, maxDiffs, $"FinalGold: a={a.FinalGold} vs b={b.FinalGold}");
            if (a.CommandsExecuted != b.CommandsExecuted) AddBounded(diffs, maxDiffs, $"CommandsExecuted: a={a.CommandsExecuted} vs b={b.CommandsExecuted}");
            if (a.IllegalCommandAttempts != b.IllegalCommandAttempts) AddBounded(diffs, maxDiffs, $"IllegalCommandAttempts: a={a.IllegalCommandAttempts} vs b={b.IllegalCommandAttempts}");
            if (!string.Equals(a.FinalStateHash, b.FinalStateHash, StringComparison.Ordinal)) AddBounded(diffs, maxDiffs, $"FinalStateHash: a={a.FinalStateHash} vs b={b.FinalStateHash}");
            if (requireBoundaryStates && a.BoundaryStatesRecorded != b.BoundaryStatesRecorded)
                AddBounded(diffs, maxDiffs, $"BoundaryStatesRecorded: a={a.BoundaryStatesRecorded} vs b={b.BoundaryStatesRecorded}");

            // EXEC-06 PM-F05-01/02: 실제 적용 설정·종료 근거·명령 실행 기록의 결정적 비교. 관측 플래그는 경계 비교를 요구할 때만 비교한다.
            void ProvenanceDiff(string d) => AddBounded(diffs, maxDiffs, d);
            OfficialExecutionProvenanceValidator.CompareSettings(a.AppliedSettings, b.AppliedSettings, requireBoundaryStates, ProvenanceDiff);
            OfficialExecutionProvenanceValidator.CompareTermination("Termination", a.Termination, b.Termination, ProvenanceDiff);
            OfficialExecutionProvenanceValidator.CompareCommandExecutions(a.CommandExecutions, b.CommandExecutions, ProvenanceDiff);

            CompareStringSequence(diffs, maxDiffs, "FinalDeckCardIds", a.FinalDeckCardIds, b.FinalDeckCardIds);
            CompareStringSequence(diffs, maxDiffs, "FinalRelicIds", a.FinalRelicIds, b.FinalRelicIds);
            CompareStringSequence(diffs, maxDiffs, "VisitedNodeIds", a.VisitedNodeIds, b.VisitedNodeIds);
            CompareIntSequence(diffs, maxDiffs, "ClearedFloors", a.ClearedFloors, b.ClearedFloors);
            CompareStringSequence(diffs, maxDiffs, "CommandTrace", a.CommandTrace, b.CommandTrace);

            if (a.ExecutedCommands.Count != b.ExecutedCommands.Count)
            {
                AddBounded(diffs, maxDiffs, $"ExecutedCommands.Count: a={a.ExecutedCommands.Count} vs b={b.ExecutedCommands.Count}");
            }
            else
            {
                for (int i = 0; i < a.ExecutedCommands.Count; i++)
                {
                    if (!Equals(a.ExecutedCommands[i], b.ExecutedCommands[i]))
                        AddBounded(diffs, maxDiffs, $"ExecutedCommands[{i}]: a={a.ExecutedCommands[i]?.Key ?? "<null>"} vs b={b.ExecutedCommands[i]?.Key ?? "<null>"}");
                }
            }

            if (a.IsStandaloneBattle && b.IsStandaloneBattle)
            {
                var fb = CompareBattle(a.FinalBattleSnapshot, b.FinalBattleSnapshot);
                if (!fb.IsComparable) return new OfficialSimComparisonResult(mode, false, false, false, valA, valB, diffs.Concat(fb.Differences));
                if (!fb.IsEquivalent) AddBounded(diffs, maxDiffs, "FinalBattleSnapshot:" + string.Join(" | ", fb.Differences.Take(4)));
                if (a.FinalRunSnapshot != null || b.FinalRunSnapshot != null)
                {
                    var frs = CompareRun(a.FinalRunSnapshot, b.FinalRunSnapshot);
                    if (!frs.IsComparable) return new OfficialSimComparisonResult(mode, false, false, false, valA, valB, diffs.Concat(frs.Differences));
                    if (!frs.IsEquivalent) AddBounded(diffs, maxDiffs, "FinalRunSnapshot:" + string.Join(" | ", frs.Differences.Take(4)));
                }
            }
            else if (!a.IsStandaloneBattle && !b.IsStandaloneBattle)
            {
                var fr = CompareRun(a.FinalRunSnapshot, b.FinalRunSnapshot);
                if (!fr.IsComparable) return new OfficialSimComparisonResult(mode, false, false, false, valA, valB, diffs.Concat(fr.Differences));
                if (!fr.IsEquivalent) AddBounded(diffs, maxDiffs, "FinalRunSnapshot:" + string.Join(" | ", fr.Differences.Take(4)));
            }

            if (a.Battles.Count != b.Battles.Count)
            {
                AddBounded(diffs, maxDiffs, $"Battles.Count: a={a.Battles.Count} vs b={b.Battles.Count}");
            }
            else
            {
                for (int i = 0; i < a.Battles.Count; i++)
                {
                    var ba = a.Battles[i];
                    var bb = b.Battles[i];
                    if (ba == null || bb == null)
                    {
                        AddBounded(diffs, maxDiffs, $"Battle[{i}]Null: a={(ba == null ? "NULL" : "OK")}, b={(bb == null ? "NULL" : "OK")}");
                        return new OfficialSimComparisonResult(mode, false, false, false, valA, valB, diffs);
                    }
                    if (!string.Equals(ba.EncounterId, bb.EncounterId, StringComparison.Ordinal)) AddBounded(diffs, maxDiffs, $"Battle[{i}].EncounterId: a={ba.EncounterId} vs b={bb.EncounterId}");
                    if (ba.Floor != bb.Floor) AddBounded(diffs, maxDiffs, $"Battle[{i}].Floor: a={ba.Floor} vs b={bb.Floor}");
                    if (ba.Node != bb.Node) AddBounded(diffs, maxDiffs, $"Battle[{i}].Node: a={ba.Node} vs b={bb.Node}");
                    if (ba.Kind != bb.Kind) AddBounded(diffs, maxDiffs, $"Battle[{i}].Kind: a={ba.Kind} vs b={bb.Kind}");
                    if (ba.CoreOutcome != bb.CoreOutcome) AddBounded(diffs, maxDiffs, $"Battle[{i}].CoreOutcome: a={ba.CoreOutcome} vs b={bb.CoreOutcome}");
                    if (ba.SimOutcome != bb.SimOutcome) AddBounded(diffs, maxDiffs, $"Battle[{i}].SimOutcome: a={ba.SimOutcome} vs b={bb.SimOutcome}");
                    if (!string.Equals(ba.Classification, bb.Classification, StringComparison.Ordinal)) AddBounded(diffs, maxDiffs, $"Battle[{i}].Classification: a={ba.Classification} vs b={bb.Classification}");
                    if (ba.Turns != bb.Turns) AddBounded(diffs, maxDiffs, $"Battle[{i}].Turns: a={ba.Turns} vs b={bb.Turns}");
                    if (ba.HpStart != bb.HpStart) AddBounded(diffs, maxDiffs, $"Battle[{i}].HpStart: a={ba.HpStart} vs b={bb.HpStart}");
                    if (ba.HpEnd != bb.HpEnd) AddBounded(diffs, maxDiffs, $"Battle[{i}].HpEnd: a={ba.HpEnd} vs b={bb.HpEnd}");
                    if (ba.TrapsInstalled != bb.TrapsInstalled) AddBounded(diffs, maxDiffs, $"Battle[{i}].TrapsInstalled: a={ba.TrapsInstalled} vs b={bb.TrapsInstalled}");
                    if (ba.TrapsFired != bb.TrapsFired) AddBounded(diffs, maxDiffs, $"Battle[{i}].TrapsFired: a={ba.TrapsFired} vs b={bb.TrapsFired}");
                    if (ba.AutoAttackSteps != bb.AutoAttackSteps) AddBounded(diffs, maxDiffs, $"Battle[{i}].AutoAttackSteps: a={ba.AutoAttackSteps} vs b={bb.AutoAttackSteps}");
                    if (ba.LastAutoAttackStop != bb.LastAutoAttackStop) AddBounded(diffs, maxDiffs, $"Battle[{i}].LastAutoAttackStop: a={ba.LastAutoAttackStop} vs b={bb.LastAutoAttackStop}");
                    if (ba.CommandsExecuted != bb.CommandsExecuted) AddBounded(diffs, maxDiffs, $"Battle[{i}].CommandsExecuted: a={ba.CommandsExecuted} vs b={bb.CommandsExecuted}");
                    if (ba.EventCount != bb.EventCount) AddBounded(diffs, maxDiffs, $"Battle[{i}].EventCount: a={ba.EventCount} vs b={bb.EventCount}");
                    if (ba.BattleRngConsumed != bb.BattleRngConsumed) AddBounded(diffs, maxDiffs, $"Battle[{i}].BattleRngConsumed: a={ba.BattleRngConsumed} vs b={bb.BattleRngConsumed}");
                    if (!string.Equals(ba.FinalStateHash, bb.FinalStateHash, StringComparison.Ordinal)) AddBounded(diffs, maxDiffs, $"Battle[{i}].FinalStateHash: a={ba.FinalStateHash} vs b={bb.FinalStateHash}");
                    if (!string.Equals(ba.EndReason, bb.EndReason, StringComparison.Ordinal)) AddBounded(diffs, maxDiffs, $"Battle[{i}].EndReason: a={ba.EndReason} vs b={bb.EndReason}");
                    OfficialExecutionProvenanceValidator.CompareTermination($"Battle[{i}].Termination", ba.Termination, bb.Termination, ProvenanceDiff);

                    var evCmp = CompareEventLogs(ba.EventLog, bb.EventLog);
                    if (!evCmp.IsComparable) return new OfficialSimComparisonResult(mode, false, false, false, valA, valB, diffs.Concat(evCmp.Differences.Select(d => $"Battle[{i}].{d}")));
                    if (!evCmp.IsEquivalent) AddBounded(diffs, maxDiffs, $"Battle[{i}].EventLog:" + string.Join(" | ", evCmp.Differences.Take(4)));

                    if (ba.InitialBattleSnapshot != null || bb.InitialBattleSnapshot != null)
                    {
                        var initCmp = CompareBattle(ba.InitialBattleSnapshot, bb.InitialBattleSnapshot);
                        if (!initCmp.IsComparable) return new OfficialSimComparisonResult(mode, false, false, false, valA, valB, diffs.Concat(initCmp.Differences.Select(d => $"Battle[{i}].InitialBattleSnapshot:{d}")));
                        if (!initCmp.IsEquivalent) AddBounded(diffs, maxDiffs, $"Battle[{i}].InitialBattleSnapshot:" + string.Join(" | ", initCmp.Differences.Take(4)));
                    }

                    if (ba.AutoAttackTrace.Count != bb.AutoAttackTrace.Count)
                    {
                        AddBounded(diffs, maxDiffs, $"Battle[{i}].AutoAttackTrace.Count: a={ba.AutoAttackTrace.Count} vs b={bb.AutoAttackTrace.Count}");
                    }
                    else
                    {
                        for (int k = 0; k < ba.AutoAttackTrace.Count; k++)
                        {
                            var ia = ba.AutoAttackTrace[k];
                            var ib = bb.AutoAttackTrace[k];
                            if (ia == null || ib == null)
                            {
                                AddBounded(diffs, maxDiffs, $"Battle[{i}].AutoAttackTrace[{k}]Null");
                                continue;
                            }
                            if (ia.CommandIndex != ib.CommandIndex
                                || ia.IsAutoAll != ib.IsAutoAll
                                || ia.StepCount != ib.StepCount
                                || ia.StopReason != ib.StopReason
                                || ia.FirstJuSequence != ib.FirstJuSequence
                                || ia.LastJuSequence != ib.LastJuSequence)
                            {
                                AddBounded(diffs, maxDiffs, $"Battle[{i}].AutoAttackTrace[{k}]: a=(cmd#{ia.CommandIndex},all={ia.IsAutoAll},steps={ia.StepCount},stop={ia.StopReason},ju={ia.FirstJuSequence}..{ia.LastJuSequence}) vs b=(cmd#{ib.CommandIndex},all={ib.IsAutoAll},steps={ib.StepCount},stop={ib.StopReason},ju={ib.FirstJuSequence}..{ib.LastJuSequence})");
                            }
                        }
                    }

                    var snapCmp = CompareBattle(ba.FinalBattleSnapshot, bb.FinalBattleSnapshot);
                    if (!snapCmp.IsComparable) return new OfficialSimComparisonResult(mode, false, false, false, valA, valB, diffs.Concat(snapCmp.Differences.Select(d => $"Battle[{i}].{d}")));
                    if (!snapCmp.IsEquivalent) AddBounded(diffs, maxDiffs, $"Battle[{i}].FinalBattleSnapshot:" + string.Join(" | ", snapCmp.Differences.Take(4)));
                }
            }

            if (requireBoundaryStates)
            {
                var bCmp = CompareBoundaryStates(
                    a.BoundaryStates,
                    b.BoundaryStates,
                    a.CommandsExecuted,
                    b.CommandsExecuted,
                    a.Battles.Count,
                    b.Battles.Count,
                    a.ExecutedCommands,
                    b.ExecutedCommands,
                    a.IsStandaloneBattle,
                    a.Outcome,
                    b.Outcome);
                if (!bCmp.IsComparable) return new OfficialSimComparisonResult(mode, false, false, false, valA, valB, diffs.Concat(bCmp.Differences));
                if (!bCmp.IsEquivalent)
                {
                    foreach (var d in bCmp.Differences) AddBounded(diffs, maxDiffs, d);
                }
            }

            // PM-F03-03: 정상 재현성 PASS와 진단 동등성을 엄격히 분리한다.
            bool bothNormalValid = valA.IsValid && valB.IsValid;
            bool bothStructurallyValid = valA.IsStructurallyValid && valB.IsStructurallyValid;
            bool normalPass = !diagnosticMode && bothNormalValid && diffs.Count == 0;
            bool diagnosticEq = bothStructurallyValid && diffs.Count == 0;
            return new OfficialSimComparisonResult(mode, true, normalPass, diagnosticEq, valA, valB, diffs);
        }

        private static void CompareStringSequence(List<string> diffs, int maxDiffs, string fieldName, IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            int countA = a?.Count ?? 0;
            int countB = b?.Count ?? 0;
            if (countA != countB)
            {
                AddBounded(diffs, maxDiffs, $"{fieldName}.Count: a={countA} vs b={countB}");
                return;
            }
            for (int i = 0; i < countA; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                    AddBounded(diffs, maxDiffs, $"{fieldName}[{i}]: a={a[i] ?? "<null>"} vs b={b[i] ?? "<null>"}");
            }
        }

        private static void CompareIntSequence(List<string> diffs, int maxDiffs, string fieldName, IReadOnlyList<int> a, IReadOnlyList<int> b)
        {
            int countA = a?.Count ?? 0;
            int countB = b?.Count ?? 0;
            if (countA != countB)
            {
                AddBounded(diffs, maxDiffs, $"{fieldName}.Count: a={countA} vs b={countB}");
                return;
            }
            for (int i = 0; i < countA; i++)
            {
                if (a[i] != b[i])
                    AddBounded(diffs, maxDiffs, $"{fieldName}[{i}]: a={a[i]} vs b={b[i]}");
            }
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
                else if (!Enum.IsDefined(typeof(OfficialBoundaryKind), r.BoundaryKind))
                {
                    count++;
                    AddBounded(diffs, 64, $"BoundaryUncomparable[{side}][{i}]: UNKNOWN_BOUNDARY_KIND({(int)r.BoundaryKind})");
                }
                else if (!r.IsComparable || (r.RunSnapshot == null && r.BattleSnapshot == null) || (r.RunSnapshot != null && r.BattleSnapshot != null))
                {
                    count++;
                    AddBounded(diffs, 64, $"BoundaryUncomparable[{side}][{i}]({r.BoundaryKind},cmd#{r.CommandIndex}): {r.UncomparableReason ?? "UNCOMPARABLE"}");
                }
            }
            return count;
        }

        private static void AddBounded(List<string> diffs, int max, string message)
        {
            if (diffs.Count < max) diffs.Add(message);
        }
    }

    /// <summary>단일 실행 관측 기록의 독립 유효성 검증 상태 분류 (EXEC-03 R01~R05 / EXEC-04 PM-F03-02~04).</summary>
    public enum OfficialRecordValidationStatus
    {
        Valid = 0,
        RecordingDisabled = 1,
        MissingRequiredRecord = 2,
        InvalidStructure = 3,
        UncomparableState = 4,
        ExecutionError = 5,
        IllegalCommandTermination = 6,
        NonTerminalOutcome = 7
    }

    /// <summary>공식 실행 종료 범주 분류 (PM-F03-02, 계층 A/C 활용 적격성 구분용).</summary>
    public enum OfficialSimTerminationKind
    {
        NormalVictory = 0,
        NormalDefeat = 1,
        NormalForfeit = 2,
        NormalScopeCompleted = 3,
        NormalUnfinished = 4,
        NonTerminal = 5,
        IllegalCommand = 6,
        SimulationError = 7,
        Unknown = 8
    }

    /// <summary>
    /// 검증을 통과한 결과의 후속 활용 용도 (EXEC-06 §22). 서로 겹치지 않으며, 검증에 실패한 결과는 항상 <see cref="Rejected"/>다.
    /// 집계 규칙이 아니라 용도 구분만 제공한다.
    /// </summary>
    public enum OfficialSimUsageKind
    {
        /// <summary>검증 실패·기록 누락·관측 요구 미충족. 어떤 통계에도 쓸 수 없다.</summary>
        Rejected = 0,
        /// <summary>전체 런 범위로 실행해 승리·패배·기권으로 끝난 결과. 전체 런 승률의 유일한 입력이다.</summary>
        FullRun = 1,
        /// <summary>제한 범위(한 전투·지정 층까지) 런이 정상으로 끝난 결과. 전체 런 승률에 넣지 않는다.</summary>
        ScopedRun = 2,
        /// <summary>단독 전투 결과. 전체 런 승률에 넣지 않는다.</summary>
        StandaloneBattle = 3,
        /// <summary>안전 한도로 멈춘 기술적 미완료. 정상 완료가 아니며 미완료 분석에만 쓴다.</summary>
        TechnicalIncompletion = 4,
        /// <summary>실행 오류 진단용 결과.</summary>
        ErrorDiagnostic = 5,
        /// <summary>불법 명령 진단용 결과.</summary>
        IllegalCommandDiagnostic = 6
    }

    /// <summary>시뮬레이션 결과 비교 모드 (PM-F03-03: 정상 재현성 vs 오류 진단 분리).</summary>
    public enum OfficialSimComparisonMode
    {
        NormalReproducibility = 0,
        Diagnostic = 1
    }

    /// <summary>단일 이벤트 로그 또는 경계 기록의 독립 유효성 검증 결과 (EXEC-03 계층 A).</summary>
    public sealed class OfficialRecordValidationResult
    {
        public OfficialRecordValidationStatus Status { get; }
        public bool IsValid => Status == OfficialRecordValidationStatus.Valid;
        public bool IsComparable { get; }
        public IReadOnlyList<string> Issues { get; }

        public OfficialRecordValidationResult(
            OfficialRecordValidationStatus status,
            bool isComparable,
            IEnumerable<string> issues)
        {
            Status = status;
            IsComparable = isComparable;
            Issues = OfficialSimFreeze.List(issues);
        }
    }

    /// <summary>
    /// 단일 <see cref="OfficialSimResult"/> 전체의 독립 유효성 검증 결과 (계층 A/C, EXEC-03 + EXEC-04 + EXEC-05 PM-F04-01~03).
    /// <see cref="IsValid"/>는 정상 종료 실행의 구조적·의미적 유효성이 모두 충족될 때만 true이며,
    /// 오류·불법 명령·비종료 상태·권위 원본 불일치는 절대 true가 되지 않는다.
    /// <see cref="IsFullRunVictory"/>는 전체 런 공식 최종 승리(<c>F5-N9</c> 완료 + <c>SettlementPending</c> + 정상 유효)일 때만 true이며,
    /// 단독 전투 승리는 <see cref="IsStandaloneBattleVictory"/>로 엄격히 분리된다.
    /// <see cref="IsNormalStatsEligible"/>은 정상 유효 결과라는 필요조건만 뜻한다. 기술적 미완료와 단독 전투도 참이므로,
    /// 어떤 통계에 넣을지는 반드시 <see cref="UsageKind"/>로 구분한다 (EXEC-06 §22).
    /// </summary>
    public sealed class OfficialSimValidationResult
    {
        public OfficialRecordValidationStatus Status { get; }
        public OfficialSimTerminationKind TerminationKind { get; }
        public bool IsValid => Status == OfficialRecordValidationStatus.Valid && IsNormalExecution;
        public bool IsNormalExecution { get; }
        public bool IsStructurallyValid { get; }
        public bool IsFullRunVictory { get; }
        public bool IsStandaloneBattleVictory { get; }
        public bool IsNormalStatsEligible => IsValid && IsNormalExecution && IsStructurallyValid;
        /// <summary>검증을 통과한 결과의 활용 용도. 통과하지 못하면 <see cref="OfficialSimUsageKind.Rejected"/>.</summary>
        public OfficialSimUsageKind UsageKind { get; }
        public bool IsRecordingActive { get; }
        public bool IsComparable { get; }
        public IReadOnlyList<string> Issues { get; }

        public OfficialSimValidationResult(
            OfficialRecordValidationStatus status,
            OfficialSimTerminationKind terminationKind,
            bool isNormalExecution,
            bool isStructurallyValid,
            bool isRecordingActive,
            bool isComparable,
            IEnumerable<string> issues,
            bool isFullRunVictory = false,
            bool isStandaloneBattleVictory = false,
            OfficialSimUsageKind usageKind = OfficialSimUsageKind.Rejected)
        {
            Status = status;
            TerminationKind = terminationKind;
            IsNormalExecution = isNormalExecution;
            IsStructurallyValid = isStructurallyValid;
            IsRecordingActive = isRecordingActive;
            IsComparable = isComparable;
            Issues = OfficialSimFreeze.List(issues);
            UsageKind = isStructurallyValid ? usageKind : OfficialSimUsageKind.Rejected;
            bool normalValid = status == OfficialRecordValidationStatus.Valid && isNormalExecution && isStructurallyValid;
            IsFullRunVictory = normalValid && terminationKind == OfficialSimTerminationKind.NormalVictory && isFullRunVictory && !isStandaloneBattleVictory;
            IsStandaloneBattleVictory = normalValid && terminationKind == OfficialSimTerminationKind.NormalVictory && isStandaloneBattleVictory && !isFullRunVictory;
        }
    }

    /// <summary>
    /// 두 <see cref="OfficialSimResult"/>의 계층 A(독립 유효성) + 계층 B(결정적 일치) + 계층 C(진단 분리) 통합 비교 결과 (EXEC-03 + EXEC-04 PM-F03-03).
    /// <see cref="IsEquivalent"/> 및 <see cref="IsNormalReproducibilityPass"/>는 정상 재현성 모드에서 양측이 정상 유효 실행이고
    /// 불일치가 0건일 때만 true다. 오류·불법 명령의 진단 비교 동등성은 <see cref="IsDiagnosticEquivalent"/>로만 보고한다.
    /// </summary>
    public sealed class OfficialSimComparisonResult
    {
        public OfficialSimComparisonMode Mode { get; }
        public bool IsComparable { get; }
        public bool IsNormalReproducibilityPass { get; }
        public bool IsDiagnosticEquivalent { get; }
        public bool IsEquivalent => IsNormalReproducibilityPass;
        public OfficialSimValidationResult ValidationA { get; }
        public OfficialSimValidationResult ValidationB { get; }
        public IReadOnlyList<string> Differences { get; }

        public OfficialSimComparisonResult(
            OfficialSimComparisonMode mode,
            bool isComparable,
            bool isNormalReproducibilityPass,
            bool isDiagnosticEquivalent,
            OfficialSimValidationResult validationA,
            OfficialSimValidationResult validationB,
            IEnumerable<string> differences)
        {
            Mode = mode;
            IsComparable = isComparable;
            IsNormalReproducibilityPass = isComparable && mode == OfficialSimComparisonMode.NormalReproducibility && isNormalReproducibilityPass;
            IsDiagnosticEquivalent = isComparable && isDiagnosticEquivalent;
            ValidationA = validationA;
            ValidationB = validationB;
            Differences = OfficialSimFreeze.List(differences);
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
