using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Inotia4.Domain.Ui;

/// <summary>移动控制样式（原版 <c>MoveControlStyle</c>）：虚拟摇杆或符文四向十字键。</summary>
public enum MoveControlStyle
{
    /// <summary>原版虚拟摇杆，自由 360°。</summary>
    Stick,

    /// <summary>符文四向十字按键，严格四向互斥。</summary>
    Dpad,

    /// <summary>
    /// 四向移动：还是摇杆那张皮，但输入压到上下左右四个正方向——斜推也只走一条轴。
    /// 与 <see cref="Dpad"/> 的区别只在皮（这一档不画箭头），移动行为完全一样。
    /// </summary>
    FourWay,
}

/// <summary>
/// 操作方式偏好（原版 <c>src/application/control-settings.ts</c>）：目前只有移动方式一项。
/// 本机偏好，不进存档；改动会通知订阅者（摇杆与键位编辑器据此换皮）。
/// </summary>
public sealed class ControlSettings
{
    private readonly Func<string, string?> _read;
    private readonly Action<string, string> _write;

    private readonly List<Action<MoveControlStyle>> _listeners = [];

    private MoveControlStyle _moveStyle = MoveControlStyle.Stick;

    public ControlSettings(Func<string, string?> read, Action<string, string> write)
    {
        _read = read;
        _write = write;
        Load();
    }

    /// <summary>存储键（原版 <c>inotia4.control.style.v1</c>）。</summary>
    public static string StorageKey => "control-settings.json";

    /// <summary>当前移动控制样式，默认摇杆。</summary>
    public MoveControlStyle MoveStyle => _moveStyle;

    /// <summary>改样式；值没变就直接返回（原版 <c>if(settings.moveStyle===style)return</c>）。</summary>
    public void SetMoveStyle(MoveControlStyle style)
    {
        if (_moveStyle == style) return;
        _moveStyle = style;
        Save();
        foreach (var listener in _listeners) listener(style);
    }

    /// <summary>
    /// 设置页点一下换到下一档：虚拟摇杆 → 十字按键 → 四向移动 → 虚拟摇杆。
    /// 两处设置页（标题页与系统页）共用这一条，别各写一份循环。
    /// </summary>
    public static MoveControlStyle Next(MoveControlStyle style) => style switch
    {
        MoveControlStyle.Stick => MoveControlStyle.Dpad,
        MoveControlStyle.Dpad => MoveControlStyle.FourWay,
        _ => MoveControlStyle.Stick,
    };

    /// <summary>设置页上显示的名字。</summary>
    public static string Describe(MoveControlStyle style) => style switch
    {
        MoveControlStyle.Dpad => "十字按键",
        MoveControlStyle.FourWay => "四向移动",
        _ => "虚拟摇杆",
    };

    /// <summary>样式变化时回调。返回退订委托。</summary>
    public IDisposable Subscribe(Action<MoveControlStyle> listener)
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
            var saved = JsonSerializer.Deserialize<Preferences>(raw, SaveGameStore.JsonOptions);
            _moveStyle = saved?.MoveStyle switch
            {
                "dpad" => MoveControlStyle.Dpad,
                "fourway" => MoveControlStyle.FourWay,
                _ => MoveControlStyle.Stick,
            };
        }
        catch
        {
            _moveStyle = MoveControlStyle.Stick;
        }
    }

    private void Save()
    {
        try
        {
            _write(StorageKey, JsonSerializer.Serialize(
                new Preferences
            {
                MoveStyle = _moveStyle switch
                {
                    MoveControlStyle.Dpad => "dpad",
                    MoveControlStyle.FourWay => "fourway",
                    _ => "stick",
                },
            },
                SaveGameStore.JsonOptions));
        }
        catch
        {
            // 隐私模式等写不进去的场景：本次会话内仍然生效。
        }
    }

    private sealed class Unsubscribe(ControlSettings owner, Action<MoveControlStyle> listener) : IDisposable
    {
        public void Dispose() => owner._listeners.Remove(listener);
    }

    private sealed class Preferences
    {
        [JsonPropertyName("moveStyle")] public string? MoveStyle { get; set; }
    }
}
