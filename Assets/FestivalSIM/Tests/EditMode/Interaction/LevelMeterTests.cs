using System;
using FestivalSIM.Interaction.Core;
using NUnit.Framework;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace FestivalSIM.Tests.EditMode
{
    public class LevelMeterTests
    {
        [Test]
        public void Empty_IsZero()
        {
            Assert.That(LevelMeter.Rms(ReadOnlySpan<float>.Empty), Is.EqualTo(0f));
        }

        [Test]
        public void Constant_IsItsAbsoluteValue()
        {
            float[] samples = new float[480];
            Array.Fill(samples, -0.25f);

            Assert.That(LevelMeter.Rms(samples), Is.EqualTo(0.25f).Within(1e-6f));
        }

        [Test]
        public void FullCycleSine_IsAmplitudeOverRootTwo()
        {
            // 48 kHz 下 1 kHz、振幅 0.5 的正弦，取整 50 个周期
            float[] samples = new float[2400];
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = 0.5f * (float)Math.Sin(2 * Math.PI * 1000 * i / 48000);
            }

            Assert.That(LevelMeter.Rms(samples), Is.EqualTo(0.5f / Math.Sqrt(2)).Within(1e-4f));
        }

        [Test]
        public void Rms_DoesNotAllocate()
        {
            float[] samples = new float[2400];
            Array.Fill(samples, 0.1f);
            LevelMeter.Rms(samples);

            Assert.That(() =>
            {
                LevelMeter.Rms(samples);
            }, Is.Not.AllocatingGCMemory());
        }
    }
}
