using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using SpireHost.Driver;
using SpireHost.Obs.Encoding;

namespace SpireAdvisor.Advisor;

/// <summary>
/// Lets a network trained on solo runs play one seat of a multiplayer run: the other players, their pets and votes are
/// left out of the frame, and moves that need another player or a multiplayer-only card are not offered.
/// Only the mod's own decision objects are touched, never the game.
/// </summary>
public sealed class SoloSeatView : IDisposable
{
    private readonly ObsEncoder _encoder;
    private readonly Decision _d;
    private readonly int _seat;
    private readonly List<MapPoint?>? _mapVotes;
    private readonly List<MapPoint?>? _savedMapVotes;
    private readonly List<int>? _votes, _savedVotes;
    private readonly CombatContext? _combat;

    private SoloSeatView(ObsEncoder encoder, Decision d, Player me)
    {
        _encoder = encoder;
        _d = d;
        _seat = d.ActingSeat;
        _combat = d.Context as CombatContext;
        switch (d.Context)
        {
            case MapContext m:
                _mapVotes = m.SeatVotes;
                _savedMapVotes = new List<MapPoint?>(_mapVotes);
                _mapVotes.Clear();
                break;
            case EventContext e:
                _votes = e.SeatVotes;
                break;
            case TreasureContext t:
                _votes = t.SeatVotes;
                break;
        }
        if (_votes != null)
        {
            _savedVotes = new List<int>(_votes);
            _votes.Clear();
        }
        SwapSeats();
        SetSeat(0);
        encoder.SoloSeat = me;
    }

    /// <summary>Null (nothing to do) in a solo run.</summary>
    public static SoloSeatView? Enter(ObsEncoder encoder, Decision d)
    {
        IReadOnlyList<Player>? players = d.Episode?.Run?.Players;
        return players is { Count: > 1 } && d.ActingSeat >= 0 && d.ActingSeat < players.Count
            ? new SoloSeatView(encoder, d, players[d.ActingSeat])
            : null;
    }

    public void Dispose()
    {
        _encoder.SoloSeat = null;
        SetSeat(_seat);
        SwapSeats();
        if (_savedMapVotes != null)
        {
            _mapVotes!.AddRange(_savedMapVotes);
        }
        if (_savedVotes != null)
        {
            _votes!.AddRange(_savedVotes);
        }
    }

    private void SwapSeats()
    {
        if (_combat != null && _seat > 0 && _seat < _combat.Seats.Count)
        {
            (_combat.Seats[0], _combat.Seats[_seat]) = (_combat.Seats[_seat], _combat.Seats[0]);
        }
    }

    private void SetSeat(int seat)
    {
        _d.ActingSeat = seat;
        for (int i = 0; i < _d.Actions.Count; i++)
        {
            LegalAction a = _d.Actions[i];
            a.Seat = seat;
            _d.Actions[i] = a;
        }
    }

    /// <summary>Takes away what a solo run does not know. A screen that would be left without any move stays as it is.</summary>
    public static void RemoveMultiplayerMoves(Decision d, Player me)
    {
        if (d.Actions.Exists(a => !NeedsOthers(a, me)))
        {
            d.Actions.RemoveAll(a => NeedsOthers(a, me));
        }
    }

    private static bool NeedsOthers(LegalAction a, Player me)
    {
        if (a.Target.Object is Creature c && (c.IsPlayer ? c.Player : c.PetOwner) is { } owner && !ReferenceEquals(owner, me))
        {
            return true;
        }
        return a.Source.Object switch
        {
            MendRestSiteOption => true,
            CardModel card => a.Verb is Verb.PlayCard or Verb.PickOfferCard && IsMultiplayerCard(card),
            MerchantCardEntry { CreationResult.Card: { } sold } => IsMultiplayerCard(sold),
            _ => false,
        };
    }

    private static bool IsMultiplayerCard(CardModel card) => card.MultiplayerConstraint == CardMultiplayerConstraint.MultiplayerOnly;
}
