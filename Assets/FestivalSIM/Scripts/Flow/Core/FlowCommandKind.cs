namespace FestivalSIM.Flow.Core
{
    /// <summary>
    /// FestivalFlow 要做的一件事；"新场景"指正在加载的那个，"当前"指正在显示的节日
    /// </summary>
    public enum FlowCommandKind
    {
        /// <summary>
        /// 叠加加载 Target；加载完成后回报 OnLoaded，加载不了回报 OnLoadFailed
        /// </summary>
        Load,

        /// <summary>
        /// 把新场景设为活动场景
        /// </summary>
        ActivateIncoming,

        /// <summary>
        /// 当前节日发 Leaving
        /// </summary>
        RaiseLeaving,

        /// <summary>
        /// 卸载当前节日的场景，完成后回报 OnUnloaded
        /// </summary>
        UnloadCurrent,

        /// <summary>
        /// 播放切换的过渡（新节日已是活动场景、旧节日已收到 Leaving、两个场景都在），做完回报 OnTransitionFinished；
        /// 总是命令表的最后一条
        /// </summary>
        PlayTransition,

        /// <summary>
        /// 卸载没通过校验的新场景，完成后回报 OnUnloaded
        /// </summary>
        UnloadIncoming,

        /// <summary>
        /// 新场景成为当前节日
        /// </summary>
        CommitIncoming,

        /// <summary>
        /// 当前节日发 Entered
        /// </summary>
        RaiseEntered,

        /// <summary>
        /// 发 Switched，FromName 是切走的节日（启动时为 null）
        /// </summary>
        RaiseSwitched,

        /// <summary>
        /// 发 SwitchFailed，Target 是没进去的节日，Reason 是原因
        /// </summary>
        RaiseSwitchFailed,
    }
}
