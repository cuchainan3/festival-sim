using System;
using System.Collections;
using System.Collections.Generic;
using FestivalSIM.Flow.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FestivalSIM.Flow
{
    /// <summary>
    /// 节日切换：照 FlowSession 的命令叠加加载、卸载节日场景，设活动场景，发进入、离开和切换的事件
    /// 主场景里只有一个，由 MainSceneBuilder 生成；节日经 FestivalRuntime.Flow 拿到它
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FestivalFlow : MonoBehaviour
    {
        // Editor 里节日场景不在 Build Settings 里，由 Flow.EditorTools 在每次脚本域重新加载后注入按路径加载的方法；打出的包里为 null
        internal static Func<string, AsyncOperation> EditorSceneLoader;

        // 只打开一个节日场景按 Play 时由 Flow.EditorTools 注入，那个节日就是起点
        internal static string EditorStartScenePath;

        [SerializeField, Tooltip("节日的切换顺序")]
        FestivalSequence _sequence;

        [SerializeField, Tooltip("切换时在旧节日 Leaving 之后、卸载之前播放的过渡；不接时直接换")]
        SwitchTransition _transition;

        [SerializeField, Tooltip("过渡超过这么多秒还没做完就取消，照常往下走")]
        float _transitionTimeout = 10f;

        readonly List<GameObject> _roots = new List<GameObject>();
        FlowSession _session;
        Scene _currentScene;
        FestivalScene _current;
        Scene _incomingScene;
        FestivalScene _incoming;
        int _mainRootBaseline;
        Vector3 _switchOrigin;
        string _lastProblem;
        int _transitionId;
        Coroutine _transitionTimer;
        Action<int> _onTransitionFinished;

        /// <summary>
        /// 切换成功后发：切走的节日名（启动时为 null）、新的当前节日；旧节日的物体这时已经销毁
        /// </summary>
        public event Action<string, FestivalScene> Switched;

        /// <summary>
        /// 没进去时发：节日名、原因；之前的节日不受影响
        /// </summary>
        public event Action<string, string> SwitchFailed;

        /// <summary>
        /// 当前节日；启动中、启动失败时为 null
        /// </summary>
        public FestivalScene Current => _current;

        /// <summary>
        /// 正在进入第一个节日或正在切换；这时的切换请求都会被拒绝
        /// </summary>
        public bool IsSwitching => _session == null || _session.State == FlowState.Starting || _session.State == FlowState.Switching;

        /// <summary>
        /// 最近一次被接受的切换请求带来的位置（挥手的手掌、或按键时头的位置），留给以后的过渡效果
        /// </summary>
        public Vector3 SwitchOrigin => _switchOrigin;

        /// <summary>
        /// 最近一次切换被拒绝或失败的说明，给调试显示用；没有时为 null
        /// </summary>
        public string LastProblem => _lastProblem;

        public FestivalSequence Sequence => _sequence;

        /// <summary>
        /// RequestNext 会切到的节日名（当前节日在顺序里就是下一个，不在就是第一个）；还没启动或顺序为空时为 null
        /// </summary>
        public string NextFestivalName => _session != null ? _session.NextName() : null;

        void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (_session != null && _session.IsPlayingTransition)
            {
                StopTransitionTimer();
                CancelTransitionSafely(_transitionId);
            }
        }

        IEnumerator Start()
        {
            // 等一帧：主场景里各组件的 Start 都走完（模拟器在那时生成进主场景），再记主场景的根物体数
            yield return null;
            IReadOnlyList<string> paths = _sequence != null ? _sequence.ScenePaths : Array.Empty<string>();
            if (_sequence == null)
            {
                Debug.LogWarning("[FestivalFlow] 没有设节日顺序", this);
            }

            _session = new FlowSession(paths, _transition != null);
            string commandLineName = StartPoint.FindArgument(Environment.GetCommandLineArgs(), StartPoint.CommandLineFlag);
            FestivalTarget start = StartPoint.Resolve(EditorStartScenePath, commandLineName, paths);
            _mainRootBaseline = gameObject.scene.rootCount;
            Execute(_session.Start(start));
        }

        /// <summary>
        /// 切到顺序里的下一个；origin 是触发切换的位置（世界坐标）。返回是否接受，拒绝的原因见 LastProblem
        /// </summary>
        public bool RequestNext(Vector3 origin)
        {
            if (_session == null)
            {
                return Reject(FlowRejection.NotStarted);
            }

            return Accept(_session.RequestNext(CurrentAllowsLeave()), origin);
        }

        /// <summary>
        /// 按名字切到顺序里的某个节日；返回是否接受，拒绝的原因见 LastProblem
        /// </summary>
        public bool RequestSwitch(string festivalName, Vector3 origin)
        {
            if (_session == null)
            {
                return Reject(FlowRejection.NotStarted);
            }

            return Accept(_session.RequestSwitch(festivalName, CurrentAllowsLeave()), origin);
        }

        bool CurrentAllowsLeave()
        {
            return _current == null || _current.AllowLeave;
        }

        bool Accept(FlowStep step, Vector3 origin)
        {
            if (!step.Accepted)
            {
                return Reject(step.Rejection);
            }

            _switchOrigin = origin;
            _mainRootBaseline = gameObject.scene.rootCount;
            Execute(step);
            return true;
        }

        bool Reject(FlowRejection rejection)
        {
            _lastProblem = FlowSession.Describe(rejection);
            return false;
        }

        // 每次答复都是新的命令表；执行中回报（例如卸载完成）得到的命令在回调里另行执行，不影响这一份
        void Execute(FlowStep step)
        {
            IReadOnlyList<FlowCommand> commands = step.Commands;
            for (int i = 0; i < commands.Count; i++)
            {
                Execute(commands[i]);
            }
        }

        void Execute(FlowCommand command)
        {
            switch (command.Kind)
            {
                case FlowCommandKind.Load:
                    BeginLoad(command.Target);
                    break;
                case FlowCommandKind.ActivateIncoming:
                    SceneManager.SetActiveScene(_incomingScene);
                    break;
                case FlowCommandKind.RaiseLeaving:
                    RaiseSafely(_current, false);
                    break;
                case FlowCommandKind.UnloadCurrent:
                    BeginUnload(_currentScene);
                    break;
                case FlowCommandKind.PlayTransition:
                    BeginTransition();
                    break;
                case FlowCommandKind.UnloadIncoming:
                    BeginUnload(_incomingScene);
                    break;
                case FlowCommandKind.CommitIncoming:
                    _currentScene = _incomingScene;
                    _current = _incoming;
                    _incomingScene = default;
                    _incoming = null;
                    break;
                case FlowCommandKind.RaiseEntered:
                    RaiseSafely(_current, true);
                    break;
                case FlowCommandKind.RaiseSwitched:
                    OnSwitched(command.FromName);
                    break;
                case FlowCommandKind.RaiseSwitchFailed:
                    OnSwitchFailed(command.Target.Name, command.Reason);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(command), command.Kind, "没有处理的命令");
            }
        }

        // 编号只增不减：finished 只认当前这一次，上一次迟到的回报不会提前结束这一次
        void BeginTransition()
        {
            _transitionId++;
            int id = _transitionId;
            if (_onTransitionFinished == null)
            {
                _onTransitionFinished = OnTransitionFinished;
            }

            _transitionTimer = StartCoroutine(TransitionTimeout(id));
            try
            {
                _transition.Play(id, _current, _incoming, _switchOrigin, _onTransitionFinished);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
                AbandonTransition(id);
            }
        }

        void OnTransitionFinished(int id)
        {
            if (id != _transitionId || _session == null || !_session.IsPlayingTransition)
            {
                return;
            }

            StopTransitionTimer();
            Execute(_session.OnTransitionFinished());
        }

        IEnumerator TransitionTimeout(int id)
        {
            yield return new WaitForSecondsRealtime(_transitionTimeout);
            _transitionTimer = null;
            if (id == _transitionId && _session.IsPlayingTransition)
            {
                Debug.LogWarning("[FestivalFlow] 过渡 " + _transitionTimeout + " 秒还没做完，取消，照常往下走", this);
                AbandonTransition(id);
            }
        }

        // 超时或 Play 抛异常：让过渡组件撤掉效果，流程当作做完往下走
        void AbandonTransition(int id)
        {
            StopTransitionTimer();
            CancelTransitionSafely(id);
            Execute(_session.OnTransitionFinished());
        }

        void CancelTransitionSafely(int id)
        {
            try
            {
                _transition.Cancel(id);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
        }

        void StopTransitionTimer()
        {
            if (_transitionTimer != null)
            {
                StopCoroutine(_transitionTimer);
                _transitionTimer = null;
            }
        }

        void BeginLoad(FestivalTarget target)
        {
            AsyncOperation operation = null;
            string error = null;
            try
            {
                operation = EditorSceneLoader != null
                    ? EditorSceneLoader(target.LoadKey)
                    : SceneManager.LoadSceneAsync(target.LoadKey, LoadSceneMode.Additive);
            }
            catch (Exception exception)
            {
                error = exception.Message;
            }

            if (operation == null)
            {
                Execute(_session.OnLoadFailed(error ?? "加载不了 " + target.LoadKey + "（路径不对，或场景没打进包里）"));
            }
        }

        // 新场景的物体 Awake、OnEnable 之后、Start 之前到这里；校验通过才把它设为活动场景
        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (_session == null || !_session.IsAwaitingLoad || !_session.Pending.Matches(scene.path))
            {
                return;
            }

            _incomingScene = scene;
            _incoming = null;
            int festivalRoots = 0;
            scene.GetRootGameObjects(_roots);
            foreach (GameObject root in _roots)
            {
                if (root.TryGetComponent(out FestivalScene festival))
                {
                    festivalRoots++;
                    _incoming = festival;
                }
            }

            _roots.Clear();
            Execute(_session.OnLoaded(scene.rootCount, festivalRoots));
        }

        void BeginUnload(Scene scene)
        {
            AsyncOperation operation = scene.IsValid() && scene.isLoaded ? SceneManager.UnloadSceneAsync(scene) : null;
            if (operation == null)
            {
                Debug.LogWarning("[FestivalFlow] 卸载不了场景 " + scene.path + "，当作已经卸载", this);
                Execute(_session.OnUnloaded());
                return;
            }

            // 同一帧里登记的完成回调在下一帧才调，不会在这里重入
            operation.completed += OnUnloadCompleted;
        }

        void OnUnloadCompleted(AsyncOperation operation)
        {
            if (this == null)
            {
                return;
            }

            Execute(_session.OnUnloaded());
        }

        void OnSwitched(string fromName)
        {
            CheckMainSceneRoots();
            try
            {
                Switched?.Invoke(fromName, _current);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
        }

        void OnSwitchFailed(string festivalName, string reason)
        {
            _incomingScene = default;
            _incoming = null;
            _lastProblem = "没进入 " + festivalName + "：" + reason;
            Debug.LogWarning("[FestivalFlow] " + _lastProblem, this);
            try
            {
                SwitchFailed?.Invoke(festivalName, reason);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
        }

        // 节日回调里的异常只记日志，不让切换卡在半路
        void RaiseSafely(FestivalScene festival, bool entered)
        {
            if (festival == null)
            {
                return;
            }

            try
            {
                if (entered)
                {
                    festival.RaiseEntered();
                }
                else
                {
                    festival.RaiseLeaving();
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, festival);
            }
        }

        // 节日在 Awake、OnEnable 里生成物体时活动场景还不是它，物体会落进别的场景；在主场景里多出来的这里能看到
        void CheckMainSceneRoots()
        {
            if (!Debug.isDebugBuild)
            {
                return;
            }

            int count = gameObject.scene.rootCount;
            if (count > _mainRootBaseline)
            {
                Debug.LogWarning("[FestivalFlow] 主场景的根物体从 " + _mainRootBaseline + " 个变成 " + count
                    + " 个：有节日把物体生成到了主场景，应挂到节日的根物体下面，或等 Entered 之后再生成", this);
            }

            _mainRootBaseline = count;
        }
    }
}
