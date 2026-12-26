using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Inotia4.Domain.Combat;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private void RecoverResources()
    {
        if (!_recovery.PulseDueAtFrame(_combatClock.Frame)) return;

        var actors = new List<ResourceRecoveryActor>();
        var regeneration = _session.Recovery.ActiveRegeneration;
        var bonusHealth = regeneration?.HealthRecoveryPerPulse ?? 0;
        var bonusMana = regeneration?.ManaRecoveryPerPulse ?? 0;

        foreach (var id in ActivePartySlots())
        {
            actors.Add(new ResourceRecoveryActor(
                id,
                MemberHealth(id) > 0 && !_pendingDefeats.Contains(id),
                MemberLevel(id),
                AttributeOf(id, "healthRecoveryPerPulse") + bonusHealth,
                AttributeOf(id, "manaRecoveryPerPulse") + bonusMana));
        }

        foreach (var enemy in _enemies)
        {
            if (enemy.Dead) continue;
            var id = enemy.CombatId;
            actors.Add(new ResourceRecoveryActor(id, true, enemy.Fighter.Level,
                AttributeOf(id, "healthRecoveryPerPulse"),
                AttributeOf(id, "manaRecoveryPerPulse"),
                Conditions.HasBuff(id, "monster-emergency-recovery")));
        }

        foreach (var pulse in _recovery.AdvanceToFrame(_combatClock.Frame, actors))
        {
            foreach (var amount in pulse.Amounts)
            {
                var isMember = amount.ActorId == PlayerCombatId || _party?.Get(amount.ActorId) is not null;
                if (isMember)
                {
                    RestoreHealth(amount.ActorId, amount.HealthAmount);
                    RestoreMana(amount.ActorId, amount.ManaAmount);
                    continue;
                }

                var enemy = FindEnemy(amount.ActorId);
                if (enemy is null || enemy.Dead) continue;
                // 敌人这条走节点＋名册一起写：名册认生成键，没有键的（剧情换出来的）
                // 只回节点，否则整段恢复会被键判空丢掉。
                RestoreEnemyHealth(enemy, enemy.Health + amount.HealthAmount);
                RestoreMana(amount.ActorId, amount.ManaAmount);
            }

            _threat?.Decay();
        }
    }

    private void RestoreEnemyHealth(EnemyNode enemy, int health)
    {
        enemy.RestoreHealth(health);
        if (enemy.SpawnKey is { Length: > 0 } key)
            _mapRoster?.SetEnemyHealth(key, enemy.Health, enemy.EnemyInfo);
    }

    public int ResourceCapacityOf(string id, string key)
    {
        var (baseHealth, baseMana) = BaseResourceCapacity(id);
        var passives = PassivesOf(id);
        var baseValue = key == "maxHealth" ? baseHealth : baseMana;
        var signature = baseValue + "|" + JsonSerializer.Serialize(passives.Where(modifier => modifier.Attribute == key));
        Conditions.SetResourceCapacityInputs(id, key, signature);

        return Conditions.ReadResourceCapacity(id, key, () =>
        {
            var capacity = Math.Max(0, Conditions.Attribute(id, key, baseValue, passives));

            if (id == PlayerCombatId && _hero is not null)
                _hero.SetCombatResourceCapacity(key, capacity);
            else _party?.Get(id)?.SetCombatResourceCapacity(key, capacity);

            return capacity;
        });
    }

    private (int MaxHealth, int MaxMana) BaseResourceCapacity(string id)
    {
        if (id == PlayerCombatId) return (_panel.MaxHealth, _panel.MaxMana);
        if (_party?.Get(id) is { } member) return (member.Panel.MaxHealth, member.Panel.MaxMana);

        var enemy = FindEnemy(id);
        if (enemy is null) return (0, 0);

        var snapshot = enemy.SpawnKey is { Length: > 0 } key
            ? _mapRoster?.EnemySnapshot(key, enemy.EnemyInfo, _hero?.Level ?? 1)
            : null;
        return snapshot is null
            ? (enemy.Fighter.MaxHealth, enemy.EnemyInfo.Attributes.MaxMana)
            : (snapshot.MaxHealth, snapshot.MaxMana);
    }

    public void RestoreHealth(string id, int amount)
    {
        if (amount <= 0) return;

        if (id == PlayerCombatId)
        {
            var player = _hero?.Player;
            if (player is null) return;
            _hero!.SetHealth(Math.Min(player.Value.MaxHealth, player.Value.Health + amount));
            return;
        }

        if (_party?.Get(id) is { } member)
        {
            if (member.Alive) member.SetHealth(member.Player.Health + amount);
            return;
        }

        var enemy = FindEnemy(id);
        if (enemy is null || enemy.Dead || enemy.SpawnKey is not { Length: > 0 } key) return;
        var snapshot = _mapRoster?.EnemySnapshot(key, enemy.EnemyInfo, _hero?.Level ?? 1);
        if (snapshot is null || snapshot.Health <= 0) return;
        _mapRoster!.SetEnemyHealth(key, Math.Min(snapshot.MaxHealth, snapshot.Health + amount), enemy.EnemyInfo);
    }

    public void RestoreMana(string id, int amount)
    {
        if (amount <= 0) return;

        if (id == PlayerCombatId)
        {
            var player = _hero?.Player;
            if (player is null) return;
            _hero!.SetMana(Math.Min(player.Value.MaxMana, player.Value.Mana + amount));
            return;
        }

        if (_party?.Get(id) is { } member)
        {
            member.SetMana(member.Player.Mana + amount);
            return;
        }

        var enemy = FindEnemy(id);
        if (enemy is null || enemy.Dead || enemy.SpawnKey is not { Length: > 0 } key) return;
        var snapshot = _mapRoster?.EnemySnapshot(key, enemy.EnemyInfo, _hero?.Level ?? 1);
        if (snapshot is null || snapshot.Health <= 0) return;
        _mapRoster!.SetEnemyMana(key, Math.Max(0, Math.Min(snapshot.MaxMana, snapshot.Mana + amount)), enemy.EnemyInfo);
    }

    public bool IsInvincible(string id) => _invincible.Contains(id);

    public void SetInvincible(string id, bool enabled)
    {
        if (enabled) _invincible.Add(id);
        else _invincible.Remove(id);
    }
}
