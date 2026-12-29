using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// IMP-060 공통 실행 기반 검증 전용 스크립트 명령 공급자.
    /// 후속 제품 정책(BOT-TEMPO·BOT-SURVIVE·BOT-SYNERGY)이 아니다.
    /// </summary>
    public sealed class ScriptedCommandPolicy : IOfficialSimulationPolicy
    {
        private readonly Queue<Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>> _steps;
        private readonly Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand> _fallback;

        public string PolicyId { get; }
        public string PolicyVersion => "test-1.0";

        public ScriptedCommandPolicy(
            string policyId,
            IEnumerable<Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>> steps,
            Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand> fallback = null)
        {
            PolicyId = string.IsNullOrWhiteSpace(policyId) ? "test-scripted" : policyId;
            _steps = new Queue<Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>>(steps ?? Array.Empty<Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>>());
            _fallback = fallback ?? ((_, legal) => legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.EndTurn) ?? legal.FirstOrDefault());
        }

        public void BeginRun(OfficialSimRunContext context) { }
        public void BeginBattle(OfficialSimBattleContext context) { }

        public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands)
        {
            if (_steps.Count > 0) return _steps.Dequeue()(state, legalCommands);
            return _fallback(state, legalCommands);
        }
    }

    /// <summary>
    /// IMP-060 검증 전용 최소 결정적 시험 정책.
    /// 합법 명령 목록에서 기계적·결정적 순서(카드 사용 → 공식 자동 공격 → 턴 종료; 비전투는 안전 기본 선택)만 선택한다.
    /// 후속 IMP-061A의 독립 봇 정책(BOT-TEMPO·BOT-SURVIVE·BOT-SYNERGY)이 아니며,
    /// 자연 진행 밸런스 승률 증거로 사용하지 않는다.
    /// </summary>
    public sealed class MinimalOfficialTestPolicy : IOfficialSimulationPolicy
    {
        private readonly bool _skipShopPurchases;
        private readonly bool _useAutoAttack;
        private readonly bool _preferTrapsFirst;

        public string PolicyId { get; }
        public string PolicyVersion => "test-minimal-1.0";

        public MinimalOfficialTestPolicy(
            string policyId = "test-minimal-deterministic",
            bool skipShopPurchases = true,
            bool useAutoAttack = true,
            bool preferTrapsFirst = false)
        {
            PolicyId = string.IsNullOrWhiteSpace(policyId) ? "test-minimal-deterministic" : policyId;
            _skipShopPurchases = skipShopPurchases;
            _useAutoAttack = useAutoAttack;
            _preferTrapsFirst = preferTrapsFirst;
        }

        public void BeginRun(OfficialSimRunContext context) { }
        public void BeginBattle(OfficialSimBattleContext context) { }

        public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands)
        {
            if (legalCommands == null || legalCommands.Count == 0) return null;

            switch (state.Phase)
            {
                case OfficialSimPhase.Map:
                    return FirstOf(legalCommands, OfficialSimCommandKind.EnterNode) ?? legalCommands[0];

                case OfficialSimPhase.BattleChoice:
                    return FirstOf(legalCommands, OfficialSimCommandKind.ResolveDiscard) ?? legalCommands[0];

                case OfficialSimPhase.Battle:
                {
                    if (_preferTrapsFirst)
                    {
                        var trap = legalCommands.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.PlayCard && c.CardInputType == CardInputType.Trap);
                        if (trap != null) return trap;
                    }
                    // 저주 카드를 불필요하게 먼저 고르지 않고, 소환·스킬·함정 카드를 정해진 키 순으로 선택한다.
                    var nonCursePlay = legalCommands.FirstOrDefault(c =>
                        c.Kind == OfficialSimCommandKind.PlayCard && c.CardInputType != CardInputType.Curse);
                    if (nonCursePlay != null) return nonCursePlay;

                    if (_useAutoAttack)
                    {
                        var autoAll = FirstOf(legalCommands, OfficialSimCommandKind.AutoAttackAll);
                        if (autoAll != null) return autoAll;
                    }
                    else
                    {
                        var attack = FirstOf(legalCommands, OfficialSimCommandKind.Attack);
                        if (attack != null) return attack;
                    }

                    return FirstOf(legalCommands, OfficialSimCommandKind.EndTurn) ?? legalCommands[0];
                }

                case OfficialSimPhase.BattleReward:
                    return FirstOf(legalCommands, OfficialSimCommandKind.ConfirmRewardCard)
                        ?? FirstOf(legalCommands, OfficialSimCommandKind.SkipRewardCard)
                        ?? legalCommands[0];

                case OfficialSimPhase.EventSpecialBattleReward:
                    return FirstOf(legalCommands, OfficialSimCommandKind.ConfirmSpecialRewardCard)
                        ?? FirstOf(legalCommands, OfficialSimCommandKind.SkipSpecialRewardCard)
                        ?? legalCommands[0];

                case OfficialSimPhase.Shop:
                    if (_skipShopPurchases)
                        return FirstOf(legalCommands, OfficialSimCommandKind.ShopLeave)
                            ?? FirstOf(legalCommands, OfficialSimCommandKind.ShopCancelLethalRemove)
                            ?? legalCommands[0];
                    return FirstOf(legalCommands, OfficialSimCommandKind.ShopBuyOffer)
                        ?? FirstOf(legalCommands, OfficialSimCommandKind.ShopLeave)
                        ?? legalCommands[0];

                case OfficialSimPhase.Rest:
                    return FirstOf(legalCommands, OfficialSimCommandKind.RestHeal)
                        ?? FirstOf(legalCommands, OfficialSimCommandKind.RestAcquireBuff)
                        ?? FirstOf(legalCommands, OfficialSimCommandKind.RestPurifyDebuff)
                        ?? FirstOf(legalCommands, OfficialSimCommandKind.CompleteNode)
                        ?? legalCommands[0];

                case OfficialSimPhase.Event:
                {
                    var complete = FirstOf(legalCommands, OfficialSimCommandKind.CompleteNode);
                    if (complete != null) return complete;
                    // 안전한 마지막 선택지(대부분 3번 거절/떠나기)를 결정적으로 고른다.
                    var lastOption = legalCommands
                        .Where(c => c.Kind == OfficialSimCommandKind.EventSelectOption)
                        .OrderByDescending(c => c.ChoiceIndex ?? 0)
                        .ThenBy(c => c.Key, StringComparer.Ordinal)
                        .FirstOrDefault();
                    return lastOption ?? legalCommands[0];
                }

                case OfficialSimPhase.EventCardChoice:
                    return FirstOf(legalCommands, OfficialSimCommandKind.EventChooseCard)
                        ?? FirstOf(legalCommands, OfficialSimCommandKind.EventSkipCard)
                        ?? legalCommands[0];

                case OfficialSimPhase.EventIntermediateChoice:
                    return FirstOf(legalCommands, OfficialSimCommandKind.EventIntermediateChoice) ?? legalCommands[0];

                case OfficialSimPhase.EventLethalConfirm:
                    return FirstOf(legalCommands, OfficialSimCommandKind.EventCancelLethal) ?? legalCommands[0];

                default:
                    return FirstOf(legalCommands, OfficialSimCommandKind.CompleteNode) ?? legalCommands[0];
            }
        }

        private static OfficialSimCommand FirstOf(IReadOnlyList<OfficialSimCommand> legal, OfficialSimCommandKind kind) =>
            legal.FirstOrDefault(c => c.Kind == kind);
    }
}
