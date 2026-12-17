using FestivalSIM.Classroom;
using Gsplat;
using NUnit.Framework;
using UnityEngine;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 从插件资产里读位置、挑表面点：压缩和不压缩两种资产都和写进 .ply 的一致；透明的、大的不算表面；同一种子抽样结果不变
    /// </summary>
    public class SplatPositionsTests
    {
        static PlyTestData.Splat[] MixedSplats()
        {
            PlyTestData.Splat[] splats = new PlyTestData.Splat[200];
            System.Random random = new System.Random(7);
            for (int i = 0; i < splats.Length; i++)
            {
                Vector3 position = new Vector3((float)(random.NextDouble() * 17.5 - 12.5), (float)(random.NextDouble() * 3.0), (float)(random.NextDouble() * 9.8 - 5.5));
                splats[i] = PlyTestData.Surface(position);
                if (i % 4 == 1)
                {
                    splats[i].OpacityLogit = -3f;
                }
                else if (i % 4 == 2)
                {
                    splats[i].LogScale = Mathf.Log(0.5f);
                }
            }

            return splats;
        }

        [Test]
        public void Position_MatchesPly_ForBothFormats()
        {
            PlyTestData.Splat[] splats = MixedSplats();
            GsplatAssetSpark spark = PlyTestData.Load<GsplatAssetSpark>(splats);
            GsplatAssetUncompressed uncompressed = PlyTestData.Load<GsplatAssetUncompressed>(splats);
            try
            {
                Assert.That(SplatPositions.Count(spark), Is.EqualTo(splats.Length));
                Assert.That(SplatPositions.Count(uncompressed), Is.EqualTo(splats.Length));
                for (int i = 0; i < splats.Length; i++)
                {
                    Assert.That(Vector3.Distance(SplatPositions.Position(spark, i), splats[i].Position), Is.LessThan(0.01f), "压缩的第 " + i + " 个（半精度）");
                    Assert.That(SplatPositions.Position(uncompressed, i), Is.EqualTo(splats[i].Position), "不压缩的第 " + i + " 个");
                }
            }
            finally
            {
                Object.DestroyImmediate(spark);
                Object.DestroyImmediate(uncompressed);
            }
        }

        [Test]
        public void IsSurface_RejectsTransparentAndLarge()
        {
            PlyTestData.Splat[] splats = MixedSplats();
            GsplatAssetSpark spark = PlyTestData.Load<GsplatAssetSpark>(splats);
            GsplatAssetUncompressed uncompressed = PlyTestData.Load<GsplatAssetUncompressed>(splats);
            try
            {
                for (int i = 0; i < splats.Length; i++)
                {
                    bool expected = i % 4 != 1 && i % 4 != 2;
                    Assert.That(SplatPositions.IsSurface(spark, i), Is.EqualTo(expected), "压缩的第 " + i + " 个");
                    Assert.That(SplatPositions.IsSurface(uncompressed, i), Is.EqualTo(expected), "不压缩的第 " + i + " 个");
                }
            }
            finally
            {
                Object.DestroyImmediate(spark);
                Object.DestroyImmediate(uncompressed);
            }
        }

        [Test]
        public void Sample_SameSeedSameResult_OnlySurfacePoints()
        {
            PlyTestData.Splat[] splats = MixedSplats();
            GsplatAssetSpark spark = PlyTestData.Load<GsplatAssetSpark>(splats);
            try
            {
                Vector3[] first = new Vector3[50];
                Vector3[] second = new Vector3[50];
                int firstCount = SplatPositions.Sample(spark, 11, first);
                int secondCount = SplatPositions.Sample(spark, 11, second);

                Assert.That(firstCount, Is.EqualTo(50));
                Assert.That(secondCount, Is.EqualTo(firstCount));
                Assert.That(second, Is.EqualTo(first));
                for (int i = 0; i < firstCount; i++)
                {
                    bool fromSurface = false;
                    for (int j = 0; j < splats.Length && !fromSurface; j++)
                    {
                        fromSurface = SplatPositions.IsSurface(spark, j) && SplatPositions.Position(spark, j) == first[i];
                    }

                    Assert.That(fromSurface, Is.True, "第 " + i + " 个抽样点不是表面点");
                }
            }
            finally
            {
                Object.DestroyImmediate(spark);
            }
        }
    }
}
