using System;
using DarkLegion.Core;
using UnityEngine;

namespace DarkLegion.UI
{
    /// <summary>
    /// Unity uGUI 화면과 Core 읽기 모델을 단방향으로 연결하는 공통 바인딩 기반 (IMP-050A, RC-UI01·RC-UI02).
    /// OnDisable·OnDestroy·재바인딩·새 세션 전환 시 이전 구독과 상태를 자동으로 해제한다.
    /// </summary>
    public abstract class UiScreenBindingBehaviour<TSnapshot> : MonoBehaviour
    {
        readonly UiBindingScope<TSnapshot> _scope = new UiBindingScope<TSnapshot>();

        public bool IsBound => _scope.IsBound;
        public bool IsBoundToOpenSession => _scope.IsBoundToOpenSession;
        public string BoundSessionId => _scope.BoundSessionId;
        public long LastAppliedRevision => _scope.LastAppliedRevision;
        public int ReceivedNotificationCount => _scope.ReceivedNotificationCount;
        public TSnapshot CurrentSnapshot => _scope.CurrentSnapshot;

        /// <summary>Core 읽기 모델 소스에 바인딩한다. 유효성 검사 후 기존 바인딩이 있으면 화면·명령까지 먼저 정리한다.</summary>
        public void Bind(IUiReadModelSource<TSnapshot> source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source.IsClosed)
                throw new InvalidOperationException($"Cannot bind to closed UI session '{source.SessionId}'.");

            if (_scope.IsBound)
                Unbind();

            _scope.Bind(source, OnApplyAuthoritativeSnapshot);
        }

        /// <summary>새 세션 시작 시 이전 표시 상태와 구독을 정리한 뒤 새 소스에 바인딩한다 (RC-UI02).</summary>
        public void ResetForNewSession(IUiReadModelSource<TSnapshot> newSource)
        {
            Unbind();
            if (newSource != null)
                Bind(newSource);
        }

        /// <summary>UI 표시를 Core 정착 스냅숏 권위로 재동기화한다 (RD-20 §14 P-01, RC-UI01).</summary>
        public bool ReconcileWithCore() => _scope.ReconcileWithCore();

        /// <summary>현재 구독을 해제하고 화면 표시 상태를 초기화한다 (RC-UI02).</summary>
        public void Unbind()
        {
            bool wasBound = _scope.IsBound;
            _scope.Unbind();
            if (wasBound)
                OnClearDisplay();
        }

        protected virtual void OnDisable()
        {
            Unbind();
        }

        protected virtual void OnDestroy()
        {
            Unbind();
        }

        /// <summary>정착된 Core 스냅숏을 uGUI에 반영한다. 이 메서드 안에서 Core 상태를 변경하지 않는다.</summary>
        protected abstract void OnApplyAuthoritativeSnapshot(TSnapshot snapshot);

        /// <summary>구독 해제 또는 새 세션 전환 시 이전 세션의 화면 표시를 비운다.</summary>
        protected abstract void OnClearDisplay();
    }
}
