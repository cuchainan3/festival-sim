using System;
using System.Collections.Generic;

namespace FestivalSIM.Flow.Core
{
    /// <summary>
    /// 节日切换的规则和先后：接收请求和加载、卸载完成的回报，答复要依次执行的命令；不碰场景
    /// 由 FestivalFlow 持有，一次启动一个；同一时刻只有一次加载或切换在进行
    /// </summary>
    public sealed class FlowSession
    {
        enum Phase
        {
            None,
            Loading,
            Transitioning,
            UnloadingCurrent,
            UnloadingIncoming,
        }

        readonly string[] _paths;
        readonly bool _hasTransition;
        FlowState _state = FlowState.NotStarted;
        Phase _phase = Phase.None;
        string _currentName;
        FestivalTarget _pending;
        string _failureReason;

        /// <param name="hasTransition">装了过渡时，成功切换会在旧节日 Leaving 之后、卸载之前等过渡做完</param>
        public FlowSession(IReadOnlyList<string> sequencePaths, bool hasTransition = false)
        {
            _hasTransition = hasTransition;
            int count = sequencePaths != null ? sequencePaths.Count : 0;
            _paths = new string[count];
            for (int i = 0; i < count; i++)
            {
                _paths[i] = sequencePaths[i];
            }
        }

        public FlowState State => _state;

        /// <summary>
        /// 当前节日名；还没进入任何节日（启动中、启动失败）时为 null
        /// </summary>
        public string CurrentName => _currentName;

        /// <summary>
        /// 正在加载或切换过去的节日；空闲时是上一次的目标
        /// </summary>
        public FestivalTarget Pending => _pending;

        /// <summary>
        /// 正在等 OnLoaded 或 OnLoadFailed
        /// </summary>
        public bool IsAwaitingLoad => _phase == Phase.Loading;

        /// <summary>
        /// 正在等过渡做完（OnTransitionFinished）
        /// </summary>
        public bool IsPlayingTransition => _phase == Phase.Transitioning;

        public IReadOnlyList<string> SequencePaths => _paths;

        public FlowStep Start(FestivalTarget start)
        {
            if (_state != FlowState.NotStarted)
            {
                throw new InvalidOperationException("切换流程只能启动一次");
            }

            if (start.IsNone)
            {
                _state = FlowState.Idle;
                return FlowStep.Run(Failed(start, "节日顺序是空的，也没有指定起点"));
            }

            _state = FlowState.Starting;
            return BeginLoad(start);
        }

        /// <summary>
        /// 切到顺序里的下一个；当前节日不在顺序里（或还没有当前节日）时进入第一个
        /// </summary>
        public FlowStep RequestNext(bool currentAllowsLeave)
        {
            FlowRejection busy = CheckIdle();
            if (busy != FlowRejection.None)
            {
                return FlowStep.Rejected(busy);
            }

            if (_paths.Length == 0)
            {
                return FlowStep.Rejected(FlowRejection.EmptySequence);
            }

            return RequestTarget(FestivalTarget.FromPath(_paths[NextIndex()]), currentAllowsLeave);
        }

        /// <summary>
        /// RequestNext 会切到的节日名；顺序为空时为 null
        /// </summary>
        public string NextName()
        {
            if (_paths.Length == 0)
            {
                return null;
            }

            return FestivalTarget.NameFromPath(_paths[NextIndex()]);
        }

        /// <summary>
        /// 按名字切到顺序里的某个节日
        /// </summary>
        public FlowStep RequestSwitch(string festivalName, bool currentAllowsLeave)
        {
            FlowRejection busy = CheckIdle();
            if (busy != FlowRejection.None)
            {
                return FlowStep.Rejected(busy);
            }

            int index = StartPoint.IndexOfName(_paths, festivalName);
            if (index < 0)
            {
                return FlowStep.Rejected(FlowRejection.UnknownFestival);
            }

            return RequestTarget(FestivalTarget.FromPath(_paths[index]), currentAllowsLeave);
        }

        /// <summary>
        /// 加载接口返回 null 或抛异常：场景没进来，不用卸载
        /// </summary>
        public FlowStep OnLoadFailed(string reason)
        {
            RequirePhase(Phase.Loading, nameof(OnLoadFailed));
            return Finish(Failed(_pending, reason));
        }

        /// <summary>
        /// 新场景加载完：报它有几个根物体、其中几个挂着 FestivalScene
        /// </summary>
        public FlowStep OnLoaded(int rootObjectCount, int rootFestivalSceneCount)
        {
            RequirePhase(Phase.Loading, nameof(OnLoaded));
            string problem = CheckRoots(rootObjectCount, rootFestivalSceneCount);
            if (problem != null)
            {
                // 活动场景还没动，旧节日什么都没收到；卸掉新场景后再报失败
                _failureReason = problem;
                _phase = Phase.UnloadingIncoming;
                return FlowStep.Run(FlowCommand.Of(FlowCommandKind.UnloadIncoming));
            }

            if (_currentName == null)
            {
                _currentName = _pending.Name;
                return Finish(
                    FlowCommand.Of(FlowCommandKind.ActivateIncoming),
                    FlowCommand.Of(FlowCommandKind.CommitIncoming),
                    FlowCommand.Of(FlowCommandKind.RaiseEntered),
                    Switched(null));
            }

            if (_hasTransition)
            {
                _phase = Phase.Transitioning;
                return FlowStep.Run(
                    FlowCommand.Of(FlowCommandKind.ActivateIncoming),
                    FlowCommand.Of(FlowCommandKind.RaiseLeaving),
                    FlowCommand.Of(FlowCommandKind.PlayTransition));
            }

            _phase = Phase.UnloadingCurrent;
            return FlowStep.Run(
                FlowCommand.Of(FlowCommandKind.ActivateIncoming),
                FlowCommand.Of(FlowCommandKind.RaiseLeaving),
                FlowCommand.Of(FlowCommandKind.UnloadCurrent));
        }

        /// <summary>
        /// 过渡做完（或被取消后当作做完）；不在等过渡时答复空命令表：迟到、重复的回报都不影响流程
        /// </summary>
        public FlowStep OnTransitionFinished()
        {
            if (_phase != Phase.Transitioning)
            {
                return FlowStep.Run();
            }

            _phase = Phase.UnloadingCurrent;
            return FlowStep.Run(FlowCommand.Of(FlowCommandKind.UnloadCurrent));
        }

        /// <summary>
        /// UnloadCurrent 或 UnloadIncoming 的卸载完成
        /// </summary>
        public FlowStep OnUnloaded()
        {
            if (_phase == Phase.UnloadingCurrent)
            {
                string from = _currentName;
                _currentName = _pending.Name;
                return Finish(
                    FlowCommand.Of(FlowCommandKind.CommitIncoming),
                    FlowCommand.Of(FlowCommandKind.RaiseEntered),
                    Switched(from));
            }

            if (_phase == Phase.UnloadingIncoming)
            {
                return Finish(Failed(_pending, _failureReason));
            }

            throw new InvalidOperationException(nameof(OnUnloaded) + " 来得不是时候：现在没有在卸载");
        }

        /// <summary>
        /// 拒绝原因的中文说明，给调试显示和日志用
        /// </summary>
        public static string Describe(FlowRejection rejection)
        {
            switch (rejection)
            {
                case FlowRejection.None:
                    return string.Empty;
                case FlowRejection.NotStarted:
                    return "切换流程还没启动";
                case FlowRejection.Starting:
                    return "还在进入第一个节日";
                case FlowRejection.Switching:
                    return "正在切换";
                case FlowRejection.EmptySequence:
                    return "节日顺序是空的";
                case FlowRejection.UnknownFestival:
                    return "顺序里没有这个节日";
                case FlowRejection.SameFestival:
                    return "目标就是当前节日";
                case FlowRejection.LeaveBlocked:
                    return "当前节日暂时不让切走";
                default:
                    return rejection.ToString();
            }
        }

        FlowRejection CheckIdle()
        {
            switch (_state)
            {
                case FlowState.NotStarted:
                    return FlowRejection.NotStarted;
                case FlowState.Starting:
                    return FlowRejection.Starting;
                case FlowState.Switching:
                    return FlowRejection.Switching;
                default:
                    return FlowRejection.None;
            }
        }

        // 当前节日在顺序里就取下一个（到头回到第一个），不在（或还没有当前节日）就取第一个
        int NextIndex()
        {
            int index = StartPoint.IndexOfName(_paths, _currentName);
            if (index < 0)
            {
                return 0;
            }

            return (index + 1) % _paths.Length;
        }

        FlowStep RequestTarget(FestivalTarget target, bool currentAllowsLeave)
        {
            if (_currentName != null && target.Name == _currentName)
            {
                return FlowStep.Rejected(FlowRejection.SameFestival);
            }

            if (_currentName != null && !currentAllowsLeave)
            {
                return FlowStep.Rejected(FlowRejection.LeaveBlocked);
            }

            _state = FlowState.Switching;
            return BeginLoad(target);
        }

        FlowStep BeginLoad(FestivalTarget target)
        {
            _pending = target;
            _failureReason = null;
            _phase = Phase.Loading;
            return FlowStep.Run(new FlowCommand(FlowCommandKind.Load, target, null, null));
        }

        FlowStep Finish(params FlowCommand[] commands)
        {
            _phase = Phase.None;
            _state = FlowState.Idle;
            return FlowStep.Run(commands);
        }

        FlowCommand Switched(string fromName)
        {
            return new FlowCommand(FlowCommandKind.RaiseSwitched, _pending, fromName, null);
        }

        static FlowCommand Failed(FestivalTarget target, string reason)
        {
            return new FlowCommand(FlowCommandKind.RaiseSwitchFailed, target, null, reason);
        }

        static string CheckRoots(int rootObjectCount, int rootFestivalSceneCount)
        {
            if (rootObjectCount != 1)
            {
                return "场景里有 " + rootObjectCount + " 个根物体，应当只有一个（挂着 FestivalScene）";
            }

            if (rootFestivalSceneCount != 1)
            {
                return "根物体上没有 FestivalScene";
            }

            return null;
        }

        void RequirePhase(Phase expected, string caller)
        {
            if (_phase != expected)
            {
                throw new InvalidOperationException(caller + " 来得不是时候：现在是 " + _phase);
            }
        }
    }
}
