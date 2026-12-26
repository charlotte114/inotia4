using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Content;
using Inotia4.Domain.Party;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private string ResolveClassId()
    {
        var resume = TitleResume ?? ContinueSlot();
        if (resume is { } slot && _saveSlots.Inspect(slot) is SlotReading.Ok ok &&
            ok.Game.Session.ClassId is { Length: > 0 } saved &&
            _loader.StoryClasses.Class(saved) is not null)
            return saved;

        if (TitleClassId is { Length: > 0 } chosen && _loader.StoryClasses.Class(chosen) is not null)
            return chosen;

        if (DebugClassOverride() is { } overridden) return overridden;

        var fallback = _loader.StoryClasses.DefaultClass;
        return fallback.Length > 0 && _loader.StoryClasses.Class(fallback) is not null
            ? fallback
            : FallbackClassId;
    }

    /// <summary>
    /// 调试参数 <c>--class &lt;职业 id&gt;</c>：把开局职业钉到指定值。
    /// 优先级最低（读档与标题页的选择都排在它前面）——它只是自检用的默认值，
    /// 有存档或玩家选了职业时不该覆盖它们。自检要按职业跑技能冒烟（<c>--skillplaycheck</c>），
    /// 每个职业一次进程，职业必须在建角色卡之前定下来（角色卡的 ClassId 是只读的）。
    /// </summary>
    private string? DebugClassOverride()
    {
        var arguments = OS.GetCmdlineUserArgs();
        var index = Array.IndexOf(arguments, "--class");
        if (index < 0 || index + 1 >= arguments.Length) return null;
        var classId = arguments[index + 1];
        return _loader.StoryClasses.Class(classId) is not null ? classId : null;
    }

    private static SaveSlotRef? ContinueSlot()
    {
        var arguments = OS.GetCmdlineUserArgs();
        var index = Array.IndexOf(arguments, "--continue");
        if (index < 0 || index + 1 >= arguments.Length) return null;
        return SaveSlotRef.TryParse(arguments[index + 1], out var slot) ? slot : null;
    }

    private void SetUpCharacter()
    {
        _hero = new BattleCharacter(_classId, _loader.Stats, _loader.Items);
        if (_session.PlayerLevel > 1) _hero.AddExperience(LevelUpExperience(_session.PlayerLevel));
        _bag = _hero.Bag;

        _session.Bag = _bag;
        _session.StartMap = _loader.Campaign.Start.Map;
        _session.Hero = _hero;

        // 队伍名册：十八格佣兵、两个上阵位、佣兵团技能。
        // 招募中途失败要把整份会话（背包、名册、金币）回滚，所以把事务入口一起交给它。
        _party = new PartyRoster(_hero, _loader.Stats, _loader.Items, _loader.Companions,
            () => { }, onRecruited: ReportRecruit, transaction: action => action());
        _session.Party = _party;

        _skills = new StorySkillProgression(_hero, _loader.Skills);
        _hero.SkillUseHandler = (item, skill) => _skills.ApplyItem(item, skill);
        _session.Skills = _skills;

        _panel = _hero.Panel;
    }

    private void ReportRecruit(string itemId, string memberId)
    {
        GD.Print($"[party] 招募 {memberId}（{itemId}）");
        if (_tracker is null) return;
        foreach (var questId in _tracker.ReportRecruit(itemId))
            GD.Print($"[quest] {questId} 目标达成，可以回去了");
    }

    private int LevelUpExperience(int targetLevel)
    {
        var total = 0;
        for (var level = 1; level < targetLevel && level < _loader.Stats.MaxLevel; level += 1)
            total += _loader.Stats.ExperienceToNext(level) ?? 0;
        return total;
    }

    private void RefreshCharacterFromBag()
    {
        _panel = _hero?.Panel ?? _panel;
        _playerFighter = _panel.ToFighter();
    }

    /// <summary>
    /// 背包里用复活卷轴时的目标。原来固定传「当前控制者」——可主角一倒下，
    /// 控制权就交给还站着的佣兵，于是卷轴总是对活人使用、被「请选择已倒下的上阵队员」挡回，
    /// 玩家看着背包里的卷轴却救不倒下的主角。
    ///
    /// 现在优先救「玩家在角色页选中的倒下队员」，其次救任意一名倒下的上阵队员；
    /// 没人倒下时才回退到选中者，由 <see cref="PartyRoster.Revive"/> 照常拒绝。
    /// 复活圣文不挑目标（要求全队阵亡、复活全部），传谁都一样。
    /// </summary>
    private string ReviveTargetOf() => _party?.ReviveTarget(_menuMemberId) ?? _menuMemberId;

    public void UpdateEquipment()
    {
        var recipe = CostumeRecipeFor(PlayerCombatId);
        if (recipe is not null)
            _session.FrenzyAnimations.UpdateEquipment(PlayerCombatId, recipe.FrenzyAttack?.CycleFrames);

        _playerAttack = ResolvePlayerAttack();
        if (_playerCombat is null) return;
        _playerCombat.Cancel(true);
        if (_playerAttack is { } attack) _playerCombat.SetBasicAttack(attack);
    }

    private ActorDefinition? ActorDefinitionOf(string memberId)
    {
        if (memberId == PlayerCombatId) return _player?.Definition;
        var ally = _allies.FirstOrDefault(entry => entry.MemberId == memberId);
        return ally is not null && GodotObject.IsInstanceValid(ally.Node) ? ally.Node.Definition : null;
    }

    private int _outfitBagRevision = -1;

    private void ProjectEquipment()
    {
        // 换人和重新进图时 SyncAllies 会使这次检查失效。物品数量变化仍需通过
        // 下面的装备对比，只有外观或武器确实变化才重建动作。
        if (_bag is null || _outfitBagRevision == _bag.Revision) return;
        _outfitBagRevision = _bag.Revision;
        ProjectPlayerEquipment();
        ProjectMemberEquipment();
    }

    private void ProjectMemberEquipment()
    {
        if (_bag is null) return;
        foreach (var ally in _allies.ToList())
        {
            var equipment = _bag.EquipmentItems(_bag.EquipmentFor(ally.MemberId));
            var signature = string.Join(",",
                equipment.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => $"{pair.Key}={pair.Value}"));
            if (_memberEquipmentSignatures.TryGetValue(ally.MemberId, out var last) && last == signature) continue;
            _memberEquipmentSignatures[ally.MemberId] = signature;

            var classId = MemberClassId(ally.MemberId);
            if (CostumeRecipeFor(ally.MemberId, classId) is { } recipe)
                _session.FrenzyAnimations.UpdateEquipment(ally.MemberId, recipe.FrenzyAttack?.CycleFrames);

            var attack = ResolveMemberAttack(ally.MemberId, classId, ally.Node.Definition);
            if (attack is null) continue;
            _memberAttacks[ally.MemberId] = attack;
            ally.Ai.CombatController.Cancel(true);
            ally.Ai.CombatController.SetBasicAttack(attack);
        }
    }

    private void ProjectPlayerEquipment()
    {
        if (_bag is null || _hero is null) return;
        var equipment = _bag.EquipmentItems(_bag.EquipmentFor(PlayerCombatId));
        var signature = string.Join(",",
            equipment.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}={pair.Value}"));
        if (signature == _playerEquipmentSignature) return;
        _playerEquipmentSignature = signature;
        ApplyPlayerOutfit();
        UpdateEquipment();
    }

    private Inotia4.Domain.Content.ActorDefinition? StageMemberAppearance(string memberId)
    {
        if (_outfits is null || _bag is null || _party is null) return null;
        var member = _party.Get(memberId);
        if (member is null) return null;

        var baseActor = _loader.World.Actors.GetValueOrDefault(member.Definition.Actor);
        if (baseActor is null) return null;

        var outfit = _outfits.Prepare(baseActor, _bag.EquipmentItems(_bag.EquipmentFor(memberId)),
            member.ClassId, baseActor.Id, _outfits.ChannelFor($"stage:{memberId}"));
        return outfit.Actor;
    }

    private void ApplyPlayerOutfit()
    {
        if (_outfits is null || _heroBase is null || _bag is null || _player is null) return;

        var equipment = _bag.EquipmentItems(_bag.EquipmentFor(PlayerCombatId));
        var outfit = _outfits.Prepare(_heroBase, equipment, _classId, _heroBase.Id,
            _outfits.ChannelFor("player"));
        if (ReferenceEquals(_playerOutfit, outfit)) return;

        _playerOutfit = outfit;
        _player.SetAppearance(outfit.Actor);
        if (_overhead is not null && GodotObject.IsInstanceValid(_overhead))
            _player.MoveChild(_overhead, _player.GetChildCount() - 1);
        _stage?.SetHeroAppearance(outfit.Actor);
    }
}
