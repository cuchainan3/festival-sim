using System;
using FestivalSIM.Interaction.Core;
using NUnit.Framework;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace FestivalSIM.Tests.EditMode
{
    public class PinchStateTests
    {
        const float Press = 0.012f;
        const float Release = 0.025f;

        static PinchState NewState()
        {
            return new PinchState(Press, Release);
        }

        [Test]
        public void CloseFingertips_StartPinch_InThatFrame()
        {
            PinchState state = NewState();
            state.Update(1, true, 0.05f);
            state.Update(2, true, 0.005f);

            Assert.That(state.IsPinching, Is.True);
            Assert.That(state.StartedIn(2), Is.True);
            Assert.That(state.StartedIn(1), Is.False);
            Assert.That(state.EndedIn(2), Is.False);
        }

        [Test]
        public void BetweenThresholds_KeepsPreviousState()
        {
            PinchState state = NewState();
            state.Update(1, true, 0.018f);
            Assert.That(state.IsPinching, Is.False, "没捏住时，中间的距离不算捏住");

            state.Update(2, true, 0.005f);
            state.Update(3, true, 0.018f);
            Assert.That(state.IsPinching, Is.True, "捏住以后，中间的距离不算松开");

            state.Update(4, true, 0.03f);
            Assert.That(state.IsPinching, Is.False);
            Assert.That(state.EndedIn(4), Is.True);
        }

        [Test]
        public void JitterAroundPressDistance_StartsOnlyOnce()
        {
            PinchState state = NewState();
            int starts = 0;
            int ends = 0;
            for (int frame = 0; frame < 100; frame++)
            {
                // 在按下距离上下 3 毫米来回抖
                float distance = Press + (frame % 2 == 0 ? -0.003f : 0.003f);
                state.Update(frame, true, distance);
                starts += state.StartedIn(frame) ? 1 : 0;
                ends += state.EndedIn(frame) ? 1 : 0;
            }

            Assert.That(starts, Is.EqualTo(1));
            Assert.That(ends, Is.EqualTo(0));
        }

        [Test]
        public void LostTracking_EndsPinch()
        {
            PinchState state = NewState();
            state.Update(1, true, 0.005f);
            state.Update(2, false, 0f);

            Assert.That(state.IsPinching, Is.False);
            Assert.That(state.EndedIn(2), Is.True);
            Assert.That(state.Strength, Is.EqualTo(0f));
        }

        [Test]
        public void SecondUpdateInSameFrame_IsIgnored()
        {
            PinchState state = NewState();
            state.Update(1, true, 0.05f);
            state.Update(2, true, 0.005f);
            state.Update(2, true, 0.05f);

            Assert.That(state.HasUpdated(2), Is.True);
            Assert.That(state.IsPinching, Is.True, "同一帧第二次更新不起作用");
            Assert.That(state.StartedIn(2), Is.True);
            Assert.That(state.EndedIn(2), Is.False);
        }

        [Test]
        public void StartedFrame_IsSeenByEveryReaderInThatFrameOnly()
        {
            PinchState state = NewState();
            state.Update(5, true, 0.005f);

            // 同一帧里先读的、后读的都看到"本帧按下"，下一帧都看不到
            Assert.That(state.StartedIn(5), Is.True);
            Assert.That(state.StartedIn(5), Is.True);
            state.Update(6, true, 0.005f);
            Assert.That(state.StartedIn(6), Is.False);
            Assert.That(state.IsPinching, Is.True);
        }

        [TestCase(0.05f, 0f)]
        [TestCase(0.025f, 0f)]
        [TestCase(0.0185f, 0.5f)]
        [TestCase(0.012f, 1f)]
        [TestCase(0.001f, 1f)]
        public void Strength_MapsReleaseToPressOntoZeroToOne(float distance, float expected)
        {
            PinchState state = NewState();
            state.Update(1, true, distance);

            Assert.That(state.Strength, Is.EqualTo(expected).Within(1e-4f));
        }

        [Test]
        public void InvalidThresholds_Throw()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new PinchState(0.02f, 0.01f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new PinchState(0f, 0.01f));
        }

        [Test]
        public void Update_DoesNotAllocate()
        {
            PinchState state = NewState();
            int frame = 0;
            state.Update(frame++, true, 0.05f);

            Assert.That(() =>
            {
                state.Update(frame++, true, 0.005f);
                state.StartedIn(frame);
            }, Is.Not.AllocatingGCMemory());
        }
    }
}
