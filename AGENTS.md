# Micro Assistant — repository instructions

This repository is one Slay the Spire 2 mod. These instructions apply throughout it.
A more specific `AGENTS.md` may add to or override them for its directory.

`docs/sts2-modding.md` describes how the game's mod loader, manifest, and Steam Workshop
pipeline work. Those are platform facts. This file is how I want the work done.

## This mod

| | |
| --- | --- |
| Mod id | `MicroAssistant` |
| Display name | Micro Assistant |
| Installs to | `<game>/mods/MicroAssistant/` |
| Manifest | `MicroAssistant.json` |
| Version is also printed in | `MicroAssistantCode/MainFile.cs` |
| Gameplay | Informational only; `affects_gameplay` is `false` |
| Dependencies | None yet |

The mod shows how counting sources — relics and powers — react to what the player
is about to do, on three surfaces during combat:

- **Above the focused hand card** (mouse hover and controller focus both count): a
  centered row of badges — the source's atlas icon with its current count, or X-ed
  out when playing that card would break its condition or miss its window. The
  strip stays with the card while it is dragged out and played, and from the
  moment the card is held for play the counts switch to **projected values** —
  what each counter is about to become — in the aqua projection color.
- **Above the End Turn button**: badges for sources where ending the turn is the
  decision — will/will-NOT verdicts with native hover tips.
- **Beside the player's Block shield**: a translucent "+N" shield just left of the
  native one, carrying the Block that ending the turn now would grant
  (`CountingTracker.PendingBlock`: each registry entry's `PendingBlock` —
  Orichalcum, Fake Orichalcum, Ripple Basin, Cloak Clasp, Plating, Feel No Pain
  on the Ethereal cards that will exhaust — plus every Frost orb passive, each
  gain passed through `Hook.ModifyBlock` as the card previews do). Orichalcum
  drops out the moment any Block is up, because it checks Block in its
  very-early turn-end hook, before any other source grants. Hovering or
  controller-focusing a card never changes the shield. Only while a playable hand
  card is held for play (picked up with the mouse, or A on the controller) does it
  preview playing that card first: each entry's `PlayBlock` (the Block-on-play powers below, plus Ornamental Fan
  and Tuning Fork when primed, Galactic Dust when the card's Stars reach its
  next ten, Permafrost while armed, Intimidating Helmet, Bone Flute) is
  added, and the end-of-turn sources read the turn as it will stand afterwards
  — the card gone from the hand (Cloak Clasp, Ethereal), an attack losing Ripple
  Basin, any Block it brings cancelling Orichalcum. The card's own printed Block
  is not added; the card already shows it.

Covered sources (one registry entry each in `CountingTracker`): relics —
Pocketwatch, Pendulum, Pen Nib, Nunchaku, Kunai, Shuriken, Ornamental Fan,
Kusarigama, Letter Opener, Tuning Fork, Iron Club, Galactic Dust (star-cost cards
advance it by their Stars and trigger it when they reach the next ten), Brilliant
Scarf, Velvet Choker,
Art of War, Ripple Basin, Pael's Tears, Pael's Eye, Rainbow Ring, Happy Flower, Fake Happy
Flower, Pollinous Core, Stone Calendar, Music Box, Vambrace, Permafrost, Pael's
Legion, Orichalcum, Fake Orichalcum, Joss Paper (Exhaust cards advance it;
Ethereal cards carry the badge as a reminder without advancing or projecting),
and four contextual reminders — Cloak Clasp (End Turn badge carrying the block
it is about to grant), Paper Phrog (attacks while any enemy is Vulnerable),
Intimidating Helmet (cards currently costing 2+ energy), Bone Flute (cards tagged
`OstyAttack` while Osty is alive; pays once per play, whatever the hit count);
powers — Echo Form, Void Form, Nostalgia,
Unmovable, Lethality, Phantom Blades, Juggling, Pale Blue Dot, Panache,
Plating (End Turn badge carrying the Block about to be granted), and the
Block-on-play powers, whose card badge carries the Block that play brings:
Feel No Pain (per card exhausted, self or others; End Turn badge for Ethereal
cards in hand), Child of the Stars (per star spent), Pillar of Creation (per
card generated), Afterimage (every card), Rage (attacks), Danse Macabre (cards
costing 2+), Spirit of Ash (Ethereal cards), Shroud (per Doom application).
Deliberately excluded: Unsettling Lamp (a card's "applies a debuff to an enemy" is
only decidable at play time), locks and end-turn reversals (the game communicates
them), Make It So / Normality / FTL.

**`CardTable` is the one hand-maintained card table in this mod.** Exhaust the
*keyword* only ever means "this card exhausts itself"; how many *other* cards a
card exhausts (Feel No Pain), how many cards it generates for combat (Pillar of
Creation), and how many Doom applications it makes (Shroud) are decided inside
each card's own effects, with no keyword or tag to test. So
`CountingTracker.CardTable` names those card models, each with its count read
off the card before play. It is the one thing here that a game update can
silently make wrong — a new card just will not be counted. Re-derive it against
a new game version by grepping the decompiled `Models/Cards/` for
`CardCmd.Exhaust`; for `AddGeneratedCard`, `AddToCombatAndPreview`,
`CardCmd.Transform`, `TransformIntoAfterPlay`, `Shiv.CreateInHand`, and
`ForgeCmd.Forge`; and for `Apply<DoomPower>`. Then re-read every existing row's
`OnPlay` against the new build: a card can keep its name and change what it does
(0.114's Florescence and Growth transform instead of exhausting).
Cards that only some supported game versions have (The Fool, new since 0.111, its
tarot tokens, the Mighty event cards) go in `CardTableByName` instead, keyed by class
name: a `typeof` of a card the older build lacks fails `CountingTracker`'s static
initializer there and silences every badge.

**Supported game versions.** The mod works on **both branches**: as of 2026-11-25
main (public) is 0.111.1 and the beta is 0.114.0, both at or above the manifest's
`min_game_version` 0.111.0. So the Workshop item's branch range is empty — no
minimum, no maximum, which is what a new upload gets by default — and the Workshop
text names both branches. Until 2026-11-18 main was 0.107.1, which refuses the mod
outright, and the item was limited to the beta branch by hand on its change notes
page after each upload; do that again only if main falls below `min_game_version`,
and never through `minBranch`/`maxBranch` in `workshop.json` (see
`docs/sts2-modding.md`).

**One build serves every game version the mod declares** — 0.111 (main, and the
manifest's `min_game_version`) and 0.114 (the current beta); 0.113, the previous beta,
keeps working harmlessly. Where they differ, the call
goes through `GameCompat` by name and takes whichever form the running game has;
never call a member that differs between them directly. A direct call compiles against whichever `sts2.dll` is
installed and then throws `MissingMethodException` on the other build — inside
`Guard`, so all anyone sees is a feature that quietly stopped working. The known
signature difference this mod touches is `HoverTip.Id` (settable on 0.111, get-only
from 0.113), set on the End Turn badges' tips. Rule changes behind an unchanged
signature are decided in `GameCompat` by the running game's version
(`ReleaseInfoManager.SemVer`, which the mod loader also uses): Unmovable counts every
Block gain this turn on 0.111 and each card play once from 0.114, and
`CombatQueries.BlockPlaysThisTurn` follows whichever the game runs. To check a new game build, compare the
`[sts2]` member references (and, for inlined enum values and constants, the whole
normalized IL) between a DLL built against the old game and one built against the
new (`ilspycmd -il`): any difference is a signature that moved. Then check what
references cannot show: the Harmony targets, the private Godot reads, node paths,
resource paths, DynamicVar keys, and the hard-coded thresholds in `CountingTracker`.

The layering that must not regress silently:

- `CountingRules` is the pure decision logic (game-independent, linked into the test
  project) — what a card play does to a source, what belongs above End Turn.
- `CountingTracker` maps rules onto live models, one registry entry per source.
  Counts come from the members the native UI prints (`DisplayAmount`, `TurnsSeen`,
  DynamicVars) or from `CombatQueries`, which mirrors each source's own combat-
  history predicate verbatim — never from independent bookkeeping.
- `CombatOverlayView` is event-driven off the signals the native UI repaints on
  (`DisplayAmountChanged`/`StatusChanged`, `HoveredModelTracker.HoverChanged`,
  `NPlayerHand.ModeChanged`, `NOverlayStack.Changed`, `CombatManager` lifecycle,
  plus the coalesced `StateTracker.CombatStateChanged` as the catch-all for power
  and history changes). No polling, no per-frame work.
- The Harmony patches are `NCombatUi._Ready`/`_ExitTree` in `CombatUiPatch` and a
  postfix on the private `NPlayerHand.StartCardPlay` (the one transition no game
  event covers: hover→play raises no HoverChanged and moves no combat state; it
  also connects the play's `Finished` signal, which resyncs after a cancel);
  every game→mod boundary is wrapped in `Guard`. The private reads are Godot
  properties: the hand's `_currentCardPlay` (with a child-scan fallback) for the
  follow-the-played-card behavior, and the health bar's `_originalBlockPosition`
  (falling back to the Block shield's live position) so the pending-Block shield
  does not follow the native shield's slide-in tween.

### Surfaces to audit

The gear menu's first row is a status line — "Tracking X of N relics, Y of M
powers" — refreshed each open, so a badge-less run is diagnosable at a glance.
Its last row is the byline, "Micro Assistant <version> by realtruegravy", as in
the other mods' panels.
**Nothing this mod shows is persisted.** `ViewOptions` is plain statics — no
config file, no BaseLib registry, no player prefs — so every launch starts at
the defaults in that class and there is no stored state a "reset" could clear.
That is deliberate while the defaults are still being dialled in: the defaults
*are* the product, and each launch is an honest test of them. Persisting the
switches is the point at which BaseLib's config registry would earn its
dependency, and it should not happen before the defaults settle.

The experimental view controls (behind the settings-gear icon left of the
version text, `ViewOptions` + `OptionsPanel`):
a **badge scale slider** (0.5–3.0 in 0.05 steps, **defaulting to 1.0**; replaced
the Big & Bold toggle, which was scale 2.0) plus ten switches — Replace Card
Count defaults ON, it won its audition; **Hide Negated Payoffs** drops the
slashed will-NOT End Turn badges instead of showing them; **Setup Relics Bar**
(**defaults ON**) shows the ten run-persistent relics (Pen Nib, Nunchaku,
Tuning Fork, Iron Club, Galactic Dust, Joss Paper, Pendulum, both Happy Flowers,
Pollinous Core
— the `Persistent` registry flag, matching the game's `[SavedProperty]`
counters), always on while enabled; **Setup Relics Top Left** (**defaults OFF**)
moves it to the relic bar's left edge; off, it is centered. Both placements draw
the same SETUP plate (the design's left *band*; its centered *dock* variant is
deliberately unused). Either way its top hangs just under the relic bar's last row
(`NRelicInventory.GetBottomOfInventory`, re-placed on the bar's `SortChildren`,
below the co-op player list when there is one) at relative z, and the
TRIGGERS/BREAKS row drops below the centered bar when they would touch; **Pending Block** (**defaults ON**) shows the "+N" shield.

The slider governs the mod's **own** panels directly — the focused card's
display, the setup bar, and the TRIGGERS and BREAKS banners. At 1.0 the card
readout, setup bar, and banners are exactly the design's sizes. **Scale Always On** extends it to the surfaces that ride native UI:
unfocused hand strips and the End Turn badges. A change to the setup bar's scale
must move the top panel's stacking shift with it, or the two overlap.

"Don't do X" payoffs (Pocketwatch, Art of War, Ripple Basin, Orichalcum) slash a
card **only while the payoff is still winnable**; once this turn's is already
lost, the card badge goes quiet rather than nagging. End Turn badges fade with the button's own
AnimOut/AnimIn so nothing pokes above the screen bottom between turns; the
Replace End Turn face wraps badges four per row and keeps every tooltip cell
above the button's click region (a cell over the button would swallow presses): **Scale slider**
(sizes the focused card's display wherever it is placed),
**Always On** (every hand card carries its strip), **Card Overlay** (strip on the
card art, unbacked, at Hypergeo's proven on-art band), **Replace Card Count** (the
native hand digit hides and the strip absorbs it as a "N." prefix, dropping onto
the digit's spot — only while the game's own "Show Hand Card Count" setting,
`PrefsSave.ShowCardIndices`, is on; with it off the switch changes nothing, and a
digit handed back follows the game's own rule), **Replace End Turn Button** (End Turn badges render as a flush
backed extension on the button's top edge instead of floating above it).

Any directional change must be applied across all of these:

- the badge strip above the focused hand card (mouse hover and controller focus;
  count badge, X-ed-out badge, bare-icon badge, primed gold count, multi-source
  rows mixing relics and powers);
- the strip riding a card that is being dragged, targeted, and played (mouse and
  controller; cancel returns it to hand cleanly), including the hover→play flip
  to aqua projected counts and the flip back on cancel, and the in-play absolute
  z that keeps badges above the targeting arrow (relative z on plain hover so
  overlay screens still cover the strip);
- the TRIGGERS and BREAKS banners, side by side in one centered row (top-center
  at 20% down the screen; the setup bar's plate under each caption). TRIGGERS
  shows while a play in progress will fire a source: primed counters, armed
  first-X sources, active allowances, Block on play — bare icons, except Block
  amounts, which keep their number. BREAKS shows while the play will cancel a
  payoff (`CostsPayoff`: Pocketwatch over its limit, Art of War or Ripple Basin
  on an attack, Pael's Tears on the last energy, Pael's Eye on any card,
  Orichalcum on Block, the card's own or a source's such as Bone Flute) — each
  icon under the slash; spent allowances and first-X sources that merely give the
  play nothing are not breaks. Either shows alone when the other is empty;
- the setup bar in both placements: centered, stacking with the top panel (both
  on, either alone, at every slider scale); top left, under one, two, and three
  relic rows, following the bar as a relic is gained mid-combat, and below the
  co-op player list;
- the pending-Block shield (zero Block, Block up cancelling Orichalcum, Cloak
  Clasp moving with hand size, Frost orbs with Focus and Gold-Plated Cables,
  Ethereal cards under Feel No Pain, gone once End Turn is pressed and on enemy
  turns; hovering or controller-focusing a card changes nothing; holding one
  for play adds its play Block — Pillar of Creation on a Shiv card, Child of the
  Stars on a star cost — and a block card or an attack drops Orichalcum or Ripple
  Basin; cancelling, with mouse or controller, restores the number at once; an
  unplayable card previews nothing);
- the card readout and the setup bar (`Readout`, built to the "Micro Assistant
  Final" Claude Design spec: the slate plate, SETUP label, count offsets, Block
  counts in #8CD9EC, the negated icon under the loss-red slash). Bands are sized
  by `Readout.Height`; the TRIGGERS and BREAKS banners are `ReadoutStyle.Trigger`
  and `ReadoutStyle.Breaks`, the setup band under their own captions;
- the badge strip above the End Turn button (active, X-ed out, hidden states; enemy
  turn, when the strip rides the button's slide-out tween);
- the hover tips on End Turn badges (will / will NOT wording, counts read from the
  source's DynamicVars; hand badges must never catch the mouse and get no tips);
- badge visuals on the End Turn surfaces and the trigger banner (`BadgeStrip`:
  icon, count label, and the broken mark — the game's own card_unplayable_icon
  slash roundel, not a glyph);
- every modal surface standing in front of the board — the map, All Cards, the
  draw and discard piles, overlay-stack prompts, and in-hand card selection
  prompts such as Tyranny's start-of-turn exhaust — where the whole display must
  stand down and come back when the interaction ends (`ShouldStandDown`; the
  top-slot panels' absolute z would otherwise carry them straight through
  anything drawn over combat, and nothing in `CombatManager` moves when one of
  those surfaces opens);
- combat lifecycle edges: combat start and end, relic gained or lost mid-combat,
  power applied or removed mid-combat, relic melted, instanced powers appearing
  more than once, card played while another card is focused;
- every view switch in every combination (the options compose: placement comes
  from Card Overlay > Replace Card Count > default; Big & Bold moves the focused
  display; Always On multiplies strips), plus flipping a switch mid-combat and
  restoring the hidden hand digits when Replace Card Count turns off — or when
  the game's "Show Hand Card Count" is turned off mid-combat, which must leave
  no digit and no "N." prefix behind.

## Mod UI: match the game

Treat the game's existing UI as the design system for this mod. The one
deliberate exception is the card readout and setup bar, which follow the
"Micro Assistant Final" design from Claude Design (spire-mod design system);
change them against that spec, not against native widgets.

- Prefer duplicating or instantiating native game scenes, controls, textures,
  frames, hover tips, labels, buttons, selection outlines, and animations.
- Use the game's `MegaLabel`/`MegaRichTextLabel` fonts and theme values. Do not
  introduce generic Godot controls, arbitrary fonts, improvised colors, or
  custom panel styling when an equivalent game element exists.
- Before creating a UI element, inspect the installed game/decompiled source
  and find the closest native screen or widget to use as the reference.
- Preserve native interaction behavior: hover animation, click handling,
  focus behavior, tooltips, dismissal, input capture, and selection feedback.
- If a native element is duplicated outside its original container, reset all
  inherited anchors, offsets, scale, rotation, minimum size, and mouse filters,
  then explicitly center its label after it has a real layout size.
- Selection state must be visually unmistakable and should reuse the relevant
  native selection outline or reticle. Do not layer multiple independent
  selection indicators.
- Prefer native hover tips for contextual details instead of persistent tiny
  overlays. Persistent information belongs in the screen's native information
  strip or another established game surface.

UI work is not complete until it has been inspected in-game at the target
resolution and checked for overlap, centering, clipping, input leakage, hover
behavior, and consistency with adjacent native UI.

## Dense information: use structure and alignment

When presenting several related values, optimize for scanning.

- Prefer tables or explicit columns over prose-like runs of labels and values.
- Keep row labels left-aligned and numeric values right-aligned.
- Give numeric columns enough fixed or proportional width that values line up
  against the right side of their containing panel.
- Center controls within their rows and center text within button bounds.
- Use concise visible labels when space is limited and put the longer
  explanation in a native tooltip.
- Avoid placing important text over detailed card art. Use native dark
  backgrounds, information strips, or tooltip frames for legibility.

## Directional changes apply across the whole mod

A product or visual direction is a mod-wide rule unless the request explicitly
limits it to one screen.

Do not fix only the screenshot or screen where the inconsistency was reported.
Search for every implementation of the old wording, style, calculation, or
interaction and update or intentionally exempt each one. Keep shared behavior
in shared helpers where practical so screens cannot silently diverge.

For every directional change, audit all equivalent surfaces of this mod — see
**Surfaces to audit** above — including buttons, labels, selection state, hover
tips, persistent overlays, bottom information text, empty states, and
keyboard/controller dismissal.

## Version, verification, and GitHub

Every new mod version must be committed and pushed to this repository during the
same task.

1. Keep the manifest version and any displayed/logged version in sync.
2. Update user-facing documentation when behavior or controls change.
3. Build the mod and run its test suite before committing.
4. Check `git diff --check` and review the complete scoped diff.
5. Commit only the intended project files; preserve unrelated and untracked
   user files.
6. Push the active branch to GitHub and report the commit hash.

Do not describe a version as complete if it exists only in the working tree.
A local game deployment is separate from a GitHub release. Always deploy a
verified mod build when the game is not running, even if the user did not
separately request deployment. Verify the installed manifest and DLL after
copying. If the game is running, do not terminate it to replace a locked DLL;
report that deployment is pending instead.

## Steam Workshop

The `workshop/` directory is this mod's uploader workspace. See
`docs/sts2-modding.md` for what each file means.

- Never change the manifest `id` once the mod has been published. It is the
  Workshop item's identity, the install folder name, and the DLL filename.
- `workshop/mod_id.txt` is created by the uploader on the first publish and must
  be committed. Losing it orphans the published item and the next upload creates
  a duplicate.
- Stage uploads with `scripts/package-workshop.sh`. It rebuilds Release and
  populates `workshop/content/`. Do not hand-copy files, and do not ship the
  `.pdb`.
- Fill in `changeNote` in `workshop/workshop.json` before every update; it is
  the changelog subscribers see. Replace it each time: describe only what changed
  in the new build, briefly and in plain words. Never carry earlier versions'
  notes forward; Steam already lists every past update.
- Bump the manifest version and push to GitHub before uploading, so the
  published version always corresponds to a commit.
