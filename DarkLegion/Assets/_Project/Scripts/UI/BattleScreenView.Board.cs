using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    /// <summary>
    /// 전투 화면의 배치와 그리기 (SCR-04, W-06·W-07). 자리는 <see cref="BattleLayout"/>, 값은 <see cref="BattleScreenSnapshot"/>만 쓴다.
    /// </summary>
    public sealed partial class BattleScreenView
    {
        static readonly Color EmptyLine = new Color(0.45f, 0.48f, 0.56f, 1f);
        static readonly Color AllyBack = new Color(0.12f, 0.17f, 0.24f, 1f);
        static readonly Color EnemyBack = new Color(0.24f, 0.13f, 0.14f, 1f);
        static readonly Color SelectableColor = new Color(0.5f, 0.28f, 0.08f, 1f);
        static readonly Color Quiet = new Color(0.62f, 0.65f, 0.72f, 1f);
        /// <summary>버튼 색 위의 보조 글자. 대비 4.5:1을 넘긴다 (RD-20 §13).</summary>
        static readonly Color KeyHint = new Color(0.76f, 0.79f, 0.86f, 1f);

        /// <summary>칸 위 보조 글자의 색. 고르거나 가리킨 칸처럼 바탕이 밝아 대비 4.5:1이 안 되면 흰색을 쓴다 (RD-20 §13).</summary>
        static Color On(RectTransform box, Color tint)
        {
            float text = Luminance(tint), back = Luminance(box.GetComponent<Image>().color);
            return text + 0.05f >= 4.5f * (back + 0.05f) ? tint : Color.white;
        }

        static float Luminance(Color color)
        {
            var c = color.linear;
            return (0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b) * color.a;
        }

        RectTransform _board;
        RectTransform _playerRow;
        RectTransform _bossRow;
        RectTransform _intentRow;
        RectTransform _trapRow;
        RectTransform _effectRow;
        RectTransform _linkRow;
        bool _queueErrorLogged;

        /// <summary>짧은 상세를 붙인다. 런 화면이 넣어 준다. 없으면 오른쪽 클릭 상세만 쓴다.</summary>
        internal Action<GameObject, string, string> Tip;

        void DrawBoard(BattleScreenSnapshot snap, bool open)
        {
            _topText = snap.Floor + "층 · 노드 " + snap.Node
                + "    턴 " + snap.Turn
                + "    덱 " + snap.DrawCount + "  버림 " + snap.DiscardCount + "  소멸 " + snap.ExhaustCount;
            // 융합 충전은 폐기된 표시다. 레거시 전투에만 남는다 (RD-20 §5.2). 예약 표시는 NextTurnCrystal 하나에서 나오고, 다음 턴에 더 받을 양이 있을 때만 보인다 (RD-20 §6.1).
            string nextCrystal = snap.NextTurnCrystal > 0 ? "  " + Display.OfficialText("ui.battle.crystal_reserved", ("amount", snap.NextTurnCrystal)) : "";
            _resources.text = "크리스탈 " + snap.Crystal + nextCrystal + (Official ? "" : (snap.FusionCharge > 0 ? "   융합 충전 " + Pips(snap.FusionCharge) : "") + (snap.FreeFusion ? "   무료 융합" : ""));
            // 선택 대기 안내가 안내 전투 문구보다 먼저다 (GUI-08). 턴 종료가 막힌 이유도 같이 보인다.
            _tutorial.text = snap.Choice != BattleChoiceMode.None
                ? snap.ChoicePrompt + "\n턴 종료 불가: " + snap.EndTurnBlockedReason
                : snap.TutorialMessage ?? "";
            _tutorial.color = snap.Choice != BattleChoiceMode.None ? new Color(1f, 0.85f, 0.35f, 1f) : Color.white;
            ShowLockState();
            _endTurn.interactable = snap.EndTurnEnabled && open;
            UiKit.Clear(_linkRow);
            DrawEffects(snap);
            DrawPlayer(snap);
            DrawAllies(snap);
            DrawEnemies(snap);
            DrawRightEnd(snap);
            DrawTraps(snap);
            if (_flow != null && snap.Hand.All(c => c.InstanceId != _selectedCard)) ClearSelection();
            DrawHand(snap, open);
            DrawInput(snap, open);
        }

        void DrawPlayer(BattleScreenSnapshot snap)
        {
            UiKit.Clear(_playerRow);
            var box = Spot(_playerRow, "Player", BattleLayout.Player, AllyBack);
            Line(box, "Name", "플레이어", 26, 165f, 40f);
            Line(box, "Hp", "HP " + snap.Hp + "/" + snap.MaxHp, 30, 110f, 46f);
            Bar(box, 176f, 78f, snap.Hp, snap.MaxHp);
            Line(box, "Shield", snap.PlayerShield > 0 ? "보호막 " + snap.PlayerShield : "", 24, 45f, 36f);
            DrawStatuses(box, snap.PlayerStatuses, 24, -50f, 130f);
            Line(box, "Incoming", snap.IncomingDamage > 0 ? "예상 피해 " + snap.IncomingDamage : "", 24, -160f, 38f).color = Warn;
            if (snap.IncomingDamage > 0) Tip?.Invoke(box.gameObject, "예상 피해 " + snap.IncomingDamage, "지금 예고대로면 받을 피해의 합계입니다. 보호막이 먼저 막습니다. 상태나 대상이 바뀌면 달라집니다."
                + (snap.PlayerStatuses.Length == 0 ? "" : "\n" + StatusList(snap.PlayerStatuses)));
            else if (snap.PlayerStatuses.Length > 0) Tip?.Invoke(box.gameObject, Display.OfficialText("log.player"), StatusList(snap.PlayerStatuses));
        }

        /// <summary>런에서 이어지는 효과 한 줄: 유물(획득 순과 발동 한도), 노드 버프, 층 디버프 (DC-UI-BTL-16).</summary>
        void DrawEffects(BattleScreenSnapshot snap)
        {
            UiKit.Clear(_effectRow);
            if (!_session.Context.UsesOfficialCombat) return;
            var chips = new[] { new List<HudChip>(), new List<HudChip>(), new List<HudChip>() };
            foreach (var use in snap.Relics)
            {
                string name = NameOf(use.RelicId), limit = RunLabels.RelicLimit(use);
                string prefix = use.IsStarter ? Display.OfficialText("ui.relic.starter_tag") + " " : "";
                chips[0].Add(("Relic_" + use.RelicId, prefix + name + (limit == "" ? "" : use.Used ? " 0/1" : " 1/1"), RunLabels.RelicKind(Display, use.RelicId) + " · " + name, RunLabels.RelicTip(Display, use)));
            }
            foreach (var buff in snap.NodeBuffs)
            {
                string name = NameOf(buff.DefinitionId);
                chips[1].Add(("Buff_" + buff.DefinitionId, buff.RemainingNodes + "노드 " + name, "노드 버프 · " + name, Display.OfficialText("nodebuff." + buff.DefinitionId + ".desc", ("value", buff.Value))
                    + "\n남은 노드 " + buff.RemainingNodes + " (칸을 끝낼 때마다 1 감소). 다음 층으로 가면 사라집니다."));
            }
            foreach (var debuff in snap.FloorDebuffs)
            {
                string name = NameOf(debuff.DefinitionId);
                chips[2].Add(("Debuff_" + debuff.InstanceSequence, name + " " + debuff.Value, "층 디버프 · " + name, "수치 " + debuff.Value + ". "
                    + (debuff.Purifiable ? "휴식에서 정화할 수 있습니다." : "정화할 수 없습니다.") + " 다음 층으로 가면 사라집니다."));
            }
            // 버프와 디버프는 유물과 섞지 않고, 필요한 만큼만(상한까지) 차지한다.
            float debuffs = Mathf.Min(RunHud.ZoneNeed(_effectRow, chips[2]), 420f), buffs = Mathf.Min(RunHud.ZoneNeed(_effectRow, chips[1]), 560f);
            float relics = 1888f - (debuffs > 0f ? debuffs + 12f : 0f) - (buffs > 0f ? buffs + 12f : 0f);
            float left = -944f;
            foreach (var (zone, label, list, width) in new[] { ("RelicZone", "", chips[0], relics), ("BuffZone", Display.OfficialText("ui.zone.node_buffs"), chips[1], buffs), ("DebuffZone", Display.OfficialText("ui.zone.floor_debuffs"), chips[2], debuffs) })
            {
                if (list.Count == 0 && zone != "RelicZone") continue;
                DrawZone(zone, label, list, left, width);
                left += width + 12f;
            }
        }

        /// <summary>효과 줄의 구역 하나. 칩은 글이 다 보이는 너비를 지키고, 넘치면 순서대로 가로로 넘긴다 (RD-20 §13).</summary>
        void DrawZone(string zone, string label, List<HudChip> chips, float left, float width)
        {
            if (label != "")
            {
                UiKit.Text(_effectRow, zone + "Label", label, 21, left + RunHud.ZoneLabel / 2f, 0f, RunHud.ZoneLabel, 40f, TextAlignmentOptions.MidlineLeft).color = Quiet;
                left += RunHud.ZoneLabel;
                width -= RunHud.ZoneLabel;
            }
            var needs = chips.Select(c => RunHud.ChipNeed(_effectRow, c.Text)).ToArray();
            float sum = needs.Sum(), spare = Mathf.Max(0f, width - sum) / Mathf.Max(1, chips.Count);
            var widths = needs.Select(n => Mathf.Max(n, Mathf.Min(n + spare, 250f))).ToArray();
            _zoneAt.TryGetValue(zone, out float at);
            var row = UiKit.ScrollRow(_effectRow, zone, left + width / 2f, 0f, width, 44f, widths.Sum(), at);
            for (int i = 0; i < chips.Count; i++)
            {
                var box = row.Add(chips[i].Name, zone == "DebuffZone" ? EnemyBack : UiKit.Panel, widths[i], 40f);
                Line(box, "Text", chips[i].Text, 22, 0f, 34f, 21);
                Tip?.Invoke(box.gameObject, chips[i].Title, chips[i].Body);
            }
            row.Done(offset => _zoneAt[zone] = offset);
        }

        /// <summary>구역마다 넘겨 둔 자리. 다시 그려도 보던 곳에 머문다.</summary>
        readonly Dictionary<string, float> _zoneAt = new Dictionary<string, float>();

        void DrawAllies(BattleScreenSnapshot snap)
        {
            UiKit.Clear(_allyRow);
            for (int i = 0; i < snap.Allies.Length; i++)
            {
                var slot = snap.Allies[i];
                var color = snap.HighlightAllySlot == slot.Position ? new Color(0.55f, 0.42f, 0.12f, 1f) : AllyBack;
                var box = SlotBox(_allyRow, "Ally_" + (i + 1), BattleLayout.Ally(i), slot, i, color);
                if (slot.Occupied && slot.UnitId == _selectedAlly) UiKit.Frame(box, 168f, 300f, 5f, UiKit.Focused);
                Connect(box, slot, true, () => ClickAlly(slot, snap.ChoiceRequestId));
                if (!slot.Occupied) continue;
                Corner(box, ReadyText(slot), slot.Readiness == AttackReadiness.Ready ? Color.white : slot.Readiness == AttackReadiness.Blocked ? Warn : Quiet);
                if (Official) DrawGrowth(box, slot);
            }
        }

        /// <summary>진화 진행도와 다음 단계, 융합 결과 표식 (DC-UI-BTL-07). 진화는 저절로 일어나므로 누를 것이 없다.</summary>
        void DrawGrowth(RectTransform box, SlotView slot)
        {
            var evolution = slot.Evolution;
            if (evolution == null)
            {
                if (slot.FusionResult) Line(box, "Growth", "융합 결과", 21, -121f, 32f).color = On(box, UiKit.Focused);
                return;
            }
            Line(box, "Growth", evolution.NeedsSeed ? "씨앗 필요" : "진화 " + evolution.Progress + "/" + evolution.Required, 21, -111f, 32f).color = On(box, evolution.NeedsSeed ? Warn : UiKit.Focused);
            Cut(Line(box, "NextForm", "→ " + NameOf(evolution.Next[0]) + (evolution.Next.Count > 1 ? " 외" : ""), 21, -134f, 32f));
        }

        string GrowthDetail(SlotView slot)
        {
            var evolution = slot.Evolution;
            string text = slot.FusionResult ? "\n\n융합으로 나온 몬스터입니다. 다시 융합 재료로 쓸 수 없습니다." : "";
            if (slot.Element.HasValue) text += "\n\n원소 강화: " + ElementName(slot.Element.Value) + ". 강화는 한 번만 받을 수 있습니다.";
            if (evolution == null) return text;
            string next = string.Join(" 또는 ", evolution.Next.Select(NameOf));
            return text + "\n\n" + (evolution.NeedsSeed ? "씨앗 카드로 활성화하면 진화 진행도가 쌓입니다. 다음 단계: " + next + "."
                : "진화 " + evolution.Progress + "/" + evolution.Required + ". 라운드를 " + (evolution.Required - evolution.Progress) + "번 더 생존하면 " + next + "(으)로 진화합니다.");
        }

        void DrawEnemies(BattleScreenSnapshot snap)
        {
            UiKit.Clear(_enemyRow);
            UiKit.Clear(_intentRow);
            for (int i = 0; i < snap.Enemies.Length; i++)
            {
                var slot = snap.Enemies[i];
                var box = SlotBox(_enemyRow, "Enemy_" + (i + 1), BattleLayout.Enemy(i), slot, i, EnemyBack);
                Connect(box, slot, false, () => ClickEnemy(slot));
                if (!slot.Occupied) continue;
                if (snap.BossBattle) Corner(box, "하수인", Quiet).name = "Minion";
                var intent = Spot(_intentRow, "Intent_" + (i + 1), BattleLayout.Intent(i), Color.clear);
                DrawIntent(intent, slot, 6f, 64f);
                DrawBadges(box, -130f, intent, 54f, slot);
                PointAtTarget(box, slot);
                PointAtTarget(intent, slot);
            }
        }

        /// <summary>오른쪽 끝: 보스전에는 본체, 일반·정예전에는 남은 대기 적 수의 자리. 같은 전투에 함께 나오지 않는다.</summary>
        void DrawRightEnd(BattleScreenSnapshot snap)
        {
            UiKit.Clear(_bossRow);
            if (!snap.BossBattle)
            {
                var reserve = Spot(_bossRow, "Reserve", BattleLayout.Reserve, Color.clear);
                Dashed(reserve, 200f, 92f);
                Line(reserve, "Text", ReserveText(snap.QueuedEnemyCount), 24, 0f, 76f, 21).color = snap.QueuedEnemyCount == 0 ? Quiet : Color.white;
                Tip?.Invoke(reserve.gameObject, "대기 적", "칸이 비면 바로 나옵니다. 누가 나올지는 보이지 않습니다.");
                return;
            }
            var boss = snap.Boss;
            var box = Spot(_bossRow, "Boss", BattleLayout.Boss, boss == null ? Color.clear : EnemyBack);
            if (boss == null)
            {
                Dashed(box, 200f, 400f);
                return;
            }
            UiKit.Frame(box, 200f, 400f, 3f, new Color(0.75f, 0.35f, 0.3f, 1f));
            var intent = UiKit.Box(box, "BossIntent", Color.clear, 0f, 162f, 188f, 66f);
            DrawIntent(intent, boss, 0f, 64f);
            DrawBadges(box, 114f, intent, 58f, boss);
            Line(box, "Name", NameOf(boss.DataId), 26, 82f, 40f, 21);
            Line(box, "Hp", "HP " + boss.Hp + "/" + boss.MaxHp, 28, 44f, 42f);
            Bar(box, 176f, 18f, boss.Hp, boss.MaxHp);
            var info = boss.BossInfo;
            if (info != null && info.PhaseHp > 0 && info.Phase < info.PhaseCount)
                UiKit.Box(box, "PhaseMark", Color.white, 176f * info.PhaseHp / boss.MaxHp - 88f, 18f, 3f, 18f).GetComponent<Image>().raycastTarget = false;
            DrawStats(box, boss, -8f);
            Line(box, "Shield", boss.Shield > 0 ? "보호막 " + boss.Shield : "", 21, -34f, 32f);
            DrawStatuses(box, boss.Statuses, 21, -70f, 60f);
            Line(box, "BossInfo", BossText(info), 21, -147f, 106f, 21).lineSpacing = -28f;
            Connect(box, boss, false, () => ClickEnemy(boss));
            PointAtTarget(box, boss);
        }

        /// <summary>함정 칸. 번호가 발동 순서다. 짧은 글로 조건과 효과를 보이고 전체 문장은 상세에서 읽는다 (DC-UI-BTL-10).</summary>
        void DrawTraps(BattleScreenSnapshot snap)
        {
            UiKit.Clear(_trapRow);
            for (int i = 0; i < BattleLayout.TrapSlots; i++)
            {
                var view = i < snap.Traps.Length ? snap.Traps[i] : null;
                var box = Spot(_trapRow, "Trap_" + (i + 1), BattleLayout.Trap(i), view == null ? Color.clear : UiKit.Panel);
                if (view == null)
                {
                    box.GetComponent<Image>().raycastTarget = false;
                    Dashed(box, 224f, 88f);
                    Line(box, "Empty", "함정 " + (i + 1) + "\n빈 칸", 22, 0f, 76f).color = Quiet;
                    continue;
                }
                UiKit.Frame(box, 224f, 88f, 2f, Quiet);
                Line(box, "Name", view.Order + "  " + NameOf(view.CardId) + (view.RoundsLeft.HasValue ? "  " + view.RoundsLeft + "라운드" : ""), 22, 28f, 32f, 21);
                Line(box, "When", TrapWhen(view), 21, 0f, 32f, 21).color = Quiet;
                Line(box, "Effect", string.Join(" · ", view.Effects.Select(TrapEffect)), 21, -28f, 32f, 21);
                Action detail = () => ShowDetail(TrapDetail(view));
                box.gameObject.AddComponent<Clicker>().Right = Inspecting(detail);
                Tip?.Invoke(box.gameObject, "함정 " + view.Order + " · " + NameOf(view.CardId), TrapBody(view));
            }
        }

        string TrapWhen(InstalledTrapView trap)
        {
            switch (trap.Condition)
            {
                case TrapCondition.EnemyAttack: return "적 직접 공격 시";
                case TrapCondition.EnemySpecial: return "적 특수 행동 시";
                case TrapCondition.EnemySpawned: return "적 등장 시";
                case TrapCondition.AllyLethal: return "아군 치명 피해 시";
                case TrapCondition.AllyDied: return "아군 사망 시";
                case TrapCondition.PlayerHpLost: return "내 HP 감소 시";
                case TrapCondition.EnemyStatusApplied: return "적 " + NameOf(trap.ConditionStatusId) + " 부여 시";
                default: return "[MISSING:" + trap.Condition + "]";
            }
        }

        string TrapEffect(TrapEffectView effect)
        {
            switch (effect.Kind)
            {
                case TrapStepKind.Damage: return (effect.AllEnemies ? "모든 적 피해 " : "피해 ") + effect.Amount;
                case TrapStepKind.Shield: return "보호막 " + effect.Amount;
                case TrapStepKind.Draw: return "드로우 " + effect.Amount;
                default: return NameOf(effect.StatusId) + " " + effect.Amount;
            }
        }

        string TrapBody(InstalledTrapView trap) => Display.CardDescription(trap.CardId)
            + (trap.RoundsLeft.HasValue ? "\n남은 라운드 " + trap.RoundsLeft + ". 기한이 지나면 발동하지 않고 버린 더미로 갑니다." : "");

        string TrapDetail(InstalledTrapView trap) => "함정 " + trap.Order + " · " + NameOf(trap.CardId) + "\n" + TrapBody(trap)
            + "\n\n" + Display.OfficialText("keyword.Trap.desc");

        void DrawIntent(RectTransform box, SlotView slot, float y, float height)
        {
            Line(box, "Text", slot.ExecuteAuraTurns > 0 ? "처형 오라 " + slot.ExecuteAuraTurns + "턴" : _session.Context.UsesOfficialCombat ? IntentText(slot.IntentInfo) : slot.IntentLabel, 21, y, height, 21);
        }

        // ===== 문구 =====

        /// <summary>예고 두 줄: 종류와 수치, 대상 (DC-UI-BTL-06). 값은 Core가 준 것만 쓴다.</summary>
        string IntentText(IntentView intent)
        {
            // 대상을 다시 고를 예고는 피해가 아직 없다. 0으로 채우지 않는다 (RD-20 §9.1 P2-5).
            string hits = (intent.DamageKnown ? intent.Damage.ToString() : "") + (intent.Repeat > 1 ? "×" + intent.Repeat : "");
            // 예고한 대상이 무효면 그 대상을 가리키지 않는다. 새 대상은 실행 직전에 정해진다.
            string target = intent.WillRetarget ? "" : "\n→ " + TargetName(intent);
            switch (intent.Action)
            {
                case IntentAction.Waiting: return "이번 라운드\n행동 없음";
                case IntentAction.Attack: return "◀ 공격 " + hits + target;
                case IntentAction.Execution: return "◀ 처형 " + hits + target;
                case IntentAction.Area: return "≪ 광역 " + hits + "\n→ " + (intent.TargetsPlayer ? "아군 전체·나" : "아군 전체");
                case IntentAction.Summon: return "＋ 소환 " + intent.SummonRequest;
                case IntentAction.Curse: return "▼ 저주 카드";
                case IntentAction.Status: return "▼ 상태 부여" + target;
                case IntentAction.Buff: return "▲ 강화";
                case IntentAction.Special: return "◆ 특수";
                case IntentAction.Disabled: return "× 행동 불가";
                default: return "";
            }
        }

        string TargetName(IntentView intent) => intent.TargetsPlayer ? "플레이어" : intent.TargetDataId == null ? "대상 없음" : NameOf(intent.TargetDataId);

        /// <summary>예고에 붙는 조건을 모두 그린다. 첫째는 칸 안에, 나머지는 예고 위로 한 줄씩 쌓는다. 서로 가리거나 줄이지 않는다 (RD-20 §9.1).</summary>
        void DrawBadges(RectTransform box, float y, RectTransform intent, float above, SlotView slot)
        {
            // 대상을 다시 고른다는 말에는 바뀔 수 있다는 뜻이 들어 있다.
            string redundant = slot.IntentInfo != null && slot.IntentInfo.WillRetarget ? Display.OfficialText("ui.intent.can_change") : null;
            var badges = Badges(slot).Where(b => b != redundant).ToArray();
            Line(box, "Badge", badges.FirstOrDefault() ?? "", 21, y, 32f).color = Warn;
            for (int i = 1; i < badges.Length; i++) Line(intent, "Badge_" + (i + 1), badges[i], 21, above + 30f * (i - 1), 32f).color = Warn;
        }

        /// <summary>예고에 붙는 조건 전부, 먼저 알아야 할 것부터. 대상 변경은 대상 이름을 뺀 까닭이라 가장 앞이다.</summary>
        IEnumerable<string> Badges(SlotView slot, bool traps = true)
        {
            var intent = slot.IntentInfo;
            if (intent == null) yield break;
            if (intent.WillRetarget) yield return Display.OfficialText("ui.intent.retarget");
            if (intent.Blocked) yield return Display.OfficialText("ui.intent.blocked");
            if (intent.ExecuteRisk) yield return Display.OfficialText("ui.intent.execute_risk");
            if (traps && intent.Traps.Length > 0) yield return Display.OfficialText("ui.intent.traps", ("orders", string.Join("·", intent.Traps)));
            if (intent.CanChange) yield return Display.OfficialText("ui.intent.can_change");
        }

        static string ReadyText(SlotView slot)
        {
            switch (slot.Readiness)
            {
                case AttackReadiness.Ready: return "공격 " + slot.AttacksLeft + "회";
                case AttackReadiness.Waiting: return "다음 라운드";
                case AttackReadiness.Blocked: return "공격 불가";
                default: return "공격 완료";
            }
        }

        static string BossText(BossInfoView info)
        {
            if (info == null) return "";
            string text = "행동 " + info.Step + "단계";
            if (info.PhaseCount > 1) text += "\n페이즈 " + info.Phase + "/" + info.PhaseCount;
            text += "\n" + (info.SummonLimit > 0 ? "소환 " + info.SummonsLeft + "/" + info.SummonLimit : "") + (info.AreaLimit > 0 ? "  광역 " + info.AreasLeft + "/" + info.AreaLimit : "");
            return text + (info.DirectAttackBlocked ? info.PhaseCount > 1 ? "\n직접 공격 불가" : "\n직접 공격 불가\n스킬 가능" : "");
        }

        static string BossLimits(BossInfoView info, string between) =>
            (info.SummonLimit > 0 ? "추가 소환 " + info.SummonsLeft + "/" + info.SummonLimit : "")
            + (info.AreaLimit > 0 ? between + "광역 " + info.AreasLeft + "/" + info.AreaLimit : "");

        /// <summary>남은 대기 적 수 (DC-ENM-09). 값이 없거나 범위를 벗어나면 0으로 채우지 않고 알린다.</summary>
        string ReserveText(int? count)
        {
            if (count >= 0 && count <= 9) return count == 0 ? "대기 적 0\n모두 등장" : "대기 적 " + count;
            if (!_queueErrorLogged) Debug.LogError("남은 대기 적 수를 알 수 없습니다: " + (count.HasValue ? count.ToString() : "값 없음"));
            _queueErrorLogged = true;
            return "대기 적\n[MISSING]";
        }

        static readonly Color Warn = new Color(1f, 0.78f, 0.35f, 1f);

        /// <summary>칸 오른쪽 위의 짧은 표시.</summary>
        static TMP_Text Corner(RectTransform box, string text, Color color)
        {
            var label = UiKit.Text(box, "Corner", text, 21, 16f, 132f, 126f, 34f, TextAlignmentOptions.MidlineRight);
            label.color = On(box, color);
            return label;
        }

        /// <summary>적이나 예고에 포인터를 올리면 예고 대상까지 선을 잇고 대상을 두른다. 발동할 함정도 두른다 (DC-UI-BTL-10).</summary>
        void PointAtTarget(RectTransform from, SlotView slot)
        {
            var intent = slot.IntentInfo;
            if (intent == null) return;
            // 무효가 된 대상은 살아 있어도(도발 등) 잇지 않는다. 대상을 다시 고르면 새 예고로 다시 그린다.
            bool player = intent.TargetsPlayer && !intent.WillRetarget;
            string ally = intent.WillRetarget ? null : intent.TargetUnitId;
            if (intent.Traps.Length == 0 && !player && ally == null && intent.AreaUnitIds.Length == 0) return;
            var hover = from.gameObject.AddComponent<HoverTip>();
            hover.Show = _ =>
            {
                UiKit.Clear(_linkRow);
                var snap = _session.Capture();
                if (player) Link(from, _playerRow.Find("Player"));
                for (int i = 0; i < snap.Allies.Length; i++)
                    if (snap.Allies[i].Occupied && (snap.Allies[i].UnitId == ally || intent.AreaUnitIds.Contains(snap.Allies[i].UnitId)))
                        Link(from, _allyRow.Find("Ally_" + (i + 1)));
                foreach (int order in intent.Traps) Mark(_trapRow.Find("Trap_" + order), "TrapTarget");
            };
            hover.Hide = _ => { if (_linkRow != null) UiKit.Clear(_linkRow); };
        }

        void Link(RectTransform from, Transform to)
        {
            if (to == null) return;
            var target = (RectTransform)to;
            Vector2 a = _linkRow.InverseTransformPoint(from.position), b = _linkRow.InverseTransformPoint(target.position);
            a.x -= from.rect.width / 2f;
            b.x += target.rect.width / 2f;
            var line = UiKit.Box(_linkRow, "Link", Warn, (a.x + b.x) / 2f, (a.y + b.y) / 2f, Vector2.Distance(a, b), 5f);
            line.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(a.y - b.y, a.x - b.x) * Mathf.Rad2Deg);
            line.GetComponent<Image>().raycastTarget = false;
            Mark(to);
        }

        void Mark(Transform to, string name = "LinkTarget")
        {
            if (to == null) return;
            var target = (RectTransform)to;
            Vector2 at = _linkRow.InverseTransformPoint(target.position);
            var frame = UiKit.Box(_linkRow, name, Color.clear, at.x, at.y, target.rect.width, target.rect.height);
            frame.GetComponent<Image>().raycastTarget = false;
            UiKit.Frame(frame, target.rect.width, target.rect.height, 5f, Warn);
        }

        string IntentDetail(SlotView slot)
        {
            var intent = slot.IntentInfo;
            if (intent == null || intent.Action == IntentAction.None) return "";
            string text = "\n\n예고: " + IntentText(intent).Replace("\n", " ");
            if (intent.StatusId != null) text += "\n맞으면 " + Display.StatusName(new StatusView { OfficialId = intent.StatusId }) + " " + intent.StatusAmount;
            if (intent.Traps.Length > 0) text += "\n발동할 함정: " + string.Join(", ", intent.Traps.Select(n => n + "번"));
            string badges = string.Join(", ", Badges(slot, traps: false));
            if (badges != "") text += "\n" + badges;
            if (intent.Action == IntentAction.Execution) text += "\n대상의 HP가 최대의 절반 이하면 보호막과 방어를 무시하고 쓰러뜨립니다. 아니면 일반 공격입니다.";
            if (intent.Damage > 0) text += "\n예상 피해입니다. 실제 피해는 행동 직전에 정해집니다.";
            return text;
        }

        static string BossDetail(BossInfoView info) => info == null ? "" : "\n\n행동 " + info.Step + "단계"
            + (info.PhaseCount > 1 ? ", 페이즈 " + info.Phase + "/" + info.PhaseCount + (info.Phase == 1 ? " (HP " + info.PhaseHp + " 이하에서 전환)" : "") : "")
            + "\n" + BossLimits(info, ", ") + (info.DirectAttackBlocked ? "\n도발하는 하수인이 있어 직접 공격할 수 없습니다. 스킬은 쓸 수 있습니다." : "");

        static string ReadyDetail(SlotView slot)
        {
            if (slot.Readiness == AttackReadiness.Waiting) return "\n\n나온 라운드에는 공격하지 않습니다. 추가 공격도 쓸 수 없습니다. 반격은 합니다.";
            if (slot.Readiness == AttackReadiness.Blocked) return "\n\n상태 때문에 직접 공격할 수 없습니다. 반격은 합니다.";
            return "\n\n" + ReadyText(slot);
        }


        /// <summary>칸 하나. 비어 있으면 점선과 번호만 보인다.</summary>
        RectTransform SlotBox(RectTransform row, string name, UiArea area, SlotView slot, int index, Color color)
        {
            var box = Spot(row, name, area, slot.Occupied || color != AllyBack && color != EnemyBack ? color : Color.clear);
            var number = UiKit.Text(box, "Number", (index + 1).ToString(), 21, -66f, 132f, 30f, 34f);
            number.color = On(box, Quiet);
            if (!slot.Occupied)
            {
                Dashed(box, area.Width, area.Height);
                Line(box, "Empty", "빈 칸", 24, 0f, 40f).color = On(box, Quiet);
                return box;
            }
            Line(box, "Name", NameOf(slot.DataId), 24, 84f, 72f, 21);
            Line(box, "Hp", "HP " + slot.Hp + "/" + slot.MaxHp, 28, 33f, 42f, 21);
            Bar(box, 148f, 9f, slot.Hp, slot.MaxHp);
            DrawStats(box, slot, -15f);
            Line(box, "Shield", slot.Shield > 0 ? "보호막 " + slot.Shield : "", 21, -40f, 32f);
            DrawStatuses(box, slot.Statuses, 21, -75f, 60f);
            return box;
        }

        void Connect(RectTransform box, SlotView slot, bool allies, Action onClick)
        {
            var click = box.gameObject.AddComponent<Clicker>();
            click.Left = Guarded(onClick);
            click.Right = Inspecting(() => { if (slot.Occupied) ShowDetail(UnitDetail(slot)); });
            var drag = box.gameObject.AddComponent<DragSource>();
            drag.Owner = this;
            drag.UnitId = slot.Occupied && allies ? slot.UnitId : null;
            var drop = box.gameObject.AddComponent<SlotDrop>();
            drop.Owner = this;
            drop.Position = slot.Position;
            drop.AllySlot = allies;
            drop.UnitId = slot.Occupied ? slot.UnitId : null;
            ConnectHover(box, slot, allies);
        }

        void DrawHand(BattleScreenSnapshot snap, bool open)
        {
            UiKit.Clear(_handRow);
            for (int i = 0; i < snap.Hand.Length; i++)
            {
                var card = snap.Hand[i];
                bool selected = card.InstanceId == _selectedCard;
                var box = Spot(_handRow, "Card_" + (i + 1), BattleLayout.Hand(i, snap.Hand.Length), CardColor(card, selected, snap));
                if (Official) DrawOfficialCard(box, card, i, snap.Hand.Length, open);
                else
                {
                    Line(box, "Cost", "[" + (i < 9 ? i + 1 : 0) + "]  비용 " + card.Cost, 24, 98f, 36f);
                    Line(box, "Name", NameOf(card.CardId), 26, 36f, 80f, 21);
                    Line(box, "Kind", RunLabels.CardKind(card.Type), 22, -24f, 34f).color = Quiet;
                    Line(box, "State", card.Selectable ? "버리기 선택" : card.Playable ? "" : "사용 불가", 22, -95f, 36f);
                }
                if (selected) UiKit.Frame(box, 176f, 248f, 5f, UiKit.Focused);
                var click = box.gameObject.AddComponent<Clicker>();
                click.Left = Guarded(() => ClickCard(card, snap.ChoiceRequestId));
                click.Right = Inspecting(() => ShowDetail(CardDetail(card)));
                var drag = box.gameObject.AddComponent<DragSource>();
                drag.Owner = this;
                drag.CardInstance = card.InstanceId;
            }
        }

        static Color CardColor(HandCardView card, bool selected, BattleScreenSnapshot snap)
        {
            if (selected) return new Color(0.5f, 0.4f, 0.15f, 1f);
            if (card.Selectable) return SelectableColor;
            if (!card.Playable) return new Color(0.13f, 0.14f, 0.17f, 1f);
            if (card.CardId == snap.HighlightCardId || card.CardId == snap.HighlightCardId2) return new Color(0.45f, 0.4f, 0.15f, 1f);
            return UiKit.Card;
        }

        // ===== 능력치 보정·상태·한도 (RD-20 §6.2·§13) =====

        /// <summary>한 칸에 늘 보이는 상태의 수. 넘치면 +N으로 줄이고 전체는 올려 보거나 우클릭 상세에서 읽는다.</summary>
        const int StatusLimit = 4;

        static readonly Color Raised = new Color(0.60f, 0.95f, 0.65f, 1f);
        static readonly Color Lowered = new Color(1f, 0.66f, 0.58f, 1f);

        /// <summary>기본값보다 크면 ↑, 작으면 ↓. 같으면 없다.</summary>
        static string Arrow(IReadOnlyList<StatPartView> parts)
        {
            int change = parts.Skip(1).Sum(p => p.Amount);
            return change > 0 ? "↑" : change < 0 ? "↓" : "";
        }

        static void DrawStats(RectTransform box, SlotView slot, float y)
        {
            var label = Line(box, "Stats", "ATK " + slot.Atk + Arrow(slot.AtkParts) + " DEF " + slot.Def + Arrow(slot.DefParts), 22, y, 42f, 21);
            label.rectTransform.sizeDelta = new Vector2(box.sizeDelta.x - 4f, 42f);
            UiProductText.ColorArrows(label, On(box, Raised), On(box, Lowered));
            if (label.GetPreferredValues(label.text, float.PositiveInfinity, float.PositiveInfinity).x > label.rectTransform.sizeDelta.x) label.characterSpacing = Tight;
        }

        /// <summary>한 줄이 칸보다 조금 길 때 글자를 줄이는 대신 좁히는 자간 (1/100 em).</summary>
        const float Tight = -6f;

        /// <summary>기본값과 달라진 능력치의 내역. 달라진 것이 없으면 빈 글.</summary>
        string StatList(SlotView slot)
        {
            string Of(string name, int value, IReadOnlyList<StatPartView> parts) => parts.Count < 2 ? ""
                : Display.OfficialText("ui.stat.breakdown", ("stat", name), ("value", value + Arrow(parts)), ("parts", string.Join(", ", parts.Select(PartText))));
            return string.Join("\n", new[] { Of("ATK", slot.Atk, slot.AtkParts), Of("DEF", slot.Def, slot.DefParts) }.Where(t => t != ""));
        }

        string PartText(StatPartView part)
        {
            string amount = part.Amount < 0 ? "−" + -part.Amount : (part.Kind == StatPartKind.Base ? "" : "+") + part.Amount;
            switch (part.Kind)
            {
                case StatPartKind.Base: return Display.OfficialText("ui.stat.base", ("amount", amount));
                case StatPartKind.Combat: return Display.OfficialText("ui.stat.combat", ("amount", amount));
                case StatPartKind.Timed: return Display.OfficialText("ui.stat.timed", ("rounds", part.Rounds), ("amount", amount));
                case StatPartKind.NodeBuff: return Display.OfficialText("ui.stat.source", ("name", NameOf(part.DefinitionId)), ("amount", amount));
                case StatPartKind.Position: return Display.OfficialText("ui.stat.position", ("amount", amount));
                default: return Display.OfficialText("ui.stat.relic", ("amount", amount));
            }
        }

        string StatusText(StatusView status) => Display.StatusName(status) + (status.Amount > 0 ? status.Amount.ToString() : "");

        /// <summary>모든 상태의 이름과 수치, 남은 기간.</summary>
        string StatusList(StatusView[] statuses) => string.Join(", ", statuses.Select(s => s.InRounds ? Display.OfficialText("ui.status.rounds", ("status", Display.StatusName(s)), ("rounds", s.Amount))
            : s.Amount == 0 ? Display.OfficialText("ui.status.standing", ("status", Display.StatusName(s)))
            : Display.OfficialText(s.OfficialId == StatusView.OfficialIdOf(StatusType.Burn) ? "ui.status.decays" : "ui.status.stays", ("status", Display.StatusName(s)), ("amount", s.Amount))));

        void DrawStatuses(RectTransform box, StatusView[] statuses, int size, float y, float height)
        {
            var label = Line(box, "Statuses", "", size, y, height, 21);
            label.rectTransform.sizeDelta = new Vector2(box.sizeDelta.x - 4f, height);
            label.lineSpacing = -28f;
            // 이름이 긴 도발을 앞에 둔다. 짧은 상태와 한 줄에 놓여야 넷이 두 줄에 들어간다.
            var shown = statuses.OrderBy(s => s.Amount > 0).Take(StatusLimit).Select(StatusText).ToArray();
            label.text = StatusLines(label, shown, statuses.Length > StatusLimit ? Display.OfficialText("ui.status.more", ("count", statuses.Length - StatusLimit)) : "");
        }

        /// <summary>한 줄에 다 들어가면 한 줄, 아니면 두 줄로 나눈다. 순서를 지키는 나눔을 먼저 고른다.</summary>
        static string StatusLines(TMP_Text label, string[] shown, string more)
        {
            float room = label.rectTransform.sizeDelta.x;
            bool Fits(string line) => label.GetPreferredValues(line, float.PositiveInfinity, float.PositiveInfinity).x <= room;
            string Row(IEnumerable<string> items) => string.Join(" ", items.Where(t => t != ""));
            string all = Row(shown.Append(more));
            if (shown.Length < 2 || Fits(all)) return all;
            string Split(int first) => Row(shown.Where((_, i) => (first >> i & 1) == 1)) + "\n" + Row(shown.Where((_, i) => (first >> i & 1) == 0).Append(more));
            var splits = Enumerable.Range(1, (1 << shown.Length) - 2).Where(m => (m & 1) == 1).OrderBy(m => (m & (m + 1)) == 0 ? 0 : 1).ThenByDescending(m => m).Select(Split).ToArray();
            string fit = splits.FirstOrDefault(t => t.Split('\n').All(Fits));
            if (fit != null) return fit;
            label.characterSpacing = Tight;
            return splits.FirstOrDefault(t => t.Split('\n').All(Fits)) ?? splits[0];
        }

        /// <summary>한도가 있는 특성의 남은 횟수 / 최대 횟수. 언제, 누구에게, 무엇을 하는지와 세는 단위(라운드·개체·원본 카드)를 함께 적는다.</summary>
        string LimitList(SlotView slot) => string.Join("\n", slot.TraitLimits.Select(l =>
        {
            var args = new List<(string, object)>
            {
                ("trigger", Display.OfficialText("ui.limit.when." + (l.TokenOnly ? "OtherTokenDied" : l.Trigger.ToString()))), ("effect", EffectText(l)),
                ("scope", Display.OfficialText("ui.limit.scope." + l.Scope)), ("remaining", l.Remaining), ("max", l.Max)
            };
            // 자신에게 하는 일과 빈 칸에 만드는 토큰은 받는 쪽을 적지 않는다.
            if (l.Target == OfficialTraitScope.Self || l.Target == OfficialTraitScope.FirstEmptyAllySlot) return Display.OfficialText("ui.limit.line", args.ToArray());
            args.Add(("target", Display.OfficialText("ui.limit.target." + l.Target)));
            return Display.OfficialText("ui.limit.line_to", args.ToArray());
        }));

        /// <summary>이미 있는 공식 상태 이름을 먼저 쓴다.</summary>
        string EffectText(TraitLimitView limit)
        {
            switch (limit.Kind)
            {
                case OfficialTraitKind.Shield: return Display.OfficialText("status." + StatusView.OfficialIdOf(StatusType.Shield) + ".name");
                case OfficialTraitKind.ApplyStatus: return Display.OfficialText("status." + StatusView.OfficialIdOf(limit.Status.Value) + ".name");
                case OfficialTraitKind.FusionResultBundle: return Display.OfficialText("ui.limit.effect." + OfficialTraitKind.EvolutionOrRevivalBundle);
                default: return Display.OfficialText("ui.limit.effect." + limit.Kind);
            }
        }

        /// <summary>칸에 올리면 뜨는 짧은 상세: 보정 내역, 상태 전체, 특성 한도. 보일 것이 없으면 빈 글.</summary>
        string UnitTip(SlotView slot) => string.Join("\n", new[] { StatList(slot), StatusList(slot.Statuses), LimitList(slot) }.Where(t => t != ""));

        string UnitDetail(SlotView slot) => NameOf(slot.DataId) + "\nHP " + slot.Hp + "/" + slot.MaxHp
            + "   ATK " + slot.Atk + Arrow(slot.AtkParts) + "   DEF " + slot.Def + Arrow(slot.DefParts) + "   보호막 " + slot.Shield
            + string.Concat(new[] { StatList(slot), StatusList(slot.Statuses), slot.TraitLimits.Count == 0 ? "" : Display.OfficialText("ui.limit.header") + "\n" + LimitList(slot) }.Where(t => t != "").Select(t => "\n" + t))
            + (slot.IntentInfo == null ? ReadyDetail(slot) + GrowthDetail(slot) : IntentDetail(slot) + BossDetail(slot.BossInfo));

        // ===== 조립 =====

        /// <summary>칸 묶음의 자리. 자식은 <see cref="Spot"/>으로 기준 화면 좌표에 놓는다.</summary>
        static RectTransform Group(Transform parent, string name, UiArea first, UiArea last)
        {
            float x = Mathf.Min(first.X, last.X), y = Mathf.Min(first.Y, last.Y);
            var area = new UiArea(x, y, Mathf.Max(first.Right, last.Right) - x, Mathf.Max(first.Bottom, last.Bottom) - y);
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.sizeDelta = new Vector2(area.Width, area.Height);
            rt.anchoredPosition = new Vector2(area.CenterX, area.CenterY);
            return rt;
        }

        static RectTransform Spot(RectTransform group, string name, UiArea area, Color color)
        {
            var origin = group.anchoredPosition;
            return UiKit.Box(group, name, color, area.CenterX - origin.x, area.CenterY - origin.y, area.Width, area.Height);
        }

        static TMP_Text Line(RectTransform box, string name, string text, int size, float y, float height, int shrink = 0)
        {
            var label = UiKit.Text(box, name, text, size, 0f, y, box.sizeDelta.x - 12f, height);
            if (shrink == 0) return label;
            UiKit.Shrink(label);
            // 21까지 줄여도 넘치면 말줄임으로 두고 전체는 상세에서 보인다 (§7.7).
            label.overflowMode = TextOverflowModes.Ellipsis;
            return label;
        }

        static void Bar(RectTransform box, float width, float y, int value, int max)
        {
            UiKit.Box(box, "BarBack", UiKit.Back, 0f, y, width, 10f).GetComponent<Image>().raycastTarget = false;
            float part = max <= 0 ? 0f : Mathf.Clamp01((float)value / max) * width;
            UiKit.Box(box, "Bar", new Color(0.75f, 0.3f, 0.3f, 1f), (part - width) / 2f, y, part, 10f).GetComponent<Image>().raycastTarget = false;
        }

        static Sprite _dash;

        /// <summary>빈 칸의 점선 테두리.</summary>
        static void Dashed(RectTransform box, float width, float height)
        {
            if (_dash == null)
            {
                var tex = new Texture2D(24, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point };
                for (int i = 0; i < 24; i++) tex.SetPixel(i, 0, i < 14 ? Color.white : Color.clear);
                tex.Apply();
                _dash = Sprite.Create(tex, new Rect(0f, 0f, 24f, 1f), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            }
            void Side(float x, float y, float length, bool vertical)
            {
                var side = UiKit.Box(box, "Dash", EmptyLine, x, y, length, 3f);
                var image = side.GetComponent<Image>();
                image.sprite = _dash;
                image.type = Image.Type.Tiled;
                image.raycastTarget = false;
                if (vertical) side.localRotation = Quaternion.Euler(0f, 0f, 90f);
            }
            Side(0f, height / 2f - 2f, width, false);
            Side(0f, -height / 2f + 2f, width, false);
            Side(-width / 2f + 2f, 0f, height, true);
            Side(width / 2f - 2f, 0f, height, true);
        }

        void BuildChrome()
        {
            // 런 화면의 불투명 배경(0)보다 앞이다. 순서가 같으면 전투가 가려질 수 있다.
            // 배율은 짧은 쪽에 맞춘다. 16:9가 아니어도 기준 화면 전체가 보이고 클릭 자리는 그림과 같다 (§7.4.1).
            _canvasGo = UiKit.Canvas(null, "BattleCanvas", 1).gameObject;
            if (FindFirstObjectByType<EventSystem>() == null)
            {
                _eventsGo = new GameObject("EventSystem");
                _eventsGo.AddComponent<EventSystem>();
                _eventsGo.AddComponent<InputSystemUIInputModule>();
            }

            // 맨 뒤의 바탕. 빈 곳의 우클릭 취소만 받는다.
            var ground = UiKit.Stretch(_canvasGo.transform, "CancelArea");
            ground.gameObject.AddComponent<Image>().color = UiPalette.Map(UiKit.Back);
            ground.gameObject.AddComponent<Clicker>().Right = Guarded(CancelSelection);
            _board = UiKit.Box(_canvasGo.transform, "Board", Color.clear, 0f, 0f, 1920f, 1080f);
            _board.GetComponent<Image>().raycastTarget = false;

            var top = Spot(_board, "TopBar", BattleLayout.TopBar, UiKit.Panel);
            _top = UiKit.Text(top, "Top", "", 26, -340f, 0f, 1200f, 48f, TextAlignmentOptions.MidlineLeft);
            Pile(top, "기록", 456f, ToggleLog);
            Pile(top, "덱", 560f, () => ShowPile("덱", _session.Capture().DrawPile));
            Pile(top, "버림", 664f, () => ShowDiscardPile("버린 더미", _session.Capture().DiscardPileEntries));
            Pile(top, "소멸", 768f, () => ShowPile("소멸 더미", _session.Capture().ExhaustPile));
            UiKit.Button(top, "BattlePause", "≡", 890f, 0f, 72f, 50f, () =>
            {
                if (!Blocked() && Can(UiInputRequest.Pause) && _session.Context.Outcome == BattleOutcome.None) OpenPause?.Invoke();
            }, 26);

            _effectRow = Group(_board, "Effects", BattleLayout.Effects, BattleLayout.Effects);
            _playerRow = Group(_board, "PlayerArea", BattleLayout.Player, BattleLayout.Player);
            _allyRow = Group(_board, "Allies", BattleLayout.Ally(0), BattleLayout.Ally(BattleField.AllySlotCount - 1));
            _enemyRow = Group(_board, "Enemies", BattleLayout.Enemy(0), BattleLayout.Enemy(BattleField.EnemySlotCount - 1));
            _intentRow = Group(_board, "Intents", BattleLayout.Intent(0), BattleLayout.Intent(BattleField.EnemySlotCount - 1));
            _bossRow = Group(_board, "RightEnd", BattleLayout.Boss, BattleLayout.Boss);
            _trapRow = Group(_board, "Traps", BattleLayout.Trap(0), BattleLayout.Trap(BattleLayout.TrapSlots - 1));

            _tutorial = UiProductText.Label(Spot(_board, "GuideLine", BattleLayout.Guide, UiKit.Panel), "", 24, 12f, 4f);
            _resources = UiKit.Shrink(UiProductText.Label(Spot(_board, "Crystal", BattleLayout.Crystal, UiKit.Panel), "", 28, 8f, 4f));
            _stopAutoAttack = Control(Spot(_board, "AutoAttackArea", BattleLayout.AutoAttack, Color.clear), "StopAutoAttack", "자동 공격 중지", 0f, 216f, () => _gate.RequestAutoAttackStop(_owner));
            _stopAutoAttack.gameObject.SetActive(false);
            _endTurn = Control(Spot(_board, "EndTurnArea", BattleLayout.EndTurn, Color.clear), "EndTurn", "턴 종료", 0f, 216f, EndTurn);
            UiKit.Text(_endTurn.transform, "Key", "Space", 21, 72f, 0f, 68f, 32f).color = KeyHint;

            _handRow = Group(_board, "Hand", BattleLayout.Hand(0, BattleLayout.HandLimit), BattleLayout.Hand(BattleLayout.HandLimit - 1, BattleLayout.HandLimit));

            _linkRow = UiKit.Stretch(_board, "Links");
            BuildInput();

            var outcomeBackdrop = Backdrop("Outcome");
            var outcomePanel = Box(outcomeBackdrop, new Color(0.1f, 0.1f, 0.13f, 1f), 560, 208);
            Place(outcomePanel, 0f, 100f);
            _outcome = Label(outcomePanel, "", 42);
            _outcome.rectTransform.offsetMin = new Vector2(6f, 80f);
            _resultButton = ActionButton(outcomePanel, "결과 보기", new Vector2(0f, -52f), () =>
            {
                if (_onResult != null) Submit(UiInputRequest.LeaveScreen, () => { _onResult(); return true; }, conditionMet: true);
            });
            outcomeBackdrop.gameObject.SetActive(false);

            _modalBackdrop = Backdrop("Modal");
            _modalRoot = Box(_modalBackdrop, new Color(0.1f, 0.1f, 0.13f, 1f), 900, 640);
            Place(_modalRoot, 0f, 0f);
            _modalText = Label(_modalRoot, "", 24);
            _modalConfirm = ActionButton(_modalRoot, "확인", new Vector2(-120f, -260f), () => { });
            _modalConfirm.name = "Confirm";
            ActionButton(_modalRoot, "취소", new Vector2(120f, -260f), () => { CloseModal(); Refresh(); }).name = "Cancel";
            _modalBackdrop.gameObject.SetActive(false);
        }

        RectTransform Backdrop(string name)
        {
            var back = UiKit.Stretch(_canvasGo.transform, name);
            back.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.45f);
            return back;
        }

        Button Control(RectTransform parent, string name, string text, float x, float width, Action action) =>
            NoFocus(UiKit.Button(parent, name, text, x, 0f, width, 64f, Guarded(action), 24));

        /// <summary>더미 조회는 일시정지 중에도 열린다. 전투 버튼과 달리 조회 판정을 쓴다 (D-RDY-02).</summary>
        void Pile(RectTransform parent, string text, float x, Action action)
        {
            var open = Inspecting(action);
            var button = NoFocus(UiKit.Button(parent, "Pile_" + text, text, x, 0f, 96f, 48f, open, 24));
            button.gameObject.AddComponent<InspectButton>().Open = open;
        }

        /// <summary>전투에서 Space·Enter는 전투 키다. 누른 버튼에 초점이 남아 같은 키로 다시 눌리지 않게 한다.</summary>
        static Button NoFocus(Button button)
        {
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => UiKit.Focus(null));
            return button;
        }
    }
}
