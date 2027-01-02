using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// IMP-061A 공식 독립 전략 정책 ① — <c>BOT-TEMPO</c>.
    /// 즉시 적 처치, 선제 화력, 저비용 공격 전개, 공격 버프·취약, 템포 대표 덱 구성을 최우선으로 평가한다.
    /// 공격 우선이 명백한 즉사·강제 패배로 이어지지 않도록 합법성과 치명 위험을 함께 고려한다.
    /// </summary>
    public sealed class BotTempoPolicy : OfficialStrategyPolicyBase
    {
        public override string PolicyId => OfficialStrategyPolicyIds.Tempo;

        /// <summary>1.1: 공통 상점 비저주 카드 제거 합리성 반영 (IMP-064 BAL-05).</summary>
        public override string PolicyVersion => "1.1";

        public BotTempoPolicy(OfficialProductCatalog catalog = null) : base(catalog) { }

        protected override (long Score, int Tier) EvaluateCommand(
            OfficialSimState state,
            OfficialBattleObservation obs,
            IReadOnlyList<OfficialSimCommand> legalCommands,
            OfficialSimCommand cmd)
        {
            // 포기는 유일한 합법 명령일 때만 선택한다.
            if (cmd.Kind == OfficialSimCommandKind.Forfeit)
                return (-1_000_000L, -100);

            switch (state.Phase)
            {
                case OfficialSimPhase.Map:
                    return cmd.Kind == OfficialSimCommandKind.EnterNode ? (1000L, 10) : (0L, 0);

                case OfficialSimPhase.BattleChoice:
                    return EvaluateDiscardChoice(state, obs, cmd);

                case OfficialSimPhase.Battle:
                    return EvaluateBattleCommand(state, obs, cmd);

                case OfficialSimPhase.BattleReward:
                case OfficialSimPhase.EventSpecialBattleReward:
                    return EvaluateRewardCommand(state, cmd);

                case OfficialSimPhase.Shop:
                    return EvaluateShopCommand(state, cmd);

                case OfficialSimPhase.Rest:
                    return EvaluateRestCommand(state, cmd);

                case OfficialSimPhase.Event:
                    return EvaluateEventCommand(state, cmd);

                case OfficialSimPhase.EventCardChoice:
                    return EvaluateEventCardChoice(state, cmd);

                case OfficialSimPhase.EventIntermediateChoice:
                    // 어둠의 내기 성공 중간 선택: 0=회복 16, 1=골드 +20G. 템포는 HP 충분 시 골드(+20G) 우선.
                    if (cmd.Kind == OfficialSimCommandKind.EventIntermediateChoice)
                    {
                        bool lowHp = state.MaxHp > 0 && state.Hp * 100 < state.MaxHp * 55;
                        if (cmd.ChoiceIndex == 1) return (lowHp ? 400L : 900L, 10);
                        if (cmd.ChoiceIndex == 0) return (lowHp ? 900L : 400L, 9);
                    }
                    return (100L, 1);

                case OfficialSimPhase.EventLethalConfirm:
                    // 명백한 자해 패배 회피
                    return cmd.Kind == OfficialSimCommandKind.EventCancelLethal ? (1000L, 10) : (-500_000L, -50);

                default:
                    return cmd.Kind == OfficialSimCommandKind.CompleteNode ? (1000L, 10) : (0L, 0);
            }
        }

        private (long Score, int Tier) EvaluateBattleCommand(
            OfficialSimState state,
            OfficialBattleObservation obs,
            OfficialSimCommand cmd)
        {
            if (obs == null)
                return cmd.Kind == OfficialSimCommandKind.EndTurn ? (10L, 0) : (0L, 0);

            switch (cmd.Kind)
            {
                case OfficialSimCommandKind.EndTurn:
                    return (0L, 0);

                case OfficialSimCommandKind.AutoAttackStep:
                case OfficialSimCommandKind.AutoAttackAll:
                    // 개별 공격 대상 선택(처치 우선)을 선호하므로 자동 공격은 개별 공격보다 낮은 보조 점수로 둔다.
                    return (120L, 1);

                case OfficialSimCommandKind.Attack:
                    return EvaluateAttack(obs, cmd);

                case OfficialSimCommandKind.PlayCard:
                    return EvaluatePlayCard(state, obs, cmd);

                default:
                    return (10L, 0);
            }
        }

        private (long Score, int Tier) EvaluateAttack(OfficialBattleObservation obs, OfficialSimCommand cmd)
        {
            if (!obs.AlliesById.TryGetValue(cmd.AttackerUnitId ?? string.Empty, out var attacker)
                || !obs.EnemiesById.TryGetValue(cmd.TargetUnitId ?? string.Empty, out var target))
            {
                return (200L, 2);
            }

            int dmg = OfficialBattleObservation.EstimateAttackDamage(attacker, target);
            int targetEffHp = OfficialBattleObservation.EffectiveHp(target);
            bool lethal = dmg >= targetEffHp;
            int enemyThreat = OfficialBattleObservation.EstimateEnemyVisibleThreat(target);
            int counter = lethal ? 0 : OfficialBattleObservation.EstimateCounterDamage(target, attacker);
            bool attackerDies = !lethal && counter >= OfficialBattleObservation.EffectiveHp(attacker);

            long score = 700L + dmg * 65L;
            if (lethal)
            {
                // 즉시 처치는 템포 정책의 최우선 가치. 과잉 피해(overkill)가 적은 깔끔한 마무리를 우대한다.
                int overkill = Math.Max(0, dmg - targetEffHp);
                score += 1800L + enemyThreat * 35L - overkill * 18L;
            }
            else
            {
                // 비처치 시에는 고위협·저체력 적 집중 화력으로 다음 공격 처치 각을 만든다.
                score += enemyThreat * 18L + Math.Max(0, 40 - targetEffHp) * 10L;
                if (attackerDies)
                {
                    // 아군 즉사 교환은 가치가 클 때만 허용하고 저효율 자멸은 감점.
                    score -= attacker.Atk >= 5 ? 320L : 140L;
                }
            }

            // 취약 대상 공격 보너스
            if (OfficialBattleObservation.HasStatus(target, "VULN"))
                score += 160L;

            return (score, lethal ? 9 : 6);
        }

        private (long Score, int Tier) EvaluatePlayCard(
            OfficialSimState state,
            OfficialBattleObservation obs,
            OfficialSimCommand cmd)
        {
            var info = Knowledge.GetCard(cmd.CardId);
            if (info == null) return (100L, 2);
            if (info.IsCurse) return (-500L, -10);

            int cost = ResolveHandCost(obs, cmd, info);
            int denom = Math.Max(1, cost);
            var eff = info.Effects;
            long score = 200L;

            // 1. 자원 확보(CrystalGain) 및 저비용 드로우: 후속 템포 전개를 위해 최우선
            if (eff.GainsCrystal)
                score += 1450L - cost * 150L;

            // 2. 몬스터 소환: 비용 대비 공격력(ATK/Cost)과 즉시 공격 압박력을 최우선 평가
            if (info.Type == CardType.Monster)
            {
                long atkEfficiency = (info.Atk * 260L) / denom;
                long bodyValue = (info.Hp * 22L + info.Def * 40L) / denom;
                score = 820L + atkEfficiency + bodyValue;
                if (cost <= 1 && info.Atk >= 3) score += 260L; // 저비용 빠른 전개 보너스
                if (info.IsTopCard) score += 320L;
                if (obs.LivingAllies.Count == 0) score += 450L; // 빈 전장 최우선 전개
                if (info.MonsterTraits.DealsDamage) score += 280L;
                if (info.MonsterTraits.GrantsAtkBuff || info.MonsterTraits.GrantsExtraAttack) score += 260L;
                // 선택 희생 몬스터는 공짜 소환을 선호하고 강제/고비용 아군 손실은 감점
                if (cmd.CardInputType == CardInputType.OptionalSacrifice && cmd.PickKeys.Count > 0)
                    score += EvaluateTempoSacrificeDelta(obs, cmd);
                return (score, 7);
            }

            // 3. 즉시 피해 스킬: 처치 가능 시 최우선
            if (eff.DealsDamage)
            {
                int estDmg = eff.DamageAmount;
                bool lethal = false;
                int targetThreat = 0;
                if (eff.IsAreaDamage)
                {
                    int totalEffDmg = 0;
                    int kills = 0;
                    foreach (var enemy in obs.VisibleEnemies)
                    {
                        int d = Math.Max(1, estDmg - enemy.Def);
                        totalEffDmg += d;
                        if (d >= OfficialBattleObservation.EffectiveHp(enemy)) kills++;
                    }
                    score = 950L + totalEffDmg * 75L + kills * 1400L - cost * 90L;
                    lethal = kills > 0;
                }
                else
                {
                    var target = ResolveEnemyPick(obs, cmd);
                    if (target != null)
                    {
                        int d = Math.Max(1, estDmg - target.Def);
                        if (OfficialBattleObservation.HasStatus(target, "VULN")) d = (int)Math.Floor(d * 1.5);
                        int effHp = OfficialBattleObservation.EffectiveHp(target);
                        lethal = d >= effHp;
                        targetThreat = OfficialBattleObservation.EstimateEnemyVisibleThreat(target);
                        score = 880L + (d * 170L) / denom + targetThreat * 20L;
                        if (lethal) score += 1700L + targetThreat * 30L - Math.Max(0, d - effHp) * 15L;
                    }
                    else
                    {
                        score = 780L + (estDmg * 140L) / denom;
                    }
                }
                if (eff.AppliesBurn || eff.AppliesPoison) score += 180L;
                return (score, lethal ? 10 : 8);
            }

            // 4. 취약(Vulnerable) / 공격력 버프 / 추가 공격: 공격 가능한 아군이 있을 때 선제 사용
            int readyAttackers = obs.LivingAllies.Count(a => a.AttacksLeft > 0);
            if (eff.AppliesVulnerable)
            {
                var target = ResolveEnemyPick(obs, cmd);
                int threat = target != null ? OfficialBattleObservation.EstimateEnemyVisibleThreat(target) : 6;
                score = 900L + readyAttackers * 260L + threat * 25L - cost * 80L;
                if (target != null && OfficialBattleObservation.HasStatus(target, "VULN")) score -= 300L;
                return (score, 8);
            }

            if (eff.GrantsAtkBuff || eff.GrantsExtraAttack)
            {
                var ally = ResolveAllyPick(obs, cmd);
                bool canAttackNow = ally != null ? ally.AttacksLeft > 0 : readyAttackers > 0;
                score = canAttackNow
                    ? 1050L + (ally != null ? ally.Atk * 55L : readyAttackers * 120L) - cost * 70L
                    : 260L;
                if (eff.GrantsExtraAttack && ally != null) score += ally.Atk * 90L;
                return (score, canAttackNow ? 8 : 3);
            }

            // 5. 공격형 함정 (피해/독/드로우 함정 우선)
            if (info.IsTrap)
            {
                score = 620L + eff.DamageAmount * 55L - cost * 90L;
                if (eff.AppliesPoison || eff.DrawsCards) score += 180L;
                if (eff.GrantsShield && !eff.DealsDamage) score -= 240L;
                return (score, 5);
            }

            // 6. 드로우 / 토큰 생성 / 화상·독 지속 피해
            if (eff.DrawsCards && obs.Battle.Crystal >= cost + 1)
                return (740L - cost * 90L, 6);
            if (info.CreatesToken && obs.EmptyAllySlots > 0)
                return (760L + obs.EmptyAllySlots * 60L - cost * 90L, 6);
            if (eff.AppliesBurn || eff.AppliesPoison)
            {
                var target = ResolveEnemyPick(obs, cmd);
                int hpBonus = target != null ? Math.Min(30, target.Hp) * 14 : 120;
                return (680L + hpBonus - cost * 80L, 5);
            }

            // 7. 클래스 기믹(원소 부여 Fire/Wind 우선, 융합 공격력 상승, 부활 고ATK 우선)
            if (info.IsElementImbue)
            {
                string elem = cmd.PickKeys.Count >= 2 ? cmd.PickKeys[1] : string.Empty;
                score = 640L;
                if (string.Equals(elem, "Fire", StringComparison.Ordinal)) score += 260L;
                else if (string.Equals(elem, "Wind", StringComparison.Ordinal)) score += 210L;
                return (score, 5);
            }
            if (info.IsFusion && cmd.PickKeys.Count >= 1)
            {
                var recipe = Knowledge.GetRecipe(cmd.PickKeys[0]);
                int resAtk = recipe?.ResultMonster?.Atk ?? 6;
                return (700L + resAtk * 60L - cost * 80L, 5);
            }
            if (info.IsRevive && cmd.PickKeys.Count >= 1)
            {
                int instId = ParseInstanceId(cmd.PickKeys[0]);
                var revCard = Knowledge.GetCard(LookupCardIdByInstance(state, instId));
                int revAtk = revCard?.Atk ?? 4;
                return (720L + revAtk * 95L - cost * 90L, 6);
            }
            if (info.IsSacrifice)
            {
                long delta = EvaluateTempoSacrificeDelta(obs, cmd);
                return (520L + delta - cost * 70L, 4);
            }

            // 8. 순수 방어/회복/약화: 명백한 치명 위험 시에만 높게 평가하고 평시에는 템포 우선
            if (eff.GrantsShield || eff.GrantsHeal || eff.GrantsDefBuff || eff.AppliesBind || eff.AppliesStun || eff.AppliesWeak)
            {
                bool urgent = obs.PlayerInLethalDanger || obs.AnyExecuteRisk;
                score = urgent ? 920L + eff.ShieldAmount * 45L + eff.HealAmount * 45L : 140L + eff.ShieldAmount * 12L;
                if (eff.AppliesBind || eff.AppliesStun) score += urgent ? 240L : 80L;
                return (score, urgent ? 7 : 2);
            }

            return (220L - cost * 40L, 2);
        }

        private long EvaluateTempoSacrificeDelta(OfficialBattleObservation obs, OfficialSimCommand cmd)
        {
            long bonus = 0;
            foreach (string pk in cmd.PickKeys)
            {
                if (!obs.AlliesById.TryGetValue(pk, out var ally)) continue;
                var mInfo = Knowledge.GetMonster(ally.DataId);
                if (mInfo != null && mInfo.IsToken) bonus += 160L;
                else if (ally.Hp <= 3 && ally.Atk <= 3) bonus += 60L;
                else bonus -= ally.Atk * 90L + ally.Hp * 15L;
            }
            return bonus;
        }

        private (long Score, int Tier) EvaluateRestCommand(OfficialSimState state, OfficialSimCommand cmd)
        {
            if (cmd.Kind == OfficialSimCommandKind.CompleteNode) return (2000L, 10);

            bool dangerHp = state.MaxHp > 0 && state.Hp * 100 < state.MaxHp * 55;
            bool preBossLow = state.Node == 8 && state.MaxHp > 0 && state.Hp * 100 < state.MaxHp * 65;

            switch (cmd.Kind)
            {
                case OfficialSimCommandKind.RestHeal:
                    return (dangerHp || preBossLow) ? (1200L, 9) : (350L, 3);

                case OfficialSimCommandKind.RestAcquireBuff:
                    if (string.Equals(cmd.TargetId, NodeBuffIds.AllyAtk, StringComparison.Ordinal))
                        return (1050L, 8); // 템포 최우선 버프: 아군 ATK +1
                    if (string.Equals(cmd.TargetId, NodeBuffIds.FirstCrystal, StringComparison.Ordinal))
                        return (900L, 7);
                    return (500L, 4);

                case OfficialSimCommandKind.RestPurifyDebuff:
                    return (dangerHp ? 450L : 780L, 6);

                default:
                    return (100L, 1);
            }
        }

        private (long Score, int Tier) EvaluateRewardCommand(OfficialSimState state, OfficialSimCommand cmd)
        {
            if (cmd.Kind == OfficialSimCommandKind.ConfirmRewardCard || cmd.Kind == OfficialSimCommandKind.ConfirmSpecialRewardCard)
            {
                long val = ScoreCardForTempoDeck(state, cmd.CardId);
                return (val, 8);
            }
            if (cmd.Kind == OfficialSimCommandKind.SkipRewardCard || cmd.Kind == OfficialSimCommandKind.SkipSpecialRewardCard)
            {
                // 덱이 충분히 크면 저효율 방어 카드를 건너뛰어 공격 드로우 밀도를 유지한다.
                long skipScore = state.Deck.Count >= 18 ? 520L : 320L;
                return (skipScore, 4);
            }
            return (100L, 1);
        }

        private (long Score, int Tier) EvaluateEventCardChoice(OfficialSimState state, OfficialSimCommand cmd)
        {
            if (cmd.Kind == OfficialSimCommandKind.EventChooseCard)
                return (ScoreCardForTempoDeck(state, cmd.CardId), 8);
            if (cmd.Kind == OfficialSimCommandKind.EventSkipCard)
                return (state.Deck.Count >= 18 ? 520L : 320L, 4);
            return (100L, 1);
        }

        private long ScoreCardForTempoDeck(OfficialSimState state, string cardId)
        {
            var info = Knowledge.GetCard(cardId);
            if (info == null || info.IsCurse) return -500L;

            int denom = Math.Max(1, info.Cost);
            long score = 350L;
            if (info.IsTopCard) score += 750L;

            if (info.Type == CardType.Monster)
            {
                score += (info.Atk * 210L + info.Hp * 18L) / denom;
                if (info.Cost <= 1 && info.Atk >= 3) score += 220L;
                if (info.DefensiveTaunt && info.Atk <= 2) score -= 120L;
            }
            else
            {
                var eff = info.Effects;
                if (eff.DealsDamage) score += (eff.DamageAmount * 150L) / denom + (eff.IsAreaDamage ? 180L : 0L);
                if (eff.GrantsAtkBuff || eff.GrantsExtraAttack || eff.AppliesVulnerable) score += 320L;
                if (eff.GainsCrystal || eff.DrawsCards) score += 280L;
                if (eff.CreatesToken) score += 160L;
                if (info.IsTrap && eff.DealsDamage) score += 200L;
                if ((eff.GrantsShield || eff.GrantsHeal || eff.GrantsDefBuff) && !eff.DealsDamage && !eff.GrantsAtkBuff)
                    score -= 80L;
            }

            // 동일 카드 과다 중복 억제
            int copies = CountCardInDeck(state, cardId);
            score -= copies * 60L;
            return score;
        }

        private (long Score, int Tier) EvaluateShopCommand(OfficialSimState state, OfficialSimCommand cmd)
        {
            if (cmd.Kind == OfficialSimCommandKind.ShopCancelLethalRemove) return (1000L, 10);
            if (cmd.Kind == OfficialSimCommandKind.ShopConfirmLethalRemove) return (-500_000L, -50);
            if (cmd.Kind == OfficialSimCommandKind.ShopLeave) return (350L, 3);
            if (cmd.Kind == OfficialSimCommandKind.ShopRefresh) return (480L, 5);

            if (cmd.Kind == OfficialSimCommandKind.ShopRemoveCard && state.Deck.Count > 1)
            {
                var info = Knowledge.GetCard(cmd.CardId);
                if (info != null && info.IsCurse) return (1100L, 9);
                return EvaluateNonCurseShopRemoval(state, cmd, ScoreCardForTempoDeck);
            }

            if (cmd.Kind == OfficialSimCommandKind.ShopBuyOffer && state.Shop != null)
            {
                var offer = state.Shop.Offers.FirstOrDefault(o => string.Equals(o.OfferId, cmd.TargetId, StringComparison.Ordinal));
                if (offer != null)
                {
                    if (offer.Kind == OfficialShopItemKind.Relic) return (1000L, 8);
                    if (offer.Kind == OfficialShopItemKind.NodeBuff)
                    {
                        if (string.Equals(offer.DefinitionId, NodeBuffIds.AllyAtk, StringComparison.Ordinal)) return (950L, 8);
                        if (string.Equals(offer.DefinitionId, NodeBuffIds.FirstCrystal, StringComparison.Ordinal)) return (780L, 6);
                        return (300L, 2);
                    }
                    if (offer.Kind == OfficialShopItemKind.Card)
                    {
                        long val = ScoreCardForTempoDeck(state, offer.DefinitionId);
                        return (val >= 700L ? val : 250L, 5);
                    }
                }
            }
            return (100L, 1);
        }

        private (long Score, int Tier) EvaluateEventCommand(OfficialSimState state, OfficialSimCommand cmd)
        {
            if (cmd.Kind == OfficialSimCommandKind.CompleteNode) return (2000L, 10);
            if (cmd.Kind != OfficialSimCommandKind.EventSelectOption) return (100L, 1);

            string evId = state.Event?.EventId ?? string.Empty;
            int opt = cmd.ChoiceIndex ?? 3;
            bool safeHp = state.MaxHp > 0 && state.Hp * 100 >= state.MaxHp * 60;

            switch (evId)
            {
                case "EVT_WANDER_MERCHANT":
                    if (opt == 1) return (880L, 8); // 20G -> 클래스 카드 3택1
                    if (opt == 2 && safeHp && state.Hp > 12) return (650L, 6);
                    return (400L, 4);

                case "EVT_BLOOD_ALTAR":
                    if (opt == 1 && safeHp && state.Hp > 20) return (760L, 7);
                    if (opt == 2 && cmd.RemoveCardInstanceId.HasValue && state.Deck.Count > 1)
                    {
                        var rm = Knowledge.GetCard(cmd.CardId);
                        return (rm != null && rm.IsCurse ? 1050L : 520L, 6);
                    }
                    return (450L, 4);

                case "EVT_SOUL_PRISON":
                    if (opt == 1 && safeHp) return (850L, 8); // 카드/전투 보상 추구
                    if (opt == 2 && !safeHp) return (880L, 8);
                    return (420L, 4);

                case "EVT_CURSED_CHEST":
                    if (opt == 2) return (820L, 7); // 확정 +20G
                    if (opt == 1 && safeHp) return (740L, 6);
                    return (400L, 4);

                case "EVT_FORGOTTEN_SHRINE":
                    if (opt == 2 && cmd.RemoveCardInstanceId.HasValue && state.Deck.Count > 1)
                    {
                        var rm = Knowledge.GetCard(cmd.CardId);
                        if (rm != null && rm.IsCurse) return (1100L, 9);
                        return (safeHp ? 700L : 400L, 6);
                    }
                    if (opt == 1 && !safeHp) return (820L, 7);
                    return (420L, 4);

                case "EVT_DEVIL_PACT":
                    if (opt == 1 && safeHp && state.MaxHp >= 50) return (740L, 7);
                    return (opt == 3 ? 620L : 300L, 5);

                default:
                    return (opt == 3 ? 600L : 450L, 5);
            }
        }

        private (long Score, int Tier) EvaluateDiscardChoice(OfficialSimState state, OfficialBattleObservation obs, OfficialSimCommand cmd)
        {
            if (cmd.Kind != OfficialSimCommandKind.ResolveDiscard) return (0L, 0);
            var info = Knowledge.GetCard(cmd.CardId);
            if (info == null) return (100L, 1);
            if (info.IsCurse) return (2000L, 10);
            // 템포 정책은 방어 전용·고비용 카드를 먼저 버리고 즉각 공격 카드를 보존한다.
            long keepValue = ScoreCardForTempoDeck(state, cmd.CardId);
            return (1500L - keepValue, 5);
        }

        private static OfficialSimSlotView ResolveEnemyPick(OfficialBattleObservation obs, OfficialSimCommand cmd)
        {
            foreach (string pk in cmd.PickKeys)
            {
                if (obs.EnemiesById.TryGetValue(pk, out var enemy)) return enemy;
            }
            return null;
        }

        private static OfficialSimSlotView ResolveAllyPick(OfficialBattleObservation obs, OfficialSimCommand cmd)
        {
            foreach (string pk in cmd.PickKeys)
            {
                if (obs.AlliesById.TryGetValue(pk, out var ally)) return ally;
            }
            return null;
        }
    }
}
