namespace FestivalSIM.Flow.Core
{
    /// <summary>
    /// 切换请求被拒绝的原因；None 表示接受
    /// </summary>
    public enum FlowRejection
    {
        None,
        NotStarted,
        Starting,
        Switching,
        EmptySequence,
        UnknownFestival,
        SameFestival,
        LeaveBlocked,
    }
}
