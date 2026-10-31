namespace InotiaStory.Domain.Ui;

/// <summary>菜单顶部六个页签。对应 <c>src/ui/story-ui.ts</c> 的
/// <c>tabs:[Page,string][]</c>，次序与文案照原样。</summary>
public readonly record struct MenuTab(string Page, string Label);

/// <summary>
/// 页签栏的版面与素材键，照 <c>renderNow</c> 里那一行 <c>tabs.forEach</c>：
/// 命中区 102×116、第一个在 x=35、步进 149、y=25；图标 78×78 落在命中区 +(12,0)；
/// 文案 20 号、居中于命中区 +(51,85)，宽度按 90 断行；当前页不透明、其余压到 0.65。
/// 这一层画在整块 1024×640 画布上（原版是 <c>this.surface</c>），不在 960 宽的内容块里。
/// </summary>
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

    public const float FirstX = 35f;

    public const float Stride = 149f;

    public const float Y = 25f;

    public const float Width = 102f;

    public const float Height = 116f;

    public const float ImageX = 12f;

    public const float ImageY = 0f;

    public const float ImageSize = 78f;

    public const float LabelX = 51f;

    public const float LabelY = 85f;

    public const float LabelWidth = 90f;

    public const int LabelSize = 20;

    /// <summary>非当前页的整体不透明度（原版 <c>button.setAlpha(1 | .65)</c>）。</summary>
    public const float InactiveAlpha = .65f;

    /// <summary>页签图在 <c>story-interface.json</c> 的 <c>assets</c> 里，键是 <c>tab-&lt;page&gt;</c>。</summary>
    public static string AssetKey(string page) => $"tab-{page}";

    public static int IndexOf(string page) => System.Array.FindIndex(All, tab => tab.Page == page);
}
