using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// IMP-092 (#388): 맵과 상점 화면이 공식 카드·유물 설명을 공식 문구 표에서 가져오는지 실제 화면으로 본다.
    /// 문구 서비스만 부르지 않고 화면에 그려진 글자를 읽는다. 저장은 임시 폴더로 격리한다.
    /// </summary>
    [Category("IMP_092")]
    public sealed class Imp092OfficialTextPlayModeTests
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

        GameObject _root;
        Component _view;
        string _saveDirectory;

        [SetUp]
        public void SetUp() => _saveDirectory = System.IO.Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown()
        {
            foreach (var name in new[] { "ShopScreen", "CardPick", "MapCanvas", "ShopCanvas", "CardPickCanvas", "EventSystem" })
            {
                var go = GameObject.Find(name);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            if (System.IO.Directory.Exists(_saveDirectory)) System.IO.Directory.Delete(_saveDirectory, true);
        }

        static Button[] Buttons => UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None);

        static string TextIn(string name)
        {
            var go = GameObject.Find(name);
            Assert.NotNull(go, name);
            return string.Join("\n", go.GetComponentsInChildren<TMP_Text>().Select(t => t.text));
        }

        IEnumerator Press(Func<Button, bool> match, string what)
        {
            var button = Buttons.FirstOrDefault(match);
            Assert.NotNull(button, what + " 버튼이 없습니다");
            Assert.IsTrue(button.interactable, what + " 버튼이 비활성입니다");
            button.onClick.Invoke();
            yield return null;
            yield return null;
        }

        /// <summary>덱에 주어진 카드만 있는 런을 3층 상점 앞에 저장하고 이어하기로 연다.</summary>
        IEnumerator OpenMap(params string[] deck)
        {
            var run = ClassSelectionFlow.StartNewRun("IMP-092", 11, "NEC", MetaSaveDTO.New());
            run.Floor = 3;
            run.StageIndex = 5;
            run.Gold = 500;
            run.Consumables.Add("CON_PURIFY");
            run.Relics.Clear(); // 레거시 시작 유물이 있으면 공식 카탈로그 연결이 거부한다
            run.Deck.Clear();
            foreach (string id in deck) run.AddCard(id);
            Assert.IsTrue(new SaveFileStore(_saveDirectory).SaveRun(RunSave.Capture(run, RunSavePhase.Map)));

            var type = Type.GetType("DarkLegion.UI.RunMapView, Assembly-CSharp");
            _root = new GameObject("RunMap");
            _view = _root.AddComponent(type);
            type.GetProperty("SaveDirectory").SetValue(_view, _saveDirectory);
            yield return null;
            yield return null;
            yield return Press(b => b.name == "ContinueGame", "이어하기");
        }

        IEnumerator OpenShop(params string[] deck)
        {
            yield return OpenMap(deck);
            yield return Press(b => b.GetComponentInChildren<TMP_Text>().text.StartsWith("F3-N6"), "상점 노드");
        }

        /// <summary>
        /// 카드 제거 창을 연다. 제거 목록은 아직 레거시 규칙이 만들어 공식 일반 카드를 건너뛴다 (#243).
        /// 그래서 목록만 바꿔 넣고, 설명은 맵이 상점에 연결한 실제 경로로 그린다. 개체 ID는 순번이다.
        /// </summary>
        IEnumerator OpenRemoval(params string[] ids)
        {
            Stock(new ShopSnapshot
            {
                RemovalsLeft = 1,
                Deck = ids.Select((id, i) => new ShopRemovableCard { InstanceId = i, CardId = id, Price = 80, CanRemove = true }).ToArray()
            });
            yield return null;
            yield return Press(b => b.name == "RemoveCard", "카드 제거");
        }

        IEnumerator AssertPreview(int instanceId, string expected)
        {
            yield return Press(b => b.name == "Card" + instanceId, "카드 " + instanceId);
            Assert.AreEqual(expected, TextIn("Preview"));
        }

        // ---- 카드 설명 (F09). 기대 문장은 공식 데이터를 보고 손으로 적었다. ----

        [UnityTest]
        public IEnumerator ShopRemovalWindow_ShowsOfficialCardTextAndNumbers()
        {
            yield return OpenShop("RD15_C_G07");
            yield return OpenRemoval("RD15_C_G07", "RD15_C_G13", "RD15_C_ELE_TP02", "CUR_001", "NEC_SKL_001");
            yield return AssertPreview(0, "재배치  [스킬 · 비용 2]\n카드 2장 드로우.\n제거 가격 80 골드");
            yield return AssertPreview(1, "불씨 조명  [스킬 · 비용 1]\n지정한 적 하나에게 피해 2. 대상이 생존하면 화상 1 부여.\n제거 가격 80 골드");
            yield return AssertPreview(2, "용암 거수  [몬스터 · 비용 3 · HP 15 ATK 4 DEF 2]\n"
                + "직접 공격을 받은 뒤 자신과 공격한 적이 모두 살아 있으면 그 적에게 화상 3 부여. 라운드당 2회, 전투당 3회. 플레이어 턴 시작 시 자신에게 보호막 4 부여. 전투당 3회. 전투당 횟수는 재소환·부활해도 합산. 전투당 손패에서 1회 직접 사용.\n제거 가격 80 골드");
            yield return AssertPreview(3, "허무  [저주 · 비용 1]\n플레이어에게 저주 피해 1. 보호막 먼저 흡수. 사용 후 소멸.\n제거 가격 80 골드");
            yield return AssertPreview(4, "영혼 추출  [스킬 · 비용 0]\n아군 몬스터 1마리를 지정한다. 이번 턴 해당 몬스터가 사망하면 카드 2장을 드로우한다. 희생으로 죽어도 발동한다.\n제거 가격 80 골드");
        }

        [UnityTest]
        public IEnumerator MapPurifyWindow_ShowsOfficialCurseText()
        {
            yield return OpenMap("CUR_001", "RD15_C_G07");
            var curse = ((RunMapSession)_view.GetType().GetField("_map", Hidden).GetValue(_view)).Run.Deck.First(c => c.CardId == "CUR_001");
            yield return Press(b => b.name == "ConsumableSlot0", "정화의 물");
            yield return Press(b => b.name == "UseConsumable", "사용");
            yield return AssertPreview(curse.InstanceId, "허무  [저주 · 비용 1]\n플레이어에게 저주 피해 1. 보호막 먼저 흡수. 사용 후 소멸.");
        }

        /// <summary>EXEC-03에서 길어진 저주 설명. 실제 정화 창에서 줄 수가 늘지 않아 짧은 저주와 높이가 같다. 칸 높이 자체는 #248이 다룬다.</summary>
        [UnityTest]
        public IEnumerator MapPurifyWindow_CorrectedCurseText_AddsNoLine()
        {
            yield return OpenMap("CUR_005", "RD15_C_G07");
            var curse = ((RunMapSession)_view.GetType().GetField("_map", Hidden).GetValue(_view)).Run.Deck.First(c => c.CardId == "CUR_005");
            yield return Press(b => b.name == "ConsumableSlot0", "정화의 물");
            yield return Press(b => b.name == "UseConsumable", "사용");
            yield return AssertPreview(curse.InstanceId, "망각  [저주 · 비용 1]\n융합 결과 카드를 뺀 손패의 다른 카드 1장을 무작위로 소멸. 소멸할 수 있는 다른 카드가 없으면 사용 불가. 사용 후 소멸.");
            var label = GameObject.Find("Preview").GetComponentInChildren<TMP_Text>();
            label.ForceMeshUpdate();
            float Height(string text) => label.GetPreferredValues(text, label.rectTransform.rect.width, 0f).y;
            Assert.AreEqual(Height("허무  [저주 · 비용 1]\n" + Display().CardDescription("CUR_001")), Height(label.text), 0.01f, "설명이 한 줄을 넘는다");
        }

        [UnityTest]
        public IEnumerator ShopOffer_DescribesEveryOfficialCard()
        {
            yield return OpenShop("RD15_C_G07");
            var ids = Schema().RowsOf(SchemaTableNames.CardDef).ToDictionary(r => r.Str("id"), r => r.Str("displayName"));
            Assert.AreEqual(192, ids.Count);
            foreach (var pair in ids)
            {
                string text = ShowOffer(ShopItemKind.Card, pair.Key);
                StringAssert.StartsWith("카드 · " + pair.Value + "\n[", text, pair.Key);
                StringAssert.Contains("]\n" + Display().CardDescription(pair.Key), text, pair.Key);
                StringAssert.DoesNotContain("[MISSING:", text, pair.Key);
                StringAssert.DoesNotContain("{", text, pair.Key);
            }
            StringAssert.StartsWith("카드 · 재배치\n[스킬 · 비용 2]\n카드 2장 드로우.", ShowOffer(ShopItemKind.Card, "RD15_C_G07"));
        }

        /// <summary>공식 문구가 없으면 화면에 누락 키가 보인다. 이름만 보이거나 기존 설명으로 돌아가지 않는다.</summary>
        [UnityTest]
        public IEnumerator MissingOfficialText_IsVisibleOnScreen()
        {
            yield return OpenShop("RD15_C_G07");
            var data = (GameData)_view.GetType().GetField("_data", Hidden).GetValue(_view);
            _view.GetType().GetField("_display", Hidden).SetValue(_view, new UiDisplayText(Schema(), data, _ => { }));
            yield return OpenRemoval("RD15_C_G07", "CUR_001");
            yield return AssertPreview(0, "재배치  [스킬 · 비용 2]\n[MISSING:card.RD15_C_G07.desc]\n제거 가격 80 골드");
            yield return AssertPreview(1, "허무  [저주 · 비용 1]\n[MISSING:card.CUR_001.desc]\n제거 가격 80 골드");
            StringAssert.Contains("[MISSING:relic.RD17-N04.desc]", ShowOffer(ShopItemKind.Relic, "RD17-N04"));
        }

        // ---- 유물 설명 (F11) ----

        /// <summary>
        /// 상점은 아직 공식 유물을 진열하지 않는다 (#243). 진열할 상품만 바꿔 넣고, 맵이 상점에 연결한 실제 설명 경로로 그린다.
        /// </summary>
        [UnityTest]
        public IEnumerator ShopOffer_DescribesEveryOfficialRelic()
        {
            var expected = new Dictionary<string, string>
            {
                ["RD17-S01"] = "망자의 왕관\n아군이 피해로 사망하거나 희생되면 다음 유료 몬스터 소환 카드의 비용 1 감소(최소 0, 소환 성공 시 소비). 전투당 1회.",
                ["RD17-S02"] = "원소의 핵\n원소 변환 또는 융합에 성공하면 다음 플레이어 턴 크리스탈 +1(화상·원소 강화 제외). 전투당 1회.",
                ["RD17-S03"] = "사냥꾼의 증표\n직접 공격 또는 직접 피해 함정으로 적에게 실제 HP 피해를 주고, 그 적이 최대 HP의 1/3 이하가 되거나 처치되면 카드 1장 드로우 및 뽑은 카드 개체의 비용 1 감소(스킬 피해·반격·상태이상 피해 제외). 전투당 1회.",
                ["RD17-S04"] = "구원의 성서\n아군 회복 또는 부활이 모두 끝난 뒤 HP 결손이 가장 큰 아군의 HP를 4 더 회복하고, 초과 회복량은 보호막으로 전환(모두 만피면 원래 대상 중 먼저 등장한 아군에게 보호막 4). 전투당 1회.",
                ["RD17-N01"] = "뼈 부적\n전투 시작 시 플레이어에게 보호막 4 부여. 전투당 1회.",
                ["RD17-N02"] = "메마른 샘\n비용이 있는 카드를 사용하면 크리스탈 1 돌려받음. 전투당 1회.",
                ["RD17-N03"] = "낡은 지도\n카드를 사용하면 카드 1장 드로우. 전투당 1회. 손패가 가득 차 있으면 드로우하지 않고 횟수도 쓰지 않음.",
                ["RD17-N04"] = "가시 반지\n아군의 직접 공격 기본 피해 +1. 라운드당 1회.",
                ["RD17-N05"] = "철 파편\n카드로 보호막 부여 시 그 수치 +1. 대상이 여럿이면 보호막 수치를 더 늘릴 수 있는 아군 중 가장 먼저 등장한 하나에만 적용. 라운드당 1회. 실제로 늘어나지 않으면 횟수를 쓰지 않음.",
                ["RD17-N06"] = "독안개 병\n아군이 중독 부여 시 그 수치 +1. 전투당 1회.",
                ["RD17-N07"] = "재의 주머니\n아군 몬스터가 피해로 사망하면 카드 1장 드로우. 토큰과 처형 포함, 희생과 융합 제외. 전투당 1회. 손패가 가득 차 있으면 드로우하지 않고 횟수도 쓰지 않음.",
                ["RD17-N08"] = "상점 인장\n상점에서 아직 팔리지 않은 상품을 무료로 새로고침. 방문당 1회.",
                ["RD17-B01"] = "묘지 열쇠\n적의 공격이나 스킬로 플레이어 또는 아군이 받는 피해 -1. 최소 피해 1, 처형과 지속 피해 제외. 전투당 1회.",
                ["RD17-B02"] = "해독 이끼\n중독 피해를 받기 직전, 중독 수치가 가장 큰 아군 몬스터(같으면 먼저 등장한 아군)의 중독 1 제거. 전투당 1회.",
                ["RD17-B03"] = "봉인 주머니\n전투 중 만들어진 허무 카드가 버린 더미에 들어가면 1장 소멸. 런 덱의 저주 제외. 전투당 1회.",
                ["RD17-B04"] = "왕관 파편\n적의 광역 피해를 받기 직전 플레이어에게 보호막 4 부여. 전투당 1회."
            };
            CollectionAssert.AreEquivalent(expected.Keys, Schema().RowsOf(SchemaTableNames.RelicDef).Select(r => r.Str("id")));
            yield return OpenShop("RD15_C_G07");
            foreach (var pair in expected) StringAssert.StartsWith("유물 · " + pair.Value, ShowOffer(ShopItemKind.Relic, pair.Key), pair.Key);
        }

        UiDisplayText Display() => (UiDisplayText)_view.GetType().GetField("_display", Hidden).GetValue(_view);

        ValidatedSchemaCatalog Schema()
        {
            string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "OfficialCatalog"));
            return OfficialProductCatalog.LoadRequired(dir).Raw.Schema;
        }

        /// <summary>열린 상점에 그릴 목록만 바꿔 넣고 다시 그린다. 이름·설명 연결은 맵이 넘긴 그대로다.</summary>
        static void Stock(ShopSnapshot snapshot)
        {
            foreach (var old in UnityEngine.Object.FindObjectsByType<RectTransform>(FindObjectsSortMode.None)
                .Where(t => t.name.StartsWith("Offer") || t.name == "RemoveCard").Select(t => t.gameObject).ToArray())
                UnityEngine.Object.DestroyImmediate(old);
            var shop = GameObject.Find("ShopScreen").GetComponent(Type.GetType("DarkLegion.UI.ShopScreenView, Assembly-CSharp"));
            shop.GetType().GetField("Capture", Hidden).SetValue(shop, (Func<ShopSnapshot>)(() => snapshot));
            shop.GetType().GetMethod("Refresh").Invoke(shop, null);
        }

        /// <summary>상품 하나만 진열하고 그 칸의 글자를 읽는다.</summary>
        static string ShowOffer(ShopItemKind kind, string id)
        {
            Stock(new ShopSnapshot { Offers = new[] { new ShopOfferView { Slot = 0, Kind = kind, Id = id, Price = 1 } } });
            return TextIn("Offer0");
        }
    }
}
