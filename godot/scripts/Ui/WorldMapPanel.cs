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
    MapGuide Guide,
    Action<Node2D> BuildTerrain,
    IReadOnlyList<WorldTravelPlace> Places,
    IReadOnlySet<string> Visited,
    string? CurrentPlaceId,
    Func<string, Texture2D?> Texture,
    Func<string, string?> Asset,
    Action<string> Travel,
    Func<string, MapDetails> Details);

public partial class WorldMapPanel : Control
{
    private const float DesignWidth = 1024f;

    private const float DesignHeight = 640f;

    internal const string MapAsset = "assets/worldmap/worldmap.png";

    // 底图原图 299×384：高度定死，宽度按原比例算，不裁切、不拉伸、不旋转。
    private const float MapSourceWidth = 299f;

    private const float MapSourceHeight = 384f;

    private const float FrameX = 22f;
    private const float FrameY = 54f;
    private const float FrameWidth = 980f;
    private const float FrameHeight = 568f;
    private const float MapX = 74f;
    private const float MapY = 80f;
    private const float MapHeight = 516f;
    private const float MapWidth = MapHeight * MapSourceWidth / MapSourceHeight;
    private const float ColumnX = 528f;
    private const float ColumnWidth = 440f;
    private const float ListTop = 326f;
    private const float ListHeight = 271f;
    private const float RowHeight = 42f;
    private const float RowStride = 46f;
    private const float MapHitSize = 40f;
    private LandmarkKind? _filter;

    private static readonly Color FrameColor = GameTheme.SecondaryText;

    private static readonly Color TitleColor = GameTheme.PrimaryText;

    private static readonly Color BodyColor = GameTheme.SecondaryText;

    private static readonly Color MutedColor = GameTheme.MutedText;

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
    private TravelSuggestion? _suggestion;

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
        _local = true;
        _zoom = 1;
        _offset = Vector2.Zero;
        _showMarkers = false;
        _filter = null;
        _objectiveIndex = Math.Max(0, context.Guide.Objectives.FindIndex(o => o.QuestId == _selectedQuest));
        Visible = true;
        LayoutCanvas();
        Render();
    }

    public void Close()
    {
        ClearMapView();
        Visible = false;
        _selectedQuest = Objective?.QuestId;
        _context = null;
        _mapButtons.Clear();
        _rowButtons.Clear();
        _mapOrder.Clear();
        _rowOrder.Clear();
        _mapDrawn = false;
        PanelGfx.Clear(_content);
        _terrain?.QueueFree();
        _terrain = null;
    }

    public void Render()
    {
        if (_context is not { } context) return;

        ClearMapView();
        PanelGfx.Clear(_content);
        _mapButtons.Clear();
        _rowButtons.Clear();
        _mapOrder.Clear();
        _rowOrder.Clear();
        _mapDrawn = false;

        PanelGfx.Fill(FrameX + 6, FrameY + 6, FrameWidth - 12, FrameHeight - 12, new Color("#181611ee"), _content);
        PanelGfx.Border(context.Texture, context.Asset, FrameX, FrameY, FrameWidth, FrameHeight, _content);
        PanelGfx.Fill(512, 84, 1, 508, new Color("#82705280"), _content);
        DrawHeading();
        if (_local)
            DrawLocal(context);
        else
        {
            _suggestion = context.Guide.SuggestTravel(Objective, context.Places, context.Visited);
            DrawMap(context);
            DrawColumn(context);
        }
    }

    private void DrawMap(WorldMapPanelContext context)
    {
        MapMat(new Vector2(MapX, MapY), new Vector2(MapWidth, MapHeight));
        var layer = CreateMapView();
        if (PanelGfx.Image(context.Texture, MapAsset, 0, 0, MapWidth, MapHeight, layer) is not null)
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
            var target = _suggestion?.Place.Id == place.Id;
            var cx = place.WorldX * MapWidth;
            var cy = place.WorldY * MapHeight;
            var button = PanelGfx.Hit(cx - MapHitSize / 2f, cy - MapHitSize / 2f,
                MapHitSize, MapHitSize, () => context.Travel(place.Id), layer,
                disabled: isCurrent, hitRadius: MapHitSize / 2f);
            button.Name = $"MapNode_{place.Id}";
            _mapButtons[place.Id] = button;
            _mapOrder.Add(place.Id);

            button.TooltipText = $"{place.Name} · {KindName(place.Kind)}";
            var center = MapHitSize / 2f;
            var accent = isCurrent ? PlayerColor : target ? GoalColor : KindColor(place.Kind);
            var core = Symbol(button, KindName(place.Kind), center, center, accent, isCurrent || target);

            var width = place.MapLabel.Length * 14f + 8f;
            var labelX = Math.Clamp(cx, width / 2f + 3f, MapWidth - width / 2f - 3f) - cx + center;
            PanelGfx.Fill(labelX - width / 2f, center + 10f, width, 19f, new Color("#201911e5"), button);
            var label = PanelGfx.CenteredAt(place.MapLabel, labelX, center + 19f, width, 13,
                isCurrent || target ? accent : BodyColor, button);
            label.Name = "Caption";
            Shadowed(label);
            var focus = new Control { Name = "Focus", Visible = false, MouseFilter = MouseFilterEnum.Ignore };
            button.AddChild(focus);
            focus.Draw += () =>
            {
                var bounds = new Rect2(7, 7, 26, 24);
                focus.DrawRect(bounds, Ink, false, 4);
                focus.DrawRect(bounds, CurrentColor, false, 2);
            };
            button.MouseEntered += () =>
            {
                if (_pointers.Count > 0) return;
                core.Modulate = PlayerColor;
                focus.Visible = true;
                if (_rowButtons.TryGetValue(place.Id, out var row)) HighlightRow(row, true);
            };
            button.MouseExited += () =>
            {
                core.Modulate = accent;
                focus.Visible = false;
                if (_rowButtons.TryGetValue(place.Id, out var row)) HighlightRow(row, false);
            };
        }
    }

    private void DrawColumn(WorldMapPanelContext context)
    {
        var help = _suggestion is { } suggestion
            ? suggestion.Changes == 0 ? $"任务地点可直达  ·  {suggestion.Place.Name}"
                : $"建议传送到{suggestion.Place.Name}  ·  再步行换图约 {suggestion.Changes} 次"
            : Objective?.MapId is { } target
                ? $"任务地点  {context.Guide.NameOf(target)}  ·  详见区域图"
                : "上北下南，点击已到访的地点传送。";
        DrawTask(context, help);
        PanelGfx.Text("传送地点", ColumnX, 239, 17, TitleColor, _content);
        PanelGfx.Right($"已到访  {context.Visited.Count} / {context.Places.Count}", ColumnX + ColumnWidth, 240, 15,
            MutedColor, _content);
        // 筛选仅收窄右栏，不隐藏已解锁的图标。
        LandmarkKind?[] categories = [null, LandmarkKind.Fort, LandmarkKind.Village, LandmarkKind.Wild, LandmarkKind.Sanctum];
        var width = ColumnWidth / categories.Length;
        for (var i = 0; i < categories.Length; i++)
        {
            var kind = categories[i];
            Tab(ColumnX + i * width, 273, width, kind is { } k ? KindName(k) : "全部",
                $"Filter_{kind?.ToString() ?? "All"}", _filter == kind, () => _filter = kind);
        }

        var visited = new List<WorldTravelPlace>();
        foreach (var place in context.Places)
            if (context.Visited.Contains(place.Id) && (_filter is null || place.Kind == _filter))
            {
                if (_suggestion?.Place.Id == place.Id) visited.Insert(0, place);
                else visited.Add(place);
            }

        if (visited.Count == 0)
        {
            var empty = new Label
            {
                Text = _filter is { } chosen ? $"尚未到访{KindName(chosen)}类地点。" :
                    "还没有去过主要地点。\n\n走到城镇、据点、关口、神殿或大区域入口后，这里才会出现可传送的地点。",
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
        if (bar is not null) bar.Modulate = FrameColor;
        _content.AddChild(scroll);

        var height = Math.Max(0f, visited.Count * RowStride - 4f);
        var rows = new Control
        {
            Name = "Rows",
            CustomMinimumSize = new Vector2(ColumnWidth - 16, height),
            Size = new Vector2(ColumnWidth - 16, height),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(rows);
        DrawRows(context, visited, rows);
    }

    private void DrawRows(WorldMapPanelContext context, IReadOnlyList<WorldTravelPlace> visited, Control rows)
    {
        for (var index = 0; index < visited.Count; index += 1)
        {
            var place = visited[index];
            var isCurrent = place.Id == context.CurrentPlaceId;
            var top = index * RowStride;
            var id = place.Id;

            var row = PanelGfx.Hit(0f, top, ColumnWidth - 82, RowHeight, () => context.Travel(id), rows,
                disabled: isCurrent);
            row.Name = $"PlaceRow_{place.Id}";
            _rowButtons[id] = row;
            _rowOrder.Add(id);

            var target = _suggestion?.Place.Id == place.Id;
            var color = isCurrent ? PlayerColor : target ? GoalColor : KindColor(place.Kind);
            RowSurface(row, isCurrent ? PlayerColor : target ? GoalColor : null);
            Symbol(row, KindName(place.Kind), 24, RowHeight / 2, color, false);

            var label = PanelGfx.Text(place.Name, 46f, 8f, 17,
                isCurrent ? PlayerColor : BodyColor, row);
            label.Size = new Vector2(ColumnWidth - 195f, 26f);
            label.ClipText = true;
            Shadowed(label);

            var tag = PanelGfx.Right(isCurrent ? "当前" : target ? "推荐传送" : "传送", ColumnWidth - 94f, 10f, 15,
                isCurrent ? PlayerColor : target ? GoalColor : GameTheme.PrimaryText, row, 86f);
            Shadowed(tag);
            var info = PanelGfx.Hit(ColumnWidth - 78, top, 62, RowHeight,
                () => ShowDetails(place.EntryMapId), rows);
            info.Name = $"Details_{id}";
            RowSurface(info);
            PanelGfx.CenteredAt("详情", 31, 21, 60, 15, TitleColor, info);

            var pin = _mapButtons[id];
            var focus = pin.GetNode<Control>("Focus");
            void Preview()
            {
                focus.Visible = true;
                HighlightRow(row, true, reveal: false);
                var position = pin.GetRect().GetCenter() * _zoom + _offset;
                if (_zoom > 1 && !new Rect2(Vector2.Zero, MapExtent).Grow(-32 * _zoom).HasPoint(position))
                {
                    _offset += MapExtent / 2 - position;
                    ApplyView();
                }
            }
            void ClearPreview()
            {
                focus.Visible = false;
                HighlightRow(row, false);
            }
            row.MouseEntered += Preview;
            info.MouseEntered += Preview;
            row.MouseExited += ClearPreview;
            info.MouseExited += ClearPreview;
        }
    }

    private void ShowDetails(string mapId)
    {
        if (_context is not { } context) return;
        CancelGesture();
        var data = context.Details(mapId);
        var modal = new Control
        {
            Name = "PlaceDetails", Size = _content.Size, MouseFilter = MouseFilterEnum.Stop,
        };
        _content.AddChild(modal);
        PanelGfx.Fill(FrameX + 10, FrameY + 10, FrameWidth - 20, FrameHeight - 20, new Color("#00000099"), modal);
        const float x = 263, y = 114, w = 498;
        Surface(modal, new Rect2(x, y, w, 440), new Color("#181510"), new Color("#a48a60"));
        var back = PanelGfx.Hit(x + w - 106, y + 11, 92, 44, () => CloseDetails(), modal);
        back.Name = "Return";
        PanelGfx.MenuAction(context.Texture, back, "返回", 16);
        var title = PanelGfx.Text(data.Name, x + 22, y + 16, 21, GameTheme.PrimaryText, modal);
        Clip(title, w - 140, 33);
        PanelGfx.Fill(x + 22, y + 62, w - 44, 1, new Color("#685339"), modal);
        var list = new ScrollContainer
        {
            Position = new Vector2(x + 22, y + 73), Size = new Vector2(w - 44, 341),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        modal.AddChild(list);
        var rows = new Control { MouseFilter = MouseFilterEnum.Ignore };
        list.AddChild(rows);
        var top = 0;
        void Section(string heading, string note)
        {
            PanelGfx.Text(heading, 0, top, 17, TitleColor, rows);
            PanelGfx.Right(note, 427, top + 2, 15, MutedColor, rows);
            top += 35;
        }
        void Entry(string name, string tag, string? kind = null)
        {
            if (kind is not null) Symbol(rows, kind, 13, top + 12, FacilityColor(kind));
            var start = kind is null ? 0 : 34;
            Clip(PanelGfx.Text(name, start, top, 16, BodyColor, rows), 266 - start, 26);
            PanelGfx.Right(tag, 427, top, 15, GateColor, rows, 157);
            top += 33;
        }
        var enemies = data.Enemies;
        var range = enemies.Length == 0 ? "" : enemies[0].Level == enemies[^1].Level
            ? $"等级 {enemies[0].Level}" : $"等级 {enemies[0].Level} – {enemies[^1].Level}";
        Section("常见怪物", range);
        if (enemies.Length == 0) Entry("暂无常规怪物", "");
        foreach (var enemy in enemies) Entry(enemy.Name, $"等级 {enemy.Level}");
        top += 16;
        Section("商店与设施", "所在位置");
        if (data.Facilities.Length == 0) Entry("暂无已知设施", "");
        foreach (var item in data.Facilities)
            Entry(item.Name == item.Kind ? item.Name : $"{item.Kind}  ·  {item.Name}", item.Via ?? "本图", item.Kind);
        rows.CustomMinimumSize = new Vector2(430, top);
    }

    internal bool CloseDetails()
    {
        if (_content.GetNodeOrNull<Control>("PlaceDetails") is not { } modal) return false;
        _content.RemoveChild(modal);
        modal.QueueFree();
        return true;
    }

    private void MapMat(Vector2 origin, Vector2 extent)
    {
        var mat = new Control { Position = origin, Size = extent, MouseFilter = MouseFilterEnum.Ignore };
        _content.AddChild(mat);
        mat.Draw += () =>
        {
            var map = new Rect2(Vector2.Zero, extent);
            mat.DrawRect(map.Grow(6), new Color("#0d0c0a"));
            mat.DrawRect(map.Grow(4), new Color("#695a42"), false);
            foreach (var x in new[] { -1, 1 })
            foreach (var y in new[] { -1, 1 })
            {
                var corner = new Vector2(x < 0 ? -4 : extent.X + 4, y < 0 ? -4 : extent.Y + 4);
                mat.DrawLine(corner, corner - new Vector2(20 * x, 0), FrameColor, 2);
                mat.DrawLine(corner, corner - new Vector2(0, 20 * y), FrameColor, 2);
            }
        };
    }

    private static void Surface(Control parent, Rect2 bounds, Color fill, Color border)
    {
        using var skin = new StyleBoxFlat { BgColor = fill, BorderColor = border };
        skin.SetBorderWidthAll(1);
        skin.SetCornerRadiusAll(5);
        var panel = new Panel
        {
            Position = bounds.Position, Size = bounds.Size, MouseFilter = MouseFilterEnum.Ignore,
        };
        panel.AddThemeStyleboxOverride("panel", skin);
        parent.AddChild(panel);
    }

    private static void HighlightRow(Button row, bool active, bool reveal = true)
    {
        if (!row.IsInsideTree()) return;
        var outline = row.GetNodeOrNull<Control>("Outline");
        if (outline is null)
        {
            if (!active) return;
            outline = new Control { Name = "Outline", MouseFilter = MouseFilterEnum.Ignore };
            row.AddChild(outline);
            Surface(outline, new Rect2(Vector2.Zero, row.Size), new Color("#ffcf711b"), CurrentColor);
        }
        outline.Visible = active;
        if (active && reveal && row.GetParent().GetParent() is ScrollContainer scroll)
            scroll.EnsureControlVisible(row);
    }

    private static void RowSurface(Button row, Color? emphasis = null)
    {
        var fill = emphasis == PlayerColor ? new Color("#443627") :
            emphasis == GoalColor ? new Color("#493221") : new Color("#29251feb");
        Surface(row, new Rect2(Vector2.Zero, row.Size), fill, emphasis?.Darkened(.45f) ?? new Color("#423c32"));
        if (row.Disabled) return;
        row.MouseEntered += () => row.Modulate = new Color(1.32f, 1.32f, 1.32f);
        row.MouseExited += () => row.Modulate = Colors.White;
    }

    private void Tab(float x, float y, float width, string caption, string name, bool selected, Action select)
    {
        var tab = PanelGfx.Hit(x, y, width, 43, () =>
        {
            select();
            Callable.From(Render).CallDeferred();
        }, _content, disabled: selected);
        tab.Name = name;
        if (selected) PanelGfx.Fill(1, 0, width - 2, 41, new Color("#e7bc6721"), tab);
        PanelGfx.Fill(0, 41, width, selected ? 2 : 1, selected ? CurrentColor : new Color("#61533c"), tab);
        PanelGfx.CenteredAt(caption, width / 2, 20, width - 4, 17, selected ? CurrentColor : MutedColor, tab);
    }

    private static string KindName(LandmarkKind kind) => kind switch
    {
        LandmarkKind.Fort => "城关", LandmarkKind.Village => "聚落",
        LandmarkKind.Wild => "野外", _ => "殿堂",
    };

    private static Color KindColor(LandmarkKind kind) => kind switch
    {
        LandmarkKind.Fort => new("#ffdb8e"), LandmarkKind.Village => new("#ffb69a"),
        LandmarkKind.Wild => new("#c8bf87"), _ => new("#d8c1bf"),
    };

    // 每格 2 个设计像素。图上和名单共用同一份 8×8 图案，浅色为高光，深色为背光。
    private static readonly Dictionary<string, string[]> Symbols = new()
    {
        ["城关"] = [ "#..##..#", "#..##..#", "########", "+##++##+", "+######+", "+##..##+", "+##..##+", "++++++++" ],
        ["聚落"] = [ "....#...", "...###..", "..#####.", ".######+", "###+++++", ".#.#.#+.", ".###.#+.", ".+++.++." ],
        ["野外"] = [ "..#.....", ".###..#.", "..#..###", ".###..#.", "####+###", ".+#..+#.", "..+...+.", ".++++++." ],
        ["殿堂"] = [ "...##...", "..####..", ".##++##.", "##....##", "#+....+#", "#+....+#", "#+....+#", "##....##" ],
        ["商店"] = [ ".######.", ".#+##+#.", "##+##+##", "##.##.##", ".+....+.", ".+.##.+.", ".######.", ".++++++." ],
        ["旅店"] = [ "........", "#.......", "#.##....", "#.##++++", "#++++++#", "########", "+......+", "........" ],
        ["融合"] = [ "..####..", "...#+...", "...#+...", "..#..+..", ".#..##+.", ".#####+.", ".#+++++.", "..++++.." ],
        ["复活"] = [ "...##...", "...##...", ".######.", ".######.", "...##...", "...##...", "...++...", "........" ],
        ["宝箱"] = [ "........", ".######.", "##++++##", "#++++++#", "###..###", "#..##..#", "#++++++#", "########" ],
        ["泉水"] = [ "...#....", "...##...", "..###+..", ".#####+.", ".#.###+.", ".#..##+.", "..++++..", "........" ],
        ["拔剑"] = [ "......##", ".....##+", "....##+.", ".#.##+..", "..##+...", "..+#....", ".+#.#...", "##......" ],
        ["接取"] = [ "...##...", "...##...", "...##...", "...##...", "...++...", "........", "...##...", "...++..." ],
        ["交付"] = [ "..####..", ".##..##.", ".....#+.", "....#+..", "...#+...", "........", "...##...", "...++..." ],
    };

    private static Control Symbol(Control parent, string kind, float x, float y, Color color, bool highlight = false)
    {
        var icon = new Control
        {
            Name = "Symbol", Position = new Vector2(x - 10, y - 10), Size = new Vector2(20, 20),
            MouseFilter = MouseFilterEnum.Ignore, Modulate = color,
        };
        parent.AddChild(icon);
        icon.Draw += () =>
        {
            icon.DrawRect(new Rect2(0, 0, 20, 20), new Color("#161313"));
            if (highlight) icon.DrawRect(new Rect2(0, 0, 20, 20), Colors.White, false, 2);
            var rows = Symbols[kind];
            for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
            {
                var cell = rows[r][c];
                if (cell == '.') continue;
                icon.DrawRect(new Rect2(2 + c * 2, 2 + r * 2, 2, 2),
                    cell == '#' ? Colors.White : new Color("#afaaa6"));
            }
        };
        return icon;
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
        var bounds = new Rect2(Vector2.Zero, MapExtent);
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
