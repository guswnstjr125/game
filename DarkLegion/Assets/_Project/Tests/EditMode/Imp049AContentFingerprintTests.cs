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
    /// IMP-049A (#212) CHECK-01 콘텐츠 판본 (`RD-19` §10, `01` D-101~D-106).
    /// 같은 정의 ID를 유지한 채 공식 콘텐츠가 바뀐 카탈로그에서 저장 파일을 복원하지 않는다.
    /// </summary>
    [Category("IMP_049A")]
    public sealed class Imp049AContentFingerprintTests
    {
        private static OfficialProductCatalog _official;
        private static string _catalogDir;
        private readonly List<string> _dirs = new List<string>();

        [OneTimeSetUp]
        public void LoadCatalog()
        {
            if (_official != null) return;
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog"))) dir = dir.Parent;
            Assert.IsNotNull(dir, "DarkLegion/OfficialCatalog 필요");
            _catalogDir = Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog");
            _official = OfficialProductCatalog.LoadRequired(_catalogDir);
        }

        [TearDown]
        public void CleanDirectories()
        {
            foreach (var d in _dirs)
                if (Directory.Exists(d)) Directory.Delete(d, true);
            _dirs.Clear();
        }

        // ===== 헬퍼 =====

        private string NewDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "dl-imp049a-" + Guid.NewGuid().ToString("N"));
            _dirs.Add(d);
            return d;
        }

        private static RunStartProfile Profile()
        {
            var meta = new MetaSaveDTO();
            foreach (var cls in new[] { "NEC", "ELE", "BEA", "HOL" }) meta.UnlockedClasses.Add(cls);
            return RunStartProfile.FromMeta(meta);
        }

        private static OfficialRunCheckpointSession Start(OfficialRunCheckpointStore store, OfficialProductCatalog official = null, string runId = "RUN-049A-CV", long seed = 49001L)
        {
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(store, official ?? _official, runId, seed, "NEC", Profile(), out var s));
            return s;
        }

        /// <summary>공식 카탈로그 16개 파일을 새 폴더에 복사하고, 지정한 테이블의 JSON을 고친다 (정의 ID 유지).</summary>
        private string CopyCatalog(Action<string, Dictionary<string, object>> edit = null, Func<object, string> write = null)
        {
            string copy = NewDir();
            Directory.CreateDirectory(copy);
            foreach (var file in Directory.GetFiles(_catalogDir, "*.json"))
            {
                string table = Path.GetFileNameWithoutExtension(file);
                string text = File.ReadAllText(file);
                if (edit != null || write != null)
                {
                    var root = (Dictionary<string, object>)Json.Parse(text);
                    edit?.Invoke(table, root);
                    text = (write ?? (o => TestJson.Write(o, "  ", "\n", false)))(root);
                }
                File.WriteAllText(Path.Combine(copy, Path.GetFileName(file)), text);
            }
            return copy;
        }

        private static Dictionary<string, object> Row(Dictionary<string, object> root, string id) =>
            ((List<object>)root["rows"]).Cast<Dictionary<string, object>>().Single(r => (string)r["id"] == id);

        /// <summary>CHECK-01 ③ 재현: 시작 덱 카드 비용만 바꾼 카탈로그 (같은 정의 ID).</summary>
        private string CostChangedCatalog(string cardId) => CopyCatalog((table, root) =>
        {
            if (table != SchemaTableNames.CardDef) return;
            var row = Row(root, cardId);
            double cost = (double)row["cost"];
            row["cost"] = cost == 0 ? 1.0 : cost - 1;
        });

        // ===== CHECK-01 ③ 회귀 (CV-03·CV-09) =====

        [Test]
        public void CV09_Check01_SameIdChangedContent_RestoreIsRejected_AndFileIsKept()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store);
            string cardId = s.Run.Deck[0].CardId;
            string saved = File.ReadAllText(store.FilePath);
            var changed = OfficialProductCatalog.LoadRequired(CostChangedCatalog(cardId));
            Assert.AreNotEqual(_official.Cards.Get(cardId).Cost, changed.Cards.Get(cardId).Cost, "같은 ID, 바뀐 비용");

            var fresh = new OfficialRunCheckpointStore(Path.GetDirectoryName(store.FilePath));
            var status = OfficialRunCheckpointSession.TryResume(fresh, changed, out var resumed, out _, out string error);
            Assert.AreEqual(OfficialCheckpointStatus.RestoreRejected, status, "콘텐츠 판본 불일치는 복원 거부 (RD-19 §10): " + error);
            Assert.IsNull(resumed);
            Assert.AreEqual(saved, File.ReadAllText(store.FilePath), "원문 보존");
            Assert.AreNotEqual(OfficialCheckpointStatus.Ok,
                OfficialRunCheckpointSession.TryStartNew(fresh, changed, "RUN-049A-NEW", 2L, "NEC", Profile(), out _), "새 런으로 대체하지 않는다");
            Assert.AreEqual(saved, File.ReadAllText(store.FilePath));

            // 원래 카탈로그에서는 그대로 이어한다
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(fresh, _official, out var ok, out _, out _));
            Assert.AreEqual(s.Run.RunId, ok.Run.RunId);
        }

        // ===== 지문 계산 (CV-01~07·15·18) =====

        private static ValidatedSchemaCatalog Schema => _official.Raw.Schema;

        private static string FingerprintWith(string table, Func<IReadOnlyList<DataRow>, IReadOnlyList<DataRow>> change) =>
            OfficialContentFingerprint.Hash(OfficialContentFingerprint.Canonicalize(SchemaTableNames.All,
                t => t == table ? change(Schema.RowsOf(t)) : Schema.RowsOf(t)));

        private static object Mutable(object v)
        {
            if (v is IReadOnlyDictionary<string, object> o) return o.ToDictionary(kv => kv.Key, kv => Mutable(kv.Value), StringComparer.Ordinal);
            if (v is IReadOnlyList<object> l) return l.Select(Mutable).ToList();
            return v;
        }

        /// <summary>행 하나를 깊은 복사해 고친 새 행 목록 (검증된 원본 행은 그대로).</summary>
        private static IReadOnlyList<DataRow> EditRow(IReadOnlyList<DataRow> rows, int index, Action<Dictionary<string, object>> edit)
        {
            var copy = rows.ToList();
            var values = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (string c in rows[index].Columns)
            {
                rows[index].TryGetRaw(c, out object v);
                values[c] = Mutable(v);
            }
            edit(values);
            copy[index] = new DataRow(values);
            return copy;
        }

        /// <summary>숫자 값을 +1 (원래 표현형 유지: 중첩 값은 정수형으로 읽힌다).</summary>
        private static object Bump(object v) => v is long l ? (object)(l + 1) : v is int i ? i + 1 : (double)v + 1;

        private static List<object> L(object v) => (List<object>)v;
        private static Dictionary<string, object> O(object v) => (Dictionary<string, object>)v;

        [Test]
        public void CV01_SameCatalog_GivesTheSameWellFormedFingerprint()
        {
            var again = OfficialProductCatalog.LoadRequired(_catalogDir);
            Assert.IsTrue(OfficialContentFingerprint.IsWellFormed(_official.ContentFingerprint), _official.ContentFingerprint);
            Assert.AreEqual(_official.ContentFingerprint, again.ContentFingerprint);
            Assert.AreEqual(_official.ContentFingerprint, OfficialContentFingerprint.Compute(Schema));
            Assert.AreEqual(_official.ContentFingerprint, FingerprintWith(SchemaTableNames.CardDef, rows => rows), "그대로 둔 행은 같은 지문");
        }

        [Test]
        public void CV02_LineEndingsWhitespaceAndFieldOrder_DoNotChangeTheFingerprint()
        {
            string copy = CopyCatalog(write: o => TestJson.Write(o, "    ", "\r\n", reverseKeys: true));
            string original = File.ReadAllText(Path.Combine(_catalogDir, "CardDef.json"));
            string rewritten = File.ReadAllText(Path.Combine(copy, "CardDef.json"));
            Assert.AreNotEqual(original, rewritten, "원문 바이트는 다르다 (CRLF·4칸 들여쓰기·필드 역순)");
            StringAssert.Contains("\r\n", rewritten);
            Assert.AreEqual(_official.ContentFingerprint, OfficialProductCatalog.LoadRequired(copy).ContentFingerprint, "같은 데이터 = 같은 판본");
        }

        [Test]
        public void CV03_SameIdCardCostChange_IsDetected_EvenForACardThisRunDoesNotUse()
        {
            Assert.AreNotEqual(_official.ContentFingerprint, FingerprintWith(SchemaTableNames.CardDef,
                rows => EditRow(rows, 0, r => r["cost"] = Bump(r["cost"]))), "비용 +1");

            // 실제 파일: 이 런의 덱에 없는 카드의 비용만 바꿔도 판본 불일치다 (`01` D-101)
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store);
            var deckIds = new HashSet<string>(s.Run.Deck.Select(c => c.CardId), StringComparer.Ordinal);
            string unused = Schema.RowsOf(SchemaTableNames.CardDef).Select(r => r.Str("id")).Last(id => !deckIds.Contains(id));
            var changed = OfficialProductCatalog.LoadRequired(CostChangedCatalog(unused));
            Assert.AreNotEqual(_official.ContentFingerprint, changed.ContentFingerprint);
            Assert.AreEqual(OfficialCheckpointStatus.RestoreRejected, OfficialRunCheckpointSession.TryResume(store, changed, out _, out _, out string error));
            StringAssert.Contains("ContentFingerprint", error);
        }

        [Test]
        public void CV04_MonsterStatChange_IsDetected()
        {
            foreach (string stat in new[] { "hp", "atk", "def" })
                Assert.AreNotEqual(_official.ContentFingerprint, FingerprintWith(SchemaTableNames.AllyMonsterDef,
                    rows => EditRow(rows, 0, r => r[stat] = Bump(r[stat]))), stat);
            Assert.AreNotEqual(_official.ContentFingerprint, FingerprintWith(SchemaTableNames.EnemyDef,
                rows => EditRow(rows, 0, r => r["hp"] = Bump(r["hp"]))), "적 HP");
        }

        [Test]
        public void CV05_EffectAndBossPatternChange_IsDetected()
        {
            Assert.AreNotEqual(_official.ContentFingerprint, FingerprintWith(SchemaTableNames.EffectDef,
                rows => EditRow(rows, 0, r =>
                {
                    var step = O(L(O(L(r["branches"])[0])["steps"])[0]);
                    step["amount"] = Bump(step["amount"]);
                })), "효과 수치 (중첩 배열·객체 안)");
            Assert.AreNotEqual(_official.ContentFingerprint, FingerprintWith(SchemaTableNames.BossPatternDef,
                rows => EditRow(rows, 0, r => O(L(r["steps"])[0])["stepKind"] = "Summon")), "보스 패턴 단계");
        }

        [Test]
        public void CV06_PoolRowAndArrayOrderChanges_AreDetected()
        {
            Assert.AreNotEqual(_official.ContentFingerprint, FingerprintWith(SchemaTableNames.PoolDef,
                rows => EditRow(rows, 0, r =>
                {
                    var entries = L(r["entries"]);
                    (entries[0], entries[1]) = (entries[1], entries[0]);
                })), "후보 풀 순서");
            Assert.AreNotEqual(_official.ContentFingerprint, FingerprintWith(SchemaTableNames.CardDef,
                rows => { var c = rows.ToList(); (c[0], c[1]) = (c[1], c[0]); return c; }), "행 순서");
            Assert.AreNotEqual(_official.ContentFingerprint, FingerprintWith(SchemaTableNames.EncounterDef,
                rows => EditRow(rows, 0, r => L(r["enemyIds"]).Reverse())), "편성 배열 순서");
            Assert.AreNotEqual(_official.ContentFingerprint, FingerprintWith(SchemaTableNames.CardDef,
                rows => EditRow(rows, 0, r => r["cost"] = r["cost"].ToString())), "자료형 (숫자 → 문자열)");
        }

        [Test]
        public void CV07_All16OfficialTables_AreIncluded_InSchemaOrder()
        {
            Assert.AreEqual(16, SchemaTableNames.All.Count);
            string canonical = OfficialContentFingerprint.Canonicalize(SchemaTableNames.All, Schema.RowsOf);
            int at = -1, total = 0;
            foreach (string table in SchemaTableNames.All)
            {
                int count = Schema.RowsOf(table).Count;
                total += count;
                string header = "Ts" + table.Length + ":" + table + "N" + count + ";";
                int next = canonical.IndexOf(header, StringComparison.Ordinal);
                Assert.Greater(next, at, table + " 머리말이 SchemaTableNames.All 순서로 있다");
                at = next;
                Assert.Greater(count, 0, table);
                Assert.AreNotEqual(_official.ContentFingerprint, FingerprintWith(table,
                    rows => EditRow(rows, 0, r => r["id"] = (string)r["id"] + "X")), table + " 변경이 지문에 들어간다");
            }
            Assert.AreEqual(672, total, "16개 논리 테이블 672행 전체 (시작 유물 4 + 효과 4 포함)");
        }

        [Test]
        public void CV18_CultureIndependent_AndGoldenCanonicalForm()
        {
            var original = CultureInfo.CurrentCulture;
            try
            {
                foreach (string name in new[] { "tr-TR", "de-DE", "ar-SA", "fa-IR", "fr-FR" })
                {
                    CultureInfo.CurrentCulture = new CultureInfo(name);
                    Assert.AreEqual(_official.ContentFingerprint, OfficialContentFingerprint.Compute(Schema), name);
                }
            }
            finally { CultureInfo.CurrentCulture = original; }
            // OS 간 대조용 기록 (FIX-01 F07): 공식 카탈로그 전체 지문. 상세 로그(--logger "console;verbosity=detailed")에 나온다.
            TestContext.Out.WriteLine("IMP049A official ContentFingerprint=" + _official.ContentFingerprint + " os=" + Environment.OSVersion.Platform);

            // 정규화 형식 DLCF1 손계산 기대값 (`01` D-102). 키 서수 정렬, 배열 순서 보존, 정수 값 정수 표기, 실수 R 표기.
            var row = new DataRow(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = "x1", ["n"] = 1.5, ["k"] = 2.0, ["flag"] = true, ["z"] = null,
                ["list"] = new List<object> { "b", "a" },
                ["obj"] = new Dictionary<string, object>(StringComparer.Ordinal) { ["q"] = -3.0, ["p"] = "한" },
                ["e"] = 0.7
            });
            string canonical = OfficialContentFingerprint.Canonicalize(new[] { "A", "B" },
                t => t == "A" ? new[] { row } : Array.Empty<DataRow>());
            Assert.AreEqual("DLCF1|Ts1:AN1;o8{s1:ed0.7;s4:flagts2:ids2:x1s1:kd2;s4:lista2[s1:bs1:a]s1:nd1.5;s3:objo2{s1:ps1:한s1:qd-3;}s1:zn}Ts1:BN0;", canonical);
            Assert.AreEqual("7a07289225472e402963040723f16644d9ba4c8d612a31df47abf868ce85b428", OfficialContentFingerprint.Hash(canonical),
                "UTF-8 + SHA-256 (독립 계산 값)");
        }

        [Test]
        public void CV15_FingerprintAndRestore_ConsumeNoRandomness()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store);
            string rng = s.Run.CaptureRngState().ToJson();
            OfficialContentFingerprint.Compute(Schema);
            OfficialProductCatalog.LoadRequired(_catalogDir);
            Assert.AreEqual(rng, s.Run.CaptureRngState().ToJson(), "지문 계산은 런 난수를 쓰지 않는다");
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(Path.GetDirectoryName(store.FilePath)), _official, out var r, out _, out _));
            Assert.AreEqual(rng, r.Run.CaptureRngState().ToJson(), "판본 검증을 포함한 복원도 난수 0");
            var changed = OfficialProductCatalog.LoadRequired(CostChangedCatalog(s.Run.Deck[0].CardId));
            Assert.AreEqual(OfficialCheckpointStatus.RestoreRejected, OfficialRunCheckpointSession.TryResume(store, changed, out _, out _, out _));
            Assert.AreEqual(rng, s.Run.CaptureRngState().ToJson());
        }

        // ===== 공식 런 v4 파일 (CV-08~14·16·17) =====

        [Test]
        public void CV08_V4File_IsWrittenWithTheRunFingerprint_AndRestoresFromANewStore()
        {
            string dir = NewDir();
            var store = new OfficialRunCheckpointStore(dir);
            var s = Start(store);
            Assert.AreEqual("official_run_v4.json", Path.GetFileName(store.FilePath));
            Assert.IsFalse(File.Exists(Path.Combine(dir, OfficialRunCheckpointStore.PreviousVersionFileName)), "v3 파일을 만들지 않는다");
            string json = File.ReadAllText(store.FilePath);
            StringAssert.StartsWith("{\"SaveVersion\":4,\"ContentFingerprint\":\"" + _official.ContentFingerprint + "\",", json);
            Assert.AreEqual(_official.ContentFingerprint, s.Run.ContentFingerprint, "런 시작 때 귀속");

            var fresh = new OfficialRunCheckpointStore(dir);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(fresh, OfficialProductCatalog.LoadRequired(_catalogDir), out var r, out _, out string error), error);
            Assert.AreEqual(_official.ContentFingerprint, r.Run.ContentFingerprint);
            var recaptured = OfficialRunSave.Capture(r.Run, r.Phase);
            Assert.AreEqual(json, OfficialRunSave.ToJson(recaptured), "복원 → 재캡처 = 파일");
            Assert.AreEqual(OfficialCheckpointStatus.Ok, r.TryEnterBattle(out _), "이어서 다음 체크포인트도 같은 지문으로 저장");
            StringAssert.Contains("\"ContentFingerprint\":\"" + _official.ContentFingerprint + "\"", File.ReadAllText(store.FilePath));
        }

        private void ExpectRejected(OfficialRunCheckpointStore store, string contents, OfficialCheckpointStatus expected, string what)
        {
            File.WriteAllText(store.FilePath, contents);
            Assert.AreEqual(expected, OfficialRunCheckpointSession.TryResume(store, _official, out var session, out _, out string error), what + ": " + error);
            Assert.IsNull(session);
            Assert.AreNotEqual(OfficialCheckpointStatus.Ok,
                OfficialRunCheckpointSession.TryStartNew(store, _official, "RUN-049A-NEW", 3L, "NEC", Profile(), out _), what + ": 새 런 대체 없음");
            Assert.AreEqual(contents, File.ReadAllText(store.FilePath), what + ": 원문 보존");
        }

        [Test]
        public void CV10_MissingOrMalformedFingerprint_IsRejected_AndFileIsKept()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            Start(store);
            string good = File.ReadAllText(store.FilePath);
            string fp = _official.ContentFingerprint;
            string field = ",\"ContentFingerprint\":\"" + fp + "\"";
            StringAssert.Contains(field, good);

            ExpectRejected(store, good.Replace(field, ""), OfficialCheckpointStatus.CheckpointUnreadable, "누락");
            ExpectRejected(store, good.Replace(fp, fp.ToUpperInvariant()), OfficialCheckpointStatus.CheckpointUnreadable, "대문자");
            ExpectRejected(store, good.Replace(fp, fp.Substring(1)), OfficialCheckpointStatus.CheckpointUnreadable, "63자리");
            ExpectRejected(store, good.Replace(fp, "g" + fp.Substring(1)), OfficialCheckpointStatus.CheckpointUnreadable, "16진수 아님");
            ExpectRejected(store, good.Replace(field, ",\"ContentFingerprint\":null"), OfficialCheckpointStatus.CheckpointUnreadable, "null");
            ExpectRejected(store, good.Replace(fp, new string('0', 64)), OfficialCheckpointStatus.RestoreRejected, "다른 판본");
        }

        private static string AsV3(string v4Json, string fingerprint) =>
            v4Json.Replace("{\"SaveVersion\":4,\"ContentFingerprint\":\"" + fingerprint + "\",", "{\"SaveVersion\":3,");

        [Test]
        public void CV11_ExistingV3File_IsKeptUnconverted_AndRejectedAsUnsupported()
        {
            string dir = NewDir();
            var store = new OfficialRunCheckpointStore(dir);
            var s = Start(store);
            string v3 = AsV3(File.ReadAllText(store.FilePath), s.Run.ContentFingerprint);
            StringAssert.StartsWith("{\"SaveVersion\":3,\"RunId\":", v3);
            File.Delete(store.FilePath);
            File.WriteAllText(store.PreviousVersionFilePath, v3);

            var fresh = new OfficialRunCheckpointStore(dir);
            Assert.IsFalse(fresh.HasCheckpoint);
            Assert.AreEqual(OfficialCheckpointStatus.UnsupportedVersion, OfficialRunCheckpointSession.TryResume(fresh, _official, out var none, out _, out string error));
            Assert.IsNull(none);
            StringAssert.Contains("official_run_v3.json", error);
            Assert.AreEqual(v3, File.ReadAllText(fresh.PreviousVersionFilePath), "v3 원문 보존 (변환·삭제 없음)");
            Assert.IsFalse(File.Exists(fresh.FilePath), "v4로 변환하지 않는다");

            // v4 경로에 v3 내용이 있어도 미지원 저장
            File.WriteAllText(fresh.FilePath, v3);
            Assert.AreEqual(OfficialCheckpointStatus.UnsupportedVersion, OfficialRunCheckpointSession.TryResume(fresh, _official, out _, out _, out _));
            Assert.AreEqual(v3, File.ReadAllText(fresh.FilePath));
        }

        [Test]
        public void CV12_V3RunPresent_BlocksANewRunEverywhere_AndSettlementIsNotRecovered()
        {
            string dir = NewDir();
            var store = new OfficialRunCheckpointStore(dir);
            var s = Start(store);
            string v3 = AsV3(File.ReadAllText(store.FilePath), s.Run.ContentFingerprint);
            File.Delete(store.FilePath);
            File.WriteAllText(store.PreviousVersionFilePath, v3);
            var profileStore = new OfficialProfileFileStore(dir);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));
            string profile = File.ReadAllText(profileStore.FilePath);

            var fresh = new OfficialRunCheckpointStore(dir);
            Assert.AreEqual(OfficialCheckpointStatus.UnsupportedVersion,
                OfficialRunCheckpointSession.TryStartNew(fresh, _official, "RUN-049A-BYPASS", 9L, "NEC", Profile(), out var started), "v4가 없어도 v3 런을 무시한 새 런 없음");
            Assert.IsNull(started);
            Assert.IsFalse(File.Exists(fresh.FilePath));
            Assert.IsFalse(OfficialSettlementRecovery.ReadOfficialRunStartProfile(fresh, profileStore, _official).IsAvailable, "제품 시작 조회도 신규 런 차단");
            Assert.AreEqual(OfficialSettlementRecoveryStatus.RunCheckpointInvalid,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(fresh, profileStore, _official, out _), "v3 정산 대기에 예외를 두지 않는다");
            Assert.AreEqual(profile, File.ReadAllText(profileStore.FilePath), "프로필 변경 없음");
            Assert.AreEqual(v3, File.ReadAllText(fresh.PreviousVersionFilePath));
        }

        [Test]
        public void CV13_ContentMismatch_BlocksReplacingTheExistingFile()
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store);
            string saved = File.ReadAllText(store.FilePath);
            var changed = OfficialProductCatalog.LoadRequired(CostChangedCatalog(s.Run.Deck[0].CardId));

            Assert.IsFalse(store.TryReplace(saved, saved, changed, out var failure), "다른 판본 카탈로그 기준으로는 교체하지 않는다");
            Assert.IsNotNull(failure);
            Assert.AreEqual(saved, File.ReadAllText(store.FilePath));
            Assert.AreEqual(OfficialCheckpointStatus.RestoreRejected,
                OfficialRunCheckpointSession.TryStartNew(store, changed, "RUN-049A-OTHER", 5L, "NEC", Profile(), out _));
            Assert.AreEqual(saved, File.ReadAllText(store.FilePath));
            // 원래 판본 세션은 계속 저장한다
            Assert.AreEqual(OfficialCheckpointStatus.Ok, s.TryEnterBattle(out _));
        }

        [Test]
        public void CV14_SettlementPendingWithContentMismatch_IsRejectedSafely()
        {
            string dir = NewDir();
            var store = new OfficialRunCheckpointStore(dir);
            var s = Start(store);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, s.TryEnterBattle(out var battle));
            battle.ExecuteJudgment(new JudgmentInputRecord("Imp049ALethal", battle.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(), Target = c.Player, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }),
                JudgmentInputKind.System);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, s.TryFinishBattle(battle, out _));
            Assert.AreEqual(OfficialRunSavePhase.SettlementPending, s.Phase);
            string pending = File.ReadAllText(store.FilePath);
            var profileStore = new OfficialProfileFileStore(dir);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));
            string profile = File.ReadAllText(profileStore.FilePath);
            var changed = OfficialProductCatalog.LoadRequired(CostChangedCatalog(s.Run.Deck[0].CardId));

            Assert.AreEqual(OfficialCheckpointStatus.RestoreRejected, OfficialRunCheckpointSession.TryResume(store, changed, out _, out var settlement, out _));
            Assert.IsNull(settlement, "정산 대기 예외 없음: 판본이 다르면 정산 대상으로도 읽지 않는다");
            Assert.AreEqual(OfficialSettlementRecoveryStatus.RunCheckpointInvalid,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(store, profileStore, changed, out _));
            Assert.IsFalse(OfficialSettlementRecovery.ReadOfficialRunStartProfile(store, profileStore, changed).IsAvailable, "신규 런 자동 생성 없음");
            Assert.AreEqual((pending, profile), (File.ReadAllText(store.FilePath), File.ReadAllText(profileStore.FilePath)), "지급·패배 기록·삭제 없음");

            // 같은 판본이면 기존 계약대로 정산한다 (IMP-048)
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(store, profileStore, _official, out _));
        }

        [Test]
        public void CV16_ProfileV3RngV1AndMapRuleVersion_AreUnchanged()
        {
            Assert.AreEqual(3, OfficialProfileSave.CurrentVersion);
            Assert.AreEqual("official_profile_v3.json", OfficialProfileFileStore.FileName);
            Assert.AreEqual(1, RngStateSnapshot.CurrentVersion);
            Assert.AreEqual(1, RunMapLayout.RuleVersion);
            string dir = NewDir();
            var profileStore = new OfficialProfileFileStore(dir);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out string profileJson, out _));
            StringAssert.StartsWith("{\"SaveVersion\":3,", profileJson);
            StringAssert.DoesNotContain("ContentFingerprint", profileJson, "프로필 스키마는 바꾸지 않는다");
        }

        [Test]
        public void CV17_FingerprintCannotBeReassignedAfterStart_AndTamperingCannotBeSaved()
        {
            Assert.IsFalse(typeof(RunState).GetProperty(nameof(RunState.ContentFingerprint)).SetMethod.IsPublic, "런 판본 공개 설정자 없음");
            Assert.IsFalse(typeof(OfficialProductCatalog).GetProperty(nameof(OfficialProductCatalog.ContentFingerprint)).SetMethod.IsPublic);

            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store);
            string saved = File.ReadAllText(store.FilePath);
            s.Run.ContentFingerprint = new string('0', 64); // 내부 경로로 판본을 바꿔도
            Assert.AreEqual(new string('0', 64), OfficialRunSave.Capture(s.Run).ContentFingerprint, "저장은 현재 카탈로그 지문으로 덮지 않는다 (D-106)");
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, s.TryEnterBattle(out var hidden), "다른 판본 상태는 체크포인트로 확정하지 않는다");
            Assert.IsNull(hidden);
            Assert.AreEqual(saved, File.ReadAllText(store.FilePath), "정상본 유지");
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(store, _official, out var r, out _, out _));
            Assert.AreEqual(_official.ContentFingerprint, r.Run.ContentFingerprint);

            // 지문 원천인 검증 행은 동결돼 있어 실행 중 바꿀 수 없다
            var frozen = Schema.RowsOf(SchemaTableNames.CardDef)[0];
            Assert.IsTrue(frozen.TryGetRaw("cost", out _));
            var field = typeof(DataRow).GetField("_values", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.IsNotNull(field, "DataRow 내부 저장소 이름이 바뀌면 이 검사를 갱신한다");
            Assert.Throws<NotSupportedException>(() => ((IDictionary<string, object>)field.GetValue(frozen))["cost"] = 0.0);
        }

        // ===== FIX-01 F01: 런 카탈로그 재연결 보호 (CHECK-03, CV-17, `01` D-106) =====

        [Test]
        public void CV17_F01_RunCatalog_HasNoOutsideSetter_SoTheEditionCheckCannotBeBypassed()
        {
            Assert.IsNull(typeof(RunState).GetField(nameof(RunState.OfficialCatalog)), "공개 필드 아님 (필드 대입으로 판본 검사 우회 불가)");
            var prop = typeof(RunState).GetProperty(nameof(RunState.OfficialCatalog));
            Assert.IsNotNull(prop);
            Assert.IsTrue(prop.SetMethod == null || prop.SetMethod.IsPrivate, "설정자는 RunState 안에서만 (런 시작 귀속·AttachOfficialCatalog)");
        }

        [Test]
        public void CV17_F01_ReattachingADifferentEditionCatalog_ToAnAttributedRun_IsRejected_AndChangesNothing()
        {
            string dir = NewDir();
            var store = new OfficialRunCheckpointStore(dir);
            var profileStore = new OfficialProfileFileStore(dir);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));
            var s = Start(store);
            var run = s.Run;
            string cardId = run.Deck[0].CardId;
            var changed = OfficialProductCatalog.LoadRequired(CostChangedCatalog(cardId));
            Assert.AreNotEqual(_official.ContentFingerprint, changed.ContentFingerprint);
            Assert.AreNotEqual(_official.Cards.Get(cardId).Cost, changed.Cards.Get(cardId).Cost, "같은 ID, 다른 비용");
            Assert.IsTrue(run.Deck.All(c => changed.Cards.Get(c.CardId) != null), "정의 ID 검사만으로는 거를 수 없는 카탈로그");
            string saved = File.ReadAllText(store.FilePath);
            string profile = File.ReadAllText(profileStore.FilePath);
            string rng = run.CaptureRngState().ToJson();
            string state = OfficialRunSave.ToJson(OfficialRunSave.Capture(run, s.Phase));

            var ex = Assert.Throws<InvalidOperationException>(() => run.AttachOfficialCatalog(changed), "다른 판본 재연결 거부");
            StringAssert.Contains(_official.ContentFingerprint, ex.Message);
            Assert.AreSame(_official, run.OfficialCatalog, "기존 카탈로그 유지");
            Assert.AreEqual(_official.ContentFingerprint, run.ContentFingerprint, "런 판본을 새 판본으로 갱신하지 않는다");
            Assert.AreEqual(_official.Cards.Get(cardId).Cost, run.OfficialCatalog.Cards.Get(cardId).Cost, "SpecialEventBattle·OfficialEventFlow가 읽는 카탈로그도 원래 판본");
            Assert.AreEqual(state, OfficialRunSave.ToJson(OfficialRunSave.Capture(run, s.Phase)), "런 상태 불변");
            Assert.AreEqual(rng, run.CaptureRngState().ToJson(), "RNG 불변");
            Assert.AreEqual((saved, profile), (File.ReadAllText(store.FilePath), File.ReadAllText(profileStore.FilePath)), "파일·프로필 불변");

            // 같은 판본을 새로 읽은 다른 객체는 연결된다 (실제 새 카탈로그 읽기)
            var same = OfficialProductCatalog.LoadRequired(_catalogDir);
            Assert.AreNotSame(_official, same);
            run.AttachOfficialCatalog(same);
            Assert.AreSame(same, run.OfficialCatalog);
            Assert.AreEqual(_official.ContentFingerprint, run.ContentFingerprint);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, s.TryEnterBattle(out _), "거부 뒤에도 원래 판본으로 정상 진행·저장");

            // 정상 복원(같은 판본)은 그대로 되고, 복원된 런에도 같은 보호가 걸린다
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(dir), _official, out var r, out _, out string error), error);
            Assert.Throws<InvalidOperationException>(() => r.Run.AttachOfficialCatalog(changed));
            Assert.AreSame(_official, r.Run.OfficialCatalog);
        }

        // ===== FIX-01 F02: v3 보호와 최초 v4 쓰기 경계 (CHECK-04, CV-12·13, `01` D-104) =====

        /// <summary>
        /// 결정적 상태 변화·오류 주입 파일 시스템 (IMP-047 FaultFiles와 같은 방식). 스레드·Sleep 없이,
        /// v3 부재를 확인한 뒤 처음 v4 존재를 물을 때 v3 파일을 만든다 (시작 검사와 최초 쓰기 사이의 경계).
        /// </summary>
        private sealed class HookFiles : ISaveFileSystem
        {
            private readonly PhysicalSaveFileSystem _physical = new PhysicalSaveFileSystem();
            private readonly string _v4, _v3;
            private bool _v3SeenAbsent;
            public string CreateV3AfterStartCheck;
            public bool FailMoveOnce, FailReplaceOnce;

            public HookFiles(OfficialRunCheckpointStore paths) { _v4 = paths.FilePath; _v3 = paths.PreviousVersionFilePath; }

            public bool Exists(string path)
            {
                if (CreateV3AfterStartCheck != null && _v3SeenAbsent && path == _v4)
                {
                    File.WriteAllText(_v3, CreateV3AfterStartCheck);
                    CreateV3AfterStartCheck = null;
                }
                bool exists = _physical.Exists(path);
                if (path == _v3 && !exists) _v3SeenAbsent = true;
                return exists;
            }

            public void CreateDirectory(string path) => _physical.CreateDirectory(path);
            public string ReadAllText(string path) => _physical.ReadAllText(path);
            public void WriteAllText(string path, string contents) => _physical.WriteAllText(path, contents);
            public string[] GetFiles(string path, string pattern) => _physical.GetFiles(path, pattern);
            public void Delete(string path) => _physical.Delete(path);

            public void Move(string source, string destination)
            {
                if (FailMoveOnce) { FailMoveOnce = false; throw new IOException("injected move failure"); }
                _physical.Move(source, destination);
            }

            public void Replace(string source, string destination)
            {
                if (FailReplaceOnce) { FailReplaceOnce = false; throw new IOException("injected replace failure"); }
                _physical.Replace(source, destination);
            }
        }

        /// <summary>정상 진행 중(Map) 또는 실제 정산 대기(SettlementPending) v4 파일 원문과 그 v3 형태.</summary>
        private string RealV4(bool settlementPending, out string v3, string runId = "RUN-049A-V3")
        {
            var store = new OfficialRunCheckpointStore(NewDir());
            var s = Start(store, runId: runId);
            if (settlementPending)
            {
                Assert.AreEqual(OfficialCheckpointStatus.Ok, s.TryEnterBattle(out var battle));
                battle.ExecuteJudgment(new JudgmentInputRecord("Imp049ALethal", battle.Player.EntityId),
                    c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(), Target = c.Player, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }),
                    JudgmentInputKind.System);
                Assert.AreEqual(OfficialCheckpointStatus.Ok, s.TryFinishBattle(battle, out _));
                Assert.AreEqual(OfficialRunSavePhase.SettlementPending, s.Phase, "실제 정산 대기 파일");
            }
            string v4 = File.ReadAllText(store.FilePath);
            v3 = AsV3(v4, s.Run.ContentFingerprint);
            StringAssert.StartsWith("{\"SaveVersion\":3,", v3);
            if (settlementPending) StringAssert.Contains("\"Phase\":\"SettlementPending\"", v3);
            return v4;
        }

        private static string ProfileOf(string dir, out OfficialProfileFileStore profileStore)
        {
            profileStore = new OfficialProfileFileStore(dir);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));
            return File.ReadAllText(profileStore.FilePath);
        }

        [TestCase(false, TestName = "CV13_F02_V3AppearsBetweenStartCheckAndFirstWrite_FirstV4WriteIsRefused_InProgressV3")]
        [TestCase(true, TestName = "CV13_F02_V3AppearsBetweenStartCheckAndFirstWrite_FirstV4WriteIsRefused_SettlementPendingV3")]
        public void CV13_F02_V3AppearsBetweenStartCheckAndFirstWrite_FirstV4WriteIsRefused(bool settlementPending)
        {
            RealV4(settlementPending, out string v3);
            string dir = NewDir();
            Directory.CreateDirectory(dir);
            string profile = ProfileOf(dir, out var profileStore);
            var paths = new OfficialRunCheckpointStore(dir);
            var files = new HookFiles(paths) { CreateV3AfterStartCheck = v3 };
            var store = new OfficialRunCheckpointStore(dir, files);

            var status = OfficialRunCheckpointSession.TryStartNew(store, _official, "RUN-049A-RACE", 11L, "NEC", Profile(), out var session);
            Assert.IsNull(files.CreateV3AfterStartCheck, "주입이 실제로 시작 검사 뒤에 일어났다");
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, status, "같은 잠금 안의 최초 v4 쓰기 직전에 v3를 다시 확인한다");
            Assert.AreEqual("PREVIOUS_VERSION_PRESENT", session.LastSaveFailure.Code);
            Assert.IsTrue(session.IsSaveBlocked);
            Assert.IsFalse(File.Exists(store.FilePath), "신규 v4 미생성");

            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, session.RetrySave(), "v3가 있는 동안 재시도도 차단");
            Assert.AreEqual("PREVIOUS_VERSION_PRESENT", session.LastSaveFailure.Code);
            Assert.IsFalse(File.Exists(store.FilePath));
            Assert.AreEqual(v3, File.ReadAllText(store.PreviousVersionFilePath), "v3 원문 보존");
            Assert.AreEqual(profile, File.ReadAllText(profileStore.FilePath), "프로필 불변");
            Assert.AreEqual(OfficialCheckpointStatus.UnsupportedVersion, store.TryLoad(_official, out _, out _, out _));
        }

        [TestCase(false, TestName = "CV13_F02_FirstSaveFailed_ThenV3Present_RetrySaveIsRefused_InProgressV3")]
        [TestCase(true, TestName = "CV13_F02_FirstSaveFailed_ThenV3Present_RetrySaveIsRefused_SettlementPendingV3")]
        public void CV13_F02_FirstSaveFailed_ThenV3Present_RetrySaveIsRefused(bool settlementPending)
        {
            RealV4(settlementPending, out string v3);
            string dir = NewDir();
            Directory.CreateDirectory(dir);
            string profile = ProfileOf(dir, out var profileStore);
            var files = new HookFiles(new OfficialRunCheckpointStore(dir)) { FailMoveOnce = true };
            var store = new OfficialRunCheckpointStore(dir, files);

            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed,
                OfficialRunCheckpointSession.TryStartNew(store, _official, "RUN-049A-RETRY", 12L, "NEC", Profile(), out var session), "최초 저장 실패 (주입)");
            Assert.AreEqual("SAVE_WRITE_FAILED", session.LastSaveFailure.Code);
            File.WriteAllText(store.PreviousVersionFilePath, v3);

            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, session.RetrySave(), "재시도로 v3 런을 우회해 새 v4를 만들지 않는다");
            Assert.AreEqual("PREVIOUS_VERSION_PRESENT", session.LastSaveFailure.Code);
            Assert.IsFalse(File.Exists(store.FilePath));
            Assert.AreEqual(v3, File.ReadAllText(store.PreviousVersionFilePath));
            Assert.AreEqual(profile, File.ReadAllText(profileStore.FilePath));
        }

        [TestCase(false, TestName = "CV12_F02_DirectFirstWriteWithV3Present_IsRefused_InProgressV3")]
        [TestCase(true, TestName = "CV12_F02_DirectFirstWriteWithV3Present_IsRefused_SettlementPendingV3")]
        public void CV12_F02_DirectFirstWriteWithV3Present_IsRefused(bool settlementPending)
        {
            RealV4(settlementPending, out string v3);
            string valid = RealV4(false, out _, runId: "RUN-049A-VALID");
            string dir = NewDir();
            Directory.CreateDirectory(dir);
            string profile = ProfileOf(dir, out var profileStore);
            var store = new OfficialRunCheckpointStore(dir);
            File.WriteAllText(store.PreviousVersionFilePath, v3);

            Assert.IsFalse(store.TryReplace(null, valid, _official, out var failure), "TryReplace(null, 정상 v4)로 신규 런 우회 차단");
            Assert.AreEqual("PREVIOUS_VERSION_PRESENT", failure.Code);
            Assert.IsFalse(File.Exists(store.FilePath));
            Assert.AreEqual(v3, File.ReadAllText(store.PreviousVersionFilePath));
            Assert.AreEqual(profile, File.ReadAllText(profileStore.FilePath));
            Assert.AreEqual(OfficialCheckpointStatus.UnsupportedVersion,
                OfficialRunCheckpointSession.TryStartNew(store, _official, "RUN-049A-NEW", 13L, "NEC", Profile(), out _));
            Assert.IsEmpty(Directory.GetFiles(dir, "*.tmp"), "임시 파일 없음");
        }

        [Test]
        public void CV12_F02_V3AndV4Coexist_V4ReplacementAndSaveFailureRecoveryStillWork_ButNoNewRunAfterV4IsGone()
        {
            RealV4(true, out string v3);
            string dir = NewDir();
            var paths = new OfficialRunCheckpointStore(dir);
            var files = new HookFiles(paths);
            var store = new OfficialRunCheckpointStore(dir, files);
            var s = Start(store);
            File.WriteAllText(store.PreviousVersionFilePath, v3);

            // 기존 v4 읽기·교체 계약 유지
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(store, _official, out var resumed, out _, out _), "v3와 공존해도 v4를 읽는다");
            files.FailReplaceOnce = true;
            Assert.AreEqual(OfficialCheckpointStatus.SaveFailed, resumed.TryEnterBattle(out _), "기존 v4 교체 실패 (주입)");
            Assert.AreEqual(OfficialCheckpointStatus.Ok, resumed.RetrySave(), "기존 v4 저장 실패 복구 유지");
            Assert.AreEqual(OfficialRunSavePhase.BattleEntry, resumed.Phase);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, resumed.TryEnterBattle(out var battle), "실패한 진입의 전투는 닫혔으므로 다시 진입 (v4 교체)");

            // 정상 정산으로 v4가 사라진 뒤에도 v3를 무시하고 새 런을 만들지 않는다
            battle.ExecuteJudgment(new JudgmentInputRecord("Imp049ALethal", battle.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(), Target = c.Player, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }),
                JudgmentInputKind.System);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, resumed.TryFinishBattle(battle, out _));
            var profileStore = new OfficialProfileFileStore(dir);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled, OfficialSettlementRecovery.TrySettlePendingFromFiles(store, profileStore, _official, out _));
            Assert.IsFalse(File.Exists(store.FilePath), "정산 확정 뒤 v4 제거 (IMP-048)");
            Assert.AreEqual(OfficialCheckpointStatus.UnsupportedVersion,
                OfficialRunCheckpointSession.TryStartNew(store, _official, "RUN-049A-AFTER", 14L, "NEC", Profile(), out var none));
            Assert.IsNull(none);
            Assert.IsFalse(File.Exists(store.FilePath));
            Assert.AreEqual(v3, File.ReadAllText(store.PreviousVersionFilePath), "v3 원문 보존");
            Assert.AreNotEqual(s.Run.RunId, "RUN-049A-AFTER");
        }

        [Test]
        public void CV13_F02_CorruptUnsupportedOrOtherEditionV4_PassedAsExpectedJson_IsNotReplaced()
        {
            string valid = RealV4(false, out string v3);
            var changed = OfficialProductCatalog.LoadRequired(CostChangedCatalog(_official.ClassConfig("NEC").StartDeckCardIds[0]));
            string otherEdition = valid.Replace(_official.ContentFingerprint, changed.ContentFingerprint);
            foreach (var (what, contents) in new[] { ("손상", "{\"SaveVersion\":4,"), ("미지원 v3 내용", v3), ("다른 판본 v4", otherEdition) })
            {
                string dir = NewDir();
                Directory.CreateDirectory(dir);
                var store = new OfficialRunCheckpointStore(dir);
                File.WriteAllText(store.FilePath, contents);
                Assert.IsFalse(store.TryReplace(contents, valid, _official, out var failure), what + ": 기존 파일 검증 실패면 교체하지 않는다");
                Assert.IsNotNull(failure, what);
                Assert.AreEqual(contents, File.ReadAllText(store.FilePath), what + ": 원문 보존");
                Assert.IsEmpty(Directory.GetFiles(dir, "*.tmp"), what + ": 임시 파일 없음");
            }
        }

        [Test]
        public void CV13_F02_DirectReplaceWithAnotherRunsValidJson_IsRefused_SameRunReplaceStillWorks()
        {
            string dir = NewDir();
            var store = new OfficialRunCheckpointStore(dir);
            var s = Start(store, runId: "RUN-049A-A");
            string current = File.ReadAllText(store.FilePath);
            string otherRun = RealV4(false, out _, runId: "RUN-049A-B");

            Assert.IsFalse(store.TryReplace(current, otherRun, _official, out var failure), "단일 런 슬롯을 다른 RunId의 정상 JSON으로 대체하지 않는다 (`RD-19` §3)");
            Assert.AreEqual("RUN_MISMATCH", failure.Code);
            Assert.AreEqual(current, File.ReadAllText(store.FilePath));
            Assert.AreEqual(OfficialCheckpointStatus.Ok, s.TryEnterBattle(out _), "같은 런의 정상 교체는 그대로");
        }

        [Test]
        public void CV17_F01_UnattributedRun_KeepsItsAttachedEdition_AndIsNotAttributedByReattach()
        {
            // 판본이 귀속되지 않은 런(레거시 RunSave 복원 경로)도 이미 연결된 공식 카탈로그를 다른 판본으로 바꾸지 않는다
            var run = RunFlow.NewRun("RUN-049A-LEGACY", 7L, "NEC", 80, _official.ClassConfig("NEC").StartDeckCardIds, Array.Empty<string>(), mode: RunMode.FiveFloors);
            Assert.IsNull(run.ContentFingerprint);
            run.AttachOfficialCatalog(_official);
            Assert.IsNull(run.ContentFingerprint, "재연결은 판본을 새로 귀속하지 않는다 (D-106: 런 시작 때만)");
            var changed = OfficialProductCatalog.LoadRequired(CostChangedCatalog(run.Deck[0].CardId));
            Assert.Throws<InvalidOperationException>(() => run.AttachOfficialCatalog(changed));
            Assert.AreSame(_official, run.OfficialCatalog);
        }
    }

    /// <summary>테스트 전용 JSON 작성기: 들여쓰기·줄바꿈·키 순서를 바꿔 같은 데이터를 다른 원문으로 쓴다 (CV-02).</summary>
    internal static class TestJson
    {
        public static string Write(object value, string indent, string newline, bool reverseKeys)
        {
            var sb = new StringBuilder();
            Append(sb, value, indent, newline, reverseKeys, 0);
            sb.Append(newline);
            return sb.ToString();
        }

        private static void Append(StringBuilder sb, object value, string indent, string nl, bool rev, int depth)
        {
            string pad(int d) => string.Concat(Enumerable.Repeat(indent, d));
            switch (value)
            {
                case null: sb.Append("null"); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case double d: sb.Append(d.ToString("R", CultureInfo.InvariantCulture)); break;
                case string s:
                    sb.Append('"');
                    foreach (char c in s)
                    {
                        if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                        else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                    }
                    sb.Append('"');
                    break;
                case Dictionary<string, object> o:
                {
                    var keys = o.Keys.ToList();
                    if (rev) keys.Reverse();
                    sb.Append('{');
                    for (int i = 0; i < keys.Count; i++)
                    {
                        sb.Append(i == 0 ? "" : ",").Append(nl).Append(pad(depth + 1));
                        Append(sb, keys[i], indent, nl, rev, depth + 1);
                        sb.Append(": ");
                        Append(sb, o[keys[i]], indent, nl, rev, depth + 1);
                    }
                    if (keys.Count > 0) sb.Append(nl).Append(pad(depth));
                    sb.Append('}');
                    break;
                }
                case List<object> a:
                    sb.Append('[');
                    for (int i = 0; i < a.Count; i++)
                    {
                        sb.Append(i == 0 ? "" : ",").Append(nl).Append(pad(depth + 1));
                        Append(sb, a[i], indent, nl, rev, depth + 1);
                    }
                    if (a.Count > 0) sb.Append(nl).Append(pad(depth));
                    sb.Append(']');
                    break;
                default: throw new ArgumentException("unsupported json value " + value.GetType());
            }
        }
    }
}
