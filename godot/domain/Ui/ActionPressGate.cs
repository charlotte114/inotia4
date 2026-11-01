namespace InotiaStory.Domain.Ui;

/// <summary>对应 src/ui/action-press-gate.ts：同一时刻只有一根指针持有动作按钮。</summary>
public sealed class ActionPressGate
{
    private int? _pointer;

    public bool Press(int pointer)
    {
        if (_pointer is not null) return false;
        _pointer = pointer;
        return true;
    }

    public void Release(int pointer)
    {
        if (_pointer == pointer) _pointer = null;
    }

    public void Reset() => _pointer = null;
}
