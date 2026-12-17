using System.IO;
using System.Text;
using Gsplat;
using UnityEngine;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 在内存里造小 .ply，用插件导成资产；只用 0 阶球谐，按右上前（RUF）的坐标导入、不翻轴
    /// </summary>
    internal static class PlyTestData
    {
        public struct Splat
        {
            public Vector3 Position;
            public float OpacityLogit;
            public float LogScale;
        }

        static readonly string[] Properties =
        {
            "x", "y", "z", "f_dc_0", "f_dc_1", "f_dc_2", "opacity", "scale_0", "scale_1", "scale_2", "rot_0", "rot_1", "rot_2", "rot_3",
        };

        public static byte[] Build(Splat[] splats)
        {
            StringBuilder header = new StringBuilder();
            header.Append("ply\nformat binary_little_endian 1.0\nelement vertex ").Append(splats.Length).Append('\n');
            foreach (string property in Properties)
            {
                header.Append("property float ").Append(property).Append('\n');
            }

            header.Append("end_header\n");
            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(Encoding.ASCII.GetBytes(header.ToString()));
                foreach (Splat splat in splats)
                {
                    writer.Write(splat.Position.x);
                    writer.Write(splat.Position.y);
                    writer.Write(splat.Position.z);
                    writer.Write(0.5f);
                    writer.Write(0.5f);
                    writer.Write(0.5f);
                    writer.Write(splat.OpacityLogit);
                    writer.Write(splat.LogScale);
                    writer.Write(splat.LogScale);
                    writer.Write(splat.LogScale);
                    writer.Write(1f);
                    writer.Write(0f);
                    writer.Write(0f);
                    writer.Write(0f);
                }

                writer.Flush();
                return stream.ToArray();
            }
        }

        public static T Load<T>(Splat[] splats) where T : GsplatAsset
        {
            T asset = ScriptableObject.CreateInstance<T>();
            asset.LoadFromPlyBytes(Build(splats), null, SourceCoordinates.RUF);
            return asset;
        }

        public static Splat Surface(Vector3 position)
        {
            return new Splat { Position = position, OpacityLogit = 3f, LogScale = Mathf.Log(0.02f) };
        }
    }
}
