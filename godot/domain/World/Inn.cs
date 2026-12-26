using System;
using System.Collections.Generic;

namespace Inotia4.Domain.World;

public sealed record InnDestination(string MapId, Vec2 Position, string Facing);

public static class Inn
{
    public const int Price = 20_000;

    // CAT_129_AUDIT E5，UIPlay_CallMapName 选择下一个地点。
    // 本地在目标地图入口附近选择能站立且不触发出口的落点，不依赖世界地图的已访问记录。
    public static readonly IReadOnlyDictionary<string, InnDestination> Routes = new Dictionary<string, InnDestination>
    {
        ["dwarf-village-inn-673592b5"] = new("steel-orc-village-57c67f8c", new(104, 200), "south"),
        ["kamuran-village-inn-29c0e2b1"] = new("steel-village-inn-445bbdcf", new(392, 312), "west"),
        ["steel-village-inn-445bbdcf"] = new("pendrik-village-inn-ecaa041a", new(24, 232), "east"),
        ["pendrik-village-inn-ecaa041a"] = new("rinoen-inn-10140c57", new(24, 232), "east"),
        ["rinoen-inn-10140c57"] = new("snow-elf-village-inn-33e152f3", new(408, 296), "west"),
        ["snow-elf-village-inn-33e152f3"] = new("mist-village-inn-3ff8b0e2", new(392, 264), "north"),
        ["mist-village-inn-3ff8b0e2"] = new("empire-capital-inn-48f1ee09", new(40, 296), "east"),
        ["empire-capital-inn-48f1ee09"] = new("kamuran-village-inn-29c0e2b1", new(24, 232), "north"),
    };

    /// <summary>保留本项目的原地休息选项。没有恢复需求且不出行时不收费。</summary>
    public static int Rest(Session session, bool travel)
    {
        var party = session.Party ?? throw new InvalidOperationException("队伍不可用");
        if (travel && !Routes.ContainsKey(session.MapId)) throw new InvalidOperationException("这里没有旅店路线");
        if (session.Money < Price) throw new InvalidOperationException("金币不足");
        return session.Transaction(() =>
        {
            var restored = party.RestAll();
            if (restored > 0 || travel) session.SpendMoney(Price);
            return restored;
        });
    }
}
