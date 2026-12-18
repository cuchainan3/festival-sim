using UnityEngine;

namespace FestivalSIM.Interaction.Toolkit
{
    /// <summary>Each spirit has its own gesture, tilt, timing and continuous cloth sleeves.</summary>
    public sealed class LittleSpirit : MonoBehaviour
    {
        [SerializeField, Range(0,5)] int _style;
        [SerializeField] SkinnedMeshRenderer _body;
        [SerializeField] MeshRenderer _aura;
        static readonly int Vanish = Shader.PropertyToID("_Vanish");
        MaterialPropertyBlock _fade;
        public int Style => _style;

        public void Pose(float time, float leaving)
        {
            float phase = time * (2.68f + _style * 0.22f) + 1.43f * _style;
            float beat = Mathf.Sin(phase), slow = Mathf.Sin(0.53f * phase);
            float flutter = Mathf.Sin(phase * 1.88f);
            float left, right, tip;
            switch (_style)
            {
                case 0: // exuberant, arms thrown up
                    left = right = -flutter; tip = 5*beat; break;
                case 1: // cuddle cheeks
                    left = -beat; right = beat; tip = -9 + 6*slow; break;
                case 2: // one-handed wave
                    left = -slow; right = -flutter; tip = 11 + 4*beat; break;
                case 3: // startled
                    left = -flutter; right = flutter; tip = -6 + 7*beat; break;
                case 4: // little pounce
                    left = -beat; right = beat; tip = 4*slow; break;
                default: // sleepy
                    left = -slow; right = -beat; tip = 13 + 8*slow; break;
            }
            // Relax both sleeves back into the cloth as the spirit drifts away.
            float lift = 50f * (1 - leaving);
            _body.SetBlendShapeWeight(2, lift * (1 + left));
            _body.SetBlendShapeWeight(3, lift * (1 + right));
            float cloth = phase * 1.34f + leaving * 3.1f;
            _body.SetBlendShapeWeight(0, 95f * Mathf.Sin(cloth));
            _body.SetBlendShapeWeight(1, 95f * Mathf.Cos(cloth));
            transform.localRotation = Quaternion.Euler((_style == 5 ? 11 : 0) + 4*slow - 18*leaving,
                7*beat, tip + (_style % 2 == 0 ? -33 : 33) * leaving);

            if (leaving <= 0) return;
            if (_fade == null) _fade = new MaterialPropertyBlock();
            _fade.SetFloat(Vanish, leaving);
            _body.SetPropertyBlock(_fade);
            _aura.SetPropertyBlock(_fade);
        }
    }
}
