using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// IMP-061A 공식 독립 전략 정책 ② — <c>BOT-SURVIVE</c> (흡수 승계: #252 IMP-061B).
    /// 플레이어 및 아군 생존, 공개된 적 피해 위험 경감, Shield·합법 회복·도발·약화/속박·상태이상 정화,
    /// 그리고 휴식 3기능(플레이어 회복, 공통 버프 후보 중 하나 획득, 층 지속형 디버프 정화)을 최우선으로 평가한다.
    /// </summary>
    public sealed class BotSurvivePolicy : OfficialStrategyPolicyBase
    {
        public override string PolicyId => OfficialStrategyPolicyIds.Survive;

        public BotSurvivePolicy(OfficialProductCatalog catalog = null) : base(catalog) { }

        /// <summary>1.2: 공통 상점 비저주 카드 제거 합리성 반영 (IMP-064 BAL-05).</summary>
        public override string PolicyVersion => "1.2";

        protected override (long Score, int Tier) EvaluateCommand(
            OfficialSimState state,
            OfficialBattleObservation obs,
            IReadOnlyList<OfficialSimCommand> legalCommands,
            OfficialSimCommand cmd)
        {
            if (cmd.Kind == OfficialSimCommandKind.Forfeit)
                return (-1_000_000L, -100);

            switch (state.Phase)
            {
                case OfficialSimPhase.Map:
                    return cmd.Kind == OfficialSimCommandKind.EnterNode ? (1000L, 10) : (0L, 0);

                case OfficialSimPhase.BattleChoice:
                    return EvaluateDiscardChoice(state, cmd);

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
                    // 어둠의 내기 성공 중간 선택: 0=회복 16, 1=골드 +20G. 생존 정책은 결손 HP가 있으면 회복(0) 최우선.
                    if (cmd.Kind == OfficialSimCommandKind.EventIntermediateChoice)
                    {
                        bool needsHeal = state.Hp < state.MaxHp;
                        if (cmd.ChoiceIndex == 0) return (needsHeal ? 1050L : 400L, 10);
                        if (cmd.ChoiceIndex == 1) return (needsHeal ? 400L : 950L, 8);
                    }
                    return (100L, 1);

                case OfficialSimPhase.EventLethalConfirm:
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
                    return (CapByOwnAttacks(obs, cmd, 100L, (a, t, hp) => EvaluateAttack(a, t, hp).Score), 1);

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
                return (180L, 2);
            }
            return EvaluateAttack(attacker, target, OfficialBattleObservation.EffectiveHp(attacker));
        }

        private static (long Score, int Tier) EvaluateAttack(OfficialSimSlotView attacker, OfficialSimSlotView target, int attackerEffHp)
        {
            int dmg = OfficialBattleObservation.EstimateAttackDamage(attacker, target);
            int targetEffHp = OfficialBattleObservation.EffectiveHp(target);
            bool lethal = dmg >= targetEffHp;
            int enemyThreat = OfficialBattleObservation.EstimateEnemyVisibleThreat(target);
            int counter = lethal ? 0 : OfficialBattleObservation.EstimateCounterDamage(target, attacker);
            bool attackerDies = !lethal && counter >= attackerEffHp;

            // 생존 정책: 위험 적(처형 예고·다회공격·고피해)을 제거하면 피해가 0이 되므로 높게 평가하되,
            // 불필요한 아군 손실(반격 사망)은 강하게 회피한다.
            long score = 480L + enemyThreat * 28L + dmg * 35L;
            if (lethal)
            {
                score += 1450L + enemyThreat * 55L;
            }
            else
            {
                score -= counter * 42L;
                if (attackerDies)
                {
                    // 아군이 반격으로 죽는 비처치 공격은 턴 종료보다 낮거나 매우 보수적으로 평가한다.
                    score -= 750L;
                }
            }

            if (target.IntentInfo != null && target.IntentInfo.ExecuteRisk)
                score += lethal ? 600L : 220L;

            return (score, lethal ? 8 : 4);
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
            bool underThreat = obs.TotalVisibleEnemyThreat > 0 || obs.DirectPlayerThreat > 0 || obs.AnyExecuteRisk;

            // 1. 합법 회복 카드 (실제 결손 HP가 있는 아군 또는 처형 위험 아군 구출 최우선; 불법 회복은 열거되지 않음)
            if (eff.GrantsHeal)
            {
                var ally = ResolveAllyPick(obs, cmd);
                int missing = ally != null ? Math.Max(0, ally.MaxHp - ally.Hp) : obs.TotalAllyHpDeficit;
                int actualHeal = Math.Min(eff.HealAmount, missing);
                bool preventsExecute = ally != null && obs.AnyExecuteRisk && (2 * ally.Hp <= ally.MaxHp) && (2 * (ally.Hp + actualHeal) > ally.MaxHp);
                if (actualHeal > 0)
                {
                    long s = 1480L + (actualHeal * 160L) / denom + (preventsExecute ? 700L : 0L);
                    return (s, 10);
                }
                // 만피 Shield 전환형(예: 신성한 빛)인 경우 방어 가치로 평가
                if (eff.GrantsShield && underThreat)
                    return (1100L + (eff.ShieldAmount * 110L) / denom, 8);
                return (120L, 1);
            }

            // 2. 방어(Shield) / DEF 버프 / 약화(Weak) / 속박(Bind) / 기절(Stun): 생존 정책의 핵심 우선순위
            if (eff.GrantsShield || eff.GrantsDefBuff)
            {
                long shieldGain = eff.IsAllAllyShield
                    ? eff.ShieldAmount * Math.Max(1, obs.LivingAllies.Count)
                    : eff.ShieldAmount;
                var ally = ResolveAllyPick(obs, cmd);
                int allyThreat = ally != null ? obs.IncomingThreatToAlly(ally.UnitId) : obs.TotalVisibleEnemyThreat;
                long baseVal = underThreat ? 1280L : 460L;
                long s = baseVal + (shieldGain * 145L) / denom + Math.Min(allyThreat, 20) * 45L;
                if (eff.GrantsDefBuff) s += (underThreat ? 420L : 180L);
                if (eff.AppliesBind || eff.AppliesStun) s += 460L;
                if (ally != null && ally.Hp * 2 <= ally.MaxHp) s += 260L;
                return (s, underThreat ? 9 : 5);
            }

            if (eff.AppliesBind || eff.AppliesStun || eff.AppliesWeak)
            {
                var target = ResolveEnemyPick(obs, cmd);
                int targetThreat = target != null ? OfficialBattleObservation.EstimateEnemyVisibleThreat(target) : obs.TotalVisibleEnemyThreat;
                bool alreadyControlled = target != null && (OfficialBattleObservation.HasStatus(target, "BIND") || OfficialBattleObservation.HasStatus(target, "STUN"));
                long s = 1180L + targetThreat * 55L - cost * 70L;
                if (eff.AppliesBind || eff.AppliesStun) s += alreadyControlled ? -450L : 320L;
                if (eff.AppliesWeak && target != null && OfficialBattleObservation.HasStatus(target, "WEAK")) s -= 260L;
                return (s, 9);
            }

            // 3. 상태이상 정화 (Poison / Burn 제거)
            if (eff.RemovesStatus)
            {
                var ally = ResolveAllyPick(obs, cmd);
                int debuffStacks = ally != null
                    ? OfficialBattleObservation.StatusAmount(ally, "POISON") + OfficialBattleObservation.StatusAmount(ally, "BURN")
                    : 0;
                return (debuffStacks > 0 ? 1150L + debuffStacks * 120L : 140L, debuffStacks > 0 ? 8 : 1);
            }

            // 4. 몬스터 소환: 방어형 도발(DefensiveTaunt) + 고HP + 고DEF 탱커 최우선 (플레이어 피격 차단!)
            if (info.Type == CardType.Monster)
            {
                long durability = (info.Hp * 85L + info.Def * 260L + info.Atk * 55L) / denom;
                long s = 760L + durability;
                if (info.DefensiveTaunt) s += 540L;
                if (obs.LivingAllies.Count == 0 && obs.DirectPlayerThreat > 0) s += 680L; // 빈 전장 방어벽 긴급 배치
                if (info.MonsterTraits.GrantsShield || info.MonsterTraits.GrantsHeal) s += 320L;
                if (info.IsTopCard) s += 240L;
                // 선택 희생은 생존 정책에서 기본적으로 아군 보존 우선
                if (cmd.CardInputType == CardInputType.OptionalSacrifice && cmd.PickKeys.Count > 0)
                    s -= 420L;
                return (s, info.DefensiveTaunt ? 8 : 6);
            }

            // 5. 방어형 함정(Shield / Weak) 우선, 공격형 함정은 보조
            if (info.IsTrap)
            {
                long s = 540L - cost * 70L;
                if (eff.GrantsShield || eff.AppliesWeak) s += 520L + eff.ShieldAmount * 45L;
                else if (eff.DealsDamage) s += 160L + eff.DamageAmount * 20L;
                return (s, eff.GrantsShield || eff.AppliesWeak ? 7 : 4);
            }

            // 6. 위험 적 제거용 피해 스킬
            if (eff.DealsDamage)
            {
                var target = ResolveEnemyPick(obs, cmd);
                int targetThreat = target != null ? OfficialBattleObservation.EstimateEnemyVisibleThreat(target) : 0;
                int estDmg = target != null ? Math.Max(1, eff.DamageAmount - target.Def) : eff.DamageAmount;
                bool lethal = target != null && estDmg >= OfficialBattleObservation.EffectiveHp(target);
                long s = 520L + (estDmg * 80L) / denom + targetThreat * 25L;
                if (lethal) s += 1100L + targetThreat * 40L;
                return (s, lethal ? 8 : 5);
            }

            // 7. 원소 부여(물 Shield +4 / 땅 DEF +1 우선)
            if (info.IsElementImbue)
            {
                string elem = cmd.PickKeys.Count >= 2 ? cmd.PickKeys[1] : string.Empty;
                long s = 680L;
                if (string.Equals(elem, "Water", StringComparison.Ordinal)) s += 380L;
                else if (string.Equals(elem, "Earth", StringComparison.Ordinal)) s += 340L;
                else if (string.Equals(elem, "Wind", StringComparison.Ordinal)) s += 160L;
                return (s, 6);
            }

            // 8. 부활(방어/고HP 아군 복구) / 토큰 벽 생성 / 자원 확보
            if (info.IsRevive && cmd.PickKeys.Count >= 1)
            {
                int instId = ParseInstanceId(cmd.PickKeys[0]);
                var revCard = Knowledge.GetCard(LookupCardIdByInstance(state, instId));
                long body = revCard != null ? revCard.Hp * 50L + revCard.Def * 150L + (revCard.DefensiveTaunt ? 300L : 0L) : 300L;
                return (740L + body - cost * 70L, 6);
            }
            if (info.CreatesToken && obs.EmptyAllySlots > 0)
                return (720L + obs.EmptyAllySlots * 70L - cost * 60L, 6);
            if (eff.GainsCrystal)
                return (660L - cost * 90L, 5);
            if (eff.DrawsCards && obs.Battle.Crystal >= cost + 1)
                return (560L - cost * 70L, 4);
            if (info.IsSacrifice)
                return (180L, 1); // 생존 정책은 불필요한 아군 희생을 보수적으로 평가

            return (240L - cost * 40L, 2);
        }

        /// <summary>
        /// 공식 휴식 3기능(RD-11 §5: 플레이어 회복, 공통 버프 후보 중 하나 획득, 층 지속형 디버프 정화) 평가.
        /// 합법적으로 열거된 후보만 평가하며, 현재 HP·결손량·보스 직전 여부·층 디버프 유무에 따라 생존 우선순위를 결정한다.
        /// </summary>
        private (long Score, int Tier) EvaluateRestCommand(OfficialSimState state, OfficialSimCommand cmd)
        {
            if (cmd.Kind == OfficialSimCommandKind.CompleteNode) return (2000L, 10);

            int hp = state.Hp;
            int maxHp = Math.Max(1, state.MaxHp);
            int deficit = Math.Max(0, maxHp - hp);
            int healActual = state.Rest?.HealActual ?? 0;
            bool hasFloorDebuff = state.Rest != null && state.Rest.PurifiableDebuffSequences.Count > 0;
            bool criticalHp = hp * 100 < maxHp * 65;
            bool meaningfulDeficit = healActual >= 12 || (state.Node == 8 && deficit >= 8) || hp * 100 < maxHp * 85;

            switch (cmd.Kind)
            {
                case OfficialSimCommandKind.RestHeal:
                    // 기능 ① 플레이어 회복: 최대 HP 도달·요청량 0 시 Core가 비활성화하므로 합법 후보일 때만 평가.
                    if (criticalHp) return (1800L + healActual * 20L, 10);
                    if (meaningfulDeficit) return (hasFloorDebuff ? 1250L : 1500L + healActual * 15L, 9);
                    return (600L + healActual * 10L, 5);

                case OfficialSimCommandKind.RestPurifyDebuff:
                    // 기능 ③ 층 지속형 디버프 정화 (예: FD.CRUSADE_PRESSURE):
                    // 위급 HP가 아니거나(HP ≥ 65%) 회복이 비활성(만피)일 때 최우선으로 정화한다.
                    if (!criticalHp && (state.Rest == null || !state.Rest.CanHeal || hp * 100 >= maxHp * 70))
                        return (1600L, 10);
                    return (1100L, 8);

                case OfficialSimCommandKind.RestAcquireBuff:
                    // 기능 ② 공통 버프 후보 중 하나 획득: 생존 정책은 NB.PLAYER_SHIELD(전투 시작 플레이어 Shield 4) 최우선.
                    if (string.Equals(cmd.TargetId, NodeBuffIds.PlayerShield, StringComparison.Ordinal))
                        return (1050L, 8);
                    if (string.Equals(cmd.TargetId, NodeBuffIds.FirstCrystal, StringComparison.Ordinal))
                        return (780L, 6);
                    if (string.Equals(cmd.TargetId, NodeBuffIds.AllyAtk, StringComparison.Ordinal))
                        return (620L, 5);
                    return (550L, 4);

                default:
                    return (100L, 1);
            }
        }

        private (long Score, int Tier) EvaluateRewardCommand(OfficialSimState state, OfficialSimCommand cmd)
        {
            if (cmd.Kind == OfficialSimCommandKind.ConfirmRewardCard || cmd.Kind == OfficialSimCommandKind.ConfirmSpecialRewardCard)
                return (ScoreCardForSurviveDeck(state, cmd.CardId), 8);
            if (cmd.Kind == OfficialSimCommandKind.SkipRewardCard || cmd.Kind == OfficialSimCommandKind.SkipSpecialRewardCard)
                return (state.Deck.Count >= 18 ? 480L : 280L, 4);
            return (100L, 1);
        }

        private (long Score, int Tier) EvaluateEventCardChoice(OfficialSimState state, OfficialSimCommand cmd)
        {
            if (cmd.Kind == OfficialSimCommandKind.EventChooseCard)
                return (ScoreCardForSurviveDeck(state, cmd.CardId), 8);
            if (cmd.Kind == OfficialSimCommandKind.EventSkipCard)
                return (state.Deck.Count >= 18 ? 480L : 280L, 4);
            return (100L, 1);
        }

        private long ScoreCardForSurviveDeck(OfficialSimState state, string cardId)
        {
            var info = Knowledge.GetCard(cardId);
            if (info == null || info.IsCurse) return -500L;

            int denom = Math.Max(1, info.Cost);
            long score = 350L;
            if (info.IsTopCard) score += 620L;

            if (info.Type == CardType.Monster)
            {
                score += (info.Hp * 80L + info.Def * 240L + info.Atk * 45L) / denom;
                if (info.DefensiveTaunt) score += 380L;
                if (info.MonsterTraits.GrantsShield || info.MonsterTraits.GrantsHeal) score += 260L;
            }
            else
            {
                var eff = info.Effects;
                if (eff.GrantsShield) score += (eff.ShieldAmount * 145L) / denom + (eff.IsAllAllyShield ? 280L : 0L);
                if (eff.GrantsHeal) score += (eff.HealAmount * 130L) / denom + 220L;
                if (eff.GrantsDefBuff || eff.AppliesWeak || eff.AppliesBind || eff.AppliesStun) score += 320L;
                if (eff.RemovesStatus) score += 180L;
                if (info.IsRevive) score += 260L;
                if (info.IsTrap && (eff.GrantsShield || eff.AppliesWeak)) score += 260L;
            }

            score -= CountCardInDeck(state, cardId) * 55L;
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
                if (info != null && info.IsCurse) return (1200L, 10); // 저주 제거 최우선
                return EvaluateNonCurseShopRemoval(state, cmd, ScoreCardForSurviveDeck);
            }

            if (cmd.Kind == OfficialSimCommandKind.ShopBuyOffer && state.Shop != null)
            {
                var offer = state.Shop.Offers.FirstOrDefault(o => string.Equals(o.OfferId, cmd.TargetId, StringComparison.Ordinal));
                if (offer != null)
                {
                    if (offer.Kind == OfficialShopItemKind.NodeBuff)
                    {
                        if (string.Equals(offer.DefinitionId, NodeBuffIds.PlayerShield, StringComparison.Ordinal)) return (1050L, 9);
                        if (string.Equals(offer.DefinitionId, NodeBuffIds.FirstCrystal, StringComparison.Ordinal)) return (700L, 6);
                        return (420L, 4);
                    }
                    if (offer.Kind == OfficialShopItemKind.Relic) return (980L, 8);
                    if (offer.Kind == OfficialShopItemKind.Card)
                    {
                        long val = ScoreCardForSurviveDeck(state, offer.DefinitionId);
                        return (val >= 720L ? val : 240L, 5);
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
            bool missingHp = state.Hp < state.MaxHp;

            switch (evId)
            {
                case "EVT_SOUL_PRISON":
                    if (opt == 2 && missingHp) return (1050L, 9); // 안전 회복 +12
                    if (opt == 3) return (780L, 7);
                    return (320L, 3); // 전투/랜덤 위험 회피

                case "EVT_FORGOTTEN_SHRINE":
                    if (opt == 1 && missingHp) return (1050L, 9); // 안전 회복 +12
                    if (opt == 2 && cmd.RemoveCardInstanceId.HasValue && state.Deck.Count > 1)
                    {
                        var rm = Knowledge.GetCard(cmd.CardId);
                        if (rm != null && rm.IsCurse) return (1100L, 10);
                    }
                    return (opt == 3 ? 750L : 400L, 6);

                case "EVT_GRAVE_WHISPER":
                    if (opt == 2 && missingHp) return (1020L, 9); // 안전 회복 +10
                    return (opt == 3 ? 780L : 260L, 7); // 저주 유입 회피

                case "EVT_CURSED_CHEST":
                    return (opt == 2 ? 900L : opt == 3 ? 720L : 260L, 7); // 저주 없는 안전 +20G

                case "EVT_BLOOD_ALTAR":
                    if (opt == 2 && cmd.RemoveCardInstanceId.HasValue && state.Deck.Count > 1)
                    {
                        var rm = Knowledge.GetCard(cmd.CardId);
                        if (rm != null && rm.IsCurse) return (1050L, 9);
                    }
                    return (opt == 3 ? 840L : 220L, 7); // HP 차감 회피

                case "EVT_DEVIL_PACT":
                    return (opt == 3 ? 900L : 200L, 8); // MaxHP 감소·저주 회피

                case "EVT_WANDER_MERCHANT":
                    if (opt == 1 && state.Gold >= 50) return (760L, 7);
                    return (opt == 3 ? 720L : 200L, 6); // HP 차감 회피

                case "EVT_DARK_WAGER":
                    return (opt == 3 ? 860L : 220L, 7); // HP -10 / 저주 위험 회피

                default:
                    return (opt == 3 ? 750L : 400L, 5);
            }
        }

        private (long Score, int Tier) EvaluateDiscardChoice(OfficialSimState state, OfficialSimCommand cmd)
        {
            if (cmd.Kind != OfficialSimCommandKind.ResolveDiscard) return (0L, 0);
            var info = Knowledge.GetCard(cmd.CardId);
            if (info == null) return (100L, 1);
            if (info.IsCurse) return (2000L, 10);
            long keepValue = ScoreCardForSurviveDeck(state, cmd.CardId);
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
