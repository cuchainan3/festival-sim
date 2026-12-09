using FestivalSIM.Interaction.Toolkit;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace FestivalSIM.InteractionCheck
{
    /// <summary>
    /// 检查场景用：方块被手（HandColliders 建的碰撞体）碰到时变色，提示文字写出是哪只手的哪个部位；手都离开后恢复、收起提示
    /// 也是"怎样认出手碰到了自己"的写法示范
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public sealed class TouchColorCheck : MonoBehaviour
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [SerializeField]
        Color _touchedColor = new Color(0.3f, 0.85f, 0.4f, 1f);

        [SerializeField, Tooltip("碰到时显示是哪只手的哪个部位")]
        InteractionHint _hint;

        Renderer _renderer;
        MaterialPropertyBlock _block;
        int _touching;

        public bool IsTouched => _touching > 0;

        void Awake()
        {
            _renderer = GetComponent<Renderer>();
            _block = new MaterialPropertyBlock();
            _block.SetColor(BaseColorId, _touchedColor);
        }

        void OnTriggerEnter(Collider other)
        {
            if (!other.TryGetComponent(out HandContact contact))
            {
                return;
            }

            _touching++;
            if (_renderer != null)
            {
                _renderer.SetPropertyBlock(_block);
            }

            if (_hint != null)
            {
                _hint.Show("碰到了：" + Describe(contact));
            }
        }

        void OnTriggerExit(Collider other)
        {
            if (!other.TryGetComponent(out HandContact _))
            {
                return;
            }

            _touching = Mathf.Max(0, _touching - 1);
            if (_touching > 0)
            {
                return;
            }

            if (_renderer != null)
            {
                _renderer.SetPropertyBlock(null);
            }

            if (_hint != null)
            {
                _hint.Hide();
            }
        }

        static string Describe(HandContact contact)
        {
            string hand = contact.Hand == Handedness.Left ? "左手" : "右手";
            return hand + PartName(contact.Part);
        }

        static string PartName(HandPart part)
        {
            switch (part)
            {
                case HandPart.ThumbTip:
                    return "拇指尖";
                case HandPart.IndexTip:
                    return "食指尖";
                case HandPart.MiddleTip:
                    return "中指尖";
                case HandPart.RingTip:
                    return "无名指尖";
                case HandPart.LittleTip:
                    return "小指尖";
                default:
                    return "手掌";
            }
        }
    }
}
