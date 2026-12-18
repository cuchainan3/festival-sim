using System.Collections.Generic;
using System.Linq;
using FestivalSIM.Classroom;
using FestivalSIM.Classroom.EditorTools;
using FestivalSIM.Flow;
using FestivalSIM.Flow.EditorTools;
using FestivalSIM.Interaction;
using FestivalSIM.Interaction.EditorTools;
using FestivalSIM.Interaction.Toolkit;
using NUnit.Framework;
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
using UnityEngine.XR.Interaction.Toolkit.Locomotion;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 主场景的结构：只在主场景里有一份的东西各一份，全程空手（没有手柄和手与手柄的切换），不能移动，不放灯
    /// 场景由 ClassroomSceneTools 调 MainSceneBuilder 生成；这里叠加打开它检查，检查完关掉，不改当前打开的场景
    /// </summary>
    public class MainSceneTests
    {
        Scene _scene;

        [OneTimeSetUp]
        public void OpenScene()
        {
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(MainSceneBuilder.ScenePath), Is.Not.Null,
                "找不到 " + MainSceneBuilder.ScenePath + "，先运行 ClassroomSceneTools.BuildMainBatch");
            _scene = EditorSceneManager.OpenScene(MainSceneBuilder.ScenePath, OpenSceneMode.Additive);
        }

        [OneTimeTearDown]
        public void CloseScene()
        {
            if (_scene.IsValid())
            {
                EditorSceneManager.CloseScene(_scene, true);
            }
        }

        List<T> Find<T>() where T : Component
        {
            return _scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToList();
        }

        [Test]
        public void Transition_IsConnected()
        {
            FestivalFlow flow = Find<FestivalFlow>().Single();
            ClassroomSpread spread = Find<ClassroomSpread>().Single();
            SerializedObject serialized = new SerializedObject(flow);
            Assert.That(serialized.FindProperty("_transition").objectReferenceValue, Is.EqualTo(spread), "切换的过渡接到主场景的 ClassroomSpread");
            Assert.That(serialized.FindProperty("_transitionTimeout"), Is.Null, "超时不存进场景，由过渡按设置自己报");
        }

        [Test]
        public void Transition_UsesSettingsAsset_WithDefaultEffects()
        {
            ClassroomSpread spread = Find<ClassroomSpread>().Single();
            Object settings = new SerializedObject(spread).FindProperty("_settings").objectReferenceValue;
            Assert.That(AssetDatabase.GetAssetPath(settings), Is.EqualTo(SpreadEffectAssets.SettingsPath), "主场景的过渡引用切换效果设置资产");
            SerializedObject serialized = new SerializedObject(settings);
            Assert.That(AssetDatabase.GetAssetPath(serialized.FindProperty("_defaultFrontEffect").objectReferenceValue), Is.EqualTo(SpreadEffectAssets.FrontPrefabPath));
            Assert.That(AssetDatabase.GetAssetPath(serialized.FindProperty("_palmBurst").objectReferenceValue), Is.EqualTo(SpreadEffectAssets.BurstPrefabPath));
        }

        [Test]
        public void WaveDetector_UsesSettingsAsset()
        {
            WaveDetector wave = Find<WaveDetector>().Single();
            Object settings = new SerializedObject(wave).FindProperty("_settings").objectReferenceValue;
            Assert.That(AssetDatabase.GetAssetPath(settings), Is.EqualTo(WaveSettingsAsset.Path), "主场景的挥手判断引用挥手设置资产");
        }

        [Test]
        public void Camera_HasBlackBackground()
        {
            Camera camera = Find<Camera>().Single();
            Assert.That(camera.clearFlags, Is.EqualTo(CameraClearFlags.SolidColor), "教室的 3DGS 在黑底上训练，背景用纯色");
            Assert.That(camera.backgroundColor, Is.EqualTo(Color.black));
        }

        [Test]
        public void SharedObjects_AppearOnce()
        {
            Assert.That(Find<Camera>(), Has.Count.EqualTo(1), "相机");
            Assert.That(Find<AudioListener>(), Has.Count.EqualTo(1), "AudioListener");
            Assert.That(Find<EventSystem>(), Has.Count.EqualTo(1), "EventSystem");
            Assert.That(Find<XRInteractionManager>(), Has.Count.EqualTo(1), "XRInteractionManager");
            Assert.That(Find<XROrigin>(), Has.Count.EqualTo(1), "XROrigin");
            Assert.That(Find<FestivalSystem>(), Has.Count.EqualTo(1), "FestivalSystem");
        }

        [Test]
        public void HandsOnly_NoControllersOrModalitySwitch()
        {
            Assert.That(Find<XRInputModalityManager>(), Is.Empty, "手与手柄的切换组件会在找到手柄时把手关掉");
            List<string> controllerNames = Find<Transform>()
                .Where(t => t.name.IndexOf("Controller", System.StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(t => t.name).ToList();
            Assert.That(controllerNames, Is.Empty, "名字带 Controller 的物体：" + string.Join("、", controllerNames));
        }

        [Test]
        public void Locomotion_IsDisabled()
        {
            Assert.That(Find<LocomotionProvider>().Where(provider => provider.enabled), Is.Empty);
        }

        [Test]
        public void NoLights()
        {
            Assert.That(Find<Light>(), Is.Empty, "光照由当前节日的场景管");
        }

        [Test]
        public void NoMissingScripts()
        {
            List<string> broken = Find<Transform>()
                .Where(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) > 0)
                .Select(t => t.name).ToList();
            Assert.That(broken, Is.Empty, "脚本丢失的物体：" + string.Join("、", broken));
        }

        [Test]
        public void FestivalSystem_ReferencesAreWired()
        {
            FestivalSystem system = Find<FestivalSystem>().Single();
            Assert.That(system.Hands, Is.Not.Null);
            Assert.That(system.Microphone, Is.Not.Null);
            Assert.That(system.Origin, Is.Not.Null);
            Assert.That(system.Hands.Origin, Is.SameAs(system.Origin));
        }

        [Test]
        public void SimulatorFallback_IsEditorOnly()
        {
            SimulatorFallback fallback = Find<SimulatorFallback>().Single();
            Assert.That(fallback.gameObject.CompareTag("EditorOnly"), Is.True, "打包时要去掉模拟器");
            SerializedObject serialized = new SerializedObject(fallback);
            Assert.That(serialized.FindProperty("_simulatorPrefab").objectReferenceValue, Is.Not.Null);
        }

        [Test]
        public void Switching_IsWiredToSequenceAndHead()
        {
            FestivalSystem system = Find<FestivalSystem>().Single();
            FestivalFlow flow = Find<FestivalFlow>().Single();
            Assert.That(system.Flow, Is.SameAs(flow));
            Assert.That(flow.Sequence, Is.SameAs(AssetDatabase.LoadAssetAtPath<FestivalSequence>(FestivalSceneCreator.SequencePath)));

            SerializedObject trigger = new SerializedObject(Find<SwitchTrigger>().Single());
            Assert.That(trigger.FindProperty("_flow").objectReferenceValue, Is.SameAs(flow));
            Assert.That(trigger.FindProperty("_head").objectReferenceValue, Is.SameAs(system.Origin.Camera.transform));
        }

        [Test]
        public void Pinch_DrivesSelectOfBothNearFarInteractors()
        {
            List<NearFarInteractor> interactors = Find<NearFarInteractor>();
            Assert.That(interactors, Has.Count.EqualTo(2), "左右手各一个近远交互器");
            foreach (NearFarInteractor interactor in interactors)
            {
                Assert.That(interactor.selectInput.inputSourceMode, Is.EqualTo(XRInputButtonReader.InputSourceMode.ObjectReference),
                    interactor.name + " 的选中应当读对象引用");
                PinchDetector pinch = interactor.selectInput.GetObjectReference() as PinchDetector;
                Assert.That(pinch, Is.Not.Null, interactor.name + " 的选中应当读 PinchDetector");
                Handedness expected = interactor.handedness == InteractorHandedness.Left ? Handedness.Left : Handedness.Right;
                Assert.That(pinch.Hand, Is.EqualTo(expected), interactor.name + " 读的应当是同侧的手");
            }
        }

        [Test]
        public void Wave_IsWiredToSwitchTrigger()
        {
            WaveDetector wave = Find<WaveDetector>().Single();
            SerializedObject trigger = new SerializedObject(Find<SwitchTrigger>().Single());
            Assert.That(trigger.FindProperty("_wave").objectReferenceValue, Is.SameAs(wave));
            Assert.That(new SerializedObject(wave).FindProperty("_hands").objectReferenceValue, Is.SameAs(Find<HandTracking>().Single()));
        }
    }
}
