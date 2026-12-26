using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Inotia4.Domain;
using Inotia4.Domain.Character;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Party;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    /// <summary>
    /// 一次击杀的经验。
    /// 景物怪不发经验；战功判据照抄：
    /// <c>memberOf(casterId) || memberOf(arena[casterId].summonedBy)</c>——
    /// 队伍成员本人，或**它的召唤物**（一层；伙伴不能召唤，实际起作用的是伙伴本人击杀）。
    /// </summary>
    private void GrantDefeatExperience(EnemyNode enemy, string? killerId)
    {
        var earnsExperience = killerId is not null &&
                              (IsPartyMember(killerId) ||
                               (FindEnemy(killerId)?.SummonedBy is { Length: > 0 } owner && IsPartyMember(owner)));
        if (!earnsExperience || _party is null) return;
        if (Drops.BreakableKindOf(enemy.EnemyInfo.Id) is not null) return;

        var heroLevel = _hero?.Level ?? 1;
        var placed = enemy.SpawnKey is { Length: > 0 } key
            ? _mapRoster?.EnemySnapshot(key, enemy.EnemyInfo, heroLevel)
            : null;
        var stats = EnemyStatsCalculator.Calculate(enemy.EnemyInfo, new EnemyStatsOptions(
            Level: placed?.Stats.Level,
            Elite: placed?.Stats.Elite,
            PartySize: Math.Max(1, _party.LivingIds.Count),
            PlayerLevel: heroLevel));

        var reward = stats.Experience;
        if (reward <= 0) return;

        var levelsBefore = ActivePartySlots().ToDictionary(id => id, MemberLevel);

        var before = _hero?.Level ?? heroLevel;
        var bonus = _party.ActiveIds.Select(id => AttributeOf(id, "battleExperienceBonusPercent"))
            .FirstOrDefault(value => value > 0);
        reward = _party.AddExperience(reward, bonus);

        foreach (var id in ActivePartySlots())
        {
            if (!levelsBefore.TryGetValue(id, out var previous) || MemberLevel(id) <= previous) continue;
            if (ActorNodeOf(id) is { } node && node.Visible) _outcomes?.LevelUp(node);
            _audio?.PlayerLevelUp();
        }

        var after = _hero?.Level ?? before;
        if (after == before)
        {
            GD.Print($"[exp] +{reward}（{enemy.EnemyInfo.Name}），共 {_hero?.Player.Experience ?? 0}");
            return;
        }

        RefreshCharacterFromBag();
        SetPlayerHealth(PlayerMaxHealth);
        GD.Print($"[exp] +{reward}（{enemy.EnemyInfo.Name}）→ 升到 {after} 级，" +
                 $"血 {PlayerMaxHealth}，攻 {_panel.PhysicalAttack}");
    }

    private void SettleDefeatDrops(EnemyNode enemy)
    {
        var enemyId = enemy.EnemyInfo.Id;
        var position = new Vec2(enemy.Position.X, enemy.Position.Y);
        var heroLevel = _hero?.Level ?? 1;
        var breakable = Drops.BreakableKindOf(enemyId);

        if (breakable is not null)
        {
            var lootLevel = _map.LootLevel > 0 ? _map.LootLevel : heroLevel;
            var rolled = Drops.RollBreakableLoot(_loader.Drops, _loader.Stats, breakable, lootLevel, heroLevel,
                modifiers: GroupDropModifiers());
            SpawnLootOnMap(_map.Id, position.X, position.Y, rolled.Rewards);

            if (rolled.Enemies.Count > 0)
            {
                _session.Chests.SpawnBreakableEnemies(_map.Id, enemy.Name, rolled.Enemies, position);
                SyncMapEnemies("景物怪");
            }

            return;
        }

        if (_loader.Drops.Enemies?.GetValueOrDefault(enemyId) is { } rule && rule.NoNormalDrops != true)
        {
            var chapterLevel = _map.LootLevel > 0 ? _map.LootLevel : rule.Level;
            var pity = _loader.Drops.Pity;
            var firstBoss = rule.Threat == "boss" && _session.LootPity.TakeBossFirstDefeat(enemyId);
            var owners = _party?.LivingIds ?? ["player"];
            int[] offsets = [0, 5, -5];
            for (var index = 0; index < owners.Count; index += 1)
            {
                var ownerId = owners[index];
                var member = ownerId == "player" ? null : _party?.Get(ownerId);
                var memberLevel = member?.Level ?? heroLevel;
                var withinWindow = pity is null || rule.Level >= memberLevel - pity.LevelWindow;
                var (guaranteeBonus, minRarity) = Drops.FirstBossGuarantee(pity, firstBoss);
                var equipmentBonus = guaranteeBonus != 0 || pity is null
                    ? guaranteeBonus
                    : _session.LootPity.EquipmentBonus(ownerId, pity);
                var uniqueBonus = pity is null ? 0 : _session.LootPity.RareBonus(ownerId, pity);
                var rolled = Drops.RollEnemyLoot(_loader.Drops, _loader.Stats, enemyId, memberLevel,
                    chapterLevel, modifiers: GroupDropModifiers(),
                    options: new Drops.EnemyLootOptions(
                        EquipmentBonus: equipmentBonus, UniqueBonus: uniqueBonus,
                        MinRarity: minRarity));
                var bestRarity = 0;
                foreach (var reward in rolled.Rewards)
                    if (reward is Drops.DropReward.ItemDrop { Roll: { } roll })
                        bestRarity = Math.Max(bestRarity, roll.Rarity);
                _session.LootPity.RecordEnemy(ownerId,
                    rolled.Rewards.OfType<Drops.DropReward.ItemDrop>().Any(reward => reward.Roll is not null),
                    bestRarity, withinWindow);
                var offset = offsets[index % offsets.Length];
                SpawnLootOnMap(_map.Id, position.X + offset, position.Y, rolled.Rewards);
            }
        }

        SpawnLootOnMap(_map.Id, position.X, position.Y,
            Drops.RollQuestDrops(_loader.Drops, enemyId, _session.QuestDropRequirements()));
    }

    private Drops.DropModifiers? GroupDropModifiers()
    {
        var group = _party?.GroupModifiers();
        if (group is null) return null;
        return new Drops.DropModifiers(
            EquipmentDrop: group.GetValueOrDefault("equipment-drop"),
            ScrollDrop: group.GetValueOrDefault("scroll-drop"),
            MaterialDrop: group.GetValueOrDefault("material-drop"),
            ChestQuality: group.GetValueOrDefault("chest-quality"));
    }

    private void SpawnLoot(float x, float y, IReadOnlyList<Drops.DropReward> rewards) =>
        SpawnLootOnMap(_map.Id, x, y, rewards);

    private void SpawnLootOnMap(string mapId, float x, float y, IReadOnlyList<Drops.DropReward> rewards)
    {
        if (rewards.Count == 0) return;
        var landing = LootLanding(new Vec2(x, y));
        var prepared = new List<Drops.DropReward>();
        foreach (var reward in rewards)
            prepared.Add(reward is Drops.DropReward.ItemDrop { Instance: null } item &&
                         _loader.Items.Items.GetValueOrDefault(item.Item)?.Stackable != true
                ? item with
                {
                    Instance = _bag.PrepareDrop(item.Item,
                        item.Roll is null
                            ? null
                            : new Inotia4.Domain.Character.DropRoll(item.Roll.Sockets, item.Roll)),
                }
                : reward);
        _session.GroundLoot.Add(mapId, landing.X, landing.Y, prepared,
            nowMs: (long)Time.GetTicksMsec());
        SyncGroundLoot();
    }

    private Vec2 LootLanding(Vec2 point)
    {
        if (_grid.CanStandOnTerrain(point.X, point.Y)) return point;
        for (var radius = 8; radius <= 64; radius += 8)
        {
            for (var dx = -radius; dx <= radius; dx += 8)
            for (var dy = -radius; dy <= radius; dy += 8)
            {
                if (Math.Abs(dx) != radius && Math.Abs(dy) != radius) continue;
                var candidate = new Vec2(point.X + dx, point.Y + dy);
                if (_grid.CanStandOnTerrain(candidate.X, candidate.Y)) return candidate;
            }
        }

        return point;
    }

    /// <summary>
    /// 拾取一枚魔力宝石：按收集者的魔力上限给全队回蓝。
    /// 操控者倒下的那一帧仍可能走到宝石上，所以收集者按「操控者 → 上阵顺序」取第一个活人；
    /// 全灭时返回 <c>false</c>，宝石留在原地。
    /// </summary>
    public bool CollectMana(ManaPickupDefinition pickup)
    {
        var members = new List<ManaMember>();
        if (_hero is { } hero) members.Add(new HeroManaMember(hero));
        foreach (var id in _party?.ActiveIds ?? [])
        {
            if (id == PlayerCombatId) continue;
            if (_party!.Get(id) is { } companion) members.Add(new CompanionManaMember(id, companion));
        }

        var order = new List<string> { _party?.ControlledId ?? PlayerCombatId };
        if (_party is not null)
            foreach (var id in _party.ActiveIds)
                if (!order.Contains(id)) order.Add(id);

        string? collectorId = null;
        foreach (var id in order)
        {
            var health = id == PlayerCombatId ? _playerHealth : _party?.Get(id)?.Player.Health ?? 0;
            if (health <= 0) continue;
            collectorId = id;
            break;
        }

        if (collectorId is null) return false;
        var result = ManaGems.RecoverManaPickup(pickup, members, collectorId);
        if (result is null) return false;

        foreach (var memberId in result.Effects)
            if (ActorNodeOf(memberId) is { } restored) _outcomes?.Recover(restored);

        _audio?.Ui("heal");
        return true;
    }

    private sealed class HeroManaMember(BattleCharacter hero) : ManaMember
    {
        public string Id => PlayerCombatId;

        public int Health => hero.Player.Health;

        public int Mana => hero.Player.Mana;

        public int MaxMana => hero.Player.MaxMana;

        public void SetMana(int value) => hero.SetMana(value);
    }

    private sealed class CompanionManaMember(string id, CompanionMember member) : ManaMember
    {
        public string Id => id;

        public int Health => member.Player.Health;

        public int Mana => member.Player.Mana;

        public int MaxMana => member.Player.MaxMana;

        public void SetMana(int value) => member.SetMana(value);
    }

    private bool ReceiveGroundReward(Drops.DropReward reward)
    {
        switch (reward)
        {
            case Drops.DropReward.MoneyDrop money:
                _session.GainMoney(money.Amount);
                return true;
            case Drops.DropReward.ItemDrop item:
            {
                var definition = _loader.Items.Items.GetValueOrDefault(item.Item);
                if (definition is null) return false;
                if (definition.IsPickup)
                    return definition.Pickup.AsManaPickup() is { } pickup && CollectMana(pickup);
                if (item.Instance is not null)
                {
                    _bag.ReceiveDrop(item.Instance);
                    return true;
                }

                _bag.Add(item.Item, 1);
                return true;
            }
            default:
                return false;
        }
    }

    private void CollectGroundLoot()
    {
        var picked = _session.GroundLoot.CollectNearby(_map.Id, ControlPosition.X, ControlPosition.Y,
            ReceiveGroundReward,
            drop =>
            {
                if (!_lootMissedSeen.Add(drop.Id)) return;
                RecordMissed(drop.Reward);
                _lootHudUntilMs = Time.GetTicksMsec() + 5000;
            }, PickupFilter());
        if (picked.Count == 0) return;

        if (picked.Any(drop => drop.Reward is Drops.DropReward.ItemDrop item &&
                               _loader.Items.Items.GetValueOrDefault(item.Item)?.Pickup is not null))
            _audio?.Ui("loot");

        _session.QuestItems.Collected(picked.Select(drop => drop.Id).ToList(), _combatClock.Frame);
        foreach (var drop in picked)
        {
            switch (drop.Reward)
            {
                case Drops.DropReward.MoneyDrop money:
                    _lootMoney += money.Amount;
                    break;
                case Drops.DropReward.ItemDrop item:
                {
                    var name = _loader.Items.Items.GetValueOrDefault(item.Item)?.Name ?? item.Item;
                    _lootTally[name] = _lootTally.GetValueOrDefault(name) +
                                       Math.Max(1, item.Instance?.Quantity ?? 1);
                    break;
                }
            }

        }

        _lootHudUntilMs = Time.GetTicksMsec() + 5000;

        var rewards = new List<Drops.DropReward>();
        foreach (var drop in picked)
            if (drop.Reward is Drops.DropReward.MoneyDrop ||
                (drop.Reward is Drops.DropReward.ItemDrop pickedItem &&
                 _loader.Items.Items.GetValueOrDefault(pickedItem.Item)?.Pickup is null))
                rewards.Add(drop.Reward);
        if (rewards.Count > 0) _pickupMessages.Enqueue(rewards, ControlledId);
    }

    private void ExpireLootWindow()
    {
        if ((_lootTally.Count == 0 && _lootMoney == 0 && _lootMissed.Count == 0) ||
            Time.GetTicksMsec() <= _lootHudUntilMs) return;

        _lootTally.Clear();
        _lootMoney = 0;
        _lootMissed.Clear();
        _lootMissedSeen.Clear();
    }

    private string LootHud()
    {
        ExpireLootWindow();
        if (_lootTally.Count == 0 && _lootMoney == 0) return string.Empty;

        var parts = new List<string>();
        foreach (var (name, count) in _lootTally)
            parts.Add(count > 1 ? $"{name} ×{count}" : name);
        if (_lootMoney > 0) parts.Add($"+{_lootMoney} 金币");
        return "拾取  " + string.Join("　", parts);
    }

    private string LootMissedHud()
    {
        ExpireLootWindow();
        if (_lootMissed.Count == 0) return string.Empty;

        var groups = new List<string>();
        foreach (var group in _lootMissed.GroupBy(pair => pair.Key.Split('|', 2)[0]))
        {
            var items = group.Select(pair =>
            {
                var name = pair.Key.Split('|', 2)[1];
                return pair.Value > 1 ? $"{name} ×{pair.Value}" : name;
            });
            groups.Add(group.Key + "　" + string.Join("　", items));
        }

        return string.Join("　／　", groups);
    }

    private void RecordMissed(Drops.DropReward reward)
    {
        if (reward is not Drops.DropReward.ItemDrop item) return;

        var definition = _loader.Items.Items.GetValueOrDefault(item.Item);
        var reason = definition is null ? "无法拾取"
            : definition.IsPickup ? "魔力已满"
            : "背包已满";
        var name = definition?.Name ?? item.Item;
        var key = reason + "|" + name;
        _lootMissed[key] = _lootMissed.GetValueOrDefault(key) + Math.Max(1, item.Instance?.Quantity ?? 1);
    }

    private void SyncGroundLoot()
    {
        if (_session.GroundLoot.Revision == _groundLootRevision) return;
        _groundLootRevision = _session.GroundLoot.Revision;
        _groundLootView.Sync(_session.GroundLoot.ForMap(_map.Id));
    }

    public void SpawnStoryDrop(string mapId, float x, float y, string item) =>
        SpawnLootOnMap(mapId, x, y, [new Drops.DropReward.ItemDrop(item)]);
}
