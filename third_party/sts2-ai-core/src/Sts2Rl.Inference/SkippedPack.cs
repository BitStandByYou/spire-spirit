namespace Sts2Rl.Inference;

/// <summary>
/// A card pack that was closed without taking a card, by the mod or by the player. It is not proposed again until there is a reason: the
/// networks learned to come back to a pack after a potion, a relic or another card, so the network is asked about it once more whenever
/// the reward screen changes, and the pack is proposed again as soon as it would no longer skip.
/// </summary>
public sealed class SkippedPack
{
    private bool? _networkSkips;

    public bool LeaveAlone { get; private set; } = true;

    /// <summary>
    /// The network's answer for the reward screen as it is now. The first answer belongs to the state the pack was closed in: when the
    /// network would not have skipped there, the player decided against it, and the pack stays closed.
    /// </summary>
    public void Answer(bool networkWouldSkip)
    {
        _networkSkips ??= networkWouldSkip;
        LeaveAlone = networkWouldSkip || _networkSkips == false;
    }
}
