using System.Collections;
using FestivalSIM.Classroom;
using FestivalSIM.Flow;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace FestivalSIM.Tests.PlayMode
{
    /// <summary>
    /// 切换效果设置在 Play 中改了就生效：把时长改成 7.5 秒（比原来存在场景里的 6.5 秒超时长），
    /// 下一次切换按新时长走，不会在 6.5 秒被超时打断；测完把设置改回去
    /// 没有图形设备时教室物体停用，扩散不等上传，时长就是切换的耗时
    /// </summary>
    public class SpreadSettingsPlayTests
    {
        const float LongDuration = 7.5f;

        [UnityTest]
        public IEnumerator Duration_ChangedInPlay_AppliesToNextSwitch_WithoutTimeout()
        {
#if UNITY_EDITOR
            yield return MainSceneLoader.Load(null);
            FestivalFlow flow = Object.FindObjectOfType<FestivalFlow>();
            ClassroomSpread spread = Object.FindObjectOfType<ClassroomSpread>();
            Assert.That(flow, Is.Not.Null);
            Assert.That(spread, Is.Not.Null);
            float deadline = Time.realtimeSinceStartup + 10f;
            while (flow.IsSwitching && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            SerializedObject settings = new SerializedObject(spread.Settings);
            float original = settings.FindProperty("_duration").floatValue;
            settings.FindProperty("_duration").floatValue = LongDuration;
            settings.ApplyModifiedPropertiesWithoutUndo();
            try
            {
                Assert.That(spread.TimeoutSeconds, Is.GreaterThan(LongDuration), "超时跟着新时长变");
                Assert.That(flow.RequestNext(Vector3.up), Is.True, flow.LastProblem);
                float start = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - start < 7f)
                {
                    yield return null;
                }

                Assert.That(flow.IsSwitching, Is.True, "7 秒时还在扩散：按新时长走，没有在 6.5 秒被超时打断");
                while (flow.IsSwitching && Time.realtimeSinceStartup - start < 12f)
                {
                    yield return null;
                }

                Assert.That(flow.IsSwitching, Is.False, "新时长走完后切换完成");
                Assert.That(Time.realtimeSinceStartup - start, Is.GreaterThanOrEqualTo(LongDuration - 0.1f));
            }
            finally
            {
                settings.Update();
                settings.FindProperty("_duration").floatValue = original;
                settings.ApplyModifiedPropertiesWithoutUndo();
                MainSceneLoader.ClearStart();
            }
#else
            Assert.Ignore("只在 Editor 里跑");
            yield break;
#endif
        }

        [UnityTest]
        public IEnumerator EdgeGlow_OnWhileSpreading_OffAfter()
        {
            int sphereId = Shader.PropertyToID("_FestivalSpreadSphere");
            yield return MainSceneLoader.Load(null);
            FestivalFlow flow = Object.FindObjectOfType<FestivalFlow>();
            float deadline = Time.realtimeSinceStartup + 10f;
            while (flow.IsSwitching && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            try
            {
                Assert.That(Shader.GetGlobalVector(sphereId).w, Is.EqualTo(0f), "没在切换时高光关着");
                Assert.That(flow.RequestNext(Vector3.up), Is.True, flow.LastProblem);
                float start = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - start < 1.5f)
                {
                    yield return null;
                }

                Vector4 sphere = Shader.GetGlobalVector(sphereId);
                Assert.That(sphere.w, Is.GreaterThan(0f), "扩散中高光开着，半径是当前的球面");
                Assert.That((Vector3)sphere, Is.EqualTo(Vector3.up), "球心是挥手的位置");
                while (flow.IsSwitching && Time.realtimeSinceStartup - start < 10f)
                {
                    yield return null;
                }

                Assert.That(flow.IsSwitching, Is.False);
                Assert.That(Shader.GetGlobalVector(sphereId).w, Is.EqualTo(0f), "切换完成后高光关掉");
            }
            finally
            {
                MainSceneLoader.ClearStart();
            }
        }
    }
}
