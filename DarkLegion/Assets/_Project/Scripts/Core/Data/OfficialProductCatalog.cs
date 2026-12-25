using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>공식 EffectDef 1건의 제품 바인딩 추적 기록 (IMP-044, RD-18 §6.17).</summary>
    public sealed class OfficialEffectBinding
    {
        public string EffectId { get; }
        public string EffectKind { get; }
        public string ExecutionOwner { get; }
        public string OwnerTable { get; }
        public IReadOnlyList<string> OwnerIds { get; }

        public OfficialEffectBinding(string effectId, string effectKind, string executionOwner, string ownerTable, IReadOnlyList<string> ownerIds)
        {
            EffectId = effectId;
            EffectKind = effectKind;
            ExecutionOwner = executionOwner;
            OwnerTable = ownerTable;
            OwnerIds = ownerIds ?? Array.Empty<string>();
        }
    }

    /// <summary>공식 클래스 시작 구성 (IMP-038·IMP-044, RD-15 R3-A).</summary>
    public sealed class OfficialClassStartConfig
    {
        public const int OfficialStartHp = 80;
        public const int OfficialStartHandSize = 5;

        public string ClassId { get; }
        public string ShortCode { get; }
        public string DisplayName { get; }
        public int BaseCrystal { get; }
        public int HandLimit { get; }
        public int StartDeckSize { get; }
        public IReadOnlyList<string> StartDeckCardIds { get; }
        public string StartRelicId { get; }

        public OfficialClassStartConfig(
            string classId,
            string shortCode,
            string displayName,
            int baseCrystal,
            int handLimit,
            int startDeckSize,
            IReadOnlyList<string> startDeckCardIds,
            string startRelicId)
        {
            ClassId = classId;
            ShortCode = shortCode;
            DisplayName = displayName;
            BaseCrystal = baseCrystal;
            HandLimit = handLimit;
            StartDeckSize = startDeckSize;
            StartDeckCardIds = startDeckCardIds;
            StartRelicId = startRelicId;
        }
    }

    /// <summary>공식 EventDef 1건의 런타임 참조 정의 (IMP-043B·IMP-044, RD-18 §6.16).</summary>
    public sealed class OfficialEventDef
    {
        public string Id { get; }
        public string DisplayName { get; }
        public string Kind { get; }
        public IReadOnlyList<int> EligibleFloors { get; }
        public int Weight { get; }
        public string NodeBuffPoolId { get; }
        public int? Option1HpCost { get; }

        public OfficialEventDef(
            string id,
            string displayName,
            string kind,
            IReadOnlyList<int> eligibleFloors,
            int weight,
            string nodeBuffPoolId,
            int? option1HpCost)
        {
            Id = id;
            DisplayName = displayName;
            Kind = kind;
            EligibleFloors = eligibleFloors;
            Weight = weight;
            NodeBuffPoolId = nodeBuffPoolId;
            Option1HpCost = option1HpCost;
        }

        public bool IsEligibleOnFloor(int floor) => EligibleFloors.Contains(floor);
    }

    /// <summary>공식 MapSlotTemplate 1칸의 런타임 정의 (IMP-043B·IMP-044, 5층 × 9칸 = 45칸).</summary>
    public sealed class OfficialMapSlotDef
    {
        public string Id { get; }
        public int Floor { get; }
        public int Position { get; }
        public string Kind { get; }
        public string EncounterId { get; }

        public OfficialMapSlotDef(string id, int floor, int position, string kind, string encounterId)
        {
            Id = id;
            Floor = floor;
            Position = position;
            Kind = kind;
            EncounterId = encounterId;
        }
    }

    /// <summary>
    /// 검증된 <see cref="OfficialCatalog"/>(16개 논리 테이블·644행)를 Core 제품 런타임 정의 전체로 변환·결합한다 (IMP-044).
    /// 기존 IMP-082·087·088·089·090·091 실행기를 그대로 재사용하며, 누락·미지원·불일치가 있으면 부분 결과를 반환하지 않고 fail-closed로 예외를 던진다.
    /// </summary>
    public sealed class OfficialProductCatalog
    {
        private static readonly string[] PlayableClasses = { "NEC", "ELE", "BEA", "HOL" };

        private static readonly HashSet<string> StartSkillEffectIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "EFF.ELE.IMBUE", "EFF.BEA.SEED", "EFF.HOL.LIGHT",
            "EFF.DAMAGE.BASE3", "EFF.SHIELD.ALLY4", "EFF.ATK.ROUND1"
        };

        private static readonly HashSet<string> FusionSkillEffectIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "EFF.ELE.GK01", "EFF.ELE.GK02", "EFF.ELE.GK03", "EFF.ELE.GK04"
        };

        private static readonly HashSet<string> Imp082CompositeEffectIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "EFF.NEC.SK03", "EFF.NEC.SK07", "EFF.NEC.GK06", "EFF.NEC.GK07", "EFF.NEC.GK08", "EFF.MON.NEC.TK03"
        };

        public OfficialCatalog Raw { get; }
        public OfficialCombatCatalog Combat { get; }
        public CardCatalog Cards { get; }
        public IReadOnlyList<string> OfficialCardIds { get; }
        public IReadOnlyList<string> MonsterCardIds { get; }
        public IReadOnlyList<string> SkillCardIds { get; }
        public IReadOnlyList<string> CurseCardIds { get; }
        public IReadOnlyList<string> AllyMonsterIds { get; }
        public IReadOnlyDictionary<string, string> MonsterIdToRuntimeCardId { get; }
        public IReadOnlyDictionary<string, IReadOnlyList<string>> MonsterTraitEffectIds { get; }
        public EvolutionCatalog Evolutions { get; }
        public FusionCatalog Fusion { get; }
        public RewardCardCatalog RewardCards { get; }
        public IReadOnlyList<string> TopCardIds { get; }
        public RelicCatalog Relics { get; }
        public IReadOnlyDictionary<string, IReadOnlyList<string>> Pools { get; }
        public IReadOnlyDictionary<string, OfficialClassStartConfig> Classes { get; }
        public IReadOnlyDictionary<string, OfficialEventDef> Events { get; }
        public IReadOnlyList<OfficialMapSlotDef> MapSlots { get; }
        public IReadOnlyList<string> NodeBuffIds { get; }
        public IReadOnlyList<string> FloorEffectIds { get; }
        public IReadOnlyList<OfficialEffectBinding> EffectBindings { get; }

        /// <summary>검증된 16종 테이블 전체의 콘텐츠 판본 지문 (IMP-049A, `01` D-101·D-102). 생성 뒤 바뀌지 않는다.</summary>
        public string ContentFingerprint { get; private set; }

        private readonly Dictionary<(int floor, int position), OfficialMapSlotDef> _slotsByPos;
        private readonly Dictionary<string, OfficialEffectBinding> _bindingsById;

        private OfficialProductCatalog(
            OfficialCatalog raw,
            OfficialCombatCatalog combat,
            CardCatalog cards,
            IReadOnlyList<string> officialCardIds,
            IReadOnlyList<string> monsterCardIds,
            IReadOnlyList<string> skillCardIds,
            IReadOnlyList<string> curseCardIds,
            IReadOnlyList<string> allyMonsterIds,
            IReadOnlyDictionary<string, string> monsterIdToRuntimeCardId,
            IReadOnlyDictionary<string, IReadOnlyList<string>> monsterTraitEffectIds,
            EvolutionCatalog evolutions,
            FusionCatalog fusion,
            RewardCardCatalog rewardCards,
            IReadOnlyList<string> topCardIds,
            RelicCatalog relics,
            IReadOnlyDictionary<string, IReadOnlyList<string>> pools,
            IReadOnlyDictionary<string, OfficialClassStartConfig> classes,
            IReadOnlyDictionary<string, OfficialEventDef> events,
            IReadOnlyList<OfficialMapSlotDef> mapSlots,
            IReadOnlyList<string> nodeBuffIds,
            IReadOnlyList<string> floorEffectIds,
            IReadOnlyList<OfficialEffectBinding> effectBindings)
        {
            Raw = raw;
            Combat = combat;
            Cards = cards;
            OfficialCardIds = officialCardIds;
            MonsterCardIds = monsterCardIds;
            SkillCardIds = skillCardIds;
            CurseCardIds = curseCardIds;
            AllyMonsterIds = allyMonsterIds;
            MonsterIdToRuntimeCardId = monsterIdToRuntimeCardId;
            MonsterTraitEffectIds = monsterTraitEffectIds;
            Evolutions = evolutions;
            Fusion = fusion;
            RewardCards = rewardCards;
            TopCardIds = topCardIds;
            Relics = relics;
            Pools = pools;
            Classes = classes;
            Events = events;
            MapSlots = mapSlots;
            NodeBuffIds = nodeBuffIds;
            FloorEffectIds = floorEffectIds;
            EffectBindings = effectBindings;
            _slotsByPos = mapSlots.ToDictionary(s => (s.Floor, s.Position));
            _bindingsById = effectBindings.ToDictionary(b => b.EffectId, StringComparer.Ordinal);
        }

        /// <summary>OfficialRequired 게이트로 디렉터리를 엄격 검증하고 제품 카탈로그를 생성한다. 실패 시 예외(레거시 대체 금지).</summary>
        public static OfficialProductCatalog LoadRequired(string catalogDirectory)
        {
            var gate = OfficialCatalogGate.Validate(catalogDirectory, OfficialCatalogGateMode.OfficialRequired);
            if (!gate.IsSuccess || gate.Catalog == null)
            {
                string detail = string.Join("; ", gate.Errors.Take(10).Select(e => e.ToString()));
                throw new InvalidOperationException($"OfficialRequired 공식 카탈로그 로드 실패: {gate.Message} {detail}".Trim());
            }
            return Create(gate.Catalog);
        }

        /// <summary>검증된 <see cref="OfficialCatalog"/>를 전체 제품 런타임 정의로 변환한다. 부분 초기화 결과를 반환하지 않는다.</summary>
        public static OfficialProductCatalog Create(OfficialCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));
            var schema = catalog.Schema;

            // 1. 테이블 인덱스 구성
            var tables = new Dictionary<string, Dictionary<string, DataRow>>(StringComparer.Ordinal);
            foreach (string tableName in SchemaTableNames.All)
            {
                var map = new Dictionary<string, DataRow>(StringComparer.Ordinal);
                foreach (var row in schema.RowsOf(tableName))
                    map[row.Str("id")] = row;
                tables[tableName] = map;
            }

            DataRow Lookup(string table, string id)
            {
                if (table == null || id == null) return null;
                return tables.TryGetValue(table, out var m) && m.TryGetValue(id, out var r) ? r : null;
            }

            // 2. 공식 전투 카탈로그 (IMP-087: EnemyDef 25, EncounterDef 25, BossPatternDef 5, FloorEffectDef 1, StatusDef 8)
            var combat = OfficialCombatCatalog.Create(catalog);

            // 3. CardDef ↔ AllyMonsterDef 1:1 매핑 및 런타임 ID 맵
            var cardRows = schema.RowsOf(SchemaTableNames.CardDef).ToList();
            var monsterRows = schema.RowsOf(SchemaTableNames.AllyMonsterDef).ToList();
            var monsterToCardRow = new Dictionary<string, DataRow>(StringComparer.Ordinal);
            foreach (var c in cardRows)
            {
                if (c.Str("kind") != "Monster") continue;
                string mid = OfficialRows.RequiredString(c, SchemaTableNames.CardDef, "monsterId");
                if (monsterToCardRow.ContainsKey(mid))
                    throw new OfficialCombatDataException(SchemaTableNames.CardDef, c.Str("id"), "monsterId", $"동일 AllyMonsterDef를 참조하는 카드 중복: {mid}");
                monsterToCardRow[mid] = c;
            }

            var monsterIdToRuntimeId = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var m in monsterRows)
            {
                string mid = m.Str("id");
                monsterIdToRuntimeId[mid] = monsterToCardRow.TryGetValue(mid, out var cardRow) ? cardRow.Str("id") : mid;
            }

            string ResolveMonsterRuntimeId(string monsterId, string table, string ownerId, string field)
            {
                if (string.IsNullOrEmpty(monsterId) || !monsterIdToRuntimeId.TryGetValue(monsterId, out string runtimeId))
                    throw new OfficialCombatDataException(table, ownerId, field, $"미등록 AllyMonsterDef 참조: {monsterId ?? "null"}");
                return runtimeId;
            }

            // 4. EFF.ELE.IMBUE의 TransformElement 분기에서 최하급 원소 정령 변환표 추출
            var imbueForms = ExtractImbueElementForms(Lookup(SchemaTableNames.EffectDef, "EFF.ELE.IMBUE"), tables[SchemaTableNames.CardDef]);

            // 5. FusionCatalog (FusionRecipeDef 7종)
            var fusion = new FusionCatalog();
            var recipeIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in schema.RowsOf(SchemaTableNames.FusionRecipeDef))
            {
                string rid = row.Str("id");
                string matA = ResolveMonsterRuntimeId(OfficialRows.RequiredString(row, SchemaTableNames.FusionRecipeDef, "materialAId"),
                    SchemaTableNames.FusionRecipeDef, rid, "materialAId");
                string matB = ResolveMonsterRuntimeId(OfficialRows.RequiredString(row, SchemaTableNames.FusionRecipeDef, "materialBId"),
                    SchemaTableNames.FusionRecipeDef, rid, "materialBId");
                string res = ResolveMonsterRuntimeId(OfficialRows.RequiredString(row, SchemaTableNames.FusionRecipeDef, "resultMonsterId"),
                    SchemaTableNames.FusionRecipeDef, rid, "resultMonsterId");
                fusion.AddFixed(rid, matA, matB, res);
                recipeIds.Add(rid);
            }

            // 6. EvolutionCatalog (EvolutionPathDef 8종)
            var evolutions = new EvolutionCatalog();
            var evolutionPathIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in schema.RowsOf(SchemaTableNames.EvolutionPathDef))
            {
                string pid = row.Str("id");
                string fromId = ResolveMonsterRuntimeId(OfficialRows.RequiredString(row, SchemaTableNames.EvolutionPathDef, "fromMonsterId"),
                    SchemaTableNames.EvolutionPathDef, pid, "fromMonsterId");
                int reqRounds = ReadPositiveInt(row, SchemaTableNames.EvolutionPathDef, pid, "requiredRounds");
                bool reqAct = row.TryGetRaw("requiresActivation", out object actObj) && actObj is bool ab && ab;
                evolutions.AddStage(fromId, reqRounds, reqAct);

                var outcomes = OfficialRows.List(row, "outcomes");
                if (outcomes != null && outcomes.Count > 0)
                {
                    foreach (object item in outcomes)
                    {
                        var map = OfficialRows.Map(item);
                        string toMonster = OfficialRows.Text(map, "monsterId");
                        string toRuntimeId = ResolveMonsterRuntimeId(toMonster, SchemaTableNames.EvolutionPathDef, pid, "outcomes.monsterId");
                        int weight = ReadPositiveMapInt(map, SchemaTableNames.EvolutionPathDef, pid, "outcomes.weight");
                        evolutions.AddPath(fromId, toRuntimeId, weight);
                    }
                }
                else
                {
                    string toMonster = OfficialRows.RequiredString(row, SchemaTableNames.EvolutionPathDef, "toMonsterId");
                    string toRuntimeId = ResolveMonsterRuntimeId(toMonster, SchemaTableNames.EvolutionPathDef, pid, "toMonsterId");
                    int weight = ReadPositiveInt(row, SchemaTableNames.EvolutionPathDef, pid, "weight");
                    evolutions.AddPath(fromId, toRuntimeId, weight);
                }
                evolutionPathIds.Add(pid);
            }

            // 7. AllyMonsterDef 100종 변환 및 IMP-090·IMP-091 특성 묶기
            var traitFamilies = new IOfficialMonsterTraitFamily[] { new OfficialBeaHolMonsterTraitFamily() };
            var cardCatalog = new CardCatalog();
            var monsterTraitIdsByRuntimeId = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            var boundMonsterEffects = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            foreach (var mRow in monsterRows)
            {
                string mid = mRow.Str("id");
                string mKind = mRow.Str("kind");
                string runtimeId = monsterIdToRuntimeId[mid];
                bool hasCard = monsterToCardRow.TryGetValue(mid, out var cardRow);

                var def = BuildMonsterCardDefinition(mRow, cardRow, runtimeId, imbueForms);
                var declaredEffectIds = ReadOptionalEffectIds(mRow);

                if (mKind == "Token")
                {
                    // 토큰은 IMP-082 OfficialTokenDefinition으로 검증·연결 (TK03 Poison 포함)
                    OfficialTokenDefinition.FromRow(mRow, Lookup);
                    monsterTraitIdsByRuntimeId[runtimeId] = new ReadOnlyCollection<string>(declaredEffectIds);
                    foreach (string eid in declaredEffectIds)
                        AddOwner(boundMonsterEffects, eid, mid);
                }
                else
                {
                    var bundle = OfficialMonsterTraits.Bind(mRow, Lookup, traitFamilies);
                    if (hasCard && HasCardLevelEffects(cardRow))
                        bundle = bundle.WithCard(cardRow, Lookup);
                    OfficialMonsterTraits.AttachTo(def, bundle);

                    var allTraitIds = new List<string>(declaredEffectIds);
                    foreach (var ct in bundle.CardFollowUps)
                    {
                        if (!allTraitIds.Contains(ct.EffectId, StringComparer.Ordinal))
                            allTraitIds.Add(ct.EffectId);
                    }
                    monsterTraitIdsByRuntimeId[runtimeId] = new ReadOnlyCollection<string>(allTraitIds);
                    foreach (string eid in declaredEffectIds)
                        AddOwner(boundMonsterEffects, eid, mid);
                    foreach (var ct in bundle.CardFollowUps)
                        AddOwner(boundMonsterEffects, ct.EffectId, cardRow.Str("id"));
                }

                cardCatalog.Add(def);
            }

            // 8. Skill 87종 + Curse 5종 변환 (IMP-088 + IMP-082 + IMP-089 + F10 융합 4종)
            IReadOnlyList<string> TraitIdsFor(string definitionId) =>
                definitionId != null && monsterTraitIdsByRuntimeId.TryGetValue(definitionId, out var list)
                    ? list
                    : Array.Empty<string>();

            var skillExtensions = new IOfficialCardEffectFamily[]
            {
                new OfficialCompositeSkillFamily(TraitIdsFor)
            };

            var boundSkillEffects = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var cRow in cardRows)
            {
                string cid = cRow.Str("id");
                string cKind = cRow.Str("kind");
                if (cKind == "Monster") continue;

                var cEffectIds = ReadOptionalEffectIds(cRow);
                if (cEffectIds.Count == 0)
                    throw new OfficialCombatDataException(SchemaTableNames.CardDef, cid, "effectId", "스킬/저주 카드에 효과가 없습니다.");

                string primaryEffectId = cEffectIds[0] == OfficialCompositeCards.SacrificeHandlerId && cEffectIds.Count > 1
                    ? cEffectIds[1]
                    : cEffectIds[0];

                CardDefinition def;
                if (FusionSkillEffectIds.Contains(primaryEffectId))
                {
                    def = BuildFusionSkillCardDefinition(cRow, Lookup(SchemaTableNames.EffectDef, primaryEffectId), recipeIds);
                }
                else
                {
                    def = OfficialCards.CreateCardDefinition(cRow, Lookup, skillExtensions);
                    if (primaryEffectId == "EFF.BEA.SEED")
                    {
                        ValidateSeedPathId(Lookup(SchemaTableNames.EffectDef, primaryEffectId), evolutionPathIds);
                        def.ActivatesEvolution = true;
                    }
                }

                // 스킬 카드는 반드시 실행 가능해야 한다 (사용 불가 저주 제외)
                if (cKind == "Skill" && !def.IsFusionCard && CardEffects.For(def) == null)
                    throw new OfficialCombatDataException(SchemaTableNames.CardDef, cid, "effectId", $"공식 스킬 카드 실행기가 없습니다: {primaryEffectId}");

                foreach (string eid in cEffectIds)
                {
                    if (eid == OfficialCompositeCards.SacrificeHandlerId) continue;
                    AddOwner(boundSkillEffects, eid, cid);
                }
                cardCatalog.Add(def);
            }

            // 9. PoolDef 16종
            var pools = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            foreach (var pRow in schema.RowsOf(SchemaTableNames.PoolDef))
            {
                string pid = pRow.Str("id");
                var entries = OfficialRows.List(pRow, "entries")
                    ?.Select(x => x as string)
                    .Where(s => !string.IsNullOrEmpty(s))
                    .ToArray() ?? Array.Empty<string>();
                pools[pid] = new ReadOnlyCollection<string>(entries);
            }

            // 10. RewardCardCatalog (공식 PoolDef 기반: POOL.CLASS.* + POOL.COMMON + POOL.TOP.*)
            var rewardCards = BuildOfficialRewardCatalog(pools, tables[SchemaTableNames.CardDef], tables[SchemaTableNames.AllyMonsterDef], out var topCardIds);

            // 11. RelicCatalog (공식 RelicDef 16종 = 시작 4 + 일반 8 + 보스 4)
            var relics = BuildOfficialRelicCatalog(schema.RowsOf(SchemaTableNames.RelicDef), pools);

            // 12. ClassDef 4종 + 시작 덱 10장 + 고정 시작 유물 1종 (RD-15 R3-A, RD-17 §3.5)
            var classes = BuildOfficialClassConfigs(schema.RowsOf(SchemaTableNames.ClassDef), pools, tables[SchemaTableNames.CardDef], relics);

            // 13. EventDef 8종
            var events = BuildOfficialEvents(schema.RowsOf(SchemaTableNames.EventDef));

            // 14. MapSlotTemplate 45칸
            var mapSlots = BuildOfficialMapSlots(schema.RowsOf(SchemaTableNames.MapSlotTemplate), combat);

            // 15. NodeBuffDef 3종 & FloorEffectDef 1종
            var nodeBuffIds = new ReadOnlyCollection<string>(
                schema.RowsOf(SchemaTableNames.NodeBuffDef).Select(r => r.Str("id")).OrderBy(id => id, StringComparer.Ordinal).ToArray());
            var floorEffectIds = new ReadOnlyCollection<string>(
                schema.RowsOf(SchemaTableNames.FloorEffectDef).Select(r => r.Str("id")).OrderBy(id => id, StringComparer.Ordinal).ToArray());

            // 16. EffectDef 195종 전체 책임·바인딩 완전성 검증 (fail-closed)
            var bindings = VerifyAllEffectBindings(
                schema,
                boundSkillEffects,
                boundMonsterEffects,
                combat);

            var officialCardIds = new ReadOnlyCollection<string>(cardRows.Select(r => r.Str("id")).ToArray());
            var monsterCardIds = new ReadOnlyCollection<string>(cardRows.Where(r => r.Str("kind") == "Monster").Select(r => r.Str("id")).ToArray());
            var skillCardIds = new ReadOnlyCollection<string>(cardRows.Where(r => r.Str("kind") == "Skill").Select(r => r.Str("id")).ToArray());
            var curseCardIds = new ReadOnlyCollection<string>(cardRows.Where(r => r.Str("kind") == "Curse").Select(r => r.Str("id")).ToArray());
            var allyMonsterIds = new ReadOnlyCollection<string>(monsterRows.Select(r => r.Str("id")).ToArray());

            var product = new OfficialProductCatalog(
                catalog,
                combat,
                cardCatalog,
                officialCardIds,
                monsterCardIds,
                skillCardIds,
                curseCardIds,
                allyMonsterIds,
                new ReadOnlyDictionary<string, string>(monsterIdToRuntimeId),
                new ReadOnlyDictionary<string, IReadOnlyList<string>>(monsterTraitIdsByRuntimeId),
                evolutions,
                fusion,
                rewardCards,
                topCardIds,
                relics,
                new ReadOnlyDictionary<string, IReadOnlyList<string>>(pools),
                new ReadOnlyDictionary<string, OfficialClassStartConfig>(classes),
                new ReadOnlyDictionary<string, OfficialEventDef>(events),
                mapSlots,
                nodeBuffIds,
                floorEffectIds,
                bindings);
            // 지문은 검증·동결된 원본 행에서 한 번 계산한다 (`01` D-101·D-102·D-106)
            product.ContentFingerprint = OfficialContentFingerprint.Compute(catalog.Schema);
            return product;
        }

        public OfficialClassStartConfig ClassConfig(string classCode)
        {
            string shortCode = NormalizeClassCode(classCode);
            if (shortCode != null && Classes.TryGetValue(shortCode, out var cfg)) return cfg;
            throw new OfficialCombatDataException(SchemaTableNames.ClassDef, classCode ?? "null", "id", "미등록 공식 플레이 가능 클래스입니다.");
        }

        public OfficialMapSlotDef SlotAt(int floor, int position) =>
            _slotsByPos.TryGetValue((floor, position), out var slot)
                ? slot
                : throw new OfficialCombatDataException(SchemaTableNames.MapSlotTemplate, $"F{floor}-P{position}", "position", "공식 맵 슬롯 템플릿이 없습니다.");

        public string EncounterIdAt(int floor, int position)
        {
            var slot = SlotAt(floor, position);
            if (string.IsNullOrEmpty(slot.EncounterId))
                throw new OfficialCombatDataException(SchemaTableNames.MapSlotTemplate, slot.Id, "encounterId", "전투 칸이 아니거나 encounterId가 없습니다.");
            return slot.EncounterId;
        }

        public IReadOnlyList<OfficialEventDef> EventsForFloor(int floor) =>
            Events.Values
                .Where(e => e.IsEligibleOnFloor(floor) && e.Weight > 0)
                .OrderBy(e => e.Id, StringComparer.Ordinal)
                .ToArray();

        public bool TryGetEffectBinding(string effectId, out OfficialEffectBinding binding)
        {
            binding = null;
            return effectId != null && _bindingsById.TryGetValue(effectId, out binding);
        }

        /// <summary>공식 카탈로그 기반 새 런을 시작한다 (HP 80, Crystal 3, 시작 덱 10, 공식 5층 맵).</summary>
        public RunStartResult TryStartOfficialRun(string runId, long seed, string classId, RunStartProfile profile, bool tutorialEnabled = false)
        {
            var status = ClassSelectionFlow.CheckStart(runId, classId, profile);
            if (status != RunStartStatus.Started)
                return new RunStartResult(status, null);

            var cfg = ClassConfig(classId);
            var run = RunLifecycle.Create(
                runId,
                seed,
                cfg.ShortCode,
                OfficialClassStartConfig.OfficialStartHp,
                cfg.StartDeckCardIds,
                Array.Empty<string>(),
                tutorialEnabled: tutorialEnabled,
                mode: RunMode.FiveFloors,
                unlocks: profile.DetachedUnlocks());
            run.InitializeMap();
            run.StartCrystal = cfg.BaseCrystal;
            // 콘텐츠 판본은 런 시작 때 런에 귀속한다. 이후 저장은 이 값을 쓰고 현재 카탈로그 값으로 덮지 않는다 (`01` D-106).
            run.BindOfficialCatalogAtStart(this);
            GrantStartRelic(run);
            return new RunStartResult(RunStartStatus.Started, run);
        }

        /// <summary>
        /// 시작 유물은 선택 클래스의 전용 시작 유물 1종 고정 지급이다 (`RD-12` L01, `RD-17` §3.5, `01` D-113·D-114).
        /// 런 난수를 소비하지 않으며, 소유 기록으로 저장하므로 이어하기 시 재지급하지 않는다.
        /// </summary>
        private void GrantStartRelic(RunState run)
        {
            string startRelicId = ClassConfig(run.StartClass).StartRelicId;
            if (!RelicAcquisition.TryGrant(run, Relics, startRelicId, RelicAcquireChannel.RunStart, "RunStart", out _, out var status))
                throw new InvalidOperationException($"시작 유물을 지급할 수 없습니다: {status}");
        }

        private static CardDefinition BuildMonsterCardDefinition(
            DataRow mRow,
            DataRow cardRow,
            string runtimeId,
            Dictionary<ElementKind, string> imbueForms)
        {
            string mid = mRow.Str("id");
            string rawClass = OfficialRows.RequiredString(mRow, SchemaTableNames.AllyMonsterDef, "classId");
            string shortClass = NormalizeClassCode(rawClass);
            int cost = cardRow != null ? OfficialRows.NonNegativeInt(cardRow, SchemaTableNames.CardDef, "cost") : 0;
            bool exhaust = cardRow != null && cardRow.TryGetRaw("exhaust", out object ex) && ex is bool eb && eb;
            bool ethereal = cardRow != null && cardRow.TryGetRaw("ethereal", out object et) && et is bool tb && tb;
            int? sacMin = cardRow != null && cardRow.TryGetRaw("sacrificeMin", out object smin) ? ToNullableInt(smin) : null;
            int? sacMax = cardRow != null && cardRow.TryGetRaw("sacrificeMax", out object smax) ? ToNullableInt(smax) : null;

            ElementKind? nativeElement = null;
            string elemRaw = OfficialRows.OptionalString(mRow, "element");
            if (!string.IsNullOrEmpty(elemRaw))
            {
                if (!Enum.TryParse(elemRaw, false, out ElementKind parsedElem))
                    throw new OfficialCombatDataException(SchemaTableNames.AllyMonsterDef, mid, "element", $"알 수 없는 원소: {elemRaw}");
                nativeElement = parsedElem;
            }

            bool defensiveTaunt = string.Equals(OfficialRows.OptionalString(mRow, "taunt"), "Defensive", StringComparison.Ordinal);

            var def = new CardDefinition
            {
                Id = runtimeId,
                Type = CardType.Monster,
                Cost = cost,
                Exhaust = exhaust,
                Ethereal = ethereal,
                Hp = ReadPositiveInt(mRow, SchemaTableNames.AllyMonsterDef, mid, "hp"),
                Atk = OfficialRows.NonNegativeInt(mRow, SchemaTableNames.AllyMonsterDef, "atk"),
                Def = OfficialRows.NonNegativeInt(mRow, SchemaTableNames.AllyMonsterDef, "def"),
                DefensiveTaunt = defensiveTaunt,
                NativeElement = nativeElement,
                SacrificeMin = sacMin,
                SacrificeMax = sacMax,
                Class = shortClass
            };

            if (mid == "RD15_M_ELE_SM01" && imbueForms != null && imbueForms.Count == 4)
                def.ElementForms = new Dictionary<ElementKind, string>(imbueForms);

            return def;
        }

        private static Dictionary<ElementKind, string> ExtractImbueElementForms(DataRow imbueEffect, Dictionary<string, DataRow> cardsById)
        {
            var result = new Dictionary<ElementKind, string>();
            if (imbueEffect == null) return result;
            var branches = OfficialRows.List(imbueEffect, "branches");
            if (branches == null) return result;
            foreach (object branchObj in branches)
            {
                var branch = OfficialRows.Map(branchObj);
                var when = branch != null && branch.TryGetValue("when", out object wObj) ? OfficialRows.Map(wObj) : null;
                var steps = branch != null && branch.TryGetValue("steps", out object sObj) ? sObj as IReadOnlyList<object> : null;
                if (when == null || steps == null || steps.Count != 1) continue;
                var step = OfficialRows.Map(steps[0]);
                if (OfficialRows.Text(step, "op") != "TransformElement") continue;
                string elemText = OfficialRows.Text(when, "element");
                string formCardId = OfficialRows.Text(step, "formCardId");
                if (!Enum.TryParse(elemText, false, out ElementKind elem) || string.IsNullOrEmpty(formCardId) || !cardsById.ContainsKey(formCardId))
                    throw new OfficialCombatDataException(SchemaTableNames.EffectDef, "EFF.ELE.IMBUE", "branches", $"잘못된 원소 변환 형태 참조: {elemText} -> {formCardId}");
                result[elem] = formCardId;
            }
            return result;
        }

        private static CardDefinition BuildFusionSkillCardDefinition(DataRow cardRow, DataRow effectRow, HashSet<string> validRecipeIds)
        {
            string cid = cardRow.Str("id");
            if (effectRow == null)
                throw new OfficialCombatDataException(SchemaTableNames.CardDef, cid, "effectId", "융합 EffectDef가 없습니다.");
            var branches = OfficialRows.List(effectRow, "branches");
            if (branches == null || branches.Count != 1)
                throw new OfficialCombatDataException(SchemaTableNames.EffectDef, effectRow.Str("id"), "branches", "F10 융합 효과는 분기 1개여야 합니다.");
            var branch = OfficialRows.Map(branches[0]);
            var steps = branch != null && branch.TryGetValue("steps", out object sObj) ? sObj as IReadOnlyList<object> : null;
            if (steps == null || steps.Count != 1)
                throw new OfficialCombatDataException(SchemaTableNames.EffectDef, effectRow.Str("id"), "steps", "F10 융합 효과는 단계 1개여야 합니다.");
            var step = OfficialRows.Map(steps[0]);
            if (OfficialRows.Text(step, "op") != "Fuse")
                throw new OfficialCombatDataException(SchemaTableNames.EffectDef, effectRow.Str("id"), "steps[0].op", "F10 융합 효과 op는 Fuse여야 합니다.");
            var rids = step.TryGetValue("recipeIds", out object rObj) ? rObj as IReadOnlyList<object> : null;
            if (rids == null || rids.Count == 0)
                throw new OfficialCombatDataException(SchemaTableNames.EffectDef, effectRow.Str("id"), "steps[0].recipeIds", "F10 recipeIds가 비어 있습니다.");

            var recipeList = new List<string>();
            foreach (object item in rids)
            {
                string rid = item as string;
                if (string.IsNullOrEmpty(rid) || !validRecipeIds.Contains(rid))
                    throw new OfficialCombatDataException(SchemaTableNames.EffectDef, effectRow.Str("id"), "steps[0].recipeIds", $"미등록 FusionRecipeDef: {rid ?? "null"}");
                recipeList.Add(rid);
            }

            string rawClass = OfficialRows.RequiredString(cardRow, SchemaTableNames.CardDef, "classId");
            return new CardDefinition
            {
                Id = cid,
                Type = CardType.Skill,
                Cost = OfficialRows.NonNegativeInt(cardRow, SchemaTableNames.CardDef, "cost"),
                Exhaust = cardRow.TryGetRaw("exhaust", out object ex) && ex is bool eb && eb,
                Ethereal = cardRow.TryGetRaw("ethereal", out object et) && et is bool tb && tb,
                Class = NormalizeClassCode(rawClass),
                FusionRecipeIds = recipeList
            };
        }

        private static void ValidateSeedPathId(DataRow seedEffect, HashSet<string> validPathIds)
        {
            if (seedEffect == null)
                throw new OfficialCombatDataException(SchemaTableNames.EffectDef, "EFF.BEA.SEED", "id", "EFF.BEA.SEED가 없습니다.");
            var branches = OfficialRows.List(seedEffect, "branches");
            if (branches == null)
                throw new OfficialCombatDataException(SchemaTableNames.EffectDef, "EFF.BEA.SEED", "branches", "EFF.BEA.SEED 분기가 없습니다.");
            bool found = false;
            foreach (object bObj in branches)
            {
                var branch = OfficialRows.Map(bObj);
                var steps = branch != null && branch.TryGetValue("steps", out object sObj) ? sObj as IReadOnlyList<object> : null;
                if (steps == null) continue;
                foreach (object stObj in steps)
                {
                    var st = OfficialRows.Map(stObj);
                    if (OfficialRows.Text(st, "op") != "ActivateEvolution") continue;
                    string pathId = OfficialRows.Text(st, "pathId");
                    if (string.IsNullOrEmpty(pathId) || !validPathIds.Contains(pathId))
                        throw new OfficialCombatDataException(SchemaTableNames.EffectDef, "EFF.BEA.SEED", "pathId", $"미등록 EvolutionPathDef: {pathId ?? "null"}");
                    found = true;
                }
            }
            if (!found)
                throw new OfficialCombatDataException(SchemaTableNames.EffectDef, "EFF.BEA.SEED", "pathId", "ActivateEvolution pathId가 없습니다.");
        }

        private static RewardCardCatalog BuildOfficialRewardCatalog(
            Dictionary<string, IReadOnlyList<string>> pools,
            Dictionary<string, DataRow> cardsById,
            Dictionary<string, DataRow> monstersById,
            out IReadOnlyList<string> topCardIds)
        {
            var catalog = new RewardCardCatalog();
            var topByClass = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var allTop = new HashSet<string>(StringComparer.Ordinal);
            var orderedTop = new List<string>();

            // 1. TOP 풀 등록 및 검증 (POOL.TOP.{class})
            foreach (string cls in PlayableClasses)
            {
                string topPoolId = "POOL.TOP." + cls;
                if (!pools.TryGetValue(topPoolId, out var topEntries) || topEntries.Count == 0)
                    throw new OfficialCombatDataException(SchemaTableNames.PoolDef, topPoolId, "entries", "공식 TOP 카드 풀이 비어 있습니다.");
                var set = new HashSet<string>(topEntries, StringComparer.Ordinal);
                topByClass[cls] = set;
                catalog.SetOfficialTopPool(cls, topEntries);
                foreach (string cid in topEntries)
                {
                    ValidatePoolCardCollectible(topPoolId, cid, cardsById, monstersById);
                    if (allTop.Add(cid)) orderedTop.Add(cid);
                    catalog.Add(new RewardCardDefinition(cid, cls, RewardCardScope.TopMonster));
                }
            }
            topCardIds = new ReadOnlyCollection<string>(orderedTop);

            // 2. 클래스 보상 풀 (POOL.CLASS.{class}) — TOP 풀과 교집합 0 강제
            foreach (string cls in PlayableClasses)
            {
                string classPoolId = "POOL.CLASS." + cls;
                if (!pools.TryGetValue(classPoolId, out var entries) || entries.Count == 0)
                    throw new OfficialCombatDataException(SchemaTableNames.PoolDef, classPoolId, "entries", "공식 클래스 보상 풀이 비어 있습니다.");
                string startSkillId = $"RD15_C_{cls}_SS01";
                foreach (string cid in entries)
                {
                    if (allTop.Contains(cid))
                        throw new OfficialCombatDataException(SchemaTableNames.PoolDef, classPoolId, "entries", $"클래스 보상 풀과 TOP 풀이 겹칩니다: {cid}");
                    ValidatePoolCardCollectible(classPoolId, cid, cardsById, monstersById);
                    var scope = string.Equals(cid, startSkillId, StringComparison.Ordinal)
                        ? RewardCardScope.ClassStartSkill
                        : RewardCardScope.ClassObtainable;
                    catalog.Add(new RewardCardDefinition(cid, cls, scope));
                }
            }

            // 3. 공통 보상 풀 (POOL.COMMON)
            if (!pools.TryGetValue("POOL.COMMON", out var commonEntries) || commonEntries.Count == 0)
                throw new OfficialCombatDataException(SchemaTableNames.PoolDef, "POOL.COMMON", "entries", "공식 공통 보상 풀이 비어 있습니다.");
            foreach (string cid in commonEntries)
            {
                if (allTop.Contains(cid))
                    throw new OfficialCombatDataException(SchemaTableNames.PoolDef, "POOL.COMMON", "entries", $"공통 보상 풀과 TOP 풀이 겹칩니다: {cid}");
                ValidatePoolCardCollectible("POOL.COMMON", cid, cardsById, monstersById);
                catalog.Add(new RewardCardDefinition(cid, "COM", RewardCardScope.CommonObtainable));
            }

            return catalog;
        }

        private static void ValidatePoolCardCollectible(
            string poolId,
            string cardId,
            Dictionary<string, DataRow> cardsById,
            Dictionary<string, DataRow> monstersById)
        {
            if (!cardsById.TryGetValue(cardId, out var cRow))
                throw new OfficialCombatDataException(SchemaTableNames.PoolDef, poolId, "entries", $"미등록 CardDef 참조: {cardId}");
            string kind = cRow.Str("kind");
            if (kind == "Curse")
                throw new OfficialCombatDataException(SchemaTableNames.PoolDef, poolId, "entries", $"저주 카드는 보상 풀에 넣을 수 없습니다: {cardId}");
            if (kind == "Monster")
            {
                string mid = OfficialRows.RequiredString(cRow, SchemaTableNames.CardDef, "monsterId");
                if (monstersById.TryGetValue(mid, out var mRow))
                {
                    string mKind = mRow.Str("kind");
                    if (mKind == "Token" || mKind == "Fusion" || mKind == "Evolution")
                        throw new OfficialCombatDataException(SchemaTableNames.PoolDef, poolId, "entries", $"토큰/융합/진화 몬스터는 보상 풀에 넣을 수 없습니다: {cardId}");
                }
            }
        }

        private static RelicCatalog BuildOfficialRelicCatalog(
            IEnumerable<DataRow> relicRows,
            Dictionary<string, IReadOnlyList<string>> pools)
        {
            var catalog = new RelicCatalog();
            foreach (var row in relicRows)
            {
                string id = row.Str("id");
                string kindText = row.Str("kind");
                if (kindText == "Starter")
                {
                    string starterPoolId = OfficialRows.OptionalString(row, "poolId");
                    if (!string.IsNullOrEmpty(starterPoolId))
                        throw new OfficialCombatDataException(SchemaTableNames.RelicDef, id, "poolId", "Starter 유물은 poolId를 가질 수 없습니다.");
                    var starterFloors = OfficialRows.List(row, "eligibleFloors");
                    if (starterFloors != null && starterFloors.Count > 0)
                        throw new OfficialCombatDataException(SchemaTableNames.RelicDef, id, "eligibleFloors", "Starter 유물은 eligibleFloors를 가질 수 없습니다.");
                    foreach (var pool in pools)
                    {
                        if ((pool.Key == RelicPoolIds.Normal || pool.Key == RelicPoolIds.Boss)
                            && pool.Value.Contains(id, StringComparer.Ordinal))
                            throw new OfficialCombatDataException(SchemaTableNames.PoolDef, pool.Key, "entries", $"Starter 유물은 보상 풀에 포함될 수 없습니다: {id}");
                    }
                    catalog.Add(new RelicDefinition(id, RelicCategory.Starter, null, null));
                    continue;
                }
                RelicCategory category = kindText == "Boss" ? RelicCategory.Boss
                    : kindText == "Normal" ? RelicCategory.Normal
                    : throw new OfficialCombatDataException(SchemaTableNames.RelicDef, id, "kind", $"지원하지 않는 유물 종류: {kindText}");
                string poolId = OfficialRows.RequiredString(row, SchemaTableNames.RelicDef, "poolId");
                if (!pools.TryGetValue(poolId, out var poolEntries) || !poolEntries.Contains(id, StringComparer.Ordinal))
                    throw new OfficialCombatDataException(SchemaTableNames.RelicDef, id, "poolId", $"유물이 소속 풀 {poolId}에 없습니다.");
                var floorsRaw = OfficialRows.List(row, "eligibleFloors");
                if (floorsRaw == null || floorsRaw.Count == 0)
                    throw new OfficialCombatDataException(SchemaTableNames.RelicDef, id, "eligibleFloors", "유물 적격 층이 비어 있습니다.");
                var floors = floorsRaw.Select(v => Convert.ToInt32(v, CultureInfo.InvariantCulture)).ToArray();
                catalog.Add(new RelicDefinition(id, category, poolId, floors));
            }
            return catalog;
        }

        private static Dictionary<string, OfficialClassStartConfig> BuildOfficialClassConfigs(
            IEnumerable<DataRow> classRows,
            Dictionary<string, IReadOnlyList<string>> pools,
            Dictionary<string, DataRow> cardsById,
            RelicCatalog relics)
        {
            var result = new Dictionary<string, OfficialClassStartConfig>(StringComparer.Ordinal);
            var seenStartRelics = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in classRows)
            {
                string classId = row.Str("id");
                string shortCode = NormalizeClassCode(classId);
                string displayName = OfficialRows.RequiredString(row, SchemaTableNames.ClassDef, "displayName");
                int baseCrystal = ReadPositiveInt(row, SchemaTableNames.ClassDef, classId, "baseCrystal");
                int handLimit = ReadPositiveInt(row, SchemaTableNames.ClassDef, classId, "handLimit");
                int startDeckSize = ReadPositiveInt(row, SchemaTableNames.ClassDef, classId, "startDeckSize");
                string startRelicId = OfficialRows.RequiredString(row, SchemaTableNames.ClassDef, "startRelicId");
                if (!relics.TryGet(startRelicId, out var startRelicDef) || startRelicDef.Category != RelicCategory.Starter)
                    throw new OfficialCombatDataException(SchemaTableNames.ClassDef, classId, "startRelicId", $"유효한 Starter 유물 ID가 아닙니다: {startRelicId}");
                if (!seenStartRelics.Add(startRelicId))
                    throw new OfficialCombatDataException(SchemaTableNames.ClassDef, classId, "startRelicId", $"시작 유물이 다른 클래스와 중복 연결되었습니다: {startRelicId}");
                string startPoolId = "POOL.START." + shortCode;
                if (!pools.TryGetValue(startPoolId, out var entries) || entries.Count == 0)
                    throw new OfficialCombatDataException(SchemaTableNames.PoolDef, startPoolId, "entries", $"클래스 시작 풀이 없습니다: {startPoolId}");

                // RD-15 R3-A: 해당 클래스 시작 몬스터 5 + 해당 클래스 시작 스킬 2 + 공통 시작 스킬 각 1 = 10
                var deck = new List<string>();
                foreach (string cid in entries)
                {
                    if (!cardsById.TryGetValue(cid, out var card))
                        throw new OfficialCombatDataException(SchemaTableNames.PoolDef, startPoolId, "entries", $"미등록 시작 카드: {cid}");
                    string cKind = card.Str("kind");
                    string owner = card.Str("classId");
                    int copies = cKind == "Monster" && owner == classId ? 5
                        : cKind == "Skill" && owner == classId ? 2
                        : cKind == "Skill" && owner == "COM" ? 1
                        : throw new OfficialCombatDataException(SchemaTableNames.PoolDef, startPoolId, "entries", $"시작 덱 수량 규칙 불일치: {cid}");
                    for (int i = 0; i < copies; i++) deck.Add(cid);
                }
                if (deck.Count != startDeckSize)
                    throw new OfficialCombatDataException(SchemaTableNames.ClassDef, classId, "startDeckSize", $"전개된 시작 덱 크기({deck.Count})와 startDeckSize({startDeckSize}) 불일치");

                result[shortCode] = new OfficialClassStartConfig(
                    classId, shortCode, displayName, baseCrystal, handLimit, startDeckSize,
                    new ReadOnlyCollection<string>(deck), startRelicId);
            }
            foreach (var def in relics.All)
            {
                if (def.Category == RelicCategory.Starter && !seenStartRelics.Contains(def.Id))
                    throw new OfficialCombatDataException(SchemaTableNames.RelicDef, def.Id, "id", $"클래스에 연결되지 않은 Starter 유물입니다: {def.Id}");
            }
            return result;
        }

        private static Dictionary<string, OfficialEventDef> BuildOfficialEvents(IEnumerable<DataRow> eventRows)
        {
            var result = new Dictionary<string, OfficialEventDef>(StringComparer.Ordinal);
            foreach (var row in eventRows)
            {
                string id = row.Str("id");
                string displayName = OfficialRows.RequiredString(row, SchemaTableNames.EventDef, "displayName");
                string kind = OfficialRows.RequiredString(row, SchemaTableNames.EventDef, "kind");
                var floorsRaw = OfficialRows.List(row, "eligibleFloors");
                if (floorsRaw == null || floorsRaw.Count == 0)
                    throw new OfficialCombatDataException(SchemaTableNames.EventDef, id, "eligibleFloors", "이벤트 적격 층이 비어 있습니다.");
                var floors = floorsRaw.Select(v => Convert.ToInt32(v, CultureInfo.InvariantCulture)).ToArray();
                int weight = ReadPositiveInt(row, SchemaTableNames.EventDef, id, "weight");
                string nodeBuffPoolId = OfficialRows.OptionalString(row, "nodeBuffPoolId");
                int? hpCost = row.TryGetRaw("option1HpCost", out object hpObj) ? ToNullableInt(hpObj) : null;
                result[id] = new OfficialEventDef(id, displayName, kind, new ReadOnlyCollection<int>(floors), weight, nodeBuffPoolId, hpCost);
            }
            return result;
        }

        private static IReadOnlyList<OfficialMapSlotDef> BuildOfficialMapSlots(
            IEnumerable<DataRow> slotRows,
            OfficialCombatCatalog combat)
        {
            var list = new List<OfficialMapSlotDef>();
            foreach (var row in slotRows)
            {
                string id = row.Str("id");
                int floor = ReadPositiveInt(row, SchemaTableNames.MapSlotTemplate, id, "floor");
                int pos = ReadPositiveInt(row, SchemaTableNames.MapSlotTemplate, id, "position");
                string kind = OfficialRows.RequiredString(row, SchemaTableNames.MapSlotTemplate, "kind");
                string encId = OfficialRows.OptionalString(row, "encounterId");
                if (!string.IsNullOrEmpty(encId))
                    combat.Encounter(encId); // 공식 인카운터 존재 강제 (fail-closed)
                list.Add(new OfficialMapSlotDef(id, floor, pos, kind, encId));
            }
            return new ReadOnlyCollection<OfficialMapSlotDef>(list);
        }

        private static IReadOnlyList<OfficialEffectBinding> VerifyAllEffectBindings(
            ValidatedSchemaCatalog schema,
            Dictionary<string, List<string>> boundSkillEffects,
            Dictionary<string, List<string>> boundMonsterEffects,
            OfficialCombatCatalog combat)
        {
            var enemyBossOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var e in combat.Enemies)
            {
                if (e.AttackEffect != null)
                    AddOwner(enemyBossOwners, e.AttackEffect.EffectId, e.Id);
            }
            foreach (var p in combat.BossPatterns)
            {
                foreach (var s in p.Steps)
                {
                    if (s.AttackEffect != null)
                        AddOwner(enemyBossOwners, s.AttackEffect.EffectId, p.Id);
                }
            }
            foreach (var row in schema.RowsOf(SchemaTableNames.BossPatternDef))
            {
                string pid = row.Str("id");
                string p2 = OfficialRows.OptionalString(row, "phase2EffectId");
                if (!string.IsNullOrEmpty(p2))
                    AddOwner(enemyBossOwners, p2, pid);
            }

            var relicOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var row in schema.RowsOf(SchemaTableNames.RelicDef))
            {
                string eid = OfficialRows.OptionalString(row, "effectId");
                if (!string.IsNullOrEmpty(eid))
                    AddOwner(relicOwners, eid, row.Str("id"));
            }

            var nodeBuffOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var row in schema.RowsOf(SchemaTableNames.NodeBuffDef))
            {
                string eid = OfficialRows.OptionalString(row, "effectId");
                if (!string.IsNullOrEmpty(eid))
                    AddOwner(nodeBuffOwners, eid, row.Str("id"));
            }

            var bindings = new List<OfficialEffectBinding>();
            foreach (var eff in schema.RowsOf(SchemaTableNames.EffectDef))
            {
                string eid = eff.Str("id");
                string kind = eff.Str("kind");

                if (enemyBossOwners.TryGetValue(eid, out var ebOwners))
                {
                    bindings.Add(new OfficialEffectBinding(eid, kind, "Existing(IMP-087)", SchemaTableNames.EnemyDef, ebOwners.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray()));
                }
                else if (relicOwners.TryGetValue(eid, out var rOwners))
                {
                    bindings.Add(new OfficialEffectBinding(eid, kind, "Existing(Relic)", SchemaTableNames.RelicDef, rOwners.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray()));
                }
                else if (nodeBuffOwners.TryGetValue(eid, out var nbOwners))
                {
                    bindings.Add(new OfficialEffectBinding(eid, kind, "Existing(NodeBuff)", SchemaTableNames.NodeBuffDef, nbOwners.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray()));
                }
                else if (FusionSkillEffectIds.Contains(eid) && boundSkillEffects.TryGetValue(eid, out var f10Owners))
                {
                    bindings.Add(new OfficialEffectBinding(eid, kind, "Existing(F10-Fusion)", SchemaTableNames.CardDef, f10Owners.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray()));
                }
                else if (StartSkillEffectIds.Contains(eid) && boundSkillEffects.TryGetValue(eid, out var startOwners))
                {
                    bindings.Add(new OfficialEffectBinding(eid, kind, "Existing(Start+IMP-088)", SchemaTableNames.CardDef, startOwners.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray()));
                }
                else if (Imp082CompositeEffectIds.Contains(eid))
                {
                    if (boundSkillEffects.TryGetValue(eid, out var c82Owners))
                        bindings.Add(new OfficialEffectBinding(eid, kind, "Existing(IMP-082)", SchemaTableNames.CardDef, c82Owners.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray()));
                    else if (boundMonsterEffects.TryGetValue(eid, out var m82Owners))
                        bindings.Add(new OfficialEffectBinding(eid, kind, "Existing(IMP-082)", SchemaTableNames.AllyMonsterDef, m82Owners.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray()));
                    else
                        throw new OfficialCombatDataException(SchemaTableNames.EffectDef, eid, "id", "IMP-082 효과가 소유자에 연결되지 않았습니다.");
                }
                else if (TrapDataSchema.IsTrapEffectId(eid) && boundSkillEffects.TryGetValue(eid, out var trapOwners))
                {
                    bindings.Add(new OfficialEffectBinding(eid, kind, "IMP-093", SchemaTableNames.CardDef, trapOwners.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray()));
                }
                else if (OfficialCompositeSkillFamily.AssignedEffectIds.Contains(eid) && boundSkillEffects.TryGetValue(eid, out var s89Owners))
                {
                    bindings.Add(new OfficialEffectBinding(eid, kind, "IMP-089", SchemaTableNames.CardDef, s89Owners.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray()));
                }
                else if (OfficialMonsterTraits.AssignedEffectIds.Contains(eid) && boundMonsterEffects.TryGetValue(eid, out var m90Owners))
                {
                    bindings.Add(new OfficialEffectBinding(eid, kind, "IMP-090", SchemaTableNames.AllyMonsterDef, m90Owners.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray()));
                }
                else if (OfficialBeaHolMonsterTraitFamily.AssignedEffectIds.Contains(eid) && boundMonsterEffects.TryGetValue(eid, out var m91Owners))
                {
                    bindings.Add(new OfficialEffectBinding(eid, kind, "IMP-091", SchemaTableNames.AllyMonsterDef, m91Owners.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray()));
                }
                else if (boundSkillEffects.TryGetValue(eid, out var s88Owners))
                {
                    bindings.Add(new OfficialEffectBinding(eid, kind, "IMP-088", SchemaTableNames.CardDef, s88Owners.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray()));
                }
                else
                {
                    throw new OfficialCombatDataException(SchemaTableNames.EffectDef, eid, "id", $"실행 책임이 없거나 소유자에 바인딩되지 않은 EffectDef입니다 (fail-closed): {eid}");
                }
            }

            return new ReadOnlyCollection<OfficialEffectBinding>(bindings);
        }

        private static bool HasCardLevelEffects(DataRow cardRow) =>
            !string.IsNullOrEmpty(OfficialRows.OptionalString(cardRow, "effectId"))
            || (OfficialRows.List(cardRow, "effectIds")?.Count ?? 0) > 0;

        private static List<string> ReadOptionalEffectIds(DataRow row)
        {
            string single = OfficialRows.OptionalString(row, "effectId");
            if (!string.IsNullOrEmpty(single)) return new List<string> { single };
            var many = OfficialRows.List(row, "effectIds");
            if (many == null) return new List<string>();
            return many.Select(x => x as string).Where(s => !string.IsNullOrEmpty(s)).ToList();
        }

        private static string NormalizeClassCode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            return raw.StartsWith("CLASS.", StringComparison.Ordinal) ? raw.Substring("CLASS.".Length) : raw;
        }

        private static int ReadPositiveInt(DataRow row, string table, string id, string field)
        {
            if (!row.TryGetRaw(field, out object raw) || raw == null)
                throw new OfficialCombatDataException(table, id, field, $"{field}가 필요합니다.");
            int value = Convert.ToInt32(raw, CultureInfo.InvariantCulture);
            if (value <= 0)
                throw new OfficialCombatDataException(table, id, field, $"{field}는 양수여야 합니다: {value}");
            return value;
        }

        private static int ReadPositiveMapInt(IReadOnlyDictionary<string, object> map, string table, string id, string field)
        {
            string key = field.Contains('.') ? field.Substring(field.LastIndexOf('.') + 1) : field;
            if (map == null || !map.TryGetValue(key, out object raw) || raw == null)
                throw new OfficialCombatDataException(table, id, field, $"{field}가 필요합니다.");
            int value = Convert.ToInt32(raw, CultureInfo.InvariantCulture);
            if (value <= 0)
                throw new OfficialCombatDataException(table, id, field, $"{field}는 양수여야 합니다: {value}");
            return value;
        }

        private static int? ToNullableInt(object raw)
        {
            if (raw == null) return null;
            return Convert.ToInt32(raw, CultureInfo.InvariantCulture);
        }

        private static void AddOwner(Dictionary<string, List<string>> map, string key, string owner)
        {
            if (!map.TryGetValue(key, out var list))
                map[key] = list = new List<string>();
            list.Add(owner);
        }
    }
}
