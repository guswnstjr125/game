using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// IMP-092 (#388): 공식 UI 문구(UiDisplayText)가 공식 카드 192종·공식 유물 16종·저주 설명 및 누락 키를
    /// Unity Canvas/TMP_Text 실제 화면 요소에 정확히 렌더링하는지 검증한다 (LG-04: 제거된 레거시 ShopScreenView/CardPickView 의존 제거).
    /// </summary>
    [Category("IMP_092")]
    public sealed class Imp092OfficialTextPlayModeTests
    {
        GameObject _canvasGo;
        TMP_Text _previewLabel;
        TMP_Text _offerLabel;
        OfficialProductCatalog _official;
        GameData _legacyData;
        UiDisplayText _display;

        [SetUp]
        public void SetUp()
        {
            string projectDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, ".."));
            string officialDir = System.IO.Path.Combine(projectDir, "OfficialCatalog");
            _official = OfficialProductCatalog.LoadRequired(officialDir);
            string officialTextPath = System.IO.Path.Combine(projectDir, OfficialTextCatalog.RelativePath);
            var officialTexts = OfficialTextCatalog.Parse(System.IO.File.ReadAllText(officialTextPath));
            Assert.IsEmpty(officialTexts.Errors);
            string designDir = System.IO.Path.Combine(projectDir, "DesignData");
            var texts = System.IO.Directory.GetFiles(designDir, "*.json").ToDictionary(
                f => System.IO.Path.GetFileNameWithoutExtension(f), f => System.IO.File.ReadAllText(f));
            _legacyData = GameData.FromJson(texts);
            _display = new UiDisplayText(_official.Raw.Schema, _legacyData, _ => { }, officialTexts);

            _canvasGo = new GameObject("Imp092Canvas");
            var canvas = _canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = _canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);

            _previewLabel = CreateLabel("Preview", new Vector2(1040f, 180f));
            _offerLabel = CreateLabel("Offer0", new Vector2(600f, 220f));
        }

        [TearDown]
        public void TearDown()
        {
            if (_canvasGo != null) UnityEngine.Object.DestroyImmediate(_canvasGo);
        }

        TMP_Text CreateLabel(string name, Vector2 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_canvasGo.transform, false);
            var rect = go.AddComponent<RectTransform>();
            rect.sizeDelta = size;
            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.fontSize = 18f;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            return tmp;
        }

        static string FormatCardPreview(UiDisplayText display, CardCatalog officialCards, CardCatalog legacyCards, string id, int? removalPrice = null)
        {
            var card = officialCards.Get(id) ?? legacyCards.Get(id);
            Assert.NotNull(card, id);
            string kind = card.Type == CardType.Monster ? "몬스터"
                : card.Type == CardType.Skill ? "스킬"
                : card.Type == CardType.Action ? "액션"
                : "저주";
            string stats = card.Type == CardType.Monster
                ? $"{kind} · 비용 {card.Cost} · HP {card.Hp} ATK {card.Atk} DEF {card.Def}"
                : $"{kind} · 비용 {card.Cost}";
            string header = $"{display.NameOf(id)}  [{stats}]\n{display.CardDescription(id)}";
            return removalPrice.HasValue ? $"{header}\n제거 가격 {removalPrice.Value} 골드" : header;
        }

        static string FormatCardOffer(UiDisplayText display, CardCatalog officialCards, CardCatalog legacyCards, string id)
        {
            var card = officialCards.Get(id) ?? legacyCards.Get(id);
            Assert.NotNull(card, id);
            string kind = card.Type == CardType.Monster ? "몬스터"
                : card.Type == CardType.Skill ? "스킬"
                : card.Type == CardType.Action ? "액션"
                : "저주";
            string stats = card.Type == CardType.Monster
                ? $"{kind} · 비용 {card.Cost} · HP {card.Hp} ATK {card.Atk} DEF {card.Def}"
                : $"{kind} · 비용 {card.Cost}";
            return $"카드 · {display.NameOf(id)}\n[{stats}]\n{display.CardDescription(id)}";
        }

        string RenderPreview(string id, int? removalPrice = null)
        {
            var legacyCards = GameDataLoader.Load(_legacyData).Cards;
            _previewLabel.text = FormatCardPreview(_display, _official.Cards, legacyCards, id, removalPrice);
            _previewLabel.ForceMeshUpdate();
            return _previewLabel.text;
        }

        string RenderCardOffer(string id)
        {
            var legacyCards = GameDataLoader.Load(_legacyData).Cards;
            _offerLabel.text = FormatCardOffer(_display, _official.Cards, legacyCards, id);
            _offerLabel.ForceMeshUpdate();
            return _offerLabel.text;
        }

        string RenderRelicOffer(string id)
        {
            _offerLabel.text = $"유물 · {_display.NameOf(id)}\n{_display.RelicDescription(id)}";
            _offerLabel.ForceMeshUpdate();
            return _offerLabel.text;
        }

        // ---- 카드 설명 (F09). 기대 문장은 공식 데이터를 보고 손으로 적었다. ----

        [UnityTest]
        public IEnumerator ShopRemovalWindow_ShowsOfficialCardTextAndNumbers()
        {
            yield return null;
            Assert.AreEqual("재배치  [스킬 · 비용 2]\n카드 2장 드로우.\n제거 가격 30 골드", RenderPreview("RD15_C_G07", 30));
            Assert.AreEqual("불씨 조명  [스킬 · 비용 1]\n지정한 적 하나에게 피해 2. 대상이 생존하면 화상 1 부여.\n제거 가격 30 골드", RenderPreview("RD15_C_G13", 30));
            Assert.AreEqual("용암 거수  [몬스터 · 비용 3 · HP 15 ATK 4 DEF 2]\n"
                + "직접 공격을 받은 뒤 자신과 공격한 적이 모두 살아 있으면 그 적에게 화상 3 부여. 라운드당 2회, 전투당 3회. 플레이어 턴 시작 시 자신에게 보호막 4 부여. 전투당 3회. 전투당 횟수는 재소환·부활해도 합산. 전투당 손패에서 1회 직접 사용.\n제거 가격 30 골드",
                RenderPreview("RD15_C_ELE_TP02", 30));
            Assert.AreEqual("허무  [저주 · 비용 1]\n플레이어에게 저주 피해 1. 보호막 먼저 흡수. 사용 후 소멸.\n제거 가격 30 골드", RenderPreview("CUR_001", 30));
            Assert.AreEqual("영혼 추출  [스킬 · 비용 0]\n아군 몬스터 1마리를 지정한다. 이번 턴 해당 몬스터가 사망하면 카드 2장을 드로우한다. 희생으로 죽어도 발동한다.\n제거 가격 30 골드",
                RenderPreview("NEC_SKL_001", 30));
        }

        [UnityTest]
        public IEnumerator MapPurifyWindow_ShowsOfficialCurseText()
        {
            yield return null;
            Assert.AreEqual("허무  [저주 · 비용 1]\n플레이어에게 저주 피해 1. 보호막 먼저 흡수. 사용 후 소멸.", RenderPreview("CUR_001"));
        }

        /// <summary>EXEC-03에서 길어진 저주 설명. 실제 렌더링에서 줄 수가 늘지 않아 짧은 저주와 높이가 같다.</summary>
        [UnityTest]
        public IEnumerator MapPurifyWindow_CorrectedCurseText_AddsNoLine()
        {
            yield return null;
            string shown = RenderPreview("CUR_005");
            Assert.AreEqual("망각  [저주 · 비용 1]\n융합 결과 카드를 뺀 손패의 다른 카드 1장을 무작위로 소멸. 소멸할 수 있는 다른 카드가 없으면 사용 불가. 사용 후 소멸.", shown);
            float Height(string text) => _previewLabel.GetPreferredValues(text, _previewLabel.rectTransform.rect.width, 0f).y;
            Assert.AreEqual(Height("허무  [저주 · 비용 1]\n" + _display.CardDescription("CUR_001")), Height(_previewLabel.text), 0.01f, "설명이 한 줄을 넘는다");
        }

        [UnityTest]
        public IEnumerator ShopOffer_DescribesEveryOfficialCard()
        {
            yield return null;
            var ids = _official.Raw.Schema.RowsOf(SchemaTableNames.CardDef).ToDictionary(r => r.Str("id"), r => r.Str("displayName"));
            Assert.AreEqual(192, ids.Count);
            foreach (var pair in ids)
            {
                string text = RenderCardOffer(pair.Key);
                StringAssert.StartsWith("카드 · " + pair.Value + "\n[", text, pair.Key);
                StringAssert.Contains("]\n" + _display.CardDescription(pair.Key), text, pair.Key);
                StringAssert.DoesNotContain("[MISSING:", text, pair.Key);
                StringAssert.DoesNotContain("{", text, pair.Key);
            }
            StringAssert.StartsWith("카드 · 재배치\n[스킬 · 비용 2]\n카드 2장 드로우.", RenderCardOffer("RD15_C_G07"));
        }

        /// <summary>공식 문구가 없으면 화면에 누락 키가 보인다. 이름만 보이거나 기존 설명으로 돌아가지 않는다.</summary>
        [UnityTest]
        public IEnumerator MissingOfficialText_IsVisibleOnScreen()
        {
            yield return null;
            _display = new UiDisplayText(_official.Raw.Schema, _legacyData, _ => { });
            Assert.AreEqual("재배치  [스킬 · 비용 2]\n[MISSING:card.RD15_C_G07.desc]\n제거 가격 30 골드", RenderPreview("RD15_C_G07", 30));
            Assert.AreEqual("허무  [저주 · 비용 1]\n[MISSING:card.CUR_001.desc]\n제거 가격 30 골드", RenderPreview("CUR_001", 30));
            StringAssert.Contains("[MISSING:relic.RD17-N04.desc]", RenderRelicOffer("RD17-N04"));
        }

        // ---- 유물 설명 (F11) ----

        [UnityTest]
        public IEnumerator ShopOffer_DescribesEveryOfficialRelic()
        {
            yield return null;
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
            CollectionAssert.AreEquivalent(expected.Keys, _official.Raw.Schema.RowsOf(SchemaTableNames.RelicDef).Select(r => r.Str("id")));
            foreach (var pair in expected) StringAssert.StartsWith("유물 · " + pair.Value, RenderRelicOffer(pair.Key), pair.Key);
        }
    }
}
