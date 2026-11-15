namespace Inotia4.Domain.Combat;

/// <summary>
/// 用 id 生成稳定的无符号种子；同一个 id 在寻路、战斗等任何地方都得到同一个值。
/// 算法是经典的乘 31 累加：逐个 UTF-16 码元乘 31 再加，
/// 溢出按无符号回绕（相当于 JavaScript 里的 <c>&gt;&gt;&gt; 0</c>）。
/// </summary>
public static class StableSeed
{
    private const int HashMultiplier = 31;

    public static uint Of(string id)
    {
        uint hash = 0;
        foreach (var character in id) hash = unchecked(hash * HashMultiplier + character);
        return hash;
    }
}
