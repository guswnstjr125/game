using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>공식 적·보스·인카운터 전투 데이터를 런타임으로 바꾸지 못했다 (IMP-087 RT-STEP-01). 레거시 데이터로 대체하지 않는다.</summary>
    public sealed class OfficialCombatDataException : Exception
    {
        public string Table { get; }
        public string RecordId { get; }
        public string Field { get; }

        public OfficialCombatDataException(string table, string recordId, string field, string reason)
            : base($"{table}/{recordId}.{field}: {reason}")
        {
            Table = table;
            RecordId = recordId;
            Field = field;
        }
    }

    public enum OfficialEnemyKind { Normal, Elite, Boss }

    public enum OfficialEncounterKind { Normal, Elite, Boss }

    /// <summary>공식 `EffectDef`의 대상 범위 (`RD-18` §6.12·§6.13).</summary>
    public enum OfficialEffectTargetScope
    {
        /// <summary>직접 공격 대상이 아군 몬스터일 때만 (`AttackTargetMonster`).</summary>
        AttackTargetMonster,
        /// <summary>직접 공격 대상 (아군 몬스터·플레이어, `DirectAttackTarget`).</summary>
        DirectAttackTarget
    }

    /// <summary>직접 공격에 붙는 공식 부가 효과 (`EFF.ENE.*`, `EFF.BOSS.B2_POISON`). 실행은 <see cref="OfficialCombatSession"/>.</summary>
    public sealed class OfficialAttackEffect
    {
        public string EffectId { get; }
        public StatusType Status { get; }
        public int Amount { get; }
        public OfficialEffectTargetScope TargetScope { get; }
        /// <summary>`FirstAttackOfAction`: 그 행동의 첫 공격에만.</summary>
        public bool FirstAttackOfActionOnly { get; }
        /// <summary>`SurvivingTargetOnly`: 공격 뒤 살아 있는 대상에만.</summary>
        public bool SurvivingTargetOnly { get; }
        /// <summary>`ActualVulnerableDurationIncrease`: 실제 기간 증가만 성공.</summary>
        public bool RequiresActualDurationIncrease { get; }
        /// <summary>전투당 성공 한도 (`limitScope: Combat`). 없으면 0.</summary>
        public int CombatSuccessLimit { get; }
        /// <summary>성공 시 후보로 기록하는 층 디버프 (`floorEffectId`). 없으면 null.</summary>
        public OfficialFloorEffect FloorEffect { get; }

        internal OfficialAttackEffect(string effectId, StatusType status, int amount, OfficialEffectTargetScope scope,
            bool firstAttackOnly, bool survivingOnly, bool actualIncrease, int combatLimit, OfficialFloorEffect floorEffect)
        {
            EffectId = effectId;
            Status = status;
            Amount = amount;
            TargetScope = scope;
            FirstAttackOfActionOnly = firstAttackOnly;
            SurvivingTargetOnly = survivingOnly;
            RequiresActualDurationIncrease = actualIncrease;
            CombatSuccessLimit = combatLimit;
            FloorEffect = floorEffect;
        }
    }

    /// <summary>공식 `FloorEffectDef` 층 디버프 (`FD.CRUSADE_PRESSURE`). 효과는 등록 HandlerId가 정한다.</summary>
    public sealed class OfficialFloorEffect
    {
        public string Id { get; }
        public string HandlerId { get; }
        public FloorDebuffEffectKind EffectKind { get; }
        public int Value { get; }
        /// <summary>획득 전투에는 효과를 주지 않고 다음 전투부터 적용 (`RD-10` D02 성전 압박 예외).</summary>
        public bool AppliesFromNextBattle { get; }

        internal OfficialFloorEffect(string id, string handlerId, FloorDebuffEffectKind kind, int value, bool fromNextBattle)
        {
            Id = id;
            HandlerId = handlerId;
            EffectKind = kind;
            Value = value;
            AppliesFromNextBattle = fromNextBattle;
        }
    }

    /// <summary>공식 `EnemyDef` (일반·정예·보스, `RD-16` §3·§4·§7, `RD-18` §6.12·§6.13).</summary>
    public sealed class OfficialEnemyDef
    {
        public string Id { get; }
        public OfficialEnemyKind Kind { get; }
        public int Floor { get; }
        public int Hp { get; }
        public int Atk { get; }
        public int Def { get; }
        /// <summary>기본 공격 계약의 공격 횟수 (`attackCount`). 보스는 1.</summary>
        public int AttackCount { get; }
        /// <summary>공식 방어형 도발 (`taunt: Defensive`).</summary>
        public bool DefensiveTaunt { get; }
        /// <summary>직접 공격 부가 효과. 없으면 null.</summary>
        public OfficialAttackEffect AttackEffect { get; }
        public int? CombatSpawnLimit { get; }
        public int? FieldConcurrentLimit { get; }
        /// <summary>정예 추가 소환 (`summonEnemyId`). 없으면 null.</summary>
        public string SummonEnemyId { get; }
        public int SummonCount { get; }
        public int SummonCombatLimit { get; }
        /// <summary>정예 저주 생성 (`curseEffectId` → CreateBattleCurse). 없으면 null.</summary>
        public OfficialCurseSpec Curse { get; }
        public int CurseActionStep { get; }

        internal OfficialEnemyDef(string id, OfficialEnemyKind kind, int floor, int hp, int atk, int def, int attackCount, bool taunt,
            OfficialAttackEffect effect, int? spawnLimit, int? concurrentLimit, string summonId, int summonCount, int summonLimit,
            OfficialCurseSpec curse, int curseStep)
        {
            Id = id;
            Kind = kind;
            Floor = floor;
            Hp = hp;
            Atk = atk;
            Def = def;
            AttackCount = attackCount;
            DefensiveTaunt = taunt;
            AttackEffect = effect;
            CombatSpawnLimit = spawnLimit;
            FieldConcurrentLimit = concurrentLimit;
            SummonEnemyId = summonId;
            SummonCount = summonCount;
            SummonCombatLimit = summonLimit;
            Curse = curse;
            CurseActionStep = curseStep;
        }
    }

    /// <summary>공식 전투 저주 생성 (`CreateBattleCurse`, `RD-16` §10). 카드 정의는 공식 `CardDef`에서 만든다.</summary>
    public sealed class OfficialCurseSpec
    {
        public string HandlerId { get; }
        public string CardId { get; }
        public int CreateCount { get; }
        /// <summary>목적지. 공식 값은 버린 더미뿐이다 (`DiscardPile`).</summary>
        public CardZone Destination { get; }
        /// <summary>한 전투의 생성 안전 상한 (`curseBattleSafetyCap`, RD-16 §10의 3).</summary>
        public int BattleSafetyCap { get; }
        public CardDefinition Card { get; }

        internal OfficialCurseSpec(string handlerId, string cardId, int count, CardZone destination, int cap, CardDefinition card)
        {
            HandlerId = handlerId;
            CardId = cardId;
            CreateCount = count;
            Destination = destination;
            BattleSafetyCap = cap;
            Card = card;
        }
    }

    /// <summary>공식 `EncounterDef` (`RD-16` §5, `RD-18` §6.14). 순서·중복·빈 대기열을 그대로 보존한다.</summary>
    public sealed class OfficialEncounterDef
    {
        public string Id { get; }
        public OfficialEncounterKind Kind { get; }
        public int Floor { get; }
        /// <summary>초기 활성 (`enemyIds`). 보스전은 [0]이 본체.</summary>
        public IReadOnlyList<string> EnemyIds { get; }
        /// <summary>초기 대기열 (`queueEnemyIds`).</summary>
        public IReadOnlyList<string> QueueEnemyIds { get; }

        internal OfficialEncounterDef(string id, OfficialEncounterKind kind, int floor, IList<string> enemyIds, IList<string> queue)
        {
            Id = id;
            Kind = kind;
            Floor = floor;
            EnemyIds = new ReadOnlyCollection<string>(enemyIds);
            QueueEnemyIds = new ReadOnlyCollection<string>(queue);
        }
    }

    /// <summary>공식 보스 단계 종류 (`steps[*].stepKind`, `RD-18` §6.15 변환표).</summary>
    public enum OfficialBossStepKind
    {
        BasicAttack,
        DirectAttackWithEffect,
        Summon,
        CreateCurse,
        ExecuteAttack,
        PhaseAoE
    }

    /// <summary>공식 보스 패턴 한 단계 (`BossPatternDef.steps[*]`).</summary>
    public sealed class OfficialBossStep
    {
        public int Step { get; }
        public OfficialBossStepKind Kind { get; }
        public string ActionClass { get; }
        public string RangeType { get; }
        public string HandlerId { get; }
        public OfficialAttackEffect AttackEffect { get; }
        public int AreaDamage { get; }
        public string SpawnEnemyId { get; }
        public int SpawnCount { get; }
        public int SpawnCombatLimit { get; }
        public OfficialCurseSpec Curse { get; }
        public int ExecuteThresholdNum { get; }
        public int ExecuteThresholdDen { get; }
        public int RequiredPhase { get; }
        public bool DiscardIfPhasePassed { get; }

        internal OfficialBossStep(int step, OfficialBossStepKind kind, string actionClass, string rangeType, string handlerId,
            OfficialAttackEffect effect, int areaDamage, string spawnId, int spawnCount, int spawnLimit, OfficialCurseSpec curse,
            int executeNum, int executeDen, int requiredPhase, bool discard)
        {
            Step = step;
            Kind = kind;
            ActionClass = actionClass;
            RangeType = rangeType;
            HandlerId = handlerId;
            AttackEffect = effect;
            AreaDamage = areaDamage;
            SpawnEnemyId = spawnId;
            SpawnCount = spawnCount;
            SpawnCombatLimit = spawnLimit;
            Curse = curse;
            ExecuteThresholdNum = executeNum;
            ExecuteThresholdDen = executeDen;
            RequiredPhase = requiredPhase;
            DiscardIfPhasePassed = discard;
        }
    }

    public enum OfficialBossPhaseMode { SinglePhase, TwoPhase }

    /// <summary>공식 `BossPatternDef` (`RD-16` §7~§9, `RD-18` §6.13·§6.15).</summary>
    public sealed class OfficialBossPattern
    {
        public string Id { get; }
        public string BossId { get; }
        public IReadOnlyList<OfficialBossStep> Steps { get; }
        public OfficialBossPhaseMode PhaseMode { get; }
        public int PhaseTransitionCount { get; }
        public int PhaseTransitionHpThreshold { get; }
        public string PhaseHandlerId { get; }
        /// <summary>페이즈 2 광역 피해 (`phase2EffectId`의 amount). 단일 페이즈는 0.</summary>
        public int Phase2AreaDamage { get; }
        public string Phase2ReplacePolicy { get; }

        internal OfficialBossPattern(string id, string bossId, IList<OfficialBossStep> steps, OfficialBossPhaseMode mode,
            int transitionCount, int threshold, string phaseHandler, int phase2Damage, string replacePolicy)
        {
            Id = id;
            BossId = bossId;
            Steps = new ReadOnlyCollection<OfficialBossStep>(steps);
            PhaseMode = mode;
            PhaseTransitionCount = transitionCount;
            PhaseTransitionHpThreshold = threshold;
            PhaseHandlerId = phaseHandler;
            Phase2AreaDamage = phase2Damage;
            Phase2ReplacePolicy = replacePolicy;
        }
    }

    /// <summary>
    /// 검증된 <see cref="OfficialCatalog"/>의 적 25종·인카운터 25종·보스 패턴 5종을 공식 전투 런타임 값으로 바꾼다
    /// (IMP-087 RT-STEP-01, `RD-18` §6.15 DR-09). 공식 필드만 읽고 표시명·Note·ID 접두사로 행동을 추론하지 않는다.
    /// 누락·잘못된 참조·미지원 종류·미등록 HandlerId는 <see cref="OfficialCombatDataException"/>으로 실패하고 레거시로 대체하지 않는다.
    /// </summary>
    public sealed class OfficialCombatCatalog
    {
        /// <summary>IMP-087이 실행을 등록한 HandlerId (적·보스·층 디버프 경로). 승인 HandlerId 목록 밖은 등록하지 않는다.</summary>
        public static readonly IReadOnlyList<string> RegisteredHandlerIds =
            new ReadOnlyCollection<string>(new[] { "BossPhase", "CreateBattleCurse", "CrusadePressure", "Execute" });

        private readonly Dictionary<string, OfficialEnemyDef> _enemies;
        private readonly Dictionary<string, OfficialEncounterDef> _encounters;
        private readonly Dictionary<string, OfficialBossPattern> _bossPatterns;

        public IReadOnlyList<OfficialEnemyDef> Enemies { get; }
        public IReadOnlyList<OfficialEncounterDef> Encounters { get; }
        public IReadOnlyList<OfficialBossPattern> BossPatterns { get; }

        private OfficialCombatCatalog(List<OfficialEnemyDef> enemies, List<OfficialEncounterDef> encounters, List<OfficialBossPattern> patterns)
        {
            Enemies = new ReadOnlyCollection<OfficialEnemyDef>(enemies);
            Encounters = new ReadOnlyCollection<OfficialEncounterDef>(encounters);
            BossPatterns = new ReadOnlyCollection<OfficialBossPattern>(patterns);
            _enemies = enemies.ToDictionary(e => e.Id, StringComparer.Ordinal);
            _encounters = encounters.ToDictionary(e => e.Id, StringComparer.Ordinal);
            _bossPatterns = patterns.ToDictionary(p => p.BossId, StringComparer.Ordinal);
        }

        public OfficialEnemyDef Enemy(string id) =>
            id != null && _enemies.TryGetValue(id, out var e) ? e
                : throw new OfficialCombatDataException(SchemaTableNames.EnemyDef, id ?? "null", "id", "미등록 공식 적 ID입니다.");

        public bool TryGetEnemy(string id, out OfficialEnemyDef def)
        {
            def = null;
            return id != null && _enemies.TryGetValue(id, out def);
        }

        public OfficialEncounterDef Encounter(string id) =>
            id != null && _encounters.TryGetValue(id, out var e) ? e
                : throw new OfficialCombatDataException(SchemaTableNames.EncounterDef, id ?? "null", "id", "미등록 공식 인카운터 ID입니다.");

        public OfficialBossPattern BossPatternOf(string bossId) =>
            bossId != null && _bossPatterns.TryGetValue(bossId, out var p) ? p
                : throw new OfficialCombatDataException(SchemaTableNames.BossPatternDef, bossId ?? "null", "bossId", "보스 패턴이 없는 공식 보스입니다.");

        /// <summary>공식 카탈로그를 변환한다. 실패하면 예외이며 부분 결과를 돌려주지 않는다.</summary>
        public static OfficialCombatCatalog Create(OfficialCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var schema = catalog.Schema;
            var effects = Index(schema.RowsOf(SchemaTableNames.EffectDef), SchemaTableNames.EffectDef);
            var floorEffects = Index(schema.RowsOf(SchemaTableNames.FloorEffectDef), SchemaTableNames.FloorEffectDef);
            var statuses = Index(schema.RowsOf(SchemaTableNames.StatusDef), SchemaTableNames.StatusDef);
            var cards = Index(schema.RowsOf(SchemaTableNames.CardDef), SchemaTableNames.CardDef);
            var reader = new Reader(effects, floorEffects, statuses, cards);

            var enemyRows = schema.RowsOf(SchemaTableNames.EnemyDef).Where(r => IsOfficialEnemy(r.Str("kind"))).ToList();
            var enemies = enemyRows.Select(reader.Enemy).ToList();
            var enemyIds = new HashSet<string>(enemies.Select(e => e.Id), StringComparer.Ordinal);

            var patterns = schema.RowsOf(SchemaTableNames.BossPatternDef)
                .Where(r => r.Str("kind") == "OfficialCycle")
                .Select(r => reader.Pattern(r, enemies)).ToList();
            foreach (var boss in enemies.Where(e => e.Kind == OfficialEnemyKind.Boss))
                if (patterns.Count(p => p.BossId == boss.Id) != 1)
                    throw new OfficialCombatDataException(SchemaTableNames.BossPatternDef, boss.Id, "bossId", "공식 보스마다 패턴이 정확히 1개여야 합니다.");

            var encounters = schema.RowsOf(SchemaTableNames.EncounterDef).Select(r => reader.Encounter(r, enemies)).ToList();
            foreach (var e in enemies)
            {
                if (e.SummonEnemyId != null && !enemyIds.Contains(e.SummonEnemyId))
                    throw new OfficialCombatDataException(SchemaTableNames.EnemyDef, e.Id, "summonEnemyId", $"미등록 소환 적 '{e.SummonEnemyId}'.");
            }
            foreach (var pattern in patterns)
            {
                foreach (var step in pattern.Steps)
                {
                    if (step.SpawnEnemyId != null && !enemyIds.Contains(step.SpawnEnemyId))
                        throw new OfficialCombatDataException(SchemaTableNames.BossPatternDef, pattern.Id,
                            $"steps[{step.Step - 1}].spawnEnemyId", $"미등록 소환 적 '{step.SpawnEnemyId}'.");
                }
            }
            return new OfficialCombatCatalog(enemies, encounters, patterns);
        }

        private static bool IsOfficialEnemy(string kind) => kind == "Normal" || kind == "Elite" || kind == "Boss";

        private static Dictionary<string, DataRow> Index(IReadOnlyList<DataRow> rows, string table)
        {
            var map = new Dictionary<string, DataRow>(StringComparer.Ordinal);
            foreach (var r in rows) map[r.Str("id")] = r;
            return map;
        }

        // ---------- 원시 값 읽기 (암묵 변환 없음) ----------

        internal static bool TryInt(object raw, out int value)
        {
            value = 0;
            switch (raw)
            {
                case int i: value = i; return true;
                case long l when l >= int.MinValue && l <= int.MaxValue: value = (int)l; return true;
                case double d when Math.Abs(d - Math.Round(d)) < 1e-9 && d >= int.MinValue && d <= int.MaxValue:
                    value = (int)Math.Round(d); return true;
                default: return false;
            }
        }

        private sealed class Reader
        {
            private readonly Dictionary<string, DataRow> _effects;
            private readonly Dictionary<string, DataRow> _floorEffects;
            private readonly Dictionary<string, DataRow> _statuses;
            private readonly Dictionary<string, DataRow> _cards;
            private readonly Dictionary<string, CardDefinition> _curseCards = new Dictionary<string, CardDefinition>(StringComparer.Ordinal);

            public Reader(Dictionary<string, DataRow> effects, Dictionary<string, DataRow> floorEffects,
                Dictionary<string, DataRow> statuses, Dictionary<string, DataRow> cards)
            {
                _effects = effects;
                _floorEffects = floorEffects;
                _statuses = statuses;
                _cards = cards;
            }

            private static string Opt(IReadOnlyDictionary<string, object> o, string f) =>
                o.TryGetValue(f, out var v) && v is string s && s.Length > 0 ? s : null;

            private static string Opt(DataRow r, string f) => r.TryGetRaw(f, out var v) && v is string s && s.Length > 0 ? s : null;

            private static int? OptInt(DataRow r, string table, string f)
            {
                if (!r.TryGetRaw(f, out var v) || v == null) return null;
                if (!TryInt(v, out int i)) throw new OfficialCombatDataException(table, r.Str("id"), f, "정수가 아닙니다.");
                return i;
            }

            private static int ReqInt(DataRow r, string table, string f) =>
                OptInt(r, table, f) ?? throw new OfficialCombatDataException(table, r.Str("id"), f, "필수 정수 필드가 없습니다.");

            private static int? OptInt(IReadOnlyDictionary<string, object> o, string table, string id, string f)
            {
                if (!o.TryGetValue(f, out var v) || v == null) return null;
                if (!TryInt(v, out int i)) throw new OfficialCombatDataException(table, id, f, "정수가 아닙니다.");
                return i;
            }

            private static void RequireHandler(string table, string id, string field, string handlerId)
            {
                if (!DataSchemaValidator.IsApprovedHandlerId(handlerId))
                    throw new OfficialCombatDataException(table, id, field, $"승인되지 않은 HandlerId '{handlerId}'.");
                if (!RegisteredHandlerIds.Contains(handlerId))
                    throw new OfficialCombatDataException(table, id, field, $"실행이 등록되지 않은 HandlerId '{handlerId}'.");
            }

            public OfficialEnemyDef Enemy(DataRow r)
            {
                const string T = SchemaTableNames.EnemyDef;
                string id = r.Str("id");
                var kind = (OfficialEnemyKind)Enum.Parse(typeof(OfficialEnemyKind), r.Str("kind"));
                int floor = ReqInt(r, T, "floor"), hp = ReqInt(r, T, "hp"), atk = ReqInt(r, T, "atk"), def = ReqInt(r, T, "def");
                if (hp <= 0 || atk < 0 || def < 0) throw new OfficialCombatDataException(T, id, "hp", "능력치가 올바르지 않습니다.");
                int attackCount = 1;
                if (kind != OfficialEnemyKind.Boss)
                {
                    string actionClass = Opt(r, "actionClass");
                    if (actionClass != "DirectAttack")
                        throw new OfficialCombatDataException(T, id, "actionClass", $"미지원 공식 행동 종류 '{actionClass ?? "<missing>"}'.");
                    attackCount = ReqInt(r, T, "attackCount");
                    if (attackCount < 1) throw new OfficialCombatDataException(T, id, "attackCount", "1 이상이어야 합니다.");
                }
                string taunt = Opt(r, "taunt");
                if (taunt != null && taunt != "Defensive")
                    throw new OfficialCombatDataException(T, id, "taunt", $"미지원 도발 종류 '{taunt}'.");
                string effectId = Opt(r, "effectId");
                var effect = effectId == null ? null : AttackEffect(T, id, "effectId", effectId);

                string summonId = Opt(r, "summonEnemyId");
                int summonCount = 0, summonLimit = 0;
                if (summonId != null)
                {
                    summonCount = ReqInt(r, T, "summonCount");
                    summonLimit = ReqInt(r, T, "summonCombatLimit");
                    if (summonCount < 1 || summonLimit < 1)
                        throw new OfficialCombatDataException(T, id, "summonCount", "소환 수·전투당 한도는 1 이상이어야 합니다.");
                }
                OfficialCurseSpec curse = null;
                int curseStep = 0;
                string curseHandler = Opt(r, "curseEffectId");
                if (curseHandler != null)
                {
                    RequireHandler(T, id, "curseEffectId", curseHandler);
                    if (curseHandler != "CreateBattleCurse")
                        throw new OfficialCombatDataException(T, id, "curseEffectId", $"미지원 저주 Handler '{curseHandler}'.");
                    string cardId = Opt(r, "curseCardId") ?? throw new OfficialCombatDataException(T, id, "curseCardId", "저주 카드가 없습니다.");
                    curse = new OfficialCurseSpec(curseHandler, cardId, ReqInt(r, T, "curseCount"), CardZone.DiscardPile,
                        BattleCurseSafetyCap, CurseCard(T, id, "curseCardId", cardId));
                    curseStep = ReqInt(r, T, "curseActionStep");
                    if (curseStep < 2) throw new OfficialCombatDataException(T, id, "curseActionStep", "저주 단계는 소환 단계(1) 뒤여야 합니다.");
                }
                return new OfficialEnemyDef(id, kind, floor, hp, atk, def, attackCount, taunt == "Defensive", effect,
                    OptInt(r, T, "combatSpawnLimit"), OptInt(r, T, "fieldConcurrentLimit"), summonId, summonCount, summonLimit, curse, curseStep);
            }

            /// <summary>RD-16 §10: 정예 저주 생성의 한 전투 안전 상한. 보스는 `curseBattleSafetyCap` 필드가 같은 값(3)을 공급한다.</summary>
            private const int BattleCurseSafetyCap = 3;

            private CardDefinition CurseCard(string table, string ownerId, string field, string cardId)
            {
                if (_curseCards.TryGetValue(cardId, out var cached)) return cached;
                if (!_cards.TryGetValue(cardId, out var row))
                    throw new OfficialCombatDataException(table, ownerId, field, $"공식 CardDef '{cardId}'가 없습니다.");
                if (row.Str("kind") != "Curse")
                    throw new OfficialCombatDataException(table, ownerId, field, $"'{cardId}'는 저주 카드가 아닙니다.");
                int cost = OptInt(row, SchemaTableNames.CardDef, "cost") ?? throw new OfficialCombatDataException(SchemaTableNames.CardDef, cardId, "cost", "비용이 없습니다.");
                bool Flag(string f) => row.TryGetRaw(f, out var v) && v is bool b && b;
                var def = new CardDefinition { Id = cardId, Type = CardType.Curse, Cost = cost, Exhaust = Flag("exhaust"), Ethereal = Flag("ethereal"), Class = "CUR" };
                _curseCards[cardId] = def;
                return def;
            }

            private OfficialAttackEffect AttackEffect(string table, string ownerId, string field, string effectId)
            {
                if (!_effects.TryGetValue(effectId, out var e))
                    throw new OfficialCombatDataException(table, ownerId, field, $"공식 EffectDef '{effectId}'가 없습니다.");
                const string ET = SchemaTableNames.EffectDef;
                if (e.Str("kind") != "ApplyStatus")
                    throw new OfficialCombatDataException(ET, effectId, "kind", $"직접 공격 부가 효과로 미지원인 종류 '{e.Str("kind")}'.");
                if (e.Str("triggerEvent") != "OnOwnDirectAttack")
                    throw new OfficialCombatDataException(ET, effectId, "triggerEvent", "직접 공격 부가 효과는 OnOwnDirectAttack이어야 합니다.");
                string statusId = e.Str("statusId");
                if (!_statuses.TryGetValue(statusId, out var statusRow))
                    throw new OfficialCombatDataException(ET, effectId, "statusId", $"공식 StatusDef '{statusId}'가 없습니다.");
                if (!Enum.TryParse(statusRow.Str("kind"), out StatusType status))
                    throw new OfficialCombatDataException(SchemaTableNames.StatusDef, statusId, "kind", $"미지원 상태 종류 '{statusRow.Str("kind")}'.");
                int amount = ReqInt(e, ET, "amount");
                OfficialEffectTargetScope scope;
                switch (e.Str("targetScope"))
                {
                    case "AttackTargetMonster": scope = OfficialEffectTargetScope.AttackTargetMonster; break;
                    case "DirectAttackTarget": scope = OfficialEffectTargetScope.DirectAttackTarget; break;
                    default: throw new OfficialCombatDataException(ET, effectId, "targetScope", $"미지원 대상 범위 '{e.Str("targetScope")}'.");
                }
                string filter = Opt(e, "sourceFilter");
                if (filter != null && filter != "FirstAttackOfAction" && filter != "SurvivingTargetOnly")
                    throw new OfficialCombatDataException(ET, effectId, "sourceFilter", $"미지원 출처 필터 '{filter}'.");
                string successRule = Opt(e, "successRule");
                if (successRule != null && successRule != "ActualVulnerableDurationIncrease")
                    throw new OfficialCombatDataException(ET, effectId, "successRule", $"미지원 성공 규칙 '{successRule}'.");
                if (successRule != null && status != StatusType.Vulnerable)
                    throw new OfficialCombatDataException(ET, effectId, "successRule", "실제 Vulnerable 기간 증가 규칙은 Vulnerable 효과에만 쓴다.");
                string limitScope = Opt(e, "limitScope");
                if (limitScope != null && limitScope != "Combat")
                    throw new OfficialCombatDataException(ET, effectId, "limitScope", $"미지원 한도 범위 '{limitScope}'.");
                int limit = limitScope == null ? 0 : ReqInt(e, ET, "limitCount");
                OfficialFloorEffect floor = null;
                string floorId = Opt(e, "floorEffectId");
                if (floorId != null) floor = FloorEffect(ET, effectId, floorId);
                return new OfficialAttackEffect(effectId, status, amount, scope, filter == "FirstAttackOfAction", filter == "SurvivingTargetOnly",
                    successRule != null, limit, floor);
            }

            private OfficialFloorEffect FloorEffect(string table, string ownerId, string floorId)
            {
                if (!_floorEffects.TryGetValue(floorId, out var f))
                    throw new OfficialCombatDataException(table, ownerId, "floorEffectId", $"공식 FloorEffectDef '{floorId}'가 없습니다.");
                string handler = f.Str("effectId");
                RequireHandler(SchemaTableNames.FloorEffectDef, floorId, "effectId", handler);
                // CrusadePressure: 다음 전투부터 그 층 전투 시작에 플레이어 Vulnerable 1라운드 1회 (`RD-16` §11, `RD-10` D02 예외).
                if (handler != "CrusadePressure")
                    throw new OfficialCombatDataException(SchemaTableNames.FloorEffectDef, floorId, "effectId", $"미지원 층 디버프 Handler '{handler}'.");
                return new OfficialFloorEffect(floorId, handler, FloorDebuffEffectKind.BattleStartPlayerVulnerable, 1, fromNextBattle: true);
            }

            private int AreaDamage(string table, string ownerId, string field, string effectId)
            {
                if (!_effects.TryGetValue(effectId, out var e))
                    throw new OfficialCombatDataException(table, ownerId, field, $"공식 EffectDef '{effectId}'가 없습니다.");
                const string ET = SchemaTableNames.EffectDef;
                if (e.Str("kind") != "Damage" || e.Str("triggerEvent") != "BossPhaseAoEAction"
                    || e.Str("targetScope") != "LivingAlliesAndPlayerInSpawnOrder" || e.Str("sourceFilter") != "EnemyAreaDamageNoCounter")
                    throw new OfficialCombatDataException(ET, effectId, "kind", "보스 광역 효과는 반격 없는 전체 광역 Damage여야 합니다.");
                int amount = ReqInt(e, ET, "amount");
                if (amount <= 0) throw new OfficialCombatDataException(ET, effectId, "amount", "광역 피해는 1 이상이어야 합니다.");
                return amount;
            }

            public OfficialBossPattern Pattern(DataRow r, List<OfficialEnemyDef> enemies)
            {
                const string T = SchemaTableNames.BossPatternDef;
                string id = r.Str("id");
                string bossId = r.Str("bossId");
                var boss = enemies.FirstOrDefault(e => e.Id == bossId);
                if (boss == null || boss.Kind != OfficialEnemyKind.Boss)
                    throw new OfficialCombatDataException(T, id, "bossId", $"'{bossId}'는 공식 보스가 아닙니다.");
                if (r.Str("postStepsRepeat") != "BasicAttack")
                    throw new OfficialCombatDataException(T, id, "postStepsRepeat", $"미지원 이후 반복 '{r.Str("postStepsRepeat")}'.");
                if (r.Str("recoveryRule") != "UndoOnZeroExecution")
                    throw new OfficialCombatDataException(T, id, "recoveryRule", $"미지원 복구 규칙 '{r.Str("recoveryRule")}'.");
                OfficialBossPhaseMode mode;
                switch (r.Str("phaseMode"))
                {
                    case "SinglePhase": mode = OfficialBossPhaseMode.SinglePhase; break;
                    case "TwoPhase": mode = OfficialBossPhaseMode.TwoPhase; break;
                    default: throw new OfficialCombatDataException(T, id, "phaseMode", $"보스 모드를 알 수 없습니다: '{r.Str("phaseMode")}'.");
                }
                int transitions = 0, threshold = 0, phase2Damage = 0;
                string phaseHandler = null, replacePolicy = null;
                if (mode == OfficialBossPhaseMode.TwoPhase)
                {
                    transitions = ReqInt(r, T, "phaseTransitionCount");
                    threshold = ReqInt(r, T, "phaseTransitionHpThreshold");
                    phaseHandler = Opt(r, "phaseHandlerId") ?? throw new OfficialCombatDataException(T, id, "phaseHandlerId", "TwoPhase는 페이즈 Handler가 필수입니다.");
                    RequireHandler(T, id, "phaseHandlerId", phaseHandler);
                    if (phaseHandler != "BossPhase") throw new OfficialCombatDataException(T, id, "phaseHandlerId", $"미지원 페이즈 Handler '{phaseHandler}'.");
                    if (r.Str("phase2ActionClass") != "AllAoE" || r.Str("phase2RangeType") != "AllAoE")
                        throw new OfficialCombatDataException(T, id, "phase2ActionClass", "페이즈 2 행동은 전체 광역이어야 합니다.");
                    replacePolicy = r.Str("phase2ReplacePolicy");
                    if (replacePolicy != "NextBasicAttackKeepAfterFixedSteps")
                        throw new OfficialCombatDataException(T, id, "phase2ReplacePolicy", $"미지원 대체 정책 '{replacePolicy}'.");
                    phase2Damage = AreaDamage(T, id, "phase2EffectId", r.Str("phase2EffectId"));
                    if (transitions != 1 || threshold <= 0 || threshold >= boss.Hp)
                        throw new OfficialCombatDataException(T, id, "phaseTransitionHpThreshold", "전환 횟수·임계값이 보스 HP와 맞지 않습니다.");
                }
                if (!r.TryGetRaw("steps", out var rawSteps) || !(rawSteps is IReadOnlyList<object> list) || list.Count != 10)
                    throw new OfficialCombatDataException(T, id, "steps", "10단계 steps 배열이 필요합니다.");
                var steps = new List<OfficialBossStep>();
                for (int i = 0; i < list.Count; i++)
                {
                    if (!(list[i] is IReadOnlyDictionary<string, object> o))
                        throw new OfficialCombatDataException(T, id, $"steps[{i}]", "JSON 객체가 아닙니다.");
                    steps.Add(Step(id, i, o, mode));
                }
                return new OfficialBossPattern(id, bossId, steps, mode, transitions, threshold, phaseHandler, phase2Damage, replacePolicy);
            }

            private OfficialBossStep Step(string patternId, int index, IReadOnlyDictionary<string, object> o, OfficialBossPhaseMode mode)
            {
                const string T = SchemaTableNames.BossPatternDef;
                string p = $"steps[{index}]";
                int step = OptInt(o, T, patternId, "step") ?? -1;
                if (step != index + 1) throw new OfficialCombatDataException(T, patternId, p + ".step", $"단계 번호가 {index + 1}이 아닙니다.");
                string kindRaw = Opt(o, "stepKind");
                if (!Enum.TryParse(kindRaw, out OfficialBossStepKind kind) || !Enum.IsDefined(typeof(OfficialBossStepKind), kind))
                    throw new OfficialCombatDataException(T, patternId, p + ".stepKind", $"미지원 공식 보스 단계 '{kindRaw ?? "<missing>"}'. 기본 공격으로 대체하지 않는다.");
                string actionClass = Opt(o, "actionClass");
                string rangeType = Opt(o, "rangeType");
                string handler = Opt(o, "handlerId");
                if (handler != null) RequireHandler(T, patternId, p + ".handlerId", handler);
                string effectId = Opt(o, "effectId");
                OfficialAttackEffect effect = null;
                int area = 0, spawnCount = 0, spawnLimit = 0, num = 0, den = 0, requiredPhase = 0;
                string spawnId = null;
                OfficialCurseSpec curse = null;
                bool discard = false;
                switch (kind)
                {
                    case OfficialBossStepKind.BasicAttack:
                        Expect(actionClass == "DirectAttack", patternId, p + ".actionClass");
                        break;
                    case OfficialBossStepKind.DirectAttackWithEffect:
                        Expect(actionClass == "DirectAttack" && effectId != null, patternId, p + ".effectId");
                        effect = AttackEffect(T, patternId, p + ".effectId", effectId);
                        break;
                    case OfficialBossStepKind.Summon:
                        Expect(actionClass == "Summon", patternId, p + ".actionClass");
                        spawnId = Opt(o, "spawnEnemyId") ?? throw new OfficialCombatDataException(T, patternId, p + ".spawnEnemyId", "소환 적이 없습니다.");
                        spawnCount = OptInt(o, T, patternId, "spawnCount") ?? 0;
                        spawnLimit = OptInt(o, T, patternId, "spawnCombatLimit") ?? 0;
                        Expect(spawnCount >= 1 && spawnLimit >= 1, patternId, p + ".spawnCount");
                        break;
                    case OfficialBossStepKind.CreateCurse:
                        Expect(handler == "CreateBattleCurse", patternId, p + ".handlerId");
                        string cardId = Opt(o, "curseCardId") ?? throw new OfficialCombatDataException(T, patternId, p + ".curseCardId", "저주 카드가 없습니다.");
                        Expect(Opt(o, "curseDestination") == "DiscardPile", patternId, p + ".curseDestination");
                        int count = OptInt(o, T, patternId, "createCount") ?? 0;
                        int cap = OptInt(o, T, patternId, "curseBattleSafetyCap") ?? 0;
                        Expect(count >= 1 && cap >= 1, patternId, p + ".createCount");
                        curse = new OfficialCurseSpec(handler, cardId, count, CardZone.DiscardPile, cap, CurseCard(T, patternId, p + ".curseCardId", cardId));
                        break;
                    case OfficialBossStepKind.ExecuteAttack:
                        Expect(actionClass == "DirectAttack" && handler == "Execute", patternId, p + ".handlerId");
                        num = OptInt(o, T, patternId, "executeThresholdNum") ?? 0;
                        den = OptInt(o, T, patternId, "executeThresholdDen") ?? 0;
                        Expect(num >= 1 && den > num, patternId, p + ".executeThresholdNum");
                        Expect(Opt(o, "executeEligibleTarget") == "AllyMonsterOnly", patternId, p + ".executeEligibleTarget");
                        Expect(Opt(o, "executeFallbackAction") == "BasicAttack", patternId, p + ".executeFallbackAction");
                        break;
                    case OfficialBossStepKind.PhaseAoE:
                        Expect(mode == OfficialBossPhaseMode.TwoPhase && actionClass == "AllAoE" && rangeType == "AllAoE" && effectId != null,
                            patternId, p + ".stepKind");
                        area = AreaDamage(T, patternId, p + ".effectId", effectId);
                        requiredPhase = OptInt(o, T, patternId, "requiredPhase") ?? 0;
                        discard = o.TryGetValue("discardIfPhasePassed", out var dv) && dv is bool b && b;
                        Expect(requiredPhase == 1, patternId, p + ".requiredPhase");
                        break;
                }
                return new OfficialBossStep(step, kind, actionClass, rangeType, handler, effect, area, spawnId, spawnCount, spawnLimit, curse,
                    num, den, requiredPhase, discard);
            }

            private static void Expect(bool ok, string patternId, string field)
            {
                if (!ok) throw new OfficialCombatDataException(SchemaTableNames.BossPatternDef, patternId, field, "공식 단계의 허용 조합이 아닙니다.");
            }

            public OfficialEncounterDef Encounter(DataRow r, List<OfficialEnemyDef> enemies)
            {
                const string T = SchemaTableNames.EncounterDef;
                string id = r.Str("id");
                var kind = (OfficialEncounterKind)Enum.Parse(typeof(OfficialEncounterKind), r.Str("kind"));
                int floor = ReqInt(r, T, "floor");
                List<string> Ids(string field)
                {
                    if (!r.TryGetRaw(field, out var raw) || !(raw is IReadOnlyList<object> list))
                        throw new OfficialCombatDataException(T, id, field, "ID 배열이 필요합니다.");
                    var result = new List<string>();
                    for (int i = 0; i < list.Count; i++)
                    {
                        string eid = list[i] as string;
                        if (eid == null || !enemies.Any(e => e.Id == eid))
                            throw new OfficialCombatDataException(T, id, $"{field}[{i}]", $"미등록 공식 적 '{list[i]}'.");
                        result.Add(eid);
                    }
                    return result;
                }
                var active = Ids("enemyIds");
                var queue = Ids("queueEnemyIds");
                if (active.Count == 0) throw new OfficialCombatDataException(T, id, "enemyIds", "초기 활성 적이 없습니다.");
                return new OfficialEncounterDef(id, kind, floor, active, queue);
            }
        }
    }

    internal static class OfficialDataRowExtensions
    {
        internal static string Str(this IReadOnlyDictionary<string, object> o, string f) => o.TryGetValue(f, out var v) ? v as string : null;
    }
}
