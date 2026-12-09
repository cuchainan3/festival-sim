using System;
using System.Collections.Generic;

namespace FestivalSIM.Flow.Core
{
    /// <summary>
    /// 启动时从哪个节日开始：Editor 指定的（只打开节日场景按 Play）> 命令行 -startFestival 名字 > 顺序里的第一个
    /// 前两种可以是不在顺序里的节日，例如开发用的检查场景
    /// </summary>
    public static class StartPoint
    {
        public const string CommandLineFlag = "-startFestival";

        public static FestivalTarget Resolve(string editorScenePath, string commandLineName, IReadOnlyList<string> sequencePaths)
        {
            if (!string.IsNullOrEmpty(editorScenePath))
            {
                return FestivalTarget.FromPath(editorScenePath);
            }

            if (!string.IsNullOrEmpty(commandLineName))
            {
                int index = IndexOfName(sequencePaths, commandLineName);
                if (index >= 0)
                {
                    return FestivalTarget.FromPath(sequencePaths[index]);
                }

                return FestivalTarget.FromName(commandLineName);
            }

            if (sequencePaths != null && sequencePaths.Count > 0)
            {
                return FestivalTarget.FromPath(sequencePaths[0]);
            }

            return FestivalTarget.None;
        }

        /// <summary>
        /// 命令行里 flag 后面的那个参数；没有 flag 或它在最后时返回 null
        /// </summary>
        public static string FindArgument(IReadOnlyList<string> args, string flag)
        {
            if (args == null)
            {
                return null;
            }

            for (int i = 0; i < args.Count - 1; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.Ordinal))
                {
                    return args[i + 1];
                }
            }

            return null;
        }

        /// <summary>
        /// 顺序里第一个节日名等于 name 的位置，找不到为 -1
        /// </summary>
        public static int IndexOfName(IReadOnlyList<string> sequencePaths, string name)
        {
            if (sequencePaths == null || string.IsNullOrEmpty(name))
            {
                return -1;
            }

            for (int i = 0; i < sequencePaths.Count; i++)
            {
                if (string.Equals(FestivalTarget.NameFromPath(sequencePaths[i]), name, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
