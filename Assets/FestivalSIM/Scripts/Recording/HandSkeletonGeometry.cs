using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Recording
{
    /// <summary>
    /// 头显里手部骨架用到的几何：连线经过哪些关节、按位姿截断连线、自检截图用的手形
    /// 关节数组都按 XRHandJointID.ToIndex 的序号排；FillLine 不分配内存，可以每帧调用
    /// </summary>
    public static class HandSkeletonGeometry
    {
        public static readonly int JointCount = XRHandJointID.EndMarker.ToIndex();

        /// <summary>
        /// 一条线最多经过的关节数（手腕加四个指节）
        /// </summary>
        public const int MaxLinePoints = 6;

        static readonly XRHandJointID[][] s_Lines =
        {
            new[] { XRHandJointID.Wrist, XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal, XRHandJointID.ThumbDistal, XRHandJointID.ThumbTip },
            new[] { XRHandJointID.Wrist, XRHandJointID.IndexMetacarpal, XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, XRHandJointID.IndexTip },
            new[] { XRHandJointID.Wrist, XRHandJointID.MiddleMetacarpal, XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip },
            new[] { XRHandJointID.Wrist, XRHandJointID.RingMetacarpal, XRHandJointID.RingProximal, XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, XRHandJointID.RingTip },
            new[] { XRHandJointID.Wrist, XRHandJointID.LittleMetacarpal, XRHandJointID.LittleProximal, XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, XRHandJointID.LittleTip },
            // 四根手指的指根横连一条，看上去像手掌
            new[] { XRHandJointID.IndexProximal, XRHandJointID.MiddleProximal, XRHandJointID.RingProximal, XRHandJointID.LittleProximal },
        };

        // 一只张开的右手：手背朝 +y、手指朝 +z、拇指在 -x 一侧，手腕在原点；单位米，按关节序号排
        static readonly Vector3[] s_RightHandLayout =
        {
            new Vector3(0f, 0f, 0f),
            new Vector3(0f, -0.01f, 0.05f),
            // 拇指：掌骨、近节、远节、指尖
            new Vector3(-0.02f, -0.01f, 0.02f), new Vector3(-0.04f, -0.015f, 0.045f), new Vector3(-0.055f, -0.015f, 0.075f), new Vector3(-0.065f, -0.015f, 0.1f),
            // 其余四指：掌骨、近节、中节、远节、指尖
            new Vector3(-0.01f, 0f, 0.02f), new Vector3(-0.022f, 0f, 0.09f), new Vector3(-0.024f, 0f, 0.135f), new Vector3(-0.025f, 0f, 0.16f), new Vector3(-0.025f, 0f, 0.182f),
            new Vector3(0f, 0f, 0.02f), new Vector3(0f, 0f, 0.092f), new Vector3(0f, 0f, 0.142f), new Vector3(0f, 0f, 0.172f), new Vector3(0f, 0f, 0.195f),
            new Vector3(0.01f, 0f, 0.02f), new Vector3(0.02f, 0f, 0.087f), new Vector3(0.022f, 0f, 0.132f), new Vector3(0.023f, 0f, 0.16f), new Vector3(0.024f, 0f, 0.18f),
            new Vector3(0.02f, 0f, 0.018f), new Vector3(0.038f, 0f, 0.078f), new Vector3(0.042f, 0f, 0.11f), new Vector3(0.044f, 0f, 0.13f), new Vector3(0.045f, 0f, 0.148f),
        };

        public static int LineCount => s_Lines.Length;

        public static IReadOnlyList<XRHandJointID> GetLineJoints(int lineIndex)
        {
            return s_Lines[lineIndex];
        }

        /// <summary>
        /// 手掌中心那个关节不在任何连线上，不画圆点
        /// </summary>
        public static bool HasDot(int jointIndex)
        {
            return jointIndex != XRHandJointID.Palm.ToIndex();
        }

        /// <summary>
        /// 把第 lineIndex 条线从起点连到第一个没有位姿的关节之前，点写进 output，返回点数；不足两个点时返回 0，表示不画
        /// </summary>
        public static int FillLine(int lineIndex, Vector3[] positions, bool[] valid, Vector3[] output)
        {
            XRHandJointID[] line = s_Lines[lineIndex];
            int count = 0;
            for (int i = 0; i < line.Length; i++)
            {
                int joint = line[i].ToIndex();
                if (!valid[joint])
                {
                    break;
                }

                output[count] = positions[joint];
                count++;
            }

            return count >= 2 ? count : 0;
        }

        /// <summary>
        /// 自检截图用：造一只张开的手，中指指尖落在 middleTip；rotation 把手指方向（+z）和手背方向（+y）转过去，左手是右手的镜像
        /// 各关节的坐标按序号写进 output，和 middleTip 在同一个坐标系
        /// </summary>
        public static void BuildSelfTestHand(bool left, Vector3 middleTip, Quaternion rotation, Vector3[] output)
        {
            Vector3 wrist = middleTip - rotation * LayoutPosition(left, XRHandJointID.MiddleTip.ToIndex());
            for (int i = 0; i < JointCount; i++)
            {
                output[i] = wrist + rotation * LayoutPosition(left, i);
            }
        }

        static Vector3 LayoutPosition(bool left, int jointIndex)
        {
            Vector3 position = s_RightHandLayout[jointIndex];
            if (left)
            {
                position.x = -position.x;
            }

            return position;
        }
    }
}
