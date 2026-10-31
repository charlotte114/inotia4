using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Domain.Ui;

namespace InotiaStory.Ui;

/// <summary>
/// 左栏最左边那一列队员位。原版 <c>story-ui.ts</c> 的 <c>drawPartyColumn</c>：
/// 三格 104×113（格图 104×114，首格 y=49、步进 113），头像 86×96 落在格里 +(9,9)。
/// 人物页与技能页调的是同一个函数，所以这里也共用一份。
///
/// 队伍系统还没搬，<paramref name="ids"/> 现在恒为「主角」一个；
/// 点别格切换成员的逻辑因此也只对第一格有对象。
/// </summary>
public static class PartyColumn
{
    public static void Draw(Control content, Func<string, Texture2D?> texture, Func<string, string?> asset,
        IReadOnlyList<string> ids, Func<string, string?> iconOf, Action<string>? select = null)
    {
        for (var index = 0; index < PartyColumnLayout.Slots; index += 1)
        {
            var top = PartyColumnLayout.FrameTop + index * PartyColumnLayout.Stride;
            // 图框先画，否则后入树的图框会盖住挂在按钮里的头像。
            PanelGfx.Image(texture, asset("character-party-frame"),
                PartyColumnLayout.FrameX, top,
                PartyColumnLayout.FrameWidth, PartyColumnLayout.FrameHeight, content);

            if (index >= ids.Count) continue;
            var id = ids[index];

            // 头像相对按钮格子 (9,9)，所以按钮是它的父容器；传绝对坐标会被再加一次偏移。
            var button = PanelGfx.Hit(PartyColumnLayout.FrameX, top,
                PartyColumnLayout.FrameWidth, PartyColumnLayout.HitHeight, () => select?.Invoke(id), content);
            PanelGfx.Image(texture, iconOf(id),
                PartyColumnLayout.IconX, PartyColumnLayout.IconY,
                PartyColumnLayout.IconWidth, PartyColumnLayout.IconHeight, button);
        }
    }
}
