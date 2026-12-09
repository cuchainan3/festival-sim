using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using FestivalSIM.Flow;
using FestivalSIM.Interaction;
using FestivalSIM.Interaction.Toolkit;
using NUnit.Framework;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.XR.Hands;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace FestivalSIM.Tests.PlayMode
{
    /// <summary>
    /// 工具箱的冒烟测试：主场景从检查场景开始（经 Editor 的起点钩子），没接头显时由模拟器给两只手
    /// 另有一项测一段时间里框架各 ProfilerMarker 的耗时和每帧的 GC 分配，结果写进日志；Editor 里的数只作信号
    /// </summary>
    public class ToolkitPlayTests
    {
        const string MainScenePath = "Assets/FestivalSIM/Scenes/Main.unity";
        const string CheckScenePath = "Assets/FestivalSIM/Scenes/Dev/InteractionCheck.unity";
        const string CheckFestival = "InteractionCheck";
        const float TimeoutSeconds = 10f;
        const int MeasuredFrames = 300;

        static readonly string[] Markers =
        {
            "FestivalSIM.HandTracking.Update",
            "FestivalSIM.MicrophoneInput.Update",
            "FestivalSIM.SwitchTrigger.Update",
            "FestivalSIM.PinchDetector.Update",
            "FestivalSIM.WaveDetector.Update",
            "FestivalSIM.BlowDetector.Update",
            "FestivalSIM.ProximityHighlight.Update",
            "FestivalSIM.InteractionHint.LateUpdate",
            "FestivalSIM.HandColliders.FixedUpdate",
        };

        [UnitySetUp]
        public IEnumerator StartFromCheckScene()
        {
#if UNITY_EDITOR
            FestivalFlow.EditorStartScenePath = CheckScenePath;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(MainScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return WaitFor(IsReady, "进入检查场景、两只手都在追踪");
            LogPositions();
#else
            Assert.Ignore("只在 Editor 里跑");
            yield break;
#endif
        }

        [TearDown]
        public void ClearStartPoint()
        {
            FestivalFlow.EditorStartScenePath = null;
        }

        [UnityTest]
        public IEnumerator HandColliders_FollowTheirJoints()
        {
            HandColliders colliders = UnityEngine.Object.FindObjectOfType<HandColliders>();
            Assert.That(colliders, Is.Not.Null, "检查场景里应当有 HandColliders");
            Assert.That(colliders.Contacts, Has.Count.EqualTo(12), "两只手各六个");

            // 几个物理步之后，碰撞体应当已经移到关节上（模拟的手没人动，是静止的）
            for (int i = 0; i < 3; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            HandTracking hands = FestivalRuntime.Hands;
            foreach (HandContact contact in colliders.Contacts)
            {
                Assert.That(hands.TryGetJointPose(contact.Hand, contact.Joint, out Pose pose), Is.True, contact.name);
                float distance = Vector3.Distance(contact.transform.position, pose.position);
                Assert.That(distance, Is.LessThan(0.02f), contact.name + " 离关节 " + distance + " 米");
                Assert.That(contact.gameObject.scene.name, Is.EqualTo(CheckFestival), "碰撞体建在节日场景里");
            }
        }

        [UnityTest]
        public IEnumerator SimulatedBlow_PutsOutTheCandle()
        {
            BlowDetector detector = UnityEngine.Object.FindObjectOfType<BlowDetector>();
            Assert.That(detector, Is.Not.Null);
            Assert.That(detector.Target, Is.Not.Null, "检查场景的吹气要对着蜡烛");
            GameObject flame = detector.Target.gameObject;
            Assert.That(flame.activeSelf, Is.True);

            MicrophoneInput microphone = FestivalRuntime.Microphone;
            microphone.SetSimulatedLevel(0.3f);
            yield return WaitFor(() => detector.IsBlowing, "开始吹气（蜡烛要在头的正前方附近）");
            yield return null;
            Assert.That(flame.activeSelf, Is.False, "吹气开始时火焰熄灭");

            microphone.SetSimulatedLevel(-1f);
            yield return WaitFor(() => !detector.IsBlowing, "吹气结束");
        }

        [UnityTest]
        public IEnumerator SimulatorPinchKey_StartsAPinch()
        {
            // 模拟器换手型的键：M 是 Pinch，O 是 Open；拇指尖和食指尖在 Pinch 手型下相距 3～5 毫米
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                yield return Tap(keyboard, Key.M);
                yield return WaitFor(AnyPinching, "按 M 后有一只手捏住");
                yield return Tap(keyboard, Key.O);
                yield return WaitFor(() => !AnyPinching(), "按 O 后松开");
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
            }
        }

        [UnityTest]
        public IEnumerator Measure_FrameworkCostPerFrame()
        {
            // 调试显示每帧拼字符串（只在 Editor 和开发包里），关掉它，只看框架本身
            FrameworkDebugView debugView = UnityEngine.Object.FindObjectOfType<FrameworkDebugView>();
            if (debugView != null)
            {
                debugView.enabled = false;
            }

            List<ProfilerRecorder> recorders = new List<ProfilerRecorder>();
            foreach (string marker in Markers)
            {
                recorders.Add(ProfilerRecorder.StartNew(ProfilerCategory.Scripts, marker, MeasuredFrames));
            }

            ProfilerRecorder gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", MeasuredFrames);
            for (int i = 0; i < MeasuredFrames; i++)
            {
                yield return null;
            }

            StringBuilder report = new StringBuilder("[ToolkitCost] frames=" + MeasuredFrames);
            for (int i = 0; i < Markers.Length; i++)
            {
                AppendStats(report, Markers[i], recorders[i], 1e-3, "us");
                recorders[i].Dispose();
            }

            AppendStats(report, "GC Allocated In Frame", gc, 1.0, "B");
            gc.Dispose();
            Debug.Log(report.ToString());
        }

        static bool IsReady()
        {
            FestivalFlow flow = FestivalRuntime.IsReady ? FestivalRuntime.Flow : null;
            HandTracking hands = FestivalRuntime.IsReady ? FestivalRuntime.Hands : null;
            return flow != null && flow.Current != null && flow.Current.FestivalName == CheckFestival && !flow.IsSwitching
                && hands != null && hands.IsTracked(Handedness.Left) && hands.IsTracked(Handedness.Right);
        }

        static bool AnyPinching()
        {
            foreach (PinchDetector pinch in UnityEngine.Object.FindObjectsOfType<PinchDetector>())
            {
                if (pinch.IsPinching)
                {
                    return true;
                }
            }

            return false;
        }

        static IEnumerator WaitFor(Func<bool> condition, string what)
        {
            float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            while (!condition() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(condition(), Is.True, "等不到：" + what);
        }

        static IEnumerator Tap(Keyboard keyboard, Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        // 摆放检查场景时参考：模拟器里头和两只手掌的位置
        static void LogPositions()
        {
            Transform head = FestivalRuntime.Head;
            HandTracking hands = FestivalRuntime.Hands;
            StringBuilder text = new StringBuilder("[ToolkitPlayTests] head " + head.position.ToString("F3") + " forward " + head.forward.ToString("F2"));
            foreach (Handedness hand in new[] { Handedness.Left, Handedness.Right })
            {
                if (hands.TryGetJointPose(hand, XRHandJointID.Palm, out Pose palm))
                {
                    text.Append(" " + hand + "Palm " + palm.position.ToString("F3"));
                }
            }

            Debug.Log(text.ToString());
        }

        static void AppendStats(StringBuilder report, string name, ProfilerRecorder recorder, double scale, string unit)
        {
            int count = recorder.Count;
            double sum = 0;
            double max = 0;
            int nonZero = 0;
            for (int i = 0; i < count; i++)
            {
                double value = recorder.GetSample(i).Value * scale;
                sum += value;
                max = Math.Max(max, value);
                nonZero += value > 0 ? 1 : 0;
            }

            double average = count > 0 ? sum / count : 0;
            report.Append("\n  " + name + ": samples=" + count + " nonzero=" + nonZero
                + " avg=" + average.ToString("F2") + unit + " max=" + max.ToString("F2") + unit);
        }
    }
}
