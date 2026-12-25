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
        Revive,
        /// <summary>고른 아군에게 줄 원소.</summary>
        Element,
        /// <summary>융합 레시피.</summary>
        Recipe,
        /// <summary>융합 재료: 전장의 아군, 또는 만석일 때 손패의 몬스터 카드.</summary>
        Material
    }

    /// <summary>한 단계의 후보. 고를 수 없는 후보도 까닭과 함께 담는다.</summary>
    public sealed class CardInputOption
    {
        /// <summary>한 단계 안에서 후보를 가리키는 값: 개체 ID, 카드 인스턴스 번호, 토큰 정의 ID, 원소 이름, 레시피 ID.</summary>
        public string Key { get; internal set; }
        public string DataId { get; internal set; }
        public bool Valid { get; internal set; }
        /// <summary>고를 수 없는 까닭. 고를 수 있으면 null.</summary>
        public string Reason { get; internal set; }
        /// <summary>이 후보를 고르면 나올 몬스터의 능력치: 부활, 원소 변환, 융합 결과. 새 몬스터가 나오지 않으면 null.</summary>
        public FormPreview Form { get; internal set; }
        /// <summary>원소 후보. 원소가 아니면 null.</summary>
        public ElementKind? Element { get; internal set; }
        /// <summary>원소 변환이 아니라 강화일 때 더해지는 값. 강화가 아니면 null.</summary>
        public (int attack, int defense, int shield)? Gain { get; internal set; }
        /// <summary>융합 레시피의 두 재료 정의 ID. 레시피가 아니면 null.</summary>
        public IReadOnlyList<string> Materials { get; internal set; }
        /// <summary>전장에도 손패에도 없는 재료 정의 ID. 없으면 빈 목록이다.</summary>
        public IReadOnlyList<string> Missing { get; internal set; } = Array.Empty<string>();
        /// <summary>이 후보를 고르는 단계.</summary>
        public CardInputStep Step { get; internal set; }
        /// <summary>강화된 카드인지. 카드 후보가 아니면 false.</summary>
        public bool Upgraded => Card != null && Card.Upgraded;
        internal RuntimeUnit Unit;
        internal RuntimeCard Card;
    }

    /// <summary>
    /// 새로 나올 몬스터의 처음 능력치. 부활은 원래 카드의 새 개체이므로 최대 HP이고 죽기 전의 강화와 상태가 없다 (RD08-R05·Z04).
    /// 융합 결과도 재료의 강화와 상태를 잇지 않는다 (RD-09 R3-C). 원소 변환은 기존 강화와 상태를 유지한다.
    /// </summary>
    public sealed class FormPreview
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
        // 융합은 고른 레시피와 재료에 따라 단계가 달라지므로 StepsFor로만 읽는다.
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
        public CardInputStep Step => StepAfter(_picks);
        /// <summary>고른 레시피. 융합 카드가 아니거나 아직 고르지 않았으면 null.</summary>
        public CardInputOption Recipe => _picks.FirstOrDefault(p => p.Step == CardInputStep.Recipe);
        /// <summary>지금 고른 것만으로 확정할 수 있는지.</summary>
        public bool Ready => Connected && Check(_picks) == PlayResult.Ok;
        /// <summary>희생해야 하는 최소 수. 0이면 희생하지 않아도 된다.</summary>
        public int SacrificeMin { get; }
        /// <summary>희생할 수 있는 최대 수. 0이면 희생 카드가 아니다.</summary>
        public int SacrificeMax { get; }
        /// <summary>지금 고른 희생으로 비워질 칸, 고른 순서.</summary>
        public IReadOnlyList<SlotPosition> FreedSlots => _picks.Where(p => p.Step == CardInputStep.Sacrifice)
            .Select(p => _battle.Field.PositionOf(p.Unit)).Where(p => p.HasValue).Select(p => p.Value).ToArray();
        /// <summary>
        /// 이 카드가 새 아군을 놓을 칸 (RD08-S13): 첫 빈 칸, 없으면 처음 비워질 칸. 아직 정해지지 않았거나 놓지 않는 카드면 null.
        /// </summary>
        public SlotPosition? LandingSlot
        {
            get
            {
                if (Type == CardInputType.Fusion)
                {
                    // 전장 융합의 결과는 앞쪽 재료 칸에 나온다 (RD-09 F07). 손패 융합은 손패로 나온다.
                    var slots = _picks.Where(p => p.Step == CardInputStep.Material && p.Unit != null).Select(p => _battle.Field.PositionOf(p.Unit)).ToArray();
                    return slots.Length == 2 ? slots.Min() : null;
                }
                if (Type != CardInputType.Summon && Type != CardInputType.OptionalSacrifice
                    && Type != CardInputType.SacrificeReserve && Type != CardInputType.Revive) return null;
                var free = _battle.Field.AutoAllySlot();
                return free ?? FreedSlots.Cast<SlotPosition?>().FirstOrDefault();
            }
        }
        /// <summary>남은 단계가 골라도 되고 안 골라도 되는 단계뿐인지.</summary>
        public bool Optional => _picks.Count >= RequiredFor(_picks);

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
            if (def.Trap != null) return CardInputType.Trap;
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
                case CardInputType.AllyElement: Need(CardInputStep.Ally, CardInputStep.Element); break;
                case CardInputType.Fusion: Need(CardInputStep.Recipe, CardInputStep.Material, CardInputStep.Material); break;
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
                case CardInputType.Trap:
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

        /// <summary>전장 융합의 결과가 소환할 때 적을 고르는 특성을 가지면 그 적도 고른다 (IMP-090 F14).</summary>
        bool NeedsFusionTarget(IReadOnlyList<CardInputOption> picks) => Type == CardInputType.Fusion && picks.Count >= 2 && picks[1].Unit != null
            && OfficialMonsterTraitRuntime.PreselectionOf(_battle.Cards.Get(picks[0].DataId)) == OfficialTraitPreselection.Enemy;

        int RequiredFor(IReadOnlyList<CardInputOption> picks) => _required + (NeedsFusionTarget(picks) ? 1 : 0);

        CardInputStep StepAfter(IReadOnlyList<CardInputOption> picks) => picks.Count < _steps.Count ? _steps[picks.Count]
            : picks.Count == _steps.Count && NeedsFusionTarget(picks) ? CardInputStep.Enemy : CardInputStep.Confirm;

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
                option.Valid = CanFinish(_picks.Append(option).ToList());
                if (!option.Valid)
                    option.Reason = _picks.Any(p => p.Key == option.Key) ? "이미 골랐습니다"
                        : step == CardInputStep.Recipe ? RecipeReason(option)
                        : step == CardInputStep.Material ? "고른 레시피의 재료가 아닙니다"
                        : step == CardInputStep.Element ? "이 아군이 받을 수 없는 원소입니다"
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

        public const string TopAlreadyUsedKey = "ui.card.top_already_used";
        public const string TopUsedRevivableKey = "ui.card.top_used_revivable";
        public const string TopUsedNonRevivableKey = "ui.card.top_used_non_revivable";

        /// <summary>쓸 수 없는 까닭. 지금 시작할 수 있으면 null. 이미 쓴 TOP은 문장 대신 문구 키 <see cref="TopAlreadyUsedKey"/>를 돌려준다.</summary>
        public string BlockedReason()
        {
            var def = _battle.Cards?.Get(Card.CardId);
            if (def == null || Type == CardInputType.None || !Connected) return "사용 불가";
            if (def.Type == CardType.Curse && _handler == null) return "사용할 수 없는 저주";
            if (_battle.IsTopCard(Card) && Card.TopDirectUsedInBattle) return TopAlreadyUsedKey;
            if (_battle.Player.CurrentCrystal < CardPlayer.ResolveCost(_battle, Card)) return "크리스탈 부족";
            var check = Check(_picks);
            if (check == PlayResult.TrapZoneFull) return "함정은 " + TrapZone.Limit + "개까지 설치";
            if (_required == 0 && check == PlayResult.Ok) return null;
            // 희생하지 않아도 되는 몬스터 카드는 희생을 골라도 만석에서 쓸 수 없다 (RD08-S14).
            if (!_battle.Field.AutoAllySlot().HasValue && (def.Type == CardType.Monster || Type == CardInputType.Revive)) return "빈 칸 없음";
            if (_required > 0 && Options().Any(o => o.Valid)) return null;
            if (Step == CardInputStep.Recipe) return "융합할 재료 없음";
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

        /// <summary>여기까지 고르고도 끝까지 갈 수 있는지.</summary>
        bool CanFinish(List<CardInputOption> picks)
        {
            if (picks.Count >= RequiredFor(picks)) return Check(picks) == PlayResult.Ok;
            // 레시피에 없는 재료는 볼 것도 없이 끝까지 갈 수 없다.
            if (picks[picks.Count - 1].Step == CardInputStep.Material && !picks[0].Materials.Contains(picks[picks.Count - 1].DataId)) return false;
            return OptionsOf(StepAfter(picks)).Any(next => CanFinish(picks.Append(next).ToList()));
        }

        /// <summary>레시피를 쓸 수 없는 까닭. 없는 재료의 이름은 <see cref="CardInputOption.Missing"/>으로 화면이 붙인다.</summary>
        string RecipeReason(CardInputOption recipe)
        {
            if (recipe.Missing.Count > 0) return "재료가 없습니다";
            return _battle.Field.AutoAllySlot().HasValue ? "손패의 재료는 아군 칸이 가득 찼을 때만 쓸 수 있습니다" : "두 재료가 전장이나 손패 한쪽에 모여 있어야 합니다";
        }

        CardPlay Build(IReadOnlyList<CardInputOption> picks)
        {
            var play = new CardPlay { Card = Card };
            var sacrifices = new List<RuntimeMonster>();
            foreach (var pick in picks)
            {
                switch (pick.Step)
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
                    case CardInputStep.Element: play.Element = pick.Element; break;
                    case CardInputStep.Recipe:
                        var materials = picks.Where(p => p.Step == CardInputStep.Material).ToArray();
                        bool field = materials.Length > 0 && materials[0].Unit != null;
                        play.Fusion = new FusionRequest
                        {
                            RecipeId = pick.Key,
                            Mode = field ? FusionMode.Field : FusionMode.Hand,
                            // 전장과 손패를 섞으면 수가 모자라 Core가 거부한다.
                            FieldMaterials = field ? materials.Where(m => m.Unit != null).Select(m => (RuntimeMonster)m.Unit).ToArray() : null,
                            HandMaterials = field ? null : materials.Where(m => m.Card != null).Select(m => m.Card).ToArray()
                        };
                        break;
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
            foreach (var option in Candidates(step))
            {
                option.Step = step;
                yield return option;
            }
        }

        IEnumerable<CardInputOption> Candidates(CardInputStep step)
        {
            switch (step)
            {
                case CardInputStep.Enemy: return _battle.Enemies.Where(e => !e.IsDead).Select(UnitOption);
                case CardInputStep.Sacrifice:
                case CardInputStep.Ally: return _battle.Allies.Where(a => !a.IsDead).Select(UnitOption);
                case CardInputStep.HandCard: return _battle.Player.Deck.Hand.Where(c => c != Card).Select(CardOption);
                case CardInputStep.DiscardCard: return _battle.Player.Deck.DiscardPile.Select(CardOption);
                case CardInputStep.Revive: return _battle.ReviveCandidates().Select(ReviveOption);
                case CardInputStep.Element: return ((ElementKind[])Enum.GetValues(typeof(ElementKind))).Select(ElementOption);
                case CardInputStep.Recipe: return RecipeOptions();
                case CardInputStep.Material:
                    var field = _battle.Allies.Where(a => !a.IsDead).Select(UnitOption);
                    return _battle.Field.AutoAllySlot().HasValue ? field
                        : field.Concat(_battle.Player.Deck.Hand.Where(c => c != Card && _battle.Cards.Get(c.CardId)?.Type == CardType.Monster).Select(CardOption));
                case CardInputStep.Token: return _handler.TokenCandidates.Select(id => new CardInputOption { Key = id, DataId = id });
                default: return Enumerable.Empty<CardInputOption>();
            }
        }

        CardInputOption ReviveOption(RuntimeCard card)
        {
            var option = CardOption(card);
            option.Form = FormOf(card.CardId, card.Upgraded);
            return option;
        }

        FormPreview FormOf(string cardId, bool upgraded = false)
        {
            var (hp, attack, defense) = MonsterFactory.StatsOf(_battle.Cards.Get(cardId), upgraded);
            return new FormPreview { Hp = hp, Attack = attack, Defense = defense };
        }

        /// <summary>고른 아군이 최하급 정령이면 변환할 형태, 아니면 강화로 더할 값을 담는다.</summary>
        CardInputOption ElementOption(ElementKind element)
        {
            var option = new CardInputOption { Key = element.ToString(), Element = element };
            var target = _battle.Cards.Get(_picks.FirstOrDefault()?.DataId);
            if (target != null && target.TransformsByElement && target.ElementForms.TryGetValue(element, out string form))
            {
                option.DataId = form;
                option.Form = FormOf(form);
            }
            else option.Gain = ElementRules.EnhancementOf(element);
            return option;
        }

        IEnumerable<CardInputOption> RecipeOptions()
        {
            var here = new HashSet<string>(_battle.Allies.Where(a => !a.IsDead).Select(a => a.DataId)
                .Concat(_battle.Player.Deck.Hand.Where(c => c != Card).Select(c => c.CardId)));
            foreach (var id in _battle.Cards.Get(Card.CardId).FusionRecipeIds)
            {
                if (_battle.Fusion == null || !_battle.Fusion.TryGetRecipe(id, out var a, out var b, out var result) || _battle.Cards.Get(result) == null) continue;
                yield return new CardInputOption { Key = id, DataId = result, Form = FormOf(result), Materials = new[] { a, b }, Missing = new[] { a, b }.Where(m => !here.Contains(m)).ToArray() };
            }
        }

        static CardInputOption UnitOption(RuntimeUnit unit) => new CardInputOption { Key = unit.UnitId, DataId = unit.DataId, Unit = unit };

        static CardInputOption CardOption(RuntimeCard card) => new CardInputOption { Key = card.InstanceId.ToString(), DataId = card.CardId, Card = card };
    }
}
