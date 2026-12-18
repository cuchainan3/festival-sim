using System;
using FestivalSIM.Halloween;
using FestivalSIM.Interaction.Toolkit;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 万圣台的手势：挥手用框架校准过的规则（扫一下再往回扫）、阈值可以由设置换；吹气要持续够久、不对着时不算
    /// </summary>
    public class HalloweenGestureStateTests
    {
        const float FrameRate = 90f;

        // 静止 0.5 秒后按给定的几段直线移动，每段 0.6 秒
        static float Strokes(float time, params float[] moves)
        {
            float position = 0f;
            float elapsed = time - 0.5f;
            foreach (float move in moves)
            {
                if (elapsed <= 0f)
                {
                    break;
                }

                position += move * Math.Min(elapsed, 0.6f) / 0.6f;
                elapsed -= 0.6f;
            }

            return position;
        }

        static int CountWaves(HalloweenGestureState state, params float[] moves)
        {
            int waves = 0;
            for (int i = 0; i < (int)(3f * FrameRate); i++)
            {
                float time = i / FrameRate;
                if (state.Wave(time, false, true, Strokes(time, moves)))
                {
                    waves++;
                }
            }

            return waves;
        }

        [Test]
        public void Wave_ThereAndBack_Counts_SingleSweepDoesNot()
        {
            Assert.That(CountWaves(new HalloweenGestureState(), 0.2f, -0.2f), Is.EqualTo(1));
            Assert.That(CountWaves(new HalloweenGestureState(), 0.3f), Is.EqualTo(0));
        }

        [Test]
        public void Wave_UsesAppliedSettings()
        {
            WaveSettings strict = ScriptableObject.CreateInstance<WaveSettings>();
            try
            {
                SerializedObject serialized = new SerializedObject(strict);
                serialized.FindProperty("_strokeDistance").floatValue = 0.3f;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                HalloweenGestureState state = new HalloweenGestureState();
                state.ApplyWave(strict);

                Assert.That(CountWaves(state, 0.2f, -0.2f), Is.EqualTo(0), "每下要 30 厘米时，20 厘米的来回不算");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(strict);
            }
        }

        [Test]
        public void Blow_NeedsSustainedLevel_AndAim()
        {
            HalloweenGestureState state = new HalloweenGestureState();
            bool blew = false;
            for (int i = 0; i < 45; i++)
            {
                blew |= state.Blow(i / FrameRate, 0.5f, true);
            }

            Assert.That(blew, Is.True, "0.5 秒的持续吹气算一次");

            HalloweenGestureState notAimed = new HalloweenGestureState();
            bool blewWithoutAim = false;
            for (int i = 0; i < 45; i++)
            {
                blewWithoutAim |= notAimed.Blow(i / FrameRate, 0.5f, false);
            }

            Assert.That(blewWithoutAim, Is.False, "没对着蜡烛不算");
        }
    }
}
