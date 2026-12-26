using System;
using System.Text;

namespace Inotia4.Domain;

/// <summary>仅搬运通过实际读档校验的原始文本，在选择槽和确认之间不重新读取可能变化的外部文件。</summary>
public sealed class SaveTransfer
{
    public const int MaxBytes = 16 * 1024 * 1024;

    public string Json { get; }
    public SaveSummary Summary { get; }

    private SaveTransfer(string json, SaveSummary summary)
    {
        Json = json;
        Summary = summary;
    }

    public static SaveTransfer Read(string json, Action<SaveGame> validate)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes)
            throw new InvalidOperationException("存档超过 16 MB，无法传输");
        var game = SaveSlots.Parse(json) switch
        {
            SlotReading.Ok ok => ok.Game,
            SlotReading.Unreadable bad => throw new InvalidOperationException(bad.Reason),
            _ => throw new InvalidOperationException("不支持这个存档版本"),
        };
        validate(game);
        return new SaveTransfer(json, game.Summary);
    }
}
