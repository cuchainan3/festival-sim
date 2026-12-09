using System;
using FestivalSIM.Interaction.Core;
using NUnit.Framework;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 挥手的判断：用造出来的横向轨迹（90 帧每秒）喂给 WaveRecognizer，数它报了几次挥手
    /// 参数和 WaveDetector 的默认值相同：一下 8 厘米、不超过 0.5 秒，回退 3 厘米算换向，三下一次，冷却 1.5 秒
    /// </summary>
    public class WaveRecognizerTests
    {
        const float FrameRate = 90f;

        static WaveRecognizer NewRecognizer()
        {
            return new WaveRecognizer(0.08f, 0.5f, 0.03f, 3, 1.5f);
        }

        static int CountWaves(Func<float, float> position, float seconds)
        {
            return CountWaves(position, seconds, time => true);
        }

        static int CountWaves(Func<float, float> position, float seconds, Func<float, bool> eligible)
        {
            WaveRecognizer recognizer = NewRecognizer();
            int waves = 0;
            int frames = (int)(seconds * FrameRate);
            for (int i = 0; i < frames; i++)
            {
                float time = i / FrameRate;
                if (recognizer.Update(time, eligible(time), position(time)))
                {
                    waves++;
                }
            }

            return waves;
        }

        // 静止 0.5 秒后开始左右挥：振幅 amplitude（米，单边），每秒 cycles 个来回
        static Func<float, float> Sine(float amplitude, float cycles)
        {
            return time => time < 0.5f ? 0f : amplitude * (float)Math.Sin(2 * Math.PI * cycles * (time - 0.5f));
        }

        // 静止 0.5 秒后按给定的几段直线移动，每段 0.3 秒
        static Func<float, float> Strokes(params float[] moves)
        {
            return time =>
            {
                float position = 0f;
                float elapsed = time - 0.5f;
                foreach (float move in moves)
                {
                    if (elapsed <= 0f)
                    {
                        break;
                    }

                    position += move * Math.Min(elapsed, 0.3f) / 0.3f;
                    elapsed -= 0.3f;
                }

                return position;
            };
        }

        [Test]
        public void RightLeftRight_IsOneWave()
        {
            Assert.That(CountWaves(Strokes(0.15f, -0.15f, 0.15f), 3f), Is.EqualTo(1));
        }

        [Test]
        public void ShortWaving_IsOneWave()
        {
            // 每秒两个来回、单边 10 厘米，挥 1 秒
            Func<float, float> wave = Sine(0.1f, 2f);
            Assert.That(CountWaves(time => time < 1.5f ? wave(time) : 0f, 3f), Is.EqualTo(1));
        }

        [Test]
        public void SingleSweep_IsNotAWave()
        {
            Assert.That(CountWaves(Strokes(0.3f), 3f), Is.EqualTo(0));
        }

        [Test]
        public void ThereAndBack_IsNotAWave()
        {
            Assert.That(CountWaves(Strokes(0.2f, -0.2f), 3f), Is.EqualTo(0));
        }

        [Test]
        public void SmallMovements_AreNotAWave()
        {
            Assert.That(CountWaves(Sine(0.03f, 2f), 3f), Is.EqualTo(0));
        }

        [Test]
        public void SlowSwaying_IsNotAWave()
        {
            // 0.3 个来回每秒：每一下要一秒多
            Assert.That(CountWaves(Sine(0.15f, 0.3f), 6f), Is.EqualTo(0));
        }

        [Test]
        public void Jitter_IsNotAWave()
        {
            Random random = new Random(1);
            Assert.That(CountWaves(time => (float)(random.NextDouble() - 0.5) * 0.02f, 5f), Is.EqualTo(0));
        }

        [Test]
        public void IneligibleSamples_RestartTheCount()
        {
            // 挥到第二下时手放下了一帧以上：放下之前的不算，之后重新数
            int waves = CountWaves(Strokes(0.15f, -0.15f, 0.15f), 3f, time => time < 0.95f || time > 1.0f);
            Assert.That(waves, Is.EqualTo(0));
        }

        [Test]
        public void ContinuousWaving_IsLimitedByCooldown()
        {
            // 一直挥 4 秒：冷却 1.5 秒，最多报三次
            int waves = CountWaves(Sine(0.1f, 2f), 4.5f);
            Assert.That(waves, Is.InRange(2, 3));
        }

        [Test]
        public void InvalidParameters_Throw()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new WaveRecognizer(0f, 0.5f, 0.03f, 3, 1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WaveRecognizer(0.08f, 0.5f, 0.03f, 0, 1f));
        }

        [Test]
        public void Update_DoesNotAllocate()
        {
            WaveRecognizer recognizer = NewRecognizer();
            recognizer.Update(0f, true, 0f);

            Assert.That(() =>
            {
                for (int i = 1; i < 90; i++)
                {
                    recognizer.Update(i / FrameRate, true, 0.1f * (float)Math.Sin(i * 0.15));
                }
            }, Is.Not.AllocatingGCMemory());
        }
    }
}
