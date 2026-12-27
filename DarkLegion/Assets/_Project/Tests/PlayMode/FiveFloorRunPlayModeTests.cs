using System;
using NUnit.Framework;
using UnityEngine;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// 2차 MVP UI 연결 1단계 잔여: 편집기 QA 저장 경로. 공식 부활 UI 책임은 Imp054a가 맡는다.
    /// </summary>
    public sealed class FiveFloorRunPlayModeTests
    {
        [Test]
        public void EditorQaFlag_UsesDedicatedDirectory()
        {
            var type = Type.GetType("DarkLegion.UI.RunMapView, Assembly-CSharp");
            Assert.NotNull(type);
            var resolve = type.GetMethod("EditorQaSaveDirectory");
            Assert.IsNull(resolve.Invoke(null, new object[] { Array.Empty<string>() }));
            var path = (string)resolve.Invoke(null, new object[] { new[] { "-darkLegionQa" } });
            Assert.AreEqual(System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DarkLegion-QA-45", "6cb99920")), path);
            Assert.AreNotEqual(System.IO.Path.Combine(Application.persistentDataPath, "SaveData"), path);
            Assert.IsTrue(System.IO.Directory.Exists(path));
        }
    }
}
