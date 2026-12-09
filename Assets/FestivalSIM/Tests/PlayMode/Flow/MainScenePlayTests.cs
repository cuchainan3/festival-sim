using System.Collections;
using FestivalSIM.Flow;
using FestivalSIM.Interaction;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.XR.Hands;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace FestivalSIM.Tests.PlayMode
{
    /// <summary>
    /// 主场景的冒烟测试：加载后静态入口就绪；没接头显时模拟器出现、进入手的模式；两只手在追踪、手腕在头前方
    /// 主场景不在 Build Settings 里，所以在 Editor 里用 LoadSceneAsyncInPlayMode 按路径加载
    /// </summary>
    public class MainScenePlayTests
    {
        const string ScenePath = "Assets/FestivalSIM/Scenes/Main.unity";
        const float TimeoutSeconds = 10f;

        [UnityTest]
        public IEnumerator MainScene_WithoutHeadset_SimulatesBothHandsInFrontOfHead()
        {
#if UNITY_EDITOR
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            Assert.Ignore("只在 Editor 里跑");
#endif
            Assert.That(FestivalRuntime.IsReady, Is.True, "加载后 FestivalRuntime 应当就绪");

            SimulatorFallback fallback = Object.FindObjectOfType<SimulatorFallback>();
            Assert.That(fallback, Is.Not.Null);
            HandTracking hands = FestivalRuntime.Hands;
            float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            while (Time.realtimeSinceStartup < deadline
                && !(fallback.IsHandMode && hands.IsTracked(Handedness.Left) && hands.IsTracked(Handedness.Right)))
            {
                yield return null;
            }

            Assert.That(fallback.IsSimulating, Is.True, "没接头显时应当建出模拟器");
            Assert.That(fallback.IsHandMode, Is.True, "模拟器应当切到手的模式");
            Assert.That(hands.IsTracked(Handedness.Left) && hands.IsTracked(Handedness.Right), Is.True, "两只手都应当在追踪");

            Transform head = FestivalRuntime.Head;
            foreach (Handedness handedness in new[] { Handedness.Left, Handedness.Right })
            {
                Assert.That(hands.TryGetJointPose(handedness, XRHandJointID.Wrist, out Pose wrist), Is.True);
                Vector3 offset = wrist.position - head.position;
                Assert.That(offset.magnitude, Is.InRange(0.1f, 1f), handedness + " 手腕离头 " + offset.magnitude + " 米");
                Assert.That(Vector3.Dot(offset, head.forward), Is.GreaterThan(0f), handedness + " 手腕应当在头前方");
            }
        }
    }
}
