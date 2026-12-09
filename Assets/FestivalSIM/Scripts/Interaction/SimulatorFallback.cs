using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;

namespace FestivalSIM.Interaction
{
    /// <summary>
    /// 只在 Editor 里起作用：没接头显（没有运行中的 XR 显示子系统）时实例化 XRI 的模拟器，并切到模拟手的模式；
    /// 按住 PageUp 时给麦克风一个模拟电平（模拟吹气）
    /// 挂在标了 EditorOnly 的物体上，打包时连同对模拟器预制体的引用一起去掉
    /// </summary>
    public sealed class SimulatorFallback : MonoBehaviour
    {
        // XRI 3.1.2 里切换手和手柄的方法是 internal 的，只能经反射调；XRI 升级时 PlayMode 测试会提醒核对
        const string SwitchMethodName = "SwitchDeviceMode";

        [SerializeField, Tooltip("XRI 示例里的 XR Interaction Simulator 预制体")]
        GameObject _simulatorPrefab;

        [SerializeField, Tooltip("按住 PageUp 时给它模拟电平")]
        MicrophoneInput _microphone;

        [SerializeField, Tooltip("按住 PageUp 时的模拟电平，0 到 1")]
        float _simulatedBlowLevel = 0.3f;

        readonly List<XRDisplaySubsystem> _displays = new List<XRDisplaySubsystem>();
        XRInteractionSimulator _simulator;
        bool _simulatingBlow;

        /// <summary>
        /// 模拟器已经建出来
        /// </summary>
        public bool IsSimulating => _simulator != null;

        /// <summary>
        /// 模拟器已经在模拟手（切换要几帧）
        /// </summary>
        public bool IsHandMode
        {
            get
            {
                SimulatedDeviceLifecycleManager manager = _simulator != null ? _simulator.deviceLifecycleManager : null;
                return manager != null && manager.deviceMode == SimulatedDeviceLifecycleManager.DeviceMode.Hand;
            }
        }

        IEnumerator Start()
        {
            if (!Application.isEditor || IsXrRunning())
            {
                yield break;
            }

            if (_simulatorPrefab == null)
            {
                Debug.LogWarning("[SimulatorFallback] 没有设模拟器预制体，没接头显时无法模拟", this);
                yield break;
            }

            GameObject instance = Instantiate(_simulatorPrefab);
            _simulator = instance.GetComponentInChildren<XRInteractionSimulator>();
            // 等模拟器的 Awake、OnEnable、Start 走完，设备和手部子系统都建好了再切
            yield return null;
            SwitchToHands();
        }

        void Update()
        {
            if (_simulator == null || _microphone == null)
            {
                return;
            }

            Keyboard keyboard = Keyboard.current;
            bool held = keyboard != null && keyboard.pageUpKey.isPressed;
            if (held == _simulatingBlow)
            {
                return;
            }

            _simulatingBlow = held;
            _microphone.SetSimulatedLevel(held ? _simulatedBlowLevel : -1f);
        }

        bool IsXrRunning()
        {
            SubsystemManager.GetSubsystems(_displays);
            foreach (XRDisplaySubsystem display in _displays)
            {
                if (display.running)
                {
                    return true;
                }
            }

            return false;
        }

        void SwitchToHands()
        {
            SimulatedDeviceLifecycleManager manager = _simulator != null ? _simulator.deviceLifecycleManager : null;
            if (manager == null || manager.deviceMode == SimulatedDeviceLifecycleManager.DeviceMode.Hand)
            {
                return;
            }

            MethodInfo method = typeof(SimulatedDeviceLifecycleManager).GetMethod(
                SwitchMethodName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (method == null)
            {
                Debug.LogWarning("[SimulatorFallback] 找不到 " + SwitchMethodName + "，模拟器留在手柄模式；XRI 升级后要核对", this);
                return;
            }

            method.Invoke(manager, null);
        }
    }
}
