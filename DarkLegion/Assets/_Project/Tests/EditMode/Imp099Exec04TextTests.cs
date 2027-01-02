using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-099 EXEC-04 F02. 화면에 나오는 새 문구 58개가 공식 문구 표에 있고, 코드에 글자로 박혀 있을 때와 같은 문장을 만든다.
    /// 문구 표는 콘텐츠 지문(DLCF1)에 들어가지 않으므로 이전 저장을 그대로 이어 할 수 있다.
    /// </summary>
    [Category("IMP_099")]
    public sealed class Imp099Exec04TextTests
    {
        /// <summary>현재 공식 콘텐츠 지문. 문구 표는 지문에 들어가지 않는다. IMP-064 BAL-02 뒤 값.</summary>
        private const string FingerprintBeforeTheTexts = "fd181d9bdb3b74f484e44b53bf1b7a75fc44229db3be73a92ce3638597d5884b";

        private static string _root;
        private static OfficialTextCatalog _texts;
        private readonly List<string> _dirs = new List<string>();

        [OneTimeSetUp]
        public void Load()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "DarkLegion", "OfficialText"))) dir = dir.Parent;
            _root = Path.Combine(dir.FullName, "DarkLegion");
            _texts = OfficialTextCatalog.Parse(File.ReadAllText(Path.Combine(_root, OfficialTextCatalog.RelativePath)));
            CollectionAssert.IsEmpty(_texts.Errors);
        }

        [TearDown]
        public void Clean()
        {
            foreach (string d in _dirs) if (Directory.Exists(d)) Directory.Delete(d, true);
            _dirs.Clear();
        }

        private static readonly (string key, string expected, (string, object)[] args)[] Sentences =
        {
            ("ui.intent.retarget", "대상 변경 예정", null), ("ui.intent.blocked", "차단 예정", null), ("ui.intent.execute_risk", "처형 위험!", null),
            ("ui.intent.traps", "발동 함정 1·3", A("orders", "1·3")), ("ui.intent.can_change", "변경 가능", null),
            ("ui.stat.breakdown", "ATK 6↑ (기본 4, 이번 전투 +2)", A("stat", "ATK", "value", "6↑", "parts", "기본 4, 이번 전투 +2")),
            ("ui.stat.base", "기본 4", A("amount", 4)), ("ui.stat.combat", "이번 전투 +2", A("amount", "+2")), ("ui.stat.timed", "2라운드 효과 −1", A("rounds", 2, "amount", "−1")),
            ("ui.stat.source", "공격 태세 +1", A("name", "공격 태세", "amount", "+1")), ("ui.stat.position", "앞자리 +1", A("amount", "+1")), ("ui.stat.relic", "유물 +1", A("amount", "+1")),
            ("ui.status.rounds", "속박 2라운드", A("status", "속박", "rounds", 2)), ("ui.status.standing", "도발 (전장에 있는 동안)", A("status", "도발")),
            ("ui.status.decays", "화상 3 (라운드마다 1 감소)", A("status", "화상", "amount", 3)), ("ui.status.stays", "중독 3 (줄지 않음)", A("status", "중독", "amount", 3)),
            ("ui.status.more", "+2", A("count", 2)), ("ui.limit.header", "남은 횟수 / 최대 횟수", null),
            ("ui.limit.line", "처치 시 추가 공격: 이번 라운드 1/1", A("trigger", "처치 시", "effect", "추가 공격", "scope", "이번 라운드", "remaining", 1, "max", 1)),
            ("ui.limit.line_to", "직접 공격 후 맞은 적에게 중독: 이번 라운드 0/1", A("trigger", "직접 공격 후", "target", "맞은 적에게", "effect", "중독", "scope", "이번 라운드", "remaining", 0, "max", 1)),
            ("ui.limit.scope.Round", "이번 라운드", null), ("ui.limit.scope.Entity", "이 개체, 전투당", null), ("ui.limit.scope.OriginalCard", "이 카드, 전투당", null),
            ("ui.limit.when.OnSummon", "소환 시", null), ("ui.limit.when.OnSummonOrSelfRevived", "소환·부활 시", null), ("ui.limit.when.OnSelfRevived", "자신이 부활하면", null),
            ("ui.limit.when.AfterDirectAttack", "직접 공격 후", null), ("ui.limit.when.AfterDirectAttackReceived", "직접 공격을 받은 뒤", null), ("ui.limit.when.OnKill", "처치 시", null),
            ("ui.limit.when.PlayerTurnStart", "턴 시작 시", null), ("ui.limit.when.OtherAllyDied", "다른 아군 사망 시", null), ("ui.limit.when.OtherTokenDied", "다른 아군 토큰 사망 시", null),
            ("ui.limit.when.OtherAllySacrificed", "다른 아군 희생 시", null), ("ui.limit.when.OtherAllyEvolved", "다른 아군 진화 시", null), ("ui.limit.when.OtherAllyRevived", "다른 아군 부활 시", null),
            ("ui.limit.when.OtherAllyActualHealed", "다른 아군 회복 시", null), ("ui.limit.when.FusionResultPlaced", "융합 결과 배치 시", null),
            ("ui.limit.effect.Damage", "피해", null), ("ui.limit.effect.CreateToken", "토큰 생성", null), ("ui.limit.effect.AllyAtkAdd", "ATK 증가", null),
            ("ui.limit.effect.ExtraAttack", "추가 공격", null), ("ui.limit.effect.Heal", "회복", null), ("ui.limit.effect.EvolutionOrRevivalBundle", "강화", null),
            ("ui.limit.target.DirectAttackTarget", "맞은 적에게", null), ("ui.limit.target.DirectAttacker", "공격한 적에게", null), ("ui.limit.target.AllEnemyMonsters", "모든 적 몬스터에게", null),
            ("ui.limit.target.EarliestLivingEnemy", "먼저 나온 적에게", null), ("ui.limit.target.EarliestOtherLivingAlly", "먼저 나온 다른 아군에게", null),
            ("ui.limit.target.MostDamagedOtherHealableAllyTieByOrder", "가장 많이 다친 다른 아군에게", null), ("ui.limit.target.OtherLivingAllyMonsters", "다른 모든 아군에게", null),
            ("ui.limit.target.EvolvedAlly", "진화한 아군에게", null), ("ui.limit.target.RevivedAlly", "부활한 아군에게", null), ("ui.limit.target.PlacedFusionResult", "융합 결과에게", null),
            ("ui.zone.node_buffs", "노드 버프", null), ("ui.zone.floor_debuffs", "층 디버프", null), ("ui.zone.none", "노드 버프 없음", A("zone", "노드 버프")),
            ("ui.floor.moved", "1층 완료 → 2층 · 저주받은 숲", A("completed", 1, "next", 2, "name", "저주받은 숲")),
            ("ui.floor.hp", "HP 31/80 → 85/85", A("hp", 31, "max", 80, "hp_after", 85, "max_after", 85))
        };

        private static (string, object)[] A(params object[] pairs) => Enumerable.Range(0, pairs.Length / 2).Select(i => ((string)pairs[2 * i], pairs[2 * i + 1])).ToArray();

        private sealed class Source : IUiTextSource
        {
            public readonly Dictionary<string, string> Rows = new Dictionary<string, string>();
            public bool TryGetTemplate(string key, out string template) => Rows.TryGetValue(key, out template);
        }

        private static string Say(IUiTextSource source, string key, (string, object)[] args, out List<string> log)
        {
            var lines = new List<string>();
            log = lines;
            return new UiTextService(source, new UiMissingTextLog(lines.Add)).Get(key, args ?? new (string, object)[0]);
        }

        [Test]
        public void EveryNewKey_MakesTheAgreedSentence()
        {
            Assert.AreEqual(58, Sentences.Select(s => s.key).Distinct().Count());
            foreach (var (key, expected, args) in Sentences)
            {
                Assert.AreEqual(expected, Say(_texts, key, args, out var log), key);
                CollectionAssert.IsEmpty(log, key);
            }
        }

        /// <summary>인자를 하나라도 빠뜨리거나 이름이 틀리면 문장 대신 [MISSING:키]가 보이고 기록된다.</summary>
        [Test]
        public void AMissingOrWrongArgument_IsVisible()
        {
            int checkedArgs = 0;
            foreach (var (key, _, args) in Sentences.Where(s => s.args != null))
                for (int i = 0; i < args.Length; i++)
                {
                    var less = args.Where((a, n) => n != i).ToArray();
                    Assert.AreEqual("[MISSING:" + key + "]", Say(_texts, key, less, out var log), key + " - " + args[i].Item1);
                    Assert.AreEqual(1, log.Count);
                    var renamed = less.Concat(new[] { (args[i].Item1 + "x", args[i].Item2) }).ToArray();
                    Assert.AreEqual("[MISSING:" + key + "]", Say(_texts, key, renamed, out _), key + " 틀린 이름");
                    checkedArgs++;
                }
            Assert.AreEqual(39, checkedArgs, "인자 수");
        }

        [TestCase("ui.limit.when.Nothing", null, TestName = "없는 키")]
        [TestCase("x.open", "값 {amount", TestName = "닫히지 않은 중괄호")]
        [TestCase("x.close", "값 amount}", TestName = "열리지 않은 중괄호")]
        [TestCase("x.empty", "값 {}", TestName = "이름 없는 인자")]
        [TestCase("x.blank", " ", TestName = "빈 문구")]
        public void ABrokenKeyOrTemplate_IsVisible(string key, string template)
        {
            var source = new Source();
            if (template != null) source.Rows[key] = template;
            Assert.AreEqual("[MISSING:" + key + "]", Say(source, key, A("amount", 1), out var log));
            Assert.AreEqual(1, log.Count);
        }

        /// <summary>화면 코드가 부르는 키는 모두 표에 있고, 표에 더한 키는 모두 화면 코드가 부른다.</summary>
        [Test]
        public void TheScreenCode_AndTheTable_UseTheSameKeys()
        {
            string ui = Path.Combine(_root, "Assets", "_Project", "Scripts", "UI");
            string code = string.Join("\n", Directory.GetFiles(ui, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));
            var used = Regex.Matches(code, "\"(ui\\.(?:intent|stat|status|limit|zone|floor)\\.[A-Za-z_.]*)\"").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.Greater(used.Count, 20);
            foreach (string key in used)
                if (key.EndsWith(".", StringComparison.Ordinal)) Assert.IsTrue(_texts.Keys.Any(k => k.StartsWith(key, StringComparison.Ordinal)), key);
                else Assert.IsTrue(_texts.TryGetTemplate(key, out _), key);
            foreach (string key in Sentences.Select(s => s.key))
                Assert.IsTrue(used.Any(u => u == key || u.EndsWith(".", StringComparison.Ordinal) && key.StartsWith(u, StringComparison.Ordinal)), "안 쓰는 문구: " + key);
            foreach (string written in new[] { "\"차단 예정", "\"처형 위험", "\"대상 변경 예정", "\"발동 함정", "\"변경 가능", "\"이번 전투", "\"앞자리", "라운드마다 1 감소", "줄지 않음", "\"남은 횟수 / 최대 횟수", "층 완료 →" })
                StringAssert.DoesNotContain(written, code, "코드에 박힌 문구");
        }

        // ---------- 저장 ----------

        private static OfficialProductCatalog Catalog => OfficialBattleFixture.Catalog;

        private string NewDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "dl-imp099-x4-" + Guid.NewGuid().ToString("N"));
            _dirs.Add(d);
            return d;
        }

        [Test]
        public void TheContentFingerprint_IsTheSameAsBeforeTheTextsWereAdded()
        {
            Assert.AreEqual(FingerprintBeforeTheTexts, Catalog.ContentFingerprint);
            CollectionAssert.DoesNotContain(SchemaTableNames.All, "Text_ko");
            Assert.AreEqual(16, SchemaTableNames.All.Count);
        }

        /// <summary>같은 지문의 저장은 이어지고, 다른 판본의 저장은 여전히 막히며 파일은 그대로 남는다.</summary>
        [Test]
        public void ARunSave_Restores_AndAnotherEditionIsStillBlocked()
        {
            var profile = MetaSaveDTO.New();
            string dir = NewDir(), file = Path.Combine(dir, OfficialRunCheckpointStore.FileName);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(new OfficialRunCheckpointStore(dir), Catalog, "RUN-099-X4", 99, "NEC", RunStartProfile.FromMeta(profile), out _));
            string saved = File.ReadAllText(file);
            StringAssert.Contains(FingerprintBeforeTheTexts, saved);
            StringAssert.Contains("\"SaveVersion\":4", saved.Replace(" ", ""));
            Assert.AreEqual(3, OfficialProfileSave.CurrentVersion);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(dir), Catalog, out _, out _, out string error), error);

            string other = saved.Replace(FingerprintBeforeTheTexts, new string('0', 64));
            string blocked = NewDir(), copy = Path.Combine(blocked, OfficialRunCheckpointStore.FileName);
            Directory.CreateDirectory(blocked);
            File.WriteAllText(copy, other);
            Assert.AreNotEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(new OfficialRunCheckpointStore(blocked), Catalog, out _, out _, out error));
            StringAssert.Contains("ContentFingerprint", error);
            Assert.AreEqual(other, File.ReadAllText(copy), "막힌 저장은 고치지도 지우지도 않는다");
        }
    }
}
