using System.Collections.Generic;
using FestivalSIM.Recording;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools.Constraints;
using UnityEngine.XR.Hands;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace FestivalSIM.Tests.EditMode
{
    public class HandSkeletonGeometryTests
    {
        static readonly XRHandJointID[] Tips =
        {
            XRHandJointID.ThumbTip, XRHandJointID.IndexTip, XRHandJointID.MiddleTip, XRHandJointID.RingTip, XRHandJointID.LittleTip,
        };

        static readonly XRHandJointID[] Knuckles =
        {
            XRHandJointID.IndexProximal, XRHandJointID.MiddleProximal, XRHandJointID.RingProximal, XRHandJointID.LittleProximal,
        };

        [Test]
        public void FingerLines_RunFromWristToEachTip_AndKnucklesFormOneLine()
        {
            Assert.That(HandSkeletonGeometry.LineCount, Is.EqualTo(6));
            for (int finger = 0; finger < Tips.Length; finger++)
            {
                IReadOnlyList<XRHandJointID> line = HandSkeletonGeometry.GetLineJoints(finger);
                Assert.That(line[0], Is.EqualTo(XRHandJointID.Wrist));
                Assert.That(line[line.Count - 1], Is.EqualTo(Tips[finger]));
                for (int i = 2; i < line.Count; i++)
                {
                    // 同一根手指的关节在枚举里是连着的
                    Assert.That((int)line[i], Is.EqualTo((int)line[i - 1] + 1), "第 " + finger + " 条线的第 " + i + " 个关节");
                }
            }

            Assert.That(HandSkeletonGeometry.GetLineJoints(5), Is.EqualTo(Knuckles));
        }

        [Test]
        public void PalmHasNoDot_OtherJointsDo()
        {
            int dots = 0;
            for (int i = 0; i < HandSkeletonGeometry.JointCount; i++)
            {
                if (HandSkeletonGeometry.HasDot(i))
                {
                    dots++;
                }
            }

            Assert.That(HandSkeletonGeometry.JointCount, Is.EqualTo(26));
            Assert.That(HandSkeletonGeometry.HasDot(XRHandJointID.Palm.ToIndex()), Is.False);
            Assert.That(dots, Is.EqualTo(25));
        }

        [Test]
        public void FillLine_AllJointsValid_ReturnsWholeLine()
        {
            Vector3[] positions = NumberedPositions();
            bool[] valid = AllValid();
            Vector3[] output = new Vector3[HandSkeletonGeometry.MaxLinePoints];

            int count = HandSkeletonGeometry.FillLine(1, positions, valid, output);

            Assert.That(count, Is.EqualTo(6));
            Assert.That(output[0], Is.EqualTo(positions[XRHandJointID.Wrist.ToIndex()]));
            Assert.That(output[5], Is.EqualTo(positions[XRHandJointID.IndexTip.ToIndex()]));
        }

        [Test]
        public void FillLine_StopsBeforeFirstMissingJoint()
        {
            Vector3[] positions = NumberedPositions();
            bool[] valid = AllValid();
            valid[XRHandJointID.IndexIntermediate.ToIndex()] = false;
            Vector3[] output = new Vector3[HandSkeletonGeometry.MaxLinePoints];

            int count = HandSkeletonGeometry.FillLine(1, positions, valid, output);

            Assert.That(count, Is.EqualTo(3));
            Assert.That(output[2], Is.EqualTo(positions[XRHandJointID.IndexProximal.ToIndex()]));
        }

        [Test]
        public void FillLine_MissingWrist_DrawsNothing()
        {
            bool[] valid = AllValid();
            valid[XRHandJointID.Wrist.ToIndex()] = false;

            int count = HandSkeletonGeometry.FillLine(2, NumberedPositions(), valid, new Vector3[HandSkeletonGeometry.MaxLinePoints]);

            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void BuildSelfTestHand_PutsMiddleTipAtRequestedPoint_LeftIsMirror()
        {
            Vector3 tip = new Vector3(0.1f, 1.2f, 0.6f);
            Vector3[] right = new Vector3[HandSkeletonGeometry.JointCount];
            Vector3[] left = new Vector3[HandSkeletonGeometry.JointCount];

            HandSkeletonGeometry.BuildSelfTestHand(false, tip, Quaternion.identity, right);
            HandSkeletonGeometry.BuildSelfTestHand(true, tip, Quaternion.identity, left);

            int middleTip = XRHandJointID.MiddleTip.ToIndex();
            int thumbTip = XRHandJointID.ThumbTip.ToIndex();
            int wrist = XRHandJointID.Wrist.ToIndex();
            Assert.That(Vector3.Distance(right[middleTip], tip), Is.LessThan(1e-5f));
            Assert.That(Vector3.Distance(left[middleTip], tip), Is.LessThan(1e-5f));
            // 手背朝上、手指朝前时，右手拇指在左边，左手拇指在右边
            Assert.That(right[thumbTip].x, Is.LessThan(right[wrist].x));
            Assert.That(left[thumbTip].x, Is.GreaterThan(left[wrist].x));
        }

        [Test]
        public void FillLine_DoesNotAllocate()
        {
            Vector3[] positions = NumberedPositions();
            bool[] valid = AllValid();
            Vector3[] output = new Vector3[HandSkeletonGeometry.MaxLinePoints];

            Assert.That(() =>
            {
                for (int i = 0; i < HandSkeletonGeometry.LineCount; i++)
                {
                    HandSkeletonGeometry.FillLine(i, positions, valid, output);
                }
            }, Is.Not.AllocatingGCMemory());
        }

        static Vector3[] NumberedPositions()
        {
            Vector3[] positions = new Vector3[HandSkeletonGeometry.JointCount];
            for (int i = 0; i < positions.Length; i++)
            {
                positions[i] = new Vector3(i, 0f, 0f);
            }

            return positions;
        }

        static bool[] AllValid()
        {
            bool[] valid = new bool[HandSkeletonGeometry.JointCount];
            for (int i = 0; i < valid.Length; i++)
            {
                valid[i] = true;
            }

            return valid;
        }
    }
}
