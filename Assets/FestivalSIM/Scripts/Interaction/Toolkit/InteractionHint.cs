using Unity.Profiling;
using UnityEngine;
using UnityEngine.UI;

namespace FestivalSIM.Interaction.Toolkit
{
    /// <summary>
    /// 世界空间的提示文字：挂在世界空间画布上，显示、隐藏（开关画布），可选始终水平转向人
    /// 中文用内置字体借系统字体显示
    /// </summary>
    [RequireComponent(typeof(Canvas))]
    public sealed class InteractionHint : MonoBehaviour
    {
        static readonly ProfilerMarker LateUpdateMarker = new ProfilerMarker("FestivalSIM.InteractionHint.LateUpdate");

        [SerializeField]
        Text _text;

        [SerializeField, Tooltip("一开始就显示（显示文字里原有的内容）")]
        bool _visibleOnStart = true;

        [SerializeField, Tooltip("始终水平转向人，从哪边都读得到")]
        bool _faceHead = true;

        Canvas _canvas;

        public bool IsVisible => _canvas != null && _canvas.enabled;

        public string Message => _text != null ? _text.text : null;

        void Awake()
        {
            _canvas = GetComponent<Canvas>();
            _canvas.enabled = _visibleOnStart;
        }

        /// <summary>
        /// 显示提示；message 为 null 时保留原来的文字
        /// </summary>
        public void Show(string message)
        {
            if (_text != null && message != null)
            {
                _text.text = message;
            }

            if (_canvas != null)
            {
                _canvas.enabled = true;
            }
        }

        public void Hide()
        {
            if (_canvas != null)
            {
                _canvas.enabled = false;
            }
        }

        void LateUpdate()
        {
            using (LateUpdateMarker.Auto())
            {
                Transform head = InteractionSources.Head;
                if (!_faceHead || !IsVisible || head == null)
                {
                    return;
                }

                // 世界空间画布从背面看是反的：让画布的正前方背对人
                Vector3 away = transform.position - head.position;
                away.y = 0f;
                if (away.sqrMagnitude > 1e-6f)
                {
                    transform.rotation = Quaternion.LookRotation(away, Vector3.up);
                }
            }
        }
    }
}
