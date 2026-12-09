using System.Collections;
using FestivalSIM.Interaction.Toolkit;
using UnityEngine;

namespace FestivalSIM.InteractionCheck
{
    /// <summary>
    /// 检查场景用：BlowDetector 报"开始吹"时蜡烛的火焰熄灭，几秒后重新点亮，方便反复试
    /// </summary>
    public sealed class BlowOutCheck : MonoBehaviour
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [SerializeField]
        BlowDetector _detector;

        [SerializeField]
        GameObject _flame;

        [SerializeField]
        Color _flameColor = new Color(1f, 0.55f, 0.1f, 1f);

        [SerializeField, Tooltip("熄灭后多久重新点亮（秒）")]
        float _relightSeconds = 3f;

        Coroutine _relight;

        public bool IsLit => _flame != null && _flame.activeSelf;

        void Awake()
        {
            // 火焰用默认材质，颜色经 MaterialPropertyBlock 给，不另建材质资产
            if (_flame != null && _flame.TryGetComponent(out Renderer flameRenderer))
            {
                MaterialPropertyBlock block = new MaterialPropertyBlock();
                block.SetColor(BaseColorId, _flameColor);
                flameRenderer.SetPropertyBlock(block);
            }
        }

        void OnEnable()
        {
            if (_detector != null)
            {
                _detector.BlowStarted += OnBlowStarted;
            }
        }

        void OnDisable()
        {
            if (_detector != null)
            {
                _detector.BlowStarted -= OnBlowStarted;
            }
        }

        void OnBlowStarted(BlowDetector detector)
        {
            if (!IsLit)
            {
                return;
            }

            _flame.SetActive(false);
            if (_relight != null)
            {
                StopCoroutine(_relight);
            }

            _relight = StartCoroutine(Relight());
        }

        IEnumerator Relight()
        {
            yield return new WaitForSeconds(_relightSeconds);
            _flame.SetActive(true);
            _relight = null;
        }
    }
}
