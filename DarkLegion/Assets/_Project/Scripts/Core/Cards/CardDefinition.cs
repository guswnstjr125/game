using System.Collections.Generic;

namespace DarkLegion.Core
{
    public enum CardType
    {
        Monster,
        Skill,
        Action,
        Curse
    }

    /// <summary>원소 부여의 원소 4종 (`RD-15` ELE·원소 부여 R3-A 강화표). 원소 상성·신규 속성은 없다.</summary>
    public enum ElementKind
    {
        Fire,
        Water,
        Wind,
        Earth
    }

    /// <summary>
    /// 카드 한 종류의 정의 (`38` §3 CardData를 Core가 쓰는 형태). 임포터(#35)가 Excel JSON에서 만든다.
    /// 효과 수치는 Params, 강화 후 값은 UpParams (`08` Cards_Upgrade Up_Params, `38` §4).
    /// </summary>
    public sealed class CardDefinition
    {
        public string Id;
        public CardType Type;
        public int Cost;
        /// <summary>강화하면 바뀌는 비용 (Cost- 강화). 없으면 Cost 그대로.</summary>
        public int? UpCost;
        public bool Exhaust;
        public bool Ethereal;
        public bool Echo;
        // 몬스터 카드
        public int Level = 1;
        public int Hp;
        public int Atk;
        public int Def;
        /// <summary>강화 스탯 (`08` Cards_Upgrade Up_Params HP·ATK·DEF). 없으면 기본 스탯.</summary>
        public int? UpHp;
        public int? UpAtk;
        public int? UpDef;
        /// <summary>공식 방어형 도발 (`AllyMonsterDef.taunt == "Defensive"`, RD-18 §5·IMP-044).</summary>
        public bool DefensiveTaunt;
        public bool Soulbound;
        public int? SacrificeCrystal;
        /// <summary>희생 수 [최소, 최대] (`RD08-S09`). null이면 카드 동작의 값을 쓴다. 데이터 연결은 RD-15·RD-18.</summary>
        public int? SacrificeMin;
        public int? SacrificeMax;
        /// <summary>
        /// 융합 스킬 카드가 허용하는 레시피 ID (`RD-09` §3 F01·F05, IMP-025A). 비어 있지 않으면 융합 카드다:
        /// 사용 요청에 <see cref="FusionRequest"/>가 있어야 하며 효과는 공통 융합 Main이다. 공식 데이터 연결은 RD-15(IMP-040B).
        /// </summary>
        public List<string> FusionRecipeIds;
        public bool IsFusionCard => FusionRecipeIds != null && FusionRecipeIds.Count > 0;
        /// <summary>
        /// 선택한 아군의 성장 특성을 활성화한다 (`RD-09` A-08, 성장의 씨앗). 활성화가 필요한 단계의 미활성 개체에만 효과가 있다.
        /// 그 밖의 대상 효과(능력치·Shield)는 카드 동작(RD-15 콘텐츠)이 맡는다.
        /// </summary>
        public bool ActivatesEvolution;
        /// <summary>
        /// 원소 부여 카드 (`RD-15` ELE·원소 부여, `RD-21` DEC-03): 살아 있는 아군 1기와 원소를 골라 최하급 정령은 하급 형태로 1회 변환,
        /// 그 밖의 아군은 개체당 1회 원소 강화. 공식 데이터 연결은 RD-15(IMP-040B).
        /// </summary>
        public bool ImbuesElement;
        /// <summary>고유 원소 정령의 원소 (`RD-15` R3-C). 원소 부여는 이 원소의 강화만 허용한다. 비정령은 null.</summary>
        public ElementKind? NativeElement;
        /// <summary>최하급 원소 정령의 변환 형태: 원소 → 하급 정령 정의 ID (`RD-15` 원소 부여 표). 비어 있으면 변환 대상이 아니다.</summary>
        public Dictionary<ElementKind, string> ElementForms;
        public bool TransformsByElement => ElementForms != null && ElementForms.Count > 0;
        /// <summary>희귀도 C/U/R/L (`08` Cards_Master). 보상 희귀도 굴림에 쓴다 (D-49·D-75).</summary>
        public string Rarity = "";
        /// <summary>클래스 NEC/ELE/BEA/HOL/NEU (`08` Cards_Master).</summary>
        public string Class = "";
        /// <summary>해금층 (`08` Cards_FloorUnlock). null이면 드롭 풀에 없다(융합 전용 등).</summary>
        public int? UnlockFloor;
        /// <summary>시작 클래스가 이 카드의 클래스일 때 해금층 (D-07·D-17).</summary>
        public int? UnlockFloorIfStartClass;
        public bool DropNormal;
        public bool DropElite;
        public bool DropBoss;
        /// <summary>`08` Cards_Upgrade 행이 있다 = 강화할 수 있는 카드 (D-75). 저주는 false.</summary>
        public bool HasUpgrade;
        /// <summary>
        /// 공식 Composite 카드 실행 정의 (IMP-082, `RD-18` §6.2 F6~F9). <see cref="OfficialCompositeCards"/>만 채운다.
        /// null이면 기존 카드 동작(<see cref="CardEffects"/>)을 쓴다.
        /// </summary>
        public OfficialCompositeCard OfficialComposite { get; internal set; }
        /// <summary>
        /// 공식 카드 실행 정의 (IMP-088, `RD-18` §6.17 단일 kind·F1·공식 저주). <see cref="OfficialCards"/>만 채운다.
        /// null이 아니면 레거시 카드 동작으로 대체하지 않는다 (사용 불가 저주는 동작 null).
        /// </summary>
        public OfficialCard Official { get; internal set; }
        /// <summary>
        /// 공식 몬스터 특성 묶음 (IMP-090 RT90-01). <see cref="OfficialMonsterTraits.AttachTo"/>만 채운다 (IMP-044 변환이 호출).
        /// null이면 공식 특성이 없다. 레거시 <see cref="MonsterEffects"/>로 대체하지 않는다.
        /// </summary>
        public OfficialMonsterTraitBundle OfficialMonsterTraits { get; internal set; }
        /// <summary>지연 발동(함정) 스킬의 실행 정의 (`RD07-Y08`, IMP-093). null이면 함정이 아니다. 함정이면 사용할 때 효과 대신 설치한다.</summary>
        public TrapDefinition Trap { get; internal set; }
        internal bool RequiresMonsterEffectHandler;
        internal readonly Dictionary<string, double> MonsterEffectValues = new Dictionary<string, double>();
        public Dictionary<string, double> Params = new Dictionary<string, double>();
        public Dictionary<string, double> UpParams = new Dictionary<string, double>();

        public int CostFor(bool upgraded) => upgraded && UpCost.HasValue ? UpCost.Value : Cost;

        /// <summary>
        /// 이 정의로 카드 인스턴스를 만든다. 비용·Exhaust·Ethereal은 정의(데이터)를 따른다 (D-24).
        /// 덱을 만드는 쪽(런 시작·보상·임포터)은 이 함수만 쓴다.
        /// </summary>
        public RuntimeCard CreateCard(int instanceId, bool upgraded)
        {
            return new RuntimeCard(instanceId, Id, CostFor(upgraded), Ethereal, Exhaust)
            {
                Upgraded = upgraded,
                HasEcho = Type == CardType.Skill && Echo
            };
        }

        /// <summary>강화 여부에 맞는 수치. 강화 값이 없으면 기본 값, 기본 값도 없으면 fallback.</summary>
        public double Param(string key, bool upgraded, double fallback = 0)
        {
            if (upgraded && UpParams.TryGetValue(key, out var up)) return up;
            return Params.TryGetValue(key, out var v) ? v : fallback;
        }
    }

    /// <summary>카드 정의 모음. 없는 CardId는 null (CARD-02: 크래시 없이 안전 실패).</summary>
    public sealed class CardCatalog
    {
        private readonly Dictionary<string, CardDefinition> _defs = new Dictionary<string, CardDefinition>();

        public void Add(CardDefinition def) => _defs[def.Id] = def;

        /// <summary>등록된 카드 ID (등록 순서).</summary>
        public IEnumerable<string> Ids => _defs.Keys;

        public CardDefinition Get(string id) => id != null && _defs.TryGetValue(id, out var d) ? d : null;
    }
}
