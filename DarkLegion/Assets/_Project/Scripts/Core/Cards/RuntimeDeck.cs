using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    public enum CardZone
    {
        DrawPile,
        Hand,
        DiscardPile,
        ExhaustPile,
        /// <summary>소환된 몬스터 카드. 몬스터가 죽으면 버린 더미로 간다 (`04` §4).</summary>
        OnField,
        /// <summary>융합 재료로 영구 소멸 (DeadCard, `13` §3.2). 런 덱에서도 빠진다.</summary>
        Destroyed,
        /// <summary>사용한 기회 포착. 턴이 끝나면 버린 더미로 간다.</summary>
        PlayedThisTurn,
        InUse,
        /// <summary>수명이 끝나 덱의 어느 영역에도 속하지 않는다.</summary>
        Removed,
        /// <summary>설치되어 발동을 기다리는 함정 (`RD-07` §11.2 Y09).</summary>
        Installed
    }

    /// <summary>
    /// 사망 표식 (`RD08-V03`). 일반 몬스터 카드의 연결 개체가 피해 사망·희생으로 이탈해 카드가 버린 더미에 들어갈 때 붙는다.
    /// 카드 인스턴스당 최신 1개이며(V05), 카드가 버린 더미를 떠나면 지운다(V04). 전투 상태이므로 전투 종료 때 버린다(J07).
    /// </summary>
    public sealed class CardDeathMark
    {
        public DeathKind Kind { get; }
        public BattleEntityId? LastEntityId { get; }
        public int? DeathEventSequence { get; }

        internal CardDeathMark(DeathKind kind, BattleEntityId? lastEntityId, int? deathEventSequence)
        {
            Kind = kind;
            LastEntityId = lastEntityId;
            DeathEventSequence = deathEventSequence;
        }
    }

    /// <summary>전투 중 카드 한 장 (인스턴스). 정의는 CardId로 데이터에서 찾는다 (`10`).</summary>
    public sealed class RuntimeCard
    {
        public int InstanceId { get; }
        /// <summary>현재 카드 정의 ID. 전투 중 형태가 있으면 그 형태다 (`RD-07` A-08, ELE 단일 변환).</summary>
        public string CardId { get; private set; }
        /// <summary>이 인스턴스를 만든 원본 정의 ID. 전투 중 형태가 바뀌어도 그대로다 (런 원본은 전투 카드 사본과 분리).</summary>
        public string OriginalCardId { get; }
        /// <summary>원소 변환 등으로 현재 형태가 원본과 다르다. 전투 카드는 전투마다 런 원본에서 새로 만들므로 다음 전투에는 남지 않는다.</summary>
        public bool HasBattleForm => CardId != OriginalCardId;
        /// <summary>정적 카드 정의 참조 ID (`RD-03` §4, `RD-18` §10).</summary>
        public StaticContentId StaticCardId { get; }
        /// <summary>전투 생성 임시/저주 카드의 전투 범위 ID (`RD-18` §10). 런 카드는 null.</summary>
        public BattleCardInstanceId? BattleCardId { get; internal set; }
        public string CreationEffectId { get; internal set; }
        public int Cost { get; set; }
        /// <summary>전투 중 이 카드 개체에만 붙은 비용 할인 (BEA 사냥꾼의 증표 RD17-S03, PD-01 A). SetBattleForm이 덮어쓰지 않는다.</summary>
        public int CombatCostDiscount { get; internal set; }
        /// <summary>TOP-C2-Impl-1 (`RD-07` RD07-TP01~TP06, `01` D-116): 이번 전투에서 손패 직접 사용을 완료한 TOP 개체인지. 전투 종료 시 초기화.</summary>
        public bool TopDirectUsedInBattle { get; internal set; }
        public bool IsEthereal { get; set; }
        public bool ExhaustOnUse { get; set; }
        public bool HasEcho { get; internal set; }
        public int? EchoOriginalInstanceId { get; internal set; }
        public bool IsTemporary => EchoOriginalInstanceId.HasValue;
        internal int? KeywordUseSequence { get; set; }
        internal bool DeferDiscardAfterUse { get; set; }
        /// <summary>융합으로 만든 카드 (`01` D-38, `14` CardSaveDTO.FromFusion).</summary>
        public bool FromFusion { get; set; }
        public bool IsFromRunDeck { get; internal set; }
        /// <summary>
        /// 만석 손패 융합으로 만든 전투 생성 결과 카드 (`RD-09` L01·L04, U09-3 B). 턴 종료에 손패에 남고 손패 상한에 포함된다.
        /// 손패·사용 중·전장 연결 밖으로 가는 요청(버리기·소멸·덱 이동·초과)은 모두 제거이며, 융합 재료가 될 수 없다 (U09-2).
        /// </summary>
        public bool IsBattleFusionResult { get; internal set; }
        public CardZone Zone { get; internal set; }
        /// <summary>사망 표식 (`RD08-V02`·`V03`). 부활 판정은 이 표식과 현재 카드 영역으로 한다.</summary>
        public CardDeathMark DeathMark { get; internal set; }
        internal RuntimeDeck OwnerDeck { get; set; }

        public RuntimeCard(int instanceId, string cardId, int cost, bool ethereal = false, bool exhaustOnUse = false)
        {
            if (instanceId < 1) throw new System.ArgumentOutOfRangeException(nameof(instanceId), "instanceId must be >= 1");
            if (string.IsNullOrWhiteSpace(cardId)) throw new System.ArgumentException("cardId must not be null or whitespace", nameof(cardId));
            InstanceId = instanceId;
            CardId = cardId;
            OriginalCardId = cardId;
            StaticCardId = new StaticContentId(StaticContentKind.Card, cardId);
            Cost = cost;
            IsEthereal = ethereal;
            ExhaustOnUse = exhaustOnUse;
            Zone = CardZone.DrawPile;
        }

        /// <summary>전투 중 형태로 바꾼다 (`RD-15` 원소 변환: 같은 인스턴스·같은 ID, 새 카드를 만들지 않는다). 비용은 형태의 실제 소환 비용.</summary>
        internal void SetBattleForm(string formCardId, int cost)
        {
            CardId = formCardId;
            Cost = cost;
        }

        public override string ToString() => $"{CardId}#{InstanceId}";
    }

    /// <summary>
    /// 드로우 더미·손패·버린 더미·소멸 더미 (`04` §4). 손패 상한 10, 넘치는 카드는 버린 더미 (D-30).
    /// 드로우 더미가 비면 버린 더미를 BattleRandom으로 섞어 드로우 더미로 만든다. 둘 다 비면 더 뽑지 않는다.
    /// </summary>
    public sealed class RuntimeDeck
    {
        public const int HandLimit = 10;
        public const int TurnStartDraw = 5;

        private readonly List<RuntimeCard> _draw = new List<RuntimeCard>();
        private readonly List<RuntimeCard> _hand = new List<RuntimeCard>();
        private readonly List<RuntimeCard> _discard = new List<RuntimeCard>();
        private readonly List<RuntimeCard> _exhaust = new List<RuntimeCard>();
        private readonly List<RuntimeCard> _field = new List<RuntimeCard>();
        private readonly List<RuntimeCard> _destroyed = new List<RuntimeCard>();
        private readonly List<RuntimeCard> _playedThisTurn = new List<RuntimeCard>();
        private readonly List<RuntimeCard> _inUse = new List<RuntimeCard>();
        private readonly List<RuntimeCard> _installed = new List<RuntimeCard>();
        private readonly BattleRandom _random;
        private int _highestIssuedInstanceId;

        private readonly HashSet<int> _instanceIds = new HashSet<int>();

        public IReadOnlyList<RuntimeCard> DrawPile { get; }
        public IReadOnlyList<RuntimeCard> Hand { get; }
        public IReadOnlyList<RuntimeCard> DiscardPile { get; }
        public IReadOnlyList<RuntimeCard> ExhaustPile { get; }
        public IReadOnlyList<RuntimeCard> OnField { get; }
        public IReadOnlyList<RuntimeCard> Destroyed { get; }
        public IReadOnlyList<RuntimeCard> InUse { get; }

        public int ShuffleCount { get; private set; }

        public RuntimeDeck(IEnumerable<RuntimeCard> cards, BattleRandom random, bool shuffle = true)
        {
            _random = random;
            DrawPile = _draw.AsReadOnly();
            Hand = _hand.AsReadOnly();
            DiscardPile = _discard.AsReadOnly();
            ExhaustPile = _exhaust.AsReadOnly();
            OnField = _field.AsReadOnly();
            Destroyed = _destroyed.AsReadOnly();
            InUse = _inUse.AsReadOnly();
            PlaceOnTop(cards);
            if (shuffle) Shuffle(_draw);
        }

        /// <summary>n장 드로우. 실제로 손패에 들어간 카드 목록을 돌려준다 (넘친 카드는 버린 더미).</summary>
        public List<RuntimeCard> Draw(int n) => Draw(n, null);

        internal List<RuntimeCard> Draw(int n, System.Predicate<RuntimeCard> eligible)
        {
            var drawn = new List<RuntimeCard>();
            var steps = DrawResolved == null ? null : new List<DrawStep>();
            for (int i = 0; i < n; i++)
            {
                int index = eligible == null ? _draw.Count - 1 : _draw.FindLastIndex(eligible);
                if (index < 0)
                {
                    var recycled = _discard.FindAll(c => !c.TopDirectUsedInBattle && (eligible == null || eligible(c)));
                    if (recycled.Count == 0) break;
                    Shuffle(recycled);
                    steps?.Add(new DrawStep(recycled.AsEnumerable().Reverse().Select(c => c.InstanceId).ToArray()));
                    foreach (var cardToRecycle in recycled) Move(cardToRecycle, CardZone.DrawPile);
                    ShuffleCount++;
                    index = _draw.Count - 1;
                }
                var card = _draw[index];
                bool enteredHand = AddToHand(card, recordOverflow: false);
                steps?.Add(new DrawStep(card, enteredHand));
                if (enteredHand)
                {
                    drawn.Add(card);
                    DrawnToHand?.Invoke(card);
                }
            }
            if (steps != null) DrawResolved?.Invoke(n, steps);
            return drawn;
        }

        internal readonly struct DrawStep
        {
            public RuntimeCard Card { get; }
            public bool EnteredHand { get; }
            public int[] RecycledOrder { get; }

            public DrawStep(RuntimeCard card, bool enteredHand)
            {
                Card = card;
                EnteredHand = enteredHand;
                RecycledOrder = null;
            }

            public DrawStep(int[] recycledOrder)
            {
                Card = null;
                EnteredHand = false;
                RecycledOrder = recycledOrder;
            }
        }

        internal event System.Action<int, IReadOnlyList<DrawStep>> DrawResolved;
        internal event System.Action<RuntimeCard, CardZone?> HandOverflow;
        internal event System.Action<RuntimeCard> EchoUseFinished;
        /// <summary>버린 더미를 떠나 사망 표식이 지워졌다 (`RD08-V04`). 인자: 카드, 지운 표식, 새 영역.</summary>
        internal event System.Action<RuntimeCard, CardDeathMark, CardZone> DeathMarkCleared;

        /// <summary>전투 종료 때 남은 사망 표식을 버린다 (`RD08-J07`). 사건은 남기지 않는다.</summary>
        internal void ClearDeathMarks()
        {
            foreach (var card in _discard) card.DeathMark = null;
        }

        /// <summary>전투 종료 때 카드 개체별 전투 한정 할인·TOP 직접 사용 기록을 초기화한다 (`RD07-TP06`, `PD-01 A`).</summary>
        internal void ClearBattleCardModifiers()
        {
            var all = _draw.Concat(_hand).Concat(_discard).Concat(_exhaust).Concat(_field)
                .Concat(_destroyed).Concat(_playedThisTurn).Concat(_inUse).Concat(_installed);
            foreach (var card in all)
            {
                card.CombatCostDiscount = 0;
                card.TopDirectUsedInBattle = false;
            }
        }
        internal event System.Action<RuntimeCard, string> TemporaryCardRemoved;
        internal event System.Action<RuntimeCard, CardZone, string> KeywordCardMoved;

        internal bool HasHandSpace => _hand.Count < HandLimit;

        /// <summary>지금 1장을 뽑으면 손패에 들어오는지. <see cref="Draw(int)"/>와 같은 조건을 보는 조회 전용이다.</summary>
        internal bool CanDrawToHand => HasHandSpace && (_draw.Count > 0 || _discard.Exists(c => !c.TopDirectUsedInBattle));

        /// <summary>드로우로 손패에 들어온 카드. 손패 10장이라 버린 더미로 간 카드는 알리지 않는다.</summary>
        public event System.Action<RuntimeCard> DrawnToHand;

        /// <summary>손패로 카드를 넣는다 (드로우·융합 결과 등). 10장이면 버린 더미로 (D-30). 넣었으면 true.</summary>
        public bool AddToHand(RuntimeCard card) => AddToHand(card, recordOverflow: true);

        private bool AddToHand(RuntimeCard card, bool recordOverflow)
        {
            if (card == null) throw new System.ArgumentNullException(nameof(card));
            if (card.OwnerDeck == this && card.Zone == CardZone.Hand) return true;
            if (card.OwnerDeck == this && (card.Zone == CardZone.InUse || card.Zone == CardZone.OnField
                || card.Zone == CardZone.ExhaustPile || card.Zone == CardZone.Destroyed
                || card.Zone == CardZone.PlayedThisTurn || card.Zone == CardZone.Removed || card.Zone == CardZone.Installed))
                return false;
            if (!HasHandSpace)
            {
                CardZone? from = card.OwnerDeck == this ? card.Zone : (CardZone?)null;
                Move(card, CardZone.DiscardPile, "HandOverflow");
                if (recordOverflow) HandOverflow?.Invoke(card, from);
                return false;
            }
            Move(card, CardZone.Hand);
            return true;
        }

        /// <summary>
        /// 카드 사용 후 이동. 몬스터는 필드로, ExhaustOnUse는 소멸, 나머지는 버린 더미.
        /// 비용 지불과 효과 실행은 호출하는 쪽(카드 리졸버, #39)이 한다.
        /// </summary>
        public void MoveAfterUse(RuntimeCard card, bool isMonster, bool deferDiscard = false)
        {
            if (!_hand.Contains(card)) throw new System.InvalidOperationException($"{card} is not in hand");
            var destination = isMonster ? CardZone.OnField : card.ExhaustOnUse ? CardZone.ExhaustPile
                : deferDiscard ? CardZone.PlayedThisTurn : CardZone.DiscardPile;
            Move(card, destination);
        }

        internal void BeginUse(RuntimeCard card)
        {
            if (!ContainsInHand(card)) throw new System.InvalidOperationException($"{card} is not in hand");
            Move(card, CardZone.InUse);
        }

        internal void FinishUses()
        {
            foreach (var card in _inUse.ToArray())
            {
                Move(card, card.ExhaustOnUse ? CardZone.ExhaustPile
                    : card.DeferDiscardAfterUse ? CardZone.PlayedThisTurn : CardZone.DiscardPile, "Use");
                if (!card.IsTemporary)
                    KeywordCardMoved?.Invoke(card, CardZone.InUse, "Use");
                if (card.HasEcho) EchoUseFinished?.Invoke(card);
                card.KeywordUseSequence = null;
                card.DeferDiscardAfterUse = false;
            }
        }

        internal void PlaceUsedMonster(RuntimeCard card)
        {
            if (card.OwnerDeck != this || card.Zone != CardZone.InUse)
                throw new System.InvalidOperationException("summoned card is not in use");
            Move(card, CardZone.OnField);
        }

        /// <summary>사용 중인 함정 카드를 설치 영역으로 옮긴다 (`RD07-Y09`).</summary>
        internal void InstallTrap(RuntimeCard card) => MoveTrap(card, CardZone.InUse, CardZone.Installed);

        /// <summary>발동이 확정된 함정을 설치 영역에서 뺀다. 효과가 끝날 때까지 사용 중이다 (`RD07-Y12`).</summary>
        internal void UseTrap(RuntimeCard card) => MoveTrap(card, CardZone.Installed, CardZone.InUse);

        /// <summary>끝난 함정을 버린 더미로 보낸다. 발동한 함정에 Exhaust가 있으면 소멸 영역이다 (`RD07-Y12`·`Y13`).</summary>
        internal void DiscardTrap(RuntimeCard card)
        {
            var from = card.Zone;
            MoveTrap(card, from == CardZone.InUse ? CardZone.InUse : CardZone.Installed,
                from == CardZone.InUse && card.ExhaustOnUse ? CardZone.ExhaustPile : CardZone.DiscardPile);
            KeywordCardMoved?.Invoke(card, from, "Trap");
        }

        private void MoveTrap(RuntimeCard card, CardZone from, CardZone to)
        {
            if (card.OwnerDeck != this || card.Zone != from) throw new System.InvalidOperationException($"trap {card} is not in {from}");
            Move(card, to, "Trap");
        }

        /// <summary>사망·희생한 몬스터의 연결 카드를 버린 더미 또는 소멸 영역으로 옮긴다 (RD07-E02).</summary>
        public bool ReturnFromField(RuntimeCard card)
        {
            if (card == null || card.OwnerDeck != this || card.Zone != CardZone.OnField) return false;
            Move(card, card.ExhaustOnUse ? CardZone.ExhaustPile : CardZone.DiscardPile);
            return true;
        }

        /// <summary>부활한 몬스터의 원본 카드를 버린 더미에서 OnField로 복구한다. 정확한 인스턴스만 한 번 이동한다 (D-87).</summary>
        internal bool RestoreFromDiscardToField(RuntimeCard card)
        {
            if (card == null || card.Zone != CardZone.DiscardPile || !_discard.Contains(card)) return false;
            Move(card, CardZone.OnField);
            return true;
        }

        /// <summary>버린 더미의 카드를 손패로 (묘지 도굴, `17`: "DiscardPile에서"). 손패가 10장이면 버린 더미에 그대로 둔다.</summary>
        public void ReturnToHand(RuntimeCard card)
        {
            if (card?.OwnerDeck == this && card.Zone == CardZone.DiscardPile && !card.TopDirectUsedInBattle)
                AddToHand(card);
        }

        /// <summary>
        /// 버린 더미의 정확한 카드 인스턴스를 손패로 옮긴다 (새벽의 이장 F7, IMP-082 FIX-03). 손패 상한이면 옮기지 않고 false다.
        /// <see cref="ReturnToHand"/>와 달리 넘침 이동·넘침 사건이 없고, 실제로 손패에 들어갔을 때만 true다.
        /// </summary>
        internal bool TryMoveDiscardToHand(RuntimeCard card)
        {
            if (card == null || card.OwnerDeck != this || card.Zone != CardZone.DiscardPile || card.TopDirectUsedInBattle || !_discard.Contains(card) || !HasHandSpace)
                return false;
            Move(card, CardZone.Hand);
            return card.Zone == CardZone.Hand && _hand.Contains(card);
        }

        /// <summary>손패를 모두 버린 더미로. 버린 장 수를 돌려준다.</summary>
        public int DiscardHand()
        {
            int n = _hand.Count;
            foreach (var c in _hand.ToArray()) Move(c, CardZone.DiscardPile);
            return n;
        }

        public void DiscardFromHand(RuntimeCard card)
        {
            if (ContainsInHand(card)) Move(card, CardZone.DiscardPile);
        }

        /// <summary>손패의 카드를 영구 소멸 (융합 재료).</summary>
        public void DestroyFromHand(RuntimeCard card)
        {
            if (ContainsInHand(card)) Move(card, CardZone.Destroyed);
        }

        /// <summary>카드를 뽑을 더미 맨 위에 놓는다 (다음 드로우부터 이 카드들). 안내 전투 고정 손패 (D-76).</summary>
        public void PlaceOnTop(IEnumerable<RuntimeCard> cards)
        {
            var incoming = cards.ToArray();
            var ids = new HashSet<int>();
            foreach (var card in incoming)
            {
                EnsureNewCard(card);
                if (card.IsTemporary) throw new System.InvalidOperationException("temporary card cannot enter the draw pile");
                if (!ids.Add(card.InstanceId))
                    throw new System.InvalidOperationException($"duplicate card instance {card.InstanceId}");
            }
            foreach (var card in incoming) Adopt(card, CardZone.DrawPile);
        }

        /// <summary>새 카드 ID의 하한: 런의 NextCardInstanceId. 런에서 빠진 카드의 ID를 다시 쓰지 않게 한다 (`14` §2, D-73).</summary>
        public int MinNextInstanceId { get; set; } = 1;
        internal System.Func<int, int> ReserveRunInstanceId { get; set; }

        /// <summary>새로 만드는 카드(융합 결과·전투 저주 등)의 인스턴스 ID: 단조 증가하며 폐기 ID를 재사용하지 않는다.</summary>
        public int NextInstanceId()
        {
            int minimum = System.Math.Max(checked(_highestIssuedInstanceId + 1), MinNextInstanceId);
            int next = ReserveRunInstanceId?.Invoke(minimum) ?? minimum;
            _highestIssuedInstanceId = next;
            return next;
        }

        internal void AddGeneratedToDiscard(RuntimeCard card)
        {
            EnsureNewCard(card);
            Adopt(card, CardZone.DiscardPile);
        }

        internal void InsertAtRandomInDrawPile(RuntimeCard card)
        {
            EnsureNewCard(card);
            int index = _random.Next(0, _draw.Count + 1);
            Adopt(card, CardZone.DrawPile);
            _draw.RemoveAt(_draw.Count - 1);
            _draw.Insert(index, card);
        }

        private void TrackInstanceId(int id)
        {
            if (id > _highestIssuedInstanceId) _highestIssuedInstanceId = id;
        }

        public void ExhaustFromHand(RuntimeCard card)
        {
            if (ContainsInHand(card)) Move(card, CardZone.ExhaustPile);
        }

        /// <summary>턴 종료: Ethereal은 소멸, 나머지 손패는 전부 버린 더미 (`04` §4, `06` §13.1).</summary>
        public void EndTurn()
        {
            foreach (var card in _playedThisTurn.ToArray()) Move(card, CardZone.DiscardPile);
            foreach (var card in _hand.ToArray())
            {
                // 융합 결과 카드는 턴 종료에 손패에 남는다. Ethereal 이동도 하지 않는다 (`RD-09` L04, U09-3 B).
                if (card.IsBattleFusionResult) continue;
                Move(card, card.IsEthereal ? CardZone.ExhaustPile : CardZone.DiscardPile, "TurnEnd");
                if (!card.IsTemporary && card.IsEthereal)
                    KeywordCardMoved?.Invoke(card, CardZone.Hand, "Ethereal");
            }
        }

        public int TotalCount => _draw.Count + _hand.Count + _discard.Count + _exhaust.Count + _field.Count
            + _playedThisTurn.Count + _inUse.Count + _installed.Count;

        internal System.Action<RuntimeCard> EnteredDiscard;

        internal void ExhaustFromDiscard(RuntimeCard card)
        {
            if (card != null && card.OwnerDeck == this && card.Zone == CardZone.DiscardPile)
                Move(card, CardZone.ExhaustPile, "RelicExhaust");
        }

        internal void RemoveBattleGeneratedCards()
        {
            var cards = _draw.Concat(_hand).Concat(_discard).Concat(_exhaust).Concat(_field)
                .Concat(_destroyed).Concat(_playedThisTurn).Concat(_inUse).Concat(_installed);
            foreach (var card in cards.Where(card => card.BattleCardId.HasValue).ToArray())
                Move(card, CardZone.Removed);
        }

        internal bool ContainsInHand(RuntimeCard card) => card?.OwnerDeck == this && card.Zone == CardZone.Hand;

        private void EnsureNewCard(RuntimeCard card)
        {
            if (card == null) throw new System.ArgumentNullException(nameof(card));
            if (card.OwnerDeck != null || _instanceIds.Contains(card.InstanceId))
                throw new System.InvalidOperationException($"card instance {card.InstanceId} already belongs to a deck");
        }

        private void Adopt(RuntimeCard card, CardZone zone)
        {
            _instanceIds.Add(card.InstanceId);
            TrackInstanceId(card.InstanceId);
            card.OwnerDeck = this;
            card.Zone = zone;
            if (zone != CardZone.Removed) ListOf(zone).Add(card);
        }

        /// <summary>
        /// 융합 재료 카드를 소멸 영역으로 정확히 한 번 옮긴다 (`RD-09` F08). 손패 재료 또는 전장 재료의 연결 카드만 받는다.
        /// 이동 전 영역을 돌려준다. 사망·희생 경로(사망 표식·버린 더미)를 거치지 않는다.
        /// </summary>
        internal bool ExhaustAsFusionMaterial(RuntimeCard card, out CardZone from)
        {
            from = card?.Zone ?? CardZone.Removed;
            if (card == null || card.OwnerDeck != this || (card.Zone != CardZone.Hand && card.Zone != CardZone.OnField)) return false;
            Move(card, CardZone.ExhaustPile, "FusionMaterial");
            return true;
        }

        private static bool LeavesFusionResultLifecycle(RuntimeCard card, CardZone to) =>
            card.IsBattleFusionResult && to != CardZone.Hand && to != CardZone.InUse && to != CardZone.OnField;

        private void Move(RuntimeCard card, CardZone to, string removalReason = "Effect")
        {
            if ((card.IsTemporary && to != CardZone.Hand && to != CardZone.InUse) || LeavesFusionResultLifecycle(card, to))
                to = CardZone.Removed;
            if (card.OwnerDeck != this)
            {
                EnsureNewCard(card);
                Adopt(card, to);
            }
            else
            {
                if (card.Zone == to) return;
                if (!ListOf(card.Zone).Remove(card))
                    throw new System.InvalidOperationException($"card instance {card.InstanceId} is missing from {card.Zone}");
                var leftDiscard = card.Zone == CardZone.DiscardPile ? card.DeathMark : null;
                card.Zone = to;
                if (to != CardZone.Removed) ListOf(to).Add(card);
                if (leftDiscard != null)
                {
                    card.DeathMark = null;
                    DeathMarkCleared?.Invoke(card, leftDiscard, to);
                }
            }
            if ((card.IsTemporary || card.IsBattleFusionResult) && to == CardZone.Removed) TemporaryCardRemoved?.Invoke(card, removalReason);
            if (to == CardZone.DiscardPile) EnteredDiscard?.Invoke(card);
        }

        private List<RuntimeCard> ListOf(CardZone zone)
        {
            switch (zone)
            {
                case CardZone.DrawPile: return _draw;
                case CardZone.Hand: return _hand;
                case CardZone.DiscardPile: return _discard;
                case CardZone.ExhaustPile: return _exhaust;
                case CardZone.Destroyed: return _destroyed;
                case CardZone.PlayedThisTurn: return _playedThisTurn;
                case CardZone.InUse: return _inUse;
                case CardZone.OnField: return _field;
                case CardZone.Installed: return _installed;
                default: throw new System.ArgumentOutOfRangeException(nameof(zone));
            }
        }

        private void Shuffle(List<RuntimeCard> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = _random.Next(0, i + 1);
                var t = list[i];
                list[i] = list[j];
                list[j] = t;
            }
        }
    }
}
