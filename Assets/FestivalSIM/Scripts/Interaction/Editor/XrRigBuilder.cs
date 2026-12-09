using System;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;

namespace FestivalSIM.Interaction.EditorTools
{
    /// <summary>
    /// 场景工具共用的 XR Origin 创建：按 GUID 实例化预制体（保持预制体连接）、追踪原点设为地面、关掉全部移动方式
    /// 各场景特有的配置（例如主场景去掉手柄）由调用方在返回的 XR Origin 上接着做
    /// </summary>
    public static class XrRigBuilder
    {
        public static XROrigin Create(string prefabGuid, Scene scene)
        {
            string path = AssetDatabase.GUIDToAssetPath(prefabGuid);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                throw new InvalidOperationException("找不到 XR Origin 预制体，GUID " + prefabGuid);
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            XROrigin origin = instance.GetComponent<XROrigin>();
            if (origin == null)
            {
                throw new InvalidOperationException(path + " 的根物体上没有 XROrigin");
            }

            origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;

            // 玩家站着不动：手柄的摇杆、触控板默认绑着移动和转向，一碰就会动
            foreach (LocomotionProvider provider in instance.GetComponentsInChildren<LocomotionProvider>(true))
            {
                provider.enabled = false;
            }

            return origin;
        }
    }
}
