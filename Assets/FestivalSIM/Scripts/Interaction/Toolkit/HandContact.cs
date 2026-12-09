using UnityEngine;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Interaction.Toolkit
{
    /// <summary>
    /// 挂在手的触发碰撞体上，标明是哪只手的哪个部位；由 HandColliders 建出来
    /// 节日物体在 OnTriggerEnter 里用 other.TryGetComponent(out HandContact contact) 认出是手碰到了它
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HandContact : MonoBehaviour
    {
        [SerializeField]
        Handedness _hand;

        [SerializeField]
        HandPart _part;

        public Handedness Hand => _hand;

        public HandPart Part => _part;

        internal void Configure(Handedness hand, HandPart part)
        {
            _hand = hand;
            _part = part;
        }
    }
}
