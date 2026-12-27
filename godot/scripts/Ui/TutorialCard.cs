using Godot;
using Inotia4.Domain;

namespace Inotia4.Ui;

/// <summary>提示跟随实际控件的中心。鼠标和触摸继续交给下方的按键。</summary>
public partial class TutorialCard : PanelContainer
{
    private readonly Label _label = new() { MouseFilter = MouseFilterEnum.Ignore };
    private Tween? _timer;
    public TutorialHint Step { get; private set; }

    public override void _Ready()
    {
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        var panel = new StyleBoxFlat
        {
            BgColor = new Color("1c1915f5"),
            BorderColor = new Color("bba36d"),
            ContentMarginLeft = 14, ContentMarginRight = 14,
            ContentMarginTop = 8, ContentMarginBottom = 8,
        };
        panel.SetBorderWidthAll(1);
        panel.SetCornerRadiusAll(7);
        AddThemeStyleboxOverride("panel", panel);
        _label.AddThemeColorOverride("font_color", new Color("ffe3ab"));
        _label.AddThemeFontSizeOverride("font_size", 18);
        AddChild(_label);
    }

    public void Dismiss()
    {
        if (!Visible) return;
        _timer?.Kill();
        _timer = null;
        Visible = false;
    }

    public void ShowStep(TutorialHint step)
    {
        Dismiss();
        Step = step;
        _label.Text = step switch
        {
            TutorialHint.Movement => "拖动方向键，或按 WASD 移动\n也可以点地面前往目标位置",
            TutorialHint.Talk => "靠近人物后，点攻击键交谈\n键盘按 E 或空格",
            TutorialHint.LevelUp => "升级了！打开人物页分配能力点（C）\n在技能页学习或提升技能（K）",
            TutorialHint.Menu => "点上方页签切换功能，人物页可打开设置",
            _ => string.Empty,
        };
        ResetSize();
        Modulate = Colors.White;
        Visible = true;
        _timer = CreateTween();
        _timer.TweenInterval(4.2);
        _timer.TweenProperty(this, "modulate:a", 0f, .35);
        _timer.TweenCallback(Callable.From(() => Visible = false));
    }

    public void Place(Vector2 move, Vector2 attack)
    {
        var screen = GetViewportRect().Size;
        var anchor = Step == TutorialHint.Movement ? move : attack;
        var size = Size;
        var scale = Mathf.Clamp(Mathf.Min(screen.X / 960f, screen.Y / 640f), .72f, 1.4f);
        if (Step == TutorialHint.Menu) scale *= .8f;
        Scale = Vector2.One * scale;
        size *= scale;
        var x = (screen.X - size.X) / 2;
        var y = Step == TutorialHint.Menu ? screen.Y - size.Y - 2 : screen.Y * .22f;
        if (Step is TutorialHint.Movement or TutorialHint.Talk)
        {
            x = anchor.X - size.X / 2;
            var gap = 120 * scale;
            y = anchor.Y >= size.Y + gap ? anchor.Y - size.Y - gap : anchor.Y + gap;
        }
        Position = new Vector2(Mathf.Clamp(x, 6, Mathf.Max(6, screen.X - size.X - 6)),
            Mathf.Clamp(y, 6, Mathf.Max(6, screen.Y - size.Y - 6)));
    }
}
