using System;
using System.Linq;
using FestivalSIM.Flow.Core;
using NUnit.Framework;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 切换流程的规则和先后：顺序、拒绝的情形、失败时旧节日不受影响、成功时命令的先后
    /// </summary>
    public class FlowSessionTests
    {
        const string PathA = "Assets/FestivalSIM/Scenes/Festivals/A.unity";
        const string PathB = "Assets/FestivalSIM/Scenes/Festivals/B.unity";
        const string PathC = "Assets/FestivalSIM/Scenes/Festivals/C.unity";
        const string DevPath = "Assets/FestivalSIM/Scenes/Dev/Check.unity";

        static FlowCommandKind[] Kinds(FlowStep step)
        {
            return step.Commands.Select(command => command.Kind).ToArray();
        }

        static FlowSession StartedIn(string startPath, params string[] sequence)
        {
            FlowSession session = new FlowSession(sequence);
            session.Start(FestivalTarget.FromPath(startPath));
            session.OnLoaded(1, 1);
            return session;
        }

        static void CompleteSwitch(FlowSession session)
        {
            session.OnLoaded(1, 1);
            session.OnUnloaded();
        }

        [Test]
        public void Start_LoadsTarget_ThenEntersWithoutLeaving()
        {
            FlowSession session = new FlowSession(new[] { PathA, PathB });

            FlowStep start = session.Start(FestivalTarget.FromPath(PathA));
            Assert.That(Kinds(start), Is.EqualTo(new[] { FlowCommandKind.Load }));
            Assert.That(start.Commands[0].Target.LoadKey, Is.EqualTo(PathA));
            Assert.That(session.State, Is.EqualTo(FlowState.Starting));
            Assert.That(session.IsAwaitingLoad, Is.True);

            FlowStep loaded = session.OnLoaded(1, 1);
            Assert.That(Kinds(loaded), Is.EqualTo(new[]
            {
                FlowCommandKind.ActivateIncoming, FlowCommandKind.CommitIncoming,
                FlowCommandKind.RaiseEntered, FlowCommandKind.RaiseSwitched,
            }));
            Assert.That(loaded.Commands[3].FromName, Is.Null);
            Assert.That(loaded.Commands[3].Target.Name, Is.EqualTo("A"));
            Assert.That(session.State, Is.EqualTo(FlowState.Idle));
            Assert.That(session.CurrentName, Is.EqualTo("A"));
        }

        [Test]
        public void Switch_Success_LeavesOldAfterNewIsValid_EntersAfterUnload()
        {
            FlowSession session = StartedIn(PathA, PathA, PathB);

            FlowStep request = session.RequestNext(true);
            Assert.That(request.Accepted, Is.True);
            Assert.That(Kinds(request), Is.EqualTo(new[] { FlowCommandKind.Load }));
            Assert.That(request.Commands[0].Target.Name, Is.EqualTo("B"));
            Assert.That(session.State, Is.EqualTo(FlowState.Switching));

            FlowStep loaded = session.OnLoaded(1, 1);
            Assert.That(Kinds(loaded), Is.EqualTo(new[]
            {
                FlowCommandKind.ActivateIncoming, FlowCommandKind.RaiseLeaving, FlowCommandKind.UnloadCurrent,
            }));
            Assert.That(session.CurrentName, Is.EqualTo("A"), "旧节日卸载完之前仍是当前节日");

            FlowStep unloaded = session.OnUnloaded();
            Assert.That(Kinds(unloaded), Is.EqualTo(new[]
            {
                FlowCommandKind.CommitIncoming, FlowCommandKind.RaiseEntered, FlowCommandKind.RaiseSwitched,
            }));
            Assert.That(unloaded.Commands[2].FromName, Is.EqualTo("A"));
            Assert.That(session.CurrentName, Is.EqualTo("B"));
            Assert.That(session.State, Is.EqualTo(FlowState.Idle));
        }

        [Test]
        public void RequestNext_GoesThroughSequence_AndWrapsToFirst()
        {
            FlowSession session = StartedIn(PathA, PathA, PathB, PathC);
            string[] visited = new string[3];
            for (int i = 0; i < visited.Length; i++)
            {
                FlowStep request = session.RequestNext(true);
                visited[i] = request.Commands[0].Target.Name;
                CompleteSwitch(session);
            }

            Assert.That(visited, Is.EqualTo(new[] { "B", "C", "A" }));
        }

        [Test]
        public void RequestNext_FromFestivalOutsideSequence_EntersFirst()
        {
            FlowSession session = StartedIn(DevPath, PathA, PathB);

            FlowStep request = session.RequestNext(true);

            Assert.That(request.Commands[0].Target.Name, Is.EqualTo("A"));
        }

        [Test]
        public void RequestSwitch_ByName_LoadsThatFestival()
        {
            FlowSession session = StartedIn(PathA, PathA, PathB, PathC);

            FlowStep request = session.RequestSwitch("C", true);

            Assert.That(request.Commands[0].Target.LoadKey, Is.EqualTo(PathC));
        }

        [Test]
        public void Requests_AreRejected_BeforeStartAndWhileStarting()
        {
            FlowSession session = new FlowSession(new[] { PathA, PathB });
            Assert.That(session.RequestNext(true).Rejection, Is.EqualTo(FlowRejection.NotStarted));

            session.Start(FestivalTarget.FromPath(PathA));
            Assert.That(session.RequestNext(true).Rejection, Is.EqualTo(FlowRejection.Starting));
            Assert.That(session.RequestSwitch("B", true).Rejection, Is.EqualTo(FlowRejection.Starting));
        }

        [Test]
        public void Requests_AreRejected_WhileSwitching()
        {
            FlowSession session = StartedIn(PathA, PathA, PathB, PathC);
            session.RequestNext(true);

            Assert.That(session.RequestNext(true).Rejection, Is.EqualTo(FlowRejection.Switching));
            session.OnLoaded(1, 1);
            Assert.That(session.RequestSwitch("C", true).Rejection, Is.EqualTo(FlowRejection.Switching));
        }

        [Test]
        public void Request_IsRejected_WhenCurrentDoesNotAllowLeave()
        {
            FlowSession session = StartedIn(PathA, PathA, PathB);

            FlowStep request = session.RequestNext(false);

            Assert.That(request.Rejection, Is.EqualTo(FlowRejection.LeaveBlocked));
            Assert.That(request.Commands, Is.Empty);
            Assert.That(session.State, Is.EqualTo(FlowState.Idle));
            Assert.That(session.RequestNext(true).Accepted, Is.True, "拒绝后状态不变，之后允许了就能切");
        }

        [Test]
        public void Request_IsRejected_WhenTargetIsCurrent()
        {
            FlowSession single = StartedIn(PathA, PathA);
            Assert.That(single.RequestNext(true).Rejection, Is.EqualTo(FlowRejection.SameFestival), "顺序里只有一个节日时的下一个");

            FlowSession session = StartedIn(PathA, PathA, PathB);
            Assert.That(session.RequestSwitch("A", true).Rejection, Is.EqualTo(FlowRejection.SameFestival));
        }

        [Test]
        public void Request_IsRejected_ForUnknownNameOrEmptySequence()
        {
            FlowSession session = StartedIn(PathA, PathA, PathB);
            Assert.That(session.RequestSwitch("Nope", true).Rejection, Is.EqualTo(FlowRejection.UnknownFestival));

            FlowSession empty = StartedIn(DevPath);
            Assert.That(empty.RequestNext(true).Rejection, Is.EqualTo(FlowRejection.EmptySequence));
        }

        [Test]
        public void LoadFailed_ReportsFailure_AndKeepsCurrent()
        {
            FlowSession session = StartedIn(PathA, PathA, PathB);
            session.RequestNext(true);

            FlowStep failed = session.OnLoadFailed("加载不了");

            Assert.That(Kinds(failed), Is.EqualTo(new[] { FlowCommandKind.RaiseSwitchFailed }));
            Assert.That(failed.Commands[0].Target.Name, Is.EqualTo("B"));
            Assert.That(failed.Commands[0].Reason, Is.EqualTo("加载不了"));
            Assert.That(session.CurrentName, Is.EqualTo("A"));
            Assert.That(session.State, Is.EqualTo(FlowState.Idle));
            Assert.That(session.RequestNext(true).Accepted, Is.True, "失败后可以再试");
        }

        [TestCase(2, 1, "2 个根物体")]
        [TestCase(1, 0, "FestivalScene")]
        public void WrongRoots_UnloadIncomingThenFail_OldNeverLeaves(int rootObjects, int festivalRoots, string reasonPart)
        {
            FlowSession session = StartedIn(PathA, PathA, PathB);
            session.RequestNext(true);

            FlowStep loaded = session.OnLoaded(rootObjects, festivalRoots);
            Assert.That(Kinds(loaded), Is.EqualTo(new[] { FlowCommandKind.UnloadIncoming }), "不设活动场景、旧节日不收到 Leaving");

            FlowStep unloaded = session.OnUnloaded();
            Assert.That(Kinds(unloaded), Is.EqualTo(new[] { FlowCommandKind.RaiseSwitchFailed }));
            Assert.That(unloaded.Commands[0].Reason, Does.Contain(reasonPart));
            Assert.That(session.CurrentName, Is.EqualTo("A"));
            Assert.That(session.State, Is.EqualTo(FlowState.Idle));
        }

        [Test]
        public void StartFailure_ThenNext_EntersFirst()
        {
            FlowSession session = new FlowSession(new[] { PathA, PathB });
            session.Start(FestivalTarget.FromPath(DevPath));

            FlowStep failed = session.OnLoadFailed("加载不了");
            Assert.That(Kinds(failed), Is.EqualTo(new[] { FlowCommandKind.RaiseSwitchFailed }));
            Assert.That(session.CurrentName, Is.Null);
            Assert.That(session.State, Is.EqualTo(FlowState.Idle));

            FlowStep request = session.RequestNext(false);
            Assert.That(request.Accepted, Is.True, "没有当前节日时不看能不能切走");
            Assert.That(request.Commands[0].Target.Name, Is.EqualTo("A"));
        }

        [Test]
        public void Start_WithoutTarget_FailsAtOnce()
        {
            FlowSession session = new FlowSession(Array.Empty<string>());

            FlowStep start = session.Start(FestivalTarget.None);

            Assert.That(Kinds(start), Is.EqualTo(new[] { FlowCommandKind.RaiseSwitchFailed }));
            Assert.That(session.State, Is.EqualTo(FlowState.Idle));
        }

        [Test]
        public void ReportsOutOfOrder_Throw()
        {
            FlowSession session = StartedIn(PathA, PathA, PathB);

            Assert.Throws<InvalidOperationException>(() => session.Start(FestivalTarget.FromPath(PathB)));
            Assert.Throws<InvalidOperationException>(() => session.OnUnloaded());
            Assert.Throws<InvalidOperationException>(() => session.OnLoaded(1, 1));
        }

        static FlowSession StartedWithTransition(string startPath, params string[] sequence)
        {
            FlowSession session = new FlowSession(sequence, true);
            session.Start(FestivalTarget.FromPath(startPath));
            session.OnLoaded(1, 1);
            return session;
        }

        [Test]
        public void WithTransition_StartEntersDirectly()
        {
            FlowSession session = new FlowSession(new[] { PathA, PathB }, true);
            session.Start(FestivalTarget.FromPath(PathA));

            FlowStep loaded = session.OnLoaded(1, 1);

            Assert.That(Kinds(loaded), Does.Not.Contain(FlowCommandKind.PlayTransition), "启动时不播过渡");
            Assert.That(session.State, Is.EqualTo(FlowState.Idle));
        }

        [Test]
        public void WithTransition_PlaysBetweenLeavingAndUnload()
        {
            FlowSession session = StartedWithTransition(PathA, PathA, PathB);
            session.RequestNext(true);

            FlowStep loaded = session.OnLoaded(1, 1);
            Assert.That(Kinds(loaded), Is.EqualTo(new[]
            {
                FlowCommandKind.ActivateIncoming, FlowCommandKind.RaiseLeaving, FlowCommandKind.PlayTransition,
            }), "PlayTransition 是最后一条");
            Assert.That(session.IsPlayingTransition, Is.True);
            Assert.That(session.State, Is.EqualTo(FlowState.Switching));
            Assert.That(session.RequestNext(true).Rejection, Is.EqualTo(FlowRejection.Switching), "过渡中再请求被拒");

            FlowStep finished = session.OnTransitionFinished();
            Assert.That(Kinds(finished), Is.EqualTo(new[] { FlowCommandKind.UnloadCurrent }));
            Assert.That(session.IsPlayingTransition, Is.False);

            FlowStep unloaded = session.OnUnloaded();
            Assert.That(Kinds(unloaded), Is.EqualTo(new[]
            {
                FlowCommandKind.CommitIncoming, FlowCommandKind.RaiseEntered, FlowCommandKind.RaiseSwitched,
            }));
            Assert.That(session.CurrentName, Is.EqualTo("B"));
        }

        [Test]
        public void TransitionFinished_OutsideTransition_AnswersNothing()
        {
            FlowSession session = StartedWithTransition(PathA, PathA, PathB);
            Assert.That(session.OnTransitionFinished().Commands, Is.Empty, "空闲时的回报");

            session.RequestNext(true);
            session.OnLoaded(1, 1);
            session.OnTransitionFinished();
            Assert.That(session.OnTransitionFinished().Commands, Is.Empty, "重复的回报");
            Assert.That(session.State, Is.EqualTo(FlowState.Switching));
        }

        [Test]
        public void WithTransition_FailedLoad_SkipsTransition()
        {
            FlowSession session = StartedWithTransition(PathA, PathA, PathB);
            session.RequestNext(true);

            FlowStep loaded = session.OnLoaded(2, 1);

            Assert.That(Kinds(loaded), Is.EqualTo(new[] { FlowCommandKind.UnloadIncoming }), "新场景没通过校验时不播过渡");
        }

        [Test]
        public void NextName_FollowsRequestNext()
        {
            Assert.That(new FlowSession(Array.Empty<string>()).NextName(), Is.Null, "顺序为空");
            Assert.That(new FlowSession(new[] { PathA, PathB }).NextName(), Is.EqualTo("A"), "还没有当前节日");

            FlowSession session = StartedIn(PathA, PathA, PathB, PathC);
            Assert.That(session.NextName(), Is.EqualTo("B"));
            session.RequestSwitch("C", true);
            CompleteSwitch(session);
            Assert.That(session.NextName(), Is.EqualTo("A"), "到头回到第一个");

            FlowSession outside = StartedIn(DevPath, PathA, PathB);
            Assert.That(outside.NextName(), Is.EqualTo("A"), "当前节日不在顺序里");
        }
    }
}
