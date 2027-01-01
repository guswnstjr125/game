using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 정책이 고른 공격·희생이 그 정책의 공식 보호 조건(RD-21 §20.2)을 지켰는지 세는 값 (IMP-062 EXEC-02).
    /// 정책의 점수를 쓰지 않고 공개된 전투 상태만으로 다시 판정한다. 선택과 결과는 바꾸지 않는다.
    /// </summary>
    public sealed class OfficialPolicyConduct
    {
        public int Attacks { get; internal set; }
        public int AutoAttacks { get; internal set; }
        /// <summary>보호 대상이 반격으로 죽을 공격을 자동 공격으로 실행한 횟수. 0이어야 한다.</summary>
        public int AutoAttackBypasses { get; internal set; }
        /// <summary>피해가 커서 정책이 손해를 알고 고른 개별 공격. 우회가 아니라 정책의 교환 판단이다.</summary>
        public int WeighedTrades { get; internal set; }
        public int Sacrifices { get; internal set; }
        public int TokenOnlySacrifices { get; internal set; }
        /// <summary>안전하게 공격할 수 있던 비토큰 아군을 공격시키지 않고 희생한 횟수. 시너지 정책에서는 0이어야 한다.</summary>
        public int SacrificesBeforeSafeAttack { get; internal set; }

        internal void Add(OfficialPolicyConduct other)
        {
            Attacks += other.Attacks;
            AutoAttacks += other.AutoAttacks;
            AutoAttackBypasses += other.AutoAttackBypasses;
            WeighedTrades += other.WeighedTrades;
            Sacrifices += other.Sacrifices;
            TokenOnlySacrifices += other.TokenOnlySacrifices;
            SacrificesBeforeSafeAttack += other.SacrificesBeforeSafeAttack;
        }

        internal void Observe(string policyId, OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal, OfficialSimCommand chosen, OfficialPublicCatalogKnowledge knowledge)
        {
            if (state?.Battle == null || chosen == null) return;
            var obs = OfficialBattleObservation.Analyze(state.Battle);
            switch (chosen.Kind)
            {
                case OfficialSimCommandKind.Attack:
                    Attacks++;
                    if (LosesProtected(policyId, state.ClassId, obs, chosen.AttackerUnitId, chosen.TargetUnitId, knowledge)) WeighedTrades++;
                    break;
                case OfficialSimCommandKind.AutoAttackStep:
                    AutoAttacks++;
                    if (LosesProtected(policyId, state.ClassId, obs, chosen.AttackerUnitId, chosen.TargetUnitId, knowledge)) AutoAttackBypasses++;
                    break;
                case OfficialSimCommandKind.AutoAttackAll:
                    // 이어지는 공격을 중간에 다시 고를 수 없으므로, 공격할 수 있는 아군 가운데 하나라도 위험하면 우회로 센다.
                    AutoAttacks++;
                    if (legal.Any(c => c.Kind == OfficialSimCommandKind.Attack && LosesProtected(policyId, state.ClassId, obs, c.AttackerUnitId, c.TargetUnitId, knowledge))) AutoAttackBypasses++;
                    break;
                case OfficialSimCommandKind.PlayCard:
                    ObserveSacrifice(obs, legal, chosen, knowledge);
                    break;
            }
        }

        private void ObserveSacrifice(OfficialBattleObservation obs, IReadOnlyList<OfficialSimCommand> legal, OfficialSimCommand chosen, OfficialPublicCatalogKnowledge knowledge)
        {
            if (chosen.CardInputType != CardInputType.Sacrifice && chosen.CardInputType != CardInputType.SacrificeEnemy
                && chosen.CardInputType != CardInputType.SacrificeReserve && chosen.CardInputType != CardInputType.OptionalSacrifice) return;
            var allies = chosen.PickKeys.Where(obs.AlliesById.ContainsKey).Select(k => obs.AlliesById[k]).ToArray();
            if (allies.Length == 0) return;
            Sacrifices++;
            var own = allies.Where(a => !(knowledge.GetMonster(a.DataId)?.IsToken ?? false)).ToArray();
            if (own.Length == 0) TokenOnlySacrifices++;
            if (legal.Any(c => c.Kind == OfficialSimCommandKind.Attack && own.Any(a => a.UnitId == c.AttackerUnitId) && !AttackerDies(obs, c.AttackerUnitId, c.TargetUnitId)))
                SacrificesBeforeSafeAttack++;
        }

        private static bool AttackerDies(OfficialBattleObservation obs, string attackerId, string targetId)
        {
            if (!obs.AlliesById.TryGetValue(attackerId ?? string.Empty, out var attacker) || !obs.EnemiesById.TryGetValue(targetId ?? string.Empty, out var target)) return false;
            return OfficialBattleObservation.EstimateAttackDamage(attacker, target) < OfficialBattleObservation.EffectiveHp(target)
                && OfficialBattleObservation.EstimateCounterDamage(target, attacker) >= OfficialBattleObservation.EffectiveHp(attacker);
        }

        private static bool LosesProtected(string policyId, string classId, OfficialBattleObservation obs, string attackerId, string targetId, OfficialPublicCatalogKnowledge knowledge)
        {
            if (!obs.AlliesById.TryGetValue(attackerId ?? string.Empty, out var attacker) || !AttackerDies(obs, attackerId, targetId)) return false;
            if (policyId == OfficialStrategyPolicyIds.Survive) return true;
            if (policyId != OfficialStrategyPolicyIds.Synergy) return false;
            return classId == "BEA" && attacker.Evolution != null || classId == "ELE" && knowledge.IsFusionMaterial(attacker.DataId);
        }
    }
}
