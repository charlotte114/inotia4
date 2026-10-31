using System;
using System.Collections.Generic;
using Godot;
using InotiaStory.Domain.Character;
using InotiaStory.Domain.Combat;
using InotiaStory.Domain.Content;
using InotiaStory.Domain.Party;

namespace InotiaStory.Ui;

/// <summary>
/// 菜单各页「当前选中的队员」要读的那几样。原版 <c>story-ui</c> 用一个
/// <c>selectedMemberId</c> 加上 <c>member()／actor()／memberArt()</c> 三个取值函数把
/// 主角角色卡与伙伴当同一类对象读；这里把每次取的结果拼成一份。
/// </summary>
public sealed record PartyMemberView(
    string Id,
    bool IsPlayer,
    int Level,
    CharacterPanel Panel,
    PlayerVitals Player,
    string ClassId,
    string ClassName,
    string ActorName,

    /// <summary>来源：<c>player</c>／<c>story</c>／<c>mercenary</c>（原版 companion.source 的三态）。</summary>
    string Source,

    /// <summary>人物页的大立绘（原版 <c>memberArt().image</c>）：佣兵是职业图。</summary>
    string? PortraitImage,

    /// <summary>队员栏与背包预览用的小图（原版 <c>memberArt().partyIcon</c>）。</summary>
    string? PartyIcon,

    /// <summary>能力点账本；只有主角有（原版 <c>hero</code> 为 undefined 的那一路）。</summary>
    IAllocationOwner? Attributes,

    /// <summary>技能配置（原版 <c>configuration()</c>）：主角是 <c>session.skills</c>。</summary>
    SkillConfiguration? Skills,

    /// <summary>伙伴本体；主角是 null。技能上限与佣兵团技能从它取。</summary>
    CompanionMember? Companion,

    int StatPoints)
{
    /// <summary>背包页/技能页的 owner 参数：装备分区与 AI 频率都按它存取。</summary>
    public string Owner => Id;
}

/// <summary>
/// 菜单成员的取值与头像规则，逐条照搬 <c>story-ui.ts</c> 的
/// <c>member()／actor()／memberArt()／memberPartyIcon()</c>。
/// </summary>
public static class PartyMembers
{
    /// <summary>队员栏的名单：上阵成员（主角恒在第一位）；没有队伍时只有主角。</summary>
    public static IReadOnlyList<string> ActiveIds(PartyRoster? party) =>
        party is null ? ["player"] : party.ActiveIds;

    /// <summary>按 id 取一份成员视图；成员不存在（刚被放逐）返回 null。</summary>
    public static PartyMemberView? Of(PartyRoster? party, BattleCharacter? hero,
        string playerActorId, WorldIndex world, StoryClassCatalog classes,
        MenuPanelsCatalog panels, string id)
    {
        if (id == "player")
        {
            if (hero is null) return null;
            var startActor = world.Actors.GetValueOrDefault(playerActorId);
            var portrait = PortraitInfo(panels, startActor?.Portrait ?? "kiyan");
            return new PartyMemberView(
                "player", true, hero.Level, hero.Panel, hero.Player,
                hero.ClassId, classes.NameOf(hero.ClassId),
                startActor?.Name ?? id,
                "player",
                portrait?.Image, portrait?.PartyIcon,
                hero, null, null, hero.StatPoints);
        }

        var member = party?.Get(id);
        if (member is null) return null;
        var actor = world.Actors.GetValueOrDefault(member.Definition.Actor);
        var info = PortraitInfo(panels, actor?.Portrait ?? "kiyan");
        // 佣兵的大小图都用职业图（原版 memberArt 的 mercenary 分支）。
        var classIcon = panels.Asset($"party-class-{member.ClassId}");
        var isMercenary = member.Source == "mercenary";
        return new PartyMemberView(
            id, false, member.Level, member.Panel, member.Player,
            member.ClassId, classes.NameOf(member.ClassId),
            member.Definition.Name,
            member.Source,
            isMercenary ? classIcon : info?.Image,
            isMercenary ? classIcon : info?.PartyIcon,
            null, member.Skills, member, 0);
    }

    /// <summary>队员栏里某位成员的小头像（原版 <c>memberPartyIcon</c>）。</summary>
    public static string? IconOf(PartyRoster? party, string playerActorId, WorldIndex world,
        MenuPanelsCatalog panels, string id)
    {
        if (id == "player")
        {
            var actor = world.Actors.GetValueOrDefault(playerActorId);
            return PortraitInfo(panels, actor?.Portrait ?? "kiyan")?.PartyIcon;
        }

        var member = party?.Get(id);
        if (member is null) return null;
        if (member.Source == "mercenary") return panels.Asset($"party-class-{member.ClassId}");
        var companionActor = world.Actors.GetValueOrDefault(member.Definition.Actor);
        return PortraitInfo(panels, companionActor?.Portrait ?? "kiyan")?.PartyIcon;
    }

    private static CharacterPortraitInfo? PortraitInfo(MenuPanelsCatalog panels, string key) =>
        panels.Character.Portraits.GetValueOrDefault(key) ??
        panels.Character.Portraits.GetValueOrDefault("kiyan");
}

/// <summary>
/// 人物页与背包页共用的队员栏（原版 <c>drawPartyColumn</c>，`UIEquip_CreatePartyControl`）：
/// 104×340 的栏里放三个 104×113 的成员按钮，头像 86×96 落在框内 +(9,9)，
/// 点哪一格就切到那位成员身上，页面不变（不改操控，对应原版 <c>selectMember</c>）。
/// </summary>
public static class MenuMemberColumn
{
    public static void Draw(Control content, Func<string, Texture2D?> texture,
        Func<string, string?> asset, IReadOnlyList<string> ids, Func<string, string?> iconOf,
        string selectedId, Action<string>? select = null)
    {
        for (var index = 0; index < 3; index += 1)
        {
            var id = index < ids.Count ? ids[index] : null;
            var top = 49f + index * 113f;

            PanelGfx.Image(texture, asset("character-party-frame"), 8f, top, 104f, 114f, content);
            if (id is null) continue;

            var memberId = id;
            var button = PanelGfx.Hit(8f, top, 104f, 113f,
                () => { if (memberId != selectedId) select?.Invoke(memberId); }, content);
            PanelGfx.Image(texture, iconOf(memberId), 9f, 9f, 86f, 96f, button);
        }
    }
}
