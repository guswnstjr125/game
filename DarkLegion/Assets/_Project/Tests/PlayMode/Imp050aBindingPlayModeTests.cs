using System;
using System.Collections;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;
using UnityEditor;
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
            var header = (Text)chromeType.GetProperty("HeaderLabel").GetValue(chrome);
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
