using System;
using FestivalSIM.Interaction.Core;
using NUnit.Framework;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 挥手的判断：用造出来的横向轨迹（90 帧每秒）喂给 WaveRecognizer，数它报了几次挥手
    /// 用默认参数：一下 15 厘米、从开始动到移够不超过 0.8 秒，换向后 0.8 秒内动起来才连上，回退 3 厘米算换向，一扫一反扫一次，冷却 1.5 秒
    /// 轨迹照 2026-12-08 录到的单扫的样子造：一扫约 0.2 米、0.6 秒
    /// </summary>
    public class WaveRecognizerTests
    {
        const float FrameRate = 90f;

        static WaveRecognizer NewRecognizer()
        {
            return new WaveRecognizer();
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

        // 静止 0.5 秒后按给定的几段直线移动，每段 0.6 秒（录到的单扫 0.41～1.12 秒）
        static Func<float, float> Strokes(params float[] moves)
        {
            return TimedStrokes(0.6f, 0f, moves);
        }

        // 静止 0.5 秒后按给定的几段直线移动，每段 strokeSeconds 秒，段与段之间停 pauseSeconds 秒
        // 不和 Strokes 同名：同名时 Strokes(0.2f, -0.2f) 会被当成这个、两个数被当成时长
        static Func<float, float> TimedStrokes(float strokeSeconds, float pauseSeconds, params float[] moves)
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

                    position += move * Math.Min(elapsed, strokeSeconds) / strokeSeconds;
                    elapsed -= strokeSeconds + pauseSeconds;
                }

                return position;
            };
        }

        [Test]
        public void ThereAndBack_IsOneWave()
        {
            Assert.That(CountWaves(Strokes(0.2f, -0.2f), 3f), Is.EqualTo(1));
            Assert.That(CountWaves(Strokes(-0.2f, 0.2f), 3f), Is.EqualTo(1), "先往哪边都行");
        }

        [Test]
        public void ThereAndBack_WithShortPause_IsOneWave()
        {
            Assert.That(CountWaves(TimedStrokes(0.6f, 0.3f, 0.2f, -0.2f), 3f), Is.EqualTo(1));
        }

        [Test]
        public void ThereAndBack_WithLongPause_IsNotAWave()
        {
            // 扫过去停 1.2 秒才扫回来：反扫当作新的第一下
            Assert.That(CountWaves(TimedStrokes(0.6f, 1.2f, 0.2f, -0.2f), 4f), Is.EqualTo(0));
        }

        [Test]
        public void RightLeftRight_IsOneWave()
        {
            // 挥满一来回后进冷却，第三下不再算
            Assert.That(CountWaves(Strokes(0.2f, -0.2f, 0.2f), 3f), Is.EqualTo(1));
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
        public void ShortThereAndBack_IsNotAWave()
        {
            // 每下 10 厘米，不够 15 厘米
            Assert.That(CountWaves(Strokes(0.1f, -0.1f), 3f), Is.EqualTo(0));
        }

        [Test]
        public void SmallMovements_AreNotAWave()
        {
            Assert.That(CountWaves(Sine(0.03f, 2f), 3f), Is.EqualTo(0));
        }

        [Test]
        public void SlowSwaying_IsNotAWave()
        {
            // 每一下 0.2 米要走 3 秒，从开始动到移够 15 厘米超过 0.8 秒
            Assert.That(CountWaves(TimedStrokes(3f, 0f, 0.2f, -0.2f, 0.2f), 10f), Is.EqualTo(0));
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
            // 反扫一半时手放下了一阵：放下之前的不算，之后剩下的半下不够远
            int waves = CountWaves(Strokes(0.2f, -0.2f), 3f, time => time < 1.3f || time > 1.45f);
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
        public void Configure_TakesEffectOnNextStroke()
        {
            // 先用要 30 厘米一下的严阈值，第一下（20 厘米）不够；中途换回默认阈值后，第二下接着数，能凑成一次挥手
            WaveRecognizer recognizer = new WaveRecognizer(0.3f, 0.8f, 0.8f, 0.03f, 2, 1.5f);
            Func<float, float> track = Strokes(0.2f, -0.2f, 0.2f);
            int waves = 0;
            for (int i = 0; i < (int)(3f * FrameRate); i++)
            {
                float time = i / FrameRate;
                if (Math.Abs(time - 1.1f) < 0.5f / FrameRate)
                {
                    recognizer.Configure(WaveRecognizer.DefaultStrokeDistance, WaveRecognizer.DefaultMaxStrokeSeconds,
                        WaveRecognizer.DefaultMaxPauseSeconds, WaveRecognizer.DefaultReversalDistance, 2, 1.5f);
                }

                if (recognizer.Update(time, true, track(time)))
                {
                    waves++;
                }
            }

            Assert.That(waves, Is.EqualTo(1), "换阈值后第二、三下凑成一次");
        }

        [Test]
        public void OldFiveParameterConstructor_StillCountsStrokes()
        {
            // 12-18 以前的五参数写法（节日代码在用）：右左右三下算一次
            WaveRecognizer recognizer = new WaveRecognizer(0.08f, 0.5f, 0.03f, 3, 0.8f);
            Func<float, float> track = TimedStrokes(0.3f, 0f, 0.15f, -0.15f, 0.15f);
            int waves = 0;
            for (int i = 0; i < (int)(3f * FrameRate); i++)
            {
                float time = i / FrameRate;
                if (recognizer.Update(time, true, track(time)))
                {
                    waves++;
                }
            }

            Assert.That(waves, Is.EqualTo(1));
        }

        [Test]
        public void HandShapeRatio_StrokesNeedEnoughMatchingFrames()
        {
            // 一扫一反扫，每一下里手型对的帧占 shareMatching（按帧号取模分布）；要求至少一半
            Func<float, float> track = Strokes(0.2f, -0.2f);
            Func<float, int> wavesWith = shareMatching =>
            {
                WaveRecognizer recognizer = NewRecognizer();
                recognizer.Configure(WaveRecognizer.DefaultStrokeDistance, WaveRecognizer.DefaultMaxStrokeSeconds, WaveRecognizer.DefaultMaxPauseSeconds,
                    WaveRecognizer.DefaultReversalDistance, WaveRecognizer.DefaultStrokesPerWave, WaveRecognizer.DefaultCooldownSeconds, 0.5f);
                int waves = 0;
                for (int i = 0; i < (int)(3f * FrameRate); i++)
                {
                    float time = i / FrameRate;
                    bool handShape = (i % 10) < shareMatching * 10f;
                    if (recognizer.Update(time, true, track(time), handShape))
                    {
                        waves++;
                    }
                }

                return waves;
            };

            Assert.That(wavesWith(1f), Is.EqualTo(1), "手型一直对");
            Assert.That(wavesWith(0.7f), Is.EqualTo(1), "七成的帧对，中间有几帧不对也算");
            Assert.That(wavesWith(0.3f), Is.EqualTo(0), "三成的帧对，不算");
            Assert.That(wavesWith(0f), Is.EqualTo(0), "手型一直不对，比如握拳左右移");
        }

        [Test]
        public void InvalidParameters_Throw()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new WaveRecognizer(0f, 1f, 0.5f, 0.03f, 2, 1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WaveRecognizer(0.12f, 1f, 0.5f, 0.03f, 0, 1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WaveRecognizer(0.12f, 1f, -0.1f, 0.03f, 2, 1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new WaveRecognizer().Configure(0.15f, 0.8f, 0.8f, 0.03f, 2, 1.5f, 1.2f));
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
