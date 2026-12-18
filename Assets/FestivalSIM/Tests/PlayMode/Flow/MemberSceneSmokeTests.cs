using System;
using System.Collections;
using System.Collections.Generic;
using FestivalSIM.Christmas;
using FestivalSIM.Flow;
using FestivalSIM.Halloween;
using FestivalSIM.Interaction.Toolkit;
using FestivalSIM.SpringFestival;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FestivalSIM.Tests.PlayMode
{
    /// <summary>
    /// 组员的测试场景（Scenes/Dev/Daily-Interaction test）的冒烟测试：从主场景进到这个场景，脚本都在、没有报错，
    /// 万圣台、春节台停在起始状态，铃铛、握拳移动在；代码和素材搬家后用它确认场景没断
    /// </summary>
    public class MemberSceneSmokeTests
    {
        const string ScenePath = "Assets/FestivalSIM/Scenes/Dev/Daily-Interaction test.unity";
        const string KnownErrorSource = "XRHandProviderUtility";

        readonly List<string> _errors = new List<string>();

        void Collect(string condition, string stackTrace, LogType type)
        {
            if (type != LogType.Exception && type != LogType.Error && type != LogType.Assert)
            {
                return;
            }

            if (stackTrace != null && stackTrace.Contains(KnownErrorSource))
            {
                return;
            }

            _errors.Add(type + ": " + condition);
        }

        [UnityTest]
        public IEnumerator MemberScene_LoadsWithoutErrors_StationsReady()
        {
            yield return MainSceneLoader.Load(ScenePath);
            FestivalFlow flow = UnityEngine.Object.FindObjectOfType<FestivalFlow>();
            float deadline = Time.realtimeSinceStartup + 10f;
            while ((flow.Current == null || flow.IsSwitching) && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(flow.Current, Is.Not.Null, "没进到组员的测试场景：" + flow.LastProblem);
            Assert.That(flow.Current.FestivalName, Is.EqualTo("Daily-Interaction test"));

            Application.logMessageReceived += Collect;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                for (int i = 0; i < 60; i++)
                {
                    yield return null;
                }
            }
            finally
            {
                Application.logMessageReceived -= Collect;
                LogAssert.ignoreFailingMessages = false;
            }

            Assert.That(_errors, Is.Empty, "进入后 60 帧里的错误：" + string.Join("\n", _errors));
            HalloweenStation halloween = UnityEngine.Object.FindObjectOfType<HalloweenStation>();
            SpringFestivalStation spring = UnityEngine.Object.FindObjectOfType<SpringFestivalStation>();
            Assert.That(halloween, Is.Not.Null, "万圣台");
            Assert.That(halloween.CurrentStage, Is.EqualTo(HalloweenStation.Stage.Candle));
            Assert.That(spring, Is.Not.Null, "春节台");
            Assert.That(spring.CurrentStage, Is.EqualTo(SpringFestivalStation.Stage.Ready));
            TouchShakeReaction bell = UnityEngine.Object.FindObjectOfType<TouchShakeReaction>();
            Assert.That(bell != null && bell.enabled, Is.True, "铃铛在且没被自己停掉（配错时会停）");
            Assert.That(UnityEngine.Object.FindObjectOfType<FistLocomotion>(), Is.Not.Null, "握拳移动");
        }

        [TearDown]
        public void ClearStartPoint()
        {
            MainSceneLoader.ClearStart();
        }
    }
}
