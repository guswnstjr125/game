using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-042 (#204) 상태이상·노드 버프 staging 계약 (`statuses-buffs.xlsx`).
    /// 근거: RD-18 부록 §7·§8, RD-18 §6·§7·§11·§16.1, RD-10 §3 S02·§6 B01~B04, RD-16 §11.
    /// 데이터가 기존 Core 계약(노드 버프 공식 정의, 기간 표, 상태 상한, 전투 시작 순서)과 같은 값을 갖는지 대조한다.
    /// 런타임 동작 자체는 IMP-026A·026B 테스트(T10-01~T10-20)가 맡는다. 전투 시작 순서(층 → 노드 → 유물, NBP4)는
    /// Imp026bNodeBuffFloorDebuffPurifyContractTests.OfficialNodeBuffsB04_BattleStartOrder_...가 검증한다. Python 거부 사례 표는
    /// tools/test_check_catalog_staging_statuses_buffs.py와 같다.
    /// </summary>
    [Category("IMP_042")]
    public class Imp042StatusNodeBuffDataContractTests
    {
        private const string File = "statuses-buffs.xlsx";

        private static readonly Dictionary<string, string> StatusKinds = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["STATUS_BURN"] = "Burn", ["STATUS_POISON"] = "Poison", ["STATUS_WEAK"] = "Weak",
            ["STATUS_VULNERABLE"] = "Vulnerable", ["STATUS_SHIELD"] = "Shield", ["STATUS_BIND"] = "Bind",
            ["STATUS_STUN"] = "Stun", ["STATUS_CANNOT_HEAL"] = "CannotHeal",
        };

        // RD-10 S02·T02, StatusContainer: Burn·Poison 20, Shield 99. 기간형 상태는 스택 상한이 없다.
        private static readonly Dictionary<string, int> MaxStacks = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["STATUS_BURN"] = StatusContainer.MaxDotStacks, ["STATUS_POISON"] = StatusContainer.MaxDotStacks,
            ["STATUS_SHIELD"] = StatusContainer.MaxShield,
        };

        // 노드 버프 정의 → (Core 공식 정의, EffectDef.kind)
        private static readonly Dictionary<string, (NodeBuffDefinition core, string effectKind)> NodeBuffs =
            new Dictionary<string, (NodeBuffDefinition, string)>(StringComparer.Ordinal)
            {
                [NodeBuffIds.AllyAtk] = (NodeBuffDefinition.OfficialAllyAtk, "AllyAtkAdd"),
                [NodeBuffIds.FirstCrystal] = (NodeBuffDefinition.OfficialFirstCrystal, "CrystalGain"),
                [NodeBuffIds.PlayerShield] = (NodeBuffDefinition.OfficialPlayerShield, "Shield"),
            };

        private static string EffectIdOf(string buffId) => "EFF.NB." + buffId.Substring("NB.".Length);

        // ---------- 공용 도우미 ----------

        private static string RepoRoot()
        {
            foreach (string start in new[] { TestContext.CurrentContext.TestDirectory, Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var dir = new DirectoryInfo(start);
                while (dir != null)
                {
                    if (System.IO.File.Exists(Path.Combine(dir.FullName, "DarkLegion", "CatalogStaging", "classes.xlsx")))
                        return dir.FullName;
                    dir = dir.Parent;
                }
            }
            Assert.Fail("저장소 루트를 찾을 수 없습니다.");
            return null;
        }

        private static readonly Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>> RawCache =
            new Dictionary<string, Dictionary<string, List<Dictionary<string, object>>>>(StringComparer.Ordinal);

        /// <summary>시트를 한 번만 읽고, 호출마다 고칠 수 있는 깊은 복사본을 준다.</summary>
        private static Dictionary<string, List<Dictionary<string, object>>> Raw(string file)
        {
            if (!RawCache.TryGetValue(file, out var cached))
            {
                string path = Path.Combine(RepoRoot(), "DarkLegion", "CatalogStaging", file);
                Assert.IsTrue(System.IO.File.Exists(path), file + " 파일이 없습니다.");
                cached = Imp038ClassStartDeckDataContractTests.ReadWorkbook(path);
                RawCache[file] = cached;
            }
            return cached.ToDictionary(kv => kv.Key,
                kv => kv.Value.Select(r => r.ToDictionary(c => c.Key, c => c.Value is IReadOnlyList<object> list ? (object)list.ToList() : c.Value, StringComparer.Ordinal)).ToList(),
                StringComparer.Ordinal);
        }

        private static CatalogStagingDocument Document(string file, Action<Dictionary<string, List<Dictionary<string, object>>>> edit = null)
        {
            var sheets = Raw(file);
            edit?.Invoke(sheets);
            var tables = new Dictionary<string, IReadOnlyList<DataRow>>(StringComparer.Ordinal);
            foreach (var kv in sheets)
                tables[kv.Key] = kv.Value.Select(r => new DataRow(new Dictionary<string, object>(r, StringComparer.Ordinal))).ToArray();
            return new CatalogStagingDocument(file, tables);
        }

        private static Dictionary<string, Dictionary<string, object>> ById(List<Dictionary<string, object>> rows) =>
            rows.ToDictionary(r => (string)r["id"], StringComparer.Ordinal);

        private static object Norm(object value)
        {
            if (!(value is double d)) return value;
            Assert.AreEqual(Math.Floor(d), d, "정수 칸에 소수가 있습니다: " + d);
            return (int)d;
        }

        private static string AppendixPath() => Path.Combine(RepoRoot(), "docs", "redesign", "RD-18_부록_콘텐츠_ID_등록표.md");

        /// <summary>부록 한 절의 정식 ID → 이름.</summary>
        private static Dictionary<string, string> AppendixRows(string sectionPrefix)
        {
            var rows = new Dictionary<string, string>(StringComparer.Ordinal);
            string section = "";
            foreach (string line in System.IO.File.ReadAllLines(AppendixPath()))
            {
                if (line.StartsWith("## ", StringComparison.Ordinal)) { section = line; continue; }
                if (!section.StartsWith(sectionPrefix, StringComparison.Ordinal) || !line.StartsWith("| `", StringComparison.Ordinal)) continue;
                string[] cols = line.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                rows[cols[0].Trim('`')] = cols[1];
            }
            return rows;
        }

        /// <summary>RD-18 부록에서 정적 ID → 종류 (Python load_official_registry와 같은 규칙, 이 도메인이 다루는 종류만).</summary>
        private static Dictionary<string, StaticContentKind> OfficialRegistry()
        {
            var registry = new Dictionary<string, StaticContentKind>(StringComparer.Ordinal);
            foreach (var kv in AppendixRows("## 7."))
            {
                if (kv.Key.StartsWith("CLASS.", StringComparison.Ordinal)) registry[kv.Key] = StaticContentKind.Class;
                else if (kv.Key.StartsWith("STATUS_", StringComparison.Ordinal)) registry[kv.Key] = StaticContentKind.Status;
                else if (kv.Key.StartsWith("POOL.", StringComparison.Ordinal)) registry[kv.Key] = StaticContentKind.Pool;
                else if (kv.Key.StartsWith("FD.", StringComparison.Ordinal)) registry[kv.Key] = StaticContentKind.FloorEffect;
            }
            foreach (string id in AppendixRows("## 8.").Keys) registry[id] = StaticContentKind.NodeBuff;
            return registry;
        }

        // ---------- 공식 자료 대조 (T07) ----------

        [Test]
        public void Workbook_OwnsOnlyRd18Tables()
        {
            var raw = Raw(File);
            var counts = raw.ToDictionary(kv => kv.Key, kv => kv.Value.Count);
            CollectionAssert.AreEquivalent(new Dictionary<string, int>
            {
                [SchemaTableNames.StatusDef] = 8, [SchemaTableNames.FloorEffectDef] = 1, [SchemaTableNames.NodeBuffDef] = 3,
                [SchemaTableNames.PoolDef] = 1, [SchemaTableNames.EffectDef] = 3,
            }, counts);
        }

        [Test]
        public void StatusRows_MatchAppendixAndCoreCaps()
        {
            var official = AppendixRows("## 7.").Where(kv => kv.Key.StartsWith("STATUS_", StringComparison.Ordinal))
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            CollectionAssert.AreEquivalent(StatusKinds.Keys, official.Keys);
            var rows = ById(Raw(File)[SchemaTableNames.StatusDef]);
            CollectionAssert.AreEquivalent(StatusKinds.Keys, rows.Keys);
            foreach (var kv in rows)
            {
                Assert.AreEqual(official[kv.Key], kv.Value["displayName"], kv.Key);
                Assert.AreEqual(StatusKinds[kv.Key], kv.Value["kind"], kv.Key);
                MaxStacks.TryGetValue(kv.Key, out int cap);
                Assert.AreEqual(MaxStacks.ContainsKey(kv.Key) ? (object)cap : null, kv.Value.TryGetValue("maxStacks", out object raw) ? Norm(raw) : null, kv.Key);
                CollectionAssert.IsSubsetOf(kv.Value.Keys, new[] { "id", "displayName", "kind", "maxStacks" }, kv.Key);
            }
            // 데이터 종류가 Core 상태 표현과 같은 이름인지 (CannotHeal은 RuntimeUnit 플래그)
            foreach (string kind in StatusKinds.Values.Where(k => k != "CannotHeal"))
                Assert.IsTrue(Enum.TryParse(kind, out StatusType _), kind);
        }

        [Test]
        public void CrusadePressureRow_IsFloorFourHandler()
        {
            Assert.AreEqual("성전 압박", AppendixRows("## 7.")[SchemaInvariants.CrusadePressureId]);
            var rows = Raw(File)[SchemaTableNames.FloorEffectDef];
            Assert.AreEqual(1, rows.Count);
            var row = rows[0];
            Assert.AreEqual(SchemaInvariants.CrusadePressureId, row["id"]);
            Assert.AreEqual("성전 압박", row["displayName"]);
            Assert.AreEqual("FloorDebuff", row["kind"]);
            Assert.AreEqual(4, Norm(row["floor"]));
            Assert.AreEqual("CrusadePressure", row["effectId"]);
            Assert.AreEqual(5, row.Count);
        }

        [Test]
        public void NodeBuffRows_MatchAppendixAndCoreDefinitions()
        {
            var official = AppendixRows("## 8.");
            CollectionAssert.AreEquivalent(NodeBuffs.Keys, official.Keys);
            var rows = ById(Raw(File)[SchemaTableNames.NodeBuffDef]);
            CollectionAssert.AreEquivalent(NodeBuffs.Keys, rows.Keys);
            foreach (var kv in NodeBuffs)
            {
                var row = rows[kv.Key];
                Assert.AreEqual(official[kv.Key], row["displayName"], kv.Key);
                Assert.AreEqual("NodeBuff", row["kind"], kv.Key);
                Assert.AreEqual(kv.Value.core.Value, Norm(row["value"]), kv.Key);
                Assert.AreEqual(kv.Value.core.PoolId, row["poolId"], kv.Key);
                Assert.AreEqual(EffectIdOf(kv.Key), row["effectId"], kv.Key);
                Assert.AreEqual(6, row.Count, kv.Key);
                Assert.IsTrue(NodeBuffDefinition.TryGetOfficial(kv.Key, out var core));
                Assert.AreSame(kv.Value.core, core);
            }
            Assert.AreEqual(1, NodeBuffs[NodeBuffIds.AllyAtk].core.Value);
            Assert.AreEqual(1, NodeBuffs[NodeBuffIds.FirstCrystal].core.Value);
            Assert.AreEqual(4, NodeBuffs[NodeBuffIds.PlayerShield].core.Value);
        }

        [Test]
        public void EffectRows_MatchNodeBuffValues()
        {
            var names = AppendixRows("## 8.");
            var rows = ById(Raw(File)[SchemaTableNames.EffectDef]);
            CollectionAssert.AreEquivalent(NodeBuffs.Keys.Select(EffectIdOf), rows.Keys);
            foreach (var kv in NodeBuffs)
            {
                var row = rows[EffectIdOf(kv.Key)];
                Assert.AreEqual(names[kv.Key], row["displayName"], kv.Key);
                Assert.AreEqual(kv.Value.effectKind, row["kind"], kv.Key);
                Assert.AreEqual(kv.Value.core.Value, Norm(row["amount"]), kv.Key);
                Assert.AreEqual(4, row.Count, kv.Key);
            }
            var refs = Raw(File)[SchemaTableNames.NodeBuffDef].Select(r => (string)r["effectId"]).ToArray();
            CollectionAssert.AreEquivalent(rows.Keys, refs);
        }

        [Test]
        public void NodeBuffPool_ListsThreeDefinitions()
        {
            Assert.AreEqual("노드 버프 공통 풀", AppendixRows("## 7.")[SchemaInvariants.NodeBuffPoolId]);
            var rows = Raw(File)[SchemaTableNames.PoolDef];
            Assert.AreEqual(1, rows.Count);
            Assert.AreEqual(SchemaInvariants.NodeBuffPoolId, rows[0]["id"]);
            Assert.AreEqual("NodeBuff", rows[0]["kind"]);
            CollectionAssert.AreEqual(new[] { NodeBuffIds.AllyAtk, NodeBuffIds.FirstCrystal, NodeBuffIds.PlayerShield },
                ((IReadOnlyList<object>)rows[0]["entries"]).Cast<string>().ToArray());
        }

        [Test]
        public void DurationTable_StaysInCoreAndOutOfRows()
        {
            // RD-10 B01·RD-18 §7: 1노드 70%, 2노드 25%, 3노드 5%. 기대 1.35노드. 정의 행에는 복사하지 않는다.
            Assert.AreEqual(70, NodeBuffDurationTable.Weight1Node);
            Assert.AreEqual(25, NodeBuffDurationTable.Weight2Nodes);
            Assert.AreEqual(5, NodeBuffDurationTable.Weight3Nodes);
            Assert.AreEqual(100, NodeBuffDurationTable.TotalWeight);
            Assert.AreEqual(1.35, NodeBuffDurationTable.ExpectedDuration, 1e-9);
            var durations = Enumerable.Range(0, 100).Select(NodeBuffDurationTable.DurationFromRoll).ToArray();
            Assert.AreEqual(new[] { 70, 25, 5 }, new[] { durations.Count(d => d == 1), durations.Count(d => d == 2), durations.Count(d => d == 3) });
            foreach (var table in new[] { SchemaTableNames.NodeBuffDef, SchemaTableNames.EffectDef, SchemaTableNames.PoolDef })
                foreach (var row in Raw(File)[table])
                    CollectionAssert.IsEmpty(row.Keys.Intersect(new[] { "durationProbs", "duration", "remainingNodes", "classId", "effectIds" }), table);
        }

        // ---------- staging 검증 ----------

        [Test]
        public void Staging_Alone_ResolvesInternally()
        {
            var result = CatalogStagingValidator.Validate(new[] { Document(File) }, OfficialRegistry());
            Assert.IsTrue(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.ToString())));
            CollectionAssert.IsEmpty(result.PendingExternalReferences);
            // POOL.NODE_BUFF.entries 3 + NodeBuffDef.poolId 3 + NodeBuffDef.effectId 3 (FIX-QA-05: 승인 staging 참조 검사).
            // FD.CRUSADE_PRESSURE.effectId는 HandlerId라 참조 수에 넣지 않는다 (Python test_alone_resolves_internally와 같은 수).
            Assert.AreEqual(9, result.ResolvedInternalReferenceCount);
        }

        // ---------- 거부 사례 (Python StatusBuffMutationTests와 같은 표) ----------

        private static IReadOnlyList<DataValidationError> ErrorsFor(Action<Dictionary<string, List<Dictionary<string, object>>>> edit)
        {
            var result = CatalogStagingValidator.Validate(new[] { Document(File, edit) }, OfficialRegistry());
            Assert.IsFalse(result.IsValid, "변형 데이터가 통과했습니다");
            return result.Errors;
        }

        private static void AssertRejects(string recordId, string field, Action<Dictionary<string, List<Dictionary<string, object>>>> edit)
        {
            var errors = ErrorsFor(edit);
            Assert.IsTrue(errors.Any(e => e.RecordId == recordId && (e.Field ?? "").StartsWith(field, StringComparison.Ordinal)),
                $"{recordId}.{field}: " + string.Join(" | ", errors.Select(e => e.ToString())));
        }

        private static Dictionary<string, object> Pool(Dictionary<string, List<Dictionary<string, object>>> t) => t[SchemaTableNames.PoolDef][0];

        [Test]
        public void Rejects_PoolEntryProblems()
        {
            AssertRejects(SchemaInvariants.NodeBuffPoolId, "entries[2]", t => t[SchemaTableNames.NodeBuffDef].RemoveAt(2));
            AssertRejects(SchemaInvariants.NodeBuffPoolId, "entries[0]", t => Pool(t)["entries"] = new List<object> { "STATUS_BURN", NodeBuffIds.FirstCrystal, NodeBuffIds.PlayerShield });
            AssertRejects(SchemaInvariants.NodeBuffPoolId, "entries[0]", t => Pool(t)["entries"] = new List<object> { "NB.UNKNOWN", NodeBuffIds.FirstCrystal, NodeBuffIds.PlayerShield });
            AssertRejects(SchemaInvariants.NodeBuffPoolId, "entries[1]", t => Pool(t)["entries"] = new List<object> { NodeBuffIds.AllyAtk, NodeBuffIds.AllyAtk });
            AssertRejects(SchemaInvariants.NodeBuffPoolId, "kind", t => Pool(t)["kind"] = "Buff");
        }

        [Test]
        public void Rejects_ForbiddenOwnershipAndDuplicates()
        {
            AssertRejects("STATUS_TAUNT", "id", t => t[SchemaTableNames.StatusDef].Add(new Dictionary<string, object> { ["id"] = "STATUS_TAUNT", ["displayName"] = "Taunt", ["kind"] = "Taunt" }));
            AssertRejects("EFF.NEC.SK01", "ownerDomain", t => t[SchemaTableNames.EffectDef].Add(new Dictionary<string, object> { ["id"] = "EFF.NEC.SK01", ["displayName"] = "x", ["kind"] = "Shield", ["amount"] = 1.0 }));
            AssertRejects("STATUS_BURN", "id", t => t[SchemaTableNames.StatusDef].Add(new Dictionary<string, object>(t[SchemaTableNames.StatusDef][0])));
            AssertRejects(NodeBuffIds.AllyAtk, "id", t => t[SchemaTableNames.EffectDef].Add(new Dictionary<string, object> { ["id"] = NodeBuffIds.AllyAtk, ["displayName"] = "x", ["kind"] = "Shield", ["amount"] = 1.0 }));
        }

        [Test]
        public void Rejects_EffectRowWrongTypeAndRequiredFields()
        {
            AssertRejects("EFF.NB.ALLY_ATK", "kind", t => t[SchemaTableNames.EffectDef][0]["kind"] = "AtkUp");
            AssertRejects("EFF.NB.PLAYER_SHIELD", "amount", t => t[SchemaTableNames.EffectDef][2]["amount"] = -4.0);
            AssertRejects(NodeBuffIds.AllyAtk, "displayName", t => t[SchemaTableNames.NodeBuffDef][0].Remove("displayName"));
            AssertRejects("STATUS_BURN", "kind", t => t[SchemaTableNames.StatusDef][0].Remove("kind"));
        }

        [Test]
        public void Rejects_SheetOutsideDomain()
        {
            var errors = ErrorsFor(t => t[SchemaTableNames.RelicDef] = new List<Dictionary<string, object>>
            {
                new Dictionary<string, object> { ["id"] = "RD17-N01", ["displayName"] = "x", ["kind"] = "Normal" }
            });
            Assert.IsTrue(errors.Any(e => e.Table == SchemaTableNames.RelicDef && e.RecordId == File && e.Field == "table"), string.Join(" | ", errors.Select(e => e.ToString())));
        }

        // ---------- 전체 카탈로그 스키마 검증기 (IMP-044 조립 경로가 쓰는 같은 규칙, RD-18 §6·§7·§11) ----------

        private static SchemaValidationResult ValidateDomainSchema(Action<Dictionary<string, List<Dictionary<string, object>>>> edit = null)
        {
            var sheets = Raw(File);
            edit?.Invoke(sheets);
            var data = new GameData(SchemaTableNames.All.Select(name => new DataSheet(name, "test",
                sheets.TryGetValue(name, out var rows)
                    ? rows.Select(r => new DataRow(new Dictionary<string, object>(r, StringComparer.Ordinal))).ToList()
                    : new List<DataRow>())).ToArray());
            return GameDataLoader.ValidateSchema(data, SchemaValidationOptions.StructuralOnly);
        }

        [Test]
        public void FullSchema_AcceptsDomainRows()
        {
            var result = ValidateDomainSchema();
            Assert.IsTrue(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.ToString())));
        }

        [Test]
        public void FullSchema_RejectsInvalidStatusNodeBuffAndFloorRows()
        {
            void Expect(string table, string id, string field, Action<Dictionary<string, List<Dictionary<string, object>>>> edit)
            {
                var result = ValidateDomainSchema(edit);
                Assert.IsTrue(result.Errors.Any(e => e.Table == table && e.RecordId == id && (e.Field ?? "").StartsWith(field, StringComparison.Ordinal)),
                    $"{table}/{id}.{field}: " + string.Join(" | ", result.Errors.Select(e => e.ToString())));
            }

            Dictionary<string, object> Buff(Dictionary<string, List<Dictionary<string, object>>> t, int i) => t[SchemaTableNames.NodeBuffDef][i];
            string nb = SchemaTableNames.NodeBuffDef;

            Expect(nb, NodeBuffIds.AllyAtk, "value", t => Buff(t, 0)["value"] = 0.0);
            Expect(nb, NodeBuffIds.AllyAtk, "durationProbs", t => Buff(t, 0)["durationProbs"] = new List<object> { "70", "25", "5" });
            Expect(nb, NodeBuffIds.AllyAtk, "classId", t => Buff(t, 0)["classId"] = "CLASS.NEC");
            Expect(nb, NodeBuffIds.AllyAtk, "poolId", t => Buff(t, 0)["poolId"] = "POOL.COMMON");
            Expect(nb, NodeBuffIds.AllyAtk, "effectId", t => Buff(t, 0)["effectId"] = "STATUS_BURN");
            Expect(nb, NodeBuffIds.AllyAtk, "effectId", t => Buff(t, 0)["effectId"] = SchemaInvariants.CrusadePressureId);
            Expect(nb, NodeBuffIds.AllyAtk, "effectId", t => Buff(t, 0)["effectId"] = "Sacrifice");
            Expect(nb, NodeBuffIds.AllyAtk, "effectId", t => Buff(t, 0)["effectId"] = "EFF.NB.MISSING");
            Expect(nb, NodeBuffIds.AllyAtk, "effectId", t => Buff(t, 0).Remove("effectId"));
            Expect(SchemaTableNames.StatusDef, "STATUS_BURN", "maxStacks", t => t[SchemaTableNames.StatusDef][0]["maxStacks"] = 19.0);
            Expect(SchemaTableNames.StatusDef, "STATUS_SHIELD", "maxStacks", t => t[SchemaTableNames.StatusDef].First(r => (string)r["id"] == "STATUS_SHIELD")["maxStacks"] = 98.0);
            Expect(SchemaTableNames.StatusDef, "STATUS_BURN", "kind", t => t[SchemaTableNames.StatusDef][0]["kind"] = "Silenced");
            Expect(SchemaTableNames.FloorEffectDef, SchemaInvariants.CrusadePressureId, "floor", t => t[SchemaTableNames.FloorEffectDef][0]["floor"] = 0.0);
            Expect(SchemaTableNames.FloorEffectDef, SchemaInvariants.CrusadePressureId, "kind", t => t[SchemaTableNames.FloorEffectDef][0]["kind"] = "Debuff");
            Expect(SchemaTableNames.PoolDef, SchemaInvariants.NodeBuffPoolId, "id", t => t[SchemaTableNames.PoolDef].Clear());
        }

        // ---------- FIX-QA-05 (#379, IMP-042 PM-CHECK-01 이행): 승인 staging 판정과 C#·Python 의미 판정 일치 ----------
        // ParityCases는 tools/test_check_catalog_staging_statuses_buffs.py PARITY_CASES와 같은 표다 (이름·변형·기대 판정).
        // 기대값은 (테이블, ID, 필드) 거부 대상 집합과 PendingExternal 목록이며, 오류 문장은 비교하지 않는다 (PM-04).

        private delegate void Edit(Dictionary<string, List<Dictionary<string, object>>> t);

        private static Dictionary<string, object> RowOf(Dictionary<string, List<Dictionary<string, object>>> t, string table, string id) =>
            t[table].First(r => (string)r["id"] == id);

        private static Edit Set(string table, string id, string field, object value) => t => RowOf(t, table, id)[field] = value;
        private static Edit Drop(string table, string id, string field) => t => RowOf(t, table, id).Remove(field);
        private static Edit RemoveRow(string table, string id) => t => t[table].RemoveAll(r => (string)r["id"] == id);
        private static Edit AddRow(string table, Dictionary<string, object> row) => t => t[table].Add(new Dictionary<string, object>(row, StringComparer.Ordinal));
        private static Edit Seq(params Edit[] edits) => t => { foreach (var e in edits) e(t); };

        private const string S = SchemaTableNames.StatusDef, F = SchemaTableNames.FloorEffectDef, N = SchemaTableNames.NodeBuffDef, E = SchemaTableNames.EffectDef;
        private const string FD = SchemaInvariants.CrusadePressureId;

        private static (string, string, string)[] T(params (string, string, string)[] targets) => targets;
        private static (string, string, string, string)[] P(params (string, string, string, string)[] pending) => pending;
        private static readonly (string, string, string)[] None = new (string, string, string)[0];
        private static readonly (string, string, string, string)[] NoPending = new (string, string, string, string)[0];

        private static readonly (string name, Edit edit, (string, string, string)[] expected, (string, string, string, string)[] pending)[] ParityCases =
        {
            // C01~C04 StatusDef (PMD-A14-1)
            ("status_kind_unapproved", Set(S, "STATUS_BURN", "kind", "Silenced"), T((S, "STATUS_BURN", "kind")), NoPending),
            ("status_kind_forbidden_taunt", Set(S, "STATUS_WEAK", "kind", "Taunt"), T((S, "STATUS_WEAK", "kind")), NoPending),
            ("burn_max_stacks_19", Set(S, "STATUS_BURN", "maxStacks", 19.0), T((S, "STATUS_BURN", "maxStacks")), NoPending),
            ("burn_max_stacks_21", Set(S, "STATUS_BURN", "maxStacks", 21.0), T((S, "STATUS_BURN", "maxStacks")), NoPending),
            ("poison_max_stacks_21", Set(S, "STATUS_POISON", "maxStacks", 21.0), T((S, "STATUS_POISON", "maxStacks")), NoPending),
            ("shield_max_stacks_98", Set(S, "STATUS_SHIELD", "maxStacks", 98.0), T((S, "STATUS_SHIELD", "maxStacks")), NoPending),
            ("shield_max_stacks_100", Set(S, "STATUS_SHIELD", "maxStacks", 100.0), T((S, "STATUS_SHIELD", "maxStacks")), NoPending),
            ("max_stacks_zero", Set(S, "STATUS_WEAK", "maxStacks", 0.0), T((S, "STATUS_WEAK", "maxStacks")), NoPending),
            ("max_stacks_decimal", Set(S, "STATUS_BURN", "maxStacks", 20.5), T((S, "STATUS_BURN", "maxStacks")), NoPending),
            ("max_stacks_string", Set(S, "STATUS_BURN", "maxStacks", "20"), T((S, "STATUS_BURN", "maxStacks")), NoPending),
            ("max_stacks_boolean", Set(S, "STATUS_SHIELD", "maxStacks", true), T((S, "STATUS_SHIELD", "maxStacks")), NoPending),
            ("max_stacks_missing_allowed", Seq(Drop(S, "STATUS_BURN", "maxStacks"), Drop(S, "STATUS_POISON", "maxStacks"), Drop(S, "STATUS_SHIELD", "maxStacks")), None, NoPending),
            ("max_stacks_other_status_allowed", Set(S, "STATUS_WEAK", "maxStacks", 5.0), None, NoPending),
            // C05~C07 FloorEffectDef
            ("floor_zero", Set(F, FD, "floor", 0.0), T((F, FD, "floor")), NoPending),
            ("floor_six", Set(F, FD, "floor", 6.0), T((F, FD, "floor")), NoPending),
            ("floor_decimal", Set(F, FD, "floor", 4.5), T((F, FD, "floor")), NoPending),
            ("floor_string", Set(F, FD, "floor", "4"), T((F, FD, "floor")), NoPending),
            ("floor_missing", Drop(F, FD, "floor"), T((F, FD, "floor")), NoPending),
            ("floor_one_allowed", Set(F, FD, "floor", 1.0), None, NoPending),
            ("floor_five_allowed", Set(F, FD, "floor", 5.0), None, NoPending),
            ("floor_kind_unapproved", Set(F, FD, "kind", "Debuff"), T((F, FD, "kind")), NoPending),
            ("floor_kind_rule_allowed", Set(F, FD, "kind", "FloorRule"), None, NoPending),
            ("floor_effect_status_reference", Set(F, FD, "effectId", "STATUS_BURN"), T((F, FD, "effectId")), NoPending),
            ("floor_effect_unregistered", Set(F, FD, "effectId", "EFF.UNKNOWN.X"), T((F, FD, "effectId")), NoPending),
            ("floor_effect_same_domain_missing", Set(F, FD, "effectId", "EFF.NB.MISSING"), T((F, FD, "effectId")), NoPending),
            ("floor_effect_optional", Drop(F, FD, "effectId"), None, NoPending),
            ("floor_effect_internal_effect_allowed", Set(F, FD, "effectId", "EFF.NB.ALLY_ATK"), None, NoPending),
            ("floor_effect_external_pending", Set(F, FD, "effectId", "EFF.NEC.SK01"), None, P((F, FD, "effectId", "EFF.NEC.SK01"))),
            // 기존 FIX-05 공용 카드 효과 참조 제한은 그대로 유지되고, 참조 자체는 다른 도메인 보류로 남는다 (PM-05)
            ("floor_effect_common_card_effect", Set(F, FD, "effectId", "EFF.COM.G02"), T((F, FD, "effectId")), P((F, FD, "effectId", "EFF.COM.G02"))),
            // C08~C13 NodeBuffDef
            ("buff_kind_unapproved", Set(N, NodeBuffIds.AllyAtk, "kind", "Buff"), T((N, NodeBuffIds.AllyAtk, "kind")), NoPending),
            ("buff_value_zero", Set(N, NodeBuffIds.AllyAtk, "value", 0.0), T((N, NodeBuffIds.AllyAtk, "value")), NoPending),
            ("buff_value_negative", Set(N, NodeBuffIds.FirstCrystal, "value", -1.0), T((N, NodeBuffIds.FirstCrystal, "value")), NoPending),
            ("buff_value_decimal", Set(N, NodeBuffIds.PlayerShield, "value", 4.5), T((N, NodeBuffIds.PlayerShield, "value")), NoPending),
            ("buff_value_string", Set(N, NodeBuffIds.AllyAtk, "value", "1"), T((N, NodeBuffIds.AllyAtk, "value")), NoPending),
            ("buff_value_boolean", Set(N, NodeBuffIds.AllyAtk, "value", true), T((N, NodeBuffIds.AllyAtk, "value")), NoPending),
            ("buff_value_missing", Drop(N, NodeBuffIds.AllyAtk, "value"), T((N, NodeBuffIds.AllyAtk, "value")), NoPending),
            ("buff_pool_missing", Drop(N, NodeBuffIds.AllyAtk, "poolId"), T((N, NodeBuffIds.AllyAtk, "poolId")), NoPending),
            ("buff_pool_other_pool", Set(N, NodeBuffIds.AllyAtk, "poolId", "POOL.COMMON"), T((N, NodeBuffIds.AllyAtk, "poolId")), P((N, NodeBuffIds.AllyAtk, "poolId", "POOL.COMMON"))),
            ("buff_pool_wrong_kind", Set(N, NodeBuffIds.AllyAtk, "poolId", "STATUS_BURN"), T((N, NodeBuffIds.AllyAtk, "poolId")), NoPending),
            ("buff_effect_missing", Drop(N, NodeBuffIds.AllyAtk, "effectId"), T((N, NodeBuffIds.AllyAtk, "effectId")), NoPending),
            ("buff_effect_handler", Set(N, NodeBuffIds.AllyAtk, "effectId", "Sacrifice"), T((N, NodeBuffIds.AllyAtk, "effectId")), NoPending),
            ("buff_effect_crusade_pressure", Set(N, NodeBuffIds.AllyAtk, "effectId", "CrusadePressure"), T((N, NodeBuffIds.AllyAtk, "effectId")), NoPending),
            ("buff_effect_status", Set(N, NodeBuffIds.AllyAtk, "effectId", "STATUS_BURN"), T((N, NodeBuffIds.AllyAtk, "effectId")), NoPending),
            ("buff_effect_floor_effect", Set(N, NodeBuffIds.AllyAtk, "effectId", FD), T((N, NodeBuffIds.AllyAtk, "effectId")), NoPending),
            ("buff_effect_unregistered", Set(N, NodeBuffIds.AllyAtk, "effectId", "EFF.NB.MISSING"), T((N, NodeBuffIds.AllyAtk, "effectId")), NoPending),
            ("buff_class_id_forbidden", Set(N, NodeBuffIds.AllyAtk, "classId", "CLASS.NEC"), T((N, NodeBuffIds.AllyAtk, "classId")), NoPending),
            ("buff_duration_probs_forbidden", Set(N, NodeBuffIds.AllyAtk, "durationProbs", "[70, 25, 5]"), T((N, NodeBuffIds.AllyAtk, "durationProbs")), NoPending),
            // C14~C15 공식 3종 대응 (PMD-A14-2, PM-01·PM-02)
            ("effect_kind_mismatch", Set(E, "EFF.NB.ALLY_ATK", "kind", "Shield"), T((E, "EFF.NB.ALLY_ATK", "kind")), NoPending),
            ("effect_kind_swapped", Set(E, "EFF.NB.FIRST_CRYSTAL", "kind", "AllyAtkAdd"), T((E, "EFF.NB.FIRST_CRYSTAL", "kind")), NoPending),
            ("buff_value_only", Set(N, NodeBuffIds.PlayerShield, "value", 5.0), T((N, NodeBuffIds.PlayerShield, "value")), NoPending),
            ("effect_amount_only", Set(E, "EFF.NB.PLAYER_SHIELD", "amount", 5.0), T((E, "EFF.NB.PLAYER_SHIELD", "amount")), NoPending),
            ("effect_amount_missing", Drop(E, "EFF.NB.FIRST_CRYSTAL", "amount"), T((E, "EFF.NB.FIRST_CRYSTAL", "amount")), NoPending),
            ("pm01_value_and_amount_same_wrong", Seq(Set(N, NodeBuffIds.PlayerShield, "value", 5.0), Set(E, "EFF.NB.PLAYER_SHIELD", "amount", 5.0)),
                T((N, NodeBuffIds.PlayerShield, "value"), (E, "EFF.NB.PLAYER_SHIELD", "amount")), NoPending),
            ("pm02_same_kind_other_effect", Seq(
                AddRow(E, new Dictionary<string, object> { ["id"] = "EFF.NB.ALLY_ATK_ALT", ["displayName"] = "x", ["kind"] = "AllyAtkAdd", ["amount"] = 1.0 }),
                Set(N, NodeBuffIds.AllyAtk, "effectId", "EFF.NB.ALLY_ATK_ALT")), T((N, NodeBuffIds.AllyAtk, "effectId")), NoPending),
            ("official_effect_swapped", Set(N, NodeBuffIds.AllyAtk, "effectId", "EFF.NB.FIRST_CRYSTAL"), T((N, NodeBuffIds.AllyAtk, "effectId")), NoPending),
            // C16~C17 같은 도메인 참조 누락
            ("same_domain_effect_row_missing", RemoveRow(E, "EFF.NB.FIRST_CRYSTAL"), T((N, NodeBuffIds.FirstCrystal, "effectId")), NoPending),
            ("same_domain_pool_row_missing", t => t.Remove(SchemaTableNames.PoolDef),
                T((N, NodeBuffIds.AllyAtk, "poolId"), (N, NodeBuffIds.FirstCrystal, "poolId"), (N, NodeBuffIds.PlayerShield, "poolId")), NoPending),
        };

        [Test]
        public void Staging_ApprovedContract_MatchesPythonParityTable()
        {
            // Python validate_workbooks와 같은 전체 부록 등록표를 쓴다 (다른 도메인 보류 판정 비교, PM-05).
            var fullRegistry = Imp039bEleCardDataContractTests.OfficialRegistry();
            var failures = new List<string>();
            foreach (var c in ParityCases)
            {
                var result = CatalogStagingValidator.Validate(new[] { Document(File, t => c.edit(t)) }, fullRegistry);
                var actual = new HashSet<(string, string, string)>(result.Errors.Select(e => (e.Table, e.RecordId, e.Field ?? "")));
                var expected = new HashSet<(string, string, string)>(c.expected);
                var actualPending = result.PendingExternalReferences
                    .Select(p => (p.SourceTable, p.SourceId, p.Field, p.TargetId)).OrderBy(x => x).ToList();
                var expectedPending = c.pending.OrderBy(x => x).ToList();
                if (!actual.SetEquals(expected) || result.IsValid != (expected.Count == 0) || !actualPending.SequenceEqual(expectedPending))
                    failures.Add($"{c.name}: 기대 [{string.Join(", ", expected)}] 실제 [{string.Join(", ", actual)}] 보류 [{string.Join(", ", actualPending)}] :: "
                        + string.Join(" | ", result.Errors.Select(e => e.ToString())));
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));
            Assert.AreEqual(57, ParityCases.Length, "Python PARITY_CASES와 같은 수");
        }

        [Test]
        public void Staging_EmptyAndNullReferences_AreRejected()
        {
            // xlsx로 만들 수 없는 null·빈 문자열 (Python 시트 읽기는 빈 칸을 필드 생략으로 바꾼다)
            AssertRejects(FD, "effectId", t => RowOf(t, F, FD)["effectId"] = "");
            AssertRejects(FD, "effectId", t => RowOf(t, F, FD)["effectId"] = null);
            AssertRejects(NodeBuffIds.AllyAtk, "poolId", t => RowOf(t, N, NodeBuffIds.AllyAtk)["poolId"] = "");
            AssertRejects(NodeBuffIds.AllyAtk, "effectId", t => RowOf(t, N, NodeBuffIds.AllyAtk)["effectId"] = " ");
            AssertRejects(NodeBuffIds.AllyAtk, "effectIds", t => RowOf(t, N, NodeBuffIds.AllyAtk)["effectIds"] = new List<object> { "EFF.NB.ALLY_ATK" });
            AssertRejects("STATUS_BURN", "kind", t => RowOf(t, S, "STATUS_BURN")["kind"] = 7.0);
        }

        [Test]
        public void OfficialNodeBuffCorrespondence_MatchesRd18AndCore()
        {
            CollectionAssert.AreEquivalent(NodeBuffs.Keys, DataSchemaValidator.OfficialNodeBuffEffects.Keys);
            foreach (var kv in NodeBuffs)
            {
                var spec = DataSchemaValidator.OfficialNodeBuffEffects[kv.Key];
                Assert.AreEqual(EffectIdOf(kv.Key), spec.EffectId, kv.Key);
                Assert.AreEqual(kv.Value.effectKind, spec.EffectKind, kv.Key);
                Assert.AreEqual(kv.Value.core.Value, spec.Value, kv.Key);
            }
        }

        // 전체 스키마 공식 대응 검사는 staging을 거치지 않는 공식 전체 카탈로그 경로(StrictFullCatalog: OfficialCatalogLoader·CatalogCheck·빌드 게이트)에서
        // 켜진다 (PMD-A14-3 B안). 실제 공식 JSON 16종을 읽어 한 행만 바꾼 뒤 OfficialCatalogLoader.Load로 검증한다.

        private static Dictionary<string, string> OfficialFiles() =>
            OfficialCatalogLoader.FileNames.ToDictionary(
                name => name,
                name => System.IO.File.ReadAllText(Path.Combine(RepoRoot(), "DarkLegion", "OfficialCatalog", name)),
                StringComparer.Ordinal);

        /// <summary>공식 JSON에서 id가 같은 평면 행 객체 하나의 문자열을 바꾼다 (중첩 없는 행 전용).</summary>
        private static Dictionary<string, string> MutateOfficial(Dictionary<string, string> files, string table, string id, string from, string to)
        {
            string name = table + ".json";
            var match = new System.Text.RegularExpressions.Regex("\\{[^{}]*\"id\": \"" + System.Text.RegularExpressions.Regex.Escape(id) + "\"[^{}]*\\}").Match(files[name]);
            Assert.IsTrue(match.Success, $"{name}/{id} 행을 찾을 수 없습니다.");
            Assert.IsTrue(match.Value.Contains(from), $"{name}/{id}에 '{from}'이 없습니다: {match.Value}");
            var copy = new Dictionary<string, string>(files, StringComparer.Ordinal);
            copy[name] = files[name].Substring(0, match.Index) + match.Value.Replace(from, to) + files[name].Substring(match.Index + match.Length);
            return copy;
        }

        private static IReadOnlyList<DataValidationError> OfficialLoadErrors(Func<Dictionary<string, string>, Dictionary<string, string>> mutate)
        {
            var result = OfficialCatalogLoader.Load(mutate(OfficialFiles()));
            Assert.IsFalse(result.IsValid, "변형한 공식 카탈로그가 통과했습니다");
            return result.Errors;
        }

        private static void AssertOnlyTargets(IReadOnlyList<DataValidationError> errors, params (string table, string id, string field)[] expected)
        {
            var actual = new HashSet<(string, string, string)>(errors.Select(e => (e.Table, e.RecordId, e.Field ?? "")));
            Assert.IsTrue(actual.SetEquals(expected),
                $"기대 [{string.Join(", ", expected)}] 실제 [{string.Join(", ", actual)}] :: " + string.Join(" | ", errors.Select(e => e.ToString())));
        }

        [Test]
        public void OfficialFullCatalog_AcceptsOfficialNodeBuffs()
        {
            var result = OfficialCatalogLoader.Load(OfficialFiles());
            Assert.IsTrue(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.ToString())));
        }

        [Test]
        public void OfficialFullCatalog_RejectsOfficialNodeBuffCorrespondenceViolations()
        {
            // T14 종류 대응
            AssertOnlyTargets(OfficialLoadErrors(f => MutateOfficial(f, E, "EFF.NB.ALLY_ATK", "\"kind\": \"AllyAtkAdd\"", "\"kind\": \"Shield\"")),
                (E, "EFF.NB.ALLY_ATK", "kind"));
            // T15 수치 대응: value만, amount만, amount 누락
            AssertOnlyTargets(OfficialLoadErrors(f => MutateOfficial(f, N, NodeBuffIds.PlayerShield, "\"value\": 4", "\"value\": 5")),
                (N, NodeBuffIds.PlayerShield, "value"));
            AssertOnlyTargets(OfficialLoadErrors(f => MutateOfficial(f, E, "EFF.NB.PLAYER_SHIELD", "\"amount\": 4", "\"amount\": 5")),
                (E, "EFF.NB.PLAYER_SHIELD", "amount"));
            AssertOnlyTargets(OfficialLoadErrors(f => MutateOfficial(f, E, "EFF.NB.FIRST_CRYSTAL", "\"amount\": 1,", "")),
                (E, "EFF.NB.FIRST_CRYSTAL", "amount"));
            // PM-01 value·amount를 같은 잘못된 값으로
            AssertOnlyTargets(OfficialLoadErrors(f => MutateOfficial(MutateOfficial(f, N, NodeBuffIds.PlayerShield, "\"value\": 4", "\"value\": 5"),
                    E, "EFF.NB.PLAYER_SHIELD", "\"amount\": 4", "\"amount\": 5")),
                (N, NodeBuffIds.PlayerShield, "value"), (E, "EFF.NB.PLAYER_SHIELD", "amount"));
            // PM-02 실제로 존재하는 같은 kind·같은 수치의 다른 공식 효과(EFF.SHIELD.ALLY4 Shield 4) 참조: 참조 자체는 유효하므로 공식 대응만 거부한다.
            var pm02 = OfficialLoadErrors(f => MutateOfficial(f, N, NodeBuffIds.PlayerShield, "\"effectId\": \"EFF.NB.PLAYER_SHIELD\"", "\"effectId\": \"EFF.SHIELD.ALLY4\""));
            AssertOnlyTargets(pm02, (N, NodeBuffIds.PlayerShield, "effectId"));
            Assert.AreEqual(SchemaErrorKind.RuleInvariantViolation, pm02.Single().ErrorKind);
            // 공식 효과끼리 바꿔 참조
            AssertOnlyTargets(OfficialLoadErrors(f => MutateOfficial(f, N, NodeBuffIds.AllyAtk, "\"effectId\": \"EFF.NB.ALLY_ATK\"", "\"effectId\": \"EFF.NB.FIRST_CRYSTAL\"")),
                (N, NodeBuffIds.AllyAtk, "effectId"));
        }

        [Test]
        public void StructuralOnly_DoesNotApplyOfficialCorrespondence_ButKeepsFieldRules()
        {
            // 공식 대응은 공식 전체 카탈로그 문맥 전용이다. 구조 검증(부분 표)은 기존 필드 규칙만 적용한다.
            var structural = ValidateDomainSchema(t => Set(E, "EFF.NB.ALLY_ATK", "kind", "Shield")(t));
            Assert.IsTrue(structural.IsValid, string.Join(" | ", structural.Errors.Select(e => e.ToString())));
            // T08·T09 전체 스키마 쪽 직접 거부 (A14-PREP-01 테스트 공백)
            var floorRef = ValidateDomainSchema(t => Set(F, FD, "effectId", "STATUS_BURN")(t));
            Assert.IsTrue(floorRef.Errors.Any(e => e.Table == F && e.RecordId == FD && e.Field == "effectId"), string.Join(" | ", floorRef.Errors.Select(e => e.ToString())));
            var buffKind = ValidateDomainSchema(t => Set(N, NodeBuffIds.AllyAtk, "kind", "Buff")(t));
            Assert.IsTrue(buffKind.Errors.Any(e => e.Table == N && e.RecordId == NodeBuffIds.AllyAtk && e.Field == "kind"), string.Join(" | ", buffKind.Errors.Select(e => e.ToString())));
        }

        [Test]
        public void FullSchema_MaxStacksMissing_IsAllowed()
        {
            // PM-03: maxStacks는 선택 필드다 (PMD-A14-1).
            var result = ValidateDomainSchema(t => Seq(Drop(S, "STATUS_BURN", "maxStacks"), Drop(S, "STATUS_POISON", "maxStacks"), Drop(S, "STATUS_SHIELD", "maxStacks"))(t));
            Assert.IsTrue(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.ToString())));
        }
    }
}
