using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Domain;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.World;
using InotiaStory.Domain.Ui;

namespace InotiaStory.Rendering;

/// <summary>
/// 拾取飘字：每次拾取在收集者头顶飘一行——物品名按稀有度着色，金币拆金／银／铜三档带图标。
/// 行与行错开 120ms、跟随收集者走、原地停 1.44s 后上飘 0.96s 再移除。
/// 对应原版 <c>src/rendering/pickup-messages.ts</c>；节奏与几何规则在 <see cref="PickupMessageRules"/>。
///
/// 挂在世界根节点下（跟地面掉落同一层）：坐标是世界像素，随镜头缩放；
/// 文字本体再按 1/镜头缩放 收缩，屏上观感与原版 20px 字一致。
/// </summary>
public partial class PickupMessages : Node2D
{
    /// <summary>一条在演的飘字：根节点摆世界坐标，内层收缩节点装文字与图标。</summary>
    private sealed class Active
    {
        public Node2D Root = null!;
        public string RecipientId = "";
        public int Row;
        public int ElapsedMs;
    }

    private readonly List<(Drops.DropReward Reward, string RecipientId)> _pending = new();
    private readonly List<Active> _active = new();

    private Func<string, (Vec2 Position, float HeadX, float HeadY)?> _anchor = null!;
    private Func<string, Texture2D?> _texture = null!;
    private ItemCatalog _items = null!;
    private float _renderScale = 1f;
    private Func<(float Left, float Width)> _view = null!;

    private long _nextAllowedMs;
    private bool _paused;

    public PickupMessages AnchorOf(Func<string, (Vec2 Position, float HeadX, float HeadY)?> anchor)
    {
        _anchor = anchor;
        return this;
    }

    public PickupMessages TextureOf(Func<string, Texture2D?> texture)
    {
        _texture = texture;
        return this;
    }

    public PickupMessages Items(ItemCatalog items)
    {
        _items = items;
        return this;
    }

    /// <summary>文字收缩比（1/镜头缩放）与视野查询（翻面判定用）。</summary>
    public PickupMessages Presentation(float renderScale, Func<(float Left, float Width)> view)
    {
        _renderScale = renderScale;
        _view = view;
        return this;
    }

    /// <summary>
    /// 入队一批拾取（原版 <c>enqueue</c>）：等待 + 在演超过上限就丢弃多余的；
    /// 只对「纯金币或非拾取型物品」调用（拾取型如魔力宝石走各自的结算，不飘字）。
    /// </summary>
    public void Enqueue(IReadOnlyList<Drops.DropReward> rewards, string recipientId)
    {
        foreach (var reward in rewards)
        {
            if (_pending.Count + _active.Count >= PickupMessageRules.Limit) break;
            _pending.Add((reward, recipientId));
        }
    }

    /// <summary>在演条数（自检用）。</summary>
    public int ActiveCount => _active.Count;

    /// <summary>等待条数（自检用）。</summary>
    public int PendingCount => _pending.Count;

    /// <summary>演出／读档等接管期间冻结：计时停走、画面藏起（原版 <c>setPaused</c>）。</summary>
    public void SetPaused(bool paused)
    {
        if (_paused == paused) return;
        _paused = paused;
        foreach (var entry in _active) entry.Root.Visible = !paused;
    }

    /// <summary>换图清空（原版随场景销毁）。</summary>
    public void Clear()
    {
        _pending.Clear();
        foreach (var entry in _active) entry.Root.QueueFree();
        _active.Clear();
        _nextAllowedMs = 0;
    }

    /// <summary>每帧推进：先补演下一条（间隔到点），再把在演的跟着人走、到寿移除。</summary>
    public void Tick(long nowMs, int deltaMs)
    {
        if (_paused) return;

        // 间隔到点就补演下一条；收集者已经不在场上（换图／切人）的条目直接跳过。
        while (_pending.Count > 0 && nowMs >= _nextAllowedMs)
        {
            var (reward, recipient) = _pending[0];
            _pending.RemoveAt(0);
            if (_anchor(recipient) is not { } anchor) continue;
            Show(reward, recipient, anchor);
            _nextAllowedMs = nowMs + PickupMessageRules.SpacingMs;
        }

        var view = _view();
        for (var i = _active.Count - 1; i >= 0; i--)
        {
            var entry = _active[i];
            entry.ElapsedMs += deltaMs;
            if (entry.ElapsedMs >= PickupMessageRules.TotalMs)
            {
                entry.Root.QueueFree();
                _active.RemoveAt(i);
                continue;
            }
            if (_anchor(entry.RecipientId) is not { } anchor)
            {
                // 人没了（换图）随原版把这条收掉。
                entry.Root.QueueFree();
                _active.RemoveAt(i);
                continue;
            }
            var lift = PickupMessageRules.LiftAt(entry.ElapsedMs);
            entry.Root.Position = new Vector2(
                PickupMessageRules.AnchorX(anchor.Position.X, view.Left, view.Width, anchor.HeadX),
                PickupMessageRules.AnchorY(anchor.Position.Y, anchor.HeadY, entry.Row, lift));
        }
    }

    private void Show(Drops.DropReward reward, string recipientId, (Vec2 Position, float HeadX, float HeadY) anchor)
    {
        var body = new Node2D { Scale = new Vector2(_renderScale, _renderScale) };
        var root = new Node2D { Name = "PickupMessage", ZIndex = 1500 };
        root.AddChild(body);
        AddChild(root);

        switch (reward)
        {
            case Drops.DropReward.MoneyDrop money:
                LayoutMoney(body, money.Amount);
                break;
            case Drops.DropReward.ItemDrop item:
                LayoutText(body, ItemName(item.Item), PickupMessageRules.ItemNameColor(item.Roll?.Rarity));
                break;
        }

        var occupied = new List<int>();
        foreach (var entry in _active) occupied.Add(entry.Row);
        _active.Add(new Active { Root = root, RecipientId = recipientId, Row = PickupMessageRules.RowFor(occupied) });
    }

    /// <summary>金币拆三档：数字白色，右边跟一 枚面额图标，档与档之间留 36px（原版同款排布）。</summary>
    private void LayoutMoney(Node2D body, int amount)
    {
        var parts = MoneyDisplay.SplitMoney(amount);
        float x = 0;
        foreach (var (unit, value, file) in new[]
                 {
                     ("gold", parts.Gold, "assets/ui/items/pickup-money-gold.png"),
                     ("silver", parts.Silver, "assets/ui/items/pickup-money-silver.png"),
                     ("copper", parts.Copper, "assets/ui/items/pickup-money-copper.png"),
                 })
        {
            if (value <= 0) continue;
            var text = AddText(body, value.ToString(), x, null);
            if (_texture(file) is { } icon)
            {
                var sprite = new Sprite2D
                {
                    Texture = icon,
                    Centered = false,
                    Position = new Vector2(x + text + 2f, -2f),
                };
                body.AddChild(sprite);
            }
            x += text + 36f;
        }
    }

    private void LayoutText(Node2D body, string text, string? color)
    {
        AddText(body, text, 0, color);
    }

    /// <summary>加一行 20px 文字，返回它的宽度（金币图标要跟在后面）。</summary>
    private float AddText(Node2D body, string text, float x, string? color)
    {
        var label = new Label
        {
            Position = new Vector2(x, 0),
            Text = text,
        };
        var settings = new LabelSettings
        {
            FontSize = 20,
            FontColor = color is null ? Colors.White : new Color(color),
            OutlineSize = 2,
            OutlineColor = Colors.Black,
        };
        label.LabelSettings = settings;
        body.AddChild(label);
        return label.GetMinimumSize().X;
    }

    private string ItemName(string itemId) =>
        _items.Items.GetValueOrDefault(itemId)?.Name ?? itemId;
}
