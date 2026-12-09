using System.Runtime.CompilerServices;

// FestivalFlow 的 Editor 钩子（场景加载方式、Editor 指定的起点）只给 Editor 工具和 PlayMode 测试填，不对节日脚本公开
[assembly: InternalsVisibleTo("FestivalSIM.Flow.EditorTools")]
[assembly: InternalsVisibleTo("FestivalSIM.Tests.PlayMode")]
