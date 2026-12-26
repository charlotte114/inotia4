using Inotia4.Domain;
using Inotia4.Domain.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private AssistSettings? _assists;
    private AssistSettings Assists => _assists ??= new AssistSettings(ReadUserText, WriteUserText);
    private AutoPickup? _autoPickup;
    private readonly AutoPotion _autoPotion = new();

    private AutoPickup? PickupFilter()
    {
        if (Assists.PickupMinRarity is not { } rarity) return null;
        if (_autoPickup?.MinimumRarity != rarity)
            _autoPickup = new AutoPickup(rarity, _loader.Items, _loader.Stats, point => _grid.CanStand(point));
        return _autoPickup;
    }

    private void TryAutoPotion()
    {
        var threshold = Assists.PotionPercent;
        if (threshold == 0 || _session.Recovery.Cooldown().Cooling || !CanControl()) return;
        var user = ControlledId;
        var vitals = user == PlayerCombatId ? _hero?.Player : _party?.Get(user)?.Player;
        if (vitals is not { } player || _pendingDefeats.Contains(user)) return;
        var entryId = _autoPotion.Choose(_bag, player.Health, player.MaxHealth, threshold);
        if (entryId is not null && !Conditions.HasState(user, "sleep")) UseRecoveryItem(entryId, user);
    }
}
