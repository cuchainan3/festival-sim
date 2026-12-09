using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FestivalSIM.Flow
{
    /// <summary>
    /// 把"切到下一个节日"的操作接到 FestivalFlow：按 PageDown（模拟器没占这个键），用头的位置作切换的位置
    /// </summary>
    public sealed class SwitchTrigger : MonoBehaviour
    {
        static readonly ProfilerMarker UpdateMarker = new ProfilerMarker("FestivalSIM.SwitchTrigger.Update");

        [SerializeField]
        FestivalFlow _flow;

        [SerializeField, Tooltip("按键切换时，用它的位置作切换的位置（头显相机）")]
        Transform _head;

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
    }
}
