using Godot;

namespace Inotia4.Ui;

public partial class SystemPanel
{
    private static readonly (string Title, string Body)[] Topics =
    [
        ("探索与交谈", "拖动方向键，或按 WASD、方向键移动。点地面也能前往目标位置。靠近人物时点攻击键交谈，键盘可按 E、J 或空格。附近没有人物时按 E 攻击。"),
        ("找路与交任务", "点左侧罗盘打开世界地图，可传送到已去过的地点。切到区域地图，青色菱形是你，数字对应出口，橙色菱形标出任务位置。目标在别处时可查看建议出口。按 Q 查看任务。"),
        ("队伍与佣兵", "使用徽章招募佣兵，在队伍页选中佣兵后上阵。主角最多带两名伙伴。点队员头像切换操控。候补的经验在打开队伍页时结算。新名册开放六格，点未开放的位置可花 20,000 铜再开一格。"),
        ("能力与技能", "按 C 打开人物页分配能力点，按 K 学习技能、设置快捷键。切到伙伴头像可查看该伙伴的技能。菜单重置能力或技能各需 20,000 铜，技能重置还会恢复初始快捷键。"),
        ("背包与消耗品", "按 I 打开背包。选中物品可查看用途和限制，常用药水可放到快捷栏。潜力和经验增幅卷轴作用于合资格的上阵队员，退出游戏后失效。经验增幅只影响击杀。"),
        ("融合与装备", "和融合器交谈，先选配方再查看材料。可堆叠物品每批最多 99 份。装备一次加工一件，已有宝石孔的装备不能再次开孔。"),
        ("存档与操作设置", "点左侧存档，禁存时请先离开地图。点右上角头像，再点人物页的「设置」，可切换天气、移动方式、震动和调整按键位置。按 Esc 或手机返回键逐层返回。"),
    ];

    public void Back()
    {
        if (_page == PageSettings && _returnToStatus && _context?.ShowPage is { } showPage)
            showPage(StatusPanel.Page);
        else if (_page == PageHelp) ShowPage(PageSystem);
        else Close();
    }

    public void HelpKey(Key key)
    {
        if (_page == PageSystem && key == Key.F1)
        {
            ShowPage(PageHelp);
            return;
        }
        if (_page != PageHelp || _content.GetNodeOrNull<ScrollContainer>("HelpScroll") is not { } scroll) return;
        var page = (int)scroll.Size.Y - 36;
        scroll.ScrollVertical = key switch
        {
            Key.Pageup => scroll.ScrollVertical - page,
            Key.Pagedown => scroll.ScrollVertical + page,
            Key.Up => scroll.ScrollVertical - 42,
            Key.Down => scroll.ScrollVertical + 42,
            Key.Home => 0,
            Key.End => (int)scroll.GetVScrollBar().MaxValue,
            _ => scroll.ScrollVertical,
        };
    }

    private void RenderHelp(SystemPanelContext context)
    {
        PanelGfx.Text("操作帮助", 60, 8, 29, Gold, _content);
        PanelGfx.Text("上下滑动或按 PgUp / PgDn 翻页", 236, 15, 19, new Color("ddc598"), _content);
        var back = PanelGfx.Hit(728, 0, 168, 54, Back, _content);
        PanelGfx.ButtonSkin(context.Texture, 168, 54, back);
        PanelGfx.CenteredAt("返回系统", 84, 27, 156, 21, Gold, back);
        var scroll = new ScrollContainer
        {
            Name = "HelpScroll",
            Position = new Vector2(60, 65),
            Size = new Vector2(840, 360),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _content.AddChild(scroll);
        var column = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        column.AddThemeConstantOverride("separation", 12);
        scroll.AddChild(column);
        foreach (var (title, body) in Topics)
        {
            AddLine(title, 24, new Color("ffd47c"));
            AddLine(body, 21, new Color("f4ead4"));
        }

        void AddLine(string text, int size, Color color)
        {
            var label = new Label
            {
                Text = text,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            label.AddThemeFontSizeOverride("font_size", size);
            label.AddThemeColorOverride("font_color", color);
            column.AddChild(label);
        }
    }
}
