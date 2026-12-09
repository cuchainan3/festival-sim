using System;
using FestivalSIM.Interaction.Core;
using NUnit.Framework;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 吹气的判断：用造出来的电平（90 帧每秒）喂给 BlowState，记下开始、结束的时刻
    /// 参数和 BlowDetector 的默认值相同：阈值 0.2，持续 0.3 秒算开始，低下去超过 0.1 秒算结束
    /// </summary>
    public class BlowStateTests
    {
        const float FrameRate = 90f;

        static BlowState NewState()
        {
            return new BlowState(0.2f, 0.3f, 0.1f);
        }

        static int CountStarts(Func<float, float> level, float seconds, out float firstStart, out float lastEnd)
        {
            BlowState state = NewState();
            int starts = 0;
            firstStart = -1f;
            lastEnd = -1f;
            int frames = (int)(seconds * FrameRate);
            for (int i = 0; i < frames; i++)
            {
                float time = i / FrameRate;
                if (!state.Update(time, level(time)))
                {
                    continue;
                }

                if (state.IsBlowing)
                {
                    starts++;
                    firstStart = firstStart < 0f ? time : firstStart;
                }
                else
                {
                    lastEnd = time;
                }
            }

            return starts;
        }

        [Test]
        public void SustainedBlow_StartsAfterMinimumAndEndsAfterGap()
        {
            int starts = CountStarts(time => time >= 0.5f && time < 1.5f ? 0.3f : 0f, 2.5f, out float start, out float end);

            Assert.That(starts, Is.EqualTo(1));
            Assert.That(start, Is.EqualTo(0.8f).Within(0.02f), "持续 0.3 秒后开始");
            Assert.That(end, Is.EqualTo(1.6f).Within(0.03f), "低下去超过 0.1 秒后结束");
        }

        [Test]
        public void ShortDips_DoNotBreakTheBlow()
        {
            int starts = CountStarts(time => time >= 0.5f && time < 1.5f && (time < 0.9f || time >= 0.95f) ? 0.3f : 0f,
                2.5f, out _, out float end);

            Assert.That(starts, Is.EqualTo(1));
            Assert.That(end, Is.GreaterThan(1.5f), "中间掉下去 0.05 秒不算结束");
        }

        [Test]
        public void SpeechLikeBursts_AreNotABlow()
        {
            // 一个字 0.2 秒、停 0.15 秒，就算声音够大也不算
            int starts = CountStarts(time => time % 0.35f < 0.2f ? 0.25f : 0f, 3f, out _, out _);

            Assert.That(starts, Is.EqualTo(0));
        }

        [Test]
        public void QuietSound_IsNotABlow()
        {
            // 录制数据里说话的电平最大 0.12
            Assert.That(CountStarts(time => 0.12f, 2f, out _, out _), Is.EqualTo(0));
        }

        [Test]
        public void TooShort_IsNotABlow()
        {
            Assert.That(CountStarts(time => time >= 0.5f && time < 0.75f ? 0.3f : 0f, 2f, out _, out _), Is.EqualTo(0));
        }

        [Test]
        public void SecondBlow_StartsOnlyAfterFirstEnded()
        {
            int starts = CountStarts(time => (time >= 0.5f && time < 1.2f) || (time >= 1.6f && time < 2.2f) ? 0.3f : 0f,
                3f, out _, out _);

            Assert.That(starts, Is.EqualTo(2));
        }

        [Test]
        public void InvalidThreshold_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new BlowState(0f, 0.3f, 0.1f));
        }

        [Test]
        public void Update_DoesNotAllocate()
        {
            BlowState state = NewState();
            state.Update(0f, 0f);

            Assert.That(() =>
            {
                for (int i = 1; i < 90; i++)
                {
                    state.Update(i / FrameRate, i % 3 == 0 ? 0f : 0.3f);
                }
            }, Is.Not.AllocatingGCMemory());
        }
    }
}
