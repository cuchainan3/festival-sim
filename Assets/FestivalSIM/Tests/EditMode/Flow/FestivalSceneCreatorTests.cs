using FestivalSIM.Flow.EditorTools;
using NUnit.Framework;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 新建节日时节日名的检查：名字会成为程序集名、命名空间和场景名
    /// </summary>
    public class FestivalSceneCreatorTests
    {
        [TestCase("Halloween")]
        [TestCase("MidAutumn2")]
        public void NameFormat_Accepts(string name)
        {
            Assert.That(FestivalSceneCreator.CheckNameFormat(name), Is.Null);
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase("halloween")]
        [TestCase("Mid-Autumn")]
        [TestCase("Mid Autumn")]
        [TestCase("2024Festival")]
        [TestCase("中秋")]
        [TestCase("ABCDEFGHIJKLMNOPQRSTUVWXYZABCDEFG")]
        public void NameFormat_Rejects(string name)
        {
            Assert.That(FestivalSceneCreator.CheckNameFormat(name), Is.Not.Null);
        }

        [Test]
        public void ExistingFestival_IsRejected()
        {
            Assert.That(FestivalSceneCreator.CheckName(StarterFestivalBuilder.SampleName), Does.Contain(StarterFestivalBuilder.SampleName));
        }
    }
}
