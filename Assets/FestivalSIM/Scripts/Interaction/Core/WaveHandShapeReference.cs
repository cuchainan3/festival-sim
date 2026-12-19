namespace FestivalSIM.Interaction.Core
{
    /// <summary>
    /// 录制的挥手手型：占位，由 WaveReplayCommand 的 -writeReference 从录制数据生成后覆盖，不手改
    /// </summary>
    public static class WaveHandShapeReference
    {
        public const string Source = "占位";
        public const float NeighborDistance = 1f;
        public const int MinNeighbors = 10;

        public static readonly float[] Scale = { 0.1692f, 0.2166f, 0.2125f, 0.1654f, 20.6888f, 14.7838f, 0.1794f };

        public static readonly float[] Frames = { };
    }
}
