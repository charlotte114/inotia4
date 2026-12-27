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
    // 延迟到首次打开方案页。本机文件沿用临时文件写完再替换的存储方式，自检可换成独立目录。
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
        // 选择方案时只更新列表和预览，保留队员与菜单页签。
        var body = _content.GetNodeOrNull<Control>("Presets");
        if (body is null)
        {
            body = new Control { Name = "Presets", Size = ContentSize, MouseFilter = MouseFilterEnum.Ignore };
            _content.AddChild(body);
        }
        else PanelGfx.Clear(body);

        var presets = Presets ??= OpenPresets();
        var target = PresetTarget(context);
        var previews = Enumerable.Range(0, ShortcutPresets.Count).Select(i => presets.Preview(target, i)).ToArray();
        var preview = previews[_presetIndex];
        var screen = ScreenContext(context);
        var current = screen.Bar.Row();
        var saved = preview?.Saved ?? current;
        const float left = SkillLayouts.HeaderX;
        var center = SkillLayouts.RightFrame.X + SkillLayouts.RightFrame.Width / 2f;

        void ButtonAt(string name, string text, float x, float y, float width, Action action,
            bool primary, bool disabled)
        {
            const float height = 52f;
            var button = PanelGfx.Hit(x, y, width, height, action, body, disabled);
            button.Name = name;
            ActionSkin(context, button, text, primary);
        }

        var listCenter = SkillLayouts.LeftFrame.X + SkillLayouts.LeftFrame.Width / 2f;
        PanelGfx.CenteredAt("选择方案", listCenter, 91f, 360f, 21, GameTheme.PrimaryText, body);
        for (var index = 0; index < previews.Length; index++)
        {
            var slot = index;
            var selected = slot == _presetIndex;
            var row = PanelGfx.Hit(listCenter - 178f, 121f + slot * 79f, 356f, 68f, () =>
            {
                if (_presetIndex == slot) return;
                _presetIndex = slot;
                _presetMessage = null;
                DrawPresets(context);
            }, body);
            row.Name = $"Preset{slot}";
            DrawArt(context, row, selected ? Art.SelectedPreset : Art.Preset, 178, 34);
            PressFeedback(row);
            var entries = previews[slot]?.Saved;
            var summary = entries is null ? "未保存"
                : $"技能 {entries.Count(e => e?.Kind == ShortcutEntry.SkillKind)}   物品 {entries.Count(e => e?.Kind == ShortcutEntry.ItemKind)}";
            PanelGfx.MenuCaption($"方案 {slot + 1}", 102f, 34f, 92f, 21, selected ? White : GameTheme.SecondaryText, row);
            PanelGfx.Right(summary, 300f, 21f, 18, selected ? White : GameTheme.MutedText, row, 155);
        }
        PanelGfx.CenteredAt(context.IsPlayer ? "主角方案保存在本机" : "同职业的伙伴共用本机方案",
            listCenter, 380f, 360f, 17, GameTheme.SecondaryText, body);

        var subtitle = preview is null ? "当前快捷栏" : $"方案 {_presetIndex + 1} 预览";
        PanelGfx.CenteredAt(subtitle, center, 91f, 359f, 21, GameTheme.PrimaryText, body);
        PanelGfx.Fill(left + 5, 115, 351, 1, Divider, body);
        for (var page = 0; page < ShortcutLayout.PageCount; page++)
        {
            var y = 135f + page * 66f;
            PanelGfx.CenteredAt($"第{page + 1}页", left + 24f, y + 24f, 50f, 16, GameTheme.SecondaryText, body);
            for (var slot = 0; slot < ShortcutLayout.SlotCount; slot++)
            {
                var index = page * ShortcutLayout.SlotCount + slot;
                var x = left + 54f + slot * 51f;
                var cell = new Control
                {
                    Name = $"PresetCell{index}", MouseFilter = MouseFilterEnum.Ignore,
                    Position = new Vector2(x, y), Size = new Vector2(48f, 48f),
                };
                body.AddChild(cell);
                DrawArt(context, cell, Art.ShortcutSlot, 24, 24);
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

        PanelGfx.Fill(left + 5, 268, 351, 1, Divider, body);
        var hint = !presets.Readable ? "方案文件无法读取，当前快捷栏不变"
            : preview is { CanApply: false } ? "没有可用的技能或物品，不能应用"
            : preview is { Skipped: > 0 } ? $"标 × 的 {preview.Skipped} 格未学或缺货，将留空"
            : preview is null ? $"将当前两页保存到方案 {_presetIndex + 1}"
            : current.SequenceEqual(saved) ? "与当前快捷栏相同" : "应用后将替换当前两页快捷栏";
        PanelGfx.CenteredAt(_presetMessage ?? hint, center, 303f, 362f, 17, GameTheme.SecondaryText, body);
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
        }, primary: preview is null, disabled: !presets.Readable);
        ButtonAt("ApplyPreset", "应用方案", left + 190f, 347f, 171f, () =>
        {
            _pendingPreset = PresetOperation.Apply;
            DrawPresetConfirm(context);
        }, primary: preview is not null, disabled: preview is not { CanApply: true });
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
