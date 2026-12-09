using FestivalSIM.Flow;
using FestivalSIM.Interaction;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Sample
{
    /// <summary>
    /// 示例：从 FestivalRuntime 读手在不在、麦克风电平，显示在节日里的状态牌上；也显示这个节日现在能不能切走
    /// 文字只在内容变化时重建，电平条只改缩放，每帧不分配内存
    /// </summary>
    public sealed class SampleStatusDisplay : MonoBehaviour
    {
        [SerializeField]
        Text _text;

        [SerializeField, Tooltip("麦克风电平条，横向缩放表示电平；轴心在左端")]
        RectTransform _levelBar;

        [SerializeField]
        FestivalScene _festival;

        [SerializeField, Tooltip("电平乘以它再显示（说话的均方根通常只有零点几）")]
        float _levelGain = 4f;

        bool _shown;
        bool _leftTracked;
        bool _rightTracked;
        bool _allowLeave;

        void Update()
        {
            // 主场景还没就绪时这些都是 null（例如节日场景被单独加载）
            HandTracking hands = FestivalRuntime.Hands;
            MicrophoneInput microphone = FestivalRuntime.Microphone;
            bool left = hands != null && hands.IsTracked(Handedness.Left);
            bool right = hands != null && hands.IsTracked(Handedness.Right);
            bool allowLeave = _festival == null || _festival.AllowLeave;
            float level = microphone != null ? microphone.Level : 0f;

            if (_levelBar != null)
            {
                _levelBar.localScale = new Vector3(Mathf.Clamp01(level * _levelGain), 1f, 1f);
            }

            if (_shown && left == _leftTracked && right == _rightTracked && allowLeave == _allowLeave)
            {
                return;
            }

            _shown = true;
            _leftTracked = left;
            _rightTracked = right;
            _allowLeave = allowLeave;
            if (_text != null)
            {
                _text.text = "左手 " + Mark(left) + "　右手 " + Mark(right)
                    + "\n" + (allowLeave ? "可以切走（PageDown）" : "暂时不让切走")
                    + "\n麦克风电平";
            }
        }

        static string Mark(bool tracked)
        {
            return tracked ? "在" : "不在";
        }
    }
}
