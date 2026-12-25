using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-043A (#205) BLOCKED 해소 및 MS-05 도메인별 staging · 유물 스키마 계약 테스트
    /// (`RD-18` §16, `RD-18 부록` §5.1, `RD-17` §3~§5, `IMP-043A` A-01~A-06).
    /// 테스트용 인메모리/임시 픽스처만 사용하며 실제 공식 제품 데이터(`DarkLegion/OfficialCatalog`·`CatalogStaging`)를 생성하지 않는다.
    /// </summary>
    [Category("IMP_043A")]
    public class Imp043aStagingAndRelicSchemaContractTests
    {
        private static DataRow Row(params (string key, object value)[] pairs)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var (k, v) in pairs) dict[k] = v;
            return new DataRow(dict);
        }

        private static IReadOnlyList<object> IntArr(params int[] values) =>
            values.Select(v => (object)(double)v).ToArray();

        private static IReadOnlyList<object> StrArr(params string[] values) =>
            values.Cast<object>().ToArray();

        private static Dictionary<string, StaticContentKind> BuildOfficialRegistryFixture() =>
            new Dictionary<string, StaticContentKind>(StringComparer.Ordinal)
            {
                ["STATUS_POISON"] = StaticContentKind.Status,
                ["STATUS_BURN"] = StaticContentKind.Status,
                ["STATUS_SHIELD"] = StaticContentKind.Status,
                ["CUR_001"] = StaticContentKind.Card,
                ["POOL.RELIC.NORMAL"] = StaticContentKind.Pool,
                ["POOL.RELIC.BOSS"] = StaticContentKind.Pool,
                ["POOL.NODE_BUFF"] = StaticContentKind.Pool,
                ["RD17-N01"] = StaticContentKind.Relic,
                ["RD17-N02"] = StaticContentKind.Relic,
                ["RD17-N03"] = StaticContentKind.Relic,
                ["RD17-N04"] = StaticContentKind.Relic,
                ["RD17-N05"] = StaticContentKind.Relic,
                ["RD17-N06"] = StaticContentKind.Relic,
                ["RD17-N07"] = StaticContentKind.Relic,
                ["RD17-N08"] = StaticContentKind.Relic,
                ["RD17-B01"] = StaticContentKind.Relic,
                ["RD17-B02"] = StaticContentKind.Relic,
                ["RD17-B03"] = StaticContentKind.Relic,
                ["RD17-B04"] = StaticContentKind.Relic,
                ["RD17-S01"] = StaticContentKind.Relic,
                ["RD17-S02"] = StaticContentKind.Relic,
                ["RD17-S03"] = StaticContentKind.Relic,
                ["RD17-S04"] = StaticContentKind.Relic,
                ["EFF.RELIC.N01"] = StaticContentKind.Effect,
                ["EFF.RELIC.N02"] = StaticContentKind.Effect,
                ["EFF.RELIC.N03"] = StaticContentKind.Effect,
                ["EFF.RELIC.N04"] = StaticContentKind.Effect,
                ["EFF.RELIC.N05"] = StaticContentKind.Effect,
                ["EFF.RELIC.N06"] = StaticContentKind.Effect,
                ["EFF.RELIC.N07"] = StaticContentKind.Effect,
                ["EFF.RELIC.N08"] = StaticContentKind.Effect,
                ["EFF.RELIC.B01"] = StaticContentKind.Effect,
                ["EFF.RELIC.B02"] = StaticContentKind.Effect,
                ["EFF.RELIC.B03"] = StaticContentKind.Effect,
                ["EFF.RELIC.B04"] = StaticContentKind.Effect,
                ["EFF.RELIC.S01"] = StaticContentKind.Effect,
                ["EFF.RELIC.S02"] = StaticContentKind.Effect,
                ["EFF.RELIC.S03"] = StaticContentKind.Effect,
                ["EFF.RELIC.S04"] = StaticContentKind.Effect,
            };

        private static (List<DataRow> relics, List<DataRow> effects, List<DataRow> pools) BuildOfficial12RelicFixtureRows()
        {
            var effects = new List<DataRow>
            {
                Row(("id", "EFF.RELIC.N01"), ("displayName", "뼈 부적 효과"), ("kind", "Shield"), ("applicationMode", "Grant"), ("amount", 4.0), ("triggerEvent", "BattleStartAfterCrusadePressure"), ("targetScope", "Player"), ("sourceFilter", "System")),
                Row(("id", "EFF.RELIC.N02"), ("displayName", "메마른 샘 효과"), ("kind", "CrystalRefund"), ("applicationMode", "Grant"), ("amount", 1.0), ("triggerEvent", "CardCrystalPaidConfirmed"), ("targetScope", "PlayerCurrentTurnCrystal"), ("sourceFilter", "PaidCardCostGtZero")),
                Row(("id", "EFF.RELIC.N03"), ("displayName", "낡은 지도 효과"), ("kind", "Draw"), ("applicationMode", "Grant"), ("amount", 1.0), ("triggerEvent", "CardPlayConfirmed"), ("targetScope", "PlayerHand"), ("sourceFilter", "AnyConfirmedCardPlay")),
                Row(("id", "EFF.RELIC.N04"), ("displayName", "가시 반지 효과"), ("kind", "DirectAttackModify"), ("applicationMode", "ModifyDelta"), ("amount", 1.0), ("triggerEvent", "AllyDirectAttackBaseDamage"), ("targetScope", "AttackBaseDamage"), ("sourceFilter", "AllyDirectAttackOnly")),
                Row(("id", "EFF.RELIC.N05"), ("displayName", "철 파편 효과"), ("kind", "Shield"), ("applicationMode", "ModifyDelta"), ("amount", 1.0), ("triggerEvent", "CardShieldGrant"), ("targetScope", "PlayerOrFirstEligibleAlly"), ("sourceFilter", "CardSkillOrSummonOnly")),
                Row(("id", "EFF.RELIC.N06"), ("displayName", "독안개 병 효과"), ("kind", "ApplyStatus"), ("applicationMode", "ModifyDelta"), ("amount", 1.0), ("statusId", "STATUS_POISON"), ("triggerEvent", "AllyPoisonGrant"), ("targetScope", "PoisonGrantEvent"), ("sourceFilter", "AllyPoisonSourceOnly")),
                Row(("id", "EFF.RELIC.N07"), ("displayName", "재의 주머니 효과"), ("kind", "Draw"), ("applicationMode", "Grant"), ("amount", 1.0), ("triggerEvent", "AllyDamageDeath"), ("targetScope", "PlayerHand"), ("sourceFilter", "DamageDeathNotSacrifice")),
                Row(("id", "EFF.RELIC.N08"), ("displayName", "상점 인장 효과"), ("kind", "ShopRefreshFree"), ("applicationMode", "Grant"), ("amount", 0.0), ("triggerEvent", "ShopRefresh"), ("targetScope", "UnsoldShopSlots"), ("sourceFilter", "OfficialShopVisit")),
                Row(("id", "EFF.RELIC.B01"), ("displayName", "묘지 열쇠 효과"), ("kind", "IncomingFlatReduction"), ("applicationMode", "ModifyDelta"), ("amount", 1.0), ("minFinalDamage", 1.0), ("triggerEvent", "IncomingFormulaDamage"), ("targetScope", "PlayerOrAllyIncomingHit"), ("sourceFilter", "EnemyFormulaHitOnly")),
                Row(("id", "EFF.RELIC.B02"), ("displayName", "해독 이끼 효과"), ("kind", "RemoveStatus"), ("applicationMode", "Grant"), ("amount", 1.0), ("statusId", "STATUS_POISON"), ("triggerEvent", "BeforeAllyPoisonTick"), ("targetScope", "HighestPoisonAllyTieByOrder"), ("sourceFilter", "AllyPoisonStackGtZero")),
                Row(("id", "EFF.RELIC.B03"), ("displayName", "봉인 주머니 효과"), ("kind", "Exhaust"), ("applicationMode", "Grant"), ("amount", 1.0), ("curseCardId", "CUR_001"), ("triggerEvent", "BattleCreatedCurseEnterDiscard"), ("targetScope", "CreatedCurseCard"), ("sourceFilter", "BattleCreatedCur001Only")),
                Row(("id", "EFF.RELIC.B04"), ("displayName", "왕관 파편 효과"), ("kind", "Shield"), ("applicationMode", "Grant"), ("amount", 4.0), ("triggerEvent", "BeforeEnemyAreaDamage"), ("targetScope", "Player"), ("sourceFilter", "EnemyAreaDamageAlivePlayer")),
                Row(("id", "EFF.RELIC.S01"), ("displayName", "망자의 왕관 효과"), ("kind", "CardCostReduction"), ("applicationMode", "Grant"), ("amount", 1.0), ("triggerEvent", "AllyDeathOrSacrifice"), ("targetScope", "NextPaidMonsterSummon"), ("sourceFilter", "AllyMonsterIncludingToken")),
                Row(("id", "EFF.RELIC.S02"), ("displayName", "원소의 핵 효과"), ("kind", "CrystalGain"), ("applicationMode", "Grant"), ("amount", 1.0), ("triggerEvent", "ElementTransformOrFusionSucceeded"), ("targetScope", "PlayerNextTurnCrystal"), ("sourceFilter", "TransformOrFusionNotBurn")),
                Row(("id", "EFF.RELIC.S03"), ("displayName", "사냥꾼의 증표 효과"), ("kind", "Draw"), ("applicationMode", "Grant"), ("amount", 1.0), ("triggerEvent", "EnemyActualHpDamageAfterHit"), ("targetScope", "PlayerHandDrawnCard"), ("sourceFilter", "DirectAttackOrDirectDamageTrapOnly"), ("drawnCardCostReduction", 1.0), ("hpThresholdNumerator", 1.0), ("hpThresholdDenominator", 3.0)),
                Row(("id", "EFF.RELIC.S04"), ("displayName", "구원의 성서 효과"), ("kind", "Heal"), ("applicationMode", "Grant"), ("amount", 4.0), ("triggerEvent", "AfterAllAllyHealOrReviveResolved"), ("targetScope", "MostDamagedHealableAllyTieByOrder"), ("sourceFilter", "AllyHealOrReviveNotSelfRelic"), ("overflow", "Shield")),
            };

            var relics = new List<DataRow>
            {
                Row(("id", "RD17-N01"), ("displayName", "뼈 부적"), ("kind", "Normal"), ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.RELIC.N01"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualShieldGainAtLeastOne"), ("eligibleFloors", IntArr(1, 2, 3, 4, 5))),
                Row(("id", "RD17-N02"), ("displayName", "메마른 샘"), ("kind", "Normal"), ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.RELIC.N02"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualCrystalRefundAtLeastOne"), ("eligibleFloors", IntArr(1, 2, 3, 4, 5))),
                Row(("id", "RD17-N03"), ("displayName", "낡은 지도"), ("kind", "Normal"), ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.RELIC.N03"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "CardEnteredHand"), ("eligibleFloors", IntArr(1, 2, 3, 4, 5))),
                Row(("id", "RD17-N04"), ("displayName", "가시 반지"), ("kind", "Normal"), ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.RELIC.N04"), ("limitScope", "Round"), ("limitCount", 1.0), ("successRule", "BaseDamageModifierApplied"), ("eligibleFloors", IntArr(1, 2, 3, 4, 5))),
                Row(("id", "RD17-N05"), ("displayName", "철 파편"), ("kind", "Normal"), ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.RELIC.N05"), ("limitScope", "Round"), ("limitCount", 1.0), ("successRule", "ActualShieldDeltaAtLeastOne"), ("eligibleFloors", IntArr(1, 2, 3, 4, 5))),
                Row(("id", "RD17-N06"), ("displayName", "독안개 병"), ("kind", "Normal"), ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.RELIC.N06"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualPoisonDeltaAtLeastOne"), ("eligibleFloors", IntArr(1, 2, 3, 4, 5))),
                Row(("id", "RD17-N07"), ("displayName", "재의 주머니"), ("kind", "Normal"), ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.RELIC.N07"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "CardEnteredHand"), ("eligibleFloors", IntArr(1, 2, 3, 4, 5))),
                Row(("id", "RD17-N08"), ("displayName", "상점 인장"), ("kind", "Normal"), ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.RELIC.N08"), ("limitScope", "Visit"), ("limitCount", 1.0), ("successRule", "ShopRefreshExecuted"), ("eligibleFloors", IntArr(1, 2, 3, 4, 5))),
                Row(("id", "RD17-B01"), ("displayName", "묘지 열쇠"), ("kind", "Boss"), ("poolId", "POOL.RELIC.BOSS"), ("effectId", "EFF.RELIC.B01"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "FlatReductionApplied"), ("eligibleFloors", IntArr(1, 2, 3, 4))),
                Row(("id", "RD17-B02"), ("displayName", "해독 이끼"), ("kind", "Boss"), ("poolId", "POOL.RELIC.BOSS"), ("effectId", "EFF.RELIC.B02"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualPoisonReducedByOne"), ("eligibleFloors", IntArr(1))),
                Row(("id", "RD17-B03"), ("displayName", "봉인 주머니"), ("kind", "Boss"), ("poolId", "POOL.RELIC.BOSS"), ("effectId", "EFF.RELIC.B03"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "CurseCardExhausted"), ("eligibleFloors", IntArr(1, 2))),
                Row(("id", "RD17-B04"), ("displayName", "왕관 파편"), ("kind", "Boss"), ("poolId", "POOL.RELIC.BOSS"), ("effectId", "EFF.RELIC.B04"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualShieldGainAtLeastOne"), ("eligibleFloors", IntArr(1, 2, 3, 4))),
                Row(("id", "RD17-S01"), ("displayName", "망자의 왕관"), ("kind", "Starter"), ("effectId", "EFF.RELIC.S01"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "DiscountAppliedToSummonSuccess")),
                Row(("id", "RD17-S02"), ("displayName", "원소의 핵"), ("kind", "Starter"), ("effectId", "EFF.RELIC.S02"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "NextTurnCrystalReserved")),
                Row(("id", "RD17-S03"), ("displayName", "사냥꾼의 증표"), ("kind", "Starter"), ("effectId", "EFF.RELIC.S03"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "CardEnteredHand")),
                Row(("id", "RD17-S04"), ("displayName", "구원의 성서"), ("kind", "Starter"), ("effectId", "EFF.RELIC.S04"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualHealOrShieldAtLeastOne")),
            };

            var pools = new List<DataRow>
            {
                Row(("id", "POOL.RELIC.NORMAL"), ("displayName", "일반 유물 풀"), ("kind", "Relic"), ("entries", StrArr("RD17-N01", "RD17-N02", "RD17-N03", "RD17-N04", "RD17-N05", "RD17-N06", "RD17-N07", "RD17-N08"))),
                Row(("id", "POOL.RELIC.BOSS"), ("displayName", "보스 유물 풀"), ("kind", "Relic"), ("entries", StrArr("RD17-B01", "RD17-B02", "RD17-B03", "RD17-B04"))),
            };

            return (relics, effects, pools);
        }

        private static CatalogStagingDocument BuildValidRelicsStagingDoc()
        {
            var (relics, effects, pools) = BuildOfficial12RelicFixtureRows();
            return new CatalogStagingDocument(
                CatalogStagingValidator.RelicsDomainFile,
                new Dictionary<string, IReadOnlyList<DataRow>>(StringComparer.Ordinal)
                {
                    [SchemaTableNames.RelicDef] = relics,
                    [SchemaTableNames.EffectDef] = effects,
                    [SchemaTableNames.PoolDef] = pools,
                });
        }

        // =========================================================================
        // 1. Staging 검증 계약 (A-01)
        // =========================================================================

        [Test]
        public void Staging_ValidDomainDocumentPasses_TracksRegisteredPendingExternals_AndNeverClaimsFullCatalogValidation()
        {
            var res = CatalogStagingValidator.Validate(new[] { BuildValidRelicsStagingDoc() }, BuildOfficialRegistryFixture());

            Assert.IsTrue(res.IsValid, string.Join(" | ", res.Errors.Select(e => e.ToString())));
            Assert.IsFalse(res.IsFullOfficialCatalogValidated, "staging 검증 통과는 공식 카탈로그 전체 검증 통과가 아니다 (RD-18 §16.2)");
            Assert.Greater(res.ResolvedInternalReferenceCount, 0);

            // 타 도메인 미완성 공식 참조 3건 명시적 추적 (N06->STATUS_POISON, B02->STATUS_POISON, B03->CUR_001)
            Assert.AreEqual(3, res.PendingExternalReferences.Count);
            Assert.IsTrue(res.PendingExternalReferences.Any(p => p.SourceId == "EFF.RELIC.N06" && p.TargetId == "STATUS_POISON" && p.OwnerDomain == "statuses-buffs.xlsx"));
            Assert.IsTrue(res.PendingExternalReferences.Any(p => p.SourceId == "EFF.RELIC.B02" && p.TargetId == "STATUS_POISON" && p.OwnerDomain == "statuses-buffs.xlsx"));
            Assert.IsTrue(res.PendingExternalReferences.Any(p => p.SourceId == "EFF.RELIC.B03" && p.TargetId == "CUR_001" && p.OwnerDomain == "cards-common.xlsx"));
        }

        [Test]
        public void Staging_RejectsMissingField_InvalidType_DuplicateId_BrokenInternalRef_UnregisteredExternalRef_AndOwnershipConflict()
        {
            var reg = BuildOfficialRegistryFixture();

            // 1) 필수 필드 누락 (poolId 누락)
            var (r1, e1, p1) = BuildOfficial12RelicFixtureRows();
            r1[0] = Row(("id", "RD17-N01"), ("displayName", "뼈 부적"), ("kind", "Normal"), ("effectId", "EFF.RELIC.N01"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualShieldGainAtLeastOne"));
            var missingRes = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = r1, [SchemaTableNames.EffectDef] = e1, [SchemaTableNames.PoolDef] = p1 }) }, reg);
            Assert.IsFalse(missingRes.IsValid);
            Assert.IsTrue(missingRes.Errors.Any(e => e.Field == "poolId" && e.ErrorKind == SchemaErrorKind.MissingRequiredField));

            // 2) 잘못된 자료형 (amount에 문자열)
            var (r2, e2, p2) = BuildOfficial12RelicFixtureRows();
            e2[0] = Row(("id", "EFF.RELIC.N01"), ("displayName", "뼈 부적 효과"), ("kind", "Shield"), ("amount", "4"));
            var typeRes = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = r2, [SchemaTableNames.EffectDef] = e2, [SchemaTableNames.PoolDef] = p2 }) }, reg);
            Assert.IsFalse(typeRes.IsValid);
            Assert.IsTrue(typeRes.Errors.Any(e => e.Field == "amount" && e.ErrorKind == SchemaErrorKind.InvalidType));

            // 3) 중복 ID 거부
            var (r3, e3, p3) = BuildOfficial12RelicFixtureRows();
            r3.Add(r3[0]);
            var dupRes = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = r3, [SchemaTableNames.EffectDef] = e3, [SchemaTableNames.PoolDef] = p3 }) }, reg);
            Assert.IsFalse(dupRes.IsValid);
            Assert.IsTrue(dupRes.Errors.Any(e => e.ErrorKind == SchemaErrorKind.DuplicateId && e.RecordId == "RD17-N01"));

            // 4) 도메인 내부 잘못된 참조 거부 (같은 relics.xlsx가 소유하는 EFF.RELIC.N01 누락 -> 외부 추적으로 우회 불가)
            var (r4, e4, p4) = BuildOfficial12RelicFixtureRows();
            e4.RemoveAt(0); // EFF.RELIC.N01 제거
            var internalMissing = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = r4, [SchemaTableNames.EffectDef] = e4, [SchemaTableNames.PoolDef] = p4 }) }, reg);
            Assert.IsFalse(internalMissing.IsValid);
            Assert.IsTrue(internalMissing.Errors.Any(e => e.RecordId == "RD17-N01" && e.ErrorKind == SchemaErrorKind.MissingReference));

            // 5) 공식 등록표에도 없는 미등록 외부 참조 거부
            var (r5, e5, p5) = BuildOfficial12RelicFixtureRows();
            e5[5] = Row(("id", "EFF.RELIC.N06"), ("displayName", "독안개 병 효과"), ("kind", "ApplyStatus"), ("applicationMode", "ModifyDelta"), ("amount", 1.0), ("statusId", "STATUS_UNREGISTERED"));
            var unregRes = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = r5, [SchemaTableNames.EffectDef] = e5, [SchemaTableNames.PoolDef] = p5 }) }, reg);
            Assert.IsFalse(unregRes.IsValid);
            Assert.IsTrue(unregRes.Errors.Any(e => e.RecordId == "EFF.RELIC.N06" && e.ErrorKind == SchemaErrorKind.MissingReference));

            // 6) 데이터 소유권 충돌 거부 (statuses-buffs.xlsx가 EFF.RELIC.N01을 정의)
            var conflictDoc = new CatalogStagingDocument("statuses-buffs.xlsx", new Dictionary<string, IReadOnlyList<DataRow>>
            {
                [SchemaTableNames.EffectDef] = new[] { Row(("id", "EFF.RELIC.N01"), ("displayName", "충돌"), ("kind", "Shield"), ("amount", 4.0)) }
            });
            var ownerRes = CatalogStagingValidator.Validate(new[] { BuildValidRelicsStagingDoc(), conflictDoc }, reg);
            Assert.IsFalse(ownerRes.IsValid);
            Assert.IsTrue(ownerRes.Errors.Any(e => e.Field == "ownerDomain" && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation));
        }

        // =========================================================================
        // 2. 유물 스키마 계약 (A-03 ~ A-05)
        // =========================================================================

        [Test]
        public void RelicSchema_Official12EffectIds_ApprovedAndUnapprovedKinds_IncrementalN05N06_N08_B01_AndEligibleFloorsMatchCore()
        {
            var reg = BuildOfficialRegistryFixture();
            var (relics, effects, pools) = BuildOfficial12RelicFixtureRows();

            // 1) 공식 16종 유물 ID 및 EffectDef ID 16종 정확성 + 기존 Core(RelicAcquisition·OfficialRelicEffects) 일치
            CollectionAssert.AreEquivalent(OfficialRelicEffects.OfficialIds.ToArray(), relics.Select(r => r.Str("id")).ToArray());
            CollectionAssert.AreEquivalent(CatalogStagingValidator.OfficialRelicEffectIds.ToArray(), effects.Select(e => e.Str("id")).ToArray());

            var officialCoreCatalog = RelicCatalog.CreateOfficial();
            foreach (var r in relics)
            {
                string id = r.Str("id");
                Assert.IsTrue(officialCoreCatalog.TryGet(id, out var coreDef), $"Core RelicCatalog에 {id} 존재");
                string expectedKind = coreDef.Category == RelicCategory.Boss ? "Boss"
                    : coreDef.Category == RelicCategory.Starter ? "Starter" : "Normal";
                Assert.AreEqual(expectedKind, r.Str("kind"));
                if (coreDef.Category == RelicCategory.Starter)
                {
                    Assert.IsNull(coreDef.PoolId, $"{id} Starter는 poolId 없음");
                    Assert.IsFalse(r.TryGetRaw("poolId", out _), $"{id} Starter 행에 poolId 없음");
                    Assert.IsFalse(r.TryGetRaw("eligibleFloors", out _), $"{id} Starter 행에 eligibleFloors 없음");
                }
                else
                {
                    Assert.AreEqual(coreDef.PoolId, r.Str("poolId"));
                    Assert.IsTrue(r.TryGetRaw("eligibleFloors", out object rawFloors));
                    var floors = ((IReadOnlyList<object>)rawFloors).Select(v => (int)(double)v).OrderBy(x => x).ToArray();
                    for (int f = 1; f <= 5; f++)
                    {
                        Assert.AreEqual(coreDef.IsEligibleOnFloor(f), floors.Contains(f), $"{id} F{f} 층 자격 Core 일치");
                    }
                }
            }

            // 2) 미승인 kind 거부
            var (rBadK, eBadK, pBadK) = BuildOfficial12RelicFixtureRows();
            eBadK[7] = Row(("id", "EFF.RELIC.N08"), ("displayName", "상점 인장 효과"), ("kind", "UnapprovedShopMagic"), ("amount", 0.0));
            var badKindRes = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = rBadK, [SchemaTableNames.EffectDef] = eBadK, [SchemaTableNames.PoolDef] = pBadK }) }, reg);
            Assert.IsFalse(badKindRes.IsValid);
            Assert.IsTrue(badKindRes.Errors.Any(e => e.RecordId == "EFF.RELIC.N08" && e.ErrorKind == SchemaErrorKind.InvalidEnum));

            // 3) N05/N06 증분 수정 의미 보존 (단순 Grant로 오표기 시 거부)
            var (rN5, eN5, pN5) = BuildOfficial12RelicFixtureRows();
            eN5[4] = Row(("id", "EFF.RELIC.N05"), ("displayName", "철 파편 효과"), ("kind", "Shield"), ("applicationMode", "Grant"), ("amount", 1.0));
            var n5Res = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = rN5, [SchemaTableNames.EffectDef] = eN5, [SchemaTableNames.PoolDef] = pN5 }) }, reg);
            Assert.IsFalse(n5Res.IsValid);
            Assert.IsTrue(n5Res.Errors.Any(e => e.RecordId == "EFF.RELIC.N05" && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation));

            var (rN6, eN6, pN6) = BuildOfficial12RelicFixtureRows();
            eN6[5] = Row(("id", "EFF.RELIC.N06"), ("displayName", "독안개 병 효과"), ("kind", "ApplyStatus"), ("applicationMode", "Grant"), ("amount", 1.0), ("statusId", "STATUS_POISON"));
            var n6Res = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = rN6, [SchemaTableNames.EffectDef] = eN6, [SchemaTableNames.PoolDef] = pN6 }) }, reg);
            Assert.IsFalse(n6Res.IsValid);
            Assert.IsTrue(n6Res.Errors.Any(e => e.RecordId == "EFF.RELIC.N06" && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation));

            // 4) N08 무료 갱신 Visit 한도 강제 / B01 minFinalDamage >= 1 강제
            var (rN8, eN8, pN8) = BuildOfficial12RelicFixtureRows();
            rN8[7] = Row(("id", "RD17-N08"), ("displayName", "상점 인장"), ("kind", "Normal"), ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.RELIC.N08"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ShopRefreshExecuted"), ("eligibleFloors", IntArr(1, 2, 3, 4, 5)));
            var n8Res = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = rN8, [SchemaTableNames.EffectDef] = eN8, [SchemaTableNames.PoolDef] = pN8 }) }, reg);
            Assert.IsFalse(n8Res.IsValid);
            Assert.IsTrue(n8Res.Errors.Any(e => e.RecordId == "RD17-N08" && e.Field == "limitScope"));

            var (rB1, eB1, pB1) = BuildOfficial12RelicFixtureRows();
            eB1[8] = Row(("id", "EFF.RELIC.B01"), ("displayName", "묘지 열쇠 효과"), ("kind", "IncomingFlatReduction"), ("applicationMode", "ModifyDelta"), ("amount", 1.0), ("minFinalDamage", 0.0));
            var b1Res = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = rB1, [SchemaTableNames.EffectDef] = eB1, [SchemaTableNames.PoolDef] = pB1 }) }, reg);
            Assert.IsFalse(b1Res.IsValid);
            Assert.IsTrue(b1Res.Errors.Any(e => e.RecordId == "EFF.RELIC.B01" && e.Field == "minFinalDamage"));

            // 5) 잘못된 층(보스 5층 포함) 및 중복 층 거부, PoolDef.eligibleFloors 이중 소유 금지
            var (rF5, eF5, pF5) = BuildOfficial12RelicFixtureRows();
            rF5[8] = Row(("id", "RD17-B01"), ("displayName", "묘지 열쇠"), ("kind", "Boss"), ("poolId", "POOL.RELIC.BOSS"), ("effectId", "EFF.RELIC.B01"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "FlatReductionApplied"), ("eligibleFloors", IntArr(1, 2, 3, 4, 5)));
            var f5Res = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = rF5, [SchemaTableNames.EffectDef] = eF5, [SchemaTableNames.PoolDef] = pF5 }) }, reg);
            Assert.IsFalse(f5Res.IsValid);
            Assert.IsTrue(f5Res.Errors.Any(e => e.RecordId == "RD17-B01" && e.ErrorKind == SchemaErrorKind.OutOfRange));

            var (rDupF, eDupF, pDupF) = BuildOfficial12RelicFixtureRows();
            rDupF[10] = Row(("id", "RD17-B03"), ("displayName", "봉인 주머니"), ("kind", "Boss"), ("poolId", "POOL.RELIC.BOSS"), ("effectId", "EFF.RELIC.B03"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "CurseCardExhausted"), ("eligibleFloors", IntArr(1, 1)));
            var dupFRes = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = rDupF, [SchemaTableNames.EffectDef] = eDupF, [SchemaTableNames.PoolDef] = pDupF }) }, reg);
            Assert.IsFalse(dupFRes.IsValid);
            Assert.IsTrue(dupFRes.Errors.Any(e => e.RecordId == "RD17-B03" && e.ErrorKind == SchemaErrorKind.DuplicateId));

            var (rPoolDup, ePoolDup, pPoolDup) = BuildOfficial12RelicFixtureRows();
            pPoolDup[1] = Row(("id", "POOL.RELIC.BOSS"), ("displayName", "보스 유물 풀"), ("kind", "Relic"), ("entries", StrArr("RD17-B01", "RD17-B02", "RD17-B03", "RD17-B04")), ("eligibleFloors", IntArr(1, 2, 3, 4)));
            var poolOwnerRes = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = rPoolDup, [SchemaTableNames.EffectDef] = ePoolDup, [SchemaTableNames.PoolDef] = pPoolDup }) }, reg);
            Assert.IsFalse(poolOwnerRes.IsValid);
            Assert.IsTrue(poolOwnerRes.Errors.Any(e => e.Table == SchemaTableNames.PoolDef && e.Field == "eligibleFloors" && e.ErrorKind == SchemaErrorKind.ForbiddenField));
        }

        // =========================================================================
        // 3. 전체 16종 fail-closed 검증 보존 (A-02)
        // =========================================================================

        [Test]
        public void FullCatalogFailClosed_PreservedWithNewRelicSchema_AndStagingNeverCountsAsOfficialCatalog()
        {
            // 1) 전체 16종 카탈로그에서 신규 EffectDef.kind(ShopRefreshFree/IncomingFlatReduction), applicationMode, eligibleFloors 정상 통과
            var fullTables = Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();
            // IMP-041A: 공식 fixture가 적 효과용 STATUS_POISON을 이미 가지면 같은 ID를 다시 넣지 않는다 (중복 ID 방지, 검증 내용 동일).
            int poison = fullTables[SchemaTableNames.StatusDef].FindIndex(r => r.Str("id") == "STATUS_POISON");
            fullTables[SchemaTableNames.StatusDef][poison >= 0 ? poison : 1] = Row(("id", "STATUS_POISON"), ("displayName", "Poison"), ("kind", "Poison"), ("maxStacks", 20.0));
            var (relics, effects, pools) = BuildOfficial12RelicFixtureRows();
            fullTables[SchemaTableNames.RelicDef] = relics;
            var effectIds = new HashSet<string>(effects.Select(e => e.Str("id")), StringComparer.Ordinal);
            fullTables[SchemaTableNames.EffectDef].RemoveAll(r => effectIds.Contains(r.Str("id")));
            fullTables[SchemaTableNames.EffectDef].AddRange(effects);
            fullTables[SchemaTableNames.PoolDef].RemoveAll(r => r.Str("id") == "POOL.RELIC.NORMAL" || r.Str("id") == "POOL.RELIC.BOSS");
            fullTables[SchemaTableNames.PoolDef].AddRange(pools);

            var fullOk = DataSchemaValidator.Validate(ToGameData(fullTables));
            Assert.IsTrue(fullOk.IsValid, string.Join(" | ", fullOk.Errors.Select(e => e.ToString())));

            // 2) 전체 카탈로그에서 보스 5층 eligibleFloors / PoolDef.eligibleFloors / 필수 테이블 누락 / 수량 불일치 / 깨진 참조 모두 fail-closed
            var badBossFloor = Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();
            badBossFloor[SchemaTableNames.RelicDef][8] = Row(("id", "RD17-B01"), ("displayName", "보스 유물 1"), ("kind", "Boss"), ("poolId", "POOL.RELIC.BOSS"), ("effectId", "EFF.CRYSTAL"), ("eligibleFloors", IntArr(1, 5)));
            Assert.IsFalse(DataSchemaValidator.Validate(ToGameData(badBossFloor)).IsValid);

            var missingTable = Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();
            missingTable.Remove(SchemaTableNames.CardDef);
            var missingTableRes = DataSchemaValidator.Validate(ToGameData(missingTable));
            Assert.IsFalse(missingTableRes.IsValid);
            Assert.IsTrue(missingTableRes.Errors.Any(e => e.ErrorKind == SchemaErrorKind.MissingTable));

            var badCount = Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();
            badCount[SchemaTableNames.RelicDef].RemoveAt(0);
            Assert.IsFalse(DataSchemaValidator.Validate(ToGameData(badCount)).IsValid);

            var brokenRef = Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();
            brokenRef[SchemaTableNames.RelicDef][0] = Row(("id", "RD17-N01"), ("displayName", "일반 유물 1"), ("kind", "Normal"), ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.DOES_NOT_EXIST"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualShieldGainAtLeastOne"));
            Assert.IsFalse(DataSchemaValidator.Validate(ToGameData(brokenRef)).IsValid);

            // 3) OfficialCatalogGate: 부재 시 Development=Absent / OfficialRequired=Failed; staging/부분 디렉터리는 절대 공식 카탈로그로 통과 불가
            string tempRoot = Path.Combine(Path.GetTempPath(), "dl-imp043a-gate-" + Guid.NewGuid().ToString("N"));
            try
            {
                string absentDir = Path.Combine(tempRoot, "OfficialCatalog");
                var devAbsent = OfficialCatalogGate.Validate(absentDir, OfficialCatalogGateMode.Development);
                Assert.IsTrue(devAbsent.IsSuccess);
                Assert.IsTrue(devAbsent.OfficialCatalogAbsent);

                var reqAbsent = OfficialCatalogGate.Validate(absentDir, OfficialCatalogGateMode.OfficialRequired);
                Assert.IsFalse(reqAbsent.IsSuccess);

                // staging 파일만 있는 디렉터리 또는 RelicDef.json만 있는 부분 카탈로그는 Development/OfficialRequired 모두 거부
                string partialDir = Path.Combine(tempRoot, "PartialOfficial");
                Directory.CreateDirectory(partialDir);
                File.WriteAllText(Path.Combine(partialDir, "RelicDef.json"), "{\"source\":\"relics.xlsx/RelicDef\",\"rows\":[]}\n");
                Assert.IsFalse(OfficialCatalogGate.Validate(partialDir, OfficialCatalogGateMode.Development).IsSuccess);
                Assert.IsFalse(OfficialCatalogGate.Validate(partialDir, OfficialCatalogGateMode.OfficialRequired).IsSuccess);
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        }

        // =========================================================================
        // 4. PM-CHECK-01~03 추가 계약 검증 (검증기 일치 · 17도메인 소유권 · 12종 의미 검증)
        // =========================================================================

        [Test]
        public void PmCheck01And02_ParityBetweenStagingAndFullValidator_And17DomainRowOwnershipCoverage()
        {
            // 1) PM-CHECK-01: 전체 DataSchemaValidator도 IncomingFlatReduction minFinalDamage 누락, ShopRefreshFree 비-Visit, N05/N06 Grant 오표기를 거부
            var badFullB01 = Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();
            badFullB01[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.RELIC.B01"), ("displayName", "묘지 열쇠 효과"), ("kind", "IncomingFlatReduction"), ("applicationMode", "ModifyDelta"), ("amount", 1.0)));
            Assert.IsFalse(DataSchemaValidator.Validate(ToGameData(badFullB01)).IsValid, "전체 검증에서도 IncomingFlatReduction은 minFinalDamage 필수");

            var badFullN05 = Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();
            badFullN05[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.RELIC.N05"), ("displayName", "철 파편 효과"), ("kind", "Shield"), ("applicationMode", "Grant"), ("amount", 1.0)));
            Assert.IsFalse(DataSchemaValidator.Validate(ToGameData(badFullN05)).IsValid, "전체 검증에서도 EFF.RELIC.N05는 ModifyDelta 필수");

            var badFullN08 = Imp039eCommonCurseCardDataContractTests.BuildValidOfficialFullCatalogRows();
            badFullN08[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.RELIC.N08"), ("displayName", "상점 인장 효과"), ("kind", "ShopRefreshFree"), ("amount", 0.0)));
            badFullN08[SchemaTableNames.RelicDef][7] = Row(("id", "RD17-N08"), ("displayName", "상점 인장"), ("kind", "Normal"), ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.RELIC.N08"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ShopRefreshExecuted"));
            Assert.IsFalse(DataSchemaValidator.Validate(ToGameData(badFullN08)).IsValid, "전체 검증에서도 ShopRefreshFree 유물은 Visit 한도 필수");

            // staging도 DataSchemaContentRules 금지 별칭(target) 및 effectIds를 동일하게 거부
            var reg = BuildOfficialRegistryFixture();
            var (rAlias, eAlias, pAlias) = BuildOfficial12RelicFixtureRows();
            rAlias[0] = Row(("id", "RD17-N01"), ("displayName", "뼈 부적"), ("kind", "Normal"), ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.RELIC.N01"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualShieldGainAtLeastOne"), ("eligibleFloors", IntArr(1, 2, 3, 4, 5)), ("target", "Ally"));
            var aliasRes = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = rAlias, [SchemaTableNames.EffectDef] = eAlias, [SchemaTableNames.PoolDef] = pAlias }) }, reg);
            Assert.IsFalse(aliasRes.IsValid);
            Assert.IsTrue(aliasRes.Errors.Any(e => e.Field == "target" && e.ErrorKind == SchemaErrorKind.ForbiddenField));

            // 2) PM-CHECK-02: MS-05 17개 콘텐츠 Issue 도메인 고유성 및 공유 테이블 행 단위 단일 소유권
            Assert.AreEqual(17, CatalogStagingValidator.DomainSpecs.Count);
            Assert.AreEqual(17, CatalogStagingValidator.DomainSpecs.Values.Select(s => s.IssueId).Distinct(StringComparer.Ordinal).Count());
            Assert.AreEqual("classes.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.CardDef, "RD15_C_NEC_SM01"));
            Assert.AreEqual("classes.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.CardDef, "RD15_C_COM_SS01"));
            Assert.AreEqual("cards-nec.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.CardDef, "RD15_C_NEC_NM01"));
            Assert.AreEqual("cards-common.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.CardDef, "CUR_001"));
            Assert.AreEqual("classes.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.EffectDef, "EFF.NEC.BLOOD_MARK"));
            Assert.AreEqual("cards-nec.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.EffectDef, "EFF.NEC.SK01"));
            Assert.AreEqual("cards-common.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.EffectDef, "EFF.CUR_001"));
            Assert.AreEqual("monsters-nec.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.AllyMonsterDef, "RD15_M_NEC_TK01"));
            Assert.AreEqual("monsters-common.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.AllyMonsterDef, "RD15_M_G01"));
            Assert.AreEqual("enemies.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.EnemyDef, "RD16-N11"));
            Assert.AreEqual("enemies.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.EnemyDef, "RD16-L1"));
            Assert.AreEqual("bosses.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.EnemyDef, "RD16-B1"));
            Assert.AreEqual("relics.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.RelicDef, "RD17-N05"));
            Assert.AreEqual("relics.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.EffectDef, "EFF.RELIC.B01"));
            Assert.AreEqual("relics.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.PoolDef, "POOL.RELIC.BOSS"));
        }

        [Test]
        public void PmCheck03_RelicSemanticValidation_RejectsWrongAmount_CrossLinkedEffect_WrongTrigger_WrongBossFloors_AndCrossChannelPool()
        {
            var reg = BuildOfficialRegistryFixture();

            // 1) N05 잘못된 효과량(amount=2) 거부
            var (r1, e1, p1) = BuildOfficial12RelicFixtureRows();
            e1[4] = Row(("id", "EFF.RELIC.N05"), ("displayName", "철 파편 효과"), ("kind", "Shield"), ("applicationMode", "ModifyDelta"), ("amount", 2.0), ("triggerEvent", "CardShieldGrant"), ("targetScope", "PlayerOrFirstEligibleAlly"), ("sourceFilter", "CardSkillOrSummonOnly"));
            var badAmt = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = r1, [SchemaTableNames.EffectDef] = e1, [SchemaTableNames.PoolDef] = p1 }) }, reg);
            Assert.IsFalse(badAmt.IsValid);
            Assert.IsTrue(badAmt.Errors.Any(e => e.RecordId == "EFF.RELIC.N05" && e.Field == "amount"));

            // 2) 유물↔EffectDef 1:1 대응 교차 오류(RD17-N01 -> EFF.RELIC.N02) 거부
            var (r2, e2, p2) = BuildOfficial12RelicFixtureRows();
            r2[0] = Row(("id", "RD17-N01"), ("displayName", "뼈 부적"), ("kind", "Normal"), ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.RELIC.N02"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualShieldGainAtLeastOne"), ("eligibleFloors", IntArr(1, 2, 3, 4, 5)));
            var badLink = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = r2, [SchemaTableNames.EffectDef] = e2, [SchemaTableNames.PoolDef] = p2 }) }, reg);
            Assert.IsFalse(badLink.IsValid);
            Assert.IsTrue(badLink.Errors.Any(e => e.RecordId == "RD17-N01" && e.Field == "effectId"));

            // 3) 잘못된 발동 조건(triggerEvent) 거부
            var (r3, e3, p3) = BuildOfficial12RelicFixtureRows();
            e3[8] = Row(("id", "EFF.RELIC.B01"), ("displayName", "묘지 열쇠 효과"), ("kind", "IncomingFlatReduction"), ("applicationMode", "ModifyDelta"), ("amount", 1.0), ("minFinalDamage", 1.0), ("triggerEvent", "WrongTrigger"), ("targetScope", "PlayerOrAllyIncomingHit"), ("sourceFilter", "EnemyFormulaHitOnly"));
            var badTrig = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = r3, [SchemaTableNames.EffectDef] = e3, [SchemaTableNames.PoolDef] = p3 }) }, reg);
            Assert.IsFalse(badTrig.IsValid);
            Assert.IsTrue(badTrig.Errors.Any(e => e.RecordId == "EFF.RELIC.B01" && e.Field == "triggerEvent"));

            // 4) 잘못된 보스 층별 자격(B02에 2층 포함 [1,2]) 거부
            var (r4, e4, p4) = BuildOfficial12RelicFixtureRows();
            r4[9] = Row(("id", "RD17-B02"), ("displayName", "해독 이끼"), ("kind", "Boss"), ("poolId", "POOL.RELIC.BOSS"), ("effectId", "EFF.RELIC.B02"), ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualPoisonReducedByOne"), ("eligibleFloors", IntArr(1, 2)));
            var badBossFl = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = r4, [SchemaTableNames.EffectDef] = e4, [SchemaTableNames.PoolDef] = p4 }) }, reg);
            Assert.IsFalse(badBossFl.IsValid);
            Assert.IsTrue(badBossFl.Errors.Any(e => e.RecordId == "RD17-B02" && e.Field == "eligibleFloors"));

            // 5) 일반·보스 풀 교차 참조(POOL.RELIC.BOSS에 RD17-N01 혼입) 거부
            var (r5, e5, p5) = BuildOfficial12RelicFixtureRows();
            p5[1] = Row(("id", "POOL.RELIC.BOSS"), ("displayName", "보스 유물 풀"), ("kind", "Relic"), ("entries", StrArr("RD17-B01", "RD17-B02", "RD17-B03", "RD17-B04", "RD17-N01")));
            var badPool = CatalogStagingValidator.Validate(new[] { new CatalogStagingDocument("relics.xlsx", new Dictionary<string, IReadOnlyList<DataRow>> { [SchemaTableNames.RelicDef] = r5, [SchemaTableNames.EffectDef] = e5, [SchemaTableNames.PoolDef] = p5 }) }, reg);
            Assert.IsFalse(badPool.IsValid);
            Assert.IsTrue(badPool.Errors.Any(e => e.Table == SchemaTableNames.PoolDef && e.RecordId == "POOL.RELIC.BOSS" && e.Field == "entries"));
        }

        private static GameData ToGameData(Dictionary<string, List<DataRow>> tables)
        {
            var sheets = DataSchemaValidationTests.Sheets(tables);
            return new GameData(sheets);
        }
    }
}
