using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.UI;
using BattleTech.UI.TMProWrapper;
using Harmony;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoopSkirmish
{
    /// <summary>
    /// The "Co-op vs AI" settings as a native panel on the multiplayer lobby (spec/22 step B,
    /// decided 2026-11-19: a new panel on the right in place of the IMGUI window). Every piece
    /// is a copy of a live lobby widget: the TIMER cell (header + dropdown) for each setting,
    /// the REQUIRE FULL LANCE checkbox for each toggle, the GAME SETTINGS heading and backfill,
    /// and the lobby's spare button. If any piece can't be found or copied cleanly, Built stays
    /// false and CoopOverlay keeps drawing the IMGUI window.
    /// </summary>
    internal sealed class LobbyPanel : MonoBehaviour
    {
        private const string PanelName = "coop_settingsPanel";
        private const float Width = 680f;

        private MultiplayerSkirmishLobby lobby;
        private RectTransform root;
        private Transform grid;
        private Transform toggleGrid;
        private Transform buttonRow;
        private LocalizableText notes;
        private LocalizableText invite;
        private readonly List<Choice> choices = new List<Choice>();
        private readonly List<Check> checks = new List<Check>();
        private readonly List<HBSButtonBase> buttons = new List<HBSButtonBase>();
        private bool syncing;
        private float refreshedAt;

        public bool Built { get; private set; }

        public void Bind(MultiplayerSkirmishLobby owner)
        {
            lobby = owner;
            if (!Built && Settings.Current.NativeLobbyPanel)
            {
                Built = TryBuild();
            }
            refreshedAt = -1f;
        }

        // ---- building -------------------------------------------------------------------

        private bool TryBuild()
        {
            try
            {
                var config = Traverse.Create(lobby).Field("_lobbyConfigurationPanel").GetValue<SkirmishLobbyConfigurationPanel>();
                var timer = Traverse.Create(config).Field("_timerDropdown").GetValue<HBSDropdown>();
                var mainLayout = config?.transform.parent;
                var cell = timer?.transform.parent;
                var check = Find(config?.transform, "lanceRequirementPanel")?.GetComponentsInChildren<HBSDOTweenToggle>(true).FirstOrDefault()?.transform.parent?.parent;
                var heading = Find(config?.transform, "settings_heading_text")?.GetComponent<LocalizableText>();
                var header = Find(cell, "timerHeader")?.GetComponent<LocalizableText>();
                var backfill = Find(config?.transform, "backfillNDeco");
                var spareButton = Find(lobby.transform, "uixPrfBttn_BASE_button2-OLDDELETE")?.GetComponent<HBSButtonBase>();
                if (mainLayout == null || cell == null || check == null || heading == null || header == null || backfill == null || spareButton == null)
                {
                    Log.Info($"UI: lobby panel parts missing (layout {mainLayout != null}, cell {cell != null}, check {check != null}, heading {heading != null}, header {header != null}, backfill {backfill != null}, button {spareButton != null}); keeping the plain window.");
                    return false;
                }
                var old = mainLayout.Find(PanelName);
                if (old != null)
                {
                    Destroy(old.gameObject);
                }
                BuildFrame(mainLayout, backfill);
                AddText(heading, "CO-OP VS AI", keepSize: true);
                grid = AddGroup("settings", grid: true, cellWidth: 214f, cellHeight: 78f, columns: 3);
                BuildChoices(cell);
                notes = AddText(header, "", keepSize: false);
                toggleGrid = AddGroup("toggles", grid: true, cellWidth: 325f, cellHeight: 34f, columns: 2);
                BuildChecks(check);
                invite = AddText(header, "", keepSize: false);
                buttonRow = AddGroup("buttons", grid: false, cellWidth: 0f, cellHeight: 44f, columns: 0);
                BuildButtons(spareButton);
                Log.Info("UI: built the native co-op lobby panel.");
                Canvas.ForceUpdateCanvases();
                UiProbe.Dump("Co-op lobby panel", root);
                return true;
            }
            catch (Exception ex)
            {
                Log.Info($"UI: the native lobby panel failed, keeping the plain window: {ex.GetBaseException().Message}");
                var half = lobby != null ? lobby.transform.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == PanelName) : null;
                if (half != null)
                {
                    Destroy(half.gameObject);
                }
                return false;
            }
        }

        private void BuildFrame(Transform mainLayout, Transform backfill)
        {
            var frame = new GameObject(PanelName, typeof(RectTransform));
            root = frame.GetComponent<RectTransform>();
            root.SetParent(mainLayout, false);
            root.anchorMin = root.anchorMax = new Vector2(1f, 1f);
            root.pivot = new Vector2(1f, 1f);
            root.anchoredPosition = new Vector2(-14f, -122f);
            float scale = Settings.Current.NativeScale;
            root.localScale = new Vector3(scale, scale, 1f);
            root.sizeDelta = new Vector2(Width, 600f);
            var layout = frame.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(18, 18, 8, 22);
            layout.spacing = 6f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            frame.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            // The lobby's own backfill is see-through (the dark comes from a layer behind it), so
            // the panel gets a solid backing of its own; the copied backfill adds the bracket trim.
            frame.AddComponent<Image>().color = new Color(0.035f, 0.043f, 0.055f, 0.97f);

            var back = Instantiate(backfill.gameObject, root, false);
            back.name = "backfill";
            back.AddComponent<LayoutElement>().ignoreLayout = true;
            var rect = back.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            back.transform.SetAsFirstSibling();
        }

        private Transform AddGroup(string name, bool grid, float cellWidth, float cellHeight, int columns)
        {
            var group = new GameObject(name, typeof(RectTransform));
            group.transform.SetParent(root, false);
            if (grid)
            {
                var layout = group.AddComponent<GridLayoutGroup>();
                layout.cellSize = new Vector2(cellWidth, cellHeight);
                layout.spacing = new Vector2(0f, 2f);
                layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                layout.constraintCount = columns;
            }
            else
            {
                var layout = group.AddComponent<HorizontalLayoutGroup>();
                layout.spacing = 10f;
                layout.childControlWidth = false;
                layout.childControlHeight = false;
                layout.childForceExpandWidth = false;
                layout.childAlignment = TextAnchor.MiddleLeft;
                group.AddComponent<LayoutElement>().preferredHeight = cellHeight;
            }
            return group.transform;
        }

        // A copy of a lobby label with its decorations dropped.
        private LocalizableText AddText(LocalizableText source, string text, bool keepSize)
        {
            var copy = Instantiate(source.gameObject, root, false);
            copy.name = "text";
            foreach (Transform child in copy.transform)
            {
                Destroy(child.gameObject);
            }
            var label = copy.GetComponent<LocalizableText>();
            label.richText = true;
            if (!keepSize)
            {
                label.fontSize = 15f;
                label.enableWordWrapping = true;
                label.fontStyle = FontStyles.Normal;
                label.alignment = TextAlignmentOptions.TopLeft;
                label.color = new Color(0.72f, 0.76f, 0.8f);
            }
            label.SetText(text);
            return label;
        }

        // Copy a widget while its source is switched off, so the copy's Awake runs only after
        // the copy is cleaned (no stale list rows, no inspector listeners that press lobby buttons).
        private static GameObject CopyInactive(Transform source, Transform parent)
        {
            bool wasActive = source.gameObject.activeSelf;
            source.gameObject.SetActive(false);
            try
            {
                return Instantiate(source.gameObject, parent, false);
            }
            finally
            {
                source.gameObject.SetActive(wasActive);
            }
        }

        private static void SilenceAll(GameObject copy)
        {
            foreach (var button in copy.GetComponentsInChildren<HBSButtonBase>(true))
            {
                NativeUi.Silence(button.OnClicked);
                NativeUi.Silence(button.OnDoubleClicked);
            }
        }

        private HBSDropdown AddDropdown(Transform cell, string title, string[] options)
        {
            var copy = CopyInactive(cell, grid);
            copy.name = "coop_" + title.ToLowerInvariant().Replace(' ', '_');
            SilenceAll(copy);
            var dropdown = copy.GetComponentInChildren<HBSDropdown>(true);
            NativeUi.Silence(dropdown.ValueSelectionChanged);
            var template = Traverse.Create(dropdown).Field("_dropdownTemplate").GetValue<CanvasGroup>();
            if (template == null || !template.transform.IsChildOf(copy.transform))
            {
                throw new InvalidOperationException("the dropdown list is not inside the copied cell");
            }
            foreach (var field in new[] { "_content", "_selectedItemContainer" })
            {
                var holder = Traverse.Create(dropdown).Field(field).GetValue<RectTransform>();
                if (holder != null && holder != dropdown.transform && !template.transform.IsChildOf(holder))
                {
                    // Collect first: destroying while enumerating a Transform skips every other child.
                    var rows = holder.Cast<Transform>().ToList();
                    foreach (var row in rows)
                    {
                        DestroyImmediate(row.gameObject);
                    }
                }
            }
            foreach (var text in copy.GetComponentsInChildren<LocalizableText>(true))
            {
                if (text.transform.parent == copy.transform && text.gameObject.activeSelf)
                {
                    text.SetText(title);
                    break;
                }
            }
            copy.SetActive(true);
            dropdown.AddRange(options);
            return dropdown;
        }

        // ---- the settings ---------------------------------------------------------------

        private sealed class Choice
        {
            public HBSDropdown Dropdown;
            public Func<int> Get;
            public Action<int> Set;
            public Func<bool> Editable;
            public bool GuestToo;
        }

        private sealed class Check
        {
            public GameObject Root;
            public HBSToggle Toggle;
            public Func<bool> Get;
            public Action<bool> Set;
            public Func<bool> Editable;
            public bool GuestToo;
            public bool Mine; // each player's own choice, editable by guests too
            public Func<bool> Visible;
        }

        private void AddChoice(Transform cell, string title, string[] options, Func<int> get, Action<int> set, Func<bool> editable, bool guestToo = false)
        {
            var choice = new Choice { Dropdown = AddDropdown(cell, title, options), Get = get, Set = set, Editable = editable, GuestToo = guestToo };
            choice.Dropdown.ValueSelectionChanged.AddListener(() =>
            {
                if (syncing || choice.Dropdown.SelectedIndex < 0)
                {
                    return;
                }
                if (!IsHost || !choice.Editable())
                {
                    Sync();
                    return;
                }
                Change(() => choice.Set(choice.Dropdown.SelectedIndex));
            });
            choices.Add(choice);
        }

        private bool CoopOn => CoopSettings.Enabled;
        private bool IsSkirmish => CoopOn && !CoopSettings.Campaign && CoopSettings.Mission == MissionType.Skirmish;

        private void BuildChoices(Transform cell)
        {
            AddChoice(cell, "Mode", new[] { "Single mission", "Campaign" }, () => CoopSettings.Campaign ? 1 : 0, i => CoopSettings.Campaign = i == 1, () => CoopOn);
            AddChoice(cell, "Mission", CampaignMissions.Labels, () => (int)CoopSettings.Mission, i => CoopSettings.Mission = (MissionType)i, () => CoopOn && !CoopSettings.Campaign);
            AddChoice(cell, "Difficulty", CoopOverlay.DifficultyNames, () => (int)CoopSettings.Difficulty, i => CoopSettings.Difficulty = (Difficulty)i, () => CoopOn);
            AddChoice(cell, "AI lances", new[] { "1 lance", "2 lances" }, () => CoopSettings.AiLanceCount - 1, i => CoopSettings.AiLanceCount = i + 1, () => IsSkirmish);
            AddChoice(cell, "Enemy faction", Factions.Names, () => (int)CoopSettings.EnemyFaction, i =>
            {
                var faction = (EnemyFaction)i;
                CoopSettings.EnemyFaction = !ClanPack.Installed && Factions.Info(faction).Clan ? EnemyFaction.Random : faction;
            }, () => CoopOn);
            AddChoice(cell, "Opposition", CoopOverlay.OppositionNames, () => (int)CoopSettings.Opposition, i => CoopSettings.Opposition = (Opposition)i,
                () => CoopOn && ClanPack.Installed && (CoopSettings.EnemyFaction == EnemyFaction.Random || CoopSettings.EnemyFaction == EnemyFaction.StockLances));
            AddChoice(cell, "Lance role", Factions.RoleNames, () => (int)CoopSettings.Role, i => CoopSettings.Role = (LanceRole)i,
                () => CoopOn && CoopSettings.EnemyFaction != EnemyFaction.StockLances);
            AddChoice(cell, "Era", ForceVariety.EraNames, () => (int)EraSync.Current, i => CoopSettings.Era = (Era)i, () => CoopOn, guestToo: true);
            AddChoice(cell, "AI lance budget", CoopOverlay.BudgetNames, () => Math.Max(0, Array.IndexOf(CoopOverlay.BudgetValues, CoopSettings.BudgetCBills)),
                i => CoopSettings.BudgetCBills = CoopOverlay.BudgetValues[i], () => IsSkirmish);
            AddChoice(cell, "Weather", MatchConditions.WeatherNames, () => (int)CoopSettings.Weather, i => CoopSettings.Weather = (WeatherKind)i, () => CoopOn);
            AddChoice(cell, "Battle area", new[] { "Normal", "Large (x1.5)", "Huge (x2)" }, () => (int)CoopSettings.Size, i => CoopSettings.Size = (MapSize)i, () => CoopOn);
        }

        private void AddCheck(Transform source, string text, Func<bool> get, Action<bool> set, Func<bool> editable, bool guestToo = false, bool mine = false, Func<bool> visible = null)
        {
            var copy = CopyInactive(source, toggleGrid);
            copy.name = "coop_check";
            SilenceAll(copy);
            var toggle = copy.GetComponentInChildren<HBSToggle>(true);
            var label = copy.GetComponentsInChildren<LocalizableText>(true).FirstOrDefault(t => t.gameObject.activeSelf);
            if (label != null)
            {
                label.SetText(text);
                label.fontSize = Mathf.Min(label.fontSize, 15f);
                label.enableWordWrapping = false;
                var rect = label.GetComponent<RectTransform>();
                rect.sizeDelta = new Vector2(285f, rect.sizeDelta.y);
            }
            copy.SetActive(true);
            var check = new Check { Root = copy, Toggle = toggle, Get = get, Set = set, Editable = editable, GuestToo = guestToo, Mine = mine, Visible = visible };
            toggle.OnClicked.AddListener(() =>
            {
                if (syncing)
                {
                    return;
                }
                if ((!IsHost && !check.Mine) || !check.Editable())
                {
                    Sync();
                    return;
                }
                bool value = toggle.IsToggled();
                if (check.Mine)
                {
                    check.Set(value);
                    Sync();
                }
                else
                {
                    Change(() => check.Set(value));
                }
            });
            checks.Add(check);
        }

        private void BuildChecks(Transform source)
        {
            AddCheck(source, $"Allied humans vs AI (up to {CoopSlots.MaxCoopPlayers})", () => CoopSettings.Enabled, v => CoopSettings.Enabled = v,
                () => !(CoopSettings.Enabled && Humans > CoopSlots.MaxVersusPlayers));
            AddCheck(source, "AI field refits (new weapons)", () => CoopSettings.AiRefits, v => CoopSettings.AiRefits = v, () => CoopOn);
            AddCheck(source, "Severe weather", () => CoopSettings.Severe, v => CoopSettings.Severe = v, () => CoopOn && CoopSettings.Weather != WeatherKind.Clear);
            AddCheck(source, "Show all eras in my 'Mech list", () => EraSync.ShowAll, v =>
            {
                EraSync.ShowAll = v;
                LobbyEra.Refresh(lobby);
            }, () => true, guestToo: true, mine: true);
            AddCheck(source, "Let Steam friends join through Steam", () => SteamInvites.FriendsMayJoin, v => SteamInvites.FriendsMayJoin = v, () => true,
                visible: () => SteamBridge.Available);
        }

        private void BuildButtons(HBSButtonBase source)
        {
            buttons.Add(Button(source, "COPY CODE", () => Copy(HostAddress.Code)));
            buttons.Add(Button(source, "COPY IP", () => Copy(HostAddress.PublicAddress)));
            buttons.Add(Button(source, "INVITE", () => SteamInvitePopup.Show()));
            buttons.Add(Button(source, "STAR MAP", () => StarMapWindow.Current?.Show(!StarMapWindow.Current.Shown)));
        }

        private HBSButtonBase Button(HBSButtonBase source, string text, Action onClick)
        {
            var button = NativeUi.CloneButton(source, "coop_button", text, onClick);
            button.transform.SetParent(buttonRow, false);
            button.GetComponent<RectTransform>().sizeDelta = new Vector2(180f, 36f);
            var layout = button.GetComponent<LayoutElement>();
            if (layout != null)
            {
                layout.preferredWidth = 180f;
                layout.preferredHeight = 36f;
                layout.minWidth = -1f;
            }
            foreach (var label in button.GetComponentsInChildren<LocalizableText>(true))
            {
                label.enableAutoSizing = false;
                label.fontSize = 15f;
                label.enableWordWrapping = false;
                label.alignment = TextAlignmentOptions.Center;
                label.margin = Vector4.zero;
                var rect = label.GetComponent<RectTransform>();
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = new Vector2(6f, 0f);
                rect.offsetMax = new Vector2(-6f, 0f);
            }
            return button;
        }

        private static void Copy(string value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                GUIUtility.systemCopyBuffer = value;
            }
        }

        // ---- state ----------------------------------------------------------------------

        private int Humans
        {
            get
            {
                var session = UnityGameInstance.BattleTechGame.NetworkGameInstance?.ActiveSession;
                return session == null ? 1 : session.RemotePlayers.Count + 1;
            }
        }

        private bool IsHost
        {
            get
            {
                if (lobby == null)
                {
                    return false;
                }
                if (lobby.LobbyState == MultiplayerSkirmishLobby.SkirmishLobbyState.LobbyNotLive)
                {
                    return true;
                }
                var state = Traverse.Create(lobby).Field("_state").GetValue<MultiplayerLobbyState>();
                return state != null && state.IsHost();
            }
        }

        // Apply a host change, then do what the IMGUI window did after any change.
        private void Change(Action change)
        {
            var era = CoopSettings.Era;
            change();
            if (CoopSettings.Era != era)
            {
                LobbyEra.Refresh(lobby);
            }
            lobby.RefreshLobbyStatusMessage();
            CoopNotice.SendIfGuestsPresent();
            Sync();
        }

        private void Update()
        {
            try
            {
                Campaign.Tick();
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            if (!Built || lobby == null || Time.unscaledTime - refreshedAt < 0.25f)
            {
                return;
            }
            refreshedAt = Time.unscaledTime;
            Sync();
        }

        private void Sync()
        {
            syncing = true;
            try
            {
                bool host = IsHost;
                foreach (var choice in choices)
                {
                    bool show = host || choice.GuestToo;
                    choice.Dropdown.transform.parent.gameObject.SetActive(show);
                    if (!show)
                    {
                        continue;
                    }
                    bool editable = host && choice.Editable();
                    // Dimmed rather than the game's read-only state, which fades the box and arrow away.
                    var group = choice.Dropdown.transform.parent.GetComponent<CanvasGroup>() ?? choice.Dropdown.transform.parent.gameObject.AddComponent<CanvasGroup>();
                    group.alpha = editable ? 1f : 0.45f;
                    group.interactable = editable;
                    group.blocksRaycasts = editable;
                    if (!editable && choice.Dropdown.DropdownVisible)
                    {
                        choice.Dropdown.HideDropdown();
                    }
                    int index = choice.Get();
                    if (index >= 0 && index < choice.Dropdown.Count && index != choice.Dropdown.SelectedIndex)
                    {
                        choice.Dropdown.SetSelectedItem(index);
                    }
                }
                foreach (var check in checks)
                {
                    bool show = (host || check.GuestToo) && (check.Visible == null || check.Visible())
                                && (!check.GuestToo || host || EraSync.HostEra != Era.Any);
                    check.Root.SetActive(show);
                    if (show && check.Toggle.IsToggled() != check.Get())
                    {
                        check.Toggle.SetToggled(check.Get());
                    }
                }
                notes.SetText(host ? Notes() : GuestNotes());
                string inviteText = host ? InviteText() : "";
                invite.gameObject.SetActive(inviteText.Length > 0);
                invite.SetText(inviteText);
                bool addresses = host && HostAddress.PublicIp != null;
                buttons[0].gameObject.SetActive(addresses);
                buttons[1].gameObject.SetActive(addresses);
                buttons[2].gameObject.SetActive(host && SteamBridge.Available && SteamInvites.FriendsMayJoin && SteamInvites.HostConnect != null);
                buttons[3].gameObject.SetActive(Campaign.On && StarMapWindow.Current != null);
                buttonRow.gameObject.SetActive(buttons.Any(b => b.gameObject.activeSelf));
            }
            finally
            {
                syncing = false;
            }
        }

        private string Notes()
        {
            var lines = new List<string>();
            if (!CoopOn)
            {
                lines.Add("Co-op is off: this lobby plays a normal versus match.");
            }
            else
            {
                if (CoopSettings.Campaign)
                {
                    lines.Add(CampaignNote());
                }
                else if (CoopSettings.Mission != MissionType.Skirmish)
                {
                    lines.Add("Random base-game map and contract; the lobby map is ignored.");
                }
                if (CoopSettings.EnemyFaction != EnemyFaction.StockLances)
                {
                    lines.Add("Lances are generated from every 'Mech the faction fields in the era.");
                }
                if (CoopSettings.Era != Era.Any)
                {
                    lines.Add($"{ForceVariety.EraYears[(int)CoopSettings.Era]}: AI, lobby 'Mech list and store only have 'Mechs in service by then. Owned 'Mechs are kept.");
                }
                lines.Add(CoopSettings.Weather == WeatherKind.Random ? "Random weather suits the map: clear 40% of the time."
                    : CoopSettings.Weather == WeatherKind.Clear ? "No weather effects."
                    : WeatherEffects.Describe(MatchConditions.Preview(CoopSettings.Weather, CoopSettings.Severe)));
                lines.Add("Enemy DLC: " + DlcText());
            }
            var session = UnityGameInstance.BattleTechGame.NetworkGameInstance?.ActiveSession;
            if (session != null && session.RemotePlayers.Count > 1)
            {
                lines.Add("Players: " + string.Join(", ", session.AllPlayers.OrderBy(p => p.PlayerSlot)
                    .Select(p => $"{p.Handle} ({(p.IsHost ? "host" : p.IsReady ? "ready" : "not ready")})").ToArray()));
            }
            return string.Join("\n", lines.ToArray());
        }

        private static string CampaignNote()
        {
            var chosen = Campaign.Chosen;
            var here = CampaignCatalog.Map.Get(Campaign.State?.SystemId);
            string where = here == null ? "No location yet: open the STAR MAP." : $"At {here.Name}.";
            return chosen == null
                ? $"Campaign: {where} No contract chosen; until one is, the Mission setting is played."
                : $"Campaign: {where} Contract: {Campaign.Title(chosen)}, difficulty {chosen.Difficulty}. Set your terms on the STAR MAP.";
        }

        private static string GuestNotes()
        {
            var era = EraSync.HostEra;
            string text = "The host sets up the mission; their settings are posted in the lobby chat.";
            if (Campaign.On)
            {
                text += "\n" + CampaignNote();
            }
            if (era != Era.Any)
            {
                text += $"\nHost's era: {ForceVariety.EraNames[(int)era]} ({ForceVariety.EraYears[(int)era]}). The lobby 'Mech list and your store follow it; 'Mechs you own are kept.";
            }
            return text;
        }

        private static string InviteText()
        {
            if (HostAddress.Router == HostAddress.PortState.Unknown)
            {
                return "";
            }
            string accent = UiSkin.AccentHex;
            var lines = new List<string> { $"<color={accent}>INVITE PLAYERS</color>" };
            if (HostAddress.PublicIp == null)
            {
                lines.Add(HostAddress.Busy ? "Finding your internet address..." : $"<color={UiSkin.BadHex}>Could not find your internet address. See CoopNetwork.log.</color>");
            }
            else
            {
                lines.Add($"Join code <color={accent}>{HostAddress.Code}</color>    Address <color={accent}>{HostAddress.PublicAddress}</color>");
            }
            if (!string.IsNullOrEmpty(HostAddress.LanIp))
            {
                lines.Add($"Same network <color={accent}>{HostAddress.LanIp}:{HostAddress.Port}</color>");
            }
            switch (HostAddress.Router)
            {
                case HostAddress.PortState.Opened:
                    lines.Add($"<color={UiSkin.GoodHex}>Your router opened UDP {HostAddress.Port} automatically.</color>");
                    break;
                case HostAddress.PortState.Checking:
                    lines.Add("Asking your router to open the game port...");
                    break;
                case HostAddress.PortState.RouterRefused:
                case HostAddress.PortState.NoRouterSupport:
                    lines.Add($"<color={UiSkin.BadHex}>Your router didn't open the port. Forward UDP {HostAddress.Port} to this PC, or let your friend host."
                              + (SteamBridge.Available ? " Steam friends can still join through Steam." : "") + "</color>");
                    break;
            }
            lines.Add("Guests use JOIN BY CODE / STEAM on the multiplayer screen.");
            return string.Join("\n", lines.ToArray());
        }

        private string dlcText = "";
        private float dlcCheckedAt = -10f;

        private string DlcText()
        {
            if (Time.realtimeSinceStartup - dlcCheckedAt > 2f)
            {
                dlcCheckedAt = Time.realtimeSinceStartup;
                try
                {
                    dlcText = DlcShare.Describe(DlcShare.Compute(UnityGameInstance.BattleTechGame?.DataManager)) + " (owned by every player)";
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                    dlcText = "unknown";
                }
            }
            return dlcText;
        }

        private static Transform Find(Transform from, string name)
        {
            return from == null ? null : from.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);
        }
    }

    /// <summary>Steam invites as the game's popup: one button per online friend (in BattleTech first).</summary>
    internal static class SteamInvitePopup
    {
        private const int MaxButtons = 4;
        private static GenericPopup popup;
        private static string message;

        public static void Show()
        {
            string connect = SteamInvites.HostConnect;
            if (connect == null)
            {
                return;
            }
            if (NativeUi.Open(popup))
            {
                popup.Abort(forcePool: true);
            }
            var friends = SteamBridge.OnlineFriends();
            NetLog.Event("Steam: " + SteamBridge.FriendCounts);
            var body = new System.Text.StringBuilder();
            if (friends.Count == 0)
            {
                body.AppendLine("No Steam friends online.");
            }
            foreach (var friend in friends.Take(12))
            {
                body.AppendLine(friend.InGame ? $"{friend.Name}  <color={UiSkin.GoodHex}>in BattleTech</color>" : friend.Name);
            }
            if (friends.Count > MaxButtons)
            {
                body.AppendLine($"\nThe first {MaxButtons} have buttons. Invite anyone else from the Steam overlay (Shift+Tab): right-click a friend, Invite to Game.");
            }
            if (message != null)
            {
                body.AppendLine($"\n<color={UiSkin.AccentHex}>{message}</color>");
            }
            var builder = GenericPopupBuilder.Create("Invite Steam friends", body.ToString());
            foreach (var friend in friends.Take(MaxButtons))
            {
                var target = friend;
                builder.AddButton(target.Name, () =>
                {
                    bool sent = SteamBridge.Invite(target.Id, connect);
                    message = sent ? $"Invite sent to {target.Name}." : $"Steam did not send the invite to {target.Name}.";
                    NetLog.Event($"Steam: invite to {target.Name} {(sent ? "sent" : "failed")}");
                    Show();
                }, closeOnPress: false);
            }
            builder.AddButton("Close", () => message = null);
            builder.CancelOnEscape();
            popup = builder.Render();
        }
    }
}
