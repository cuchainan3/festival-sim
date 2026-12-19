using System;
using FestivalSIM.Interaction.Core;
using NUnit.Framework;
using Vector3 = System.Numerics.Vector3;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 挥手的手型：7 项算得对、左右手镜像相同、蜷着的手不算、和标准比、手型的宽限
    /// </summary>
    public class WaveHandShapeTests
    {
        static readonly Vector3 Forward = Vector3.UnitZ;

        // 右手举起、手指朝上、掌心朝前；食指偏 20 度、小指不偏，拇指偏 40 度；curl 是每节指骨比上一节多往掌心弯的角度
        static Vector3[] RightHand(float curlDegrees, float thumbDegrees = 40f)
        {
            Vector3[] joints = new Vector3[WaveHandShape.JointCount];
            joints[(int)WaveHandShape.Joint.Wrist] = Vector3.Zero;
            float[] baseX = { -0.03f, -0.01f, 0.01f, 0.03f };
            float[] tilt = { -20f, -7f, 7f, 0f };
            for (int finger = 0; finger < 4; finger++)
            {
                Vector3 position = new Vector3(baseX[finger], 0.09f, 0f);
                joints[3 + finger * 4] = position;
                double yaw = tilt[finger] * Math.PI / 180.0;
                for (int bone = 1; bone < 4; bone++)
                {
                    double bend = curlDegrees * bone * Math.PI / 180.0;
                    Vector3 direction = new Vector3((float)(Math.Sin(yaw) * Math.Cos(bend)), (float)(Math.Cos(yaw) * Math.Cos(bend)), (float)Math.Sin(bend));
                    position += direction * 0.03f;
                    joints[3 + finger * 4 + bone] = position;
                }
            }

            double thumb = thumbDegrees * Math.PI / 180.0;
            joints[(int)WaveHandShape.Joint.ThumbProximal] = new Vector3(-0.03f, 0.03f, 0f);
            joints[(int)WaveHandShape.Joint.ThumbTip] = new Vector3(-0.03f - (float)Math.Sin(thumb) * 0.06f, 0.03f + (float)Math.Cos(thumb) * 0.06f, 0f);
            return joints;
        }

        static Vector3[] Mirror(Vector3[] joints)
        {
            Vector3[] mirrored = new Vector3[joints.Length];
            for (int i = 0; i < joints.Length; i++)
            {
                mirrored[i] = new Vector3(-joints[i].X, joints[i].Y, joints[i].Z);
            }

            return mirrored;
        }

        static float[] Measure(Vector3[] joints, bool isLeft)
        {
            float[] features = new float[WaveHandShape.FeatureCount];
            Assert.That(WaveHandShape.TryMeasure(joints, isLeft, Forward, features), Is.True);
            return features;
        }

        [Test]
        public void StraightHand_PalmForward()
        {
            float[] features = Measure(RightHand(0f), false);

            for (int finger = 0; finger < 4; finger++)
            {
                Assert.That(features[finger], Is.EqualTo(1f).Within(1e-4f), WaveHandShape.FeatureNames[finger]);
            }

            Assert.That(features[4], Is.EqualTo(21.57f).Within(0.1f), "拇指偏 40 度，手掌方向（手腕到食指根）偏 18.43 度");
            Assert.That(features[5], Is.EqualTo(20f).Within(0.5f), "食指和小指差 20 度");
            Assert.That(features[6], Is.EqualTo(-1f).Within(1e-4f), "掌心朝前时是 -1（和录制数据同号）");
        }

        [Test]
        public void LeftHand_MirroredIsTheSame()
        {
            float[] right = Measure(RightHand(10f), false);
            float[] left = Measure(Mirror(RightHand(10f)), true);

            for (int i = 0; i < WaveHandShape.FeatureCount; i++)
            {
                Assert.That(left[i], Is.EqualTo(right[i]).Within(1e-4f), WaveHandShape.FeatureNames[i]);
            }
        }

        [Test]
        public void CurledFingers_AreNotAWave()
        {
            float[] features = Measure(RightHand(80f), false);

            Assert.That(features[0], Is.LessThan(0.6f), "每节多弯 80 度，指尖离指根近了");
            Assert.That(WaveHandShape.MatchesRecorded(features, WaveHandShape.DefaultTolerance), Is.False);
        }

        [Test]
        public void Matches_EveryFeatureWithinTolerance()
        {
            float[] features = (float[])WaveHandShape.RecordedMean.Clone();
            Assert.That(WaveHandShape.MatchesRecorded(features, 1f), Is.True);

            features[4] += 1.2f * WaveHandShape.RecordedDeviation[4];
            Assert.That(WaveHandShape.MatchesRecorded(features, 1f), Is.False, "拇指角度偏 1.2 倍标准差，倍数 1 时不算");
            Assert.That(WaveHandShape.MatchesRecorded(features, 1.5f), Is.True);
        }

        [Test]
        public void CollapsedJoints_CannotMeasure()
        {
            Vector3[] joints = new Vector3[WaveHandShape.JointCount];

            Assert.That(WaveHandShape.TryMeasure(joints, false, Forward, new float[WaveHandShape.FeatureCount]), Is.False, "追踪丢了时关节都在一点");
        }

        [Test]
        public void Gate_HoldsForGraceAfterAMatch()
        {
            WaveHandShapeGate gate = new WaveHandShapeGate();

            Assert.That(gate.Update(0f, false, 0.2f), Is.False, "还没对上过");
            Assert.That(gate.Update(0.1f, true, 0.2f), Is.True);
            Assert.That(gate.Update(0.25f, false, 0.2f), Is.True, "对上后 0.15 秒，在宽限里");
            Assert.That(gate.Update(0.35f, false, 0.2f), Is.False, "超过宽限");

            gate.Update(0.4f, true, 0.2f);
            gate.Reset();
            Assert.That(gate.Update(0.41f, false, 0.2f), Is.False, "重置后要重新对上");
        }
    }
}
