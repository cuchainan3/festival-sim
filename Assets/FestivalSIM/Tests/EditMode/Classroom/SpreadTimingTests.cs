using FestivalSIM.Classroom;
using NUnit.Framework;
using UnityEngine;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 扩散的半径：最终半径是到房间盒最远角的距离，中间按曲线单调长大，不为 0
    /// </summary>
    public class SpreadTimingTests
    {
        static readonly Vector3 RoomMin = new Vector3(-12.5f, 0f, -5.5f);
        static readonly Vector3 RoomMax = new Vector3(5f, 3f, 4.3f);

        [Test]
        public void EndRadius_IsDistanceToFarthestCorner()
        {
            Vector3 palm = new Vector3(0.1f, 1.3f, 0.35f);
            float expected = Vector3.Distance(palm, new Vector3(-12.5f, 3f, -5.5f));

            Assert.That(SpreadTiming.EndRadius(palm, RoomMin, RoomMax), Is.EqualTo(expected).Within(1e-4f));
            Assert.That(SpreadTiming.EndRadius(Vector3.zero, Vector3.zero, Vector3.zero), Is.EqualTo(SpreadTiming.MinRadius), "房间缩成一点时也不为 0");
        }

        [Test]
        public void Radius_StartsAtMinimum_GrowsMonotonically_EndsAtEndRadius()
        {
            AnimationCurve curve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
            const float Duration = 2.5f;
            const float End = 14f;

            Assert.That(SpreadTiming.Radius(0f, Duration, End, curve), Is.EqualTo(SpreadTiming.MinRadius));
            float previous = 0f;
            for (int step = 0; step <= 100; step++)
            {
                float radius = SpreadTiming.Radius(Duration * step / 100f, Duration, End, curve);
                Assert.That(radius, Is.GreaterThanOrEqualTo(previous), "第 " + step + " 步变小了");
                previous = radius;
            }

            Assert.That(SpreadTiming.Radius(Duration, Duration, End, curve), Is.EqualTo(End));
            Assert.That(SpreadTiming.Radius(Duration + 1f, Duration, End, curve), Is.EqualTo(End));
        }

        [Test]
        public void DefaultCurve_StartsSlow_Monotonic_EndsAtOne()
        {
            AnimationCurve curve = SpreadTiming.DefaultCurve();

            Assert.That(curve.Evaluate(0f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(curve.Evaluate(1f), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(curve.Evaluate(0.2f), Is.LessThan(0.05f), "前 20% 的时间半径不到 5%，看得清是从手里出来的");
            float previous = 0f;
            for (int step = 0; step <= 1000; step++)
            {
                float value = curve.Evaluate(step / 1000f);
                Assert.That(value, Is.GreaterThanOrEqualTo(previous - 1e-6f), "第 " + step + " 步变小了");
                previous = value;
            }
        }

        [Test]
        public void Radius_ZeroDuration_EndsAtOnce_NullCurveIsLinear()
        {
            Assert.That(SpreadTiming.Radius(0f, 0f, 14f, null), Is.EqualTo(14f));
            Assert.That(SpreadTiming.Radius(1f, 2f, 14f, null), Is.EqualTo(7f).Within(1e-4f));
        }
    }
}
