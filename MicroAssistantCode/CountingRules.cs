namespace MicroAssistant.MicroAssistantCode;

/// <summary>What playing a specific card right now would do to a counting relic.</summary>
public enum CardPlayEffect
{
    /// <summary>The relic does not care about this card.</summary>
    None,

    /// <summary>The play counts toward the relic; show its icon with the current count.</summary>
    Contributes,

    /// <summary>The play would push the relic past its condition; show its icon X-ed out.</summary>
    Breaks,
}

/// <summary>Whether a counting relic belongs above the End Turn button right now.</summary>
public enum EndTurnState
{
    /// <summary>Not turn-scoped, or nothing to say this turn.</summary>
    Hidden,

    /// <summary>Ending the turn now keeps (or brings) the relic's payoff.</summary>
    Active,

    /// <summary>The relic's condition is already lost this turn; show it X-ed out.</summary>
    Broken,
}

/// <summary>
/// The decision logic, on plain numbers so the test project can link this file without
/// loading the game. Counts and thresholds come from the live relic models; see
/// CountingRelicTracker for where each number is read.
/// </summary>
public static class CountingRules
{
    /// <summary>
    /// Pocketwatch draws extra next turn if this turn ends with at most
    /// <paramref name="cardThreshold" /> cards played. Every card play counts, so the
    /// question for a hovered card is whether it is the play that goes over — and
    /// once the payoff is already spent, the card has nothing left to break.
    /// </summary>
    public static CardPlayEffect PocketwatchPlay(int cardsPlayedThisTurn, int cardThreshold) =>
        cardsPlayedThisTurn < cardThreshold ? CardPlayEffect.Contributes :
        cardsPlayedThisTurn == cardThreshold ? CardPlayEffect.Breaks : CardPlayEffect.None;

    public static EndTurnState PocketwatchEndTurn(int cardsPlayedThisTurn, int cardThreshold) =>
        cardsPlayedThisTurn <= cardThreshold ? EndTurnState.Active : EndTurnState.Broken;

    /// <summary>Pendulum ticks on turns, not card plays; no card ever shows it.</summary>
    public static CardPlayEffect PendulumPlay() => CardPlayEffect.None;

    /// <summary>
    /// Pendulum fires at the start of the turn after its counter reaches
    /// <paramref name="turns" /> − 1, so that is the one turn it earns a spot above the
    /// End Turn button. It cannot be broken, only waited for.
    /// </summary>
    public static EndTurnState PendulumEndTurn(int turnsSeen, int turns) =>
        turnsSeen == turns - 1 ? EndTurnState.Active : EndTurnState.Hidden;

    /// <summary>Pen Nib counts attacks, wherever in the turn they land.</summary>
    public static CardPlayEffect PenNibPlay(bool isAttack) =>
        isAttack ? CardPlayEffect.Contributes : CardPlayEffect.None;

    /// <summary>Pen Nib is turn-agnostic: ending the turn neither helps nor hurts it.</summary>
    public static EndTurnState PenNibEndTurn() => EndTurnState.Hidden;

    /// <summary>The next contributing play is the one that triggers the relic.</summary>
    public static bool IsPrimed(int count, int threshold) => count == threshold - 1;

    /// <summary>
    /// Every-Nth tickers (Nunchaku, Kunai, Iron Club, ...): a matching card advances
    /// the count and nothing can break it.
    /// </summary>
    public static CardPlayEffect TickerPlay(bool cardMatches) =>
        cardMatches ? CardPlayEffect.Contributes : CardPlayEffect.None;

    /// <summary>
    /// Galactic Dust pays once per full threshold of Stars spent. One play spends a
    /// card's whole star cost at once, so it can fire from a count that was never
    /// one short, and more than once (an X-star card spending 20).
    /// </summary>
    public static int StarThresholdsCrossed(int count, int spent, int threshold) =>
        spent <= 0 ? 0 : (count + spent) / threshold;

    /// <summary>
    /// Brilliant Scarf: the Nth card each turn is free; once the window is spent for
    /// the turn there is nothing left to say.
    /// </summary>
    public static CardPlayEffect ScarfPlay(int playedThisTurn, int threshold) =>
        playedThisTurn < threshold ? CardPlayEffect.Contributes : CardPlayEffect.None;

    /// <summary>Velvet Choker: a hard cap; the card at the limit is refused outright.</summary>
    public static CardPlayEffect ChokerPlay(int playedThisTurn, int limit) =>
        playedThisTurn >= limit ? CardPlayEffect.Breaks : CardPlayEffect.Contributes;

    /// <summary>
    /// "Don't do X this turn" (Art of War, Ripple Basin): a matching play forfeits
    /// the payoff — but only while there is still a payoff to forfeit. Once this
    /// turn's is gone, the warning is noise.
    /// </summary>
    public static CardPlayEffect AvoidancePlay(bool cardMatches, bool payoffIntact) =>
        cardMatches && payoffIntact ? CardPlayEffect.Breaks : CardPlayEffect.None;

    public static EndTurnState AvoidanceEndTurn(bool conditionIntact) =>
        conditionIntact ? EndTurnState.Active : EndTurnState.Broken;

    /// <summary>
    /// Pael's Tears pays out at the start of next turn if this turn ends with
    /// energy unspent, so the card to warn about is the one that would take the
    /// last of it — cost at or above what is left. An X-cost card always qualifies,
    /// because the game reports the whole remaining pool as its cost. At zero
    /// energy the payoff is already gone and every card would qualify, which is
    /// exactly when the other "don't do X" payoffs fall silent too.
    /// </summary>
    public static CardPlayEffect TearsPlay(int energyCost, int currentEnergy) =>
        AvoidancePlay(energyCost >= currentEnergy, payoffIntact: currentEnergy > 0);

    public static EndTurnState TearsEndTurn(int currentEnergy) =>
        AvoidanceEndTurn(currentEnergy > 0);

    /// <summary>
    /// Pael's Eye: any play breaks it, but it is once per combat and retryable next
    /// turn, so it only speaks while the zero-card turn is still achievable.
    /// </summary>
    public static CardPlayEffect PaelsEyePlay(bool intactAndUnused) =>
        intactAndUnused ? CardPlayEffect.Breaks : CardPlayEffect.None;

    public static EndTurnState PaelsEyeEndTurn(bool intactAndUnused) =>
        intactAndUnused ? EndTurnState.Active : EndTurnState.Hidden;

    /// <summary>
    /// Rainbow Ring: a card contributes only while the trio is unfinished and this
    /// card's type is still missing this turn.
    /// </summary>
    public static CardPlayEffect RainbowPlay(bool typeMissing, bool activatedThisTurn) =>
        !activatedThisTurn && typeMissing ? CardPlayEffect.Contributes : CardPlayEffect.None;

    /// <summary>
    /// Pollinous Core counts turns without wrapping and fires at the hand draw once
    /// past the cycle, so "primed" is at-or-beyond rather than Pendulum's exact hit.
    /// </summary>
    public static EndTurnState PollinousEndTurn(int turnsSeen, int turns) =>
        turnsSeen >= turns - 1 ? EndTurnState.Active : EndTurnState.Hidden;

    /// <summary>Stone Calendar: fires when its damage turn is ended.</summary>
    public static EndTurnState StoneCalendarEndTurn(int turnNumber, int damageTurn) =>
        turnNumber == damageTurn ? EndTurnState.Active : EndTurnState.Hidden;

    /// <summary>
    /// First-match triggers (Music Box each turn; Vambrace, Permafrost, Pael's
    /// Legion per combat or cooldown): the icon while armed. Per-turn sources show a
    /// spent X — the order of plays still matters today; per-combat sources go
    /// quiet instead of X-ing every qualifying card for the rest of the fight.
    /// </summary>
    public static CardPlayEffect FirstMatchPlay(bool cardMatches, bool armed, bool showSpentX) =>
        !cardMatches ? CardPlayEffect.None :
        armed ? CardPlayEffect.Contributes :
        showSpentX ? CardPlayEffect.Breaks : CardPlayEffect.None;

    /// <summary>
    /// Orichalcum: gaining block is the argument against it, but only while it
    /// still has a payoff to lose — with block already up, more block costs
    /// nothing further. The block may be the card's own or a source's (Bone Flute).
    /// The End Turn verdict is simply whether block is zero.
    /// </summary>
    public static CardPlayEffect OrichalcumPlay(bool playGainsBlock, bool payoffIntact) =>
        playGainsBlock && payoffIntact ? CardPlayEffect.Breaks : CardPlayEffect.None;

    /// <param name="blockComing">
    /// The pending-Block preview's card play brings Block of its own, which is up
    /// before Orichalcum checks.
    /// </param>
    public static EndTurnState OrichalcumEndTurn(int currentBlock, bool blockComing = false) =>
        currentBlock == 0 && !blockComing ? EndTurnState.Active : EndTurnState.Broken;

    /// <summary>
    /// What an end-of-turn block source adds to the pending Block: its amount while
    /// its End Turn verdict is Active, nothing once lost — Orichalcum with any Block
    /// already up, Ripple Basin after an attack.
    /// </summary>
    public static int PendingBlockGain(EndTurnState state, int amount) =>
        state == EndTurnState.Active ? Math.Max(0, amount) : 0;

    /// <summary>The hand left at turn end once a card being previewed has been played.</summary>
    public static int HandAfterPlay(int handCount, bool playing) =>
        Math.Max(0, handCount - (playing ? 1 : 0));

    /// <summary>
    /// A card effect that picks one card out of some candidates — chosen or random
    /// alike — touches exactly one while any exist.
    /// </summary>
    public static int OneIfAny(int candidates) => candidates > 0 ? 1 : 0;

    /// <summary>
    /// Allowance powers (Echo Form, Void Form, ...): the first N matching plays each
    /// turn get the benefit; once the allowance is spent a matching card is X-ed —
    /// it no longer receives the effect.
    /// </summary>
    public static CardPlayEffect AllowancePlay(bool cardMatches, int remaining) =>
        !cardMatches ? CardPlayEffect.None :
        remaining > 0 ? CardPlayEffect.Contributes : CardPlayEffect.Breaks;

    /// <summary>
    /// Whether Unmovable counts distinct card plays rather than Block gains: 0.114
    /// changed it to one per play (a card gaining Block twice spends one doubling);
    /// 0.111 counts every gain. Earlier betas keep the older rule.
    /// </summary>
    public static bool UnmovableCountsDistinctPlays(int major, int minor) =>
        major > 0 || minor >= 114;

    /// <summary>
    /// Unmovable's spent allowance from the card plays behind this turn's Block
    /// gains, one entry per gain: each play once, or each gain.
    /// </summary>
    public static int BlockPlaysUsed<TPlay>(IEnumerable<TPlay> playPerGain, bool distinctPlays)
        where TPlay : class =>
        distinctPlays ? playPerGain.Distinct().Count() : playPerGain.Count();

    // Projected values: what a counter will read after the selected card is played.
    // Shown in place of the current count while a card is held for play.

    /// <summary>A wrapped counter after one more tick (Pen Nib at 9 reads 0).</summary>
    public static int NextWrapped(int count, int threshold) => (count + 1) % threshold;

    /// <summary>
    /// Galactic Dust after a play that spends <paramref name="spent" /> Stars: the
    /// remainder toward the next threshold (8 + 3 of 10 reads 1).
    /// </summary>
    public static int NextStars(int count, int spent, int threshold) =>
        (count + Math.Max(0, spent)) % threshold;

    /// <summary>A count-up counter after one more tick.</summary>
    public static int NextUp(int count) => count + 1;

    /// <summary>A countdown after spending one.</summary>
    public static int NextDown(int remaining) => Math.Max(0, remaining - 1);

    /// <summary>A countdown that fires at zero and starts over (Panache).</summary>
    public static int NextCountdownWithReset(int remaining, int resetTo) =>
        remaining <= 1 ? resetTo : remaining - 1;
}
