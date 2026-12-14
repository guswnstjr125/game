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
            Assert.AreEqual(3, result.ResolvedInternalReferenceCount);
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
    }
}
