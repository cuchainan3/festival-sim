using FestivalSIM.Classroom;
using FestivalSIM.Classroom.EditorTools;
using FestivalSIM.Interaction.EditorTools;
using FestivalSIM.Interaction.Toolkit;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace FestivalSIM.Tests.EditMode
{
    /// <summary>
    /// 两份设置资产：工具拿已有的资产时原样返回、不覆盖人改过的值；过渡的超时跟着设置里的时长和最长等上传走
    /// </summary>
    public class SettingsAssetsTests
    {
        static void WithChangedFloat(Object asset, string field, float value, System.Action check)
        {
            SerializedObject serialized = new SerializedObject(asset);
            SerializedProperty property = serialized.FindProperty(field);
            float original = property.floatValue;
            property.floatValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            try
            {
                check();
            }
            finally
            {
                serialized.Update();
                serialized.FindProperty(field).floatValue = original;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        [Test]
        public void SpreadSettings_ExistingAssetIsNotOverwritten()
        {
            SpreadSettings settings = SpreadEffectAssets.Settings();
            Assert.That(AssetDatabase.GetAssetPath(settings), Is.EqualTo(SpreadEffectAssets.SettingsPath));

            WithChangedFloat(settings, "_duration", 9.5f, () =>
            {
                SpreadSettings again = SpreadEffectAssets.Settings();
                Assert.That(again, Is.SameAs(settings));
                Assert.That(again.Duration, Is.EqualTo(9.5f), "工具不该把人改过的值改回默认");
            });
        }

        [Test]
        public void WaveSettings_ExistingAssetIsNotOverwritten()
        {
            WaveSettings settings = WaveSettingsAsset.LoadOrCreate();
            Assert.That(AssetDatabase.GetAssetPath(settings), Is.EqualTo(WaveSettingsAsset.Path));

            WithChangedFloat(settings, "_strokeDistance", 0.22f, () =>
            {
                WaveSettings again = WaveSettingsAsset.LoadOrCreate();
                Assert.That(again, Is.SameAs(settings));
                Assert.That(again.StrokeDistance, Is.EqualTo(0.22f), "工具不该把人改过的值改回默认");
            });
        }

        [Test]
        public void SpreadTimeout_FollowsSettings()
        {
            GameObject owner = new GameObject("Spread");
            SpreadSettings settings = ScriptableObject.CreateInstance<SpreadSettings>();
            try
            {
                ClassroomSpread spread = owner.AddComponent<ClassroomSpread>();
                SerializedObject serializedSpread = new SerializedObject(spread);
                serializedSpread.FindProperty("_settings").objectReferenceValue = settings;
                serializedSpread.ApplyModifiedPropertiesWithoutUndo();
                SerializedObject serializedSettings = new SerializedObject(settings);
                serializedSettings.FindProperty("_duration").floatValue = 4f;
                serializedSettings.FindProperty("_maxUploadWait").floatValue = 2f;
                serializedSettings.ApplyModifiedPropertiesWithoutUndo();

                Assert.That(spread.TimeoutSeconds, Is.EqualTo(7f), "最长等上传 + 时长 + 1 秒");
            }
            finally
            {
                Object.DestroyImmediate(owner);
                Object.DestroyImmediate(settings);
            }
        }
    }
}
