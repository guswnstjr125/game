using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-040A (#196) NEC 몬스터·토큰 staging 계약과 RD-18 §6.3 몬스터 특성 데이터 계약.
    /// 기대값은 RD-18 부록 §2(ID·이름·유형·HP/ATK/DEF)와 RD-15 R3-B(특성 조건·수치·한도)에서 가져온다.
    /// 거부 사례 표는 tools/test_check_catalog_staging_nec_monsters.py와 같다 (C#·Python 검증 결과 일치).
    /// 런타임 실행은 검증하지 않는다 (RD-18 §6.3 책임).
    /// </summary>
    [Category("IMP_040A")]
    public class Imp040aNecMonsterDataContractTests
    {
        private const string M = "RD15_M_NEC_";
        private const string E = "EFF.MON.NEC.";

        // RD-15 R3-B 특성 → EffectDef (RD-18 §6.3 표). 생략한 필드는 행에 없어야 한다.
        private static readonly Dictionary<string, Dictionary<string, object>> ExpectedEffects = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal)
        {
            ["NM05"] = Spec(("kind", "ApplyStatus"), ("amount", 1), ("triggerEvent", "OnSummon"), ("targetScope", "EnemyOne"), ("statusId", "STATUS_POISON")),
            ["NM06"] = PoisonAfterAttack(),
            ["NM07"] = PoisonAfterAttack(),
            ["NM08"] = Spec(("kind", "CreateToken"), ("amount", 1), ("triggerEvent", "OnDeath"), ("targetScope", "FirstEmptyAllySlot"), ("tokenId", M + "TK02")),
            ["NM09"] = Spec(("kind", "Shield"), ("amount", 2), ("triggerEvent", "AfterOtherAllyDied"), ("targetScope", "Self"), ("sourceFilter", "ShieldAbsorbAndExpire"),
                ("limitScope", "Round"), ("limitCount", 1), ("successRule", "ActualShieldGainAtLeastOne")),
            ["NM10"] = Spec(("kind", "CreateToken"), ("amount", 1), ("triggerEvent", "OnDeath"), ("targetScope", "FirstEmptyAllySlot"), ("tokenId", M + "TK01")),
            ["NM11"] = Spec(("kind", "AllyAtkAdd"), ("amount", 1), ("triggerEvent", "OtherAllyDied"), ("targetScope", "Self"),
                ("limitScope", "Round"), ("limitCount", 1), ("entityCombatLimit", 3), ("successRule", "ActualAtkGainAtLeastOne")),
            ["NM12"] = Spec(("kind", "Draw"), ("amount", 2), ("triggerEvent", "SacrificeSucceeded"), ("targetScope", "PlayerHand")),
            ["NM13"] = Spec(("kind", "Shield"), ("amount", 4), ("triggerEvent", "SacrificeSucceeded"), ("targetScope", "SummonedMonster"), ("sourceFilter", "ShieldAbsorbAndExpire")),
            ["NM14"] = Spec(("kind", "CreateToken"), ("amount", 1), ("triggerEvent", "OnSummon"), ("targetScope", "FirstEmptyAllySlot"), ("tokenId", M + "TK01")),
            ["NM15"] = Spec(("kind", "AllyAtkAdd"), ("amount", 1), ("triggerEvent", "OtherAllyDied"), ("targetScope", "Self"), ("sourceFilter", "TokenOnly"),
                ("limitScope", "Round"), ("limitCount", 1), ("entityCombatLimit", 3), ("successRule", "ActualAtkGainAtLeastOne")),
            ["TK03"] = PoisonAfterAttack(),
            ["TP01.A"] = Spec(("kind", "ApplyStatus"), ("amount", 1), ("triggerEvent", "OnSummon"), ("targetScope", "AllEnemyMonsters"), ("statusId", "STATUS_POISON")),
            ["TP01.B"] = Spec(("kind", "ApplyStatus"), ("amount", 1), ("triggerEvent", "OtherAllySacrificed"), ("targetScope", "AllEnemyMonsters"), ("statusId", "STATUS_POISON"),
                ("limitScope", "Round"), ("limitCount", 1), ("successRule", "ActualPoisonGainAtLeastOne")),
            ["TP02.A"] = Spec(("kind", "CreateToken"), ("amount", 2), ("triggerEvent", "OnSummon"), ("targetScope", "EmptyAllySlots"), ("tokenId", M + "TK01")),
            ["TP02.B"] = Spec(("kind", "CreateToken"), ("amount", 1), ("triggerEvent", "PlayerTurnStart"), ("targetScope", "FirstEmptyAllySlot"), ("tokenId", M + "TK01"),
                ("entityCombatLimit", 2), ("successRule", "TokenCreated")),
            ["TP03.A"] = Spec(("kind", "Damage"), ("amountPerSacrifice", 4), ("triggerEvent", "SacrificeSucceeded"), ("targetScope", "PreselectedEnemy"), ("sourceFilter", "FixedShieldable")),
            ["TP03.B"] = Spec(("kind", "AllyAtkAdd"), ("amount", 2), ("triggerEvent", "OtherAllySacrificed"), ("targetScope", "Self"),
                ("entityCombatLimit", 2), ("successRule", "ActualAtkGainAtLeastOne")),
        };

        private static readonly string[] EffectFields =
        {
            "kind", "amount", "amountPerSacrifice", "triggerEvent", "targetScope", "sourceFilter", "statusId",
            "tokenId", "limitScope", "limitCount", "entityCombatLimit", "successRule"
        };

        private static readonly Dictionary<string, object> MonsterEffects = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["NM05"] = "NM05", ["NM06"] = "NM06", ["NM07"] = "NM07", ["NM08"] = "NM08", ["NM09"] = "NM09", ["NM10"] = "NM10",
            ["NM11"] = "NM11", ["NM14"] = "NM14", ["NM15"] = "NM15", ["TK03"] = "TK03",
            ["TP01"] = new[] { "TP01.A", "TP01.B" }, ["TP02"] = new[] { "TP02.A", "TP02.B" }, ["TP03"] = "TP03.B",
        };

        private static readonly Dictionary<string, (string follow, int min, int max)> CardSacrifice = new Dictionary<string, (string, int, int)>(StringComparer.Ordinal)
        {
            ["NM12"] = ("NM12", 0, 1), ["NM13"] = ("NM13", 0, 1), ["TP03"] = ("TP03.A", 0, 2),
        };

        private static readonly string[] Traitless = { "SM01", "NM01", "NM02", "NM03", "NM04", "TK01", "TK02" };

        private static Dictionary<string, object> Spec(params (string key, object value)[] pairs) =>
            pairs.ToDictionary(p => p.key, p => p.value, StringComparer.Ordinal);

        private static Dictionary<string, object> PoisonAfterAttack() =>
            Spec(("kind", "ApplyStatus"), ("amount", 1), ("triggerEvent", "AfterDirectAttack"), ("targetScope", "DirectAttackTarget"),
                ("sourceFilter", "SurvivingTargetOnly"), ("statusId", "STATUS_POISON"), ("limitScope", "Round"), ("limitCount", 1),
                ("successRule", "ActualPoisonGainAtLeastOne"));

        // ---------- 공용 도우미 ----------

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

        private static Dictionary<string, List<Dictionary<string, object>>> Raw(string file)
        {
            string path = Path.Combine(RepoRoot(), "DarkLegion", "CatalogStaging", file);
            Assert.IsTrue(File.Exists(path), file + " 파일이 없습니다.");
            return Imp038ClassStartDeckDataContractTests.ReadWorkbook(path);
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

        private static Dictionary<string, DataRow> RowsById(List<Dictionary<string, object>> rows) =>
            rows.ToDictionary(r => (string)r["id"], r => new DataRow(new Dictionary<string, object>(r, StringComparer.Ordinal)), StringComparer.Ordinal);

        private static string AppendixPath() => Path.Combine(RepoRoot(), "docs", "redesign", "RD-18_부록_콘텐츠_ID_등록표.md");

        /// <summary>RD-18 부록에서 정적 ID → 종류를 읽는다 (Python load_official_registry와 같은 규칙, 이 Issue가 쓰는 종류만).</summary>
        private static Dictionary<string, StaticContentKind> OfficialRegistry()
        {
            var registry = new Dictionary<string, StaticContentKind>(StringComparer.Ordinal);
            string section = "";
            var code = new Regex("`([^`]+)`");
            foreach (string raw in File.ReadAllLines(AppendixPath()))
            {
                string line = raw.Trim();
                if (line.StartsWith("## ", StringComparison.Ordinal) || line.StartsWith("### ", StringComparison.Ordinal)) { section = line; continue; }
                if (!line.StartsWith("|", StringComparison.Ordinal) || line.StartsWith("|---", StringComparison.Ordinal)) continue;
                string[] cols = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                var m = code.Match(cols[0]);
                if (!m.Success) continue;
                string id = m.Groups[1].Value;
                if (section.StartsWith("## 1.", StringComparison.Ordinal))
                {
                    registry[id] = StaticContentKind.Card;
                    if (cols.Length >= 6)
                        foreach (Match t in code.Matches(cols[5]))
                            if (t.Groups[1].Value.StartsWith("EFF.", StringComparison.Ordinal)) registry[t.Groups[1].Value] = StaticContentKind.Effect;
                }
                else if (section.StartsWith("## 2.", StringComparison.Ordinal))
                    registry[id] = line.Contains("토큰") ? StaticContentKind.Token : StaticContentKind.AllyMonster;
                else if (section.StartsWith("## 5.", StringComparison.Ordinal))
                    registry[id] = StaticContentKind.Relic;
                else if (section.StartsWith("### 5.1", StringComparison.Ordinal))
                {
                    registry[id] = StaticContentKind.Relic;
                    if (cols.Length >= 2)
                    {
                        var effM = code.Match(cols[1]);
                        if (effM.Success && effM.Groups[1].Value.StartsWith("EFF.", StringComparison.Ordinal))
                            registry[effM.Groups[1].Value] = StaticContentKind.Effect;
                    }
                }
                else if (section.StartsWith("## 6.", StringComparison.Ordinal) && id.StartsWith("EVO.", StringComparison.Ordinal))
                    registry[id] = StaticContentKind.EvolutionPath;
                else if (section.StartsWith("## 7.", StringComparison.Ordinal))
                {
                    if (id.StartsWith("CLASS.", StringComparison.Ordinal)) registry[id] = StaticContentKind.Class;
                    else if (id.StartsWith("STATUS_", StringComparison.Ordinal)) registry[id] = StaticContentKind.Status;
                    else if (id.StartsWith("POOL.", StringComparison.Ordinal)) registry[id] = StaticContentKind.Pool;
                }
            }
            return registry;
        }

        private sealed class OfficialMonster
        {
            public string Name, Type;
            public int Hp, Atk, Def;
        }

        private static Dictionary<string, OfficialMonster> AppendixNecMonsters()
        {
            var rows = new Dictionary<string, OfficialMonster>(StringComparer.Ordinal);
            string section = "";
            foreach (string raw in File.ReadAllLines(AppendixPath()))
            {
                if (raw.StartsWith("## ", StringComparison.Ordinal)) { section = raw; continue; }
                if (!section.StartsWith("## 2.", StringComparison.Ordinal) || !raw.StartsWith("| `RD15_M_NEC_", StringComparison.Ordinal)) continue;
                string[] cols = raw.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                rows[cols[0].Trim('`')] = new OfficialMonster
                {
                    Name = cols[1], Type = cols[3],
                    Hp = int.Parse(cols[4], CultureInfo.InvariantCulture), Atk = int.Parse(cols[5], CultureInfo.InvariantCulture),
                    Def = int.Parse(cols[6], CultureInfo.InvariantCulture)
                };
            }
            return rows;
        }

        private static object Norm(object value) => value is double d ? (object)(int)d : value;

        private static List<string> Strings(object value) => ((IReadOnlyList<object>)value).Cast<string>().ToList();

        // ---------- 공식 자료 대조 (T01·T14) ----------

        [Test]
        public void Workbook_OwnsOnlyMonsterTables()
        {
            var raw = Raw("monsters-nec.xlsx");
            CollectionAssert.AreEquivalent(new[] { "AllyMonsterDef", "EffectDef" }, raw.Keys);
            Assert.AreEqual(22, raw["AllyMonsterDef"].Count);
            Assert.AreEqual(18, raw["EffectDef"].Count);
        }

        [Test]
        public void MonsterRows_MatchAppendix()
        {
            var official = AppendixNecMonsters();
            Assert.AreEqual(22, official.Count);
            var rows = Raw("monsters-nec.xlsx")["AllyMonsterDef"];
            CollectionAssert.AreEqual(official.Keys.ToArray(), rows.Select(r => (string)r["id"]).ToArray());
            var types = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var row in rows)
            {
                string id = (string)row["id"];
                var spec = official[id];
                types[spec.Type] = types.TryGetValue(spec.Type, out int n) ? n + 1 : 1;
                Assert.AreEqual(spec.Name, row["displayName"], id);
                Assert.AreEqual(new object[] { spec.Hp, spec.Atk, spec.Def }, new[] { Norm(row["hp"]), Norm(row["atk"]), Norm(row["def"]) }, id);
                Assert.AreEqual("CLASS.NEC", row["classId"], id);
                Assert.AreEqual(spec.Type == "토큰" ? "Token" : "Normal", row["kind"], id);
            }
            CollectionAssert.AreEquivalent(new Dictionary<string, int> { ["시작"] = 1, ["일반"] = 15, ["TOP"] = 3, ["토큰"] = 3 }, types);
        }

        [Test]
        public void MonsterRows_ReferenceTheirTraits()
        {
            foreach (var kv in ById(Raw("monsters-nec.xlsx")["AllyMonsterDef"]))
            {
                string code = kv.Key.Substring(M.Length);
                var row = kv.Value;
                if (!MonsterEffects.TryGetValue(code, out object expected))
                {
                    Assert.IsFalse(row.ContainsKey("effectId"), kv.Key);
                    Assert.IsFalse(row.ContainsKey("effectIds"), kv.Key);
                }
                else if (expected is string[] many)
                {
                    Assert.IsFalse(row.ContainsKey("effectId"), kv.Key);
                    CollectionAssert.AreEqual(many.Select(e => E + e).ToArray(), Strings(row["effectIds"]), kv.Key);
                }
                else
                {
                    Assert.IsFalse(row.ContainsKey("effectIds"), kv.Key);
                    Assert.AreEqual(E + (string)expected, row["effectId"], kv.Key);
                }
            }
        }

        [Test]
        public void EffectRows_MatchRd15()
        {
            var rows = Raw("monsters-nec.xlsx")["EffectDef"];
            CollectionAssert.AreEqual(ExpectedEffects.Keys.Select(k => E + k).ToArray(), rows.Select(r => (string)r["id"]).ToArray());
            foreach (var row in rows)
            {
                string code = ((string)row["id"]).Substring(E.Length);
                var spec = ExpectedEffects[code];
                Assert.AreEqual("Grant", row["applicationMode"], code);
                foreach (string field in EffectFields)
                {
                    spec.TryGetValue(field, out object want);
                    row.TryGetValue(field, out object got);
                    Assert.AreEqual(want, Norm(got), code + "." + field);
                }
                Assert.IsFalse(row.ContainsKey("branches"), code);
            }
        }

        [Test]
        public void OnlyThreeCardRows_GainSacrificeTraits()
        {
            var cards = ById(Raw("cards-nec.xlsx")["CardDef"]);
            Assert.AreEqual(34, cards.Count);
            foreach (var kv in cards)
            {
                string code = kv.Key.Substring("RD15_C_NEC_".Length);
                var row = kv.Value;
                if (CardSacrifice.TryGetValue(code, out var spec))
                {
                    Assert.AreEqual("Monster", row["kind"]);
                    Assert.AreEqual(M + code, row["monsterId"]);
                    CollectionAssert.AreEqual(new[] { "Sacrifice", E + spec.follow }, Strings(row["effectIds"]), kv.Key);
                    Assert.AreEqual(spec.min, Norm(row["sacrificeMin"]), kv.Key);
                    Assert.AreEqual(spec.max, Norm(row["sacrificeMax"]), kv.Key);
                    Assert.IsFalse(row.ContainsKey("effectId"), kv.Key);
                }
                else
                {
                    Assert.IsFalse(row.ContainsKey("sacrificeMin"), kv.Key);
                    Assert.IsFalse(row.ContainsKey("sacrificeMax"), kv.Key);
                }
            }
        }

        [Test]
        public void TraitPossession_MatchesOfficialCounts()
        {
            var sources = MonsterTraitSchema.TraitSources(RowsById(Raw("cards-nec.xlsx")["CardDef"]), RowsById(Raw("monsters-nec.xlsx")["AllyMonsterDef"]));
            var counts = sources.Where(kv => kv.Value.Count > 0).ToDictionary(kv => kv.Key.Substring(M.Length), kv => kv.Value.Count, StringComparer.Ordinal);
            var expected = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string code in new[] { "NM05", "NM06", "NM07", "NM08", "NM09", "NM10", "NM11", "NM12", "NM13", "NM14", "NM15", "TK03" }) expected[code] = 1;
            foreach (string code in new[] { "TP01", "TP02", "TP03" }) expected[code] = 2;
            CollectionAssert.AreEquivalent(expected, counts);
            Assert.AreEqual(18, counts.Values.Sum());
            CollectionAssert.IsEmpty(Traitless.Intersect(counts.Keys));
            CollectionAssert.AreEqual(new[] { ("CardDef", "RD15_C_NEC_NM12", "effectIds[1]", E + "NM12") }, sources[M + "NM12"]);
            CollectionAssert.AreEqual(new[]
            {
                ("AllyMonsterDef", M + "TP03", "effectId", E + "TP03.B"),
                ("CardDef", "RD15_C_NEC_TP03", "effectIds[1]", E + "TP03.A"),
            }, sources[M + "TP03"]);
            CollectionAssert.AreEquivalent(ExpectedEffects.Keys.Select(k => E + k), sources.Values.SelectMany(s => s).Select(s => s.effectId));
        }

        [Test]
        public void SacrificeHandlerAlone_IsNotATrait()
        {
            var cardRows = Raw("cards-nec.xlsx")["CardDef"];
            var byId = ById(cardRows);
            byId["RD15_C_NEC_NM01"]["effectIds"] = new List<object> { "Sacrifice", "EFF.NEC.GK05" };
            byId["RD15_C_NEC_NM01"]["sacrificeMin"] = 0.0;
            byId["RD15_C_NEC_NM01"]["sacrificeMax"] = 1.0;
            byId["RD15_C_NEC_NM02"]["effectIds"] = new List<object> { "Sacrifice", E + "NM12" };
            var sources = MonsterTraitSchema.TraitSources(RowsById(cardRows), RowsById(Raw("monsters-nec.xlsx")["AllyMonsterDef"]));
            CollectionAssert.IsEmpty(sources[M + "NM01"]);
            CollectionAssert.IsEmpty(sources[M + "NM02"]);
        }

        [Test]
        public void Tp03_DamageAndAtk_StayWithinGimmickCaps()
        {
            var effects = ById(Raw("monsters-nec.xlsx")["EffectDef"]);
            var card = ById(Raw("cards-nec.xlsx")["CardDef"])["RD15_C_NEC_TP03"];
            int per = (int)Norm(effects[E + "TP03.A"]["amountPerSacrifice"]);
            var damage = Enumerable.Range((int)Norm(card["sacrificeMin"]), (int)Norm(card["sacrificeMax"]) - (int)Norm(card["sacrificeMin"]) + 1).Select(n => per * n).ToArray();
            CollectionAssert.AreEqual(new[] { 0, 4, 8 }, damage);
            Assert.LessOrEqual(damage.Max(), 8);
            var tp03 = ById(Raw("monsters-nec.xlsx")["AllyMonsterDef"])[M + "TP03"];
            var growth = effects[E + "TP03.B"];
            Assert.AreEqual(10, (int)Norm(tp03["atk"]) + (int)Norm(growth["amount"]) * (int)Norm(growth["entityCombatLimit"]));
        }

        [Test]
        public void Tokens_HaveNoCardAndResolveCardReferences()
        {
            var tokens = ById(Raw("monsters-nec.xlsx")["AllyMonsterDef"]).Where(kv => (string)kv.Value["kind"] == "Token").Select(kv => kv.Key).ToArray();
            CollectionAssert.AreEquivalent(new[] { M + "TK01", M + "TK02", M + "TK03" }, tokens);
            var nec = Raw("cards-nec.xlsx");
            CollectionAssert.IsEmpty(tokens.Intersect(nec["CardDef"].Where(c => c.ContainsKey("monsterId")).Select(c => (string)c["monsterId"])));
            CollectionAssert.IsEmpty(tokens.Intersect(nec["PoolDef"].SelectMany(p => Strings(p["entries"]))));
            var result = CatalogStagingValidator.Validate(new[] { Document("cards-nec.xlsx"), Document("monsters-nec.xlsx") }, OfficialRegistry());
            Assert.IsFalse(result.PendingExternalReferences.Any(p => tokens.Contains(p.TargetId)));
        }

        // ---------- staging 단독·결합 검증 (PM-CHECK-01) ----------

        [Test]
        public void Staging_MonstersAlone_TracksClassAndStatusOnly()
        {
            var result = CatalogStagingValidator.Validate(new[] { Document("monsters-nec.xlsx") }, OfficialRegistry());
            Assert.IsTrue(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.ToString())));
            var grouped = result.PendingExternalReferences
                .GroupBy(p => Regex.Replace(p.Field, @"\[\d+\]", "[]") + "@" + p.OwnerDomain)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            CollectionAssert.AreEquivalent(new Dictionary<string, int> { ["classId@classes.xlsx"] = 22, ["statusId@statuses-buffs.xlsx"] = 6 }, grouped);
        }

        [Test]
        public void Staging_CardsAlone_RejectsUnregisteredMonsterEffects()
        {
            var result = CatalogStagingValidator.Validate(new[] { Document("cards-nec.xlsx") }, OfficialRegistry());
            var errors = result.Errors.Select(e => (e.Table, e.RecordId, e.Field, e.ErrorKind, e.ActualOrTargetValue)).ToArray();
            CollectionAssert.AreEquivalent(new[]
            {
                ("CardDef", "RD15_C_NEC_NM12", "effectIds[1]", SchemaErrorKind.MissingReference, E + "NM12"),
                ("CardDef", "RD15_C_NEC_NM13", "effectIds[1]", SchemaErrorKind.MissingReference, E + "NM13"),
                ("CardDef", "RD15_C_NEC_TP03", "effectIds[1]", SchemaErrorKind.MissingReference, E + "TP03.A"),
            }, errors);
        }

        [Test]
        public void Staging_CardsWithMonsters_ResolveInternally()
        {
            var result = CatalogStagingValidator.Validate(new[] { Document("cards-nec.xlsx"), Document("monsters-nec.xlsx") }, OfficialRegistry());
            Assert.IsTrue(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.ToString())));
            Assert.IsFalse(result.PendingExternalReferences.Any(p => p.OwnerDomain == "monsters-nec.xlsx"));
            Assert.AreEqual(63 - 23 + 22 + 6, result.PendingExternalReferences.Count);
        }

        [Test]
        public void Staging_ClassesCardsMonsters_AreValidTogether()
        {
            // relics.xlsx 결합 검증은 Python 테스트가 맡는다 (이 공용 xlsx 읽기 도우미는 정수 배열을 문자열로 읽는다).
            var result = CatalogStagingValidator.Validate(new[] { Document("classes.xlsx"), Document("cards-nec.xlsx"), Document("monsters-nec.xlsx") }, OfficialRegistry());
            Assert.IsTrue(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.ToString())));
            Assert.AreEqual(8 + 4 + 5 + 6, result.PendingExternalReferences.Count); // IMP-109: classes.xlsx startRelicId +4
            Assert.IsFalse(result.PendingExternalReferences.Any(p => p.OwnerDomain == "monsters-nec.xlsx" || p.OwnerDomain == "classes.xlsx" || p.OwnerDomain == "cards-nec.xlsx"));
        }

        // ---------- 거부 사례 (Python NecMonsterMutationTests와 같은 표) ----------

        private static Dictionary<string, object> MonsterRow(Dictionary<string, List<Dictionary<string, object>>> t, string code) =>
            t["AllyMonsterDef"].First(r => (string)r["id"] == M + code);

        private static Dictionary<string, object> EffectRow(Dictionary<string, List<Dictionary<string, object>>> t, string code) =>
            t["EffectDef"].First(r => (string)r["id"] == E + code);

        private static Dictionary<string, object> CardRow(Dictionary<string, List<Dictionary<string, object>>> t, string code) =>
            t["CardDef"].First(r => (string)r["id"] == "RD15_C_NEC_" + code);

        private static IReadOnlyList<DataValidationError> ErrorsFor(
            Action<Dictionary<string, List<Dictionary<string, object>>>> monsters = null,
            Action<Dictionary<string, List<Dictionary<string, object>>>> cards = null)
        {
            var result = CatalogStagingValidator.Validate(new[] { Document("monsters-nec.xlsx", monsters), Document("cards-nec.xlsx", cards) }, OfficialRegistry());
            Assert.IsFalse(result.IsValid, "변형 데이터가 통과했습니다");
            return result.Errors;
        }

        private static void AssertRejects(string recordId, string field,
            Action<Dictionary<string, List<Dictionary<string, object>>>> monsters = null,
            Action<Dictionary<string, List<Dictionary<string, object>>>> cards = null)
        {
            var errors = ErrorsFor(monsters, cards);
            Assert.IsTrue(errors.Any(e => e.RecordId == recordId && e.Field.StartsWith(field, StringComparison.Ordinal)),
                $"{recordId}.{field} 오류가 없습니다: " + string.Join(" | ", errors.Select(e => e.ToString())));
        }

        [Test]
        public void Rejects_MonsterEffectIdsShape()
        {
            AssertRejects(M + "TP01", "effectIds", monsters: t => MonsterRow(t, "TP01")["effectIds"] = new List<object> { E + "TP01.A" });
            AssertRejects(M + "TP01", "effectIds", monsters: t => MonsterRow(t, "TP01")["effectIds"] = new List<object> { E + "TP01.A", E + "TP01.A" });
            AssertRejects(M + "TP01", "effectIds", monsters: t => MonsterRow(t, "TP01")["effectIds"] = new List<object> { E + "TP01.A", "Sacrifice" });
            AssertRejects(M + "TP01", "effectIds", monsters: t => MonsterRow(t, "TP01")["effectId"] = E + "TP01.A");
            AssertRejects(M + "TP01", "effectIds", monsters: t => MonsterRow(t, "TP01")["effectIds"] = new List<object> { E + "TP01.A", 3.0 });
        }

        [Test]
        public void Rejects_MonsterRowBasicSchema()
        {
            AssertRejects(M + "NM01", "kind", monsters: t => MonsterRow(t, "NM01")["kind"] = "TOP");
            AssertRejects(M + "NM01", "hp", monsters: t => MonsterRow(t, "NM01")["hp"] = 0.0);
            AssertRejects(M + "NM01", "def", monsters: t => MonsterRow(t, "NM01").Remove("def"));
            AssertRejects(M + "NM01", "classId", monsters: t => MonsterRow(t, "NM01")["classId"] = "NEC");
            AssertRejects(M + "NM01", "effectId", monsters: t => MonsterRow(t, "NM01")["effectId"] = E + "MISSING");
        }

        [Test]
        public void Rejects_MonsterEffectPermissions()
        {
            AssertRejects(M + "NM01", "effectId", monsters: t => MonsterRow(t, "NM01")["effectId"] = "EFF.NEC.SK02");
            AssertRejects(M + "NM12", "effectId", monsters: t => MonsterRow(t, "NM12")["effectId"] = E + "NM12");
            AssertRejects(M + "NM05", "effectId", monsters: t => MonsterRow(t, "NM05")["classId"] = "CLASS.ELE");
        }

        [Test]
        public void Rejects_SharedOrOrphanTraitEffects()
        {
            var errors = ErrorsFor(monsters: t => MonsterRow(t, "NM07")["effectId"] = E + "NM06");
            Assert.IsTrue(errors.Any(e => e.RecordId == E + "NM06" && e.Field == "references"), string.Join(" | ", errors.Select(e => e.ToString())));
            Assert.IsTrue(errors.Any(e => e.RecordId == E + "NM07" && e.Field == "references"), string.Join(" | ", errors.Select(e => e.ToString())));
            AssertRejects(E + "X01", "references", monsters: t => t["EffectDef"].Add(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = E + "X01", ["displayName"] = "고아", ["kind"] = "Draw", ["amount"] = 1.0
            }));
        }

        [Test]
        public void Rejects_SacrificeRangeShape()
        {
            const string nm12 = "RD15_C_NEC_NM12";
            AssertRejects(nm12, "sacrificeMax", cards: t => CardRow(t, "NM12").Remove("sacrificeMax"));
            AssertRejects(nm12, "sacrificeMin", cards: t => CardRow(t, "NM12")["sacrificeMin"] = 2.0);
            AssertRejects(nm12, "sacrificeMin", cards: t => CardRow(t, "NM12")["sacrificeMin"] = -1.0);
            AssertRejects(nm12, "sacrificeMax", cards: t => CardRow(t, "NM12")["sacrificeMax"] = 0.0);
            AssertRejects(nm12, "sacrificeMax", cards: t => CardRow(t, "NM12")["sacrificeMax"] = "1");
            AssertRejects(nm12, "sacrificeMin", cards: t => CardRow(t, "NM12")["sacrificeMin"] = true);
        }

        [Test]
        public void Rejects_SacrificeRangePlacement()
        {
            AssertRejects("RD15_C_NEC_GK01", "sacrificeMin", cards: t => { CardRow(t, "GK01")["sacrificeMin"] = 0.0; CardRow(t, "GK01")["sacrificeMax"] = 1.0; });
            AssertRejects("RD15_C_NEC_NM01", "sacrificeMin", cards: t => { CardRow(t, "NM01")["sacrificeMin"] = 0.0; CardRow(t, "NM01")["sacrificeMax"] = 1.0; });
            AssertRejects("RD15_C_NEC_SK01", "sacrificeMin", cards: t => { CardRow(t, "SK01")["sacrificeMin"] = 1.0; CardRow(t, "SK01")["sacrificeMax"] = 1.0; });
            AssertRejects("RD15_C_NEC_NM12", "sacrificeMin", cards: t => { CardRow(t, "NM12").Remove("sacrificeMin"); CardRow(t, "NM12").Remove("sacrificeMax"); });
        }

        [Test]
        public void Rejects_MonsterCardSacrificeWithoutItsOwnTrait()
        {
            AssertRejects("RD15_C_NEC_NM01", "effectIds[1]", cards: t =>
            {
                CardRow(t, "NM01")["effectIds"] = new List<object> { "Sacrifice", "EFF.NEC.GK05" };
                CardRow(t, "NM01")["sacrificeMin"] = 0.0;
                CardRow(t, "NM01")["sacrificeMax"] = 1.0;
            });
            AssertRejects("RD15_C_NEC_SK01", "effectId", cards: t => CardRow(t, "SK01")["effectId"] = E + "NM05");
        }

        [Test]
        public void Rejects_AmountPerSacrificeMisuse()
        {
            string tp = E + "TP03.A";
            AssertRejects(tp, "amountPerSacrifice", monsters: t => EffectRow(t, "TP03.A")["amount"] = 4.0);
            AssertRejects(tp, "amountPerSacrifice", monsters: t => EffectRow(t, "TP03.A")["kind"] = "Draw");
            AssertRejects(tp, "amountPerSacrifice", monsters: t => EffectRow(t, "TP03.A")["amountPerSacrifice"] = 0.0);
            AssertRejects(tp, "amountPerSacrifice", monsters: t => EffectRow(t, "TP03.A")["amountPerSacrifice"] = true);
            AssertRejects(E + "NM05", "amountPerSacrifice", monsters: t =>
            {
                var row = EffectRow(t, "NM05");
                row["kind"] = "Damage";
                row["amountPerSacrifice"] = 1.0;
                row.Remove("amount");
                row.Remove("statusId");
            });
        }

        [Test]
        public void Rejects_EntityCombatLimitMisuse()
        {
            AssertRejects(E + "NM12", "entityCombatLimit", monsters: t => { EffectRow(t, "NM12")["entityCombatLimit"] = 1.0; EffectRow(t, "NM12")["successRule"] = "CardEnteredHand"; });
            AssertRejects(E + "NM11", "limitScope", monsters: t => EffectRow(t, "NM11")["limitScope"] = "Combat");
            AssertRejects(E + "TP02.B", "successRule", monsters: t => EffectRow(t, "TP02.B").Remove("successRule"));
            AssertRejects(E + "TP02.B", "entityCombatLimit", monsters: t => EffectRow(t, "TP02.B")["entityCombatLimit"] = 0.0);
            AssertRejects(E + "TP02.B", "entityCombatLimit", monsters: t => EffectRow(t, "TP02.B")["entityCombatLimit"] = "2");
        }

        // ---------- 전체 카탈로그 검증기 (IMP-044 조립 경로, DataSchemaValidator) ----------

        private static DataRow FullRow(params (string key, object value)[] pairs)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var (k, v) in pairs) dict[k] = v;
            return new DataRow(dict);
        }

        private static SchemaValidationResult ValidateFull(Action<Dictionary<string, List<DataRow>>> mutate)
        {
            var tables = DataSchemaValidationTests.BuildValidFullCatalogRows();
            mutate(tables);
            var sheets = DataSchemaValidationTests.Sheets(tables);
            return GameDataLoader.ValidateSchema(new GameData(sheets), SchemaValidationOptions.LegacyStructuralOnly);
        }

        private static void ReplaceRow(Dictionary<string, List<DataRow>> tables, string table, string id, params (string key, object value)[] extra)
        {
            var list = tables[table];
            int index = list.FindIndex(r => r.Str("id") == id);
            var dict = list[index].Columns.ToDictionary(c => c, c => { list[index].TryGetRaw(c, out object v); return v; }, StringComparer.Ordinal);
            foreach (var (k, v) in extra)
            {
                if (v == null) dict.Remove(k); else dict[k] = v;
            }
            list[index] = new DataRow(dict);
        }

        [Test]
        public void FullCatalog_AcceptsMonsterEffectIdsAndSacrificeRange()
        {
            var result = ValidateFull(tables =>
            {
                ReplaceRow(tables, SchemaTableNames.AllyMonsterDef, "RD15_M_N01", ("effectIds", new List<object> { "EFF.SHIELD", "EFF.ALLY_ATK" }));
                // RD15_C_S001은 NEC 스킬이다. 스킬의 희생 범위는 최소 1 이상이다.
                ReplaceRow(tables, SchemaTableNames.CardDef, "RD15_C_S001", ("effectId", null),
                    ("effectIds", new List<object> { "Sacrifice", "EFF.DMG" }), ("sacrificeMin", 1.0), ("sacrificeMax", 2.0));
            });
            Assert.IsTrue(result.IsValid, string.Join("\n", result.Errors.Select(e => e.ToString())));
            var row = result.Catalog.RowsOf(SchemaTableNames.AllyMonsterDef).First(r => r.Str("id") == "RD15_M_N01");
            Assert.IsTrue(row.TryGetRaw("effectIds", out object raw));
            CollectionAssert.AreEqual(new[] { "EFF.SHIELD", "EFF.ALLY_ATK" }, ((IReadOnlyList<object>)raw).Cast<string>().ToArray());
        }

        [Test]
        public void FullCatalog_RejectsInvalidMonsterTraitFields()
        {
            void Expect(string table, string id, string field, Action<Dictionary<string, List<DataRow>>> mutate)
            {
                var result = ValidateFull(mutate);
                Assert.IsTrue(result.Errors.Any(e => e.Table == table && e.RecordId == id && e.Field.StartsWith(field, StringComparison.Ordinal)),
                    $"{table}/{id}.{field}: " + string.Join(" | ", result.Errors.Select(e => e.ToString())));
            }

            Expect(SchemaTableNames.AllyMonsterDef, "RD15_M_N01", "effectIds", t => ReplaceRow(t, SchemaTableNames.AllyMonsterDef, "RD15_M_N01", ("effectIds", new List<object> { "EFF.SHIELD" })));
            Expect(SchemaTableNames.AllyMonsterDef, "RD15_M_N01", "effectIds", t => ReplaceRow(t, SchemaTableNames.AllyMonsterDef, "RD15_M_N01", ("effectIds", new List<object> { "EFF.SHIELD", "Fusion" })));
            Expect(SchemaTableNames.AllyMonsterDef, "RD15_M_N01", "effectIds", t => ReplaceRow(t, SchemaTableNames.AllyMonsterDef, "RD15_M_N01", ("effectIds", new List<object> { "EFF.SHIELD", "EFF.NOPE" })));
            Expect(SchemaTableNames.CardDef, "RD15_C_S001", "sacrificeMin", t => ReplaceRow(t, SchemaTableNames.CardDef, "RD15_C_S001", ("sacrificeMin", 0.0), ("sacrificeMax", 1.0)));
            Expect(SchemaTableNames.CardDef, "RD15_C_M001", "sacrificeMin", t => ReplaceRow(t, SchemaTableNames.CardDef, "RD15_C_M001", ("effectIds", new List<object> { "Sacrifice", "EFF.DMG" })));
            Expect(SchemaTableNames.EffectDef, "EFF.DMG", "amountPerSacrifice", t => ReplaceRow(t, SchemaTableNames.EffectDef, "EFF.DMG", ("amountPerSacrifice", 2.0), ("amount", 1.0)));
            Expect(SchemaTableNames.EffectDef, "EFF.SHIELD", "entityCombatLimit", t => ReplaceRow(t, SchemaTableNames.EffectDef, "EFF.SHIELD", ("entityCombatLimit", 1.0), ("successRule", "X")));
            Expect(SchemaTableNames.EffectDef, "EFF.MON.NEC.X01", "references", t => t[SchemaTableNames.EffectDef].Add(FullRow(("id", "EFF.MON.NEC.X01"), ("displayName", "고아"), ("kind", "Draw"))));
        }

        // ---------- PM-CHECK-04: 아군 Heal 권한은 한 번만 진단한다 ----------

        private static DataValidationError[] PermissionErrors(SchemaValidationResult result, string monsterId) =>
            result.Errors.Where(e => e.Table == SchemaTableNames.AllyMonsterDef && e.RecordId == monsterId
                                     && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation).ToArray();

        private static void AddHeal(Dictionary<string, List<DataRow>> tables) =>
            tables[SchemaTableNames.EffectDef].Add(FullRow(("id", "EFF.HEAL"), ("displayName", "회복"), ("kind", "Heal"), ("amount", 3.0)));

        [Test]
        public void FullCatalog_NecSingleHeal_IsRejectedWithOneDiagnostic()
        {
            var result = ValidateFull(t => { AddHeal(t); ReplaceRow(t, SchemaTableNames.AllyMonsterDef, "RD15_M_N01", ("effectId", "EFF.HEAL")); });
            var errors = PermissionErrors(result, "RD15_M_N01");
            Assert.IsFalse(result.IsValid);
            Assert.AreEqual(1, errors.Length, string.Join(" | ", result.Errors.Select(e => e.ToString())));
            Assert.AreEqual("effectId", errors[0].Field);
            Assert.AreEqual("EFF.HEAL", errors[0].ActualOrTargetValue);
            StringAssert.Contains("T8-24", errors[0].Reason);
        }

        [Test]
        public void FullCatalog_NecMultiTraitHeal_IsRejectedOnce()
        {
            var result = ValidateFull(t =>
            {
                AddHeal(t);
                ReplaceRow(t, SchemaTableNames.AllyMonsterDef, "RD15_M_N01", ("effectIds", new List<object> { "EFF.SHIELD", "EFF.HEAL" }));
            });
            var errors = PermissionErrors(result, "RD15_M_N01");
            Assert.AreEqual(1, errors.Length, string.Join(" | ", result.Errors.Select(e => e.ToString())));
            Assert.AreEqual("effectIds[1]", errors[0].Field);
        }

        [Test]
        public void FullCatalog_HolHeal_StaysAllowed()
        {
            // RD15_M_N04는 CLASS.HOL이다 (fixture classIds 순서).
            var single = ValidateFull(t => { AddHeal(t); ReplaceRow(t, SchemaTableNames.AllyMonsterDef, "RD15_M_N04", ("effectId", "EFF.HEAL")); });
            Assert.IsTrue(single.IsValid, string.Join(" | ", single.Errors.Select(e => e.ToString())));
            var multi = ValidateFull(t => { AddHeal(t); ReplaceRow(t, SchemaTableNames.AllyMonsterDef, "RD15_M_N04", ("effectIds", new List<object> { "EFF.SHIELD", "EFF.HEAL" })); });
            Assert.IsTrue(multi.IsValid, string.Join(" | ", multi.Errors.Select(e => e.ToString())));
        }

        [Test]
        public void FullCatalog_AllyHandlerPermission_StaysOneDiagnostic()
        {
            // NEC는 Fusion 권한이 없다. HandlerId 권한은 기존 ValidateAllyMonsterContent가 그대로 맡는다.
            var result = ValidateFull(t => ReplaceRow(t, SchemaTableNames.AllyMonsterDef, "RD15_M_N01", ("effectId", "Fusion")));
            var errors = PermissionErrors(result, "RD15_M_N01");
            Assert.AreEqual(1, errors.Length, string.Join(" | ", result.Errors.Select(e => e.ToString())));
            Assert.AreEqual("Fusion", errors[0].ActualOrTargetValue);
        }

        [Test]
        public void FullSchema_AllyCompositeHeal_IsRejectedOutsideHol()
        {
            const string effect = "{\"rows\":[{\"id\":\"EFF.HOL.LIGHT\",\"displayName\":\"x\",\"kind\":\"Composite\",\"branches\":" +
                "[{\"target\":\"SelectedLivingAlly\",\"when\":{\"hp\":\"Full\"},\"steps\":[{\"op\":\"Shield\",\"amount\":3}]}," +
                "{\"target\":\"SelectedLivingAlly\",\"when\":{\"hp\":\"BelowMax\"},\"steps\":[{\"op\":\"Heal\",\"amount\":4}]}]}]}";
            DataValidationError[] Errors(string classId) => GameDataLoader.LoadValidatedSchema(new[]
            {
                new KeyValuePair<string, string>(SchemaTableNames.EffectDef, effect),
                new KeyValuePair<string, string>(SchemaTableNames.AllyMonsterDef,
                    "{\"rows\":[{\"id\":\"MON.X\",\"displayName\":\"x\",\"kind\":\"Normal\",\"classId\":\"" + classId +
                    "\",\"hp\":5,\"atk\":1,\"def\":0,\"effectId\":\"EFF.HOL.LIGHT\"}]}"),
            }, SchemaValidationOptions.StructuralOnly).Errors
                .Where(e => e.RecordId == "MON.X" && e.ActualOrTargetValue == "EFF.HOL.LIGHT" && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation).ToArray();
            Assert.AreEqual(1, Errors("CLASS.NEC").Length);
            CollectionAssert.IsEmpty(Errors("CLASS.HOL"));
        }

        [Test]
        public void Staging_NecSingleHeal_IsRejectedWithOneDiagnostic()
        {
            var errors = ErrorsFor(monsters: t =>
            {
                t["EffectDef"].Add(new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["id"] = E + "X01", ["displayName"] = "회복", ["kind"] = "Heal", ["amount"] = 2.0
                });
                MonsterRow(t, "NM01")["effectId"] = E + "X01";
            }).Where(e => e.RecordId == M + "NM01").ToArray();
            Assert.AreEqual(1, errors.Length, string.Join(" | ", errors.Select(e => e.ToString())));
            Assert.AreEqual("effectId", errors[0].Field);
        }
    }
}
