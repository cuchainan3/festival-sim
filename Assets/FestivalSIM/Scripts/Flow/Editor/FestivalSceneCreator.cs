using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FestivalSIM.Flow.EditorTools
{
    /// <summary>
    /// 新建节日：节日场景 Scenes/Festivals/名字.unity（只有挂 FestivalScene 的根物体和一盏灯）、
    /// 代码模块 Scripts/名字/ 和它的程序集定义，并把场景加进节日顺序；顺序资产的位置和读写也在这里
    /// </summary>
    public static class FestivalSceneCreator
    {
        public const string FestivalsFolder = "Assets/FestivalSIM/Scenes/Festivals";
        public const string ScriptsFolder = "Assets/FestivalSIM/Scripts";
        public const string SequencePath = "Assets/FestivalSIM/ScriptableObjects/FestivalSequence.asset";
        public const string NameArgument = "-festivalName";

        const string SequenceFolder = "Assets/FestivalSIM/ScriptableObjects";
        const string ScenePathsField = "_scenePaths";
        const int MaxNameLength = 32;

        static readonly Regex NamePattern = new Regex("^[A-Z][A-Za-z0-9]*$");

        // 新节日的程序集默认引用的程序集；组员可以在程序集定义里增删
        static readonly string[] ModuleReferences =
        {
            "FestivalSIM.Flow",
            "FestivalSIM.Interaction",
            "Unity.XR.Hands",
            "Unity.XR.CoreUtils",
            "Unity.XR.Interaction.Toolkit",
            "Unity.InputSystem",
            "UnityEngine.UI",
        };

        static readonly Vector3 LightRotation = new Vector3(50f, -30f, 0f);

        [MenuItem("FestivalSIM/新建节日")]
        public static void CreateFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            SceneBuildUtility.EnsureFolder(FestivalsFolder);
            string path = EditorUtility.SaveFilePanelInProject(
                "新建节日", "NewFestival", "unity", "文件名就是节日名：英文、以大写字母开头，例如 Halloween", FestivalsFolder);
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            string folder = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string festivalName = Path.GetFileNameWithoutExtension(path);
            string problem = folder != FestivalsFolder ? "节日场景要放在 " + FestivalsFolder + " 里" : CheckName(festivalName);
            if (problem != null)
            {
                EditorUtility.DisplayDialog("新建节日", problem, "好");
                return;
            }

            Create(festivalName);
            Debug.Log("[FestivalSceneCreator] 已新建节日 " + festivalName + "：场景 " + ScenePathFor(festivalName)
                + "，代码放 " + ModuleFolderFor(festivalName) + "/");
        }

        // 先建了场景、还没有代码的节日（例如工具建的圣诞、万圣、春节），要写代码时补上代码目录和程序集定义
        [MenuItem("FestivalSIM/给当前节日建代码目录")]
        public static void EnsureModuleForActiveScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            string folder = Path.GetDirectoryName(scene.path)?.Replace('\\', '/');
            string problem = folder != FestivalsFolder ? "先打开 " + FestivalsFolder + " 里的节日场景" : CheckNameFormat(scene.name);
            if (problem != null)
            {
                EditorUtility.DisplayDialog("给当前节日建代码目录", problem, "好");
                return;
            }

            EnsureModule(scene.name);
            Debug.Log("[FestivalSceneCreator] " + scene.name + " 的代码放 " + ModuleFolderFor(scene.name) + "/");
        }

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Flow.EditorTools.FestivalSceneCreator.CreateBatch -festivalName 名字，退出码 0 成功、1 失败
        /// </summary>
        public static void CreateBatch()
        {
            SceneBuildUtility.RunBatch(() =>
            {
                string festivalName = SceneBuildUtility.GetCommandLineValue(NameArgument);
                string problem = CheckName(festivalName);
                if (problem != null)
                {
                    throw new ArgumentException(problem);
                }

                Create(festivalName);
                Debug.Log("[FestivalSceneCreator] 已新建节日 " + festivalName);
            });
        }

        /// <summary>
        /// 建模块、场景并加进顺序；名字先用 CheckName 检查过。新场景替换当前打开的场景
        /// </summary>
        public static string Create(string festivalName)
        {
            EnsureModule(festivalName);
            Scene scene = NewFestivalScene(festivalName, out _);
            return SaveFestivalScene(scene, festivalName);
        }

        /// <summary>
        /// 名字能不能用：格式对、Scripts/ 下没有同名目录、Assets/ 里没有同名场景；能用返回 null，否则返回原因
        /// </summary>
        public static string CheckName(string festivalName)
        {
            string problem = CheckNameFormat(festivalName);
            if (problem != null)
            {
                return problem;
            }

            if (AssetDatabase.IsValidFolder(ModuleFolderFor(festivalName)))
            {
                return ScriptsFolder + "/ 下已经有 " + festivalName + " 这个目录";
            }

            List<string> scenes = FindScenePaths(festivalName);
            if (scenes.Count > 0)
            {
                return "工程里已经有叫 " + festivalName + " 的场景：" + string.Join("、", scenes);
            }

            return null;
        }

        /// <summary>
        /// 只看格式：节日名会成为程序集名、命名空间和场景名
        /// </summary>
        public static string CheckNameFormat(string festivalName)
        {
            if (string.IsNullOrEmpty(festivalName))
            {
                return "没有给节日名（批处理用 " + NameArgument + " 名字）";
            }

            if (festivalName.Length > MaxNameLength)
            {
                return "节日名太长，最多 " + MaxNameLength + " 个字符";
            }

            if (!NamePattern.IsMatch(festivalName))
            {
                return "节日名要以大写英文字母开头，只含英文字母和数字：" + festivalName;
            }

            return null;
        }

        public static string ScenePathFor(string festivalName)
        {
            return FestivalsFolder + "/" + festivalName + ".unity";
        }

        public static string ModuleFolderFor(string festivalName)
        {
            return ScriptsFolder + "/" + festivalName;
        }

        /// <summary>
        /// Assets/ 里文件名等于 sceneName 的场景路径
        /// </summary>
        public static List<string> FindScenePaths(string sceneName)
        {
            List<string> paths = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:Scene " + sceneName, new[] { "Assets" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(path) == sceneName)
                {
                    paths.Add(path);
                }
            }

            return paths;
        }

        /// <summary>
        /// 建 Scripts/名字/ 和 FestivalSIM.名字.asmdef；已经有程序集定义时不动
        /// </summary>
        public static void EnsureModule(string festivalName)
        {
            string folder = ModuleFolderFor(festivalName);
            string asmdefPath = folder + "/FestivalSIM." + festivalName + ".asmdef";
            if (File.Exists(asmdefPath))
            {
                return;
            }

            SceneBuildUtility.EnsureFolder(folder);
            File.WriteAllText(asmdefPath, BuildAssemblyDefinition(festivalName), new UTF8Encoding(false));
            AssetDatabase.ImportAsset(asmdefPath);
        }

        /// <summary>
        /// 新开一个只有根物体（挂 FestivalScene）和一盏平行光的场景，替换当前打开的场景；还没存盘
        /// </summary>
        public static Scene NewFestivalScene(string festivalName, out Transform root)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject rootObject = new GameObject(festivalName);
            rootObject.AddComponent<FestivalScene>();

            // 主场景不放灯，光照由当前节日管；灯也要在根物体下面
            GameObject lightObject = new GameObject("Directional Light");
            lightObject.transform.SetParent(rootObject.transform, false);
            lightObject.transform.localRotation = Quaternion.Euler(LightRotation);
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.shadows = LightShadows.None;

            root = rootObject.transform;
            return scene;
        }

        /// <summary>
        /// 存到 Scenes/Festivals/名字.unity，不在顺序里时加到最后
        /// </summary>
        public static string SaveFestivalScene(Scene scene, string festivalName)
        {
            SceneBuildUtility.EnsureFolder(FestivalsFolder);
            string path = ScenePathFor(festivalName);
            if (!EditorSceneManager.SaveScene(scene, path))
            {
                throw new InvalidOperationException("保存场景失败：" + path);
            }

            AddToSequence(path);
            return path;
        }

        public static FestivalSequence LoadOrCreateSequence()
        {
            FestivalSequence sequence = AssetDatabase.LoadAssetAtPath<FestivalSequence>(SequencePath);
            if (sequence != null)
            {
                return sequence;
            }

            SceneBuildUtility.EnsureFolder(SequenceFolder);
            sequence = ScriptableObject.CreateInstance<FestivalSequence>();
            AssetDatabase.CreateAsset(sequence, SequencePath);
            return sequence;
        }

        /// <summary>
        /// 场景路径不在顺序里时加到最后；已经在的不动，不改顺序
        /// </summary>
        public static void AddToSequence(string scenePath)
        {
            FestivalSequence sequence = LoadOrCreateSequence();
            SerializedObject serialized = new SerializedObject(sequence);
            SerializedProperty paths = serialized.FindProperty(ScenePathsField);
            for (int i = 0; i < paths.arraySize; i++)
            {
                if (paths.GetArrayElementAtIndex(i).stringValue == scenePath)
                {
                    return;
                }
            }

            int index = paths.arraySize;
            paths.arraySize = index + 1;
            paths.GetArrayElementAtIndex(index).stringValue = scenePath;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// 场景路径在顺序里就去掉，其余的次序不变；不在就什么都不做
        /// </summary>
        public static void RemoveFromSequence(string scenePath)
        {
            FestivalSequence sequence = LoadOrCreateSequence();
            SerializedObject serialized = new SerializedObject(sequence);
            SerializedProperty paths = serialized.FindProperty(ScenePathsField);
            for (int i = paths.arraySize - 1; i >= 0; i--)
            {
                if (paths.GetArrayElementAtIndex(i).stringValue == scenePath)
                {
                    paths.DeleteArrayElementAtIndex(i);
                }
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        static string BuildAssemblyDefinition(string festivalName)
        {
            StringBuilder builder = new StringBuilder();
            builder.Append("{\n");
            builder.Append("    \"name\": \"FestivalSIM.").Append(festivalName).Append("\",\n");
            builder.Append("    \"rootNamespace\": \"FestivalSIM.").Append(festivalName).Append("\",\n");
            builder.Append("    \"references\": [\n");
            for (int i = 0; i < ModuleReferences.Length; i++)
            {
                builder.Append("        \"").Append(ModuleReferences[i]).Append('"');
                builder.Append(i < ModuleReferences.Length - 1 ? ",\n" : "\n");
            }

            builder.Append("    ],\n");
            builder.Append("    \"includePlatforms\": [],\n");
            builder.Append("    \"excludePlatforms\": [],\n");
            builder.Append("    \"allowUnsafeCode\": false,\n");
            builder.Append("    \"overrideReferences\": false,\n");
            builder.Append("    \"precompiledReferences\": [],\n");
            builder.Append("    \"autoReferenced\": false,\n");
            builder.Append("    \"defineConstraints\": [],\n");
            builder.Append("    \"versionDefines\": [],\n");
            builder.Append("    \"noEngineReferences\": false\n");
            builder.Append("}\n");
            return builder.ToString();
        }
    }
}
