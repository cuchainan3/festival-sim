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
        [SerializeField] Rigidbody _match;
        [SerializeField] Renderer _head, _fuse;
        [SerializeField] Transform _flame;
        [SerializeField] GameObject _matchFire, _fuseFire;
        [SerializeField] Material _litMaterial;
        [SerializeField, Min(0.01f)] float _pickupRadius = 0.08f;
        [SerializeField, Min(0.01f)] float _contactRadius = 0.055f;
        [SerializeField, Min(0)] float _trackingGrace = 0.12f;
        [SerializeField, Min(0)] float _retrySeconds = 0.65f;
        [SerializeField, Min(0)] float _completeSeconds = 4f;

        public Stage CurrentStage { get; private set; }
        public Transform Grip => _match.transform;
        public Transform MatchHead => _head.transform;
        public Transform Flame => _flame;
        public Transform Fuse => _fuse.transform;

        public const string Instructions = "春节  ·  点鞭炮\n用拇指和食指捏起中间的火柴";
        PinchDetector _owner;
        Material _headColor, _fuseColor;
        Vector3 _restPosition;
        Quaternion _restRotation;
        float _resetAt, _lastTracked;
        bool _leftReady, _rightReady;

        void Awake()
        {
            _restPosition = Grip.localPosition;
            _restRotation = Grip.localRotation;
            _headColor = _head.sharedMaterial;
            _fuseColor = _fuse.sharedMaterial;
        }

        void OnEnable() => Restock();

        void Restock()
        {
            _match.isKinematic = true;
            _match.detectCollisions = false;
            Grip.SetLocalPositionAndRotation(_restPosition, _restRotation);
            Grip.gameObject.SetActive(true);
            _owner = null;
            _leftReady = _rightReady = false;
            CurrentStage = Stage.Ready;
            _head.sharedMaterial = _headColor;
            _fuse.sharedMaterial = _fuseColor;
            _matchFire.SetActive(false);
            _fuseFire.SetActive(false);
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
            if (!Application.isFocused) return;
            if (CurrentStage == Stage.Dropped || CurrentStage == Stage.Complete)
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
                _head.sharedMaterial = _litMaterial;
                _matchFire.SetActive(true);
                ShowHint("火柴已点燃  ·  继续捏住\n用火柴头碰右边鞭炮顶端的引信");
            }
            else if (CurrentStage == Stage.Lit && Touches(Fuse))
            {
                CurrentStage = Stage.Complete;
                _owner = null;
                Grip.gameObject.SetActive(false);
                _fuse.sharedMaterial = _litMaterial;
                _fuseFire.SetActive(true);
                ShowHint("鞭炮已点燃！\n可以松手了，稍后再试一次");
                _resetAt = Time.time + _completeSeconds;
                BlockLocomotion(false);
            }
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
            _head.sharedMaterial = _headColor;
            _matchFire.SetActive(false);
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
            BlockLocomotion(false);
            _owner = null;
        }
    }
}
