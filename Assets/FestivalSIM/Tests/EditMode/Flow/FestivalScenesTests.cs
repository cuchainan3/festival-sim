using System.Collections.Generic;
using System.Linq;
using FestivalSIM.Flow;
using FestivalSIM.Flow.Core;
using FestivalSIM.Flow.EditorTools;
using NUnit.Framework;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 节日场景的结构检查：顺序和 Scenes/Festivals/ 一一对应；每个节日场景（含开发用的检查场景）只有一个挂 FestivalScene 的根物体，
    /// 不含只在主场景里有的东西。组员改了节日场景、改名或挪动以后，在 Test Runner 里跑这一组
    /// </summary>
    public class FestivalScenesTests
    {
        static IEnumerable<string> FestivalScenePaths()
        {
            return AssetDatabase.FindAssets("t:Scene", new[] { FestivalSceneCreator.FestivalsFolder })
                .Select(guid => AssetDatabase.GUIDToAssetPath(guid))
                .OrderBy(path => path, System.StringComparer.Ordinal);
        }

        // 结构检查覆盖顺序里的节日和开发用的节日场景
        static IEnumerable<string> StructureCheckedScenePaths()
        {
            return FestivalScenePaths().Concat(new[] { InteractionCheckSceneBuilder.ScenePath });
        }

        static FestivalSequence LoadSequence()
        {
            FestivalSequence sequence = AssetDatabase.LoadAssetAtPath<FestivalSequence>(FestivalSceneCreator.SequencePath);
            Assert.That(sequence, Is.Not.Null, "找不到 " + FestivalSceneCreator.SequencePath);
            return sequence;
        }

        [Test]
        public void Sequence_PathsExistAndNamesAreUnique()
        {
            FestivalSequence sequence = LoadSequence();
            Assert.That(sequence.ScenePaths, Is.Not.Empty);
            foreach (string path in sequence.ScenePaths)
            {
                Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(path), Is.Not.Null, "顺序里的场景不存在（改名或挪动了？）：" + path);
            }

            List<string> names = sequence.ScenePaths.Select(FestivalTarget.NameFromPath).ToList();
            Assert.That(names, Is.Unique, "节日名（场景文件名）不能重复");
        }

        [Test]
        public void Sequence_MatchesFestivalsFolder()
        {
            List<string> inSequence = LoadSequence().ScenePaths.OrderBy(path => path, System.StringComparer.Ordinal).ToList();
            List<string> inFolder = FestivalScenePaths().ToList();

            Assert.That(inFolder, Is.EqualTo(inSequence),
                FestivalSceneCreator.FestivalsFolder + " 下只放顺序里的节日，顺序里的节日都在这里");
        }

        [TestCaseSource(nameof(StructureCheckedScenePaths))]
        public void FestivalScene_HasSingleFestivalRoot_AndNoMainSceneObjects(string path)
        {
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                GameObject[] roots = scene.GetRootGameObjects();
                Assert.That(roots, Has.Length.EqualTo(1), "所有东西放在唯一的根物体下面");
                Assert.That(roots[0].GetComponent<FestivalScene>(), Is.Not.Null, "根物体上要挂 FestivalScene");

                AssertNone<Camera>(roots[0], "相机");
                AssertNone<AudioListener>(roots[0], "AudioListener");
                AssertNone<EventSystem>(roots[0], "EventSystem");
                AssertNone<XROrigin>(roots[0], "XR Origin");
                AssertNone<XRInteractionManager>(roots[0], "XRInteractionManager");
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        static void AssertNone<T>(GameObject root, string what) where T : Component
        {
            T[] found = root.GetComponentsInChildren<T>(true);
            Assert.That(found, Is.Empty, what + " 只在主场景里有：" + string.Join("、", found.Select(component => component.name)));
        }
    }
}
