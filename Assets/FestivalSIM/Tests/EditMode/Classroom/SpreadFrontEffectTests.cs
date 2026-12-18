using FestivalSIM.Classroom;
using Gsplat;
using NUnit.Framework;
using UnityEngine;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 波前光点：距离进入 [0, 半径 + 带宽] 的抽样点发一次，同一个半径再调不重发；没配预制体不发
    /// </summary>
    public class SpreadFrontEffectTests
    {
        const float Band = 0.2f;
        const int MaxPoints = 64;

        GameObject _parent;
        GameObject _classroom;
        ParticleSystem _template;
        GsplatAssetSpark _asset;

        [SetUp]
        public void Create()
        {
            PlyTestData.Splat[] splats = new PlyTestData.Splat[40];
            for (int i = 0; i < splats.Length; i++)
            {
                splats[i] = PlyTestData.Surface(new Vector3(0.25f * (i + 1), 1f, 0f));
            }

            _asset = PlyTestData.Load<GsplatAssetSpark>(splats);
            _parent = new GameObject("Spread");
            _classroom = new GameObject("Classroom");
            _template = new GameObject("Template").AddComponent<ParticleSystem>();
            ParticleSystem.MainModule main = _template.main;
            main.playOnAwake = false;
        }

        [TearDown]
        public void Destroy()
        {
            Object.DestroyImmediate(_parent);
            Object.DestroyImmediate(_classroom);
            Object.DestroyImmediate(_template.gameObject);
            Object.DestroyImmediate(_asset);
        }

        int ExpectedWithin(float radius)
        {
            Vector3[] samples = new Vector3[MaxPoints];
            int count = SplatPositions.Sample(_asset, SpreadFrontEffect.SampleSeed, samples);
            int within = 0;
            for (int i = 0; i < count; i++)
            {
                if (samples[i].magnitude <= radius + Band)
                {
                    within++;
                }
            }

            return within;
        }

        [Test]
        public void Apply_EmitsEachPointOnce_WhenFrontReachesIt()
        {
            SpreadFrontEffect effect = new SpreadFrontEffect(_parent.transform);

            effect.Begin(_asset, _classroom.transform, Vector3.zero, _template, MaxPoints, Band);
            Assert.That(effect.PointCount, Is.EqualTo(MaxPoints));

            effect.Apply(3f);
            int afterThree = effect.EmittedCount;
            Assert.That(afterThree, Is.EqualTo(ExpectedWithin(3f)));
            Assert.That(afterThree, Is.GreaterThan(0).And.LessThan(MaxPoints));

            effect.Apply(3f);
            Assert.That(effect.EmittedCount, Is.EqualTo(afterThree), "同一个半径不重发");

            effect.Apply(20f);
            Assert.That(effect.EmittedCount, Is.EqualTo(MaxPoints));

            effect.End();
            Assert.That(effect.PointCount, Is.Zero);
        }

        [Test]
        public void Begin_WithoutPrefab_EmitsNothing()
        {
            SpreadFrontEffect effect = new SpreadFrontEffect(_parent.transform);

            effect.Begin(_asset, _classroom.transform, Vector3.zero, null, MaxPoints, Band);
            effect.Apply(20f);

            Assert.That(effect.EmittedCount, Is.Zero);
            Assert.That(effect.System, Is.Null);
        }
    }
}
