using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain.Content;
using Inotia4.Domain.Story;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

public sealed record QuestPanelContext(
    CampaignContent Campaign,
    QuestJournal Journal,
    MenuPanelsCatalog Panels,
    IReadOnlyDictionary<string, string> StoryAssets,
    Func<string, string> ActorName,
    Func<string, Texture2D?> Texture,
    Action? Changed = null,
    Action<string>? ShowPage = null)
{
    public QuestBook Book => Journal.Book;
    public string? Asset(string key) => Panels.Asset(key);
}

public partial class QuestPanel : Control
{
    private const float DesignWidth = 1024f;

    private const float DesignHeight = 640f;

    private static readonly Vector2 ContentOrigin = new(32f, 172f);

    private static readonly Vector2 ContentSize = new(960f, 431f);

    private static readonly Color TitleColor = GameTheme.PrimaryText;
    private static readonly Color Divider = new("#967546");

    private QuestPanelContext? _context;

    private Control _canvas = null!;

    private Control _content = null!;

    private Control _tabs = null!;

    private Control _modal = null!;
    private string? _selectedGroup;

    private int _listScroll;

    private int _detailScroll;

    private (int Version, IReadOnlyList<QuestJournalView.Group> Groups)? _groups;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;

        _canvas = new Control { Name = "Canvas", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_canvas);
        DesignStage.Center(_canvas);

        _tabs = new Control
        {
            Name = "Tabs",
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_tabs);

        _content = new Control
        {
            Name = "Content",
            Position = ContentOrigin,
            Size = ContentSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_content);

        _modal = new Control
        {
            Name = "Modal", Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Stop, Visible = false,
        };
        _canvas.AddChild(_modal);

        Resized += LayoutCanvas;
        LayoutCanvas();
    }

    private void LayoutCanvas()
    {
        var viewport = GetViewportRect().Size;
        if (viewport.X <= 0f || viewport.Y <= 0f) return;

        var scale = Math.Min(viewport.X / DesignWidth, viewport.Y / DesignHeight);
        _canvas.Scale = new Vector2(scale, scale);
        _canvas.Position = new Vector2(
            (viewport.X - DesignWidth * scale) / 2f,
            (viewport.Y - DesignHeight * scale) / 2f);
    }

    public bool IsOpen => Visible;

    public const string Page = "quests";

    public void Open(QuestPanelContext context)
    {
        _context = context;
        _selectedGroup = null;
        _listScroll = 0;
        _detailScroll = 0;
        _groups = null;
        Visible = true;
        LayoutCanvas();
        Render();
    }

    public void Close()
    {
        Visible = false;
        _selectedGroup = null;
        _groups = null;
    }

    public bool Escape()
    {
        if (!_modal.Visible) return false;
        _modal.Visible = false;
        return true;
    }

    public void Render()
    {
        if (_context is not { } context) return;

        _modal.Visible = false;
        PanelGfx.Clear(_modal);
        PanelGfx.Clear(_content);
        PanelGfx.Clear(_tabs);
        MenuTabBar.Draw(_tabs, context.StoryAssets, context.Texture, Page, context.ShowPage);

        var groups = _groups?.Version == context.Book.Version
            ? _groups!.Value.Groups
            : QuestJournalView.Groups(context.Campaign, context.Book.ProgressEntries());
        _groups = (context.Book.Version, groups);

        if (groups.All(group => group.Definition.Id != _selectedGroup))
        {
            _selectedGroup = groups.FirstOrDefault()?.Definition.Id;
            _detailScroll = 0;
        }

        if (groups.Count == 0)
        {
            const float center = 480f;
            var icon = PanelGfx.Image(context.Texture, context.StoryAssets.GetValueOrDefault(MenuTabs.AssetKey(Page)),
                center - 54f, 96f, 108f, 108f, _content);
            if (icon is not null) icon.TextureFilter = TextureFilterEnum.Linear;
            PanelGfx.CenteredAt("暂无任务", center, 240f, 440f, 25, TitleColor, _content);
            PanelGfx.CenteredAt("和附近的人交谈，接取任务后可在这里查看进度。", center, 290f, 740f, 19,
                GameTheme.SecondaryText, _content);
            return;
        }

        PanelGfx.Border(context.Texture, context.Asset,
            QuestLayouts.ListFrameX, QuestLayouts.ListFrameY,
            QuestLayouts.ListFrameWidth, QuestLayouts.ListFrameHeight, _content);
        PanelGfx.Border(context.Texture, context.Asset,
            QuestLayouts.DetailFrameX, QuestLayouts.DetailFrameY,
            QuestLayouts.DetailFrameWidth, QuestLayouts.DetailFrameHeight, _content);

        DrawList(context, groups);
        DrawDetail(context, groups);
    }

    private void Heading(string title, float x, float width)
    {
        PanelGfx.CenteredAt(title, x + width / 2f, QuestLayouts.HeaderCenterY, width, 22, TitleColor, _content);
        PanelGfx.Fill(x, QuestLayouts.HeaderRuleY, width, 1f, Divider, _content);
    }

    private void DrawList(QuestPanelContext context, IReadOnlyList<QuestJournalView.Group> groups)
    {
        Heading($"任务列表（{groups.Count}）", QuestLayouts.ListX, QuestLayouts.ListWidth);
        var scroll = new ScrollContainer
        {
            Name = "QuestList",
            Position = new Vector2(QuestLayouts.ListX, QuestLayouts.ListY),
            Size = new Vector2(QuestLayouts.ListWidth + QuestLayouts.ScrollGutter, QuestLayouts.ListHeight),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            ClipContents = true,
        };
        scroll.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        PanelGfx.StyleScrollBar(scroll.GetVScrollBar());
        _content.AddChild(scroll);

        var height = (groups.Count - 1) * QuestLayouts.RowStride + QuestLayouts.RowHeight;
        var rows = new Control
        {
            CustomMinimumSize = new Vector2(QuestLayouts.ListWidth, height),
            Size = new Vector2(QuestLayouts.ListWidth, height),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(rows);

        for (var index = 0; index < groups.Count; index += 1)
        {
            var group = groups[index];
            var main = group.Definition.Kind == "main";
            var selected = group.Definition.Id == _selectedGroup;
            var top = index * QuestLayouts.RowStride;

            var target = group.Definition.Id;
            var row = PanelGfx.Hit(0f, top, QuestLayouts.ListWidth, QuestLayouts.RowHeight,
                () => Select(target), rows);
            PanelGfx.Image(context.Texture, context.Asset(selected ? "quest-row-selected" : "quest-row"),
                0f, 0f, QuestLayouts.ListWidth, QuestLayouts.RowHeight, row);
            AddPressedLayer(row, context, 0f, 0f, QuestLayouts.ListWidth, QuestLayouts.RowHeight);

            PanelGfx.CenteredAt(main ? "主线" : "支线", 33f, QuestLayouts.RowHeight / 2f, 52f, 16,
                main ? new Color("#ffda88") : new Color("#c2d8c0"), row);
            PanelGfx.Fill(59f, 15f, 1f, QuestLayouts.RowHeight - 30f, Divider, row);
            var right = group.Ready ? QuestLayouts.ReadyIconX : QuestLayouts.ListWidth - 12f;
            var title = PanelGfx.Text(group.Definition.Title, QuestLayouts.TitleX, 0f, QuestLayouts.TitleSize,
                selected ? Colors.White : GameTheme.SecondaryText, row);
            title.ClipText = true;
            title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            title.Size = new Vector2(right - QuestLayouts.TitleX, QuestLayouts.RowHeight);
            title.VerticalAlignment = VerticalAlignment.Center;

            if (group.Ready)
                PanelGfx.Image(context.Texture, context.Asset("quest-ready"),
                    QuestLayouts.ReadyIconX, QuestLayouts.ReadyIconY,
                    QuestLayouts.ReadyIconWidth, QuestLayouts.ReadyIconHeight, row);
        }

        scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, _listScroll);
        scroll.GetVScrollBar().ValueChanged += value => _listScroll = (int)value;
    }

    private void DrawDetail(QuestPanelContext context, IReadOnlyList<QuestJournalView.Group> groups)
    {
        var selected = groups.FirstOrDefault(group => group.Definition.Id == _selectedGroup);
        if (selected is null) return;
        Heading(selected.Definition.Title, QuestLayouts.DetailX, QuestLayouts.DetailWidth);
        var height = QuestLayouts.DetailHeight;

        if (context.Book.AbandonTarget(selected.Definition) is { } quest)
        {
            AddAction(context, "Abandon", "放弃任务", $"放弃「{quest.Title}」并收回任务物品？",
                () => context.Journal.Abandon(selected.Definition, quest.Id));
            height -= QuestLayouts.ActionHeight + 8f;
        }
        else if (DungeonRune.CanClear(context.Journal, selected.Definition.Id))
        {
            var reason = DungeonRune.Unavailable(context.Journal);
            AddAction(context, "UseRune", reason ?? "使用开放之符文",
                $"消耗一枚开放之符文，达成「{selected.Definition.Title}」的地下城目标？奖励需交付后领取。",
                () => DungeonRune.Use(context.Journal, selected.Definition.Id), disabled: reason is not null);
            height -= QuestLayouts.ActionHeight + 8f;
        }

        var detail = new ScrollContainer
        {
            Name = "QuestDetail",
            Position = new Vector2(QuestLayouts.DetailX, QuestLayouts.DetailY),
            Size = new Vector2(QuestLayouts.DetailWidth + QuestLayouts.ScrollGutter, height),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            ClipContents = true,
        };
        detail.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        PanelGfx.StyleScrollBar(detail.GetVScrollBar());
        _content.AddChild(detail);

        var text = QuestJournalView.Text(selected, context.ActorName);
        var font = detail.GetThemeFont("font", "Label");
        const float lineGap = 4f;
        var lineHeight = font.GetHeight(QuestLayouts.DetailTextSize) + lineGap;

        float Measure(string value) => font.GetStringSize(value, HorizontalAlignment.Left, -1,
            QuestLayouts.DetailTextSize).X;
        var lines = QuestTextLayout.Layout(QuestTextLayout.Parts(text), QuestLayouts.DetailWidth, Measure);

        var content = new Control
        {
            CustomMinimumSize = new Vector2(QuestLayouts.DetailWidth, lines.Count * lineHeight - lineGap),
            Size = new Vector2(QuestLayouts.DetailWidth, lines.Count * lineHeight - lineGap),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        detail.AddChild(content);

        for (var index = 0; index < lines.Count; index += 1)
        {
            var line = lines[index];
            foreach (var run in line.Runs)
            {
                if (run.Text.Length == 0) continue;
                PanelGfx.Text(run.Text, run.X, index * lineHeight, QuestLayouts.DetailTextSize,
                    new Color(QuestTextLayout.ColorOf(run.Tone)), content);
            }
        }

        detail.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, _detailScroll);
        detail.GetVScrollBar().ValueChanged += value => _detailScroll = (int)value;
    }

    private void AddAction(QuestPanelContext context, string name, string text, string prompt, Func<bool> apply, bool disabled = false)
    {
        var width = Math.Clamp(text.Length * 20f + 56f, 192f, QuestLayouts.DetailWidth);
        const float height = QuestLayouts.ActionHeight;
        var top = QuestLayouts.DetailY + QuestLayouts.DetailHeight - height;
        var left = QuestLayouts.DetailX + (QuestLayouts.DetailWidth - width) / 2f;
        var button = PanelGfx.Hit(left, top, width, height, () =>
        {
            PanelGfx.Clear(_modal);
            _modal.Visible = true;
            PanelGfx.NativeMessage(context.Texture, context.Asset, prompt, () =>
            {
                try
                {
                    if (!apply()) throw new InvalidOperationException("任务或背包状态已变化，请重新确认。");
                    context.Changed?.Invoke();
                    _detailScroll = 0;
                    Render();
                }
                catch (InvalidOperationException error)
                {
                    PanelGfx.Clear(_modal);
                    PanelGfx.NativeMessage(context.Texture, context.Asset, error.Message, Render, null, _modal);
                }
            }, () => _modal.Visible = false, _modal);
        }, _content, disabled);
        button.Name = name;
        if (disabled) button.Modulate = new Color(0.7f, 0.7f, 0.7f);
        PanelGfx.MenuButton(context.Texture, button);
        PanelGfx.MenuCaption(text, width / 2f, height / 2f, width - 12f, 20, TitleColor, button);
    }

    private void Select(string id)
    {
        if (_context is null) return;
        _selectedGroup = id;
        _detailScroll = 0;
        Render();
    }

    private static void AddPressedLayer(Button button, QuestPanelContext context,
        float x, float y, float width, float height)
    {
        var pressed = new Control
        {
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
        };
        button.AddChild(pressed);
        PanelGfx.Image(context.Texture, context.Asset("quest-row-pressed"), x, y, width, height, pressed);
        button.ButtonDown += () => pressed.Visible = true;
        button.ButtonUp += () => pressed.Visible = false;
        button.MouseExited += () => pressed.Visible = false;
    }
}
