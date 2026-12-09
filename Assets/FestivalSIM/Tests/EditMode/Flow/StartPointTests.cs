using FestivalSIM.Flow.Core;
using NUnit.Framework;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 起点的优先级（Editor 指定的 > 命令行 > 顺序里的第一个）、命令行参数和加载完的场景怎样对上目标
    /// </summary>
    public class StartPointTests
    {
        const string PathA = "Assets/FestivalSIM/Scenes/Festivals/A.unity";
        const string PathB = "Assets/FestivalSIM/Scenes/Festivals/B.unity";
        const string DevPath = "Assets/FestivalSIM/Scenes/Dev/Check.unity";

        static readonly string[] Sequence = { PathA, PathB };

        [Test]
        public void EditorScene_WinsOverCommandLineAndSequence()
        {
            FestivalTarget target = StartPoint.Resolve(DevPath, "B", Sequence);

            Assert.That(target.LoadKey, Is.EqualTo(DevPath));
            Assert.That(target.Name, Is.EqualTo("Check"));
        }

        [Test]
        public void CommandLine_InSequence_UsesItsPath()
        {
            FestivalTarget target = StartPoint.Resolve(null, "B", Sequence);

            Assert.That(target.LoadKey, Is.EqualTo(PathB));
        }

        [Test]
        public void CommandLine_NotInSequence_LoadsByName()
        {
            FestivalTarget target = StartPoint.Resolve(string.Empty, "InteractionCheck", Sequence);

            Assert.That(target.Name, Is.EqualTo("InteractionCheck"));
            Assert.That(target.LoadKey, Is.EqualTo("InteractionCheck"));
        }

        [Test]
        public void NothingGiven_UsesFirstInSequence_OrNone()
        {
            Assert.That(StartPoint.Resolve(null, null, Sequence).LoadKey, Is.EqualTo(PathA));
            Assert.That(StartPoint.Resolve(null, null, new string[0]).IsNone, Is.True);
        }

        [Test]
        public void FindArgument_ReturnsValueAfterFlag()
        {
            Assert.That(StartPoint.FindArgument(new[] { "game.exe", "-startFestival", "Sample", "-debugView" }, StartPoint.CommandLineFlag),
                Is.EqualTo("Sample"));
            Assert.That(StartPoint.FindArgument(new[] { "game.exe", "-startFestival" }, StartPoint.CommandLineFlag), Is.Null);
            Assert.That(StartPoint.FindArgument(new[] { "game.exe" }, StartPoint.CommandLineFlag), Is.Null);
        }

        [Test]
        public void Matches_ComparesPathForPathKey_NameForNameKey()
        {
            FestivalTarget byPath = FestivalTarget.FromPath(PathA);
            Assert.That(byPath.Matches(PathA), Is.True);
            Assert.That(byPath.Matches("Assets/Other/A.unity"), Is.False, "同名但不同路径的场景不算");

            FestivalTarget byName = FestivalTarget.FromName("Check");
            Assert.That(byName.Matches(DevPath), Is.True);
            Assert.That(byName.Matches(PathA), Is.False);
        }
    }
}
