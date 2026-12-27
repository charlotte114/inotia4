namespace Inotia4.Domain.Ui;

public readonly record struct MenuTab(string Page, string Label);

public static class MenuTabs
{
    public static readonly MenuTab[] All =
    [
        new("status", "人物"),
        new("bag", "背包"),
        new("skills", "技能"),
        new("party", "队伍"),
        new("quests", "任务"),
        new("system", "系统"),
    ];

    public const float FirstX = 32f;
    public const float Stride = 149f;
    public const float Y = 20f;
    public const float Width = 140f;
    public const float Height = 130f;

    public static string AssetKey(string page) => $"tab-{page}";

    public static int IndexOf(string page) => System.Array.FindIndex(All, tab => tab.Page == page);
}
