namespace FestivalSIM.Flow.Core
{
    /// <summary>
    /// FlowSession 给 FestivalFlow 的一条命令：做什么，以及做这件事需要的信息
    /// FestivalFlow 照命令表依次执行，不自己判断规则
    /// </summary>
    public readonly struct FlowCommand
    {
        public FlowCommand(FlowCommandKind kind, FestivalTarget target, string fromName, string reason)
        {
            Kind = kind;
            Target = target;
            FromName = fromName;
            Reason = reason;
        }

        public FlowCommandKind Kind { get; }

        /// <summary>
        /// Load、RaiseSwitchFailed 时是要进入的节日
        /// </summary>
        public FestivalTarget Target { get; }

        /// <summary>
        /// RaiseSwitched 时是切走的节日名，启动时为 null
        /// </summary>
        public string FromName { get; }

        /// <summary>
        /// RaiseSwitchFailed 时是失败的原因
        /// </summary>
        public string Reason { get; }

        public static FlowCommand Of(FlowCommandKind kind)
        {
            return new FlowCommand(kind, FestivalTarget.None, null, null);
        }

        public override string ToString()
        {
            return Kind.ToString();
        }
    }
}
