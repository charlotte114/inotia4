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
    private int _objectiveIndex;
    private MapObjective? Objective => _context?.Guide.Objectives.ElementAtOrDefault(_objectiveIndex);

    internal bool LocalVisible => _local && IsOpen;
    internal MapObjective? DebugObjective => Objective;
    internal int DebugGateCount => _context?.Guide.Gates.Length ?? 0;
    internal bool ClickMode()
    {
        if (_content.GetNodeOrNull<Button>("MapMode") is not { } button) return false;
        button.EmitSignal(BaseButton.SignalName.Pressed);
        return true;
    }

    private void DrawHeading()
    {
        if (_context is not { } context) return;
        var guide = context.Guide;
        Shadowed(PanelGfx.Text(_local ? "区域地图" : "世界地图", ColumnX, 107, 25, TitleColor, _content));
        var toggle = PanelGfx.Hit(ColumnX + ColumnWidth - 136, 106, 136, 44,
            () => { _local = !_local; Render(); }, _content);
        toggle.Name = "MapMode";
        PanelGfx.ButtonSkin(context.Texture, 136, 44, toggle);
        PanelGfx.CenteredAt(_local ? "世界地图" : "区域地图", 68, 22, 128, 18, Gold, toggle);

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
            Render();
        }, _content);
        cycle.Name = "NextQuest";
        PanelGfx.Fill(1, 1, 110, 40, new Color("#473723"), cycle);
        PanelGfx.CenteredAt($"切换  {_objectiveIndex + 1}/{count}", 56, 21, 108, 15, Gold, cycle);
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
        // 复用当前地图的贴图租约，关地图时不把区域资源留到下一张图。
        if (PanelGfx.Image(context.MapTexture, map.Ground, origin.X, origin.Y, extent.X, extent.Y, _content) is { } ground)
            ground.SelfModulate = new Color(1.3f, 1.3f, 1.3f);
        PanelGfx.Image(context.MapTexture, map.Canopy, origin.X, origin.Y, extent.X, extent.Y, _content);
        if (map.Blocked.Length == map.Columns * map.Rows && map.Blocked.Length != 0)
        {
            var pixels = new byte[map.Blocked.Length * 4];
            for (var i = 0; i < map.Blocked.Length; ++i)
            {
                var index = i * 4;
                pixels[index] = 15;
                pixels[index + 1] = 14;
                pixels[index + 2] = 13;
                pixels[index + 3] = map.Blocked[i] ? (byte)192 : (byte)0;
            }
            using var mask = Image.CreateFromData(map.Columns, map.Rows, false, Image.Format.Rgba8, pixels);
            var overlay = new TextureRect
            {
                Texture = ImageTexture.CreateFromImage(mask), Position = origin, Size = extent,
                TextureFilter = TextureFilterEnum.Nearest, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            _content.AddChild(overlay);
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
        }
        Diamond(_content, player.X, player.Y, 14, Ink);
        Diamond(_content, player.X, player.Y, 10, PlayerColor).Name = "PlayerMarker";
        PanelGfx.Centered("◆  你的位置", MapX, 539, 120, 14, PlayerColor, _content);
        PanelGfx.Centered("数字  出口", MapX + 120, 539, 120, 14, GateColor, _content);
        PanelGfx.Centered("◇  任务", MapX + 240, 539, 120, 14, GoalColor, _content);
        DrawDirections(guide);
    }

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

    private void DrawDirections(MapGuide guide)
    {
        var objective = Objective;
        string hint;
        if (objective is null) hint = "按编号查看出口。深色地块不可通行。";
        else if (objective.Here.Count > 0)
            hint = objective.Multiple ? "本图有候选点位，橙色菱形标出可能位置。" : "目标就在本图，查看橙色菱形。";
        else if (objective.MapId is not { } target) hint = "尚无明确地点，请查看任务说明。";
        else if (objective.Route is not { } step) hint = $"{guide.NameOf(target)}  ·  暂无步行路线，请查看任务说明。";
        else hint = $"{(objective.Multiple ? "最近候选" : "目标")}  {guide.NameOf(target)}  ·  预计换图 {step.Changes} 次";
        PanelGfx.Text(hint, ColumnX, 251, 15, objective is null ? MutedColor : GoalColor, _content);
        var destinations = guide.Destinations;
        PanelGfx.Text($"出口去向  {destinations.Length}", ColumnX, 285, 18, TitleColor, _content);

        if (destinations.Length == 0)
        {
            PanelGfx.Text("当前没有开放的出口。", ColumnX, 330, 16, MutedColor, _content);
            return;
        }
        var route = objective is { MapId: { } id, Route.Changes: > 1 } ? guide.PathTo(id) : null;
        var height = route is null ? 246 : 158;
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
            Name = "Exits", Position = new Vector2(ColumnX, 324), Size = new Vector2(ColumnWidth, height),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _content.AddChild(scroll);
        var rows = new Control
        {
            CustomMinimumSize = new Vector2(ColumnWidth - 16, destinations.Length * RowStride),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(rows);
        var focus = -1;
        for (var i = 0; i < destinations.Length; ++i)
        {
            var destination = destinations[i];
            var next = destination.MapId == objective?.Route?.First;
            if (next && focus == -1) focus = i;
            var top = i * RowStride;
            var accent = next ? GoalColor : GateColor;
            PanelGfx.Fill(0, top, ColumnWidth - 16, RowHeight, next ? new Color("#48311e") : new Color("#ffffff0c"), rows);
            NumberBadge(rows, new Vector2(22, top + 21), i + 1, accent);
            var name = destination.MapId == guide.Map.Id ? "图内通道" : guide.NameOf(destination.MapId);
            if (destination.Positions.Length > 1) name += $"（{destination.Positions.Length} 处）";
            PanelGfx.Text(name, 47, top + 9, 17, next ? GoalColor : BodyColor, rows);
            if (next) PanelGfx.Right("建议出口", ColumnWidth - 28, top + 10, 15, GoalColor, rows, 74);
        }
        if ((focus + 1) * RowStride > height) scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, (int)(focus * RowStride));
    }
}
