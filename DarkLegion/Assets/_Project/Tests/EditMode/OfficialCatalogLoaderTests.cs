using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-037B Core JSON 로더 계약 테스트 (`RD-18` §2·§5·§6·§11, TECH-01B TB-11~13).
    /// IMP-037A 출력 디렉터리(`&lt;Table&gt;.json`, `{source, rows}`)를 Core가 직접 읽어 검증된 공식 카탈로그로만 제공하는지 본다.
    /// 실제 콘텐츠 원본이 없어 IMP-036 합성 카탈로그를 IMP-037A 출력 형식으로 써서 쓴다.
    /// </summary>
    [Category("Stage1")]
    public class OfficialCatalogLoaderTests
    {
        private string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "dl-imp037b-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            RestoreDirectoryEnumerable(_dir);
            DeleteTreePreferringReparsePoints(_dir);
        }

        // ---------- 픽스처: IMP-037A 출력 형식 ----------

        /// <summary>IMP-036 합성 카탈로그를 IMP-037A 문서 형식으로 바꾼다 (키 정렬, 2칸 들여쓰기, UTF-8 LF).</summary>
        internal static Dictionary<string, string> ExporterDocuments(Dictionary<string, List<DataRow>> tables)
        {
            var docs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in DataSchemaValidationTests.Sheets(tables).ToDictionary(s => s.Name, s => s.Rows))
            {
                var sb = new StringBuilder();
                sb.Append("{\n  \"rows\": [");
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    sb.Append(i == 0 ? "\n" : ",\n");
                    WriteRow(sb, kv.Value[i]);
                }
                sb.Append(kv.Value.Count == 0 ? "]" : "\n  ]");
                sb.Append(",\n  \"source\": \"fixture.xlsx/").Append(kv.Key).Append("\"\n}\n");
                docs[kv.Key + ".json"] = sb.ToString();
            }
            return docs;
        }

        private static void WriteRow(StringBuilder sb, DataRow row)
        {
            sb.Append("    {");
            var cols = row.Columns.OrderBy(c => c, StringComparer.Ordinal).ToList();
            for (int i = 0; i < cols.Count; i++)
            {
                row.TryGetRaw(cols[i], out var value);
                sb.Append(i == 0 ? "\n" : ",\n").Append("      ").Append(Quote(cols[i])).Append(": ").Append(Value(value));
            }
            sb.Append("\n    }");
        }

        private static string Value(object v)
        {
            switch (v)
            {
                case string s: return Quote(s);
                case bool b: return b ? "true" : "false";
                case int i: return i.ToString(CultureInfo.InvariantCulture);
                case long l: return l.ToString(CultureInfo.InvariantCulture);
                case double d: return d == Math.Floor(d) ? ((long)d).ToString(CultureInfo.InvariantCulture) : d.ToString("R", CultureInfo.InvariantCulture);
                case IReadOnlyDictionary<string, object> dict:
                    return "{" + string.Join(", ", dict.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => Quote(kv.Key) + ": " + Value(kv.Value))) + "}";
                case IEnumerable<object> list: return "[" + string.Join(", ", list.Select(Value)) + "]";
                default: throw new ArgumentException("unsupported fixture value " + v);
            }
        }

        private static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        private void WriteDirectory(Dictionary<string, string> docs)
        {
            foreach (var kv in docs) File.WriteAllText(Path.Combine(_dir, kv.Key), kv.Value, new UTF8Encoding(false));
        }

        private static Dictionary<string, List<DataRow>> ValidTables() => Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();

        // ---------- 1·2. 유효 카탈로그 로딩, IMP-037A 출력 형식 호환 ----------

        [Test]
        public void ValidExporterDirectory_LoadsOfficialCatalogWithAllSixteenTables()
        {
            WriteDirectory(ExporterDocuments(ValidTables()));

            var result = OfficialCatalogLoader.LoadDirectory(_dir);

            Assert.IsTrue(result.IsValid, string.Join("\n", result.Errors));
            Assert.IsNotNull(result.Catalog);
            Assert.AreEqual(16, result.Catalog.Schema.TableCounts.Count);
            Assert.AreEqual(192, result.Catalog.Schema.TableCounts[SchemaTableNames.CardDef]);
            Assert.AreEqual(45, result.Catalog.Schema.TableCounts[SchemaTableNames.MapSlotTemplate]);
        }

        private static void AssertFailedClosed(OfficialCatalogLoadResult result, string table, SchemaErrorKind kind)
        {
            Assert.IsFalse(result.IsValid);
            Assert.IsNull(result.Catalog, "오류 카탈로그를 부분적으로라도 반환하면 안 된다 (RD-18 §11)");
            Assert.IsTrue(result.Errors.Any(e => e.Table == table && e.ErrorKind == kind),
                $"기대 오류 {table}/{kind} 없음:\n" + string.Join("\n", result.Errors));
        }

        // ---------- 3. 필수 테이블·필드 누락 ----------

        [Test]
        public void MissingTableFile_FailsClosed()
        {
            var docs = ExporterDocuments(ValidTables());
            docs.Remove("NodeBuffDef.json");
            WriteDirectory(docs);

            AssertFailedClosed(OfficialCatalogLoader.LoadDirectory(_dir), SchemaTableNames.NodeBuffDef, SchemaErrorKind.MissingTable);
        }

        [Test]
        public void MissingDirectory_FailsClosed()
        {
            var result = OfficialCatalogLoader.LoadDirectory(Path.Combine(_dir, "absent"));
            Assert.IsFalse(result.IsValid);
            Assert.IsNull(result.Catalog);
        }

        [Test]
        public void MissingRequiredField_FailsClosedWithoutDefaulting()
        {
            var tables = ValidTables();
            var card = tables[SchemaTableNames.CardDef][0];
            tables[SchemaTableNames.CardDef][0] = Without(card, "cost");
            WriteDirectory(ExporterDocuments(tables));

            var result = OfficialCatalogLoader.LoadDirectory(_dir);

            AssertFailedClosed(result, SchemaTableNames.CardDef, SchemaErrorKind.MissingRequiredField);
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_M001" && e.Field == "cost"));
        }

        // ---------- 4. 잘못된 JSON·타입 ----------

        [Test]
        public void MalformedJson_FailsClosed()
        {
            var docs = ExporterDocuments(ValidTables());
            docs["CardDef.json"] = docs["CardDef.json"].Substring(0, docs["CardDef.json"].Length / 2);
            WriteDirectory(docs);

            AssertFailedClosed(OfficialCatalogLoader.LoadDirectory(_dir), SchemaTableNames.CardDef, SchemaErrorKind.InvalidType);
        }

        [Test]
        public void DocumentWithoutRowsEnvelope_FailsClosed()
        {
            var docs = ExporterDocuments(ValidTables());
            docs["StatusDef.json"] = "[]\n";
            WriteDirectory(docs);

            AssertFailedClosed(OfficialCatalogLoader.LoadDirectory(_dir), SchemaTableNames.StatusDef, SchemaErrorKind.InvalidType);
        }

        [Test]
        public void WrongValueType_FailsClosed()
        {
            var tables = ValidTables();
            tables[SchemaTableNames.CardDef][0] = With(tables[SchemaTableNames.CardDef][0], "cost", "one");
            WriteDirectory(ExporterDocuments(tables));

            AssertFailedClosed(OfficialCatalogLoader.LoadDirectory(_dir), SchemaTableNames.CardDef, SchemaErrorKind.InvalidType);
        }

        [Test]
        public void InvalidUtf8File_FailsClosed()
        {
            WriteDirectory(ExporterDocuments(ValidTables()));
            File.WriteAllBytes(Path.Combine(_dir, "ClassDef.json"), new byte[] { 0x7B, 0xFF, 0xFE, 0x7D });

            AssertFailedClosed(OfficialCatalogLoader.LoadDirectory(_dir), SchemaTableNames.ClassDef, SchemaErrorKind.InvalidType);
        }

        [Test]
        public void UnreadableFile_IsReportedTogetherWithOtherFileErrors()
        {
            var docs = ExporterDocuments(ValidTables());
            docs.Remove("PoolDef.json");
            WriteDirectory(docs);
            File.WriteAllBytes(Path.Combine(_dir, "ClassDef.json"), new byte[] { 0x7B, 0xFF, 0x7D });
            File.WriteAllText(Path.Combine(_dir, "notes.txt"), "x");

            var result = OfficialCatalogLoader.LoadDirectory(_dir);

            AssertFailedClosed(result, SchemaTableNames.ClassDef, SchemaErrorKind.InvalidType);
            AssertFailedClosed(result, SchemaTableNames.PoolDef, SchemaErrorKind.MissingTable);
            Assert.IsTrue(result.Errors.Any(e => e.ErrorKind == SchemaErrorKind.UnsupportedContent && e.ActualOrTargetValue == "notes.txt"));
            Assert.IsFalse(result.Errors.Any(e => e.Table == SchemaTableNames.ClassDef && e.ErrorKind == SchemaErrorKind.MissingTable),
                "읽지 못한 파일을 누락으로 이중 보고하지 않는다");
        }

        [Test]
        public void NullDocumentContent_FailsClosed()
        {
            var docs = ExporterDocuments(ValidTables()).ToList();
            docs = docs.Select(kv => kv.Key == "EnemyDef.json" ? new KeyValuePair<string, string>(kv.Key, null) : kv).ToList();

            AssertFailedClosed(OfficialCatalogLoader.Load(docs), SchemaTableNames.EnemyDef, SchemaErrorKind.InvalidType);
        }

        // ---------- 5. 중복 ID·잘못된 참조 ----------

        [Test]
        public void DuplicateId_FailsClosed()
        {
            var tables = ValidTables();
            tables[SchemaTableNames.CardDef][1] = With(tables[SchemaTableNames.CardDef][1], "id", "RD15_C_M001");
            WriteDirectory(ExporterDocuments(tables));

            AssertFailedClosed(OfficialCatalogLoader.LoadDirectory(_dir), SchemaTableNames.CardDef, SchemaErrorKind.DuplicateId);
        }

        [Test]
        public void MissingReference_FailsClosed()
        {
            var tables = ValidTables();
            tables[SchemaTableNames.CardDef][0] = With(tables[SchemaTableNames.CardDef][0], "monsterId", "RD15_M_NOPE");
            WriteDirectory(ExporterDocuments(tables));

            AssertFailedClosed(OfficialCatalogLoader.LoadDirectory(_dir), SchemaTableNames.CardDef, SchemaErrorKind.MissingReference);
        }

        [Test]
        public void ReferenceOfWrongKind_FailsClosed()
        {
            var tables = ValidTables();
            tables[SchemaTableNames.CardDef][0] = With(tables[SchemaTableNames.CardDef][0], "monsterId", "RD16-N11");
            WriteDirectory(ExporterDocuments(tables));

            AssertFailedClosed(OfficialCatalogLoader.LoadDirectory(_dir), SchemaTableNames.CardDef, SchemaErrorKind.ReferenceKindMismatch);
        }

        [Test]
        public void OfficialCountViolation_FailsClosed()
        {
            var tables = ValidTables();
            tables[SchemaTableNames.CardDef].RemoveAt(tables[SchemaTableNames.CardDef].Count - 1);
            WriteDirectory(ExporterDocuments(tables));

            AssertFailedClosed(OfficialCatalogLoader.LoadDirectory(_dir), SchemaTableNames.CardDef, SchemaErrorKind.CountInvariantViolation);
        }

        // ---------- 8·9. 부분 카탈로그 금지, 레거시 fallback 금지 ----------

        [Test]
        public void ForeignFileInDirectory_FailsClosed()
        {
            WriteDirectory(ExporterDocuments(ValidTables()));
            File.WriteAllText(Path.Combine(_dir, "Cards_Master.json"), "{\"source\": \"legacy\", \"rows\": []}\n");

            var result = OfficialCatalogLoader.LoadDirectory(_dir);

            Assert.IsFalse(result.IsValid);
            Assert.IsNull(result.Catalog);
            Assert.IsTrue(result.Errors.Any(e => e.ErrorKind == SchemaErrorKind.UnsupportedContent && e.ActualOrTargetValue == "Cards_Master.json"));
        }

        [Test]
        public void SubdirectoryNamedLikeTable_FailsClosed()
        {
            var docs = ExporterDocuments(ValidTables());
            docs.Remove("EventDef.json");
            WriteDirectory(docs);
            Directory.CreateDirectory(Path.Combine(_dir, "EventDef.json"));

            AssertFailedClosed(OfficialCatalogLoader.LoadDirectory(_dir), SchemaTableNames.EventDef, SchemaErrorKind.InvalidType);
        }

        [Test]
        public void LegacyDesignDataDirectory_IsRejectedWithoutFallback()
        {
            string legacy = DesignDataParityTests.FindDesignData();
            Assert.IsNotNull(legacy, "DarkLegion/DesignData 레거시 JSON 32개 필요");

            var result = OfficialCatalogLoader.LoadDirectory(legacy);

            Assert.IsFalse(result.IsValid);
            Assert.IsNull(result.Catalog, "레거시 카탈로그로 대체하면 안 된다");
            Assert.AreEqual(SchemaTableNames.All.Count, result.Errors.Count(e => e.ErrorKind == SchemaErrorKind.MissingTable));
            Assert.AreEqual(32, result.Errors.Count(e => e.ErrorKind == SchemaErrorKind.UnsupportedContent));

            // 11. 기존 레거시 로딩 경로는 그대로 동작한다.
            var texts = Directory.GetFiles(legacy, "*.json").ToDictionary(Path.GetFileNameWithoutExtension, File.ReadAllText);
            var legacyResult = GameDataLoader.Load(GameData.FromJson(texts));
            CollectionAssert.IsEmpty(legacyResult.Errors, string.Join("\n", legacyResult.Errors));
            Assert.IsTrue(legacyResult.Ok);
        }

        [Test]
        public void ErrorsInSeveralTables_ReturnNoCatalogAtAll()
        {
            var tables = ValidTables();
            tables[SchemaTableNames.CardDef][0] = With(tables[SchemaTableNames.CardDef][0], "monsterId", "RD15_M_NOPE");
            WriteDirectory(ExporterDocuments(tables));

            var result = OfficialCatalogLoader.LoadDirectory(_dir);

            Assert.IsNull(result.Catalog, "한 행의 오류로도 다른 테이블을 포함한 카탈로그 전체를 내지 않는다");
            Assert.Throws<InvalidOperationException>(() => result.RequireCatalog());
        }

        // ---------- FIX-01. 심볼릭 링크·정션·재분석 지점 차단 ----------

        [Test]
        public void SymlinkOfficialJson_FailsClosedWithoutReadingOrChangingTarget()
        {
            var docs = ExporterDocuments(ValidTables());
            WriteDirectory(docs);
            string target = Path.Combine(Path.GetTempPath(), "dl-imp037b-target-" + Guid.NewGuid().ToString("N") + ".json");
            string marker = "TARGET_UNCHANGED_" + Guid.NewGuid().ToString("N");
            File.WriteAllText(target, marker, new UTF8Encoding(false));
            string official = Path.Combine(_dir, "CardDef.json");
            File.Delete(official);
            try
            {
                CreateFileSymbolicLinkOrIgnore(official, target);

                var result = OfficialCatalogLoader.LoadDirectory(_dir);

                AssertFailedClosed(result, SchemaTableNames.CardDef, SchemaErrorKind.InvalidType);
                Assert.Throws<InvalidOperationException>(() => result.RequireCatalog());
                Assert.AreEqual(marker, File.ReadAllText(target), "링크 대상 파일을 읽거나 바꾸면 안 된다");
            }
            finally
            {
                if (File.Exists(target)) File.Delete(target);
            }
        }

        [Test]
        public void JunctionEntry_FailsClosedAsNonRegularFile()
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                Assert.Ignore("정션은 Windows 전용");

            var docs = ExporterDocuments(ValidTables());
            docs.Remove("EventDef.json");
            WriteDirectory(docs);
            string outside = Path.Combine(Path.GetTempPath(), "dl-imp037b-junc-tgt-" + Guid.NewGuid().ToString("N"));
            string junction = Path.Combine(_dir, "EventDef.json");
            Directory.CreateDirectory(outside);
            try
            {
                CreateJunctionOrIgnore(junction, outside);

                var result = OfficialCatalogLoader.LoadDirectory(_dir);

                AssertFailedClosed(result, SchemaTableNames.EventDef, SchemaErrorKind.InvalidType);
                Assert.IsNull(result.Catalog);
                Assert.IsTrue(Directory.Exists(outside), "정션 대상 디렉터리를 삭제·변경하면 안 된다");
            }
            finally
            {
                TryDeleteReparsePoint(junction);
                if (Directory.Exists(outside)) Directory.Delete(outside, true);
            }
        }

        [Test]
        public void CatalogRootReparsePoint_FailsClosedWithoutPartialCatalog()
        {
            WriteDirectory(ExporterDocuments(ValidTables()));
            string link = Path.Combine(Path.GetTempPath(), "dl-imp037b-root-link-" + Guid.NewGuid().ToString("N"));
            try
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    CreateJunctionOrIgnore(link, _dir);
                else
                    CreateDirectorySymbolicLinkOrIgnore(link, _dir);

                var result = OfficialCatalogLoader.LoadDirectory(link);

                Assert.IsFalse(result.IsValid);
                Assert.IsNull(result.Catalog, "루트 재분석 지점에서 부분 카탈로그를 내면 안 된다");
                Assert.IsTrue(result.Errors.Any(e => e.Field == "directory" && e.ErrorKind == SchemaErrorKind.InvalidType),
                    "루트 재분석 지점 오류 없음:\n" + string.Join("\n", result.Errors));
                Assert.Throws<InvalidOperationException>(() => result.RequireCatalog());
                Assert.IsTrue(Directory.Exists(_dir), "링크 대상 카탈로그 디렉터리를 변경하면 안 된다");
            }
            finally
            {
                TryDeleteReparsePoint(link);
            }
        }

        [Test]
        public void RegularOfficialJsonFiles_RemainLoadable_PlatformIndependentRegression()
        {
            WriteDirectory(ExporterDocuments(ValidTables()));
            foreach (string name in OfficialCatalogLoader.FileNames)
            {
                string path = Path.Combine(_dir, name);
                Assert.IsFalse((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0,
                    name + " 픽스처가 재분석 지점이면 회귀 테스트가 무효다");
                Assert.IsTrue(File.Exists(path) && !Directory.Exists(path));
            }

            var result = OfficialCatalogLoader.LoadDirectory(_dir);

            Assert.IsTrue(result.IsValid, string.Join("\n", result.Errors));
            Assert.AreEqual(16, result.Catalog.Schema.TableCounts.Count);
        }

        // ---------- FIX-02. 디렉터리 열거 오류 처리 ----------

        [Test]
        public void DirectoryEnumerationFailure_FailsClosedWithDataValidationError()
        {
            WriteDirectory(ExporterDocuments(ValidTables()));
            if (!TryMakeDirectoryUnenumerable(_dir, out string restoreError))
                Assert.Ignore("디렉터리 열거 거부 환경을 만들지 못함: " + restoreError);

            try
            {
                var result = OfficialCatalogLoader.LoadDirectory(_dir);

                Assert.IsFalse(result.IsValid);
                Assert.IsNull(result.Catalog, "열거 실패 시 부분 카탈로그를 반환하면 안 된다");
                Assert.IsTrue(result.Errors.Any(e => e.Field == "directory" && e.ErrorKind == SchemaErrorKind.InvalidType),
                    "열거 오류가 DataValidationError로 보고되지 않음:\n" + string.Join("\n", result.Errors));
                Assert.Throws<InvalidOperationException>(() => result.RequireCatalog());
            }
            finally
            {
                RestoreDirectoryEnumerable(_dir);
            }
        }

        // ---------- 10. 결정성 ----------

        [Test]
        public void SameFilesInAnyOrder_ProduceIdenticalCatalogAndErrors()
        {
            var docs = ExporterDocuments(ValidTables()).ToList();
            var a = OfficialCatalogLoader.Load(docs);
            var b = OfficialCatalogLoader.Load(Enumerable.Reverse(docs).ToList());
            Assert.IsTrue(a.IsValid && b.IsValid);
            Assert.AreEqual(Snapshot(a.Catalog), Snapshot(b.Catalog));

            var broken = docs.Select(kv => kv.Key == "CardDef.json" || kv.Key == "EventDef.json"
                ? new KeyValuePair<string, string>(kv.Key, "{") : kv).ToList();
            var c = OfficialCatalogLoader.Load(broken);
            var d = OfficialCatalogLoader.Load(Enumerable.Reverse(broken).ToList());
            CollectionAssert.AreEqual(c.Errors.Select(e => e.ToString()).ToList(), d.Errors.Select(e => e.ToString()).ToList());
        }

        private static string Snapshot(OfficialCatalog catalog)
        {
            var sb = new StringBuilder();
            foreach (string table in SchemaTableNames.All)
            {
                foreach (var row in catalog.Schema.RowsOf(table)) sb.Append(table).Append('/').Append(row.Str("id")).Append('\n');
            }
            return sb.ToString();
        }

        // ---------- 6. EffectDef·HandlerId 연결 ----------

        private OfficialCatalog LoadValid(Dictionary<string, List<DataRow>> tables)
        {
            WriteDirectory(ExporterDocuments(tables));
            var result = OfficialCatalogLoader.LoadDirectory(_dir);
            Assert.IsTrue(result.IsValid, string.Join("\n", result.Errors));
            return result.Catalog;
        }

        private static Dictionary<string, List<DataRow>> TablesWithSacrificeSkill()
        {
            var tables = ValidTables();
            // FIX-04: companionEffectId 별칭 금지. 희생+추가효과는 몬스터 카드 monsterId(소환)만 승인.
            int i = tables[SchemaTableNames.CardDef].FindIndex(r => r.Str("id") == "RD15_C_M001");
            tables[SchemaTableNames.CardDef][i] = With(tables[SchemaTableNames.CardDef][i], "effectId", "Sacrifice");
            return tables;
        }

        /// <summary>IMP-037C 게이트 테스트용: 디렉터리에 공식 16종 픽스처를 쓴다.</summary>
        internal static void WriteOfficialCatalogFixture(string directory, Dictionary<string, List<DataRow>> tables)
        {
            foreach (var kv in ExporterDocuments(tables))
                File.WriteAllText(Path.Combine(directory, kv.Key), kv.Value, new UTF8Encoding(false));
        }

        [Test]
        public void EffectIdOfEveryRow_IsLinkedToItsEffectDef()
        {
            var catalog = LoadValid(ValidTables());

            Assert.IsTrue(catalog.TryGetEffectLink(SchemaTableNames.CardDef, "RD15_C_S001", out var skill));
            Assert.AreEqual(EffectLinkKind.EffectDef, skill.Kind);
            Assert.AreEqual("EFF.DMG", skill.TargetId);
            Assert.AreEqual("Damage", skill.EffectKind);

            Assert.IsTrue(catalog.TryGetEffectLink(SchemaTableNames.FloorEffectDef, "FD.CRUSADE_PRESSURE", out var floor));
            Assert.AreEqual("EFF.APPLY_VULN", floor.TargetId);
            Assert.AreEqual("ApplyStatus", floor.EffectKind);

            Assert.IsTrue(catalog.TryGetEffectLink(SchemaTableNames.NodeBuffDef, "NB.PLAYER_SHIELD", out var buff));
            Assert.AreEqual("Shield", buff.EffectKind);

            Assert.IsFalse(catalog.TryGetEffectLink(SchemaTableNames.CardDef, "RD15_C_M001", out _), "effectId가 없는 몬스터 카드는 연결이 없다");
            // 픽스처의 effectId 보유 행: 스킬 97 + 공식 저주 5 + 유물 12 + 노드 버프 3 + 보스 패턴 5 + 층 효과 1 (PM-FIX-02 RESUME-01: 공식 저주 effectId 5 추가로 108 → 113)
            // IMP-040E: 공식 공용 몬스터 특성 effectId 4 (G10·G11·G26·G12) 추가로 113 → 117
            // IMP-041A: 공식 적 효과 effectId 6 + 정예 L3 curseEffectId HandlerId 1 추가로 117 → 124
            // IMP-041B: 레거시 BP.F1~F5(5) → 공식 BP.BOSS.B1~B5(중첩 effectId 3 + phase2EffectId 1 + handlerId 5 + phaseHandlerId 1 = 10) 교체로 124 → 129
            // IMP-093: 스킬 카드 87 → 97로 129 → 139
            // IMP-109 (PD-REV-01 A): 시작 유물 4종(RD17-S01~S04 -> EFF.RELIC.S01~S04) 추가로 139 → 143
            Assert.AreEqual(143, catalog.EffectLinks.Count);
            CollectionAssert.AreEqual(new[] { "BossPhase", "CreateBattleCurse", "Execute" }, catalog.HandlerIds);
        }

        [Test]
        public void ApprovedHandlerId_IsLinkedAsHandlerNotAsEffectDef()
        {
            var catalog = LoadValid(TablesWithSacrificeSkill());

            Assert.IsTrue(catalog.TryGetEffectLink(SchemaTableNames.CardDef, "RD15_C_M001", out var link));
            Assert.AreEqual(EffectLinkKind.Handler, link.Kind);
            Assert.AreEqual("Sacrifice", link.TargetId);
            Assert.IsNull(link.EffectKind);
            // IMP-041A·041B: 공식 fixture의 L3(CreateBattleCurse) + 보스 패턴(BossPhase·CreateBattleCurse·Execute)
            CollectionAssert.AreEqual(new[] { "BossPhase", "CreateBattleCurse", "Execute", "Sacrifice" }, catalog.HandlerIds);
        }

        [Test]
        public void UnsupportedEffectReference_FailsClosed()
        {
            var tables = ValidTables();
            tables[SchemaTableNames.CardDef][100] = With(tables[SchemaTableNames.CardDef][100], "effectId", "Teleport");
            WriteDirectory(ExporterDocuments(tables));

            AssertFailedClosed(OfficialCatalogLoader.LoadDirectory(_dir), SchemaTableNames.CardDef, SchemaErrorKind.MissingReference);
        }

        [Test]
        public void RelicCallingSpecialHandler_FailsClosed()
        {
            var tables = ValidTables();
            tables[SchemaTableNames.RelicDef][0] = With(tables[SchemaTableNames.RelicDef][0], "effectId", "Revive");
            WriteDirectory(ExporterDocuments(tables));

            AssertFailedClosed(OfficialCatalogLoader.LoadDirectory(_dir), SchemaTableNames.RelicDef, SchemaErrorKind.UnsupportedContent);
        }

        [Test]
        public void EffectIdPointingAtNonEffectContent_FailsClosed()
        {
            var tables = ValidTables();
            tables[SchemaTableNames.CardDef][100] = With(tables[SchemaTableNames.CardDef][100], "effectId", "ST.BURN");
            WriteDirectory(ExporterDocuments(tables));

            AssertFailedClosed(OfficialCatalogLoader.LoadDirectory(_dir), SchemaTableNames.CardDef, SchemaErrorKind.ReferenceKindMismatch);
        }

        // ---------- 7. 실행 Handler 등록 대조 ----------

        [Test]
        public void UnregisteredHandler_IsNeverImplicitSuccess()
        {
            var catalog = LoadValid(TablesWithSacrificeSkill());

            var binding = catalog.BindHandlers(Array.Empty<string>());

            Assert.IsFalse(binding.IsComplete);
            CollectionAssert.AreEqual(new[] { "BossPhase", "CreateBattleCurse", "Execute", "Sacrifice" }, binding.Unregistered); // IMP-041A·041B
            Assert.Throws<InvalidOperationException>(() => binding.EnsureComplete());
        }

        [Test]
        public void RegisteringUnapprovedHandler_IsRejected()
        {
            var catalog = LoadValid(TablesWithSacrificeSkill());

            var binding = catalog.BindHandlers(new[] { "BossPhase", "CreateBattleCurse", "Execute", "Sacrifice", "Teleport" }); // IMP-041A·041B

            Assert.IsFalse(binding.IsComplete);
            CollectionAssert.AreEqual(new[] { "Teleport" }, binding.Unapproved);
            CollectionAssert.IsEmpty(binding.Unregistered);
        }

        [Test]
        public void EveryReferencedHandlerRegistered_BindsCompletely()
        {
            var catalog = LoadValid(TablesWithSacrificeSkill());

            var binding = catalog.BindHandlers(new[] { "BossPhase", "CreateBattleCurse", "Execute", "Sacrifice" }); // IMP-041A·041B

            Assert.IsTrue(binding.IsComplete);
            Assert.DoesNotThrow(() => binding.EnsureComplete());
        }

        // ---------- 행 편집 도우미 ----------

        private static DataRow With(DataRow row, string column, object value)
        {
            var d = row.Columns.ToDictionary(c => c, c => { row.TryGetRaw(c, out var v); return v; }, StringComparer.Ordinal);
            d[column] = value;
            return new DataRow(d);
        }

        private static DataRow Without(DataRow row, string column)
        {
            var d = row.Columns.Where(c => c != column).ToDictionary(c => c, c => { row.TryGetRaw(c, out var v); return v; }, StringComparer.Ordinal);
            return new DataRow(d);
        }

        // ---------- FIX-01·02 링크·권한 도우미 (Unity/.NET Standard 호환: 프로세스 기반) ----------

        private static void CreateFileSymbolicLinkOrIgnore(string link, string target)
        {
            string output;
            int code;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                code = RunCaptured("cmd.exe", "/c mklink \"" + link + "\" \"" + target + "\"", out output);
            else
                code = RunCaptured("ln", "-s \"" + target + "\" \"" + link + "\"", out output);
            if (code != 0 || !File.Exists(link))
                Assert.Ignore("심볼릭 링크 생성 불가(권한·플랫폼): " + output.Trim());
        }

        private static void CreateDirectorySymbolicLinkOrIgnore(string link, string target)
        {
            string output;
            int code;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                code = RunCaptured("cmd.exe", "/c mklink /D \"" + link + "\" \"" + target + "\"", out output);
            else
                code = RunCaptured("ln", "-s \"" + target + "\" \"" + link + "\"", out output);
            if (code != 0 || !Directory.Exists(link))
                Assert.Ignore("디렉터리 심볼릭 링크 생성 불가(권한·플랫폼): " + output.Trim());
        }

        private static void CreateJunctionOrIgnore(string link, string target)
        {
            int code = RunCaptured("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"", out string output);
            if (code != 0 || !Directory.Exists(link))
                Assert.Ignore("정션 생성 불가: " + output.Trim());
        }

        private static int RunCaptured(string fileName, string arguments, out string output)
        {
            var psi = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using (var process = Process.Start(psi))
            {
                if (process == null)
                {
                    output = fileName + " 실행 실패";
                    return -1;
                }
                output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                process.WaitForExit();
                return process.ExitCode;
            }
        }

        private static void TryDeleteReparsePoint(string path)
        {
            try
            {
                if (!File.Exists(path) && !Directory.Exists(path)) return;
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) != 0 && (attrs & FileAttributes.Directory) != 0)
                    Directory.Delete(path);
                else if ((attrs & FileAttributes.ReparsePoint) != 0)
                    File.Delete(path);
                else if ((attrs & FileAttributes.Directory) != 0)
                    Directory.Delete(path, true);
                else
                    File.Delete(path);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static void DeleteTreePreferringReparsePoints(string root)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
            try
            {
                foreach (string path in Directory.GetFileSystemEntries(root))
                {
                    try
                    {
                        var attrs = File.GetAttributes(path);
                        if ((attrs & FileAttributes.ReparsePoint) != 0)
                            TryDeleteReparsePoint(path);
                        else if ((attrs & FileAttributes.Directory) != 0)
                            DeleteTreePreferringReparsePoints(path);
                        else
                            File.Delete(path);
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
                Directory.Delete(root, false);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static bool TryMakeDirectoryUnenumerable(string directory, out string error)
        {
            error = null;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                string user = Environment.UserName;
                var psi = new ProcessStartInfo("icacls", "\"" + directory + "\" /deny \"" + user + "\":(OI)(CI)(R)")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var process = Process.Start(psi))
                {
                    if (process == null)
                    {
                        error = "icacls 실행 실패";
                        return false;
                    }
                    string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                    process.WaitForExit();
                    if (process.ExitCode != 0)
                    {
                        error = output.Trim();
                        return false;
                    }
                }
                try
                {
                    Directory.GetFileSystemEntries(directory);
                    RestoreDirectoryEnumerable(directory);
                    error = "icacls deny 후에도 열거가 가능함";
                    return false;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    return true;
                }
            }

            int code = RunCaptured("chmod", "000 \"" + directory + "\"", out string chmodOut);
            if (code != 0)
            {
                error = chmodOut.Trim();
                return false;
            }
            try
            {
                Directory.GetFileSystemEntries(directory);
                RestoreDirectoryEnumerable(directory);
                error = "권한 0 설정 후에도 열거가 가능함";
                return false;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static void RestoreDirectoryEnumerable(string directory)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                string user = Environment.UserName;
                RunCaptured("icacls", "\"" + directory + "\" /remove:d \"" + user + "\"", out _);
                return;
            }

            RunCaptured("chmod", "755 \"" + directory + "\"", out _);
        }
    }
}
