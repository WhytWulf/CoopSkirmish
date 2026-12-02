# 22 – Native UI: building the mod's windows from the game's own widgets

Status: design spec, step 1 built in 0.24.0 (untested). Clean-room: type and member names
only; no decompiled bodies.

Requested 2026-11-19: "use the UI elements that already exist within the game, rather than
plain UI elements. It would make the mod feel more connected." Every mod window is Unity
IMGUI today (`UiSkin`, `GUILayout.Window`).

Decided 2026-11-19 (user took every recommendation): native UI comes first, in the order
A → B → C below, with D as a stopgap for the in-combat overlays. The campaign map (spec/21)
is then built as the first full native screen.

## What the game offers [O]

- **GenericPopup** (`GenericPopupBuilder.Create(title, body)` … `Render()`): a title, a TMP
  rich-text body, at most one `HBS_InputField`, and a row of `HBSButton`s. Works in the main
  menu, the MP lobby and combat (`UIManager.CreatePopupModule<GenericPopup>()`).
  `AddButton(content, onPress, closeOnPress)`; button contents must be unique. `AddInput`
  always adds a "Confirm" button whose `OnPress` `Render()` overwrites with the input
  callback; its `CloseOnPress` can be cleared in `ButtonSettings` first. The returned popup
  exposes `TextContent` (settable, so the body can show live status), `InputText` and
  `Abort(forcePool)`. Private: `buttons`, `_inputField`, `_contentTextContainer`.
- **Prefabs by id:** `DataManager.PooledInstantiate(id, BattleTechResourceType.UIModulePrefabs)`
  and `UIManager.GetOrCreateUIModule<T>(prefabOverride)`. `VersionManifest.csv` lists 717 UI
  prefabs, among them `uixPrfField_BASE_hbsDropdown`, `uixPrfBttn_BASE_button2`,
  `uixPrfBttn_BASE_menuButton`, `uixPrfField_lobbyInputField`, `uixPrfPanl_GenericPopup`.
  Their hierarchies are not in the AssetRipper export; `UiProbe` dumps them at runtime.
- **Widgets:** `HBSButtonBase` (`OnClicked`, `SetText`, `SetState`), `HBSDOTweenButton`,
  `HBSToggle`, `HBSRadioSet`, `HBSDropdown` (`AddRange`, `Clear`, `SetSelectedItem`,
  `ValueSelectionChanged`, `SetReadOnly`), `HBS_InputField`, `HBSListView`,
  `HBSLoopScrollRect`, `HBSTooltip`, `LocalizableText`.
- Inspector-wired listeners (`UnityEvent` persistent calls such as
  `ReceiveButtonPress("Join")` or `DropdownSelectionChanged("Map")`) are copied with a clone.
  `NativeUi.Silence` switches them off with `SetPersistentListenerState(i, Off)`.

## Steps

**A. Popups (0.24.0: Join; the rest later).**
- Built: the browser's "Join a game" window is now a GenericPopup opened by a copy of the
  browser's Join button labelled "JOIN BY CODE / STEAM" (`JoinWindow`, `NativeUi.CloneButton`).
  Buttons: "Join <friend>" for up to two Steam friends hosting, Join (the input's button),
  Test, Refresh (rebuilds the popup for new hosts, keeping the typed text), Close. The body
  shows the hosting list and the live `DirectJoin.Status`. If the Join button can't be found,
  the old plain launcher button is drawn instead.
- Next: confirmations and errors (selling, refits), the air-support and vehicle picks where
  one button per option fits.

**Probe (0.24.0).** `UiProbe` writes the multiplayer lobby, game browser and generic popup
layouts to `mods/CoopSkirmish/UiProbe.log` once per run: names, components, `LocalizableText`
labels, positions and sizes. Step B is designed from that file.

**B. Co-op settings as a native lobby panel (built in 0.25.0, untested).** UiProbe showed
GAME SETTINGS is a fixed 658x662 panel with no free room, so on 2026-11-19 the user chose a
new native panel on the right, in place of the IMGUI window. `LobbyPanel` builds it from copies
of live lobby widgets:
- the TIMER cell (`timerPanel`: header plus `HBSDropdown`), one per setting: mission,
  difficulty, AI lances, enemy faction, opposition, lance role, era, AI budget, weather and
  battle area;
- the REQUIRE FULL LANCE checkbox (`uixPrfPanl_BASE_checkList-Element-MANAGED`) for the
  toggles: co-op on, AI refits, severe weather, show all eras (each player's own) and Steam
  friends may join;
- the `settings_heading_text` heading, the `backfillNDeco` background, and the hidden spare
  `uixPrfBttn_BASE_button2-OLDDELETE` for COPY CODE, COPY ADDRESS and INVITE FRIENDS (a
  GenericPopup with one button per online friend).

How the copies are made safe: each source is switched off while it is copied, so the copy's
`Awake` and `Initialize` run only after we have cleaned it. Cleaning means clearing the old
list rows, checking that the dropdown list sits inside the copy, and silencing every inspector
listener. Guests see only the era (read-only), their own "show all eras", and a note. If any
part is missing, `Built` stays false and the IMGUI window is drawn as before.
`Settings.NativeLobbyPanel: false` in mod.json forces the old window.

Original plan for B: Clone the row that holds
`SkirmishLobbyConfigurationPanel._timerDropdown` / `_moodDropdown`, relabel it, `Clear()` +
`AddRange` our options, silence the inspector listeners and listen on `ValueSelectionChanged`.
Rows: mode, mission type, difficulty, opposition, era, weather, battle area. The host edits;
guests get `SetReadOnly(true)` and the values from the existing co-op sync. The IMGUI "Co-op
vs AI" window keeps the rarer settings (join code, Steam friends tick) until those move too.
Open: does the panel have room, or does it need a scroll area? (UiProbe answers.)

**A, continued (0.26.0).** Selling a 'Mech and dismissing a MechWarrior now ask in the
game's popup (`NativeUi.Confirm`). IMGUI always draws above uGUI, so the Company window hides
while a confirmation is open (`NativeUi.ModalOpen`).

**D, built in 0.26.0 for every IMGUI window.** `UiSkin` looks for the game's dynamic fonts
(ProximaNova for body text, UnitedSans for titles and sections) and rebuilds the skin once they
are loaded. It tries every 3 s, up to 20 times, and logs the fonts it found. With no match it
keeps Arial.

**C, Company screen built in 0.27.0 (untested).**
- Screens are written once against `IUi` (`UiBuilder.cs`: Text, Button, Toggle, Choice,
  Input, Row, Tabs and Scroll). There are two backends:
  - `NativeScreen` is a framed panel on the lobby. Its body is rebuilt from widget copies
    whenever an action runs or the owner's signature changes; it is polled twice a second.
    The scroll position is kept across rebuilds.
  - `ImguiUi` is the old window and the automatic fallback. It queues actions until after
    layout.
- `NativeKit` takes switched-off copies of the lobby's button, checkbox, TIMER dropdown,
  header label, heading, trim, lobby-name input and scroll bar the first time a lobby opens.
  It parks them in a hidden `coop_kit` object, because a dropdown that has been opened moves
  its list out of itself.
- `CompanyWindow` (Lance, Mech Bay with refit, Barracks, Store, Salvage, Ledger) uses it.
  The lance slots are dropdowns now, not cycling buttons.
  `Settings.NativeCompanyScreen: false` forces the old window.

**C, remaining.** The campaign map (spec/21) is written against `IUi` from the start.
Later, if wanted: VehicleWindow, MissionReport, and the combat overlays.

Original plan for C: The Company window (roster, store, refits, trade) and then the campaign
map (spec/21) as `UIModule`s built from a pooled frame plus cloned list items, buttons and
dropdowns.

**D. Stopgap reskin.** The in-combat overlays (turn order, air support) keep IMGUI but take
the game's `UnitedSans`/`ProximaNova` fonts (`Resources.FindObjectsOfTypeAll<Font>()`) and
`UIManager.UIColorRefs` colours in `UiSkin`.

## Risks
- Private field names (`_joinGameButton`, `buttons`, `_inputField`, the panel's dropdowns) can
  change with a game patch. Every Traverse use fails soft and logs a `UI:` line.
- Cloned uGUI pieces can carry layout or tween state from the original; check `UiProbe.log`
  and screenshots after each step.
