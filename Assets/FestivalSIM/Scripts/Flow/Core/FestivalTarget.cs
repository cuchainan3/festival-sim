using System;
using System.IO;

namespace FestivalSIM.Flow.Core
{
    /// <summary>
    /// 要加载的节日：节日名（场景文件名）和加载用的键
    /// 键通常是场景路径；命令行按名字指定、又不在顺序里的节日只有名字，打包后按名字加载
    /// </summary>
    public readonly struct FestivalTarget : IEquatable<FestivalTarget>
    {
        const string SceneExtension = ".unity";

        FestivalTarget(string name, string loadKey)
        {
            Name = name;
            LoadKey = loadKey;
        }

        public string Name { get; }

        public string LoadKey { get; }

        /// <summary>
        /// 没有目标（顺序为空、也没指定起点）
        /// </summary>
        public bool IsNone => string.IsNullOrEmpty(Name);

        public static FestivalTarget None => default;

        public static FestivalTarget FromPath(string scenePath)
        {
            return new FestivalTarget(NameFromPath(scenePath), scenePath);
        }

        public static FestivalTarget FromName(string name)
        {
            return new FestivalTarget(name, name);
        }

        /// <summary>
        /// 节日名就是场景文件名，不带目录和扩展名
        /// </summary>
        public static string NameFromPath(string scenePath)
        {
            if (string.IsNullOrEmpty(scenePath))
            {
                return string.Empty;
            }

            return Path.GetFileNameWithoutExtension(scenePath);
        }

        /// <summary>
        /// 刚加载完的场景是不是这个目标：键是路径时比路径，键是名字时比场景名
        /// </summary>
        public bool Matches(string scenePath)
        {
            if (IsNone || string.IsNullOrEmpty(scenePath))
            {
                return false;
            }

            if (LoadKey.EndsWith(SceneExtension, StringComparison.OrdinalIgnoreCase))
            {
                return string.Equals(LoadKey, scenePath, StringComparison.Ordinal);
            }

            return string.Equals(Name, NameFromPath(scenePath), StringComparison.Ordinal);
        }

        public bool Equals(FestivalTarget other)
        {
            return Name == other.Name && LoadKey == other.LoadKey;
        }

        public override bool Equals(object obj)
        {
            return obj is FestivalTarget other && Equals(other);
        }

        public override int GetHashCode()
        {
            return (Name ?? string.Empty).GetHashCode() ^ (LoadKey ?? string.Empty).GetHashCode();
        }

        public override string ToString()
        {
            return IsNone ? "(无)" : Name + " (" + LoadKey + ")";
        }
    }
}
