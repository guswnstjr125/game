using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// 공식 기능 화면 21종에 반드시 보여야 하는 것 (상세 설계 §7.3·§7.4, RD-20 §4~§11).
    /// 기대값은 런·전투 상태와 공식 데이터·문구에서만 만든다. 화면이 만든 글은 읽지 않는다.
    /// </summary>
    sealed class Imp099ScreenContract
    {
        static readonly string[] ClassIds = { "NEC", "ELE", "BEA", "HOL", "NEU" };
        readonly UiDisplayText _text;
        readonly OfficialProductCatalog _official;

        internal Imp099ScreenContract(UiDisplayText text, OfficialProductCatalog official)
        {
            _text = text;
            _official = official;
        }

        string Text(string key) => _text.OfficialText(key);
        string Name(string id) => _text.NameOf(id);
        string Class(string id) => id == "NEU" ? Text("class.CLASS.NEU.name") : _official.Classes[id].DisplayName;

        static string Kind(NodeKind kind)
        {
            switch (kind)
            {
                case NodeKind.Battle: return "전투";
                case NodeKind.Elite: return "정예";
                case NodeKind.Boss: return "보스";
                case NodeKind.Event: return "이벤트";
                case NodeKind.Shop: return "상점";
                default: return "휴식";
            }
        }

        /// <summary>카드 한 장에 보여야 하는 값: 이름, 비용, 몬스터면 HP·ATK·DEF.</summary>
        string[] Card(string id)
        {
            var card = _official.Cards.Get(id);
            var parts = new List<string> { Name(id) };
            if (card.Type == CardType.Curse) parts.Add("저주");
            else parts.Add("비용 " + card.Cost);
            if (card.Type == CardType.Monster) parts.AddRange(new[] { "HP " + card.Hp, "ATK " + card.Atk, "DEF " + card.Def });
            return parts.ToArray();
        }

        // ===== 타이틀·클래스·프로필 =====

        internal Imp099Expect Title(RunTitleView title)
        {
            var e = new Imp099Expect().Text("ProductName", "다크 레기온")
                .Button("NewRun", title.CanStartNew, "새 런")
                .Button("ContinueRun", title.CanContinue || title.CanResumeSettlement, title.CanResumeSettlement ? "정산 이어하기" : "이어하기")
                .Button("OpenProfile", true, "프로필").Button("OpenGuides", true, "안내").Button("OpenSettings", true, "설정")
                .Button("OpenCredits", true, "크레딧").Button("QuitGame", true, "게임 종료");
            if (title.Slot == RunSlotState.Blocked) e.Button("SaveProblem", true, "저장 상태 보기").Body("TitleStatus", "저장 파일은 그대로 보관됩니다");
            else e.Absent("SaveProblem");
            if (title.Slot == RunSlotState.InProgress) e.Body("TitleStatus", Class(title.ClassId), title.Floor + "층", title.Node + "번", "HP " + title.Hp + "/" + title.MaxHp);
            if (title.Slot == RunSlotState.SettlementPending) e.Body("TitleStatus", Class(title.ClassId), "정산이 남아 있습니다");
            if (title.Slot == RunSlotState.Empty && title.Problem == null) e.Body("TitleStatus", Text("ui.title.no_run"));
            return e;
        }

        internal Imp099Expect Classes(string selected, PlayerProfileState profile)
        {
            var e = new Imp099Expect().Text("ClassHeader", "클래스 선택").Button("ClassBack", true, "뒤로")
                .Button("StartRun", selected != "NEU" && profile.IsClassUnlocked(selected), "시작").Framed("Class_" + selected);
            foreach (string id in ClassIds)
            {
                e.Button("Class_" + id, true, (id == selected ? "▶" : "") + Class(id));
                if (id == "NEU") e.Body("Class_NEU/ClassBody", Text("class.CLASS.NEU.unavailable"));
                else e.Body("Class_" + id + "/ClassBody", Text("class.CLASS." + id + ".identity"), Text("class.CLASS." + id + ".strategy1"), Text("class.CLASS." + id + ".strategy2"));
                if (id != "NEU" && !profile.IsClassUnlocked(id)) e.Text("Class_" + id + "/ClassBody", "잠김", Text("class.CLASS." + id + ".unlock"));
            }
            if (selected == "NEU") return e.Text("ClassStart", Text("class.CLASS.NEU.unavailable"));
            var config = _official.Classes[selected];
            Assert(config.StartDeckCardIds.Count == 10 && config.BaseCrystal == 3, "시작 덱 10장, 크리스탈 3");
            e.Body("ClassStart", "HP 80", "크리스탈 3", "골드 0", Name(config.StartRelicId), "난이도 " + Text("ui.class.difficulty_normal"))
                .Text("StartRelicDesc", Name(config.StartRelicId), _text.RelicDescription(config.StartRelicId)).Text("DeckHeader", "시작 덱 10장");
            foreach (var group in config.StartDeckCardIds.GroupBy(c => c)) e.Button("Deck_" + group.Key, true, Name(group.Key), "×" + group.Count());
            return e;
        }

        static void Assert(bool condition, string message) => NUnit.Framework.Assert.IsTrue(condition, message);

        internal Imp099Expect Profile(RunTitleView title, int tab)
        {
            var e = new Imp099Expect().Text("ProfileHeader", "프로필").Button("ProfileTab_0", true, "클래스").Button("ProfileTab_1", true, "기록")
                .Button("ProfileTab_2", true, "도전과제").Button("ProfileClose", true, "닫기").Framed("ProfileTab_" + tab);
            var profile = title.Profile;
            if (tab == 0)
                foreach (string id in ClassIds)
                    e.Body("ProfileClass_" + id, Class(id), id == "NEU" ? Text("class.CLASS.NEU.unavailable")
                        : profile.IsClassUnlocked(id) ? "클리어 " + profile.ClassClears.Where(c => c.ClassId == id).Sum(c => c.VictoryCount) + "회" : "잠김: " + Text("class.CLASS." + id + ".unlock"));
            else if (tab == 1)
                e.Body("RecordHead", "횟수", "완료 노드", "플레이 시간", "처치", "보스 처치").Body("RecordVictory", "승리", profile.VictoryCount.ToString())
                    .Body("RecordDefeat", "패배", profile.DefeatCount.ToString()).Body("RecordForfeit", "포기", profile.ForfeitCount.ToString()).Body("RecordTotal", "합계").Body("RecordLast", "마지막 런");
            else
                foreach (string id in new[] { "ACH_CLEAR_F1", "ACH_CLEAR_F5" })
                    e.Body("Achievement_" + id, profile.HasAchievement(id) ? "✓ 달성" : "미달성", Text("ach." + id + ".name"), Text("ach." + id + ".cond"));
            return e;
        }

        // ===== 런 =====

        static string Limit(RelicUseView use) => (use.Scope == RelicLimitScope.Round ? "라운드당 " : use.Scope == RelicLimitScope.Battle ? "전투당 " : use.Scope == RelicLimitScope.ShopVisit ? "상점당 " : null) is string scope
            ? scope + (use.Used ? "0/1" : "1/1") : null;

        /// <summary>맵·보상·이벤트·상점·휴식이 함께 쓰는 위쪽 줄.</summary>
        Imp099Expect Hud(RunSummaryView run)
        {
            var e = new Imp099Expect().Text("RunSummary", "HP " + run.Hp + "/" + run.MaxHp, "골드 " + run.Gold, Class(run.ClassId), run.Floor + "층 " + Text("floor." + run.Floor + ".name"), "진행 " + run.CompletedNodes + "/" + run.TotalNodes)
                .Button("OpenDeck", true, "런 덱 " + run.Deck.Count).Button("OpenPause");
            foreach (var use in run.RelicUses)
            {
                e.Text("Relic_" + use.RelicId, Name(use.RelicId));
                if (Limit(use) != null) e.Text("Relic_" + use.RelicId, Limit(use));
            }
            foreach (var buff in run.NodeBuffs) e.Text("Buff_" + buff.DefinitionId, Name(buff.DefinitionId), "남은 노드 " + buff.RemainingNodes);
            foreach (var debuff in run.FloorDebuffs) e.Text("Debuff_" + debuff.InstanceSequence, Name(debuff.DefinitionId), debuff.Value.ToString());
            // 세 구역은 섞이지 않고, 칸은 얻은 순서이며, 넘치면 넘겨서 모두 닿는다 (RD-20 §10.1·§13).
            foreach (var (label, chips) in new[] { ("유물", run.RelicUses.Select(r => "Relic_" + r.RelicId)), ("노드 버프", run.NodeBuffs.Select(b => "Buff_" + b.DefinitionId)), ("층 디버프", run.FloorDebuffs.Select(d => "Debuff_" + d.InstanceSequence)) })
                if (chips.Any()) e.Text("Hud" + label, label).Never("Hud" + label, "없음").Row("Row" + label, chips.ToArray());
                else e.Text("Hud" + label, label + " 없음").Absent("Row" + label);
            return e;
        }

        internal Imp099Expect Map(RunSummaryView run)
        {
            Assert(run.FloorNodes.Count == 9 && run.FloorNodes.Count(n => n.Current) == 1, "층마다 칸 9개, 현재 칸 하나");
            var e = Hud(run).Text("FloorTitle", run.Floor + "층", Text("floor." + run.Floor + ".name")).Body("FloorIntro", Text("floor." + run.Floor + ".intro")).Body("MapHint", "Enter 들어가기", "D 런 덱", "Esc 일시정지");
            foreach (var node in run.FloorNodes)
            {
                string icon = node.Kind == NodeKind.Battle ? "▲" : node.Kind == NodeKind.Elite ? "◆" : node.Kind == NodeKind.Boss ? "★" : node.Kind == NodeKind.Event ? "?" : node.Kind == NodeKind.Shop ? "■" : "♥";
                e.Button("Node_" + node.Node, node.Current, icon, Kind(node.Kind), node.Completed ? "✓ 완료" : node.Current ? "▶ 현재" : "잠김").Body("NodeNumber_" + node.Node, node.Node.ToString());
                if (node.Current) e.Framed("Node_" + node.Node);
            }
            return e;
        }

        internal Imp099Expect FloorMove(RunSummaryView left, RunSummaryView run) => new Imp099Expect()
            .Text("FloorMoveTitle", left.Floor + "층 완료 → " + run.Floor + "층", Text("floor." + run.Floor + ".name")).Body("FloorMoveIntro", Text("floor." + run.Floor + ".intro"))
            .Text("FloorMoveHp", "HP " + left.Hp + "/" + left.MaxHp + " → " + run.Hp + "/" + run.MaxHp)
            .Body("FloorMoveEffects", left.NodeBuffs.Count + left.FloorDebuffs.Count == 0 ? "사라진 버프와 디버프가 없습니다" : "노드 버프 " + left.NodeBuffs.Count + "개, 층 디버프 " + left.FloorDebuffs.Count + "개");

        /// <param name="choice">고른 번호(1부터). 고르지 않았으면 0.</param>
        void CardRow(Imp099Expect e, string name, IReadOnlyList<string> cards, bool skip, int choice)
        {
            Assert(cards.Count > 0, name + " 카드 후보 없음");
            for (int i = 1; i <= cards.Count; i++)
            {
                e.Button(name + "Card_" + i, true, Card(cards[i - 1])).Text(name + "Card_" + i, choice == i ? "✓ 선택됨" : i.ToString());
                if (choice == i) e.Framed(name + "Card_" + i);
            }
            if (skip) e.Button(name + "Skip", true, "카드 건너뛰기 (S)"); else e.Absent(name + "Skip");
            e.Button(name + "Confirm", choice > 0, "선택 확정");
        }

        internal Imp099Expect Reward(RunViewModel view, int choice)
        {
            var reward = view.Reward;
            var e = Hud(view.Run).Text("RewardTitle", reward == null ? "특수 전투 승리" : "승리 보상").Text("RewardGains", "골드 +" + (reward?.Gold ?? view.SpecialGold)).Body("RewardHint", "Enter 확정");
            if ((reward?.VictoryHealRequested ?? view.SpecialHeal) > 0) e.Text("RewardGains", "회복 " + view.RewardHealActual);
            if (reward?.RelicOfferId != null) e.Text("RewardRelic", Name(reward.RelicOfferId));
            else if (reward?.RelicChannel != null) e.Text("RewardRelicNone", "남은 유물 없음");
            // 3층 보스 보상은 건너뛸 수 없다 (SCR-05).
            bool top = reward != null && view.Run.Floor == 3 && view.Run.NodeKind == NodeKind.Boss;
            Assert(reward == null || reward.CanSkipCard == !top, "건너뛰기 규칙");
            CardRow(e, "Reward", reward != null ? reward.CardChoices : view.SpecialCards, !top, choice);
            return e;
        }

        internal Imp099Expect Event(RunViewModel view, int choice)
        {
            if (view.Screen != RunScreen.Event) return view.Screen == RunScreen.Reward ? Reward(view, choice) : view.Screen == RunScreen.Map ? Map(view.Run) : null;
            if (view.NodeEffectConfirmed) return Outcome(view, "이벤트 결과");
            var screen = view.EventScreen;
            string key = "event." + screen.EventId + ".";
            var e = Hud(view.Run).Text("EventTitle", Name(screen.EventId)).Body("EventHint", "Enter 확정");
            if (screen.Step == RunEventStep.Cards)
            {
                e.Body("EventBody", Text(key + (screen.CanCancelCards ? "opt" + screen.CardOption + ".label" : "opt1.result.branch1")));
                CardRow(e, "Event", screen.Cards, true, choice);
                return screen.CanCancelCards ? e.Button("EventBack", true, "선택지로") : e.Absent("EventBack");
            }
            if (screen.Step == RunEventStep.WagerPrize)
                return e.Button("EventPrize_1", true, "HP +" + screen.PrizeHealActual).Button("EventPrize_2", true, "골드 +" + screen.PrizeGold).Button("EventConfirm", null, "선택 확정"); // 앞 단계에서 고른 번호가 남아 있으면 켜져 있다 (현행 동작)
            Assert(screen.Options.Count == 3, "선택지 3개");
            e.Body("EventBody", Text(key + "body"));
            foreach (var option in screen.Options)
            {
                string name = "EventOption_" + option.Option;
                bool picked = option.Option == choice && option.Enabled;
                e.Button(name, option.Enabled, (picked ? "✓" : "") + option.Option + ".", Text(key + "opt" + option.Option + ".label"));
                if (picked) e.Framed(name);
                if (option.Buff != null) e.Text(name, Name(option.Buff.Id));
                if (!option.Enabled) e.Text(name, "고를 수 없음", Text(option.DisabledKey));
                else if (option.Lethal) e.Text(name, "!", "패배합니다");
            }
            return e.Button("EventConfirm", choice > 0 && screen.Options[choice - 1].Enabled, "선택 확정");
        }

        Imp099Expect Outcome(RunViewModel view, string title)
        {
            var e = Hud(view.Run).Text("OutcomeTitle", title).Button("NodeContinue", true, "계속").Body("OutcomeHint", "Enter 계속");
            var o = view.Outcome;
            NUnit.Framework.Assert.NotNull(o, "방금 확정한 결과");
            void Number(string label, int delta) { if (delta != 0) e.Text("OutcomeGains", label + (delta > 0 ? " +" : " −") + Math.Abs(delta)); }
            Number("최대 HP", o.MaxHpDelta);
            Number("HP", o.HpDelta);
            Number("골드", o.GoldDelta);
            foreach (string id in o.AddedCards.Concat(o.RemovedCards).Concat(o.AddedRelics).Concat(o.AddedBuffs.Select(b => b.DefinitionId)).Concat(o.PurifiedDebuffs)) e.Body("OutcomeGains", Name(id));
            return e;
        }

        internal Imp099Expect Shop(RunViewModel view, int choice)
        {
            var shop = view.ShopSlots;
            Assert(shop.Slots.Count == 5, "진열 5칸");
            var picked = choice == 0 ? null : shop.Slots[choice - 1];
            if (picked != null && picked.State != ShopSlotState.OnSale) picked = null;
            var e = Hud(view.Run).Text("ShopTitle", "골드 " + view.Run.Gold).Body("ShopHint", "Enter 구매", "X 카드 제거")
                .Button("ShopBuy", picked != null && picked.CanAfford, picked == null ? "상품을 고르세요" : picked.Price + " 골드")
                .Button("ShopRemove", !shop.RemovalUsed && view.Run.Gold >= 30, "카드 제거", "30 골드").Button("ShopLeave", true, "나가기");
            if (shop.HasSeal) e.Button("ShopRefresh", null, "새로고침"); else e.Absent("ShopRefresh");
            foreach (var slot in shop.Slots)
            {
                string number = (slot.Slot + 1).ToString();
                if (slot.State == ShopSlotState.Empty) { e.Text("ShopEmptyText_" + number, "상품 없음"); continue; }
                int price = slot.Kind == OfficialShopItemKind.Relic ? 60 : slot.Kind == OfficialShopItemKind.NodeBuff ? 25 : 35;
                Assert(slot.Price == price, "가격 " + slot.Kind);
                string name = "ShopSlot_" + number;
                e.Button(name, slot.State == ShopSlotState.OnSale, number + ". " + Name(slot.DefinitionId)).Text(name, slot.State == ShopSlotState.Sold ? "판매 완료" : price + " 골드");
                if (slot.State == ShopSlotState.OnSale && view.Run.Gold < price) e.Text(name, "부족");
                if (slot.Kind != OfficialShopItemKind.Relic && slot.Kind != OfficialShopItemKind.NodeBuff) e.Text(name, Card(slot.DefinitionId));
                if (slot == picked) e.Framed(name).Text(name, "✓");
            }
            return e;
        }

        /// <param name="page">0 고르기, 2 버프 고르기, 3 정화 고르기.</param>
        internal Imp099Expect Rest(RunViewModel view, int page, int choice)
        {
            if (view.NodeEffectConfirmed) return Outcome(view, "휴식 결과");
            var e = Hud(view.Run).Text("RestTitle", "휴식").Text("RestHp", "HP " + view.Run.Hp + "/" + view.Run.MaxHp).Button("RestConfirm", choice > 0, "선택 확정").Body("RestHint", "Enter 확정");
            if (page == 0)
            {
                var purifiable = view.Run.FloorDebuffs.Where(d => d.Purifiable).ToList();
                bool heal = view.RestHeal.CanHeal;
                Assert(heal == view.Run.Hp < view.Run.MaxHp, "가득 차면 회복할 수 없다");
                e.Button("Rest_1", heal, "회복", "HP +" + Math.Min(24, view.Run.MaxHp - view.Run.Hp)).Button("Rest_2", true, "노드 버프").Button("Rest_3", purifiable.Count > 0, "정화");
                if (!heal) e.Text("Rest_1", "HP가 가득함");
                foreach (var buff in view.Rest.BuffCandidates) e.Body("Rest_2", Name(buff.Id));
                if (purifiable.Count == 0) e.Text("Rest_3", "정화할 디버프 없음");
                foreach (var debuff in purifiable) e.Body("Rest_3", Name(debuff.DefinitionId));
            }
            else
            {
                Assert(view.Rest.BuffCandidates.Count == 3, "버프 후보 3개");
                e.Button("RestBack", true, "뒤로");
                for (int i = 1; i <= 3; i++) e.Button("Rest_" + i, true, Name(view.Rest.BuffCandidates[i - 1].Id));
            }
            if (choice > 0) e.Framed("Rest_" + choice).Text("Rest_" + choice, "✓ 선택됨");
            return e;
        }

        internal Imp099Expect Result(RunViewModel view)
        {
            var run = view.Receipt.Snapshot;
            string key = run.Outcome == RunOutcome.Victory ? "victory" : run.Outcome == RunOutcome.Forfeit ? "abandoned" : run.DefeatCause == RunDefeatCause.RunDeckEmpty ? "defeat_deck" : "defeat_hp";
            long seconds = run.ActivePlayMilliseconds / 1000;
            var e = new Imp099Expect().Text("ResultTitle", Text("ui.result." + key))
                .Text("ResultRun", Class(run.ClassId), "난이도 " + Text("ui.class.difficulty_normal"), run.ReachedFloor == 0 ? "들어간 칸 없음" : run.ReachedFloor + "층 " + run.ReachedNode + "번")
                .Text("ResultStats", "완료 노드 " + run.CompletedNodeCount, "처치 " + run.EnemyKillCount, "플레이 시간", (seconds / 60 % 60).ToString("00") + ":" + (seconds % 60).ToString("00"))
                .Button("ResultDeck", true, "최종 덱 " + run.FinalDeck.Count).Button("ResultToTitle", true, "타이틀로").Text("ResultNewsTitle", "새로 열린 것").Body("KeyHint", "Enter 타이틀로");
            foreach (string id in run.FinalRelicIds) e.Text("Relic_" + id, Name(id));
            if (run.BossKills.Count == 0) e.Body("ResultBosses", "없음");
            foreach (var boss in run.BossKills) e.Body("ResultBosses", boss.Floor + "층 " + Name(boss.BossDefinitionId));
            foreach (string id in view.Receipt.NewUnlockIds) e.Body("ResultNews", Class(id));
            foreach (string id in view.Receipt.NewAchievementIds) e.Body("ResultNews", Text("ach." + id + ".name"));
            if (view.Receipt.NewUnlockIds.Count + view.Receipt.NewAchievementIds.Count == 0) e.Body("ResultNews", "없음");
            return e;
        }

        // ===== 창 =====

        /// <summary>POP-02. 넘겨야 보이는 칸도 목록에서 닿을 수 있어야 한다.</summary>
        internal Imp099Expect Cards(string title, IEnumerable<RunCardView> cards, string accept = null, int picked = -1, bool tipped = false)
        {
            var e = new Imp099Expect().Text("DialogTitle", title).Button("CardsClose", true, accept == null ? "닫기" : "취소");
            // 초점이 놓인 카드의 짧은 상세는 옆 칸 위에 뜬다. 다른 칸으로 옮기면 사라진다 (TIP-01: 가장 위에 그리되 클릭을 받지 않는다).
            e.Over("Tip");
            foreach (var card in cards) e.Button("Card_" + card.InstanceId, true, tipped ? new string[0] : Card(card.CardId));
            if (accept == null) return e.Absent("CardsAccept");
            e.Button("CardsAccept", picked >= 0, accept).Text("DialogTitle", (picked >= 0 ? 1 : 0) + "/1");
            return picked >= 0 ? e.Framed("Card_" + picked) : e;
        }

        /// <summary>TIP-01. 아래 화면 위에 뜨고 전체 설명을 보인다.</summary>
        internal static Imp099Expect Tip(string title, params string[] body)
        {
            var e = new Imp099Expect().Over("Tip").Body("TipBody", body);
            return title == null ? e : e.Text("TipTitle", title);
        }

        internal Imp099Expect CardTip(string id) => Tip(Name(id), _text.CardDescription(id));
        internal Imp099Expect RelicTip(string id) => Tip(Name(id), _text.RelicDescription(id));
        internal Imp099Expect DebuffTip(RunBuffView debuff) => Tip(Name(debuff.DefinitionId), "수치 " + debuff.Value, debuff.Purifiable ? "정화할 수 있습니다" : "정화할 수 없습니다");

        internal Imp099Expect Pause(RunSummaryView run) => new Imp099Expect().Text("DialogTitle", "일시정지")
            .Body("PauseSummary", Class(run.ClassId), run.Floor + "층 " + run.Node + "번", "HP " + run.Hp + "/" + run.MaxHp, "골드 " + run.Gold)
            .Button("ResumeGame", true, "계속").Button("PauseDeck", true, "런 덱").Button("PauseSettings", true, "설정").Button("OpenForfeit", true, "런 포기").Button("PauseToTitle", true, "타이틀로");

        /// <param name="monitor">해상도를 고른 적이 없을 때 쓰는 모니터 크기.</param>
        internal Imp099Expect Settings(AppSettings settings, (int width, int height) monitor)
        {
            var e = new Imp099Expect().Text("DialogTitle", "설정").Button("SettingsGuides", true, "안내 다시 보기").Button("SettingsDefaults", true, "기본값").Button("SettingsClose", true, "닫기").Button("SettingsApply", false, "적용")
                .Text("Setting_RatioLabel", "화면 비율").Text("Setting_Ratio", "16:9 고정");
            foreach (var (name, label, value) in new[]
            {
                ("Resolution", "해상도", (settings.Width == 0 ? monitor.width : settings.Width) + " × " + (settings.Height == 0 ? monitor.height : settings.Height)),
                ("Mode", "화면 모드", settings.Mode == AppScreenMode.FullScreen ? "전체 화면" : settings.Mode == AppScreenMode.Window ? "창" : "테두리 없는 전체 화면"),
                ("VSync", "수직 동기화", settings.VSync ? "켬" : "끔"),
                ("Color", "색약 모드", settings.ColorMode == AppColorMode.Off ? "끔" : settings.ColorMode == AppColorMode.RedGreen ? "적록 보정" : "청황 보정"),
                ("Guide", "게임 안내", settings.TutorialEnabled ? "켬" : "끔")
            }) e.Text("Setting_" + name + "Label", label).Button("Setting_" + name, true, value).Button("Setting_" + name + "Prev").Button("Setting_" + name + "Next");
            return e;
        }

        internal static Imp099Expect Confirm(string title, string body, string accept) => new Imp099Expect().Text("DialogTitle", title).Body("ConfirmText", body).Button("ConfirmAccept", true, accept).Button("ConfirmCancel", true, "취소");

        /// <summary>POP-01. 허용 버튼은 RD-20 §11.2 표 그대로다. 나머지 버튼은 없어야 한다.</summary>
        internal static Imp099Expect Error(RunError error, params string[] buttons)
        {
            var e = new Imp099Expect().Text("DialogTitle", RunErrorText.Title(error)).Body("ErrorText", RunErrorText.Body(error), "오류 코드");
            foreach (string name in new[] { "RetryBattle", "RetrySave", "ErrorToTitle", "ErrorQuit" })
                if (buttons.Contains(name)) e.Button(name, true, name == "RetrySave" ? "다시 시도" : name == "RetryBattle" ? "전투 재시도" : name == "ErrorToTitle" ? "타이틀로" : "게임 종료");
                else e.Absent(name);
            return e;
        }

        internal static Imp099Expect Saving(string text) => new Imp099Expect().Text("SavingText", text);

        internal Imp099Expect Offer() => new Imp099Expect().Text("DialogTitle", Text("ui.guide.ask")).Button("GuideShow", true, Text("ui.guide.show")).Button("GuideSkip", true, Text("ui.guide.skip"));

        internal Imp099Expect GuideList(string reading)
        {
            var e = new Imp099Expect().Text("GuideReadTitle", Text("guide." + reading + ".title")).Body("GuideReadBody", Text("guide." + reading + ".body")).Button("GuideRestart", true, "처음부터 다시").Button("GuideListClose", true, "닫기");
            foreach (string id in GuideFlow.Ids) e.Button("Guide_" + id, true, Text("guide." + id + ".title"));
            return e;
        }

        /// <summary>OVL-04. 아래 화면은 그대로 보이고, 안내 창이 덮은 곳만 가린다.</summary>
        internal Imp099Expect Guide(string id)
        {
            var group = GuideFlow.Ids.Where(i => i[0] == id[0]).ToList();
            return new Imp099Expect().Over("GuideBubble", "GuideTarget", "PauseShield").Text("GuideTitle", Text("guide." + id + ".title")).Body("GuideBody", Text("guide." + id + ".body"))
                .Body("GuideProgress", (group.IndexOf(id) + 1) + "/" + group.Count)
                .Button("GuideNext", true, Text("ui.guide.next")).Button("GuideClose", true, Text("ui.guide.close")).Button("GuideDisable", true, Text("ui.guide.disable_all"));
        }

        // ===== 전투 (DC-UI-BTL-01~18) =====

        /// <param name="aiming">대상을 고르는 중. 고를 수 없는 칸은 까닭이 상태 줄을 덮는다.</param>
        /// <param name="zoom">확대한 손패 번호(1부터). 아래 손패와 조작 줄은 가려질 수 있다 (§7.4.1).</param>
        internal Imp099Expect Battle(BattleScreenSnapshot snap, bool aiming = false, int zoom = 0)
        {
            var e = new Imp099Expect().Text("Top", snap.Floor + "층", "턴 " + snap.Turn, "덱 " + snap.DrawCount, "버림 " + snap.DiscardCount, "소멸 " + snap.ExhaustCount)
                .Text("Player", "플레이어", "HP " + snap.Hp + "/" + snap.MaxHp).Button("BattlePause").Button("Pile_기록", true, "기록").Button("Pile_덱", true, "덱").Button("Pile_버림", true, "버림").Button("Pile_소멸", true, "소멸");
            if (snap.PlayerShield > 0) e.Text("Player", "보호막 " + snap.PlayerShield);
            if (snap.IncomingDamage > 0) e.Text("Player", "예상 피해 " + snap.IncomingDamage);
            foreach (var use in snap.Relics) e.Text("Relic_" + use.RelicId, Name(use.RelicId), use.Scope == RelicLimitScope.Round || use.Scope == RelicLimitScope.Battle || use.Scope == RelicLimitScope.ShopVisit ? use.Used ? "0/1" : "1/1" : Name(use.RelicId));
            foreach (var buff in snap.NodeBuffs) e.Text("Buff_" + buff.DefinitionId, Name(buff.DefinitionId), buff.RemainingNodes + "노드");
            foreach (var debuff in snap.FloorDebuffs) e.Text("Debuff_" + debuff.InstanceSequence, Name(debuff.DefinitionId), debuff.Value.ToString());
            e.Row("RelicZone", snap.Relics.Select(r => "Relic_" + r.RelicId).ToArray());
            if (snap.NodeBuffs.Any()) e.Text("BuffZoneLabel", "노드 버프").Row("BuffZone", snap.NodeBuffs.Select(b => "Buff_" + b.DefinitionId).ToArray()); else e.Absent("BuffZone");
            if (snap.FloorDebuffs.Any()) e.Text("DebuffZoneLabel", "층 디버프").Row("DebuffZone", snap.FloorDebuffs.Select(d => "Debuff_" + d.InstanceSequence).ToArray()); else e.Absent("DebuffZone");
            Statuses(e, "Player", snap.PlayerStatuses);
            for (int i = 0; i < snap.Allies.Length; i++) Unit(e, "Ally_" + (i + 1), snap.Allies[i], aiming, false);
            for (int i = 0; i < snap.Enemies.Length; i++)
            {
                Unit(e, "Enemy_" + (i + 1), snap.Enemies[i], aiming, false);
                if (!snap.Enemies[i].Occupied) continue;
                Intent(e, "Intent_" + (i + 1), snap.Enemies[i]);
                if (!aiming) Notices(e, "Enemy_" + (i + 1), "Intent_" + (i + 1), snap.Enemies[i].IntentInfo);
                if (snap.BossBattle) e.Text("Enemy_" + (i + 1), "하수인");
            }
            if (snap.BossBattle)
            {
                e.Absent("Reserve");
                Unit(e, "Boss", snap.Boss, aiming, true);
                Intent(e, "BossIntent", snap.Boss);
                if (!aiming) Notices(e, "Boss", "BossIntent", snap.Boss.IntentInfo);
                if (!aiming) e.Text("BossInfo", "행동 " + snap.Boss.BossInfo.Step + "단계");
                if (!aiming && snap.Boss.BossInfo.PhaseCount > 1) e.Text("BossInfo", "페이즈 " + snap.Boss.BossInfo.Phase + "/" + snap.Boss.BossInfo.PhaseCount);
            }
            else
            {
                e.Absent("Boss").Text("Reserve", "대기 적 " + snap.QueuedEnemyCount);
                if (snap.QueuedEnemyCount == 0) e.Text("Reserve", "모두 등장");
            }
            for (int i = 1; i <= 3; i++)
                if (i <= snap.Traps.Length) e.Text("Trap_" + i, i.ToString(), Name(snap.Traps[i - 1].CardId), "시");
                else e.Text("Trap_" + i, "함정 " + i, "빈 칸");
            if (zoom > 0)
            {
                e.Over("HandZoom");
                Hand(e, "HandZoom", snap.Hand[zoom - 1]);
                return e;
            }
            for (int i = 1; i <= snap.Hand.Length; i++) Hand(e, "Card_" + i, snap.Hand[i - 1]);
            e.Text("Crystal", "크리스탈 " + snap.Crystal).Button("EndTurn", null, "턴 종료", "Space").Button("AutoAttack", null, "전체 자동 공격 (A)");
            if (snap.AttacksLeft > 0) e.Text("AutoAttack", "남은 공격 " + snap.AttacksLeft).Text("EndTurn", "공격 " + snap.AttacksLeft);
            if (snap.PlayableCards > 0) e.Text("EndTurn", "카드 " + snap.PlayableCards);
            if (aiming) e.Over("NoTarget", "ReasonStrip");
            return e;
        }

        void Unit(Imp099Expect e, string name, SlotView slot, bool aiming, bool boss)
        {
            if (!slot.Occupied) { if (!boss) e.Text(name, "빈 칸"); return; }
            e.Text(name, "HP " + slot.Hp + "/" + slot.MaxHp, "ATK " + slot.Atk, "DEF " + slot.Def);
            if (aiming) return;
            e.Text(name, Name(slot.DataId));
            if (slot.Shield > 0) e.Text(name, "보호막 " + slot.Shield);
            Statuses(e, name, slot.Statuses);
            // 기본값과 다르면 ↑·↓와 색을 함께, 같으면 아무것도 없다 (RD-20 §6.2).
            foreach (var (stat, value, change) in new[] { ("ATK ", slot.Atk, slot.Atk - slot.AtkParts[0].Amount), ("DEF ", slot.Def, slot.Def - slot.DefParts[0].Amount) })
            {
                string arrow = change > 0 ? "↑" : change < 0 ? "↓" : "";
                if (arrow != "") e.Text(name + "/Stats", stat + value + arrow);
                e.Never(name + "/Stats", new[] { "↑", "↓" }.Where(a => a != arrow).Select(a => stat + value + a).ToArray());
            }
            e.Emphasis(name + "/Stats");
            if (slot.Readiness == AttackReadiness.Ready && name.StartsWith("Ally", StringComparison.Ordinal)) e.Text(name, "공격 " + slot.AttacksLeft + "회");
            if (slot.Readiness == AttackReadiness.Waiting && name.StartsWith("Ally", StringComparison.Ordinal)) e.Text(name, "다음 라운드");
            if (slot.Evolution != null) e.Text(name, slot.Evolution.NeedsSeed ? "씨앗 필요" : "진화 " + slot.Evolution.Progress + "/" + slot.Evolution.Required);
        }

        /// <summary>한 칸에 늘 보이는 상태의 수. 공식 범위는 4~5개(RD-20 §13), 제품은 4개로 정했다.</summary>
        const int StatusesShown = 4;

        void Statuses(Imp099Expect e, string name, StatusView[] statuses)
        {
            if (statuses.Length > 0) e.Rest(name + "/Statuses", statuses.Select(Status).ToArray(), StatusesShown); else e.Times(new[] { name + "/Statuses" }, ".", 0);
        }

        /// <summary>한도가 있는 공식 특성 44종이 화면에 적혀야 하는 말. `RD-15`의 조건·대상·효과를 손으로 옮겼다. 제품의 문구 키를 거치지 않는다.</summary>
        internal static readonly Dictionary<string, string> TraitWords = new Dictionary<string, string>
        {
            ["EFF.MON.BEA.EV02"] = "처치 시 ATK 증가",
            ["EFF.MON.BEA.EV03"] = "직접 공격 후 맞은 적에게 중독",
            ["EFF.MON.BEA.EV04"] = "처치 시 추가 공격",
            ["EFF.MON.BEA.EV05"] = "다른 아군 진화 시 진화한 아군에게 강화",
            ["EFF.MON.BEA.EV06"] = "턴 시작 시 보호막",
            ["EFF.MON.BEA.EV07.A"] = "처치 시 ATK 증가",
            ["EFF.MON.BEA.EV07.B"] = "처치 시 추가 공격",
            ["EFF.MON.BEA.NM05"] = "직접 공격 후 맞은 적에게 중독",
            ["EFF.MON.BEA.NM07"] = "처치 시 보호막",
            ["EFF.MON.BEA.NM09"] = "처치 시 ATK 증가",
            ["EFF.MON.BEA.NM14"] = "다른 아군 진화 시 진화한 아군에게 보호막",
            ["EFF.MON.BEA.TP01"] = "다른 아군 진화 시 진화한 아군에게 강화",
            ["EFF.MON.BEA.TP02"] = "턴 시작 시 보호막",
            ["EFF.MON.BEA.TP03.A"] = "처치 시 ATK 증가",
            ["EFF.MON.BEA.TP03.B"] = "처치 시 추가 공격",
            ["EFF.MON.COM.G26"] = "턴 시작 시 먼저 나온 다른 아군에게 보호막",
            ["EFF.MON.ELE.FS01.B"] = "직접 공격 후 맞은 적에게 화상",
            ["EFF.MON.ELE.FS03"] = "처치 시 추가 공격",
            ["EFF.MON.ELE.FS04"] = "직접 공격을 받은 뒤 공격한 적에게 화상",
            ["EFF.MON.ELE.FS05"] = "턴 시작 시 보호막",
            ["EFF.MON.ELE.NM08"] = "직접 공격 후 맞은 적에게 화상",
            ["EFF.MON.ELE.NM15"] = "융합 결과 배치 시 융합 결과에게 보호막",
            ["EFF.MON.ELE.TP01.B"] = "융합 결과 배치 시 모든 적 몬스터에게 화상",
            ["EFF.MON.ELE.TP02.A"] = "직접 공격을 받은 뒤 공격한 적에게 화상",
            ["EFF.MON.ELE.TP02.B"] = "턴 시작 시 보호막",
            ["EFF.MON.ELE.TP03.B"] = "융합 결과 배치 시 융합 결과에게 강화",
            ["EFF.MON.HOL.NM07"] = "턴 시작 시 가장 많이 다친 다른 아군에게 회복",
            ["EFF.MON.HOL.NM12"] = "다른 아군 부활 시 부활한 아군에게 보호막",
            ["EFF.MON.HOL.NM13"] = "다른 아군 부활 시 먼저 나온 적에게 피해",
            ["EFF.MON.HOL.TP01.A"] = "자신이 부활하면 다른 모든 아군에게 회복",
            ["EFF.MON.HOL.TP01.B"] = "다른 아군 부활 시 부활한 아군에게 강화",
            ["EFF.MON.HOL.TP02.A"] = "소환 시 다른 모든 아군에게 회복",
            ["EFF.MON.HOL.TP02.B"] = "턴 시작 시 가장 많이 다친 다른 아군에게 회복",
            ["EFF.MON.HOL.TP03.A"] = "소환·부활 시 보호막",
            ["EFF.MON.HOL.TP03.B"] = "다른 아군 회복 시 보호막",
            ["EFF.MON.NEC.NM06"] = "직접 공격 후 맞은 적에게 중독",
            ["EFF.MON.NEC.NM07"] = "직접 공격 후 맞은 적에게 중독",
            ["EFF.MON.NEC.NM09"] = "다른 아군 사망 시 보호막",
            ["EFF.MON.NEC.NM11"] = "다른 아군 사망 시 ATK 증가",
            ["EFF.MON.NEC.NM15"] = "다른 아군 토큰 사망 시 ATK 증가",
            ["EFF.MON.NEC.TK03"] = "직접 공격 후 맞은 적에게 중독",
            ["EFF.MON.NEC.TP01.B"] = "다른 아군 희생 시 모든 적 몬스터에게 중독",
            ["EFF.MON.NEC.TP02.B"] = "턴 시작 시 토큰 생성",
            ["EFF.MON.NEC.TP03.B"] = "다른 아군 희생 시 ATK 증가"
        };

        internal static string LimitLine(TraitLimitView l) => (TraitWords.TryGetValue(l.EffectId, out var words) ? words : "계약에 없는 특성 " + l.EffectId) + ": "
            + (l.Scope == TraitLimitScope.Round ? "이번 라운드 " : l.Scope == TraitLimitScope.Entity ? "이 개체, 전투당 " : "이 카드, 전투당 ") + l.Remaining + "/" + l.Max;

        /// <summary>보정 내역 한 줄. 출처와 수치를 저마다 적으므로 하나가 빠지거나 겹치거나 바뀌면 줄이 달라진다.</summary>
        string StatLine(string stat, int value, IReadOnlyList<StatPartView> parts)
        {
            string From(StatPartView part)
            {
                switch (part.Kind)
                {
                    case StatPartKind.Combat: return "이번 전투";
                    case StatPartKind.Timed: return part.Rounds + "라운드 효과";
                    case StatPartKind.NodeBuff: return Name(part.DefinitionId);
                    case StatPartKind.Position: return "앞자리";
                    case StatPartKind.Relic: return "유물";
                    default: throw new ArgumentOutOfRangeException();
                }
            }
            string arrow = value > parts[0].Amount ? "↑" : value < parts[0].Amount ? "↓" : "";
            return stat + " " + value + arrow + " (기본 " + parts[0].Amount + string.Concat(parts.Skip(1).Select(p => ", " + From(p) + " " + (p.Amount > 0 ? "+" : "−") + Math.Abs(p.Amount))) + ")";
        }

        string StatusLine(StatusView status)
        {
            string name = _text.StatusName(status);
            if (status.InRounds) return name + " " + status.Amount + "라운드";
            if (status.Amount == 0) return name + " (전장에 있는 동안)";
            return name + " " + status.Amount + (name == "화상" ? " (라운드마다 1 감소)" : " (줄지 않음)");
        }

        /// <summary>보정 내역, 상태 전체와 기간, 특성의 조건·대상·효과와 남은 횟수. 저마다 정확히 한 번씩, 그 밖의 것은 없어야 한다.</summary>
        internal Imp099Expect Facts(Imp099Expect e, string at, SlotView slot)
        {
            var box = new[] { at };
            foreach (var (stat, value, parts) in new[] { ("ATK", slot.Atk, slot.AtkParts), ("DEF", slot.Def, slot.DefParts) })
            {
                if (parts.Count > 1) e.Once(box, StatLine(stat, value, parts));
                e.Times(box, stat + @"\d+[↑↓]?\(기본", parts.Count > 1 ? 1 : 0);
            }
            StatusFacts(e, at, slot.Statuses);
            return LimitFacts(e, at, slot.TraitLimits);
        }

        internal Imp099Expect StatusFacts(Imp099Expect e, string at, StatusView[] statuses) => e.Once(new[] { at }, statuses.Select(StatusLine).ToArray())
            .Times(new[] { at }, @"(?:화상|중독|약화|취약|도발|속박|기절)(?:\d+라운드|\d+\(라운드마다1감소\)|\d+\(줄지않음\)|\(전장에있는동안\))", statuses.Length);

        internal static Imp099Expect LimitFacts(Imp099Expect e, string at, IReadOnlyList<TraitLimitView> limits) => e.Once(new[] { at }, limits.Select(LimitLine).ToArray())
            .Times(new[] { at }, @"(?:이번라운드|이개체,전투당|이카드,전투당)\d+/\d+", limits.Count);

        /// <summary>전투 칸에 올리면 뜨는 짧은 상세.</summary>
        internal Imp099Expect UnitTip(SlotView slot) => Facts(Tip(Name(slot.DataId)), "TipBody", slot);

        /// <summary>플레이어 칸의 짧은 상세: 상태 전부.</summary>
        internal Imp099Expect PlayerTip(StatusView[] statuses) => StatusFacts(Tip("플레이어"), "TipBody", statuses);

        string Status(StatusView status) => _text.StatusName(status) + (status.Amount > 0 ? status.Amount.ToString() : "");

        /// <summary>유닛 상세: 능력치와 칸에서 말줄임한 상태 전부.</summary>
        internal Imp099Expect UnitDetail(SlotView slot) => Facts(Modal(false, new[] { Name(slot.DataId), "HP " + slot.Hp + "/" + slot.MaxHp, "ATK " + slot.Atk, "DEF " + slot.Def }.Concat(slot.TraitLimits.Count > 0 ? new[] { "남은 횟수 / 최대 횟수" } : new string[0]).ToArray()), "Modal", slot);

        /// <summary>예고에 붙는 조건. 저마다 따로, 있으면 한 번 보이고 없으면 안 보인다 (RD-20 §9.1).</summary>
        internal static Imp099Expect Notices(Imp099Expect e, string slotName, string intentName, IntentView intent)
        {
            var at = new[] { slotName, intentName };
            e.Times(at, "대상변경예정", intent.WillRetarget ? 1 : 0).Times(at, "차단예정", intent.Blocked ? 1 : 0).Times(at, "처형위험!", intent.ExecuteRisk ? 1 : 0)
                .Times(at, "변경가능", intent.CanChange && !intent.WillRetarget ? 1 : 0).Times(at, "발동함정", intent.Traps.Length > 0 ? 1 : 0);
            return intent.Traps.Length > 0 ? e.Once(at, "발동 함정 " + string.Join("·", intent.Traps)) : e;
        }

        /// <summary>행동 예고의 종류와 수치 (DC-UI-BTL-05·06).</summary>
        void Intent(Imp099Expect e, string name, SlotView slot)
        {
            var intent = slot.IntentInfo;
            if (slot.ExecuteAuraTurns > 0) { e.Text(name, "처형 오라 " + slot.ExecuteAuraTurns); return; }
            string target = intent.TargetsPlayer ? "플레이어" : intent.TargetDataId == null ? null : Name(intent.TargetDataId);
            if (intent.WillRetarget) { e.Never(name, "→"); if (target != null) e.Never(name, target); }
            else if (target != null && (intent.Action == IntentAction.Attack || intent.Action == IntentAction.Execution)) e.Once(new[] { name }, "→ " + target).Times(new[] { name }, "→", 1);
            string hits = (intent.DamageKnown ? intent.Damage.ToString() : "") + (intent.Repeat > 1 ? "×" + intent.Repeat : "");
            switch (intent.Action)
            {
                case IntentAction.Waiting: e.Text(name, "행동 없음"); break;
                case IntentAction.Attack: e.Text(name, "공격 " + hits); break;
                case IntentAction.Execution: e.Text(name, "처형 " + hits); break;
                case IntentAction.Area: e.Text(name, "광역 " + hits); break;
                case IntentAction.Summon: e.Text(name, "소환 " + intent.SummonRequest); break;
                case IntentAction.Curse: e.Text(name, "저주"); break;
                case IntentAction.Status: e.Text(name, "상태 부여"); break;
                case IntentAction.Buff: e.Text(name, "강화"); break;
                case IntentAction.Special: e.Text(name, "특수"); break;
                case IntentAction.Disabled: e.Text(name, "행동 불가"); break;
            }
        }

        /// <summary>적에 올렸을 때의 예고와 연결선. 선은 빈 칸 위를 지나갈 수 있다.</summary>
        internal Imp099Expect IntentLinks(BattleScreenSnapshot snap, int enemy, params string[] targets)
        {
            var intent = snap.Enemies[enemy - 1].IntentInfo;
            var e = new Imp099Expect().Over("Links").Links("Enemy_" + enemy, targets).Traps(intent.Traps.Select(t => "Trap_" + t).ToArray());
            Intent(e, "Intent_" + enemy, snap.Enemies[enemy - 1]);
            Notices(e, "Enemy_" + enemy, "Intent_" + enemy, intent);
            return e;
        }

        void Hand(Imp099Expect e, string name, HandCardView card)
        {
            e.Text(name, "비용 " + card.Cost, Name(card.CardId));
            if (card.IsDiscounted) e.Text(name, (card.BaseCost - card.Cost).ToString());
            if (card.Type != CardType.Monster) return;
            var data = _official.Cards.Get(card.CardId);
            e.Text(name, "HP " + data.Hp, "ATK " + data.Atk);
            if (data.Def > 0) e.Text(name, "DEF " + data.Def);
        }

        /// <summary>전투의 목록 창과 상세 창.</summary>
        internal static Imp099Expect Modal(bool list, params string[] body)
        {
            var e = new Imp099Expect().Text("Modal", body);
            return list ? e.Button("Cancel", true, "취소").Absent("Confirm") : e.Button("Confirm", true, "닫기");
        }

        /// <summary>전투 상세 (TIP-01): 자르지 않은 설명 전체.</summary>
        internal Imp099Expect CardDetail(string id) => Modal(false, Name(id), _text.CardDescription(id));
    }
}
