namespace FestivalSIM.Flow.Core
{
    /// <summary>
    /// 切换流程的状态：只有 Idle 时才接受切换请求
    /// </summary>
    public enum FlowState
    {
        NotStarted,
        Starting,
        Idle,
        Switching,
    }
}
