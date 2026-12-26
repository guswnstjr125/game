using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    public enum RestScreenPhase
    {
        /// <summary>회복 선택지를 보여 준다. 회복이 안 되면 [계속]만 보인다 (D-69).</summary>
        Choosing,
        /// <summary>회복을 골랐다. 회복 후 HP 미리보기를 보여 주고 확정을 기다린다. 아직 런은 바뀌지 않았다.</summary>
        PreviewHeal,
        /// <summary>확정됨. 결과를 보여 주고 [계속]을 기다린다.</summary>
        Result
    }

    /// <summary>휴식 확정 결과. 맵은 이 값을 받은 뒤 노드를 완료한다 (`37` §2.4).</summary>
    public sealed class RestScreenResult
    {
        public string NodeId;
        public bool Healed;
        /// <summary>선택지가 없어 [계속]만 눌렀다 (D-69).</summary>
        public bool ContinuedOnly;
        public int HpBefore;
        public int HpAfter;
        public int MaxHp;
    }

    public sealed class RestScreenSnapshot
    {
        public string NodeId;
        public int Hp;
        public int MaxHp;
        public RestScreenPhase Phase;
        public bool CanHeal;
        public int HealAmount;
        /// <summary>회복하면 되는 HP: min(MaxHp, Hp + HealAmount).</summary>
        public int HealPreviewHp;
        public bool ContinueOnly;
        public bool CanConfirm;
        public RestScreenResult Result;
    }

    /// <summary>
    /// 휴식 화면 (`37` §2.4·§2.9, D-31·D-69, `32` REST-01). 규칙은 <see cref="RestFlow"/>를 그대로 부르고 새 규칙은 두지 않는다.
    /// 선택 → 확정 → 결과 → [계속]. 확정 전에는 런이 바뀌지 않고, 회복·계속은 한 번만 적용된다.
    /// 노드 완료(<see cref="RunFlow.CompleteNode"/>)는 [계속]에서 부르는 <c>onComplete</c>를 받은 맵이 한다.
    /// </summary>
    public sealed class RestScreenSession
    {
        readonly RunState _run;
        readonly GameDataLoadResult _data;
        readonly Action<RestScreenResult> _onComplete;
        readonly Func<string, string> _nameOf;
        readonly string _nodeId;
        bool _completed;

        public RestScreenPhase Phase { get; private set; } = RestScreenPhase.Choosing;
        public RestScreenResult Result { get; private set; }
        public bool Completed => _completed;

        /// <param name="run">현재 노드가 휴식 노드인 런. 확정 때 이 객체를 바꾼다.</param>
        /// <param name="onComplete">결과에서 [계속]을 누르면 한 번 부른다.</param>
        /// <param name="nameOf">카드 ID → 표시 이름. 없으면 ID를 그대로 쓴다.</param>
        public RestScreenSession(RunState run, GameDataLoadResult data, Action<RestScreenResult> onComplete = null, Func<string, string> nameOf = null)
        {
            _run = run ?? throw new ArgumentNullException(nameof(run));
            _data = data ?? throw new ArgumentNullException(nameof(data));
            if (run.Outcome != RunOutcome.InProgress) throw new ArgumentException("끝난 런이다", nameof(run));
            if (RunMap.KindOf(run) != NodeKind.Rest)
                throw new ArgumentException(run.CurrentNodeId + "은 휴식 노드가 아니다", nameof(run));
            _nodeId = run.CurrentNodeId;
            _onComplete = onComplete;
            _nameOf = nameOf ?? (id => id);
        }

        /// <summary>D-84 복구: 결과만 복원하며 HP나 카드를 다시 바꾸지 않는다.</summary>
        public static RestScreenSession RestorePending(RunState run, GameDataLoadResult data, RestPendingDTO pending, Action<RestScreenResult> onComplete = null, Func<string, string> nameOf = null)
        {
            if (pending == null) throw new ArgumentNullException(nameof(pending));
            if (pending.NodeId != run?.CurrentNodeId || pending.HpAfter != run.CurrentHp || pending.MaxHp != run.MaxHp)
                throw new InvalidOperationException("rest pending does not match run");
            if (pending.Upgraded)
                throw new InvalidOperationException("rest upgrade is no longer supported (LG-03)");
            var session = new RestScreenSession(run, data, onComplete, nameOf)
            {
                Phase = RestScreenPhase.Result,
                Result = new RestScreenResult { NodeId = pending.NodeId, Healed = pending.Healed, ContinuedOnly = pending.ContinuedOnly, HpBefore = pending.HpBefore, HpAfter = pending.HpAfter, MaxHp = pending.MaxHp }
            };
            return session;
        }

        bool IsOfficialRest => _run.Map != null;

        RestOptions Options
        {
            get
            {
                if (!IsOfficialRest) return RestFlow.Options(_run, _data);
                var preview = OfficialRestFlow.PreviewHeal(_run);
                bool consumed = _run.Outcome != RunOutcome.InProgress
                    || _run.IsNodeCompleted(_nodeId)
                    || _run.ConsumedRestNodeIds.Contains(_nodeId)
                    || _run.HasConfirmedNodeEffect(_nodeId);
                return new RestOptions
                {
                    CanHeal = !consumed && preview.CanHeal,
                    HealAmount = preview.Requested,
                    CanPurify = false
                };
            }
        }

        public bool ChooseHeal()
        {
            if (Phase != RestScreenPhase.Choosing || !Options.CanHeal) return false;
            Phase = RestScreenPhase.PreviewHeal;
            return true;
        }

        /// <summary>선택을 취소하고 선택지로 돌아간다. 런은 바뀌지 않았다.</summary>
        public bool Back()
        {
            if (Phase != RestScreenPhase.PreviewHeal) return false;
            Phase = RestScreenPhase.Choosing;
            return true;
        }

        bool CanConfirm => Phase == RestScreenPhase.PreviewHeal;

        /// <summary>마지막 확인. <see cref="RestFlow"/>가 성공할 때만 런을 바꾸고 결과로 간다.</summary>
        public bool Confirm()
        {
            if (!CanConfirm) return false;
            int before = _run.CurrentHp;
            var result = new RestScreenResult { NodeId = _nodeId, HpBefore = before, MaxHp = _run.MaxHp };
            if (IsOfficialRest)
            {
                if (!OfficialRestFlow.TryEnterOrGetSession(_run, _run.RunId, _nodeId, out var officialSession, out _))
                    return false;
                if (!OfficialRestFlow.TryHeal(_run, _run.RunId, _nodeId, officialSession.SessionId, out var healResult, out _))
                    return false;
                result.HpBefore = healResult.HpBefore;
                result.MaxHp = healResult.EffectiveMaxHp;
            }
            else
            {
                if (!RestFlow.Heal(_run, _data)) return false;
            }
            result.Healed = true;
            result.HpAfter = _run.CurrentHp;
            Result = result;
            Phase = RestScreenPhase.Result;
            return true;
        }

        /// <summary>
        /// [계속]. 결과에서, 또는 회복이 안 될 때 선택지에서 누른다 (D-69). onComplete를 한 번만 부른다.
        /// </summary>
        public bool Continue()
        {
            if (_completed) return false;
            if (Phase == RestScreenPhase.Choosing && Options.ContinueOnly)
            {
                Result = new RestScreenResult { NodeId = _nodeId, ContinuedOnly = true, HpBefore = _run.CurrentHp, HpAfter = _run.CurrentHp, MaxHp = _run.MaxHp };
                Phase = RestScreenPhase.Result;
            }
            else if (Phase != RestScreenPhase.Result)
            {
                return false;
            }
            RunProgression.RecordProductEffectConfirmation(_run, _nodeId, $"Rest:{_nodeId}:Continue", "Rest");
            _completed = true;
            _onComplete?.Invoke(Result);
            return true;
        }

        public RestScreenSnapshot Capture()
        {
            var o = Options;
            var officialPreview = IsOfficialRest ? OfficialRestFlow.PreviewHeal(_run) : null;
            int maxHp = officialPreview != null && officialPreview.EffectiveMaxHp > 0 ? officialPreview.EffectiveMaxHp : _run.MaxHp;
            int healPreviewHp = officialPreview != null
                ? officialPreview.CurrentHp + officialPreview.Actual
                : Math.Min(_run.MaxHp, _run.CurrentHp + o.HealAmount);
            return new RestScreenSnapshot
            {
                NodeId = _nodeId,
                Hp = _run.CurrentHp,
                MaxHp = maxHp,
                Phase = Phase,
                CanHeal = o.CanHeal,
                HealAmount = o.HealAmount,
                HealPreviewHp = healPreviewHp,
                ContinueOnly = o.ContinueOnly && Phase == RestScreenPhase.Choosing,
                CanConfirm = CanConfirm,
                Result = Result
            };
        }
    }
}
