using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using InotiaStory.Domain.Story;

namespace InotiaStory.Ui;

/// <summary>
/// 任务弹窗：接任务／任务完成时把标题与正文拍在屏幕中间，按确定收下。
/// 正文用任务表里的 <c>description</c>，控制码照旧走 <see cref="StoryText"/>。
/// </summary>
public partial class QuestPopup : Control
{
    /// <summary>无头验证时不等按键。</summary>
    public bool AutoConfirm { get; set; }

    /// <summary>
    /// 物品 id → 显示名（原版 <c>questPopupContent</c> 的 <c>itemName</c> 参数）。
    /// 不给就用 id 原样显示——任务奖励里出现「life-potion-xl」就是漏了这一层。
    /// </summary>
    public Func<string, string>? ItemName { get; set; }

    private PanelContainer _panel = null!;
    private RichTextLabel _title = null!;
    private RichTextLabel _body = null!;
    private TaskCompletionSource<bool>? _confirm;

    /// <summary>自检用：读弹窗正文（奖励行断言要看渲染出来的文本）。</summary>
    public string BodyText => _body.Text;

    public override void _Ready()
    {
        // 铺满视口：面板按视口居中摆（见 Recenter），鼠标在这里整片挡掉。
        // 只设锚点不落偏移的话控件 rect 是 (0,0)+(0,0)，面板会被摆到 (-size/2)，
        // 整个弹窗跑到屏幕左上角外面，只剩「确定」的角露出来。
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;

        _panel = new PanelContainer { Name = "Panel" };
        _panel.AddThemeStyleboxOverride("panel", CreateStyle());
        AddChild(_panel);

        var margin = new MarginContainer();
        foreach (var side in new[] { "margin_left", "margin_right", "margin_top", "margin_bottom" })
            margin.AddThemeConstantOverride(side, 22);
        _panel.AddChild(margin);

        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 10);
        margin.AddChild(column);

        // 标题里有 $A/$B 颜色码，必须是会解析 BBCode 的控件；普通 Label 会把
        // 「[color=#bf0000]」原样显示出来。
        _title = new RichTextLabel
        {
            Name = "Title",
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _title.AddThemeFontSizeOverride("normal_font_size", 19);
        _title.AddThemeColorOverride("default_color", new Color(1f, 0.84f, 0.45f));
        column.AddChild(_title);

        _body = new RichTextLabel
        {
            Name = "Body",
            BbcodeEnabled = true,
            ScrollActive = false,
            CustomMinimumSize = new Vector2(460f, 0f),
            FitContent = true,
        };
        _body.AddThemeFontSizeOverride("normal_font_size", 16);
        _body.AddThemeColorOverride("default_color", new Color(0.95f, 0.94f, 0.9f));
        column.AddChild(_body);

        var confirm = new Button
        {
            Name = "Confirm",
            Text = "确定",
            CustomMinimumSize = new Vector2(120f, 34f),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
        };
        confirm.AddThemeFontSizeOverride("font_size", 16);
        confirm.Pressed += Confirm;
        column.AddChild(confirm);

        Visible = false;
    }

    /// <summary>
    /// 原版 <c>quest-popup.key</c>：空格或回车等于按下「确认」。只用鼠标才能关掉的窗
    /// 对键盘玩家就是死路——剧情会一直停在这个弹窗上。
    /// </summary>
    public override void _UnhandledInput(InputEvent @event)
    {
        if (_confirm is null || !Visible) return;

        // 只认键盘：鼠标走按钮自己那条路（与原文一致），否则「点一下翻台词」的同一个
        // 事件会连带把刚弹出来的窗一起收掉。
        if (@event is not InputEventKey { Pressed: true, Keycode: Key.Space or Key.Enter or Key.Z }) return;

        GetViewport().SetInputAsHandled();
        Confirm();
    }

    private void Confirm()
    {
        if (_confirm is null) return;

        Visible = false;
        var pending = _confirm;
        _confirm = null;
        pending.TrySetResult(true);
    }

    /// <summary>展示一个任务并等确定。<paramref name="kind"/> 是 start / complete。</summary>
    public Task ShowAsync(QuestDefinition quest, string kind) => ShowAsync(quest, kind, receipt: null);

    /// <summary>交付完成时的重载：把奖励回执列在正文下面。</summary>
    public async Task ShowAsync(QuestDefinition quest, string kind, RewardReceipt? receipt)
    {
        if (AutoConfirm) return;

        // 原版 questPopupContent：标题是 `$A<任务名>$B 获得/完成`，正文接任务时是描述。
        // RichTextLabel 的对齐走 BBCode，标题居中。
        var heading = kind == "complete" ? $"$A<{quest.Title}>$B 完成" : $"$A<{quest.Title}>$B 获得";
        _title.Text = $"[center]{StoryText.Bbcode(heading)}[/center]";
        _body.Text = StoryText.Bbcode(kind == "start" ? quest.Description : string.Empty);

        if (receipt is not null)
        {
            // 原版 quest-popup-layout.ts：经验值带冒号，物品显示名字，数量只在 >1 时带 ×N。
            // 金币在原版是弹窗里单独一栏（带货币图标）；这里没有图标宿主，仍按文本行给出数值。
            var lines = new List<string>();
            if (receipt.Experience > 0) lines.Add($"经验值: {receipt.Experience}");
            if (receipt.Money > 0) lines.Add($"金币: {receipt.Money}");
            foreach (var item in receipt.Items)
            {
                var name = ItemName?.Invoke(item.Item) ?? item.Item;
                lines.Add(item.Quantity > 1 ? $"{name} ×{item.Quantity}" : name);
            }

            if (lines.Count > 0)
                _body.Text = StoryText.Bbcode(string.Join("\n", lines));
        }

        Recenter();
        Visible = true;

        _confirm = new TaskCompletionSource<bool>();
        await _confirm.Task;
    }

    private void Recenter()
    {
        var size = _panel.GetCombinedMinimumSize();
        _panel.Size = size;
        _panel.Position = (GetViewportRect().Size - size) / 2f;
    }

    private static StyleBoxFlat CreateStyle()
    {
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.07f, 0.08f, 0.11f, 0.96f),
            BorderColor = new Color(0.62f, 0.55f, 0.36f, 0.95f),
        };

        style.SetBorderWidthAll(2);
        style.SetCornerRadiusAll(6);
        return style;
    }
}
