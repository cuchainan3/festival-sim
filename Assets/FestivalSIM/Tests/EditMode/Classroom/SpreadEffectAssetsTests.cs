using FestivalSIM.Classroom;
using FestivalSIM.Classroom.EditorTools;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 工具生成的默认光点素材：波前光点和手掌处的光都排 3003（两份教室之上）；都不自动播放；波前的自己不发、手掌处的一下发完
    /// </summary>
    public class SpreadEffectAssetsTests
    {
        static T Load<T>(string path) where T : Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            Assert.That(asset, Is.Not.Null, path + " 不在；运行 ClassroomSceneTools.BuildMainBatch 生成");
            return asset;
        }

        [Test]
        public void Materials_DrawAboveBothClassrooms()
        {
            Material front = Load<Material>(SpreadEffectAssets.FrontMaterialPath);
            Material burst = Load<Material>(SpreadEffectAssets.BurstMaterialPath);

            Assert.That(front.renderQueue, Is.EqualTo(SpreadFrontEffect.RenderQueue));
            Assert.That(burst.renderQueue, Is.EqualTo(SpreadEffectAssets.BurstRenderQueue));
            Assert.That(front.GetTexture("_BaseMap"), Is.Not.Null, "光点要有圆的贴图");
        }

        [Test]
        public void FrontSparkle_EmitsOnlyWhenTold()
        {
            ParticleSystem front = Load<ParticleSystem>(SpreadEffectAssets.FrontPrefabPath);

            Assert.That(front.main.playOnAwake, Is.False);
            Assert.That(front.emission.enabled, Is.False);
            Assert.That(front.main.simulationSpace, Is.EqualTo(ParticleSystemSimulationSpace.World));
            Assert.That(front.GetComponent<ParticleSystemRenderer>().sharedMaterial, Is.EqualTo(Load<Material>(SpreadEffectAssets.FrontMaterialPath)));
        }

        [Test]
        public void PalmBurst_BurstsOnce()
        {
            ParticleSystem burst = Load<ParticleSystem>(SpreadEffectAssets.BurstPrefabPath);

            Assert.That(burst.main.playOnAwake, Is.False);
            Assert.That(burst.main.loop, Is.False);
            Assert.That(burst.emission.burstCount, Is.GreaterThan(0));
            Assert.That(burst.GetComponent<ParticleSystemRenderer>().sharedMaterial, Is.EqualTo(Load<Material>(SpreadEffectAssets.BurstMaterialPath)));
        }
    }
}
