using Inotia4.Domain;
using Inotia4.Domain.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private AssistSettings? _assists;
    private AssistSettings Assists => _assists ??= new AssistSettings(ReadUserText, WriteUserText);
    private AutoPickup? _autoPickup;

    private AutoPickup? PickupFilter()
    {
        if (Assists.PickupMinRarity is not { } rarity) return null;
        if (_autoPickup?.MinimumRarity != rarity)
            _autoPickup = new AutoPickup(rarity, _loader.Items, _loader.Stats, point => _grid.CanStand(point));
        return _autoPickup;
    }
}
