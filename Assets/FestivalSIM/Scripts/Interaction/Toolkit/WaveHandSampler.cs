using FestivalSIM.Interaction.Core;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Interaction.Toolkit
{
    /// <summary>
    /// 挥手的一帧取样：从手部数据取一只手的掌心和 19 个关节，算横向位置、举没举高、手型对不对（含宽限）
    /// 切换节日的 WaveDetector 和节日里的挥手（例如万圣台）共用；规则和回放录制数据时一样
    /// 一个取样器管两只手，各自记手型的宽限；每帧不分配内存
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
        readonly WaveHandShapeGate _left = new WaveHandShapeGate();
        readonly WaveHandShapeGate _right = new WaveHandShapeGate();

        /// <summary>
        /// 这一帧这只手能不能判：手型对（含宽限）、能算横向位置、手掌不太低；palm 是掌心的世界坐标，没追踪到时为零
        /// </summary>
        public bool Sample(HandTracking hands, Transform head, WaveSettings settings, Handedness hand, float time, out float lateral, out Vector3 palm)
        {
            lateral = 0f;
            palm = Vector3.zero;
            WaveHandShapeGate gate = hand == Handedness.Left ? _left : _right;
            if (hands == null || head == null || !hands.TryGetJointPose(hand, XRHandJointID.Palm, out Pose palmPose))
            {
                gate.Reset();
                return false;
            }

            palm = palmPose.position;
            bool matched = ReadJoints(hands, hand)
                && WaveHandShape.TryMeasure(_joints, hand == Handedness.Left, ToNumerics(head.forward), _features)
                && WaveHandShape.MatchesRecorded(_features, settings.HandShapeTolerance);
            bool shapeHeld = gate.Update(time, matched, settings.HandShapeGraceSeconds);
            System.Numerics.Vector3 headPosition = ToNumerics(head.position);
            System.Numerics.Vector3 palmPosition = ToNumerics(palm);
            if (!WaveSample.TryLateral(headPosition, ToNumerics(head.rotation), palmPosition, out lateral))
            {
                return false;
            }

            return shapeHeld && WaveSample.IsRaised(headPosition, palmPosition, settings.MaxDropBelowHead);
        }

        /// <summary>
        /// 手没在追踪或不再判时调，下次要重新对上手型才算
        /// </summary>
        public void Reset()
        {
            _left.Reset();
            _right.Reset();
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
