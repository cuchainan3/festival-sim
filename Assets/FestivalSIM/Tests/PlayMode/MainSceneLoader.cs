using System;
using System.Collections;
using System.Collections.Generic;
using FestivalSIM.Flow;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace FestivalSIM.Tests.PlayMode
{
    /// <summary>
    /// PlayMode 测试加载主场景：它不在 Build Settings 里，Editor 里用 LoadSceneAsyncInPlayMode 按路径加载；可以指定从哪个节日开始
    /// 同一次 Play 里主场景再加载一遍时，XR Hands 会对已销毁的模拟手子系统再调一次更新、报一次空引用；只放过这一种，别的错误照样算失败
    /// </summary>
    internal static class MainSceneLoader
    {
        public const string ScenePath = "Assets/FestivalSIM/Scenes/Main.unity";

        const string KnownErrorSource = "XRHandProviderUtility";
        const int SettleFrames = 3;

        static readonly List<string> s_unexpected = new List<string>();

        /// <summary>
        /// 加载主场景；startScenePath 不为 null 时从这个节日场景开始（经 FestivalFlow 的 Editor 起点钩子），测试结束要调 ClearStart
        /// </summary>
        public static IEnumerator Load(string startScenePath)
        {
#if UNITY_EDITOR
            FestivalFlow.EditorStartScenePath = startScenePath;
            s_unexpected.Clear();
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += Collect;
            try
            {
                yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
                for (int i = 0; i < SettleFrames; i++)
                {
                    yield return null;
                }
            }
            finally
            {
                Application.logMessageReceived -= Collect;
                LogAssert.ignoreFailingMessages = false;
            }

            Assert.That(s_unexpected, Is.Empty, "加载主场景时的错误：" + string.Join("\n", s_unexpected));
#else
            Assert.Ignore("只在 Editor 里跑");
            yield break;
#endif
        }

        public static void ClearStart()
        {
            FestivalFlow.EditorStartScenePath = null;
        }

        static void Collect(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Exception && type != LogType.Error && type != LogType.Assert)
            {
                return;
            }

            bool known = type == LogType.Exception
                && condition.StartsWith("NullReferenceException", StringComparison.Ordinal)
                && stackTrace != null && stackTrace.Contains(KnownErrorSource);
            if (!known)
            {
                s_unexpected.Add(type + ": " + condition);
            }
        }
    }
}
