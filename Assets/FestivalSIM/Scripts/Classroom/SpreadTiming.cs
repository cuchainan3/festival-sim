using UnityEngine;

namespace FestivalSIM.Classroom
{
    /// <summary>
    /// 扩散的半径：从手掌到房间盒最远角是最终半径，中间按曲线取；半径不为 0（切除用它的逆矩阵）
    /// </summary>
    public static class SpreadTiming
    {
        public const float MinRadius = 0.001f;

        // 默认节奏（归一化的时间, 归一化的半径）：前 25% 的时间只到 6%，看得清是从手里出来的；中间加速；最后收住
        static readonly Vector2[] DefaultKeys =
        {
            new Vector2(0f, 0f),
            new Vector2(0.25f, 0.06f),
            new Vector2(0.7f, 0.72f),
            new Vector2(1f, 1f),
        };

        /// <summary>
        /// 默认的扩散节奏：起点斜率 0、终点收住，中间各点的斜率保证半径只增不减
        /// </summary>
        public static AnimationCurve DefaultCurve()
        {
            Keyframe[] keys = new Keyframe[DefaultKeys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                float slope;
                if (i == 0)
                {
                    slope = 0f;
                }
                else if (i == keys.Length - 1)
                {
                    slope = 0.3f;
                }
                else
                {
                    slope = MonotoneSlope(DefaultKeys[i - 1], DefaultKeys[i], DefaultKeys[i + 1]);
                }

                keys[i] = new Keyframe(DefaultKeys[i].x, DefaultKeys[i].y, slope, slope);
            }

            return new AnimationCurve(keys);
        }

        // 两边相邻点连线的斜率，再按 Fritsch-Carlson 限到两侧割线斜率的 2.9 倍以内，曲线不回头
        static float MonotoneSlope(Vector2 before, Vector2 at, Vector2 after)
        {
            float central = (after.y - before.y) / (after.x - before.x);
            float left = (at.y - before.y) / (at.x - before.x);
            float right = (after.y - at.y) / (after.x - at.x);
            return Mathf.Min(central, 2.9f * Mathf.Min(left, right));
        }

        /// <summary>
        /// 手掌到房间盒八个角里最远的那个的距离
        /// </summary>
        public static float EndRadius(Vector3 origin, Vector3 roomMin, Vector3 roomMax)
        {
            float far = 0f;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = new Vector3(
                    (corner & 1) == 0 ? roomMin.x : roomMax.x,
                    (corner & 2) == 0 ? roomMin.y : roomMax.y,
                    (corner & 4) == 0 ? roomMin.z : roomMax.z);
                far = Mathf.Max(far, Vector3.Distance(origin, point));
            }

            return Mathf.Max(MinRadius, far);
        }

        /// <summary>
        /// 开始后 elapsed 秒的半径：曲线把 0～1 的时间映到 0～1 的半径（null 时按直线）；到时长或时长不为正时等于最终半径
        /// </summary>
        public static float Radius(float elapsed, float duration, float endRadius, AnimationCurve curve)
        {
            if (duration <= 0f || elapsed >= duration)
            {
                return Mathf.Max(MinRadius, endRadius);
            }

            float time = Mathf.Clamp01(elapsed / duration);
            float fraction = curve != null ? Mathf.Clamp01(curve.Evaluate(time)) : time;
            return Mathf.Max(MinRadius, fraction * endRadius);
        }
    }
}
