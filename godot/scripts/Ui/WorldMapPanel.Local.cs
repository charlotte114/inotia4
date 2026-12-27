using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain.World;

namespace Inotia4.Ui;

public partial class WorldMapPanel
{
    private static readonly Color PlayerColor = new("#91f7df");
    private static readonly Color GoalColor = new("#ffae73");
    private static readonly Color GateColor = new("#ffe5ae");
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
        Shadowed(PanelGfx.Text(_local ? "区域地图" : "世界地图", ColumnX, 107, 25, TitleColor, _content));
        var toggle = PanelGfx.Hit(ColumnX + ColumnWidth - 200, 100, 200, 54,
            () => { _local = !_local; Callable.From(Render).CallDeferred(); }, _content);
        toggle.Name = "MapMode";
        PanelGfx.MenuAction(context.Texture, toggle, _local ? "切换至世界地图" : "切换至区域地图", 18);

        PanelGfx.Fill(ColumnX, 158, ColumnWidth, 82, new Color("#100f0ddf"), _content);
        PanelGfx.Fill(ColumnX, 158, 4, 82, PlayerColor, _content);
        PanelGfx.Text("当前位置", ColumnX + 14, 169, 14, MutedColor, _content);
        PanelGfx.Text(guide.Map.Name, ColumnX + 87, 163, 21, PlayerColor, _content);
        var count = guide.Objectives.Count;
        var text = Objective is { } objective
            ? (objective.Ready ? "交付" : "进行中") + "  " + objective.Title
            : "暂无进行中的任务";
        var label = PanelGfx.Text(text, ColumnX + 14, 202, 16, count > 0 ? GoalColor : MutedColor, _content);
        label.Size = new Vector2(ColumnWidth - 134, 27);
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        label.ClipText = true;
        if (count <= 1) return;
        var cycle = PanelGfx.Hit(ColumnX + ColumnWidth - 116, 196, 112, 42, () =>
        {
            _objectiveIndex = (_objectiveIndex + 1) % count;
            Callable.From(Render).CallDeferred();
        }, _content);
        cycle.Name = "NextQuest";
        PanelGfx.Fill(1, 1, 110, 40, new Color("#473723"), cycle);
        PanelGfx.CenteredAt($"切换  {_objectiveIndex + 1}/{count}", 56, 21, 108, 15, Gold, cycle);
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
        const float size = 360;
        var scale = size / Math.Max(map.Width, map.Height);
        var center = new Vector2(MapX + MapWidth / 2, 332);
        var extent = new Vector2(map.Width, map.Height) * scale;
        var origin = center - extent / 2;
        Vector2 Project(Vec2 point) => origin + new Vector2(point.X, point.Y) * scale;

        PanelGfx.Fill(MapX, MapY, MapWidth, MapHeight, new Color("#100f0d"), _content);
        PanelGfx.Centered("北", MapX, MapY + 6, MapWidth, 16, TitleColor, _content);
        PanelGfx.Fill(origin.X - 1, origin.Y - 1, extent.X + 2, extent.Y + 2, new Color("#836742"), _content);
        _content.AddChild(new TextureRect
        {
            Name = "LocalMap", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = Terrain(context), Position = origin, Size = extent,
            TextureFilter = TextureFilterEnum.Linear,
            MouseFilter = MouseFilterEnum.Ignore,
        });

        var detail = PanelGfx.Centered("点击标记或右侧条目查看位置", MapX, 549, MapWidth, 14, Gold, _content);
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
        }

        Button MarkerButton(Vector2 at, string name, string tip, Action onClick)
        {
            var button = PanelGfx.Hit(at.X - 13, at.Y - 13, 26, 26, onClick, _content, hitRadius: 13);
            button.Name = name;
            button.TooltipText = tip;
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
            MarkerButton(badge, $"Gate_{i}", guide.NameOf(id), () => SelectPoint(position, guide.NameOf(id)));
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
                () => SelectPoint(marker.Position, $"{marker.Kind} · {marker.Name}"));
            PanelGfx.Fill(2, 2, 22, 22, color, button);
            PanelGfx.Fill(3, 3, 20, 20, Ink, button);
            PanelGfx.CenteredAt(MarkerGlyph(marker), 13, 13, 20, 15, color, button);
        }
        Diamond(_content, player.X, player.Y, 14, Ink);
        Diamond(_content, player.X, player.Y, 10, PlayerColor).Name = "PlayerMarker";
        PanelGfx.Centered("◆  你的位置", MapX, 526, 120, 14, PlayerColor, _content);
        PanelGfx.Centered("数字  出口", MapX + 120, 526, 120, 14, GateColor, _content);
        PanelGfx.Centered("◇  任务", MapX + 240, 526, 120, 14, GoalColor, _content);
        _content.AddChild(ring);
        DrawDirections(guide, SelectPoint);
    }

    private static Color MarkerColor(MapMarker marker) => marker.Kind switch
    {
        "接取" or "交付" => GoalColor, "宝箱" => CurrentColor, _ => new Color("#9fdaff"),
    };

    private static string MarkerGlyph(MapMarker marker) => marker.Kind switch
    {
        "接取" => "!", "交付" => "?", "宝箱" => "箱", "旅店" => "宿", "复活" => "复", _ => marker.Kind[..1],
    };

    // 数字过近时只移动编号，用引线指回出口本身。
    private static Vector2 BadgeCenter(Vector2 point, List<Vector2> taken)
    {
        for (var radius = 0; radius <= 72; radius += 24)
        for (var turn = 0; turn < (radius == 0 ? 1 : 8); ++turn)
        {
            var pos = point + Vector2.Right.Rotated(turn * MathF.PI / 4) * radius;
            if (pos.X < MapX + 12 || pos.X > MapX + MapWidth - 12 || pos.Y < 143 || pos.Y > 526) continue;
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

    private void DrawDirections(MapGuide guide, Action<Vec2, string> selectPoint)
    {
        var objective = Objective;
        string hint;
        if (objective is null) hint = "";
        else if (objective.Here.Count > 0)
            hint = objective.Multiple ? "本图有候选点位，橙色菱形标出可能位置。" : "目标就在本图，查看橙色菱形。";
        else if (objective.MapId is not { } target) hint = "尚无明确地点，请查看任务说明。";
        else if (objective.Route is not { } step) hint = $"{guide.NameOf(target)}  ·  暂无步行路线，请查看任务说明。";
        else hint = $"{(objective.Multiple ? "最近候选" : "目标")}  {guide.NameOf(target)}  ·  预计换图 {step.Changes} 次";
        if (hint.Length > 0) PanelGfx.Text(hint, ColumnX, 251, 15, GoalColor, _content);
        var destinations = guide.Destinations;
        var listTop = objective is null ? 292 : 330;
        var services = guide.Markers.Count > 0 && (_showMarkers || destinations.Length == 0);
        void Tab(int x, string title, string name, bool selected)
        {
            var tab = PanelGfx.Hit(ColumnX + x, listTop - 43, 174, 39,
                () => { _showMarkers = !services; Callable.From(Render).CallDeferred(); }, _content, disabled: selected);
            tab.Name = name;
            PanelGfx.CenteredAt(title, 87, 18, 174, 16, selected ? Gold : MutedColor, tab);
            if (selected) PanelGfx.Fill(1, 36, 172, 2, TitleColor, tab);
        }
        if (destinations.Length > 0 || !services)
            Tab(0, $"出口去向  {destinations.Length}", "ShowExits", !services);
        if (guide.Markers.Count > 0)
            Tab(destinations.Length > 0 ? 180 : 0, $"人物与设施  {guide.Markers.Count}", "ShowMarkers", services);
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
        var height = (route is null ? 570 : 482) - listTop;
        var stride = Math.Clamp(height / destinations.Length, 34f, RowStride);
        var rowHeight = stride - 4;
        if (route is not null)
        {
            PanelGfx.Text("沿途地点", ColumnX, 489, 15, TitleColor, _content);
            var path = PanelGfx.Text(string.Join("  →  ", route.Select(guide.NameOf)),
                ColumnX, 517, 15, BodyColor, _content);
            path.Size = new Vector2(ColumnWidth, 56);
            path.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            path.MaxLinesVisible = 2;
            path.ClipText = true;
            path.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        }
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
            PanelGfx.Fill(0, top, ColumnWidth - 16, rowHeight, next ? new Color("#48311e") : new Color("#ffffff0c"), rows);
            var exitRow = PanelGfx.Hit(0, top, ColumnWidth - 16, rowHeight,
                () => selectPoint(destination.Positions.MinBy(p => (p - guide.Player).Length), guide.NameOf(destination.MapId)), rows);
            exitRow.Name = $"ExitRow_{i}";
            NumberBadge(rows, new Vector2(22, center), i + 1, accent);
            var name = destination.MapId == guide.Map.Id ? "图内通道" : guide.NameOf(destination.MapId);
            if (destination.Positions.Length > 1) name += $"（{destination.Positions.Length} 处）";
            var title = PanelGfx.Text(name, 47, center - 12, 17, next ? GoalColor : BodyColor, rows);
            title.Size = new Vector2(ColumnWidth - 157, 26);
            title.ClipText = true;
            title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            PanelGfx.Right(next ? "建议出口" : "定位", ColumnWidth - 28, center - 11, 15,
                next ? GoalColor : Gold, rows, 74);
        }
        if ((focus + 1) * stride - 4 > height)
            scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, (int)(focus * stride));
    }

    private void DrawServices(MapGuide guide, float top, Action<Vec2, string> selectPoint)
    {
        var scroll = new ScrollContainer
        {
            Name = "Services", Position = new Vector2(ColumnX, top), Size = new Vector2(ColumnWidth, 570 - top),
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
            var row = PanelGfx.Hit(0, i * RowStride, ColumnWidth - 16, RowHeight,
                () => selectPoint(marker.Position, $"{marker.Kind} · {marker.Name}"), rows);
            row.Name = $"ServiceRow_{i}";
            PanelGfx.Fill(0, 0, ColumnWidth - 16, RowHeight, new Color("#ffffff0c"), row);
            PanelGfx.Text(marker.Kind, 12, 9, 16, MarkerColor(marker), row);
            var label = PanelGfx.Text(marker.Name, 74, 9, 16, BodyColor, row);
            label.Size = new Vector2(ColumnWidth - 170, 26);
            label.ClipText = true;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            PanelGfx.Right("定位", ColumnWidth - 30, 10, 14, Gold, row, 60);
        }
    }
}
