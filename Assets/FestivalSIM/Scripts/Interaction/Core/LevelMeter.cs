using System;

namespace FestivalSIM.Interaction.Core
{
    /// <summary>
    /// 一段声音样本的电平：均方根，0 到 1（样本本身在 -1 到 1 之间）；纯计算，不分配内存
    /// </summary>
    public static class LevelMeter
    {
        /// <summary>
        /// 样本的均方根；没有样本时为 0
        /// </summary>
        public static float Rms(ReadOnlySpan<float> samples)
        {
            if (samples.Length == 0)
            {
                return 0f;
            }

            double sum = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                double value = samples[i];
                sum += value * value;
            }

            return (float)Math.Sqrt(sum / samples.Length);
        }
    }
}
