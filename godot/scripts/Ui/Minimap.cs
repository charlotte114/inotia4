using System;
using System.Collections.Generic;
using Godot;
using Inotia4.Domain.Content;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;

namespace Inotia4.Ui;

/// <summary>小地图的底图只在换图时构建。所有标记使用地图内的像素坐标。</summary>
public partial class Minimap : Control
{
    private static readonly Color Gold = new("ffcf52");
    private ImageTexture? _terrain;
    private MapGuide? _guide;
    private DeliveryMarkers? _delivery;
    private Vector2 _extent;
    private Vector2 _player;
    private readonly List<(Vector2 Position, QuestStatus? Status)> _people = [];
    private readonly List<Vector2> _gateScreenPoints = [];

    public void Terrain(MapDefinition map)
    {
        _extent = new Vector2(map.Width, map.Height);
        using var tiles = Image.CreateEmpty(map.Columns, map.Rows, false, Image.Format.Rgba8);
        var floor = new Color("a99567");
        var wall = new Color("231e19");
        var water = new Color("407889");
        for (var i = 0; i < map.Blocked.Length; i++)
            tiles.SetPixel(i % map.Columns, i / map.Columns, map.Blocked[i] ? wall : floor);
        if (map.Water is { } cells)
            foreach (var i in cells) tiles.SetPixel(i % map.Columns, i / map.Columns, water);
        _terrain = ImageTexture.CreateFromImage(tiles);
        TextureFilter = TextureFilterEnum.Nearest;
    }

    public void Guide(MapGuide guide)
    {
        _guide = guide;
        _delivery = new DeliveryMarkers(guide);
    }

    public void Refresh(Vec2 player, Transform2D canvas)
    {
        _people.Clear();
        _gateScreenPoints.Clear();
        _player = new Vector2(player.X, player.Y);
        if (_delivery is not null)
            foreach (var door in _delivery.Doors)
                _gateScreenPoints.Add(canvas * new Vector2(door.X, door.Y) - GlobalPosition);
        QueueRedraw();
    }

    public void MarkPerson(Vector2 position, QuestStatus? status) => _people.Add((position, status));

    public override void _Draw()
    {
        if (_terrain is null || _guide is null || _delivery is null) return;
        var scale = MathF.Min((Size.X - 12) / _extent.X, (Size.Y - 12) / _extent.Y);
        var origin = (Size - _extent * scale) / 2;
        Vector2 Project(Vec2 p) => origin + new Vector2(p.X, p.Y) * scale;
        var frame = new Rect2(Vector2.Zero, Size);
        DrawRect(frame, new Color("100f11ce"));
        DrawRect(frame, new Color("c8ae74"), false, 1);
        DrawTextureRect(_terrain, new Rect2(origin, _extent * scale), false, new Color(1, 1, 1, .83f));
        foreach (var (position, status) in _people)
        {
            var point = origin + position * scale;
            var color = status switch
            {
                QuestStatus.Ready => Gold, QuestStatus.Available => new Color("92f47b"), _ => Colors.White,
            };
            DrawCircle(point, 2.6f, Colors.Black);
            DrawCircle(point, 1.8f, color);
        }
        foreach (var p in _delivery.Local) DrawCircle(Project(p), 4, Gold, false, 1.5f);
        foreach (var gate in _guide.Gates)
        {
            var ready = _delivery.Doors.Contains(gate.Position);
            var point = Project(gate.Position);
            DrawRect(new Rect2(point - Vector2.One * 3, Vector2.One * 6), ready ? Gold : Colors.Cyan);
            if (ready) DrawCircle(point, 5, Gold, false, 1.5f);
        }
        var self = origin + _player * scale;
        DrawCircle(self, 4f, Colors.Black);
        DrawCircle(self, 3f, new Color("55ffff"));
        // 交付方向也标在场上的门上，离屏的门仍可在小地图上看到。
        foreach (var point in _gateScreenPoints)
        {
            var tip = point + Vector2.Up * 9;
            if (frame.HasPoint(tip)) continue;
            Vector2[] arrow = [tip + new Vector2(-8, -9), tip, tip + new Vector2(8, -9)];
            DrawPolyline(arrow, Colors.Black, 6, true);
            DrawPolyline(arrow, Gold, 3, true);
        }
    }
}
