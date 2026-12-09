using System;
using UnityEngine;
using UnityEngine.Events;

namespace FestivalSIM.Flow
{
    /// <summary>
    /// 节日场景的根组件：挂在节日场景唯一的根物体上，节日的一切都放在这个物体下面
    /// FestivalFlow 在切换时发 Entered、Leaving；节日可以随时改 AllowLeave 暂时不让切走
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FestivalScene : MonoBehaviour
    {
        [SerializeField, Tooltip("关掉时不能从这个节日切走；节日脚本也可以在运行时改 AllowLeave")]
        bool _allowLeave = true;

        [SerializeField, Tooltip("进入这个节日时（旧节日已卸载）")]
        UnityEvent _onEntered = new UnityEvent();

        [SerializeField, Tooltip("要离开这个节日时（新节日已加载好，这个场景随后卸载）")]
        UnityEvent _onLeaving = new UnityEvent();

        /// <summary>
        /// 进入这个节日时：旧节日已卸载，本节日成为 FestivalFlow.Current；Start 可能早于它
        /// </summary>
        public event Action Entered;

        /// <summary>
        /// 要离开时：新节日已加载并通过校验，本场景随后卸载；切换失败时不发
        /// </summary>
        public event Action Leaving;

        /// <summary>
        /// 节日名，就是场景文件名
        /// </summary>
        public string FestivalName => gameObject.scene.name;

        public bool AllowLeave
        {
            get => _allowLeave;
            set => _allowLeave = value;
        }

        /// <summary>
        /// 已经发过 Entered；晚启用的脚本据此判断要不要补做进入时的事
        /// </summary>
        public bool IsEntered { get; private set; }

        internal void RaiseEntered()
        {
            IsEntered = true;
            Entered?.Invoke();
            _onEntered.Invoke();
        }

        internal void RaiseLeaving()
        {
            IsEntered = false;
            Leaving?.Invoke();
            _onLeaving.Invoke();
        }
    }
}
