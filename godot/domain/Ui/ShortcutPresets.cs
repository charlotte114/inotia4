using System.Text.Json;
using Inotia4.Domain.Character;
using Inotia4.Domain.Content;

namespace Inotia4.Domain.Ui;

public sealed record ShortcutPresetTarget(string Owner, string ClassId, Bag Bag, SkillConfiguration Skills,
    SkillCatalog Catalog);

public sealed record ShortcutPresetPreview(ShortcutEntry?[] Saved, ShortcutEntry?[] Ready, int Skipped)
{
    // 允许玩家主动存一套空栏，但换档后原有格子全部失效时不能顺手清空当前栏。
    public bool CanApply => Skipped == 0 || Ready.Any(entry => entry is not null);
}

/// <summary>
/// 本机方案只记录两页快捷位。主角和伙伴分开，伙伴之间可复用同职业的布局。
/// 应用时按收件人的已学技能和当前背包重新核对，不写技能进度、页码、库存或冷却。
/// </summary>
public sealed class ShortcutPresets
{
    public const int Count = 3;
    private const string StorageKey = "shortcut-presets";
    private readonly ISaveStorage _storage;
    private Dictionary<string, ShortcutEntry?[]> _rows = [];

    public bool Readable { get; } = true;

    public ShortcutPresets(ISaveStorage storage)
    {
        _storage = storage;
        try
        {
            if (storage.GetItem(StorageKey) is not { } json) return;
            var rows = JsonSerializer.Deserialize<Dictionary<string, ShortcutEntry?[]>>(json, SaveGameStore.JsonOptions);
            if (rows is null) throw new JsonException();
            foreach (var (key, row) in rows)
                if (Valid(row)) _rows[key] = ShortcutLayout.DedupeSkills(row);
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Readable = false;
        }
    }

    private static bool Valid(IReadOnlyList<ShortcutEntry?>? row) =>
        row?.Count == ShortcutLayout.EntryCount && row.All(entry => entry is null ||
            entry.Kind is ShortcutEntry.SkillKind or ShortcutEntry.ItemKind && !string.IsNullOrWhiteSpace(entry.Id));

    private static string Key(ShortcutPresetTarget target, int index)
    {
        if (index is < 0 or >= Count) throw new ArgumentOutOfRangeException(nameof(index));
        var group = target.Owner == "player" ? "player" : "companion";
        return $"{group}/{target.ClassId}/{index}";
    }

    public bool Contains(ShortcutPresetTarget target, int index) => _rows.ContainsKey(Key(target, index));

    public bool Save(ShortcutPresetTarget target, int index, IReadOnlyList<ShortcutEntry?> current, bool overwrite)
    {
        var key = Key(target, index);
        if (!Readable || !Valid(current) || !overwrite && _rows.ContainsKey(key)) return false;
        var next = new Dictionary<string, ShortcutEntry?[]>(_rows) { [key] = ShortcutLayout.DedupeSkills(current) };
        try
        {
            _storage.SetItem(StorageKey, JsonSerializer.Serialize(next, SaveGameStore.JsonOptions));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
        _rows = next;
        return true;
    }

    public ShortcutPresetPreview? Preview(ShortcutPresetTarget target, int index)
    {
        if (!_rows.TryGetValue(Key(target, index), out var saved)) return null;
        var learned = target.Skills.ActiveSkills(target.Catalog, target.ClassId);
        var ready = ShortcutLayout.EmptyRow();
        var skipped = 0;
        for (var slot = 0; slot < saved.Length; slot++)
        {
            if (saved[slot] is not { } entry) continue;
            var available = entry.Kind == ShortcutEntry.SkillKind
                ? learned.Contains(entry.Id)
                : target.Bag.Catalog.Items.GetValueOrDefault(entry.Id)?.Shortcut == true && target.Bag.Count(entry.Id) > 0;
            if (available) ready[slot] = entry;
            else skipped++;
        }
        return new ShortcutPresetPreview([.. saved], ready, skipped);
    }

    public ShortcutPresetPreview? Apply(ShortcutPresetTarget target, int index)
    {
        if (Preview(target, index) is not { CanApply: true } preview) return null;
        target.Bag.SetShortcuts(target.Owner, preview.Ready);
        return preview;
    }
}
