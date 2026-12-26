using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>카드 입력 유형 19가지 (§7.6 DC-UI-06). 값은 표의 번호와 같다.</summary>
    public enum CardInputType
    {
        /// <summary>표에 없는 카드. 화면이 받지 않는다.</summary>
        None = 0,
        Enemy = 1,
        Ally = 2,
        AllyElement = 3,
        EnemyAlly = 4,
        OneOrTwoAllies = 5,
        NoTarget = 6,
        DrawPileSearch = 7,
        HandCard = 8,
        DiscardCard = 9,
        Revive = 10,
        Token = 11,
        Sacrifice = 12,
        SacrificeEnemy = 13,
        SacrificeReserve = 14,
        OptionalSacrifice = 15,
        Fusion = 16,
        Summon = 17,
        Curse = 18,
        Trap = 19
    }

    /// <summary>입력 한 단계에서 고르는 것.</summary>
    public enum CardInputStep
    {
        /// <summary>더 고를 것이 없다. 확정만 남았다.</summary>
        Confirm,
        Enemy,
        Ally,
        HandCard,
        DiscardCard,
        Token,
        /// <summary>희생할 아군.</summary>
        Sacrifice,
        /// <summary>버린 더미에 있는, 되살릴 몬스터 카드.</summary>
        Revive
    }

    /// <summary>한 단계의 후보. 고를 수 없는 후보도 까닭과 함께 담는다.</summary>
    public sealed class CardInputOption
    {
        /// <summary>한 단계 안에서 후보를 가리키는 값: 개체 ID, 카드 인스턴스 번호, 토큰 정의 ID.</summary>
        public string Key { get; internal set; }
        public string DataId { get; internal set; }
        public bool Valid { get; internal set; }
        /// <summary>고를 수 없는 까닭. 고를 수 있으면 null.</summary>
        public string Reason { get; internal set; }
        /// <summary>부활 후보가 새로 나올 때의 능력치. 부활 후보가 아니면 null.</summary>
        public RevivalPreview Revival { get; internal set; }
        /// <summary>강화된 카드인지. 카드 후보가 아니면 false.</summary>
        public bool Upgraded => Card != null && Card.Upgraded;
        internal RuntimeUnit Unit;
        internal RuntimeCard Card;
    }

    /// <summary>되살린 몬스터의 처음 능력치. 원래 카드의 새 개체이므로 최대 HP이고, 죽기 전의 강화와 상태는 없다 (RD08-R05·Z04).</summary>
    public sealed class RevivalPreview
    {
        public int Hp { get; internal set; }
        public int Attack { get; internal set; }
        public int Defense { get; internal set; }
    }

    /// <summary>
    /// 카드 한 장의 입력 단계 (§7.6). 단계를 모두 모아 카드 사용 명령 하나로 만든다. 모으는 동안 전투는 바뀌지 않으므로 그만두면 변화가 없다.
    /// 후보가 맞는지는 카드 사용과 같은 Core 검사로만 정한다.
    /// </summary>
    public sealed class CardInputFlow
    {
        readonly BattleContext _battle;
        readonly CardHandler _handler;
        readonly List<CardInputStep> _steps = new List<CardInputStep>();
        readonly List<CardInputOption> _picks = new List<CardInputOption>();
        // 이 수만큼 고르면 확정할 수 있다. 나머지 단계는 고르지 않아도 된다.
        int _required;

        public RuntimeCard Card { get; }
        public CardInputType Type { get; }
        /// <summary>이 화면이 받을 수 있는 유형인지.</summary>
        public bool Connected { get; private set; } = true;
        public IReadOnlyList<CardInputOption> Picks => _picks;
        public int StepCount => _steps.Count;
        public CardInputStep Step => _picks.Count < _steps.Count ? _steps[_picks.Count] : CardInputStep.Confirm;
        /// <summary>지금 고른 것만으로 확정할 수 있는지.</summary>
        public bool Ready => Connected && Check(_picks) == PlayResult.Ok;
        /// <summary>희생해야 하는 최소 수. 0이면 희생하지 않아도 된다.</summary>
        public int SacrificeMin { get; }
        /// <summary>희생할 수 있는 최대 수. 0이면 희생 카드가 아니다.</summary>
        public int SacrificeMax { get; }
        /// <summary>지금 고른 희생으로 비워질 칸, 고른 순서.</summary>
        public IReadOnlyList<SlotPosition> FreedSlots => _picks.Where((p, i) => _steps[i] == CardInputStep.Sacrifice)
            .Select(p => _battle.Field.PositionOf(p.Unit)).Where(p => p.HasValue).Select(p => p.Value).ToArray();
        /// <summary>
        /// 이 카드가 새 아군을 놓을 칸 (RD08-S13): 첫 빈 칸, 없으면 처음 비워질 칸. 아직 정해지지 않았거나 놓지 않는 카드면 null.
        /// </summary>
        public SlotPosition? LandingSlot
        {
            get
            {
                if (Type != CardInputType.Summon && Type != CardInputType.OptionalSacrifice
                    && Type != CardInputType.SacrificeReserve && Type != CardInputType.Revive) return null;
                var free = _battle.Field.AutoAllySlot();
                return free ?? FreedSlots.Cast<SlotPosition?>().FirstOrDefault();
            }
        }
        /// <summary>남은 단계가 골라도 되고 안 골라도 되는 단계뿐인지.</summary>
        public bool Optional => _picks.Count >= _required;

        public CardInputFlow(BattleContext battle, RuntimeCard card)
        {
            _battle = battle ?? throw new ArgumentNullException(nameof(battle));
            Card = card ?? throw new ArgumentNullException(nameof(card));
            var def = battle.Cards?.Get(card.CardId);
            _handler = CardEffects.For(def);
            Type = TypeOf(def);
            if (def != null) (SacrificeMin, SacrificeMax) = CardPlayer.SacrificeSpec(def, _handler);
            Plan(def);
        }

        /// <summary>카드 정의에서 입력 유형을 정한다.</summary>
        public static CardInputType TypeOf(CardDefinition def)
        {
            if (def == null) return CardInputType.None;
            var handler = CardEffects.For(def);
            int sacrifice = def.SacrificeMax ?? handler?.SacrificeMax ?? 0;
            if (def.Type == CardType.Curse) return CardInputType.Curse;
            if (def.Type == CardType.Monster) return sacrifice > 0 ? CardInputType.OptionalSacrifice : CardInputType.Summon;
            if (def.IsFusionCard) return CardInputType.Fusion;
            if (def.ImbuesElement) return CardInputType.AllyElement;
            if (handler == null) return def.ActivatesEvolution ? CardInputType.Ally : CardInputType.None;
            if (handler.ReviveMax > 0) return CardInputType.Revive;
            if (handler.AcceptsTokenChoices) return CardInputType.Token;
            if (sacrifice > 0)
                return handler.ReservesSacrificeSummonSlot ? CardInputType.SacrificeReserve
                    : handler.Target == CardTarget.SelectedEnemy ? CardInputType.SacrificeEnemy : CardInputType.Sacrifice;
            if (handler.Pick == CardPick.HandCommonSkill) return CardInputType.HandCard;
            if (handler.Pick != CardPick.None) return CardInputType.DiscardCard;
            if (handler.SearchesDrawPile) return CardInputType.DrawPileSearch;
            if (handler.SecondAllyOptional) return CardInputType.OneOrTwoAllies;
            if (handler.TakesSecondAlly) return CardInputType.EnemyAlly;
            if (handler.Target == CardTarget.SelectedEnemy) return CardInputType.Enemy;
            if (handler.Target == CardTarget.SelectedAlly) return CardInputType.Ally;
            return handler.Target == CardTarget.None ? CardInputType.NoTarget : CardInputType.None;
        }

        void Plan(CardDefinition def)
        {
            switch (Type)
            {
                case CardInputType.Enemy: Need(CardInputStep.Enemy); break;
                case CardInputType.Ally: Need(CardInputStep.Ally); break;
                case CardInputType.EnemyAlly: Need(CardInputStep.Enemy, CardInputStep.Ally); break;
                case CardInputType.OneOrTwoAllies:
                    Need(CardInputStep.Ally);
                    _steps.Add(CardInputStep.Ally);
                    break;
                case CardInputType.HandCard: Need(CardInputStep.HandCard); break;
                case CardInputType.DiscardCard: Need(CardInputStep.DiscardCard); break;
                case CardInputType.Token: Need(CardInputStep.Token); break;
                case CardInputType.Summon: PlanSummonTarget(def); break;
                case CardInputType.Revive: Need(CardInputStep.Revive); break;
                case CardInputType.Sacrifice:
                case CardInputType.SacrificeReserve:
                case CardInputType.SacrificeEnemy:
                case CardInputType.OptionalSacrifice:
                    // 소환할 때 고르는 대상은 꼭 필요하므로, 고르지 않아도 되는 희생보다 먼저 받는다 (공포의 군주).
                    if (Type == CardInputType.OptionalSacrifice) PlanSummonTarget(def);
                    if (SacrificeMin > 0) Need(Enumerable.Repeat(CardInputStep.Sacrifice, SacrificeMin).ToArray());
                    _steps.AddRange(Enumerable.Repeat(CardInputStep.Sacrifice, SacrificeMax - SacrificeMin));
                    if (Type == CardInputType.SacrificeEnemy) Need(CardInputStep.Enemy);
                    break;
                case CardInputType.NoTarget:
                case CardInputType.DrawPileSearch:
                case CardInputType.Curse:
                    break;
                default:
                    Connected = false;
                    break;
            }
        }

        /// <summary>소환할 때 대상을 미리 고르는 특성 (RD-15 R3-B). 고를 아군이 없으면 그 단계는 없다.</summary>
        void PlanSummonTarget(CardDefinition def)
        {
            switch (OfficialMonsterTraitRuntime.PreselectionOf(def))
            {
                case OfficialTraitPreselection.Enemy:
                    Need(CardInputStep.Enemy);
                    break;
                case OfficialTraitPreselection.HealableAlly:
                case OfficialTraitPreselection.PoisonedAlly:
                    Need(CardInputStep.Ally);
                    if (OptionsOf(CardInputStep.Ally).Any(o => Check(new[] { o }) == PlayResult.Ok)) break;
                    _steps.Clear();
                    _required = 0;
                    break;
                case OfficialTraitPreselection.OtherAlly:
                    if (OptionsOf(CardInputStep.Ally).Any()) _steps.Add(CardInputStep.Ally);
                    break;
            }
        }

        void Need(params CardInputStep[] steps)
        {
            _steps.AddRange(steps);
            _required = _steps.Count;
        }

        /// <summary>지금 단계의 후보 전부. 확정만 남았으면 빈 목록이다.</summary>
        public IReadOnlyList<CardInputOption> Options()
        {
            var step = Step;
            var options = OptionsOf(step).ToList();
            foreach (var option in options)
            {
                option.Valid = Completes(option);
                if (!option.Valid)
                    option.Reason = _picks.Any(p => p.Key == option.Key) ? "이미 골랐습니다"
                        : step == CardInputStep.Enemy ? "이 카드로 고를 수 없는 적입니다"
                        : step == CardInputStep.Sacrifice ? "희생할 수 없는 아군입니다"
                        : step == CardInputStep.Revive ? "이 카드로 부활할 수 없습니다"
                        : step == CardInputStep.Ally ? "이 카드의 조건에 맞지 않는 아군입니다"
                        : "이 카드로 고를 수 없습니다";
            }
            return options;
        }

        /// <summary>후보 하나를 고른다. 고를 수 없는 후보면 아무것도 바꾸지 않는다.</summary>
        public bool Pick(string key)
        {
            var option = Options().FirstOrDefault(o => o.Key == key);
            if (option == null || !option.Valid) return false;
            _picks.Add(option);
            return true;
        }

        /// <summary>마지막에 고른 것을 되돌린다. 되돌릴 것이 없으면 false.</summary>
        public bool Undo()
        {
            if (_picks.Count == 0) return false;
            _picks.RemoveAt(_picks.Count - 1);
            return true;
        }

        /// <summary>쓸 수 없는 까닭. 지금 시작할 수 있으면 null.</summary>
        public string BlockedReason()
        {
            var def = _battle.Cards?.Get(Card.CardId);
            if (def == null || Type == CardInputType.None || !Connected) return "사용 불가";
            if (def.Type == CardType.Curse && _handler == null) return "사용할 수 없는 저주";
            if (_battle.Player.CurrentCrystal < CardPlayer.ResolveCost(Card)) return "크리스탈 부족";
            if (_required == 0 && Check(_picks) == PlayResult.Ok) return null;
            // 희생하지 않아도 되는 몬스터 카드는 희생을 골라도 만석에서 쓸 수 없다 (RD08-S14).
            if (!_battle.Field.AutoAllySlot().HasValue && (def.Type == CardType.Monster || Type == CardInputType.Revive)) return "빈 칸 없음";
            if (_required > 0 && Options().Any(o => o.Valid)) return null;
            if (Step == CardInputStep.Revive) return "부활할 카드 없음";
            if (Step == CardInputStep.Sacrifice) return "희생할 아군 없음";
            return _steps.Count > 0 ? "대상 없음" : "조건 부족";
        }

        /// <summary>이 아군을 고르면 실제로 회복할 양과 최대 HP를 넘어 사라질 양. 회복 카드가 아니거나 회복하지 않을 아군이면 null.</summary>
        public (int actual, int overflow)? HealOf(string unitId)
        {
            int amount = _handler?.HealAmount ?? 0;
            var ally = _battle.Allies.FirstOrDefault(a => a.UnitId == unitId && !a.IsDead);
            if (amount <= 0 || ally == null || ally.Flags.CannotHeal || ally.CurrentHP >= ally.MaxHP.FinalValue) return null;
            int actual = Math.Min(amount, ally.MaxHP.FinalValue - ally.CurrentHP);
            return (actual, amount - actual);
        }

        /// <summary>고른 것을 모은 카드 사용 명령.</summary>
        public CardPlay ToPlay() => Build(_picks);

        PlayResult Check(IReadOnlyList<CardInputOption> picks) => CardPlayer.Check(_battle, Build(picks));

        /// <summary>이 후보를 고르고도 끝까지 갈 수 있는지.</summary>
        bool Completes(CardInputOption option)
        {
            var picks = _picks.Append(option).ToList();
            if (picks.Count >= _required) return Check(picks) == PlayResult.Ok;
            return OptionsOf(_steps[picks.Count]).Any(next => Check(picks.Append(next).ToList()) == PlayResult.Ok);
        }

        CardPlay Build(IReadOnlyList<CardInputOption> picks)
        {
            var play = new CardPlay { Card = Card };
            var sacrifices = new List<RuntimeMonster>();
            for (int i = 0; i < picks.Count; i++)
            {
                var pick = picks[i];
                switch (_steps[i])
                {
                    case CardInputStep.Enemy: play.Target = pick.Unit; break;
                    case CardInputStep.Ally:
                        if (play.Target == null) play.Target = pick.Unit;
                        else play.SelectedAttackerOrAlly = pick.Unit as RuntimeMonster;
                        break;
                    case CardInputStep.HandCard:
                    case CardInputStep.DiscardCard: play.ChosenCard = pick.Card; break;
                    case CardInputStep.Token: play.TokenChoices = new[] { pick.DataId }; break;
                    case CardInputStep.Revive: play.ReviveTargets = new[] { pick.Card }; break;
                    case CardInputStep.Sacrifice: sacrifices.Add((RuntimeMonster)pick.Unit); break;
                }
            }
            if (sacrifices.Count > 0)
            {
                play.Sacrifices = sacrifices;
                // 대상이 아군인 희생 카드는 희생할 아군이 곧 대상이다.
                if (_handler?.Target == CardTarget.SelectedAlly) play.Target = sacrifices[0];
            }
            return play;
        }

        IEnumerable<CardInputOption> OptionsOf(CardInputStep step)
        {
            switch (step)
            {
                case CardInputStep.Enemy: return _battle.Enemies.Where(e => !e.IsDead).Select(UnitOption);
                case CardInputStep.Sacrifice:
                case CardInputStep.Ally: return _battle.Allies.Where(a => !a.IsDead).Select(UnitOption);
                case CardInputStep.HandCard: return _battle.Player.Deck.Hand.Where(c => c != Card).Select(CardOption);
                case CardInputStep.DiscardCard: return _battle.Player.Deck.DiscardPile.Select(CardOption);
                case CardInputStep.Revive: return _battle.ReviveCandidates().Select(ReviveOption);
                case CardInputStep.Token: return _handler.TokenCandidates.Select(id => new CardInputOption { Key = id, DataId = id });
                default: return Enumerable.Empty<CardInputOption>();
            }
        }

        CardInputOption ReviveOption(RuntimeCard card)
        {
            var option = CardOption(card);
            var (hp, attack, defense) = MonsterFactory.StatsOf(_battle.Cards.Get(card.CardId), card.Upgraded);
            option.Revival = new RevivalPreview { Hp = hp, Attack = attack, Defense = defense };
            return option;
        }

        static CardInputOption UnitOption(RuntimeUnit unit) => new CardInputOption { Key = unit.UnitId, DataId = unit.DataId, Unit = unit };

        static CardInputOption CardOption(RuntimeCard card) => new CardInputOption { Key = card.InstanceId.ToString(), DataId = card.CardId, Card = card };
    }
}
