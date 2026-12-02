using System.Collections.Generic;
using System.Linq;
using System.Text;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    public enum PickKind
    {
        Score,
        Greedy,
        OfficialGreedy,
        Random,
        /// <summary>
        /// 정령사 비교용. 기존 Score·Greedy·Random 점수는 쓰지 않는다.
        /// 적이 공격·광역을 예고하면 화염 장벽과 방어를 먼저 고른다.
        /// 플레이어 HP가 낮거나 화상을 입었으면 회복을 공격보다 앞세운다.
        /// 즉사 위험이 없으면 화상 누적과 그 화상을 소모하는 피해를 고르고, 비용이 큰 카드는 점수를 깎는다.
        /// </summary>
        Guard
    }

    /// <summary>
    /// 합법 행동만 고르는 정책. 평가는 코어 검사(<see cref="FusionSystem.Validate"/>, 카드 대상 규칙)만 쓰고,
    /// 고른 뒤에만 <see cref="BattleContext.PlayCard"/>·희생·융합을 호출한다.
    /// 정책 난수는 전투 <see cref="BattleRandom"/>과 분리한 고정 혼합이다.
    /// </summary>
    public sealed class HeuristicPolicy : IBattlePolicy
    {
        const string Shard = "NEU_MON_001";
        readonly string _bias;
        readonly PickKind _kind;
        readonly long _seed;
        readonly List<string> _notes = new List<string>();
        readonly HashSet<string> _commanded = new HashSet<string>();
        readonly HashSet<string> _targeted = new HashSet<string>();
        bool _moved;

        /// <summary>RULE-GREEDY-v2 (D-96): 공식 v1 규칙에 희생 허용 조건과 보상 중복·고비용 조건을 더한다. false면 v1과 같다.</summary>
        public bool OfficialV2 { get; set; }

        public HeuristicPolicy(string name, string bias, PickKind kind, long seed)
        {
            Name = name;
            _bias = bias ?? "common";
            _kind = kind;
            _seed = seed;
        }

        public string Name { get; }
        public int RejectedPlays { get; private set; }
        public bool HitActionLimit { get; private set; }
        public string BlockReason { get; private set; }
        public IReadOnlyList<string> Notes => _notes;
        public PolicyTally Tally { get; } = new PolicyTally();
        public System.Action<TraceEntry> TraceSink { get; set; }

        void EmitTrace(TraceEntry entry)
        {
            if (TraceSink != null && entry != null) TraceSink(entry);
        }

        int _lastMainTurn = -1;
        int _lastMainHp;
        int? _previousMainHp;

        public void BeginBattle()
        {
            _lastMainTurn = -1;
            _previousMainHp = null;
            RejectedPlays = 0;
            HitActionLimit = false;
            BlockReason = null;
            _notes.Clear();
            Tally.Clear();
        }

        public void PlayMainPhase(BattleContext ctx, int maxActions)
        {
            // D-100: 이번 메인 시작 HP는 다음 턴에만 비교 기준이 된다.
            if (Name == PolicyFactory.OfficialPolicyV4 && ctx.Player != null)
            {
                _previousMainHp = _lastMainTurn == ctx.Turn - 1 ? _lastMainHp : (int?)null;
                _lastMainTurn = ctx.Turn;
                _lastMainHp = ctx.Player.CurrentHP;
            }
            HitActionLimit = false;
            BlockReason = null;
            _commanded.Clear();
            _targeted.Clear();
            _moved = false;
            if (maxActions < 1) maxActions = 1;
            var banned = new HashSet<string>();
            int stalls = 0;
            for (int step = 0; step < maxActions && ctx.Outcome == BattleOutcome.None; step++)
            {
                if (ctx.Queue.EmergencyStopped)
                {
                    BlockReason = "QueueEmergency";
                    return;
                }
                if (!ResolveWaits(ctx)) return;
                if (ctx.Outcome != BattleOutcome.None) return;
                if (ctx.State != BattleState.PlayerPhase)
                {
                    BlockReason = "InvalidPhase:" + ctx.State;
                    return;
                }

                var drafts = Build(ctx, banned);
                var pick = Select(ctx, drafts, step, banned);
                if (pick == null) return;

                string before = Fingerprint(ctx);
                if (!pick.Apply())
                {
                    banned.Add(pick.Key);
                    if (++stalls >= 4)
                    {
                        BlockReason = "NoLegalProgress";
                        return;
                    }
                    continue;
                }
                ctx.Queue.Process();
                if (!ResolveWaits(ctx)) return;
                if (ctx.Queue.EmergencyStopped)
                {
                    BlockReason = "QueueEmergency";
                    return;
                }
                if (Fingerprint(ctx) == before)
                {
                    banned.Add(pick.Key);
                    if (++stalls >= 4)
                    {
                        BlockReason = "NoLegalProgress";
                        return;
                    }
                }
                else stalls = 0;
            }
            HitActionLimit = ctx.Outcome == BattleOutcome.None && BlockReason == null;
        }

        bool ResolveWaits(BattleContext ctx)
        {
            for (int guard = 0; guard < 8 && ctx.Outcome == BattleOutcome.None; guard++)
            {
                if (ctx.State == BattleState.WaitingDiscard)
                {
                    var card = ChooseDiscard(ctx);
                    if (card == null || !ctx.ResolveDiscard(card))
                    {
                        BlockReason = "WaitingDiscard";
                        return false;
                    }
                    EmitTrace(new TraceEntry { Kind = "discard", Turn = ctx.Turn, Action = "discard", CardId = card.CardId, InstanceId = card.InstanceId });
                    continue;
                }
                if (ctx.State == BattleState.WaitingReplace)
                {
                    var front = ctx.Field.At(TeamType.Player, SlotPosition.Front) as RuntimeMonster;
                    string targetKey = front == null ? null : StableUnit(ctx, front);
                    if (front == null || !ctx.Field.ResolveReplace(front, ctx))
                    {
                        BlockReason = "WaitingReplace";
                        return false;
                    }
                    EmitTrace(new TraceEntry { Kind = "replace", Turn = ctx.Turn, Action = "replace", CardId = front.DataId, Target = targetKey });
                    ctx.Queue.Process();
                    continue;
                }
                if (ctx.State == BattleState.PlayerPhase || ctx.Outcome != BattleOutcome.None) return true;
                BlockReason = "InvalidPhase:" + ctx.State;
                return false;
            }
            if (ctx.State == BattleState.WaitingDiscard || ctx.State == BattleState.WaitingReplace)
            {
                BlockReason = ctx.State == BattleState.WaitingDiscard ? "WaitingDiscard" : "WaitingReplace";
                return false;
            }
            return true;
        }

        public int ChooseRewardCard(CardCatalog cards, string classId, IReadOnlyList<string> deck, string[] choices)
        {
            if (choices == null || choices.Length == 0) return -1;
            if (_kind == PickKind.OfficialGreedy && OfficialV2) return ChooseOfficialRewardCardV2(cards, classId, deck, choices);
            if (_kind == PickKind.OfficialGreedy) return ChooseOfficialRewardCard(cards, classId, choices);
            var have = new HashSet<string>();
            if (deck != null)
            {
                for (int i = 0; i < deck.Count; i++) have.Add(deck[i]);
            }
            int best = 0;
            int bestScore = int.MinValue;
            for (int i = 0; i < choices.Length; i++)
            {
                int score = RewardScore(cards, classId, choices[i], have);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }
            return best;
        }

        public int ChooseRewardRelic(string classId, IReadOnlyList<string> owned, string[] choices)
        {
            if (choices == null || choices.Length == 0) return -1;
            if (_kind == PickKind.OfficialGreedy) return ChooseOfficialRewardRelic(owned, choices);
            int best = 0;
            int bestScore = int.MinValue;
            for (int i = 0; i < choices.Length; i++)
            {
                if (owned != null && owned.Contains(choices[i])) continue;
                int score = RelicScore(choices[i]);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }
            return best;
        }

        internal static int ChooseOfficialRewardCard(CardCatalog cards, string classId, string[] choices)
        {
            if (choices == null || choices.Length == 0) return -1;
            int best = 0;
            for (int i = 1; i < choices.Length; i++)
            {
                if (CompareOfficialCard(cards, classId, choices[i], choices[best]) < 0)
                    best = i;
            }
            return best;
        }

        static int CompareOfficialCard(CardCatalog cards, string classId, string aId, string bId)
        {
            var a = cards == null ? null : cards.Get(aId);
            var b = cards == null ? null : cards.Get(bId);
            int classA = a != null && a.Class == classId ? 0 : 1;
            int classB = b != null && b.Class == classId ? 0 : 1;
            if (classA != classB) return classA.CompareTo(classB);
            int rarity = RarityRank(b == null ? null : b.Rarity).CompareTo(RarityRank(a == null ? null : a.Rarity));
            if (rarity != 0) return rarity;
            return string.CompareOrdinal(aId, bId);
        }

        static int RarityRank(string rarity)
        {
            switch (rarity)
            {
                case "L": return 4;
                case "R": return 3;
                case "U": return 2;
                case "C": return 1;
                default: return 0;
            }
        }

        internal static int ChooseOfficialRewardRelic(IReadOnlyList<string> owned, string[] choices)
        {
            if (choices == null || choices.Length == 0) return -1;
            int best = 0;
            for (int i = 1; i < choices.Length; i++)
            {
                bool aOwned = owned != null && owned.Contains(choices[i]);
                bool bOwned = owned != null && owned.Contains(choices[best]);
                if (aOwned != bOwned)
                {
                    if (!aOwned) best = i;
                    continue;
                }
                if (string.CompareOrdinal(choices[i], choices[best]) < 0)
                    best = i;
            }
            return best;
        }

        /// <summary>
        /// v2 희생 허용 (D-96, `45` §4): 얻을 Crystal(현재 + 예상 획득)로 지금 못 내는 손패 카드를 낼 수 있을 때만.
        /// 그 카드가 몬스터면 대상이 토큰이거나, 카드 레벨이 더 높거나, 대상 기본 ATK 0·카드 ATK &gt; 0일 때만.
        /// 스킬·액션이면 대상이 소모용이거나 기본 ATK 0일 때만. 지금 낼 수 있는 카드와 저주는 근거가 아니다.
        /// </summary>
        static bool SacrificeEnablesPlay(BattleContext ctx, RuntimeMonster victim, int gain)
        {
            int crystal = ctx.Player.CurrentCrystal;
            int after = crystal + gain;
            int freeNow = FreeSlots(ctx).Count;
            var victimDef = ctx.Cards.Get(victim.DataId);
            int victimAtk = victimDef == null ? 0 : victimDef.Atk;
            foreach (var card in ctx.Player.Deck.Hand)
            {
                var def = ctx.Cards.Get(card.CardId);
                if (def == null || def.Type == CardType.Curse) continue;
                int cost = def.CostFor(card.Upgraded);
                bool monster = def.Type == CardType.Monster;
                bool playableNow = cost <= crystal && (!monster || freeNow > 0);
                if (playableNow || cost > after) continue;
                if (monster)
                {
                    if (victim.IsToken || def.Level > victim.Level || (victimAtk == 0 && def.Atk > 0)) return true;
                }
                else if (IsFodder(victim) || victimAtk == 0) return true;
            }
            return false;
        }

        /// <summary>
        /// v2 보상 (D-96, `45` §4): 덱에 같은 카드 ID가 2장 이상이면 제외하고, 모두 제외면 건너뛴다(-1).
        /// 남은 후보는 클래스 카드 → 덱의 비용 3 이상 비저주 카드가 2장 이상이면 비용 3 이상 후순위 → 보유 수 → 희귀도 → ID.
        /// </summary>
        internal static int ChooseOfficialRewardCardV2(CardCatalog cards, string classId, IReadOnlyList<string> deck, string[] choices)
        {
            var copies = new Dictionary<string, int>();
            int highCost = 0;
            if (deck != null)
            {
                foreach (var id in deck)
                {
                    copies[id] = copies.TryGetValue(id, out var n) ? n + 1 : 1;
                    var d = cards == null ? null : cards.Get(id);
                    if (d != null && d.Type != CardType.Curse && d.CostFor(false) >= 3) highCost++;
                }
            }
            int best = -1;
            for (int i = 0; i < choices.Length; i++)
            {
                if (copies.TryGetValue(choices[i], out var c) && c >= 2) continue;
                if (best < 0 || CompareOfficialCardV2(cards, classId, choices[i], choices[best], copies, highCost) < 0) best = i;
            }
            return best;
        }

        static int CompareOfficialCardV2(CardCatalog cards, string classId, string aId, string bId, Dictionary<string, int> copies, int highCost)
        {
            var a = cards == null ? null : cards.Get(aId);
            var b = cards == null ? null : cards.Get(bId);
            int classA = a != null && a.Class == classId ? 0 : 1;
            int classB = b != null && b.Class == classId ? 0 : 1;
            if (classA != classB) return classA.CompareTo(classB);
            int heavyA = a != null && highCost >= 2 && a.CostFor(false) >= 3 ? 1 : 0;
            int heavyB = b != null && highCost >= 2 && b.CostFor(false) >= 3 ? 1 : 0;
            if (heavyA != heavyB) return heavyA.CompareTo(heavyB);
            int countA = copies.TryGetValue(aId, out var x) ? x : 0;
            int countB = copies.TryGetValue(bId, out var y) ? y : 0;
            if (countA != countB) return countA.CompareTo(countB);
            int rarity = RarityRank(b == null ? null : b.Rarity).CompareTo(RarityRank(a == null ? null : a.Rarity));
            if (rarity != 0) return rarity;
            return string.CompareOrdinal(aId, bId);
        }

        int RewardScore(CardCatalog cards, string classId, string id, HashSet<string> have)
        {
            var def = cards == null ? null : cards.Get(id);
            if (def == null) return 0;
            int score = 0;
            if (def.Class == classId || (_bias != "common" && def.Class == _bias)) score += 100;
            if (def.Type == CardType.Monster) score += 40;
            else if (def.Type == CardType.Skill || def.Type == CardType.Action) score += 30;
            if (def.Type == CardType.Curse) score -= 400;
            if (!have.Contains(id)) score += 20;
            score += def.Atk + def.Level * 5;
            if (_bias == "NEC" && def.SacrificeCrystal.HasValue) score += 15;
            if (_bias == "ELE" && def.Class == "ELE") score += 10;
            if (_bias == "BEA") score += def.Atk;
            if (_bias == "HOL" && (def.Params.ContainsKey("Heal") || def.Params.ContainsKey("Shield"))) score += 25;
            return score;
        }

        int RelicScore(string id)
        {
            if (id == "REL_BLOOD_CHALICE" || id == "REL_BOSS_1F") return _bias == "NEC" ? 50 : 12;
            if (id == "REL_CORRUPT_CHALICE") return _bias == "ELE" ? 50 : 8;
            if (id == "REL_ABYSS_HEART") return _bias == "BEA" ? 50 : 8;
            if (id == "REL_FORBIDDEN_CANDLE") return _bias == "HOL" ? 50 : 8;
            if (id == "REL_BOSS_5F") return 30;
            if (id == "REL_BOSS_4F") return 28;
            if (id == "REL_LEG_001") return 26;
            return 10;
        }

        sealed class Draft
        {
            public string Key;
            public string Kind;
            public string CardId;
            public int Score;
            public int Cost;
            public int Level;
            public int EstimatedDamage;
            public int CrystalGain;
            public int SurvivalValue;
            public int KillCount;
            public int EffectiveDamage;
            public int EffectiveCrystalGain;
            public int SacrificeLevel;
            public int NetCrystalGain => EffectiveCrystalGain - Cost;
            public int TargetHp;
            public bool Survival;
            public bool Kill;
            public bool IsSummon;
            public bool IsCurse;
            public bool Fodder;
            public bool HasTarget;
            public int Slot = -1;
            public System.Func<bool> Apply;
        }

        List<Draft> Build(BattleContext ctx, HashSet<string> banned)
        {
            var list = new List<Draft>();
            foreach (var draft in Enumerate(ctx))
            {
                if (banned.Contains(draft.Key)) continue;
                if (_kind == PickKind.OfficialGreedy)
                {
                    list.Add(draft);
                    continue;
                }
                draft.Score = ScoreOf(ctx, draft);
                if (draft.Score <= 0) continue;
                list.Add(draft);
            }
            return list;
        }

        IEnumerable<Draft> Enumerate(BattleContext ctx)
        {
            var hand = ctx.Player.Deck.Hand.OrderBy(c => c.InstanceId).ToList();
            foreach (var card in hand)
            {
                var def = ctx.Cards == null ? null : ctx.Cards.Get(card.CardId);
                if (def == null)
                {
                    Note("알 수 없는 카드: " + card.CardId);
                    continue;
                }
                int cost = def.CostFor(card.Upgraded);
                if (ctx.Player.CurrentCrystal < cost) continue;
                if (def.Type == CardType.Monster)
                {
                    foreach (var draft in MonsterDrafts(ctx, card, def, cost)) yield return draft;
                    continue;
                }
                var handler = CardEffects.For(def.Id);
                if (handler == null)
                {
                    if (def.Type != CardType.Curse) Note("미지원 카드: " + def.Id + " (핸들러 없음)");
                    continue;
                }
                foreach (var draft in SkillDrafts(ctx, card, def, handler, cost)) yield return draft;
            }
            foreach (var draft in SacrificeDrafts(ctx)) yield return draft;
            if (_kind != PickKind.OfficialGreedy)
            {
                foreach (var draft in FusionDrafts(ctx)) yield return draft;
            }
            foreach (var draft in CommandDrafts(ctx)) yield return draft;
        }

        IEnumerable<Draft> MonsterDrafts(BattleContext ctx, RuntimeCard card, CardDefinition def, int cost)
        {
            var handler = CardEffects.For(def.Id);
            if (def.RequiresMonsterEffectHandler && handler == null && !MonsterEffects.Handles(def.Id))
            {
                Note("미지원 몬스터: " + def.Id);
                yield break;
            }
            var slots = FreeSlots(ctx);
            if (slots.Count == 0) yield break;
            var rule = handler == null ? CardTarget.None : handler.Target;
            foreach (var slot in slots)
            {
                foreach (var target in MonsterTargets(ctx, rule))
                {
                    if (!MonsterOk(ctx, def, card, handler, slot, target)) continue;
                    var capturedCard = card;
                    var capturedTarget = target;
                    var capturedSlot = slot;
                    var draft = new Draft
                    {
                        Key = "play:" + card.InstanceId + ":" + StableUnit(ctx, target) + ":" + (int)slot + ":-",
                        Kind = "play",
                        CardId = def.Id,
                        Cost = cost,
                        Level = def.Level,
                        IsSummon = true,
                        Fodder = target is RuntimeMonster fodder && IsFodder(fodder),
                        HasTarget = target != null,
                        Slot = (int)slot,
                        TargetHp = target == null ? 0 : target.CurrentHP,
                        Apply = () => Play(ctx, capturedCard, capturedTarget, capturedSlot, null, true)
                    };
                    FillCardFlags(ctx, def, card, target, draft);
                    if (_kind == PickKind.OfficialGreedy) EvaluateOfficialCard(ctx, def, card, target, null, draft);
                    yield return draft;
                }
            }
        }

        IEnumerable<Draft> SkillDrafts(BattleContext ctx, RuntimeCard card, CardDefinition def, CardHandler handler, int cost)
        {
            if (def.Id == "NEU_SKL_001")
            {
                foreach (var ally in LivingAllies(ctx))
                {
                    foreach (var slot in new[] { SlotPosition.Front, SlotPosition.Middle, SlotPosition.Back })
                    {
                        if (!ctx.Field.CanMoveAlly(ally, slot)) continue;
                        var play = new CardPlay { Card = card, Def = def, Target = ally, Position = slot };
                        if (handler.Validate != null && !handler.Validate(ctx, play)) continue;
                        var captured = ally;
                        var capturedSlot = slot;
                        yield return new Draft
                        {
                            Key = "play:" + card.InstanceId + ":" + StableUnit(ctx, ally) + ":" + (int)slot + ":-",
                            Kind = "play",
                            CardId = def.Id,
                            Cost = cost,
                            Apply = () => Play(ctx, card, captured, capturedSlot, null, false)
                        };
                    }
                }
                yield break;
            }

            var targets = SkillTargets(ctx, handler.Target);
            var chosenCards = ChosenCards(ctx, card, handler.Pick);
            if (targets.Count == 0 || chosenCards.Count == 0) yield break;
            bool harm = def.Type == CardType.Curse && handler.Target == CardTarget.SelectedAlly;
            if (harm && _kind != PickKind.Random) yield break;
            foreach (var target in targets)
            {
                if (def.Id == "NEC_ACT_001" && _kind != PickKind.Random && _kind != PickKind.OfficialGreedy && !(target is RuntimeMonster rite && IsFodder(rite))) continue;
                if (def.Id == "NEC_SKL_001" && _kind != PickKind.Random && _kind != PickKind.OfficialGreedy && !(target is RuntimeMonster soul && IsFodder(soul))) continue;
                foreach (var chosen in chosenCards)
                {
                    var play = new CardPlay { Card = card, Def = def, Target = target, ChosenCard = chosen };
                    if (!TargetOk(ctx, handler.Target, target)) continue;
                    if (handler.Validate != null && !handler.Validate(ctx, play)) continue;
                    var capturedTarget = target;
                    var capturedChosen = chosen;
                    var draft = new Draft
                    {
                        Key = "play:" + card.InstanceId + ":" + StableUnit(ctx, target) + ":-:" + (chosen == null ? "-" : chosen.InstanceId.ToString()),
                        Kind = "play",
                        CardId = def.Id,
                        Cost = cost,
                        IsCurse = def.Type == CardType.Curse,
                        Fodder = target is RuntimeMonster fodder && IsFodder(fodder),
                        TargetHp = target == null ? 0 : target.CurrentHP,
                        CrystalGain = def.Id == "NEC_ACT_001" && target is RuntimeMonster victim
                            ? SacrificeAction.PreviewGain(ctx, victim) + (int)def.Param("CrystalBonus", card.Upgraded, 1)
                            : 0,
                        Apply = () => Play(ctx, card, capturedTarget, null, capturedChosen, false)
                    };
                    FillCardFlags(ctx, def, card, target, draft);
                    if (_kind == PickKind.OfficialGreedy) EvaluateOfficialCard(ctx, def, card, target, chosen, draft);
                    if (harm) draft.Survival = false;
                    yield return draft;
                }
            }
        }

        IEnumerable<Draft> SacrificeDrafts(BattleContext ctx)
        {
            bool want = WantsCrystal(ctx) || FieldBlocked(ctx);
            foreach (var ally in LivingAllies(ctx))
            {
                if (ally.SacrificeReserved || ally.IsSoulbound || !ctx.Field.PositionOf(ally).HasValue) continue;
                if (_kind == PickKind.Random) { }
                else if (_kind == PickKind.Greedy || _kind == PickKind.OfficialGreedy)
                {
                    if (!want) continue;
                }
                else if (!want || !IsFodder(ally)) continue;
                var captured = ally;
                int gain = SacrificeAction.PreviewGain(ctx, ally);
                if (_kind == PickKind.OfficialGreedy && OfficialV2 && !SacrificeEnablesPlay(ctx, ally, gain)) continue;
                yield return new Draft
                {
                    Key = "sacrifice:" + StableUnit(ctx, ally),
                    Kind = "sacrifice",
                    CardId = ally.DataId,
                    Level = ally.Level,
                    CrystalGain = gain,
                    EffectiveCrystalGain = gain,
                    SacrificeLevel = ally.Level,
                    TargetHp = ally.CurrentHP,
                    Fodder = IsFodder(ally),
                    Apply = () =>
                    {
                        string targetKey = StableUnit(ctx, captured);
                        var result = ctx.Sacrifice(captured);
                        if (result != SacrificeResult.Ok)
                        {
                            Reject("sacrifice");
                            return false;
                        }
                        Tally.Sacrifices++;
                        EmitTrace(new TraceEntry
                        {
                            Kind = "action",
                            Turn = ctx.Turn,
                            Action = "sacrifice",
                            CardId = captured.DataId,
                            InstanceId = captured.SourceCard == null ? (int?)null : captured.SourceCard.InstanceId,
                            Target = targetKey
                        });
                        return true;
                    }
                };
            }
        }

        internal static (RuntimeCard First, RuntimeCard Second, string Recipe)? SelectOfficialFusion(BattleContext ctx)
        {
            if (ctx.Fusion == null) return null;
            var hand = ctx.Player.Deck.Hand.OrderBy(card => card.InstanceId).ToArray();
            (RuntimeCard First, RuntimeCard Second, string Recipe)? best = null;
            for (int first = 0; first < hand.Length; first++)
            for (int second = first + 1; second < hand.Length; second++)
            {
                var a = hand[first];
                var b = hand[second];
                if (!ctx.Fusion.TryGetFixed(a.CardId, b.CardId, out var recipe, out _)) continue;
                if (FusionSystem.Validate(ctx, a, b) != FusionError.None)
                {
                    if (FusionSystem.Validate(ctx, b, a) != FusionError.None) continue;
                    (a, b) = (b, a);
                }
                // 숫자형 재료 쌍 순으로 순회하므로 같은 레시피의 첫 합법 조합을 유지한다.
                if (!best.HasValue || string.CompareOrdinal(recipe, best.Value.Recipe) < 0)
                    best = (a, b, recipe);
            }
            return best;
        }

        IEnumerable<Draft> FusionDrafts(BattleContext ctx)
        {
            var monsters = ctx.Player.Deck.Hand.Where(c => IsMonster(ctx, c)).OrderBy(c => c.InstanceId).ToList();
            for (int i = 0; i < monsters.Count; i++)
            {
                for (int j = i + 1; j < monsters.Count; j++)
                {
                    var a = monsters[i];
                    var b = monsters[j];
                    if (FusionSystem.Validate(ctx, a, b) != FusionError.None) continue;
                    int level = ctx.Cards.Get(a.CardId).Level;
                    var capturedA = a;
                    var capturedB = b;
                    yield return new Draft
                    {
                        Key = "fuse:" + a.InstanceId + ":" + b.InstanceId,
                        Kind = "fuse",
                        Cost = FusionSystem.CostFor(level),
                        Level = level,
                        Apply = () =>
                        {
                            var outcome = ctx.Fuse(capturedA, capturedB);
                            if (!outcome.Ok)
                            {
                                Reject("fuse");
                                return false;
                            }
                            Tally.Fusions++;
                            EmitTrace(new TraceEntry
                            {
                                Kind = "action",
                                Turn = ctx.Turn,
                                Action = "fuse",
                                CardId = capturedA.CardId + "+" + capturedB.CardId,
                                InstanceId = capturedA.InstanceId,
                                SecondInstanceId = capturedB.InstanceId,
                                RecipeId = outcome.RecipeId,
                                ResultId = outcome.Result == null ? null : outcome.Result.CardId
                            });
                            return true;
                        }
                    };
                }
            }
        }

        IEnumerable<Draft> CommandDrafts(BattleContext ctx)
        {
            var desired = DesiredCommand(ctx);
            var enemies = ctx.Enemies.Where(e => e.IsTargetable).OrderBy(e => e.CurrentHP).ThenBy(e => e.UnitId, System.StringComparer.Ordinal).ToList();
            if (_kind == PickKind.OfficialGreedy && Name == PolicyFactory.OfficialPolicyV4)
                enemies = enemies.OrderByDescending(e => enemies.Any(child => object.ReferenceEquals(child.SummonedBy, e))).ToList();
            foreach (var ally in LivingAllies(ctx))
            {
                if (!ally.Statuses.CanAct) continue;
                if (_kind == PickKind.Random)
                {
                    if (!_commanded.Contains(ally.UnitId))
                    {
                        foreach (var cmd in new[] { UnitCommand.Attack, UnitCommand.Defend })
                        {
                            if (ally.Command == cmd) continue;
                            var captured = ally;
                            var capturedCmd = cmd;
                            yield return CommandDraft(ctx, captured, capturedCmd);
                        }
                    }
                    if (!_targeted.Contains(ally.UnitId))
                    {
                        foreach (var enemy in enemies)
                        {
                            if (ally.AttackTarget == enemy) continue;
                            yield return TargetDraft(ctx, ally, enemy);
                        }
                    }
                    continue;
                }
                if (desired == UnitCommand.Defend)
                {
                    if (ally.Command != UnitCommand.Defend && !_commanded.Contains(ally.UnitId))
                        yield return CommandDraft(ctx, ally, UnitCommand.Defend);
                    continue;
                }
                if (enemies.Count > 0 && ally.AttackTarget != enemies[0] && !_targeted.Contains(ally.UnitId))
                    yield return TargetDraft(ctx, ally, enemies[0]);
                else if (ally.Command != UnitCommand.Attack && !_commanded.Contains(ally.UnitId))
                    yield return CommandDraft(ctx, ally, UnitCommand.Attack);
            }
            if (_moved) yield break;
            foreach (var ally in LivingAllies(ctx))
            {
                if (!ally.Statuses.CanAct) continue;
                var from = ctx.Field.PositionOf(ally);
                if (!from.HasValue) continue;
                foreach (var slot in new[] { SlotPosition.Front, SlotPosition.Middle, SlotPosition.Back })
                {
                    if (!ctx.Field.CanMoveAlly(ally, slot)) continue;
                    bool forward = (int)slot < (int)from.Value && ctx.Field.At(TeamType.Player, SlotPosition.Front) == null;
                    if (_kind != PickKind.Random && !forward) continue;
                    var captured = ally;
                    var capturedSlot = slot;
                    yield return new Draft
                    {
                        Key = "move:" + StableUnit(ctx, ally) + ":" + (int)slot,
                        Kind = "move",
                        Score = forward ? 1 : 1,
                        Apply = () =>
                        {
                            string unitKey = StableUnit(ctx, captured);
                            if (!ctx.TryMoveAlly(captured, capturedSlot)) return false;
                            _moved = true;
                            Tally.Moves++;
                            EmitTrace(new TraceEntry
                            {
                                Kind = "action",
                                Turn = ctx.Turn,
                                Action = "move",
                                CardId = captured.DataId,
                                Target = unitKey + "->" + capturedSlot
                            });
                            return true;
                        }
                    };
                }
            }
        }

        Draft CommandDraft(BattleContext ctx, RuntimeMonster ally, UnitCommand cmd)
        {
            var captured = ally;
            var capturedCmd = cmd;
            int defendShield = cmd == UnitCommand.Defend && !ally.IsDead && ally.Statuses.CanAct
                ? System.Math.Min(TurnFlow.DefendShieldBase + ally.EffectiveDefense, System.Math.Max(0, StatusContainer.MaxShield - ally.Shield))
                : 0;
            return new Draft
            {
                Key = "command:" + StableUnit(ctx, ally) + ":" + cmd,
                Kind = "command",
                SurvivalValue = _kind == PickKind.OfficialGreedy ? defendShield : 0,
                Apply = () =>
                {
                    string unitKey = StableUnit(ctx, captured);
                    if (!ctx.SetCommand(captured, capturedCmd)) return false;
                    _commanded.Add(captured.UnitId);
                    _targeted.Add(captured.UnitId);
                    Tally.Commands++;
                    EmitTrace(new TraceEntry
                    {
                        Kind = "action",
                        Turn = ctx.Turn,
                        Action = "command",
                        CardId = captured.DataId,
                        Target = unitKey + ":" + capturedCmd
                    });
                    return true;
                }
            };
        }

        Draft TargetDraft(BattleContext ctx, RuntimeMonster ally, RuntimeEnemy enemy)
        {
            var captured = ally;
            var capturedEnemy = enemy;
            return new Draft
            {
                Key = "target:" + StableUnit(ctx, ally) + ":" + StableUnit(ctx, enemy),
                Kind = "target",
                TargetHp = enemy.CurrentHP,
                Apply = () =>
                {
                    string allyKey = StableUnit(ctx, captured);
                    string enemyKey = StableUnit(ctx, capturedEnemy);
                    if (!ctx.SetAttackTarget(captured, capturedEnemy)) return false;
                    _commanded.Add(captured.UnitId);
                    _targeted.Add(captured.UnitId);
                    Tally.Commands++;
                    EmitTrace(new TraceEntry
                    {
                        Kind = "action",
                        Turn = ctx.Turn,
                        Action = "target",
                        CardId = captured.DataId,
                        Target = allyKey + "->" + enemyKey
                    });
                    return true;
                }
            };
        }

        Draft Select(BattleContext ctx, List<Draft> drafts, int step, HashSet<string> banned)
        {
            if (_kind == PickKind.OfficialGreedy) return SelectOfficialGreedy(ctx, drafts, banned);
            if (drafts.Count == 0) return null;
            if (_kind == PickKind.Random)
            {
                drafts.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
                return drafts[StableIndex(_seed, ctx.Turn, step, drafts.Count)];
            }
            if (_kind == PickKind.Greedy) return SelectGreedy(ctx, drafts);
            drafts.Sort((a, b) =>
            {
                int score = b.Score.CompareTo(a.Score);
                return score != 0 ? score : string.CompareOrdinal(a.Key, b.Key);
            });
            return drafts[0];
        }

        Draft SelectOfficialGreedy(BattleContext ctx, List<Draft> drafts, HashSet<string> banned)
        {
            // 1. HP 30% 미만 생존: V > 0 -> V/D desc, V desc, C asc, ordinal Key asc
            if (IsLowHp(ctx))
            {
                Draft survival = BestBy(drafts.Where(d => d.SurvivalValue > 0), CompareSurvival);
                if (survival != null) return survival;
            }
            // 2. 처치: K > 0 -> K desc, C asc, E desc, ordinal Key asc
            Draft kill = BestBy(drafts.Where(d => d.KillCount > 0), CompareKill);
            if (kill != null) return kill;
            // 3. Lv3 이상 소환: Level desc, C asc, ordinal Key asc
            Draft lv3 = BestBy(drafts.Where(d => d.IsSummon && d.Level >= 3), CompareSummon);
            if (lv3 != null) return lv3;
            // 4. 희생·Crystal: G = EffectiveCrystalGain - C > 0 -> G desc, SacrificeLevel asc, C asc, ordinal Key asc
            Draft crystal = BestBy(drafts.Where(d => d.NetCrystalGain > 0), CompareCrystal);
            if (crystal != null) return crystal;
            // 5. 공격: E > 0 -> E/D desc, E desc, C asc, ordinal Key asc
            Draft attack = BestBy(drafts.Where(d => d.EffectiveDamage > 0), CompareAttack);
            if (attack != null) return attack;

            // 6. 고정 융합 (D-93, 45 §10): 다섯 단계에 후보가 없을 때만 평가, 랜덤 융합 생략
            var fusion = SelectOfficialFusion(ctx);
            if (fusion.HasValue)
            {
                var a = fusion.Value.First;
                var b = fusion.Value.Second;
                int minId = System.Math.Min(a.InstanceId, b.InstanceId);
                int maxId = System.Math.Max(a.InstanceId, b.InstanceId);
                string key = "fuse:" + fusion.Value.Recipe + ":" + minId + ":" + maxId;
                if (banned == null || !banned.Contains(key))
                {
                    int level = ctx.Cards.Get(a.CardId).Level;
                    return new Draft
                    {
                        Key = key,
                        Kind = "fuse",
                        Cost = FusionSystem.CostFor(level),
                        Level = level,
                        Apply = () =>
                        {
                            var outcome = ctx.Fuse(a, b);
                            if (!outcome.Ok)
                            {
                                Reject("fuse");
                                return false;
                            }
                            Tally.Fusions++;
                            EmitTrace(new TraceEntry
                            {
                                Kind = "action",
                                Turn = ctx.Turn,
                                Action = "fuse",
                                CardId = a.CardId + "+" + b.CardId,
                                InstanceId = a.InstanceId,
                                SecondInstanceId = b.InstanceId,
                                RecipeId = outcome.RecipeId,
                                ResultId = outcome.Result == null ? null : outcome.Result.CardId
                            });
                            return true;
                        }
                    };
                }
            }

            // 7. 잔여 합법 행동 폴백 (비저주 소환 → 비저주 스킬·액션 → 커맨드·타겟·이동)
            Draft summon = BestBy(drafts.Where(d => d.IsSummon), CompareSummon);
            if (summon != null) return summon;
            Draft utility = BestBy(drafts.Where(d => d.Kind == "play" && !d.IsSummon && !d.IsCurse), CompareUtility);
            if (utility != null) return utility;
            return BestBy(drafts.Where(d => d.Kind == "target" || d.Kind == "command" || d.Kind == "move"),
                (a, b) => string.CompareOrdinal(a.Key, b.Key));
        }

        static Draft BestBy(IEnumerable<Draft> source, System.Comparison<Draft> compare)
        {
            Draft best = null;
            foreach (var draft in source)
            {
                if (best == null || compare(draft, best) < 0) best = draft;
            }
            return best;
        }

        static int CompareRatioDesc(int valueA, int costA, int valueB, int costB)
        {
            long dA = System.Math.Max(1, costA);
            long dB = System.Math.Max(1, costB);
            long lhs = (long)valueA * dB;
            long rhs = (long)valueB * dA;
            return rhs.CompareTo(lhs);
        }

        static int CompareSurvival(Draft a, Draft b)
        {
            int ratio = CompareRatioDesc(a.SurvivalValue, a.Cost, b.SurvivalValue, b.Cost);
            if (ratio != 0) return ratio;
            int value = b.SurvivalValue.CompareTo(a.SurvivalValue);
            if (value != 0) return value;
            int cost = a.Cost.CompareTo(b.Cost);
            if (cost != 0) return cost;
            return string.CompareOrdinal(a.Key, b.Key);
        }

        static int CompareKill(Draft a, Draft b)
        {
            int kills = b.KillCount.CompareTo(a.KillCount);
            if (kills != 0) return kills;
            int cost = a.Cost.CompareTo(b.Cost);
            if (cost != 0) return cost;
            int dmg = b.EffectiveDamage.CompareTo(a.EffectiveDamage);
            if (dmg != 0) return dmg;
            return string.CompareOrdinal(a.Key, b.Key);
        }

        static int CompareSummon(Draft a, Draft b)
        {
            int level = b.Level.CompareTo(a.Level);
            if (level != 0) return level;
            int cost = a.Cost.CompareTo(b.Cost);
            if (cost != 0) return cost;
            return string.CompareOrdinal(a.Key, b.Key);
        }

        static int CompareCrystal(Draft a, Draft b)
        {
            int gain = b.NetCrystalGain.CompareTo(a.NetCrystalGain);
            if (gain != 0) return gain;
            int sacLevel = a.SacrificeLevel.CompareTo(b.SacrificeLevel);
            if (sacLevel != 0) return sacLevel;
            int cost = a.Cost.CompareTo(b.Cost);
            if (cost != 0) return cost;
            return string.CompareOrdinal(a.Key, b.Key);
        }

        static int CompareAttack(Draft a, Draft b)
        {
            int ratio = CompareRatioDesc(a.EffectiveDamage, a.Cost, b.EffectiveDamage, b.Cost);
            if (ratio != 0) return ratio;
            int dmg = b.EffectiveDamage.CompareTo(a.EffectiveDamage);
            if (dmg != 0) return dmg;
            int cost = a.Cost.CompareTo(b.Cost);
            if (cost != 0) return cost;
            return string.CompareOrdinal(a.Key, b.Key);
        }

        static int CompareUtility(Draft a, Draft b)
        {
            int cost = a.Cost.CompareTo(b.Cost);
            if (cost != 0) return cost;
            return string.CompareOrdinal(a.Key, b.Key);
        }

        static bool IsLowHp(BattleContext ctx)
        {
            int max = ctx.Player == null ? 0 : ctx.Player.MaxHP.FinalValue;
            return max > 0 && (long)ctx.Player.CurrentHP * 100L < (long)max * 30L;
        }

        static void EvaluateOfficialCard(BattleContext ctx, CardDefinition def, RuntimeCard card, RuntimeUnit target, RuntimeCard chosen, Draft draft)
        {
            // 1) 확정 피해·처치 (보호막·피해 감소·초과 피해 제외, 다중 대상·다단 공격 중복 계산 방지)
            var sim = new Dictionary<RuntimeEnemy, (int Shield, int Hp)>();
            foreach (var enemy in ctx.Enemies)
            {
                if (enemy.IsTargetable) sim[enemy] = (enemy.Shield, enemy.CurrentHP);
            }
            int kills = 0;
            int effDamage = 0;
            int pendingCrown = ctx.PendingDeathCrownDamage;
            int lifeDrainDealt = 0;

            switch (def.Id)
            {
                case "ELE_ACT_001":
                    if (target is RuntimeEnemy blastTarget)
                    {
                        var pos = ctx.Field.PositionOf(blastTarget);
                        SimHit(ctx, sim, blastTarget, (int)def.Param("Damage", card.Upgraded, 0),
                            ref kills, ref effDamage, ref pendingCrown);
                        if (pos.HasValue && sim.TryGetValue(blastTarget, out var blastAfter) && blastAfter.Hp <= 0)
                        {
                            int splash = (int)def.Param("OnKillSplash", card.Upgraded, 0);
                            foreach (var e in ctx.Enemies)
                            {
                                if (e == blastTarget || !e.IsTargetable) continue;
                                var ePos = ctx.Field.PositionOf(e);
                                if (ePos.HasValue && System.Math.Abs((int)ePos.Value - (int)pos.Value) == 1)
                                    SimHit(ctx, sim, e, splash, ref kills, ref effDamage, ref pendingCrown);
                            }
                        }
                    }
                    break;
                case "ELE_ACT_002":
                    {
                        int baseDmg = (int)def.Param("Damage", card.Upgraded, 0);
                        int burnBonus = (int)def.Param("BurnedBonus", card.Upgraded, 0);
                        foreach (var e in ctx.Enemies)
                        {
                            if (!e.IsTargetable) continue;
                            int dmg = baseDmg + (e.Statuses.Has(StatusType.Burn) ? burnBonus : 0);
                            SimHit(ctx, sim, e, dmg, ref kills, ref effDamage, ref pendingCrown);
                        }
                    }
                    break;
                case "ELE_ACT_004":
                    foreach (var e in ctx.Enemies)
                    {
                        if (!e.IsTargetable) continue;
                        int burn = e.Statuses.Stacks(StatusType.Burn);
                        if (burn > 0)
                            SimHit(ctx, sim, e, burn, ref kills, ref effDamage, ref pendingCrown, isStatusTick: true);
                    }
                    break;
                case "BEA_SKL_002":
                    if (target is RuntimeEnemy packTarget)
                    {
                        int perAlly = (int)def.Param("DamagePerAlly", card.Upgraded, 0);
                        foreach (var ally in ctx.Allies)
                        {
                            if (ally.IsDead || ctx.Cards.Get(ally.DataId)?.Class != "BEA") continue;
                            SimHit(ctx, sim, packTarget, perAlly, ref kills, ref effDamage, ref pendingCrown);
                        }
                    }
                    break;
                case "BEA_ACT_001":
                case "HOL_SKL_003":
                    if (target is RuntimeEnemy singleTarget)
                        SimHit(ctx, sim, singleTarget, (int)def.Param("Damage", card.Upgraded, 0),
                            ref kills, ref effDamage, ref pendingCrown);
                    break;
                case "BEA_ACT_002":
                    {
                        int extra = (int)def.Param("ExtraAttackDamage", card.Upgraded, 0);
                        foreach (var ally in ctx.Allies)
                        {
                            if (ally.IsDead || !ally.Statuses.CanAct || ctx.Cards.Get(ally.DataId)?.Class != "BEA") continue;
                            var chargeTarget = SimDefaultAllyTarget(ctx, sim);
                            if (chargeTarget == null) break;
                            SimHit(ctx, sim, chargeTarget, ctx.EffectiveAttack(ally) + extra,
                                ref kills, ref effDamage, ref pendingCrown, isAttack: true, source: ally);
                        }
                    }
                    break;
                case "HOL_ACT_001":
                    if (target is RuntimeEnemy judgeTarget)
                    {
                        SimHit(ctx, sim, judgeTarget, (int)def.Param("Damage", card.Upgraded, 0),
                            ref kills, ref effDamage, ref pendingCrown);
                        if (sim.TryGetValue(judgeTarget, out var afterJudge) && afterJudge.Hp > 0 && !judgeTarget.Flags.Invincible && !judgeTarget.IsBoss)
                        {
                            int threshold = (int)def.Param("ExecuteThreshold", card.Upgraded, 0);
                            if (threshold > 0)
                            {
                                int effectiveThreshold = System.Math.Min(45, threshold + (ctx.Relics.Contains("REL_BOSS_4F") ? 5 : 0));
                                if ((long)afterJudge.Hp * 100L <= (long)judgeTarget.MaxHP.FinalValue * effectiveThreshold)
                                    SimHit(ctx, sim, judgeTarget, afterJudge.Hp, ref kills, ref effDamage, ref pendingCrown, isStatusTick: true, ignoreShield: true);
                            }
                        }
                    }
                    break;
                case "HOL_ACT_002":
                    if (target is RuntimeEnemy finalTarget && sim.TryGetValue(finalTarget, out var finalState) && finalState.Hp > 0 && !finalTarget.Flags.Invincible)
                        SimHit(ctx, sim, finalTarget, finalState.Hp, ref kills, ref effDamage, ref pendingCrown, isStatusTick: true, ignoreShield: true);
                    break;
                case "NEC_ACT_003":
                    {
                        double mult = def.Param("DamageMult", card.Upgraded, 1.0);
                        foreach (var ally in ctx.Allies)
                        {
                            if (ally.IsDead) continue;
                            var pos = ctx.Field.PositionOf(ally);
                            RuntimeEnemy vortexTarget = null;
                            if (pos.HasValue && ctx.Field.At(TeamType.Enemy, pos.Value) is RuntimeEnemy opposite
                                && sim.TryGetValue(opposite, out var oppState) && oppState.Hp > 0)
                                vortexTarget = opposite;
                            else
                                vortexTarget = SimFrontLine(ctx, sim);
                            if (vortexTarget == null) continue;
                            int dmg = (int)System.Math.Floor(ally.CurrentHP * mult);
                            SimHit(ctx, sim, vortexTarget, dmg, ref kills, ref effDamage, ref pendingCrown);
                        }
                    }
                    break;
                case "NEC_ACT_004":
                    if (target is RuntimeEnemy drainTarget)
                        lifeDrainDealt = SimHit(ctx, sim, drainTarget, (int)def.Param("Damage", card.Upgraded, 15),
                            ref kills, ref effDamage, ref pendingCrown);
                    break;
                case "BEA_MON_001":
                    {
                        int hits = (int)MonsterParam(def, "OnSummon/Attack");
                        int atk = card.Upgraded && def.UpAtk.HasValue ? def.UpAtk.Value : def.Atk;
                        if (ctx.Relics.Contains("REL_UNC_002"))
                            atk += System.Math.Min(RelicEffects.SealMaxBonus, ctx.Enemies.Count(e => !e.IsDead && e.Statuses.Has(StatusType.Burn)));
                        for (int i = 0; i < hits; i++)
                        {
                            var front = SimFrontLine(ctx, sim);
                            if (front == null) break;
                            SimHit(ctx, sim, front, atk, ref kills, ref effDamage, ref pendingCrown);
                        }
                    }
                    break;
                default:
                    {
                        int genericDmg = (int)def.Param("Damage", card.Upgraded, 0);
                        if (genericDmg > 0)
                        {
                            if (target is RuntimeEnemy one)
                                SimHit(ctx, sim, one, genericDmg, ref kills, ref effDamage, ref pendingCrown);
                            else if (target == null)
                            {
                                foreach (var e in ctx.Enemies)
                                {
                                    if (e.IsTargetable)
                                        SimHit(ctx, sim, e, genericDmg, ref kills, ref effDamage, ref pendingCrown);
                                }
                            }
                        }
                    }
                    break;
            }

            draft.KillCount = kills;
            draft.EffectiveDamage = effDamage;
            draft.Kill = kills > 0;
            draft.EstimatedDamage = effDamage;

            // 2) 확정 생존 V (실제 회복 가능 HP + 상한·유지 반영 추가 유효 보호막, 중복 계산 방지)
            var healRoom = new Dictionary<RuntimeUnit, int>();
            var shieldRoom = new Dictionary<RuntimeUnit, int>();
            int AddHeal(RuntimeUnit unit, int amount)
            {
                if (unit == null || unit.IsDead || unit.Flags.CannotHeal || amount <= 0) return 0;
                if (!healRoom.TryGetValue(unit, out int room))
                    room = System.Math.Max(0, unit.MaxHP.FinalValue - unit.CurrentHP);
                int gain = System.Math.Min(amount, room);
                healRoom[unit] = room - gain;
                return gain;
            }
            int AddShield(RuntimeUnit unit, int amount)
            {
                if (unit == null || unit.IsDead || amount <= 0) return 0;
                if (!shieldRoom.TryGetValue(unit, out int room))
                    room = System.Math.Max(0, StatusContainer.MaxShield - unit.Shield);
                int gain = System.Math.Min(amount, room);
                shieldRoom[unit] = room - gain;
                return gain;
            }

            int survival = 0;
            switch (def.Id)
            {
                case "HOL_SKL_001":
                    survival += AddHeal(target, (int)def.Param("Heal", card.Upgraded, 0));
                    break;
                case "HOL_ACT_004":
                    {
                        int heal = (int)def.Param("Heal", card.Upgraded, 0);
                        foreach (var ally in ctx.Allies) survival += AddHeal(ally, heal);
                    }
                    break;
                case "HOL_MON_012":
                    {
                        int heal = (int)MonsterParam(def, "OnSummon/CleanseAll+Heal");
                        foreach (var ally in ctx.Allies) survival += AddHeal(ally, heal);
                    }
                    break;
                case "NEC_SKL_002":
                    {
                        int baseShield = (int)def.Param("Shield", card.Upgraded, 3);
                        int frontBonus = (int)def.Param("FrontBonus", card.Upgraded, 2);
                        foreach (var ally in ctx.Allies)
                        {
                            survival += AddShield(ally, baseShield);
                            if (ctx.Field.PositionOf(ally) == SlotPosition.Front)
                                survival += AddShield(ally, frontBonus);
                        }
                    }
                    break;
                case "ELE_SKL_002":
                case "HOL_SKL_002":
                    {
                        int shield = (int)def.Param("Shield", card.Upgraded, 0);
                        foreach (var ally in ctx.Allies) survival += AddShield(ally, shield);
                    }
                    break;
                case "HOL_MON_006":
                    {
                        int shield = (int)MonsterParam(def, "OnSummon/GainShield");
                        foreach (var ally in ctx.Allies) survival += AddShield(ally, shield);
                        if (shield > 0) survival += System.Math.Min(shield, StatusContainer.MaxShield);
                    }
                    break;
                case "HOL_MON_013":
                    {
                        int shield = (int)MonsterParam(def, "OnSummon/GainShield");
                        if (shield > 0) survival += System.Math.Min(shield, StatusContainer.MaxShield);
                    }
                    break;
                case "NEC_ACT_004":
                    if (lifeDrainDealt > 0)
                    {
                        var low = ctx.Allies.Where(a => !a.IsDead).OrderBy(a => a.CurrentHP)
                            .ThenBy(a => (int?)ctx.Field.PositionOf(a) ?? 9).FirstOrDefault();
                        if (low != null)
                            survival += AddHeal(low, (int)System.Math.Floor(lifeDrainDealt * def.Param("HealRatio", card.Upgraded, 0.5)));
                    }
                    break;
                default:
                    {
                        int genericHeal = (int)def.Param("Heal", card.Upgraded, 0);
                        int genericShield = (int)def.Param("Shield", card.Upgraded, 0);
                        if (genericHeal > 0) survival += AddHeal(target ?? ctx.Player, genericHeal);
                        if (genericShield > 0) survival += AddShield(target ?? ctx.Player, genericShield);
                    }
                    break;
            }
            draft.SurvivalValue = survival;
            draft.Survival = survival > 0;

            // 3) 희생·Crystal 확보 (유효 획득량, 소비량과 독립 계산, FIX-06 조건 유지)
            if (def.Id == "NEC_ACT_001" && target is RuntimeMonster riteVictim
                && !riteVictim.IsDead && !riteVictim.IsSoulbound && !riteVictim.SacrificeReserved
                && ctx.Field.PositionOf(riteVictim).HasValue)
            {
                draft.EffectiveCrystalGain = SacrificeAction.PreviewGain(ctx, riteVictim) + (int)def.Param("CrystalBonus", card.Upgraded, 1);
                draft.SacrificeLevel = riteVictim.Level;
            }
            else if (def.Id == "NEU_ACT_002" && chosen != null)
            {
                draft.EffectiveCrystalGain = chosen.Cost * (int)def.Param("Multiplier", card.Upgraded, 2);
                draft.SacrificeLevel = 0;
            }
            else if (def.Id == "NEC_MON_007" && target is RuntimeMonster priestVictim
                && !priestVictim.IsDead && !priestVictim.IsSoulbound && !priestVictim.SacrificeReserved
                && ctx.Field.PositionOf(priestVictim).HasValue)
            {
                draft.EffectiveCrystalGain = SacrificeAction.PreviewGain(ctx, priestVictim);
                draft.SacrificeLevel = priestVictim.Level;
            }
        }

        static double MonsterParam(CardDefinition def, string key) =>
            def != null && def.MonsterEffectValues.TryGetValue(key, out double val) ? val : 0;

        static int SimHit(BattleContext ctx, Dictionary<RuntimeEnemy, (int Shield, int Hp)> sim, RuntimeEnemy enemy,
            int baseDamage, ref int kills, ref int effectiveDamage, ref int pendingCrown,
            bool isStatusTick = false, bool ignoreShield = false, bool isAttack = false, RuntimeUnit source = null, double multiplier = 1.0)
        {
            if (enemy == null || !sim.TryGetValue(enemy, out var state) || state.Hp <= 0 || enemy.Flags.Invincible) return 0;
            int dmgBase = baseDamage;
            if (isAttack && !isStatusTick && source is RuntimeMonster && source.Team == TeamType.Player && pendingCrown > 0)
            {
                dmgBase += pendingCrown;
                pendingCrown = 0;
            }
            double mult = multiplier == 0 ? 1.0 : multiplier;
            if (isAttack && ctx.IsAbyssHeartEmpowered(source)) mult *= 1.5;
            int raw = isStatusTick
                ? DamageCalculator.TickDamage(dmgBase)
                : DamageCalculator.AttackDamage(new DamageRequest
                {
                    BaseDamage = dmgBase,
                    Multiplier = mult,
                    AttackerWeak = source != null && !(source is RuntimePlayer) && source.Statuses.Has(StatusType.Weak),
                    TargetDef = enemy.EffectiveDefense,
                    TargetVulnerable = enemy.Statuses.Has(StatusType.Vulnerable),
                    FlatReduction = MonsterEffects.DamageReductionFor(ctx, enemy)
                });
            int absorbed = raw > 0 && !ignoreShield ? System.Math.Min(raw, state.Shield) : 0;
            int newShield = state.Shield - absorbed;
            int hpDmg = raw > 0 ? raw - absorbed : 0;
            int actual = System.Math.Min(hpDmg, state.Hp);
            int newHp = state.Hp - actual;
            sim[enemy] = (newShield, newHp);
            effectiveDamage += actual;
            if (state.Hp > 0 && newHp <= 0) kills++;
            return actual;
        }

        static RuntimeEnemy SimFrontLine(BattleContext ctx, Dictionary<RuntimeEnemy, (int Shield, int Hp)> sim)
        {
            for (int i = 0; i < BattleField.EnemySlotCount; i++)
            {
                if (ctx.Field.At(TeamType.Enemy, (SlotPosition)i) is RuntimeEnemy e
                    && sim.TryGetValue(e, out var state) && state.Hp > 0)
                    return e;
            }
            return null;
        }

        static RuntimeEnemy SimDefaultAllyTarget(BattleContext ctx, Dictionary<RuntimeEnemy, (int Shield, int Hp)> sim)
        {
            foreach (var e in ctx.Enemies)
            {
                if (sim.TryGetValue(e, out var state) && state.Hp > 0 && e.Statuses.Has(StatusType.Taunt))
                    return e;
            }
            return SimFrontLine(ctx, sim);
        }

        Draft SelectGreedy(BattleContext ctx, List<Draft> drafts)
        {
            if (HpRatio(ctx) < 30)
            {
                var survive = BestEff(drafts.Where(d => d.Survival));
                if (survive != null) return survive;
            }
            var kill = BestEff(drafts.Where(d => d.Kill));
            if (kill != null) return kill;
            var lv3 = BestEff(drafts.Where(d => d.IsSummon && d.Level >= 3));
            if (lv3 != null) return lv3;
            bool summonReady = drafts.Any(d => d.IsSummon);
            var fuse = drafts.Where(d => d.Kind == "fuse").OrderBy(d => d.Key, System.StringComparer.Ordinal).FirstOrDefault();
            if (fuse != null && (FieldBlocked(ctx) || !summonReady)) return fuse;
            if (WantsCrystal(ctx) || FieldBlocked(ctx))
            {
                var sac = drafts.Where(d => d.Kind == "sacrifice" || d.CardId == "NEC_ACT_001")
                    .OrderBy(d => d.Fodder ? 0 : 1).ThenBy(d => d.Level).ThenBy(d => d.TargetHp).ThenBy(d => d.Key, System.StringComparer.Ordinal)
                    .FirstOrDefault();
                if (sac != null) return sac;
            }
            var attack = BestEff(drafts.Where(d => d.EstimatedDamage > 0 || d.IsSummon));
            if (attack != null) return attack;
            return BestEff(drafts);
        }

        static Draft BestEff(IEnumerable<Draft> source)
        {
            Draft best = null;
            foreach (var draft in source)
            {
                if (best == null || Eff(draft) > Eff(best) || (Eff(draft) == Eff(best) && string.CompareOrdinal(draft.Key, best.Key) < 0))
                    best = draft;
            }
            return best;
        }

        static int Eff(Draft draft) => draft.Score * 100 / System.Math.Max(draft.Cost, 1);

        int ScoreOf(BattleContext ctx, Draft draft)
        {
            if (_kind == PickKind.Random) return 1;
            if (_kind == PickKind.Greedy) return GreedyScore(draft);
            if (_kind == PickKind.Guard) return GuardScore(ctx, draft);
            if (draft.Kind == "sacrifice")
            {
                int score = 480 + draft.CrystalGain * 15;
                if (_bias == "NEC") score += 120;
                if (_bias == "ELE" || _bias == "BEA") score -= 40;
                return score;
            }
            if (draft.Kind == "fuse")
            {
                int score = 660;
                if (_bias == "NEC") score += 80;
                if (FreeSlots(ctx).Count > 0 && LivingAllies(ctx).Count == 0) score = 200;
                return score;
            }
            if (draft.Kind == "command") return 55;
            if (draft.Kind == "target") return 70;
            if (draft.Kind == "move") return 160;
            return CardScore(ctx, draft);
        }

        int GuardScore(BattleContext ctx, Draft draft)
        {
            bool threatened = IncomingAttack(ctx);
            int ratio = HpRatio(ctx);
            bool pressed = threatened && ratio <= 55;
            if (draft.Kind == "command")
            {
                bool defend = draft.Key != null && draft.Key.EndsWith(":Defend", System.StringComparison.Ordinal);
                if (threatened && defend) return 900;
                if (!threatened && !defend) return 80;
                return 30;
            }
            if (draft.Kind == "target") return threatened ? 40 : 120;
            if (draft.Kind == "move") return 20;
            if (draft.Kind == "sacrifice") return pressed ? 10 : 80 + draft.CrystalGain;
            if (draft.Kind == "fuse") return pressed ? 10 : 200;
            var def = ctx.Cards == null ? null : ctx.Cards.Get(draft.CardId);
            if (def == null) return 1;
            if (def.Id == "ELE_SKL_002") return threatened ? 1400 : 500;
            if (draft.Survival)
            {
                int score = 400;
                if (threatened) score += 700;
                if (ratio < 60) score += 400;
                if (PlayerBurned(ctx) && def.Params.ContainsKey("Heal")) score += 300;
                return score - draft.Cost * 10;
            }
            int enemyBurn = EnemyBurnStacks(ctx);
            if (def.Id == "ELE_ACT_004" || def.Id == "ELE_SKL_003")
                return pressed ? 200 : 800 + enemyBurn * 20 - draft.Cost * 10;
            if (def.Params.ContainsKey("Burn") && !pressed)
                return 700 + (enemyBurn < 6 ? 200 : 0) - draft.Cost * 10;
            if (draft.Kill && !pressed) return 1100 + draft.EstimatedDamage - draft.Cost * 10;
            if (draft.EstimatedDamage > 0)
                return (pressed ? 300 : 650) + draft.EstimatedDamage * 2 - draft.Cost * 15;
            if (draft.IsSummon)
                return pressed ? 250 : 600 + draft.Level * 20 - draft.Cost * 10;
            return pressed ? 50 : 200 - draft.Cost * 5;
        }

        bool IncomingAttack(BattleContext ctx)
        {
            foreach (var enemy in ctx.Enemies)
            {
                if (!enemy.IsTargetable) continue;
                var kind = ctx.IntentOf(enemy);
                if (kind == IntentKind.SingleAttack || kind == IntentKind.AoE) return true;
            }
            return false;
        }

        static int EnemyBurnStacks(BattleContext ctx)
        {
            int stacks = 0;
            foreach (var enemy in ctx.Enemies)
            {
                if (enemy.IsTargetable) stacks += enemy.Statuses.Stacks(StatusType.Burn);
            }
            return stacks;
        }

        int GreedyScore(Draft draft)
        {
            if (draft.Survival) return 800 + draft.EstimatedDamage;
            if (draft.Kill) return 700 + draft.EstimatedDamage;
            if (draft.IsSummon && draft.Level >= 3) return 600 + draft.Level * 10;
            if (draft.Kind == "sacrifice" || draft.CardId == "NEC_ACT_001") return 400 + draft.CrystalGain * 20;
            if (draft.EstimatedDamage > 0 || draft.IsSummon) return 300 + draft.EstimatedDamage + draft.Level * 5;
            if (draft.Kind == "fuse") return 250;
            if (draft.Kind == "command" || draft.Kind == "target") return 20;
            if (draft.Kind == "move") return 15;
            return 10;
        }

        int CardScore(BattleContext ctx, Draft draft)
        {
            var def = ctx.Cards.Get(draft.CardId);
            if (def == null) return 1;
            if (def.Id == "NEU_ACT_001") return 1250;
            if (def.Id == "CUR_001") return 40;
            if (draft.IsSummon)
            {
                int score = def.Id == Shard ? 420 : 1000 + def.Atk * 8 + def.Hp / 2 + def.Cost * 5 + def.Level * 20;
                if (def.Id == Shard)
                {
                    if (draft.Slot == (int)SlotPosition.Back) score += 30;
                    else if (draft.Slot == (int)SlotPosition.Middle) score += 15;
                }
                else if (draft.Slot == (int)SlotPosition.Front) score += 30;
                if (def.Level >= 3) score += 200;
                if (def.Class == _bias) score += 80;
                if (def.Id == "NEC_MON_007" && draft.Fodder && _bias == "NEC") score += 100;
                if (def.Id == "NEC_MON_007" && draft.HasTarget && !draft.Fodder) score -= 80;
                return score;
            }
            if (def.Id == "NEC_ACT_001")
            {
                int score = 560 + draft.CrystalGain * 10;
                if (_bias == "NEC" && (WantsCrystal(ctx) || FieldBlocked(ctx)))
                {
                    score += 800;
                    if (ctx.SacrificesThisTurn == 0 && ctx.FirstSacrificeBonus > 0) score += 80;
                }
                else if (_bias == "NEC") score += 40;
                return score;
            }
            if (def.Id == "NEC_SKL_001") return _bias == "NEC" ? 700 : 300;
            if (def.Id == "NEU_ACT_002") return (WantsCrystal(ctx) || FieldBlocked(ctx)) ? 530 : -1;
            if (def.Id == "NEC_SKL_004") return 500 + (_bias == "NEC" ? 80 : 0);
            if (def.Id == "HOL_SKL_004") return 1100 + (_bias == "HOL" || _bias == "NEC" ? 100 : 0);
            int ratio = HpRatio(ctx);
            if (draft.Survival)
            {
                int score = ratio < 70 || PlayerBurned(ctx) ? 980 : 280;
                if (_bias == "HOL") score += 200;
                if (_bias == "ELE" && ctx.Relics.Contains("REL_CORRUPT_CHALICE")) score += 160;
                if (_bias == "BEA" && ctx.Relics.Contains("REL_ABYSS_HEART") && ratio > 25) score -= 220;
                return score;
            }
            if (draft.Kill) return 1200 + draft.EstimatedDamage;
            if (draft.EstimatedDamage > 0)
            {
                int score = 800 + draft.EstimatedDamage * 3;
                if (_bias == "BEA") score += 120;
                if (_bias == "ELE") score += 80;
                return score;
            }
            if (def.Params.ContainsKey("Poison") || def.Params.ContainsKey("Burn") || def.Params.ContainsKey("Weak") || def.Params.ContainsKey("Vulnerable"))
            {
                int score = 740;
                if (_bias == "ELE" || _bias == "NEC") score += 80;
                if (_bias == "ELE" && def.Params.ContainsKey("Burn"))
                {
                    score += 500;
                    if (ctx.Relics.Contains("REL_CORRUPT_CHALICE")) score += 40;
                }
                if (_bias == "BEA" && def.Params.ContainsKey("Vulnerable")) score += 80;
                if (_bias == "BEA" && LivingAllies(ctx).Count > 0
                    && (def.Params.ContainsKey("Vulnerable") || def.Params.ContainsKey("Weak"))) score += 450;
                return score;
            }
            return 360 + (_bias != "common" && def.Class == _bias ? 40 : 0);
        }

        bool Play(BattleContext ctx, RuntimeCard card, RuntimeUnit target, SlotPosition? position, RuntimeCard chosen, bool summon)
        {
            string targetKey = target != null ? StableUnit(ctx, target) : (position.HasValue ? position.Value.ToString() : null);
            var result = ctx.PlayCard(card, target, position, chosen);
            if (result != PlayResult.Ok)
            {
                Reject(card.CardId);
                return false;
            }
            Add(Tally.Played, card.CardId);
            if (summon) Tally.SummonCards++;
            EmitTrace(new TraceEntry
            {
                Kind = "action",
                Turn = ctx.Turn,
                Action = summon ? "summon" : "play",
                CardId = card.CardId,
                InstanceId = card.InstanceId,
                SecondInstanceId = chosen == null ? (int?)null : chosen.InstanceId,
                Target = targetKey
            });
            return true;
        }

        void FillCardFlags(BattleContext ctx, CardDefinition def, RuntimeCard card, RuntimeUnit target, Draft draft)
        {
            int damage = (int)def.Param("Damage", card.Upgraded, 0);
            int heal = (int)def.Param("Heal", card.Upgraded, 0);
            int shield = (int)def.Param("Shield", card.Upgraded, 0);
            draft.Survival = heal > 0 || shield > 0;
            if (damage <= 0 || ctx.Enemies.Count == 0) return;
            if (target is RuntimeEnemy one)
            {
                ApplyDamageFlag(ctx, one, damage, draft);
                return;
            }
            if (target != null) return;
            foreach (var enemy in ctx.Enemies)
            {
                if (!enemy.IsTargetable) continue;
                int raw = RawDamage(ctx, enemy, damage);
                draft.EstimatedDamage += raw;
                var after = DamageCalculator.ApplyToShieldAndHp(raw, enemy.Shield, enemy.CurrentHP);
                if (after.hp <= 0) draft.Kill = true;
            }
        }

        static void ApplyDamageFlag(BattleContext ctx, RuntimeEnemy enemy, int damage, Draft draft)
        {
            int raw = RawDamage(ctx, enemy, damage);
            draft.EstimatedDamage = raw;
            var after = DamageCalculator.ApplyToShieldAndHp(raw, enemy.Shield, enemy.CurrentHP);
            draft.Kill = after.hp <= 0;
            draft.TargetHp = enemy.CurrentHP;
        }

        static int RawDamage(BattleContext ctx, RuntimeEnemy enemy, int damage)
        {
            return DamageCalculator.AttackDamage(new DamageRequest
            {
                BaseDamage = damage,
                Multiplier = 1,
                TargetDef = enemy.EffectiveDefense,
                TargetVulnerable = enemy.Statuses.Has(StatusType.Vulnerable),
                FlatReduction = MonsterEffects.DamageReductionFor(ctx, enemy)
            });
        }

        RuntimeCard ChooseDiscard(BattleContext ctx)
        {
            var hand = ctx.Player.Deck.Hand.OrderBy(c => c.InstanceId).ToList();
            if (hand.Count == 0) return null;
            var curse = hand.FirstOrDefault(c => IsCurse(ctx, c));
            if (curse != null) return curse;
            bool open = FreeSlots(ctx).Count > 0;
            var blocked = hand.Where(c => IsMonster(ctx, c) && !open).OrderByDescending(c => c.Cost).ThenBy(c => c.InstanceId).FirstOrDefault();
            if (blocked != null) return blocked;
            var expensive = hand.Where(c => ctx.Cards.Get(c.CardId) != null && ctx.Player.CurrentCrystal < ctx.Cards.Get(c.CardId).CostFor(c.Upgraded))
                .OrderByDescending(c => c.Cost).ThenBy(c => c.InstanceId).FirstOrDefault();
            if (expensive != null) return expensive;
            return hand.OrderBy(c => c.CardId == Shard ? 0 : 1).ThenBy(c => c.Cost).ThenBy(c => c.InstanceId).First();
        }

        UnitCommand DesiredCommand(BattleContext ctx)
        {
            if (_kind == PickKind.OfficialGreedy)
            {
                if (!IsLowHp(ctx)) return UnitCommand.Attack;
                if (Name == PolicyFactory.OfficialPolicyV4 && _previousMainHp.HasValue && ctx.Player.CurrentHP >= _previousMainHp.Value)
                    return UnitCommand.Attack;
                return UnitCommand.Defend;
            }
            if (_kind == PickKind.Guard && IncomingAttack(ctx)) return UnitCommand.Defend;
            int ratio = HpRatio(ctx);
            if (_bias == "BEA") return ratio <= 15 ? UnitCommand.Defend : UnitCommand.Attack;
            if (_bias == "HOL" || _bias == "ELE") return ratio <= 40 ? UnitCommand.Defend : UnitCommand.Attack;
            return ratio <= 30 ? UnitCommand.Defend : UnitCommand.Attack;
        }

        static int HpRatio(BattleContext ctx)
        {
            int max = ctx.Player.MaxHP.FinalValue;
            if (max <= 0) return 100;
            return ctx.Player.CurrentHP * 100 / max;
        }

        static bool PlayerBurned(BattleContext ctx) => ctx.Player.Statuses.Has(StatusType.Burn);

        static List<SlotPosition> FreeSlots(BattleContext ctx)
        {
            var list = new List<SlotPosition>();
            foreach (var slot in new[] { SlotPosition.Front, SlotPosition.Middle, SlotPosition.Back })
            {
                if (ctx.Field.At(TeamType.Player, slot) == null) list.Add(slot);
            }
            return list;
        }

        static List<RuntimeMonster> LivingAllies(BattleContext ctx) =>
            ctx.Allies.Where(a => a.IsTargetable && !a.SacrificeReserved).ToList();

        static bool IsFodder(RuntimeMonster monster) =>
            monster != null && !monster.IsDead && !monster.SacrificeReserved && !monster.IsSoulbound
            && (monster.DataId == Shard || monster.IsToken || (monster.Level == 1 && monster.CurrentHP <= 3));

        static bool IsMonster(BattleContext ctx, RuntimeCard card)
        {
            var def = ctx.Cards == null ? null : ctx.Cards.Get(card.CardId);
            return def != null && def.Type == CardType.Monster;
        }

        static bool IsCurse(BattleContext ctx, RuntimeCard card)
        {
            var def = ctx.Cards == null ? null : ctx.Cards.Get(card.CardId);
            return def != null && def.Type == CardType.Curse;
        }

        static bool WantsCrystal(BattleContext ctx)
        {
            foreach (var card in ctx.Player.Deck.Hand)
            {
                var def = ctx.Cards.Get(card.CardId);
                if (def == null || ctx.Player.CurrentCrystal >= def.CostFor(card.Upgraded)) continue;
                if (def.Type == CardType.Monster && FreeSlots(ctx).Count == 0) continue;
                return true;
            }
            return false;
        }

        static bool FieldBlocked(BattleContext ctx) =>
            FreeSlots(ctx).Count == 0 && ctx.Player.Deck.Hand.Any(c => IsMonster(ctx, c));

        static bool MonsterOk(BattleContext ctx, CardDefinition def, RuntimeCard card, CardHandler handler, SlotPosition slot, RuntimeUnit target)
        {
            if (ctx.Field.At(TeamType.Player, slot) != null) return false;
            var rule = handler == null ? CardTarget.None : handler.Target;
            bool takesAlly = rule == CardTarget.OptionalAlly || rule == CardTarget.AdjacentAlly || rule == CardTarget.SelectedFriendly;
            if (rule == CardTarget.SelectedFriendly && !TargetOk(ctx, rule, target)) return false;
            if (target != null && !takesAlly) return false;
            if (target != null && rule != CardTarget.SelectedFriendly && !TargetOk(ctx, CardTarget.SelectedAlly, target)) return false;
            if (handler != null && handler.Validate != null)
            {
                var play = new CardPlay { Card = card, Def = def, Target = target, Position = slot };
                if (!handler.Validate(ctx, play)) return false;
            }
            return true;
        }

        static IEnumerable<RuntimeUnit> MonsterTargets(BattleContext ctx, CardTarget rule)
        {
            if (rule == CardTarget.None || rule == CardTarget.OptionalAlly) yield return null;
            if (rule == CardTarget.OptionalAlly || rule == CardTarget.SelectedAlly || rule == CardTarget.AdjacentAlly || rule == CardTarget.SelectedFriendly)
            {
                foreach (var ally in LivingAllies(ctx)) yield return ally;
            }
            if (rule == CardTarget.SelectedFriendly && ctx.Player != null && !ctx.Player.IsDead) yield return ctx.Player;
        }

        static List<RuntimeUnit> SkillTargets(BattleContext ctx, CardTarget rule)
        {
            var list = new List<RuntimeUnit>();
            switch (rule)
            {
                case CardTarget.None:
                    list.Add(null);
                    break;
                case CardTarget.SelectedEnemy:
                    foreach (var enemy in ctx.Enemies) if (enemy.IsTargetable) list.Add(enemy);
                    break;
                case CardTarget.SelectedAlly:
                    list.AddRange(LivingAllies(ctx));
                    break;
                case CardTarget.SelectedFriendly:
                    if (ctx.Player != null && !ctx.Player.IsDead) list.Add(ctx.Player);
                    list.AddRange(LivingAllies(ctx));
                    break;
                case CardTarget.GraveyardAlly:
                    foreach (var unit in ctx.Graveyard)
                    {
                        if (unit is RuntimeMonster monster && ctx.CanReviveAlly(monster)) list.Add(monster);
                    }
                    break;
            }
            return list;
        }

        static List<RuntimeCard> ChosenCards(BattleContext ctx, RuntimeCard card, CardPick pick)
        {
            var list = new List<RuntimeCard>();
            if (pick == CardPick.None)
            {
                list.Add(null);
                return list;
            }
            if (pick == CardPick.DiscardMonster)
            {
                foreach (var other in ctx.Player.Deck.DiscardPile)
                {
                    if (IsMonster(ctx, other)) list.Add(other);
                }
            }
            else if (pick == CardPick.HandMonster)
            {
                foreach (var other in ctx.Player.Deck.Hand)
                {
                    if (other != card && IsMonster(ctx, other)) list.Add(other);
                }
            }
            return list;
        }

        static bool TargetOk(BattleContext ctx, CardTarget rule, RuntimeUnit target)
        {
            switch (rule)
            {
                case CardTarget.None: return target == null;
                case CardTarget.SelectedEnemy: return target is RuntimeEnemy enemy && enemy.IsTargetable && ctx.Enemies.Contains(enemy);
                case CardTarget.SelectedAlly: return target is RuntimeMonster ally && ally.IsTargetable && ctx.Allies.Contains(ally) && !ally.SacrificeReserved;
                case CardTarget.SelectedFriendly:
                    return (target != null && target == ctx.Player && !target.IsDead) || TargetOk(ctx, CardTarget.SelectedAlly, target);
                case CardTarget.OptionalAlly: return target == null || TargetOk(ctx, CardTarget.SelectedAlly, target);
                case CardTarget.GraveyardAlly: return target is RuntimeMonster dead && ctx.CanReviveAlly(dead);
                default: return false;
            }
        }

        internal bool EvaluationLeavesState(BattleContext ctx, out int legal)
        {
            string before = Fingerprint(ctx);
            var banned = new HashSet<string>();
            var drafts = Build(ctx, banned);
            legal = drafts.Count;
            Select(ctx, drafts, 0, banned);
            return Fingerprint(ctx) == before;
        }

        static string Fingerprint(BattleContext ctx)
        {
            var text = new StringBuilder();
            text.Append(ctx.State).Append('|').Append(ctx.Player.CurrentCrystal).Append('|').Append(ctx.Player.FusionCharge).Append('|').Append(ctx.Outcome);
            foreach (var card in ctx.Player.Deck.Hand) text.Append(',').Append(card.InstanceId);
            text.Append(";d");
            foreach (var card in ctx.Player.Deck.DiscardPile) text.Append(',').Append(card.InstanceId);
            text.Append(";a");
            foreach (var ally in ctx.Allies) text.Append(ally.UnitId).Append(ally.CurrentHP).Append((int)ally.Command).Append(ally.IsDead);
            text.Append(";e");
            foreach (var enemy in ctx.Enemies) text.Append(enemy.UnitId).Append(enemy.CurrentHP).Append(enemy.IsDead);
            text.Append(ctx.Graveyard.Count).Append(ctx.FusionHistory.Count);
            return text.ToString();
        }

        static string StableUnit(BattleContext ctx, RuntimeUnit unit)
        {
            if (unit == null) return "-";
            if (unit is RuntimePlayer) return "player";
            var pos = ctx.Field.PositionOf(unit);
            if (pos.HasValue) return unit.Team + ":" + ((int)pos.Value).ToString() + ":" + unit.DataId;
            for (int i = 0; i < ctx.Graveyard.Count; i++)
            {
                if (ReferenceEquals(ctx.Graveyard[i], unit)) return "grave:" + i.ToString() + ":" + unit.DataId;
            }
            return "off:" + unit.DataId;
        }

        static int StableIndex(long seed, int turn, int step, int count)
        {
            if (count <= 1) return 0;
            unchecked
            {
                ulong x = (ulong)seed;
                x ^= (ulong)(uint)turn * 0x9E3779B97F4A7C15UL;
                x ^= (ulong)(uint)step * 0xBF58476D1CE4E5B9UL;
                x += 0x9E3779B97F4A7C15UL;
                ulong z = x;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                z ^= z >> 31;
                return (int)(z % (uint)count);
            }
        }

        void Note(string text)
        {
            if (_notes.Contains(text) || _notes.Count >= 24) return;
            _notes.Add(text);
        }

        void Reject(string id)
        {
            RejectedPlays++;
            Add(Tally.Failed, id);
        }

        static void Add(Dictionary<string, int> map, string key)
        {
            map.TryGetValue(key, out int count);
            map[key] = count + 1;
        }
    }
}
