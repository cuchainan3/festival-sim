using System;
using System.Collections.Generic;

namespace FestivalSIM.Flow.Core
{
    /// <summary>
    /// FlowSession 对一次请求或一次回报的答复：拒绝时只有原因，接受时是要依次执行的命令表
    /// 每次答复都是新的命令表，执行中再回报（例如卸载立即完成）也不会改到正在执行的这一份
    /// </summary>
    public readonly struct FlowStep
    {
        static readonly FlowCommand[] NoCommands = Array.Empty<FlowCommand>();

        readonly FlowCommand[] _commands;

        FlowStep(FlowRejection rejection, FlowCommand[] commands)
        {
            Rejection = rejection;
            _commands = commands;
        }

        public FlowRejection Rejection { get; }

        public bool Accepted => Rejection == FlowRejection.None;

        public IReadOnlyList<FlowCommand> Commands => _commands ?? NoCommands;

        public static FlowStep Rejected(FlowRejection rejection)
        {
            return new FlowStep(rejection, NoCommands);
        }

        public static FlowStep Run(params FlowCommand[] commands)
        {
            return new FlowStep(FlowRejection.None, commands);
        }
    }
}
