using System;
using System.Collections.Generic;
using System.Numerics;

namespace FestivalSIM.Interaction.Core
{
    /// <summary>
    /// 挥手的手型：从一只手 19 个关节的位置算 7 项和手在哪、朝哪转无关的量，和录制的挥手手型比
    /// 标准是 2026-12-08 录的八次挥手（一个人、右手）里的每一帧（WaveHandShapeReference）：各项按标准差归一化后，离最近的一帧够近才算对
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

        public const float DefaultMaxDistance = 1f;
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
        /// 和参考手型比：各项除以 scale 后，离 references（每 7 个数一帧）里最近的一帧的距离不超过 maxDistance 才算对
        /// </summary>
        public static bool Matches(float[] features, float[] references, float[] scale, float maxDistance)
        {
            float limit = maxDistance * maxDistance;
            for (int start = 0; start + FeatureCount <= references.Length; start += FeatureCount)
            {
                float sum = 0f;
                for (int i = 0; i < FeatureCount && sum <= limit; i++)
                {
                    float d = (features[i] - references[start + i]) / scale[i];
                    sum += d * d;
                }

                if (sum <= limit)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 和录制的八次挥手比
        /// </summary>
        public static bool MatchesRecorded(float[] features, float maxDistance)
        {
            return Matches(features, WaveHandShapeReference.Frames, WaveHandShapeReference.Scale, maxDistance);
        }

        /// <summary>
        /// 各项的标准差，用来把 7 项归一化到差不多的尺度
        /// </summary>
        public static float[] Scale(IReadOnlyList<float[]> frames)
        {
            float[] scale = new float[FeatureCount];
            for (int i = 0; i < FeatureCount; i++)
            {
                double mean = 0;
                foreach (float[] frame in frames)
                {
                    mean += frame[i];
                }

                mean /= frames.Count;
                double variance = 0;
                foreach (float[] frame in frames)
                {
                    variance += (frame[i] - mean) * (frame[i] - mean);
                }

                scale[i] = (float)Math.Sqrt(variance / frames.Count);
            }

            return scale;
        }

        /// <summary>
        /// 把录制的挥手帧做成参考：去掉 maxDistance 内其他帧不到 minNeighbors 个的孤立帧（多是追踪抖出来的），其余按顺序排成一串
        /// </summary>
        public static float[] BuildReference(IReadOnlyList<float[]> frames, float[] scale, float maxDistance, int minNeighbors)
        {
            List<float> kept = new List<float>();
            float limit = maxDistance * maxDistance;
            for (int a = 0; a < frames.Count; a++)
            {
                int neighbors = 0;
                for (int b = 0; b < frames.Count && neighbors < minNeighbors; b++)
                {
                    if (a != b && SquaredDistance(frames[a], frames[b], scale) <= limit)
                    {
                        neighbors++;
                    }
                }

                if (neighbors >= minNeighbors)
                {
                    kept.AddRange(frames[a]);
                }
            }

            return kept.ToArray();
        }

        static float SquaredDistance(float[] a, float[] b, float[] scale)
        {
            float sum = 0f;
            for (int i = 0; i < FeatureCount; i++)
            {
                float d = (a[i] - b[i]) / scale[i];
                sum += d * d;
            }

            return sum;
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
