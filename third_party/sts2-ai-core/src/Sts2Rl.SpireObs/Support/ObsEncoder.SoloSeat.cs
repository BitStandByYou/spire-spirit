using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;

namespace SpireHost.Obs.Encoding;

public sealed partial class ObsEncoder
{
    private readonly Player[] _soloPlayers = new Player[1];
    private readonly List<Creature> _soloAllies = new(4);
    private bool _solo;

    /// <summary>While set, this player's seat is encoded as the only one of the run. Null = the run as it is.</summary>
    public Player? SoloSeat
    {
        get => _solo ? _soloPlayers[0] : null;
        set
        {
            _solo = value != null;
            _soloPlayers[0] = value!;
        }
    }

    private IReadOnlyList<Player> EncPlayers => _solo ? _soloPlayers : _run.Players;

    /// <summary>The player side without the other players and their pets.</summary>
    private List<Creature> EncAllies
    {
        get
        {
            List<Creature> all = _cs!._allies;
            if (!_solo)
            {
                return all;
            }
            _soloAllies.Clear();
            foreach (Creature c in all)
            {
                Player? owner = c.IsPlayer ? c.Player : c.PetOwner;
                if (owner == null || ReferenceEquals(owner, _soloPlayers[0]))
                {
                    _soloAllies.Add(c);
                }
            }
            return _soloAllies;
        }
    }
}
