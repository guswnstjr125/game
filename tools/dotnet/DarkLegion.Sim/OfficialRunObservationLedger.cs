using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 런 하나에서 관측이 말해야 하는 것을 <b>관측기를 거치지 않고</b> 다시 만든 장부 (IMP-063 EXEC-06 PM-R01).
    /// 권위는 실행된 런 명령, 공식 저장(v4)에 남은 보상·상점·이벤트·카드 번호 기록, 전투 시작·종료 상태 스냅샷이다.
    /// 관측값끼리의 일치나 같은 객체 참조는 근거로 쓰지 않는다. 권위끼리 맞지 않거나 근거가 없으면 추정하지 않고 사유를 남긴다.
    /// 외부 위변조 방지나 완전 재실행은 하지 않는다 (승인된 L03 제한).
    /// </summary>
    internal sealed class OfficialRunObservationLedger
    {
        private readonly struct CardChange : IEquatable<CardChange>
        {
            public readonly int InstanceId;
            public readonly string CardId, Route, NodeId;
            public CardChange(int instanceId, string cardId, string route, string nodeId)
            {
                InstanceId = instanceId; CardId = cardId ?? string.Empty; Route = route ?? string.Empty; NodeId = nodeId ?? string.Empty;
            }
            public bool Equals(CardChange o) => InstanceId == o.InstanceId && CardId == o.CardId && Route == o.Route && NodeId == o.NodeId;
            public override bool Equals(object o) => o is CardChange c && Equals(c);
            public override int GetHashCode() => InstanceId;
            public override string ToString() => $"#{InstanceId.ToString(CultureInfo.InvariantCulture)}:{CardId}:{Route}:{NodeId}";
        }

        /// <summary>명령과 공식 기록으로 정해지는 카드 획득 한 건. 확률로 정해지는 카드는 가능한 ID 조건만 안다.</summary>
        private sealed class ExpectedGain
        {
            public string Route, NodeId, Description;
            public Func<string, bool> Matches;
            /// <summary>확률로 생기지 않을 수도 있는 획득 (저주받은 상자의 40%).</summary>
            public bool Optional;
        }

        private readonly OfficialSimResult _result;
        private readonly OfficialProductCatalog _catalog;
        private readonly OfficialRunSaveDTO _save;
        private readonly OfficialCommandExecutionRecord[] _commands;
        private readonly List<string> _authorityIssues = new List<string>();
        private readonly List<ExpectedGain> _gains = new List<ExpectedGain>();
        private readonly Dictionary<int, int> _removalCommands = new Dictionary<int, int>();
        private readonly List<CardChange> _acquisitions = new List<CardChange>();
        private readonly List<CardChange> _removals = new List<CardChange>();
        private readonly List<(string card, bool picked, string context)> _offers = new List<(string, bool, string)>();
        private readonly List<OfficialEventObservation> _events = new List<OfficialEventObservation>();
        private readonly List<(string id, string node)> _buffs = new List<(string, string)>();
        private int _shopRefreshes;

        private OfficialRunObservationLedger(OfficialSimResult result, OfficialProductCatalog catalog, OfficialRunSaveDTO save)
        {
            _result = result;
            _catalog = catalog;
            _save = save;
            _commands = result.CommandExecutions.Where(c => c != null && c.BattleIndex < 0 && c.Command != null).ToArray();
            WalkRunCommands();
            ResolveCards();
        }

        /// <summary>관측(텔레메트리)과 따로 전달된 카드 제시 목록이 권위 장부와 다른 점. 비어 있으면 일치한다.</summary>
        public static IReadOnlyList<string> Verify(
            OfficialSimResult result, OfficialRunTelemetry telemetry, IEnumerable<OfficialCardOfferObservation> suppliedOffers, OfficialProductCatalog catalog)
        {
            var issues = new List<string>();
            if (result == null) return issues;
            var offers = suppliedOffers?.ToArray();
            if (telemetry != null) VerifyRelics(result, telemetry, issues);

            if (result.IsStandaloneBattle)
            {
                if (offers != null && offers.Length > 0
                    || telemetry != null && (telemetry.CardAcquisitions.Count > 0 || telemetry.CardRemovals.Count > 0 || telemetry.CardOffers.Count > 0
                        || telemetry.Events.Count > 0 || telemetry.NodeBuffs.Count > 0 || telemetry.ShopSealOpportunities != 0 || telemetry.ShopSealTriggers != 0))
                    issues.Add("TELEMETRY_STANDALONE_BATTLE_HAS_RUN_OBSERVATIONS");
                return issues;
            }
            if (telemetry == null && (offers == null || offers.Length == 0)) return issues;

            OfficialRunSaveDTO save = null;
            string error = "FINAL_RUN_SNAPSHOT_MISSING";
            if (catalog == null || result.FinalRunSnapshot == null || !result.FinalRunSnapshot.TryGetParsedSaveDto(out save, out error))
            {
                issues.Add("TELEMETRY_AUTHORITY_UNAVAILABLE:" + (catalog == null ? "CATALOG_MISSING" : error));
                return issues;
            }
            var ledger = new OfficialRunObservationLedger(result, catalog, save);
            issues.AddRange(ledger._authorityIssues);
            if (telemetry != null) ledger.VerifyTelemetry(telemetry, issues);
            if (offers != null) ledger.VerifyOffers(offers, "SUPPLIED_CARD_OFFERS", issues);
            return issues;
        }

        // ---------- 권위 재구성 ----------

        private void WalkRunCommands()
        {
            for (int i = 0; i < _commands.Length;)
            {
                string node = _commands[i].NodeId;
                int end = i;
                while (end < _commands.Length && _commands[end].NodeId == node) end++;
                WalkNode(node, i, _commands.Skip(i).Take(end - i).Select(c => c.Command).ToArray(), isLastNode: end == _commands.Length);
                i = end;
            }
        }

        private void WalkNode(string node, int start, OfficialSimCommand[] commands, bool isLastNode)
        {
            var session = _save.EventSessions.SingleOrDefault(s => s.NodeId == node);
            if (session != null) WalkEvent(session, commands, isLastNode);
            int? requested = null;
            for (int i = 0; i < commands.Length; i++)
            {
                var command = commands[i];
                switch (command.Kind)
                {
                    case OfficialSimCommandKind.ConfirmRewardCard:
                    case OfficialSimCommandKind.SkipRewardCard:
                        AddReward(node, command.Kind == OfficialSimCommandKind.ConfirmRewardCard ? command.ChoiceIndex : null, special: false);
                        break;
                    case OfficialSimCommandKind.ConfirmSpecialRewardCard:
                    case OfficialSimCommandKind.SkipSpecialRewardCard:
                        AddReward(node, command.Kind == OfficialSimCommandKind.ConfirmSpecialRewardCard ? command.ChoiceIndex : null, special: true);
                        break;
                    case OfficialSimCommandKind.ShopBuyOffer:
                        var offer = _save.ShopVisits.Where(v => v.NodeId == node).SelectMany(v => v.Offers)
                            .SingleOrDefault(o => o.Sold && o.OfferId == command.TargetId);
                        if (offer == null) _authorityIssues.Add($"AUTHORITY_SHOP_PURCHASE_NOT_IN_SAVE:{node}:{command.TargetId}");
                        else if (offer.Kind == OfficialShopItemKind.Card) AddGain(OfficialCardRoutes.Shop, node, offer.DefinitionId);
                        else if (offer.Kind == OfficialShopItemKind.NodeBuff) _buffs.Add((offer.DefinitionId, node));
                        break;
                    case OfficialSimCommandKind.ShopRefresh:
                        _shopRefreshes++;
                        break;
                    case OfficialSimCommandKind.RestAcquireBuff:
                        _buffs.Add((command.TargetId, node));
                        break;
                    case OfficialSimCommandKind.ShopRemoveCard:
                    case OfficialSimCommandKind.ShopConfirmLethalRemove:
                    case OfficialSimCommandKind.EventSelectOption:
                        // 실제로 없어졌는지는 카드 번호 기록이 정하고, 여기서는 원인이 될 수 있는 명령만 남긴다. 치명 확인을 취소하면 원인이 아니다.
                        requested = command.RemoveCardInstanceId;
                        if (requested.HasValue) _removalCommands[requested.Value] = start + i;
                        break;
                    case OfficialSimCommandKind.ShopCancelLethalRemove:
                    case OfficialSimCommandKind.EventCancelLethal:
                        if (requested.HasValue) _removalCommands.Remove(requested.Value);
                        break;
                }
            }
        }

        private void AddReward(string node, int? choice, bool special)
        {
            string route = special ? OfficialCardRoutes.SpecialEventReward : OfficialCardRoutes.BattleReward;
            var reward = _save.FixedBattleRewards.SingleOrDefault(r => r.NodeId == node && r.Confirmed && (r.Kind == BattleRewardKind.SpecialEventBattle) == special);
            if (reward == null) { _authorityIssues.Add($"AUTHORITY_REWARD_NOT_IN_SAVE:{node}:{route}"); return; }
            string picked = choice.HasValue && choice.Value >= 0 && choice.Value < reward.CardChoices.Count ? reward.CardChoices[choice.Value] : null;
            if (choice.HasValue && picked == null || picked != reward.ClaimedCardId)
                _authorityIssues.Add($"AUTHORITY_REWARD_CHOICE_CONTRADICTS_SAVE:{node}:{picked ?? "-"}:{reward.ClaimedCardId ?? "-"}");
            AddOffers(reward.CardChoices, choice, route);
            if (picked != null) AddGain(route, node, picked);
        }

        private void AddOffers(IReadOnlyList<string> cards, int? choice, string context)
        {
            for (int i = 0; i < cards.Count; i++) _offers.Add((cards[i], choice == i, context));
        }

        private void AddGain(string route, string node, string cardId) =>
            _gains.Add(new ExpectedGain { Route = route, NodeId = node, Description = cardId, Matches = id => id == cardId });

        /// <summary>이벤트 한 곳의 조우·확정된 선택지·카드 제시·카드 획득 (`RD-12` §7). 선택지의 효과는 저장의 효과 확정 기록이 있을 때만 일어난 것으로 본다.</summary>
        private void WalkEvent(OfficialEventSessionDTO session, OfficialSimCommand[] commands, bool isLastNode)
        {
            string node = session.NodeId;
            int? selected = null, waiting = null, chosen = null;
            bool cardStep = false;
            foreach (var command in commands)
            {
                switch (command.Kind)
                {
                    case OfficialSimCommandKind.EventSelectOption: waiting = command.ChoiceIndex; break;
                    case OfficialSimCommandKind.EventCancelLethal: waiting = null; break;
                    case OfficialSimCommandKind.EventChooseCard:
                    case OfficialSimCommandKind.EventSkipCard:
                        selected ??= waiting;
                        cardStep = true;
                        chosen = command.Kind == OfficialSimCommandKind.EventChooseCard ? command.ChoiceIndex : null;
                        break;
                    default: selected ??= waiting; break; // 확인·중간 선택·전투 진입·노드 완료는 고른 선택지가 확정됐다는 뜻이다
                }
            }
            // 선택지를 고른 직후 런이 끝났으면, 그 선택이 실제로 진행됐을 때만 확정이다 (치명 확인 대기는 확정이 아니다).
            if (selected == null && waiting != null && (session.Resolved || session.AwaitingCard || session.AwaitingIntermediate || session.BattlePending || session.BranchRolled))
                selected = waiting;

            bool entered = _save.Map.NodeEventIds.TryGetValue(node, out string mapped) && mapped == session.EventId;
            if (!entered || !commands.Any(c => c.Kind == OfficialSimCommandKind.EnterNode)) _authorityIssues.Add($"AUTHORITY_EVENT_NOT_ENTERED:{node}:{session.EventId}");
            _events.Add(new OfficialEventObservation(session.EventId, node)
            {
                SelectedOption = selected,
                CausedDeath = isLastNode && (_save.CurrentHp <= 0 || _save.Outcome == RunOutcome.Defeat)
                    && commands.Length > 0 && IsEventCommand(commands[commands.Length - 1].Kind)
            });
            if (cardStep) AddOffers(selected == 2 ? session.Option2Cards : session.Option1Cards, chosen, OfficialCardRoutes.Event);

            string effect = $"Event:{node}:{session.EventId}:Opt";
            var confirmed = _save.ConfirmedNodeEffects.Where(e => e.NodeId == node && e.EffectId != null && e.EffectId.StartsWith(effect, StringComparison.Ordinal)).ToArray();
            if (confirmed.Length == 0) return;
            if (confirmed.Length > 1 || !selected.HasValue || confirmed[0].EffectId != effect + selected.Value.ToString(CultureInfo.InvariantCulture))
            {
                _authorityIssues.Add($"AUTHORITY_EVENT_OPTION_CONTRADICTS_SAVE:{node}:{confirmed[0].EffectId}");
                return;
            }

            void Gain(string description, Func<string, bool> matches, bool optional = false) =>
                _gains.Add(new ExpectedGain { Route = OfficialCardRoutes.Event, NodeId = node, Description = description, Matches = matches, Optional = optional });
            bool ClassCard(string id) => _catalog.Pools.TryGetValue("POOL.CLASS." + _save.StartClass, out var pool) && pool.Contains(id) && !_catalog.RewardCards.IsTopCard(id);
            switch (session.EventId + ":" + selected.Value.ToString(CultureInfo.InvariantCulture))
            {
                case "EVT_DEVIL_PACT:2": Gain("CUR_002|CUR_004", id => id == "CUR_002" || id == "CUR_004"); break;
                case "EVT_CURSED_CHEST:1": Gain("CUR_003", id => id == "CUR_003", optional: true); break;
                case "EVT_WANDER_MERCHANT:2": Gain("CLASS_CARD", ClassCard); break;
                case "EVT_DARK_WAGER:2": Gain("CLASS_CARD|CUR_002", id => id == "CUR_002" || ClassCard(id)); break;
                case "EVT_GRAVE_WHISPER:1": Gain("CUR_005", id => id == "CUR_005"); break;
                case "EVT_BLOOD_ALTAR:1": _buffs.Add((session.AltarBuff1, node)); break;
                case "EVT_BLOOD_ALTAR:2": _buffs.Add((session.AltarBuff2, node)); break;
            }
            if (chosen.HasValue && chosen.Value >= 0 && chosen.Value < session.Option1Cards.Count) AddGain(OfficialCardRoutes.Event, node, session.Option1Cards[chosen.Value]);
        }

        private static bool IsEventCommand(OfficialSimCommandKind kind) =>
            kind >= OfficialSimCommandKind.EventSelectOption && kind <= OfficialSimCommandKind.EventCancelLethal;

        /// <summary>
        /// 카드의 획득·보유·제거를 실행 순서대로 하나씩 확정한다. 어느 명령이 어느 번호를 만들었는지는 실행 기록의 <see cref="OfficialCommandExecutionRecord.LastCardSequence"/>가,
        /// 그 번호가 어느 카드이고 지금 폐기됐는지는 공식 저장의 카드 번호 기록이 정한다. 얻은 노드에서 만든 번호만 그 노드의 획득이 되므로,
        /// 다음 전투 전에 없어진 카드도 획득으로 남고 뒤 노드에서 얻은 같은 카드가 앞 노드의 획득으로 바뀌지 않는다.
        /// 폐기됐다는 사실이나 제거 명령만으로는 획득을 인정하지 않는다.
        /// </summary>
        private void ResolveCards()
        {
            var cards = _save.IdRegistry.Records.Where(r => r.Kind == RunInstanceKind.Card).OrderBy(r => r.Sequence).ToArray();
            int starting = _catalog.Classes.TryGetValue(_result.ClassId ?? string.Empty, out var cls) ? cls.StartDeckSize : 0;
            // 카드가 덱에 들어온 명령의 위치. 시작 덱은 첫 명령보다 앞이다.
            var issuedAt = cards.Take(starting).ToDictionary(c => c.Sequence, c => -1);
            var issued = new Queue<OfficialRunInstanceRecordDTO>(cards.Skip(starting));
            int last = starting > 0 && cards.Length > 0 ? cards[Math.Min(starting, cards.Length) - 1].Sequence : 0;
            int nextGain = 0;
            for (int i = 0; i < _commands.Length;)
            {
                string node = _commands[i].NodeId;
                var here = new Queue<OfficialRunInstanceRecordDTO>();
                for (; i < _commands.Length && _commands[i].NodeId == node; i++)
                {
                    int now = _commands[i].LastCardSequence ?? last;
                    if (now < last) _authorityIssues.Add($"AUTHORITY_CARD_SEQUENCE_REVERSED:{node}:{last}:{now}");
                    last = Math.Max(last, now);
                    for (; issued.Count > 0 && issued.Peek().Sequence <= last; here.Enqueue(issued.Dequeue())) issuedAt[issued.Peek().Sequence] = i;
                }
                for (; nextGain < _gains.Count && _gains[nextGain].NodeId == node; nextGain++)
                {
                    var gain = _gains[nextGain];
                    var card = here.Count > 0 ? here.Peek() : null;
                    if (card != null && gain.Matches(card.DefinitionId) && OfficialCardRoutes.Of(_commands[issuedAt[card.Sequence]].Command.Kind) == gain.Route)
                        _acquisitions.Add(new CardChange(here.Dequeue().Sequence, card.DefinitionId, gain.Route, node));
                    else if (!gain.Optional)
                        _authorityIssues.Add($"AUTHORITY_CARD_GAIN_NOT_IN_REGISTRY:{gain.Route}:{gain.NodeId}:{gain.Description}");
                }
                foreach (var extra in here) _authorityIssues.Add($"AUTHORITY_CARD_WITHOUT_COMMAND:{extra.Sequence}:{extra.DefinitionId}@{node}");
            }
            foreach (var extra in issued) _authorityIssues.Add($"AUTHORITY_CARD_WITHOUT_COMMAND:{extra.Sequence}:{extra.DefinitionId}");

            var removedAt = new Dictionary<int, int>();
            foreach (var gone in cards.Where(c => c.Retired))
            {
                if (!_removalCommands.TryGetValue(gone.Sequence, out int at)) { _authorityIssues.Add($"AUTHORITY_CARD_REMOVED_WITHOUT_COMMAND:{gone.Sequence}:{gone.DefinitionId}"); continue; }
                if (!issuedAt.TryGetValue(gone.Sequence, out int gainedAt) || at <= gainedAt) { _authorityIssues.Add($"AUTHORITY_CARD_REMOVED_BEFORE_GAIN:{gone.Sequence}:{gone.DefinitionId}@{_commands[at].NodeId}"); continue; }
                removedAt[gone.Sequence] = at;
                _removals.Add(new CardChange(gone.Sequence, gone.DefinitionId, OfficialCardRoutes.Of(_commands[at].Command.Kind), _commands[at].NodeId));
            }
            VerifyBattleDecks(cards, issuedAt, removedAt);
        }

        /// <summary>전투를 연 명령 시점에 갖고 있어야 할 런 카드가 그 전투의 시작 덱과 같은지 본다. 전투 안에서만 만든 카드는 번호 기록에 없으므로 대상이 아니다.</summary>
        private void VerifyBattleDecks(OfficialRunInstanceRecordDTO[] cards, IReadOnlyDictionary<int, int> issuedAt, IReadOnlyDictionary<int, int> removedAt)
        {
            for (int i = 0; i < _commands.Length; i++)
            {
                int battle = _commands[i].OpenedBattleIndex;
                var snapshot = battle >= 0 && battle < _result.Battles.Count ? _result.Battles[battle]?.InitialBattleSnapshot : null;
                if (snapshot == null) continue;
                var deck = new HashSet<string>(snapshot.Sections.Where(s => s.Key.StartsWith("Deck.", StringComparison.Ordinal))
                    .SelectMany(s => s.Value.Split('|')).Select(c => string.Join(":", c.Split(':').Take(2))), StringComparer.Ordinal);
                foreach (var card in cards)
                {
                    bool held = issuedAt.TryGetValue(card.Sequence, out int from) && from < i && !(removedAt.TryGetValue(card.Sequence, out int to) && to < i);
                    if (held == deck.Contains(card.Sequence.ToString(CultureInfo.InvariantCulture) + ":" + card.DefinitionId)) continue;
                    _authorityIssues.Add($"AUTHORITY_BATTLE_DECK_CONTRADICTS_LIFECYCLE_AT_{battle}:{card.Sequence}:{card.DefinitionId}(held={held})");
                    break;
                }
            }
        }

        private static int PositionOf(string node) =>
            node != null && node.Length > 2 && node[0] == 'F' && node.IndexOf("-N", StringComparison.Ordinal) is int dash && dash > 0
            && int.TryParse(node.Substring(1, dash - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int floor)
            && int.TryParse(node.Substring(dash + 2), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                ? floor * 100 + number : 0;

        // ---------- 관측 대조 ----------

        private void VerifyTelemetry(OfficialRunTelemetry t, List<string> issues)
        {
            CompareSequences("ACQUISITION", _acquisitions, t.CardAcquisitions.Select(a => new CardChange(a.InstanceId, a.CardId, a.Route, a.NodeId)), issues);
            CompareSequences("REMOVAL", _removals.OrderBy(r => r.InstanceId), t.CardRemovals.Select(r => new CardChange(r.InstanceId, r.CardId, r.Route, r.NodeId)).OrderBy(r => r.InstanceId), issues);
            foreach (var a in t.CardAcquisitions)
            {
                int before = _result.Battles.Count(b => b != null && b.Floor * 100 + b.Node <= PositionOf(a.NodeId));
                if (a.BattlesBefore != before) issues.Add($"TELEMETRY_ACQUISITION_BATTLE_ORDER_MISMATCH:{a.NodeId}:{a.CardId}(observed={a.BattlesBefore},recorded={before})");
            }
            VerifyOffers(t.CardOffers, "TELEMETRY_CARD_OFFERS", issues);
            CompareSequences("EVENT", _events.Select(Describe), t.Events.Select(Describe), issues);

            CompareSequences("NODE_BUFF", _buffs.Select(b => b.id + "@" + b.node),
                t.NodeBuffs.OrderBy(b => b.AcquisitionOrder).Select(b => $"{b.DefinitionId}@{RunState.NodeId(b.AcquiredFloor, b.AcquiredNode)}"), issues);
            var active = new HashSet<int>(_save.NodeBuffs.Select(b => b.AcquisitionOrder));
            foreach (var buff in t.NodeBuffs)
            {
                int applied = t.Battles.Count(b => b != null && b.AppliedNodeBuffOrders.Contains(buff.AcquisitionOrder));
                if (buff.Resolved == active.Contains(buff.AcquisitionOrder) || buff.BattlesApplied != applied)
                    issues.Add($"TELEMETRY_NODE_BUFF_STATE_MISMATCH:{buff.DefinitionId}#{buff.AcquisitionOrder}");
            }

            // 공식 새로고침은 상점 인장을 가진 방문에서 한 번만 성공하고 그때 비용은 0이다 (RD-17 N08). 성공한 새로고침이 곧 기회이자 발동이다.
            int refreshes = _save.ShopVisits.Sum(v => v.RefreshCount);
            if (refreshes != _shopRefreshes) issues.Add($"AUTHORITY_SHOP_REFRESH_CONTRADICTS_SAVE(commands={_shopRefreshes},save={refreshes})");
            if (t.ShopSealOpportunities != refreshes || t.ShopSealTriggers != refreshes)
                issues.Add($"TELEMETRY_SHOP_SEAL_MISMATCH(observed={t.ShopSealOpportunities}/{t.ShopSealTriggers},recorded={refreshes})");
        }

        private void VerifyOffers(IEnumerable<OfficialCardOfferObservation> observed, string label, List<string> issues) =>
            CompareSequences(label, _offers.Select(o => DescribeOffer(o.card, true, o.picked, o.picked, o.context)),
                observed.Select(o => o == null ? "<null>" : DescribeOffer(o.CardId, o.WasEligible, o.WasPicked, o.WasAcquired, o.SourceContext)), issues);

        private static string DescribeOffer(string card, bool eligible, bool picked, bool acquired, string context) =>
            $"{card}:{context}:{(eligible ? "E" : "-")}{(picked ? "P" : "-")}{(acquired ? "A" : "-")}";

        private static string Describe(OfficialEventObservation e) => e == null ? "<null>"
            : $"{e.EventId}@{e.NodeId}:{(e.SelectedOption.HasValue ? e.SelectedOption.Value.ToString(CultureInfo.InvariantCulture) : "-")}:{(e.CausedDeath ? "DEATH" : "-")}";

        /// <summary>빠짐·중복·순서까지 그대로 같아야 한다. 첫 차이와 양쪽 개수를 남긴다.</summary>
        private static void CompareSequences<T>(string label, IEnumerable<T> expected, IEnumerable<T> observed, List<string> issues)
        {
            var want = expected.ToArray();
            var got = observed.ToArray();
            int at = 0;
            while (at < want.Length && at < got.Length && Equals(want[at], got[at])) at++;
            if (at == want.Length && at == got.Length) return;
            string At(T[] list) => at < list.Length ? list[at].ToString() : "<none>";
            issues.Add($"TELEMETRY_{label}_CONTRADICTS_EXECUTION(at={at},recorded={At(want)},observed={At(got)},counts={want.Length}/{got.Length})");
        }

        // ---------- 유물 ----------

        /// <summary>전투마다 한도 표시가 끝까지 남는 유물. 라운드마다 되돌아가는 N04·N05와 전투 밖의 N08은 표시로 확인할 수 없다.</summary>
        private static readonly IReadOnlyDictionary<string, string> CombatLimitFlags = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [RelicIds.StarterCrown] = "S01Used", [RelicIds.StarterCore] = "S02Used", [RelicIds.StarterToken] = "S03Used", [RelicIds.StarterScripture] = "S04Used",
            [RelicIds.NormalBoneCharm] = "N01Used", [RelicIds.NormalDrySpring] = "N02Used", [RelicIds.NormalOldMap] = "N03Used", [RelicIds.NormalPoisonVial] = "N06Used",
            [RelicIds.NormalAshPouch] = "N07Used", [RelicIds.BossGraveKey] = "B01Used", [RelicIds.BossAntidoteMoss] = "B02Used", [RelicIds.BossSealPouch] = "B03Used",
            [RelicIds.BossCrownShard] = "B04Used"
        };

        /// <summary>시작 유물과 전투별 보유·발동 관측을 실제 전투 스냅샷과 맞춘다. 관측 목록 둘을 함께 바꿔도 스냅샷은 바뀌지 않는다.</summary>
        private static void VerifyRelics(OfficialSimResult result, OfficialRunTelemetry t, List<string> issues)
        {
            string Show(IEnumerable<string> ids) => "[" + string.Join(",", ids) + "]";
            for (int i = 0; i < Math.Min(t.Battles.Count, result.Battles.Count); i++)
            {
                var observed = t.Battles[i];
                if (observed == null) continue;
                var actual = RelicList(result.Battles[i]?.InitialBattleSnapshot, "List=");
                if (actual == null) { issues.Add($"TELEMETRY_RELIC_AUTHORITY_UNAVAILABLE_AT_{i}"); continue; }
                var held = new SortedSet<string>(actual, StringComparer.Ordinal);
                if (!held.SetEquals(observed.RelicIdsAtStart) || observed.RelicIdsAtStart.Count != held.Count)
                    issues.Add($"TELEMETRY_BATTLE_RELICS_MISMATCH_WITH_SNAPSHOT_AT_{i}(observed={Show(observed.RelicIdsAtStart)},snapshot={Show(held)})");
                foreach (string id in observed.RelicOpportunityIds.Concat(observed.RelicTriggerCounts.Keys).Distinct().Where(id => !held.Contains(id)))
                    issues.Add($"TELEMETRY_RELIC_ACTIVITY_WITHOUT_OWNERSHIP_AT_{i}:{id}");
                foreach (string id in observed.RelicTriggerCounts.Where(k => k.Value > 0).Select(k => k.Key).Where(id => !observed.RelicOpportunityIds.Contains(id)))
                    issues.Add($"TELEMETRY_RELIC_TRIGGER_WITHOUT_OPPORTUNITY_AT_{i}:{id}");
                var used = RelicList(result.Battles[i].FinalBattleSnapshot, "Flags=");
                if (used == null) continue;
                foreach (var kv in CombatLimitFlags)
                {
                    observed.RelicTriggerCounts.TryGetValue(kv.Key, out int count);
                    if (count != (used.Contains(kv.Value) ? 1 : 0)) issues.Add($"TELEMETRY_RELIC_TRIGGER_CONTRADICTS_SNAPSHOT_AT_{i}:{kv.Key}(observed={count})");
                }
            }

            if (!t.HasObservedStartingRelics) return;
            // 첫 노드 전투 앞에는 유물을 얻을 곳이 없다. 그 전투의 시작 상태가 곧 시작 유물이다. 전투가 없으면 공식 저장의 시작 지급 기록을 쓴다.
            var first = result.Battles.FirstOrDefault();
            string[] start = null;
            if (first != null && (result.IsStandaloneBattle || first.Floor == 1 && first.Node == 1)) start = RelicList(first.InitialBattleSnapshot, "List=");
            else if (result.FinalRunSnapshot != null && result.FinalRunSnapshot.TryGetParsedSaveDto(out var save, out _))
                start = save.OwnedRelicRecords.Where(r => r.Source == RelicAcquireChannel.RunStart).OrderBy(r => r.AcquisitionOrder).Select(r => r.RelicId).ToArray();
            if (start == null) issues.Add("TELEMETRY_STARTING_RELIC_AUTHORITY_UNAVAILABLE");
            else if (!start.SequenceEqual(t.StartingRelicIds, StringComparer.Ordinal))
                issues.Add($"TELEMETRY_STARTING_RELIC_MISMATCH_WITH_INITIAL_STATE(observed={Show(t.StartingRelicIds)},initial={Show(start)})");
        }

        private static string[] RelicList(OfficialBattleStateSnapshot snapshot, string token)
        {
            if (snapshot == null || !snapshot.IsComparable) return null;
            string text = snapshot.Sections.Where(s => s.Key == "Relics").Select(s => s.Value).FirstOrDefault();
            int from = text == null ? -1 : text.IndexOf(token + "[", StringComparison.Ordinal);
            if (from < 0) return null;
            from += token.Length + 1;
            int to = text.IndexOf(']', from);
            return to < 0 ? null : text.Substring(from, to - from).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        }
    }

    /// <summary>카드가 런 덱에 들어오거나 나간 경로의 이름. 관측기와 권위 장부가 같은 이름을 쓴다.</summary>
    internal static class OfficialCardRoutes
    {
        public const string BattleReward = "BattleReward", SpecialEventReward = "SpecialEventReward", Shop = "Shop", Event = "Event";

        /// <summary>명령이 카드를 바꿀 수 있는 공식 경로. 카드를 바꾸지 않는 명령이면 "Other:…"이고 권위 장부는 이 이름을 만들지 않으므로 언제나 거부된다.</summary>
        public static string Of(OfficialSimCommandKind? command)
        {
            switch (command)
            {
                case OfficialSimCommandKind.ConfirmRewardCard: return BattleReward;
                case OfficialSimCommandKind.ConfirmSpecialRewardCard: return SpecialEventReward;
                case OfficialSimCommandKind.ShopBuyOffer:
                case OfficialSimCommandKind.ShopRemoveCard:
                case OfficialSimCommandKind.ShopConfirmLethalRemove: return Shop;
                case OfficialSimCommandKind.EventSelectOption:
                case OfficialSimCommandKind.EventChooseCard:
                case OfficialSimCommandKind.EventSkipCard: // 무덤의 속삭임은 카드를 고르지 않아도 저주를 준다
                case OfficialSimCommandKind.EventIntermediateChoice:
                case OfficialSimCommandKind.EventConfirmLethal: return Event;
                default: return "Other:" + (command.HasValue ? command.Value.ToString() : "None");
            }
        }
    }
}
