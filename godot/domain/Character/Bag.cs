using System;
using System.Collections.Generic;
using System.Linq;
using Inotia4.Domain.Content;

namespace Inotia4.Domain.Character;

/// <summary>一次物品用途的结果，界面拿它弹窗与刷新，对应参照原型 <c>ItemResult</c>。</summary>
public sealed class ItemResult
{
    public ItemNotice? Notice { get; set; }

    /// <summary>用途种类，丢弃时是 <c>discard</c>。</summary>
    public required string Kind { get; init; }

    public required string Title { get; init; }

    public string Message { get; set; } = string.Empty;

    public List<ItemReward> Rewards { get; } = [];

    public string? Target { get; init; }

    public string? ClassId { get; set; }

    public string? Skill { get; set; }

    public string? Recipe { get; set; }

    public string? Item { get; init; }
}

/// <summary>
/// 背包：散装物品、格位、穿在身上的装备、伙伴装备、快捷栏与配方本，
/// 逐条照搬参照原型 <c>domain/bag.ts</c> 的 <c>Bag</c>。
///
/// 三套状态必须同步维护：物品实例表、五个分类袋的格位、全部页面的格位。
/// <see cref="VerifyConsistency"/> 是这套手工纪律的唯一机器检查。
/// </summary>
public sealed class Bag
{
    private readonly Dictionary<string, ItemInstance> _instances = [];
    private readonly Dictionary<InventoryPouch, List<string?>> _pouches = CreatePouches();
    private readonly Dictionary<string, Dictionary<string, string>> _companionEquipment = [];
    private readonly Dictionary<string, ShortcutEntry?[]> _shortcuts = [];
    private readonly HashSet<string> _recipeBook = [];
    private readonly Action _changed;
    private readonly BagRules? _rules;
    private List<string?> _all = [];
    private Dictionary<string, string> _worn = [];
    private int _serial;
    private int _countsRevision = -1;
    private Dictionary<string, int>? _countsCache;

    /// <summary>没接内容时的空目录，构造出来的背包只当容器用。</summary>
    private static readonly ItemCatalog EmptyCatalog = new();

    public Bag(Action? changed = null, ItemCatalog? catalog = null, string classId = "", bool seed = false,
        BagRules? rules = null)
    {
        Catalog = catalog ?? EmptyCatalog;
        ClassId = classId;
        _changed = changed ?? (() => { });
        _rules = rules;

        if (!seed) return;

        foreach (var entry in Catalog.StartingInventory) Add(entry.Item, entry.Quantity);
        _all = OrderedIds().Select(id => (string?)id).ToList();

        foreach (var (slot, itemId) in Catalog.StartingEquipmentOf(classId))
        {
            var entry = Create(itemId);
            _worn[slot] = entry.Id;
        }
    }

    public ItemCatalog Catalog { get; }

    public string ClassId { get; }

    /// <summary>每次写入递增。界面与面板用它判断「要不要重算」。</summary>
    public int Revision { get; private set; }

    public IReadOnlyCollection<string> LearnedRecipes => _recipeBook;

    public ItemResult? LastResult { get; private set; }

    private static Dictionary<InventoryPouch, List<string?>> CreatePouches() => new()
    {
        [InventoryPouch.Weapon] = [],
        [InventoryPouch.Armor] = [],
        [InventoryPouch.Consumable] = [],
        [InventoryPouch.Material] = [],
        [InventoryPouch.Quest] = [],
    };

    // ── 状态进出 ───────────────────────────────────────────────────────────

    /// <summary>显式自检：测试用它确认当前背包自洽。</summary>
    public void VerifyConsistency() => VerifyState(CaptureState());

    public BagState CaptureState()
    {
        var state = Snapshot();
        // 出站自检：坏状态不该离开背包，否则要等到下一次恢复检查点才暴露。
        VerifyState(state);
        return state;
    }

    /// <summary>内部回滚路径专用：跳过校验，免得错误处理本身再抛错、把真正的异常盖掉。</summary>
    public void RestoreUnchecked(BagState state) => WriteState(CloneState(state));

    public void RestoreState(BagState state)
    {
        var restored = CloneState(state);
        // 先验克隆体再覆盖：抛错时现有背包原样保留，不会留下改了一半的状态。
        VerifyState(restored);
        WriteState(restored);
    }

    private BagState Snapshot()
    {
        var state = new BagState
        {
            Serial = _serial,
            Worn = new Dictionary<string, string>(_worn),
            Recipes = [.. _recipeBook],
        };

        state.Instances.AddRange(_instances.Values.Select(CloneInstance));
        foreach (var pouch in InventoryViews.Pouches) state.Pouches[PouchKey(pouch)] = [.. _pouches[pouch]];
        state.AllCells.AddRange(_all);
        foreach (var (owner, equipment) in _companionEquipment)
            state.CompanionEquipment.Add(new BagOwnerEquipment(owner, new Dictionary<string, string>(equipment)));
        foreach (var (owner, row) in _shortcuts)
            state.Shortcuts.Add(new BagOwnerShortcuts(owner, [.. row]));

        return state;
    }

    private void WriteState(BagState restored)
    {
        _instances.Clear();
        foreach (var entry in restored.Instances) _instances[entry.Id] = CloneInstance(entry);

        foreach (var pouch in InventoryViews.Pouches)
            _pouches[pouch] = restored.Pouches.TryGetValue(PouchKey(pouch), out var cells) ? [.. cells] : [];

        _all = [.. restored.AllCells];
        _worn = new Dictionary<string, string>(restored.Worn);
        _serial = restored.Serial;

        _companionEquipment.Clear();
        foreach (var owned in restored.CompanionEquipment)
            _companionEquipment[owned.Owner] = new Dictionary<string, string>(owned.Equipment);

        _shortcuts.Clear();
        foreach (var owned in restored.Shortcuts)
            _shortcuts[owned.Owner] = ShortcutLayout.DedupeSkills(owned.Row);

        _recipeBook.Clear();
        foreach (var recipe in restored.Recipes) _recipeBook.Add(recipe);

        LastResult = null;
        // 检查点恢复会让恢复前准备好的穿脱操作失效。
        Revision++;
        _countsCache = null;
    }

    private static BagState CloneState(BagState state)
    {
        var copy = new BagState
        {
            Serial = state.Serial,
            Worn = new Dictionary<string, string>(state.Worn),
            AllCells = [.. state.AllCells],
            Recipes = [.. state.Recipes],
        };
        copy.Instances.AddRange(state.Instances.Select(CloneInstance));
        foreach (var (key, cells) in state.Pouches) copy.Pouches[key] = [.. cells];
        foreach (var owned in state.CompanionEquipment)
            copy.CompanionEquipment.Add(new BagOwnerEquipment(owned.Owner, new Dictionary<string, string>(owned.Equipment)));
        foreach (var owned in state.Shortcuts)
            copy.Shortcuts.Add(new BagOwnerShortcuts(owned.Owner, [.. owned.Row]));
        return copy;
    }

    private static ItemInstance CloneInstance(ItemInstance entry)
    {
        var copy = new ItemInstance
        {
            Id = entry.Id,
            ItemId = entry.ItemId,
            Quantity = entry.Quantity,
            Enhancement = entry.Enhancement,
            Skill = entry.Skill,
            // 原版快照走 structuredClone：数值与词条都是独立一份，改副本不会动到背包。
            Numbers = entry.Numbers?.Clone(),
        };
        copy.Gems.AddRange(entry.Gems);
        return copy;
    }

    private static string PouchKey(InventoryPouch pouch) => pouch switch
    {
        InventoryPouch.Weapon => "weapon",
        InventoryPouch.Armor => "armor",
        InventoryPouch.Consumable => "consumable",
        InventoryPouch.Material => "material",
        _ => "quest",
    };

    /// <summary>
    /// 一份背包状态是否自洽。格位、全部页、装备三处引用必须刚好覆盖实例表，
    /// 不能有重复、悬空或无归属的实例。
    /// </summary>
    public void VerifyState(BagState state)
    {
        var knownItems = Catalog.HasDefinitions;
        if (state.Serial < 0) throw new InvalidOperationException("背包物品序号无效");

        var ids = new HashSet<string>();
        foreach (var entry in state.Instances)
        {
            if (string.IsNullOrEmpty(entry.Id) || !ids.Add(entry.Id) || string.IsNullOrEmpty(entry.ItemId) ||
                (knownItems && !Catalog.Has(entry.ItemId)) || entry.Quantity <= 0)
                throw new InvalidOperationException("背包物品引用或数量无效");

            foreach (var gem in entry.Gems)
                if (knownItems && !Catalog.Has(gem)) throw new InvalidOperationException("背包宝石引用无效");
        }

        var loose = new HashSet<string>();
        foreach (var cells in state.Pouches.Values)
        foreach (var id in cells)
        {
            if (id is null) continue;
            if (!ids.Contains(id) || !loose.Add(id)) throw new InvalidOperationException("背包格位引用无效");
        }

        var all = state.AllCells.Where(id => id is not null).Select(id => id!).ToList();
        if (all.Distinct().Count() != all.Count || all.Any(id => !loose.Contains(id)) || all.Count != loose.Count)
            throw new InvalidOperationException("全部页与分类袋的物品不一致");

        var equipped = new HashSet<string>();
        var equipmentSets = new List<IReadOnlyDictionary<string, string>> { state.Worn };
        equipmentSets.AddRange(state.CompanionEquipment.Select(owned => owned.Equipment));
        foreach (var equipment in equipmentSets)
        foreach (var id in equipment.Values)
        {
            if (string.IsNullOrEmpty(id)) continue;
            if (!ids.Contains(id) || loose.Contains(id) || !equipped.Add(id))
                throw new InvalidOperationException("背包装备引用无效");
        }

        if (ids.Count != loose.Count + equipped.Count) throw new InvalidOperationException("背包存在无归属的物品");

        foreach (var recipe in state.Recipes)
            if (knownItems && !Catalog.Recipes.ContainsKey(recipe))
                throw new InvalidOperationException("背包配方引用不存在");
    }

    // ── 格位 ───────────────────────────────────────────────────────────────

    /// <summary>实例所在袋的格位表。实例不存在时没有袋；穿在身上的实例有袋但不在格里。</summary>
    private List<string?>? CellsOf(string id)
    {
        if (!_instances.TryGetValue(id, out var entry)) return null;
        return _pouches[InventoryViews.PouchFor(Catalog.Items.GetValueOrDefault(entry.ItemId))];
    }

    /// <summary>实例在它自己袋里的格位号；不在背包里（未知实例或穿在身上）返回 -1。</summary>
    private int CellOf(string id) => CellsOf(id)?.IndexOf(id) ?? -1;

    /// <summary>去掉袋尾多余的空格：格数只由最大已用格位决定。</summary>
    private static void Trim(List<string?> cells)
    {
        while (cells.Count > 0 && cells[^1] is null) cells.RemoveAt(cells.Count - 1);
    }

    /// <summary>全部与所属分类分别填第一个空位；没有空位就接到末尾。</summary>
    private void Put(string id)
    {
        var cellsOfItem = CellsOf(id) ?? throw new InvalidOperationException("物品不在背包里");
        foreach (var cells in new[] { _all, cellsOfItem })
        {
            var free = cells.IndexOf(null);
            if (free < 0) cells.Add(id);
            else cells[free] = id;
        }
    }

    /// <summary>物品离开背包时，两套格位都留空，其他物品保持位置。</summary>
    private void ClearCells(string id)
    {
        foreach (var cells in new[] { _all, CellsOf(id) })
        {
            if (cells is null) continue;
            var cell = cells.IndexOf(id);
            if (cell < 0) continue;
            cells[cell] = null;
            Trim(cells);
        }
    }

    /// <summary>五个袋依次拼接的紧凑 id 列表，即背包里所有散装物品的次序。</summary>
    private List<string> OrderedIds() =>
        InventoryViews.Pouches
            .SelectMany(pouch => _pouches[pouch].Where(id => id is not null).Select(id => id!))
            .ToList();

    public List<ItemInstance> Entries =>
        OrderedIds().Select(id => CloneInstance(_instances[id])).ToList();

    public List<ItemInstance?> AllCells =>
        _all.Select(id => id is null ? null : CloneInstance(_instances[id])).ToList();

    /// <summary>五个袋各自的格位视图：下标是该袋自己的格位号，空格是 <c>null</c>。</summary>
    public Dictionary<InventoryPouch, List<ItemInstance?>> PouchCells
    {
        get
        {
            var view = new Dictionary<InventoryPouch, List<ItemInstance?>>();
            foreach (var pouch in InventoryViews.Pouches)
                view[pouch] = _pouches[pouch]
                    .Select(id => id is null ? null : CloneInstance(_instances[id]))
                    .ToList();
            return view;
        }
    }

    // ── 装备 ───────────────────────────────────────────────────────────────

    /// <summary>主角穿着的实例 id，按槽位索引。存档要的就是这一份。</summary>
    public IReadOnlyDictionary<string, string> WornIds => _worn;

    /// <summary>主角穿着的实例本体。面板计算读它。</summary>
    public Dictionary<string, ItemInstance> WornInstances
    {
        get
        {
            var worn = new Dictionary<string, ItemInstance>();
            foreach (var (slot, id) in _worn)
                if (_instances.TryGetValue(id, out var entry)) worn[slot] = entry;
            return worn;
        }
    }

    public Dictionary<string, string> EquipmentFor(string owner = "player") =>
        owner == "player" ? new Dictionary<string, string>(_worn) : new Dictionary<string, string>(
            _companionEquipment.TryGetValue(owner, out var equipment) ? equipment : []);

    public string AddEquipped(string item, string slot, string owner)
    {
        if (!Catalog.Items.TryGetValue(item, out var definition) || definition.Equipment is null)
            throw new InvalidOperationException("初始装备不存在");

        var entry = Create(item);
        var next = EquipmentFor(owner);
        next[slot] = entry.Id;
        if (owner == "player") _worn = next;
        else _companionEquipment[owner] = next;
        Notify();
        return entry.Id;
    }

    public void RemoveOwner(string owner, bool returnEquipment)
    {
        if (owner == "player") throw new InvalidOperationException("主角不能移出队伍");

        _shortcuts.Remove(owner);
        if (!_companionEquipment.TryGetValue(owner, out var equipment))
        {
            Notify();
            return;
        }

        _companionEquipment.Remove(owner);
        foreach (var id in equipment.Values)
        {
            if (string.IsNullOrEmpty(id)) continue;
            if (returnEquipment) Put(id);
            else _instances.Remove(id);
        }

        Notify();
    }

    // ── 快捷栏 ─────────────────────────────────────────────────────────────

    /// <summary>
    /// 该角色的十二格快捷栏。这一行还不存在时用 <paramref name="defaults"/> 铺开并记下来——
    /// 铺开前后的可见内容完全一样，所以这里不通知订阅者。
    /// </summary>
    public ShortcutEntry?[] EnsureShortcuts(string owner, IReadOnlyList<ShortcutEntry?> defaults)
    {
        if (_shortcuts.TryGetValue(owner, out var existing)) return [.. existing];

        var row = defaults.ToArray();
        _shortcuts[owner] = row;
        return [.. row];
    }

    /// <summary>写入整行快捷栏并通知订阅者。</summary>
    public void SetShortcuts(string owner, IReadOnlyList<ShortcutEntry?> row)
    {
        if (row.Count != ShortcutLayout.EntryCount) throw new ArgumentException("快捷栏格数无效");

        _shortcuts[owner] = ShortcutLayout.DedupeSkills(row);
        Notify();
    }

    // ── 计数与增删 ─────────────────────────────────────────────────────────

    /// <summary>
    /// 分类计数按 revision 缓存：背包没变时同一份表直接复用。
    /// 界面会在一次通知里按物品反复读它，重建整张表是 O(n²) 的根。
    /// </summary>
    public IReadOnlyDictionary<string, int> Counts
    {
        get
        {
            if (_countsCache is not null && _countsRevision == Revision) return _countsCache;

            var value = new Dictionary<string, int>();
            foreach (var id in OrderedIds())
            {
                var entry = _instances[id];
                value[entry.ItemId] = value.GetValueOrDefault(entry.ItemId) + entry.Quantity;
            }

            _countsCache = value;
            _countsRevision = Revision;
            return value;
        }
    }

    public int Count(string item) => Counts.GetValueOrDefault(item);

    public ItemInstance? Get(string id) => _instances.TryGetValue(id, out var entry) ? CloneInstance(entry) : null;

    private ItemInstance Create(string item, string? skill = null)
    {
        if (Catalog.Items.TryGetValue(item, out var definition) && definition.IsPickup)
            throw new InvalidOperationException("该物品在地面拾取时生效");

        // 技能书不指名技能时，进背包那一刻就随机附着一条（原版 CreateItem → MakeSkillBook）。
        if (skill is null && definition?.Use?.Kind == ItemUseRules.Learn)
            skill = _rules?.RollLearnSkill();

        var entry = new ItemInstance
        {
            Id = $"owned-{++_serial}",
            ItemId = item,
            Quantity = 1,
            Enhancement = 0,
            Skill = skill,
        };

        _rules?.Initialize(entry);
        _instances[entry.Id] = entry;
        return entry;
    }

    /// <summary>拾取与任务事务调用；变化通知由调用方负责。</summary>
    public void Add(string item, int quantity = 1, string? skill = null)
    {
        if (quantity <= 0) throw new ArgumentException("物品数量必须为正整数");

        var definition = Catalog.Items.GetValueOrDefault(item);
        if (Catalog.HasDefinitions && definition is null) throw new InvalidOperationException("物品定义不存在");
        if (definition?.IsPickup == true) throw new InvalidOperationException("该物品在地面拾取时生效");

        Revision++;
        var stackable = definition?.Stackable ?? true;

        if (stackable && skill is null)
        {
            var existing = OrderedIds()
                .Select(id => _instances[id])
                .FirstOrDefault(entry => entry.ItemId == item && entry.Skill is null);
            if (existing is not null)
            {
                existing.Quantity += quantity;
                return;
            }

            var created = Create(item);
            created.Quantity = quantity;
            Put(created.Id);
            return;
        }

        for (var index = 0; index < quantity; index++) Put(Create(item, skill).Id);
    }

    /// <summary>地面物品的数值在掉落时就定下；捡起来沿用这份结果。</summary>
    public ItemInstance PrepareDrop(string item, DropRoll? drop = null)
    {
        if (!Catalog.Items.ContainsKey(item)) throw new InvalidOperationException("物品定义不存在");

        var entry = new ItemInstance
        {
            Id = $"ground-{++_serial}",
            ItemId = item,
            Quantity = 1,
            Enhancement = 0,
        };

        _rules?.Initialize(entry, drop);
        return CloneInstance(entry);
    }

    public void ReceiveDrop(ItemInstance prepared)
    {
        var definition = Catalog.Items.GetValueOrDefault(prepared.ItemId);
        if (definition is null || definition.IsPickup || prepared.Quantity != 1)
            throw new InvalidOperationException("地面物品无效");

        if (definition.Stackable && prepared.Numbers is null)
        {
            Add(prepared.ItemId);
            return;
        }

        var entry = CloneInstance(prepared);
        var copy = new ItemInstance
        {
            Id = $"owned-{++_serial}",
            ItemId = entry.ItemId,
            Quantity = entry.Quantity,
            Enhancement = entry.Enhancement,
            Skill = entry.Skill,
            Numbers = entry.Numbers?.Clone(),
        };
        copy.Gems.AddRange(entry.Gems);

        _instances[copy.Id] = copy;
        Put(copy.Id);
        Revision++;
    }

    public bool Remove(string item, int quantity)
    {
        if (quantity <= 0 || Count(item) < quantity) return false;

        foreach (var entry in Entries.Where(entry => entry.ItemId == item))
        {
            var used = Math.Min(quantity, entry.Quantity);
            Consume(entry.Id, used);
            quantity -= used;
            if (quantity == 0) break;
        }

        return true;
    }

    private void Consume(string id, int quantity = 1)
    {
        Revision++;
        var entry = _instances[id];
        entry.Quantity -= quantity;

        if (entry.Quantity <= 0)
        {
            ClearCells(id);
            _instances.Remove(id);
        }

        // 库存见底就把快捷栏里的这瓶药水一起撤掉，只清物品格，技能格不动。
        if (Count(entry.ItemId) != 0) return;

        foreach (var row in _shortcuts.Values)
            for (var index = 0; index < row.Length; index += 1)
                if (row[index] is { Kind: ShortcutEntry.ItemKind } slot && slot.Id == entry.ItemId)
                    row[index] = null;
    }

    private void Notify()
    {
        Revision++;
        _changed();
    }

    /// <summary>
    /// 同时整理六个页面：按分类及中文自然名称排序，收拢空位。
    /// 顺序与空位都没变就不通知更新。
    /// </summary>
    public void Organize()
    {
        var ranks = new Dictionary<string, int>();
        var ordered = InventoryViews.Organized(Counts, Catalog.Items);
        for (var index = 0; index < ordered.Count; index += 1) ranks[ordered[index]] = index;

        var changed = false;
        foreach (var target in InventoryViews.SideFilters)
        {
            var cells = target == InventoryViewKind.All ? _all : _pouches[PouchOf(target)];
            var current = cells.Where(id => id is not null).Select(id => id!).ToList();

            // 原版是 Array.prototype.sort 的稳定排序：比较器打平时保持原格位次序。
            // List.Sort 不保证稳定，带上原下标做最后一层平局判定补回同一语义。
            var indexed = current.Select((id, index) => (Id: id, Index: index)).ToList();
            indexed.Sort((left, right) =>
            {
                var leftItem = _instances[left.Id].ItemId;
                var rightItem = _instances[right.Id].ItemId;
                var byPouch = Array.IndexOf(InventoryViews.Pouches,
                                  InventoryViews.PouchFor(Catalog.Items.GetValueOrDefault(leftItem))) -
                              Array.IndexOf(InventoryViews.Pouches,
                                  InventoryViews.PouchFor(Catalog.Items.GetValueOrDefault(rightItem)));
                return byPouch != 0 ? byPouch
                    : ranks[leftItem] != ranks[rightItem] ? ranks[leftItem] - ranks[rightItem]
                    : left.Index - right.Index;
            });
            var sorted = indexed.Select(entry => entry.Id).ToList();

            // 有空格时即使序已排好也要压缩，否则「整理」对空位不起作用。
            if (current.Count == cells.Count && sorted.SequenceEqual(current)) continue;

            if (target == InventoryViewKind.All) _all = [.. sorted];
            else _pouches[PouchOf(target)] = [.. sorted];
            changed = true;
        }

        if (changed) Notify();
    }

    private static InventoryPouch PouchOf(InventoryViewKind view) => view switch
    {
        InventoryViewKind.Weapon => InventoryPouch.Weapon,
        InventoryViewKind.Armor => InventoryPouch.Armor,
        InventoryViewKind.Consumable => InventoryPouch.Consumable,
        InventoryViewKind.Material => InventoryPouch.Material,
        _ => InventoryPouch.Quest,
    };

    /// <summary>
    /// 拖动的唯一落格动作，对应原版 <c>UIEquip_InvenItemControlEventProc</c>：清空来源格 →
    /// 移动 → 目标格原有物品被写回来源格。目标格空着就是「搬进那一格、原格留空」，有物品就是「交换」。
    /// 全部页面的物品可以自由交换；分类页面只接受该分类的物品。
    /// </summary>
    public bool PlaceInCell(string id, InventoryViewKind view, int cell)
    {
        if (!_instances.TryGetValue(id, out var entry)) return false;

        var own = InventoryViews.PouchFor(Catalog.Items.GetValueOrDefault(entry.ItemId));
        if (view != InventoryViewKind.All && InventoryViews.ViewOf(own) != view) return false;

        var cells = view == InventoryViewKind.All ? _all : _pouches[PouchOf(view)];
        var from = cells.IndexOf(id);
        if (from < 0 || cell < 0) return false;
        if (from == cell) return false;

        while (cells.Count <= cell) cells.Add(null);
        var occupant = cells[cell];
        cells[cell] = id;
        cells[from] = occupant;
        Trim(cells);

        Notify();
        return true;
    }

    // ── 穿脱 ───────────────────────────────────────────────────────────────

    public List<string> SlotsFor(string id, string? classId = null)
    {
        var targetClass = classId ?? ClassId;
        if (!_instances.TryGetValue(id, out var entry)) return [];
        if (!Catalog.Items.TryGetValue(entry.ItemId, out var definition)) return [];

        var rule = definition.Equipment;
        if (rule is null || rule.Locked || !rule.Allows(targetClass)) return [];

        var slots = new List<string> { rule.Slot };
        if (rule.DualWield && Array.IndexOf(Catalog.DualWieldClasses, targetClass) >= 0) slots.Add("off-hand");
        if (rule.Slot == "ring") slots.Add("accessory");
        return slots;
    }

    /// <summary>这件物品能装备且当前为空的槽位；没有空位时返回 <c>null</c>。</summary>
    public string? EmptyEquipSlot(string id, string owner = "player", string? classId = null, int? level = null)
    {
        var equipment = EquipmentFor(owner);
        return SlotsFor(id, classId).FirstOrDefault(slot =>
            !equipment.ContainsKey(slot) && PlanEquipStep(id, slot, owner, classId, level).Problem is null);
    }

    /// <summary>这件物品实际可装备的槽位；职业、等级或槽位规则不满足的会被过滤掉。</summary>
    public List<string> EquippableSlots(string id, string owner = "player", string? classId = null, int? level = null) =>
        SlotsFor(id, classId)
            .Where(slot => PlanEquipStep(id, slot, owner, classId, level).Problem is null)
            .ToList();

    /// <summary>
    /// 只读的装备判定：可以装备时返回 <c>null</c>，否则返回不能装备的原因。
    /// 界面用它禁用按钮并显示原因，不复制规则。
    /// </summary>
    public string? EquipProblem(string id, string slot, string owner = "player", string? classId = null, int? level = null) =>
        PlanEquipStep(id, slot, owner, classId, level).Problem;

    private (Dictionary<string, string>? Next, string? Problem) PlanEquipStep(
        string id, string slot, string owner, string? classId, int? level)
    {
        if (!_instances.TryGetValue(id, out var entry) || CellOf(id) < 0 ||
            !SlotsFor(id, classId).Contains(slot))
            return (null, "该物品不能装备在此位置");

        var problem = owner == "player"
            ? _rules?.EquipProblem(entry)
            : level is not null && Catalog.Items.TryGetValue(entry.ItemId, out var definition) &&
              ChaosEquipment.EquipmentLevel(definition.Level, entry) > level
                ? $"需要等级 {ChaosEquipment.EquipmentLevel(definition.Level, entry)}"
                : null;
        if (problem is not null) return (null, problem);

        var rule = Catalog.Get(entry.ItemId).Equipment!;
        var next = EquipmentFor(owner);
        next[slot] = id;

        if (slot == "main-hand" && rule.TwoHanded) next.Remove("off-hand");
        if (slot == "off-hand" && rule.DualWield && !next.ContainsKey("main-hand"))
            return (null, "请先装备一件单手主武器");

        if (slot == "off-hand" && next.TryGetValue("main-hand", out var mainId))
        {
            var main = Catalog.Get(_instances[mainId].ItemId);
            if (main.Equipment?.TwoHanded == true) next.Remove("main-hand");
            if (rule.DualWield && !next.ContainsKey("main-hand")) return (null, "请先装备一件单手主武器");
        }

        return (next, null);
    }

    public Dictionary<string, string> PlanEquip(string id, string slot, string owner = "player",
        string? classId = null, int? level = null)
    {
        var (next, problem) = PlanEquipStep(id, slot, owner, classId, level);
        if (problem is not null) throw new InvalidOperationException(problem);
        return next!;
    }

    public Dictionary<string, string> PlanUnequip(string slot, string owner = "player")
    {
        var current = EquipmentFor(owner);
        if (!current.ContainsKey(slot)) throw new InvalidOperationException("此装备槽为空");

        var next = new Dictionary<string, string>(current);
        next.Remove(slot);

        if (slot == "main-hand" && next.TryGetValue("off-hand", out var offId))
        {
            var off = Catalog.Get(_instances[offId].ItemId);
            if (off.Equipment?.DualWield == true) next.Remove("off-hand");
        }

        return next;
    }

    public void Equip(string id, string slot, string owner = "player", string? classId = null, int? level = null) =>
        CommitEquipment(PlanEquip(id, slot, owner, classId, level), owner);

    public void Unequip(string slot, string owner = "player") => CommitEquipment(PlanUnequip(slot, owner), owner);

    private void CommitEquipment(Dictionary<string, string> next, string owner = "player")
    {
        var oldIds = EquipmentFor(owner).Values.ToHashSet();
        var newIds = next.Values.ToHashSet();

        // 先让新穿上的离开格位、再让换下的回包，换下来的装备就落进新装备腾出的那一格。
        foreach (var id in newIds) ClearCells(id);
        foreach (var id in oldIds)
            if (!newIds.Contains(id)) Put(id);

        if (owner == "player") _worn = next;
        else _companionEquipment[owner] = next;
        Notify();
    }

    // ── 加工 ───────────────────────────────────────────────────────────────

    /// <summary>原版先检查这对物品能否应用，再决定应用或交换；耐久与孔数属于应用结果。</summary>
    public bool CanApply(string sourceId, string targetId)
    {
        if (!_instances.TryGetValue(sourceId, out var source) || CellOf(sourceId) < 0 ||
            !_instances.TryGetValue(targetId, out var target) || sourceId == targetId)
            return false;

        var use = Catalog.Items.GetValueOrDefault(source.ItemId)?.Use;
        var definition = Catalog.Items.GetValueOrDefault(target.ItemId);
        var equipment = definition?.Equipment;
        if (use is null || definition is null || equipment is null) return false;

        return use.Kind switch
        {
            ItemUseRules.Enchant => equipment.Enchantable &&
                                     (use.Target == "weapon") ==
                                     (definition.PriceKind == "weapon" || equipment.Slot == "main-hand"),
            ItemUseRules.Socket => !equipment.Locked,
            ItemUseRules.Purify => target.Numbers?.Chaos is not null,
            _ => false,
        };
    }

    public ItemNotice? ApplicationProblem(string sourceId, string targetId)
    {
        var source = _instances[sourceId];
        var target = _instances[targetId];
        var use = Catalog.Get(source.ItemId).Use!;
        var definition = Catalog.Get(target.ItemId);

        if (use.Kind == ItemUseRules.Enchant)
        {
            // 原版是 `use.maxLevel && definition.level > use.maxLevel`：0 与缺省一样表示不限等级。
            if (use.MaxLevel is { } maxLevel && maxLevel != 0 && definition.Level > maxLevel)
                return ItemNotice.EnchantLevel;
            if (use.RequiresEnhanced && target.Enhancement == 0) return ItemNotice.EnchantFirst;
        }

        if (use.Kind == ItemUseRules.Socket &&
            target.Gems.Count >= (target.Numbers?.Sockets ?? definition.Equipment!.SocketCapacity))
            return ItemNotice.SocketFull;

        return _rules?.TargetProblem(source, target);
    }

    public string? TargetProblem(string sourceId, string targetId)
    {
        if (!CanApply(sourceId, targetId)) return "请选择可应用的装备";

        var problem = ApplicationProblem(sourceId, targetId);
        return problem is null ? null : ItemNoticeText.Of(problem.Value);
    }

    /// <summary>合成在原装备实例上写入混沌属性，保留格位、强化、词条和宝石。</summary>
    public void ApplyChaos(string id, EquipmentChaos chaos, int expectedRevision)
    {
        if (Revision != expectedRevision || !_instances.TryGetValue(id, out var entry) || entry.Numbers is null ||
            CellOf(id) < 0)
            throw new InvalidOperationException("合成装备已变化");

        var definition = Catalog.Get(entry.ItemId);
        if (definition.Equipment is null || definition.PriceKind is not ("weapon" or "armor"))
            throw new InvalidOperationException("合成装备已变化");

        if (chaos.Tier is not (EquipmentChaos.ChaosTier or EquipmentChaos.EpicChaosTier) ||
            chaos.ValuePercent is < 0 or > 200 || Math.Abs(chaos.LevelOffset) > 127)
            throw new InvalidOperationException("混沌数值无效");

        entry.Numbers.Chaos = chaos;
        Notify();
    }

    /// <summary>
    /// 宝石孔生成：在原装备实例上多开一格，其余数值、格位、宝石都不动。
    /// 上限取装备的 <c>socketLimit</c>，与掷骰时判孔数上限是同一个字段。
    /// </summary>
    public void ApplySocket(string id, int expectedRevision)
    {
        if (Revision != expectedRevision || !_instances.TryGetValue(id, out var entry) || entry.Numbers is null ||
            CellOf(id) < 0)
            throw new InvalidOperationException("合成装备已变化");

        var definition = Catalog.Get(entry.ItemId);
        if (definition.Equipment is null || definition.PriceKind is not ("weapon" or "armor") ||
            entry.Numbers.Sockets >= definition.Equipment.SocketCapacity)
            throw new InvalidOperationException("合成装备已变化");

        entry.Numbers.Sockets += 1;
        Notify();
    }

    // ── 使用 ───────────────────────────────────────────────────────────────

    public ItemResult Use(string id, string? target = null, string? skill = null, Func<double>? random = null)
    {
        var roll = random ?? Random.Shared.NextDouble;
        if (!_instances.TryGetValue(id, out var source) || CellOf(id) < 0)
            throw new InvalidOperationException("物品已不在背包中");

        var definition = Catalog.Get(source.ItemId);
        var use = definition.Use ?? throw new InvalidOperationException("此物品不能直接使用");

        // 两类物品在这里拦下，都不消耗：入口在界面层的（回血、招募、复活），
        // 以及用途还没实现的（骰子、符文和多数 consume）。
        if (ItemUseRules.HandlingOf(use.Kind) == UseHandling.Ui)
            throw new InvalidOperationException(ItemUseRules.UseInterfaceOnly);

        var unimplemented = ItemUseRules.UnimplementedItemUse(source.ItemId, definition);
        if (unimplemented is not null) throw new InvalidOperationException(unimplemented);

        if (use.Kind is ItemUseRules.Enchant or ItemUseRules.Socket or ItemUseRules.Purify)
        {
            if (target is null || !CanApply(id, target)) throw new InvalidOperationException("请选择可应用的装备");

            var problem = ApplicationProblem(id, target);
            if (problem is not null) throw new ItemApplicationException(problem.Value);
        }

        var learnedSkill = source.Skill ?? skill;
        // 旧档里造的书可能还没附技能（新代码在进背包时就会掷），用的时候补一条。
        if (use.Kind == ItemUseRules.Learn && learnedSkill is null)
        {
            learnedSkill = _rules?.RollLearnSkill();
            source.Skill = learnedSkill;
        }

        if (use.Kind == ItemUseRules.Learn &&
            (learnedSkill is null || !Catalog.ClassSkillsOf(ClassId).Contains(learnedSkill)))
            throw new InvalidOperationException("请选择本职业的技能");

        var result = new ItemResult
        {
            Kind = use.Kind,
            Title = ItemUseRules.LabelOf(use.Kind),
            Message = $"已使用{definition.Name}",
            Target = target,
            Item = source.ItemId,
        };

        var enchantOutcome = use.Kind == ItemUseRules.Enchant
            ? _rules?.Enchant(source, _instances[target!], roll)
            : null;
        var useMessage = _rules?.ApplyUse(source, target is null ? null : _instances[target], learnedSkill);
        if (useMessage is not null) result.Message = useMessage;

        string Pick(IReadOnlyList<string> choices)
        {
            var value = roll();
            if (choices.Count == 0 || !double.IsFinite(value) || value < 0 || value >= 1)
                throw new InvalidOperationException("随机结果无效");
            return choices[(int)Math.Floor(value * choices.Count)];
        }

        ItemReward PickReward(IReadOnlyList<ItemReward> choices)
        {
            var value = roll();
            if (choices.Count == 0 || !double.IsFinite(value) || value < 0 || value >= 1)
                throw new InvalidOperationException("随机结果无效");
            return choices[(int)Math.Floor(value * choices.Count)];
        }

        switch (use.Kind)
        {
            // consume 与技能点类的结算由上面的 ApplyUse 完成；神灯只消耗物品，开商店是界面的事。
            case ItemUseRules.Consume:
            case ItemUseRules.ResetSkills:
            case ItemUseRules.Merchant:
                break;

            case ItemUseRules.Enchant:
            {
                var entry = _instances[target!];
                if (enchantOutcome is not null)
                {
                    entry.Enhancement = enchantOutcome.Level;
                    result.Message = enchantOutcome.Message;
                    result.Notice = enchantOutcome.Notice;
                }
                else
                {
                    entry.Enhancement++;
                    result.Message = $"{Catalog.Get(entry.ItemId).Name} 强化 +{entry.Enhancement}";
                }

                break;
            }

            case ItemUseRules.Socket:
            {
                var entry = _instances[target!];
                entry.Gems.Add(source.ItemId);
                result.Message = $"{Catalog.Get(entry.ItemId).Name}已镶嵌{definition.Name}";
                break;
            }

            case ItemUseRules.Purify:
            {
                var entry = _instances[target!];
                if (entry.Numbers is not null) entry.Numbers.Chaos = null;
                result.Message = string.Empty;
                break;
            }

            case ItemUseRules.Pack:
                result.Rewards.AddRange(use.Rewards.Select(reward =>
                    new ItemReward { Item = reward.Item, Quantity = reward.Quantity }));
                break;

            case ItemUseRules.Box:
            case ItemUseRules.Unseal:
            {
                var reward = PickReward(use.Rewards);
                result.Rewards.Add(new ItemReward { Item = reward.Item, Quantity = reward.Quantity });
                if (use.Kind == ItemUseRules.Unseal)
                {
                    result.ClassId = use.ClassId;
                    result.Skill = Pick(Catalog.ClassSkillsOf(use.ClassId ?? string.Empty));
                }

                break;
            }

            case ItemUseRules.Recipe:
                result.Recipe = Pick(use.Recipes);
                break;

            case ItemUseRules.Learn:
                result.Skill = learnedSkill;
                break;

            // 上面已按 UseHandling 拒绝，走不到这几行；列出来只为让 switch 保持穷尽。
            case ItemUseRules.RecoverHealth:
            case ItemUseRules.Regenerate:
            case ItemUseRules.Recruit:
            case ItemUseRules.Revive:
                throw new InvalidOperationException(ItemUseRules.UseInterfaceOnly);

            case ItemUseRules.Dungeon:
                throw new InvalidOperationException(ItemUseRules.UseNotImplemented);

            default:
                throw new InvalidOperationException($"未处理的物品用途：{use.Kind}");
        }

        Consume(id);
        foreach (var reward in result.Rewards)
            Add(reward.Item, reward.Quantity,
                use.Kind == ItemUseRules.Unseal ? result.Skill : null);
        if (result.Recipe is not null) _recipeBook.Add(result.Recipe);

        LastResult = result;
        Notify();
        return result;
    }

    public void Discard(string id, int quantity)
    {
        if (!_instances.TryGetValue(id, out var entry) || CellOf(id) < 0 ||
            !Catalog.Get(entry.ItemId).Discardable)
            throw new InvalidOperationException("此物品不能丢弃");

        if (quantity <= 0 || quantity > entry.Quantity) throw new InvalidOperationException("丢弃数量无效");

        Consume(id, quantity);
        Notify();
    }

    /// <summary>商店事务校验通过后，把选中的散装实例扣掉。</summary>
    public void Take(string id, int quantity, bool notify = true)
    {
        if (!_instances.TryGetValue(id, out var entry) || CellOf(id) < 0 || quantity < 1 ||
            quantity > entry.Quantity)
            throw new InvalidOperationException("物品数量已变化");

        Consume(id, quantity);
        if (notify) Notify();
    }

    public Dictionary<string, string> EquipmentItems(IReadOnlyDictionary<string, string>? equipment = null)
    {
        var source = equipment ?? _worn;
        var items = new Dictionary<string, string>();
        foreach (var slot in EquipmentSetSlotNames)
            if (source.TryGetValue(slot, out var id) && _instances.TryGetValue(id, out var entry))
                items[slot] = entry.ItemId;
        return items;
    }

    private static readonly string[] EquipmentSetSlotNames =
        ["head", "hands", "back", "body", "feet", "main-hand", "off-hand", "neck", "ring", "accessory"];
}
