using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Domain;
using InotiaStory.Domain.Content;

namespace InotiaStory.Rendering;

/// <summary>
/// 地面掉落视图：每件掉落一张地面小图（金币是专门的图），随存档的掉落库差量重建。
/// 对应原版 <c>src/rendering/ground-loot.ts</c> 的 <c>GroundLootView</c>。
///
/// 与原版的差异：飞行中的掉落原版播拾取打击动画（<c>pickup.hitDrop</c> 特效片），
/// Godot 还没有特效片段系统，飞行期间不画、落地后出现。
/// </summary>
public partial class GroundLootView : Node2D
{
    /// <summary>金币的地面小图（原版 <c>MONEY_SPRITE</c>）。</summary>
    private static readonly GroundItemSprite MoneySprite = new()
    {
        File = "assets/ui/items/money-ground.png",
        Width = 16f,
        Height = 12f,
        AnchorX = 7f,
        AnchorY = 4f,
    };

    private readonly Dictionary<string, Node2D> _visuals = new();

    private Func<string, Texture2D?> _texture = null!;
    private ItemCatalog _items = null!;

    public GroundLootView TextureOf(Func<string, Texture2D?> texture)
    {
        _texture = texture;
        return this;
    }

    public GroundLootView Items(ItemCatalog items)
    {
        _items = items;
        return this;
    }

    /// <summary>按当前掉落表差量重建：消失的移除，其余按锚点摆位。</summary>
    public void Sync(IReadOnlyList<GroundLootStore.GroundDrop> drops)
    {
        var wanted = new HashSet<string>();
        foreach (var drop in drops) wanted.Add(drop.Id);

        foreach (var (id, visual) in _visuals)
            if (!wanted.Contains(id))
            {
                visual.QueueFree();
                _visuals.Remove(id);
            }

        foreach (var drop in drops)
        {
            if (_visuals.ContainsKey(drop.Id)) continue;
            // 飞行中的先不画：没有特效片段系统，落地后由 revision 推动的下一次 sync 画出。
            if (drop.Flight is not null) continue;

            var sprite = drop.Reward switch
            {
                Drops.DropReward.MoneyDrop => MoneySprite,
                Drops.DropReward.ItemDrop item => _items.Items.GetValueOrDefault(item.Item)?.GroundSprite,
                _ => null,
            };
            if (sprite is null) continue;
            if (_texture(sprite.File) is not { } source) continue;

            // 原版 setDisplayOrigin(anchorX, anchorY)：锚点是贴图内的像素坐标。
            var visual = new Sprite2D
            {
                Name = drop.Id,
                Texture = source,
                Scale = sprite.Width > 0
                    ? new Vector2(sprite.Width / source.GetWidth(), sprite.Height / source.GetHeight())
                    : Vector2.One,
                Centered = false,
                Offset = new Vector2(-sprite.AnchorX, -sprite.AnchorY),
                Position = new Vector2(drop.X, drop.Y),
            };
            AddChild(visual);
            _visuals[drop.Id] = visual;
        }
    }
}
