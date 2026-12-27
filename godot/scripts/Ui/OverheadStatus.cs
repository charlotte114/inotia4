using Godot;
using Inotia4.Application;
using Inotia4.Domain.Content;

namespace Inotia4.Ui;

/// <summary>组队时只在操控角色上方显示指示箭头。生命和魔法由头像栏显示。</summary>
public sealed partial class OverheadStatus : Sprite2D
{
    private Vector2 _center;

    public OverheadStatus Build(StatusHudSkin hud, TextureLease art)
    {
        var rect = hud.Overhead.Leader;
        var size = new Vector2(rect.Width, rect.Height);
        _center = new Vector2(rect.X, rect.Y) + size / 2f;
        Texture = art.Texture(hud.Assets["overhead-leader"]);
        Scale = size / Texture.GetSize();
        TextureFilter = TextureFilterEnum.Linear;
        ZIndex = 3;
        Visible = false;
        return this;
    }

    public void Sync(bool controlled, AnchorPoint? anchor)
    {
        Visible = controlled && anchor is not null;
        // 换装可能改变头部锚点。
        if (controlled && anchor is not null)
            Position = new Vector2(anchor.X, anchor.Y) + _center;
    }
}
