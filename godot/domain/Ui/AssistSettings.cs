using System.Text.Json;

namespace Inotia4.Domain.Ui;

/// <summary>设备上的辅助操作选项，切换角色或读取存档时保持不变。</summary>
public sealed class AssistSettings
{
    private const string StorageKey = "assist-settings.json";
    private readonly Action<string, string> _write;

    public AssistSettings(Func<string, string?> read, Action<string, string> write)
    {
        _write = write;
        try
        {
            if (read(StorageKey) is not { Length: > 0 } raw) return;
            var saved = JsonSerializer.Deserialize<Preferences>(raw, SaveGameStore.JsonOptions);
            if (saved?.PickupMinRarity is >= 0 and <= 4) PickupMinRarity = saved.PickupMinRarity;
            if (saved?.PotionPercent is >= 10 and <= 90 && saved.PotionPercent % 10 == 0)
                PotionPercent = saved.PotionPercent;
        }
        catch
        {
            // 设置丢失、损坏或不可读时保留手动操作。
        }
    }

    /// <summary>null 保留走近拾取，0 自动拾取全部，1 至 4 按装备的掉落颜色过滤。</summary>
    public int? PickupMinRarity { get; private set; }

    public string PickupLabel => PickupMinRarity switch
    {
        0 => "全部",
        1 => "绿色及以上",
        2 => "蓝色及以上",
        3 => "黄色及以上",
        4 => "紫色",
        _ => "关闭",
    };

    public void CyclePickup()
    {
        PickupMinRarity = PickupMinRarity switch { null => 0, 4 => null, _ => PickupMinRarity + 1 };
        Save();
    }

    public int PotionPercent { get; private set; }

    public string PotionLabel => PotionPercent == 0 ? "关闭" : $"生命值 ≤ {PotionPercent}%";

    public void CyclePotion()
    {
        PotionPercent = (PotionPercent + 10) % 100;
        Save();
    }

    private void Save()
    {
        try
        {
            var preferences = new Preferences(PickupMinRarity, PotionPercent);
            _write(StorageKey, JsonSerializer.Serialize(preferences, SaveGameStore.JsonOptions));
        }
        catch
        {
            // 即使本机存储暂不可写，本次游戏的设置仍生效。
        }
    }

    private sealed record Preferences(int? PickupMinRarity, int PotionPercent);
}
