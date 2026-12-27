using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain.World;

namespace Inotia4.Ui;

public partial class WorldMapPanel
{
    private static readonly Color PlayerColor = new("#fff3d4");
    private static readonly Color GoalColor = new("#ffa45a");
    private static readonly Color GateColor = new("#dcb482");
    private static readonly Color Ink = new("#221c14");

    private bool _local;
    private bool _showMarkers;
    private string? _selectedQuest;
    private SubViewport? _terrain;
    private int _objectiveIndex;
    private MapObjective? Objective => _context?.Guide.Objectives.ElementAtOrDefault(_objectiveIndex);

    internal bool LocalVisible => _local && IsOpen;
    internal MapObjective? DebugObjective => Objective;
    internal int DebugGateCount => _context?.Guide.Gates.Length ?? 0;

    private void DrawHeading()
    {
        if (_context is not { } context) return;
        var guide = context.Guide;
        PanelGfx.Image(context.Texture, "assets/ui/medallions/map.png", ColumnX - 2, 80, 61, 61, _content);
        PanelGfx.Text(_local ? "区域地图" : "世界地图", ColumnX + 68, 78, 15, MutedColor, _content);
        var info = PanelGfx.Hit(ColumnX + 64, 73, 180, 31, () => ShowDetails(guide.Map.Id), _content);
        info.Name = "CurrentDetails";
        PanelGfx.Text("详情  ›", 82, 5, 15, GameTheme.PrimaryText, info);
        var headingSize = Math.Clamp((int)(ColumnWidth - 238) / Math.Max(1, guide.Map.Name.Length), 15, 22);
        var heading = PanelGfx.Text(guide.Map.Name, ColumnX + 68, 101, headingSize, PlayerColor, _content);
        Clip(heading, ColumnWidth - 238, 34);
        var toggle = PanelGfx.Hit(ColumnX + ColumnWidth - 164, 84, 164, 52,
            () => { _local = !_local; Callable.From(Render).CallDeferred(); }, _content);
        toggle.Name = "MapMode";
        PanelGfx.MenuAction(context.Texture, toggle, _local ? "切换至世界地图" : "切换至区域地图", 16);
    }

    private static void Clip(Label label, float width, float height)
    {
        label.Size = new Vector2(width, height);
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.ClipText = true;
        Shadowed(label);
    }

    private void DrawTask(WorldMapPanelContext context, string hint)
    {
        var count = context.Guide.Objectives.Count;
        Surface(_content, new Rect2(ColumnX, 149, ColumnWidth, 81), new Color("#100f0dde"), new Color("#4e4232"));
        PanelGfx.Image(context.Texture, "assets/ui/medallions/quests.png", ColumnX + 11, 164, 48, 48, _content);
        var title = Objective is { } objective
            ? (objective.Ready ? "交付  " : "") + objective.Title
            : "暂无进行中的任务";
        var titleWidth = ColumnWidth - (count > 1 ? 198 : 81);
        var titleSize = Math.Clamp((int)titleWidth / Math.Max(1, title.Length), 15, 18);
        var label = PanelGfx.Text(title, ColumnX + 69, 160, titleSize, count > 0 ? GoalColor : MutedColor, _content);
        Clip(label, titleWidth, 28);
        var subtitle = PanelGfx.Text(hint, ColumnX + 69, 193, 15, BodyColor, _content);
        Clip(subtitle, ColumnWidth - 79, 26);
        if (count <= 1) return;
        var cycle = PanelGfx.Hit(ColumnX + ColumnWidth - 119, 150, 116, 42, () =>
        {
            _objectiveIndex = (_objectiveIndex + 1) % count;
            Callable.From(Render).CallDeferred();
        }, _content);
        cycle.Name = "NextQuest";
        PanelGfx.CenteredAt($"切换  {_objectiveIndex + 1}/{count}  ›", 58, 21, 114, 15, GameTheme.PrimaryText, cycle);
    }

    // 复用场景的地面、景物和树冠绘制。每次打开只画一次，切换任务和地图页时沿用。
    private Texture2D Terrain(WorldMapPanelContext context)
    {
        if (_terrain is null)
        {
            var map = context.Guide.Map;
            _terrain = new SubViewport
            {
                Name = "Terrain",
                Size = new Vector2I(map.Width, map.Height),
                Disable3D = true,
                GuiDisableInput = true,
                RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
            };
            AddChild(_terrain);
            var root = new Node2D { Name = "Scenery", TextureFilter = TextureFilterEnum.Nearest };
            _terrain.AddChild(root);
            context.BuildTerrain(root);
        }
        return _terrain.GetTexture();
    }

    private void DrawLocal(WorldMapPanelContext context)
    {
        var guide = context.Guide;
        var map = guide.Map;
        const float size = 436;
        var scale = size / Math.Max(map.Width, map.Height);
        var center = new Vector2(MapX + MapWidth / 2, 307);
        var extent = new Vector2(map.Width, map.Height) * scale;
        var origin = center - extent / 2;
        Vector2 Project(Vec2 point) => origin + new Vector2(point.X, point.Y) * scale;

        Surface(_content, new Rect2(46, 78, 456, 522), new Color("#100f0df5"), new Color("#413b2e"));
        MapMat(origin, extent);
        _content.AddChild(new TextureRect
        {
            Name = "LocalMap", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = Terrain(context), Position = origin, Size = extent,
            TextureFilter = TextureFilterEnum.Linear,
            MouseFilter = MouseFilterEnum.Ignore,
        });

        var detail = PanelGfx.Centered("点击标记或右侧条目查看位置", MapX, 569, MapWidth, 15, GameTheme.PrimaryText, _content);
        detail.Name = "MarkerDetail";
        detail.ClipText = true;
        detail.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        var ring = new Control { Name = "Selection", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        ring.Draw += () =>
        {
            ring.DrawCircle(Vector2.Zero, 16, Ink, false, 4, true);
            ring.DrawCircle(Vector2.Zero, 16, CurrentColor, false, 2, true);
        };
        var centers = new Dictionary<Vec2, Vector2>();
        void SelectPoint(Vec2 spot, string name)
        {
            ring.Visible = true;
            ring.Position = centers.GetValueOrDefault(spot, Project(spot));
            detail.Text = name;
            detail.AddThemeColorOverride("font_color", CurrentColor);
        }

        var links = new List<(Button Pin, string? Row, Action Show)>();
        Button MarkerButton(Vector2 at, string name, string tip, Action onClick, string? rowName = null)
        {
            var button = PanelGfx.Hit(at.X - 13, at.Y - 13, 26, 26, onClick, _content, hitRadius: 13);
            button.Name = name;
            button.TooltipText = tip;
            links.Add((button, rowName, onClick));
            return button;
        }

        var player = Project(guide.Player);
        var occupied = new List<Vector2> { player };
        if (Objective is { } objective)
        {
            foreach (var spot in objective.Here)
            {
                var point = Project(spot);
                Diamond(_content, point.X, point.Y, 16, Ink);
                Diamond(_content, point.X, point.Y, 12, GoalColor);
                Diamond(_content, point.X, point.Y, 5, Ink);
                MarkerButton(point, "QuestSpot", objective.Title,
                    () => SelectPoint(spot, objective.Title));
                occupied.Add(point);
            }
        }
        for (var i = 0; i < guide.Destinations.Length; i++)
        foreach (var position in guide.Destinations[i].Positions)
        {
            var point = Project(position);
            var accent = guide.Destinations[i].MapId == Objective?.Route?.First ? GoalColor : GateColor;
            var badge = BadgeCenter(point, occupied);
            if (badge != point)
            {
                _content.AddChild(new Line2D { Points = [point, badge], Width = 2, DefaultColor = accent });
                Diamond(_content, point.X, point.Y, 5, accent);
            }
            occupied.Add(badge);
            NumberBadge(_content, badge, i + 1, accent);
            var id = guide.Destinations[i].MapId;
            centers[position] = badge;
            MarkerButton(badge, $"Gate_{i}", guide.NameOf(id), () => SelectPoint(position, guide.NameOf(id)), $"ExitRow_{i}");
        }
        for (var i = 0; i < guide.Markers.Count; i++)
        {
            var marker = guide.Markers[i];
            var point = Project(marker.Position);
            var badge = BadgeCenter(point, occupied);
            var color = MarkerColor(marker);
            if (badge != point)
                _content.AddChild(new Line2D { Points = [point, badge], Width = 1.5f, DefaultColor = color });
            occupied.Add(badge);
            centers[marker.Position] = badge;
            var button = MarkerButton(badge, $"Service_{i}", $"{marker.Kind} · {marker.Name}",
                () => SelectPoint(marker.Position, $"{marker.Kind} · {marker.Name}"), $"ServiceRow_{i}");
            Symbol(button, marker.Kind, 13, 13, color, true);
        }
        Diamond(_content, player.X, player.Y, 14, Ink);
        Diamond(_content, player.X, player.Y, 10, PlayerColor).Name = "PlayerMarker";
        PanelGfx.Centered("◆  你的位置", 60, 539, 126, 15, PlayerColor, _content);
        PanelGfx.Centered("数字  出口", 186, 539, 112, 15, GateColor, _content);
        PanelGfx.Centered("◇  任务", 298, 539, 100, 15, GoalColor, _content);
        PanelGfx.Centered("北", 416, 539, 50, 15, MutedColor, _content);
        var north = new Control { Position = new Vector2(421, 550), MouseFilter = MouseFilterEnum.Ignore };
        north.Draw += () =>
        {
            north.DrawColoredPolygon([new(0, -9), new(0, 4), new(-6, 8)], GameTheme.GoldAccent);
            north.DrawColoredPolygon([new(0, -9), new(6, 8), new(0, 4)], new Color("#958368"));
        };
        _content.AddChild(north);
        _content.AddChild(ring);
        DrawDirections(context, SelectPoint);
        foreach (var (pin, rowName, show) in links)
        {
            var row = rowName is null ? null : _content.FindChild(rowName, owned: false) as Button;
            pin.MouseEntered += () =>
            {
                show();
                if (row is not null) HighlightRow(row, true);
            };
            if (row is not null) pin.MouseExited += () => HighlightRow(row, false);
        }
    }

    private static Color MarkerColor(MapMarker marker) => FacilityColor(marker.Kind);

    private static Color FacilityColor(string kind) => kind switch
    {
        "接取" or "交付" => GoalColor,
        "宝箱" or "商店" => CurrentColor,
        "复活" => new Color("#ee9982"),
        "旅店" => new Color("#e3b592"),
        "泉水" => PlayerColor,
        _ => GateColor,
    };

    // 数字过近时只移动编号，用引线指回出口本身。
    private static Vector2 BadgeCenter(Vector2 point, List<Vector2> taken)
    {
        for (var radius = 0; radius <= 72; radius += 24)
        for (var turn = 0; turn < (radius == 0 ? 1 : 8); ++turn)
        {
            var pos = point + Vector2.Right.Rotated(turn * MathF.PI / 4) * radius;
            if (pos.X < 60 || pos.X > 488 || pos.Y < 94 || pos.Y > 520) continue;
            if (taken.TrueForAll(other => pos.DistanceSquaredTo(other) >= 23 * 23)) return pos;
        }
        return point;
    }

    private static void NumberBadge(Control parent, Vector2 center, int index, Color color)
    {
        var x = center.X - 11;
        var y = center.Y - 11;
        PanelGfx.Fill(x, y, 22, 22, color, parent);
        PanelGfx.Fill(x + 1, y + 1, 20, 20, Ink, parent);
        PanelGfx.CenteredAt(index.ToString(), center.X, center.Y, 21, 14, color, parent);
    }

    private void DrawDirections(WorldMapPanelContext context, Action<Vec2, string> selectPoint)
    {
        var guide = context.Guide;
        var objective = Objective;
        string hint;
        if (objective is null) hint = "可在下方查看出口和人物位置。";
        else if (objective.Here.Count > 0)
            hint = objective.Multiple ? "本图有多个候选地点，请看橙色菱形。" : "目标就在本图，请看橙色菱形。";
        else if (objective.MapId is not { } target) hint = "尚无明确地点，请查看任务说明。";
        else if (objective.Route is not { } step) hint = $"{guide.NameOf(target)}  ·  暂无步行路线";
        else hint = $"{(objective.Multiple ? "最近候选" : "目标")}  {guide.NameOf(target)}  ·  预计换图 {step.Changes} 次";
        DrawTask(context, hint);
        var destinations = guide.Destinations;
        const int listTop = 290;
        var services = guide.Markers.Count > 0 && (_showMarkers || destinations.Length == 0);
        var both = guide.Markers.Count > 0 && destinations.Length > 0;
        var width = both ? ColumnWidth / 2 : ColumnWidth;
        if (destinations.Length > 0 || !services)
            Tab(ColumnX, 237, width, $"出口去向  {destinations.Length}", "ShowExits", !services, () => _showMarkers = false);
        if (guide.Markers.Count > 0)
            Tab(ColumnX + (both ? width : 0), 237, width, $"人物与设施  {guide.Markers.Count}", "ShowMarkers",
                services, () => _showMarkers = true);
        if (services)
        {
            DrawServices(guide, listTop, selectPoint);
            return;
        }

        if (destinations.Length == 0)
        {
            PanelGfx.Text("当前没有开放的出口。", ColumnX, listTop, 16, MutedColor, _content);
            return;
        }
        var route = objective is { MapId: { } id, Route.Changes: > 1 } ? guide.PathTo(id) : null;
        var height = route is null ? 306 : Math.Min(destinations.Length * RowStride, 3 * RowStride);
        const float stride = RowStride;
        const float rowHeight = RowHeight;
        if (route is not null) DrawItinerary(guide, route, listTop + height + 14);
        var scroll = new ScrollContainer
        {
            Name = "Exits", Position = new Vector2(ColumnX, listTop), Size = new Vector2(ColumnWidth, height),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _content.AddChild(scroll);
        var rows = new Control
        {
            CustomMinimumSize = new Vector2(ColumnWidth - 16, destinations.Length * stride - 4),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(rows);
        var focus = -1;
        for (var i = 0; i < destinations.Length; ++i)
        {
            var destination = destinations[i];
            var next = destination.MapId == objective?.Route?.First;
            if (next && focus == -1) focus = i;
            var top = i * stride;
            var center = top + rowHeight / 2;
            var accent = next ? GoalColor : GateColor;
            void ShowExit() => selectPoint(destination.Positions.MinBy(p => (p - guide.Player).Length),
                guide.NameOf(destination.MapId));
            var exitRow = PanelGfx.Hit(0, top, ColumnWidth - 16, rowHeight, ShowExit, rows);
            exitRow.MouseEntered += ShowExit;
            exitRow.Name = $"ExitRow_{i}";
            RowSurface(exitRow, next ? GoalColor : null);
            NumberBadge(rows, new Vector2(22, center), i + 1, accent);
            var name = destination.MapId == guide.Map.Id ? "图内通道" : guide.NameOf(destination.MapId);
            if (destination.Positions.Length > 1) name += $"（{destination.Positions.Length} 处）";
            var title = PanelGfx.Text(name, 47, center - 12, 17, next ? GoalColor : BodyColor, rows);
            title.Size = new Vector2(ColumnWidth - 157, 26);
            title.ClipText = true;
            title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            PanelGfx.Right(next ? "建议出口" : "定位", ColumnWidth - 28, center - 11, 15,
                next ? GoalColor : GameTheme.PrimaryText, rows, 74);
        }
        if ((focus + 1) * stride - 4 > height)
            scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, (int)(focus * stride));
    }

    // 每一站单独一行，长路线可以滚动到最后一站。
    private void DrawItinerary(MapGuide guide, IReadOnlyList<string> route, float top)
    {
        PanelGfx.Text("沿途地点", ColumnX + 4, top, 16, TitleColor, _content);
        PanelGfx.Fill(ColumnX + 86, top + 13, ColumnWidth - 90, 1, new Color("#655439"), _content);
        var scroll = new ScrollContainer
        {
            Name = "Itinerary", Position = new Vector2(ColumnX, top + 34),
            Size = new Vector2(ColumnWidth, 562 - top), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _content.AddChild(scroll);
        const int step = 38;
        var stops = new Control
        {
            CustomMinimumSize = new Vector2(ColumnWidth - 16, route.Count * step),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(stops);
        PanelGfx.Fill(22, step / 2, 2, (route.Count - 1) * step, new Color("#746044"), stops);
        for (var i = 0; i < route.Count; ++i)
        {
            var y = i * step + step / 2;
            var last = i == route.Count - 1;
            var color = last ? GoalColor : i == 0 ? CurrentColor : MutedColor;
            Diamond(stops, 23, y, 11, Ink);
            Diamond(stops, 23, y, 8, color);
            var title = PanelGfx.Text(guide.NameOf(route[i]), 48, y - 12, 16, last ? GoalColor : BodyColor, stops);
            Clip(title, ColumnWidth - 154, 26);
            if (last || i == 0)
                PanelGfx.Right(last ? "任务地点" : "下一站", ColumnWidth - 28, y - 11, 14, color, stops, 84);
        }
    }

    private void DrawServices(MapGuide guide, float top, Action<Vec2, string> selectPoint)
    {
        var scroll = new ScrollContainer
        {
            Name = "Services", Position = new Vector2(ColumnX, top), Size = new Vector2(ColumnWidth, 596 - top),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _content.AddChild(scroll);
        var rows = new Control
        {
            CustomMinimumSize = new Vector2(ColumnWidth - 16, guide.Markers.Count * RowStride),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(rows);
        for (var i = 0; i < guide.Markers.Count; i++)
        {
            var marker = guide.Markers[i];
            void ShowMarker() => selectPoint(marker.Position, $"{marker.Kind} · {marker.Name}");
            var row = PanelGfx.Hit(0, i * RowStride, ColumnWidth - 16, RowHeight, ShowMarker, rows);
            row.MouseEntered += ShowMarker;
            row.Name = $"ServiceRow_{i}";
            RowSurface(row);
            Symbol(row, marker.Kind, 22, RowHeight / 2, MarkerColor(marker));
            PanelGfx.Text(marker.Kind, 42, 9, 16, MarkerColor(marker), row);
            var label = PanelGfx.Text(marker.Name, 90, 9, 16, BodyColor, row);
            label.Size = new Vector2(ColumnWidth - 184, 26);
            label.ClipText = true;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            PanelGfx.Right("定位", ColumnWidth - 30, 10, 14, GameTheme.PrimaryText, row, 60);
        }
    }
}
