using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain.Character;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.Party;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

public sealed record SkillPanelContext(
    Action PayAndReset,
    PartyMemberView Member,
    StorySkillProgression? HeroProgression,
    SkillCatalog Catalog,
    MenuPanelsCatalog Panels,
    ControlSkinCatalog ControlSkin,
    Func<string, Texture2D?> Texture,
    Bag Bag,
    IReadOnlyList<string> MemberIds,
    Func<string, string?> MemberIconOf,
    PartyRoster? Party = null,
    Action<string>? SelectMember = null,
    Action? Changed = null,
    IReadOnlyDictionary<string, string>? StoryAssets = null,
    Action<string>? ShowPage = null)
{
    public string? Asset(string key) => Panels.Asset(key);

    public string? Skin(string key) => ControlSkin.Asset(key);

    public bool HasParty => Party is not null;

    public string MemberId => Member.Id;

    public bool IsPlayer => Member.IsPlayer;

    public SkillConfiguration Skills => Member.IsPlayer
        ? HeroProgression!
        : Member.Skills!;

    public ShortcutBar Bar() => Member.IsPlayer
        ? HeroProgression!.Bar()
        : ShortcutBar.For(Bag, Member.Owner,
            Member.Skills?.ActiveSkills(Catalog, Member.ClassId) ?? []);
}

public partial class SkillPanel : Control
{
    private const float DesignWidth = 1024f;

    private const float DesignHeight = 640f;

    private static readonly Vector2 ContentOrigin = new(32f, 172f);

    private static readonly Vector2 ContentSize = new(960f, 431f);

    private static readonly Color White = new("#ffffff");

    private static readonly string[] Sections = ["directory", "ai", "settings"];

    private SkillPanelContext? _context;

    private Control _canvas = null!;

    private Control _content = null!;

    private Control _overlay = null!;

    /// <summary>登记屏画在整块 1024×640 画布上，所以单独一层。</summary>
    private Control _screen = null!;

    private Control _tabs = null!;

    private string _section = "directory";

    private string? _skill;

    private int _descriptionScroll;

    private ShortcutEdit? _shortcutEdit;

    private bool _skillResetConfirm;
    private string? _resetError;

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

        _overlay = new Control
        {
            Name = "Overlay",
            Position = ContentOrigin,
            Size = ContentSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_overlay);

        _screen = new Control
        {
            Name = "Screen",
            Size = new Vector2(DesignWidth, DesignHeight),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _canvas.AddChild(_screen);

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

    public const string Page = "skills";

    public void Open(SkillPanelContext context)
    {
        _context = context;
        _section = "directory";
        ResetMemberView();
        Visible = true;
        LayoutCanvas();
        Render();
    }

    /// <summary>
    /// 在技能页里点队员头像换人：分类页签停在原处，选中技能与滚动位置按新队员复位。
    /// 面板本来就按上下文整块重画，所以只换上下文再画一遍。
    /// </summary>
    public void SwitchMember(SkillPanelContext context)
    {
        _context = context;
        ResetMemberView();
        Render();
    }

    private void ResetMemberView()
    {
        _skill = null;
        _descriptionScroll = 0;
        _skillResetConfirm = false;
        _resetError = null;
        _shortcutEdit = null;
        ResetPresetView();
    }

    public void Close()
    {
        Visible = false;
        ResetMemberView();
    }

    public void Render()
    {
        if (_context is not { } context) return;

        PanelGfx.Clear(_content);
        PanelGfx.Clear(_overlay);
        PanelGfx.Clear(_screen);
        _screen.MouseFilter = MouseFilterEnum.Ignore;
        PanelGfx.Clear(_tabs);

        if (_shortcutEdit is not null)
        {
            DrawShortcutScreen(context);
            return;
        }

        if (context.StoryAssets is { } assets) MenuTabBar.Draw(_tabs, assets, context.Texture, Page, context.ShowPage);

        DrawFrames(context);
        DrawPartyColumn(context);
        if (_section is "directory" or "ai") DrawSkills(context, _section == "ai");
        if (_section == "ai") DrawCounterattack(context);
        if (_section == "settings") DrawPresets(context);
        DrawTabs(context);
        DrawHeader(context);
        DrawAside(context);
        DrawSkillResetConfirm(context);
        DrawPresetConfirm(context);
    }

    private void DrawSkillResetConfirm(SkillPanelContext context)
    {
        _screen.MouseFilter = _skillResetConfirm || _resetError is not null ? MouseFilterEnum.Stop : MouseFilterEnum.Ignore;
        if (_resetError is { } problem)
        {
            PanelGfx.NativeMessage(context.Texture, context.Asset, problem,
                () => { _resetError = null; Render(); }, null, _screen);
            return;
        }
        if (!_skillResetConfirm) return;
        PanelGfx.NativeMessage(context.Texture, context.Asset,
            $"花 {Domain.Session.MenuResetCost} 铜重置主角技能？技能快捷键也会恢复初始配置。",
            () =>
            {
                if (!_skillResetConfirm) return;
                _skillResetConfirm = false;
                try
                {
                    context.PayAndReset();
                    context.Changed?.Invoke();
                }
                catch (InvalidOperationException error) { _resetError = error.Message; }

                Render();
            },
            () =>
            {
                _skillResetConfirm = false;
                Render();
            },
            _screen);
    }

    public bool Escape()
    {
        if (_pendingPreset is not null)
        {
            DismissPresetConfirm();
            return true;
        }
        if (_skillResetConfirm || _resetError is not null)
        {
            _resetError = null;
            _skillResetConfirm = false;
            Render();
            return true;
        }

        if (_shortcutEdit is null) return false;
        _shortcutEdit = null;
        Render();
        return true;
    }

    // skill-controls.svg 的图标和边框按两倍尺寸绘制，坐标以界面设计尺寸为准。
    private enum Art
    {
        Book, Auto, Presets, Points, Reset, ActiveTab, Primary, Secondary, Selection,
        Frequency, Option, SelectedOption, Preset, SelectedPreset, ShortcutSlot, Locked,
    }

    private static void DrawArt(SkillPanelContext context, Control parent, Art art, float cx, float cy,
        float width = 0, float height = 0)
    {
        if (context.Asset("skill-controls") is not { } path || context.Texture(path) is not { } sheet) return;
        var (x, y, w, h) = art switch
        {
            Art.ActiveTab => (0, 32, 128, 46),
            Art.Primary => (128, 32, 176, 44),
            Art.Secondary => (304, 32, 176, 44),
            Art.Selection => (0, 78, 80, 56),
            Art.Frequency => (80, 78, 84, 40),
            Art.Option => (164, 78, 96, 40),
            Art.SelectedOption => (260, 78, 96, 40),
            Art.Preset => (0, 136, 356, 68),
            Art.SelectedPreset => (0, 204, 356, 68),
            Art.ShortcutSlot => (360, 136, 48, 48),
            Art.Locked => (408, 136, 32, 32),
            _ => ((int)art * 32, 0, 32, 32),
        };
        var icon = new AtlasTexture { Atlas = sheet, Region = new Rect2(x * 2, y * 2, w * 2, h * 2), FilterClip = true };
        var size = new Vector2(width > 0 ? width : w, height > 0 ? height : h);
        var image = new TextureRect
        {
            Texture = icon, TextureFilter = TextureFilterEnum.Linear,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore,
        };
        parent.AddChild(image);
        image.Size = size;
        image.Position = new Vector2(cx, cy) - size / 2;
    }

    private static void ActionSkin(SkillPanelContext context, Button button, string caption, bool primary)
    {
        var center = button.Size / 2;
        DrawArt(context, button, primary ? Art.Primary : Art.Secondary, center.X, center.Y, button.Size.X);
        PanelGfx.MenuCaption(caption, center.X, center.Y, button.Size.X - 22, 20, GameTheme.PrimaryText, button);
        if (button.Disabled) button.Modulate = new Color(1, 1, 1, .5f);
        else PressFeedback(button);
    }

    private static void PressFeedback(Button button)
    {
        button.ButtonDown += () => button.Modulate = new Color(.72f, .72f, .72f);
        button.ButtonUp += () => button.Modulate = Colors.White;
    }

    private void DrawFrames(SkillPanelContext context)
    {
        void Frame(UiRect frame)
        {
            PanelGfx.Border(context.Texture, context.Asset, frame.X, 0, frame.Width, ContentSize.Y, _content);
            PanelGfx.Fill(frame.X + 20, frame.Y + 2, frame.Width - 40, 1, Divider, _content);
        }
        Frame(SkillLayouts.LeftFrame);
        Frame(SkillLayouts.RightFrame);
    }

    private void DrawPartyColumn(SkillPanelContext context)
    {
        MenuMemberColumn.Draw(_content, context.Texture, context.Asset, context.MemberIds,
            context.MemberIconOf, context.MemberId, context.SelectMember);
    }

    private void DrawSkills(SkillPanelContext context, bool automatic)
    {
        var party = context.Party;
        if (automatic && party is null) return;
        var columns = automatic ? SkillLayouts.ActiveColumns : SkillLayouts.DirectoryColumns;
        for (var index = 0; index < Math.Min(columns, context.Panels.SkillColumns.Length); index++)
        {
            var cell = SkillLayouts.GridCell(index, 0, automatic);
            if (index > 0) PanelGfx.Fill(cell.X, cell.Y + 5, 1, SkillLayouts.Grid.Height - 12, new Color("#d7c5aa33"), _content);
            PanelGfx.CenteredAt(context.Panels.SkillColumns[index].Label,
                cell.X + cell.Width / 2f, cell.Y - 21f, cell.Width, 17, GameTheme.PrimaryText, _content);
            PanelGfx.Fill(cell.X + 12f, cell.Y - 5f, cell.Width - 24f, 1f, Divider, _content);
        }

        var skillIds = context.Catalog.SkillsOf(context.Member.ClassId);
        var draft = context.Skills.Draft(context.Catalog, context.Member.ClassId);
        var positions = context.Panels.SkillPositions;
        var selected = SelectedSkill(context);
        for (var index = 0; index < skillIds.Count && index < positions.Length; index++)
        {
            var position = positions[index];
            var id = skillIds[index];
            if (position.Column >= columns || !context.Catalog.Skills.TryGetValue(id, out var skill)) continue;

            var level = draft.LevelOf(id);
            var slot = SkillLayouts.GridCell(position.Column, position.Row, automatic);
            var hitWidth = automatic ? slot.Width / 2f : slot.Width;
            var button = PanelGfx.Hit(slot.X, slot.Y, hitWidth, slot.Height, () => Select(id), _content);
            button.Name = $"Skill{index}";
            var center = button.Size / 2;
            if (id == selected) DrawArt(context, button, Art.Selection, center.X, center.Y);
            PanelGfx.SkillIcon(context.Texture, context.Asset, button, skill.Icon, level, showRank: !automatic);
            PressFeedback(button);

            if (!automatic || party is null) continue;
            if (level <= 0)
            {
                // 未学会的技能仍可查看说明，整格都能点。
                DrawArt(context, button, Art.Locked, hitWidth + center.X, center.Y, 24, 24);
                button.Size = new Vector2(slot.Width, slot.Height);
                continue;
            }
            var frequency = party.AiFrequency(context.MemberId).GetValueOrDefault(id, 1);
            var toggle = PanelGfx.Hit(slot.X + hitWidth, slot.Y, slot.Width - hitWidth, slot.Height, () =>
            {
                party.SetAiFrequency(context.MemberId, id, (frequency + 1) % 3);
                context.Changed?.Invoke();
                Render();
            }, _content);
            toggle.Name = $"Frequency{index}";
            DrawArt(context, toggle, Art.Frequency, center.X, center.Y);
            PanelGfx.MenuCaption(Frequencies[frequency], center.X - 6, center.Y, hitWidth - 18, 17,
                frequency == 0 ? GameTheme.MutedText : GameTheme.PrimaryText, toggle);
            PressFeedback(toggle);
        }
    }

    private static readonly string[] Frequencies = ["关闭", "常规", "高频"];
    private static readonly string[] CounterattackLabels = ["关闭", $"受击 {PartyAiConstants.DelayedCounterattackHits} 次", "立即"];

    private void DrawCounterattack(SkillPanelContext context)
    {
        if (context.Party is not { } party) return;
        var center = SkillLayouts.RightFrame.X + SkillLayouts.RightFrame.Width / 2f;
        PanelGfx.Fill(SkillLayouts.DescriptionX, 318f, SkillLayouts.DescriptionWidth, 1f, Divider, _content);
        PanelGfx.CenteredAt(context.Panels.SkillPanel.Labels.CounterattackTitle, center, 340f, 240f, 19, GameTheme.PrimaryText, _content);
        var mode = party.Counterattack(context.MemberId);
        for (var level = 0; level < CounterattackLabels.Length; level++)
        {
            var target = level;
            var bounds = SkillLayouts.CounterattackButton(level);
            var button = PanelGfx.Hit(bounds.X, bounds.Y, bounds.Width, bounds.Height, () =>
            {
                if (target == mode) return;
                party.SetCounterattack(context.MemberId, target);
                context.Changed?.Invoke();
                Render();
            }, _content);
            button.Name = $"Counterattack{level}";
            var selected = mode == level;
            DrawArt(context, button, selected ? Art.SelectedOption : Art.Option, button.Size.X / 2, bounds.Height / 2);
            PanelGfx.MenuCaption(CounterattackLabels[level], button.Size.X / 2, bounds.Height / 2, 88, 17,
                selected ? White : GameTheme.SecondaryText, button);
            PressFeedback(button);
        }
    }

    private void DrawResetButton(SkillPanelContext context)
    {
        var bounds = SkillLayouts.ResetSkills;
        var reset = PanelGfx.Hit(bounds.X, bounds.Y, bounds.Width, bounds.Height, () =>
        {
            _skillResetConfirm = true;
            Render();
        }, _content);
        reset.Name = "ResetSkills";
        DrawArt(context, reset, Art.Secondary, bounds.Width / 2, bounds.Height / 2, bounds.Width, 36);
        DrawArt(context, reset, Art.Reset, 20, bounds.Height / 2, 20, 20);
        PanelGfx.MenuCaption(context.Panels.SkillPanel.Labels.ResetButton, 76, bounds.Height / 2, 96, 17, White, reset);
        PressFeedback(reset);
    }

    private void DrawTabs(SkillPanelContext context)
    {
        for (var index = 0; index < Sections.Length; index += 1)
        {
            var section = Sections[index];
            var disabled = section != "directory" && !context.HasParty;
            var bounds = SkillLayouts.Tab(index);
            var button = PanelGfx.Hit(bounds.X, bounds.Y, bounds.Width, bounds.Height, () =>
            {
                if (_section == section) return;
                ResetPresetView();
                _section = section;
                if (section == "ai" && _skill is { } id &&
                    context.Catalog.Skills.TryGetValue(id, out var skill) && !skill.IsActive)
                    _skill = null;
                _descriptionScroll = 0;
                Render();
            }, _content, disabled);
            button.Name = $"Tab-{section}";
            var caption = section switch { "directory" => "技能", "ai" => "自动", _ => "方案" };
            var selected = _section == section;
            var center = bounds.Width / 2f;
            if (selected) DrawArt(context, button, Art.ActiveTab, center, 33);
            if (index > 0) PanelGfx.Fill(0, 20, 1, 21, Divider, button);
            var icon = section switch { "directory" => Art.Book, "ai" => Art.Auto, _ => Art.Presets };
            DrawArt(context, button, icon, center - 26, 31, 25, 25);
            PanelGfx.MenuCaption(caption, center + 15, 31, 65, 20,
                selected ? GameTheme.PrimaryText : GameTheme.SecondaryText, button);
            if (disabled) button.Modulate = new Color(1f, 1f, 1f, SkillLayouts.DisabledAlpha);
            else if (!selected) button.Modulate = new Color(1, 1, 1, .76f);
        }
    }

    private void DrawHeader(SkillPanelContext context)
    {
        var (icon, title, note) = _section switch
        {
            "settings" => (Art.Presets, "快捷栏方案", $"{(context.IsPlayer ? "主角" : "伙伴")} · {context.Member.ClassName}"),
            "ai" => (Art.Auto, "自动施放", "点左侧档位切换频率"),
            _ => (Art.Points, context.IsPlayer
                ? $"{context.Panels.Character.Labels.SkillPoints} {context.HeroProgression?.Points ?? 0}"
                : context.Member.Source == "story" ? "伙伴技能" : "佣兵技能", ""),
        };
        DrawArt(context, _content, icon, SkillLayouts.HeaderX + 15, 31, 27, 27);
        PanelGfx.Text(title, SkillLayouts.HeaderX + 38, SkillLayouts.HeaderY, SkillLayouts.HeaderSize, GameTheme.PrimaryText, _content);
        if (note.Length > 0)
            PanelGfx.Right(note, SkillLayouts.DescriptionX + SkillLayouts.DescriptionWidth, 19, 16, GameTheme.SecondaryText, _content, 185);
        if (_section == "directory" && context.IsPlayer) DrawResetButton(context);
    }

    private void DrawAside(SkillPanelContext context)
    {
        if (_section == "settings") return;

        var configuration = context.Skills;
        if (SelectedSkill(context) is not { } selected) return;
        var skill = context.Catalog.SkillForGrowth(selected, !context.IsPlayer);
        var level = configuration.Draft(context.Catalog, context.Member.ClassId).LevelOf(skill.Id);
        var maximum = context.IsPlayer
            ? skill.NormalMaxLevel
            : context.Member.Companion?.Snapshot().SkillCaps.GetValueOrDefault(skill.Id) ?? 0;
        var height = _section == "ai" ? SkillLayouts.DescriptionAiHeight : SkillLayouts.DescriptionHeight;

        var scroll = new ScrollContainer
        {
            Name = "Description",
            Position = new Vector2(SkillLayouts.DescriptionX, SkillLayouts.DescriptionY),
            Size = new Vector2(SkillLayouts.DescriptionWidth + 10f, height),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            ClipContents = true,
        };
        scroll.AddThemeStyleboxOverride("panel", PanelGfx.EmptyStyle());
        PanelGfx.StyleScrollBar(scroll.GetVScrollBar());
        _content.AddChild(scroll);

        var column = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(SkillLayouts.DescriptionWidth, 0f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        column.AddThemeConstantOverride("separation", 0);
        scroll.AddChild(column);

        var description = SkillDetailLines.DescriptionParts(skill, level, context.IsPlayer ? null : maximum);
        var heading = new Control
        {
            CustomMinimumSize = new Vector2(SkillLayouts.DescriptionWidth, 49),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        column.AddChild(heading);
        PanelGfx.Image(context.Texture, skill.Icon, 0, 1, 38, 38, heading);
        PanelGfx.Text(skill.Name, 48, 3, 23, White, heading);
        var rank = level == 0 ? "未学会" : $"Lv. {level}";
        PanelGfx.Right(rank, SkillLayouts.DescriptionWidth, 6, 18,
            level == 0 ? GameTheme.MutedText : GameTheme.SecondaryText, heading, 92);
        AppendRich(column, description);

        if (_section == "directory" && level < maximum && level < skill.Ranks.Count)
        {
            var separator = new Control
            {
                CustomMinimumSize = new Vector2(SkillLayouts.DescriptionWidth, SkillLayouts.SeparatorAdvance),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            column.AddChild(separator);
            DrawSeparator(separator);

            AppendRich(column, SkillDetailLines.LearningParts(skill.Name, level,
                context.IsPlayer ? context.HeroProgression?.LearningRequirements(skill.Id) : null,
                context.IsPlayer ? null
                    : level < skill.Ranks.Count ? skill.Ranks[level].RequiredCharacterLevel : null),
                level == 0 ? "学习条件" : $"下一级   Lv. {level + 1}");

            var gap = new Control
            {
                CustomMinimumSize = new Vector2(SkillLayouts.DescriptionWidth, 8f),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            column.AddChild(gap);

            var rows = SkillDetailLines.NextLevelPreview(skill.Ranks, level, skill.Kind, maximum, skill.Display);
            var previewHeight = rows.Count * SkillLayouts.PreviewRowHeight;
            var previews = new Control
            {
                CustomMinimumSize = new Vector2(SkillLayouts.DescriptionWidth, previewHeight),
                Size = new Vector2(SkillLayouts.DescriptionWidth, previewHeight),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            column.AddChild(previews);
            DrawPreviews(context, previews, rows);
        }

        scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, _descriptionScroll);
        scroll.GetVScrollBar().ValueChanged += value => _descriptionScroll = (int)value;

        if (_section == "directory") DrawMenu(context, skill, level);
    }

    private void DrawPreviews(SkillPanelContext context, Control parent, List<SkillPreviewRow> rows)
    {
        var center = SkillLayouts.DescriptionWidth / 2f;
        for (var index = 0; index < rows.Count; index += 1)
        {
            var row = rows[index];
            var y = index * SkillLayouts.PreviewRowHeight;
            var labelColor = new Color(row.IsMana ? SkillLayouts.ManaColor : SkillLayouts.TextColor);
            var valueColor = new Color(row.IsMana ? SkillLayouts.ManaColor : SkillLayouts.EffectValueColor);

            PanelGfx.CenteredAt(row.Label, center, y + SkillLayouts.PreviewValueOffset / 2f, SkillLayouts.DescriptionWidth,
                SkillLayouts.PreviewSize, labelColor, parent);

            var valueY = y + SkillLayouts.PreviewValueOffset;
            var from = PanelGfx.Text(row.From, center - 20f - 140f, valueY, SkillLayouts.PreviewSize, valueColor, parent);
            from.Size = new Vector2(140f, SkillLayouts.PreviewSize + 6f);
            from.HorizontalAlignment = HorizontalAlignment.Right;

            PanelGfx.Image(context.Texture, context.Asset("skill-compare-arrow"),
                center + SkillLayouts.PreviewArrowOffsetX, valueY + SkillLayouts.PreviewArrowOffsetY,
                SkillLayouts.PreviewArrowWidth, SkillLayouts.PreviewArrowHeight, parent);

            PanelGfx.Text(row.To, center + 20f, valueY, SkillLayouts.PreviewSize, valueColor, parent);
        }
    }

    private static readonly Color Divider = new("#c2a98788");

    private static void DrawSeparator(Control parent) =>
        PanelGfx.Fill(0f, SkillLayouts.SeparatorAdvance / 2f, SkillLayouts.DescriptionWidth, 1f, Divider, parent);

    /// <summary>技能说明下方的学习、绑定和取消快捷键操作。</summary>
    private void DrawMenu(SkillPanelContext context, SkillDefinition skill, int level)
    {
        var actions = new List<(string Label, bool Disabled, Action Run)>();

        if (context.IsPlayer && context.HeroProgression is { } progression)
        {
            var problem = progression.LearningProblem(skill.Id);
            actions.Add(("学习", problem is not null, () =>
            {
                try
                {
                    progression.Learn(skill.Id);
                }
                catch (Exception error)
                {
                    GD.PushWarning($"技能学习失败：{skill.Id} — {error.Message}");
                    return;
                }

                context.Changed?.Invoke();
                Render();
            }));
        }

        if (skill.IsActive)
        {
            var bar = context.Bar();
            var assigned = level > 0 && bar.Assigned(ShortcutEntry.SkillKind, skill.Id);
            actions.Add((assigned ? "取消快捷键" : "设为快捷键", level == 0, () =>
            {
                if (assigned)
                {
                    bar.ClearObject(ShortcutEntry.SkillKind, skill.Id);
                    context.Changed?.Invoke();
                    Render();
                    return;
                }

                _shortcutEdit = new ShortcutEdit(ShortcutEntry.SkillKind, skill.Id, 0);
                Render();
            }));
        }

        var panel = BagLayouts.DescriptionPanel(SkillLayouts.RightFrame.Width);
        var row = panel.ActionRow(actions.Select(action => action.Label).ToArray());
        for (var index = 0; index < actions.Count; index += 1)
        {
            var (label, disabled, run) = actions[index];
            var bounds = row[index];
            var button = PanelGfx.Hit(SkillLayouts.RightFrame.X + bounds.X, bounds.Y,
                bounds.Width, bounds.Height, run, _overlay, disabled);
            ActionSkin(context, button, label, index == 0);
        }
    }

    /// <summary>
    /// 登记快捷键这一屏：
    /// 菜单整块让位，露出压暗的画面；顶部一行提示，右侧一排出与游戏 HUD 同位的六个圆槽
    /// 与换组钮，待登记的对象画在屏幕中间偏右的圆框里，左上角一枚圆形关闭钮。
    ///
    /// 画法与背包页那处入口共用 <see cref="ShortcutScreen"/>；槽位读 <see cref="ControlLayouts"/> 的默认键位，
    /// 因为 Godot 侧还没有操作区 HUD，这一排只在这一屏出现，位置与默认布局一致。
    /// </summary>
    private void DrawShortcutScreen(SkillPanelContext context)
    {
        if (_shortcutEdit is not { } edit) return;

        ShortcutScreen.Draw(_screen, _canvas.Scale.X, _canvas.Position, GetViewportRect().Size,
            ScreenContext(context), edit,
            AssignShortcut,
            () =>
            {
                _shortcutEdit = edit with { Page = (edit.Page + 1) % ShortcutLayout.PageCount };
                Render();
            },
            () =>
            {
                _shortcutEdit = null;
                Render();
            });
    }

    private static ShortcutScreenContext ScreenContext(SkillPanelContext context) =>
        new(context.Bar(), context.Catalog, context.Panels, context.ControlSkin, context.Texture);

    private void AssignShortcut(int slot)
    {
        if (_context is not { } context || _shortcutEdit is not { } edit) return;

        var bar = context.Bar();
        var current = bar.Page(edit.Page)[slot];
        var same = edit.Kind == ShortcutEntry.SkillKind && current is { Kind: ShortcutEntry.SkillKind } &&
                   current.Id == edit.Id;
        bar.Assign(edit.Page, slot, same ? null : new ShortcutEntry(edit.Kind, edit.Id));
        context.Changed?.Invoke();
        Render();
    }

    private string? SelectedSkill(SkillPanelContext context)
    {
        var ids = context.Catalog.SkillsOf(context.Member.ClassId);
        if (ids.Count == 0) return null;
        if (_skill is { } current && ids.Contains(current)) return current;
        _skill = ids[0];
        return _skill;
    }

    private void Select(string id)
    {
        if (_skill == id) return;
        _skill = id;
        _descriptionScroll = 0;
        Render();
    }

    private static void AppendRich(Container parent, List<DescriptionTextPart> parts, string? title = null)
    {
        var label = new RichTextLabel
        {
            BbcodeEnabled = true,
            ScrollActive = false,
            FitContent = true,
            CustomMinimumSize = new Vector2(SkillLayouts.DescriptionWidth, 0f),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
            // 首行已由图标标题或下一级标题显示，保留说明中的效果数值与条件颜色。
            Text = (title is null ? "" : $"[font_size=20]{Escape(title)}[/font_size]\n") +
                   Bbcode(parts.Skip(1)).TrimEnd(),
        };
        label.AddThemeFontSizeOverride("normal_font_size", SkillLayouts.DescriptionSize);
        label.AddThemeColorOverride("default_color", White);
        label.AddThemeConstantOverride("line_separation", SkillLayouts.DescriptionLineSeparation);
        parent.AddChild(label);
    }

    private static string Bbcode(IEnumerable<DescriptionTextPart> parts) =>
        string.Concat(parts.Select(part => part.Color is null
            ? Escape(part.Text)
            : $"[color={part.Color}]{Escape(part.Text)}[/color]"));

    private static string Escape(string text) => text.Replace("[", "[lb]");

    public bool SelectById(string id)
    {
        if (_context?.Catalog.Skills.ContainsKey(id) != true) return false;
        _skill = id;
        _descriptionScroll = 0;
        Render();
        return true;
    }

    public void OpenShortcutScreen(string skillId)
    {
        _shortcutEdit = new ShortcutEdit(ShortcutEntry.SkillKind, skillId, 0);
        Render();
    }

    public bool DebugAssign(int slot)
    {
        if (_shortcutEdit is not { } edit || _context is not { } context) return false;
        AssignShortcut(slot);
        var row = context.Bar().Page(edit.Page);
        GD.Print($"[skill] 第 {slot + 1} 格 → {(row[slot] is { } entry ? $"{entry.Kind}:{entry.Id}" : "空")}");
        return true;
    }

    public string? SelectedSkillId => _context is { } context ? SelectedSkill(context) : null;

    public string DebugMemberId => _context?.MemberId ?? string.Empty;

    public string DebugSection => _section;

    public Vector2 ContentPointToViewport(Vector2 point) =>
        _content.GetGlobalTransformWithCanvas() * point;

    public void ScrollDescription(int offset)
    {
        _descriptionScroll = Math.Max(0, offset);
        Render();
    }

    public bool LearnSelected()
    {
        if (_context is not { } context || SelectedSkill(context) is not { } id) return false;
        try
        {
            context.HeroProgression!.Learn(id);
        }
        catch (Exception error)
        {
            GD.Print($"[skill] 学习被拒：{error.Message}");
            return false;
        }

        context.Changed?.Invoke();
        Render();
        return true;
    }
}
