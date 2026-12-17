using System.Collections.Generic;
using System.IO;
using FestivalSIM.Classroom;
using FestivalSIM.Classroom.EditorTools;
using FestivalSIM.Flow;
using FestivalSIM.Flow.Core;
using FestivalSIM.Flow.EditorTools;
using Gsplat;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 顺序里每个节日场景的教室：至多一个、在根物体下面、资产名和节日名对得上、插件设置是教室要的；
    /// 本机已导入这个节日的教室时必须放了（没放就用 ClassroomInstaller 补）
    /// </summary>
    public class ClassroomScenesTests
    {
        static IEnumerable<string> SequenceScenePaths()
        {
            FestivalSequence sequence = AssetDatabase.LoadAssetAtPath<FestivalSequence>(FestivalSceneCreator.SequencePath);
            Assert.That(sequence, Is.Not.Null, "找不到 " + FestivalSceneCreator.SequencePath);
            return sequence.ScenePaths;
        }

        [Test]
        public void FestivalScenes_HaveTheirOwnClassroom()
        {
            foreach (string path in SequenceScenePaths())
            {
                Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                try
                {
                    CheckScene(scene, FestivalTarget.NameFromPath(path));
                }
                finally
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        [Test]
        public void Install_Again_KeepsFestivalEffects()
        {
            const string Festival = "Halloween";
            if (ClassroomInstaller.FindAsset(Festival) == null)
            {
                Assert.Ignore("本机没导入 " + Festival + " 的教室");
            }

            ParticleSystem front = AssetDatabase.LoadAssetAtPath<ParticleSystem>(SpreadEffectAssets.FrontPrefabPath);
            Assert.That(front, Is.Not.Null, "先运行 ClassroomSceneTools.BuildMainBatch 生成默认光点");
            AudioClip clip = AudioClip.Create("Test Start", 441, 1, 44100, false);
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                GameObject root = new GameObject(Festival);
                SceneManager.MoveGameObjectToScene(root, scene);
                Assert.That(ClassroomInstaller.Install(root.transform, Festival), Is.True);
                FestivalClassroom first = root.GetComponentInChildren<FestivalClassroom>();
                first.FrontEffect = front;
                first.StartClip = clip;

                Assert.That(ClassroomInstaller.Install(root.transform, Festival), Is.True);

                FestivalClassroom second = root.GetComponentInChildren<FestivalClassroom>();
                Assert.That(second.FrontEffect, Is.EqualTo(front), "重放教室保留本节日的光点");
                Assert.That(second.StartClip, Is.EqualTo(clip), "重放教室保留本节日的起头声音");
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
                Object.DestroyImmediate(clip);
            }
        }

        static void CheckScene(Scene scene, string festivalName)
        {
            Transform root = ClassroomInstaller.FindFestivalRoot(scene);
            FestivalClassroom[] classrooms = root.GetComponentsInChildren<FestivalClassroom>(true);
            Assert.That(classrooms.Length, Is.LessThanOrEqualTo(1), festivalName + " 里不止一个教室");
            if (classrooms.Length == 0)
            {
                Assert.That(ClassroomInstaller.FindAsset(festivalName), Is.Null,
                    festivalName + " 的教室已导入，但场景里没放；运行 ClassroomInstaller.InstallBatch -festivalName " + festivalName);
                return;
            }

            FestivalClassroom classroom = classrooms[0];
            Assert.That(classroom.transform.parent, Is.EqualTo(root), festivalName + " 的教室要直接挂在根物体下面");
            Assert.That(classroom.name, Is.EqualTo(ClassroomInstaller.ObjectName));
            Assert.That(classroom.transform.position, Is.EqualTo(Vector3.zero), festivalName + " 的教室要在原点");

            GsplatRenderer renderer = classroom.Renderer;
            string assetPath = AssetDatabase.GUIDToAssetPath(renderer.AssetGuid);
            if (!string.IsNullOrEmpty(assetPath))
            {
                Assert.That(Path.GetFileNameWithoutExtension(assetPath), Is.EqualTo(ClassroomInstaller.AssetNameFor(festivalName)),
                    festivalName + " 用错了教室");
            }

            Assert.That(renderer.AsyncUpload, Is.True, festivalName + "：分帧上传");
            Assert.That(renderer.RenderBeforeUploadComplete, Is.False, festivalName + "：传完才画");
            Assert.That(renderer.CutoutsUpdateBounds, Is.False, festivalName + "：切除不收缩包围盒");
            Assert.That(renderer.GammaToLinear, Is.False, festivalName + "：全工程用 Gamma");
        }

        [Test]
        public void AssetNames_FollowTheFestivalName()
        {
            Assert.That(ClassroomInstaller.AssetNameFor(StarterFestivalBuilder.DailyName), Is.EqualTo("B311"));
            Assert.That(ClassroomInstaller.AssetNameFor("Christmas"), Is.EqualTo("B311Christmas"));
            Assert.That(ClassroomInstaller.AssetNameFor("SpringFestival"), Is.EqualTo("B311SpringFestival"));
        }
    }
}
