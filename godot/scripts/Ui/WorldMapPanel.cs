using System;
using System.Collections.Generic;
using Godot;
using Inotia4.Domain.World;

namespace Inotia4.Ui;

/// <summary>
/// 世界地图／快速传送大面板：左边是原版竖幅世界地图底图，右边是当前位置与已去过的地点名单。
/// 只给去过的主要地点创建地图标记与名单行；没去过的地点不显示，也不创建任何控件。
/// 当前所在地点会高亮但不能点；其余地点点一次直接传送。
/// 名单显示完整地名，底图用短地名。两处按钮始终指向同一个入口。
/// </summary>
public sealed record WorldMapPanelContext(
    IReadOnlyList<WorldTravelPlace> Places,
    IReadOnlySet<string> Visited,
    string? CurrentPlaceId,
    Func<string, Texture2D?> Texture,
    Func<string, string?> Asset,
    Action<string> Travel);

public partial class WorldMapPanel : Control
{
    private const float DesignWidth = 1024f;

    private const float DesignHeight = 640f;

    private const string MapAsset = "assets/worldmap/worldmap.png";

    // 底图原图 299×384：高度定死，宽度按原比例算，不裁切、不拉伸、不旋转。
    private const float MapSourceWidth = 299f;

    private const float MapSourceHeight = 384f;

    private const float FrameX = 32f;

    private const float FrameY = 84f;

    private const float FrameWidth = 960f;

    private const float FrameHeight = 520f;

    private const float MapX = 60f;

    private const float MapY = 110f;

    private const float MapHeight = 468f;

    private const float MapWidth = MapHeight * MapSourceWidth / MapSourceHeight;

    private const float ColumnX = 452f;

    private const float ColumnWidth = 504f;

    private const float ListTop = 306f;

    private const float ListHeight = 272f;

    private const float RowHeight = 42f;

    private const float RowStride = 46f;

    private const float MapHitSize = 40f;

    private static readonly Color TitleColor = new("#e2cb9e");

    private static readonly Color Gold = new("#f3deb0");

    private static readonly Color BodyColor = new("#e9dfcd");

    private static readonly Color MutedColor = new(1f, 1f, 1f, 0.55f);

    private static readonly Color CurrentColor = new("#ffd98a");

    private static readonly Color ShadowColor = new(0f, 0f, 0f, 0.82f);

    private WorldMapPanelContext? _context;

    private Control _canvas = null!;

    private Control _content = null!;

    private readonly Dictionary<string, Button> _mapButtons = new(StringComparer.Ordinal);

    private readonly Dictionary<string, Button> _rowButtons = new(StringComparer.Ordinal);

    private readonly List<string> _mapOrder = [];

    private readonly List<string> _rowOrder = [];

    private bool _mapDrawn;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;

        _canvas = new Control { Name = "Canvas", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_canvas);

        _content = new Control
        {
            Name = "Content",
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_content);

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

    public void Open(WorldMapPanelContext context)
    {
        _context = context;
        Visible = true;
        LayoutCanvas();
        Render();
    }

    public void Close()
    {
        Visible = false;
        _context = null;
        _mapButtons.Clear();
        _rowButtons.Clear();
        _mapOrder.Clear();
        _rowOrder.Clear();
        _mapDrawn = false;
        PanelGfx.Clear(_content);
    }

    public void Render()
    {
        if (_context is not { } context) return;

        PanelGfx.Clear(_content);
        _mapButtons.Clear();
        _rowButtons.Clear();
        _mapOrder.Clear();
        _rowOrder.Clear();
        _mapDrawn = false;

        PanelGfx.Fill(FrameX + 6, FrameY + 6, FrameWidth - 12, FrameHeight - 12, new Color("#181611ee"), _content);
        PanelGfx.Border(context.Texture, context.Asset, FrameX, FrameY, FrameWidth, FrameHeight, _content);
        DrawMap(context);
        DrawColumn(context);
    }

    private void DrawMap(WorldMapPanelContext context)
    {
        if (PanelGfx.Image(context.Texture, MapAsset, MapX, MapY, MapWidth, MapHeight, _content) is not null)
        {
            _mapDrawn = true;
        }
        else
        {
            PanelGfx.Fill(MapX, MapY, MapWidth, MapHeight, new Color(0.07f, 0.065f, 0.055f, 0.9f), _content);
            var missing = PanelGfx.Centered("世界地图底图缺失", MapX, MapY + MapHeight / 2f - 12f,
                MapWidth, 14, MutedColor, _content);
            Shadowed(missing);
        }

        foreach (var place in context.Places)
        {
            if (!context.Visited.Contains(place.Id)) continue;

            var isCurrent = place.Id == context.CurrentPlaceId;
            var cx = MapX + place.WorldX * MapWidth;
            var cy = MapY + place.WorldY * MapHeight;
            var button = PanelGfx.Hit(cx - MapHitSize / 2f, cy - MapHitSize / 2f,
                MapHitSize, MapHitSize, () => context.Travel(place.Id), _content,
                disabled: isCurrent, hitRadius: MapHitSize / 2f);
            button.Name = $"MapNode_{place.Id}";
            _mapButtons[place.Id] = button;
            _mapOrder.Add(place.Id);

            button.TooltipText = place.Name;
            var center = MapHitSize / 2f;
            var outline = new Color("#291c10");
            var accent = isCurrent ? new Color("#91f7df") : CurrentColor;
            if (isCurrent)
                Diamond(button, center, center, 20f, outline);
            Diamond(button, center, center, isCurrent ? 17f : 14f, isCurrent ? accent : outline);
            var core = Diamond(button, center, center, isCurrent ? 11f : 9f, isCurrent ? outline : accent);
            if (isCurrent) Diamond(button, center, center, 6f, accent);

            var width = place.MapLabel.Length * 14f + 8f;
            var labelX = Math.Clamp(cx, MapX + width / 2f + 3f, MapX + MapWidth - width / 2f - 3f) - cx + center;
            PanelGfx.Fill(labelX - width / 2f, center + 10f, width, 19f, new Color("#201911e5"), button);
            var label = PanelGfx.CenteredAt(place.MapLabel, labelX, center + 19f, width, 13,
                isCurrent ? accent : BodyColor, button);
            label.Name = "Caption";
            Shadowed(label);
            if (!isCurrent)
            {
                button.MouseEntered += () => core.Color = Colors.White;
                button.MouseExited += () => core.Color = accent;
            }
        }
    }

    private void DrawColumn(WorldMapPanelContext context)
    {
        var title = PanelGfx.Text("世界地图", ColumnX, 108f, 26, TitleColor, _content);
        Shadowed(title);
        var subtitle = PanelGfx.Text("上北下南　·　地点按区域示意", ColumnX, 145f, 14, MutedColor, _content);
        Shadowed(subtitle);

        DrawCurrentCard(context);

        var hint = PanelGfx.Text("点一下地图标记或右侧名单，立即前往。", ColumnX, 250f, 14, MutedColor, _content);
        Shadowed(hint);

        var header = PanelGfx.Text("已去过的地点", ColumnX, 280f, 18, TitleColor, _content);
        Shadowed(header);

        var visited = new List<WorldTravelPlace>();
        foreach (var place in context.Places)
            if (context.Visited.Contains(place.Id))
                visited.Add(place);

        if (visited.Count == 0)
        {
            var empty = new Label
            {
                Text = "还没有去过主要地点。\n\n走到城镇、据点、关口、神殿或大区域入口后，这里才会出现可传送的地点。",
                Position = new Vector2(ColumnX + 12f, ListTop + 26f),
                Size = new Vector2(ColumnWidth - 24f, 0f),
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            empty.AddThemeFontSizeOverride("font_size", 15);
            empty.AddThemeColorOverride("font_color", MutedColor);
            _content.AddChild(empty);
            return;
        }

        var scroll = new ScrollContainer
        {
            Name = "Places",
            Position = new Vector2(ColumnX, ListTop),
            Size = new Vector2(ColumnWidth, ListHeight),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            ClipContents = true,
            MouseFilter = MouseFilterEnum.Pass,
        };
        scroll.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        var bar = scroll.GetVScrollBar();
        if (bar is not null) bar.Modulate = new Color(1f, 1f, 1f, 0f);
        _content.AddChild(scroll);

        var height = Math.Max(0f, visited.Count * RowStride - 4f);
        var rows = new Control
        {
            Name = "Rows",
            CustomMinimumSize = new Vector2(ColumnWidth, height),
            Size = new Vector2(ColumnWidth, height),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(rows);
        DrawRows(context, visited, rows);
    }

    private void DrawCurrentCard(WorldMapPanelContext context)
    {
        const float top = 174f;
        const float height = 68f;
        WorldTravelPlace? current = null;
        if (context.CurrentPlaceId is { } id)
        {
            foreach (var place in context.Places)
            {
                if (place.Id != id) continue;
                current = place;
                break;
            }
        }
        var accent = current is not null ? CurrentColor : new Color(1f, 1f, 1f, 0.2f);

        PanelGfx.Fill(ColumnX, top, ColumnWidth, height, new Color(0.07f, 0.06f, 0.05f, 0.88f), _content);
        PanelGfx.Fill(ColumnX, top, 4f, height, accent, _content);

        var caption = PanelGfx.Text("当前位置", ColumnX + 16f, top + 9f, 13, MutedColor, _content);
        Shadowed(caption);

        var name = PanelGfx.Text(current?.Name ?? "不在主要地点", ColumnX + 16f, top + 28f, 20,
            current is not null ? CurrentColor : BodyColor, _content);
        Shadowed(name);

        if (current is not null)
        {
            var note = PanelGfx.Right("当前所在地", ColumnX + ColumnWidth - 14f, top + 26f, 13,
                MutedColor, _content, 110f);
            Shadowed(note);
        }
    }

    private void DrawRows(WorldMapPanelContext context, IReadOnlyList<WorldTravelPlace> visited, Control rows)
    {
        for (var index = 0; index < visited.Count; index += 1)
        {
            var place = visited[index];
            var isCurrent = place.Id == context.CurrentPlaceId;
            var top = index * RowStride;
            var id = place.Id;

            var row = PanelGfx.Hit(0f, top, ColumnWidth, RowHeight, () => context.Travel(id), rows,
                disabled: isCurrent);
            row.Name = $"PlaceRow_{place.Id}";
            _rowButtons[id] = row;
            _rowOrder.Add(id);

            PanelGfx.Fill(2f, 3f, ColumnWidth - 4f, RowHeight - 6f,
                isCurrent
                    ? new Color(0.97f, 0.8f, 0.52f, 0.18f)
                    : new Color(1f, 0.93f, 0.8f, 0.05f), row);
            PanelGfx.Fill(2f, 3f, 4f, RowHeight - 6f,
                isCurrent ? CurrentColor : new Color(0.97f, 0.82f, 0.54f, 0.35f), row);

            if (!isCurrent)
            {
                var hover = new ColorRect
                {
                    Position = new Vector2(2f, 3f),
                    Size = new Vector2(ColumnWidth - 4f, RowHeight - 6f),
                    Color = new Color(1f, 0.94f, 0.82f, 0.09f),
                    MouseFilter = MouseFilterEnum.Ignore,
                    Visible = false,
                };
                row.AddChild(hover);
                row.MouseEntered += () => hover.Visible = true;
                row.MouseExited += () => hover.Visible = false;
            }

            var label = PanelGfx.Text(place.Name, 16f, (RowHeight - 18f) / 2f, 17,
                isCurrent ? CurrentColor : BodyColor, row);
            label.Size = new Vector2(ColumnWidth - 110f, 26f);
            label.ClipText = true;
            Shadowed(label);

            var tag = PanelGfx.Right(isCurrent ? "当前" : "传送", ColumnWidth - 10f, 11f, 13,
                isCurrent ? CurrentColor : MutedColor, row, 64f);
            Shadowed(tag);
        }
    }

    private static ColorRect Diamond(Control parent, float cx, float cy, float size, Color color)
    {
        var rect = new ColorRect
        {
            Color = color,
            Size = new Vector2(size, size),
            Position = new Vector2(cx - size / 2f, cy - size / 2f),
            PivotOffset = new Vector2(size / 2f, size / 2f),
            Rotation = MathF.PI / 4f,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        parent.AddChild(rect);
        return rect;
    }

    private static void Shadowed(Control control)
    {
        control.AddThemeColorOverride("font_shadow_color", ShadowColor);
        control.AddThemeConstantOverride("shadow_offset_x", 1);
        control.AddThemeConstantOverride("shadow_offset_y", 1);
    }

    // ---- 无头自检用的只读入口 ----

    public IReadOnlyList<string> MapNodeIds => _mapOrder;

    public IReadOnlyList<string> ListRowIds => _rowOrder;

    public string? DebugCurrentPlaceId => _context?.CurrentPlaceId;

    public bool DebugMapDrawn => _mapDrawn;

    internal IEnumerable<string> CheckMapMarkers()
    {
        var targets = new List<(string Id, Rect2 Hit, Rect2 Caption)>();
        var bounds = new Rect2(MapX, MapY, MapWidth, MapHeight);
        foreach (var (id, button) in _mapButtons)
        {
            var hit = button.GetRect();
            var label = button.GetNode<Label>("Caption");
            var caption = new Rect2(hit.Position + label.Position, label.Size);
            if (!bounds.Encloses(hit) || !bounds.Encloses(caption)) yield return $"{id} 超出地图";
            var icon = new Rect2(hit.GetCenter() - new Vector2(10, 10), new Vector2(20, 20));
            foreach (var other in targets)
            {
                if (hit.GetCenter().DistanceTo(other.Hit.GetCenter()) < MapHitSize ||
                    caption.Intersects(other.Caption) || icon.Intersects(other.Caption) ||
                    new Rect2(other.Hit.GetCenter() - new Vector2(10, 10), new Vector2(20, 20)).Intersects(caption))
                    yield return $"{id} 与 {other.Id} 标记重叠";
            }
            targets.Add((id, hit, caption));
        }
    }

    public bool DebugMapNodeDisabled(string id) =>
        _mapButtons.TryGetValue(id, out var button) && button.Disabled;

    public bool DebugListRowDisabled(string id) =>
        _rowButtons.TryGetValue(id, out var button) && button.Disabled;

    public bool TryMapNodeCenter(string id, out Vector2 viewportPoint)
    {
        if (_mapButtons.TryGetValue(id, out var button) && button.Visible && button.IsInsideTree())
        {
            viewportPoint = button.GetGlobalTransformWithCanvas() * (button.Size / 2f);
            return true;
        }

        viewportPoint = default;
        return false;
    }

    public bool TryListRowCenter(string id, out Vector2 viewportPoint)
    {
        if (_rowButtons.TryGetValue(id, out var button) && button.Visible && button.IsInsideTree())
        {
            viewportPoint = button.GetGlobalTransformWithCanvas() * (button.Size / 2f);
            return true;
        }

        viewportPoint = default;
        return false;
    }

    public bool ClickMapNode(string id) => PressIfEnabled(_mapButtons, id);

    public bool ClickListRow(string id) => PressIfEnabled(_rowButtons, id);

    private static bool PressIfEnabled(Dictionary<string, Button> buttons, string id)
    {
        if (!buttons.TryGetValue(id, out var button) || button.Disabled) return false;
        button.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }
}
