namespace FestivalSIM.Interaction.Core
{
    /// <summary>
    /// 手型的宽限：手型对上以后，graceSeconds 秒内中间有几帧对不上也照算对
    /// 挥得快时手部追踪会抖，同一下里总有几帧手型不对，而 WaveRecognizer 一帧不能判就从头数；一只手一个
    /// </summary>
    public sealed class WaveHandShapeGate
    {
        public const float DefaultGraceSeconds = 0.2f;

        float _lastMatch = float.NegativeInfinity;

        /// <summary>
        /// 这一帧手型对不对（matched），返回宽限后算不算对；手还没对上过时不算
        /// </summary>
        public bool Update(float time, bool matched, float graceSeconds)
        {
            if (matched)
            {
                _lastMatch = time;
                return true;
            }

            return time - _lastMatch <= graceSeconds;
        }

        /// <summary>
        /// 手没在追踪时调，下次要重新对上才算
        /// </summary>
        public void Reset()
        {
            _lastMatch = float.NegativeInfinity;
        }
    }
}
