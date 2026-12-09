using System;
using System.Collections;
using System.Collections.Generic;
using FestivalSIM.Flow;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace FestivalSIM.Tests.PlayMode
{
    /// <summary>
    /// 切换的冒烟测试：用测试自己的顺序和两个极简场景，启动后进入第一个，切换一次后只剩第二个
    /// 这两个场景不在 Build Settings 里，能加载就说明 Editor 的加载钩子在 FestivalFlow 启动前已经注入
    /// </summary>
    public class FestivalFlowPlayTests
    {
        const float TimeoutSeconds = 10f;

        [UnityTest]
        public IEnumerator Flow_EntersFirst_ThenSwitchesToSecond()
        {
#if UNITY_EDITOR
            string firstPath = FlowSmokeScenes.PathOf(FlowSmokeScenes.FirstName);
            string secondPath = FlowSmokeScenes.PathOf(FlowSmokeScenes.SecondName);
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(firstPath), Is.Not.Null, "先运行 FlowSmokeScenes.BuildBatch");

            // 宿主放在新建的空场景里，当作主场景；前面的测试留下的场景不影响计数
            Scene host = SceneManager.CreateScene("Flow Smoke Host");
            SceneManager.SetActiveScene(host);
            FestivalSequence sequence = ScriptableObject.CreateInstance<FestivalSequence>();
            SetPaths(sequence, firstPath, secondPath);
            GameObject hostObject = new GameObject("Flow");
            hostObject.SetActive(false);
            FestivalFlow flow = hostObject.AddComponent<FestivalFlow>();
            SerializedObject serializedFlow = new SerializedObject(flow);
            serializedFlow.FindProperty("_sequence").objectReferenceValue = sequence;
            serializedFlow.ApplyModifiedPropertiesWithoutUndo();

            List<string> events = new List<string>();
            flow.Switched += (from, to) => events.Add("Switched " + (from ?? "null") + " " + to.FestivalName);
            flow.SwitchFailed += (name, reason) => events.Add("Failed " + name + " " + reason);
            int hostRoots = host.rootCount;
            hostObject.SetActive(true);

            yield return WaitFor(() => flow.Current != null || flow.LastProblem != null);
            Assert.That(flow.Current, Is.Not.Null, flow.LastProblem);
            FestivalScene first = flow.Current;
            Scene firstScene = first.gameObject.scene;
            Assert.That(first.FestivalName, Is.EqualTo(FlowSmokeScenes.FirstName));
            Assert.That(first.IsEntered, Is.True);
            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(firstScene));
            first.Leaving += () => events.Add("Leaving " + FlowSmokeScenes.FirstName);

            Assert.That(flow.RequestNext(Vector3.one), Is.True, flow.LastProblem);
            Assert.That(flow.IsSwitching, Is.True);
            Assert.That(flow.RequestNext(Vector3.zero), Is.False, "切换中的请求应当被拒绝");
            yield return WaitFor(() => !flow.IsSwitching);

            FestivalScene second = flow.Current;
            Assert.That(second, Is.Not.Null, flow.LastProblem);
            Assert.That(second.FestivalName, Is.EqualTo(FlowSmokeScenes.SecondName));
            Assert.That(firstScene.isLoaded, Is.False, "旧节日应当卸载");
            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(second.gameObject.scene));
            Assert.That(CountLoaded(FlowSmokeScenes.FirstName, FlowSmokeScenes.SecondName), Is.EqualTo(1));
            Assert.That(host.rootCount, Is.EqualTo(hostRoots), "宿主场景的根物体不应变多");
            Assert.That(flow.SwitchOrigin, Is.EqualTo(Vector3.one));
            Assert.That(events, Is.EqualTo(new[]
            {
                "Switched null " + FlowSmokeScenes.FirstName,
                "Leaving " + FlowSmokeScenes.FirstName,
                "Switched " + FlowSmokeScenes.FirstName + " " + FlowSmokeScenes.SecondName,
            }));

            yield return SceneManager.UnloadSceneAsync(second.gameObject.scene);
            yield return SceneManager.UnloadSceneAsync(host);
            UnityEngine.Object.Destroy(sequence);
#else
            Assert.Ignore("只在 Editor 里跑");
            yield break;
#endif
        }

#if UNITY_EDITOR
        static void SetPaths(FestivalSequence sequence, params string[] paths)
        {
            SerializedObject serialized = new SerializedObject(sequence);
            SerializedProperty property = serialized.FindProperty("_scenePaths");
            property.arraySize = paths.Length;
            for (int i = 0; i < paths.Length; i++)
            {
                property.GetArrayElementAtIndex(i).stringValue = paths[i];
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
#endif

        static IEnumerator WaitFor(Func<bool> condition)
        {
            float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            while (!condition() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }
        }

        static int CountLoaded(params string[] sceneNames)
        {
            int count = 0;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && Array.IndexOf(sceneNames, scene.name) >= 0)
                {
                    count++;
                }
            }

            return count;
        }
    }
}
