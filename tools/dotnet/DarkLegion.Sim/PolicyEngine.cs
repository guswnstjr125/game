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

        public void BeginBattle()
        {
            RejectedPlays = 0;
            HitActionLimit = false;
            BlockReason = null;
            _notes.Clear();
            Tally.Clear();
        }

        public void PlayMainPhase(BattleContext ctx, int maxActions)
        {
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
                var pick = Select(ctx, drafts, step);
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
                    continue;
                }
                if (ctx.State == BattleState.WaitingReplace)
                {
                    var front = ctx.Field.At(TeamType.Player, SlotPosition.Front) as RuntimeMonster;
                    if (front == null || !ctx.Field.ResolveReplace(front, ctx))
                    {
                        BlockReason = "WaitingReplace";
                        return false;
                    }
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
            public int TargetHp;
            public bool Survival;
            public bool Kill;
            public bool IsSummon;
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
            foreach (var draft in FusionDrafts(ctx)) yield return draft;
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
                if (def.Id == "NEC_ACT_001" && _kind != PickKind.Random && !(target is RuntimeMonster rite && IsFodder(rite))) continue;
                if (def.Id == "NEC_SKL_001" && _kind != PickKind.Random && !(target is RuntimeMonster soul && IsFodder(soul))) continue;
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
                        Fodder = target is RuntimeMonster fodder && IsFodder(fodder),
                        TargetHp = target == null ? 0 : target.CurrentHP,
                        CrystalGain = def.Id == "NEC_ACT_001" && target is RuntimeMonster victim
                            ? SacrificeAction.PreviewGain(ctx, victim) + (int)def.Param("CrystalBonus", card.Upgraded, 1)
                            : 0,
                        Apply = () => Play(ctx, card, capturedTarget, null, capturedChosen, false)
                    };
                    FillCardFlags(ctx, def, card, target, draft);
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
                if (ally.SacrificeReserved || ally.IsSoulbound) continue;
                if (_kind == PickKind.Random) { }
                else if (_kind == PickKind.Greedy)
                {
                    if (!want) continue;
                }
                else if (!want || !IsFodder(ally)) continue;
                var captured = ally;
                yield return new Draft
                {
                    Key = "sacrifice:" + StableUnit(ctx, ally),
                    Kind = "sacrifice",
                    CardId = ally.DataId,
                    Level = ally.Level,
                    CrystalGain = SacrificeAction.PreviewGain(ctx, ally),
                    TargetHp = ally.CurrentHP,
                    Fodder = IsFodder(ally),
                    Apply = () =>
                    {
                        var result = ctx.Sacrifice(captured);
                        if (result != SacrificeResult.Ok)
                        {
                            Reject("sacrifice");
                            return false;
                        }
                        Tally.Sacrifices++;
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
                            if (!ctx.TryMoveAlly(captured, capturedSlot)) return false;
                            _moved = true;
                            Tally.Moves++;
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
            return new Draft
            {
                Key = "command:" + StableUnit(ctx, ally) + ":" + cmd,
                Kind = "command",
                Apply = () =>
                {
                    if (!ctx.SetCommand(captured, capturedCmd)) return false;
                    _commanded.Add(captured.UnitId);
                    _targeted.Add(captured.UnitId);
                    Tally.Commands++;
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
                    if (!ctx.SetAttackTarget(captured, capturedEnemy)) return false;
                    _commanded.Add(captured.UnitId);
                    _targeted.Add(captured.UnitId);
                    Tally.Commands++;
                    return true;
                }
            };
        }

        Draft Select(BattleContext ctx, List<Draft> drafts, int step)
        {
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
            var result = ctx.PlayCard(card, target, position, chosen);
            if (result != PlayResult.Ok)
            {
                Reject(card.CardId);
                return false;
            }
            Add(Tally.Played, card.CardId);
            if (summon) Tally.SummonCards++;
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
            legal = Build(ctx, new HashSet<string>()).Count;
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
