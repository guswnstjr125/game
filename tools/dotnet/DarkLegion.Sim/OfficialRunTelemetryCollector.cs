using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>함정 1장의 설치부터 이탈까지 (EXEC-03 PM-F04 B·C). 라운드는 Core가 사건을 기록한 시점의 라운드다.</summary>
    public sealed class OfficialTrapObservation
    {
        public string CardId { get; }
        public int InstallSequence { get; }
        public int InstalledRound { get; }
        /// <summary>발동한 라운드. 발동하지 않았으면 null.</summary>
        public int? FiredRound { get; internal set; }
        /// <summary>발동·만료·전투 종료로 이탈한 라운드. 관측 종료까지 남아 있었으면 null.</summary>
        public int? RemovedRound { get; internal set; }
        public string RemovalReason { get; internal set; } = string.Empty;
        /// <summary>이 함정이 설치된 채로 설치 한도(3)에 닿은 라운드 수.</summary>
        public int CapReachedRounds { get; internal set; }
        public int? RoundsToFire => FiredRound.HasValue ? FiredRound.Value - InstalledRound : (int?)null;

        public OfficialTrapObservation(string cardId, int installSequence, int installedRound)
        {
            CardId = cardId ?? string.Empty;
            InstallSequence = installSequence;
            InstalledRound = installedRound;
        }
    }

    /// <summary>적 1개체의 처치 1건 (EXEC-03 PM-F06). 같은 개체는 한 번만 기록한다.</summary>
    public sealed class OfficialEnemyKillObservation
    {
        public int EnemySequence { get; }
        public string EnemyDataId { get; }
        public int Round { get; }
        /// <summary>HP를 0 이하로 만든 피해의 원천. 피해가 아닌 이탈이면 null.</summary>
        public Tcr1Category? Category { get; }
        public string SourceId { get; }

        public OfficialEnemyKillObservation(int enemySequence, string enemyDataId, int round, Tcr1Category? category, string sourceId)
        {
            EnemySequence = enemySequence;
            EnemyDataId = enemyDataId ?? string.Empty;
            Round = round;
            Category = category;
            SourceId = sourceId ?? string.Empty;
        }
    }

    /// <summary>클래스 고유 기믹의 실제 발생 횟수 (EXEC-03 PM-F06). 모두 Core 사건에서 센다.</summary>
    public sealed class OfficialGimmickCounts
    {
        public int Sacrifices { get; internal set; }
        public int Fusions { get; internal set; }
        public int FusionResults { get; internal set; }
        public int ElementTransforms { get; internal set; }
        public int Evolutions { get; internal set; }
        public int Revives { get; internal set; }
    }

    /// <summary>
    /// 한 라운드의 종료 처리(지속 피해·Shield 만료)까지 끝난 순간의 성과 (RD-21 §7 단계 9, PM-F06).
    /// 다음 라운드의 턴 시작 효과가 섞이지 않는다.
    /// </summary>
    public sealed class OfficialRoundEndObservation
    {
        public int Round { get; internal set; }
        public int DOff { get; internal set; }
        public int Kills { get; internal set; }
        public int SDef { get; internal set; }
        public int Alive { get; internal set; }
        public int PlayerHp { get; internal set; }
        public int CCr { get; internal set; }
        public int CCard { get; internal set; }
        public int CEx { get; internal set; }
        public int Sb { get; internal set; }
        public int Sacrifices { get; internal set; }
        public int PeakAllies { get; internal set; }
    }

    /// <summary>전투 1건에서 비침습적으로 수집된 권위 관측 데이터 (PM-F01, PM-F02, PM-F04, PM-F06).</summary>
    public sealed class OfficialBattleTelemetry
    {
        public int BattleIndex { get; internal set; }
        public int Floor { get; internal set; }
        public string EncounterId { get; internal set; } = string.Empty;
        public int Rounds { get; internal set; }
        public Tcr1BattleInput Tcr1Input { get; internal set; }
        /// <summary>적의 행동이 아군·플레이어에게 실제로 늘린 상태 (원천이 적인 것만).</summary>
        public IReadOnlyCollection<StatusType> EnemyAppliedStatuses { get; internal set; } = Array.Empty<StatusType>();
        /// <summary>마지막으로 끝난 라운드의 종료 상태. 한 라운드도 다 끝나지 않은 전투는 null.</summary>
        public OfficialRoundEndObservation LastRoundEnd { get; internal set; }
        /// <summary>전투 종료 시점 생존 아군 잔존 HP + Shield 합계 (DL-HBE H-COMBAT-01 공식 S_def).</summary>
        public int FinalAliveAlliesSDef { get; internal set; }
        /// <summary>전투 종료 시점 생존 아군 수 (DL-HBE H-COMBAT-01 공식 Alive).</summary>
        public int FinalAliveAlliesCount { get; internal set; }
        /// <summary>적에게 가한 실제 유효 피해 합계 (초과피해 제외 HP손실 + 적 Shield 파괴, DL-HBE 공식 D_off).</summary>
        public int ActualEnemyEffectiveDamage { get; internal set; }
        /// <summary>실제 적 처치 수 (DL-HBE 공식 K). 개체마다 한 번만 센다.</summary>
        public int ActualEnemyKills => EnemyKills.Count;
        public IReadOnlyList<OfficialEnemyKillObservation> EnemyKills { get; internal set; } = Array.Empty<OfficialEnemyKillObservation>();
        public OfficialGimmickCounts Gimmicks { get; internal set; } = new OfficialGimmickCounts();
        /// <summary>전투 중 피크 아군 슬롯 점유 (DL-HBE 참고 SR).</summary>
        public int PeakAllySlotsOccupied { get; internal set; }
        /// <summary>희생 손실 횟수 (DL-HBE 참고 L_rm).</summary>
        public int SacrificeCount => Gimmicks.Sacrifices;
        /// <summary>전투 시작 때 보유한 유물. 이 전투가 획득 뒤인지 정한다 (PM-F04 A).</summary>
        public IReadOnlyList<string> RelicIdsAtStart { get; internal set; } = Array.Empty<string>();
        /// <summary>전투 중 유물 실제 발동 횟수 (PM-F04: 보유와 발동 분리).</summary>
        public IReadOnlyDictionary<string, int> RelicTriggerCounts { get; internal set; } = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>발동 조건이 실제로 한 번 이상 생긴 유물. 보유 유물이 여기 없으면 이 전투는 발동 불가능 전투다.</summary>
        public IReadOnlyCollection<string> RelicOpportunityIds { get; internal set; } = Array.Empty<string>();
        public IReadOnlyList<OfficialTrapObservation> Traps { get; internal set; } = Array.Empty<OfficialTrapObservation>();
        /// <summary>전투 중 설치→발동 소요 라운드 목록 (PM-F04 함정 세부 지표).</summary>
        public IReadOnlyList<int> TrapRoundsToFire => Traps.Where(t => t.FiredRound.HasValue).Select(t => t.RoundsToFire.Value).ToArray();
        /// <summary>함정 최대 설치 한도(3) 도달 라운드 수 (PM-F04 함정 세부 지표).</summary>
        public int TrapCapReachedRounds { get; internal set; }
        /// <summary>전장에 나온 어린 늑대 수와 그중 숲 늑대·붉은 늑대로 진화한 수 (공식 분기 90/10).</summary>
        public int YoungWolfFieldedCount { get; internal set; }
        public int YoungWolfForestCount { get; internal set; }
        public int YoungWolfRedCount { get; internal set; }
        public int YoungWolfEvolutionCount => YoungWolfForestCount + YoungWolfRedCount;
        /// <summary>1라운드에 전장에 나온 ELE 융합 재료 가운데 2라운드 시작까지 간 관측 / 살아남은 수.</summary>
        public int EleFusionMaterialObservedCount { get; internal set; }
        public int EleFusionMaterialR2SurvivedCount { get; internal set; }
        /// <summary>2라운드가 열리지 않았거나 1라운드에 융합·희생으로 떠나 분모에서 뺀 재료 수.</summary>
        public int EleFusionMaterialIneligibleCount { get; internal set; }
        /// <summary>이 전투에 적용된 노드 버프 획득 순번.</summary>
        public IReadOnlyList<int> AppliedNodeBuffOrders { get; internal set; } = Array.Empty<int>();
    }

    /// <summary>카드 1장의 실제 획득 (EXEC-03 PM-F02). 경로와 무관하게 런 덱 개체의 증가로 센다.</summary>
    public sealed class OfficialCardAcquisition
    {
        public int InstanceId { get; }
        public string CardId { get; }
        public string Route { get; }
        public string NodeId { get; }
        public int BattlesBefore { get; }

        public OfficialCardAcquisition(int instanceId, string cardId, string route, string nodeId, int battlesBefore)
        {
            InstanceId = instanceId;
            CardId = cardId ?? string.Empty;
            Route = route ?? string.Empty;
            NodeId = nodeId ?? string.Empty;
            BattlesBefore = battlesBefore;
        }
    }

    /// <summary>런 덱에서 카드 1장이 제거된 실제 관측 (EXEC-04 PM-F04-R).</summary>
    public sealed class OfficialCardRemoval
    {
        public int InstanceId { get; }
        public string CardId { get; }
        public string Route { get; }
        public string NodeId { get; }

        public OfficialCardRemoval(int instanceId, string cardId, string route, string nodeId)
        {
            InstanceId = instanceId;
            CardId = cardId ?? string.Empty;
            Route = route ?? string.Empty;
            NodeId = nodeId ?? string.Empty;
        }
    }

    /// <summary>노드 버프 1건의 획득과 그 버프가 적용된 전투 수 (EXEC-03 PM-F04 H, RD-21 §14.3 P3).</summary>
    public sealed class OfficialNodeBuffObservation
    {
        public string DefinitionId { get; }
        public int AcquisitionOrder { get; }
        public int AcquiredFloor { get; }
        /// <summary>획득한 층 안 노드 번호(1~9).</summary>
        public int AcquiredNode { get; }
        public int DurationNodes { get; }
        public int BattlesApplied { get; internal set; }
        /// <summary>기간이 끝났거나 층 이동으로 사라져 적용 전투 수가 확정됐는지. 런이 먼저 끝나면 false이고 분모에서 뺀다.</summary>
        public bool Resolved { get; internal set; }

        public OfficialNodeBuffObservation(string definitionId, int acquisitionOrder, int acquiredFloor, int acquiredNode, int durationNodes)
        {
            DefinitionId = definitionId ?? string.Empty;
            AcquisitionOrder = acquisitionOrder;
            AcquiredFloor = acquiredFloor;
            AcquiredNode = acquiredNode;
            DurationNodes = durationNodes;
        }
    }

    /// <summary>이벤트 노드 1곳의 관측 (EXEC-03 PM-F04 H). 한 노드는 한 번만 센다.</summary>
    public sealed class OfficialEventObservation
    {
        public string EventId { get; }
        public string NodeId { get; }
        /// <summary>확정된 선택지. 선택 전에 런이 끝났으면 null.</summary>
        public int? SelectedOption { get; internal set; }
        /// <summary>이벤트 처리 중 플레이어가 쓰러졌는지.</summary>
        public bool CausedDeath { get; internal set; }

        public OfficialEventObservation(string eventId, string nodeId)
        {
            EventId = eventId ?? string.Empty;
            NodeId = nodeId ?? string.Empty;
        }
    }

    /// <summary>런 전체에서 수집된 비침습적 측정 텔레메트리 (PM-F01, PM-F02, PM-F04, PM-F06).</summary>
    public sealed class OfficialRunTelemetry
    {
        public IReadOnlyList<OfficialBattleTelemetry> Battles { get; }
        public Tcr1RunStrategyContext RunStrategyContext { get; }
        public IReadOnlyList<OfficialCardOfferObservation> CardOffers { get; }
        public IReadOnlyList<OfficialCardAcquisition> CardAcquisitions { get; }
        public IReadOnlyList<OfficialCardRemoval> CardRemovals { get; }
        public IReadOnlyList<OfficialEventObservation> Events { get; }
        public IReadOnlyList<OfficialNodeBuffObservation> NodeBuffs { get; }
        /// <summary>RD17-N08 상점 인장: 보유한 채 실행한 상점 새로고침 수와 그중 무료로 처리된 수.</summary>
        public int ShopSealOpportunities { get; }
        public int ShopSealTriggers { get; }
        /// <summary>런을 시작한 직후 실제로 가진 유물. 관측이 누락되면 null이며 빈 목록(실제 G0)과 구분한다 (EXEC-04 PM-F05-R).</summary>
        public IReadOnlyList<string> StartingRelicIds { get; }
        public bool HasObservedStartingRelics => StartingRelicIds != null;
        public IReadOnlyDictionary<string, int> EventSelectionsById { get; }
        public IReadOnlyDictionary<string, int> EventDeathsById { get; }
        public int P3ZeroCombatBuffCount { get; }
        public int P3TotalBuffCount { get; }

        public OfficialRunTelemetry(
            IEnumerable<OfficialBattleTelemetry> battles,
            Tcr1RunStrategyContext runStrategyContext,
            IEnumerable<OfficialCardOfferObservation> cardOffers,
            IEnumerable<OfficialCardAcquisition> cardAcquisitions = null,
            IEnumerable<OfficialEventObservation> events = null,
            IEnumerable<OfficialNodeBuffObservation> nodeBuffs = null,
            int shopSealOpportunities = 0,
            int shopSealTriggers = 0,
            IEnumerable<string> startingRelicIds = null,
            IEnumerable<OfficialCardRemoval> cardRemovals = null)
        {
            StartingRelicIds = startingRelicIds == null ? null : OfficialSimFreeze.List(startingRelicIds);
            Battles = OfficialSimFreeze.List(battles);
            RunStrategyContext = runStrategyContext;
            CardOffers = OfficialSimFreeze.List(cardOffers);
            CardAcquisitions = OfficialSimFreeze.List(cardAcquisitions);
            CardRemovals = OfficialSimFreeze.List(cardRemovals);
            Events = OfficialSimFreeze.List(events);
            NodeBuffs = OfficialSimFreeze.List(nodeBuffs);
            ShopSealOpportunities = shopSealOpportunities;
            ShopSealTriggers = shopSealTriggers;
            EventSelectionsById = Events.Where(e => e.SelectedOption.HasValue).GroupBy(e => e.EventId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            EventDeathsById = Events.Where(e => e.CausedDeath).GroupBy(e => e.EventId, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var p3 = NodeBuffs.Where(b => b.AcquiredNode == 3 && b.Resolved).ToArray();
            P3TotalBuffCount = p3.Length;
            P3ZeroCombatBuffCount = p3.Count(b => b.BattlesApplied == 0);
        }
    }

    /// <summary>
    /// 단일 전투에 붙어 Core 상태·RNG·규칙을 바꾸지 않고 피해·보호의 실제 원천을 기록하는 관측자 (EXEC-03 PM-F01).
    /// 상태 저장소의 전이(<see cref="OnStateChanged"/>)로 장부를 만들고 피해 측정(<see cref="OnDamageApplied"/>)과 서로 맞춰 본다.
    /// 짝이 맞지 않거나 원천을 모르면 추정하지 않고 사유를 남겨 그 런을 무효로 만든다.
    /// </summary>
    public sealed class OfficialBattleMeasurementCollector : IBattleMeasurementObserver
    {
        public const int TrapInstallCap = 3;

        private struct Label
        {
            public BattleMeasurementSource Source;
            public int Amount;
            public string EffectId;
            public bool Permanent;
        }

        /// <summary>한 전장 개체의 관측 장부. 목록의 앞이 먼저 받은 것이다.</summary>
        private sealed class UnitLedger
        {
            public string DataId;
            public bool IsPlayer;
            public bool IsEnemy;
            public int Hp;
            public int FirstRound;
            public int? DeadRound;
            public int? LeftRound;
            public int PendingHpLost;
            public int PendingHeal;
            public int PendingAbsorbed;
            public int? ShieldWhenCleared;
            public readonly List<Label> PendingAbsorb = new List<Label>();
            public readonly List<Label> NormalShield = new List<Label>();
            public readonly List<Label> EnemyPhaseShield = new List<Label>();
            public readonly List<Label> Burn = new List<Label>();
            public readonly List<Label> Poison = new List<Label>();
            public readonly List<Label> Weak = new List<Label>();
            public readonly List<Label> Vulnerable = new List<Label>();
            public readonly List<Label> Defense = new List<Label>();

            public List<Label> Of(StatusType type)
            {
                switch (type)
                {
                    case StatusType.Burn: return Burn;
                    case StatusType.Poison: return Poison;
                    case StatusType.Weak: return Weak;
                    case StatusType.Vulnerable: return Vulnerable;
                    default: return null;
                }
            }
        }

        private readonly OfficialProductCatalog _catalog;
        private readonly HashSet<string> _trapCardIds;
        private readonly HashSet<string> _directDamageSkillIds;
        private readonly HashSet<string> _fusionMaterialIds;
        private readonly int _battleIndex;
        private readonly int _floor;
        private readonly string _encounterId;
        private readonly IReadOnlyList<string> _startDeckCardIds;
        private readonly IReadOnlyList<string> _relicIds;
        private readonly BattleContext _battle;
        private readonly bool _pursuingPureTrap;
        private readonly bool _pursuingPureMagic;

        private readonly SortedDictionary<int, UnitLedger> _units = new SortedDictionary<int, UnitLedger>();
        private readonly List<Tcr1DamageRecord> _damageRecords = new List<Tcr1DamageRecord>();
        private readonly List<Tcr1EnemyAttackRecord> _enemyAttackRecords = new List<Tcr1EnemyAttackRecord>();
        private readonly List<Tcr1HealRecord> _healRecords = new List<Tcr1HealRecord>();
        private readonly Dictionary<string, int> _relicTriggers = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly SortedSet<string> _relicOpportunities = new SortedSet<string>(StringComparer.Ordinal);
        private readonly List<string> _issues = new List<string>();
        private readonly List<OfficialTrapObservation> _traps = new List<OfficialTrapObservation>();
        private readonly HashSet<int> _capRounds = new HashSet<int>();
        private readonly List<OfficialEnemyKillObservation> _kills = new List<OfficialEnemyKillObservation>();
        private readonly HashSet<int> _killedEnemies = new HashSet<int>();
        private readonly Dictionary<int, (Tcr1Category category, string sourceId)> _lethal = new Dictionary<int, (Tcr1Category, string)>();
        private readonly OfficialGimmickCounts _gimmicks = new OfficialGimmickCounts();
        private readonly SortedSet<int> _nodeBuffOrders = new SortedSet<int>();

        // 상태 저장소에서 직접 센 합계 (피해 측정값과 다른 경로)
        private int _enemyHpLost, _enemyShieldAbsorbed, _allyHpLost, _playerHpLost, _friendlyShieldAbsorbed, _friendlyHealed;
        private int _cancelledAttacks, _cancelledExpectedDamage, _vulnerableAmplification;
        private int _forestWolves, _redWolves;
        private int _peakAllies;
        private int _liveCCr, _liveCCard, _liveCEx, _liveSb;
        private int _sequence;
        private int _lastTrapRound;
        private bool _hasMissingSource;
        private bool _hasEmergency;
        private bool _boneCharmOpportunity;
        private int _crownShardCappedJu = -1;

        public OfficialBattleMeasurementCollector(
            OfficialProductCatalog catalog,
            int battleIndex,
            int floor,
            string encounterId,
            IEnumerable<string> startDeckCardIds,
            IEnumerable<string> relicIds = null,
            BattleContext battle = null,
            bool pursuingPureTrap = false,
            bool pursuingPureMagic = false)
        {
            _pursuingPureTrap = pursuingPureTrap;
            _pursuingPureMagic = pursuingPureMagic;
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _battleIndex = battleIndex;
            _floor = floor;
            _encounterId = encounterId ?? string.Empty;
            _startDeckCardIds = OfficialSimFreeze.List(startDeckCardIds);
            _relicIds = OfficialSimFreeze.List((relicIds ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal));
            _battle = battle;
            _trapCardIds = BuildTrapCardIds(catalog);
            _directDamageSkillIds = BuildDirectDamageSkillIds(catalog);
            _fusionMaterialIds = BuildFusionMaterialCardIds(catalog);
        }

        /// <summary>전장 개체의 DataId는 몬스터 정의 ID가 아니라 그 몬스터의 카드 ID다. 몬스터 ID로 적힌 공식 표를 여기서 바꾼다.</summary>
        internal static Dictionary<string, string> CardIdByMonsterId(OfficialProductCatalog catalog) =>
            catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef).Where(r => r.Str("monsterId").Length > 0)
                .ToDictionary(r => r.Str("monsterId"), r => r.Str("id"), StringComparer.Ordinal);

        /// <summary>공식 융합 7종의 재료 카드 ID.</summary>
        public static HashSet<string> BuildFusionMaterialCardIds(OfficialProductCatalog catalog)
        {
            var cards = CardIdByMonsterId(catalog);
            return new HashSet<string>(catalog.Raw.Schema.RowsOf(SchemaTableNames.FusionRecipeDef)
                .SelectMany(r => new[] { r.Str("materialAId"), r.Str("materialBId") }).Select(id => cards[id]), StringComparer.Ordinal);
        }

        internal static HashSet<string> BuildTrapCardIds(OfficialProductCatalog catalog) => new HashSet<string>(
            catalog.OfficialCardIds.Where(id => catalog.Cards.Get(id)?.Trap != null), StringComparer.Ordinal);

        /// <summary>
        /// 적을 직접 때리는 스킬 (§6.4.2). 단일 효과의 <c>kind = Damage</c>와 복합 효과의 <c>op = Damage</c> 단계를 모두 본다.
        /// 아군에게 부여한 사망 특성 같은 후속 효과(<c>followUp</c>)는 카드가 때리는 것이 아니므로 세지 않는다.
        /// </summary>
        public static HashSet<string> BuildDirectDamageSkillIds(OfficialProductCatalog catalog)
        {
            var effs = catalog.Raw.Schema.RowsOf(SchemaTableNames.EffectDef)
                .ToDictionary(r => r.Str("id"), StringComparer.Ordinal);
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in catalog.Raw.Schema.RowsOf(SchemaTableNames.CardDef))
            {
                if (row.Str("kind") != "Skill") continue;
                string id = row.Str("id");
                if (catalog.Cards.Get(id)?.Trap != null) continue;
                string eid = row.Str("effectId");
                if (string.IsNullOrEmpty(eid) || !effs.TryGetValue(eid, out var ef)) continue;
                if (string.Equals(ef.Str("kind"), "Damage", StringComparison.Ordinal) || HasDamageStep(ef)) set.Add(id);
            }
            return set;
        }

        private static bool HasDamageStep(DataRow effect)
        {
            foreach (var branch in OfficialRows.List(effect, "branches") ?? new List<object>())
                foreach (var step in OfficialRows.Value(OfficialRows.Map(branch), "steps") as System.Collections.IEnumerable ?? Array.Empty<object>())
                    if (string.Equals(OfficialRows.Text(OfficialRows.Map(step), "op"), "Damage", StringComparison.Ordinal)) return true;
            return false;
        }

        // ---------- 원천과 장부 ----------

        /// <summary>TCR-1 범주 (§6.4.5). 표에 없는 원천이면 false.</summary>
        internal static bool TryCategory(BattleMeasurementSource source, out Tcr1Category category)
        {
            switch (source.Kind)
            {
                case BattleMeasurementSourceKind.TrapCard: category = Tcr1Category.Trap; return true;
                case BattleMeasurementSourceKind.SkillCard: category = Tcr1Category.Magic; return true;
                case BattleMeasurementSourceKind.AllyMonster: category = Tcr1Category.Summon; return true;
                case BattleMeasurementSourceKind.Relic:
                case BattleMeasurementSourceKind.NodeBuff: category = Tcr1Category.Other; return true;
                default: category = Tcr1Category.Other; return false;
            }
        }

        private Tcr1Category Resolve(BattleMeasurementSource source, string what, out string sourceId)
        {
            if (TryCategory(source, out var category))
            {
                if (string.IsNullOrWhiteSpace(source.SourceId))
                {
                    // EXEC-04 PM-F01-R: 공식 귀속 원천(카드·몬스터·유물·노드 버프)의 필수 ID 누락을 종류 이름으로 대체해 은폐하지 않는다.
                    sourceId = string.Empty;
                    _hasMissingSource = true;
                    Issue($"MISSING_REQUIRED_SOURCE_ID:{what}:{source.Kind}");
                    return category;
                }
                sourceId = source.SourceId;
                return category;
            }
            sourceId = string.IsNullOrWhiteSpace(source.SourceId) ? string.Empty : source.SourceId;
            _hasMissingSource = true;
            Issue($"SOURCE_UNRESOLVED:{what}:{source.Kind}:{source.SourceId}");
            return category;
        }

        private void Issue(string text)
        {
            if (!_issues.Contains(text)) _issues.Add(text);
        }

        private static int Sum(List<Label> list)
        {
            int sum = 0;
            foreach (var l in list) sum += l.Amount;
            return sum;
        }

        private static void Add(List<Label> list, BattleMeasurementSource source, int amount, string effectId = null, bool permanent = false)
        {
            if (amount > 0) list.Add(new Label { Source = source, Amount = amount, EffectId = effectId, Permanent = permanent });
        }

        /// <summary>앞에서부터 <paramref name="amount"/>만큼 꺼낸다. 모자라면 있는 만큼만 꺼낸다.</summary>
        private static List<Label> Take(List<Label> list, int amount, bool remove)
        {
            var taken = new List<Label>();
            for (int i = 0; i < list.Count && amount > 0;)
            {
                var label = list[i];
                int n = Math.Min(amount, label.Amount);
                amount -= n;
                var part = label;
                part.Amount = n;
                taken.Add(part);
                if (!remove) { i++; continue; }
                label.Amount -= n;
                if (label.Amount == 0) list.RemoveAt(i);
                else list[i] = label;
            }
            return taken;
        }

        private UnitLedger Unit(int? sequence)
        {
            if (sequence.HasValue && _units.TryGetValue(sequence.Value, out var unit)) return unit;
            Issue($"UNIT_NOT_OBSERVED:{(sequence.HasValue ? sequence.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none")}");
            return null;
        }

        private OfficialRoundEndObservation _live, _lastRoundEnd;
        private readonly SortedSet<StatusType> _enemyAppliedStatuses = new SortedSet<StatusType>();

        /// <summary>알림 하나를 처리한다. 라운드가 넘어간 첫 알림이면 직전 알림까지의 상태가 앞 라운드의 종료 상태다.</summary>
        private void Track(Action handle)
        {
            if (_battle != null && _live != null && _battle.Turn > _live.Round) _lastRoundEnd = _live;
            handle();
            if (_battle?.Player == null) return;
            int alive = 0, sDef = 0;
            foreach (var a in _battle.Allies)
            {
                if (a == null || a.IsDead || a.DeathConfirmed || a.CurrentHP <= 0) continue;
                alive++;
                sDef += a.CurrentHP + a.Shield;
            }
            _live = new OfficialRoundEndObservation
            {
                Round = _battle.Turn,
                DOff = _enemyHpLost + _enemyShieldAbsorbed,
                Kills = _kills.Count,
                SDef = sDef,
                Alive = alive,
                PlayerHp = Math.Max(0, _battle.Player.CurrentHP),
                CCr = _liveCCr,
                CCard = _liveCCard,
                CEx = _liveCEx,
                Sb = _liveSb,
                Sacrifices = _gimmicks.Sacrifices,
                PeakAllies = Math.Max(_peakAllies, alive)
            };
        }

        private void SampleAllies()
        {
            if (_battle == null) return;
            int alive = _battle.Allies.Count(a => a != null && !a.IsDead && !a.DeathConfirmed && a.CurrentHP > 0);
            if (alive > _peakAllies) _peakAllies = alive;
        }

        // ---------- 상태 전이 ----------

        public void OnStateChanged(in BattleStateChange change)
        {
            var c = change;
            Track(() => HandleStateChanged(c));
        }

        private void HandleStateChanged(in BattleStateChange c)
        {
            if (c.Kind == BattleStateChangeKind.UnitObserved)
            {
                if (_units.ContainsKey(c.UnitSequence)) return;
                var fresh = new UnitLedger
                {
                    DataId = c.UnitDataId, IsPlayer = c.UnitIsPlayer, IsEnemy = c.UnitIsEnemy, Hp = c.After, FirstRound = Math.Max(1, c.Turn)
                };
                if (c.UnitIsPlayer && c.After > 0 && (c.NormalShieldAfter + c.EnemyPhaseShieldAfter) < StatusContainer.MaxShield)
                    _boneCharmOpportunity = true;
                // 관측 전에 있던 Shield는 원천을 모른다. 실제로 흡수에 쓰이면 그때 불완전으로 드러난다.
                Add(fresh.NormalShield, default(BattleMeasurementSource), c.NormalShieldAfter);
                Add(fresh.EnemyPhaseShield, default(BattleMeasurementSource), c.EnemyPhaseShieldAfter);
                _units[c.UnitSequence] = fresh;
                SampleAllies();
                return;
            }
            var unit = Unit(c.UnitSequence);
            if (unit == null) return;
            switch (c.Kind)
            {
                case BattleStateChangeKind.HpChanged: OnHp(unit, c); break;
                case BattleStateChangeKind.StatusChanged:
                    if (!unit.IsEnemy && c.Status.HasValue && c.After > c.Before && c.Source.Kind == BattleMeasurementSourceKind.Enemy) _enemyAppliedStatuses.Add(c.Status.Value);
                    if (c.Status == StatusType.Shield) OnShield(unit, c);
                    else OnStatus(unit, c);
                    break;
                case BattleStateChangeKind.TimedDefenseGained:
                    Add(unit.Defense, c.Source, c.After, c.Reason);
                    break;
                case BattleStateChangeKind.TimedDefenseExpired:
                    string expired = c.Reason;
                    int index = unit.Defense.FindIndex(d => !d.Permanent && d.EffectId == expired);
                    if (index < 0) Issue("DEFENSE_EXPIRY_WITHOUT_GRANT:" + expired);
                    else unit.Defense.RemoveAt(index);
                    break;
                case BattleStateChangeKind.PermanentDefenseGained:
                    Add(unit.Defense, c.Source, c.After, c.Reason, permanent: true);
                    break;
                case BattleStateChangeKind.StatusesCleared:
                    unit.ShieldWhenCleared = c.Before;
                    foreach (var list in new[] { unit.NormalShield, unit.EnemyPhaseShield, unit.Burn, unit.Poison, unit.Weak, unit.Vulnerable, unit.Defense }) list.Clear();
                    break;
            }
        }

        private void OnHp(UnitLedger unit, in BattleStateChange c)
        {
            if (unit.Hp != c.Before) Issue($"HP_CHAIN_BROKEN:{unit.DataId}(tracked={unit.Hp},before={c.Before})");
            unit.Hp = c.After;
            if (c.After <= 0 && !unit.DeadRound.HasValue) unit.DeadRound = Math.Max(1, c.Turn);
            if (!string.IsNullOrEmpty(c.Reason)) return; // 정의 교체·소환 보너스·부활 초기값은 피해나 회복이 아니다
            int lost = Math.Max(0, c.Before) - Math.Max(0, c.After);
            if (lost > 0)
            {
                unit.PendingHpLost += lost;
                if (unit.IsEnemy) _enemyHpLost += lost;
                else if (unit.IsPlayer) _playerHpLost += lost;
                else _allyHpLost += lost;
            }
            else if (lost < 0)
            {
                unit.PendingHeal -= lost;
                if (!unit.IsEnemy) _friendlyHealed -= lost;
            }
        }

        private void OnShield(UnitLedger unit, in BattleStateChange c)
        {
            if (Sum(unit.NormalShield) + Sum(unit.EnemyPhaseShield) != c.Before)
                Issue($"SHIELD_CHAIN_BROKEN:{unit.DataId}");
            int delta = c.After - c.Before;
            if (c.Reason == "Promote")
            {
                unit.NormalShield.AddRange(unit.EnemyPhaseShield);
                unit.EnemyPhaseShield.Clear();
            }
            else if (delta > 0)
            {
                bool enemyPhase = c.EnemyPhaseShieldAfter > Sum(unit.EnemyPhaseShield);
                Add(enemyPhase ? unit.EnemyPhaseShield : unit.NormalShield, c.Source, delta);
                // EXEC-04/EXEC-05 수정군 B: 철 파편(RD17-N05)은 카드(스킬·함정·소환) 원천의 생존 아군/플레이어 Shield 부여이며 상한(99) 미만일 때만 발동 적격이다.
                bool cardShieldOrigin = _battle?.CurrentOrigin != null
                    && _battle.CurrentOrigin.CardInstanceId.HasValue
                    && (_battle.CurrentOrigin.Source == BattleEventSource.Skill
                        || _battle.CurrentOrigin.Source == BattleEventSource.Trap
                        || _battle.CurrentOrigin.Source == BattleEventSource.Summon);
                if (!unit.IsEnemy && unit.Hp > 0 && cardShieldOrigin && c.After < StatusContainer.MaxShield)
                    _relicOpportunities.Add(RelicIds.NormalIronShard);
            }
            else
            {
                bool absorb = c.Reason == "Absorb";
                foreach (var (list, after) in new[] { (unit.NormalShield, c.NormalShieldAfter), (unit.EnemyPhaseShield, c.EnemyPhaseShieldAfter) })
                {
                    var used = Take(list, Sum(list) - after, remove: true);
                    if (absorb) unit.PendingAbsorb.AddRange(used);
                }
                if (absorb)
                {
                    unit.PendingAbsorbed -= delta;
                    if (unit.IsEnemy) _enemyShieldAbsorbed -= delta;
                    else _friendlyShieldAbsorbed -= delta;
                }
            }
            if (Sum(unit.NormalShield) != c.NormalShieldAfter || Sum(unit.EnemyPhaseShield) != c.EnemyPhaseShieldAfter)
                Issue($"SHIELD_LEDGER_MISMATCH:{unit.DataId}");
        }

        private void OnStatus(UnitLedger unit, in BattleStateChange c)
        {
            var list = unit.Of(c.Status.Value);
            if (list == null) return;
            if (Sum(list) != c.Before) Issue($"STATUS_CHAIN_BROKEN:{unit.DataId}:{c.Status}");
            int delta = c.After - c.Before;
            if (delta > 0)
            {
                Add(list, c.Source, delta - c.BonusAmount);
                Add(list, c.BonusSource, c.BonusAmount);
                if (c.Status == StatusType.Poison)
                {
                    // EXEC-04/EXEC-05 수정군 B: 독병(RD17-N06)은 생존 대상에 대한 아군 원천 Poison 부여이며 상한(20) 미만(또는 실제 보너스 적용)일 때만 발동 적격이다.
                    if (unit.Hp > 0
                        && (c.Source.Kind == BattleMeasurementSourceKind.SkillCard || c.Source.Kind == BattleMeasurementSourceKind.TrapCard
                            || c.Source.Kind == BattleMeasurementSourceKind.AllyMonster)
                        && (c.BonusAmount > 0 || c.After < StatusContainer.MaxDotStacks))
                        _relicOpportunities.Add(RelicIds.NormalPoisonVial);
                }
            }
            else Take(list, -delta, remove: true); // Burn 감소·소모와 기간 만료는 먼저 부여된 것부터 뺀다
            if (Sum(list) != c.After) Issue($"STATUS_LEDGER_MISMATCH:{unit.DataId}:{c.Status}");
        }

        // ---------- 피해 ----------

        public void OnDamageApplied(in BattleDamageMeasurement measurement)
        {
            var m = measurement;
            Track(() => HandleDamageApplied(m));
        }

        private void HandleDamageApplied(in BattleDamageMeasurement m)
        {
            int lost = Math.Max(0, m.PreHp) - Math.Max(0, m.PostHp);
            int absorbed = m.PreShield - m.PostShield;
            var target = Unit(m.TargetEntitySequence);
            if (target == null) return;
            var absorb = new List<Label>(target.PendingAbsorb);
            if (target.PendingHpLost != lost || target.PendingAbsorbed != absorbed || target.Hp != m.PostHp)
                Issue($"DAMAGE_TRANSITION_MISMATCH:{target.DataId}(hp={lost}/{target.PendingHpLost},shield={absorbed}/{target.PendingAbsorbed})");
            target.PendingHpLost = 0;
            target.PendingAbsorbed = 0;
            target.PendingAbsorb.Clear();

            // EXEC-04/EXEC-05 수정군 B: 왕관 파편(RD17-B04)은 적의 광역 피해 직전 플레이어가 생존해 있고 Shield < 99(실제 Shield 증가 >= 1)일 때만 발동 기회다.
            if (m.IsArea && !m.TargetIsEnemy && m.SourceTeam == TeamType.Enemy)
            {
                int currentJu = _battle?.Events != null ? _battle.Events.NextJuSequence : -1;
                bool playerAlive = _battle?.Player != null
                    ? (!_battle.Player.IsDead && _battle.Player.CurrentHP > 0)
                    : (!target.IsPlayer || m.PreHp > 0);
                int playerPreShield;
                if (target.IsPlayer)
                {
                    playerPreShield = m.PreShield;
                    if (playerPreShield >= StatusContainer.MaxShield && !_relicTriggers.ContainsKey(RelicIds.BossCrownShard))
                        _crownShardCappedJu = currentJu;
                }
                else if (currentJu >= 0 && _crownShardCappedJu == currentJu)
                {
                    playerPreShield = StatusContainer.MaxShield;
                }
                else
                {
                    var playerLedger = _units.Values.FirstOrDefault(u => u.IsPlayer);
                    playerPreShield = playerLedger != null
                        ? Sum(playerLedger.NormalShield) + Sum(playerLedger.EnemyPhaseShield)
                        : (_battle?.Player?.Shield ?? StatusContainer.MaxShield);
                }
                if (playerAlive && playerPreShield < StatusContainer.MaxShield)
                    _relicOpportunities.Add(RelicIds.BossCrownShard);
            }
            // 해독 이끼(RD17-B02)는 생존 아군에 실제 Poison 틱이 돌아올 때(또는 실제 발동 시) 기회다.
            if (m.IsStatusTick && m.DotType == StatusType.Poison && m.TargetIsAllyMonster) _relicOpportunities.Add(RelicIds.BossAntidoteMoss);
            if (m.TargetIsEnemy) RecordEnemyDamage(m, target, lost, absorbed);
            else RecordFriendlyDamage(m, target, lost, absorbed, absorb);
            SampleAllies();
        }

        private bool CanDrawFromDeck() =>
            _battle?.Player?.Deck != null
            && !_battle.Player.IsDead
            && _battle.Player.Deck.Hand.Count < RuntimeDeck.HandLimit
            && (_battle.Player.Deck.DrawPile.Count + _battle.Player.Deck.DiscardPile.Count) > 0;

        private bool IsVictoryConfirmedNow()
        {
            if (_battle == null) return false;
            bool bossDead = _battle.Enemies.Any(e => e != null && e.IsBoss && (e.IsDead || e.DeathConfirmed))
                || _battle.Graveyard.Any(u => u is RuntimeEnemy ge && ge.IsBoss);
            if (bossDead) return true;
            bool anyLivingEnemy = _battle.Enemies.Any(e => e != null && !e.IsDead && !e.DeathConfirmed);
            return !anyLivingEnemy && !_battle.HasPendingEnemies && _battle.Field.ReservedEnemySlotCount == 0;
        }

        private void RecordEnemyDamage(in BattleDamageMeasurement m, UnitLedger target, int lost, int broken)
        {
            if (m.EventSource == BattleEventSource.DirectAttack && !m.IsCounter && !m.IsReflect && !m.IsArea && !m.IsStatusTick && !m.IsExecution
                && m.EffectSource.Kind == BattleMeasurementSourceKind.AllyMonster)
                _relicOpportunities.Add(RelicIds.NormalThornRing);
            if (lost > 0 && !m.IsStatusTick && !m.IsReflect
                && (m.EventSource == BattleEventSource.DirectAttack
                    || (m.EffectSource.Kind == BattleMeasurementSourceKind.TrapCard && OfficialRelicEffects.IsApprovedDirectDamageTrap(m.EffectSource.SourceId)))
                && (m.PostHp <= 0 || 3L * m.PostHp <= MaxHpOf(m.TargetEntitySequence))
                && !IsVictoryConfirmedNow()
                && CanDrawFromDeck())
                _relicOpportunities.Add(RelicIds.StarterToken);

            if (lost > 0 || broken > 0)
            {
                if (m.IsStatusTick && m.DotType.HasValue)
                {
                    // 틱은 스택 1개당 1이고 먼저 부여된 스택부터 센다. Shield가 먼저 깎이고 남은 몫이 HP다.
                    var labels = Take(target.Of(m.DotType.Value) ?? new List<Label>(), lost + broken, remove: false);
                    if (Sum(labels) != lost + broken) Issue($"DOT_LEDGER_SHORT:{target.DataId}:{m.DotType}");
                    int shieldLeft = broken;
                    foreach (var label in labels)
                    {
                        int toShield = Math.Min(shieldLeft, label.Amount);
                        shieldLeft -= toShield;
                        AddDamage(m, target, Resolve(label.Source, "Dot:" + m.DotType, out string id), id, label.Amount - toShield, toShield);
                    }
                }
                else AddDamage(m, target, Resolve(m.EffectSource, "Damage", out string id), id, lost, broken);
            }

            // Vulnerable 증폭 참고값: 함정이 건 것만, 실제로 들어간 범위에서 센다 (§6.4.5, 합계·순위에 넣지 않는다).
            if (m.TargetVulnerable && !m.IsReflect && !m.IsStatusTick && !m.IsExecution
                && target.Vulnerable.Count > 0 && target.Vulnerable[0].Source.Kind == BattleMeasurementSourceKind.TrapCard)
            {
                int cap = Math.Max(0, m.PreHp) + (m.IgnoreShield ? 0 : m.PreShield);
                int without = Formula(m, m.AttackerWeak, m.TargetBaseDef + m.TargetExtraDef, false, m.FlatReduction);
                _vulnerableAmplification += Math.Max(0, Math.Min(cap, m.CalculatedDamage) - Math.Min(cap, without));
            }
        }

        private void AddDamage(in BattleDamageMeasurement m, UnitLedger target, Tcr1Category category, string sourceId, int hp, int shield)
        {
            if (hp <= 0 && shield <= 0) return;
            _damageRecords.Add(new Tcr1DamageRecord(
                category, hp, shield, sourceId,
                isFifoStatusTick: m.IsStatusTick,
                statusKind: m.DotType.HasValue ? m.DotType.Value.ToString() : string.Empty,
                turn: m.Turn,
                sequence: ++_sequence));
            if (m.PostHp <= 0 && hp > 0) _lethal[m.TargetEntitySequence.Value] = (category, sourceId); // 마지막 몫이 처치 원천
        }

        private int MaxHpOf(int? sequence)
        {
            if (_battle == null || !sequence.HasValue) return 0;
            var enemy = _battle.Enemies.FirstOrDefault(e => e?.EntityId != null && e.EntityId.Value.Sequence == sequence.Value);
            return enemy == null ? 0 : enemy.MaxHP.FinalValue;
        }

        private static int Formula(in BattleDamageMeasurement m, bool weak, int defense, bool vulnerable, int flat) =>
            DamageCalculator.AttackDamage(new DamageRequest
            {
                BaseDamage = m.BaseDamage,
                Multiplier = m.Multiplier,
                IsCritical = m.IsCritical,
                AttackerWeak = weak,
                TargetDef = defense,
                TargetVulnerable = vulnerable,
                IgnoreDefense = m.IgnoreDefense,
                PenetrationRate = m.PenetrationRate,
                FlatReduction = flat
            });

        private void RecordFriendlyDamage(in BattleDamageMeasurement m, UnitLedger target, int lost, int absorbed, List<Label> absorb)
        {
            bool enemyHit = m.SourceTeam == TeamType.Enemy;
            bool body = m.TargetIsAllyMonster && (enemyHit || m.IsStatusTick);
            string attackerId = m.SourceEntitySequence.HasValue && _units.TryGetValue(m.SourceEntitySequence.Value, out var attacker) ? attacker.DataId : string.Empty;
            bool formula = enemyHit && !m.IsStatusTick && !m.IsReflect && !m.IsExecution;
            if (formula && !m.IsCounter) _relicOpportunities.Add(RelicIds.BossGraveKey);

            int v0, v1, v2, v3 = m.CalculatedDamage;
            Tcr1Allocation[] weak = Array.Empty<Tcr1Allocation>(), fixedRed = Array.Empty<Tcr1Allocation>();
            var def = new List<Tcr1Allocation>();
            if (formula)
            {
                int permanent = target.Defense.Where(d => d.Permanent).Sum(d => d.Amount);
                int timed = target.Defense.Where(d => !d.Permanent).Sum(d => d.Amount);
                if (timed != m.TargetExtraDef) Issue($"DEFENSE_LEDGER_MISMATCH:{target.DataId}(tracked={timed},core={m.TargetExtraDef})");
                int originalDef = m.TargetBaseDef - permanent;
                int cap = Math.Max(0, m.PreHp) + (m.IgnoreShield ? 0 : m.PreShield);
                int Cut(int v) => Math.Min(Math.Max(v, 0), cap);

                v0 = Formula(m, false, originalDef, m.TargetVulnerable, 0);
                v1 = Formula(m, m.AttackerWeak, originalDef, m.TargetVulnerable, 0);
                v2 = Formula(m, m.AttackerWeak, m.TargetBaseDef + m.TargetExtraDef, m.TargetVulnerable, 0);
                int check = Formula(m, m.AttackerWeak, m.TargetBaseDef + m.TargetExtraDef, m.TargetVulnerable, m.FlatReduction);
                if (check != v3) Issue($"FORMULA_NOT_REPRODUCED:{attackerId}->{target.DataId}(core={v3},replayed={check})");

                if (Cut(v0) > Cut(v1))
                {
                    // 이번 라운드의 Weak 기간을 만든 원천 하나의 몫이다 (장부 맨 앞 = 이번 라운드).
                    var ledger = Unit(m.SourceEntitySequence);
                    if (ledger == null || ledger.Weak.Count == 0) Issue("WEAK_WITHOUT_LEDGER:" + attackerId);
                    var source = ledger != null && ledger.Weak.Count > 0 ? ledger.Weak[0].Source : default(BattleMeasurementSource);
                    weak = new[] { new Tcr1Allocation(Resolve(source, "Weak", out string id), Cut(v0) - Cut(v1), id) };
                }
                // DEF 원천이 여럿이면 부여 순서대로 하나씩 더해 가며 같은 "자른 값의 차이"로 나눈다. 합은 u1 − u2와 같다.
                int stage = Cut(v1), defense = originalDef;
                foreach (var d in target.Defense)
                {
                    defense += d.Amount;
                    int next = Cut(Formula(m, m.AttackerWeak, defense, m.TargetVulnerable, 0));
                    if (stage > next) def.Add(new Tcr1Allocation(Resolve(d.Source, "Defense", out string id), stage - next, id));
                    stage = next;
                }
                if (Cut(v2) > Cut(v3))
                {
                    if (!_relicIds.Contains(RelicIds.BossGraveKey)) Issue("FIXED_REDUCTION_WITHOUT_KNOWN_SOURCE");
                    fixedRed = new[] { new Tcr1Allocation(Tcr1Category.Other, Cut(v2) - Cut(v3), RelicIds.BossGraveKey) };
                }
            }
            else v0 = v1 = v2 = v3; // 처형·상태 틱·반사·저주 피해에는 Weak·DEF·고정 감소 몫이 없다

            var shield = absorb.Select(a => new Tcr1Allocation(Resolve(a.Source, "Shield", out string id), a.Amount, id)).ToArray();
            if (!m.IsExecution && Sum(absorb) != absorbed) Issue($"SHIELD_ALLOCATION_SHORT:{target.DataId}");
            _enemyAttackRecords.Add(new Tcr1EnemyAttackRecord(
                v0: m.IsExecution ? 0 : v0,
                v1: m.IsExecution ? 0 : v1,
                v2: m.IsExecution ? 0 : v2,
                v3: m.IsExecution ? 0 : v3,
                preHp: m.PreHp,
                postHp: m.PostHp,
                preShield: m.PreShield,
                postShield: m.PostShield,
                isExecution: m.IsExecution,
                targetIsAllyMonster: m.TargetIsAllyMonster,
                cancelledBeforeExecution: false,
                weakAllocations: weak,
                defAllocations: def,
                fixedRedAllocations: fixedRed,
                shieldAllocations: shield,
                countsBodyDamage: body,
                sourceEnemyId: attackerId,
                turn: m.Turn,
                sequence: ++_sequence));
        }

        private bool HasEligibleScriptureEffectTarget() =>
            _battle != null && !_battle.IsBattleEnded
            && _battle.Allies.Any(a => a != null && !a.IsDead && !a.DeathConfirmed && !a.Flags.CannotHeal
                && _battle.Field.PositionOf(a).HasValue
                && (a.CurrentHP < a.MaxHP.FinalValue || a.Shield < StatusContainer.MaxShield));

        public void OnHealApplied(in BattleHealMeasurement m)
        {
            var target = Unit(m.TargetEntitySequence);
            if (target == null) return;
            if (target.PendingHeal != m.ActualHeal) Issue($"HEAL_TRANSITION_MISMATCH:{target.DataId}(heal={m.ActualHeal},observed={target.PendingHeal})");
            target.PendingHeal = 0;
            if (target.IsEnemy) return;
            if (!target.IsPlayer && m.ActualHeal > 0 && HasEligibleScriptureEffectTarget())
                _relicOpportunities.Add(RelicIds.StarterScripture);
            if (m.ActualHeal <= 0) return;
            _healRecords.Add(new Tcr1HealRecord(Resolve(m.EffectSource, "Heal", out string id), m.ActualHeal, id));
        }

        public void OnRelicTriggered(string relicId, int turn)
        {
            if (string.IsNullOrEmpty(relicId)) return;
            _relicTriggers[relicId] = _relicTriggers.TryGetValue(relicId, out int c) ? c + 1 : 1;
            _relicOpportunities.Add(relicId);
        }

        public void OnEnemyActionCancelled(string enemyId, int expectedDamage, string reason, int turn)
        {
            _cancelledAttacks++;
            if (expectedDamage > 0) _cancelledExpectedDamage += expectedDamage;
        }

        // ---------- 사건 ----------

        public void OnEventRecorded(BattleEventRecord e, int turn) => Track(() => HandleEventRecorded(e, turn));

        private void HandleEventRecorded(BattleEventRecord e, int turn)
        {
            int round = Math.Max(1, turn);
            switch (e.Kind)
            {
                case BattleEventKind.EmergencyStopped: _hasEmergency = true; break;
                case BattleEventKind.UnitDied: OnUnitDied(e, round); break;
                case BattleEventKind.CardUsed:
                    _liveCCard++;
                    if (CanDrawFromDeck()) _relicOpportunities.Add(RelicIds.NormalOldMap);
                    break;
                case BattleEventKind.CardMoved:
                    if (e.DetailCode != null && e.DetailCode.IndexOf("Exhaust", StringComparison.OrdinalIgnoreCase) >= 0) _liveCEx++;
                    break;
                case BattleEventKind.AllySummonFailed:
                    _liveSb++;
                    break;
                case BattleEventKind.CrystalChanged:
                    if (e.DeltaValue.HasValue && e.DeltaValue.Value < 0)
                    {
                        _liveCCr += Math.Abs(e.DeltaValue.Value);
                        if ((e.Source == BattleEventSource.Skill || e.Source == BattleEventSource.Summon || e.Source == BattleEventSource.Trap)
                            && (_battle?.Player == null || !_battle.Player.IsDead))
                            _relicOpportunities.Add(RelicIds.NormalDrySpring);
                    }
                    break;
                case BattleEventKind.CardCreated:
                    if (e.DetailCode != null && e.DetailCode.Contains("CUR_001")) _relicOpportunities.Add(RelicIds.BossSealPouch);
                    break;
                case BattleEventKind.Sacrificed:
                    _gimmicks.Sacrifices++;
                    _relicOpportunities.Add(RelicIds.StarterCrown);
                    Leave(e.TargetEntityId, round);
                    break;
                case BattleEventKind.FusionMaterialRemoved: Leave(e.TargetEntityId, round); break;
                case BattleEventKind.FusionExecuted: _gimmicks.Fusions++; break;
                case BattleEventKind.FusionResultCreated:
                    _gimmicks.FusionResults++;
                    if (_battle?.Player == null || !_battle.Player.IsDead) _relicOpportunities.Add(RelicIds.StarterCore);
                    break;
                case BattleEventKind.ElementTransformed:
                    _gimmicks.ElementTransforms++;
                    if (_battle?.Player == null || !_battle.Player.IsDead) _relicOpportunities.Add(RelicIds.StarterCore);
                    break;
                case BattleEventKind.Revived:
                    _gimmicks.Revives++;
                    if (HasEligibleScriptureEffectTarget()) _relicOpportunities.Add(RelicIds.StarterScripture);
                    break;
                case BattleEventKind.Evolved:
                    _gimmicks.Evolutions++;
                    if (e.DetailCode == YoungWolfId + ">" + ForestWolfId) _forestWolves++;
                    else if (e.DetailCode == YoungWolfId + ">" + RedWolfId) _redWolves++;
                    break;
                case BattleEventKind.NodeBuffApplied:
                    int hash = e.DetailCode == null ? -1 : e.DetailCode.LastIndexOf('#');
                    if (hash >= 0 && int.TryParse(e.DetailCode.Substring(hash + 1), out int order)) _nodeBuffOrders.Add(order);
                    break;
                case BattleEventKind.TrapInstalled:
                case BattleEventKind.TrapFired:
                case BattleEventKind.TrapRemoved: OnTrap(e, round); break;
            }
            SampleAllies();
        }

        // 공식 진화 경로 EVO.BEA.00 (어린 늑대 → 숲 늑대 90 / 붉은 늑대 10)
        public const string YoungWolfId = "RD15_C_BEA_SM01";
        public const string ForestWolfId = "RD15_C_BEA_NM10";
        public const string RedWolfId = "RD15_C_BEA_NM11";

        private void Leave(BattleEntityId? id, int round)
        {
            if (id.HasValue && _units.TryGetValue(id.Value.Sequence, out var unit) && !unit.LeftRound.HasValue) unit.LeftRound = round;
        }

        private void OnUnitDied(BattleEventRecord e, int round)
        {
            if (!e.TargetEntityId.HasValue) return;
            int sequence = e.TargetEntityId.Value.Sequence;
            if (!_units.TryGetValue(sequence, out var unit))
            {
                Issue("DEATH_OF_UNOBSERVED_UNIT:" + sequence.ToString(System.Globalization.CultureInfo.InvariantCulture));
                return;
            }
            if (!unit.DeadRound.HasValue) unit.DeadRound = round;
            if (!unit.IsEnemy)
            {
                // EXEC-05 수정군 B: 플레이어 사망은 아군 몬스터 사망 유물(S01·N07) 발동 기회가 아니다.
                if (!unit.IsPlayer)
                {
                    _relicOpportunities.Add(RelicIds.StarterCrown);
                    if (e.Source != BattleEventSource.Sacrifice && CanDrawFromDeck())
                        _relicOpportunities.Add(RelicIds.NormalAshPouch);
                }
                return;
            }
            if (!_killedEnemies.Add(sequence)) return;
            bool known = _lethal.TryGetValue(sequence, out var lethal);
            _kills.Add(new OfficialEnemyKillObservation(sequence, unit.DataId, round, known ? lethal.category : (Tcr1Category?)null, known ? lethal.sourceId : null));
        }

        /// <summary>앞 라운드에서 넘어온 설치 상태가 이미 한도면 그 사이의 라운드도 한도 도달로 센다.</summary>
        private void AdvanceTrapRounds(int round)
        {
            var installed = _traps.Where(t => !t.RemovedRound.HasValue).ToArray();
            if (_lastTrapRound > 0 && installed.Length >= TrapInstallCap)
                for (int r = _lastTrapRound + 1; r <= round; r++) MarkCap(r, installed);
            _lastTrapRound = Math.Max(_lastTrapRound, round);
        }

        private void MarkCap(int round, OfficialTrapObservation[] installed)
        {
            _capRounds.Add(round);
            foreach (var trap in installed)
            {
                if (_trapCapRounds.Add((trap.InstallSequence, round))) trap.CapReachedRounds++;
            }
        }

        private readonly HashSet<(int, int)> _trapCapRounds = new HashSet<(int, int)>();

        private void OnTrap(BattleEventRecord e, int round)
        {
            AdvanceTrapRounds(round);
            if (!e.DeltaValue.HasValue) { Issue("TRAP_EVENT_WITHOUT_SEQUENCE"); return; }
            if (e.Kind == BattleEventKind.TrapInstalled)
            {
                _traps.Add(new OfficialTrapObservation(e.DetailCode, e.DeltaValue.Value, round));
                var installed = _traps.Where(t => !t.RemovedRound.HasValue).ToArray();
                if (installed.Length != e.AfterValue) Issue("TRAP_COUNT_MISMATCH");
                if (installed.Length >= TrapInstallCap) MarkCap(round, installed);
                return;
            }
            var trap = _traps.FirstOrDefault(t => t.InstallSequence == e.DeltaValue.Value);
            if (trap == null) { Issue("TRAP_EVENT_WITHOUT_INSTALL"); return; }
            if (!trap.RemovedRound.HasValue) trap.RemovedRound = round;
            if (e.Kind == BattleEventKind.TrapFired) trap.FiredRound = round;
            else trap.RemovalReason = e.ResolutionReason ?? string.Empty;
        }

        // ---------- 마감 ----------

        internal OfficialBattleTelemetry FinalizeBattle(BattleContext context, OfficialSimBattleRecord record, string classId, long runSeed)
        {
            int rounds = Math.Max(1, context.Turn);
            AdvanceTrapRounds(rounds);
            foreach (var unit in _units.Values)
            {
                if (unit.PendingHpLost != 0 || unit.PendingAbsorbed != 0) Issue($"TRANSITION_WITHOUT_DAMAGE:{unit.DataId}(hp={unit.PendingHpLost},shield={unit.PendingAbsorbed})");
                if (unit.PendingHeal != 0) Issue($"TRANSITION_WITHOUT_HEAL:{unit.DataId}({unit.PendingHeal})");
            }

            int alive = 0, sDef = 0;
            foreach (var ally in context.Allies)
            {
                if (ally == null || ally.IsDead || ally.DeathConfirmed || ally.CurrentHP <= 0) continue;
                alive++;
                // 전투가 끝나면 Core가 Shield를 지운다. 끝난 순간의 방어는 지우기 직전 값이다.
                int shield = ally.EntityId.HasValue && _units.TryGetValue(ally.EntityId.Value.Sequence, out var ledger) && ledger.ShieldWhenCleared.HasValue
                    ? ledger.ShieldWhenCleared.Value : ally.Shield;
                sDef += ally.CurrentHP + shield;
            }

            int startMonsters = 0, startTraps = 0, startDirectDmgSkills = 0;
            foreach (string cid in _startDeckCardIds)
            {
                var def = _catalog.Cards.Get(cid);
                if (def == null) { Issue("UNKNOWN_START_CARD:" + cid); continue; }
                if (def.Type == CardType.Monster) startMonsters++;
                else if (_trapCardIds.Contains(cid)) startTraps++;
                else if (_directDamageSkillIds.Contains(cid)) startDirectDmgSkills++;
            }
            var allies = _units.Values.Where(u => !u.IsEnemy && !u.IsPlayer).ToArray();
            var strategy = new Tcr1BattleStrategyContext(
                battleIndex: _battleIndex,
                floor: _floor,
                startDeckMonsterCount: startMonsters,
                startDeckTrapCount: startTraps,
                startDeckDirectDamageSkillCount: startDirectDmgSkills,
                alliesOrTokensSummonedCount: allies.Length,
                pursuingPureTrap: _pursuingPureTrap,
                pursuingPureMagic: _pursuingPureMagic);

            // R2 경계: 1라운드에 나온 재료가 2라운드 시작까지 살아 있었는가. 1라운드에 융합·희생으로 떠난 재료와
            // 2라운드가 열리지 않은 전투는 생존을 볼 기회가 없었으므로 분모에 넣지 않는다.
            int matObserved = 0, matSurvived = 0, matIneligible = 0;
            foreach (var u in allies.Where(u => u.FirstRound == 1 && _fusionMaterialIds.Contains(u.DataId)))
            {
                bool died = u.DeadRound == 1 && u.LeftRound != 1;
                if (u.LeftRound == 1 || (rounds < 2 && !died)) { matIneligible++; continue; }
                matObserved++;
                if (!died) matSurvived++;
            }

            var input = new Tcr1BattleInput(
                battleIndex: _battleIndex,
                encounterId: _encounterId,
                totalEnemyLostHp: _enemyHpLost,
                totalEnemyShieldBroken: _enemyShieldAbsorbed,
                damageRecords: _damageRecords,
                enemyAttackRecords: _enemyAttackRecords,
                referenceMetrics: new Tcr1ReferenceMetrics(_cancelledAttacks, _vulnerableAmplification, _cancelledExpectedDamage),
                hasEmergencyStop: _hasEmergency,
                hasMissingSource: _hasMissingSource,
                hasCompleteCounterfactuals: _issues.Count == 0,
                healRecords: _healRecords,
                strategyContext: strategy,
                stateTransitions: new Tcr1StateTransitionTotals(_enemyHpLost, _enemyShieldAbsorbed, _allyHpLost, _playerHpLost, _friendlyShieldAbsorbed, _friendlyHealed),
                identity: new Tcr1BattleIdentity(classId, runSeed, _battleIndex, _encounterId, record.EventCount, record.BattleRngConsumed, record.FinalStateHash),
                isBossBattle: record.Kind == NodeKind.Boss,
                battleWon: record.CoreOutcome == BattleOutcome.Victory,
                observationIssues: _issues);

            return new OfficialBattleTelemetry
            {
                BattleIndex = _battleIndex,
                Floor = _floor,
                EncounterId = _encounterId,
                Rounds = rounds,
                Tcr1Input = input,
                LastRoundEnd = _lastRoundEnd,
                EnemyAppliedStatuses = _enemyAppliedStatuses.ToArray(),
                FinalAliveAlliesSDef = sDef,
                FinalAliveAlliesCount = alive,
                ActualEnemyEffectiveDamage = _enemyHpLost + _enemyShieldAbsorbed,
                EnemyKills = OfficialSimFreeze.List(_kills),
                Gimmicks = _gimmicks,
                PeakAllySlotsOccupied = Math.Max(_peakAllies, alive),
                RelicIdsAtStart = _relicIds,
                RelicTriggerCounts = new Dictionary<string, int>(_relicTriggers, StringComparer.Ordinal),
                RelicOpportunityIds = OfficialSimFreeze.List(
                    (_boneCharmOpportunity ? _relicOpportunities.Concat(new[] { RelicIds.NormalBoneCharm }) : _relicOpportunities)
                    .Distinct(StringComparer.Ordinal)),
                Traps = OfficialSimFreeze.List(_traps),
                TrapCapReachedRounds = _capRounds.Count,
                YoungWolfFieldedCount = allies.Count(u => u.DataId == YoungWolfId),
                YoungWolfForestCount = _forestWolves,
                YoungWolfRedCount = _redWolves,
                EleFusionMaterialObservedCount = matObserved,
                EleFusionMaterialR2SurvivedCount = matSurvived,
                EleFusionMaterialIneligibleCount = matIneligible,
                AppliedNodeBuffOrders = OfficialSimFreeze.List(_nodeBuffOrders)
            };
        }
    }

    /// <summary>런 전체 비침습 측정 수집기 (OfficialCoreSimulator.RunWithTelemetry에서 사용).</summary>
    internal sealed class OfficialRunTelemetryCollector
    {
        private readonly OfficialProductCatalog _catalog;
        private readonly HashSet<string> _directDamageSkillIds;
        private readonly HashSet<string> _trapIds;
        private readonly List<OfficialBattleTelemetry> _battles = new List<OfficialBattleTelemetry>();
        private readonly List<OfficialCardOfferObservation> _offers = new List<OfficialCardOfferObservation>();
        private readonly List<OfficialCardAcquisition> _acquisitions = new List<OfficialCardAcquisition>();
        private readonly List<OfficialCardRemoval> _removals = new List<OfficialCardRemoval>();
        private readonly Dictionary<string, OfficialEventObservation> _events = new Dictionary<string, OfficialEventObservation>(StringComparer.Ordinal);
        private readonly List<OfficialEventObservation> _eventOrder = new List<OfficialEventObservation>();
        private readonly SortedDictionary<int, OfficialNodeBuffObservation> _buffs = new SortedDictionary<int, OfficialNodeBuffObservation>();
        private readonly Dictionary<int, string> _activeDeckCards = new Dictionary<int, string>();
        private readonly HashSet<int> _knownCards = new HashSet<int>();
        private bool _baselineTaken;
        private string[] _startingRelics;
        private int _sealOpportunities, _sealTriggers;

        public OfficialRunTelemetryCollector(OfficialProductCatalog catalog)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _directDamageSkillIds = OfficialBattleMeasurementCollector.BuildDirectDamageSkillIds(catalog);
            _trapIds = OfficialBattleMeasurementCollector.BuildTrapCardIds(catalog);
        }

        public OfficialBattleMeasurementCollector BeginBattle(
            BattleContext battle, int battleIndex, int floor, string encounterId, IEnumerable<string> startDeckCardIds, IEnumerable<string> relicIds)
        {
            // 순수 전략을 노리는지는 지금까지 실제로 얻은 카드로만 본다. 얻은 카드가 없으면 어느 쪽도 아니다.
            Tally(out int monsters, out int traps, out int skills, out int direct, out bool disallowed);
            var collector = new OfficialBattleMeasurementCollector(_catalog, battleIndex, floor, encounterId, startDeckCardIds, relicIds, battle,
                pursuingPureTrap: traps > 0 && monsters == 0 && direct == 0 && !disallowed,
                pursuingPureMagic: skills > 0 && monsters == 0 && traps == 0);
            battle.MeasurementObserver = collector;
            return collector;
        }

        public void EndBattle(OfficialBattleMeasurementCollector collector, BattleContext context, OfficialSimBattleRecord record, string classId, long runSeed)
        {
            if (collector == null) return;
            context.MeasurementObserver = null; // 정리 단계의 변화는 전투 결과가 아니다
            _battles.Add(collector.FinalizeBattle(context, record, classId, runSeed));
        }

        /// <summary>
        /// 런 명령 1건이 끝난 뒤의 상태를 앞 상태와 견줘 새 카드와 노드 버프를 찾는다 (PM-F02). 전투 보상·상점·이벤트를 따로 세지 않고
        /// 실제 런 덱에 새로 생긴 카드 개체를 세므로 어느 경로로 얻어도 같은 규칙이 적용된다. 첫 호출은 시작 덱을 기준으로 삼는다.
        /// </summary>
        public void ObserveRun(RunState run, OfficialSimCommandKind? command, string nodeId)
        {
            var currentIds = new HashSet<int>();
            foreach (var card in run.Deck)
            {
                currentIds.Add(card.InstanceId);
                _activeDeckCards[card.InstanceId] = card.CardId;
                if (!_knownCards.Add(card.InstanceId) || !_baselineTaken) continue;
                _acquisitions.Add(new OfficialCardAcquisition(card.InstanceId, card.CardId, RouteOf(command), nodeId, _battles.Count));
            }
            if (_baselineTaken)
            {
                var gone = _activeDeckCards.Keys.Where(id => !currentIds.Contains(id)).ToArray();
                foreach (int id in gone)
                {
                    _removals.Add(new OfficialCardRemoval(id, _activeDeckCards[id], RouteOf(command), nodeId));
                    _activeDeckCards.Remove(id);
                }
            }
            foreach (var buff in run.NodeBuffs)
                if (!_buffs.ContainsKey(buff.AcquisitionOrder))
                    _buffs[buff.AcquisitionOrder] = new OfficialNodeBuffObservation(
                        buff.DefinitionId, buff.AcquisitionOrder, buff.AcquiredFloor, NodeNumber(buff.AcquiredNodeId), buff.RemainingNodes);
            foreach (var known in _buffs.Values)
                if (!known.Resolved && run.NodeBuffs.All(b => b.AcquisitionOrder != known.AcquisitionOrder)) known.Resolved = true;
            if (command.HasValue && command.Value.ToString().StartsWith("Event", StringComparison.Ordinal)
                && (run.CurrentHp <= 0 || run.Outcome == RunOutcome.Defeat) && _events.TryGetValue(nodeId, out var fatal))
                fatal.CausedDeath = true;
            if (!_baselineTaken) _startingRelics = run.Relics.ToArray();
            _baselineTaken = true;
        }

        internal static string RouteOf(OfficialSimCommandKind? command)
        {
            switch (command)
            {
                case OfficialSimCommandKind.ConfirmRewardCard: return "BattleReward";
                case OfficialSimCommandKind.ConfirmSpecialRewardCard: return "SpecialEventReward";
                case OfficialSimCommandKind.ShopBuyOffer: return "Shop";
                case OfficialSimCommandKind.EventSelectOption:
                case OfficialSimCommandKind.EventChooseCard:
                case OfficialSimCommandKind.EventIntermediateChoice:
                case OfficialSimCommandKind.EventConfirmLethal: return "Event";
                default: return "Other:" + (command.HasValue ? command.Value.ToString() : "None");
            }
        }

        /// <summary>노드 ID("F{층}-N{번호}")의 층 안 번호. 형식이 다르면 0.</summary>
        internal static int NodeNumber(string nodeId)
        {
            int at = nodeId == null ? -1 : nodeId.LastIndexOf('N');
            return at >= 0 && int.TryParse(nodeId.Substring(at + 1), out int n) ? n : 0;
        }

        public void RecordOffers(IEnumerable<string> offeredCardIds, string pickedCardId, string sourceContext)
        {
            if (offeredCardIds == null) return;
            bool consumed = false; // 같은 카드가 두 장 제시돼도 고른 것은 한 장이다
            foreach (string cid in offeredCardIds)
            {
                if (string.IsNullOrEmpty(cid)) continue;
                bool picked = !consumed && string.Equals(cid, pickedCardId, StringComparison.Ordinal);
                consumed |= picked;
                _offers.Add(new OfficialCardOfferObservation(cid, wasEligible: true, wasPicked: picked, wasAcquired: picked, sourceContext: sourceContext));
            }
        }

        public void RecordEventOpportunity(string eventId, string nodeId)
        {
            if (string.IsNullOrEmpty(eventId) || string.IsNullOrEmpty(nodeId) || _events.ContainsKey(nodeId)) return;
            var e = new OfficialEventObservation(eventId, nodeId);
            _events[nodeId] = e;
            _eventOrder.Add(e);
        }

        public void RecordEventSelection(string eventId, string nodeId, int? option)
        {
            RecordEventOpportunity(eventId, nodeId);
            if (_events.TryGetValue(nodeId, out var e) && option.HasValue && !e.SelectedOption.HasValue) e.SelectedOption = option;
        }

        /// <summary>치명 확인을 기다리는 선택지. 확정해야 선택으로 센다 (취소하면 세지 않는다).</summary>
        public void NoteLethalOption(string nodeId, int? option) => _lethalOption = (nodeId, option);

        public void ConfirmLethalOption(string nodeId)
        {
            if (_lethalOption.nodeId == nodeId) RecordEventSelection(null, nodeId, _lethalOption.option);
        }

        private (string nodeId, int? option) _lethalOption;

        public void RecordShopRefresh(bool ownsSeal, bool free)
        {
            if (!ownsSeal) return;
            _sealOpportunities++;
            if (free) _sealTriggers++;
        }

        /// <summary>지금까지 얻은 카드의 종류별 수. 함정 카드는 스킬로 세지 않는다.</summary>
        private void Tally(out int monsters, out int traps, out int skills, out int directSkills, out bool disallowed)
        {
            monsters = traps = skills = directSkills = 0;
            disallowed = false;
            foreach (var a in _acquisitions)
            {
                var def = _catalog.Cards.Get(a.CardId);
                if (def == null) continue;
                if (def.Type == CardType.Monster) monsters++;
                else if (_trapIds.Contains(a.CardId)) traps++;
                else if (def.Type == CardType.Skill)
                {
                    skills++;
                    if (_directDamageSkillIds.Contains(a.CardId)) directSkills++;
                    if (!Tcr1RunStrategyContext.OfficialPureTrapAllowedSupportSkillIds.Contains(a.CardId)) disallowed = true;
                }
            }
        }

        public OfficialRunTelemetry Build(OfficialSimResult result)
        {
            int endMonsters = result == null ? 0 : result.FinalDeckCardIds.Count(cid => _catalog.Cards.Get(cid)?.Type == CardType.Monster);
            int endTotal = result == null ? 0 : result.FinalDeckCardIds.Count;
            foreach (var battle in _battles)
                foreach (int order in battle.AppliedNodeBuffOrders)
                    if (_buffs.TryGetValue(order, out var buff)) buff.BattlesApplied++;

            Tally(out int monsters, out _, out _, out int directSkills, out bool disallowed);
            var runCtx = new Tcr1RunStrategyContext(monsters, directSkills, disallowed, endMonsters, endTotal,
                _battles.Select(b => b.Tcr1Input.StrategyContext).Where(x => x != null));
            return new OfficialRunTelemetry(_battles, runCtx, _offers, _acquisitions, _eventOrder, _buffs.Values, _sealOpportunities, _sealTriggers, _startingRelics, _removals);
        }
    }
}
