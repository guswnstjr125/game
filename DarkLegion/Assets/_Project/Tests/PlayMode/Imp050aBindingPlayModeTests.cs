using System;
using System.Collections;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;
using UnityEditor;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// IMP-050A (#233) Unity PlayMode 검증:
    /// 공통 프리팹(SharedScreenRoot.prefab, SharedActionButton.prefab) 참조/Missing Script 0건,
    /// RC-UI01(Core 스냅숏 권위·명령 경계) 및 RC-UI02(OnDisable/Destroy/새 세션 구독 해제 0건·중복 콜백 0건).
    /// </summary>
    [Category("IMP_050A")]
    public sealed class Imp050aBindingPlayModeTests
    {
        const string ScreenRootPrefabPath = "Assets/_Project/Prefabs/UI/SharedScreenRoot.prefab";
        const string ActionButtonPrefabPath = "Assets/_Project/Prefabs/UI/SharedActionButton.prefab";

        GameObject _instance;

        [TearDown]
        public void TearDown()
        {
            if (_instance != null)
            {
                UnityEngine.Object.DestroyImmediate(_instance);
                _instance = null;
            }
        }

        [UnityTest]
        public IEnumerator SharedPrefabs_HaveZeroMissingScripts_AndValidCanvasScalerReferences()
        {
            var screenPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ScreenRootPrefabPath);
            var buttonPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ActionButtonPrefabPath);
            Assert.NotNull(screenPrefab, "SharedScreenRoot.prefab이 존재해야 한다");
            Assert.NotNull(buttonPrefab, "SharedActionButton.prefab이 존재해야 한다");

            AssertZeroMissingScripts(screenPrefab);
            AssertZeroMissingScripts(buttonPrefab);

            _instance = UnityEngine.Object.Instantiate(screenPrefab);
            yield return null;

            var scaler = _instance.GetComponent<CanvasScaler>();
            Assert.NotNull(scaler);
            Assert.AreEqual(CanvasScaler.ScaleMode.ScaleWithScreenSize, scaler.uiScaleMode);
            Assert.AreEqual(new Vector2(1920f, 1080f), scaler.referenceResolution);

            var chromeType = Type.GetType("DarkLegion.UI.UiSharedScreenChrome, Assembly-CSharp");
            Assert.NotNull(chromeType);
            var chrome = _instance.GetComponent(chromeType);
            Assert.NotNull(chrome, "SharedScreenRoot.prefab에 UiSharedScreenChrome이 부착되어 있어야 한다");
            Assert.NotNull(chromeType.GetProperty("HeaderLabel").GetValue(chrome));
            Assert.NotNull(chromeType.GetProperty("BodyLabel").GetValue(chrome));
            Assert.NotNull(chromeType.GetProperty("NoticeLabel").GetValue(chrome));
            Assert.NotNull(chromeType.GetProperty("PrimaryButton").GetValue(chrome));
            Assert.NotNull(chromeType.GetProperty("SecondaryButton").GetValue(chrome));
        }

        [UnityTest]
        public IEnumerator RC_UI01_And_RC_UI02_UnityLifecycle_BindReconcileDisableDestroyAndNewSession()
        {
            var screenPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ScreenRootPrefabPath);
            Assert.NotNull(screenPrefab);
            _instance = UnityEngine.Object.Instantiate(screenPrefab);
            yield return null;

            var chromeType = Type.GetType("DarkLegion.UI.UiSharedScreenChrome, Assembly-CSharp");
            var modelType = Type.GetType("DarkLegion.UI.SharedScreenDisplayModel, Assembly-CSharp");
            Assert.NotNull(chromeType);
            Assert.NotNull(modelType);
            var chrome = _instance.GetComponent(chromeType);
            var header = (TMP_Text)chromeType.GetProperty("HeaderLabel").GetValue(chrome);
            var primaryBtn = (Button)chromeType.GetProperty("PrimaryButton").GetValue(chrome);

            // Reflection으로 UiReadModelChannel<SharedScreenDisplayModel> 생성
            var channelType = typeof(UiReadModelChannel<>).MakeGenericType(modelType);
            string currentHeader = "SESSION-1-INIT";
            object MakeModel()
            {
                var m = Activator.CreateInstance(modelType);
                modelType.GetField("ScreenId").SetValue(m, "SCR-SHARED");
                modelType.GetField("HeaderText").SetValue(m, currentHeader);
                modelType.GetField("PrimaryActionLabel").SetValue(m, "확인");
                modelType.GetField("PrimaryActionEnabled").SetValue(m, true);
                return m;
            }
            var channel1 = CreateChannel(modelType, "UNITY-SES-1", () => MakeModel());

            // 1) RC-UI01: Bind -> Core 스냅숏 반영, 드리프트 시 ReconcileWithCore로 복구
            chromeType.GetMethod("Bind").Invoke(chrome, new[] { channel1 });
            Assert.AreEqual("SESSION-1-INIT", header.text);
            Assert.AreEqual(1, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(channel1));

            header.text = "DRIFTED-UI-TEXT";
            Assert.IsTrue((bool)chromeType.GetMethod("ReconcileWithCore").Invoke(chrome, null));
            Assert.AreEqual("SESSION-1-INIT", header.text, "RC-UI01: 불일치 시 Core 스냅숏 권위 우선");

            // 명령 경계: PrimaryButton 클릭 1회 -> 명령 콜백 1회
            int commandCalls = 0;
            Action primaryCmd = () =>
            {
                commandCalls++;
                currentHeader = "SESSION-1-UPDATED";
                channelType.GetMethod("PublishSettled").Invoke(channel1, null);
            };
            chromeType.GetMethod("BindCommands").Invoke(chrome, new object[] { primaryCmd, null });
            primaryBtn.onClick.Invoke();
            Assert.AreEqual(1, commandCalls);
            Assert.AreEqual("SESSION-1-UPDATED", header.text);

            // 2) RC-UI02: 새 세션 전환 -> 이전 세션 구독 0건, 새 세션 초기화
            string header2 = "SESSION-2-FRESH";
            var channel2 = CreateChannel(modelType, "UNITY-SES-2", () =>
            {
                var m = Activator.CreateInstance(modelType);
                modelType.GetField("HeaderText").SetValue(m, header2);
                modelType.GetField("PrimaryActionEnabled").SetValue(m, false);
                return m;
            });
            chromeType.GetMethod("ResetForNewSession").Invoke(chrome, new[] { channel2 });
            Assert.AreEqual(0, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(channel1), "RC-UI02: 이전 세션 구독 잔존 0건");
            Assert.AreEqual(1, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(channel2));
            Assert.AreEqual("SESSION-2-FRESH", header.text);

            // 이전 세션 발행 시 새 세션 화면 무영향
            currentHeader = "SESSION-1-STALE";
            channelType.GetMethod("PublishSettled").Invoke(channel1, null);
            Assert.AreEqual("SESSION-2-FRESH", header.text);

            // 3) RC-UI02: OnDisable (화면 비활성화/전환) -> 구독 0건, 표시 초기화
            _instance.SetActive(false);
            yield return null;
            Assert.AreEqual(0, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(channel2), "RC-UI02: OnDisable 시 구독 해제 0건");
            Assert.AreEqual(string.Empty, header.text);

            // 4) RC-UI02: 재활성화 + 재바인딩 + Destroy -> 구독 0건
            _instance.SetActive(true);
            yield return null;
            chromeType.GetMethod("Bind").Invoke(chrome, new[] { channel2 });
            Assert.AreEqual(1, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(channel2));
            UnityEngine.Object.DestroyImmediate(_instance);
            _instance = null;
            Assert.AreEqual(0, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(channel2), "RC-UI02: Destroy 시 구독 해제 0건");
        }

        [UnityTest]
        public IEnumerator F01_T01_T05_DirectBind_SessionAToB_ClearsStalePrimaryAndSecondaryCommands_AndAllowsNewCommands()
        {
            var screenPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ScreenRootPrefabPath);
            _instance = UnityEngine.Object.Instantiate(screenPrefab);
            yield return null;

            var chromeType = Type.GetType("DarkLegion.UI.UiSharedScreenChrome, Assembly-CSharp");
            var modelType = Type.GetType("DarkLegion.UI.SharedScreenDisplayModel, Assembly-CSharp");
            var channelType = typeof(UiReadModelChannel<>).MakeGenericType(modelType);
            var chrome = _instance.GetComponent(chromeType);
            var header = (TMP_Text)chromeType.GetProperty("HeaderLabel").GetValue(chrome);
            var primaryBtn = (Button)chromeType.GetProperty("PrimaryButton").GetValue(chrome);
            var secondaryBtn = (Button)chromeType.GetProperty("SecondaryButton").GetValue(chrome);

            var channelA = CreateChannel(modelType, "SES-A", () => MakeDisplayModel(modelType, "SES-A-HEADER", true, true));
            var channelB = CreateChannel(modelType, "SES-B", () => MakeDisplayModel(modelType, "SES-B-HEADER", true, true));

            int primaryACount = 0;
            int secondaryACount = 0;
            int primaryBCount = 0;
            int secondaryBCount = 0;

            // F01-T01: 최초 Bind + BindCommands 정상 동작
            chromeType.GetMethod("Bind").Invoke(chrome, new[] { channelA });
            chromeType.GetMethod("BindCommands").Invoke(chrome, new object[]
            {
                (Action)(() => primaryACount++),
                (Action)(() => secondaryACount++)
            });
            primaryBtn.onClick.Invoke();
            secondaryBtn.onClick.Invoke();
            Assert.AreEqual(1, primaryACount, "F01-T01: 세션 A Primary 1회 실행");
            Assert.AreEqual(1, secondaryACount, "F01-T01: 세션 A Secondary 1회 실행");

            // F01-T02 / F01-T03 / F01-T04: 세션 B로 직접 Bind (BindCommands 미호출) -> 이전 세션 명령 실행 0회
            chromeType.GetMethod("Bind").Invoke(chrome, new[] { channelB });
            Assert.AreEqual(0, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(channelA), "이전 세션 A 구독 0건");
            Assert.AreEqual(1, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(channelB), "새 세션 B 구독 1건");
            Assert.AreEqual("SES-B-HEADER", header.text, "새 세션 B 스냅숏 정상 표시");

            primaryBtn.onClick.Invoke();
            secondaryBtn.onClick.Invoke();
            Assert.AreEqual(1, primaryACount, "F01-T02/T04: 직접 Bind 후 세션 A Primary 명령 추가 실행 0회");
            Assert.AreEqual(1, secondaryACount, "F01-T03/T04: 직접 Bind 후 세션 A Secondary 명령 추가 실행 0회");

            // F01-T05: 새 세션 B 명령 등록 후 정상 실행
            chromeType.GetMethod("BindCommands").Invoke(chrome, new object[]
            {
                (Action)(() => primaryBCount++),
                (Action)(() => secondaryBCount++)
            });
            primaryBtn.onClick.Invoke();
            secondaryBtn.onClick.Invoke();
            Assert.AreEqual(1, primaryACount, "F01-T05: 세션 A Primary 잔존 실행 0회");
            Assert.AreEqual(1, secondaryACount, "F01-T05: 세션 A Secondary 잔존 실행 0회");
            Assert.AreEqual(1, primaryBCount, "F01-T05: 세션 B Primary 1회 실행");
            Assert.AreEqual(1, secondaryBCount, "F01-T05: 세션 B Secondary 1회 실행");
        }

        [UnityTest]
        public IEnumerator F01_T06_SameSessionRebind_ClearsPreviousCommands_AndPreventsDuplicateExecution()
        {
            var screenPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ScreenRootPrefabPath);
            _instance = UnityEngine.Object.Instantiate(screenPrefab);
            yield return null;

            var chromeType = Type.GetType("DarkLegion.UI.UiSharedScreenChrome, Assembly-CSharp");
            var modelType = Type.GetType("DarkLegion.UI.SharedScreenDisplayModel, Assembly-CSharp");
            var channelType = typeof(UiReadModelChannel<>).MakeGenericType(modelType);
            var chrome = _instance.GetComponent(chromeType);
            var primaryBtn = (Button)chromeType.GetProperty("PrimaryButton").GetValue(chrome);

            var channelA = CreateChannel(modelType, "SES-SAME", () => MakeDisplayModel(modelType, "SAME-HEADER", true, true));

            int oldCalls = 0;
            int newCalls = 0;
            chromeType.GetMethod("Bind").Invoke(chrome, new[] { channelA });
            chromeType.GetMethod("BindCommands").Invoke(chrome, new object[] { (Action)(() => oldCalls++), null });
            primaryBtn.onClick.Invoke();
            Assert.AreEqual(1, oldCalls);

            // 동일 세션 재바인딩: 구독 1건 유지, 이전 명령 정리
            chromeType.GetMethod("Bind").Invoke(chrome, new[] { channelA });
            Assert.AreEqual(1, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(channelA), "F01-T06: 동일 세션 재바인딩 시 구독자 1건 유지");
            primaryBtn.onClick.Invoke();
            Assert.AreEqual(1, oldCalls, "F01-T06: 동일 세션 재바인딩 후 재등록 전 이전 명령 실행 0회");

            // 새 명령 재등록 후 중복 실행 없이 1회만 실행
            chromeType.GetMethod("BindCommands").Invoke(chrome, new object[] { (Action)(() => newCalls++), null });
            primaryBtn.onClick.Invoke();
            Assert.AreEqual(1, oldCalls);
            Assert.AreEqual(1, newCalls, "F01-T06: 재등록 후 클릭당 1회 실행");
        }

        [UnityTest]
        public IEnumerator F01_T07_T08_T09_ResetForNewSession_OnDisable_OnDestroy_BlockStaleCommandsAndClearRefs()
        {
            var screenPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ScreenRootPrefabPath);
            _instance = UnityEngine.Object.Instantiate(screenPrefab);
            yield return null;

            var chromeType = Type.GetType("DarkLegion.UI.UiSharedScreenChrome, Assembly-CSharp");
            var modelType = Type.GetType("DarkLegion.UI.SharedScreenDisplayModel, Assembly-CSharp");
            var channelType = typeof(UiReadModelChannel<>).MakeGenericType(modelType);
            var chrome = _instance.GetComponent(chromeType);
            var primaryBtn = (Button)chromeType.GetProperty("PrimaryButton").GetValue(chrome);
            var secondaryBtn = (Button)chromeType.GetProperty("SecondaryButton").GetValue(chrome);

            var channelA = CreateChannel(modelType, "SES-RST-A", () => MakeDisplayModel(modelType, "A", true, true));
            var channelB = CreateChannel(modelType, "SES-RST-B", () => MakeDisplayModel(modelType, "B", true, true));

            int primaryACalls = 0;
            int secondaryACalls = 0;
            chromeType.GetMethod("Bind").Invoke(chrome, new[] { channelA });
            chromeType.GetMethod("BindCommands").Invoke(chrome, new object[]
            {
                (Action)(() => primaryACalls++),
                (Action)(() => secondaryACalls++)
            });

            // F01-T07: ResetForNewSession 이후 이전 명령 실행 0회
            chromeType.GetMethod("ResetForNewSession").Invoke(chrome, new[] { channelB });
            primaryBtn.onClick.Invoke();
            secondaryBtn.onClick.Invoke();
            Assert.AreEqual(0, primaryACalls, "F01-T07: ResetForNewSession 후 이전 Primary 실행 0회");
            Assert.AreEqual(0, secondaryACalls, "F01-T07: ResetForNewSession 후 이전 Secondary 실행 0회");

            // F01-T08: OnDisable 이후 이전 명령 실행 0회
            int primaryBCalls = 0;
            int secondaryBCalls = 0;
            chromeType.GetMethod("BindCommands").Invoke(chrome, new object[]
            {
                (Action)(() => primaryBCalls++),
                (Action)(() => secondaryBCalls++)
            });
            _instance.SetActive(false);
            yield return null;
            primaryBtn.onClick.Invoke();
            secondaryBtn.onClick.Invoke();
            Assert.AreEqual(0, primaryBCalls, "F01-T08: OnDisable 후 Primary 실행 0회");
            Assert.AreEqual(0, secondaryBCalls, "F01-T08: OnDisable 후 Secondary 실행 0회");
            Assert.AreEqual(0, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(channelB));

            // F01-T09: OnDestroy 이후 구독 및 명령 참조 정리
            _instance.SetActive(true);
            yield return null;
            chromeType.GetMethod("Bind").Invoke(chrome, new[] { channelB });
            chromeType.GetMethod("BindCommands").Invoke(chrome, new object[]
            {
                (Action)(() => primaryBCalls++),
                (Action)(() => secondaryBCalls++)
            });
            UnityEngine.Object.DestroyImmediate(_instance);
            _instance = null;
            Assert.AreEqual(0, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(channelB), "F01-T09: OnDestroy 후 구독 0건");
            var primaryField = chromeType.GetField("_onPrimaryCommand", BindingFlags.NonPublic | BindingFlags.Instance);
            var secondaryField = chromeType.GetField("_onSecondaryCommand", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNull(primaryField.GetValue(chrome), "F01-T09: OnDestroy 후 Primary 명령 참조 null");
            Assert.IsNull(secondaryField.GetValue(chrome), "F01-T09: OnDestroy 후 Secondary 명령 참조 null");
        }

        [UnityTest]
        public IEnumerator F01_T10_InvalidBindPreservesExistingSession_AndClosedSessionBlocksCommands()
        {
            var screenPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ScreenRootPrefabPath);
            _instance = UnityEngine.Object.Instantiate(screenPrefab);
            yield return null;

            var chromeType = Type.GetType("DarkLegion.UI.UiSharedScreenChrome, Assembly-CSharp");
            var modelType = Type.GetType("DarkLegion.UI.SharedScreenDisplayModel, Assembly-CSharp");
            var channelType = typeof(UiReadModelChannel<>).MakeGenericType(modelType);
            var chrome = _instance.GetComponent(chromeType);
            var header = (TMP_Text)chromeType.GetProperty("HeaderLabel").GetValue(chrome);
            var primaryBtn = (Button)chromeType.GetProperty("PrimaryButton").GetValue(chrome);
            var secondaryBtn = (Button)chromeType.GetProperty("SecondaryButton").GetValue(chrome);

            var channelA = CreateChannel(modelType, "SES-VALID", () => MakeDisplayModel(modelType, "VALID-HEADER", true, true));
            var closedChannel = CreateChannel(modelType, "SES-CLOSED", () => MakeDisplayModel(modelType, "CLOSED-HEADER", true, true));
            channelType.GetMethod("CloseSession").Invoke(closedChannel, null);

            int primaryCalls = 0;
            int secondaryCalls = 0;
            chromeType.GetMethod("Bind").Invoke(chrome, new[] { channelA });
            chromeType.GetMethod("BindCommands").Invoke(chrome, new object[]
            {
                (Action)(() => primaryCalls++),
                (Action)(() => secondaryCalls++)
            });

            // 유효하지 않은 Bind(null) 요청 -> 예외 발생, 기존 세션 A 상태·구독·명령 보호
            var nullEx = Assert.Throws<TargetInvocationException>(() => chromeType.GetMethod("Bind").Invoke(chrome, new object[] { null }));
            Assert.IsInstanceOf<ArgumentNullException>(nullEx.InnerException);
            Assert.AreEqual("VALID-HEADER", header.text, "Bind(null) 실패 후 기존 표시 유지");
            Assert.AreEqual(1, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(channelA), "Bind(null) 실패 후 기존 구독 유지");

            // 유효하지 않은 Bind(closed) 요청 -> 예외 발생, 기존 세션 A 상태·구독·명령 보호
            var closedEx = Assert.Throws<TargetInvocationException>(() => chromeType.GetMethod("Bind").Invoke(chrome, new[] { closedChannel }));
            Assert.IsInstanceOf<InvalidOperationException>(closedEx.InnerException);
            Assert.AreEqual("VALID-HEADER", header.text, "Bind(closed) 실패 후 기존 표시 유지");
            Assert.AreEqual(1, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(channelA), "Bind(closed) 실패 후 기존 구독 유지");

            primaryBtn.onClick.Invoke();
            Assert.AreEqual(1, primaryCalls, "유효하지 않은 Bind 시도 후에도 기존 활성 세션 명령은 정상 동작");

            // 활성 세션이 닫힌 경우 -> 닫힌 세션 명령 실행 차단
            channelType.GetMethod("CloseSession").Invoke(channelA, null);
            primaryBtn.onClick.Invoke();
            secondaryBtn.onClick.Invoke();
            Assert.AreEqual(1, primaryCalls, "F01-T10: 닫힌 세션 Primary 명령 추가 실행 0회");
            Assert.AreEqual(0, secondaryCalls, "F01-T10: 닫힌 세션 Secondary 명령 실행 0회");
        }

        [UnityTest]
        public IEnumerator F02_T01_T02_T03_RepeatedRebindAndCommandRegistration_ZeroLeakZeroDuplicate_CoreAuthorityPreserved()
        {
            var screenPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ScreenRootPrefabPath);
            _instance = UnityEngine.Object.Instantiate(screenPrefab);
            yield return null;

            var chromeType = Type.GetType("DarkLegion.UI.UiSharedScreenChrome, Assembly-CSharp");
            var modelType = Type.GetType("DarkLegion.UI.SharedScreenDisplayModel, Assembly-CSharp");
            var channelType = typeof(UiReadModelChannel<>).MakeGenericType(modelType);
            var chrome = _instance.GetComponent(chromeType);
            var header = (TMP_Text)chromeType.GetProperty("HeaderLabel").GetValue(chrome);
            var primaryBtn = (Button)chromeType.GetProperty("PrimaryButton").GetValue(chrome);

            // F02-T01: 반복 재바인딩 시 이전 구독 잔존 0건
            object prevChannel = null;
            for (int i = 0; i < 10; i++)
            {
                string label = $"SES-LOOP-{i}";
                var ch = CreateChannel(modelType, label, () => MakeDisplayModel(modelType, label, true, true));
                chromeType.GetMethod("Bind").Invoke(chrome, new[] { ch });
                if (prevChannel != null)
                    Assert.AreEqual(0, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(prevChannel), $"F02-T01: cycle {i} 이전 구독 0건");
                Assert.AreEqual(1, (int)channelType.GetProperty("ActiveSubscriberCount").GetValue(ch), $"F02-T01: cycle {i} 현재 구독 1건");
                prevChannel = ch;
            }

            // F02-T02: 반복 BindCommands 등록 시 클릭당 명령 1회
            int cmdCount = 0;
            for (int i = 0; i < 10; i++)
                chromeType.GetMethod("BindCommands").Invoke(chrome, new object[] { (Action)(() => cmdCount++), null });
            primaryBtn.onClick.Invoke();
            Assert.AreEqual(1, cmdCount, "F02-T02: 반복 명령 등록 후 클릭당 정확히 1회 실행");

            // F02-T03: Core 스냅숏 권위 및 재동기화 유지 (명령 유지)
            header.text = "DRIFTED";
            Assert.IsTrue((bool)chromeType.GetMethod("ReconcileWithCore").Invoke(chrome, null));
            Assert.AreEqual("SES-LOOP-9", header.text, "F02-T03: ReconcileWithCore로 Core 권위 복원");
            primaryBtn.onClick.Invoke();
            Assert.AreEqual(2, cmdCount, "F02-T03: ReconcileWithCore 후 활성 세션 명령 유지");
        }

        [UnityTest]
        public IEnumerator F03_T01_T02_T03_CommandListenerOwnership_RemovesOwnOnly_ProtectsExternal_AndCleansOnReconfigure()
        {
            var screenPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ScreenRootPrefabPath);
            _instance = UnityEngine.Object.Instantiate(screenPrefab);
            yield return null;

            var chromeType = Type.GetType("DarkLegion.UI.UiSharedScreenChrome, Assembly-CSharp");
            var modelType = Type.GetType("DarkLegion.UI.SharedScreenDisplayModel, Assembly-CSharp");
            var chrome = _instance.GetComponent(chromeType);
            var header = (TMP_Text)chromeType.GetProperty("HeaderLabel").GetValue(chrome);
            var body = (TMP_Text)chromeType.GetProperty("BodyLabel").GetValue(chrome);
            var notice = (TMP_Text)chromeType.GetProperty("NoticeLabel").GetValue(chrome);
            var primaryBtn = (Button)chromeType.GetProperty("PrimaryButton").GetValue(chrome);
            var secondaryBtn = (Button)chromeType.GetProperty("SecondaryButton").GetValue(chrome);
            var primaryLabel = primaryBtn.GetComponentInChildren<TMP_Text>();
            var secondaryLabel = secondaryBtn.GetComponentInChildren<TMP_Text>();

            var channelA = CreateChannel(modelType, "SES-OWN-A", () => MakeDisplayModel(modelType, "OWN-A", true, true));
            var channelB = CreateChannel(modelType, "SES-OWN-B", () => MakeDisplayModel(modelType, "OWN-B", true, true));

            // 다른 소유자의 런타임 리스너 등록 (예: 공통 SFX/관측 컴포넌트)
            int externalPrimaryCalls = 0;
            int externalSecondaryCalls = 0;
            primaryBtn.onClick.AddListener(() => externalPrimaryCalls++);
            secondaryBtn.onClick.AddListener(() => externalSecondaryCalls++);

            int ownPrimaryCalls = 0;
            int ownSecondaryCalls = 0;
            chromeType.GetMethod("Bind").Invoke(chrome, new[] { channelA });
            chromeType.GetMethod("BindCommands").Invoke(chrome, new object[]
            {
                (Action)(() => ownPrimaryCalls++),
                (Action)(() => ownSecondaryCalls++)
            });

            primaryBtn.onClick.Invoke();
            secondaryBtn.onClick.Invoke();
            Assert.AreEqual(1, ownPrimaryCalls);
            Assert.AreEqual(1, ownSecondaryCalls);
            Assert.AreEqual(1, externalPrimaryCalls);
            Assert.AreEqual(1, externalSecondaryCalls);

            // F03-T01 / F03-T02: 직접 재바인딩 시 자신의 리스너만 제거, 외부 리스너는 보호
            chromeType.GetMethod("Bind").Invoke(chrome, new[] { channelB });
            primaryBtn.onClick.Invoke();
            secondaryBtn.onClick.Invoke();
            Assert.AreEqual(1, ownPrimaryCalls, "F03-T01: 자신의 Primary 리스너 제거됨");
            Assert.AreEqual(1, ownSecondaryCalls, "F03-T01: 자신의 Secondary 리스너 제거됨");
            Assert.AreEqual(2, externalPrimaryCalls, "F03-T02: 다른 소유자의 Primary 런타임 리스너 보호");
            Assert.AreEqual(2, externalSecondaryCalls, "F03-T02: 다른 소유자의 Secondary 런타임 리스너 보호");

            // F03-T03: ConfigureReferences로 버튼 참조 교체 시 이전 버튼의 자신의 리스너 정리
            int oldBoundPrimaryCalls = 0;
            chromeType.GetMethod("BindCommands").Invoke(chrome, new object[]
            {
                (Action)(() => oldBoundPrimaryCalls++),
                null
            });

            var replacementPrimaryGo = new GameObject("ReplacementPrimary", typeof(RectTransform), typeof(Button));
            replacementPrimaryGo.transform.SetParent(_instance.transform, false);
            var replacementPrimaryBtn = replacementPrimaryGo.GetComponent<Button>();

            chromeType.GetMethod("ConfigureReferences").Invoke(chrome, new object[]
            {
                header, body, notice,
                replacementPrimaryBtn, primaryLabel,
                secondaryBtn, secondaryLabel
            });

            // 이전 primaryBtn 클릭 시 chrome의 명령은 실행되지 않아야 함 (외부 리스너는 유지)
            primaryBtn.onClick.Invoke();
            Assert.AreEqual(0, oldBoundPrimaryCalls, "F03-T03: ConfigureReferences 재설정 후 이전 버튼의 chrome 리스너 정리됨");
            Assert.AreEqual(3, externalPrimaryCalls, "F03-T03: 이전 버튼의 외부 리스너는 유지됨");
        }

        static object MakeDisplayModel(Type modelType, string headerText, bool primaryEnabled, bool secondaryEnabled)
        {
            var m = Activator.CreateInstance(modelType);
            modelType.GetField("ScreenId").SetValue(m, "SCR-SHARED");
            modelType.GetField("HeaderText").SetValue(m, headerText);
            modelType.GetField("PrimaryActionLabel").SetValue(m, "확인");
            modelType.GetField("PrimaryActionEnabled").SetValue(m, primaryEnabled);
            modelType.GetField("SecondaryActionLabel").SetValue(m, "취소");
            modelType.GetField("SecondaryActionEnabled").SetValue(m, secondaryEnabled);
            return m;
        }

        static object CreateChannel(Type modelType, string sessionId, Func<object> factory)
        {
            var helper = typeof(Imp050aBindingPlayModeTests)
                .GetMethod(nameof(CreateChannelGeneric), BindingFlags.NonPublic | BindingFlags.Static)
                .MakeGenericMethod(modelType);
            return helper.Invoke(null, new object[] { sessionId, factory });
        }

        static UiReadModelChannel<T> CreateChannelGeneric<T>(string sessionId, Func<object> factory) =>
            new UiReadModelChannel<T>(sessionId, () => (T)factory());

        static void AssertZeroMissingScripts(GameObject root)
        {
            foreach (var tr in root.GetComponentsInChildren<Transform>(true))
            {
                var comps = tr.gameObject.GetComponents<Component>();
                for (int i = 0; i < comps.Length; i++)
                    Assert.NotNull(comps[i], $"Missing Script 발견: {tr.name} (index {i})");
            }
        }
    }
}
