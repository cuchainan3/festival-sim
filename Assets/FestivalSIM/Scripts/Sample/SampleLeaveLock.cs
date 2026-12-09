using System.Collections;
using FestivalSIM.Flow;
using UnityEngine;

namespace FestivalSIM.Sample
{
    /// <summary>
    /// 示例：进入节日后的几秒内不让切走，演示 FestivalScene.Entered 和 AllowLeave
    /// 真节日里可以用同样的办法在互动进行到一半时挡住切换
    /// </summary>
    public sealed class SampleLeaveLock : MonoBehaviour
    {
        [SerializeField]
        FestivalScene _festival;

        [SerializeField, Tooltip("进入后多少秒内不让切走")]
        float _lockSeconds = 3f;

        void OnEnable()
        {
            if (_festival != null)
            {
                _festival.Entered += OnEntered;
            }
        }

        void OnDisable()
        {
            if (_festival != null)
            {
                _festival.Entered -= OnEntered;
            }
        }

        void OnEntered()
        {
            StartCoroutine(LockForAWhile());
        }

        IEnumerator LockForAWhile()
        {
            _festival.AllowLeave = false;
            yield return new WaitForSeconds(_lockSeconds);
            _festival.AllowLeave = true;
        }
    }
}
