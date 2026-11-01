namespace InotiaStory.Domain.Combat;

/// <summary>动作派发要的回调（对照 <c>src/domain/action-dispatch.ts</c> 的 ActionDispatchPort）。</summary>
public interface IActionDispatchPort
{
    bool IsStealthed();

    void Work();

    void RemoveStealth();

    void AfterStealthBreak()
    {
    }

    void Sound()
    {
    }
}

/// <summary>
/// 一次动作派发的收尾：破隐在主体之前判定、主体之后摘状态并触发反应，
/// 音效最后放（原版 <c>runActionDispatch</c>）。
/// </summary>
public static class ActionDispatch
{
    public static void Run(bool breaksStealth, IActionDispatchPort port)
    {
        var enteredStealthed = breaksStealth && port.IsStealthed();
        port.Work();
        if (enteredStealthed)
        {
            port.RemoveStealth();
            port.AfterStealthBreak();
        }

        port.Sound();
    }
}
