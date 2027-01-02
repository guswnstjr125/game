using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// IMP-061A 공식 독립 전략 정책 ③ — <c>BOT-SYNERGY</c> (흡수 승계: #253 IMP-061C).
    /// 클래스별 공식 고유 기믹과 카드·몬스터 연계를 최우선으로 평가한다:
    /// - NEC: 공식 희생(Sacrifice)·토큰·사망/독 연계
    /// - ELE: 공식 원소 부여(AllyElement)·전장/손패 융합(Fusion)·화상 연계
    /// - BEA: 공식 진화 활성화(성장의 씨앗)·진화 가능 아군 보호/가속·함정 연계
    /// - HOL: 공식 아군 회복(Heal) 및 공식 부활(Revive) 연계
    /// 클래스 권한을 타 클래스에 부여하거나 공식 명령 없이 임의 실행하지 않는다.
    /// </summary>
    public sealed class BotSynergyPolicy : OfficialStrategyPolicyBase
    {
        public override string PolicyId => OfficialStrategyPolicyIds.Synergy;

        public BotSynergyPolicy(OfficialProductCatalog catalog = null) : base(catalog) { }

        /// <summary>1.2: NEC 과희생 방지 및 공통 상점 비저주 카드 제거 합리성 반영 (IMP-064 BAL-05).</summary>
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
                    return EvaluateBattleCommand(state, obs, legalCommands, cmd);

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
                    if (cmd.Kind == OfficialSimCommandKind.EventIntermediateChoice)
                    {
                        bool needsHeal = state.MaxHp > 0 && state.Hp * 100 < state.MaxHp * 70;
                        if (cmd.ChoiceIndex == 0) return (needsHeal ? 950L : 450L, 8);
                        if (cmd.ChoiceIndex == 1) return (needsHeal ? 450L : 950L, 8);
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
            IReadOnlyList<OfficialSimCommand> legalCommands,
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
                    return (CapByOwnAttacks(obs, cmd, 110L, (a, t, hp) => EvaluateSynergyAttack(state, a, t, hp).Score), 1);

                case OfficialSimCommandKind.Attack:
                    return EvaluateSynergyAttack(state, obs, legalCommands, cmd);

                case OfficialSimCommandKind.PlayCard:
                    return EvaluatePlayCard(state, obs, cmd);

                default:
                    return (10L, 0);
            }
        }

        private (long Score, int Tier) EvaluateSynergyAttack(
            OfficialSimState state,
            OfficialBattleObservation obs,
            IReadOnlyList<OfficialSimCommand> legalCommands,
            OfficialSimCommand cmd)
        {
            if (!obs.AlliesById.TryGetValue(cmd.AttackerUnitId ?? string.Empty, out var attacker)
                || !obs.EnemiesById.TryGetValue(cmd.TargetUnitId ?? string.Empty, out var target))
            {
                return (180L, 2);
            }

            var own = EvaluateSynergyAttack(state, attacker, target, OfficialBattleObservation.EffectiveHp(attacker));
            return string.Equals(state.ClassId, "NEC", StringComparison.Ordinal)
                ? (Math.Max(own.Score, AttackBeforeSacrificeScore(state, obs, legalCommands, attacker, target, own.Score)), own.Tier)
                : own;
        }

        /// <summary>
        /// NEC: 희생할 비토큰 아군이 안전하게 공격할 수 있으면 그 공격을 희생 바로 앞에 둔다 (IMP-062 FIX-02).
        /// 공격은 크리스탈도 카드도 쓰지 않으므로 희생 효과는 그대로 얻고, 희생 자체의 평가와 다른 카드와의 순서는 바뀌지 않는다.
        /// 토큰, 이미 공격했거나 공격할 수 없는 아군, 반격으로 죽을 아군에게는 적용하지 않아 바로 희생한다.
        /// </summary>
        private long AttackBeforeSacrificeScore(
            OfficialSimState state, OfficialBattleObservation obs, IReadOnlyList<OfficialSimCommand> legalCommands,
            OfficialSimSlotView attacker, OfficialSimSlotView target, long ownScore)
        {
            if (Knowledge.GetMonster(attacker.DataId)?.IsToken ?? false) return long.MinValue;
            if (DiesToCounter(attacker, target, OfficialBattleObservation.EffectiveHp(attacker))) return long.MinValue;

            long sacrifice = long.MinValue;
            foreach (var other in legalCommands)
            {
                if (other.Kind == OfficialSimCommandKind.Attack && string.Equals(other.AttackerUnitId, attacker.UnitId, StringComparison.Ordinal)
                    && obs.EnemiesById.TryGetValue(other.TargetUnitId ?? string.Empty, out var otherTarget)
                    && !DiesToCounter(attacker, otherTarget, OfficialBattleObservation.EffectiveHp(attacker))
                    && EvaluateSynergyAttack(state, attacker, otherTarget, OfficialBattleObservation.EffectiveHp(attacker)).Score > ownScore)
                {
                    return long.MinValue; // 이 아군에게 더 나은 안전한 대상이 있으면 그 공격을 앞에 둔다.
                }
                if (other.Kind == OfficialSimCommandKind.PlayCard && IsSacrificeInput(other) && other.PickKeys.Contains(attacker.UnitId))
                    sacrifice = Math.Max(sacrifice, EvaluatePlayCard(state, obs, other).Score);
            }
            return sacrifice == long.MinValue ? long.MinValue : sacrifice + 1L;
        }

        private static bool IsSacrificeInput(OfficialSimCommand cmd) =>
            cmd.CardInputType == CardInputType.Sacrifice
            || cmd.CardInputType == CardInputType.SacrificeEnemy
            || cmd.CardInputType == CardInputType.SacrificeReserve
            || (cmd.CardInputType == CardInputType.OptionalSacrifice && cmd.PickKeys.Count > 0);

        private static bool DiesToCounter(OfficialSimSlotView attacker, OfficialSimSlotView target, int attackerEffHp) =>
            OfficialBattleObservation.EstimateAttackDamage(attacker, target) < OfficialBattleObservation.EffectiveHp(target)
            && OfficialBattleObservation.EstimateCounterDamage(target, attacker) >= attackerEffHp;

        private (long Score, int Tier) EvaluateSynergyAttack(OfficialSimState state, OfficialSimSlotView attacker, OfficialSimSlotView target, int attackerEffHp)
        {
            int dmg = OfficialBattleObservation.EstimateAttackDamage(attacker, target);
            int targetEffHp = OfficialBattleObservation.EffectiveHp(target);
            bool lethal = dmg >= targetEffHp;
            bool attackerDies = DiesToCounter(attacker, target, attackerEffHp);

            long score = 520L + dmg * 45L;
            if (lethal) score += 1350L;

            // BEA: 진화 진행 중인 아군(또는 씨앗 필요 아군)은 반격으로 사망할 공격을 회피하여 진화 라운드 생존을 보호한다.
            if (string.Equals(state.ClassId, "BEA", StringComparison.Ordinal) && attacker.Evolution != null && attackerDies)
                score -= 900L;

            // ELE: 전장 융합 재료 아군은 반격 사망을 피한다.
            if (string.Equals(state.ClassId, "ELE", StringComparison.Ordinal) && Knowledge.IsFusionMaterial(attacker.DataId) && attackerDies)
                score -= 750L;

            // NEC: 독 특성 아군은 독 미보유 생존 적을 우선 타격해 독 시너지를 확장한다.
            // 비토큰·비사망연계 아군이 처치 없이 반격으로 즉시 자멸해 전열을 비우는 비합리적 공격은 억제한다 (BAL-05).
            if (string.Equals(state.ClassId, "NEC", StringComparison.Ordinal))
            {
                var mInfo = Knowledge.GetMonster(attacker.DataId);
                if (mInfo != null && mInfo.Traits.AppliesPoison && !lethal && !OfficialBattleObservation.HasStatus(target, "POISON"))
                    score += 220L;
                if (attackerDies && !(mInfo?.IsToken ?? false) && !(mInfo?.Traits.HasDeathOrSacrificeSynergy ?? false))
                    score -= 680L;
            }

            return (score, lethal ? 7 : 4);
        }

        private (long Score, int Tier) EvaluatePlayCard(
            OfficialSimState state,
            OfficialBattleObservation obs,
            OfficialSimCommand cmd)
        {
            var info = Knowledge.GetCard(cmd.CardId);
            if (info == null) return (100L, 2);
            if (info.IsCurse) return (-500L, -10);

            string cls = state.ClassId ?? string.Empty;
            int cost = ResolveHandCost(obs, cmd, info);
            int denom = Math.Max(1, cost);

            // 클래스별 고유 기믹을 최우선 평가 (타 클래스 권한 부여 없음 — 오직 현재 클래스의 공식 합법 명령만 평가)
            if (string.Equals(cls, "NEC", StringComparison.Ordinal))
            {
                var necScore = EvaluateNecSynergyCard(state, obs, cmd, info, cost, denom);
                if (necScore.HasValue) return necScore.Value;
            }
            else if (string.Equals(cls, "ELE", StringComparison.Ordinal))
            {
                var eleScore = EvaluateEleSynergyCard(state, obs, cmd, info, cost, denom);
                if (eleScore.HasValue) return eleScore.Value;
            }
            else if (string.Equals(cls, "BEA", StringComparison.Ordinal))
            {
                var beaScore = EvaluateBeaSynergyCard(state, obs, cmd, info, cost, denom);
                if (beaScore.HasValue) return beaScore.Value;
            }
            else if (string.Equals(cls, "HOL", StringComparison.Ordinal))
            {
                var holScore = EvaluateHolSynergyCard(state, obs, cmd, info, cost, denom);
                if (holScore.HasValue) return holScore.Value;
            }

            // 공통 보조 평가 (자원/몬스터 전개/피해/방어)
            var eff = info.Effects;
            if (eff.GainsCrystal) return (1080L - cost * 90L, 7);

            if (info.Type == CardType.Monster)
            {
                long s = 760L + (info.Atk * 120L + info.Hp * 45L + info.Def * 90L) / denom;
                if (info.IsTopCard) s += 320L;
                if (obs.LivingAllies.Count == 0) s += 420L;
                return (s, 6);
            }

            if (eff.DealsDamage)
            {
                var target = ResolveEnemyPick(obs, cmd);
                int d = target != null ? Math.Max(1, eff.DamageAmount - target.Def) : eff.DamageAmount;
                bool lethal = target != null && d >= OfficialBattleObservation.EffectiveHp(target);
                return (620L + (d * 110L) / denom + (lethal ? 1100L : 0L), lethal ? 8 : 5);
            }

            if (eff.DrawsCards && obs.Battle.Crystal >= cost + 1)
                return (680L - cost * 70L, 5);

            if (eff.GrantsShield || eff.AppliesWeak || eff.AppliesBind || eff.AppliesStun)
            {
                bool danger = obs.PlayerInLethalDanger || obs.AnyExecuteRisk;
                return (danger ? 960L + eff.ShieldAmount * 45L : 340L + eff.ShieldAmount * 25L, danger ? 7 : 3);
            }

            return (240L - cost * 40L, 2);
        }

        /// <summary>NEC 공식 기믹 평가: 희생(Sacrifice)·토큰 생성·피의 의식·독 연계.</summary>
        private (long Score, int Tier)? EvaluateNecSynergyCard(
            OfficialSimState state, OfficialBattleObservation obs, OfficialSimCommand cmd,
            OfficialPublicCardInfo info, int cost, int denom)
        {
            // 1. 공식 희생 명령 (Sacrifice / SacrificeEnemy / SacrificeReserve / OptionalSacrifice with sacrifice picks)
            if (IsSacrificeInput(cmd))
            {
                var sacrificeAllies = new List<OfficialSimSlotView>();
                foreach (string pk in cmd.PickKeys)
                {
                    if (obs.AlliesById.TryGetValue(pk, out var ally))
                        sacrificeAllies.Add(ally);
                }

                if (sacrificeAllies.Count > 0)
                {
                    int incomingEnemyAtk = 0;
                    foreach (var e in obs.VisibleEnemies)
                    {
                        if (e.IntentInfo != null && e.IntentInfo.Blocked) continue;
                        int rep = Math.Max(1, e.IntentInfo?.Repeat ?? 1);
                        int dmg = (e.IntentInfo != null && e.IntentInfo.DamageKnown)
                            ? Math.Max(0, e.IntentInfo.Damage) * rep
                            : Math.Max(0, e.Atk) * rep;
                        incomingEnemyAtk += dmg;
                    }

                    int remainingAllies = obs.LivingAllies.Count - sacrificeAllies.Count;
                    int boardHpBefore = 0;
                    foreach (var a in obs.LivingAllies)
                        boardHpBefore += OfficialBattleObservation.EffectiveHp(a) + Math.Max(0, a.Def);
                    int sacrificedHp = 0;
                    foreach (var a in sacrificeAllies)
                        sacrificedHp += OfficialBattleObservation.EffectiveHp(a) + Math.Max(0, a.Def);
                    int addedBodyHp = info.Type == CardType.Monster ? (info.Hp + info.Def)
                        : (info.CreatesToken ? 6 : 0);
                    int boardHpAfter = Math.Max(0, boardHpBefore - sacrificedHp + addedBodyHp);
                    int excessThreatBefore = Math.Max(0, incomingEnemyAtk - boardHpBefore);
                    int excessThreatAfter = Math.Max(0, incomingEnemyAtk - boardHpAfter);

                    bool refillsBoard = cmd.CardInputType == CardInputType.SacrificeReserve
                        || info.CreatesToken
                        || info.Type == CardType.Monster;
                    bool leavesBoardEmpty = remainingAllies <= 0 && !refillsBoard;

                    int crystalAfter = obs.Battle.Crystal - cost + (info.Effects.GainsCrystal ? 1 : 0);
                    bool canRefillFromHand = false;
                    int handRefillHp = 0;
                    foreach (var hc in obs.Battle.Hand)
                    {
                        if (hc.InstanceId == cmd.CardInstanceId) continue;
                        var hInfo = Knowledge.GetCard(hc.CardId);
                        if (hInfo != null && (hInfo.Type == CardType.Monster || hInfo.CreatesToken) && !hInfo.IsSacrifice && hc.Cost <= crystalAfter)
                        {
                            canRefillFromHand = true;
                            handRefillHp = Math.Max(handRefillHp, hInfo.Type == CardType.Monster ? (hInfo.Hp + hInfo.Def) : 6);
                        }
                    }

                    bool killsTarget = false;
                    bool clearsAllEnemies = false;
                    if (info.Effects.DealsDamage)
                    {
                        if (info.Effects.IsAreaDamage)
                        {
                            int aliveAfter = 0;
                            foreach (var e in obs.VisibleEnemies)
                            {
                                int est = Math.Max(1, info.Effects.DamageAmount - e.Def);
                                if (est >= OfficialBattleObservation.EffectiveHp(e)) killsTarget = true;
                                else aliveAfter++;
                            }
                            clearsAllEnemies = aliveAfter == 0 && obs.VisibleEnemies.Count > 0;
                        }
                        else
                        {
                            var enemyTarget = ResolveEnemyPick(obs, cmd);
                            if (enemyTarget != null)
                            {
                                int estDmg = Math.Max(1, info.Effects.DamageAmount - enemyTarget.Def);
                                killsTarget = estDmg >= OfficialBattleObservation.EffectiveHp(enemyTarget);
                                clearsAllEnemies = killsTarget && obs.VisibleEnemies.Count <= 1;
                            }
                        }
                    }

                    int playerEffHp = obs.Battle.PlayerHp + obs.Battle.PlayerShield;
                    bool onlyTokens = sacrificeAllies.All(a => Knowledge.GetMonster(a.DataId)?.IsToken ?? false);
                    bool onlyLowHpOrToken = sacrificeAllies.All(a =>
                        (Knowledge.GetMonster(a.DataId)?.IsToken ?? false)
                        || a.Hp <= 3
                        || (Knowledge.GetMonster(a.DataId)?.Traits.HasDeathOrSacrificeSynergy ?? false));
                    bool exposesPlayerToThreat = leavesBoardEmpty && !canRefillFromHand && !clearsAllEnemies && incomingEnemyAtk > 0;

                    // 1) 전열 공백으로 예고 피해가 플레이어에게 직격하는 비리필 과희생은 EndTurn(0) 아래로 즉시 억제 (BAL-05).
                    if (exposesPlayerToThreat)
                    {
                        if (incomingEnemyAtk >= playerEffHp
                            || playerEffHp <= Math.Max(32, obs.Battle.PlayerMaxHp * 50 / 100)
                            || incomingEnemyAtk >= 6
                            || !onlyTokens)
                        {
                            return (-150L, 1);
                        }
                    }

                    // 2) 희생 후 남은 전열(+리필)이 예고 피해를 막지 못해 플레이어 직격 피해가 늘어나는 과희생 억제 (BAL-05).
                    int boardHpWithRefill = boardHpAfter + (refillsBoard ? 0 : handRefillHp);
                    int excessAfterRefill = Math.Max(0, incomingEnemyAtk - boardHpWithRefill);
                    if (!clearsAllEnemies && !onlyTokens && excessThreatAfter > excessThreatBefore)
                    {
                        if (excessAfterRefill >= playerEffHp
                            || (excessAfterRefill > excessThreatBefore && !killsTarget && !refillsBoard))
                        {
                            return (-120L, 1);
                        }
                    }

                    // 3) 남은 크리스탈이 0인데 드로우 전용 희생으로 전열을 비우는 비합리적 소비 억제.
                    if (info.Effects.DrawsCards && !info.Effects.GainsCrystal && !info.Effects.DealsDamage
                        && info.Type != CardType.Monster && crystalAfter <= 0
                        && (!onlyTokens || remainingAllies <= 0 || boardHpAfter < incomingEnemyAtk))
                    {
                        return (-90L, 1);
                    }

                    // 4) 건강한 비토큰·비사망연계 아군을 희생한 뒤 남은 전열이 예고 피해를 견디지 못하는 과희생 억제.
                    if (!onlyLowHpOrToken && !refillsBoard && !killsTarget
                        && (remainingAllies <= 0 || boardHpAfter < incomingEnemyAtk))
                    {
                        return (-80L, 1);
                    }

                    long targetQuality = 0;
                    bool sacrificesHighValueCore = false;
                    foreach (var ally in sacrificeAllies)
                    {
                        var mInfo = Knowledge.GetMonster(ally.DataId);
                        bool isToken = mInfo != null && mInfo.IsToken;
                        bool hasDeathSynergy = mInfo != null && mInfo.Traits.HasDeathOrSacrificeSynergy;
                        if (isToken) targetQuality += 460L;
                        else if (hasDeathSynergy) targetQuality += 320L;
                        else if (ally.Hp <= 3) targetQuality += 260L;
                        else if (ally.Atk <= 2 && remainingAllies >= 2 && boardHpAfter >= incomingEnemyAtk) targetQuality += 80L;
                        else
                        {
                            targetQuality -= ally.Atk * 75L + ally.Hp * 35L;
                            if (ally.Atk >= 4 && ally.Hp >= 8) sacrificesHighValueCore = true;
                        }
                    }

                    bool keepsFrontline = remainingAllies >= 1 || refillsBoard || canRefillFromHand || clearsAllEnemies;
                    if ((sacrificesHighValueCore && !killsTarget && !refillsBoard) || !keepsFrontline)
                        return (-60L, 1);

                    long baseVal = onlyLowHpOrToken || refillsBoard || killsTarget ? 1480L : 860L;
                    if (killsTarget) baseVal += 320L;
                    if (cmd.CardInputType == CardInputType.SacrificeEnemy) baseVal += 160L;
                    if (cmd.CardInputType == CardInputType.SacrificeReserve) baseVal += 180L;
                    if (info.Effects.GainsCrystal || info.Effects.DrawsCards) baseVal += 140L;
                    return (baseVal + targetQuality - cost * 70L, 10);
                }
            }

            // 2. 토큰 생성: 희생 재료 공급 및 NEC 보드 전개
            if (info.CreatesToken && obs.EmptyAllySlots > 0)
            {
                bool hasSacrificeCardInHand = obs.Battle.Hand.Any(h =>
                    h.CardId != cmd.CardId && (Knowledge.GetCard(h.CardId)?.IsSacrifice ?? false));
                long tokenPickBonus = 0;
                if (cmd.PickKeys.Count > 0)
                {
                    var tk = Knowledge.GetMonster(cmd.PickKeys[0]);
                    if (tk != null) tokenPickBonus = tk.Atk * 40L + tk.Hp * 20L + (tk.Traits.AppliesPoison ? 120L : 0L);
                }
                long s = 1380L + (hasSacrificeCardInHand ? 360L : 120L) + tokenPickBonus - cost * 60L;
                return (s, 9);
            }

            // 3. 피의 의식(DeathTrait) / 독(Poison) / 버린 더미 회수
            // 전열이 비어 있거나 1기뿐일 때는 몬스터 전개를 우선하고, 전열이 확보됐거나 곧 전사할 아군에게 부여한다.
            if (info.Effects.HasDeathOrSacrificeSynergy)
            {
                var ally = ResolveAllyPick(obs, cmd);
                bool fragileOrMulti = obs.LivingAllies.Count >= 2 || (ally != null && ally.Hp <= 4);
                long s = fragileOrMulti ? 1020L : 640L;
                return (s - cost * 60L, fragileOrMulti ? 8 : 5);
            }
            if (info.Effects.AppliesPoison || (info.Type == CardType.Monster && info.MonsterTraits.AppliesPoison))
            {
                long s = 1140L + (info.Type == CardType.Monster ? (info.Atk * 90L) / denom : 240L) - cost * 60L;
                return (s, 8);
            }
            if (cmd.CardInputType == CardInputType.DiscardCard)
                return (1080L - cost * 60L, 7);

            return null;
        }

        /// <summary>ELE 공식 기믹 평가: 전장·손패 융합(Fusion), 원소 부여(AllyElement), 융합 재료 전개 및 화상(Burn) 연계.</summary>
        private (long Score, int Tier)? EvaluateEleSynergyCard(
            OfficialSimState state, OfficialBattleObservation obs, OfficialSimCommand cmd,
            OfficialPublicCardInfo info, int cost, int denom)
        {
            // 1. 공식 융합 명령 (CardInputType.Fusion) — 최우선!
            if (cmd.CardInputType == CardInputType.Fusion || info.IsFusion)
            {
                string recipeId = cmd.PickKeys.Count > 0 ? cmd.PickKeys[0] : string.Empty;
                var recipe = Knowledge.GetRecipe(recipeId);
                bool isFieldFusion = cmd.PickKeys.Count >= 2 && obs.AlliesById.ContainsKey(cmd.PickKeys[1]);
                long resPower = recipe?.ResultMonster != null
                    ? recipe.ResultMonster.Hp * 35L + recipe.ResultMonster.Atk * 110L + recipe.ResultMonster.Def * 120L
                    : 800L;
                long s = 1850L + resPower + (isFieldFusion ? 260L : 120L) - cost * 60L;
                return (s, 10);
            }

            // 2. 공식 원소 부여 명령 (CardInputType.AllyElement) — 최하급 정령 변환 및 비정령/정령 강화
            if (cmd.CardInputType == CardInputType.AllyElement || info.IsElementImbue)
            {
                var ally = ResolveAllyPick(obs, cmd);
                string elem = cmd.PickKeys.Count >= 2 ? cmd.PickKeys[1] : string.Empty;
                bool isTransform = ally != null && (Knowledge.GetCard(ally.DataId.Replace("_M_", "_C_"))?.TransformsByElement ?? false);
                long elemBonus = 0;
                if (isTransform)
                {
                    // 변환 시 현재 덱/손패의 융합 재료 시너지와 화염·물 형태 가치를 우대한다.
                    elemBonus = string.Equals(elem, "Fire", StringComparison.Ordinal) ? 420L
                        : string.Equals(elem, "Water", StringComparison.Ordinal) ? 340L
                        : string.Equals(elem, "Wind", StringComparison.Ordinal) ? 280L : 260L;
                }
                else
                {
                    elemBonus = string.Equals(elem, "Fire", StringComparison.Ordinal) ? 260L
                        : string.Equals(elem, "Wind", StringComparison.Ordinal) ? 240L
                        : string.Equals(elem, "Water", StringComparison.Ordinal) ? 220L : 200L;
                }
                long s = 1520L + (isTransform ? 320L : 120L) + elemBonus - cost * 60L;
                return (s, 9);
            }

            // 3. 융합 재료 몬스터 전개: 손패에 융합 카드나 파트너 재료가 있으면 최우선 소환
            if (info.Type == CardType.Monster && (info.IsFusionMaterial || info.TransformsByElement))
            {
                bool hasFusionInHand = obs.Battle.Hand.Any(h => Knowledge.GetCard(h.CardId)?.IsFusion ?? false);
                bool hasPartner = HasFusionPartnerVisible(obs, info.MonsterId);
                long s = 1220L + (hasFusionInHand ? 360L : 0L) + (hasPartner ? 280L : 0L)
                    + (info.TransformsByElement ? 200L : 0L) + (info.Atk * 70L + info.Hp * 25L) / denom;
                return (s, 8);
            }

            // 4. 화상(Burn) 시너지 카드 및 화상 연계 스킬
            if (info.Effects.AppliesBurn || info.Effects.HasBurnSynergy
                || (info.Type == CardType.Monster && info.MonsterTraits.HasBurnSynergy))
            {
                bool anyEnemyBurn = obs.VisibleEnemies.Any(e => OfficialBattleObservation.HasStatus(e, "BURN"));
                long s = 1120L + (anyEnemyBurn && info.Effects.HasBurnSynergy ? 320L : 120L) - cost * 60L;
                return (s, 8);
            }

            return null;
        }

        private bool HasFusionPartnerVisible(OfficialBattleObservation obs, string monsterId)
        {
            var recipes = Knowledge.FindRecipesUsing(monsterId);
            foreach (var r in recipes)
            {
                string partner = string.Equals(r.MaterialAId, monsterId, StringComparison.Ordinal) ? r.MaterialBId : r.MaterialAId;
                if (obs.LivingAllies.Any(a => string.Equals(a.DataId, partner, StringComparison.Ordinal)))
                    return true;
                if (obs.Battle.Hand.Any(h => string.Equals(Knowledge.GetCard(h.CardId)?.MonsterId, partner, StringComparison.Ordinal)))
                    return true;
            }
            return false;
        }

        /// <summary>BEA 공식 기믹 평가: 성장의 씨앗(진화 활성화), 진화 가능 아군 전개·보호·가속, 야수 함정 연계.</summary>
        private (long Score, int Tier)? EvaluateBeaSynergyCard(
            OfficialSimState state, OfficialBattleObservation obs, OfficialSimCommand cmd,
            OfficialPublicCardInfo info, int cost, int denom)
        {
            // 1. 공식 진화 활성화 카드 (ActivatesEvolution — 성장의 씨앗 RD15_C_BEA_SS01)
            if (info.ActivatesEvolution)
            {
                var ally = ResolveAllyPick(obs, cmd);
                bool needsSeed = ally != null && ally.Evolution != null && ally.Evolution.NeedsSeed;
                long s = needsSeed ? 1920L - cost * 60L : 780L - cost * 60L;
                return (s, needsSeed ? 10 : 5);
            }

            // 2. 진화 가속/보호/연계 스킬 (BoostsEvolution 또는 진화 중인 아군 대상 Shield/Buff)
            if (info.Effects.BoostsEvolution)
            {
                var ally = ResolveAllyPick(obs, cmd);
                bool targetEvolvable = ally != null && ally.Evolution != null;
                bool anyEvolvable = obs.LivingAllies.Any(a => a.Evolution != null);
                long s = (targetEvolvable || anyEvolvable)
                    ? 1620L + (ally?.Evolution != null ? ally.Evolution.Progress * 180L : 140L) - cost * 60L
                    : 320L;
                return (s, targetEvolvable || anyEvolvable ? 9 : 3);
            }

            // 3. 진화 가능 몬스터 소환 (어린 늑대, 거대 거미, 검치호, TOP 등 — 일찍 배치해 생존 라운드 누적)
            if (info.Type == CardType.Monster && (info.IsEvolvable || info.NeedsEvolutionSeed))
            {
                bool hasSeedInHand = obs.Battle.Hand.Any(h => Knowledge.GetCard(h.CardId)?.ActivatesEvolution ?? false);
                long s = 1480L + (info.NeedsEvolutionSeed && hasSeedInHand ? 340L : 120L)
                    + (info.IsTopCard ? 280L : 0L) + (info.Hp * 35L + info.Atk * 80L) / denom;
                return (s, 9);
            }

            // 4. 진화 진행 중인 아군에게 Shield 부여하여 진화 전 사망 방지
            if (info.Effects.GrantsShield)
            {
                var ally = ResolveAllyPick(obs, cmd);
                if (ally != null && ally.Evolution != null && obs.IsAllyTargetedByEnemy(ally.UnitId))
                    return (1380L + info.Effects.ShieldAmount * 70L - cost * 60L, 8);
            }

            // 5. BEA 전용 함정 시너지
            if (info.IsTrap && string.Equals(info.ClassId, "BEA", StringComparison.Ordinal))
                return (1020L + info.Effects.DamageAmount * 45L - cost * 60L, 7);

            return null;
        }

        /// <summary>HOL 공식 기믹 평가: 공식 부활(Revive) 및 공식 아군 회복(Heal)·회복/부활 연계.</summary>
        private (long Score, int Tier)? EvaluateHolSynergyCard(
            OfficialSimState state, OfficialBattleObservation obs, OfficialSimCommand cmd,
            OfficialPublicCardInfo info, int cost, int denom)
        {
            // 1. 공식 부활 명령 (CardInputType.Revive) — 버린 더미 사망 몬스터 중 최고 체급/TOP 최우선 부활!
            if (cmd.CardInputType == CardInputType.Revive || info.IsRevive)
            {
                int instId = cmd.PickKeys.Count > 0 ? ParseInstanceId(cmd.PickKeys[0]) : -1;
                string revCardId = LookupCardIdByInstance(state, instId);
                var revInfo = Knowledge.GetCard(revCardId);
                long revPower = revInfo != null
                    ? revInfo.Hp * 45L + revInfo.Atk * 110L + revInfo.Def * 120L + (revInfo.IsTopCard ? 450L : 0L) + revInfo.Cost * 120L
                    : 600L;
                long s = 1820L + revPower - cost * 60L;
                return (s, 10);
            }

            // 2. 공식 아군 회복 명령 (Heal — 실제 결손 HP 아군 회복 + RD17-S04 시작 유물 연계 + 만피 Shield 전환)
            if (info.Effects.GrantsHeal || info.Effects.HasHealOrReviveSynergy)
            {
                var ally = ResolveAllyPick(obs, cmd);
                int missing = ally != null ? Math.Max(0, ally.MaxHp - ally.Hp) : obs.TotalAllyHpDeficit;
                int actualHeal = info.Effects.HealAmount > 0 ? Math.Min(info.Effects.HealAmount, missing) : missing;
                if (actualHeal > 0)
                {
                    long s = 1660L + actualHeal * 140L - cost * 60L;
                    if (ally != null && ally.Hp * 2 <= ally.MaxHp) s += 280L;
                    return (s, 9);
                }
                // 만피 상태에서 Shield 전환(신성한 빛 등)이 가능하면 위협 시 시너지 발동
                if (info.Effects.GrantsShield && obs.TotalVisibleEnemyThreat > 0)
                    return (1260L + info.Effects.ShieldAmount * 80L - cost * 60L, 8);
            }

            // 3. 회복·부활 연계 특성을 지닌 HOL 몬스터 전개
            if (info.Type == CardType.Monster && info.MonsterTraits.HasHealOrReviveSynergy)
            {
                long s = 1280L + (info.Hp * 40L + info.Atk * 90L + info.Def * 100L) / denom;
                return (s, 8);
            }

            return null;
        }

        private (long Score, int Tier) EvaluateRestCommand(OfficialSimState state, OfficialSimCommand cmd)
        {
            if (cmd.Kind == OfficialSimCommandKind.CompleteNode) return (2000L, 10);

            bool lowHp = state.MaxHp > 0 && state.Hp * 100 < state.MaxHp * 68;
            bool hasDebuff = state.Rest != null && state.Rest.PurifiableDebuffSequences.Count > 0;

            switch (cmd.Kind)
            {
                case OfficialSimCommandKind.RestHeal:
                    return lowHp ? (1450L, 9) : (520L, 4);

                case OfficialSimCommandKind.RestPurifyDebuff:
                    return (!lowHp && hasDebuff) ? (1250L, 8) : (780L, 6);

                case OfficialSimCommandKind.RestAcquireBuff:
                    // 시너지 정책은 첫 턴 콤보 전개(소환+씨앗 / 소환+원소부여 / 융합 / 희생 / 부활)를 돕는 FirstCrystal을 최우선한다.
                    if (string.Equals(cmd.TargetId, NodeBuffIds.FirstCrystal, StringComparison.Ordinal))
                        return (1180L, 8);
                    if (string.Equals(cmd.TargetId, NodeBuffIds.AllyAtk, StringComparison.Ordinal))
                        return (string.Equals(state.ClassId, "NEC", StringComparison.Ordinal) || string.Equals(state.ClassId, "BEA", StringComparison.Ordinal))
                            ? (900L, 7) : (740L, 5);
                    return (820L, 6);

                default:
                    return (100L, 1);
            }
        }

        private (long Score, int Tier) EvaluateRewardCommand(OfficialSimState state, OfficialSimCommand cmd)
        {
            if (cmd.Kind == OfficialSimCommandKind.ConfirmRewardCard || cmd.Kind == OfficialSimCommandKind.ConfirmSpecialRewardCard)
                return (ScoreCardForSynergyDeck(state, cmd.CardId), 8);
            if (cmd.Kind == OfficialSimCommandKind.SkipRewardCard || cmd.Kind == OfficialSimCommandKind.SkipSpecialRewardCard)
                return (state.Deck.Count >= 18 ? 500L : 300L, 4);
            return (100L, 1);
        }

        private (long Score, int Tier) EvaluateEventCardChoice(OfficialSimState state, OfficialSimCommand cmd)
        {
            if (cmd.Kind == OfficialSimCommandKind.EventChooseCard)
                return (ScoreCardForSynergyDeck(state, cmd.CardId), 8);
            if (cmd.Kind == OfficialSimCommandKind.EventSkipCard)
                return (state.Deck.Count >= 18 ? 500L : 300L, 4);
            return (100L, 1);
        }

        private long ScoreCardForSynergyDeck(OfficialSimState state, string cardId)
        {
            var info = Knowledge.GetCard(cardId);
            if (info == null || info.IsCurse) return -500L;

            string cls = state.ClassId ?? string.Empty;
            long score = 380L;
            if (info.IsTopCard) score += 700L;
            if (string.Equals(info.ClassId, cls, StringComparison.Ordinal)) score += 220L;

            if (string.Equals(cls, "NEC", StringComparison.Ordinal))
            {
                int denom = Math.Max(1, info.Cost);
                if (info.Type == CardType.Monster)
                    score += (info.Atk * 115L + info.Hp * 28L + info.Def * 55L) / denom;
                else if (info.Effects.DealsDamage)
                    score += (info.Effects.DamageAmount * 95L) / denom + (info.Effects.IsAreaDamage ? 140L : 0L);

                if (info.CreatesToken) score += 420L;
                if (info.Effects.AppliesPoison || info.MonsterTraits.AppliesPoison) score += 340L;
                if (info.MonsterTraits.HasDeathOrSacrificeSynergy) score += 360L;

                // 비몬스터 희생·피의 의식 주문은 덱 과포화(전열·화력 고갈)를 막기 위해 보유량에 따라 체감 평가한다 (BAL-05).
                int copies = CountCardInDeck(state, cardId);
                if (info.IsSacrifice)
                {
                    if (info.Type == CardType.Monster)
                        score += 320L;
                    else
                    {
                        int nonMonsterSacCount = 0;
                        if (state?.Deck != null)
                        {
                            for (int i = 0; i < state.Deck.Count; i++)
                            {
                                var di = Knowledge.GetCard(state.Deck[i].CardId);
                                if (di != null && di.IsSacrifice && di.Type != CardType.Monster) nonMonsterSacCount++;
                            }
                        }
                        score += nonMonsterSacCount < 3 ? 360L : (nonMonsterSacCount < 5 ? 120L : -120L);
                        score -= copies * 180L;
                    }
                }
                if (info.Effects.HasDeathOrSacrificeSynergy && info.Type != CardType.Monster)
                {
                    score += copies == 0 ? 220L : -160L * copies;
                }
            }
            else if (string.Equals(cls, "ELE", StringComparison.Ordinal))
            {
                if (info.IsFusion) score += 560L;
                if (info.IsElementImbue) score += 460L;
                if (info.IsFusionMaterial) score += 440L;
                if (info.Effects.AppliesBurn || info.Effects.HasBurnSynergy || info.MonsterTraits.HasBurnSynergy) score += 320L;
            }
            else if (string.Equals(cls, "BEA", StringComparison.Ordinal))
            {
                if (info.ActivatesEvolution || info.Effects.BoostsEvolution) score += 520L;
                if (info.IsEvolvable || info.NeedsEvolutionSeed) score += 480L;
                if (info.IsTrap && string.Equals(info.ClassId, "BEA", StringComparison.Ordinal)) score += 340L;
            }
            else if (string.Equals(cls, "HOL", StringComparison.Ordinal))
            {
                if (info.IsRevive) score += 560L;
                if (info.Effects.GrantsHeal || info.Effects.HasHealOrReviveSynergy) score += 480L;
                if (info.MonsterTraits.HasHealOrReviveSynergy) score += 380L;
            }

            if (info.Effects.GainsCrystal || info.Effects.DrawsCards) score += 220L;
            score -= CountCardInDeck(state, cardId) * 60L;
            return score;
        }

        private (long Score, int Tier) EvaluateShopCommand(OfficialSimState state, OfficialSimCommand cmd)
        {
            if (cmd.Kind == OfficialSimCommandKind.ShopCancelLethalRemove) return (1000L, 10);
            if (cmd.Kind == OfficialSimCommandKind.ShopConfirmLethalRemove) return (-500_000L, -50);
            if (cmd.Kind == OfficialSimCommandKind.ShopLeave) return (350L, 3);
            if (cmd.Kind == OfficialSimCommandKind.ShopRefresh) return (500L, 5);

            if (cmd.Kind == OfficialSimCommandKind.ShopRemoveCard && state.Deck.Count > 1)
            {
                var info = Knowledge.GetCard(cmd.CardId);
                if (info != null && info.IsCurse) return (1150L, 9);
                return EvaluateNonCurseShopRemoval(state, cmd, ScoreCardForSynergyDeck);
            }

            if (cmd.Kind == OfficialSimCommandKind.ShopBuyOffer && state.Shop != null)
            {
                var offer = state.Shop.Offers.FirstOrDefault(o => string.Equals(o.OfferId, cmd.TargetId, StringComparison.Ordinal));
                if (offer != null)
                {
                    if (offer.Kind == OfficialShopItemKind.Relic) return (1020L, 8);
                    if (offer.Kind == OfficialShopItemKind.NodeBuff)
                    {
                        if (string.Equals(offer.DefinitionId, NodeBuffIds.FirstCrystal, StringComparison.Ordinal)) return (980L, 8);
                        return (600L, 5);
                    }
                    if (offer.Kind == OfficialShopItemKind.Card)
                    {
                        long val = ScoreCardForSynergyDeck(state, offer.DefinitionId);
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
            bool safeHp = state.MaxHp > 0 && state.Hp * 100 >= state.MaxHp * 65;

            switch (evId)
            {
                case "EVT_WANDER_MERCHANT":
                    if (opt == 1) return (920L, 8); // 클래스 시너지 카드 3택1 확보
                    return (opt == 3 ? 600L : 350L, 5);

                case "EVT_SOUL_PRISON":
                    if (opt == 1 && safeHp) return (840L, 8);
                    if (opt == 2 && !safeHp) return (920L, 8);
                    return (520L, 5);

                case "EVT_CURSED_CHEST":
                    return (opt == 2 ? 840L : opt == 1 && safeHp ? 780L : 460L, 7);

                case "EVT_FORGOTTEN_SHRINE":
                    if (opt == 2 && cmd.RemoveCardInstanceId.HasValue && state.Deck.Count > 1)
                    {
                        var rm = Knowledge.GetCard(cmd.CardId);
                        if (rm != null && rm.IsCurse) return (1100L, 9);
                    }
                    if (opt == 1 && !safeHp) return (900L, 8);
                    return (opt == 3 ? 640L : 520L, 6);

                default:
                    return (opt == 3 ? 650L : 420L, 5);
            }
        }

        private (long Score, int Tier) EvaluateDiscardChoice(OfficialSimState state, OfficialSimCommand cmd)
        {
            if (cmd.Kind != OfficialSimCommandKind.ResolveDiscard) return (0L, 0);
            var info = Knowledge.GetCard(cmd.CardId);
            if (info == null) return (100L, 1);
            if (info.IsCurse) return (2000L, 10);
            long keepValue = ScoreCardForSynergyDeck(state, cmd.CardId);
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
