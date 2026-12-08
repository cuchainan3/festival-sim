using System.Collections.Generic;
using FestivalSIM.Build.EditorTools;
using FestivalSIM.Recording;
using NUnit.Framework;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 录制包附带的批处理里写的是录制程序的命令行参数：Build 不引用 Recording，这里看住两边的字符串一致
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
