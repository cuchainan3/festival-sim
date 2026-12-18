using UnityEngine;
using UnityEngine.XR.Hands;

namespace FestivalSIM.Interaction.Toolkit
{
    public static class FistGeometry
    {
        static readonly XRHandJointID[] Bases = { XRHandJointID.IndexProximal, XRHandJointID.MiddleProximal,
            XRHandJointID.RingProximal, XRHandJointID.LittleProximal };
        static readonly XRHandJointID[] Tips = { XRHandJointID.IndexTip, XRHandJointID.MiddleTip,
            XRHandJointID.RingTip, XRHandJointID.LittleTip };

        // 归一化后不依赖手的大小，也不依赖手掌朝向。任何一指伸直都不启动。
        public static float Extension(Vector3 wrist, Vector3 fingerBase, Vector3 tip)
        {
            float length = Vector3.Distance(wrist, fingerBase);
            return length > 0.015f ? Vector3.Distance(wrist, tip) / length : float.PositiveInfinity;
        }

        public static bool TryRead(HandTracking hands, Handedness hand, out Vector3 wrist, out float extension)
            => TryRead(hands, hand, out wrist, out extension, out _);

        public static bool TryRead(HandTracking hands, Handedness hand, out Vector3 wrist, out float extension, out float minimumExtension)
        {
            wrist = default;
            extension = 0;
            minimumExtension = float.PositiveInfinity;
            if (hands == null || !hands.TryGetJointPose(hand, XRHandJointID.Wrist, out Pose pose)) return false;
            wrist = pose.position;
            for (int i = 0; i < Bases.Length; i++)
            {
                if (!hands.TryGetJointPose(hand, Bases[i], out Pose root)
                    || !hands.TryGetJointPose(hand, Tips[i], out Pose tip)) return false;
                float value = Extension(wrist, root.position, tip.position);
                if (float.IsNaN(value) || float.IsInfinity(value)) return false;
                extension = Mathf.Max(extension, value);
                minimumExtension = Mathf.Min(minimumExtension, value);
            }
            return true;
        }
    }
}
