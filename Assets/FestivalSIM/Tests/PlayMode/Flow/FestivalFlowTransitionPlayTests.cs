using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using FestivalSIM.Flow;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace FestivalSIM.Tests.PlayMode
{
    /// <summary>
    /// 切换流程里的过渡：在旧节日 Leaving 之后、卸载之前播放；同步做完、超时取消、抛异常取消都能往下走，
    /// 迟到的 finished 不影响下一次切换。用冒烟测试的两个极简场景
    /// </summary>
    public class FestivalFlowTransitionPlayTests
    {
        const float TimeoutSeconds = 10f;

        sealed class Rig
        {
            public Scene Host;
            public FestivalFlow Flow;
            public TestTransition Transition;
            public FestivalSequence Sequence;
            public readonly List<string> Events = new List<string>();
        }

        [UnityTest]
        public IEnumerator Transition_RunsAfterLeaving_BeforeUnload()
        {
#if UNITY_EDITOR
            Rig rig = CreateRig(TestTransition.Behaviour.FinishAfterFrames, 10f);
            yield return WaitFor(() => rig.Flow.Current != null);
            Scene firstScene = rig.Flow.Current.gameObject.scene;
            Assert.That(rig.Flow.NextFestivalName, Is.EqualTo(FlowSmokeScenes.SecondName));
            rig.Flow.Current.Leaving += () => rig.Events.Add("Leaving");
            rig.Transition.Probe = () => "oldLoaded=" + firstScene.isLoaded + " active=" + SceneManager.GetActiveScene().name
                + " events=" + string.Join("|", rig.Events);

            Assert.That(rig.Flow.RequestNext(Vector3.one), Is.True, rig.Flow.LastProblem);
            yield return WaitFor(() => !rig.Flow.IsSwitching);

            Assert.That(rig.Flow.Current.FestivalName, Is.EqualTo(FlowSmokeScenes.SecondName), rig.Flow.LastProblem);
            Assert.That(rig.Transition.Calls, Is.EqualTo(new[]
            {
                "Play 1 " + FlowSmokeScenes.FirstName + "->" + FlowSmokeScenes.SecondName + " oldLoaded=True active="
                    + FlowSmokeScenes.SecondName + " events=Switched null " + FlowSmokeScenes.FirstName + "|Leaving",
                "Finish 1",
            }), "过渡在 Leaving 之后、旧场景还在、新场景已是活动场景时开始");
            Assert.That(rig.Events[rig.Events.Count - 1], Is.EqualTo("Switched " + FlowSmokeScenes.FirstName + " " + FlowSmokeScenes.SecondName));
            Assert.That(firstScene.isLoaded, Is.False);
            yield return Teardown(rig);
#else
            Assert.Ignore("只在 Editor 里跑");
            yield break;
#endif
        }

        [UnityTest]
        public IEnumerator Transition_FinishedInsidePlay_Completes()
        {
#if UNITY_EDITOR
            Rig rig = CreateRig(TestTransition.Behaviour.FinishInsidePlay, 10f);
            yield return WaitFor(() => rig.Flow.Current != null);

            Assert.That(rig.Flow.RequestNext(Vector3.zero), Is.True, rig.Flow.LastProblem);
            yield return WaitFor(() => !rig.Flow.IsSwitching);

            Assert.That(rig.Flow.Current.FestivalName, Is.EqualTo(FlowSmokeScenes.SecondName), rig.Flow.LastProblem);
            Assert.That(rig.Transition.Calls.Count, Is.EqualTo(1), string.Join("; ", rig.Transition.Calls));
            yield return Teardown(rig);
#else
            Assert.Ignore("只在 Editor 里跑");
            yield break;
#endif
        }

        [UnityTest]
        public IEnumerator Transition_Timeout_Cancels_LateFinishIgnored()
        {
#if UNITY_EDITOR
            Rig rig = CreateRig(TestTransition.Behaviour.NeverFinish, 0.3f);
            yield return WaitFor(() => rig.Flow.Current != null);

            Assert.That(rig.Flow.RequestNext(Vector3.zero), Is.True, rig.Flow.LastProblem);
            yield return WaitFor(() => !rig.Flow.IsSwitching);
            Assert.That(rig.Flow.Current.FestivalName, Is.EqualTo(FlowSmokeScenes.SecondName), "超时后照常往下走");
            Assert.That(rig.Transition.Calls, Does.Contain("Cancel 1"));

            // 下一次切换开始后，上一次迟到的 finished 不应提前结束它
            rig.Transition.Mode = TestTransition.Behaviour.FinishAfterFrames;
            rig.Transition.Frames = 20;
            Action<int> late = rig.Transition.LastFinished;
            Assert.That(rig.Flow.RequestNext(Vector3.zero), Is.True, rig.Flow.LastProblem);
            yield return WaitFor(() => rig.Transition.Calls.Exists(call => call.StartsWith("Play 2")));
            late(1);
            yield return null;
            Assert.That(rig.Flow.IsSwitching, Is.True, "迟到的 finished(1) 不能结束第 2 次过渡");
            yield return WaitFor(() => !rig.Flow.IsSwitching);
            Assert.That(rig.Flow.Current.FestivalName, Is.EqualTo(FlowSmokeScenes.FirstName));
            Assert.That(rig.Transition.Calls, Does.Contain("Finish 2"));
            yield return Teardown(rig);
#else
            Assert.Ignore("只在 Editor 里跑");
            yield break;
#endif
        }

        [UnityTest]
        public IEnumerator Transition_PlayThrows_Cancels()
        {
#if UNITY_EDITOR
            Rig rig = CreateRig(TestTransition.Behaviour.ThrowInPlay, 10f);
            yield return WaitFor(() => rig.Flow.Current != null);

            LogAssert.Expect(LogType.Exception, new Regex("测试过渡故意抛的异常"));
            Assert.That(rig.Flow.RequestNext(Vector3.zero), Is.True, rig.Flow.LastProblem);
            yield return WaitFor(() => !rig.Flow.IsSwitching);

            Assert.That(rig.Flow.Current.FestivalName, Is.EqualTo(FlowSmokeScenes.SecondName), "抛异常后照常往下走");
            Assert.That(rig.Transition.Calls, Does.Contain("Cancel 1"));
            yield return Teardown(rig);
#else
            Assert.Ignore("只在 Editor 里跑");
            yield break;
#endif
        }

#if UNITY_EDITOR
        static Rig CreateRig(TestTransition.Behaviour mode, float timeout)
        {
            string firstPath = FlowSmokeScenes.PathOf(FlowSmokeScenes.FirstName);
            string secondPath = FlowSmokeScenes.PathOf(FlowSmokeScenes.SecondName);
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(firstPath), Is.Not.Null, "先运行 FlowSmokeScenes.BuildBatch");

            Rig rig = new Rig();
            rig.Host = SceneManager.CreateScene("Flow Transition Host " + Guid.NewGuid().ToString("N"));
            SceneManager.SetActiveScene(rig.Host);
            rig.Sequence = ScriptableObject.CreateInstance<FestivalSequence>();
            SerializedObject serializedSequence = new SerializedObject(rig.Sequence);
            SerializedProperty paths = serializedSequence.FindProperty("_scenePaths");
            paths.arraySize = 2;
            paths.GetArrayElementAtIndex(0).stringValue = firstPath;
            paths.GetArrayElementAtIndex(1).stringValue = secondPath;
            serializedSequence.ApplyModifiedPropertiesWithoutUndo();

            GameObject hostObject = new GameObject("Flow");
            hostObject.SetActive(false);
            rig.Transition = hostObject.AddComponent<TestTransition>();
            rig.Transition.Mode = mode;
            rig.Flow = hostObject.AddComponent<FestivalFlow>();
            SerializedObject serializedFlow = new SerializedObject(rig.Flow);
            serializedFlow.FindProperty("_sequence").objectReferenceValue = rig.Sequence;
            serializedFlow.FindProperty("_transition").objectReferenceValue = rig.Transition;
            serializedFlow.FindProperty("_transitionTimeout").floatValue = timeout;
            serializedFlow.ApplyModifiedPropertiesWithoutUndo();
            rig.Flow.Switched += (from, to) => rig.Events.Add("Switched " + (from ?? "null") + " " + to.FestivalName);
            hostObject.SetActive(true);
            return rig;
        }

        static IEnumerator Teardown(Rig rig)
        {
            if (rig.Flow.Current != null)
            {
                yield return SceneManager.UnloadSceneAsync(rig.Flow.Current.gameObject.scene);
            }

            yield return SceneManager.UnloadSceneAsync(rig.Host);
            UnityEngine.Object.Destroy(rig.Sequence);
        }
#endif

        static IEnumerator WaitFor(Func<bool> condition)
        {
            float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            while (!condition() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
        }
    }
}
