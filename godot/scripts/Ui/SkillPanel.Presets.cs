using System;
using System.IO;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Ui;

namespace Inotia4.Ui;

public partial class SkillPanel
{
    // 延迟到首次打开设置页。本机文件沿用临时文件写完再替换的存储方式，自检可换成独立目录。
    internal ShortcutPresets? Presets { get; set; }

    private int _presetIndex;
    private string? _presetMessage;
    private enum PresetOperation { Save, Apply }
    private PresetOperation? _pendingPreset;

    private void ResetPresetView()
    {
        _presetIndex = 0;
        _presetMessage = null;
        _pendingPreset = null;
    }

    private static ShortcutPresets OpenPresets()
    {
        try
        {
            return new ShortcutPresets(new FileSaveStorage(ProjectSettings.GlobalizePath("user://")));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new ShortcutPresets(NoSaveStorage.Instance);
        }
    }

    private static ShortcutPresetTarget PresetTarget(SkillPanelContext context) =>
        new(context.MemberId, context.Member.ClassId, context.Bag, context.Skills, context.Catalog);

    private void DrawPresets(SkillPanelContext context)
    {
        // 只刷新右侧的方案区，左侧技能设置、队员和菜单标签保持不变。
        var body = _content.GetNodeOrNull<Control>("Presets");
        if (body is null)
        {
            body = new Control { Name = "Presets", Size = ContentSize, MouseFilter = MouseFilterEnum.Ignore };
            _content.AddChild(body);
        }
        else PanelGfx.Clear(body);

        var presets = Presets ??= OpenPresets();
        var target = PresetTarget(context);
        var preview = presets.Preview(target, _presetIndex);
        var screen = ScreenContext(context);
        var current = screen.Bar.Row();
        var saved = preview?.Saved ?? current;
        const float left = SkillLayouts.HeaderX;
        var center = SkillLayouts.RightFrame.X + SkillLayouts.RightFrame.Width / 2f;

        void ButtonAt(string name, string text, float x, float y, float width, Action action,
            bool selected = false, bool disabled = false)
        {
            const float height = 52f;
            var button = PanelGfx.Hit(x, y, width, height, action, body, disabled);
            button.Name = name;
            PanelGfx.ButtonSkin(context.Texture, width, height, button, selected);
            PanelGfx.CenteredAt(text, width / 2f, height / 2f, width - 8f, 21, selected ? White : Gold, button);
            if (selected) PanelGfx.Fill(12f, 46f, width - 24f, 3f, new Color("#ffda78"), button);
            if (disabled) button.Modulate = new Color(1, 1, 1, .45f);
        }

        for (var index = 0; index < ShortcutPresets.Count; index++)
        {
            var slot = index;
            var caption = presets.Contains(target, slot) ? $"方案 {slot + 1}" : $"{slot + 1} · 空";
            ButtonAt($"Preset{slot}", caption, left + slot * 122f, 76f, 116f, () =>
            {
                _presetIndex = slot;
                _presetMessage = null;
                DrawPresets(context);
            }, slot == _presetIndex);
        }

        var subtitle = preview is null ? "尚未保存，预览当前快捷栏"
            : current.SequenceEqual(saved) ? "与当前快捷栏相同" : $"方案 {_presetIndex + 1} 的快捷栏";
        PanelGfx.CenteredAt(subtitle, center, 151f, 359f, 19, Gold, body);
        for (var page = 0; page < ShortcutLayout.PageCount; page++)
        {
            var y = 174f + page * 58f;
            PanelGfx.CenteredAt($"{page + 1}页", left + 19f, y + 24f, 40f, 18, Gold, body);
            for (var slot = 0; slot < ShortcutLayout.SlotCount; slot++)
            {
                var index = page * ShortcutLayout.SlotCount + slot;
                var x = left + 46f + slot * 53f;
                var cell = new Control
                {
                    Name = $"PresetCell{index}", MouseFilter = MouseFilterEnum.Ignore,
                    Position = new Vector2(x, y), Size = new Vector2(48f, 48f),
                };
                body.AddChild(cell);
                PanelGfx.Image(context.Texture, context.Asset("inventory-slot"), 0, 0, 48, 48, cell);
                if (saved[index] is not { } entry) continue;
                var icon = ShortcutScreen.Icon(screen, entry.Kind, entry.Id);
                var face = PanelGfx.Image(context.Texture, icon, 3, 3, 42, 42, cell);
                if (preview is not null && preview.Ready[index] is null)
                {
                    if (face is not null) face.Modulate = new Color(1, 1, 1, .35f);
                    PanelGfx.CenteredAt("×", 24f, 24f, 44f, 31, new Color("#ff9988"), cell);
                }
            }
        }

        var hint = !presets.Readable ? "方案文件无法读取，当前快捷栏不变"
            : preview is { CanApply: false } ? "没有可用的技能或物品，不能应用"
            : preview is { Skipped: > 0 } ? $"标 × 的 {preview.Skipped} 格未学或缺货，将留空"
            : "本机保存 · 同职业的伙伴共用方案";
        PanelGfx.CenteredAt(_presetMessage ?? hint, center, 310f, 362f, 18, White, body);
        ButtonAt("SavePreset", preview is null ? "保存当前" : "覆盖方案", left, 347f, 171f, () =>
        {
            if (preview is null)
            {
                SavePreset(context, presets, false);
                DrawPresets(context);
                return;
            }
            _pendingPreset = PresetOperation.Save;
            DrawPresetConfirm(context);
        }, disabled: !presets.Readable);
        ButtonAt("ApplyPreset", "应用方案", left + 190f, 347f, 171f, () =>
        {
            _pendingPreset = PresetOperation.Apply;
            DrawPresetConfirm(context);
        }, disabled: preview is not { CanApply: true });
    }

    private void SavePreset(SkillPanelContext context, ShortcutPresets presets, bool overwrite)
    {
        _presetMessage = presets.Save(PresetTarget(context), _presetIndex, context.Bar().Row(), overwrite)
            ? $"已保存两页到方案 {_presetIndex + 1}" : "保存失败，原方案未更改";
    }

    private void DrawPresetConfirm(SkillPanelContext context)
    {
        if (_pendingPreset is not { } operation || Presets is not { } presets) return;
        var number = _presetIndex + 1;
        var target = PresetTarget(context);
        var skipped = presets.Preview(target, _presetIndex)?.Skipped ?? 0;
        var prompt = operation == PresetOperation.Save
            ? $"用当前两页快捷栏覆盖本机方案 {number}？"
            : $"应用方案 {number}，替换当前两页快捷栏？" +
              (skipped == 0 ? "" : $"\n有 {skipped} 格未学或缺货，将留空。");
        _screen.MouseFilter = MouseFilterEnum.Stop;
        PanelGfx.NativeMessage(context.Texture, context.Asset, prompt, () =>
        {
            if (_pendingPreset != operation || _context != context) return;
            if (operation == PresetOperation.Save) SavePreset(context, presets, true);
            else if (presets.Apply(target, _presetIndex) is { } applied)
            {
                context.Changed?.Invoke();
                _presetMessage = applied.Skipped == 0 ? $"已应用方案 {number}" : $"已应用方案 {number}，{applied.Skipped} 格不可用";
            }
            else _presetMessage = "方案不可用，当前快捷栏不变";
            DismissPresetConfirm();
            DrawPresets(context);
        }, () => Escape(), _screen);
    }

    private void DismissPresetConfirm()
    {
        _pendingPreset = null;
        PanelGfx.Clear(_screen);
        _screen.MouseFilter = MouseFilterEnum.Ignore;
    }
}
