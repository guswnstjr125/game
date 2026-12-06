using System.Collections.Generic;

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
        PlayedThisTurn
    }

    /// <summary>전투 중 카드 한 장 (인스턴스). 정의는 CardId로 데이터에서 찾는다 (`10`).</summary>
    public sealed class RuntimeCard
    {
        public int InstanceId { get; }
        public string CardId { get; }
        /// <summary>정적 카드 정의 참조 ID (`RD-03` §4, `RD-18` §10).</summary>
        public StaticContentId StaticCardId { get; }
        /// <summary>전투 생성 임시/저주 카드의 전투 범위 ID (`RD-18` §10). 런 카드는 null.</summary>
        public BattleCardInstanceId? BattleCardId { get; internal set; }
        public int Cost { get; set; }
        public bool IsEthereal { get; set; }
        public bool ExhaustOnUse { get; set; }
        /// <summary>강화된 카드 (휴식·이벤트, D-31). 수치는 CardDefinition.UpParams.</summary>
        public bool Upgraded { get; set; }
        /// <summary>융합으로 만든 카드 (`01` D-38, `14` CardSaveDTO.FromFusion).</summary>
        public bool FromFusion { get; set; }
        public CardZone Zone { get; internal set; }

        public RuntimeCard(int instanceId, string cardId, int cost, bool ethereal = false, bool exhaustOnUse = false)
        {
            if (instanceId < 1) throw new System.ArgumentOutOfRangeException(nameof(instanceId), "instanceId must be >= 1");
            if (string.IsNullOrWhiteSpace(cardId)) throw new System.ArgumentException("cardId must not be null or whitespace", nameof(cardId));
            InstanceId = instanceId;
            CardId = cardId;
            StaticCardId = new StaticContentId(StaticContentKind.Card, cardId);
            Cost = cost;
            IsEthereal = ethereal;
            ExhaustOnUse = exhaustOnUse;
            Zone = CardZone.DrawPile;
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
        private readonly BattleRandom _random;
        private int _highestIssuedInstanceId;

        public IReadOnlyList<RuntimeCard> DrawPile => _draw;
        public IReadOnlyList<RuntimeCard> Hand => _hand;
        public IReadOnlyList<RuntimeCard> DiscardPile => _discard;
        public IReadOnlyList<RuntimeCard> ExhaustPile => _exhaust;
        public IReadOnlyList<RuntimeCard> OnField => _field;
        public IReadOnlyList<RuntimeCard> Destroyed => _destroyed;

        public int ShuffleCount { get; private set; }

        public RuntimeDeck(IEnumerable<RuntimeCard> cards, BattleRandom random, bool shuffle = true)
        {
            _random = random;
            foreach (var c in cards)
            {
                c.Zone = CardZone.DrawPile;
                _draw.Add(c);
                TrackInstanceId(c.InstanceId);
            }
            if (shuffle) Shuffle(_draw);
        }

        /// <summary>n장 드로우. 실제로 손패에 들어간 카드 목록을 돌려준다 (넘친 카드는 버린 더미).</summary>
        public List<RuntimeCard> Draw(int n) => Draw(n, null);

        internal List<RuntimeCard> Draw(int n, System.Predicate<RuntimeCard> eligible)
        {
            var drawn = new List<RuntimeCard>();
            for (int i = 0; i < n; i++)
            {
                int index = eligible == null ? _draw.Count - 1 : _draw.FindLastIndex(eligible);
                if (index < 0)
                {
                    var recycled = eligible == null ? _discard : _discard.FindAll(eligible);
                    if (recycled.Count == 0) break;
                    foreach (var cardToRecycle in recycled) cardToRecycle.Zone = CardZone.DrawPile;
                    Shuffle(recycled);
                    _draw.AddRange(recycled);
                    if (eligible == null) _discard.Clear();
                    else _discard.RemoveAll(eligible);
                    ShuffleCount++;
                    index = _draw.Count - 1;
                }
                var card = _draw[index];
                _draw.RemoveAt(index);
                if (AddToHand(card))
                {
                    drawn.Add(card);
                    DrawnToHand?.Invoke(card);
                }
            }
            return drawn;
        }

        /// <summary>드로우로 손패에 들어온 카드 (드로우 시 저주, D-75). 손패 10장이라 버린 더미로 간 카드는 알리지 않는다.</summary>
        public event System.Action<RuntimeCard> DrawnToHand;

        /// <summary>손패로 카드를 넣는다 (드로우·융합 결과 등). 10장이면 버린 더미로 (D-30). 넣었으면 true.</summary>
        public bool AddToHand(RuntimeCard card)
        {
            if (_hand.Count >= HandLimit)
            {
                Move(card, CardZone.DiscardPile);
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

        /// <summary>필드의 몬스터가 죽거나 희생되면 그 카드를 버린 더미로 (`04` §4).</summary>
        public void ReturnFromField(RuntimeCard card)
        {
            if (card != null && _field.Contains(card)) Move(card, CardZone.DiscardPile);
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
            if (card.Zone == CardZone.DiscardPile) AddToHand(card);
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
            if (card.Zone == CardZone.Hand) Move(card, CardZone.DiscardPile);
        }

        /// <summary>손패의 카드를 영구 소멸 (융합 재료).</summary>
        public void DestroyFromHand(RuntimeCard card)
        {
            if (card.Zone == CardZone.Hand) Move(card, CardZone.Destroyed);
        }

        /// <summary>카드를 뽑을 더미 맨 위에 놓는다 (다음 드로우부터 이 카드들). 안내 전투 고정 손패 (D-76).</summary>
        public void PlaceOnTop(IEnumerable<RuntimeCard> cards)
        {
            foreach (var c in cards)
            {
                c.Zone = CardZone.DrawPile;
                _draw.Add(c);
                TrackInstanceId(c.InstanceId);
            }
        }

        /// <summary>새 카드 ID의 하한: 런의 NextCardInstanceId. 런에서 빠진 카드의 ID를 다시 쓰지 않게 한다 (`14` §2, D-73).</summary>
        public int MinNextInstanceId { get; set; } = 1;

        /// <summary>새로 만드는 카드(융합 결과·전투 저주 등)의 인스턴스 ID: 단조 증가하며 폐기 ID를 재사용하지 않는다.</summary>
        public int NextInstanceId()
        {
            int max = _highestIssuedInstanceId;
            foreach (var list in new[] { _draw, _hand, _discard, _exhaust, _field, _destroyed, _playedThisTurn })
            {
                foreach (var c in list) if (c.InstanceId > max) max = c.InstanceId;
            }
            int next = System.Math.Max(max + 1, MinNextInstanceId);
            _highestIssuedInstanceId = next;
            return next;
        }

        internal void InsertAtRandomInDrawPile(RuntimeCard card)
        {
            card.Zone = CardZone.DrawPile;
            TrackInstanceId(card.InstanceId);
            _draw.Insert(_random.Next(0, _draw.Count + 1), card);
        }

        private void TrackInstanceId(int id)
        {
            if (id > _highestIssuedInstanceId) _highestIssuedInstanceId = id;
        }

        public void ExhaustFromHand(RuntimeCard card)
        {
            if (card.Zone == CardZone.Hand) Move(card, CardZone.ExhaustPile);
        }

        /// <summary>턴 종료: Ethereal은 소멸, 나머지 손패는 전부 버린 더미 (`04` §4, `06` §13.1).</summary>
        public void EndTurn()
        {
            foreach (var card in _playedThisTurn.ToArray()) Move(card, CardZone.DiscardPile);
            foreach (var card in _hand.ToArray())
            {
                Move(card, card.IsEthereal ? CardZone.ExhaustPile : CardZone.DiscardPile);
            }
        }

        public int TotalCount => _draw.Count + _hand.Count + _discard.Count + _exhaust.Count + _field.Count + _playedThisTurn.Count;

        private void Move(RuntimeCard card, CardZone to)
        {
            ListOf(card.Zone).Remove(card);
            card.Zone = to;
            ListOf(to).Add(card);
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
                default: return _field;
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
