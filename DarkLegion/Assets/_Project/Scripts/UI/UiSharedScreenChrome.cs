using System;
using DarkLegion.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DarkLegion.UI
{
    /// <summary>공통 uGUI 화면 크롬의 읽기 전용 표시 스냅숏 (IMP-050A).</summary>
    public sealed class SharedScreenDisplayModel
    {
        public string ScreenId;
        public string HeaderText;
        public string BodyText;
        public string NoticeText;
        public string PrimaryActionLabel;
        public bool PrimaryActionEnabled;
        public string SecondaryActionLabel;
        public bool SecondaryActionEnabled;
    }

    /// <summary>
    /// IMP-050A 공통 uGUI 화면 프리팹(SharedScreenRoot.prefab)에 부착되는 바인딩 컴포넌트.
    /// Core 정착 스냅숏만 표시하며, 입력은 승인된 명령 콜백 경계로만 전달한다 (RC-UI01·RC-UI02).
    /// </summary>
    public sealed class UiSharedScreenChrome : UiScreenBindingBehaviour<SharedScreenDisplayModel>
    {
        [SerializeField] TMP_Text _headerLabel;
        [SerializeField] TMP_Text _bodyLabel;
        [SerializeField] TMP_Text _noticeLabel;
        [SerializeField] Button _primaryButton;
        [SerializeField] TMP_Text _primaryButtonLabel;
        [SerializeField] Button _secondaryButton;
        [SerializeField] TMP_Text _secondaryButtonLabel;

        Action _onPrimaryCommand;
        Action _onSecondaryCommand;
        Button _boundPrimaryButton;
        Button _boundSecondaryButton;

        public TMP_Text HeaderLabel => _headerLabel;
        public TMP_Text BodyLabel => _bodyLabel;
        public TMP_Text NoticeLabel => _noticeLabel;
        public Button PrimaryButton => _primaryButton;
        public Button SecondaryButton => _secondaryButton;

        /// <summary>프리팹 생성 또는 코드 조립 시 필수 uGUI 참조를 연결한다. 버튼 참조가 바뀌면 기존 리스너를 먼저 정리한다.</summary>
        public void ConfigureReferences(
            TMP_Text headerLabel,
            TMP_Text bodyLabel,
            TMP_Text noticeLabel,
            Button primaryButton,
            TMP_Text primaryButtonLabel,
            Button secondaryButton,
            TMP_Text secondaryButtonLabel)
        {
            if (!ReferenceEquals(_primaryButton, primaryButton) || !ReferenceEquals(_secondaryButton, secondaryButton))
                ClearCommandListeners();

            _headerLabel = headerLabel;
            _bodyLabel = bodyLabel;
            _noticeLabel = noticeLabel;
            _primaryButton = primaryButton;
            _primaryButtonLabel = primaryButtonLabel;
            _secondaryButton = secondaryButton;
            _secondaryButtonLabel = secondaryButtonLabel;
        }

        /// <summary>승인된 명령 경계 콜백을 등록한다. 자신이 등록한 기존 리스너만 먼저 제거해 중복 콜백을 차단한다.</summary>
        public void BindCommands(Action onPrimaryCommand, Action onSecondaryCommand = null)
        {
            ClearCommandListeners();
            _onPrimaryCommand = onPrimaryCommand;
            _onSecondaryCommand = onSecondaryCommand;

            if (_primaryButton != null && _onPrimaryCommand != null)
            {
                _primaryButton.onClick.AddListener(InvokePrimaryCommand);
                _boundPrimaryButton = _primaryButton;
            }
            if (_secondaryButton != null && _onSecondaryCommand != null)
            {
                _secondaryButton.onClick.AddListener(InvokeSecondaryCommand);
                _boundSecondaryButton = _secondaryButton;
            }
        }

        protected override void OnApplyAuthoritativeSnapshot(SharedScreenDisplayModel snapshot)
        {
            if (snapshot == null)
            {
                OnClearDisplay();
                return;
            }
            if (_headerLabel != null) _headerLabel.text = snapshot.HeaderText ?? string.Empty;
            if (_bodyLabel != null) _bodyLabel.text = snapshot.BodyText ?? string.Empty;
            if (_noticeLabel != null) _noticeLabel.text = snapshot.NoticeText ?? string.Empty;
            if (_primaryButtonLabel != null) _primaryButtonLabel.text = snapshot.PrimaryActionLabel ?? string.Empty;
            if (_primaryButton != null) _primaryButton.interactable = snapshot.PrimaryActionEnabled;
            if (_secondaryButtonLabel != null) _secondaryButtonLabel.text = snapshot.SecondaryActionLabel ?? string.Empty;
            if (_secondaryButton != null) _secondaryButton.interactable = snapshot.SecondaryActionEnabled;
        }

        protected override void OnClearDisplay()
        {
            ClearCommandListeners();
            if (_headerLabel != null) _headerLabel.text = string.Empty;
            if (_bodyLabel != null) _bodyLabel.text = string.Empty;
            if (_noticeLabel != null) _noticeLabel.text = string.Empty;
            if (_primaryButtonLabel != null) _primaryButtonLabel.text = string.Empty;
            if (_primaryButton != null) _primaryButton.interactable = false;
            if (_secondaryButtonLabel != null) _secondaryButtonLabel.text = string.Empty;
            if (_secondaryButton != null) _secondaryButton.interactable = false;
        }

        void ClearCommandListeners()
        {
            _onPrimaryCommand = null;
            _onSecondaryCommand = null;
            if (_boundPrimaryButton != null)
            {
                _boundPrimaryButton.onClick.RemoveListener(InvokePrimaryCommand);
                _boundPrimaryButton = null;
            }
            if (_boundSecondaryButton != null)
            {
                _boundSecondaryButton.onClick.RemoveListener(InvokeSecondaryCommand);
                _boundSecondaryButton = null;
            }
        }

        void InvokePrimaryCommand()
        {
            if (!IsBoundToOpenSession) return;
            _onPrimaryCommand?.Invoke();
        }

        void InvokeSecondaryCommand()
        {
            if (!IsBoundToOpenSession) return;
            _onSecondaryCommand?.Invoke();
        }
    }
}
