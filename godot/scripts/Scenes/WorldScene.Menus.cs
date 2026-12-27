using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Content;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;
using Inotia4.Rendering;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private void ToggleBag()
    {
        if (_bagPanel is null) { GD.PushWarning("背包面板还没建好"); return; }

        if (_bagPanel.IsOpen)
        {
            _bagPanel.Close();
            return;
        }

        var member = MemberViewOrPlayer(_menuMemberId);
        var bar = member.IsPlayer
            ? _skills?.Bar() ?? ShortcutBar.For(_bag, member.Owner, [])
            : ShortcutBar.For(_bag, member.Owner,
                member.Skills?.ActiveSkills(_loader.Skills, member.ClassId) ?? []);
        var names = _loader.StoryClasses.Names();
        _bagPanel.Open(new BagPanelContext(
            _bag, _loader.Items, _loader.Stats, _loader.Shops, _loader.MenuPanels,
            _loader.Interface.Assets,
            member,
            () => _session.Money,
            names,
            path => _heroLease.Texture(path),
            bar,
            _loader.Skills,
            _loader.ControlSkin,
            PartyMembers.ActiveIds(_party),
            id => PartyMembers.IconOf(_party, _loader.Campaign.Start.Actor, _loader.World,
                _loader.MenuPanels, id),
            SelectMember: SelectMenuMember,
            Changed: RefreshCharacterFromBag,
            ShowMenuPage,
            Party: _party,
            ReviveTarget: ReviveTargetOf,
            UseRecovery: entryId => UseRecoveryItem(entryId, _menuMemberId),
            Recruited: id =>
            {
                _bagPanel?.Close();
                ShowMenuPage(PartyPanel.Page);
                _partyPanel?.Select(id);
            },
            // 用神灯：关背包页、在主角身边召唤神灯商人 NPC（ 的
            // 0x3e 分支：CHARSYSTEM_Produce(2, 7) + CHAR_AppearFromCharacter——npc-7
            // 绑定功能 6「神灯商店」，玩家走近交互才开店）。
            MerchantSummoned: () =>
            {
                _bagPanel?.Close();
                SummonLampMerchant();
            },
            UiSound: name => _audio?.Ui(name)));
    }

    private bool MenuOpen() =>
        _bagPanel is { IsOpen: true } || _skillPanel is { IsOpen: true } ||
        _statusPanel is { IsOpen: true } || _questPanel is { IsOpen: true } ||
        _partyPanel is { IsOpen: true } || _worldMapPanel is { IsOpen: true } ||
        _systemPanel is { IsOpen: true } || _shopPanel is { IsOpen: true } ||
        _craftPanel is { IsOpen: true };

    private Rect2 CloseButtonRect() =>
        _menuClose is { } root && root.GetChildCount() > 0 && root.GetChild(0) is Control hit
            ? new Rect2(hit.Position, hit.Size)
            : default;

    private void CloseOpenMenuPage() => TryCloseMenuPage();

    private bool TryCloseMenuPage()
    {
        if (_worldMapPanel is { IsOpen: true })
        {
            if (!_worldMapPanel.CloseDetails()) _worldMapPanel.Close();
            return true;
        }
        if (_bagPanel is { IsOpen: true }) { _bagPanel.Close(); return true; }
        if (_skillPanel is { IsOpen: true }) { _skillPanel.Close(); return true; }
        if (_statusPanel is { IsOpen: true }) { _statusPanel.Close(); return true; }
        if (_questPanel is { IsOpen: true }) { if (!_questPanel.Escape()) _questPanel.Close(); return true; }
        if (_partyPanel is { IsOpen: true }) { _partyPanel.Close(); return true; }
        if (_systemPanel is { IsOpen: true }) { _systemPanel.Back(); return true; }
        // 融合器与商人页也是「菜单页」，右上角这个叉对它们必须一样管用。
        // 走各自的 Escape：提示／确认框开着时先收那一层，和按 Esc 是同一条次序。
        if (_craftPanel is { IsOpen: true }) { _craftPanel.Escape(); return true; }
        if (_shopPanel is { IsOpen: true }) { _shopPanel.Escape(); return true; }
        return false;
    }

    /// <summary>
    /// 安卓返回键（引擎的 <c>WM_GO_BACK_REQUEST</c>）。一层一层退，退到底就停在原地。
    ///
    /// 次序与 Esc、右上角那个叉一致：键位编辑器 → 任意菜单页（只退一层）→ 都没开就开系统页。
    /// 退到底**不**退出进程：安卓上一次误触就没了现场，比多点一次菜单难受得多；
    /// 真要离开，系统页里有「返回主菜单」。开系统页前顺手 flush 一次自动存档——
    /// 玩家按返回常常就是要切出去，下一次未必还能活着回来。
    ///
    /// 演出中不响应，和 Esc 的规矩一致；全灭面板开着也不响应（那是结算现场，不该被键盖掉）。
    /// </summary>
    private void HandleBackRequest()
    {
        if (!_worldReady) return;

        if (_layoutEditor is { IsOpen: true })
        {
            _layoutEditor.Cancel();
            return;
        }

        if (_storyPlaying) return;
        if (_defeated || _defeatPanel is { IsOpen: true }) return;

        if (TryCloseMenuPage()) return;

        _autoSaver?.FlushForBackground((long)Time.GetTicksMsec());
        ToggleSystem(SystemPanel.PageSystem);
    }

    /// <summary>
    /// 菜单页签的切换：六个页签（人物／背包／技能／队伍／任务／系统）和系统子页都已接入，
    /// 所以这里是「先把别的页关掉，再开目标页」；只有未知页名才打印提示。
    /// </summary>
    private void ShowMenuPage(string page)
    {
        if (_worldMapPanel is { IsOpen: true }) _worldMapPanel.Close();
        if (page != BagPanel.Page && _bagPanel is { IsOpen: true }) _bagPanel.Close();
        if (page != SkillPanel.Page && _skillPanel is { IsOpen: true }) _skillPanel.Close();
        if (page != StatusPanel.Page && _statusPanel is { IsOpen: true }) _statusPanel.Close();
        if (page != QuestPanel.Page && _questPanel is { IsOpen: true }) _questPanel.Close();
        if (page != PartyPanel.Page && _partyPanel is { IsOpen: true }) _partyPanel.Close();
        var systemPages = page is SystemPanel.PageSystem or SystemPanel.PageSave or SystemPanel.PageLoad
            or SystemPanel.PageSettings;
        if (!systemPages && _systemPanel is { IsOpen: true }) _systemPanel.Close();

        switch (page)
        {
            case BagPanel.Page:
                if (_bagPanel is { IsOpen: false }) ToggleBag();
                break;
            case SkillPanel.Page:
                if (_skillPanel is { IsOpen: false }) ToggleSkills();
                break;
            case StatusPanel.Page:
                if (_statusPanel is { IsOpen: false }) ToggleStatus();
                break;
            case QuestPanel.Page:
                if (_questPanel is { IsOpen: false }) ToggleQuests();
                break;
            case PartyPanel.Page:
                if (_partyPanel is { IsOpen: false }) ToggleParty();
                break;
            case SystemPanel.PageSystem:
            case SystemPanel.PageSave:
            case SystemPanel.PageLoad:
            case SystemPanel.PageSettings:
            case SystemPanel.PageHelp:
                if (_systemPanel is { IsOpen: true }) _systemPanel.ShowPage(page);
                else ToggleSystem(page);
                break;
            default:
                GD.Print($"[menu] 未知页签「{page}」");
                break;
        }
    }

    private void ToggleSystem(string page, SaveSlotRef? quickSlot = null)
    {
        _systemPanel.Open(new SystemPanelContext(
            _saveSlots, _loader.MenuPanels, _loader.Interface.Assets,
            path => _heroLease.Texture(path),
            CaptureSaveGame,
            LoadFromMenuAsync,
            Saved: reference => _currentSaveSlot = reference,
            Deleted: reference =>
            {
                if (_currentSaveSlot == reference) _currentSaveSlot = null;
            },
            ShowPage: ShowMenuPage,
            CloseRequested: () => _systemPanel.Close(),
            ExitToTitle: () => TitleRequest?.Invoke(),
            Display: _displaySettings,
            Controls: _controlSettings,
            Assists: Assists,
            Audio: _audio?.Settings,
            SetAudio: (channel, enabled) => _audio?.SetEnabled(channel, enabled),
            OpenControlEditor: OpenControlEditor,
            Notice: ShowHudNotice), page, quickSlot);
    }

    /// <summary>
    /// 打开键位编辑器：取消未完成的拖动，
    /// 把当前快捷栏喂给预览，再显示这一层。
    ///
    /// 编辑期间菜单本体不画，
    /// 所以这里把系统页整块藏起来，免得底下的按钮还能点到。
    /// </summary>
    private void OpenControlEditor()
    {
        if (_layoutEditor is null) return;
        _systemPanel.SetSuppressed(true);
        _layoutEditor.Open();
    }

    private void CloseControlEditor()
    {
        _systemPanel.SetSuppressed(false);
        if (_systemPanel is { IsOpen: true }) _systemPanel.ShowPage(SystemPanel.PageSettings);
    }

    private void ToggleQuests()
    {
        if (_questPanel is null) { GD.PushWarning("任务面板还没建好"); return; }

        if (_questPanel.IsOpen)
        {
            _questPanel.Close();
            return;
        }

        _questPanel.Open(new QuestPanelContext(
            _loader.Campaign, _journal, _loader.MenuPanels, _loader.Interface.Assets,
            id => _loader.World.Actors.GetValueOrDefault(id)?.Name ?? id,
            path => _heroLease.Texture(path),
            Changed: () => _autoSaver.Request(AutoSaveReason.Quest, (long)Time.GetTicksMsec()),
            ShowMenuPage));
    }

    private void ToggleStatus()
    {
        if (_statusPanel is null || _hero is null)
        {
            GD.PushWarning("人物面板还没建好");
            return;
        }

        if (_statusPanel.IsOpen)
        {
            _statusPanel.Close();
            return;
        }

        var member = MemberViewOrPlayer(_menuMemberId);
        _statusPanel.Open(new StatusPanelContext(
            _session.ResetAttributesAtMenu,
            member, _loader.Stats, _loader.Items, _loader.StoryClasses, _loader.MenuPanels,
            _loader.Interface.Assets,
            allocated => member.IsPlayer
                ? CharacterPanel.Calculate(_loader.Stats, _loader.Items, member.ClassId,
                    member.Level, allocated, _bag.WornInstances)
                : member.Panel,
            path => _heroLease.Texture(path),
            PartyMembers.ActiveIds(_party),
            id => PartyMembers.IconOf(_party, _loader.Campaign.Start.Actor, _loader.World,
                _loader.MenuPanels, id),
            SelectMember: SelectMenuMember,
            Changed: RefreshCharacterFromBag,
            ShowPage: ShowMenuPage,
            CombatModifiers: PartyPassives));
    }

    private PartyMemberView MemberViewOrPlayer(string id)
    {
        var view = PartyMembers.Of(_party, _hero, _loader.Campaign.Start.Actor,
            _loader.World, _loader.StoryClasses, _loader.MenuPanels, id);
        if (view is not null) return view;
        _menuMemberId = "player";
        return PartyMembers.Of(_party, _hero, _loader.Campaign.Start.Actor,
            _loader.World, _loader.StoryClasses, _loader.MenuPanels, "player")!;
    }

    private void SelectMenuMember(string id)
    {
        _menuMemberId = id;
        if (_statusPanel is { IsOpen: true })
        {
            _statusPanel.Close();
            ShowMenuPage(StatusPanel.Page);
        }
        else if (_bagPanel is { IsOpen: true })
        {
            _bagPanel.Close();
            ShowMenuPage(BagPanel.Page);
        }
        else if (_skillPanel is { IsOpen: true })
        {
            OpenSkillPanel(id);
        }
    }

    private void ToggleSkills()
    {
        if (_skillPanel is null || _skills is null) { GD.PushWarning("技能面板还没建好"); return; }

        if (_skillPanel.IsOpen)
        {
            _skillPanel.Close();
            return;
        }

        OpenSkillPanel(_menuMemberId);
    }

    /// <summary>
    /// 按指定队员画技能面板：新打开从「技能」分类看起；页内点队员头像换人时
    /// 面板已经开着，走 <see cref="SkillPanel.SwitchMember"/> 留在当前分类。
    /// </summary>
    private void OpenSkillPanel(string memberId)
    {
        if (_skillPanel is null || _skills is null) return;

        var member = MemberViewOrPlayer(memberId);
        var context = new SkillPanelContext(
            _session.ResetSkillsAtMenu,
            member, _skills, _loader.Skills, _loader.MenuPanels, _loader.ControlSkin,
            path => _heroLease.Texture(path), _bag,
            PartyMembers.ActiveIds(_party),
            id => PartyMembers.IconOf(_party, _loader.Campaign.Start.Actor, _loader.World,
                _loader.MenuPanels, id),
            Party: _party,
            SelectMember: SelectMenuMember,
            Changed: RefreshCharacterFromBag,
            StoryAssets: _loader.Interface.Assets, ShowPage: ShowMenuPage);
        if (_skillPanel.IsOpen) _skillPanel.SwitchMember(context);
        else _skillPanel.Open(context);
    }

    private void ToggleParty()
    {
        if (_partyPanel is null || _party is null || _skills is null)
        {
            GD.PushWarning("队伍面板还没建好");
            return;
        }

        if (_partyPanel.IsOpen)
        {
            _partyPanel.Close();
            return;
        }

        _partyPanel.Open(new PartyPanelContext(
            _party, slot =>
            {
                _session.UnlockMercenarySlot(slot);
                _autoSaver.Request(AutoSaveReason.Purchase, (long)Time.GetTicksMsec());
            }, () => _session.Money, _loader.Campaign.Start.Actor, _loader.World,
            _loader.StoryClasses, _loader.Skills, _skills,
            _loader.MenuPanels, _loader.Interface.Assets,
            path => _heroLease.Texture(path),
            Inspect: (id, page) =>
            {
                _menuMemberId = id;
                ShowMenuPage(page);
            },
            ShowPage: ShowMenuPage));
    }

    private bool TakesQuestSlot(MapNpc npc)
    {
        var quest = _journal.SlotFor(npc.ActorId, npc.CharacterId);
        return quest is not null &&
               _journal.StatusOf(quest.Id) is QuestStatus.Available or QuestStatus.Ready;
    }

    private bool IsFusionMachine(string actorId) =>
        _loader.World.Actors.TryGetValue(actorId, out var actor) && actor.Service == "fusion-machine";

    /// <summary>
    /// 用神灯：在主角身边召唤神灯商人 NPC（ 用途 0x3e 的分支：
    /// <c>CHARSYSTEM_Produce(2, 7)</c> 造出 npc-7、<c>CHAR_AppearFromCharacter</c> 让他
    /// 在主角旁边现身）。npc-7 绑定功能 6「神灯商店」，玩家走近交互才开店——
    /// 原版没有任何一张地图摆放他，只能靠这条路召出来。
    /// 已在场就不重复立（原版再按一次只是再耗一盏灯，商人仍是那一个）。
    /// </summary>
    private void SummonLampMerchant()
    {
        if (_npcs.Any(npc => npc.CharacterId == "npc-7")) return;
        if (!_loader.World.Actors.TryGetValue("lamp-dealer-007", out var definition))
        {
            GD.PushWarning("神灯商人的角色定义缺失");
            return;
        }

        const string entityId = "summoned-lamp-dealer";
        var spot = NearestSummonSpot(ControlPosition, definition.Collision)
                   ?? SettleLanding(NavigationShape.Of(definition.Collision), ControlPosition,
                       new NavigationIgnore(PlayerCombatId));

        var actor = new ActorNode { Name = entityId };
        _entities.AddChild(actor);
        actor.Setup(definition, _mapLease!, "south");
        actor.TeleportTo(new Vector2(spot.X, spot.Y));
        _npcs.Add(new MapNpc(actor, entityId, "lamp-dealer-007", "npc-7", definition, OneTime: false));

        EvictPlayerFrom(spot, definition.Collision, definition.Id);

        GD.Print($"[lamp] 神灯商人现身于 ({spot.X:F0}, {spot.Y:F0})");
        UpdateInteraction();
    }

    /// <summary>
    /// 开一家店。：店面按当前地图定级，
    /// 十六个货位全图共用（换图才清），所以这里只把当前地图 id 传进去。
    /// </summary>
    private void OpenShop(string shopId)
    {
        if (_shopPanel is null)
        {
            GD.PushWarning("商店面板还没建好");
            return;
        }

        try
        {
            var store = new Storefront(_loader.Shops, _loader.Items, _loader.Stats, _session, shopId, _map.Id);
            _shopPanel.Open(new ShopPanelContext(store, _loader.Shops, _loader.Items, _loader.Stats,
                _loader.MenuPanels, _session, _classId, _session.PlayerLevel,
                _loader.StoryClasses.NameOf(_classId), _loader.StoryClasses.Names(),
                path => _heroLease.Texture(path), RefreshCharacterFromBag));
            GD.Print($"[shop] {store.Shop.Name}：{store.Offers.Count} 件在架" +
                     (store.Category is { } category ? $"（{category}）" : string.Empty));
        }
        catch (Exception error)
        {
            GD.PushWarning($"商店打开失败：{error.Message}");
        }
    }

    private void OpenCrafting(string actorId)
    {
        if (_craftPanel is null)
        {
            GD.PushWarning("合成面板还没建好");
            return;
        }

        var name = _loader.World.Actors.TryGetValue(actorId, out var actor) && actor.Name.Length > 0
            ? actor.Name
            : actorId;

        var crafting = new EquipmentCrafting(_loader.Crafting, _loader.Items, _session, _bag);
        var fusion = new FusionBench(_loader.Fusion, _loader.Items, _session, _bag);
        IReadOnlyDictionary<string, EnemyLocationHint>? locations = null;
        FusionMaterialSources Sources(string id)
        {
            locations ??= _loader.EnemyMaps.Locate(_loader.World, _loader.Links, _map, _session.PlayerLevel,
                gate => _session.StoryWorld.ExitEnabled(_map.Id, gate), _session.StoryWorld.EnemyAvailable);
            return FusionMaterialSources.Find(id, fusion.Catalog, _loader.Shops, _loader.Drops, _loader.Battle, locations);
        }

        _craftPanel.Open(new CraftingPanelContext(crafting, _loader.Items, _loader.Stats, _loader.Shops,
            _loader.MenuPanels, _session, name, _classId, _loader.StoryClasses.NameOf(_classId),
            _session.PlayerLevel, _loader.StoryClasses.Names(), path => _heroLease.Texture(path),
            Sources,
            fusion, Random.Shared.NextDouble, RefreshCharacterFromBag,
            UiSound: name => _audio?.Ui(name),
            Machine: actor is null ? null : () =>
            {
                var machine = new CharacterVisual();
                machine.Build(actor, _heroLease, "idle-south", false);
                return machine;
            }));
        GD.Print($"[craft] {name}：{crafting.Catalog.Operations.Count} 档混沌 + " +
                 $"{fusion.Catalog.Recipes.Length} 条配方（金币 {_session.Money}）");
    }

    private void PrintPanel()    {
        var bare = CharacterPanel.Calculate(_loader.Stats, _loader.Items, _classId, 1);

        foreach (var (slot, entry) in _bag.WornInstances)
            GD.Print($"[gear] {slot}: {_loader.Items.Get(entry.ItemId).Name}" +
                     $"（+{entry.Enhancement}，词条 {entry.Numbers?.Modifiers.Count ?? 0} 条，" +
                     $"孔 {entry.Numbers?.Sockets ?? 0}）");

        Describe("徒手", bare);
        Describe("装备后", _panel);
        return;

        void Describe(string label, CharacterPanel panel) =>
            GD.Print($"[panel] {_classId} 1 级（{label}，武器 {panel.WeaponKind}）：" +
                     $"攻 {panel.PhysicalAttack}，魔攻 {panel.MagicAttack}，血 {panel.MaxHealth}，" +
                     $"防 {panel.BaseDefense}，物理减伤 {panel.PhysicalResistance}‰，" +
                     $"命中 {panel.HitRate}‰，回避 {panel.EvasionRate}‰，" +
                     $"暴击 {panel.CriticalRate}‰，盾挡 {(panel.OffHandShield ? panel.ShieldBlock : 0)}‰");
    }

    private void QuickSave()
    {
        if (_map is null || _storyPlaying || _defeated || _loadingWorld || MenuOpen()) return;
        if (_map.NoSave)
        {
            ShowHudNotice("此处无法存档，离开后可继续保存。");
            return;
        }
        // 从自动档继续时没有手动槽，交给玩家选择。已绑定的手动槽也走同一套覆盖确认。
        ToggleSystem(SystemPanel.PageQuickSave, _currentSaveSlot);
    }

    /// <summary>
    /// 先看当前区域，切换到世界地图后可传送到已到访的主要地点。
    /// </summary>
    private void QuickMap()
    {
        if (_map is null || _mapLease is not { } lease || _storyPlaying || _defeated || _loadingWorld || MenuOpen()) return;
        if (_worldMapPanel is null)
        {
            GD.PushWarning("世界地图面板还没建好");
            return;
        }

        var guide = BuildMapGuide();
        _worldMapPanel.Open(new WorldMapPanelContext(
            guide,
            root => MapLayerRenderer.Build(guide.Map, _loader.PropFiles(), lease, root),
            WorldTravelCatalog.Places,
            _session.Travel.Visited,
            _session.Travel.PlaceAt(_session.MapId)?.Id,
            path => _heroLease.Texture(path),
            key => _loader.MenuPanels.Asset(key),
            TravelTo, id => DescribeMap(guide, id)));
    }

    private MapDetails DescribeMap(MapGuide guide, string id)
    {
        var map = _loader.LoadMap(id);
        var story = _session.StoryWorld;
        var options = new MapSpawnSelectionOptions(_questEnemyWatch?.Snapshot().Ids,
            spawn => story.Visible(spawn.Id) && story.EnemyAvailable(id, spawn.EnemyId));
        var enemies = MapDetails.RegularEnemies(map, _loader.Battle, _session.PlayerLevel, options);
        var facilities = MapDetails.IncludeRooms(map, gate => story.ExitEnabled(id, gate),
            _loader.LoadMap, Facilities).Distinct().ToArray();
        return new MapDetails(map.Name, enemies, facilities);

        IEnumerable<MapFacility> Facilities(MapDefinition area)
        {
            if (area.Id == guide.Map.Id)
            {
                foreach (var marker in guide.Markers.Where(m => MapDetails.IsFacility(m.Kind)))
                    yield return new MapFacility(marker.Kind, marker.Name);
                yield break;
            }

            var active = _loader.Campaign.PlacementTable.Where(p => p.Map == area.Id && IsAuthoredActive(p)).ToArray();
            var entities = area.Entities.Where(e => !active.Any(p => ReplacesMapEntity(p, e)))
                .Concat(active.Select(p => new MapEntity { Id = p.Id, Actor = p.Actor, CharacterId = p.CharacterId }))
                .ToArray();
            foreach (var e in story.ProjectEntities(area.Id, entities))
            {
                if (!story.Visible(e.Id) || _session.Props.IsConsumed(area.Id, e.Id)) continue;
                var marker = DescribeMarker(e.Actor, e.CharacterId, e.Objective, false, false, Vec2.Zero);
                if (marker is not null && MapDetails.IsFacility(marker.Kind))
                    yield return new MapFacility(marker.Kind, marker.Name);
            }
        }
    }

    private MapMarker? DescribeMarker(string actor, string? character, string? objective, bool chest, bool spring, Vec2 point)
    {
        var slot = _journal.SlotFor(actor, character);
        var status = slot is not null && QuestBook.QuestIsVisible(slot)
            ? _journal.StatusOf(slot.Id) : QuestStatus.Locked;
        var shop = _loader.Shops.Shops.GetValueOrDefault(actor);
        var kind = MapGuide.MarkerKind(status, IsFusionMachine(actor), shop is not null && objective is null,
            _loader.NpcFunctions.ActionOf(character)?.Behavior?.Kind, chest, spring);
        if (kind is null) return null;
        var name = kind == "商店" ? shop?.Name : _loader.World.Actors.GetValueOrDefault(actor)?.Name;
        return new MapMarker(point, string.IsNullOrWhiteSpace(name) ? kind : name, kind);
    }

    private MapGuide CreateMapGuide() => new(_map, ControlPosition, _loader.World, _loader.Links,
        gate => _session.StoryWorld.ExitEnabled(_map.Id, gate));

    private MapGuide BuildMapGuide()
    {
        var guide = CreateMapGuide();
        foreach (var questId in _journal.RunningQuestIds)
            if (_loader.Campaign.FindQuest(questId) is { } quest)
                guide.Track(quest, _journal.StatusOf(questId), _journal);

        foreach (var npc in _npcs)
        {
            if (!npc.Node.Visible || _session.Props.IsConsumed(_map.Id, npc.EntityId)) continue;
            if (npc.ChestKind is not null && _session.Chests.IsOpened(_map.Id, npc.EntityId, npc.OneTime)) continue;
            if (npc.Spring && _session.Springs.IsEmpty(_map.Id, npc.EntityId)) continue;

            var position = npc.Node.Position;
            var marker = DescribeMarker(npc.ActorId, npc.CharacterId, npc.Objective, npc.ChestKind is not null,
                npc.Spring, new Vec2(position.X, position.Y));
            if (marker is not null) guide.Markers.Add(marker);
        }
        return guide;
    }
}
