using FestivalSIM.Interaction.Core;
using NUnit.Framework;
using Quaternion = System.Numerics.Quaternion;
using Vector3 = System.Numerics.Vector3;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 挥手判断的输入：横向位置投到头朝向的水平右方向上；头低头、转头时跟着转；手太低、握拳不算
    /// </summary>
    public class WaveSampleTests
    {
        static readonly Vector3 Head = new Vector3(0f, 1.6f, 0f);

        [Test]
        public void Lateral_FollowsHeadYaw()
        {
            Vector3 palm = new Vector3(0.2f, 1.4f, 0.4f);

            Assert.That(WaveSample.TryLateral(Head, Quaternion.Identity, palm, out float facingForward), Is.True);
            Assert.That(facingForward, Is.EqualTo(0.2f).Within(1e-5f));

            // 向右转 90 度（绕 y 轴，Unity 的左手系里正角度是从上往下看顺时针）：右方向变成 -z
            Quaternion turned = Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(System.Math.PI / 2));
            Assert.That(WaveSample.TryLateral(Head, turned, palm, out float facingRight), Is.True);
            Assert.That(System.Math.Abs(facingRight), Is.EqualTo(0.4f).Within(1e-5f));
        }

        [Test]
        public void Lateral_IgnoresHeadPitch()
        {
            Vector3 palm = new Vector3(0.2f, 1.4f, 0.4f);
            Quaternion lookDown = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.6f);

            Assert.That(WaveSample.TryLateral(Head, lookDown, palm, out float lateral), Is.True);
            Assert.That(lateral, Is.EqualTo(0.2f).Within(1e-5f), "低头不改变横向位置");
        }

        [Test]
        public void Lateral_NoHorizontalRight_ReturnsFalse()
        {
            // 头歪到右方向朝正上
            Quaternion roll = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, (float)(System.Math.PI / 2));

            Assert.That(WaveSample.TryLateral(Head, roll, new Vector3(0.2f, 1.4f, 0.4f), out _), Is.False);
        }

        [Test]
        public void Raised_AndOpen()
        {
            Vector3 palm = new Vector3(0.2f, 1.4f, 0.4f);

            Assert.That(WaveSample.IsRaised(Head, palm, 0.5f), Is.True);
            Assert.That(WaveSample.IsRaised(Head, new Vector3(0.2f, 0.9f, 0.4f), 0.5f), Is.False, "手垂在腰边");
            Assert.That(WaveSample.IsOpen(palm, palm + new Vector3(0f, 0.15f, 0f), palm + new Vector3(0f, 0.16f, 0f), 0.1f), Is.True);
            Assert.That(WaveSample.IsOpen(palm, palm + new Vector3(0f, 0.05f, 0f), palm + new Vector3(0f, 0.16f, 0f), 0.1f), Is.False, "食指蜷着");
        }
    }
}
