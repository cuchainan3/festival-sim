using FestivalSIM.Classroom;
using FestivalSIM.Classroom.EditorTools;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 工具生成的默认光点素材：波前光点排 3003（两份教室之上）、不自动播放、自己不发；插件着色器带着扩散边缘高光的补丁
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

            Assert.That(front.renderQueue, Is.EqualTo(SpreadFrontEffect.RenderQueue));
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
        public void PluginShader_HasSpreadEdgeGlowPatch()
        {
            // 插件升级会冲掉补丁：这条失败时，照 Splat 模块代码事实里"插件补丁"一节把它补回 Gsplat.shader
            string shader = System.IO.File.ReadAllText("Packages/wu.yize.gsplat/Runtime/Shaders/Gsplat.shader");

            Assert.That(shader, Does.Contain("FestivalSIM 补丁"));
            foreach (string name in new[] { "_FestivalSpreadSphere", "_FestivalSpreadGlow", "_FestivalSpreadShrink" })
            {
                Assert.That(shader, Does.Contain(name), "插件着色器里没有 " + name + "，ClassroomSpread 设的全局变量就没人读");
            }
        }

        [Test]
        public void SpreadSettings_DefaultsHaveEdgeGlow()
        {
            SpreadSettings settings = ScriptableObject.CreateInstance<SpreadSettings>();
            try
            {
                Assert.That(settings.EdgeGlowIntensity, Is.GreaterThan(0f), "默认开着高光");
                Assert.That(settings.EdgeGlowWidth, Is.GreaterThan(0f));
                Assert.That(settings.EdgeShrink, Is.InRange(0f, 1f));
            }
            finally
            {
                Object.DestroyImmediate(settings);
            }
        }
    }
}
