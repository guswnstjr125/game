using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>IMP-099 EXEC-03 전투 화면 (RD-20 §6.2·§9.1·§10.1·§13): 능력치 보정, 예고 대상, 상태 +N, 유물·버프 줄, 특성 한도.</summary>
    [Category("IMP_099")]
    public sealed class Imp099Exec03BattlePlayModeTests : OfficialBattlePlayModeBase
    {
        Dictionary<string, (string Title, string Body)> Tips()
        {
            var tips = new Dictionary<string, (string Title, string Body)>();
            Action<GameObject, string, string> record = (target, title, body) => tips[target.name] = (title, body);
            _view.GetType().GetField("Tip", Hidden).SetValue(_view, record);
            Redraw();
            return tips;
        }

        static TMP_Text Label(string box, string label) => Rect(box).GetComponentsInChildren<TMP_Text>().Single(t => t.name == label);

        IEnumerator Detail(string box, Action<string> check)
        {
            yield return null; // 새로 그린 칸은 다음 프레임부터 레이캐스트를 받는다.
            yield return Click(box, PointerEventData.InputButton.Right);
            check(Field<TMP_Text>("_modalText").text);
            yield return Tap(UnityEngine.InputSystem.Key.Escape);
        }

        RuntimeMonster Ally(string cardId = "RD15_C_NEC_NM01", SlotPosition at = SlotPosition.Front, int id = 9001)
        {
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(Ctx, new CardPlay { Card = Give(cardId, id), Position = at }), cardId);
            Redraw();
            return Ctx.Allies.Last();
        }

        void Judge(Action<BattleContext> body) { Ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), body); Redraw(); }

        // ---------- B-02 ----------

        [UnityTest]
        public IEnumerator B02_AllyEnemyAndBoss_MarkRaisedAndLoweredStats_InSlotTipAndDetail()
        {
            yield return Open("ENC.F1.B1");
            var ally = Ally();
            int atk = Ctx.Cards.Get("RD15_C_NEC_NM01").Atk, def = Ctx.Cards.Get("RD15_C_NEC_NM01").Def;
            var tips = Tips();
            Assert.AreEqual("ATK " + atk + " DEF " + def, Label("Ally_1", "Stats").text, "기본값이면 기호가 없다");
            Assert.IsFalse(tips.TryGetValue("Ally_1", out var none) && none.Body.Contains("ATK"), "보정이 없으면 내역도 없다");

            Judge(c => c.TryModifyAttack(ally, -1));
            Assert.AreEqual("ATK " + (atk - 1) + "↓ DEF " + def, Label("Ally_1", "Stats").text);
            StringAssert.Contains("ATK " + (atk - 1) + "↓ (기본 " + atk + ", 이번 전투 −1)", Tips()["Ally_1"].Body);
            Judge(c => c.TryModifyAttack(ally, 1));
            Assert.AreEqual("ATK " + atk + " DEF " + def, Label("Ally_1", "Stats").text, "기본값으로 돌아오면 기호가 없다");

            Assert.IsTrue(Ctx.TryApplyTimedAttackBuff(ally, "EFF.A", 8, 2));
            tips = Tips();
            Assert.AreEqual("ATK " + (atk + 8) + "↑ DEF " + def, Label("Ally_1", "Stats").text);
            string line = "ATK " + (atk + 8) + "↑ (기본 " + atk + ", 2라운드 효과 +8)";
            StringAssert.Contains(line, tips["Ally_1"].Body);
            yield return Detail("Ally_1", text => StringAssert.Contains(line, text));

            foreach (string bossBox in new[] { "Boss", "Enemy_1" })
            {
                string unitId = bossBox == "Boss" ? Snap.Boss.UnitId : Snap.Enemies.First(e => e.Occupied).UnitId;
                var boss = Ctx.Enemies.Single(e => e.UnitId == unitId);
                int bossAtk = (int)boss.Attack.BaseValue, bossDef = (int)boss.Defense.BaseValue;
                typeof(RuntimeEnemy).GetMethod("Fortify", Hidden).Invoke(boss, new object[] { 2, 3 });
                tips = Tips();
                int shownDef = boss.EffectiveDefense;
                Assert.AreEqual("ATK " + bossAtk + " DEF " + shownDef + "↑", Label(bossBox, "Stats").text);
                StringAssert.Contains("DEF " + shownDef + "↑ (기본 " + bossDef + ", 이번 전투 +2", tips[bossBox].Body);
            }
            AssertTextFits();
        }

        [UnityTest]
        public IEnumerator B02_ArrowIsColouredAndReadable_AndTheNumberStaysLarge()
        {
            yield return Open("ENC.F1.N3");
            var ally = Ally();
            Assert.IsTrue(Ctx.TryApplyTimedAttackBuff(ally, "EFF.A", 17, 2));
            Assert.AreEqual(true, typeof(BattleContext).GetMethod("TryApplyTimedDefenseBuff", Hidden).Invoke(Ctx, new object[] { ally, "EFF.B", 11, 2 }));
            Redraw();
            var label = Label("Ally_1", "Stats");
            label.ForceMeshUpdate();
            var chars = label.textInfo.characterInfo.Take(label.textInfo.characterCount).ToArray();
            Assert.AreEqual(1, label.textInfo.lineCount);
            Assert.AreEqual(2, chars.Count(c => c.character == '↑'));
            foreach (var arrow in chars.Where(c => c.character == '↑')) Assert.AreNotEqual((Color32)label.color, arrow.color, "↑ 색");
            foreach (var digit in chars.Take(6).Where(c => char.IsDigit(c.character))) Assert.AreEqual(28f, digit.pointSize, 0.1f, "ATK 크기");
            AssertTextFits();
        }

        // ---------- B-03 ----------

        [UnityTest]
        public IEnumerator B03_InvalidTarget_IsNotNamedOrLinked_UntilTheNewIntent()
        {
            yield return Open("ENC.F1.N1");
            var ally = Ally();
            Ctx.Player.Statuses.Apply(StatusType.Shield, 99, Ctx);
            ally.Statuses.Apply(StatusType.Shield, 99, Ctx);
            Assert.IsTrue(Session.TryEndTurn());
            ally.Statuses.Apply(StatusType.Shield, 99, Ctx);
            Redraw();
            var intent = Snap.Enemies[0].IntentInfo;
            Assert.AreEqual((ally.UnitId, false), (intent.TargetUnitId, intent.WillRetarget), "전제: 아군을 예고");
            yield return HoverEnemy();
            Assert.AreEqual(Rect("Ally_1").position.x, Rect("LinkTarget").position.x, 1f, "유효한 대상은 잇는다");

            // 살아 있는 다른 아군이 도발하면 예고한 아군은 더 이상 대상이 아니다.
            var taunter = Ally("RD15_C_NEC_NM03", SlotPosition.Middle, 9002);
            taunter.Statuses.Apply(StatusType.Taunt, 1, Ctx);
            Redraw();
            intent = Snap.Enemies[0].IntentInfo;
            Assert.IsTrue(intent.WillRetarget && !ally.IsDead, "전제: 살아 있는 무효 대상");
            StringAssert.DoesNotContain("→", TextOf("Intent_1"));
            StringAssert.Contains("대상 변경 예정", TextOf("Enemy_1"));
            yield return HoverEnemy();
            Assert.IsFalse(Exists("Link") || Exists("LinkTarget"), "무효 대상에 선이 없다");

            // 예고를 실행하고 새 대상을 고르면 다시 잇는다.
            taunter.Statuses.Apply(StatusType.Shield, 99, Ctx);
            Assert.IsTrue(Session.TryEndTurn());
            Redraw();
            intent = Snap.Enemies[0].IntentInfo;
            Assert.AreEqual((taunter.UnitId, false), (intent.TargetUnitId, intent.WillRetarget), "전제: 새 대상");
            StringAssert.Contains("→", TextOf("Intent_1"));
            yield return HoverEnemy();
            Assert.AreEqual(Rect("Ally_2").position.x, Rect("LinkTarget").position.x, 1f);
        }

        [UnityTest]
        public IEnumerator B03_DeadTarget_LeavesNoLink_AndTrapsStillShow()
        {
            yield return Open("ENC.F1.N1");
            var ally = Ally();
            Ctx.Player.Statuses.Apply(StatusType.Shield, 99, Ctx);
            Assert.IsTrue(Session.TryEndTurn());
            Assert.AreEqual(ally.UnitId, Snap.Enemies[0].IntentInfo.TargetUnitId, "전제");
            Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = ally, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }));
            Assert.IsTrue(Snap.Enemies[0].IntentInfo.WillRetarget);
            StringAssert.DoesNotContain("→", TextOf("Intent_1"));
            yield return HoverEnemy();
            Assert.IsFalse(Exists("Link"));
        }

        IEnumerator HoverEnemy()
        {
            yield return null;
            var rect = Rect("Enemy_1");
            ExecuteEvents.ExecuteHierarchy(Hit(At(rect)), new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);
            yield return null;
        }

        // ---------- U-01 ----------

        static readonly StatusType[] Types = { StatusType.Burn, StatusType.Poison, StatusType.Weak, StatusType.Vulnerable, StatusType.Taunt, StatusType.Bind, StatusType.Stun };

        [UnityTest]
        public IEnumerator U01_EveryUnit_ShowsFourStatusesAndTheExactRest_AndAllOfThemInTheTip()
        {
            yield return Open("ENC.F1.B1");
            var ally = Ally();
            foreach (var (box, unit) in new (string, RuntimeUnit)[] { ("Player", Ctx.Player), ("Ally_1", ally), ("Boss", Ctx.Enemies.Single(e => e.UnitId == Snap.Boss.UnitId)) })
            {
                Assert.AreEqual("", Label(box, "Statuses").text, box + " 0개");
                for (int count = 1; count <= Types.Length; count++)
                {
                    unit.Statuses.Apply(Types[count - 1], 12, Ctx);
                    var tips = Tips();
                    var all = box == "Player" ? Snap.PlayerStatuses : (box == "Ally_1" ? Snap.Allies.Single(a => a.Occupied) : Snap.Boss).Statuses;
                    if (all.Length < count) { Assert.AreEqual("Boss", box, "보스는 기절하지 않는다"); continue; }
                    var label = Label(box, "Statuses");
                    int shown = all.Count(s => label.text.Contains(NameOf(s)));
                    Assert.AreEqual(Math.Min(all.Length, 4), shown, box + " " + count + "개: " + label.text);
                    string more = System.Text.RegularExpressions.Regex.Match(label.text, @"\+(\d+)").Groups[1].Value;
                    Assert.AreEqual(all.Length > 4 ? (all.Length - 4).ToString() : "", more, box + " " + count + "개: " + label.text);
                    label.ForceMeshUpdate();
                    Assert.IsFalse(label.isTextTruncated, box + " 줄임표: " + label.text);
                    Assert.LessOrEqual(label.textInfo.lineCount, 2, label.text);
                    foreach (var status in all)
                    {
                        StringAssert.Contains(NameOf(status), tips[box].Body);
                        if (status.Amount > 0) StringAssert.Contains(NameOf(status) + " " + status.Amount, tips[box].Body);
                    }
                    StringAssert.DoesNotContain("[MISSING", tips[box].Body);
                }
                AssertTextFits();
                if (box != "Player") yield return Detail(box, text => { foreach (var s in Types.Take(4)) StringAssert.Contains("12", text); });
            }
        }

        static string NameOf(StatusView s) => s.OfficialId == StatusView.OfficialIdOf(StatusType.Burn) ? "화상" : s.OfficialId == StatusView.OfficialIdOf(StatusType.Poison) ? "중독"
            : s.OfficialId == StatusView.OfficialIdOf(StatusType.Weak) ? "약화" : s.OfficialId == StatusView.OfficialIdOf(StatusType.Vulnerable) ? "취약"
            : s.OfficialId == StatusView.OfficialIdOf(StatusType.Bind) ? "속박" : s.OfficialId == StatusView.OfficialIdOf(StatusType.Stun) ? "기절" : "방어형 도발";

        // ---------- U-02·03 ----------

        [UnityTest]
        public IEnumerator U02_ThirteenRelicsAndFullBuffs_KeepTheirText_AndEveryChipIsReachedByTheWheel()
        {
            yield return Open("ENC.F1.N3");
            Session.Run.Relics.AddRange(Imp109BattleDisplayPlayModeTests.NormalAndBoss);
            foreach (var id in new[] { "NB.ALLY_ATK", "NB.PLAYER_SHIELD", "NB.FIRST_CRYSTAL" })
                Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(Session.Run, id, new BattleRandom(3), out _, out _), id);
            Session.Run.StageIndex++;
            Ctx.AttachRunPersistentEffects(Session.Run);
            Assert.AreEqual(3, Snap.NodeBuffs.Count(), "전제");
            Redraw();
            yield return null;
            AssertTextFits();
            var relics = Rect("RelicZone").GetComponent<ScrollRect>();
            Assert.IsNull(Rect("BuffZone").Find("Content/Relic_RD17-S01"));
            var chips = relics.content.Cast<RectTransform>().ToArray();
            CollectionAssert.AreEqual(Session.Run.Relics.Select(r => "Relic_" + r), chips.Select(c => c.name), "획득 순서");
            Assert.IsFalse(ScreenWheel.Inside(chips.Last(), relics.viewport), "전제: 넘친다");
            foreach (var chip in chips.Concat(Rect("BuffZone").GetComponent<ScrollRect>().content.Cast<RectTransform>()))
            {
                ScreenWheel.Reveal(chip);
                Assert.AreEqual(chip.name, HoverName(chip), chip.name + "에 마우스가 닿는다");
                var text = chip.GetComponentInChildren<TMP_Text>();
                text.ForceMeshUpdate();
                Assert.AreEqual((1, false), (text.textInfo.lineCount, text.isTextTruncated), text.text);
            }
            foreach (string used in new[] { "1/1", "노드" }) Assert.IsTrue(UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None).Any(t => t.name == "Text" && t.text.Contains(used)), used);

            // 다시 그려도 보던 자리에 머문다.
            yield return null;
            float at = relics.content.anchoredPosition.x;
            Assert.Less(at, -1f);
            Redraw();
            yield return null;
            Assert.AreEqual(at, Rect("RelicZone").GetComponent<ScrollRect>().content.anchoredPosition.x, 0.5f);
        }

        static string HoverName(RectTransform rect)
        {
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = ScreenWheel.WorldRect(rect).center }, hits);
            return hits.Count == 0 ? null : hits[0].gameObject.name;
        }

        // ---------- U-05 ----------

        [UnityTest]
        public IEnumerator U05_LimitedTraits_ShowRemainingAndMax_FromFullToExhausted()
        {
            yield return Open("ENC.F1.N3");
            Ctx.Player.Statuses.Apply(StatusType.Shield, 999, Ctx);
            var golem = Ally("RD15_C_G26");
            var other = Ally("RD15_C_NEC_NM01", SlotPosition.Middle, 9002); // G26은 다른 아군이 있어야 발동한다.
            for (int left = 2; left >= 0; left--)
            {
                string line = "이 카드, 전투당 " + left + "/2";
                StringAssert.Contains(line, Tips()["Ally_1"].Body);
                yield return Detail("Ally_1", text => { StringAssert.Contains("남은 횟수 / 최대 횟수", text); StringAssert.Contains(line, text); });
                golem.Statuses.Apply(StatusType.Shield, 999, Ctx);
                other.Statuses.Apply(StatusType.Shield, 999, Ctx);
                Ctx.Player.Statuses.Apply(StatusType.Shield, 999, Ctx);
                Assert.IsTrue(Session.TryEndTurn());
            }
            StringAssert.Contains("이 카드, 전투당 0/2", Tips()["Ally_1"].Body);
        }

        [UnityTest]
        public IEnumerator U05_EveryOfficialLimitedTrait_SaysItsConditionTargetEffectAndUnit()
        {
            yield return Open("ENC.F1.N3");
            var list = _view.GetType().GetMethod("LimitList", Hidden);
            var limitsOf = typeof(BattleContext).Assembly.GetType("DarkLegion.Core.OfficialMonsterTraitRuntime").GetMethod("LimitsOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            var seen = new List<string>();
            // 카드로 나오는 몬스터 전부와, 카드가 없는 역병 해골 토큰.
            foreach (string card in Catalog.MonsterIdToRuntimeCardId.Values.Distinct().Append("RD15_M_NEC_TK03"))
            {
                var m = card == "RD15_M_NEC_TK03" ? Token(card) : MonsterFactory.FromCard(Ctx, Ctx.Cards.Get(card), null);
                var slot = new SlotView { TraitLimits = (IReadOnlyList<TraitLimitView>)limitsOf.Invoke(null, new object[] { Ctx, m }) };
                string text = (string)list.Invoke(_view, new object[] { slot });
                TestContext.WriteLine(card + "\n" + text);
                Assert.AreEqual(string.Join("\n", slot.TraitLimits.Select(Imp099ScreenContract.LimitLine)), text, card);
                seen.AddRange(slot.TraitLimits.Select(l => l.EffectId));
            }
            CollectionAssert.AreEquivalent(Imp099ScreenContract.TraitWords.Keys, seen.Distinct(), "표에 있는 특성이 모두, 그것만 보인다");
        }

        RuntimeMonster Token(string id)
        {
            Func<string, string, DataRow> row = (table, rowId) => Catalog.Raw.Schema.RowsOf(table).Single(r => r.Str("id") == rowId);
            var token = OfficialTokenDefinition.FromRow(row(SchemaTableNames.AllyMonsterDef, id), row);
            return (RuntimeMonster)typeof(OfficialTokenDefinition).GetMethod("Create", Hidden).Invoke(token, new object[] { Ctx });
        }

        [UnityTest]
        public IEnumerator UntouchedAlly_WithoutLimits_HasNoTip()
        {
            yield return Open("ENC.F1.N3");
            Ally();
            var tips = Tips();
            Assert.IsFalse(tips.ContainsKey("Ally_1"), "계약에 없는 특성 전문은 싣지 않는다");
        }
    }

    /// <summary>IMP-099 EXEC-03 런 화면: 유물·버프·디버프 구역과 층 이동.</summary>
    [Category("IMP_099")]
    public sealed class Imp099Exec03RunPlayModeTests : RunScreenPlayModeBase
    {
        static RectTransform Find(string name) => UnityEngine.Object.FindObjectsByType<RectTransform>(FindObjectsSortMode.None).Single(r => r.name == name);

        [UnityTest]
        public IEnumerator U03_MapAndResult_SplitRelicsBuffsAndDebuffs_AndReachTheLastRelic()
        {
            yield return StartRun();
            Assert.IsTrue(HasText("노드 버프 없음") && HasText("층 디버프 없음"));
            Run.Relics.AddRange(Imp109BattleDisplayPlayModeTests.NormalAndBoss);
            foreach (var id in new[] { "NB.ALLY_ATK", "NB.PLAYER_SHIELD", "NB.FIRST_CRYSTAL", "NB.ALLY_ATK", "NB.PLAYER_SHIELD", "NB.FIRST_CRYSTAL" })
                Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(Run, id, new BattleRandom(3), out _, out _), id);
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(Run, SchemaInvariants.CrusadePressureId, "TEST", out _, out var why), why.ToString());
            Redraw();
            yield return null;
            AssertTextFits();
            foreach (var (row, prefix) in new[] { ("Row유물", "Relic_"), ("Row노드 버프", "Buff_"), ("Row층 디버프", "Debuff_") })
            {
                var chips = Find(row).GetComponent<ScrollRect>().content.Cast<RectTransform>().ToArray();
                Assert.IsNotEmpty(chips, row);
                foreach (var chip in chips)
                {
                    StringAssert.StartsWith(prefix, chip.name);
                    ScreenWheel.Reveal(chip);
                    var hits = new List<RaycastResult>();
                    EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = ScreenWheel.WorldRect(chip).center }, hits);
                    Assert.AreEqual(chip.name, ExecuteEvents.GetEventHandler<IPointerEnterHandler>(hits[0].gameObject).name);
                }
            }
            CollectionAssert.AreEqual(Run.Relics.Select(r => "Relic_" + r), Find("Row유물").GetComponent<ScrollRect>().content.Cast<Transform>().Select(c => c.name));
        }

        [UnityTest]
        public IEnumerator U03_KeyboardFocus_BringsAHiddenRelicIntoView()
        {
            yield return StartRun();
            Run.Relics.AddRange(Imp109BattleDisplayPlayModeTests.NormalAndBoss);
            Redraw();
            yield return null;
            var row = Find("Row유물").GetComponent<ScrollRect>();
            var last = (RectTransform)row.content.GetChild(row.content.childCount - 1);
            Assert.IsFalse(ScreenWheel.Inside(last, row.viewport), "전제");
            EventSystem.current.SetSelectedGameObject(last.gameObject);
            Assert.IsTrue(ScreenWheel.Inside(last, row.viewport));
        }

        [UnityTest]
        public IEnumerator U07_FloorMove_ShowsBothFloors_AndBothHpWithMax()
        {
            yield return StartRun();
            for (int guard = 0; guard < 40 && !(View.Run.Node == 9 && View.Screen == RunScreen.Reward); guard++) Advance();
            Run.CurrentHp = 23;
            int max = Run.MaxHp;
            yield return null;
            Assert.IsTrue(Session.ConfirmReward(null));
            Redraw();
            yield return null;
            string all = string.Join("\n", Find("FloorMove").GetComponentsInChildren<TMP_Text>().Select(t => t.text));
            StringAssert.Contains("1층 완료 → 2층 · 타락한 숲", all);
            StringAssert.Contains("HP 23/" + max + " → " + View.Run.Hp + "/" + View.Run.MaxHp, all);
            Assert.Greater(View.Run.Hp, 23, "전제: 회복이 있다");
            AssertTextFits();
        }

        /// <summary>
        /// 이전 층에만 걸린 최대 HP 변화(`RD-11` F02)는 층을 옮길 때 사라진다: 떠난 층은 바뀐 최대 HP, 새 층은 본래 최대 HP를 보인다.
        /// 영구 변화 −8(악마 계약 사건)은 그대로 이어진다. 기본 80 → 72, 임시 +15면 87 → 72, 임시 −10이면 62 → 72.
        /// </summary>
        [UnityTest]
        public IEnumerator U07_FloorMove_ShowsADifferentMaxHp_BeforeAndAfter([Values(15, -10)] int temporary)
        {
            yield return StartRun();
            for (int guard = 0; guard < 40 && !(View.Run.Node == 9 && View.Screen == RunScreen.Reward); guard++) Advance();
            Assert.AreEqual(80, Run.MaxHp, "전제: 기본 최대 HP");
            RunProgression.ApplyPermanentMaxHpDelta(Run, -8);
            Assert.IsTrue(RunProgression.TryAddTemporaryMaxHpModifier(Run, "TEST:FLOOR1", temporary, out var added));
            Assert.AreEqual((72, 72 + temporary), (added.MaxHpBefore, added.MaxHpAfter));
            Run.CurrentHp = 23;
            Redraw();
            yield return null;
            Assert.IsTrue(Session.ConfirmReward(null));
            Redraw();
            yield return null;
            var move = View.Completion;
            Assert.AreEqual((1, 2, 23, 72 + temporary, 72, 72),
                (move.CompletedFloor, move.NextFloor, move.CurrentHpBefore, move.MaxHpBefore, move.CurrentHpAfter, move.MaxHpAfter), "실제 층 이동 결과");
            string all = string.Join("\n", Find("FloorMove").GetComponentsInChildren<TMP_Text>().Select(t => t.text));
            StringAssert.Contains("1층 완료 → 2층 · 타락한 숲", all);
            StringAssert.Contains(temporary > 0 ? "HP 23/87 → 72/72" : "HP 23/62 → 72/72", all);
            Assert.AreEqual((2, 72, 72), (View.Run.Floor, View.Run.Hp, View.Run.MaxHp), "새 층의 실제 상태");
            AssertTextFits();
        }
    }
}
