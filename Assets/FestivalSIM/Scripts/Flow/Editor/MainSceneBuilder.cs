using System;
using FestivalSIM.Interaction;
using FestivalSIM.Interaction.EditorTools;
using FestivalSIM.Interaction.Toolkit;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace FestivalSIM.Flow.EditorTools
{
    /// <summary>
    /// 生成主场景 Scenes/Main.unity：带手的 XR Origin（手常开、没有手柄、不能移动，捏合接到 XRI 的"选中"）、FestivalSystem、
    /// 节日切换（挥手或 PageDown）和数据入口、EventSystem、XR Interaction Manager，Editor 里没接头显时用的模拟器；不放灯
    /// 场景由这里建骨架，生成入口（菜单、批处理）在上层的 Classroom.EditorTools.ClassroomSceneTools，它再装上教室的部分；
    /// 出错时改工具重新生成，不在 Editor 里手改
    /// </summary>
    public static class MainSceneBuilder
    {
        public const string ScenePath = "Assets/FestivalSIM/Scenes/Main.unity";

        // XRI 3.1.2 手部交互示例的 XR Origin Hands (XR Rig)，模拟器示例的 XR Interaction Simulator
        public const string XrOriginHandsPrefabGuid = "d6878e1999eb4b44a9f5a263af86c185";
        public const string SimulatorPrefabGuid = "58d0a4ac86f2348deb02f3880c71378e";

        const string EditorOnlyTag = "EditorOnly";
        const string HandVisualizerName = "Hand Visualizer";
        const string SelectInputField = "m_SelectInput";

        /// <summary>
        /// 新开主场景并建好骨架，替换当前打开的场景；还没存盘，存盘用 Save
        /// </summary>
        public static Scene CreateScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            XROrigin origin = XrRigBuilder.Create(XrOriginHandsPrefabGuid, scene);
            KeepHandsOnly(origin);

            new GameObject("XR Interaction Manager").AddComponent<XRInteractionManager>();
            GameObject eventSystem = new GameObject("EventSystem");
            eventSystem.AddComponent<EventSystem>();
            eventSystem.AddComponent<XRUIInputModule>();

            CreateFestivalSystem(origin);
            return scene;
        }

        /// <summary>
        /// 存到 Scenes/Main.unity
        /// </summary>
        public static void Save(Scene scene)
        {
            SceneBuildUtility.EnsureFolder("Assets/FestivalSIM/Scenes");
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                throw new InvalidOperationException("保存场景失败：" + ScenePath);
            }

            Debug.Log("[MainSceneBuilder] 已生成 " + ScenePath);
        }

        /// <summary>
        /// 把切换的过渡接到主场景的 FestivalFlow 上：过渡组件和超时秒数（应大于过渡最长的用时）
        /// </summary>
        public static void ConnectTransition(Scene scene, SwitchTransition transition, float timeoutSeconds)
        {
            FestivalFlow flow = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                flow = root.GetComponentInChildren<FestivalFlow>(true);
                if (flow != null)
                {
                    break;
                }
            }

            if (flow == null)
            {
                throw new InvalidOperationException("主场景里没有 FestivalFlow");
            }

            SceneBuildUtility.SetReference(flow, "_transition", transition);
            SceneBuildUtility.SetFloat(flow, "_transitionTimeout", timeoutSeconds);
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
            WaveDetector wave = systemObject.AddComponent<WaveDetector>();
            FestivalSystem system = systemObject.AddComponent<FestivalSystem>();
            FrameworkDebugView debugView = systemObject.AddComponent<FrameworkDebugView>();
            SceneBuildUtility.SetReference(flow, "_sequence", FestivalSceneCreator.LoadOrCreateSequence());
            SceneBuildUtility.SetReference(trigger, "_flow", flow);
            SceneBuildUtility.SetReference(trigger, "_head", origin.Camera.transform);
            SceneBuildUtility.SetReference(trigger, "_wave", wave);
            SceneBuildUtility.SetReference(wave, "_hands", hands);
            SceneBuildUtility.SetReference(hands, "_origin", origin);
            SceneBuildUtility.SetReference(system, "_flow", flow);
            SceneBuildUtility.SetReference(system, "_hands", hands);
            SceneBuildUtility.SetReference(system, "_microphone", microphone);
            SceneBuildUtility.SetReference(system, "_origin", origin);

            PinchDetector leftPinch = CreatePinch(systemObject.transform, hands, Handedness.Left);
            PinchDetector rightPinch = CreatePinch(systemObject.transform, hands, Handedness.Right);
            ConnectPinchToSelect(origin, leftPinch, rightPinch);
            SceneBuildUtility.SetReference(debugView, "_leftPinch", leftPinch);
            SceneBuildUtility.SetReference(debugView, "_rightPinch", rightPinch);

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

        static PinchDetector CreatePinch(Transform parent, HandTracking hands, Handedness hand)
        {
            GameObject pinchObject = new GameObject(hand + " Pinch");
            pinchObject.transform.SetParent(parent, false);
            PinchDetector pinch = pinchObject.AddComponent<PinchDetector>();
            SceneBuildUtility.SetReference(pinch, "_hands", hands);
            SceneBuildUtility.SetInt(pinch, "_hand", (int)hand);
            return pinch;
        }

        // 示例里手的"选中"读的动作只接 Meta 的手、OpenXR 手部交互等设备，SteamVR 只开手部追踪时和模拟器都不给；
        // 改成对象引用模式，读同侧的 PinchDetector（从关节算的捏合），原来的 Select Input 物体留着、不再被读
        static void ConnectPinchToSelect(XROrigin origin, PinchDetector left, PinchDetector right)
        {
            int connected = 0;
            foreach (NearFarInteractor interactor in origin.GetComponentsInChildren<NearFarInteractor>(true))
            {
                PinchDetector pinch = null;
                if (interactor.handedness == InteractorHandedness.Left)
                {
                    pinch = left;
                }
                else if (interactor.handedness == InteractorHandedness.Right)
                {
                    pinch = right;
                }

                if (pinch == null)
                {
                    throw new InvalidOperationException("近远交互器 " + interactor.name + " 没有设左右手，示例的结构变了");
                }

                SceneBuildUtility.SetInt(interactor, SelectInputField + ".m_InputSourceMode", (int)XRInputButtonReader.InputSourceMode.ObjectReference);
                SceneBuildUtility.SetReference(interactor, SelectInputField + ".m_ObjectReferenceObject", pinch);
                connected++;
            }

            if (connected != 2)
            {
                throw new InvalidOperationException("应当有左右两个近远交互器，找到 " + connected + " 个，示例的结构变了");
            }
        }
    }
}
