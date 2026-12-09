using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FestivalSIM.Flow.EditorTools
{
    /// <summary>
    /// 只打开一个节日场景就按 Play 时，从主场景起、从这个节日开始；活动场景不是节日时照常 Play
    /// 每次脚本域重新加载后（进 Play 时也会）把 Editor 的场景加载方式和存下的起点填进 FestivalFlow 的钩子
    /// </summary>
    [InitializeOnLoad]
    static class PlayFromMainScene
    {
        const string StartPathKey = "FestivalSIM.PlayFromMainScene.StartScenePath";
        const string SceneExtension = ".unity";

        static readonly List<GameObject> Roots = new List<GameObject>();

        static PlayFromMainScene()
        {
            FestivalFlow.EditorSceneLoader = LoadInPlayMode;
            string start = SessionState.GetString(StartPathKey, string.Empty);
            FestivalFlow.EditorStartScenePath = string.IsNullOrEmpty(start) ? null : start;

            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorSceneManager.activeSceneChangedInEditMode += OnActiveSceneChanged;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneSaved += OnSceneSaved;
            EditorApplication.delayCall += Refresh;
        }

        // 节日场景、主场景都不在 Build Settings 里，Editor 里只能按路径加载；命令行按名字给的起点在这里换成路径
        static AsyncOperation LoadInPlayMode(string pathOrName)
        {
            string path = pathOrName;
            if (!pathOrName.EndsWith(SceneExtension, StringComparison.OrdinalIgnoreCase))
            {
                List<string> found = FestivalSceneCreator.FindScenePaths(pathOrName);
                path = found.Count > 0 ? found[0] : null;
            }

            if (path == null)
            {
                return null;
            }

            return EditorSceneManager.LoadSceneAsyncInPlayMode(path, new LoadSceneParameters(LoadSceneMode.Additive));
        }

        static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode)
            {
                PrepareStart();
            }
            else if (change == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.EraseString(StartPathKey);
                Refresh();
            }
        }

        static void OnActiveSceneChanged(Scene previous, Scene current)
        {
            Refresh();
        }

        static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            Refresh();
        }

        static void OnSceneSaved(Scene scene)
        {
            Refresh();
        }

        // Play 的起始场景平时就跟着活动场景设好，按 Play 那一刻再核对一次
        static void Refresh()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            EditorSceneManager.playModeStartScene = IsFestivalScene(SceneManager.GetActiveScene()) ? LoadMainScene() : null;
        }

        static void PrepareStart()
        {
            SessionState.EraseString(StartPathKey);
            if (!IsFestivalScene(SceneManager.GetActiveScene()))
            {
                EditorSceneManager.playModeStartScene = null;
                return;
            }

            // 节日场景会从磁盘重新加载，没存的改动在 Play 里看不到；取消就不进 Play
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                EditorApplication.isPlaying = false;
                return;
            }

            string path = SceneManager.GetActiveScene().path;
            SceneAsset main = LoadMainScene();
            if (string.IsNullOrEmpty(path) || main == null)
            {
                Debug.LogWarning("[PlayFromMainScene] 节日场景还没存盘或找不到主场景 " + MainSceneBuilder.ScenePath + "，照常 Play");
                EditorSceneManager.playModeStartScene = null;
                return;
            }

            EditorSceneManager.playModeStartScene = main;
            SessionState.SetString(StartPathKey, path);
        }

        static SceneAsset LoadMainScene()
        {
            return AssetDatabase.LoadAssetAtPath<SceneAsset>(MainSceneBuilder.ScenePath);
        }

        static bool IsFestivalScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return false;
            }

            scene.GetRootGameObjects(Roots);
            bool found = false;
            foreach (GameObject root in Roots)
            {
                if (root.GetComponent<FestivalScene>() != null)
                {
                    found = true;
                    break;
                }
            }

            Roots.Clear();
            return found;
        }
    }
}
