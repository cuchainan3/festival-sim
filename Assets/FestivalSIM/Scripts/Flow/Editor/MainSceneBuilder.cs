using System;
using FestivalSIM.Interaction;
using FestivalSIM.Interaction.EditorTools;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace FestivalSIM.Flow.EditorTools
{
    /// <summary>
    /// 生成主场景 Scenes/Main.unity：带手的 XR Origin（手常开、没有手柄、不能移动）、FestivalSystem、节日切换和数据入口、
    /// EventSystem、XR Interaction Manager，Editor 里没接头显时用的模拟器；不放灯，光照由当前节日的场景管
    /// 场景由这里生成，出错时改这里重新生成，不在 Editor 里手改
    /// </summary>
    public static class MainSceneBuilder
    {
        public const string ScenePath = "Assets/FestivalSIM/Scenes/Main.unity";

        // XRI 3.1.2 手部交互示例的 XR Origin Hands (XR Rig)，模拟器示例的 XR Interaction Simulator
        public const string XrOriginHandsPrefabGuid = "d6878e1999eb4b44a9f5a263af86c185";
        public const string SimulatorPrefabGuid = "58d0a4ac86f2348deb02f3880c71378e";

        const string EditorOnlyTag = "EditorOnly";
        const string HandVisualizerName = "Hand Visualizer";

        [MenuItem("FestivalSIM/生成主场景")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            BuildScene();
        }

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Flow.EditorTools.MainSceneBuilder.BuildBatch，退出码 0 成功、1 失败
        /// </summary>
        public static void BuildBatch()
        {
            SceneBuildUtility.RunBatch(BuildScene);
        }

        static void BuildScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            XROrigin origin = XrRigBuilder.Create(XrOriginHandsPrefabGuid, scene);
            KeepHandsOnly(origin);

            new GameObject("XR Interaction Manager").AddComponent<XRInteractionManager>();
            GameObject eventSystem = new GameObject("EventSystem");
            eventSystem.AddComponent<EventSystem>();
            eventSystem.AddComponent<XRUIInputModule>();

            CreateFestivalSystem(origin);

            SceneBuildUtility.EnsureFolder("Assets/FestivalSIM/Scenes");
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                throw new InvalidOperationException("保存场景失败：" + ScenePath);
            }

            Debug.Log("[MainSceneBuilder] 已生成 " + ScenePath);
        }

        // 全程空手：XRInputModalityManager 找到手柄就把手关掉，所以连同两个手柄物体一起去掉，手的物体常开
        static void KeepHandsOnly(XROrigin origin)
        {
            XRInputModalityManager modality = origin.GetComponentInChildren<XRInputModalityManager>(true);
            if (modality == null)
            {
                throw new InvalidOperationException("XR Origin 上没有 XRInputModalityManager，示例的结构变了");
            }

            GameObject[] hands = { modality.leftHand, modality.rightHand };
            GameObject[] controllers = { modality.leftController, modality.rightController };
            if (hands[0] == null || hands[1] == null)
            {
                throw new InvalidOperationException("XRInputModalityManager 没有接两只手，示例的结构变了");
            }

            // 预制体实例里不能删物体，先把 XR Origin 这一层解开；手柄若在更深的嵌套预制体里，逐层解开
            PrefabUtility.UnpackPrefabInstance(origin.gameObject, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
            UnityEngine.Object.DestroyImmediate(modality);
            foreach (GameObject controller in controllers)
            {
                if (controller != null)
                {
                    RemoveGameObject(controller);
                }
            }

            // 手柄的射线、传送用的几个稳定原点和抓取点挂在 XR Origin 下面，名字以左右手柄开头；手柄删了它们就没用了
            foreach (Transform child in origin.GetComponentsInChildren<Transform>(true))
            {
                if (child != null && (child.name.StartsWith("Left Controller", StringComparison.Ordinal)
                    || child.name.StartsWith("Right Controller", StringComparison.Ordinal)))
                {
                    RemoveGameObject(child.gameObject);
                }
            }

            foreach (GameObject hand in hands)
            {
                hand.SetActive(true);
            }

            RemoveHandVisualizer(origin);
        }

        // 示例里的 Hand Visualizer 用的是 XR Hands 的 HandVisualizer 示例脚本（没导入），只画调试用的关节；
        // 手的模型由手的物体上的 XRHandMeshController 驱动，不靠它；留着每次加载都报脚本丢失
        static void RemoveHandVisualizer(XROrigin origin)
        {
            foreach (Transform child in origin.GetComponentsInChildren<Transform>(true))
            {
                if (child != null && child.name == HandVisualizerName)
                {
                    RemoveGameObject(child.gameObject);
                }
            }
        }

        static void RemoveGameObject(GameObject target)
        {
            while (PrefabUtility.IsPartOfPrefabInstance(target) && !PrefabUtility.IsOutermostPrefabInstanceRoot(target))
            {
                GameObject root = PrefabUtility.GetOutermostPrefabInstanceRoot(target);
                PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
            }

            UnityEngine.Object.DestroyImmediate(target);
        }

        static void CreateFestivalSystem(XROrigin origin)
        {
            GameObject systemObject = new GameObject("Festival System");
            FestivalFlow flow = systemObject.AddComponent<FestivalFlow>();
            SwitchTrigger trigger = systemObject.AddComponent<SwitchTrigger>();
            HandTracking hands = systemObject.AddComponent<HandTracking>();
            MicrophoneInput microphone = systemObject.AddComponent<MicrophoneInput>();
            FestivalSystem system = systemObject.AddComponent<FestivalSystem>();
            systemObject.AddComponent<FrameworkDebugView>();
            SceneBuildUtility.SetReference(flow, "_sequence", FestivalSceneCreator.LoadOrCreateSequence());
            SceneBuildUtility.SetReference(trigger, "_flow", flow);
            SceneBuildUtility.SetReference(trigger, "_head", origin.Camera.transform);
            SceneBuildUtility.SetReference(hands, "_origin", origin);
            SceneBuildUtility.SetReference(system, "_flow", flow);
            SceneBuildUtility.SetReference(system, "_hands", hands);
            SceneBuildUtility.SetReference(system, "_microphone", microphone);
            SceneBuildUtility.SetReference(system, "_origin", origin);

            // 标了 EditorOnly 的物体打包时被去掉，对模拟器预制体的引用也就不进包
            GameObject simulatorObject = new GameObject("Simulator Fallback (Editor only)");
            simulatorObject.tag = EditorOnlyTag;
            simulatorObject.transform.SetParent(systemObject.transform, false);
            SimulatorFallback fallback = simulatorObject.AddComponent<SimulatorFallback>();
            GameObject simulatorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(SimulatorPrefabGuid));
            if (simulatorPrefab == null)
            {
                throw new InvalidOperationException("找不到模拟器预制体，GUID " + SimulatorPrefabGuid);
            }

            SceneBuildUtility.SetReference(fallback, "_simulatorPrefab", simulatorPrefab);
            SceneBuildUtility.SetReference(fallback, "_microphone", microphone);
        }
    }
}
