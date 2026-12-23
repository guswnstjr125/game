using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// IMP-050C (#235) 2-B: 제품 화면이 TMP·Noto Sans KR·공식 이름으로 보이는지 본다 (RC-UI06·07).
    /// 타이틀 → 새 게임 → 맵 → F1-N1 전투의 제품 경로를 그대로 쓴다.
    /// </summary>
    [Category("IMP_050C")]
    public sealed class Imp050cProductTextPlayModeTests
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

        GameObject _root;
        Component _view;
        string _saveDirectory;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _saveDirectory = System.IO.Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            var meta = MetaSaveDTO.New();
            meta.TutorialDone = true;
            Assert.IsTrue(new SaveFileStore(_saveDirectory).SaveMeta(meta));
            yield return Open();
        }

        IEnumerator Open()
        {
            var type = Type.GetType("DarkLegion.UI.RunMapView, Assembly-CSharp");
            _root = new GameObject("RunMap");
            _view = _root.AddComponent(type);
            type.GetProperty("SaveDirectory").SetValue(_view, _saveDirectory);
            yield return null;
            yield return null;
        }

        [TearDown]
        public void TearDown()
        {
            Close();
            if (System.IO.Directory.Exists(_saveDirectory)) System.IO.Directory.Delete(_saveDirectory, true);
        }

        void Close()
        {
            foreach (var name in new[] { "BattleScreen", "MapCanvas", "BattleCanvas", "BattleInspectCanvas", "EventScreen", "EventCanvas",
                "RestScreen", "RestCanvas", "ShopScreen", "ShopCanvas", "CardPick", "CardPickCanvas", "EventSystem" })
            {
                var go = GameObject.Find(name);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
        }

        static Button[] Buttons => UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None);
        static TMP_Text[] Labels => UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None);
        static string AllText() => string.Join("\n", Labels.Select(t => t.text));
        static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Hidden).GetValue(target);
        static BattleScreenSession Session(Component battle) => Field<BattleScreenSession>(battle, "_session");
        static ValidatedSchemaCatalog Official(Component view) =>
            ((OfficialProductCatalog)view.GetType().GetProperty("OfficialCatalog").GetValue(view)).Raw.Schema;

        IEnumerator Press(Func<Button, bool> match, string what)
        {
            var button = Buttons.FirstOrDefault(match);
            Assert.NotNull(button, what + " 버튼이 없습니다");
            Assert.IsTrue(button.interactable, what);
            button.onClick.Invoke();
            yield return null;
            yield return null;
        }

        IEnumerator EnterBattle()
        {
            yield return Press(b => b.name == "NewGame", "새 게임");
            yield return Press(b => b.GetComponentInChildren<TMP_Text>().text.StartsWith("F1-N1"), "F1-N1");
            Assert.NotNull(Battle());
        }

        static Component Battle()
        {
            var go = GameObject.Find("BattleScreen");
            return go == null ? null : go.GetComponent(Type.GetType("DarkLegion.UI.BattleScreenView, Assembly-CSharp"));
        }

        /// <summary>보이는 글자가 모두 Noto Sans KR로 그려지고 빠진 글리프가 없다. 표시용 글자는 클릭을 가로채지 않는다.</summary>
        static void AssertProductLabels(string where)
        {
            Assert.IsEmpty(UnityEngine.Object.FindObjectsByType<Text>(FindObjectsInactive.Include, FindObjectsSortMode.None), where + ": 옛 Text가 남았다");
            var labels = Labels.Where(l => !string.IsNullOrWhiteSpace(l.text)).ToArray();
            Assert.IsNotEmpty(labels, where);
            foreach (var label in labels)
            {
                Assert.AreEqual("NotoSansKR-Regular SDF", label.font.name, where + ": " + label.text);
                Assert.IsFalse(label.raycastTarget, where + ": " + label.text);
                label.ForceMeshUpdate();
                for (int i = 0; i < label.textInfo.characterCount; i++)
                {
                    var c = label.textInfo.characterInfo[i];
                    if (char.IsWhiteSpace(c.character)) continue;
                    Assert.IsTrue(c.textElement != null && c.textElement.unicode == c.character && c.fontAsset.name.StartsWith("NotoSansKR-"),
                        where + ": '" + c.character + "' 글리프 누락 — " + label.text);
                }
            }
        }

        [UnityTest]
        public IEnumerator ProductScreens_DrawEveryLabelWithNoto_AcrossTransitionsAndReentry()
        {
            AssertProductLabels("타이틀");
            yield return Press(b => b.name == "NewGame", "새 게임");
            AssertProductLabels("맵");
            yield return Press(b => b.GetComponentInChildren<TMP_Text>().text.StartsWith("F1-N1"), "F1-N1");
            AssertProductLabels("전투");
            Close();
            yield return Open();
            AssertProductLabels("다시 연 타이틀");
            yield return Press(b => b.name == "ContinueGame", "이어하기");
            AssertProductLabels("이어한 화면");
        }

        [UnityTest]
        public IEnumerator ClassSelectAndMetaGrowth_ShowSameOfficialClassNames()
        {
            var official = Official(_view).RowsOf(SchemaTableNames.ClassDef)
                .ToDictionary(r => r.Str("id").Substring("CLASS.".Length), r => r.Str("displayName"));
            yield return Press(b => b.name == "OpenMetaGrowth", "메타 성장");
            StringAssert.StartsWith(official["NEC"] + "\n", LabelIn("MetaUnlock_NEC"));
            foreach (string id in new[] { "ELE", "BEA", "HOL" })
                StringAssert.StartsWith(official[id] + " 클래스\n" + official[id] + " 클래스로 ", LabelIn("MetaUnlock_UNL_CLASS_" + id));
            AssertProductLabels("메타 성장");
            yield return Press(b => b.name == "MetaBack", "메타 성장 닫기");
            yield return Press(b => b.name == "NewGameFive", "5층 모드");
            foreach (var pair in official) StringAssert.StartsWith(pair.Value + "\n", LabelIn("Class_" + pair.Key));
            AssertClassCardsHideCodes();
            AssertProductLabels("클래스 선택");
        }

        /// <summary>클래스 카드는 이름만 보이고 내부 코드는 보이지 않는다. 선택과 저장은 내부 코드로 한다 (EXEC-05 F11).</summary>
        [UnityTest]
        public IEnumerator ClassSelect_HidesClassCodes_KeepsLocks_AndStartsRunWithInternalClassId()
        {
            var store = new SaveFileStore(_saveDirectory);
            var meta = store.LoadMeta();
            meta.UnlockedClasses.AddRange(new[] { "ELE", "NEU" });
            Assert.IsTrue(store.SaveMeta(meta));
            yield return Press(b => b.name == "NewGameFive", "5층 모드");
            AssertClassCardsHideCodes();

            foreach (string id in new[] { "BEA", "HOL", "NEU" })
            {
                var locked = GameObject.Find("Class_" + id);
                Assert.IsFalse(locked.GetComponent<Button>().interactable, id);
                ExecuteEvents.Execute(locked, new PointerEventData(EventSystem.current), ExecuteEvents.pointerClickHandler);
                yield return null;
                Assert.NotNull(GameObject.Find("ClassSelect"), id + " 잠금");
                Assert.IsNull(store.LoadRun(), id + " 잠금");
            }

            yield return Press(b => b.name == "Class_ELE", "원소술사");
            Assert.IsNull(GameObject.Find("ClassSelect"));
            Assert.AreEqual("ELE", Field<RunMapSession>(_view, "_map").Run.StartClass);
            Assert.AreEqual("ELE", store.LoadRun().StartClass);
        }

        static void AssertClassCardsHideCodes()
        {
            var names = new Dictionary<string, string>
                { ["NEC"] = "사령술사", ["ELE"] = "원소술사", ["BEA"] = "야수", ["HOL"] = "성자", ["NEU"] = "무속성" };
            foreach (var pair in names)
            {
                string label = LabelIn("Class_" + pair.Key);
                Assert.AreEqual(pair.Value, label.Split('\n')[0]);
                foreach (string code in names.Keys) StringAssert.DoesNotContain(code, label);
            }
        }

        static string LabelIn(string name)
        {
            var go = GameObject.Find(name);
            Assert.NotNull(go, name);
            return go.GetComponentInChildren<TMP_Text>().text;
        }

        [UnityTest]
        public IEnumerator Battle_ShowsOfficialNames_NotIds()
        {
            yield return EnterBattle();
            var snap = Session(Battle()).Capture();
            var schema = Official(_view);
            var names = schema.RowsOf(SchemaTableNames.CardDef).Concat(schema.RowsOf(SchemaTableNames.EnemyDef))
                .ToDictionary(r => r.Str("id"), r => r.Str("displayName"));
            var ids = snap.Hand.Select(c => c.CardId).Concat(snap.Enemies.Where(e => e.Occupied).Select(e => e.DataId)).Distinct().ToArray();
            Assert.IsNotEmpty(ids);
            string shown = AllText();
            foreach (string id in ids)
            {
                Assert.IsTrue(names.ContainsKey(id), id + "는 공식 콘텐츠여야 한다");
                StringAssert.Contains(names[id], shown);
                StringAssert.DoesNotContain(id, shown);
            }
            StringAssert.DoesNotContain("[MISSING", shown);
        }

        [UnityTest]
        public IEnumerator Battle_ShowsStatusName_FromOfficialText()
        {
            yield return EnterBattle();
            var battle = Battle();
            var enemy = Session(battle).Context.Enemies.First();
            enemy.Statuses.Apply(StatusType.Poison, 3, Session(battle).Context);
            battle.GetType().GetMethod("Refresh", Hidden).Invoke(battle, null);
            yield return null;
            var texts = OfficialTextCatalog.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(Application.dataPath, "..", OfficialTextCatalog.RelativePath)));
            Assert.IsTrue(texts.TryGetTemplate("status.STATUS_POISON.name", out string expected));
            StringAssert.Contains(expected + "3", AllText());
            StringAssert.DoesNotContain("Poison", AllText());
        }

        /// <summary>이름이 빠진 공식 콘텐츠가 있어도 [MISSING:ID]로 보이고 기록은 한 번이며 전투는 이어진다.</summary>
        [UnityTest]
        public IEnumerator MissingOfficialName_IsShownAndRecordedOnce_AndBattleContinues()
        {
            yield return EnterBattle();
            var battle = Battle();
            string id = Session(battle).Capture().Hand[0].CardId;
            var rows = SchemaTableNames.All.ToDictionary(t => t, t => (IReadOnlyList<DataRow>)(t == SchemaTableNames.CardDef
                ? new[] { new DataRow(new Dictionary<string, object> { ["id"] = id, ["displayName"] = "" }) } : new DataRow[0]));
            var records = new List<string>();
            // 실제 카탈로그 검증은 빈 이름을 거부하므로 비공개 생성자로 시험용 행을 만든다.
            var schema = (ValidatedSchemaCatalog)Activator.CreateInstance(typeof(ValidatedSchemaCatalog), Hidden, null,
                new object[] { rows, new Dictionary<StaticContentId, string>() }, null);
            battle.GetType().GetField("Display", Hidden).SetValue(battle,
                new UiDisplayText(schema, Field<GameData>(battle, "_data"), records.Add));
            battle.GetType().GetMethod("Refresh", Hidden).Invoke(battle, null);
            yield return null;
            StringAssert.Contains("[MISSING:" + id + "]", AllText());
            AssertProductLabels("누락 표시");
            int turn = Session(battle).Context.Turn;
            Field<Button>(battle, "_endTurn").onClick.Invoke();
            yield return null;
            Assert.AreEqual(turn + 1, Session(battle).Context.Turn);
            Assert.AreEqual(1, records.Count(r => r.StartsWith("[MISSING:" + id + "] ")));
            Assert.AreEqual(records.Distinct().Count(), records.Count, "같은 누락은 한 번만 기록한다");
        }

        [UnityTest]
        public IEnumerator InitializationError_IsReadable_AndRetryRecovers()
        {
            Close();
            var type = Type.GetType("DarkLegion.UI.RunMapView, Assembly-CSharp");
            _root = new GameObject("RunMap");
            _view = _root.AddComponent(type);
            type.GetProperty("SaveDirectory").SetValue(_view, _saveDirectory);
            type.GetField("OfficialCatalogDirectory").SetValue(_view, System.IO.Path.Combine(_saveDirectory, "new_missing"));
            yield return null;
            yield return null;
            StringAssert.Contains("초기화할 수 없습니다", AllText());
            AssertProductLabels("초기화 오류");
            StringAssert.Contains("new_missing", Field<TMP_Text>(_view, "_errorText").GetParsedText(), "경로의 역슬래시를 줄바꿈으로 바꾸지 않는다");

            type.GetField("OfficialCatalogDirectory").SetValue(_view, null);
            yield return Press(b => b.GetComponentInChildren<TMP_Text>().text == "다시 시도", "다시 시도");
            Assert.NotNull(Buttons.FirstOrDefault(b => b.name == "NewGame"));
            AssertProductLabels("복구한 타이틀");
        }
    }
}
