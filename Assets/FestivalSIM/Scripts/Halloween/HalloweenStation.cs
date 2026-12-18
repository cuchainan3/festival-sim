using System.Collections.Generic;
using FestivalSIM.Flow;
using FestivalSIM.Interaction;
using FestivalSIM.Interaction.Core;
using FestivalSIM.Interaction.Toolkit;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Halloween
{
    [DisallowMultipleComponent]
    public sealed class HalloweenStation : MonoBehaviour
    {
        public enum Stage { Candle, Ghosts, Complete }
        [SerializeField] Transform _candleTarget;
        [SerializeField] HoneyCandle _candle;
        [SerializeField] LittleSpirit[] _spirits;
        [SerializeField] Transform _ghostCenter;
        [SerializeField] AudioSource _burnSound, _appearanceSound, _musicToStop;
        const float FirstGhostDelay = 0.225f;
        [SerializeField] InteractionHint _hint;
        [SerializeField] FistLocomotion _locomotion;
        [SerializeField, Range(0.01f, 1)] float _blowThreshold = HalloweenGestureState.BlowThreshold;
        [SerializeField, Min(0.3f)] float _blowDistance = 1.1f;
        [SerializeField, Min(1)] int _ghostsPerWave = 2;
        [SerializeField, Min(1)] float _resetSeconds = 5f;
        [SerializeField] bool _desktopSimulation = true;
        [SerializeField, Tooltip("挥手的阈值；留空用框架的默认值（和 ScriptableObjects/WaveSettings.asset 建出来时一样）")]
        WaveSettings _waveSettings;
        static WaveSettings s_defaultWave;
        bool _reportedBadSpirits;

        sealed class Ghost
        {
            public LittleSpirit Model;
            public Vector3 Home;
            public float Born, Size;
            public float DismissedAt = -1;
        }
        // Paired left/right departures keep the centre of the table readable.
        static readonly Vector3[] Homes = {
            new Vector3(-0.304f, -0.12f, 0.056f), new Vector3(0.294f, -0.085f, 0.086f),
            new Vector3(0.246f, 0.158f, 0.16f), new Vector3(-0.269f, 0.145f, 0.18f),
            new Vector3(-0.007f, -0.067f, -0.015f), new Vector3(-0.02f, 0.205f, 0.095f)
        };
        readonly List<Ghost> _ghosts = new List<Ghost>();
        readonly List<XRDisplaySubsystem> _displays = new List<XRDisplaySubsystem>();
        HalloweenGestureState _gestures;
        Transform _pool;
        Vector3 _steadyPosition;
        Quaternion _steadyRotation;
        float _steadySince, _completedAt, _nextHint, _nextWave;
        bool _hasSteadyPose, _engaged, _simulation, _paused;
        public Stage CurrentStage { get; private set; }
        public int RemainingGhosts { get; private set; }
        public bool IsEngaged => _engaged;
        public bool FlameLit => _candle != null && _candle.IsLit;

        void Awake()
        {
            _gestures = new HalloweenGestureState(Mathf.Clamp(_blowThreshold, 0.01f, 1));
            _pool = new GameObject("Ghosts (runtime)").transform;
            _pool.SetParent(transform, false);
        }

        void OnEnable() => ResetStation();

        void Update()
        {
            Transform head = FestivalRuntime.Head;
            MicrophoneInput mic = FestivalRuntime.Microphone;
            _gestures.ApplyWave(WaveSettingsInUse);
            float now = Time.unscaledTime;
            bool usable = head != null && Application.isFocused && !_paused;
            _simulation = false;
#if UNITY_EDITOR
            SubsystemManager.GetSubsystems(_displays);
            bool realDisplay = false;
            foreach (XRDisplaySubsystem display in _displays) realDisplay |= display.running;
            _simulation = _desktopSimulation && !realDisplay && Keyboard.current != null;
#endif
            bool aimed = usable && InView(head, _candleTarget, _blowDistance, 35);
            if (aimed)
            {
                if (!_hasSteadyPose || Vector3.Distance(head.position, _steadyPosition) > 0.04f
                    || Quaternion.Angle(head.rotation, _steadyRotation) > 8)
                {
                    _steadyPosition = head.position; _steadyRotation = head.rotation;
                    _steadySince = now; _hasSteadyPose = true;
                }
            }
            else _hasSteadyPose = false;
            bool steady = aimed && _hasSteadyPose && now - _steadySince >= 0.15f;
            float level = mic != null && mic.isActiveAndEnabled && mic.IsRunning ? mic.Level : 0;
#if UNITY_EDITOR
            if (_simulation && Keyboard.current.bKey.isPressed) level = 0.6f;
#endif
            if (CurrentStage == Stage.Candle && _gestures.Blow(now, level, steady)) Summon();
            _engaged = usable && CurrentStage == Stage.Ghosts && InView(head, _ghostCenter, 1.8f, 75);
            if (_locomotion != null) _locomotion.SetInteractionBlocked(this, _engaged);
            if (CurrentStage == Stage.Ghosts)
            {
                bool left = SampleHand(head, Handedness.Left, now);
                bool right = SampleHand(head, Handedness.Right, now);
                if ((left || right) && now >= _nextWave) Disperse(now);
            }
            if (!usable) _gestures.Reset();
            AnimateGhosts(head, now);
            if (CurrentStage == Stage.Complete && now - _completedAt >= _resetSeconds) ResetStation();
            if (now >= _nextHint)
            {
                _nextHint = now + 0.15f;
                UpdateHint(mic, aimed, steady);
            }
        }

        // 横向位置、举高、手张开用框架的 WaveSample（和切换节日的挥手同一套）；朝前、离幽灵群近是万圣台自己的条件
        bool SampleHand(Transform head, Handedness hand, float now)
        {
            HandTracking hands = FestivalRuntime.Hands;
            WaveSettings settings = WaveSettingsInUse;
            bool eligible = false;
            float lateral = 0;
            if (_engaged && hands != null && hands.isActiveAndEnabled
                && hands.TryGetJointPose(hand, XRHandJointID.Palm, out Pose palm)
                && hands.TryGetJointPose(hand, XRHandJointID.IndexTip, out Pose index)
                && hands.TryGetJointPose(hand, XRHandJointID.MiddleTip, out Pose middle))
            {
                Vector3 offset = palm.position - head.position;
                System.Numerics.Vector3 headPosition = ToNumerics(head.position);
                System.Numerics.Vector3 palmPosition = ToNumerics(palm.position);
                bool hasLateral = WaveSample.TryLateral(headPosition, ToNumerics(head.rotation), palmPosition, out lateral);
                eligible = hasLateral
                    && WaveSample.IsRaised(headPosition, palmPosition, settings.MaxDropBelowHead)
                    && WaveSample.IsOpen(palmPosition, ToNumerics(index.position), ToNumerics(middle.position), settings.OpenHandDistance)
                    && Vector3.Dot(offset, head.forward) > 0.05f
                    && offset.sqrMagnitude < 1.2f * 1.2f
                    && Vector3.Distance(palm.position, _ghostCenter.position) < 1.25f;
            }
#if UNITY_EDITOR
            if (_simulation && hand == Handedness.Right && Keyboard.current.gKey.isPressed)
            {
                eligible = _engaged;
                lateral = Mathf.Sin(now * Mathf.PI * 4) * 0.16f;
            }
#endif
            return _gestures.Wave(now, hand == Handedness.Left, eligible, lateral);
        }

        WaveSettings WaveSettingsInUse
        {
            get
            {
                if (_waveSettings != null)
                {
                    return _waveSettings;
                }

                if (s_defaultWave == null)
                {
                    s_defaultWave = ScriptableObject.CreateInstance<WaveSettings>();
                    s_defaultWave.hideFlags = HideFlags.HideAndDontSave;
                }

                return s_defaultWave;
            }
        }

        static System.Numerics.Vector3 ToNumerics(Vector3 value)
        {
            return new System.Numerics.Vector3(value.x, value.y, value.z);
        }

        static System.Numerics.Quaternion ToNumerics(Quaternion value)
        {
            return new System.Numerics.Quaternion(value.x, value.y, value.z, value.w);
        }

        static bool InView(Transform head, Transform target, float distance, float angle)
        {
            if (head == null || target == null) return false;
            Vector3 offset = target.position - head.position;
            return offset.sqrMagnitude <= distance * distance && Vector3.Angle(head.forward, offset) <= angle;
        }

        void Summon()
        {
            if (_spirits == null || _spirits.Length != Homes.Length || !_candle || !_ghostCenter)
            {
                // 配错时吹灭蜡烛也不会出幽灵，记一次错误，免得以为是吹气没认出
                if (!_reportedBadSpirits)
                {
                    _reportedBadSpirits = true;
                    Debug.LogError("[HalloweenStation] 要配 " + Homes.Length + " 只幽灵、蜡烛和幽灵群中心，现在幽灵 "
                        + (_spirits == null ? 0 : _spirits.Length) + " 只", this);
                }

                return;
            }
            _candle.Extinguish();
            if (_musicToStop != null) _musicToStop.Stop();
            if (_burnSound != null) _burnSound.Stop();
            // 六只幽灵共用一次出场声，和第一只从烛芯冒出的时刻对齐。
            if (_appearanceSound != null) _appearanceSound.PlayDelayed(FirstGhostDelay);
            _gestures.Reset();
            CurrentStage = Stage.Ghosts;
            RemainingGhosts = _spirits.Length;
            float now = Time.unscaledTime;
            _nextWave = now + 0.97f;
            for (int i = 0; i < RemainingGhosts; i++)
            {
                var model = Instantiate(_spirits[i], _pool);
                model.transform.localScale = Vector3.zero;
                _ghosts.Add(new Ghost {
                    Model = model, Home = _ghostCenter.localPosition + Homes[i],
                    Born = now + FirstGhostDelay + i * 0.064f, Size = i == 3 ? 0.194f : i == 5 ? 0.18f : 0.202f
                });
            }
        }

        void Disperse(float now)
        {
            if (_musicToStop != null) _musicToStop.Stop();
            int count = Mathf.Max(1, _ghostsPerWave);
            foreach (Ghost ghost in _ghosts)
            {
                if (ghost.DismissedAt >= 0 || count <= 0) continue;
                ghost.DismissedAt = now; count--; RemainingGhosts--;
            }
            _nextWave = now + 0.8f;
            if (RemainingGhosts > 0) return;
            CurrentStage = Stage.Complete; _completedAt = now; _engaged = false;
            if (_locomotion != null) _locomotion.SetInteractionBlocked(this, false);
        }

        void AnimateGhosts(Transform head, float now)
        {
            for (int i = 0; i < _ghosts.Count; i++)
            {
                Ghost ghost = _ghosts[i];
                var model = ghost.Model;
                if (model == null || !model.gameObject.activeSelf) continue;
                float age = now - ghost.Born;
                if (age < 0) continue;
                float gone = ghost.DismissedAt < 0 ? 0 : Mathf.Clamp01((now - ghost.DismissedAt) / 0.91f);
                if (gone >= 1) { model.gameObject.SetActive(false); continue; }

                float sign = i == 5 || ghost.Home.x >= _ghostCenter.localPosition.x ? 1 : -1;
                float p = age * (2.2f + 0.18f*i) + 1.95f*i;
                Vector3 drift = new Vector3(0.022f*Mathf.Sin(p*0.61f),
                    0.024f*Mathf.Sin(p) + 0.009f*Mathf.Cos(p*0.61f), 0.025f*Mathf.Cos(p*0.78f));
                float t = Mathf.Clamp01(age / 0.64f);
                float grow = Mathf.SmoothStep(0,1,t);
                Vector3 position = Vector3.Lerp(_candleTarget.localPosition, ghost.Home + drift, grow);
                position.y += 0.077f * Mathf.Sin(t*Mathf.PI);
                position.x += sign*0.065f * Mathf.Sin(t*Mathf.PI);

                // A brief recoil, then a curling lift. The hem dissolves first.
                float lift = gone * gone;
                position += new Vector3(sign * (0.44f*gone*gone*(3-2*gone) - 0.026f*Mathf.Sin(2*Mathf.PI*gone)),
                    0.32f*lift + 0.04f*gone, 0.14f*gone - 0.06f*Mathf.Sin(2*Mathf.PI*gone));
                Transform root = model.transform;
                root.localPosition = position;
                float breath = 0.03f*Mathf.Sin(p*1.3f);
                float size = ghost.Size * (grow + 0.12f*Mathf.Sin(Mathf.PI*grow)) * (1-0.54f*lift);
                root.localScale = new Vector3(1-breath-0.34f*lift,1+breath+0.22f*gone,1-breath) * size;
                model.Pose(age, gone);
                if (head != null)
                {
                    Vector3 gaze = transform.InverseTransformDirection(root.position-head.position);
                    float yaw = Mathf.Clamp(Mathf.Atan2(gaze.x, Mathf.Max(gaze.z,0.1f))*Mathf.Rad2Deg, -42,42);
                    float pitch = Mathf.Clamp(-Mathf.Atan2(gaze.y, Mathf.Max(gaze.magnitude,0.1f))*Mathf.Rad2Deg,-18,24);
                    root.localRotation = Quaternion.Euler(pitch,yaw,0) * root.localRotation;
                }
            }
        }

        public void ResetStation()
        {
            foreach (Ghost ghost in _ghosts) if (ghost.Model != null) Destroy(ghost.Model.gameObject);
            _ghosts.Clear(); RemainingGhosts = 0; CurrentStage = Stage.Candle;
            _engaged = false; _hasSteadyPose = false; _nextHint = 0;
            _gestures?.Reset();
            if (_appearanceSound != null) _appearanceSound.Stop();
            if (_candle != null) _candle.Relight();
            if (_burnSound != null)
            {
                if (!isActiveAndEnabled || !FlameLit) _burnSound.Stop();
                else if (!_burnSound.isPlaying) _burnSound.Play();
            }
            if (_locomotion != null) _locomotion.SetInteractionBlocked(this, false);
        }

        void UpdateHint(MicrophoneInput mic, bool aimed, bool steady)
        {
            if (_hint == null) return;
            string message;
            if (CurrentStage == Stage.Complete) message = "幽灵已全部驱散！几秒后蜡烛重新点亮";
            else if (CurrentStage == Stage.Ghosts)
            {
                HandTracking hands = FestivalRuntime.Hands;
                bool tracked = hands != null && hands.isActiveAndEnabled
                    && (hands.IsTracked(Handedness.Left) || hands.IsTracked(Handedness.Right));
                message = "幽灵剩余 " + RemainingGhosts + " / " + _spirits.Length
                    + (!_engaged ? "\n靠近并看向幽灵群" : !tracked && !_simulation ? "\n手部追踪丢失，请把手放回头显可见范围"
                    : "\n张开任意一只手，左右来回挥动 · 每次驱散两个");
                if (_engaged) message += "\n驱散时暂停手势移动；转头看别处即可恢复";
            }
            else
            {
                message = "万圣节 · 吹灭蜡烛，召唤幽灵";
                message += !aimed ? "\n走近台子，看向烛火（1.1 米内）"
                    : !steady ? "\n头部稍微保持稳定" : "\n对着麦克风持续吹气约半秒";
                message += mic == null || !mic.isActiveAndEnabled || !mic.IsRunning ? "\n麦克风未就绪，请检查输入设备和权限"
                    : "\n" + mic.DeviceName + " · 电平 " + mic.Level.ToString("F3") + " / " + _blowThreshold.ToString("F2");
            }
            if (_simulation) message += "\n电脑模拟：靠近看向目标，按住 B 吹气 / G 来回挥手";
            _hint.Show(message);
        }

        void OnApplicationPause(bool paused) { _paused = paused; if (paused) Suspend(); }
        void OnApplicationFocus(bool focused) { if (!focused) Suspend(); }
        void Suspend()
        {
            _engaged = false; _hasSteadyPose = false; _gestures?.Reset();
            if (_locomotion != null) _locomotion.SetInteractionBlocked(this, false);
        }
        void OnDisable() { ResetStation(); }
    }
}
