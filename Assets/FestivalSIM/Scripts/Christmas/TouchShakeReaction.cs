using System.Collections.Generic;
using FestivalSIM.Interaction.Toolkit;
using UnityEngine;

namespace FestivalSIM.Christmas
{
    /// <summary>接触时保持铃口绕挂点轻摆，最后一个接触点离开后自然衰减。触发区保持静止。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider))]
    public sealed class TouchShakeReaction : MonoBehaviour
    {
        public const string IdleMessage = "伸手触碰铃铛 / TOUCH THE BELL\n指尖或手掌碰到后摇响";
        public const string TouchMessage = "铃铛响了！ / BELL RINGING\n移开手后音乐继续播放";

        [SerializeField, Tooltip("模型原点为挂绳顶端，局部 -Y 指向铃口")] Transform _visual;
        [SerializeField] InteractionHint _hint;
        [SerializeField, Range(1, 10)] float _swingDegrees = 6f;
        [SerializeField, Min(0.1f)] float _frequency = 1.55f;
        [SerializeField, Min(0.1f)] float _damping = 2.8f;
        [SerializeField] AudioSource _audioSource;
        [SerializeField] AudioSource _backgroundMusic;

        readonly List<Collider> _contacts = new List<Collider>(12);
        BoxCollider _trigger;
        Quaternion _restRotation;
        // 原始轻推经过阻尼后，首个峰值约为初始振幅的 66%。
        const float HeldStrength = 0.66f;
        float _phase, _strength;
        public bool IsTouched => _contacts.Count > 0;
        public bool IsShaking { get; private set; }
        public int ContactCount => _contacts.Count;
        public int SoundPlayCount { get; private set; }

        void Awake()
        {
            if (_visual == null || _visual == transform || !_visual.IsChildOf(transform))
            {
                Debug.LogError("[TouchShakeReaction] 请指定独立的视觉子物体。", this);
                enabled = false;
                return;
            }
            _trigger = GetComponent<BoxCollider>();
            _trigger.isTrigger = true;
            _restRotation = _visual.localRotation;
        }

        void OnTriggerEnter(Collider other) => RegisterContact(other);
        // 停用后在重叠位置重新启用，也能恢复接触。
        void OnTriggerStay(Collider other) => RegisterContact(other);
        void OnTriggerExit(Collider other)
        {
            if (_contacts.Remove(other) && !IsTouched) EndContact();
        }

        void EndContact()
        {
            if (_audioSource != null) _audioSource.Stop();
            if (_hint != null) _hint.Show(IdleMessage);
        }

        void RegisterContact(Collider other)
        {
            if (!isActiveAndEnabled || _contacts.Contains(other)) return;
            if (!other.TryGetComponent(out HandContact hand) || !hand.isActiveAndEnabled) return;
            if (_contacts.Count == 0)
            {
                // 静止时从触碰的一侧向对侧摆，余摆中再次触碰则延续当前相位。
                if (!IsShaking)
                {
                    float offset = transform.InverseTransformPoint(other.bounds.center).x - _trigger.center.x;
                    _phase = offset > 0f ? Mathf.PI : 0f;
                    _strength = 1f;
                    IsShaking = true;
                }
                if (_hint != null) _hint.Show(TouchMessage);
                // 其它节日停止音乐后，下次触碰可重播。连续触碰不打断播放进度。
                if (_backgroundMusic != null && _backgroundMusic.clip != null && !_backgroundMusic.isPlaying)
                    _backgroundMusic.Play();
                if (_audioSource != null && _audioSource.clip != null)
                {
                    // 跳过铃声素材开头约 45 ms 的静音，让短促触碰也能听见。
                    _audioSource.time = 0.045f;
                    _audioSource.Play();
                    SoundPlayCount++;
                }
            }
            _contacts.Add(other);
        }

        void Update()
        {
            // Collider 被禁用/销毁可能没有 Exit；不要永远保持触碰状态。
            bool wasTouched = IsTouched;
            for (int i = _contacts.Count - 1; i >= 0; i--)
            {
                Collider other = _contacts[i];
                if (!_trigger.enabled || !other || !other.enabled || !other.gameObject.activeInHierarchy
                    || !other.TryGetComponent(out HandContact hand) || !hand.isActiveAndEnabled)
                    _contacts.RemoveAt(i);
            }
            if (wasTouched && !IsTouched) EndContact();
            if (!IsShaking) return;

            // 保留轻碰的第一下。持续接触时维持摆幅，重新碰到时平滑恢复。
            float dt = Time.deltaTime;
            if (IsTouched)
                _strength = Mathf.MoveTowards(_strength, HeldStrength, 2f * _frequency * dt);
            else
                _strength *= Mathf.Exp(-_damping * dt);
            if (!IsTouched && _strength < 0.02f)
            {
                StopSwing();
                return;
            }
            _phase = Mathf.Repeat(_phase + 2f * Mathf.PI * _frequency * dt, 2f * Mathf.PI);
            float angle = _swingDegrees * _strength * Mathf.Sin(_phase);
            _visual.localRotation = _restRotation * Quaternion.AngleAxis(angle, Vector3.forward);
        }

        void StopSwing()
        {
            if (!IsShaking) return;
            IsShaking = false;
            _strength = 0f;
            if (_visual != null) _visual.localRotation = _restRotation;
        }

        void OnDisable()
        {
            if (IsTouched) EndContact();
            _contacts.Clear();
            StopSwing();
        }
    }
}
