using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace MicroAssistant.MicroAssistantCode;

/// <summary>
/// The mod's Harmony surface: a view per combat UI, created when it readies and
/// disposed when it leaves the tree, plus one transition below that no game event
/// covers. Everything else runs on the game's own events.
/// </summary>
[HarmonyPatch(typeof(NCombatUi))]
internal static class CombatUiPatch
{
    private static readonly Dictionary<NCombatUi, CombatOverlayView> Views = [];

    /// <summary>Resync every live view's hand strip.</summary>
    internal static void SyncViews()
    {
        foreach (var view in Views.Values)
            view.SyncHandStripNow();
    }

    /// <summary>Re-assert a hidden hand digit after the game re-shows it.</summary>
    internal static void ReassertIndexHidden(NHandCardHolder holder)
    {
        foreach (var view in Views.Values)
            view.ReassertIndexHidden(holder);
    }

    /// <summary>Fade the End Turn badges with the button's own slide animation.</summary>
    internal static void SetEndTurnBadgesVisible(bool visible)
    {
        foreach (var view in Views.Values)
            view.SetEndTurnBadgesVisible(visible);
    }

    [HarmonyPostfix]
    [HarmonyPatch(nameof(NCombatUi._Ready))]
    private static void AfterReady(NCombatUi __instance) =>
        Guard.Run("Attaching the counting-relic overlay", () =>
        {
            if (Views.ContainsKey(__instance))
                return;
            var view = new CombatOverlayView(__instance);
            Views.Add(__instance, view);
            view.Attach();
        });

    [HarmonyPrefix]
    [HarmonyPatch(nameof(NCombatUi._ExitTree))]
    private static void BeforeExitTree(NCombatUi __instance) =>
        Guard.Run("Detaching the counting-relic overlay", () =>
        {
            if (Views.Remove(__instance, out var view))
                view.Dispose();
        });
}

/// <summary>
/// The moment a card is taken up for play — mouse drag or controller select, both
/// funnel through this one private method — nothing observable fires: the hover
/// tracker's model does not change and no combat state moves. This postfix is what
/// flips the hand strip and the pending-Block shield into projected values right
/// away. Flipping back on cancel hangs off the play's own Finished signal: the
/// HoverChanged that deselection raises comes before the card is back in hand, and
/// none follows if the card kept its focus. A play that goes through needs nothing;
/// the card leaving the hand moves combat state.
/// </summary>
[HarmonyPatch(typeof(NPlayerHand))]
internal static class CardPlayStartPatch
{
    [HarmonyPostfix]
    [HarmonyPatch("StartCardPlay")]
    private static void AfterStartCardPlay(NPlayerHand __instance)
    {
        Guard.Run("Projecting badges as a card enters play", CombatUiPatch.SyncViews);
        Guard.Run("Watching for the card play's cancel", () =>
        {
            if (__instance.Get("_currentCardPlay").As<GodotObject>() is NCardPlay play &&
                GodotObject.IsInstanceValid(play))
                play.Connect("Finished", Callable.From<bool>(OnCardPlayFinished));
        });
    }

    /// <summary>Deferred, so the cancelled card is back in the hand by then.</summary>
    private static void OnCardPlayFinished(bool success)
    {
        if (!success)
            Callable.From(SyncAfterCancel).CallDeferred();
    }

    private static void SyncAfterCancel() =>
        Guard.Run("Restoring badges after a cancelled card play", CombatUiPatch.SyncViews);
}

/// <summary>
/// The End Turn button tweens itself off-screen between turns; our badge bands
/// rise above its top edge and would peek over the screen bottom while it is
/// parked. These postfixes fade the badges out and in with the button's own
/// animations.
/// </summary>
[HarmonyPatch(typeof(NEndTurnButton))]
internal static class EndTurnAnimPatch
{
    [HarmonyPostfix]
    [HarmonyPatch("AnimOut")]
    private static void AfterAnimOut() =>
        Guard.Run("Fading End Turn badges out", () =>
            CombatUiPatch.SetEndTurnBadgesVisible(false));

    [HarmonyPostfix]
    [HarmonyPatch("AnimIn")]
    private static void AfterAnimIn() =>
        Guard.Run("Fading End Turn badges in", () =>
            CombatUiPatch.SetEndTurnBadgesVisible(true));
}

/// <summary>
/// The game's SetIndexLabel re-shows the hand digit from the player's settings on
/// every layout pass, silently undoing the Replace Card Count hide; this postfix
/// puts the hide back the moment that happens.
/// </summary>
[HarmonyPatch(typeof(NHandCardHolder))]
internal static class HandIndexPatch
{
    [HarmonyPostfix]
    [HarmonyPatch(nameof(NHandCardHolder.SetIndexLabel))]
    private static void AfterSetIndexLabel(NHandCardHolder __instance) =>
        Guard.Run("Re-hiding an absorbed hand digit", () =>
            CombatUiPatch.ReassertIndexHidden(__instance));
}
