using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gsplat;
using FestivalSIM.Interaction.EditorTools;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace FestivalSIM.Splat.EditorTools
{
    /// <summary>
    /// 生成查看场景 Scenes/Dev/SplatViewer.unity：XR Origin（不能移动）和一前一后两朵花（风格化前 Flower 在前，风格化后 FlowerBlue 在身后）
    /// 两朵花用同一组训练相机，摆放按 Flower 算一次；工具是场景的来源，出错时改这里重新生成
    /// 要先用 SplatImportCommand 导入两朵花，Flower 带上 cameras.json
    /// </summary>
    public static class SplatViewerSceneBuilder
    {
        public const string ScenePath = "Assets/FestivalSIM/Scenes/Dev/SplatViewer.unity";
        public const string ReferenceSplat = "Flower";

        // 每份 3DGS 都是整片场景，并排会互相穿插；所以一前一后摆，焦点都在人眼前方 0.9 米、略低处，转身看另一朵
        public static readonly string[] SplatNames = { "Flower", "FlowerBlue" };
        static readonly Vector3[] FocusTargets = { new Vector3(0f, 1.3f, 0.9f), new Vector3(0f, 1.3f, -0.9f) };
        static readonly float[] FacingYaws = { 0f, 180f };

        // 平均相机到焦点的距离缩放成 0.8 米；焦点取正前方 10 度以内、不透明度不低于 0.5 的高斯
        const float TargetDistance = 0.8f;
        const float FocusConeDegrees = 10f;
        const float FocusMinOpacity = 0.5f;

        // XRI Starter Assets 的 XR Origin (XR Rig) 预制体，与录制场景用的同一个
        public const string XrOriginPrefabGuid = "f6336ac4ac8b4d34bc5072418cdc62a0";

        /// <summary>
        /// 批处理入口：-executeMethod FestivalSIM.Splat.EditorTools.SplatViewerSceneBuilder.BuildBatch
        /// 成功打印 SPLAT_VIEWER_SCENE_DONE，以退出码 0 结束
        /// </summary>
        public static void BuildBatch()
        {
            int exitCode = 1;
            try
            {
                Build();
                Debug.Log("SPLAT_VIEWER_SCENE_DONE");
                exitCode = 0;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
            finally
            {
                EditorApplication.Exit(exitCode);
            }
        }

        public static void Build()
        {
            SplatPlacement.ViewFrame frame = ReferenceFrame(out float focusDepth);
            Debug.Log("[SplatViewer] 焦点深度 " + focusDepth + "，平均相机 " + frame.Position + "，上 " + frame.Up + "，前 " + frame.Forward);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            XROrigin origin = XrRigBuilder.Create(XrOriginPrefabGuid, scene);
            SplatSceneUtility.UseBlackBackground(origin.Camera);

            for (int i = 0; i < SplatNames.Length; i++)
            {
                GsplatAsset asset = SplatSceneUtility.LoadAsset(SplatNames[i]);
                SplatPlacement.Placement placement = SplatPlacement.Compute(frame, focusDepth, FocusTargets[i], TargetDistance, FacingYaws[i]);
                SplatSceneUtility.CreateSplat(scene, SplatNames[i], asset, placement.Position, placement.Rotation, placement.Scale);
                Debug.Log("[SplatViewer] " + SplatNames[i] + "：旋转 " + placement.Rotation.eulerAngles + "，缩放 " + placement.Scale + "，位置 " + placement.Position);
            }

            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                throw new IOException("场景保存失败：" + ScenePath);
            }
        }

        /// <summary>
        /// 按参考场景的训练相机和高斯算平均朝向和焦点深度，坐标换到导入后的约定
        /// </summary>
        static SplatPlacement.ViewFrame ReferenceFrame(out float focusDepth)
        {
            string camerasPath = SplatImportCommand.FullPath(SplatImportCommand.CamerasPath(ReferenceSplat));
            if (!File.Exists(camerasPath))
            {
                throw new FileNotFoundException("没有 " + ReferenceSplat + " 的相机文件；导入时要给 " + SplatImportCommand.CamerasArgument, camerasPath);
            }

            Vector3 signs = AxisSigns(SplatImportCommand.TrainingCoordinates);
            List<SplatPlacement.CameraPose> poses = SplatPlacement.ParseCameras(File.ReadAllText(camerasPath))
                .Select(pose => SplatPlacement.ConvertAxes(pose, signs))
                .ToList();
            SplatPlacement.ViewFrame frame = SplatPlacement.AverageFrame(poses);

            // 压缩后的资产读不出位置，另读一份不压缩的，用完就丢
            GsplatAssetUncompressed data = ScriptableObject.CreateInstance<GsplatAssetUncompressed>();
            try
            {
                data.LoadFromPly(SplatImportCommand.FullPath(SplatImportCommand.PlyPath(ReferenceSplat)), null, SplatImportCommand.TrainingCoordinates);
                float[] opacities = data.Colors.Select(color => color.w).ToArray();
                focusDepth = SplatPlacement.FocusDepth(data.Positions, opacities, frame, FocusConeDegrees, FocusMinOpacity);
            }
            finally
            {
                Object.DestroyImmediate(data);
            }

            return frame;
        }

        static Vector3 AxisSigns(SourceCoordinates coordinates)
        {
            (float x, float y, float z) = GsplatUtils.AxisSigns(coordinates);
            return new Vector3(x, y, z);
        }
    }
}
