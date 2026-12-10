using System;
using Gsplat;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FestivalSIM.Splat.EditorTools
{
    /// <summary>
    /// 场景工具共用的 3DGS 部分：读导入好的资产、建渲染物体、相机用黑色背景
    /// XR Origin 由交互框架的 XrRigBuilder 建，这里只放 3DGS 专有的
    /// </summary>
    public static class SplatSceneUtility
    {
        const string AssetGuidProperty = "m_assetGuid";

        /// <summary>
        /// 读 GaussianSplats/&lt;名字&gt;/ 下导入好的资产；没导入就报错
        /// </summary>
        public static GsplatAsset LoadAsset(string name)
        {
            GsplatAsset asset = AssetDatabase.LoadAssetAtPath<GsplatAsset>(SplatImportCommand.PlyPath(name));
            if (asset == null)
            {
                throw new InvalidOperationException("没有导入 " + name + "；先运行 SplatImportCommand.ImportBatch");
            }

            return asset;
        }

        /// <summary>
        /// 在场景根上建一个渲染物体：SH 3 阶、不做 Gamma 转线性（全工程用 Gamma 色彩空间）
        /// </summary>
        public static GsplatRenderer CreateSplat(Scene scene, string name, GsplatAsset asset, Vector3 position, Quaternion rotation, float scale)
        {
            GameObject splat = new GameObject(name);
            SceneManager.MoveGameObjectToScene(splat, scene);
            splat.transform.SetPositionAndRotation(position, rotation);
            splat.transform.localScale = Vector3.one * scale;

            GsplatRenderer renderer = splat.AddComponent<GsplatRenderer>();
            renderer.GsplatAsset = asset;
            renderer.SHDegree = 3;
            renderer.GammaToLinear = false;

            // 插件在 Inspector 里指定资产时记下它的 GUID，重新导入后靠它刷新；脚本赋值时照样记上
            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long _))
            {
                SerializedObject serialized = new SerializedObject(renderer);
                serialized.FindProperty(AssetGuidProperty).stringValue = guid;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            return renderer;
        }

        /// <summary>
        /// 3DGS 和 ReGS 都在黑色背景上训练、渲染，背景也用黑色
        /// </summary>
        public static void UseBlackBackground(Camera camera)
        {
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
        }
    }
}
