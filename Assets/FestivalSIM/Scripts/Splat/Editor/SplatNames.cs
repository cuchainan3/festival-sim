using System;

namespace FestivalSIM.Splat.EditorTools
{
    /// <summary>
    /// B311 教室资产的命名约定：日常版叫 B311，节日版本是 B311 后面接节日名（例如 B311Christmas）
    /// 查看场景工具和放教室的工具都按它解析，不各写一份
    /// </summary>
    public static class SplatNames
    {
        public const string Daily = "B311";

        /// <summary>
        /// 资产名里节日的部分：B311 给空串，B311Christmas 给 Christmas；不是 B311 开头的名字给 null
        /// </summary>
        public static string FestivalPart(string splatName)
        {
            if (string.IsNullOrEmpty(splatName) || !splatName.StartsWith(Daily, StringComparison.Ordinal))
            {
                return null;
            }

            return splatName.Substring(Daily.Length);
        }

        /// <summary>
        /// 由节日部分得资产名：空串给 B311，Christmas 给 B311Christmas
        /// </summary>
        public static string AssetName(string festivalPart)
        {
            if (string.IsNullOrEmpty(festivalPart))
            {
                return Daily;
            }

            return Daily + festivalPart;
        }
    }
}
