using System;
using UnityEditor;
using UnityEngine;

namespace FestivalSIM.Flow.EditorTools
{
    /// <summary>
    /// Flow 的场景工具共用的几件事：按字段名设序列化引用和数值、按名字找节日模块的类型、逐级建目录、批处理入口的退出码
    /// </summary>
    internal static class SceneBuildUtility
    {
        /// <summary>
        /// 批处理入口的外壳：成功退出码 0，抛异常时记日志、退出码 1
        /// </summary>
        public static void RunBatch(Action action)
        {
            int exitCode = 1;
            try
            {
                action();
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

        public static void SetReference(UnityEngine.Object owner, string field, UnityEngine.Object value)
        {
            SerializedObject serialized = new SerializedObject(owner);
            FindProperty(serialized, field).objectReferenceValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// 设整数或枚举字段（枚举按它的数值）；field 可以是 "a.b" 这样的嵌套路径
        /// </summary>
        public static void SetInt(UnityEngine.Object owner, string field, int value)
        {
            SerializedObject serialized = new SerializedObject(owner);
            FindProperty(serialized, field).intValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// 按"类型全名, 程序集名"找节日模块里的类型（Flow.EditorTools 不引用节日的程序集）；找不到时抛异常，多半是那边的脚本还没编译好
        /// </summary>
        public static void SetFloat(UnityEngine.Object owner, string field, float value)
        {
            SerializedObject serialized = new SerializedObject(owner);
            SerializedProperty property = serialized.FindProperty(field);
            if (property == null)
            {
                throw new InvalidOperationException(owner.GetType().Name + " 上没有字段 " + field);
            }

            property.floatValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        public static Type FindFestivalType(string typeName)
        {
            Type type = Type.GetType(typeName);
            if (type == null)
            {
                throw new InvalidOperationException("找不到 " + typeName + "：节日模块的脚本要先编译好");
            }

            return type;
        }

        static SerializedProperty FindProperty(SerializedObject serialized, string field)
        {
            SerializedProperty property = serialized.FindProperty(field);
            if (property == null)
            {
                throw new InvalidOperationException(serialized.targetObject.GetType().Name + " 没有序列化字段 " + field);
            }

            return property;
        }

        /// <summary>
        /// 建 Assets/ 下的目录，缺几级建几级
        /// </summary>
        public static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
            {
                return;
            }

            int slash = folder.LastIndexOf('/');
            if (slash <= 0)
            {
                throw new ArgumentException("不是 Assets/ 下的目录：" + folder);
            }

            string parent = folder.Substring(0, slash);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, folder.Substring(slash + 1));
        }

        /// <summary>
        /// 命令行里 name 后面的那个参数；没有时返回 null
        /// </summary>
        public static string GetCommandLineValue(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == name)
                {
                    return args[i + 1];
                }
            }

            return null;
        }
    }
}
