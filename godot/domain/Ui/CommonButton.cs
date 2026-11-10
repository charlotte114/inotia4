namespace InotiaStory.Domain.Ui;

/// <summary>
/// 通用按钮皮，对应参照原型 <c>src/ui/common-button.ts</c>：三段式（左右各 80 宽不拉伸，
/// 中间延展），按下时叠一张同形的亮图。
/// </summary>
public static class CommonButton
{
    public const string Image = "assets/ui/common/button.png";

    public const string Pressed = "assets/ui/common/button-pressed.png";

    /// <summary>两端保留的像素宽度。</summary>
    public const float Cap = 80f;
}
