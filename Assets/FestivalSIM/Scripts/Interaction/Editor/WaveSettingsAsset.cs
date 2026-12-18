using System.IO;
using FestivalSIM.Interaction.Toolkit;
using UnityEditor;
using UnityEngine;

namespace FestivalSIM.Interaction.EditorTools
{
    /// <summary>
    /// 挥手设置资产：不在才建（默认值），已有的原样返回，人改过的值不动
    /// </summary>
    public static class WaveSettingsAsset
    {
        public const string Path = "Assets/FestivalSIM/ScriptableObjects/WaveSettings.asset";

        public static WaveSettings Load()
        {
            return AssetDatabase.LoadAssetAtPath<WaveSettings>(Path);
        }

        public static WaveSettings LoadOrCreate()
        {
            WaveSettings existing = Load();
            if (existing != null)
            {
                return existing;
            }

            string folder = System.IO.Path.GetDirectoryName(Path).Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(folder))
            {
                Directory.CreateDirectory(folder);
                AssetDatabase.Refresh();
            }

            WaveSettings settings = ScriptableObject.CreateInstance<WaveSettings>();
            AssetDatabase.CreateAsset(settings, Path);
            AssetDatabase.SaveAssets();
            return settings;
        }
    }
}
