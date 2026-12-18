using FestivalSIM.Flow;
using UnityEngine;
using UnityEngine.Rendering;

namespace FestivalSIM.Halloween
{
    [DisallowMultipleComponent]
    public sealed class HoneyCandle : MonoBehaviour
    {
        [SerializeField] Animation _flicker;
        [SerializeField] Transform _inner, _outer;
        [SerializeField] Light _glow;
        [SerializeField] Shader _smokeShader;

        readonly Vector3[] _plume = new Vector3[36];
        LineRenderer _smoke;
        Material _mist;
        Quaternion _innerRotation, _outerRotation;
        Vector3 _innerSize, _outerSize, _wind, _axis;
        float _intensity, _blownAt;
        public bool IsLit { get; private set; } = true;
        public bool SmokeVisible => _smoke != null && _smoke.enabled;

        void Awake()
        {
            var plume = new GameObject("Wick smoke");
            plume.transform.SetParent(transform, false);
            _smoke = plume.AddComponent<LineRenderer>();
            _smoke.enabled = false;
            _smoke.useWorldSpace = true;
            _smoke.positionCount = _plume.Length;
            _smoke.widthCurve = AnimationCurve.Linear(0, 0.012f, 1, 0.093f);
            _smoke.shadowCastingMode = ShadowCastingMode.Off;
            _smoke.receiveShadows = false;
            _mist = new Material(_smokeShader);
            _smoke.sharedMaterial = _mist;
        }

        void OnEnable() => Relight();

        public void Relight()
        {
            IsLit = true;
            if (_smoke != null) _smoke.enabled = false;
            _inner.gameObject.SetActive(true);
            _outer.gameObject.SetActive(true);
            _glow.enabled = true;
            if (_flicker.isActiveAndEnabled && !_flicker.isPlaying)
            {
                _flicker.Play();
                _flicker.Sample();
            }
        }

        public void Extinguish()
        {
            if (!IsLit) return;
            IsLit = false;
            _blownAt = Time.unscaledTime;
            // 从预制体当前的摇曳姿态接管双层火苗，绕烛芯朝远离玩家的一侧弯折。
            _innerRotation = _inner.localRotation;
            _outerRotation = _outer.localRotation;
            _innerSize = _inner.localScale;
            _outerSize = _outer.localScale;
            _intensity = _glow.intensity;
            _flicker.Stop();
            Transform head = FestivalRuntime.Head;
            Vector3 breath = head != null ? _outer.position - head.position : transform.forward;
            _wind = Vector3.ProjectOnPlane(breath, Vector3.up).normalized;
            if (_wind.sqrMagnitude < 0.01f) _wind = transform.forward;
            _axis = Vector3.Cross(Vector3.up, transform.InverseTransformDirection(_wind)).normalized;
        }

        void LateUpdate()
        {
            if (IsLit) return;
            float age = Time.unscaledTime - _blownAt;
            if (_outer.gameObject.activeSelf)
            {
                float t = Mathf.Clamp01(age / 0.32f);
                Quaternion bend = Quaternion.AngleAxis(Mathf.SmoothStep(0, 64, t * 1.8f), _axis);
                _outer.localRotation = bend * _outerRotation;
                _inner.localRotation = bend * _innerRotation;
                float size = 1f - Mathf.SmoothStep(0, 1, t);
                float stretch = 1f + 0.35f * Mathf.Sin(t * Mathf.PI);
                _outer.localScale = Vector3.Scale(_outerSize, new Vector3(size, size * stretch, size));
                _inner.localScale = _innerSize * (1f - Mathf.SmoothStep(0, 1, t * 1.25f));
                _glow.intensity = _intensity * size * size;
                if (t >= 1f)
                {
                    _inner.gameObject.SetActive(false);
                    _outer.gameObject.SetActive(false);
                    _glow.enabled = false;
                }
            }
            float smokeAge = age - 0.23f;
            bool visible = smokeAge >= 0 && smokeAge < 2.65f;
            if (visible != _smoke.enabled) _smoke.enabled = visible;
            if (!visible) return;

            // 烟柱先被吹偏，随后上升。沿高度错开波相，让弯曲随气流向上传递。
            Vector3 side = Vector3.Cross(Vector3.up, _wind);
            Vector3 wick = _outer.position;
            for (int i = 0; i < _plume.Length; i++)
            {
                float h = i / (float)(_plume.Length - 1);
                float phase = h * 10.3f - smokeAge * 4.3f;
                float curl = 0.035f * Mathf.Sin(phase) + 0.009f * Mathf.Sin(phase * 2.15f);
                float drift = 0.09f * Mathf.Exp(-smokeAge * 1.6f) + 0.027f * Mathf.Cos(phase * 0.81f);
                _plume[i] = wick + h * (Vector3.up * 0.26f + side * curl + _wind * drift);
            }
            _smoke.SetPositions(_plume);
            _mist.SetFloat("_Age", smokeAge);
        }

        void OnDisable()
        {
            if (_smoke != null) _smoke.enabled = false;
        }

        void OnDestroy()
        {
            if (_mist != null) Destroy(_mist);
        }
    }
}
