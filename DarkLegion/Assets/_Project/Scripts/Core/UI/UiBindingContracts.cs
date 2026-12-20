using System;

namespace DarkLegion.Core
{
    /// <summary>
    /// Core 읽기 모델 발행 계약 (IMP-050A, RD-20 §14 P-01, RC-UI01·RC-UI02).
    /// UI는 이 인터페이스를 통해 정착된 Core 스냅숏만 읽으며 Core 내부 상태를 직접 변경하지 않는다.
    /// </summary>
    public interface IUiReadModelSource<out TSnapshot>
    {
        string SessionId { get; }
        long Revision { get; }
        bool IsClosed { get; }
        int ActiveSubscriberCount { get; }
        TSnapshot CaptureSnapshot();
        event Action<TSnapshot> SnapshotChanged;
    }

    /// <summary>
    /// Core 세션의 정착 스냅숏을 UI 읽기 모델로 발행하는 채널 (UnityEngine 비의존, C# 9).
    /// 승인된 명령 실행 뒤 <see cref="PublishSettled"/>로만 스냅숏을 전파한다.
    /// </summary>
    public sealed class UiReadModelChannel<TSnapshot> : IUiReadModelSource<TSnapshot>, IDisposable
    {
        readonly Func<TSnapshot> _capture;
        Action<TSnapshot> _snapshotChanged;
        int _subscriberCount;
        bool _closed;

        public string SessionId { get; }
        public long Revision { get; private set; }
        public bool IsClosed => _closed;
        public int ActiveSubscriberCount => _subscriberCount;

        public UiReadModelChannel(string sessionId, Func<TSnapshot> capture)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
                throw new ArgumentException("sessionId must not be empty", nameof(sessionId));
            _capture = capture ?? throw new ArgumentNullException(nameof(capture));
            SessionId = sessionId;
        }

        public event Action<TSnapshot> SnapshotChanged
        {
            add
            {
                if (_closed || value == null) return;
                _snapshotChanged += value;
                _subscriberCount++;
            }
            remove
            {
                if (value == null || _snapshotChanged == null) return;
                var before = _snapshotChanged;
                _snapshotChanged -= value;
                if (!ReferenceEquals(before, _snapshotChanged) && _subscriberCount > 0)
                    _subscriberCount--;
            }
        }

        public TSnapshot CaptureSnapshot() => _capture();

        /// <summary>Core 정착 상태를 캡처해 리비전을 증가시키고 현재 활성 구독자에게만 전파한다.</summary>
        public TSnapshot PublishSettled()
        {
            if (_closed)
                throw new InvalidOperationException($"UI read-model session '{SessionId}' is closed.");
            Revision++;
            var snapshot = _capture();
            var handler = _snapshotChanged;
            handler?.Invoke(snapshot);
            return snapshot;
        }

        /// <summary>세션을 종료하고 모든 구독을 해제해 이후 오래된 세션 콜백을 차단한다 (RC-UI02).</summary>
        public void CloseSession()
        {
            if (_closed) return;
            _closed = true;
            _snapshotChanged = null;
            _subscriberCount = 0;
        }

        public void Dispose() => CloseSession();
    }

    /// <summary>
    /// 화면 생명주기 단위 구독·재바인딩·새 세션 초기화 관리자 (IMP-050A, RC-UI01·RC-UI02).
    /// 재바인딩·화면 전환·파괴 시 이전 구독과 이전 세션 상태를 0건으로 정리한다.
    /// </summary>
    public sealed class UiBindingScope<TSnapshot> : IDisposable
    {
        IUiReadModelSource<TSnapshot> _source;
        Action<TSnapshot> _onApply;
        Action<TSnapshot> _boundHandler;

        public bool IsBound => _source != null;
        public bool IsBoundToOpenSession => _source != null && !_source.IsClosed;
        public string BoundSessionId { get; private set; }
        public long LastAppliedRevision { get; private set; }
        public TSnapshot CurrentSnapshot { get; private set; }
        public int ReceivedNotificationCount { get; private set; }

        /// <summary>
        /// 새 Core 읽기 모델 소스에 바인딩한다. 기존 바인딩이 있으면 먼저 구독과 이전 상태를 완전히 해제한다.
        /// 최초 바인딩 직후 Core 정착 스냅숏을 즉시 동기화한다 (RC-UI01·RC-UI02).
        /// </summary>
        public void Bind(IUiReadModelSource<TSnapshot> source, Action<TSnapshot> onApply)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (onApply == null) throw new ArgumentNullException(nameof(onApply));
            if (source.IsClosed)
                throw new InvalidOperationException($"Cannot bind to closed UI session '{source.SessionId}'.");

            Unbind();

            _source = source;
            _onApply = onApply;
            BoundSessionId = source.SessionId;
            ReceivedNotificationCount = 0;

            var capturedSource = source;
            _boundHandler = snap => HandleSnapshot(capturedSource, snap);
            _source.SnapshotChanged += _boundHandler;

            var initial = _source.CaptureSnapshot();
            ApplyAuthoritative(initial, _source.Revision);
        }

        /// <summary>
        /// UI 표시가 Core와 불일치할 때 Core 정착 스냅숏을 다시 조회해 강제 동기화한다 (RD-20 §14 P-01, RC-UI01).
        /// </summary>
        public bool ReconcileWithCore()
        {
            if (_source == null || _source.IsClosed || _onApply == null) return false;
            var authoritative = _source.CaptureSnapshot();
            ApplyAuthoritative(authoritative, _source.Revision);
            return true;
        }

        /// <summary>구독을 해제하고 이전 세션 참조와 상태를 모두 초기화한다 (RC-UI02).</summary>
        public void Unbind()
        {
            if (_source != null && _boundHandler != null)
                _source.SnapshotChanged -= _boundHandler;
            _source = null;
            _onApply = null;
            _boundHandler = null;
            BoundSessionId = null;
            LastAppliedRevision = 0;
            CurrentSnapshot = default;
        }

        public void Dispose() => Unbind();

        void HandleSnapshot(IUiReadModelSource<TSnapshot> sender, TSnapshot snapshot)
        {
            if (!ReferenceEquals(sender, _source) || _source == null || _source.IsClosed || _onApply == null)
                return;
            ReceivedNotificationCount++;
            ApplyAuthoritative(snapshot, _source.Revision);
        }

        void ApplyAuthoritative(TSnapshot snapshot, long revision)
        {
            CurrentSnapshot = snapshot;
            LastAppliedRevision = revision;
            _onApply?.Invoke(snapshot);
        }
    }
}
