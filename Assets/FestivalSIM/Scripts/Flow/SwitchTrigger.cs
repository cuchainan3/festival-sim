using FestivalSIM.Interaction.Toolkit;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Flow
{
    /// <summary>
    /// 把"切到下一个节日"的操作接到 FestivalFlow：挥手（用挥完时手掌的位置作切换的位置），
    /// 或按 PageDown（模拟器没占这个键，用头的位置）
    /// </summary>
    public sealed class SwitchTrigger : MonoBehaviour
    {
        static readonly ProfilerMarker UpdateMarker = new ProfilerMarker("FestivalSIM.SwitchTrigger.Update");

        [SerializeField]
        FestivalFlow _flow;

        [SerializeField, Tooltip("按键切换时，用它的位置作切换的位置（头显相机）")]
        Transform _head;

        [SerializeField, Tooltip("挥手时切到下一个；留空就只用按键")]
        WaveDetector _wave;

        void OnEnable()
        {
            if (_wave != null)
            {
                _wave.Waved += OnWaved;
            }
        }

        void OnDisable()
        {
            if (_wave != null)
            {
                _wave.Waved -= OnWaved;
            }
        }

        void Update()
        {
            using (UpdateMarker.Auto())
            {
                Keyboard keyboard = Keyboard.current;
                if (_flow == null || keyboard == null || !keyboard.pageDownKey.wasPressedThisFrame)
                {
                    return;
                }

                Vector3 origin = _head != null ? _head.position : transform.position;
                _flow.RequestNext(origin);
            }
        }

        void OnWaved(Handedness hand, Vector3 palmPosition)
        {
            if (_flow != null)
            {
                _flow.RequestNext(palmPosition);
            }
        }
    }
}
