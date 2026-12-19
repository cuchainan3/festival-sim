using FestivalSIM.Interaction.Toolkit;
using UnityEngine;

namespace FestivalSIM.SpringFestival
{
    /// <summary>春节桌。只有拿起火柴的那只手能点火，且只检查火柴头。</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(50)]
    public sealed class SpringFestivalStation : MonoBehaviour
    {
        public enum Stage { Ready, Held, Lit, Dropped, Complete }

        [SerializeField] PinchDetector _left, _right;
        [SerializeField] FistLocomotion _locomotion;
        [SerializeField] InteractionHint _hint;
        [SerializeField] AudioSource _musicToStop;
        [SerializeField] AudioSource _burnSound, _crackerSound;
        [SerializeField] Rigidbody _match;
        [SerializeField] Transform _head, _fuse, _flame;
        [SerializeField] Animator _matchAnimator;
        [SerializeField, Tooltip("按从下到上的顺序播放")] Animator[] _crackerSections;
        [SerializeField, Min(0.01f)] float _pickupRadius = 0.08f;
        [SerializeField, Min(0.01f)] float _contactRadius = 0.055f;
        [SerializeField, Min(0)] float _trackingGrace = 0.12f;
        [SerializeField, Min(0)] float _retrySeconds = 0.65f;

        // 原片前 1.28 秒是引信，随后 24 枚每隔约 0.08 秒燃放。下一段从第一枚接上。
        const float FirstBurst = 1.28f;
        const float SectionDuration = 1.92f;
        const string BurstState = "Base Layer.鞭炮燃放";
        int _section;
        Transform _burstOrigin;
        bool _burstStarted;

        public Stage CurrentStage { get; private set; }
        public Transform Grip => _match.transform;
        public Transform MatchHead => _head;
        public Transform Flame => _flame;
        public Transform Fuse => _fuse;

        public const string Instructions = "春节  ·  点鞭炮\n用拇指和食指捏起中间的火柴";
        PinchDetector _owner;
        Vector3 _restPosition;
        Quaternion _restRotation;
        float _resetAt, _lastTracked;
        bool _leftReady, _rightReady;

        void Awake()
        {
            _restPosition = Grip.localPosition;
            _restRotation = Grip.localRotation;
        }

        void OnEnable()
        {
            Restock();
            if (_burnSound) _burnSound.Play();
        }

        void Restock()
        {
            if (_crackerSound) _crackerSound.Stop();
            _burstStarted = false;
            _match.isKinematic = true;
            _match.detectCollisions = false;
            Grip.SetLocalPositionAndRotation(_restPosition, _restRotation);
            Grip.gameObject.SetActive(true);
            _owner = null;
            _leftReady = _rightReady = false;
            CurrentStage = Stage.Ready;
            _matchAnimator.Play("Base Layer.火柴静置", 0, 0f);
            foreach (var section in _crackerSections)
                section.Play("Base Layer.挂鞭静置", 0, 0f);
            ShowHint(Instructions);
        }

        // 提示和握拳移动都是可选的，没接时不报空引用
        void ShowHint(string message)
        {
            if (_hint != null)
            {
                _hint.Show(message);
            }
        }

        void BlockLocomotion(bool blocked)
        {
            if (_locomotion != null)
            {
                _locomotion.SetInteractionBlocked(this, blocked);
            }
        }

        void Update()
        {
            if (CurrentStage == Stage.Complete)
            {
                AdvanceFirecrackers();
                return;
            }

            if (!Application.isFocused) return;
            if (CurrentStage == Stage.Dropped)
            {
                if (Time.time >= _resetAt) Restock();
                return;
            }

            if (CurrentStage == Stage.Ready)
            {
                bool near = false;
                // 接近时先张开两指，再在握柄旁捏合。一直捏着经过不会自动吸附。
                if (TryPickUp(_left, ref _leftReady, ref near) || TryPickUp(_right, ref _rightReady, ref near))
                {
                    CurrentStage = Stage.Held;
                    if (_musicToStop != null) _musicToStop.Stop();
                    ShowHint("已拿起火柴  ·  保持捏合\n让红色火柴头碰到左边的烛火");
                }
                BlockLocomotion(near);
                if (!_owner) return;
            }

            // 短暂遮挡时冻结火柴，不能用上次的坐标点火或由另一只手接管。
            if (!_owner.IsTracked)
            {
                if (Time.time - _lastTracked > _trackingGrace) Drop();
                return;
            }
            if (!_owner.IsPinching)
            {
                Drop();
                return;
            }

            _lastTracked = Time.time;
            Grip.position = _owner.PinchPosition;
            if (CurrentStage == Stage.Held && Touches(Flame))
            {
                CurrentStage = Stage.Lit;
                _matchAnimator.Play("Base Layer.火苗摇曳", 0, 0f);
                ShowHint("火柴已点燃  ·  继续捏住\n用火柴头碰右边挂鞭下方的引信");
            }
            else if (CurrentStage == Stage.Lit && Touches(Fuse))
            {
                CurrentStage = Stage.Complete;
                _owner = null;
                Grip.gameObject.SetActive(false);
                _section = 0;
                PlaySection(0f);
                ShowHint("鞭炮已点燃！\n可以松手了，稍后再试一次");
                BlockLocomotion(false);
            }
        }

        void PlaySection(float seconds)
        {
            var animator = _crackerSections[_section];
            animator.PlayInFixedTime(BurstState, 0, seconds);
            _burstOrigin = animator.transform.Find("燃放闪光");
        }

        void AdvanceFirecrackers()
        {
            var state = _crackerSections[_section].GetCurrentAnimatorStateInfo(0);
            if (!state.IsName(BurstState)) return;
            float seconds = state.normalizedTime * state.length;
            // 整串共用一段实录。跟随动画的闪光位置，换段时不重播，引信消失也不打断声音。
            if (_crackerSound)
            {
                if (_burstOrigin) _crackerSound.transform.position = _burstOrigin.position;
                if (!_burstStarted && seconds >= FirstBurst)
                {
                    _burstStarted = true;
                    _crackerSound.Play();
                }
            }
            if (_section == _crackerSections.Length - 1)
            {
                // 等最上方的火星和纸屑散尽再补货。
                if (state.normalizedTime >= 1f) Restock();
                return;
            }

            if (seconds < FirstBurst + SectionDuration) return;
            // 下段的纸屑继续飘落。保留跨帧的时间差，让下一段按原节奏接力。
            _section++;
            PlaySection(seconds - SectionDuration);
        }

        bool TryPickUp(PinchDetector hand, ref bool opened, ref bool near)
        {
            if (!hand.IsTracked)
            {
                opened = false;
                return false;
            }
            float distance = Vector3.Distance(hand.PinchPosition, Grip.position);
            bool inReach = distance < _pickupRadius * 2.25f;
            near |= inReach;
            if (!hand.IsPinching || !inReach)
            {
                opened = inReach;
                return false;
            }
            if (!opened || distance > _pickupRadius) return false;
            _owner = hand;
            return true;
        }

        bool Touches(Transform target) =>
            (MatchHead.position - target.position).sqrMagnitude <= _contactRadius * _contactRadius;

        void Drop()
        {
            CurrentStage = Stage.Dropped;
            _owner = null;
            _matchAnimator.Play("Base Layer.火柴静置", 0, 0f);
            _match.detectCollisions = true;
            _match.isKinematic = false;
            _resetAt = Time.time + _retrySeconds;
            ShowHint("火柴掉落\n请重新捏起一根火柴");
            BlockLocomotion(false);
        }

        void Interrupt()
        {
            if (_owner) Drop();
            _leftReady = _rightReady = false;
            BlockLocomotion(false);
        }

        void OnApplicationFocus(bool focused) { if (!focused) Interrupt(); }
        void OnApplicationPause(bool paused) { if (paused) Interrupt(); }
        void OnDisable()
        {
            if (_burnSound) _burnSound.Stop();
            if (_crackerSound) _crackerSound.Stop();
            BlockLocomotion(false);
            _owner = null;
        }
    }
}
