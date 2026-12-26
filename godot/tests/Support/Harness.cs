namespace Inotia4.Domain.Tests;

sealed class Harness
{
    private int _passed;
    private int _failed;

    public void Case(string name, Action body)
    {
        try
        {
            body();
            _passed++;
            Console.WriteLine($"  ok   {name}");
        }
        catch (Exception error)
        {
            _failed++;
            Console.WriteLine($"  FAIL {name}");
            Console.WriteLine($"       {error.Message}");
        }
    }

    public void True(bool value, string message = "期望为真")
    {
        if (!value) throw new Exception(message);
    }

    public void False(bool value, string message = "期望为假")
    {
        if (value) throw new Exception(message);
    }

    public void Null(object? value, string message = "期望为空")
    {
        if (value is not null) throw new Exception(message);
    }

    public void Equal<T>(T expected, T actual, string? message = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception(message ?? $"期望 {expected}，实际 {actual}");
    }

    public void Throws(Action action, string expectedMessagePart, string? message = null)
    {
        try
        {
            action();
        }
        catch (Exception error)
        {
            if (!error.Message.Contains(expectedMessagePart))
                throw new Exception(message ??
                    $"期望错误包含「{expectedMessagePart}」，实际「{error.Message}」");
            return;
        }

        throw new Exception(message ?? $"期望抛出「{expectedMessagePart}」，但没有抛错");
    }

    public void Near(float expected, float actual, float tolerance, string? message = null)
    {
        if (MathF.Abs(expected - actual) > tolerance)
            throw new Exception(message ?? $"期望 {expected}±{tolerance}，实际 {actual}");
    }

    public int Report()
    {
        Console.WriteLine();
        Console.WriteLine($"通过 {_passed}，失败 {_failed}");
        return _failed == 0 ? 0 : 1;
    }
}
