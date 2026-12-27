using System;
using System.Collections.Generic;
using Godot;
using Inotia4.Domain.Character;
using Inotia4.Domain.Content;
using Inotia4.Domain.Party;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

public sealed record PartyPanelContext(
    PartyRoster Party,
    Action<int> Unlock,
    Func<int> Balance,
    string PlayerActorId,
    WorldIndex World,
    StoryClassCatalog Classes,
    SkillCatalog Catalog,
    SkillConfiguration PlayerSkills,
    MenuPanelsCatalog Panels,
    IReadOnlyDictionary<string, string> StoryAssets,
    Func<string, Texture2D?> Texture,
    Action<string, string>? Inspect = null,
    Action<string>? ShowPage = null)
{
    public string? Asset(string key) => Panels.Asset(key);
}

public partial class PartyPanel : Control
{
    private const float DesignWidth = 1024f;

    private const float DesignHeight = 640f;

    private static readonly Vector2 ContentOrigin = new(32f, 172f);

    private static readonly Vector2 ContentSize = new(960f, 431f);

    private static readonly Color Gold = new("#f3deb0");

    private static readonly Color ErrorText = new("#e6a191");

    private static readonly Color Ink = PanelGfx.ActionInk;
    private static readonly Color ActiveColor = new("#b5e8bc");
    private static readonly Color RestColor = new("#c3cfdf");
    private static readonly Color Line = new(Ink, .19f);
    private const int PageSize = 9;

    /// <summary>详情栏确认弹层的底色（原版取色 0x15100b，不透明度 96%）。</summary>
    private static readonly Color ModalBack = new(0x15 / 255f, 0x10 / 255f, 0x0b / 255f, .96f);

    private static readonly string[] Tabs = ["info", "equipment", "skills"];

    private sealed record MemberView(
        int Level,
        CharacterPanel Panel,
        PlayerVitals Player,
        string ClassId,
        string Source,
        string ActorId,
        CompanionMember? Companion);

    private sealed class PartyModal
    {
        public int Slot;
        public string Kind = string.Empty;
        public string Id = string.Empty;
        public string Skill = string.Empty;
        public string? Group;
        public string Error = string.Empty;
    }

    private PartyPanelContext? _context;

    private Control _canvas = null!;
    private Control _content = null!;

    private Control _tabs = null!;

    private Control? _modal;

    private int _page;

    private string? _selected;

    private string _tab = "info";

    private PartyModal? _modalState;

    private string _error = string.Empty;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;

        _canvas = new Control { Name = "Canvas", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_canvas);
        DesignStage.Center(_canvas);

        _tabs = new Control
        {
            Name = "Tabs",
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_tabs);

        _content = new Control
        {
            Name = "Content",
            Position = ContentOrigin,
            Size = ContentSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_content);

        Resized += LayoutCanvas;
        LayoutCanvas();
    }

    private void LayoutCanvas()
    {
        var viewport = GetViewportRect().Size;
        if (viewport.X <= 0f || viewport.Y <= 0f) return;

        var scale = Math.Min(viewport.X / DesignWidth, viewport.Y / DesignHeight);
        _canvas.Scale = new Vector2(scale, scale);
        _canvas.Position = new Vector2(
            (viewport.X - DesignWidth * scale) / 2f,
            (viewport.Y - DesignHeight * scale) / 2f);
    }

    public bool IsOpen => Visible;

    public const string Page = "party";

    public void Open(PartyPanelContext context)
    {
        _context = context;
        context.Party.CollectReserveExperience();
        Visible = true;
        LayoutCanvas();
        Render();
    }

    public void Close()
    {
        Visible = false;
        _modalState = null;
    }

    public bool Escape()
    {
        if (_modalState is null) return false;
        _modalState = null;
        Render();
        return true;
    }

    public void Select(string id)
    {
        if (_context is null) return;
        var slots = _context.Party.Snapshot().RosterSlots;
        var slot = slots.IndexOf(id);
        if (slot >= 0) _page = slot / PageSize;
        _selected = id;
        _error = string.Empty;
        _modalState = null;
        Render();
    }

    public void Render()
    {
        if (_context is not { } context) return;

        ReleaseModal();
        PanelGfx.Clear(_content);
        PanelGfx.Clear(_tabs);

        MenuTabBar.Draw(_tabs, context.StoryAssets, context.Texture, Page, context.ShowPage);

        var snapshot = context.Party.Snapshot();

        var story = new List<string> { "player" };
        foreach (var member in snapshot.Members)
            if (member.Source == "story") story.Add(member.Id);

        if (_selected is not null && MemberOf(_selected) is null)
        {
            _selected = null;
            _modalState = null;
        }
        _selected ??= story.Count > 0 ? story[0] : null;

        DrawFrame(context, 0, 474);
        DrawFrame(context, 482, 409);
        DrawHeader(context);
        DrawStoryColumn(context, story, snapshot);
        DrawRoster(context, snapshot);
        DrawDetail(context, snapshot);

        if (_error.Length > 0)
            PanelGfx.Text(_error, 70f, 434f, 18, ErrorText, _content);

        if (_modalState is not null) DrawModal(context);
    }

    private static void Surface(Control parent, float x, float y, float width, float height,
        Color fill, Color border = default, int radius = 8, int thickness = 1)
    {
        var panel = new Panel
        {
            Position = new Vector2(x, y), Size = new Vector2(width, height),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        using var skin = new StyleBoxFlat { BgColor = fill, BorderColor = border };
        skin.SetCornerRadiusAll(radius);
        if (border.A > 0) skin.SetBorderWidthAll(thickness);
        panel.AddThemeStyleboxOverride("panel", skin);
        parent.AddChild(panel);
    }

    private void DrawFrame(PartyPanelContext context, float x, float width)
    {
        Surface(_content, x + 6, 6, width - 12, 419, new Color(.08f, .067f, .055f, .82f), radius: 16);
        PanelGfx.Border(context.Texture, context.Asset, x, 0, width, 431, _content);
    }

    private void DrawHeader(PartyPanelContext context)
    {
        PanelGfx.CenteredAt("队员", 51, 33, 64, 18, Gold, _content);
        PanelGfx.Fill(89, 25, 1, 380, Line, _content);
        PanelGfx.Text("佣兵名册", 105, 19, 21, Gold, _content);
        var pages = PartyRoster.MercenarySlotCount / PageSize;
        PanelGfx.CenteredAt($"{_page + 1} / {pages}", 386, 33, 66, 17, Ink, _content);
        void PageArrow(int direction, float x)
        {
            var button = PanelGfx.Hit(x, 12, 44, 44, () =>
            {
                _page = (_page + pages + direction) % pages;
                _selected = null;
                _modalState = null;
                _error = string.Empty;
                Render();
            }, _content);
            button.Name = direction > 0 ? "RosterNext" : "RosterPrevious";
            PanelGfx.Image(context.Texture, CraftingLayouts.TargetArrowImage, 10, 10, 24, 24, button,
                flipH: direction > 0);
        }
        PageArrow(-1, 316);
        PageArrow(1, 412);
    }

    private static (string Text, Color Ink) Condition(MemberView member, bool active) =>
        member.Player.Health <= 0 ? ("阵亡", ErrorText) :
        active ? ("出战", ActiveColor) : ("待命", RestColor);

    private void DrawStoryColumn(PartyPanelContext context, List<string> story, PartySnapshot snapshot)
    {
        var scroll = NewScroll("StoryMembers", 17, 60, 71, 346, _content);
        var column = new Control
        {
            CustomMinimumSize = new Vector2(60, story.Count * 86),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(column);
        for (var index = 0; index < story.Count; index++)
        {
            var id = story[index];
            if (MemberOf(id) is not { } member) continue;
            var button = PanelGfx.Hit(3, index * 86, 60, 83, () => Select(id), column);
            button.Name = $"StoryMember{index}";
            var selected = id == _selected;
            Surface(button, 1, 0, 58, 58, new Color(Ink, .08f), selected ? Gold : Line, 8, selected ? 2 : 1);
            var portrait = PanelGfx.Image(context.Texture, PortraitOf(id), 4, 3, 52, 52, button);
            if (portrait is not null && member.Player.Health <= 0) portrait.Modulate = new Color(1, 1, 1, .45f);
            var condition = Condition(member, snapshot.Active.Contains(id));
            var label = member.Player.Health <= 0 || id != "player" ? condition : ("主角", Gold);
            PanelGfx.CenteredAt(label.Item1, 30, 70, 60, 16, label.Item2, button);
            button.TooltipText = NameOf(id);
        }
    }

    // 低对比度像素剪影，空格和可解锁格各有自己的符号。
    private static void VacancyIcon(Control parent, bool locked)
    {
        var center = new Vector2(56, 45);
        if (locked)
        {
            var metal = new Color(Gold, .62f);
            Surface(parent, 46, 29, 20, 21, Colors.Transparent, metal, 9, 3);
            Surface(parent, 41, 42, 30, 22, metal, radius: 4);
            PanelGfx.Fill(53, 48, 6, 5, ModalBack, parent);
            PanelGfx.Fill(55, 53, 2, 5, ModalBack, parent);
            return;
        }
        parent.AddChild(new Polygon2D
        {
            Color = new Color(Ink, .16f), Position = center, Scale = Vector2.One * 2,
            Polygon = [new(-4,-11), new(4,-11), new(4,-10), new(6,-10), new(6,-8),
                new(7,-8), new(7,-3), new(6,-3), new(6,0), new(4,0), new(4,3),
                new(7,3), new(7,4), new(10,4), new(10,5), new(12,5), new(12,7),
                new(13,7), new(13,10), new(-13,10), new(-13,7), new(-12,7), new(-12,5),
                new(-10,5), new(-10,4), new(-7,4), new(-7,3), new(-4,3), new(-4,0),
                new(-6,0), new(-6,-3), new(-7,-3), new(-7,-8), new(-6,-8), new(-6,-10), new(-4,-10)],
        });
    }

    private void DrawRoster(PartyPanelContext context, PartySnapshot snapshot)
    {
        for (var index = 0; index < PageSize; index++)
        {
            var slot = _page * PageSize + index;
            var id = snapshot.RosterSlots[slot];
            var locked = !context.Party.IsSlotOpen(slot);
            var member = id is null ? null : MemberOf(id);
            var x = 104 + index % 3 * 119;
            var y = 60 + index / 3 * 101;
            var button = PanelGfx.Hit(x, y, 112, 92, () =>
            {
                if (locked)
                {
                    _modalState = new PartyModal { Kind = "unlock", Slot = slot };
                    Render();
                }
                else if (id is not null) Select(id);
            }, _content, disabled: !locked && member is null);
            button.Name = $"RosterSlot{slot}";
            if (locked || member is null || id is null)
            {
                if (locked)
                {
                    PanelGfx.StyleAction(button);
                    button.TooltipText = "解锁佣兵位";
                }
                else
                {
                    button.MouseDefaultCursorShape = CursorShape.Arrow;
                    Surface(button, 0, 0, 112, 92, new Color(Ink, .07f), new Color(Ink, .12f));
                }
                VacancyIcon(button, locked);
                continue;
            }

            var selected = id == _selected;
            Surface(button, 0, 0, 112, 92, new Color(Ink, .11f), selected ? Gold : Line, 8, selected ? 2 : 1);
            var portrait = PanelGfx.Image(context.Texture, PortraitOf(id), 13, 3, 86, 77, button);
            if (portrait is not null && member.Player.Health <= 0) portrait.Modulate = new Color(1, 1, 1, .45f);
            var state = Condition(member, snapshot.Active.Contains(id));
            Surface(button, 3, 64, 106, 25, new Color(ModalBack, .9f), radius: 5);
            PanelGfx.CenteredAt($"Lv.{member.Level}", 31, 76, 56, 15, Ink, button);
            PanelGfx.CenteredAt(state.Text, 84, 76, 49, 16, state.Ink, button).Name = "State";
            button.TooltipText = NameOf(id);
        }

        if (_selected is null || MemberOf(_selected)?.Source != "mercenary")
        {
            PanelGfx.Fill(104, 366, 350, 1, Line, _content);
            PanelGfx.CenteredAt("使用勇士徽章可招募佣兵", 279, 390, 350, 17, new Color(Ink, .78f), _content);
        }
    }

    private void DrawDetail(PartyPanelContext context, PartySnapshot snapshot)
    {
        var id = _selected;
        var member = id is null ? null : MemberOf(id);

        for (var index = 0; index < Tabs.Length; index += 1)
        {
            var tab = Tabs[index];
            var button = PanelGfx.Hit(892f, 33f + index * 117f, 50f, 117f, () =>
            {
                _tab = tab;
                Render();
            }, _content, disabled: member is null);
            var caption = tab switch { "info" => "能力", "equipment" => "装备", _ => "技能" };
            PanelGfx.SideTab(context.Texture, context.Asset, button, caption, _tab == tab);
            if (member is null) button.Modulate = new Color(1f, 1f, 1f, .4f);
        }

        if (id is null || member is null) return;

        switch (_tab)
        {
            case "info":
                DrawInfo(context, id, member, snapshot.Active.Contains(id));
                break;
            case "equipment":
                DrawEquipment(context, id, member);
                break;
            default:
                DrawSkills(context, id, member);
                break;
        }

        if (id != "player" && member.Source == "mercenary")
        {
            var deployed = snapshot.Active.Contains(id);
            var fallen = member.Player.Health <= 0;
            RosterAction("Deployment", deployed ? "转为待命" : "出战", 104,
                () =>
                {
                    _error = string.Empty;
                    try
                    {
                        if (deployed) context.Party.Reserve(id);
                        else context.Party.DeployFirstAvailable(id);
                    }
                    catch (Exception error)
                    {
                        _error = error.Message;
                    }
                    Render();
                }, disabled: deployed ? fallen : snapshot.Active.Count >= 3 || fallen);
            RosterAction("Dismiss", "放逐", 284,
                () =>
                {
                    _modalState = new PartyModal { Kind = "dismiss", Id = id };
                    Render();
                }, disabled: deployed);
        }
    }

    private void RosterAction(string name, string text, float x, Action action, bool disabled)
    {
        var button = PanelGfx.Hit(x, 365, 170, 46, action, _content, disabled);
        button.Name = name;
        PanelGfx.SoftAction(button, text, 18, primary: name == "Deployment");
    }

    private void DrawInfo(PartyPanelContext context, string id, MemberView member, bool active)
    {
        var character = context.Classes.Class(member.ClassId);
        var state = Condition(member, active);
        var name = NameOf(id);
        var job = character?.Name ?? member.ClassId;
        var subtitle = name == job ? "佣兵" : job;
        var portrait = PanelGfx.Image(context.Texture, PortraitOf(id), 510, 27, 101, 91, _content);
        if (portrait is not null && member.Player.Health <= 0) portrait.Modulate = new Color(1, 1, 1, .45f);
        var title = PanelGfx.Text(name, 630, 34, 25, Ink, _content);
        title.Size = new Vector2(164, 38);
        title.ClipText = true;
        title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        Surface(_content, 799, 37, 64, 30, new Color(state.Ink, .11f), new Color(state.Ink, .34f), 6);
        PanelGfx.CenteredAt(state.Text, 831, 52, 64, 17, state.Ink, _content).Name = "MemberState";
        PanelGfx.Text($"Lv. {member.Level}   ·   {subtitle}", 630, 79, 18, Gold, _content);

        var rows = character?.Attributes ?? [];
        Surface(_content, 509, 140, 355, 84, new Color(Ink, .08f));
        for (var index = 0; index < PrimaryStats.All.Length; index++)
        {
            var center = 545 + index * 71;
            if (index > 0) PanelGfx.Fill(center - 36, 156, 1, 52, Line, _content);
            var attribute = index < rows.Length ? rows[index].Name : PrimaryStats.All[index];
            PanelGfx.CenteredAt(attribute, center, 163, 70, 17, Gold, _content);
            var points = PrimaryAttributeMath.Get(member.Panel.Attributes, PrimaryStats.All[index]);
            PanelGfx.CenteredAt(points.ToString(), center, 196, 70, 22, Ink, _content);
        }

        DrawGauges(context, member.Player);
    }

    private void DrawGauges(PartyPanelContext context, PlayerVitals resources)
    {
        var labels = context.Panels.Character.Labels;

        (string Key, string Label, int Value, int Max)[] rows =
        {
            ("health", labels.Health, resources.Health, resources.MaxHealth),
            ("mana", labels.Mana, resources.Mana, resources.MaxMana),
            ("experience", labels.Experience, resources.Experience, resources.NextLevelExperience),
        };

        for (var index = 0; index < rows.Length; index += 1)
        {
            var (key, label, value, max) = rows[index];
            var y = 273f + index * 50f;
            var ratio = max > 0
                ? Math.Clamp(value / (float)max, 0f, 1f)
                : key == "experience" ? 1f : 0f;

            PanelGfx.Right(label, 551f, y + 6f, 18, Gold, _content);
            PanelGfx.Centered(max > 0 ? $"{value} / {max}" : "已满级", 687f - 116f, y - 18f, 232f, 17, Gold, _content);

            PanelGfx.ResourceBar(context.Texture, context.Asset, _content, key, 575f, y + 12f, 223f, 13f, ratio);
            PanelGfx.Right($"{(int)Math.Floor(ratio * 100)}%", 863f, y + 8f, 16, Gold, _content, 60f);
        }
    }

    private void DrawEquipment(PartyPanelContext context, string id, MemberView member)
    {
        var bag = context.Party.Bag;
        var equipment = bag.EquipmentFor(id);

        PanelGfx.Image(context.Texture, PortraitOf(id), 623f, 124f, 127f, 114f, _content);

        foreach (var slot in context.Panels.EquipmentSlots)
        {
            var instanceId = equipment.GetValueOrDefault(slot.Id);
            var entry = instanceId is null ? null : bag.Get(instanceId);
            var item = entry is null ? null : bag.Catalog.Items.GetValueOrDefault(entry.ItemId);

            var x = 482f + slot.X;
            var button = PanelGfx.Hit(x, slot.Y, 74f, 74f,
                () => context.Inspect?.Invoke(id, "bag"), _content);
            PanelGfx.ItemSlot(context.Texture, context.Asset("inventory-slot"), 0, 0, 74, 74, button, empty: item is null);
            PanelGfx.Image(context.Texture, item?.Icon ?? slot.EmptyIcon,
                item is null ? 13f : 5f, item is null ? 13f : 5f,
                item is null ? 48f : 64f, item is null ? 48f : 64f, button);
        }

        PanelGfx.SoftAction(PanelGfx.Hit(571f, 366f, 230f, 52f,
            () => context.Inspect?.Invoke(id, "bag"), _content), "更换装备");

        PanelGfx.CenteredAt($"Lv. {member.Level}", 686f, 255f, 140f, 19, Gold, _content);
    }

    private void DrawSkills(PartyPanelContext context, string id, MemberView member)
    {
        var character = context.Catalog.Class(member.ClassId);
        if (character is null) return;

        var configuration = id == "player" ? context.PlayerSkills : member.Companion!.Skills;
        var loadout = configuration.Draft(context.Catalog, member.ClassId);
        var companion = id == "player" ? null : member.Companion!.Snapshot();

        var mercenary = companion is { Source: "mercenary" };
        void Header(int column, string caption)
        {
            var cell = SkillLayouts.PartyCell(column, 0, mercenary);
            PanelGfx.CenteredAt(caption, cell.X + cell.Width / 2f, 25f, cell.Width,
                mercenary ? 16 : 18, Gold, _content);
            PanelGfx.Fill(cell.X + 10f, 41f, cell.Width - 20f, 1f, new Color("#967546"), _content);
        }

        for (var index = 0; index < context.Panels.SkillColumns.Length; index++)
            Header(index, context.Panels.SkillColumns[index].Label);

        var skillIds = character.SkillIds;
        for (var index = 0; index < skillIds.Length && index < context.Panels.SkillPositions.Length; index += 1)
        {
            var skillId = skillIds[index];
            if (!context.Catalog.Skills.TryGetValue(skillId, out var skill)) continue;

            var position = context.Panels.SkillPositions[index];
            var level = loadout.LevelOf(skillId);
            var available = companion is null || companion.SkillCaps.ContainsKey(skillId);
            var cell = SkillLayouts.PartyCell(position.Column, position.Row, mercenary);
            var button = PanelGfx.Hit(cell.X, cell.Y, cell.Width, cell.Height, () =>
            {
                _modalState = new PartyModal { Kind = "skill", Id = id, Skill = skillId };
                Render();
            }, _content);
            button.Name = $"PartySkill{index}";
            PanelGfx.SkillIcon(context.Texture, context.Asset, button,
                available ? skill.Icon : context.Asset("party-skill-unavailable"), available ? level : null);
        }

        if (companion is { Source: "mercenary" })
        {
            Header(SkillLayouts.DirectoryColumns, "佣兵团");
            for (var index = 0; index < 2; index += 1)
            {
                var group = index < companion.GroupSkills.Count ? companion.GroupSkills[index] : null;
                var skill = group is not null &&
                            context.Party.Catalog.GroupSkills.TryGetValue(group, out var entry)
                    ? entry
                    : null;

                var cell = SkillLayouts.PartyCell(SkillLayouts.DirectoryColumns, index * 2, mercenary);
                var button = PanelGfx.Hit(cell.X, cell.Y, cell.Width, cell.Height, () =>
                {
                    if (group is null) return;
                    _modalState = new PartyModal { Kind = "group", Id = id, Group = group };
                    Render();
                }, _content, disabled: skill is null);
                PanelGfx.SkillIcon(context.Texture, context.Asset, button,
                    skill?.Icon ?? context.Asset("party-skill-unavailable"), null);
            }
        }

        PanelGfx.SoftAction(PanelGfx.Hit(534f, 366f, 304f, 52f,
            () => context.Inspect?.Invoke(id, "skills"), _content), "技能与自动战斗设置");
    }

    private void DrawModal(PartyPanelContext context)
    {
        var modal = _modalState!;
        if (modal.Kind != "unlock" && MemberOf(modal.Id) is null)
        {
            _modalState = null;
            return;
        }

        var unlocking = modal.Kind == "unlock";
        var width = unlocking ? 470f : 718f;
        var height = unlocking ? 270f : 415f;
        var host = NewModal(width, height);

        // 弹层开着时整页按钮不该还能点。
        var shield = new Control
        {
            Name = "Shield",
            Position = -host.Position,
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Stop,
        };
        host.AddChild(shield);

        PanelGfx.Fill(0, 0, DesignWidth, DesignHeight, new Color(0, 0, 0, .5f), shield);
        Surface(host, 6, 6, width - 12, height - 12, ModalBack, radius: 16);
        PanelGfx.Border(context.Texture, context.Asset, 0, 0, width, height, host);

        switch (modal.Kind)
        {
            case "unlock":
                PanelGfx.CenteredAt($"解锁第 {modal.Slot + 1} 个佣兵位？", 235, 50, 412, 23, Gold, host);
                PanelGfx.CenteredAt($"需要 {PartyRoster.UnlockCost:N0} 铜", 235, 96, 412, 20, Ink, host);
                var money = context.Balance();
                PanelGfx.CenteredAt($"持有 {money:N0} 铜", 235, 129, 412, 18,
                    money < PartyRoster.UnlockCost ? ErrorText : ActiveColor, host);
                PanelGfx.CenteredAt(modal.Error, 235, 162, 412, 17, ErrorText, host);
                PanelGfx.SoftAction(PanelGfx.Hit(43, 188, 182, 48, CancelModal, host), "取消");
                PanelGfx.SoftAction(PanelGfx.Hit(245, 188, 182, 48, () =>
                {
                    if (_modalState != modal) return;
                    try
                    {
                        context.Unlock(modal.Slot);
                        _modalState = null;
                    }
                    catch (InvalidOperationException error) { modal.Error = error.Message; }
                    Render();
                }, host), "确认解锁", primary: true);
                break;
            case "dismiss":
                DrawDismissModal(context, modal, host);
                break;
            case "group":
                DrawGroupModal(context, modal, host);
                break;
            default:
                DrawSkillModal(context, modal, host);
                break;
        }
    }

    private void DrawDismissModal(PartyPanelContext context, PartyModal modal, Control host)
    {
        PanelGfx.Image(context.Texture, PortraitOf(modal.Id), 38f, 66f, 127f, 114f, host);
        PanelGfx.Text($"确定放逐 {NameOf(modal.Id)}？", 196f, 70f, 25, Gold, host);
        PanelGfx.Text("放逐后，该佣兵和其穿戴的装备将一起离开。", 196f, 132f, 23, Gold, host);
        if (modal.Error.Length > 0)
            PanelGfx.Text(modal.Error, 35f, 279f, 22, ErrorText, host);

        PanelGfx.SoftAction(PanelGfx.Hit(270f, 350f, 170f, 48f, CancelModal, host), "取消");
        PanelGfx.SoftAction(PanelGfx.Hit(480f, 350f, 190f, 48f, () =>
        {
            _modalState = null;
            try
            {
                context.Party.Dismiss(modal.Id);
                _selected = null;
            }
            catch (Exception error)
            {
                modal.Error = error.Message;
                _modalState = modal;
            }
            Render();
        }, host), "确定");
    }

    private void DrawGroupModal(PartyPanelContext context, PartyModal modal, Control host)
    {
        var skill = context.Party.Catalog.GroupSkills.GetValueOrDefault(modal.Group ?? string.Empty);
        if (skill is null)
        {
            CancelModal();
            return;
        }

        PanelGfx.Image(context.Texture, skill.Icon, 35f, 25f, 75f, 75f, host);
        WrappedText(skill.Name, 135f, 30f, 550f, 26, Gold, host);
        WrappedText("佣兵团技能", 135f, 70f, 550f, 21, Gold, host);

        var scroll = NewScroll("GroupSkill", 35f, 124f, 648f, 197f, host);

        var content = new Control { MouseFilter = MouseFilterEnum.Ignore };
        scroll.AddChild(content);
        var description = WrappedText(skill.Description, 0f, 0f, 632f, 22, Gold, content);
        var effect = WrappedText("该佣兵留在名册中即可生效。相同的佣兵团技能只生效一次。",
            0f, 0f, 632f, 21, Gold, content);
        effect.Position = new Vector2(0f, description.GetMinimumSize().Y + 18f);
        content.CustomMinimumSize = new Vector2(648f, effect.Position.Y + effect.GetMinimumSize().Y);

        PanelGfx.SoftAction(PanelGfx.Hit(480f, 350f, 190f, 48f, CancelModal, host), "关闭");
    }

    private void DrawSkillModal(PartyPanelContext context, PartyModal modal, Control host)
    {
        var member = MemberOf(modal.Id)!;
        var skill = context.Catalog.SkillForGrowth(modal.Skill, modal.Id != "player");
        var configuration = modal.Id == "player" ? context.PlayerSkills : member.Companion!.Skills;
        var level = configuration.Draft(context.Catalog, member.ClassId).LevelOf(skill.Id);
        var cap = modal.Id == "player"
            ? skill.NormalMaxLevel
            : member.Companion!.Snapshot().SkillCaps.GetValueOrDefault(skill.Id);

        PanelGfx.Image(context.Texture, skill.Icon, 35f, 25f, 75f, 75f, host);
        WrappedText(skill.Name, 135f, 30f, 550f, 26, Gold, host);
        var status = level > 0
            ? $"等级 {level} / {cap}"
            : cap > 0 ? "尚未习得" : "该佣兵未开放此技能";
        WrappedText(status, 135f, 70f, 550f, 21, Gold, host);

        var scroll = NewScroll("SkillDetail", 35f, 124f, 648f, 197f, host);

        var rows = new List<(string Text, int Size, int Gap)> { (skill.Description, 22, 15) };
        if (level > 0 && level <= skill.Ranks.Count)
            foreach (var entry in SkillDisplay.Entries(skill, skill.Ranks[level - 1]))
                rows.Add(($"{entry.Label}：{entry.Text}", 20, 10));

        var content = new Control
        {
            CustomMinimumSize = new Vector2(648f, 0f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        scroll.AddChild(content);

        var y = 0f;
        foreach (var (text, size, gap) in rows)
        {
            var label = WrappedText(text, 0f, y, 632f, size, Gold, content);
            y += label.GetMinimumSize().Y + gap;
        }
        content.CustomMinimumSize = new Vector2(648f, y);

        PanelGfx.SoftAction(PanelGfx.Hit(480f, 350f, 190f, 48f, CancelModal, host), "关闭");
    }

    private void CancelModal()
    {
        _modalState = null;
        Render();
    }

    private static ScrollContainer NewScroll(string name, float x, float y, float width, float height,
        Control parent)
    {
        var scroll = new ScrollContainer
        {
            Name = name,
            Position = new Vector2(x, y),
            Size = new Vector2(width, height),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            ClipContents = true,
        };
        scroll.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        PanelGfx.StyleScrollBar(scroll.GetVScrollBar());
        parent.AddChild(scroll);
        return scroll;
    }

    private static Label WrappedText(string value, float x, float y, float width, int size,
        Color color, Control parent)
    {
        var label = new Label
        {
            Text = value,
            Position = new Vector2(x, y),
            CustomMinimumSize = new Vector2(width, 0f),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        parent.AddChild(label);
        return label;
    }

    private MemberView? MemberOf(string id)
    {
        if (_context is not { } context) return null;
        if (id == "player")
        {
            var hero = context.Party.Hero;
            return new MemberView(hero.Level, hero.Panel, hero.Player, hero.ClassId,
                "player", context.PlayerActorId, null);
        }

        var member = context.Party.Get(id);
        return member is null
            ? null
            : new MemberView(member.Level, member.Panel, member.Player, member.ClassId,
                member.Source, member.Definition.Actor, member);
    }

    private string NameOf(string id)
    {
        if (_context is not { } context) return id;
        if (id == "player")
            return context.World.Actors.GetValueOrDefault(context.PlayerActorId)?.Name ?? id;
        return context.Party.Get(id)?.Definition.Name ?? id;
    }

    private string? PortraitOf(string id)
    {
        if (_context is not { } context) return null;
        var member = MemberOf(id);
        if (member is null) return context.Asset("party-empty");
        var portrait = context.World.Actors.GetValueOrDefault(member.ActorId)?.Portrait;
        if (id == "player") portrait ??= "kiyan";
        if (member.Source != "mercenary" && portrait is not null &&
            context.Panels.Character.Portraits.GetValueOrDefault(portrait)?.PartyIcon is { Length: > 0 } icon)
            return icon;
        return context.Asset($"party-class-{member.ClassId}");
    }

    private Control NewModal(float width, float height)
    {
        var modal = new Control
        {
            Name = "Modal",
            MouseFilter = MouseFilterEnum.Ignore,
            Position = new Vector2((DesignWidth - width) / 2f, (DesignHeight - height) / 2f),
        };
        _canvas.AddChild(modal);
        _modal = modal;
        return modal;
    }

    private void ReleaseModal()
    {
        if (_modal is null) return;
        if (GodotObject.IsInstanceValid(_modal))
        {
            _canvas.RemoveChild(_modal);
            _modal.QueueFree();
        }

        _modal = null;
    }

    public bool DebugTab(string tab)
    {
        if (_context is null || Array.IndexOf(Tabs, tab) < 0) return false;
        _tab = tab;
        Render();
        return _tab == tab;
    }

    public bool DebugDismiss()
    {
        if (_context is null || _selected is null || MemberOf(_selected) is null) return false;
        _modalState = new PartyModal { Kind = "dismiss", Id = _selected };
        Render();
        return _modalState is not null;
    }
}
