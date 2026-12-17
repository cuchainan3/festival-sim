using System;
using Gsplat;
using UnityEngine;

namespace FestivalSIM.Classroom
{
    /// <summary>
    /// 读 3DGS 资产里高斯的位置（资产空间），挑"表面"上的点：不透明、不大，多半落在墙面、桌面上
    /// 认插件的 Spark 压缩和不压缩两种资产，别的格式当作没有点
    /// </summary>
    public static class SplatPositions
    {
        public const float MinOpacity = 0.5f;
        public const float MaxScale = 0.1f;

        // 插件 Spark 格式的编码：不透明度一个字节；尺度取对数后在 [-12, 9] 里量化成 1～255
        const float SparkLnScaleMin = -12f;
        const float SparkLnScaleMax = 9f;
        static readonly uint SparkMinOpacityByte = (uint)Mathf.CeilToInt(MinOpacity * 255f);
        static readonly uint SparkMaxScaleByte = (uint)Mathf.FloorToInt((Mathf.Log(MaxScale) - SparkLnScaleMin) * 254f / (SparkLnScaleMax - SparkLnScaleMin) + 1f);

        public static int Count(GsplatAsset asset)
        {
            switch (asset)
            {
                case GsplatAssetSpark spark when spark.PackedSplats != null:
                    return spark.PackedSplats.Length;
                case GsplatAssetUncompressed uncompressed when uncompressed.Positions != null:
                    return uncompressed.Positions.Length;
                default:
                    return 0;
            }
        }

        public static Vector3 Position(GsplatAsset asset, int index)
        {
            if (asset is GsplatAssetSpark spark)
            {
                uint word1 = spark.PackedSplats[index].y;
                uint word2 = spark.PackedSplats[index].z;
                return new Vector3(
                    Mathf.HalfToFloat((ushort)(word1 & 0xFFFFu)),
                    Mathf.HalfToFloat((ushort)(word1 >> 16)),
                    Mathf.HalfToFloat((ushort)(word2 & 0xFFFFu)));
            }

            if (asset is GsplatAssetUncompressed uncompressed)
            {
                return uncompressed.Positions[index];
            }

            throw new NotSupportedException("不认识的 3DGS 资产格式 " + asset.GetType().Name);
        }

        /// <summary>
        /// 不透明度不低于 MinOpacity、最长的轴不超过 MaxScale 米
        /// </summary>
        public static bool IsSurface(GsplatAsset asset, int index)
        {
            if (asset is GsplatAssetSpark spark)
            {
                uint word0 = spark.PackedSplats[index].x;
                uint word3 = spark.PackedSplats[index].w;
                uint largest = Math.Max(word3 & 0xFFu, Math.Max((word3 >> 8) & 0xFFu, (word3 >> 16) & 0xFFu));
                return (word0 >> 24) >= SparkMinOpacityByte && largest <= SparkMaxScaleByte;
            }

            if (asset is GsplatAssetUncompressed uncompressed)
            {
                Vector3 scale = uncompressed.Scales[index];
                float largest = Mathf.Max(scale.x, Mathf.Max(scale.y, scale.z));
                return uncompressed.Colors[index].w >= MinOpacity && largest <= MaxScale;
            }

            return false;
        }

        /// <summary>
        /// 按种子随机抽表面点填进 into，返回填了几个；同一份资产、同一种子结果相同；表面点太少时填不满
        /// </summary>
        public static int Sample(GsplatAsset asset, int seed, Vector3[] into)
        {
            int count = asset != null ? Count(asset) : 0;
            if (count == 0 || into == null || into.Length == 0)
            {
                return 0;
            }

            System.Random random = new System.Random(seed);
            int filled = 0;
            int attempts = into.Length * 8;
            for (int i = 0; i < attempts && filled < into.Length; i++)
            {
                int index = random.Next(count);
                if (IsSurface(asset, index))
                {
                    into[filled] = Position(asset, index);
                    filled++;
                }
            }

            return filled;
        }
    }
}
