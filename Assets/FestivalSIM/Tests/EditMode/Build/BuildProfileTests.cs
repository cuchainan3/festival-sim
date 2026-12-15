using System.Collections.Generic;
using FestivalSIM.Build.EditorTools;
using FestivalSIM.Recording;
using NUnit.Framework;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 打包配置的约定：录制包批处理里的参数和录制程序一致（Build 不引用 Recording，靠这里看住）；对照包只差渲染方式
    /// </summary>
    public class BuildProfileTests
    {
        [Test]
        public void NoCameraBatch_PassesTheRecorderNoCameraArgument()
        {
            string content = FindContent(BuildProfile.GestureRecorder.ExtraFiles, "NoCamera.bat");

            StringAssert.Contains("FestivalSIM.exe\" " + HeadsetCameraCapture.NoCameraArgument, content);
        }

        [Test]
        public void PracticeBatch_PassesThePracticeAndRecordingsDirectoryArguments()
        {
            string content = FindContent(BuildProfile.GestureRecorder.SiblingFiles, "GestureRecorder-practice.bat");

            StringAssert.Contains(" " + GestureRecorder.PracticeArgument + " ", content);
            StringAssert.Contains(" " + RecordingLocations.RecordingsDirectoryArgument + " ", content);
        }

        [Test]
        public void MultipassViewer_DiffersFromViewerOnlyInStereoMode()
        {
            AssertDiffersOnlyInStereoMode(BuildProfile.SplatViewer, BuildProfile.SplatViewerMultipass);
        }

        [Test]
        public void MultipassChristmasViewer_DiffersFromChristmasViewerOnlyInStereoMode()
        {
            AssertDiffersOnlyInStereoMode(BuildProfile.B311ChristmasViewer, BuildProfile.B311ChristmasViewerMultipass);
        }

        [Test]
        public void OtherProfiles_UseSinglePassInstanced()
        {
            Assert.That(BuildProfile.TemplateDemo.Stereo, Is.EqualTo(BuildProfile.StereoMode.SinglePassInstanced));
            Assert.That(BuildProfile.GestureRecorder.Stereo, Is.EqualTo(BuildProfile.StereoMode.SinglePassInstanced));
            Assert.That(BuildProfile.B311Viewer.Stereo, Is.EqualTo(BuildProfile.StereoMode.SinglePassInstanced));
        }

        static void AssertDiffersOnlyInStereoMode(BuildProfile viewer, BuildProfile multipass)
        {
            Assert.That(viewer.Stereo, Is.EqualTo(BuildProfile.StereoMode.SinglePassInstanced));
            Assert.That(multipass.Stereo, Is.EqualTo(BuildProfile.StereoMode.MultiPass));
            Assert.That(multipass.Scenes, Is.EqualTo(viewer.Scenes));
            Assert.That(multipass.HandbookPath, Is.EqualTo(viewer.HandbookPath));
            Assert.That(multipass.Options, Is.EqualTo(viewer.Options));
            Assert.That(multipass.Name, Is.Not.EqualTo(viewer.Name));
        }

        static string FindContent(IReadOnlyList<KeyValuePair<string, string>> files, string name)
        {
            foreach (KeyValuePair<string, string> file in files)
            {
                if (file.Key == name)
                {
                    return file.Value;
                }
            }

            Assert.Fail("打包配置里没有 " + name);
            return null;
        }
    }
}
