using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-043B (#206) 공식 이벤트 EventDef 8종·칸 템플릿 MapSlotTemplate 45칸 정적 데이터 계약 (RD-18 §6.16, 사용자 승인 D-01~05·FIX-01~07).
    /// 기대값은 RD-12 §7.2·RD-21 §18(이벤트), RD-11 §2.1(칸), RD-18 §9·부록 §7(ID·표시명)과 EXEC-01 승인 계약(14·22 가중치)에서 가져온다.
    /// 거부 사례 표는 tools/test_check_catalog_staging_run_events.py와 1:1 동치다 (C# 전체 카탈로그·C# staging·Python staging 같은 판정).
    /// 실행기 일치(TEST-D·E·F)는 기존 Core 실행 계약(OfficialEventFlow·RunMapLayout·BattleRewardEconomy·OfficialShopPrices)과 데이터 선언의 대조다.
    /// 이 테스트의 PASS는 제품 실행기 연결 PASS가 아니다. 제품 경로 연결은 IMP-044다 (D-04).
    /// </summary>
    [Category("IMP_043B")]
    public class Imp043bRunEventDataContractTests
    {
        private const string RunEventsFile = "run-events.xlsx";
        private const string EvtT = SchemaTableNames.EventDef;
        private const string SlotT = SchemaTableNames.MapSlotTemplate;

        private static readonly string[] EventOrder =
        {
            "EVT_DEVIL_PACT", "EVT_BLOOD_ALTAR", "EVT_CURSED_CHEST", "EVT_SOUL_PRISON",
            "EVT_WANDER_MERCHANT", "EVT_FORGOTTEN_SHRINE", "EVT_DARK_WAGER", "EVT_GRAVE_WHISPER",
        };

        // ---------- 파일·fixture 헬퍼 ----------

        private static string RepoRoot()
        {
            foreach (string start in new[] { TestContext.CurrentContext.TestDirectory, Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var dir = new DirectoryInfo(start);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "DarkLegion", "CatalogStaging", "classes.xlsx")))
                        return dir.FullName;
                    dir = dir.Parent;
                }
            }
            Assert.Fail("저장소 루트를 찾을 수 없습니다.");
            return null;
        }

        private static string StagingDir() => Path.Combine(RepoRoot(), "DarkLegion", "CatalogStaging");

        private static Dictionary<string, List<Dictionary<string, object>>> Raw(string file)
        {
            string path = Path.Combine(StagingDir(), file);
            Assert.IsTrue(File.Exists(path), file + " 파일이 없습니다.");
            var sheets = Imp038ClassStartDeckDataContractTests.ReadWorkbook(path);
            foreach (var row in sheets.Values.SelectMany(r => r))
                foreach (string key in row.Keys.ToList())
                    if (row[key] is IList<object> list && list.Count > 0 && list.All(v => v is string s && int.TryParse(s, out _)))
                        row[key] = list.Select(v => (object)(double)int.Parse((string)v)).ToList();
            return sheets;
        }

        private static CatalogStagingDocument Doc(string file, Dictionary<string, List<Dictionary<string, object>>> sheets) =>
            new CatalogStagingDocument(file, sheets.ToDictionary(
                kv => kv.Key, kv => (IReadOnlyList<DataRow>)kv.Value.Select(r => new DataRow(r)).ToList(), StringComparer.Ordinal));

        private static CatalogStagingValidationResult Staging(params CatalogStagingDocument[] docs) =>
            CatalogStagingValidator.Validate(docs, Imp039bEleCardDataContractTests.OfficialRegistry());

        private static object DeepClone(object value)
        {
            if (value is IReadOnlyDictionary<string, object> d) return d.ToDictionary(kv => kv.Key, kv => DeepClone(kv.Value), StringComparer.Ordinal);
            if (value is IReadOnlyList<object> l) return l.Select(DeepClone).ToList();
            return value;
        }

        private static List<Dictionary<string, object>> CloneRows(IEnumerable<Dictionary<string, object>> rows) =>
            rows.Select(r => (Dictionary<string, object>)DeepClone(r)).ToList();

        /// <summary>
        /// 공식 검증 경로(Official 문맥) 테스트 전용: 레거시 fixture의 합성 EventDef(피의 제단 1행)·MapSlotTemplate 45칸(1층 P6 Shop·P3/P4 Event 합성)을
        /// 승인된 run-events.xlsx 원본 행으로 바꾼다 (EventDef 1 → 8, MapSlotTemplate 45 유지, FIX-07 합성 제품 데이터 의존 없음).
        /// Python apply_official_run_event_fixture와 같은 규칙이다. 레거시 fixture 원본과 제품 데이터는 바꾸지 않는다.
        /// </summary>
        internal static void ApplyOfficialRunEvents(Dictionary<string, List<DataRow>> tables)
        {
            var wb = Raw(RunEventsFile);
            Assert.AreEqual(8, wb[EvtT].Count, "run-events.xlsx EventDef 원본 행 수");
            Assert.AreEqual(45, wb[SlotT].Count, "run-events.xlsx MapSlotTemplate 원본 행 수");
            ReplaceRunEventTables(tables, wb[EvtT], wb[SlotT]);
        }

        private static void ReplaceRunEventTables(Dictionary<string, List<DataRow>> tables,
            IEnumerable<Dictionary<string, object>> events, IEnumerable<Dictionary<string, object>> slots)
        {
            tables[EvtT] = events.Select(r => new DataRow((Dictionary<string, object>)DeepClone(r))).ToList();
            tables[SlotT] = slots.Select(r => new DataRow((Dictionary<string, object>)DeepClone(r))).ToList();
        }

        private static Dictionary<string, List<DataRow>> OfficialFull() => Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();

        private static SchemaValidationResult ValidateFull(Dictionary<string, List<DataRow>> tables, SchemaValidationOptions options = null) =>
            DataSchemaValidator.Validate(new GameData(DataSchemaValidationTests.Sheets(tables)), options);

        private static string Dump(IEnumerable<DataValidationError> errors) =>
            string.Join("\n", errors.Select(e => $"{e.Table}/{e.RecordId}.{e.Field} [{e.ErrorKind}] ({e.ActualOrTargetValue}): {e.Reason}"));

        private static bool Has(IEnumerable<DataValidationError> errors, string table, string id, string field) =>
            errors.Any(e => e.Table == table && e.RecordId == id && e.Field == field);

        private static Dictionary<string, object> Row(List<Dictionary<string, object>> rows, string id) => rows.Single(r => (string)r["id"] == id);

        private static IReadOnlyList<object> List(object raw) => (IReadOnlyList<object>)raw;
        private static IReadOnlyDictionary<string, object> Obj(object raw) => (IReadOnlyDictionary<string, object>)raw;
        private static int Int(object raw) { Assert.IsTrue(RunEventDataSchema.TryInt(raw, out long v), "정수 " + raw); return (int)v; }

        /// <summary>선택지 하나의 모든 단계(분기·중간 선택·승리 효과 포함)를 펼친다.</summary>
        private static IEnumerable<IReadOnlyDictionary<string, object>> Steps(object raw)
        {
            if (!(raw is IReadOnlyList<object> list)) yield break;
            foreach (var item in list)
            {
                if (item is IReadOnlyList<object>) { foreach (var s in Steps(item)) yield return s; continue; }
                var step = Obj(item);
                yield return step;
                if (step.TryGetValue("outcomes", out object outs))
                    foreach (var o in List(outs)) foreach (var s in Steps(Obj(o)["effects"])) yield return s;
                if (step.TryGetValue("options", out object opts)) foreach (var s in Steps(opts)) yield return s;
                if (step.TryGetValue("victoryEffects", out object vic)) foreach (var s in Steps(vic)) yield return s;
            }
        }

        private static IReadOnlyDictionary<string, object> Choice(Dictionary<string, object> evt, int option) => Obj(List(evt["choices"])[option - 1]);

        // ---------- TEST-A: 이벤트 8종 데이터 ----------

        [Test]
        public void TestA_EventDef8_IdsFloorsWeights_MatchApprovedTable_AndSchemaCanon()
        {
            var events = Raw(RunEventsFile)[EvtT];
            CollectionAssert.AreEqual(EventOrder, events.Select(r => (string)r["id"]).ToArray(), "부록 §7 순서");
            CollectionAssert.AreEquivalent(EventOrder, RunEventDataSchema.OfficialEventIds.ToArray());
            var expected = new Dictionary<string, (string name, string kind, int[] floors, int weight)>
            {
                ["EVT_DEVIL_PACT"] = ("악마 계약", "Standard", new[] { 1, 2, 3, 4, 5 }, 14),
                ["EVT_BLOOD_ALTAR"] = ("피의 제단", "BloodAltar", new[] { 1, 2, 3, 4, 5 }, 14),
                ["EVT_CURSED_CHEST"] = ("저주 상자", "Standard", new[] { 1, 2, 3, 4, 5 }, 14),
                ["EVT_SOUL_PRISON"] = ("영혼 감옥", "SpecialCombat", new[] { 1, 2, 3, 4, 5 }, 14),
                ["EVT_WANDER_MERCHANT"] = ("방랑 상인", "Standard", new[] { 1, 4, 5 }, 22),
                ["EVT_FORGOTTEN_SHRINE"] = ("잊힌 제단", "Standard", new[] { 1, 2 }, 22),
                ["EVT_DARK_WAGER"] = ("어둠의 내기", "Standard", new[] { 2, 3, 5 }, 22),
                ["EVT_GRAVE_WHISPER"] = ("묘지의 속삭임", "Standard", new[] { 3, 4 }, 22),
            };
            foreach (var r in events)
            {
                string id = (string)r["id"];
                var e = expected[id];
                Assert.AreEqual(e.name, r["displayName"], id);
                Assert.AreEqual(e.kind, r["kind"], id);
                CollectionAssert.AreEqual(e.floors, List(r["eligibleFloors"]).Select(Int).ToArray(), id);
                Assert.AreEqual(e.weight, Int(r["weight"]), id);
                CollectionAssert.AreEqual(e.floors, RunEventDataSchema.OfficialEligibleFloors(id).ToArray(), id);
                Assert.AreEqual(e.weight, RunEventDataSchema.OfficialWeight(id), id);
                Assert.IsTrue(RunEventDataSchema.JsonEquals(r["choices"], Json.Parse(RunEventDataSchema.OfficialChoicesJson(id))), id + " choices 정본");
                Assert.AreEqual(3, List(r["choices"]).Count, id);
                var leave = Choice(r, 3);
                Assert.AreEqual(0, List(leave["conditions"]).Count + List(leave["costs"]).Count + List(leave["effects"]).Count, id + " ③ 떠나기");
            }
            for (int f = 1; f <= 5; f++)
            {
                var onFloor = events.Where(r => List(r["eligibleFloors"]).Select(Int).Contains(f)).ToList();
                Assert.AreEqual(6, onFloor.Count, $"{f}층 후보 6종");
                Assert.AreEqual(100, onFloor.Sum(r => Int(r["weight"])), $"{f}층 원시 가중치 합 100");
            }
            Assert.IsFalse(events.Any(r => ((string)r["id"]).Contains("SANCTUARY")), "융합 성소 제외 (U12-17)");
        }

        [Test]
        public void TestA_ChoiceContracts_CostsConditionsOrderBranchesAndRefs()
        {
            var ev = Raw(RunEventsFile)[EvtT].ToDictionary(r => (string)r["id"]);
            // 피의 제단 ① 비용 8 (현재 HP 직접 차감) = option1HpCost 8, 노드 버프 풀
            var altar = ev["EVT_BLOOD_ALTAR"];
            Assert.AreEqual(8, Int(altar["option1HpCost"]));
            Assert.AreEqual("POOL.NODE_BUFF", altar["nodeBuffPoolId"]);
            var altarCost = Obj(List(Choice(altar, 1)["costs"])[0]);
            Assert.AreEqual(("CurrentHpLoss", 8), ((string)altarCost["op"], Int(altarCost["value"])));
            Assert.AreEqual("RemoveRunCard", Obj(List(Choice(altar, 2)["costs"])[0])["op"]);
            // 영혼 감옥: 같은 층 일반 3번 편성 ENC.F{floor}.N3 (조건과 특수 전투 둘 다)
            var soul = ev["EVT_SOUL_PRISON"];
            var soulSteps = Steps(Choice(soul, 1)["conditions"]).Concat(Steps(Choice(soul, 1)["effects"])).ToList();
            Assert.AreEqual(2, soulSteps.Count(s => s.TryGetValue("encounterId", out object e) && (string)e == "ENC.F{floor}.N3"));
            // 분기 확률 합 100, 순서 (악마 ② 저주 → 유물, 상자 ① 유물 → 저주 40%, 속삭임 ① 저주 → 카드)
            foreach (var kv in ev)
                foreach (var choice in List(kv.Value["choices"]))
                    foreach (var s in Steps(Obj(choice)["effects"]).Where(s => (string)s["op"] == "Branch"))
                        Assert.AreEqual(100, List(s["outcomes"]).Sum(o => Int(Obj(o)["weight"])), kv.Key);
            CollectionAssert.AreEqual(new[] { "Branch", "GainRelic" }, List(Choice(ev["EVT_DEVIL_PACT"], 2)["effects"]).Select(s => (string)Obj(s)["op"]).ToArray());
            CollectionAssert.AreEqual(new[] { "GainRelic", "Branch" }, List(Choice(ev["EVT_CURSED_CHEST"], 1)["effects"]).Select(s => (string)Obj(s)["op"]).ToArray());
            CollectionAssert.AreEqual(new[] { "AddCurse", "ClassCardChoice" }, List(Choice(ev["EVT_GRAVE_WHISPER"], 1)["effects"]).Select(s => (string)Obj(s)["op"]).ToArray());
            // 참조: 저주 4종(CUR_002~005), 풀 2종, 카드 후보는 클래스 풀(TOP 풀 직접 참조 없음)
            var all = ev.Values.SelectMany(r => List(r["choices"]).SelectMany(c => Steps(Obj(c)["conditions"]).Concat(Steps(Obj(c)["costs"])).Concat(Steps(Obj(c)["effects"])))).ToList();
            CollectionAssert.AreEquivalent(new[] { "CUR_002", "CUR_003", "CUR_004", "CUR_005" },
                all.Where(s => s.ContainsKey("cardId")).Select(s => (string)s["cardId"]).Distinct().ToArray());
            CollectionAssert.AreEquivalent(new[] { "POOL.RELIC.NORMAL", "POOL.NODE_BUFF" },
                all.Where(s => s.ContainsKey("poolId")).Select(s => (string)s["poolId"]).Distinct().ToArray());
            Assert.IsFalse(all.Any(s => s.Values.OfType<string>().Any(v => v.StartsWith("POOL.TOP", StringComparison.Ordinal) || v.StartsWith("EFF.EVT", StringComparison.Ordinal))));
        }

        // ---------- TEST-B: 칸 템플릿 45칸 ----------

        [Test]
        public void TestB_MapSlotTemplate45_NinePerFloor_11RestOrEvent_34Fixed_NoFloorOneShop()
        {
            var slots = Raw(RunEventsFile)[SlotT];
            Assert.AreEqual(45, slots.Count);
            CollectionAssert.AreEqual(RunEventDataSchema.OfficialSlotIds().ToArray(), slots.Select(r => (string)r["id"]).ToArray());
            for (int f = 1; f <= 5; f++)
                Assert.AreEqual(9, slots.Count(r => Int(r["floor"]) == f), f + "층 9칸");
            var random = slots.Where(r => (string)r["kind"] == "RestOrEvent").Select(r => (string)r["id"]).ToArray();
            CollectionAssert.AreEquivalent(new[]
            {
                "NODE.F1.P3", "NODE.F1.P4", "NODE.F1.P6", "NODE.F2.P3", "NODE.F2.P4", "NODE.F3.P3", "NODE.F3.P4",
                "NODE.F4.P3", "NODE.F4.P4", "NODE.F5.P3", "NODE.F5.P4",
            }, random);
            Assert.AreEqual(34, slots.Count - random.Length);
            Assert.AreEqual("RestOrEvent", Row(slots, "NODE.F1.P6")["kind"], "1층 상점 없음");
            for (int f = 2; f <= 5; f++) Assert.AreEqual("Shop", Row(slots, $"NODE.F{f}.P6")["kind"]);
            foreach (var r in slots)
            {
                int f = Int(r["floor"]), p = Int(r["position"]);
                Assert.AreEqual($"NODE.F{f}.P{p}", r["id"]);
                Assert.AreEqual($"{f}층 {p}번 칸 템플릿", r["displayName"]);
                Assert.AreEqual(RunEventDataSchema.OfficialSlotKind(f, p), r["kind"]);
                Assert.AreEqual(RunEventDataSchema.OfficialSlotEncounter(f, p), r.TryGetValue("encounterId", out object enc) ? enc : null, (string)r["id"]);
            }
        }

        // ---------- TEST-C·G: 참조와 staging 수량 ----------

        [Test]
        public void TestC_G_StagingAlone49Pending_Full17Files16Tables644Rows998Resolved()
        {
            var alone = Staging(Doc(RunEventsFile, Raw(RunEventsFile)));
            Assert.IsTrue(alone.IsValid, Dump(alone.Errors));
            Assert.AreEqual(0, alone.ResolvedInternalReferenceCount);
            Assert.AreEqual(49, alone.PendingExternalReferences.Count, "칸 encounterId 25 + 영혼 감옥 N3 2×5 + 풀 9 + 저주 5");
            Assert.AreEqual(35, alone.PendingExternalReferences.Count(p => p.ExpectedKind == StaticContentKind.Encounter));
            Assert.AreEqual(9, alone.PendingExternalReferences.Count(p => p.ExpectedKind == StaticContentKind.Pool));
            Assert.AreEqual(5, alone.PendingExternalReferences.Count(p => p.ExpectedKind == StaticContentKind.Card));
            var slotEnc = alone.PendingExternalReferences.Where(p => p.SourceTable == SlotT).Select(p => p.TargetId).ToList();
            Assert.AreEqual(25, slotEnc.Count);
            Assert.AreEqual(25, slotEnc.Distinct().Count(), "공식 EncounterDef 25종 전부 한 번씩");
            CollectionAssert.AreEquivalent(Enumerable.Range(1, 5).Select(f => $"ENC.F{f}.N3").ToArray(),
                alone.PendingExternalReferences.Where(p => p.SourceId == "EVT_SOUL_PRISON" && p.Field.Contains("encounterId") && p.Field.StartsWith("choices[0].conditions", StringComparison.Ordinal))
                    .Select(p => p.TargetId).ToArray(), "영혼 감옥 N3 재사용 5건");

            string[] files = Directory.GetFiles(StagingDir(), "*.xlsx").OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Assert.AreEqual(17, files.Length, "17개 staging 파일 (IMP-043B: run-events.xlsx 추가)");
            var docs = files.Select(p => Doc(Path.GetFileName(p), Raw(Path.GetFileName(p)))).ToArray();
            var full = Staging(docs);
            Assert.IsTrue(full.IsValid, Dump(full.Errors));
            Assert.AreEqual(664, docs.Sum(d => d.Tables.Values.Sum(r => r.Count)), "591 + 53 + 함정 카드·효과 20");
            Assert.AreEqual(16, docs.SelectMany(d => d.Tables.Keys).Distinct().Count(), "16개 논리 테이블");
            var counts = docs.SelectMany(d => d.Tables).GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value.Count));
            var expectedCounts = new Dictionary<string, int>
            {
                ["CardDef"] = 192, ["AllyMonsterDef"] = 100, ["EnemyDef"] = 25, ["EncounterDef"] = 25, ["BossPatternDef"] = 5, ["EffectDef"] = 205,
                ["PoolDef"] = 16, ["ClassDef"] = 4, ["StatusDef"] = 8, ["RelicDef"] = 12, ["EvolutionPathDef"] = 8, ["FusionRecipeDef"] = 7,
                ["FloorEffectDef"] = 1, ["NodeBuffDef"] = 3, ["EventDef"] = 8, ["MapSlotTemplate"] = 45,
            };
            CollectionAssert.AreEquivalent(expectedCounts, counts);
            var runEventsDoc = docs.Single(d => d.DomainFileName == RunEventsFile);
            CollectionAssert.AreEquivalent(new[] { EvtT, SlotT }, runEventsDoc.Tables.Keys.ToArray(), "신규 EffectDef·PoolDef 0행 (D-05)");
            Assert.AreEqual(0, full.PendingExternalReferences.Count);
            Assert.AreEqual(949 + 49 + 6 + 30, full.ResolvedInternalReferenceCount, "949 + run-events 참조 49 = 998, FIX-QA-05 (#379): + NodeBuff poolId 3·effectId 3 = 1004, IMP-093: + 함정 30 = 1034");
        }

        [Test]
        public void TestC_OwnershipAndUnregisteredIds_AreRejectedInStaging()
        {
            // EventDef·MapSlotTemplate는 run-events.xlsx 소유다 (RD-18 §16.1).
            var wb = Raw(RunEventsFile);
            var foreign = Staging(Doc("encounters.xlsx", new Dictionary<string, List<Dictionary<string, object>>> { [EvtT] = CloneRows(wb[EvtT]) }));
            Assert.IsFalse(foreign.IsValid);
            // 미등록 EVT_·NODE. ID 거부
            var events = CloneRows(wb[EvtT]);
            var bogus = (Dictionary<string, object>)DeepClone(Row(events, "EVT_DEVIL_PACT"));
            bogus["id"] = "EVT_SANCTUARY";
            events.Add(bogus);
            var res = Staging(Doc(RunEventsFile, new Dictionary<string, List<Dictionary<string, object>>> { [EvtT] = events, [SlotT] = CloneRows(wb[SlotT]) }));
            Assert.IsTrue(Has(res.Errors, EvtT, "EVT_SANCTUARY", "id"), Dump(res.Errors));
        }

        // ---------- 거부 사례 (3경로 같은 판정, Python CASES와 같은 표) ----------

        private delegate void Mutate(List<Dictionary<string, object>> events, List<Dictionary<string, object>> slots);

        private static object J(string singleQuoted) => Json.Parse(singleQuoted.Replace('\'', '"'));

        private static readonly (string name, Mutate mutate, (string id, string field)[] expected)[] Cases =
        {
            ("E1 weight changed", (e, s) => Row(e, "EVT_DEVIL_PACT")["weight"] = 15.0,
                new[] { ("EVT_DEVIL_PACT", "weight"), ("F1", "weight"), ("F2", "weight"), ("F3", "weight"), ("F4", "weight"), ("F5", "weight") }),
            ("E2 altar cost 9", (e, s) =>
                {
                    var c = (List<object>)Row(e, "EVT_BLOOD_ALTAR")["choices"];
                    ((Dictionary<string, object>)((List<object>)((Dictionary<string, object>)c[0])["costs"])[0])["value"] = 9.0;
                },
                new[] { ("EVT_BLOOD_ALTAR", "choices"), ("EVT_BLOOD_ALTAR", "option1HpCost") }),
            ("E3 branch sum 110", (e, s) =>
                {
                    var c = (List<object>)Row(e, "EVT_SOUL_PRISON")["choices"];
                    var branch = (Dictionary<string, object>)((List<object>)((Dictionary<string, object>)c[0])["effects"])[0];
                    ((Dictionary<string, object>)((List<object>)branch["outcomes"])[0])["weight"] = 60.0;
                },
                new[] { ("EVT_SOUL_PRISON", "choices"), ("EVT_SOUL_PRISON", "choices[0].effects[0].outcomes") }),
            ("E4 unknown op", (e, s) => ((Dictionary<string, object>)((List<object>)Row(e, "EVT_GRAVE_WHISPER")["choices"])[1])["effects"] = J("[{'op':'UpgradeCard'}]"),
                new[] { ("EVT_GRAVE_WHISPER", "choices"), ("EVT_GRAVE_WHISPER", "choices[1].effects[0].op") }),
            ("E5 shrine floor 3", (e, s) => Row(e, "EVT_FORGOTTEN_SHRINE")["eligibleFloors"] = new List<object> { 1.0, 2.0, 3.0 },
                new[] { ("EVT_FORGOTTEN_SHRINE", "eligibleFloors"), ("F3", "weight") }),
            ("E6 sanctuary", (e, s) =>
                {
                    var r = (Dictionary<string, object>)DeepClone(Row(e, "EVT_CURSED_CHEST"));
                    r["id"] = "EVT_SANCTUARY";
                    e.Add(r);
                },
                new[] { ("EVT_SANCTUARY", "id") }),
            ("E12 non-EVT extra row", (e, s) => e.Add(new Dictionary<string, object> { ["id"] = "LEGACY_FOUNTAIN", ["displayName"] = "x", ["kind"] = "Standard" }),
                new[] { ("LEGACY_FOUNTAIN", "id") }),
            ("E7 missing event", (e, s) => e.Remove(Row(e, "EVT_GRAVE_WHISPER")), new[] { ("EVT_GRAVE_WHISPER", "id") }),
            ("E8 leave has effect", (e, s) => ((Dictionary<string, object>)((List<object>)Row(e, "EVT_DEVIL_PACT")["choices"])[2])["effects"] = J("[{'op':'GainGold','value':5}]"),
                new[] { ("EVT_DEVIL_PACT", "choices"), ("EVT_DEVIL_PACT", "choices[2]") }),
            ("E9 extra column", (e, s) => Row(e, "EVT_CURSED_CHEST")["poolId"] = "POOL.RELIC.NORMAL", new[] { ("EVT_CURSED_CHEST", "poolId") }),
            ("E10 weight string", (e, s) => Row(e, "EVT_DARK_WAGER")["weight"] = "22", new[] { ("EVT_DARK_WAGER", "weight") }),
            ("E11 skippable string", (e, s) =>
                {
                    var c = (List<object>)Row(e, "EVT_WANDER_MERCHANT")["choices"];
                    ((Dictionary<string, object>)((List<object>)((Dictionary<string, object>)c[0])["effects"])[0])["skippable"] = "true";
                },
                new[] { ("EVT_WANDER_MERCHANT", "choices"), ("EVT_WANDER_MERCHANT", "choices[0].effects[0].skippable") }),
            ("M1 floor one shop", (e, s) => Row(s, "NODE.F1.P6")["kind"] = "Shop", new[] { ("NODE.F1.P6", "kind") }),
            ("M2 RestOrEvent at elite", (e, s) => Row(s, "NODE.F2.P5")["kind"] = "RestOrEvent", new[] { ("NODE.F2.P5", "kind") }),
            ("M3 duplicate slot", (e, s) => s.Add((Dictionary<string, object>)DeepClone(Row(s, "NODE.F1.P1"))), new[] { ("NODE.F1.P1", "id") }),
            ("M4 missing slot", (e, s) => s.Remove(Row(s, "NODE.F3.P4")), new[] { ("NODE.F3.P4", "id") }),
            ("M5 encounter on rest", (e, s) => Row(s, "NODE.F1.P8")["encounterId"] = "ENC.F1.N1", new[] { ("NODE.F1.P8", "encounterId") }),
            ("M6 wrong encounter", (e, s) => Row(s, "NODE.F2.P7")["encounterId"] = "ENC.F2.N2", new[] { ("NODE.F2.P7", "encounterId") }),
            ("M7 unknown kind", (e, s) => Row(s, "NODE.F1.P3")["kind"] = "Treasure", new[] { ("NODE.F1.P3", "kind") }),
            ("M8 unregistered slot", (e, s) =>
                {
                    var r = (Dictionary<string, object>)DeepClone(Row(s, "NODE.F5.P8"));
                    r["id"] = "NODE.F6.P1";
                    s.Add(r);
                },
                new[] { ("NODE.F6.P1", "id") }),
        };

        [Test]
        public void RejectionCases_SameVerdict_CSharpStaging_And_FullOfficialCatalog()
        {
            var wb = Raw(RunEventsFile);
            var baseline = Staging(Doc(RunEventsFile, wb));
            Assert.IsTrue(baseline.IsValid, Dump(baseline.Errors));
            var fullOk = ValidateFull(OfficialFull());
            Assert.IsTrue(fullOk.IsValid, Dump(fullOk.Errors));

            foreach (var (name, mutate, expected) in Cases)
            {
                var events = CloneRows(wb[EvtT]);
                var slots = CloneRows(wb[SlotT]);
                mutate(events, slots);

                var staging = Staging(Doc(RunEventsFile, new Dictionary<string, List<Dictionary<string, object>>> { [EvtT] = events, [SlotT] = slots }));
                Assert.IsFalse(staging.IsValid, name + " (staging)");
                foreach (var (id, field) in expected)
                    Assert.IsTrue(staging.Errors.Any(x => (x.Table == EvtT || x.Table == SlotT) && x.RecordId == id && x.Field == field),
                        $"{name} staging {id}.{field}\n{Dump(staging.Errors)}");

                var tables = OfficialFull();
                ReplaceRunEventTables(tables, events, slots);
                var full = ValidateFull(tables);
                Assert.IsFalse(full.IsValid, name + " (full)");
                foreach (var (id, field) in expected)
                    Assert.IsTrue(full.Errors.Any(x => (x.Table == EvtT || x.Table == SlotT) && x.RecordId == id && x.Field == field),
                        $"{name} full {id}.{field}\n{Dump(full.Errors)}");
            }
        }

        [Test]
        public void LegacyContext_KeepsStructuralRules_ButSkipsExactValues()
        {
            // 레거시 fixture(1층 P6 Shop, P3/P4 Event, 피의 제단 1행)는 Legacy 문맥에서 그대로 유효하다.
            var legacy = ValidateFull(DataSchemaValidationTests.BuildValidFullCatalogRows(), SchemaValidationOptions.LegacyFullCatalog);
            Assert.IsTrue(legacy.IsValid, Dump(legacy.Errors));
            // 구조 규칙(RestOrEvent 위치)은 Legacy에서도 켜진다.
            var t = DataSchemaValidationTests.BuildValidFullCatalogRows();
            int idx = t[SlotT].FindIndex(r => r.Str("id") == "NODE.F2.P6");
            var d = t[SlotT][idx].Columns.ToDictionary(c => c, c => t[SlotT][idx].TryGetRaw(c, out object v) ? v : null, StringComparer.Ordinal);
            d["kind"] = "RestOrEvent";
            t[SlotT][idx] = new DataRow(d);
            var bad = ValidateFull(t, SchemaValidationOptions.LegacyFullCatalog);
            Assert.IsTrue(Has(bad.Errors, SlotT, "NODE.F2.P6", "kind"), Dump(bad.Errors));
            // 공식 전체 카탈로그(Official)에 합성 레거시 칸·이벤트를 넣으면 거부한다 (자동 강등 없음).
            var official = OfficialFull();
            var legacyRows = DataSchemaValidationTests.BuildValidFullCatalogRows();
            official[SlotT] = legacyRows[SlotT];
            official[EvtT] = legacyRows[EvtT];
            var rejected = ValidateFull(official);
            Assert.IsTrue(Has(rejected.Errors, SlotT, "NODE.F1.P6", "kind"), Dump(rejected.Errors));
            Assert.IsTrue(Has(rejected.Errors, EvtT, "EVT_DEVIL_PACT", "id"), Dump(rejected.Errors));
        }

        // ---------- TEST-D: 기존 실행기(OfficialEventFlow)와 선언 계약 일치 ----------

        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp() => _data = GameDataLoader.Load(StageOneBattleSim.Data());

        private RunState Open(string eventId, string runId, long seed, int floor)
        {
            var meta = MetaSaveDTO.New();
            var start = ClassSelectionFlow.TryStartNewRun(runId, seed, "NEC", RunStartProfile.FromMeta(meta));
            Assert.IsTrue(start.Started);
            var run = start.Run;
            run.Floor = floor;
            bool found = false;
            for (int i = 0; i < 9 && !found; i++)
            {
                run.StageIndex = i;
                found = run.Map != null && run.Map.KindAt(run.Floor, run.Node) == NodeKind.Event;
            }
            Assert.IsTrue(found, "이벤트 노드");
            run.NodeEventIds[run.CurrentNodeId] = eventId;
            var entered = OfficialEventFlow.Enter(run, _data, run.RunId, run.CurrentNodeId);
            Assert.IsTrue(entered.Ok, entered.Reason);
            return run;
        }

        private OfficialEventResult Select(RunState run, int option, bool skip = false, int? remove = null) =>
            OfficialEventFlow.Select(run, _data, new OfficialEventRequest
            {
                RunId = run.RunId, NodeId = run.CurrentNodeId, Option = option, SkipCard = skip, RemoveInstanceId = remove,
            });

        [Test]
        public void TestD_EventIdsFloorsAndWeights_MatchExecutorAndLegacyComparisonPool()
        {
            var ev = Raw(RunEventsFile)[EvtT];
            CollectionAssert.AreEqual(OfficialEventFlow.OfficialIds, ev.Select(r => (string)r["id"]).ToArray());
            // 실행기는 아직 레거시 Event_FloorPool(0.14·0.22)로 층 적격·가중치를 읽는다 (IMP-044 인계). 승인값 14·22는 그 비교값을 그대로 채택했다 (D-03).
            for (int f = 1; f <= 5; f++)
            {
                var legacy = _data.Events.Floor(f).Where(e => OfficialEventFlow.OfficialIds.Contains(e.id)).ToDictionary(e => e.id, e => (int)Math.Round(e.weight * 100));
                var official = ev.Where(r => List(r["eligibleFloors"]).Select(Int).Contains(f)).ToDictionary(r => (string)r["id"], r => Int(r["weight"]));
                CollectionAssert.AreEquivalent(official, legacy, $"{f}층 적격·가중치");
            }
        }

        [Test]
        public void TestD_ThresholdConditions_MatchExecutorEnableBoundaries()
        {
            var ev = Raw(RunEventsFile)[EvtT];
            int checkedCount = 0;
            foreach (var r in ev)
            {
                string id = (string)r["id"];
                int floor = Int(List(r["eligibleFloors"])[0]);
                for (int option = 1; option <= 2; option++)
                    foreach (var cond in List(Choice(r, option)["conditions"]).Select(Obj))
                    {
                        string op = (string)cond["op"];
                        if (op != "MaxHpAtLeast" && op != "CurrentHpAtLeast" && op != "GoldAtLeast") continue;
                        int v = Int(cond["value"]);
                        foreach (var (stat, enabled) in new[] { (v - 1, false), (v, true) })
                        {
                            var run = Open(id, $"RUN-043B-{id}-{option}-{stat}", 4300 + stat, floor);
                            run.MaxHp = 60; run.CurrentHp = 40; run.Gold = 100;
                            if (op == "MaxHpAtLeast") { run.MaxHp = stat; run.CurrentHp = Math.Min(run.CurrentHp, stat); }
                            if (op == "CurrentHpAtLeast") run.CurrentHp = stat;
                            if (op == "GoldAtLeast") run.Gold = stat;
                            var opt = OfficialEventFlow.Options(run, _data, run.RunId, run.CurrentNodeId)[option - 1];
                            Assert.AreEqual(enabled, opt.Enabled, $"{id} ②{option} {op} {stat} ({opt.Reason})");
                        }
                        checkedCount++;
                    }
                foreach (int option in new[] { 1, 2 })
                    if (List(Choice(r, option)["conditions"]).Select(Obj).Any(c => (string)c["op"] == "RunDeckAtLeast"))
                    {
                        var empty = Open(id, $"RUN-043B-{id}-{option}-DECK0", 4399, floor);
                        while (empty.Deck.Count > 0) empty.RemoveCard(empty.Deck[0]);
                        Assert.IsFalse(OfficialEventFlow.Options(empty, _data, empty.RunId, empty.CurrentNodeId)[option - 1].Enabled, id + " 런 덱 0장");
                        checkedCount++;
                    }
            }
            Assert.AreEqual(4 + 2, checkedCount, "임계 조건 4 (악마 ① 최대 HP·제단 ① HP·상인 ① 골드·상인 ② HP) + 런 덱 조건 2 (제단 ②·잊힌 제단 ②)");
        }

        [Test]
        public void TestD_DeterministicChoices_CostAndEffectAmounts_MatchExecutor()
        {
            var ev = Raw(RunEventsFile)[EvtT];
            int executed = 0;
            foreach (var r in ev)
            {
                string id = (string)r["id"];
                int floor = Int(List(r["eligibleFloors"])[0]);
                for (int option = 1; option <= 2; option++)
                {
                    var choice = Choice(r, option);
                    var costs = List(choice["costs"]).Select(Obj).ToList();
                    var effects = List(choice["effects"]).Select(Obj).ToList();
                    if (effects.Any(s => (string)s["op"] == "Branch" || (string)s["op"] == "SpecialBattle")) continue;
                    var run = Open(id, $"RUN-043B-AMT-{id}-{option}", 4310 + option, floor);
                    run.MaxHp = 60; run.CurrentHp = 40; run.Gold = 50;
                    int maxHp = 60 + costs.Where(s => (string)s["op"] == "MaxHpDelta").Sum(s => Int(s["value"]));
                    int hp = Math.Min(40, maxHp) - costs.Concat(effects).Where(s => (string)s["op"] == "CurrentHpLoss").Sum(s => Int(s["value"]));
                    hp = Math.Min(maxHp, hp + effects.Where(s => (string)s["op"] == "HealRequest").Sum(s => Int(s["value"])));
                    int gold = 50 - costs.Where(s => (string)s["op"] == "GoldPay").Sum(s => Int(s["value"]))
                        + effects.Where(s => (string)s["op"] == "GainGold").Sum(s => Int(s["value"]));
                    int removes = costs.Where(s => (string)s["op"] == "RemoveRunCard").Sum(s => Int(s["count"]));
                    int deck = run.Deck.Count - removes
                        + effects.Where(s => (string)s["op"] == "RandomClassCard").Sum(s => Int(s["count"]))
                        + effects.Count(s => (string)s["op"] == "AddCurse");
                    int relics = run.Relics.Count + effects.Count(s => (string)s["op"] == "GainRelic");
                    int buffs = run.NodeBuffs.Count + effects.Count(s => (string)s["op"] == "GainNodeBuff");
                    bool skip = effects.Any(s => (string)s["op"] == "ClassCardChoice");
                    var result = Select(run, option, skip: skip, remove: removes > 0 ? run.Deck[0].InstanceId : (int?)null);
                    Assert.IsTrue(result.Ok, $"{id} {option}: {result.Reason}");
                    Assert.AreEqual((maxHp, hp, gold, deck, relics, buffs), (run.MaxHp, run.CurrentHp, run.Gold, run.Deck.Count, run.Relics.Count, run.NodeBuffs.Count), $"{id} {option}");
                    executed++;
                }
            }
            Assert.AreEqual(11, executed, "분기·특수 전투 없는 선택지 11개 (악마 ①·제단 ①②·상자 ②·감옥 ②·상인 ①②·잊힌 제단 ①②·속삭임 ①②)");
        }

        [Test]
        public void TestD_BranchOutcomeSets_MatchExecutor_AndSpecialBattleVictoryEffectsMatchRewardEconomy()
        {
            var ev = Raw(RunEventsFile)[EvtT].ToDictionary(r => (string)r["id"]);
            // 악마 ② 저주 분기: 데이터 {CUR_002, CUR_004} = 실행기 관측 집합
            var devilCurses = new HashSet<string>();
            var chestCurse = new HashSet<bool>();
            for (int seed = 1; seed <= 60; seed++)
            {
                var devil = Open("EVT_DEVIL_PACT", "RUN-043B-DV-" + seed, seed, 1);
                var before = new HashSet<int>(devil.Deck.Select(c => c.InstanceId));
                Assert.IsTrue(Select(devil, 2).Ok);
                devilCurses.UnionWith(devil.Deck.Where(c => !before.Contains(c.InstanceId)).Select(c => c.CardId));
                var chest = Open("EVT_CURSED_CHEST", "RUN-043B-CH-" + seed, seed, 1);
                var chestBefore = new HashSet<int>(chest.Deck.Select(c => c.InstanceId));
                Assert.IsTrue(Select(chest, 1).Ok);
                var added = chest.Deck.Where(c => !chestBefore.Contains(c.InstanceId)).Select(c => c.CardId).ToList();
                chestCurse.Add(added.Count > 0);
                CollectionAssert.IsSubsetOf(added, new[] { "CUR_003" });
            }
            var devilBranch = Obj(List(Choice(ev["EVT_DEVIL_PACT"], 2)["effects"])[0]);
            CollectionAssert.AreEquivalent(List(devilBranch["outcomes"]).Select(o => (string)Obj(List(Obj(o)["effects"])[0])["cardId"]).ToArray(), devilCurses.ToArray());
            CollectionAssert.AreEquivalent(new[] { true, false }, chestCurse.ToArray(), "상자 ① 저주 40% / 없음 60% 두 분기");

            // 영혼 감옥 ① 특수 전투: ENC.F{floor}.N3 = SpecialEventBattle.EncounterIdFor, 승리 효과 = 동층 일반 골드·회복 3·클래스 카드 3택1
            var battle = Obj(List(Obj(List(Obj(List(Choice(ev["EVT_SOUL_PRISON"], 1)["effects"])[0])["outcomes"])[1])["effects"])[0]);
            Assert.AreEqual("SpecialBattle", battle["op"]);
            for (int f = 1; f <= 5; f++)
            {
                Assert.AreEqual(SpecialEventBattle.EncounterIdFor(f), ((string)battle["encounterId"]).Replace("{floor}", f.ToString()));
                Assert.AreEqual($"ENC.F{f}.N3", RunEventDataSchema.OfficialSlotEncounter(f, 7), "영혼 감옥은 같은 층 일반 3번(P7) 편성을 재사용");
            }
            var victory = List(battle["victoryEffects"]).Select(Obj).ToList();
            CollectionAssert.AreEqual(new[] { "ClassCardChoice", "GainGold", "HealRequest" }, victory.Select(s => (string)s["op"]).ToArray());
            CollectionAssert.AreEqual(Enumerable.Range(1, 5).Select(f => BattleRewardEconomy.GoldFor(BattleRewardKind.SpecialEventBattle, f)).ToArray(),
                List(victory[1]["valueByFloor"]).Select(Int).ToArray());
            Assert.AreEqual(BattleRewardEconomy.VictoryHealRequestFor(BattleRewardKind.SpecialEventBattle, 1), Int(victory[2]["value"]));
            bool sawBattle = false, sawCards = false;
            for (int seed = 1; seed <= 80 && !(sawBattle && sawCards); seed++)
            {
                var run = Open("EVT_SOUL_PRISON", "RUN-043B-SP-" + seed, seed, 1);
                var result = Select(run, 1);
                if (result.NeedsSpecialBattle)
                {
                    sawBattle = true;
                    Assert.AreEqual("ENC.F1.N3", OfficialEventFlow.Inspect(run, _data, run.RunId, run.CurrentNodeId).EncounterId);
                }
                else if (result.NeedsCardChoice) { sawCards = true; Assert.AreEqual(3, result.CardChoices.Count); }
            }
            Assert.IsTrue(sawBattle && sawCards, "영혼 감옥 ① 50/50 두 분기");
        }

        // ---------- TEST-E: 칸 템플릿 ↔ RunMapLayout 48 배치 ----------

        [Test]
        public void TestE_TemplateMatchesRunMapLayout_48Layouts_CountsAndDeterminism()
        {
            var slots = Raw(RunEventsFile)[SlotT];
            for (int f = 1; f <= 5; f++)
            {
                var random = slots.Where(r => Int(r["floor"]) == f && (string)r["kind"] == "RestOrEvent").Select(r => Int(r["position"])).OrderBy(p => p).ToArray();
                CollectionAssert.AreEqual(RunMapLayout.MidRestCandidates(f).OrderBy(p => p).ToArray(), random, f + "층 중간 휴식 후보 = RestOrEvent 칸");
            }
            var layouts = RunMapLayout.EnumerateAllowed();
            Assert.AreEqual(48, layouts.Count, "3 × 2⁴");
            Assert.AreEqual(48, layouts.Select(l => string.Join(",", Enumerable.Range(1, 5).Select(l.MidRestPosition))).Distinct().Count());
            foreach (var layout in layouts)
            {
                foreach (var r in slots)
                {
                    int f = Int(r["floor"]), p = Int(r["position"]);
                    var actual = layout.KindAt(f, p);
                    string kind = (string)r["kind"];
                    if (kind == "RestOrEvent")
                        Assert.AreEqual(p == layout.MidRestPosition(f) ? NodeKind.Rest : NodeKind.Event, actual, $"F{f}.P{p}");
                    else
                        Assert.AreEqual(kind, actual.ToString(), $"F{f}.P{p}");
                }
                for (int f = 1; f <= 5; f++)
                    Assert.AreEqual(1, slots.Count(r => Int(r["floor"]) == f && (string)r["kind"] == "RestOrEvent" && Int(r["position"]) == layout.MidRestPosition(f)), "층당 중간 휴식 1칸");
                var counts = layout.Nodes.GroupBy(n => n.Kind).ToDictionary(g => g.Key, g => g.Count());
                CollectionAssert.AreEquivalent(new Dictionary<NodeKind, int>
                {
                    [NodeKind.Battle] = 15, [NodeKind.Elite] = 5, [NodeKind.Boss] = 5, [NodeKind.Shop] = 4, [NodeKind.Rest] = 10, [NodeKind.Event] = 6,
                }, counts);
            }
            Assert.AreEqual(1, RunMapLayout.RuleVersion, "맵 규칙 버전 불변");
        }

        // ---------- TEST-F: 보상·상점 기존 계약과 공식 풀 ----------

        [Test]
        public void TestF_RewardShopConstants_AndOfficialPools_A08ExceptionAndTopExclusion()
        {
            CollectionAssert.AreEqual(new[] { 8, 12, 16, 20, 24 }, Enumerable.Range(1, 5).Select(f => BattleRewardEconomy.GoldFor(BattleRewardKind.Normal, f)).ToArray());
            CollectionAssert.AreEqual(new[] { 16, 24, 32, 40, 48 }, Enumerable.Range(1, 5).Select(f => BattleRewardEconomy.GoldFor(BattleRewardKind.Elite, f)).ToArray());
            CollectionAssert.AreEqual(new[] { 40, 60, 80, 100, 120 }, Enumerable.Range(1, 5).Select(BattleRewardEconomy.FloorBaselineSupply).ToArray());
            Assert.AreEqual(400, Enumerable.Range(1, 5).Sum(BattleRewardEconomy.FloorBaselineSupply));
            Assert.AreEqual(0, BattleRewardEconomy.GoldFor(BattleRewardKind.Boss, 3));
            Assert.AreEqual(3, BattleRewardEconomy.VictoryHealRequestAmount);
            Assert.AreEqual((35, 60, 25, 30, 3), (OfficialShopPrices.Card, OfficialShopPrices.Relic, OfficialShopPrices.NodeBuff, OfficialShopPrices.CardRemoval, OfficialShopPrices.CardSlotCount));
            Assert.AreEqual(0, OfficialShopPrices.ShopSealRefresh, "RD17-N08 무료 갱신만 (기본 갱신 없음)");

            var pools = new Dictionary<string, IReadOnlyList<object>>(StringComparer.Ordinal);
            foreach (string file in new[] { "cards-nec.xlsx", "cards-ele.xlsx", "cards-bea.xlsx", "cards-hol.xlsx", "cards-common.xlsx", "classes.xlsx", "relics.xlsx", "statuses-buffs.xlsx" })
                if (Raw(file).TryGetValue(SchemaTableNames.PoolDef, out var rows))
                    foreach (var r in rows) pools[(string)r["id"]] = List(r["entries"]);
            foreach (string cls in new[] { "NEC", "ELE", "BEA", "HOL" })
            {
                var classPool = new HashSet<string>(pools["POOL.CLASS." + cls].Cast<string>());
                Assert.AreEqual(cls == "BEA" ? 38 : 32, classPool.Count, cls); // IMP-093: BEA 함정 6
                Assert.IsTrue(classPool.Contains($"RD15_C_{cls}_SS01"), cls + " A-08: 클래스 전용 시작 스킬은 보상 후보");
                Assert.IsFalse(classPool.Contains($"RD15_C_{cls}_SM01"), cls + " A-08: 시작 몬스터는 보상 후보 아님");
                Assert.IsFalse(classPool.Any(id => id.StartsWith("RD15_C_COM_SS", StringComparison.Ordinal)), cls + " 공통 시작 카드 제외");
                Assert.IsFalse(classPool.Any(OfficialTopCardIds.IsAnyOfficialTop), cls + " TOP 제외 (R03)");
                CollectionAssert.AreEquivalent(Enumerable.Range(1, 3).Select(i => $"RD15_C_{cls}_TP{i:D2}").ToArray(), pools["POOL.TOP." + cls].Cast<string>().ToArray());
            }
            Assert.IsFalse(pools["POOL.COMMON"].Cast<string>().Any(id => id.StartsWith("RD15_C_COM_SS", StringComparison.Ordinal) || OfficialTopCardIds.IsAnyOfficialTop(id)));
            Assert.AreEqual((8, 4, 3), (pools["POOL.RELIC.NORMAL"].Count, pools["POOL.RELIC.BOSS"].Count, pools["POOL.NODE_BUFF"].Count));
            // 1층 상점 없음, 2~5층 P6 상점 (MapSlotTemplate)
            var slots = Raw(RunEventsFile)[SlotT];
            CollectionAssert.AreEqual(new[] { 2, 3, 4, 5 }, slots.Where(r => (string)r["kind"] == "Shop").Select(r => Int(r["floor"])).ToArray());
        }
    }
}
