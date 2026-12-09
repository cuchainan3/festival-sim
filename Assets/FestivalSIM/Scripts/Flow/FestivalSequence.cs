using System;
using System.Collections.Generic;
using UnityEngine;

namespace FestivalSIM.Flow
{
    /// <summary>
    /// 节日的切换顺序：每项是一个节日场景的路径，节日名就是场景文件名
    /// 由"新建节日"的命令往后追加，也可以在 Inspector 里调顺序；运行时只读
    /// </summary>
    public sealed class FestivalSequence : ScriptableObject
    {
        [SerializeField, Tooltip("节日场景的路径（Assets/ 开头），按切换的顺序；改名、挪动场景后要跟着改，结构检查会报出对不上的")]
        string[] _scenePaths = Array.Empty<string>();

        public IReadOnlyList<string> ScenePaths => _scenePaths;
    }
}
