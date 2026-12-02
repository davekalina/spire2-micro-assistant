using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.addons.mega_text;

namespace MicroAssistant.MicroAssistantCode;

/// <summary>
/// The badge surfaces of one combat: strips over hand cards, the End Turn display,
/// and the top-center panel — with placement and multiplicity steered live by the
/// ViewOptions switches. Created when the combat UI readies, disposed when it
/// leaves.
///
/// Everything is event-driven off the same signals the native UI repaints on —
/// relic DisplayAmountChanged/StatusChanged for counts, HoveredModelTracker for the
/// focused card (which both mouse hover and controller focus feed), modal-surface
/// signals for visibility, CombatManager for lifecycle, and the coalesced
/// CombatStateChanged as the catch-all. No polling, no per-frame work.
/// </summary>
internal sealed class CombatOverlayView : IDisposable
{
    // Hand strip bands, in holder-local space (origin = card center, card spans
    // y -211..211, the native %HandIndex hotkey digit occupies y -288..-224):
    // - Default: bottom edge fixed just above the digit, backing grows upward.
    // - CardOverlay: centered on Hypergeo's proven on-art band (center y -88).
    // - ReplaceCardCount: dropped onto the digit's own spot — the band's bottom
    //   matches the digit's so nothing peeks out — which the strip absorbs as a
    //   "N. " prefix while the digit itself is hidden. Only while the game's own
    //   "Show Hand Card Count" is on; with it off there is no digit to absorb.
    // Bands scale with the badge scale (Big & Bold): the fixed edge stays put and
    // the band grows away from the card. Only the icon row scales — the tooltip
    // backing's content insets are fixed — so the band is row + insets, not a
    // flat multiple (which left the panel one-third empty at double size).
    private const float BadgeRowHeight = 40f;
    private const float BackingInsets = 44f;
    private const float HandStripBottom = -264f;
    private const float OverlayCenter = -88f;
    private const float ReplaceCountBottom = -224f;
    // Wide enough that a many-badge panel still has free space to center in; an
    // HBox only centers within free space, and a panel wider than the band used
    // to pin left and read as off-center.
    private const float HandStripHalfWidth = 400f;

    // The End Turn button root is 220x90; this band hugs its top edge (the
    // multiplayer vote row at y -15..15 only exists in co-op, and drawing over it
    // was accepted in exchange for proximity). The replacement face is the
    // ReplaceEndTurn variant: the native Visuals hide entirely and a taller backed
    // face spans the badge row plus the End Turn text over the same click region.
    // Wide band, same center as the button (108.5), so a long badge row centers
    // instead of pinning left.
    private const float EndTurnStripLeft = -141f;
    private const float EndTurnStripRight = 358f;
    private const float EndTurnStripTop = -46f;
    private const float EndTurnStripBottom = -6f;
    // Wider than the button (same center, 110) and as short as its content: badge
    // rows of at most four wrap, every interactive cell stays above the button's
    // click region (y < 0), and only the mouse-ignoring label dips onto the art.
    private const float FaceLeft = -70f;
    private const float FaceRight = 290f;
    private const float FaceLabelDip = 46f;
    private const int FaceBadgesPerRow = 4;
    private const float FaceRowHeight = 46f;
    private const float FaceLabelHeight = 36f;

    // While a card is held for play, the targeting arrow (GlobalUi, z of its source
    // control + 1) would draw over the strip. This absolute z outranks it, and is
    // applied only in that state so the strip can never punch through the overlay
    // screens during normal hover.
    private const int InPlayZ = 50;

    // The top-center panel sits at 20% down the screen ("80% of the way up"); its
    // band height is computed from the badge scale on every refresh, like the
    // hand strips, so the backing hugs the icons at either size.
    private const float TopPanelAnchorY = 0.2f;
    private const float PanelGap = 6f;

    // The setup bar hangs this far right of and below the relic bar's last row:
    // the design's (16, 154) under a one-row bar at (12, 82) with 68px rows. The
    // fallback is that same spot, for when there is no relic bar to measure.
    private static readonly Vector2 SetupUnderRelicBarGap = new(4f, 4f);
    private static readonly Vector2 SetupFallbackCorner = new(16f, 154f);

    // The pending-Block shield copies the native %BlockContainer (60x60, block.png,
    // a 24pt Kreon label inset 10/-5/-9/11) and sits just left of it, overlapping
    // by a sliver so the pair reads as one cluster. Translucent, with its count in
    // the design system's Block blue, as the card readout prints Block values.
    private const string BlockTexturePath = "res://images/ui/combat/block.png";
    private const string BlockFontPath = "res://themes/kreon_bold_glyph_space_one.tres";
    private static readonly Vector2 PendingBlockSize = new(60f, 60f);
    private const float PendingBlockOverlap = 6f;
    private static readonly Color PendingBlockIconModulate = new(1f, 1f, 1f, 0.6f);
    private static readonly Color BlockLabelOutline = new(0.042f, 0.3318f, 0.42f);
    private static readonly Color PendingBlockCount = new("8CD9EC");

    private readonly NCombatUi _ui;
    private readonly List<RelicModel> _subscribedRelics = [];
    private readonly Dictionary<NHandCardHolder, HBoxContainer> _handStrips = [];
    private readonly Dictionary<NHandCardHolder, Label> _hiddenIndexLabels = [];
    private bool _replacingCardCount = ReplacesCardCount();
    private readonly OptionsPanel _options = new();
    private HBoxContainer? _endTurnStrip;
    private HBoxContainer? _endTurnExtension;
    private HBoxContainer? _topPanel;
    private HBoxContainer? _setupPanel;
    private MegaLabel? _faceLabel;
    private Control? _pendingBlock;
    private MegaLabel? _pendingBlockLabel;
    private Player? _player;

    // Held rather than re-resolved: both resolve through NRun.Instance, which is
    // already gone by the time this view is disposed on the way out of a run.
    private NMapScreen? _mapScreen;
    private NCapstoneContainer? _capstones;
    private NOverlayStack? _overlays;
    private NPlayerHand? _hand;
    private NRelicInventory? _relicInventory;

    /// <summary>Whether the setup bar is currently taking room above the top panel.</summary>
    private bool _setupVisible;

    /// <summary>The setup bar's bottom edge in the combat UI's space, as last placed.</summary>
    private float _setupBottom;

    public CombatOverlayView(NCombatUi ui) => _ui = ui;

    public void Attach()
    {
        _endTurnStrip = BadgeStrip.CreateContainer("MicroAssistantEndTurnStrip");
        // As a child of the button it inherits the show/hide tweens, including the
        // slide out on enemy turns. The hover animation moves only the button's
        // Visuals child, so the strip does not jitter with it.
        _ui.EndTurnButton.AddChild(_endTurnStrip);

        _endTurnExtension = BadgeStrip.CreateContainer("MicroAssistantEndTurnFace");
        _endTurnExtension.OffsetLeft = FaceLeft;
        _endTurnExtension.OffsetRight = FaceRight;
        _ui.EndTurnButton.AddChild(_endTurnExtension);
        // Mirror the native label highlight: the button still takes the hover (all
        // face parts over its rect ignore the mouse), we just repaint our text.
        _ui.EndTurnButton.MouseEntered += OnEndTurnHoverStart;
        _ui.EndTurnButton.MouseExited += OnEndTurnHoverEnd;

        // Full-width so its centered content needs no measuring; only visible while
        // a card is focused or in play, which is also why its absolute z (over the
        // targeting arrow) is safe to leave on permanently.
        _topPanel = BadgeStrip.CreatePanel("MicroAssistantTopPanel");
        _topPanel.AnchorLeft = 0f;
        _topPanel.AnchorRight = 1f;
        _topPanel.AnchorTop = TopPanelAnchorY;
        _topPanel.AnchorBottom = TopPanelAnchorY;
        _topPanel.ZAsRelative = false;
        _topPanel.ZIndex = InPlayZ;
        _ui.AddChild(_topPanel);

        // The setup bar shares the top panel's home and takes the upper slot; the
        // card panel drops below it when both are up.
        _setupPanel = BadgeStrip.CreatePanel("MicroAssistantSetupPanel");
        _setupPanel.AnchorLeft = 0f;
        _setupPanel.AnchorRight = 1f;
        _setupPanel.AnchorTop = TopPanelAnchorY;
        _setupPanel.AnchorBottom = TopPanelAnchorY;
        _setupPanel.ZAsRelative = false;
        _setupPanel.ZIndex = InPlayZ;
        _ui.AddChild(_setupPanel);

        Guard.Run("Attaching the view options panel", () =>
        {
            if (NRun.Instance != null)
                _options.Attach(NRun.Instance.GlobalUi, StatusLine);
        });

        // Opening a covering screen or entering an in-hand selection moves nothing
        // in CombatManager, so those native surfaces report themselves directly.
        Guard.Run("Watching for modal surfaces over combat", () =>
        {
            _mapScreen = NMapScreen.Instance;
            _capstones = NCapstoneContainer.Instance;
            _overlays = NOverlayStack.Instance;
            _hand = _ui.Hand;
            if (_mapScreen != null)
            {
                _mapScreen.Opened += OnModalSurfaceChanged;
                _mapScreen.Closed += OnModalSurfaceChanged;
            }
            if (_capstones != null)
                _capstones.Changed += OnModalSurfaceChanged;
            if (_overlays != null)
                _overlays.Changed += OnModalSurfaceChanged;
            if (_hand != null)
                _hand.ModeChanged += OnModalSurfaceChanged;
        });

        // The top-left setup bar follows the relic bar. Its container re-sorts
        // whenever a relic joins or leaves or the screen resizes, and its line
        // count is only settled once that sort has run.
        Guard.Run("Following the relic bar's layout", () =>
        {
            _relicInventory = NRun.Instance?.GlobalUi?.RelicInventory;
            if (_relicInventory != null)
                _relicInventory.SortChildren += OnRelicBarLaidOut;
        });

        CombatManager.Instance.CombatBegan += OnCombatBegan;
        CombatManager.Instance.CombatEnded += OnCombatEnded;
        CombatManager.Instance.TurnStarted += OnTurnChanged;
        CombatManager.Instance.TurnEnded += OnTurnChanged;
        RunManager.Instance.HoveredModelTracker.HoverChanged += OnHoverChanged;
        // Powers have no per-instance events worth wiring; the tracker's coalesced
        // once-per-frame signal covers power changes, history ticks, and anything
        // else the specific subscriptions above miss.
        CombatManager.Instance.StateTracker.CombatStateChanged += OnCombatStateChanged;
        ViewOptions.Changed += OnOptionsChanged;

        // The combat usually begins after the UI readies, but bind now in case this
        // view arrives mid-combat.
        if (CombatManager.Instance.IsInProgress)
            BindPlayer(CombatManager.Instance.DebugOnlyGetState());
    }

    public void Dispose()
    {
        CombatManager.Instance.CombatBegan -= OnCombatBegan;
        CombatManager.Instance.CombatEnded -= OnCombatEnded;
        CombatManager.Instance.TurnStarted -= OnTurnChanged;
        CombatManager.Instance.TurnEnded -= OnTurnChanged;
        RunManager.Instance.HoveredModelTracker.HoverChanged -= OnHoverChanged;
        CombatManager.Instance.StateTracker.CombatStateChanged -= OnCombatStateChanged;
        ViewOptions.Changed -= OnOptionsChanged;
        if (_mapScreen != null && GodotObject.IsInstanceValid(_mapScreen))
        {
            _mapScreen.Opened -= OnModalSurfaceChanged;
            _mapScreen.Closed -= OnModalSurfaceChanged;
        }
        if (_capstones != null && GodotObject.IsInstanceValid(_capstones))
            _capstones.Changed -= OnModalSurfaceChanged;
        if (_overlays != null && GodotObject.IsInstanceValid(_overlays))
            _overlays.Changed -= OnModalSurfaceChanged;
        if (_hand != null && GodotObject.IsInstanceValid(_hand))
            _hand.ModeChanged -= OnModalSurfaceChanged;
        if (_relicInventory != null && GodotObject.IsInstanceValid(_relicInventory))
            _relicInventory.SortChildren -= OnRelicBarLaidOut;
        _mapScreen = null;
        _capstones = null;
        _overlays = null;
        _hand = null;
        _relicInventory = null;
        UnbindPlayer();
        RestoreIndexLabels();
        foreach (var strip in _handStrips.Values)
            if (GodotObject.IsInstanceValid(strip))
                strip.QueueFree();
        _handStrips.Clear();
        if (_ui.EndTurnButton != null && GodotObject.IsInstanceValid(_ui.EndTurnButton))
        {
            _ui.EndTurnButton.MouseEntered -= OnEndTurnHoverStart;
            _ui.EndTurnButton.MouseExited -= OnEndTurnHoverEnd;
            // The native button face must come back even if the flag is still on.
            var visuals = _ui.EndTurnButton.GetNodeOrNull<Control>("Visuals");
            if (visuals != null && GodotObject.IsInstanceValid(visuals))
                visuals.Visible = true;
        }
        FreeStrip(ref _endTurnStrip);
        FreeStrip(ref _endTurnExtension);
        FreeStrip(ref _topPanel);
        FreeStrip(ref _setupPanel);
        FreePendingBlock();
        _options.Dispose();
    }

    /// <summary>Resync now; for patches that fire on transitions no event covers.</summary>
    public void SyncHandStripNow() => SyncHandStrips();

    private void OnCombatBegan(CombatState state) =>
        Guard.Run("Binding the overlay to the new combat", () => BindPlayer(state));

    private void OnCombatEnded(CombatRoom _) =>
        Guard.Run("Unbinding the overlay from the ended combat", () =>
        {
            UnbindPlayer();
            RefreshEndTurn();
            SyncHandStrips();
        });

    private void OnTurnChanged(CombatState _) =>
        Guard.Run("Refreshing the End Turn badges on turn change", RefreshEndTurn);

    private void OnHoverChanged(ulong _) =>
        Guard.Run("Following the focused hand card", SyncHandStrips);

    private void OnCombatStateChanged(CombatState _) =>
        Guard.Run("Refreshing badges on combat state change", () =>
        {
            RefreshEndTurn();
            SyncHandStrips();
        });

    /// <summary>A screen or in-hand card-selection prompt entered or left.</summary>
    private void OnModalSurfaceChanged() =>
        Guard.Run("Refreshing badges as a modal surface changed over combat", () =>
        {
            RefreshEndTurn();
            SyncHandStrips();
        });

    private void OnRelicBarLaidOut() =>
        Guard.Run("Moving the setup bar with the relic bar", PlaceSetupPanel);

    private void OnOptionsChanged() =>
        Guard.Run("Applying changed view options", () =>
        {
            RestoreIndexLabels();
            _replacingCardCount = ReplacesCardCount();
            RefreshEndTurn();
            SyncHandStrips();
        });

    /// <summary>A tracked relic's counter or status moved; every surface may care.</summary>
    private void OnRelicChanged() =>
        Guard.Run("Refreshing badges on a relic change", () =>
        {
            RefreshEndTurn();
            SyncHandStrips();
        });

    private void OnRelicListChanged(RelicModel _) =>
        Guard.Run("Rewiring badges after a relic was gained or lost", () =>
        {
            ResubscribeRelics();
            RefreshEndTurn();
            SyncHandStrips();
        });

    private void BindPlayer(ICombatState? state)
    {
        UnbindPlayer();
        _player = LocalContext.GetMe(state);
        if (_player == null)
            return;
        _player.RelicObtained += OnRelicListChanged;
        _player.RelicRemoved += OnRelicListChanged;
        ResubscribeRelics();
        RefreshEndTurn();
    }

    private void UnbindPlayer()
    {
        foreach (var relic in _subscribedRelics)
        {
            relic.DisplayAmountChanged -= OnRelicChanged;
            relic.StatusChanged -= OnRelicChanged;
        }
        _subscribedRelics.Clear();
        if (_player == null)
            return;
        _player.RelicObtained -= OnRelicListChanged;
        _player.RelicRemoved -= OnRelicListChanged;
        _player = null;
    }

    private void ResubscribeRelics()
    {
        foreach (var relic in _subscribedRelics)
        {
            relic.DisplayAmountChanged -= OnRelicChanged;
            relic.StatusChanged -= OnRelicChanged;
        }
        _subscribedRelics.Clear();
        if (_player == null)
            return;
        foreach (var relic in CountingTracker.TrackedRelics(_player))
        {
            relic.DisplayAmountChanged += OnRelicChanged;
            relic.StatusChanged += OnRelicChanged;
            _subscribedRelics.Add(relic);
        }
    }

    private void RefreshEndTurn()
    {
        var badges = _player != null && CombatManager.Instance.IsInProgress &&
            !ShouldStandDown()
                ? CountingTracker.ForEndTurn(_player)
                : [];
        // "Hide Negated Payoffs": a lost payoff disappears instead of being slashed.
        if (ViewOptions.HideNegatedPayoffs)
            badges = badges.Where(badge => !badge.Broken).ToList();
        var scale = AmbientScale();
        if (_endTurnStrip != null && GodotObject.IsInstanceValid(_endTurnStrip))
        {
            _endTurnStrip.OffsetLeft = EndTurnStripLeft;
            _endTurnStrip.OffsetRight = EndTurnStripRight;
            _endTurnStrip.OffsetBottom = EndTurnStripBottom;
            _endTurnStrip.OffsetTop = EndTurnStripBottom - BadgeRowHeight * scale;
            BadgeStrip.SetBadges(
                _endTurnStrip, ViewOptions.ReplaceEndTurn ? [] : badges, scale: scale);
        }
        RefreshEndTurnFace(badges, scale);
        RefreshSetupPanel();
        RefreshPendingBlock();
    }

    /// <summary>
    /// The size for surfaces that ride native UI — unfocused hand strips and the
    /// End Turn badges: 1 unless "Scale Always On" extends the slider to them. The
    /// mod's own panels (the focused card's display, the setup bar) take the
    /// slider directly.
    /// </summary>
    private static float AmbientScale() =>
        ViewOptions.ScaleAlwaysOn ? ViewOptions.Scale : 1f;

    /// <summary>
    /// Whether the mod should stand down for a modal game surface: the map, a
    /// capstone screen (All Cards, the draw and discard piles), an overlay-stack
    /// screen, or an in-hand card-selection prompt such as Tyranny's exhaust.
    ///
    /// Nothing in CombatManager moves when one of those opens, and the top-slot
    /// panels carry an absolute z to beat the targeting arrow — which also carries
    /// them straight through anything drawn over combat. Hence an explicit test
    /// rather than trusting draw order. A failed check reports "not covered": the
    /// old overdraw is a better failure than a mod that silently shows nothing.
    /// </summary>
    private static bool ShouldStandDown() => Guard.Run(
        "Checking whether the combat display should stand down",
        () => OverlayVisibilityRules.ShouldStandDown(
            NMapScreen.Instance?.IsOpen ?? false,
            NCapstoneContainer.Instance?.InUse ?? false,
            (NOverlayStack.Instance?.ScreenCount ?? 0) > 0,
            NPlayerHand.Instance?.IsInCardSelection ?? false),
        false);


    /// <summary>
    /// The always-on setup bar: the run-persistent relics, whose counters carry
    /// between combats, on the design's SETUP plate in either placement.
    /// </summary>
    private void RefreshSetupPanel()
    {
        if (_setupPanel == null || !GodotObject.IsInstanceValid(_setupPanel))
            return;
        var badges = ViewOptions.ShowSetupRelics && _player != null &&
            CombatManager.Instance.IsInProgress && !ShouldStandDown()
                ? CountingTracker.ForSetup(_player)
                : [];
        PlaceSetupPanel();
        Readout.Set(_setupPanel, badges, ReadoutStyle.Setup, ViewOptions.Scale);
        _setupPanel.Visible = badges.Count > 0;
        // Only the centered bar can reach down to the card panel's slot.
        _setupVisible = badges.Count > 0 && !ViewOptions.SetupTopLeft;
    }

    /// <summary>
    /// Where the setup bar sits: its top edge just under the relic bar's last row
    /// either way (a wrapped bar spans the screen, so a centered bar at a fixed y
    /// would sit on its second row). Top left it starts at the bar's left edge and
    /// grows right; centered it spans the screen and centers. Relative z, so the
    /// relic bar's own hover tips still draw over it.
    /// </summary>
    private void PlaceSetupPanel()
    {
        if (_setupPanel == null || !GodotObject.IsInstanceValid(_setupPanel))
            return;
        var height = Readout.Height(ReadoutStyle.Setup, ViewOptions.Scale);
        var corner = UnderRelicBar() ?? SetupFallbackCorner;
        var topLeft = ViewOptions.SetupTopLeft;
        _setupPanel.Alignment = topLeft
            ? BoxContainer.AlignmentMode.Begin
            : BoxContainer.AlignmentMode.Center;
        _setupPanel.AnchorLeft = 0f;
        _setupPanel.AnchorRight = topLeft ? 0f : 1f;
        _setupPanel.AnchorTop = 0f;
        _setupPanel.AnchorBottom = 0f;
        _setupPanel.OffsetLeft = topLeft ? corner.X : 0f;
        _setupPanel.OffsetRight = topLeft ? corner.X : 0f;
        _setupPanel.OffsetTop = corner.Y;
        _setupPanel.OffsetBottom = corner.Y + height;
        _setupPanel.ZAsRelative = true;
        _setupPanel.ZIndex = 0;
        _setupBottom = corner.Y + height;
    }

    /// <summary>
    /// The point just under the relic bar's last row, in the combat UI's space. The
    /// bar's own GetBottomOfInventory counts its wrapped lines; it is what the
    /// game's co-op player list hangs from, and in co-op that list is already
    /// there, so the setup bar goes below it. Null when there is no relic bar.
    /// </summary>
    private Vector2? UnderRelicBar()
    {
        if (_relicInventory == null || !GodotObject.IsInstanceValid(_relicInventory) ||
            _relicInventory.GetParent() is not Control parent)
            return null;
        var bottom = parent.GetGlobalTransform() * _relicInventory.GetBottomOfInventory();
        var players = NRun.Instance?.GlobalUi?.MultiplayerPlayerContainer;
        if (players != null && GodotObject.IsInstanceValid(players) && players.Visible)
            foreach (var child in players.GetChildren())
                if (child is Control { Visible: true } row)
                    bottom.Y = Math.Max(bottom.Y, row.GetGlobalRect().End.Y);
        bottom += SetupUnderRelicBarGap;
        return _ui.GetGlobalTransform().AffineInverse() * bottom;
    }

    /// <summary>
    /// The pending-Block shield: what ending the turn now would add to the player's
    /// Block, as "+N" beside the native Block shield — and, only while a hand card
    /// is held for play, the Block that playing it sets off first. Merely focusing
    /// a card changes nothing here. Only during the player's own play phase; once
    /// End Turn is pressed the real Block is arriving. Parented to the player's
    /// health bar, so it rides the creature and hides with the bar.
    /// </summary>
    private void RefreshPendingBlock()
    {
        var amount = ViewOptions.ShowPendingBlock && _player != null &&
            CombatManager.Instance.IsInProgress && !ShouldStandDown() &&
            _player.PlayerCombatState?.Phase == PlayerTurnPhase.Play
                ? CountingTracker.PendingBlock(_player, HeldCard())
                : 0;
        var healthBar = amount > 0 ? PlayerHealthBar() : null;
        var native = healthBar?.GetNodeOrNull<Control>("%BlockContainer");
        if (healthBar == null || native == null)
        {
            if (_pendingBlock != null && GodotObject.IsInstanceValid(_pendingBlock))
                _pendingBlock.Visible = false;
            return;
        }

        if (_pendingBlock == null || !GodotObject.IsInstanceValid(_pendingBlock) ||
            _pendingBlock.GetParent() != healthBar)
        {
            FreePendingBlock();
            CreatePendingBlock();
            healthBar.AddChild(_pendingBlock);
        }
        // The native shield's resting spot, not its live position: it slides in
        // from 20px up when Block first appears, and this must not follow the tween.
        var rest = healthBar.Get("_originalBlockPosition");
        var home = rest.VariantType == Variant.Type.Vector2 ? rest.AsVector2() : native.Position;
        _pendingBlock!.Position = home - new Vector2(PendingBlockSize.X - PendingBlockOverlap, 0f);
        _pendingBlock.Size = PendingBlockSize;
        _pendingBlockLabel!.SetTextAutoSize($"+{amount}");
        _pendingBlock.Visible = true;
    }

    private void CreatePendingBlock()
    {
        _pendingBlock = new Control
        {
            Name = "MicroAssistantPendingBlock",
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _pendingBlock.AddChild(new TextureRect
        {
            Texture = ResourceLoader.Load<Texture2D>(BlockTexturePath),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Modulate = PendingBlockIconModulate,
            AnchorRight = 1f,
            AnchorBottom = 1f,
        });
        _pendingBlockLabel = new MegaLabel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            MaxFontSize = 24,
            AnchorRight = 1f,
            AnchorBottom = 1f,
            OffsetLeft = 10f,
            OffsetTop = -5f,
            OffsetRight = -9f,
            OffsetBottom = 11f,
        };
        _pendingBlockLabel.AddThemeFontOverride("font", ResourceLoader.Load<Font>(BlockFontPath));
        _pendingBlockLabel.AddThemeFontSizeOverride("font_size", 24);
        _pendingBlockLabel.AddThemeColorOverride("font_color", PendingBlockCount);
        _pendingBlockLabel.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.25098f));
        _pendingBlockLabel.AddThemeColorOverride("font_outline_color", BlockLabelOutline);
        _pendingBlockLabel.AddThemeConstantOverride("shadow_offset_x", 4);
        _pendingBlockLabel.AddThemeConstantOverride("shadow_offset_y", 4);
        _pendingBlockLabel.AddThemeConstantOverride("outline_size", 14);
        _pendingBlock.AddChild(_pendingBlockLabel);
    }

    /// <summary>The local player's combat health bar, which owns the native Block shield.</summary>
    private NHealthBar? PlayerHealthBar()
    {
        if (_player == null ||
            NCombatRoom.Instance?.GetCreatureNode(_player.Creature) is not { } creature ||
            !GodotObject.IsInstanceValid(creature))
            return null;
        return creature.GetNodeOrNull<NCreatureStateDisplay>("%HealthBar")
            ?.GetNodeOrNull<NHealthBar>("%HealthBar");
    }

    private void FreePendingBlock()
    {
        if (_pendingBlock != null && GodotObject.IsInstanceValid(_pendingBlock))
            _pendingBlock.QueueFree();
        _pendingBlock = null;
        _pendingBlockLabel = null;
    }

    /// <summary>
    /// The Replace End Turn Button face: the native Visuals (art, label, glow) hide
    /// entirely and a backed face carries badge rows — at most four per row,
    /// wrapping, so a long relic list grows down instead of out into the pile
    /// buttons — over the End Turn text, read live from the hidden native label.
    /// The face is sized to its content, every tooltip cell sits above the button's
    /// click region, everything over the button ignores the mouse, and the native
    /// long-press bar is pulled in front of the backing so it stays visible.
    /// </summary>
    private void RefreshEndTurnFace(List<SourceBadge> badges, float scale)
    {
        if (_endTurnExtension == null || !GodotObject.IsInstanceValid(_endTurnExtension))
            return;
        var visuals = _ui.EndTurnButton.GetNodeOrNull<Control>("Visuals");
        if (visuals != null)
            visuals.Visible = !ViewOptions.ReplaceEndTurn;

        foreach (var child in _endTurnExtension.GetChildren())
        {
            _endTurnExtension.RemoveChild(child);
            child.QueueFree();
        }
        _faceLabel = null;
        if (!ViewOptions.ReplaceEndTurn)
            return;

        var rowCount = (badges.Count + FaceBadgesPerRow - 1) / FaceBadgesPerRow;
        _endTurnExtension.OffsetBottom = FaceLabelDip;
        _endTurnExtension.OffsetTop = FaceLabelDip -
            (BackingInsets + rowCount * FaceRowHeight * scale + FaceLabelHeight);

        var column = new VBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        column.AddThemeConstantOverride("separation", 2);
        for (var start = 0; start < badges.Count; start += FaceBadgesPerRow)
        {
            var row = BadgeStrip.CreateContainer("Badges");
            BadgeStrip.SetBadges(
                row, badges.Skip(start).Take(FaceBadgesPerRow).ToList(), scale: scale);
            column.AddChild(row);
        }
        var native = _ui.EndTurnButton.GetNodeOrNull<Label>("Visuals/Label");
        _faceLabel = new MegaLabel
        {
            Text = native?.Text ?? "End Turn",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            AutoSizeEnabled = false,
        };
        _faceLabel.AddThemeFontOverride("font",
            ResourceLoader.Load<Font>("res://themes/kreon_bold_glyph_space_one.tres"));
        _faceLabel.AddThemeFontSizeOverride("font_size", 28);
        _faceLabel.AddThemeColorOverride("font_color", StsColors.cream);
        _faceLabel.AddThemeColorOverride("font_outline_color", new Color(0.12f, 0.10208f, 0.0816f));
        _faceLabel.AddThemeConstantOverride("outline_size", 10);
        column.AddChild(_faceLabel);
        _endTurnExtension.AddChild(BadgeStrip.BackedPanel(column));
        // The native long-press bar is an earlier sibling and would draw under the
        // backing; keep the gamepad hold feedback on top.
        _ui.EndTurnButton.GetNodeOrNull<Control>("%Bar")?.MoveToFront();
    }

    private void OnEndTurnHoverStart() =>
        Guard.Run("Highlighting the End Turn face", () =>
        {
            if (_faceLabel != null && GodotObject.IsInstanceValid(_faceLabel))
                _faceLabel.Modulate = StsColors.red;
        });

    private void OnEndTurnHoverEnd() =>
        Guard.Run("Unhighlighting the End Turn face", () =>
        {
            if (_faceLabel != null && GodotObject.IsInstanceValid(_faceLabel))
                _faceLabel.Modulate = Colors.White;
        });

    /// <summary>
    /// The button tweens itself off-screen between turns, but our badge bands rise
    /// above its top edge and would peek over the screen bottom; fade them with it.
    /// Driven by postfixes on the button's own AnimOut/AnimIn.
    /// </summary>
    public void SetEndTurnBadgesVisible(bool visible)
    {
        FadeStrip(_endTurnStrip, visible);
        FadeStrip(_endTurnExtension, visible);
    }

    private static void FadeStrip(Control? strip, bool visible)
    {
        if (strip == null || !GodotObject.IsInstanceValid(strip))
            return;
        strip.CreateTween().TweenProperty(strip, "modulate:a", visible ? 1f : 0f, 0.25f);
    }

    /// <summary>
    /// Reconcile the per-holder strips with what deserves one now: every active
    /// holder under Always On, else just the focused card — plus, so the
    /// information survives dragging a card out to play it, the holder of the card
    /// play in progress. In-play wins focus disputes because at the moment a play
    /// starts the old holder may still briefly hold focus.
    /// </summary>
    private void SyncHandStrips()
    {
        var wanted = new List<NHandCardHolder>();
        NHandCardHolder? inPlay = null;
        if (CombatManager.Instance.IsInProgress && !ShouldStandDown() &&
            NPlayerHand.Instance is { } hand)
        {
            inPlay = InPlayHolder();
            if (ViewOptions.AlwaysOn)
                foreach (var holder in hand.ActiveHolders)
                    wanted.Add(holder);
            var active = inPlay ?? hand.FocusedHolder;
            if (active != null && !wanted.Contains(active))
                wanted.Add(active);
            // Show Up Top moves the active card's display to the top panel; without
            // Always On its above-card strip disappears entirely.
            if (ViewOptions.ShowUpTop && !ViewOptions.AlwaysOn && active != null)
                wanted.Remove(active);
        }

        foreach (var (holder, strip) in _handStrips.Where(pair =>
                     !GodotObject.IsInstanceValid(pair.Key) ||
                     !wanted.Contains(pair.Key)).ToList())
        {
            RestoreIndexLabel(holder);
            if (GodotObject.IsInstanceValid(strip))
                strip.QueueFree();
            _handStrips.Remove(holder);
        }

        foreach (var holder in wanted)
            RefreshHolderStrip(holder, projected: holder == inPlay);

        UpdateTopPanel(inPlay);
        RefreshPendingBlock();
    }

    /// <summary>
    /// The hand card the pending shield previews: the one held for play, never one
    /// that is only hovered or controller-focused — the shield would then not say
    /// whether it reads the turn as it is or as it would be. Only while it can
    /// actually be played, so dragging a Wound or an unaffordable card does not
    /// promise Block. Null when the display stands down.
    /// </summary>
    private static CardModel? HeldCard()
    {
        if (!CombatManager.Instance.IsInProgress || ShouldStandDown())
            return null;
        var card = InPlayHolder()?.CardModel;
        return card != null && card.CanPlay() ? card : null;
    }

    private void RefreshHolderStrip(NHandCardHolder holder, bool projected)
    {
        if (!GodotObject.IsInstanceValid(holder))
            return;
        if (!_handStrips.TryGetValue(holder, out var strip) ||
            !GodotObject.IsInstanceValid(strip))
        {
            // Parented to the holder, a strip rides the card's motion (fan, pop-up,
            // drag) for free and is freed with it.
            strip = BadgeStrip.CreateContainer("MicroAssistantHandStrip");
            strip.OffsetLeft = -HandStripHalfWidth;
            strip.OffsetRight = HandStripHalfWidth;
            holder.AddChild(strip);
            _handStrips[holder] = strip;
        }

        // The scale slider sizes the active card's display while it lives on the
        // card (Show Up Top sizes the top panel instead); "Scale Always On"
        // extends it to every strip, focused or not.
        var active = projected ||
            holder == NPlayerHand.Instance?.FocusedHolder;
        var scale = ViewOptions.ScaleAlwaysOn || (active && !ViewOptions.ShowUpTop)
            ? ViewOptions.Scale
            : 1f;
        var height = Readout.Height(ReadoutStyle.Card, scale);
        var (top, bottom) = ViewOptions.CardOverlay
            ? (OverlayCenter - height / 2f, OverlayCenter + height / 2f)
            : ReplacesCardCount()
                ? (ReplaceCountBottom - height, ReplaceCountBottom)
                : (HandStripBottom - height, HandStripBottom);
        strip.OffsetTop = top;
        strip.OffsetBottom = bottom;
        strip.ZAsRelative = !projected;
        strip.ZIndex = projected ? InPlayZ : 0;

        var card = holder.CardModel;
        var badges = card != null
            ? CountingTracker.ForCardPlay(card.Owner, card, projected)
            : [];
        Readout.Set(strip, badges, ReadoutStyle.Card, scale, CountPrefix(holder));
        SyncIndexLabel(holder, hide: ReplacesCardCount() && badges.Count > 0);
    }

    /// <summary>
    /// The top-center panel: under Show Up Top it carries the active card's full
    /// badge row (never showing the card number — that context is worthless up
    /// there) whenever a card is focused or in play; otherwise it carries the
    /// TRIGGERS and BREAKS banners side by side — the setup bar's plate, captioned —
    /// for what a play in progress will set off and which payoffs it will cancel.
    /// All take the scale slider, so none can look out of place beside the setup
    /// bar sharing the slot.
    /// </summary>
    private void UpdateTopPanel(NHandCardHolder? inPlay)
    {
        if (_topPanel == null || !GodotObject.IsInstanceValid(_topPanel))
            return;
        var active = inPlay ?? (CombatManager.Instance.IsInProgress && !ShouldStandDown()
            ? NPlayerHand.Instance?.FocusedHolder
            : null);
        var card = active != null && GodotObject.IsInstanceValid(active)
            ? active.CardModel
            : null;

        var scale = ViewOptions.Scale;
        if (!ViewOptions.ShowUpTop)
        {
            SizeTopPanel(Readout.Height(ReadoutStyle.Trigger, scale));
            var played = card != null && inPlay != null
                ? CountingTracker.ForCardPlay(card.Owner, card, projected: true)
                : [];
            // The sources themselves are the news here; a counter's projected value
            // at the moment it fires (Kunai wrapping to 0) says nothing, so only an
            // amount of Block keeps its number.
            var triggering = played
                .Where(badge => badge.WillTrigger)
                .Select(badge => badge.BlockValue
                    ? badge with { Projected = false, Primed = false }
                    : badge with { CountText = null })
                .ToList();
            // Beside it, the payoffs this play cancels — not the spent allowances
            // that merely give this play nothing.
            var breaking = played.Where(badge => badge.CostsPayoff).ToList();
            _topPanel.Visible = Readout.SetBands(_topPanel, scale,
                (triggering, ReadoutStyle.Trigger), (breaking, ReadoutStyle.Breaks));
            return;
        }

        SizeTopPanel(Readout.Height(ReadoutStyle.Card, scale));
        var badges = card != null
            ? CountingTracker.ForCardPlay(card.Owner, card, projected: inPlay != null)
            : [];
        Readout.Set(_topPanel, badges, ReadoutStyle.Card, scale);
        _topPanel.Visible = badges.Count > 0;
    }

    private void SizeTopPanel(float height)
    {
        var half = height / 2f;
        // Drop below the centered setup bar when the two would touch; the bar
        // hangs from the relic bar, so its bottom moves with the bar's rows.
        var shift = _setupVisible
            ? Math.Max(0f, _setupBottom + PanelGap - (TopPanelAnchorY * _ui.Size.Y - half))
            : 0f;
        _topPanel!.OffsetTop = -half + shift;
        _topPanel.OffsetBottom = half + shift;
    }

    /// <summary>
    /// The gear menu's status line: whether the current quiet is correct. Counting
    /// what the tracker understands out of what the run actually holds.
    /// </summary>
    private string? StatusLine()
    {
        if (_player == null || !CombatManager.Instance.IsInProgress)
            return "Not bound to a combat";
        var trackedRelics = CountingTracker.TrackedRelics(_player).Count();
        var trackedPowers = CountingTracker.TrackedPowers(_player).Count();
        return $"Tracking {trackedRelics} of {_player.Relics.Count} relics, " +
            $"{trackedPowers} of {_player.Creature.Powers.Count} powers";
    }

    /// <summary>
    /// Whether Replace Card Count is in effect: the switch is on and the game's own
    /// "Show Hand Card Count" setting is too. A player who turned the number off
    /// gets no number from this mod either, and the strip keeps its default spot.
    /// </summary>
    private static bool ReplacesCardCount() =>
        ViewOptions.ReplaceCardCount && GameShowsCardCount();

    /// <summary>The game's "Show Hand Card Count", as NHandCardHolder.SetIndexLabel reads it.</summary>
    private static bool GameShowsCardCount() =>
        SaveManager.Instance?.PrefsSave?.ShowCardIndices ?? false;

    /// <summary>The native hand-count digit, absorbed as a "N. " strip prefix.</summary>
    private string? CountPrefix(NHandCardHolder holder)
    {
        if (!ReplacesCardCount() || !GodotObject.IsInstanceValid(holder))
            return null;
        var label = holder.GetNodeOrNull<Label>("%HandIndex");
        return label != null && label.Text.Length > 0 ? $"{label.Text}. " : null;
    }

    /// <summary>
    /// The game's SetIndexLabel just re-showed a digit this view absorbed; hide it
    /// again. Called from the patch, so it must stay cheap. The game's settings
    /// tickbox relays the hand out through here too, so this is also where a
    /// mid-combat flip of "Show Hand Card Count" is caught: the strips are rebuilt
    /// once, when the effective state changes.
    /// </summary>
    public void ReassertIndexHidden(NHandCardHolder holder)
    {
        var replacing = ReplacesCardCount();
        if (replacing != _replacingCardCount)
        {
            _replacingCardCount = replacing;
            RestoreIndexLabels();
            SyncHandStrips();
            return;
        }
        if (!replacing)
            return;
        if (_hiddenIndexLabels.TryGetValue(holder, out var label) &&
            GodotObject.IsInstanceValid(label))
            label.Visible = false;
        else if (_handStrips.ContainsKey(holder))
            SyncIndexLabel(holder, hide: true);
    }

    private void SyncIndexLabel(NHandCardHolder holder, bool hide)
    {
        if (!GodotObject.IsInstanceValid(holder))
            return;
        if (hide)
        {
            if (_hiddenIndexLabels.ContainsKey(holder))
                return;
            var label = holder.GetNodeOrNull<Label>("%HandIndex");
            if (label == null)
                return;
            label.Visible = false;
            _hiddenIndexLabels[holder] = label;
        }
        else
        {
            RestoreIndexLabel(holder);
        }
    }

    private void RestoreIndexLabel(NHandCardHolder holder)
    {
        if (_hiddenIndexLabels.Remove(holder, out var label) &&
            GodotObject.IsInstanceValid(label))
            label.Visible = NativeIndexVisible(label);
    }

    private void RestoreIndexLabels()
    {
        foreach (var label in _hiddenIndexLabels.Values)
            if (GodotObject.IsInstanceValid(label))
                label.Visible = NativeIndexVisible(label);
        _hiddenIndexLabels.Clear();
    }

    /// <summary>
    /// What the game itself would show for a digit: SetIndexLabel's own rule — a
    /// positive index, and the player's "Show Hand Card Count" on — so handing a
    /// digit back never shows one the player turned off.
    /// </summary>
    private static bool NativeIndexVisible(Label label) =>
        GameShowsCardCount() && int.TryParse(label.Text, out var index) && index > 0;

    /// <summary>
    /// The holder of the card play in progress, if any. It is reparented onto the
    /// hand node for the duration of the play and freed or returned afterwards. A
    /// cancelled play's object outlives the cancel until the end of the frame, so a
    /// holder already back among the hand's cards is no longer in play.
    /// </summary>
    private static NHandCardHolder? InPlayHolder()
    {
        var hand = NPlayerHand.Instance;
        if (hand == null || !hand.InCardPlay)
            return null;
        // The play object is private, but it is a registered Godot script property.
        if (hand.Get("_currentCardPlay").As<GodotObject>() is NCardPlay play &&
            GodotObject.IsInstanceValid(play) &&
            GodotObject.IsInstanceValid(play.Holder))
            return play.Holder.GetParent() == hand ? play.Holder : null;
        // Fallback: the in-play holder is the one parented directly to the hand.
        foreach (var child in hand.GetChildren())
            if (child is NHandCardHolder holder)
                return holder;
        return null;
    }

    private static void FreeStrip(ref HBoxContainer? strip)
    {
        if (strip != null && GodotObject.IsInstanceValid(strip))
            strip.QueueFree();
        strip = null;
    }
}
