using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using FestivalSIM.Flow;
using FestivalSIM.Interaction;
using FestivalSIM.Interaction.Toolkit;
using NUnit.Framework;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace FestivalSIM.Tests.PlayMode
{
    /// <summary>
    /// 工具箱的冒烟测试：主场景从检查场景开始（经 Editor 的起点钩子），没接头显时由模拟器给两只手
    /// 另有一项测一段时间里框架各 ProfilerMarker 的耗时和每帧的 GC 分配，结果写进日志；Editor 里的数只作信号
    /// </summary>
    public class ToolkitPlayTests
    {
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

        // 框架里每帧跑的组件，对照 GC 分配时停掉它们
        static readonly Type[] PerFrameTypes =
        {
            typeof(HandTracking), typeof(MicrophoneInput), typeof(SwitchTrigger), typeof(PinchDetector), typeof(WaveDetector),
            typeof(BlowDetector), typeof(ProximityHighlight), typeof(InteractionHint), typeof(HandColliders),
        };

        [UnitySetUp]
        public IEnumerator StartFromCheckScene()
        {
            yield return MainSceneLoader.Load(CheckScenePath);
            yield return WaitFor(IsReady, "进入检查场景、两只手都在追踪");
            LogPositions();
        }

        [TearDown]
        public void ClearStartPoint()
        {
            MainSceneLoader.ClearStart();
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
        public IEnumerator SimulatedPinchPose_StartsPinchAndDrivesXriSelect()
        {
            // 让模拟器的右手换成 Pinch 手型（拇指尖和食指尖相距 3～5 毫米）：模拟器切手型的方法是 internal 的，经反射调，
            // 和按 M 键走的是同一个方法；批处理里没有 Game 窗口焦点，模拟按键到不了模拟器
            XRInteractionSimulator simulator = UnityEngine.Object.FindObjectOfType<XRInteractionSimulator>();
            SimulatedHandExpressionManager expressions = UnityEngine.Object.FindObjectOfType<SimulatedHandExpressionManager>();
            Assert.That(simulator, Is.Not.Null);
            Assert.That(expressions, Is.Not.Null);
            SimulatedHandExpression pinchPose = expressions.simulatedHandExpressions.Find(expression => expression.name == "Pinch");
            Assert.That(pinchPose, Is.Not.Null, "模拟器里应当有 Pinch 手型");
            MethodInfo toggle = typeof(XRInteractionSimulator).GetMethod("ToggleHandExpression", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(toggle, Is.Not.Null, "XRI 升级后要核对模拟器切手型的方法");

            PinchDetector right = RightPinch();
            NearFarInteractor interactor = RightNearFarInteractor();
            toggle.Invoke(simulator, new object[] { pinchPose, false, true });
            yield return WaitFor(() => right.IsPinching, "换成 Pinch 手型后右手捏住");
            Assert.That(interactor.isSelectActive, Is.True, "XRI 右手近远交互器的选中读到了捏合");

            toggle.Invoke(simulator, new object[] { pinchPose, false, true });
            yield return WaitFor(() => !right.IsPinching, "换回原来的手型后右手松开");
            Assert.That(interactor.isSelectActive, Is.False);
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

            StringBuilder report = new StringBuilder("[ToolkitCost] frames=" + MeasuredFrames);
            yield return Measure(report, "框架开着");

            // 对照：把框架每帧跑的组件都停掉，剩下的 GC 分配来自模拟器、XRI 和 Editor
            List<Behaviour> stopped = new List<Behaviour>();
            foreach (Type type in PerFrameTypes)
            {
                foreach (UnityEngine.Object found in UnityEngine.Object.FindObjectsOfType(type))
                {
                    Behaviour behaviour = (Behaviour)found;
                    behaviour.enabled = false;
                    stopped.Add(behaviour);
                }
            }

            yield return Measure(report, "框架停掉（停了 " + stopped.Count + " 个组件）");
            Debug.Log(report.ToString());
        }

        static IEnumerator Measure(StringBuilder report, string label)
        {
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

            report.Append("\n 【" + label + "】");
            for (int i = 0; i < Markers.Length; i++)
            {
                AppendStats(report, Markers[i], recorders[i], 1e-3, "us");
                recorders[i].Dispose();
            }

            AppendStats(report, "GC Allocated In Frame", gc, 1.0, "B");
            gc.Dispose();
        }

        static NearFarInteractor RightNearFarInteractor()
        {
            foreach (NearFarInteractor interactor in UnityEngine.Object.FindObjectsOfType<NearFarInteractor>())
            {
                if (interactor.handedness == InteractorHandedness.Right)
                {
                    return interactor;
                }
            }

            Assert.Fail("主场景里没有右手的近远交互器");
            return null;
        }

        static PinchDetector RightPinch()
        {
            foreach (PinchDetector pinch in UnityEngine.Object.FindObjectsOfType<PinchDetector>())
            {
                if (pinch.Hand == Handedness.Right)
                {
                    return pinch;
                }
            }

            Assert.Fail("主场景里没有右手的 PinchDetector");
            return null;
        }

        static bool IsReady()
        {
            FestivalFlow flow = FestivalRuntime.IsReady ? FestivalRuntime.Flow : null;
            HandTracking hands = FestivalRuntime.IsReady ? FestivalRuntime.Hands : null;
            return flow != null && flow.Current != null && flow.Current.FestivalName == CheckFestival && !flow.IsSwitching
                && hands != null && hands.IsTracked(Handedness.Left) && hands.IsTracked(Handedness.Right);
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
