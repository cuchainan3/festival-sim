using FestivalSIM.Splat.EditorTools;
using NUnit.Framework;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// B311 教室资产的命名约定，查看场景工具和放教室的工具共用
    /// </summary>
    public class SplatNamesTests
    {
        [Test]
        public void FestivalPart_SplitsTheB311Prefix()
        {
            Assert.That(SplatNames.FestivalPart("B311"), Is.EqualTo(string.Empty));
            Assert.That(SplatNames.FestivalPart("B311Christmas"), Is.EqualTo("Christmas"));
            Assert.That(SplatNames.FestivalPart("Flower"), Is.Null);
            Assert.That(SplatNames.FestivalPart(null), Is.Null);
        }

        [Test]
        public void AssetName_AddsTheB311Prefix()
        {
            Assert.That(SplatNames.AssetName(string.Empty), Is.EqualTo("B311"));
            Assert.That(SplatNames.AssetName("Halloween"), Is.EqualTo("B311Halloween"));
        }

        [Test]
        public void ViewerScenePath_FollowsTheNames()
        {
            Assert.That(B311ViewerSceneBuilder.ScenePathFor("B311"), Is.EqualTo(B311ViewerSceneBuilder.ScenePath));
            Assert.That(B311ViewerSceneBuilder.ScenePathFor("B311Christmas"), Does.EndWith("/B311Viewer_Christmas.unity"));
            Assert.That(() => B311ViewerSceneBuilder.ScenePathFor("Flower"), Throws.ArgumentException);
        }
    }
}
