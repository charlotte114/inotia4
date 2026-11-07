using System.Linq;
using System.Text.Json;

namespace InotiaStory.Domain.Ui;

/// <summary>
/// 操作区的默认键位。对应 <c>src/ui/control-layout.ts</c> 的 <c>SHORTCUT_OFFSETS</c>／
/// <c>SWAP_OFFSET</c>／<c>PENDING_OFFSET</c> 与 <c>resolveControlLayout</c>。
/// </summary>
public static class ControlLayouts
{
    /// <summary>六个快捷位的中心相对普攻按钮的偏移（按操作区缩放）。</summary>
    public static readonly (float X, float Y)[] ShortcutOffsets =
    [
        (-342f, 33f), (-242f, 33f), (-142f, 33f),
        (-129f, -57f), (-61f, -120f), (33f, -123f),
    ];

    public static readonly (float X, float Y) SwapOffset = (42f, -210f);

    /// <summary>登记屏里「待登记对象」相对普攻按钮中心的偏移。</summary>
    public static readonly (float X, float Y) PendingOffset = (-382f, -183f);

    /// <summary>普攻按钮的命中尺寸（缩放前）。</summary>
    public const float AttackWidth = 159f;

    public const float AttackHeight = 160f;

    /// <summary>操作区缩放：按 960×640 的安全区等比铺开。</summary>
    public static float ActionScale(float width, float height) =>
        Math.Min(width / 960f, height / 640f);

    /// <summary>普攻按钮中心：右下角内缩 104×80（按操作区缩放）。</summary>
    public static (float X, float Y) AttackPoint(float width, float height)
    {
        var scale = ActionScale(width, height);
        return (width - 104f * scale, height - 80f * scale);
    }

    public static (float X, float Y) ShortcutPoint(float width, float height, int slot)
    {
        var scale = ActionScale(width, height);
        var attack = AttackPoint(width, height);
        var offset = ShortcutOffsets[Math.Clamp(slot, 0, ShortcutOffsets.Length - 1)];
        return (attack.X + offset.X * scale, attack.Y + offset.Y * scale);
    }

    public static (float X, float Y) SwapPoint(float width, float height)
    {
        var scale = ActionScale(width, height);
        var attack = AttackPoint(width, height);
        return (attack.X + SwapOffset.X * scale, attack.Y + SwapOffset.Y * scale);
    }

    /// <summary>待登记对象的中心：普攻中心除以缩放后加偏移（原版 <c>controlPlacement</c> 的 anchor）。</summary>
    public static (float X, float Y) PendingPoint(float width, float height)
    {
        var scale = ActionScale(width, height);
        var attack = AttackPoint(width, height);
        return (attack.X / scale + PendingOffset.X, attack.Y / scale + PendingOffset.Y);
    }
}

/// <summary>可改动键位的 id（原版 <c>CONTROL_IDS</c>）；move 是虚拟摇杆。</summary>
public static class ControlIds
{
    public static readonly string[] All =
    [
        "move", "attack", "slot-0", "slot-1", "slot-2", "slot-3", "slot-4", "slot-5", "swap",
    ];
}

/// <summary>计算键位用的视口：尺寸与四周的安全区内缩（原版 <c>ControlViewport</c>）。</summary>
public sealed record ControlViewport(
    float Width, float Height,
    float InsetLeft, float InsetRight, float InsetTop, float InsetBottom)
{
    /// <summary>安全区矩形：视口扣掉四边内缩。</summary>
    public (float Left, float Top, float Width, float Height) Safe => (
        InsetLeft, InsetTop,
        Math.Max(1f, Width - InsetLeft - InsetRight),
        Math.Max(1f, Height - InsetTop - InsetBottom));
}

/// <summary>一枚控件算出来的落点（原版 <c>ControlPlacement</c>）：中心点、缩放与缩放后的宽高。</summary>
public sealed record ControlPlacement(float X, float Y, float Scale, float Width, float Height);

/// <summary>
/// 完整的键位解析（原版 <c>resolveControlLayout</c>）：默认位置加玩家改过的覆盖项。
/// 覆盖项是安全区里的 0–1 归一化坐标；先限制图片完整留在安全区，再落点。
/// </summary>
public static class ControlLayoutResolver
{
    public static IReadOnlyDictionary<string, ControlPlacement> Resolve(ControlViewport viewport,
        IReadOnlyDictionary<string, (float X, float Y)>? overrides = null)
    {
        var (left, top, safeWidth, safeHeight) = viewport.Safe;
        var actionScale = Math.Min(safeWidth / 960f, safeHeight / 640f);
        var moveScale = Math.Min(viewport.Width / 960f, viewport.Height / 640f);
        var attackX = viewport.Width - viewport.InsetRight - 104f * actionScale;
        var attackY = viewport.Height - viewport.InsetBottom - 80f * actionScale;

        ControlPlacement Place(string id, float x, float y, float scale, float width, float height)
        {
            (float X, float Y)? custom =
                overrides is not null && overrides.TryGetValue(id, out var point) ? point : null;
            var (px, py) = custom is { } over
                ? Fit(viewport, left + over.X * safeWidth, top + over.Y * safeHeight, width * scale, height * scale)
                : (x, y);
            return new ControlPlacement(px, py, scale, width * scale, height * scale);
        }

        var result = new Dictionary<string, ControlPlacement>
        {
            ["move"] = Place("move",
                left + 129f * moveScale, viewport.Height - viewport.InsetBottom - 129f * moveScale,
                moveScale, 210f, 210f),
            ["attack"] = Place("attack", attackX, attackY, actionScale,
                ControlLayouts.AttackWidth, ControlLayouts.AttackHeight),
            ["swap"] = Place("swap",
                attackX + ControlLayouts.SwapOffset.X * actionScale,
                attackY + ControlLayouts.SwapOffset.Y * actionScale,
                actionScale, 75f, 75f),
        };
        for (var index = 0; index < ControlLayouts.ShortcutOffsets.Length; index += 1)
            result[$"slot-{index}"] = Place($"slot-{index}",
                attackX + ControlLayouts.ShortcutOffsets[index].X * actionScale,
                attackY + ControlLayouts.ShortcutOffsets[index].Y * actionScale,
                actionScale, 94f, 94f);
        return result;
    }

    /// <summary>把点限制在安全区内、图片完整不出去（原版 <c>constrain</c>＋<c>fitPoint</c>）。</summary>
    private static (float X, float Y) Fit(ControlViewport viewport, float x, float y, float width, float height)
    {
        var (left, top, safeWidth, safeHeight) = viewport.Safe;
        var halfX = Math.Min(safeWidth, width) / 2f;
        var halfY = Math.Min(safeHeight, height) / 2f;
        return (
            Math.Max(left + halfX, Math.Min(left + safeWidth - halfX, x)),
            Math.Max(top + halfY, Math.Min(top + safeHeight - halfY, y)));
    }

    /// <summary>拖动点先限制在安全区，再转为可跨尺寸保存的 0–1 坐标（原版 <c>normalizeControlPosition</c>）。</summary>
    public static (float X, float Y) Normalize(ControlViewport viewport, string id, float x, float y,
        IReadOnlyDictionary<string, (float X, float Y)>? overrides = null)
    {
        var (left, top, safeWidth, safeHeight) = viewport.Safe;
        var size = Resolve(viewport, overrides)[id];
        var (px, py) = Fit(viewport, x, y, size.Width, size.Height);
        return ((px - left) / safeWidth, (py - top) / safeHeight);
    }
}

/// <summary>
/// 玩家拖过的键位（原版 <c>ControlLayoutPreferences</c>）：存安全区里的 0–1 坐标，
/// 格式版本不符或点位非法时整份弃用。存储通过端口注入——原版是 <c>localStorage</c>，
/// Godot 侧由应用层接 <c>user://</c> 文件。
/// </summary>
public sealed class ControlLayoutPreferences
{
    /// <summary>存储格式版本；与原版 <c>FORMAT=1</c> 一致。</summary>
    private const int Format = 1;

    private readonly Func<string, string?> _read;
    private readonly Action<string, string> _write;

    private readonly Dictionary<string, (float X, float Y)> _positions = [];

    private readonly List<Action> _listeners = [];

    public ControlLayoutPreferences(Func<string, string?> read, Action<string, string> write)
    {
        _read = read;
        _write = write;
        Load();
    }

    private static string StorageKey => "control-layout.json";

    public IReadOnlyDictionary<string, (float X, float Y)> Snapshot => _positions;

    /// <summary>改一个键位的位置；id 不认识或坐标不在 0–1 内就忽略（原版 <c>validPoint</c>）。</summary>
    public void Set(string id, float x, float y)
    {
        if (Array.IndexOf(ControlIds.All, id) < 0) return;
        if (!float.IsFinite(x) || !float.IsFinite(y) || x is < 0f or > 1f || y is < 0f or > 1f) return;
        _positions[id] = (x, y);
        Save();
    }

    public void Reset()
    {
        _positions.Clear();
        Save();
    }

    /// <summary>键位变化时回调（界面立即重摆）。返回退订委托。</summary>
    public IDisposable Subscribe(Action listener)
    {
        _listeners.Add(listener);
        return new Unsubscribe(this, listener);
    }

    private void Load()
    {
        try
        {
            var raw = _read(StorageKey);
            if (string.IsNullOrEmpty(raw)) return;
            var saved = JsonSerializer.Deserialize<SavedLayout>(raw, SaveGameStore.JsonOptions);
            if (saved is null || saved.Version != Format || saved.Positions is null) return;

            // 原版是「任一条不合法就整份弃用」，不是逐条挑合法的留下：
            // 半套键位（比如摇杆留在默认、普攻跑到别处）比全默认更难用，也更容易让人以为存坏了。
            foreach (var (id, point) in saved.Positions)
            {
                if (Array.IndexOf(ControlIds.All, id) < 0) return;
                if (!float.IsFinite(point.X) || point.X is < 0f or > 1f) return;
                if (!float.IsFinite(point.Y) || point.Y is < 0f or > 1f) return;
            }

            _positions.Clear();
            foreach (var (id, point) in saved.Positions) _positions[id] = (point.X, point.Y);
        }
        catch
        {
            // 存储不可读时使用默认布局。
            _positions.Clear();
        }
    }

    private void Save()
    {
        try
        {
            var positions = _positions.ToDictionary(
                pair => pair.Key, pair => new ControlPointRecord(pair.Value.X, pair.Value.Y));
            _write(StorageKey, JsonSerializer.Serialize(
                new SavedLayout { Version = Format, Positions = positions }, SaveGameStore.JsonOptions));
        }
        catch
        {
            // 写入失败时当前运行仍使用内存中的键位。
        }

        foreach (var listener in _listeners) listener();
    }

    private sealed class Unsubscribe(ControlLayoutPreferences owner, Action listener) : IDisposable
    {
        public void Dispose() => owner._listeners.Remove(listener);
    }

    private sealed class SavedLayout
    {
        public int Version { get; set; }

        public Dictionary<string, ControlPointRecord>? Positions { get; set; }
    }
}

/// <summary>存档里的一个键位点。原版存成 <c>{x,y}</c>，0–1 归一化。</summary>
public sealed record ControlPointRecord(float X, float Y);
