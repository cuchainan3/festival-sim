using System.Numerics;

namespace FestivalSIM.Interaction.Core
{
    /// <summary>
    /// 挥手判断的输入：一帧里头和手的位姿怎样变成"横向位置""能不能判"
    /// 游戏里的 WaveDetector 和回放录制数据的命令都用这里，两边算得一样
    /// </summary>
    public static class WaveSample
    {
        public const float DefaultMaxDropBelowHead = 0.5f;
        public const float DefaultOpenHandDistance = 0.1f;

        /// <summary>
        /// 手掌相对头、投到头朝向的水平右方向上的距离（米）；头几乎朝正上、正下看时没有水平右方向，返回 false
        /// </summary>
        public static bool TryLateral(Vector3 headPosition, Quaternion headRotation, Vector3 palm, out float lateral)
        {
            Vector3 right = Vector3.Transform(Vector3.UnitX, headRotation);
            right.Y = 0f;
            if (right.LengthSquared() <= 1e-6f)
            {
                lateral = 0f;
                return false;
            }

            lateral = Vector3.Dot(palm - headPosition, Vector3.Normalize(right));
            return true;
        }

        /// <summary>
        /// 手掌不低于头以下 maxDropBelowHead 米
        /// </summary>
        public static bool IsRaised(Vector3 headPosition, Vector3 palm, float maxDropBelowHead)
        {
            return palm.Y - headPosition.Y >= -maxDropBelowHead;
        }

        /// <summary>
        /// 手张开：食指尖、中指尖离手掌都超过 openHandDistance 米
        /// </summary>
        public static bool IsOpen(Vector3 palm, Vector3 indexTip, Vector3 middleTip, float openHandDistance)
        {
            float limit = openHandDistance * openHandDistance;
            return Vector3.DistanceSquared(indexTip, palm) > limit && Vector3.DistanceSquared(middleTip, palm) > limit;
        }
    }
}
