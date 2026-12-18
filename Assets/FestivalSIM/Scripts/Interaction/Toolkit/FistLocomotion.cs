using System.Collections.Generic;
using FestivalSIM.Interaction.Core;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Interaction.Toolkit
{
    /// <summary>挂在测试节日场景，运行时使用 Main 的 HandTracking/XR Origin；不改写头显相机位姿。</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    public sealed class FistLocomotion : MonoBehaviour
    {
        [SerializeField] HandTracking _hands;
        [Header("Movement")]
        [SerializeField, Min(0)] float _moveSpeed = 0.7f;
        [SerializeField, Min(0)] float _turnSpeed = 35f;
        [Header("Fist recognition")]
        [SerializeField, Min(0.1f)] float _closeRatio = 1.25f;
        [SerializeField, Min(0.1f)] float _openRatio = 1.65f;
        [SerializeField, Min(0)] float _confirmSeconds = 0.15f;
        [SerializeField, Min(0)] float _turnDeadZone = 0.045f;
        [SerializeField, Min(0.01f)] float _fullTurnDistance = 0.18f;
        [Header("Testing")]
        [SerializeField, Tooltip("仅 Editor 且没有真实 XR 显示时：F 前进，K 后退，J / L 原地转向。F8 切换到 XRI 模拟手。")]
        bool _desktopKeyboard = true;
        [SerializeField] bool _showStatus = true;

        readonly List<XRDisplaySubsystem> _displays = new List<XRDisplaySubsystem>();

        // 两只手分别计时、记录张手起点和左右轴，不能把两侧手腕的位置混用。
        sealed class HandInput
        {
            public readonly FistLocomotionState Gesture;
            public bool Tracked;
            public bool CapturedAxis;
            public Vector3 SteeringRight;

            public HandInput(FistLocomotion settings)
            {
                Gesture = new FistLocomotionState(settings._closeRatio, settings._openRatio,
                    settings._confirmSeconds, settings._turnDeadZone, settings._fullTurnDistance);
            }

            public void Reset()
            {
                Gesture.Reset();
                CapturedAxis = false;
                Tracked = false;
            }

            public void ReleaseSteering()
            {
                // 取消未接管的张手偏移，保留握拳确认进度。
                if (!CapturedAxis) return;
                CapturedAxis = false;
                Gesture.Reset();
            }
        }

        HandInput _left, _right;
        XROrigin _origin;
        CharacterController _body;
        Transform _head;
        bool _keyboardMode, _wasKeyboardMode, _bothOpen;
        float _verticalSpeed, _nextStatus;
        GameObject _hint;
        Text _hintText;
        string _status = "等待 VR 玩家加载…";

        public bool IsMovingBackward => _bothOpen && _left.Gesture.IsOpenHand && _right.Gesture.IsOpenHand;
        public bool IsMoving => IsMovingBackward || (_left != null && (_left.Gesture.IsFist || _right.Gesture.IsFist));
        public float TurnInput { get; private set; }
        public string Status => _status;
        readonly HashSet<UnityEngine.Object> _interactionBlocks = new HashSet<UnityEngine.Object>();
        public bool InteractionBlocked => _interactionBlocks.Count > 0;

        public void SetInteractionBlocked(UnityEngine.Object owner, bool blocked)
        {
            if (blocked)
            {
                if (owner != null && _interactionBlocks.Add(owner)) Stop();
            }
            else if (_interactionBlocks.Remove(owner)) Stop();
        }

        void OnEnable()
        {
            OnValidate();
            _left = new HandInput(this);
            _right = new HandInput(this);
        }

        void OnValidate()
        {
            _closeRatio = Mathf.Max(0.1f, _closeRatio);
            _openRatio = Mathf.Max(_closeRatio + 0.05f, _openRatio);
            _confirmSeconds = Mathf.Max(0, _confirmSeconds);
            _turnDeadZone = Mathf.Max(0, _turnDeadZone);
            _fullTurnDistance = Mathf.Max(_turnDeadZone + 0.01f, _fullTurnDistance);
            _moveSpeed = Mathf.Max(0, _moveSpeed);
            _turnSpeed = Mathf.Max(0, _turnSpeed);
        }

        void Update()
        {
            HandTracking source = InteractionSources.Resolve(_hands);
            XROrigin origin = source != null ? source.Origin : null;
            if (origin == null || origin.Camera == null) { Stop(); return; }
            if (_origin != origin)
            {
                Stop();
                _origin = origin;
                _head = origin.Camera.transform;
                _body = origin.GetComponent<CharacterController>();
                if (_showStatus) CreateHint();
            }

            _keyboardMode = false;
#if UNITY_EDITOR
            SubsystemManager.GetSubsystems(_displays);
            bool realDisplay = false;
            foreach (XRDisplaySubsystem display in _displays) realDisplay |= display.running;
            Keyboard keyboard = Keyboard.current;
            if (!realDisplay && keyboard != null && keyboard.f8Key.wasPressedThisFrame)
            {
                _desktopKeyboard = !_desktopKeyboard;
                Stop();
            }
            _keyboardMode = !realDisplay && _desktopKeyboard;
#endif
            if (_keyboardMode != _wasKeyboardMode) Stop();
            _wasKeyboardMode = _keyboardMode;
            _interactionBlocks.RemoveWhere(owner => owner == null);
            if (InteractionBlocked || !Application.isFocused || Time.deltaTime <= 0 || Time.deltaTime > 0.2f)
            {
                ResetInputs();
            }
#if UNITY_EDITOR
            else if (_keyboardMode)
            {
                _right.Tracked = keyboard != null;
                bool fist = keyboard != null && keyboard.fKey.isPressed;
                bool back = keyboard != null && keyboard.kKey.isPressed && !fist;
                _left.Tracked = _left.CapturedAxis = back;
                _left.Gesture.Update(back, 2.2f, 0, Time.deltaTime);
                _right.CapturedAxis = _right.Tracked && !fist;
                float horizontal = 0;
                if (_right.Gesture.IsOpenHand && keyboard != null && !fist && !back)
                    horizontal = ((keyboard.lKey.isPressed ? 1 : 0) - (keyboard.jKey.isPressed ? 1 : 0)) * _fullTurnDistance;
                _right.Gesture.Update(_right.Tracked, fist ? 0.8f : 2.2f, horizontal, Time.deltaTime);
                ResolveMotion();
            }
#endif
            else
            {
                ReadHand(source, Handedness.Left, _left);
                ReadHand(source, Handedness.Right, _right);
                ResolveMotion();
            }

            // Main 自带 CharacterController；缺失时停下并提示，避免穿透测试场景的桌子。
            if (_body != null && _body.enabled && Application.isFocused && Time.deltaTime <= 0.2f)
                MovePlayer(Time.deltaTime);
            else if (_body == null || !_body.enabled) Stop();
            if (Time.unscaledTime >= _nextStatus)
            {
                _nextStatus = Time.unscaledTime + 0.1f;
                UpdateStatus();
            }
        }

        void ReadHand(HandTracking source, Handedness side, HandInput input)
        {
            if (!FistGeometry.TryRead(source, side, out Vector3 wrist, out float extension, out float minimum))
            {
                input.Reset();
                return;
            }

            Vector3 relative = wrist - _head.position;
            if (!(relative.sqrMagnitude < 1.5f * 1.5f && Vector3.Dot(relative, _head.forward) > 0.05f))
            {
                input.Reset();
                return;
            }

            input.Tracked = true;
            // 在 XR Origin 的坐标系锁定张手时的左右轴，人工转向不会反过来改变输入。
            bool open = minimum >= _openRatio;
            if (open && !input.CapturedAxis)
                input.SteeringRight = _origin.transform.InverseTransformDirection(Vector3.ProjectOnPlane(_head.right, Vector3.up).normalized);
            input.CapturedAxis = open;
            float horizontal = open ? Vector3.Dot(_origin.transform.InverseTransformVector(relative), input.SteeringRight) : 0;
            input.Gesture.Update(true, extension, horizontal, Time.deltaTime, minimum);
        }

        void ResolveMotion()
        {
            // 双掌同时张开时立即取消转向，等两手各自通过确认后才后退。
            bool wasBothOpen = _bothOpen;
            _bothOpen = _left.CapturedAxis && _right.CapturedAxis;
            if (_bothOpen)
            {
                TurnInput = 0;
                return;
            }

            // 退出双掌姿势时，留下的手重新定中心，不沿用后退时的左右偏移。
            if (wasBothOpen || IsMoving)
            {
                _left.ReleaseSteering();
                _right.ReleaseSteering();
                TurnInput = 0;
                return;
            }

            TurnInput = _left.CapturedAxis ? _left.Gesture.Turn : _right.Gesture.Turn;
        }

        void MovePlayer(float dt)
        {
            _origin.RotateAroundCameraUsingOriginUp(TurnInput * _turnSpeed * dt);
            Vector3 localHead = _origin.transform.InverseTransformPoint(_head.position);
            _body.height = Mathf.Clamp(localHead.y, 0.6f, 2.3f);
            _body.center = new Vector3(localHead.x, _body.height / 2 + _body.skinWidth, localHead.z);
            _verticalSpeed = _body.isGrounded ? -1f : Mathf.Max(-10, _verticalSpeed + Physics.gravity.y * dt);
            Vector3 forward = Vector3.ProjectOnPlane(_head.forward, Vector3.up).normalized;
            float speed = IsMovingBackward ? -_moveSpeed : IsMoving ? _moveSpeed : 0;
            Vector3 motion = forward * speed + Vector3.up * _verticalSpeed;
            _body.Move(motion * dt);
        }

        void ResetInputs()
        {
            _left?.Reset();
            _right?.Reset();
            _bothOpen = false;
            TurnInput = 0;
        }

        void Stop() { ResetInputs(); _verticalSpeed = 0; }
        void OnApplicationFocus(bool focused) { if (!focused) Stop(); }
        void OnApplicationPause(bool paused) { if (paused) Stop(); }
        void OnDisable()
        {
            Stop();
            if (_hint != null) Destroy(_hint);
            _origin = null;
        }

        void UpdateStatus()
        {
            bool tracked = _left.Tracked || _right.Tracked;
            string action = !tracked ? "追踪丢失 · 已停止" : IsMovingBackward ? "双手张开 · 后退"
                : _bothOpen ? "双手张开 · 等待确认" : IsMoving ? "握拳前进"
                : TurnInput < -0.01f ? "张手 · 原地左转" : TurnInput > 0.01f ? "张手 · 原地右转"
                : (_left.Gesture.IsOpenHand || _right.Gesture.IsOpenHand) ? "张手 · 居中停止" : "已停止 · 等待手势确认";
            if (_body == null || !_body.enabled) action = "缺少启用的 CharacterController · 已停止";
            if (InteractionBlocked) action = "交互中 · 手势移动已暂停";
            bool left = _left.Gesture.IsFist || _left.Gesture.Turn != 0;
            bool right = _right.Gesture.IsFist || _right.Gesture.Turn != 0;
            string source = _keyboardMode ? "电脑模拟" : _bothOpen || (left && right) ? "双手控制"
                : left ? "左手控制" : right ? "右手控制"
                : _left.Tracked == _right.Tracked ? "双手追踪"
                : _left.Tracked ? "左手追踪" : "右手追踪";
            _status = source + "  |  " + action;
            string help = _keyboardMode ? "F 前进 · K 后退 · J/L 原地转向\n松开按键停止 · F8 切换 XRI 模拟手"
                : "握拳前进 · 单手张开左右移转向 · 双手张开后退";
            if (_hintText != null) _hintText.text = _status + "\n" + help;
        }

        void CreateHint()
        {
            if (_hint != null) Destroy(_hint);
            _hint = new GameObject("Fist locomotion status", typeof(RectTransform), typeof(Canvas));
            var rect = _hint.GetComponent<RectTransform>();
            rect.SetParent(_head, false);
            rect.localPosition = new Vector3(0, -0.24f, 0.8f);
            rect.localScale = Vector3.one * 0.0008f;
            rect.sizeDelta = new Vector2(760, 110);
            _hint.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var panel = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            panel.transform.SetParent(rect, false);
            Stretch(panel.GetComponent<RectTransform>());
            panel.GetComponent<Image>().color = new Color(0.02f, 0.04f, 0.07f, 0.8f);
            panel.GetComponent<Image>().raycastTarget = false;
            var label = new GameObject("Status", typeof(RectTransform), typeof(Text));
            label.transform.SetParent(rect, false);
            Stretch(label.GetComponent<RectTransform>());
            _hintText = label.GetComponent<Text>();
            _hintText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _hintText.fontSize = 25;
            _hintText.alignment = TextAnchor.MiddleCenter;
            _hintText.color = Color.white;
            _hintText.raycastTarget = false;
        }

        static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
        }
    }
}
