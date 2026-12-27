using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Application;
using Inotia4.Domain;
using Inotia4.Domain.Audio;
using Inotia4.Domain.Character;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Story;
using Inotia4.Domain.Ui;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private void RefreshOverheadStatus()
    {
        var showMarker = _allies.Count > 0 && (CanControl() || _layoutEditor is { IsOpen: true });
        if (_overhead is not null && GodotObject.IsInstanceValid(_overhead))
            _overhead.Sync(showMarker && ControlledId == PlayerCombatId, _player.Definition.HeadAnchor);

        foreach (var ally in _allies)
        {
            if (!GodotObject.IsInstanceValid(ally.Overhead)) continue;
            ally.Overhead.Sync(showMarker && ControlledId == ally.MemberId, ally.Node.Definition.HeadAnchor);
        }
    }

    /// <summary>
    /// 名条每帧同步。
    ///
    /// 名字取「摆放名优先、否则人物名」：内容里 2619 个摆放没有一个写 `name` 覆盖，
    /// 所以实际永远是人物定义里的中文名；Godot 的 <c>MapEntity</c> 因此也没建模这个字段。
    /// 能操作或正在编辑操控布局时显示。
    /// </summary>
    private void SyncNameBanner()
    {
        if (_nameBanner is null) return;
        _nameBanner.Sync(
            (CanControl() && _statusHud is not { TargetVisible: true }) || _layoutEditor is { IsOpen: true },
            _nearNpc is { } near && near.Definition.Name.Length > 0 ? near.Definition.Name : null);
    }

    private StatusMemberValues ReadControlledValues()
    {
        var view = MemberViewOrPlayer(ControlledId);
        return new StatusMemberValues(view.Level, view.Player.Health, view.Player.MaxHealth,
            view.Player.Mana, view.Player.MaxMana, view.Player.Experience, view.Player.NextLevelExperience);
    }

    private string? HudPortraitFor(string id)
    {
        if (id == PlayerCombatId) return _loader.StatusHud.Assets.GetValueOrDefault("player-portrait");
        var member = _party?.Get(id);
        if (member is null) return null;
        var actor = _loader.World.Actors.GetValueOrDefault(member.Definition.Actor);
        if (member.Source == "story" && !string.IsNullOrEmpty(actor?.Portrait))
            return _loader.MenuPanels.Character.Portraits.GetValueOrDefault(actor!.Portrait!)?.PartyIcon;
        return _loader.MenuPanels.Asset($"party-class-{member.ClassId}");
    }

    private IReadOnlyList<(string Id, StatusMemberValues Values, bool Living, string? Portrait)> ReadOtherMembers()
    {
        var list = new List<(string, StatusMemberValues, bool, string?)>();
        foreach (var id in PartyMembers.ActiveIds(_party))
        {
            if (id == ControlledId) continue;
            var view = PartyMembers.Of(_party, _hero, _loader.Campaign.Start.Actor,
                _loader.World, _loader.StoryClasses, _loader.MenuPanels, id);
            if (view is null) continue;
            list.Add((id,
                new StatusMemberValues(view.Level, view.Player.Health, view.Player.MaxHealth,
                    view.Player.Mana, view.Player.MaxMana, view.Player.Experience, view.Player.NextLevelExperience),
                _party?.Alive(id) ?? view.Player.Health > 0,
                // 头像与「谁是当前操控者」用同一条规则，
                // 不能拿菜单那套 memberArt 顶上——两者在「剧情伙伴没配立绘」时结果不同。
                HudPortraitFor(id)));
        }

        return list;
    }

    private void UseShortcutItem(string itemId)
    {
        if (!CanControl()) return;
        var entry = _bag.Entries.FirstOrDefault(value => value.ItemId == itemId);
        if (entry is null) return;

        if (ItemUseRules.UsesPartyMembers(_bag.Catalog.Get(entry.ItemId).Use?.Kind))
        {
            var recovery = UseRecoveryItem(entry.Id);
            if (!recovery.Used) ShowHudNotice(recovery.ProblemText);
            RefreshCharacterFromBag();
            return;
        }

        try
        {
            _bag.Use(entry.Id);
            RefreshCharacterFromBag();
        }
        catch (Exception error)
        {
            ShowHudNotice(error.Message);
        }
    }

    private RecoveryResult UseRecoveryItem(string entryId, string? userId = null)
    {
        // 背包本身会暂停地图操作，面板使用与战斗快捷键共用同一结算。
        if (!CanControl() && !(userId is not null && _bagPanel is { IsOpen: true }))
            return RecoveryResult.Reject("unavailable");
        var controlled = userId ?? ControlledId;

        var members = new List<IRecoveryMember>();
        foreach (var id in _party?.ActiveIds ?? [PlayerCombatId])
        {
            if (id == PlayerCombatId)
            {
                if (_hero is not null)
                    members.Add(new RecoveryTarget(id, () => _hero.Player, _hero.SetHealth, _hero.SetMana));
            }
            else if (_party?.Get(id) is { } companion)
            {
                members.Add(new RecoveryTarget(id, () => companion.Player,
                    companion.SetHealth, companion.SetMana));
            }
        }

        var modifiers = new RecoveryModifiers(
            Sleeping: Conditions.HasState(controlled, "sleep"),
            RecoveryBonus: _session.GroupModifiers().GetValueOrDefault("potion-recovery") != 0,
            CooldownReductionMs: _session.GroupModifiers().GetValueOrDefault("potion-cooldown-ms"));

        var result = _session.Recovery.Use(_bag, entryId, members, controlled, modifiers, _random.NextDouble, Conditions);
        if (!result.Used) return result;

        foreach (var memberId in result.Effects)
        {
            ResourceCapacityOf(memberId, "maxHealth");
            if (ActorNodeOf(memberId) is { } healed) _outcomes?.Recover(healed);
        }

        _audio?.Ui("heal");
        RefreshCharacterFromBag();
        _statusHud?.Refresh();   // 数值变了，状态条跟着刷
        return result;
    }

    private void SwapShortcutPage()
    {
        if (!CanControl()) return;
        var member = MemberViewOrPlayer(_party?.ControlledId ?? "player");
        var configuration = member.IsPlayer ? (SkillConfiguration?)_skills : member.Skills;
        configuration?.NextShortcutPage(member.ClassId);
    }

    private void RefreshShortcutPage()
    {
        var owner = ControlledId;
        var companion = owner == PlayerCombatId ? null : _party?.Get(owner);
        SkillConfiguration? configuration = owner == PlayerCombatId ? _skills : companion?.Skills;
        if (configuration is null)
        {
            _shortcutSource = null;
            _actionControls.SetShortcutPage([]);
            return;
        }

        // 换人、翻页、学技能、调整快捷栏或读档时才重取配置。可用性和冷却仍然每帧读现场。
        var source = (owner, configuration, configuration.Version, _bag.Revision);
        if (_shortcutSource != source)
        {
            var classId = companion?.ClassId ?? _classId;
            var bar = configuration is StorySkillProgression hero
                ? hero.Bar()
                : ShortcutBar.For(_bag, owner, configuration.ActiveSkills(_loader.Skills, classId));
            var entries = bar.Page(configuration.ShortcutPage(classId));
            var levels = configuration.Draft(_loader.Skills, classId);
            for (var index = 0; index < _shortcutSlots.Length; index++)
            {
                var entry = entries[index];
                _shortcutActions[index] = null;
                if (entry is null)
                {
                    _shortcutSlots[index] = HudShortcutSlot.Empty;
                    continue;
                }
                if (entry.Kind == ShortcutEntry.SkillKind)
                {
                    var skill = _loader.Skills.Skills.GetValueOrDefault(entry.Id);
                    _shortcutSlots[index] = new(entry, skill?.Icon, 0, false);
                    var action = companion is null ? skill?.Action : skill?.Companion?.Action;
                    if (action is not null)
                        _shortcutActions[index] = new SkillPlayback(entry.Id, action, levels.LevelOf(entry.Id));
                }
                else
                {
                    var item = _loader.Items.Items.GetValueOrDefault(entry.Id);
                    var count = _bag.Count(entry.Id);
                    _shortcutSlots[index] = new(entry, item?.Icon, count, count > 0);
                }
            }
            _shortcutSource = source;
        }

        var ally = companion is null ? null : FindPartyAlly(owner);
        var (recoveryRemaining, recoveryDuration, _) = _session.Recovery.Cooldown();
        for (var index = 0; index < _shortcutSlots.Length; index++)
        {
            ref var slot = ref _shortcutSlots[index];
            if (slot.Entry is not { } entry) continue;
            if (entry.Kind == ShortcutEntry.SkillKind)
            {
                var cooldown = _cooldowns.ActiveCooldown(owner, entry.Id);
                var enabled = cooldown is null && _shortcutActions[index] is { } skill &&
                              CanUseShortcutSkill(owner, ally, skill);
                slot = slot with { Enabled = enabled, Cooldown = cooldown };
            }
            else
            {
                var cooldown = _loader.Items.Items.GetValueOrDefault(entry.Id)?.Use?.Kind switch
                {
                    ItemUseRules.PartyBuff => _session.Recovery.ScrollCooldown(),
                    ItemUseRules.RecoverHealth when recoveryRemaining > 0 && recoveryDuration > 0 =>
                        new Cooldown(recoveryRemaining, recoveryDuration),
                    _ => null,
                };
                slot = slot with { Cooldown = cooldown };
            }
        }

        _actionControls.SetShortcutPage(_shortcutSlots);
    }

    private bool CanUseShortcutSkill(string owner, PartyAlly? ally, SkillPlayback skill)
    {
        if (owner != PlayerCombatId)
            return ally is not null && ally.Ai.CombatController.CanSelectSkill(skill) &&
                   PartySkillManaCost(owner, skill.Id, skill.Level ?? 0) is { } memberCost &&
                   ally.Port.CanSpendMana(memberCost);

        if (_playerCombat is null || _skills is null) return false;
        var port = _shortcutPort ??= new PlayerCombatPort(this);
        return port.CanSelectSkill(skill) && port.ManaCost(skill) is { } cost && PlayerMana >= cost;
    }

    private void CastShortcutSkill(string skillId)
    {
        if (!CanControl()) return;
        if (PlayerCastSkill(skillId) is not { } failure) return;
        ShowHudNotice(failure switch
        {
            "no-skill" => "该技能需要装备对应武器",
            "no-mana" => "法力不足",
            "cooldown" => "技能还在冷却",
            "no-target" => "没有可攻击的目标",
            "unavailable" => "当前无法使用该技能",
            _ => "现在用不了这个技能",
        });
    }

    private void ShowHudNotice(string message)
    {
        _hudNotice.Text = message;
        _hudNoticeRemainingMs = InstantMessages.DurationMs;
        PlaceHudNotice();
        _hudNotice.Modulate = Colors.White;
        _hudNotice.Visible = true;
    }

    private void PlaceHudNotice()
    {
        var size = GetViewportRect().Size;
        var (x, y) = InstantMessages.Point(size.X, size.Y);
        const float halfWidth = 280f;
        _hudNotice.OffsetLeft = x - halfWidth;
        _hudNotice.OffsetRight = x + halfWidth;
        _hudNotice.OffsetTop = y;
        _hudNotice.OffsetBottom = y + 40f;
    }

    private void TickHudNotice(float deltaMs)
    {
        if (_hudNoticeRemainingMs <= 0)
        {
            if (_hudNotice.Visible) _hudNotice.Visible = false;
            return;
        }

        _hudNoticeRemainingMs -= (long)Math.Round(deltaMs);
        var alpha = InstantMessages.Alpha(_hudNoticeRemainingMs);
        if (alpha <= 0f)
        {
            _hudNoticeRemainingMs = 0;
            _hudNotice.Visible = false;
            return;
        }

        var blocked = _loadingWorld || _defeated || _defeatPanel is { IsOpen: true } ||
                      _dialogue.Visible || _choice.Visible || _questPopup.Visible;
        if (blocked)
        {
            _hudNotice.Visible = false;
            return;
        }

        PlaceHudNotice();
        _hudNotice.Modulate = new Color(1f, 1f, 1f, alpha);
        _hudNotice.Visible = true;
    }

    private static string? ReadUserText(string key) => UserStorage.Read(key);

    private static void WriteUserText(string key, string content) => UserStorage.Write(key, content);

    private void RefreshHudText()
    {
        int? fps = _displaySettings.Fps ? (int)Engine.GetFramesPerSecond() : null;
        var x = Mathf.RoundToInt(_position.X);
        var y = Mathf.RoundToInt(_position.Y);
        var location = (_map.Name, _session.Visit, _player.Facing, x, y, fps, _route?.State);
        if (_shownLocation != location)
        {
            _shownLocation = location;
            var route = _route is null ? string.Empty : $" → {_route.State}";
            SetLocationLine($"{_map.Name} v{_session.Visit} {FacingLabel(_player.Facing)} ({x}, {y}){route}",
                fps.HasValue ? $"FPS {fps}" : string.Empty);
        }

        var questSource = (_map.Id, _journal.Book.Version);
        if (_shownQuest != questSource)
        {
            _shownQuest = questSource;
            RefreshQuestHud();
        }
        SetHudLine(_hintHud, InteractionHud());
        SetHudLine(_lootHud, LootHud());
        SetHudLine(_lootMissedHud, LootMissedHud());
    }

    private (string Map, int Version)? _shownQuest;
    private Label _questPlaceHud = null!;

    private const int FpsGap = 5;

    private void SetLocationLine(string location, string rate)
    {
        SetHudLine(_hud, location);
        SetHudLine(_fpsHud, rate);
        FitLocationLine();
    }

    private void FitLocationLine()
    {
        // 宽屏下帧率紧跟坐标。按锚点计算宽度，缩窄窗口时不受上一次最小宽度限制。
        var width = GetViewportRect().Size.X * _hudColumn.AnchorRight + _hudColumn.OffsetRight - _hudColumn.OffsetLeft;
        if (_fpsHud.Visible) width -= _fpsHud.GetCombinedMinimumSize().X + FpsGap;
        var textWidth = _hud.GetThemeFont("font").GetStringSize(_hud.Text, HorizontalAlignment.Left, -1,
            _hud.GetThemeFontSize("font_size")).X;
        _hud.CustomMinimumSize = new Vector2(Mathf.Clamp(Mathf.Ceil(textWidth), 1, Mathf.Floor(width)), 0);
    }

    private string InteractionHud()
    {
        if (_nearNpc is not { } npc || _storyPlaying) return string.Empty;

        var name = _loader.World.Actors.TryGetValue(npc.ActorId, out var definition) && definition.Name.Length > 0
            ? definition.Name
            : npc.ActorId;

        if (npc.ChestKind is not null) return $"开箱：{name}";

        if (npc.Spring) return $"喝泉水：{name}";

        var slot = _journal.SlotFor(npc.ActorId, npc.CharacterId);
        var marker = slot is null
            ? string.Empty
            : _journal.StatusOf(slot.Id) switch
            {
                QuestStatus.Available => "（有任务可接）",
                QuestStatus.Ready => "（可以交付）",
                _ => "（可以谈进度）",
            };

        return $"交谈：{name}{marker}";
    }

    private void RefreshQuestHud()
    {
        if (_tracker?.Guidance() is not { } quest)
        {
            SetHudLine(_questHud, string.Empty);
            SetHudLine(_questPlaceHud, string.Empty);
            return;
        }

        var goal = _tracker.GoalText(quest);
        var progress = goal.Length > 0 ? $"：{goal}" : string.Empty;
        if (quest.Goals is [{ Label: { Length: > 0 } label }] &&
            quest.Title.EndsWith(label, StringComparison.Ordinal) && goal.StartsWith(label + " ", StringComparison.Ordinal))
            progress = goal[label.Length..];
        SetHudLine(_questHud, $"◆ {quest.Title}{progress}");

        var guide = CreateMapGuide();
        guide.Track(quest, _journal.StatusOf(quest.Id), _journal);
        var place = guide.Objectives.FirstOrDefault() is { MapId: { } target } objective
            ? $"{(objective.Ready ? "交付地点" : "目标地点")}：{guide.NameOf(target)}"
            : string.Empty;
        SetHudLine(_questPlaceHud, place);
    }

    /// <summary>存档与罗盘沿左侧排列，给下方的移动提示和摇杆留出空间。</summary>
    private void PlaceHudButtons()
    {
        if (_saveButton is null || _mapButton is null) return;
        var size = GetViewportRect().Size;
        if (size.X <= 1f || size.Y <= 1f) return;

        var scale = MathF.Max(0.6f, 0.88f * ControlLayouts.ActionScale(size.X, size.Y));
        var origin = new Vector2(8f * scale, size.Y * 0.225f);
        _saveButton.Position = origin;
        _mapButton.Position = origin + Vector2.Down * (SaveIconSize + HudIconGap) * scale;
        _saveButton.Scale = _mapButton.Scale = Vector2.One * scale;
    }

    private Control CreateHudIconButton(string name, string iconPath, Action action)
    {
        var root = new Control { Name = name };
        _hudLayer!.AddChild(root);
        var hit = PanelGfx.Hit(0f, 0f, SaveIconSize, SaveIconSize, action, root);
        PanelGfx.RoundIcon(path => _heroLease.Texture(path), iconPath, hit);
        return root;
    }

    private void SetUpHud()
    {
        var layer = new CanvasLayer { Name = "Hud" };
        AddChild(layer);
        _hudLayer = layer;

        _hudColumn = new VBoxContainer
        {
            Name = "HudText",
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _hudColumn.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        _hudColumn.OffsetLeft = 16f;
        _hudColumn.AnchorRight = .34f;
        _hudColumn.OffsetRight = -8f;
        _hudColumn.OffsetTop = 10f;
        _hudColumn.OffsetBottom = 10f;
        _hudColumn.AddThemeConstantOverride("separation", 0);
        layer.AddChild(_hudColumn);

        var locationRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        locationRow.AddThemeConstantOverride("separation", FpsGap);
        _hudColumn.AddChild(locationRow);

        var locationColor = new Color(1f, 1f, 1f, 0.8f);
        _hud = CreateHudLabel(14, locationColor);
        _hud.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        _hud.ClipText = false;
        _hud.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _hud.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        locationRow.AddChild(_hud);

        // 地图信息按剩余宽度换行，帧率读数始终完整地靠在第一行右侧。
        _fpsHud = CreateHudLabel(14, locationColor);
        _fpsHud.ClipText = false;
        _fpsHud.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        _fpsHud.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        _fpsHud.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
        locationRow.AddChild(_fpsHud);
        GetViewport().SizeChanged += FitLocationLine;

        _questHud = CreateHudLabel(17, GameTheme.PrimaryText);
        _questHud.ClipText = false;
        _questHud.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        _questHud.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _questHud.MaxLinesVisible = 2;
        _hudColumn.AddChild(_questHud);

        _questPlaceHud = CreateHudLabel(15, GameTheme.PrimaryText);
        _questPlaceHud.ClipText = false;
        _questPlaceHud.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        _questPlaceHud.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _hudColumn.AddChild(_questPlaceHud);

        _hintHud = CreateHudLabel(15, new Color(0.92f, 0.95f, 1f, 0.9f));
        _hintHud.ClipText = false;
        _hintHud.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        _hintHud.MouseFilter = Control.MouseFilterEnum.Stop;
        _hintHud.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        _hintHud.GuiInput += @event =>
        {
            if (@event is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
            if (_nearNpc is null || _storyPlaying || !CanControl()) return;
            TryInteract();
        };
        _hudColumn.AddChild(_hintHud);

        _lootHud = CreateHudLabel(15, GameTheme.PrimaryText);
        _hudColumn.AddChild(_lootHud);

        _lootMissedHud = CreateHudLabel(15, new Color(0.92f, 0.59f, 0.53f));
        _hudColumn.AddChild(_lootMissedHud);

        _saveButton = CreateHudIconButton("QuickSave", _loader.Interface.Assets["quick-save"], QuickSave);
        _mapButton = CreateHudIconButton("QuickMap", _loader.Interface.Assets["quick-map"], QuickMap);
        PlaceHudButtons();

        // 键位／画面／操作方式三份偏好都存 user://（原版是 localStorage）。
        // 摇杆要用到键位与移动方式，所以先建偏好再建控件。
        _controlLayout = new ControlLayoutPreferences(ReadUserText, WriteUserText);
        _displaySettings = new DisplaySettings(ReadUserText, WriteUserText);

        Inotia4.Application.Main.ApplyHighRefresh(_displaySettings.HighRefresh);
        _controlSettings = new ControlSettings(ReadUserText, WriteUserText);

        _audio = new GameAudio(this, _loader.Audio, new AudioSettings(ReadUserText, WriteUserText),
            _audioSuspended);
        _audio.PrepareUi();
        PanelGfx.UiSound = _audio.Ui;

        _stick = new VirtualStick { Name = "VirtualStick" }
            .Skin(_loader.ControlSkin)
            .TextureOf(path => _heroLease.Texture(path))
            .Preferences(_controlLayout)
            .Settings(_controlSettings);
        layer.AddChild(_stick);

        _actionControls = new ActionControls { Name = "ActionControls" }
            .Skin(_loader.ControlSkin)
            .TextureOf(path => _heroLease.Texture(path))
            .With(new ActionControlsHandlers(
                Attack: () =>
                {
                    if (!CanControl()) return;
                    if (_nearNpc is not null && !_storyPlaying)
                    {
                        TryInteract();
                        return;
                    }
                    PlayerAttack();
                },
                Item: UseShortcutItem,
                Swap: SwapShortcutPage)
            {
                Skill = CastShortcutSkill,
            })
            .Preferences(_controlLayout);
        layer.AddChild(_actionControls);

        _statusHud = new StatusHud { Name = "StatusHud" }
            .Skin(_loader.StatusHud, path => _heroLease.Texture(path))
            .Preferences(_controlLayout)
            .Data(
                ReadControlledValues,
                ReadOtherMembers,
                id =>
                {
                    if (CanControl()) SwitchControl(id);
                },
                id => Conditions.Snapshot(id),
                () => ControlledId,
                () => _session.CombatTick,
                () => { if (CanControl()) FocusSelected(); },
                () => HudPortraitFor(ControlledId),
                () =>
                {
                    if (!CanControl()) return;
                    _menuMemberId = ControlledId;
                    ToggleStatus();
                });
        layer.AddChild(_statusHud);

        _hudNotice = new Label
        {
            Name = "HudNotice",
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
        };
        _hudNotice.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        _hudNotice.OffsetLeft = -280f;
        _hudNotice.OffsetRight = 280f;
        _hudNotice.AddThemeFontSizeOverride("font_size", InstantMessages.FontSize);
        _hudNotice.AddThemeColorOverride("font_color", GameTheme.PrimaryText);
        _hudNotice.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.9f));
        _hudNotice.AddThemeConstantOverride("shadow_offset_x", 1);
        _hudNotice.AddThemeConstantOverride("shadow_offset_y", 1);
        layer.AddChild(_hudNotice);
    }

    /// <summary>
    /// 界面里不着急的那一半：地名条、黑场、对话框、六页菜单、系统页、键位编辑器与剧情导演。
    ///
    /// 分成两段是为了在两批界面装配之间让出一帧，让加载页上的说明文字换一档并真的画出来：
    /// 实测整段界面装配 220ms，没有哪一块占大头（最贵的两块各 45ms 上下，六页菜单合计 40ms），
    /// 全改成懒建只能省 40–60ms，却要把十几处引用改成「用前先建」，收益与回归面不成比例。
    /// 量法与取舍见上面几行。
    /// </summary>
    private void SetUpHudPages()
    {
        var layer = _hudLayer ?? throw new InvalidOperationException("界面层还没建");

        // 顶部中间的地名／对象名条：压在 HUD 文字之上、菜单遮罩之下，
        // 所以排在 _fade 与 _menuBackdrop 之前。地图名在 LoadMap 里灌进去。
        _nameBanner = new Inotia4.Ui.NameBanner();
        layer.AddChild(_nameBanner);

        _fade = new ColorRect
        {
            Name = "Fade",
            Color = new Color(0f, 0f, 0f, 1f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _fade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(_fade);

        _menuBackdrop = new ColorRect
        {
            Name = "MenuBackdrop", Visible = false,
            Color = new Color(0f, 0f, 0f, .65f),
            MouseFilter = Control.MouseFilterEnum.Stop,
        };
        _menuBackdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(_menuBackdrop);

        // 对话框放在黑场之上：淡入淡出只盖画面，不该把台词一起盖掉。
        _dialogue = new DialogueBox { Name = "Dialogue", AutoAdvance = _autoStory }
            .Texture(path => _heroLease.Texture(path));   // 立绘与界面图都从这条租约取
        layer.AddChild(_dialogue);

        _choice = new ChoiceBox { Name = "Choice", AutoPick = _autoStory };
        layer.AddChild(_choice);

        _skipButton = new SkipButton { Name = "Skip" };
        _skipButton.Setup(_loader.ControlSkin, path => _textures.Texture(path));
        _skipButton.Pressed += () => _story.Skip();
        layer.AddChild(_skipButton);

        _questPopup = new QuestPopup
        {
            Name = "QuestPopup",
            AutoConfirm = _autoStory,
            ItemName = id => _loader.Items.Items.GetValueOrDefault(id)?.Name ?? id,
            UiSound = name => _audio?.Ui(name),
        };
        layer.AddChild(_questPopup);

        _defeatPanel = new DefeatPanel
        {
            Name = "Defeat",
            AutoConfirm = _autoStory,
            PrayerCount = PrayerCountInBag,
            Revive = ReviveByPrayer,
            Restore = RestoreCheckpointAsync,
        };
        layer.AddChild(_defeatPanel);

        _bagPanel = new BagPanel { Name = "Bag" };
        layer.AddChild(_bagPanel);

        _shopPanel = new ShopPanel { Name = "Shop" };
        layer.AddChild(_shopPanel);

        _craftPanel = new CraftingPanel { Name = "Crafting" };
        layer.AddChild(_craftPanel);

        _skillPanel = new SkillPanel { Name = "Skills" };
        layer.AddChild(_skillPanel);

        _statusPanel = new StatusPanel { Name = "Status" };
        layer.AddChild(_statusPanel);

        _questPanel = new QuestPanel { Name = "Quests" };
        layer.AddChild(_questPanel);

        _partyPanel = new PartyPanel { Name = "Party" };
        layer.AddChild(_partyPanel);

        _worldMapPanel = new WorldMapPanel { Name = "WorldMap" };
        layer.AddChild(_worldMapPanel);

        // 共用关闭钮独立于面板，切换页签时位置不变。
        _menuClose = new Control
        {
            Name = "MenuClose", Visible = false,
            // 与各面板同一套 960×640 画布坐标，所以和面板一样钉在屏幕中央（见 DesignStage）。
            Size = new Vector2(960f, 640f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ZIndex = 100,
        };
        DesignStage.Center(_menuClose);
        layer.AddChild(_menuClose);
        var menuCloseHit = PanelGfx.Hit(MenuCloseX, MenuCloseY, 51f, 51f, CloseOpenMenuPage, _menuClose);
        PanelGfx.RoundIcon(path => _heroLease.Texture(path), CloseAsset, menuCloseHit);

        // 地图比普通菜单宽，关闭钮跟着地图右上角走，保留原来的触摸大小。
        void PositionMenuClose()
        {
            menuCloseHit.Position = _worldMapPanel.IsOpen
                ? (_menuClose.Size - menuCloseHit.Size) / 2 + _worldMapPanel.CloseButtonOffset
                : new Vector2(MenuCloseX, MenuCloseY);
        }
        _worldMapPanel.VisibilityChanged += PositionMenuClose;
        _worldMapPanel.Resized += PositionMenuClose;

        _systemPanel = new SystemPanel { Name = "System", ValidateTransfer = ValidateTransfer };
        layer.AddChild(_systemPanel);

        _layoutEditor = new ControlLayoutEditor { Name = "ControlLayoutEditor" }
            .Skin(_loader.ControlSkin)
            .TextureOf(path => _heroLease.Texture(path))
            .Assets(key => _loader.MenuPanels.Asset(key))
            .Preferences(_controlLayout!)
            .Settings(_controlSettings);
        _layoutEditor.Preview = () => _actionControls?.Slots ?? [];
        _layoutEditor.Closed = CloseControlEditor;
        layer.AddChild(_layoutEditor);

        _story = new StoryDirector(_loader.Campaign, _journal, _bag, _session, new SceneWorldCommands(this),
            id => _session.StoryWorld.Encounter(id) is not null)
        {
            NodeCommitted = CheckpointStoryWorld,
        };
        _session.CaptureStoryRuns = () => _story?.CaptureRuns();
        _session.ApplyStoryRuns = runs => _story?.RestoreRuns(runs);
        if (_session.TakePendingStoryRuns() is { } pendingRuns) _story.RestoreRuns(pendingRuns);
        _tracker = new QuestTracker(_loader.Campaign, _journal);
        _shownQuest = null;
    }

    private static Label CreateHudLabel(int size, Color color)
    {
        var label = new Label
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Text = string.Empty,
        };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeConstantOverride("outline_size", 4);
        label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.7f));
        return label;
    }

    private static void SetHudLine(Label label, string text)
    {
        if (label.Text == text) return;
        label.Text = text;
        label.Visible = text.Length > 0;
    }

    private void PlayFadeIn()
    {
        if (_fade is null) return;

        _fadeTween?.Kill();
        _fade.Modulate = new Color(1f, 1f, 1f, 1f);
        _fadeTween = CreateTween();
        _fadeTween.TweenProperty(_fade, "modulate:a", 0f, 0.28f);
    }
}
