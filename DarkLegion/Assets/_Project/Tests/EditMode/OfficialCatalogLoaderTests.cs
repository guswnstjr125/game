using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        // ---------- 픽스처: IMP-037A 출력 형식 ----------

        /// <summary>IMP-036 합성 카탈로그를 IMP-037A 문서 형식으로 바꾼다 (키 정렬, 2칸 들여쓰기, UTF-8 LF).</summary>
        private static Dictionary<string, string> ExporterDocuments(Dictionary<string, List<DataRow>> tables)
        {
            var docs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in tables)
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
                case double d: return d == Math.Floor(d) ? ((long)d).ToString(CultureInfo.InvariantCulture) : d.ToString("R", CultureInfo.InvariantCulture);
                case IEnumerable<object> list: return "[" + string.Join(", ", list.Select(Value)) + "]";
                default: throw new ArgumentException("unsupported fixture value " + v);
            }
        }

        private static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        private void WriteDirectory(Dictionary<string, string> docs)
        {
            foreach (var kv in docs) File.WriteAllText(Path.Combine(_dir, kv.Key), kv.Value, new UTF8Encoding(false));
        }

        private static Dictionary<string, List<DataRow>> ValidTables() => DataSchemaValidationTests.BuildValidFullCatalogRows();

        // ---------- 1·2. 유효 카탈로그 로딩, IMP-037A 출력 형식 호환 ----------

        [Test]
        public void ValidExporterDirectory_LoadsOfficialCatalogWithAllSixteenTables()
        {
            WriteDirectory(ExporterDocuments(ValidTables()));

            var result = OfficialCatalogLoader.LoadDirectory(_dir);

            Assert.IsTrue(result.IsValid, string.Join("\n", result.Errors));
            Assert.IsNotNull(result.Catalog);
            Assert.AreEqual(16, result.Catalog.Schema.TableCounts.Count);
            Assert.AreEqual(182, result.Catalog.Schema.TableCounts[SchemaTableNames.CardDef]);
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
            tables[SchemaTableNames.CardDef][0] = With(tables[SchemaTableNames.CardDef][0], "monsterId", "RD16-N01");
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
            int i = tables[SchemaTableNames.CardDef].FindIndex(r => r.Str("id") == "RD15_C_S001");
            tables[SchemaTableNames.CardDef][i] = With(tables[SchemaTableNames.CardDef][i], "effectId", "Sacrifice");
            return tables;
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
            // 픽스처의 effectId 보유 행: 스킬 87 + 유물 12 + 노드 버프 3 + 보스 패턴 5 + 층 효과 1
            Assert.AreEqual(108, catalog.EffectLinks.Count);
            CollectionAssert.IsEmpty(catalog.HandlerIds);
        }

        [Test]
        public void ApprovedHandlerId_IsLinkedAsHandlerNotAsEffectDef()
        {
            var catalog = LoadValid(TablesWithSacrificeSkill());

            Assert.IsTrue(catalog.TryGetEffectLink(SchemaTableNames.CardDef, "RD15_C_S001", out var link));
            Assert.AreEqual(EffectLinkKind.Handler, link.Kind);
            Assert.AreEqual("Sacrifice", link.TargetId);
            Assert.IsNull(link.EffectKind);
            CollectionAssert.AreEqual(new[] { "Sacrifice" }, catalog.HandlerIds);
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
            CollectionAssert.AreEqual(new[] { "Sacrifice" }, binding.Unregistered);
            Assert.Throws<InvalidOperationException>(() => binding.EnsureComplete());
        }

        [Test]
        public void RegisteringUnapprovedHandler_IsRejected()
        {
            var catalog = LoadValid(TablesWithSacrificeSkill());

            var binding = catalog.BindHandlers(new[] { "Sacrifice", "Teleport" });

            Assert.IsFalse(binding.IsComplete);
            CollectionAssert.AreEqual(new[] { "Teleport" }, binding.Unapproved);
            CollectionAssert.IsEmpty(binding.Unregistered);
        }

        [Test]
        public void EveryReferencedHandlerRegistered_BindsCompletely()
        {
            var catalog = LoadValid(TablesWithSacrificeSkill());

            var binding = catalog.BindHandlers(new[] { "Sacrifice" });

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
    }
}
