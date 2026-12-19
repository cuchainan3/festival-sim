using FestivalSIM.Interaction.Core;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Interaction.Toolkit
{
    /// <summary>
    /// 挥手的一帧取样：从手部数据取一只手的掌心和 19 个关节，算横向位置、举没举高、手型对不对
    /// 切换节日的 WaveDetector 和节日里的挥手（例如万圣台）共用；规则和回放录制数据时一样
    /// 结果交给 WaveRecognizer：位置能判才数下数，每一下里手型对的帧要够设置里的比例；每帧不分配内存
    /// </summary>
    public sealed class WaveHandSampler
    {
        static readonly XRHandJointID[] JointIds =
        {
            XRHandJointID.Wrist,
            XRHandJointID.ThumbProximal,
            XRHandJointID.ThumbTip,
            XRHandJointID.IndexProximal,
            XRHandJointID.IndexIntermediate,
            XRHandJointID.IndexDistal,
            XRHandJointID.IndexTip,
            XRHandJointID.MiddleProximal,
            XRHandJointID.MiddleIntermediate,
            XRHandJointID.MiddleDistal,
            XRHandJointID.MiddleTip,
            XRHandJointID.RingProximal,
            XRHandJointID.RingIntermediate,
            XRHandJointID.RingDistal,
            XRHandJointID.RingTip,
            XRHandJointID.LittleProximal,
            XRHandJointID.LittleIntermediate,
            XRHandJointID.LittleDistal,
            XRHandJointID.LittleTip,
        };

        readonly System.Numerics.Vector3[] _joints = new System.Numerics.Vector3[WaveHandShape.JointCount];
        readonly float[] _features = new float[WaveHandShape.FeatureCount];

        /// <summary>
        /// 这一帧这只手的位置能不能判（在追踪、能算横向位置、手掌不太低）；handShape 是手型对不对，palm 是掌心的世界坐标（没追踪到时为零）
        /// </summary>
        public bool Sample(HandTracking hands, Transform head, WaveSettings settings, Handedness hand, out float lateral, out bool handShape, out Vector3 palm)
        {
            lateral = 0f;
            handShape = false;
            palm = Vector3.zero;
            if (hands == null || head == null || !hands.TryGetJointPose(hand, XRHandJointID.Palm, out Pose palmPose))
            {
                return false;
            }

            palm = palmPose.position;
            handShape = ReadJoints(hands, hand)
                && WaveHandShape.TryMeasure(_joints, hand == Handedness.Left, ToNumerics(head.forward), _features)
                && WaveHandShape.MatchesRecorded(_features, settings.HandShapeTolerance);
            System.Numerics.Vector3 headPosition = ToNumerics(head.position);
            System.Numerics.Vector3 palmPosition = ToNumerics(palm);
            if (!WaveSample.TryLateral(headPosition, ToNumerics(head.rotation), palmPosition, out lateral))
            {
                return false;
            }

            return WaveSample.IsRaised(headPosition, palmPosition, settings.MaxDropBelowHead);
        }

        bool ReadJoints(HandTracking hands, Handedness hand)
        {
            for (int i = 0; i < JointIds.Length; i++)
            {
                if (!hands.TryGetJointPose(hand, JointIds[i], out Pose pose))
                {
                    return false;
                }

                _joints[i] = ToNumerics(pose.position);
            }

            return true;
        }

        static System.Numerics.Vector3 ToNumerics(Vector3 value)
        {
            return new System.Numerics.Vector3(value.x, value.y, value.z);
        }

        static System.Numerics.Quaternion ToNumerics(Quaternion value)
        {
            return new System.Numerics.Quaternion(value.x, value.y, value.z, value.w);
        }
    }
}
