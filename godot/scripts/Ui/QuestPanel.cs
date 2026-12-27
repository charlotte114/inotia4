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

    private static readonly Color TitleColor = new("#e2cb9e");

    private QuestPanelContext? _context;

    private Control _canvas = null!;

    private Control _content = null!;

    private Control _tabs = null!;

    private Control _modal = null!;
    private Button? _action;
    private string? _selectedGroup;

    private bool _detailVisible;

    private int _listScroll;

    private int _detailScroll;

    private ScrollContainer? _detail;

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
        _detailVisible = false;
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
        _detailVisible = false;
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
        _detail = null;
        _action = null;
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
            _detailVisible = groups.Count > 0;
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
                new Color("#d7c6a8"), _content);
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

    private void DrawList(QuestPanelContext context, IReadOnlyList<QuestJournalView.Group> groups)
    {
        var scroll = new ScrollContainer
        {
            Name = "QuestList",
            Position = new Vector2(QuestLayouts.ListX, QuestLayouts.ListY),
            Size = new Vector2(QuestLayouts.ListWidth, QuestLayouts.ListHeight),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            ClipContents = true,
        };
        scroll.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        HideScrollBar(scroll);
        _content.AddChild(scroll);

        var height = Math.Max(0f, groups.Count * QuestLayouts.RowStride - 8f);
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

            if (main)
                PanelGfx.Image(context.Texture, context.Asset("quest-main"),
                    QuestLayouts.MainIconX, QuestLayouts.MainIconY,
                    QuestLayouts.MainIconWidth, QuestLayouts.MainIconHeight, row);

            var titleX = main ? 70f : 10f;
            var titleWidth = group.Ready
                ? (main ? 381f : 441f)
                : (main ? 434f : 494f);
            PanelGfx.Text(group.Definition.Title, titleX, QuestLayouts.TitleTop,
                QuestLayouts.TitleSize, TitleColor, row)
                .Size = new Vector2(titleWidth, 0f);

            if (group.Ready)
                PanelGfx.Image(context.Texture, context.Asset("quest-ready"),
                    QuestLayouts.ReadyIconX, QuestLayouts.ReadyIconY,
                    QuestLayouts.ReadyIconWidth, QuestLayouts.ReadyIconHeight, row);
        }

        scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, _listScroll);
        scroll.GetVScrollBar().ValueChanged += value =>
        {
            if ((int)value == _listScroll) return;
            _listScroll = (int)value;
            _detailVisible = false;
            if (_detail is { }) _detail.Visible = false;
            if (_action is { }) _action.Visible = false;
        };
    }

    private void DrawDetail(QuestPanelContext context, IReadOnlyList<QuestJournalView.Group> groups)
    {
        var selected = groups.FirstOrDefault(group => group.Definition.Id == _selectedGroup);
        if (selected is null || !_detailVisible) return;

        if (context.Book.AbandonTarget(selected.Definition) is { } quest)
            AddAction(context, "Abandon", "放弃任务", $"放弃「{quest.Title}」并收回任务物品？",
                () => context.Journal.Abandon(selected.Definition, quest.Id));
        else if (DungeonRune.CanClear(context.Journal, selected.Definition.Id))
        {
            var reason = DungeonRune.Unavailable(context.Journal);
            AddAction(context, "UseRune", reason ?? "使用开放之符文",
                $"消耗一枚开放之符文，达成「{selected.Definition.Title}」的地下城目标？奖励需交付后领取。",
                () => DungeonRune.Use(context.Journal, selected.Definition.Id), disabled: reason is not null);
        }

        _detail = new ScrollContainer
        {
            Name = "QuestDetail",
            Position = new Vector2(QuestLayouts.DetailX, QuestLayouts.DetailY),
            Size = new Vector2(QuestLayouts.DetailWidth, QuestLayouts.DetailHeight - (_action is null ? 0f : 56f)),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            ClipContents = true,
        };
        _detail.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        HideScrollBar(_detail);
        _content.AddChild(_detail);

        var text = QuestJournalView.Text(selected, context.ActorName);
        var probe = new Label { Text = string.Empty, MouseFilter = MouseFilterEnum.Ignore };
        probe.AddThemeFontSizeOverride("font_size", QuestLayouts.DetailTextSize);
        _content.AddChild(probe);
        var font = probe.GetThemeFont("font");
        var lineHeight = font.GetHeight(QuestLayouts.DetailTextSize) + 5f;
        probe.QueueFree();

        float Measure(string value) => font.GetStringSize(value, HorizontalAlignment.Left, -1,
            QuestLayouts.DetailTextSize).X;
        var lines = QuestTextLayout.Layout(QuestTextLayout.Parts(text), QuestLayouts.DetailWidth, Measure);

        var content = new Control
        {
            CustomMinimumSize = new Vector2(QuestLayouts.DetailWidth, lines.Count * lineHeight - 5f),
            Size = new Vector2(QuestLayouts.DetailWidth, lines.Count * lineHeight - 5f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _detail.AddChild(content);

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

        _detail.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, _detailScroll);
        _detail.GetVScrollBar().ValueChanged += value => _detailScroll = (int)value;
    }

    private void AddAction(QuestPanelContext context, string name, string text, string prompt, Func<bool> apply, bool disabled = false)
    {
        const float width = QuestLayouts.DetailWidth;
        const float height = 48f;
        var top = QuestLayouts.DetailY + QuestLayouts.DetailHeight - height;
        var button = PanelGfx.Hit(QuestLayouts.DetailX, top, width, height, () =>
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
        _action = button;
    }

    private void Select(string id)
    {
        if (_context is null) return;
        _selectedGroup = id;
        _detailVisible = true;
        _detailScroll = 0;
        _detail = null;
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

    private static void HideScrollBar(ScrollContainer scroll)
    {
        var bar = scroll.GetVScrollBar();
        if (bar is not null) bar.Modulate = new Color(1f, 1f, 1f, 0f);
    }
}
