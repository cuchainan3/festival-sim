using UnityEngine;

namespace FestivalSIM.Classroom
{
    /// <summary>
    /// 扩散的半径：从手掌到房间盒最远角是最终半径，中间按曲线取；半径不为 0（切除用它的逆矩阵）
    /// </summary>
    public static class SpreadTiming
    {
        public const float MinRadius = 0.001f;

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
