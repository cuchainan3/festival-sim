using System;
using System.Numerics;

namespace FestivalSIM.Interaction.Core
{
    /// <summary>
    /// 挥手的手型：从一只手 19 个关节的位置算 7 项和手在哪、朝哪转无关的量，和录制的挥手手型比
    /// 标准是 2026-12-08 录的八次挥手（一个人、右手）：每项取八次各自平均的平均，允许偏离按这一项在录制里的标准差乘倍数
    /// 游戏里的 WaveHandSampler 和回放录制数据的命令都用这里，两边算得一样
    /// </summary>
    public static class WaveHandShape
    {
        /// <summary>
        /// 算手型要的关节，<see cref="TryMeasure"/> 的 joints 按这个顺序给
        /// </summary>
        public enum Joint
        {
            Wrist,
            ThumbProximal,
            ThumbTip,
            IndexProximal,
            IndexIntermediate,
            IndexDistal,
            IndexTip,
            MiddleProximal,
            MiddleIntermediate,
            MiddleDistal,
            MiddleTip,
            RingProximal,
            RingIntermediate,
            RingDistal,
            RingTip,
            LittleProximal,
            LittleIntermediate,
            LittleDistal,
            LittleTip,
        }

        public const int JointCount = 19;
        public const int FeatureCount = 7;

        /// <summary>
        /// 7 项的名字，和 features 的下标一一对应
        /// </summary>
        public static readonly string[] FeatureNames =
        {
            "食指伸直", "中指伸直", "无名指伸直", "小指伸直", "拇指张开（度）", "手指张开（度）", "掌心朝前",
        };

        /// <summary>
        /// 八次挥手各项的标准值（由 WaveReplayCommand 从录制数据算出，回放时会重算比对）
        /// </summary>
        public static readonly float[] RecordedMean = { 0.9312f, 0.8868f, 0.8874f, 0.9165f, 21.8424f, 21.8149f, -0.7238f };

        /// <summary>
        /// 八次挥手全部帧里各项的标准差
        /// </summary>
        public static readonly float[] RecordedDeviation = { 0.1692f, 0.2166f, 0.2125f, 0.1654f, 20.6888f, 14.7838f, 0.1794f };

        public const float DefaultTolerance = 1.5f;
        public const float DefaultMinRatio = 0.5f;

        static readonly Joint[][] Fingers =
        {
            new[] { Joint.IndexProximal, Joint.IndexIntermediate, Joint.IndexDistal, Joint.IndexTip },
            new[] { Joint.MiddleProximal, Joint.MiddleIntermediate, Joint.MiddleDistal, Joint.MiddleTip },
            new[] { Joint.RingProximal, Joint.RingIntermediate, Joint.RingDistal, Joint.RingTip },
            new[] { Joint.LittleProximal, Joint.LittleIntermediate, Joint.LittleDistal, Joint.LittleTip },
        };

        /// <summary>
        /// 算 7 项写进 features；关节重合（追踪丢了）算不出时返回 false
        /// headForward 是头的朝向；左手的掌心法线翻转，左右手用同一个标准
        /// </summary>
        public static bool TryMeasure(Vector3[] joints, bool isLeft, Vector3 headForward, float[] features)
        {
            if (joints == null || joints.Length < JointCount || features == null || features.Length < FeatureCount)
            {
                throw new ArgumentException("joints 要 " + JointCount + " 个，features 要 " + FeatureCount + " 个");
            }

            for (int finger = 0; finger < Fingers.Length; finger++)
            {
                Joint[] bones = Fingers[finger];
                Vector3 proximal = joints[(int)bones[0]];
                Vector3 intermediate = joints[(int)bones[1]];
                Vector3 distal = joints[(int)bones[2]];
                Vector3 tip = joints[(int)bones[3]];
                float length = Vector3.Distance(proximal, intermediate) + Vector3.Distance(intermediate, distal) + Vector3.Distance(distal, tip);
                if (!(length > 1e-4f))
                {
                    return false;
                }

                features[finger] = Vector3.Distance(proximal, tip) / length;
            }

            Vector3 wrist = joints[(int)Joint.Wrist];
            Vector3 indexProximal = joints[(int)Joint.IndexProximal];
            Vector3 littleProximal = joints[(int)Joint.LittleProximal];
            Vector3 thumb = joints[(int)Joint.ThumbTip] - joints[(int)Joint.ThumbProximal];
            Vector3 palmDirection = indexProximal - wrist;
            Vector3 index = joints[(int)Joint.IndexTip] - indexProximal;
            Vector3 little = joints[(int)Joint.LittleTip] - littleProximal;
            Vector3 normal = Vector3.Cross(palmDirection, littleProximal - wrist);
            if (!TryAngle(thumb, palmDirection, out float thumbAngle) || !TryAngle(index, little, out float spread)
                || !(normal.LengthSquared() > 1e-10f) || !(headForward.LengthSquared() > 1e-10f))
            {
                return false;
            }

            float facing = Vector3.Dot(Vector3.Normalize(normal), Vector3.Normalize(headForward));
            features[4] = thumbAngle;
            features[5] = spread;
            features[6] = isLeft ? -facing : facing;
            return true;
        }

        /// <summary>
        /// 每一项都离标准值不超过 tolerance 倍标准差才算手型对
        /// </summary>
        public static bool Matches(float[] features, float[] mean, float[] deviation, float tolerance)
        {
            for (int i = 0; i < FeatureCount; i++)
            {
                if (Math.Abs(features[i] - mean[i]) > tolerance * deviation[i])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 和录制的八次挥手比
        /// </summary>
        public static bool MatchesRecorded(float[] features, float tolerance)
        {
            return Matches(features, RecordedMean, RecordedDeviation, tolerance);
        }

        static bool TryAngle(Vector3 a, Vector3 b, out float degrees)
        {
            float lengths = a.Length() * b.Length();
            if (!(lengths > 1e-8f))
            {
                degrees = 0f;
                return false;
            }

            float cosine = Math.Clamp(Vector3.Dot(a, b) / lengths, -1f, 1f);
            degrees = (float)(Math.Acos(cosine) * 180.0 / Math.PI);
            return true;
        }
    }
}
