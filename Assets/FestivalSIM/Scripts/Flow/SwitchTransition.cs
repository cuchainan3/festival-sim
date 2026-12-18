using System;
using UnityEngine;

namespace FestivalSIM.Flow
{
    /// <summary>
    /// 节日切换的过渡：装在主场景、接到 FestivalFlow 上以后，成功切换时在旧节日 Leaving 之后、卸载旧场景之前播放
    /// 流程只认这个抽象组件，过渡的内容由上层模块实现；不装时切换照旧直接换
    /// </summary>
    public abstract class SwitchTransition : MonoBehaviour
    {
        /// <summary>
        /// 开始第 id 次过渡：新节日已是活动场景、旧节日已收到 Leaving、两个场景都在，新节日的 Start 还没跑；
        /// 做完调 finished(id)，可以跨很多帧，也可以在这里同步调；多调、迟到的都会被忽略
        /// </summary>
        public abstract void Play(int id, FestivalScene from, FestivalScene to, Vector3 origin, Action<int> finished);

        /// <summary>
        /// 取消第 id 次过渡（超时、Play 抛异常、FestivalFlow 停用时）：立刻撤掉进行中的效果，把画面摆成新节日的样子，
        /// 之后不再调 finished
        /// </summary>
        public abstract void Cancel(int id);

        /// <summary>
        /// 一次过渡最长要多少秒；FestivalFlow 开始过渡时读它，超过就取消。实现方按自己当前的设置报
        /// </summary>
        public virtual float TimeoutSeconds => 10f;
    }
}
