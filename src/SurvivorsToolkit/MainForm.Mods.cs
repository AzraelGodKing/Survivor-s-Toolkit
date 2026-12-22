using Microsoft.VisualBasic.FileIO;
using static SurvivorsToolkit.Ui;

namespace SurvivorsToolkit;

/// <summary>
/// The MODS tab: every mod in the game's Mods folder and %AppData%\7DaysToDie\Mods, enabled or disabled, with the game
/// and modlists above and problems below. Ticks are only an edit until Save to game moves the folders.
/// </summary>
public sealed partial class MainForm
{
    static readonly string[] Columns = { "Name", "Version", "Author", "Side", "Folder", "Where", "Code", "Load order", "Note" };
    const int NoteColumn = 8, LoadOrderColumn = 7;

    readonly Label _gameText = new() { AutoSize = true, UseMnemonic = false, Tag = "fill" };
    readonly Label _note = new() { AutoSize = true, UseMnemonic = false, MaximumSize = new Size(1100, 0), Visible = false };
    readonly ComboBox _modlist = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240, AccessibleName = "Profile" };
    readonly ListView _list = new() { View = View.Details, FullRowSelect = true, HideSelection = false, Dock = DockStyle.Fill, ShowItemToolTips = true, CheckBoxes = true, AccessibleName = "Installed mods; ticked mods are enabled" };
    readonly TextBox _filter = new() { Width = 170, PlaceholderText = "Filter mods  (Ctrl+F)", AccessibleName = "Filter mods" };
    readonly Label _count = Muted();
    readonly ListView _problems = new() { View = View.Details, FullRowSelect = true, HideSelection = false, Dock = DockStyle.Fill, ShowItemToolTips = true, HeaderStyle = ColumnHeaderStyle.None, AccessibleName = "Problems with the enabled mods" };
    readonly Label _problemCount = Muted();
    readonly ModDetailsPanel _details = new() { Dock = DockStyle.Fill };
    readonly FlowLayoutPanel _bisectBar = new() { AutoSize = true, WrapContents = true, Visible = false, Margin = Padding.Empty };
    readonly Label _bisectText = new() { AutoSize = true, UseMnemonic = false, MaximumSize = new Size(900, 0) };
    Button _save = null!, _undo = null!, _play = null!, _fix = null!;

    readonly SteamLibraries _steam = SteamLibraries.Find();
    LibraryScan? _scan;
    /// <summary>XML conflicts, requirements and game version checks, read once per scan.</summary>
    ModAnalysis? _analysis;
    /// <summary>The mods ticked in the list (their ids), as edited here; Save to game makes the folders match.</summary>
    HashSet<string> _enabled = new();
    readonly EditHistory _history = new();
    List<ModProblem> _found = new();
    bool _dirty, _filling, _busy, _refillQueued;
    /// <summary>What <see cref="_found"/> was worked out for, so refilling the list doesn't redo the checks.</summary>
    (LibraryScan? Scan, HashSet<string> Enabled, EacMode Eac) _checked = (null, new(), default);
    /// <summary>The problems of the mods as they are on disk, worked out with the scan, so the list shows without a wait.</summary>
    (LibraryScan Scan, HashSet<string> Enabled, EacMode Eac, List<ModProblem> Found)? _scanProblems;
    /// <summary>Waits for typing in the filter to stop before the list is refilled.</summary>
    readonly System.Windows.Forms.Timer _filterTimer = new() { Interval = 200 };
    Bisect? _bisect;

    ModlistStore Store => new(AppSettings.ModlistFolder);

    Control BuildModsPage()
    {
        var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(14, 12, 14, 12) };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 70));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 30));

        // ---- Game
        var pick = Btn("Game folder...", (_, _) => PickGameFolder());
        var rescan = SmallBtn("Rescan", async (_, _) => await ScanAsync());
        Button tools = null!;
        tools = SmallBtn("Tools ▾", (_, _) => DropDown(tools, ToolsMenu()));
        _play = Btn("Play", async (_, _) => await PlayAsync(watch: false)).Role(ThemeRole.Accent);
        Button playMore = null!;
        playMore = Btn("▾", async (_, _) => DropDown(playMore, await PlayMenuAsync()));
        playMore.AccessibleName = "More ways to play";
        var test = Btn("Test", async (_, _) => await PlayAsync(watch: true));
        var readLog = Btn("Read the log", (_, _) => OpenLog(watch: false));
        var saves = Btn("Saves...", (_, _) => OpenSaves());
        var server = Btn("Server...", async (_, _) => await OpenServerSync());
        var switchTo = Btn("Switch to it", async (_, _) => { if (PickedModlist() is { } l) await SwitchModlistAsync(l); });
        var saveAs = Btn("Save as...", (_, _) => SaveModlistAs());
        Button more = null!;
        more = Btn("More ▾", (_, _) => DropDown(more, ModlistMenu()));
        Tip(pick, "Pick the game's install folder by hand, when it isn't found through Steam");
        Tip(rescan, "Read every Mods folder again (F5)");
        Tip(tools, "Find the broken mod, install from a zip, verify the game files, backups");
        Tip(_play, "Start the game. EasyAntiCheat is turned off when an enabled mod has code (see Options)");
        Tip(playMore, "Play with or without EasyAntiCheat this once, or start the dedicated server on this PC");
        Tip(test, "Start the game and follow its log: errors and warnings are grouped as they come, with the mod most likely at fault");
        Tip(readLog, "Read the game's last log: errors and warnings grouped, with the mod most likely at fault");
        Tip(saves, "Your saved games, and backups of them");
        Tip(server, "Server sync: compare your mods with a dedicated server's Mods folder (a folder or FTP) and push the ones it needs");
        Tip(_modlist, "Pick a profile to switch to it: exactly its mods are enabled, at once");
        Tip(switchTo, "Enable exactly this profile's mods again (moves the folders now)");
        Tip(saveAs, "Save the ticked mods as a named profile");
        Tip(more, "The profile's own Play settings, a desktop shortcut, import or export, share codes, delete");
        _bisectBar.Controls.Add(_bisectText);
        _bisectBar.Controls.Add(SmallBtn("Problem still there", async (_, _) => await BisectAnswerAsync(true)));
        _bisectBar.Controls.Add(SmallBtn("Problem gone", async (_, _) => await BisectAnswerAsync(false)));
        _bisectBar.Controls.Add(SmallBtn("Stop", async (_, _) => await BisectStopAsync(null)));
        page.Controls.Add(Card("Game", new Control[] { tools, rescan },
            Row(_gameText, pick),
            Row(_play, playMore, test, readLog, saves, server),
            Row(Lbl("Profile"), _modlist, switchTo, saveAs, more),
            Row(_note), Row(_bisectBar)), 0, 0);

        // ---- Mods
        for (var i = 0; i < Columns.Length; i++)
            _list.Columns.Add(Columns[i], (int)(new[] { 250, 80, 130, 80, 170, 90, 60, 80, 200 }[i] * Theme.TextScale));
        _list.ItemCheck += (_, e) =>
        {
            if (_filling) return;
            // While the folders are being moved or read, a tick would be lost when the list is filled again.
            if (_busy) e.NewValue = e.CurrentValue;
            else if (_list.Items[e.Index].Tag is InstalledMod { Locked: true }) e.NewValue = CheckState.Checked;
        };
        _list.ItemChecked += (_, e) => Ticked(e.Item);
        _list.SelectedIndexChanged += (_, _) => ShowDetails();
        _list.ColumnClick += (_, e) => { _sortColumn = e.Column == _sortColumn ? -1 : e.Column; FillList(); };
        _list.ContextMenuStrip = new ContextMenuStrip();
        _list.ContextMenuStrip.Opening += (_, e) => { e.Cancel = !FillRowMenu(_list.ContextMenuStrip); };
        _list.DoubleClick += (_, _) => { if (Selected() is { } m) Ui.Open(this, m.Folder); };
        _filterTimer.Tick += (_, _) => { _filterTimer.Stop(); FillList(); };
        _filter.TextChanged += (_, _) => { _filterTimer.Stop(); _filterTimer.Start(); };
        _filter.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { _filter.Text = ""; e.SuppressKeyPress = true; } };
        Ui.DoubleBuffer(_list);
        Ui.DoubleBuffer(_problems);
        var install = SmallBtn("Install...", (_, _) => PickArchive());
        _undo = SmallBtn("Undo changes", (_, _) => { if (_scan == null) return; _history.Push(_enabled); SetEnabled(EnabledOnDisk()); });
        _save = SmallBtn("Save to game", async (_, _) => await SaveAndRescanAsync()).Role(ThemeRole.Primary);
        Tip(install, "Install a mod from a .zip or a folder (Ctrl+O). You can also drop it, or a download link, onto the window");
        Tip(_undo, "Go back to the mods as they are in the game folders (Ctrl+Z steps back one change at a time)");
        Tip(_save, "Move the folders: ticked mods into Mods, the others into Mods-disabled (Ctrl+S)");
        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2, Margin = Padding.Empty };
        split.Panel1.Controls.Add(_list);
        split.Panel2.Controls.Add(_details);
        var placed = false;
        split.SizeChanged += (_, _) =>
        {
            // Once, when the window has its real size: the details panel keeps its width and the list takes the rest.
            if (placed || split.Width < 600) return;
            placed = true;
            try { split.SplitterDistance = split.Width - (int)(340 * Theme.TextScale); } catch (ArgumentException) { } catch (InvalidOperationException) { }
        };
        _details.NoteChanged += SetNote;
        _details.OpenFolder += m => Ui.Open(this, m.Folder);
        _details.Uninstall += async m => await UninstallAsync(m);
        _details.EditSettings += EditSettings;
        var modsCard = Card("Mods", new Control[] { _count, install, _undo, _save, _filter }, split);
        modsCard.Dock = DockStyle.Fill;
        page.Controls.Add(modsCard, 0, 1);

        // ---- Problems
        _problems.Columns.Add("", (int)(80 * Theme.TextScale));
        _problems.Columns.Add("", (int)(1000 * Theme.TextScale));
        _problems.DoubleClick += (_, _) => SelectProblemMod();
        _problems.SelectedIndexChanged += (_, _) => _fix.Enabled = SelectedProblem()?.Fix is ProblemFix.MoveNestedUp or ProblemFix.VerifyGameFiles;
        _fix = SmallBtn("Fix", async (_, _) => await FixAsync());
        _fix.Enabled = false;
        Tip(_fix, "Fix the selected problem: move a mod's folder up a level, or ask Steam to verify the game files");
        var problemsCard = Card("Problems", new Control[] { _problemCount, _fix }, _problems);
        problemsCard.Dock = DockStyle.Fill;
        page.Controls.Add(problemsCard, 0, 2);

        // One click: picking a profile switches to it.
        _modlist.SelectionChangeCommitted += async (_, _) =>
        {
            if (_modlist.SelectedItem is string n && Store.Get(n) is { } list && !string.Equals(n, _s.Modlist, StringComparison.OrdinalIgnoreCase))
                await SwitchModlistAsync(list);
        };
        return page;
    }

    int _sortColumn = -1;

    // ------------------------------------------------------------ scanning

    async Task ScanAsync()
    {
        if (_busy) return;
        SetBusy(true);
        try { await ScanCoreAsync(); }
        finally { SetBusy(false); }
    }

    /// <summary>
    /// Marks the mods as being moved or read (or not): one piece of that work at a time, so a second click can't move
    /// the same folders while the first is still at it. The buttons that change or use the folders wait meanwhile.
    /// </summary>
    void SetBusy(bool busy)
    {
        _busy = busy;
        UseWaitCursor = busy;
        UpdateButtons();
        if (!busy && _closeWhenIdle) { _closeWhenIdle = false; BeginInvoke(Close); }
    }

    /// <summary>Set when the window was asked to close while the mods were being moved: it closes once they are.</summary>
    bool _closeWhenIdle;

    void UpdateButtons()
    {
        _save.Enabled = _undo.Enabled = _dirty && _bisect == null && !_busy && _scan != null;
        _play.Enabled = _scan != null && !_busy;
    }

    /// <summary>True, and says so, while the mods are being moved or read.</summary>
    bool StillWorking()
    {
        if (!_busy) return false;
        ShowNote("Still working on the mods. Try again in a moment.", Tone.Info);
        return true;
    }

    /// <summary>Reads every Mods folder again; the caller holds <see cref="SetBusy"/>.</summary>
    async Task ScanCoreAsync()
    {
        try
        {
            var (gameFolder, userDataFolder) = (_s.GameFolder, _s.UserDataFolder);
            var install = await Task.Run(() => SevenDays.Detect(_steam, gameFolder, userDataFolder));
            if (install == null)
            {
                _scan = null;
                _analysis = null;
                _gameText.Text = "7 Days to Die was not found through Steam. Press Game folder... and pick its install folder.";
                _gameText.ForeColor = Theme.Of(Tone.Warn);
                _enabled.Clear();
                FillList();
                return;
            }
            var eac = _s.Eac;
            // Everything that reads the mods' files is done here, off the window's thread, once per scan: the side
            // guesses, and the problems of the mods as they are on disk (the XML checks can take a while).
            var (scan, analysis, sides, settings, problems) = await Task.Run(() =>
            {
                var scan = ModLibrary.Scan(install);
                var analysis = ModAnalysis.For(install);
                foreach (var m in scan.Mods) analysis.XmlOf(m);
                var sides = scan.Mods.Where(m => !m.Locked).ToDictionary(m => m.Id, m => ModSides.Of(m, null));
                var settings = scan.Mods.Where(m => ModSettingsStore.FilesOf(m.Folder).Count > 0).Select(m => m.Id).ToHashSet();
                var onDisk = scan.Mods.Where(m => m.Enabled).Select(m => m.Id).ToHashSet();
                return (scan, analysis, sides, settings, (scan, onDisk, eac, Problems.Check(scan, onDisk, eac, analysis)));
            });
            (_scan, _analysis) = (scan, analysis);
            _detected.Clear();
            foreach (var (id, side) in sides) _detected[id] = side;
            _hasSettings = settings;
            _scanProblems = problems;
            _gameText.Text = $"{install.GameFolder}    ·    data: {install.UserDataFolder}{(_analysis?.Game is { } v ? "    ·    game " + v : "")}";
            _gameText.ForeColor = Theme.Of(Tone.Normal);
            _history.Clear();
            SetEnabled(EnabledOnDisk(), dirty: false);
            FillModlists();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(this, "Couldn't read the Mods folders: " + e.Message); }
    }

    HashSet<string> EnabledOnDisk() => _scan?.Mods.Where(m => m.Enabled).Select(m => m.Id).ToHashSet() ?? new();

    void SetEnabled(HashSet<string> ids, bool? dirty = null)
    {
        _enabled = ids;
        if (_scan != null) foreach (var m in _scan.Mods) if (m.Locked && m.Enabled) _enabled.Add(m.Id);
        _dirty = dirty ?? !_enabled.SetEquals(EnabledOnDisk());
        FillList();
    }

    void PickGameFolder()
    {
        using var d = new FolderBrowserDialog { Description = "Pick the 7 Days to Die install folder (the one with 7DaysToDie.exe)", UseDescriptionForTitle = true, SelectedPath = _scan?.Install.GameFolder ?? "" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        if (!SevenDays.LooksLikeGame(d.SelectedPath) && !Confirm(this, $"{d.SelectedPath} has no 7DaysToDie.exe. Use it anyway?", MessageBoxIcon.Warning)) return;
        _s.GameFolder = d.SelectedPath;
        SaveSettings();
        _ = ScanAsync();
    }

    // ------------------------------------------------------------ the list

    void FillList()
    {
        _filling = true;
        _list.BeginUpdate();
        try
        {
            var selected = Selected()?.Id;
            _list.Items.Clear();
            if (_scan == null) { _count.Text = ""; return; }
            var order = _scan.LoadOrder(_enabled).Select((m, i) => (m.Id, i)).ToDictionary(x => x.Id, x => x.i + 1);
            var f = _filter.Text.Trim();
            IEnumerable<InstalledMod> mods = _scan.Mods.Where(m => f.Length == 0
                || m.DisplayName.Contains(f, StringComparison.OrdinalIgnoreCase) || m.FolderName.Contains(f, StringComparison.OrdinalIgnoreCase)
                || (m.Info?.Author.Contains(f, StringComparison.OrdinalIgnoreCase) ?? false) || Note(m).Contains(f, StringComparison.OrdinalIgnoreCase));
            var rows = mods.Select(m => (Mod: m, Cells: new[]
            {
                m.DisplayName, m.Info?.Version ?? "", m.Info?.Author ?? "", m.Locked ? "" : Side(m).Short, m.FolderName,
                m.Location == ModLocation.Game ? "Game" : "AppData", m.HasCode ? "Yes" : "",
                order.TryGetValue(m.Id, out var o) ? o.ToString() : "", Note(m),
            })).ToList();
            rows = _sortColumn switch
            {
                < 0 => rows.OrderByDescending(r => r.Mod.Locked).ThenBy(r => r.Mod.DisplayName, StringComparer.OrdinalIgnoreCase).ToList(),
                LoadOrderColumn => rows.OrderBy(r => r.Cells[LoadOrderColumn].Length == 0 ? int.MaxValue : int.Parse(r.Cells[LoadOrderColumn])).ToList(),
                var c => rows.OrderBy(r => r.Cells[c], StringComparer.OrdinalIgnoreCase).ToList(),
            };
            var problemIds = _found.Where(p => p.ModId != null).GroupBy(p => p.ModId!).ToDictionary(g => g.Key, g => g.Max(p => p.Severity));
            foreach (var (m, cells) in rows)
            {
                var item = new ListViewItem(cells) { Tag = m, Checked = _enabled.Contains(m.Id), UseItemStyleForSubItems = true };
                item.ToolTipText = m.Locked ? "Part of the game; always on" : m.Error ?? $"{Side(m).Label}: {Side(m).Why}";
                if (TagColor(_s.Colours.GetValueOrDefault(m.Key)) is { } tag) item.BackColor = Theme.Blend(Theme.Current.Input, tag, 0.28);
                if (problemIds.TryGetValue(m.Id, out var sev)) item.ForeColor = Theme.Of(sev == Severity.Error ? Tone.Error : Tone.Warn);
                else if (!_enabled.Contains(m.Id)) item.ForeColor = Theme.Current.Muted;
                _list.Items.Add(item);
                if (m.Id == selected) { item.Selected = true; item.Focused = true; }
            }
        }
        finally
        {
            _list.EndUpdate();
            _filling = false;
        }
        UpdateState();
    }

    void Ticked(ListViewItem item)
    {
        if (_filling || item.Tag is not InstalledMod m || m.Locked) return;
        if (item.Checked == _enabled.Contains(m.Id)) return;
        _history.Push(_enabled);
        if (item.Checked) _enabled.Add(m.Id); else _enabled.Remove(m.Id);
        _dirty = !_enabled.SetEquals(EnabledOnDisk());
        item.ForeColor = item.Checked ? Theme.Current.Text : Theme.Current.Muted;
        // The load order column changes for every row after this one; refill once, however many rows were ticked.
        QueueFillList();
    }

    void QueueFillList()
    {
        if (_refillQueued) return;
        _refillQueued = true;
        BeginInvoke(() => { _refillQueued = false; FillList(); });
    }

    void UndoRedo(bool undo)
    {
        var to = undo ? _history.Undo(_enabled) : _history.Redo(_enabled);
        if (to != null) SetEnabled(to);
    }

    /// <summary>Counts, problems, and which buttons can be pressed now.</summary>
    void UpdateState()
    {
        if (_scan == null)
        {
            _found.Clear();
            _problems.Items.Clear();
            _problemCount.Text = "";
            UpdateButtons();
            ShowDetails();
            return;
        }
        var on = _scan.Mods.Count(m => _enabled.Contains(m.Id) && !m.Locked);
        var code = _scan.Mods.Count(m => _enabled.Contains(m.Id) && !m.Locked && m.HasCode);
        _count.Text = $"{on} of {_scan.Mods.Count(m => !m.Locked)} enabled{(code > 0 ? $", {code} with code" : "")}{(_dirty ? "  ·  not saved" : "")}";
        UpdateButtons();

        // Refilling the list (the filter, a sort, a colour) doesn't change the problems; only the ticks, the scan and EAC do.
        if (_checked.Scan == _scan && _checked.Eac == _s.Eac && _checked.Enabled.SetEquals(_enabled)) { ShowDetails(); return; }
        _checked = (_scan, new HashSet<string>(_enabled), _s.Eac);
        var before = _found;
        _found = _scanProblems is { } sp && sp.Scan == _scan && sp.Eac == _s.Eac && sp.Enabled.SetEquals(_enabled)
            ? sp.Found
            : Problems.Check(_scan, _enabled, _s.Eac, _analysis);
        _problems.BeginUpdate();
        _problems.Items.Clear();
        foreach (var p in _found)
            _problems.Items.Add(new ListViewItem(new[] { p.Severity.ToString().ToUpperInvariant(), p.Text })
            {
                Tag = p, ToolTipText = p.Text, UseItemStyleForSubItems = true,
                ForeColor = Theme.Of(p.Severity switch { Severity.Error => Tone.Error, Severity.Warning => Tone.Warn, _ => Tone.Info }),
            });
        if (_found.Count == 0) _problems.Items.Add(new ListViewItem(new[] { "OK", "No problems with the enabled mods." }) { ForeColor = Theme.Of(Tone.Ok), UseItemStyleForSubItems = true });
        _problems.EndUpdate();
        var errors = _found.Count(p => p.Severity == Severity.Error);
        _problemCount.Text = _found.Count == 0 ? "" : $"{errors} error{(errors == 1 ? "" : "s")}, {_found.Count - errors} warning{(_found.Count - errors == 1 ? "" : "s")}";
        _fix.Enabled = false;
        // Problem colours on the rows follow the problems; refill once when they change.
        if (!before.Select(p => p.ModId).SequenceEqual(_found.Select(p => p.ModId)) && !_filling) QueueFillList();
        ShowDetails();
    }

    InstalledMod? Selected() => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as InstalledMod : null;
    ModProblem? SelectedProblem() => _problems.SelectedItems.Count > 0 ? _problems.SelectedItems[0].Tag as ModProblem : null;

    void ShowDetails()
    {
        var m = Selected();
        _details.Show(m, m == null ? null : Note(m), m == null || m.Locked ? null : Side(m), m != null && HasSettings(m));
    }

    void SelectMod(string id)
    {
        if (_filter.TextLength > 0) _filter.Text = "";
        foreach (ListViewItem item in _list.Items)
            if (item.Tag is InstalledMod m && m.Id == id)
            {
                _list.SelectedItems.Clear();
                item.Selected = item.Focused = true;
                item.EnsureVisible();
                _list.Focus();
                return;
            }
    }

    void SelectProblemMod()
    {
        if (SelectedProblem()?.ModId is { } id) SelectMod(id);
    }

    /// <summary>The mods with settings files, found once per scan.</summary>
    HashSet<string> _hasSettings = new();

    bool HasSettings(InstalledMod m) => _hasSettings.Contains(m.Id);

    string Note(InstalledMod m) => _s.Notes.GetValueOrDefault(m.Key) ?? "";

    /// <summary>Each mod's side as guessed from its files, worked out once per scan (the guess reads the mod's files).</summary>
    readonly Dictionary<string, SideInfo> _detected = new();

    /// <summary>The side the player set for a mod, else the guess.</summary>
    SideInfo Side(InstalledMod m) =>
        _s.Sides.TryGetValue(m.Key, out var chosen) ? ModSides.Of(m, chosen) : Detected(m);

    SideInfo Detected(InstalledMod m)
    {
        if (!_detected.TryGetValue(m.Id, out var side)) _detected[m.Id] = side = ModSides.Of(m, null);
        return side;
    }

    ModSettingsStore SettingsStore => new(AppSettings.ModSettingsFolder);

    void EditSettings(InstalledMod m)
    {
        if (ModSettingsStore.FilesOf(m.Folder).Count == 0) { Info(this, $"{m.DisplayName} has no settings files."); return; }
        using var f = new SettingsForm(m, SettingsStore);
        f.ShowDialog(this);
        ShowDetails();
    }

    void SetSide(InstalledMod m, ModSide? side)
    {
        if (side is { } s) _s.Sides[m.Key] = s; else _s.Sides.Remove(m.Key);
        SaveSettings();
        // The choice is by Name, so a copy of the mod in the other Mods folder follows it.
        FillList();
    }

    void SetNote(string key, string note)
    {
        if (note.Length == 0) _s.Notes.Remove(key); else _s.Notes[key] = note;
        SaveSettings();
        foreach (ListViewItem item in _list.Items)
            if (item.Tag is InstalledMod m && m.Key == key) item.SubItems[NoteColumn].Text = note;
    }

    bool FillRowMenu(ContextMenuStrip menu)
    {
        menu.Items.Clear();
        if (Selected() is not { } m) return false;
        menu.Items.Add("Open folder", null, (_, _) => Ui.Open(this, m.Folder));
        if (HasSettings(m)) menu.Items.Add("Edit settings...", null, (_, _) => EditSettings(m));
        if (m.Enabled && !m.Locked) menu.Items.Add("Its lines in the game log", null, (_, _) => OpenLog(watch: false, m.Id));
        if (!m.Locked)
        {
            var side = new ToolStripMenuItem("Side");
            var found = Detected(m);
            var chosen = _s.Sides.TryGetValue(m.Key, out var c) ? c : (ModSide?)null;
            side.DropDownItems.Add(new ToolStripMenuItem($"As detected: {found.Label}", null, (_, _) => SetSide(m, null)) { Checked = chosen == null });
            side.DropDownItems.Add(new ToolStripSeparator());
            foreach (var (s, label) in new[] { (ModSide.Server, "Server only"), (ModSide.Client, "Client only"), (ModSide.Both, "Server and clients") })
                side.DropDownItems.Add(new ToolStripMenuItem(label, null, (_, _) => SetSide(m, s)) { Checked = chosen == s });
            menu.Items.Add(side);
        }
        if (m.Info?.Website is { Length: > 0 } site) menu.Items.Add("Open website", null, (_, _) => Ui.Open(this, site.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? site : "https://" + site));
        menu.Items.Add("Note...", null, (_, _) => { if (Ask(this, "Note", $"Your note on {m.DisplayName}:", Note(m), multiline: true) is { } n) { SetNote(m.Key, n); ShowDetails(); } });
        var colour = new ToolStripMenuItem("Colour");
        foreach (var (name, _) in Tags)
            colour.DropDownItems.Add(new ToolStripMenuItem(name, null, (_, _) => { _s.Colours[m.Key] = name; SaveSettings(); FillList(); }) { Checked = _s.Colours.GetValueOrDefault(m.Key) == name });
        colour.DropDownItems.Add(new ToolStripSeparator());
        colour.DropDownItems.Add("None", null, (_, _) => { _s.Colours.Remove(m.Key); SaveSettings(); FillList(); });
        menu.Items.Add(colour);
        if (m.NestedFolder != null) menu.Items.Add("Fix: move its folder up a level", null, async (_, _) => await FixNestedAsync(m));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Uninstall (to the Recycle Bin)...", null, async (_, _) => await UninstallAsync(m)) { Enabled = !m.Locked });
        Theme.StyleMenu(menu);
        return true;
    }

    // ------------------------------------------------------------ saving, installing, removing

    bool CanChangeFiles()
    {
        if (!GameRunner.IsRunning()) return true;
        Error(this, "7 Days to Die is running. Close it first: mods can't be moved while the game has them open.");
        return false;
    }

    async Task SaveAndRescanAsync()
    {
        if (!_dirty || StillWorking()) return;
        await SaveToGameAsync();
        await ScanAsync();
    }

    /// <summary>
    /// Moves the folders to match the ticks, off the window's thread: backing up a save and moving big mods can take a
    /// while, and the window keeps responding meanwhile. False when nothing could be saved.
    /// </summary>
    async Task<bool> SaveToGameAsync()
    {
        if (_scan == null || StillWorking() || !CanChangeFiles()) return false;
        SetBusy(true);
        try { return await SaveToGameCoreAsync(); }
        finally { SetBusy(false); }
    }

    /// <summary><see cref="SaveToGameAsync"/> for work that already holds <see cref="SetBusy"/>.</summary>
    async Task<bool> SaveToGameCoreAsync()
    {
        if (_scan == null) return false;
        var (scan, enabled, backup) = (_scan, new HashSet<string>(_enabled), _s.BackupSaveBeforeModChange && _bisect == null);
        try
        {
            var backupError = await Task.Run(() =>
            {
                string? error = null;
                if (backup && ModLibrary.Changes(scan, enabled).Count > 0)
                {
                    try { Saves.BackupNewest(scan.Install, AppSettings.SaveBackupFolder); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = e.Message; }
                }
                ModLibrary.Apply(scan, enabled);
                return error;
            });
            if (backupError != null) Error(this, "Couldn't back up the newest save: " + backupError + "\n\nThe mods were changed anyway.");
            _dirty = false;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error(this, "Not every mod could be moved: " + e.Message + "\n\nThe list is read again to show where each mod is now.");
            return false;
        }
    }

    /// <summary>
    /// Closing with unsaved ticks: the folders are moved in the background while the window stays responsive, and it
    /// closes once they are. When they couldn't all be moved it stays open, so the list shows where each mod is now.
    /// </summary>
    async Task SaveThenCloseAsync()
    {
        ShowNote("Saving your changes to the game, then closing...", Tone.Info);
        if (await SaveToGameAsync()) { Close(); return; }
        _restartAfterUpdate = false;
        ShowNote("", Tone.Normal);
        await ScanAsync();
    }

    void PickArchive()
    {
        using var d = new OpenFileDialog { Title = "Install a mod", Filter = "Mod archives (*.zip)|*.zip|All files|*.*", Multiselect = true };
        if (d.ShowDialog(this) == DialogResult.OK) _ = InstallAsync(d.FileNames);
    }

    async Task InstallAsync(string[] paths)
    {
        if (_scan == null) { Error(this, "Find the game first (Game folder...)."); return; }
        if (StillWorking() || !CanChangeFiles()) return;
        var lines = new List<string>();
        SetBusy(true);
        try
        {
            if (_dirty)
            {
                if (!await SaveToGameCoreAsync()) return;
                // The folders just moved: install against where the mods are now.
                await ScanCoreAsync();
            }
            if (_scan == null) return;
            var target = _s.InstallToUserData ? _scan.Install.UserMods : _scan.Install.GameMods;
            if (_s.BackupSaveBeforeModChange && await BackUpSaveAsync() is { } saved) lines.Add("Newest save backed up to " + saved);
            UseWaitCursor = true;
            var store = SettingsStore;
            foreach (var p in paths)
            {
                try
                {
                    var scan = _scan;
                    if (scan == null) break;
                    var done = await Task.Run(() => ModInstaller.Install(p, scan, target, AppSettings.BackupFolder).Select(d => (d, Kept: store.Restore(d.Key, d.Folder))).ToList());
                    foreach (var (d, kept) in done)
                    {
                        lines.Add((d.Replaced != null ? "Updated " : "Installed ") + d.Name + (d.Replaced != null ? " (the old copy is zipped in the mod backups)" : "")
                            + (kept.Count > 0 ? $"; your settings put back in {string.Join(", ", kept)}" : ""));
                    }
                    await ScanCoreAsync();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException)
                {
                    lines.Add($"{Path.GetFileName(p)}: {e.Message}");
                }
            }
        }
        finally { SetBusy(false); }
        ShowNote(string.Join("\n", lines), lines.Any(l => l.Contains(": ")) ? Tone.Warn : Tone.Ok);
    }

    async Task AskLinkAsync()
    {
        var clip = Clipboard.ContainsText() && ModDownloader.IsLink(Clipboard.GetText().Trim()) ? Clipboard.GetText().Trim() : "";
        var link = Ask(this, "Install from a link", "Link to the mod's .zip, or to its GitHub repository or release page:", clip);
        if (string.IsNullOrWhiteSpace(link)) return;
        await InstallFromLinkAsync(link);
    }

    bool _downloading;

    /// <summary>Downloads a mod's zip from a link (a GitHub page resolves to its release zip) and installs it.</summary>
    async Task InstallFromLinkAsync(string link)
    {
        if (_scan == null) { Error(this, "Find the game first (Game folder...)."); return; }
        if (_downloading) { Info(this, "A download is already running."); return; }
        if (StillWorking()) return;
        if (!ModDownloader.IsLink(link)) { Error(this, $"{link} is not an http or https link."); return; }
        if (!CanChangeFiles()) return;
        _downloading = true;
        string? file = null;
        try
        {
            ShowNote("Downloading " + link + " ...", Tone.Info);
            // A few times a second is plenty: each new note lays the page out again.
            var shownAt = 0L;
            var progress = new Progress<(long Done, long? Total)>(p =>
            {
                if (Environment.TickCount64 - shownAt < 200 && p.Done != p.Total) return;
                shownAt = Environment.TickCount64;
                ShowNote($"Downloading {link}  {Display.Size(p.Done)}{(p.Total is { } t ? " of " + Display.Size(t) : "")}", Tone.Info);
            });
            file = await ModDownloader.DownloadAsync(await ModDownloader.ResolveAsync(link, ModDownloader.Api), ModDownloader.Http, progress);
            await InstallAsync(new[] { file });
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            ShowNote("", Tone.Normal);
            Error(this, "Couldn't download the mod: " + e.Message);
        }
        finally
        {
            if (file != null) ModDownloader.CleanUp(file);
            _downloading = false;
        }
    }

    async Task CheckModUpdatesAsync()
    {
        if (_scan == null) return;
        var withRepo = _scan.Mods.Count(m => !m.Locked && ModUpdates.RepoOf(m.Info?.Website) != null);
        if (withRepo == 0) { Info(this, "None of your mods has a GitHub repository as its Website, so there is nowhere to look for updates."); return; }
        List<ModUpdate> found;
        try
        {
            UseWaitCursor = true;
            ShowNote($"Looking for updates of {withRepo} mod{(withRepo == 1 ? "" : "s")} on GitHub...", Tone.Info);
            found = await ModUpdates.CheckAsync(_scan.Mods, (u, ct) => ModDownloader.Api.GetStringAsync(u, ct));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            ShowNote("", Tone.Normal);
            Error(this, "Couldn't read GitHub: " + e.Message);
            return;
        }
        finally { UseWaitCursor = false; }
        if (found.Count == 0) { ShowNote($"Your {withRepo} mod{(withRepo == 1 ? " from GitHub is" : "s from GitHub are")} up to date.", Tone.Ok); return; }
        ShowNote($"{found.Count} mod update{(found.Count == 1 ? "" : "s")} on GitHub.", Tone.Info);
        using var f = new ModUpdatesForm(found);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        foreach (var u in f.Picked)
            if (u.ZipUrl != null) await InstallFromLinkAsync(u.ZipUrl);
            else Ui.Open(this, u.PageUrl);
    }

    async Task UninstallAsync(InstalledMod m)
    {
        if (m.Locked || StillWorking() || !CanChangeFiles()) return;
        if (!Confirm(this, $"Uninstall {m.DisplayName}? Its folder goes to the Recycle Bin.\n\n{m.Folder}")) return;
        // A big mod takes a while to go to the Recycle Bin; the shell's own dialogs need a thread of their own.
        SetBusy(true);
        try
        {
            await Ui.RunSta(() => FileSystem.DeleteDirectory(m.Folder, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin));
            await ScanCoreAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Error(this, $"Couldn't remove {m.FolderName}: {e.Message}");
            await ScanCoreAsync();
        }
        finally { SetBusy(false); }
    }

    async Task FixAsync()
    {
        switch (SelectedProblem())
        {
            case { Fix: ProblemFix.MoveNestedUp, ModId: { } id } when _scan?.ById(id) is { } m:
                await FixNestedAsync(m);
                break;
            case { Fix: ProblemFix.VerifyGameFiles }:
                Ui.Open(this, "steam://validate/" + SevenDays.AppId);
                break;
        }
    }

    async Task FixNestedAsync(InstalledMod m)
    {
        if (StillWorking() || !CanChangeFiles()) return;
        SetBusy(true);
        try
        {
            var now = await Task.Run(() => ModLibrary.FixNested(m, AppSettings.BackupFolder));
            ShowNote($"Moved {Path.GetFileName(now)} up a level: it is now {now}", Tone.Ok);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(this, e.Message); }
        try { await ScanCoreAsync(); }
        finally { SetBusy(false); }
    }

    void ShowNote(string text, Tone tone)
    {
        _note.Text = text;
        _note.ForeColor = Theme.Of(tone);
        _note.Visible = text.Length > 0;
    }

    // ------------------------------------------------------------ playing and the log

    /// <summary>Backs up the newest save before mods change (Options > Play), off the window's thread: a save can be hundreds of MB to zip. Returns the zip, or null.</summary>
    async Task<string?> BackUpSaveAsync()
    {
        if (_scan == null) return null;
        var install = _scan.Install;
        try
        {
            UseWaitCursor = true;
            return await Task.Run(() => Saves.BackupNewest(install, AppSettings.SaveBackupFolder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error(this, "Couldn't back up the newest save: " + e.Message + "\n\nThe mods are changed anyway.");
            return null;
        }
        finally { UseWaitCursor = false; }
    }

    /// <summary>The Play menu; the dedicated server is looked for off the window's thread (Steam's library folders can be on a sleeping disk).</summary>
    async Task<ContextMenuStrip> PlayMenuAsync()
    {
        var (scan, folder, file) = (_scan, _s.ServerFolder, _s.ServerConfigFile);
        var (server, hasConfig) = scan == null ? (null, false) : await Task.Run(() =>
        {
            var found = DedicatedServer.Find(_steam, folder, scan.Install);
            return (found, found != null && File.Exists(found.ConfigPath(file)));
        });
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Play with EasyAntiCheat", null, async (_, _) => await PlayAsync(watch: false, EacMode.On)) { Enabled = _scan != null });
        menu.Items.Add(new ToolStripMenuItem("Play without EasyAntiCheat", null, async (_, _) => await PlayAsync(watch: false, EacMode.Off)) { Enabled = _scan != null });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Start the dedicated server", null, async (_, _) => await StartServerAsync(server!)) { Enabled = server != null, ToolTipText = server == null ? "No dedicated server found (Options > Dedicated server)" : server.Folder });
        menu.Items.Add(new ToolStripMenuItem($"Open {_s.ServerConfigFile}", null, (_, _) => Ui.Open(this, server!.ConfigPath(_s.ServerConfigFile))) { Enabled = hasConfig });
        menu.Items.Add(new ToolStripMenuItem("Open the server's Mods folder", null, (_, _) => { Directory.CreateDirectory(server!.Mods); Ui.Open(this, server.Mods); }) { Enabled = server != null });
        return menu;
    }

    /// <summary>Starts the server the Play menu found; backing up its config and starting it is done off the window's thread.</summary>
    async Task StartServerAsync(ServerInstall server)
    {
        try
        {
            var backup = await Task.Run(() => GameRunner.StartServer(server, _s));
            ShowNote($"Starting the dedicated server ({server.Folder}).{(backup != null ? $" {_s.ServerConfigFile} backed up to {backup}" : "")}", Tone.Ok);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Error(this, "Couldn't start the server: " + e.Message); }
    }

    /// <summary>Starts the dedicated server without a note of its own, for the scheduled restarts; false when there is none.</summary>
    bool StartServerQuietly()
    {
        var install = _scan?.Install ?? SevenDays.Detect(_steam, _s.GameFolder, _s.UserDataFolder);
        if (DedicatedServer.Find(_steam, _s.ServerFolder, install) is not { } server) return false;
        GameRunner.StartServer(server, _s);
        return true;
    }

    async Task PlayAsync(bool watch, EacMode? eac = null)
    {
        if (_scan == null) { Error(this, "Find the game first (Game folder...)."); return; }
        if (StillWorking()) return;
        if (GameRunner.IsRunning()) { Error(this, "7 Days to Die is already running."); return; }
        if (_dirty)
        {
            var r = MessageBox.Show(this, "Save your changes to the game before playing?\n\nNo plays with the mods as they are in the folders now.", "Survivor's Toolkit", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return;
            if (r == DialogResult.Yes) { if (!await SaveToGameAsync()) return; await ScanAsync(); if (_scan == null) return; }
        }
        if (_found.Any(p => p.Severity == Severity.Error) && !Confirm(this, "The enabled mods have problems (see Problems). Play anyway?", MessageBoxIcon.Warning)) return;
        try
        {
            var scan = _scan;
            var profile = CurrentProfile();
            var r = await Task.Run(() => GameRunner.Play(scan, _s, _steam.SteamFolder, profile, eac));
            ShowNote($"Starting 7 Days to Die. {r.Why}.{(r.SaveBackup != null ? " Newest save backed up to " + r.SaveBackup : "")}", Tone.Ok);
            if (watch) OpenLog(watch: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Error(this, "Couldn't start the game: " + e.Message); }
    }

    /// <param name="modId">Opens on every line of the log, filtered to this mod.</param>
    void OpenLog(bool watch, string? modId = null)
    {
        if (_scan == null) return;
        var log = SevenDays.LatestLog(_scan.Install);
        if (log == null && !watch) { Error(this, $"No game log found yet. The game writes it to {Path.Combine(_scan.Install.UserDataFolder, "logs")} once it has run."); return; }
        new LogForm(_scan, watch, id => { Activate(); SelectMod(id); }, modId).Show(this);
    }

    /// <summary>
    /// At start-up: when the game is a different build than the one last seen, say so once and name the enabled mods
    /// most likely to break - the ones with code first, since the game's own DLLs changed under them.
    /// </summary>
    async Task<bool> NoteGameUpdateAsync()
    {
        if (_scan == null || _analysis == null) return false;
        var (scan, analysis) = (_scan, _analysis);
        var now = await Task.Run(() => GameUpdate.Current(_steam, scan.Install, analysis));
        var warning = GameUpdate.Check(_s.SeenGameBuild, now, scan.Mods, analysis);
        if (now.Known && (_s.SeenGameBuild == null || warning.Updated)) { _s.SeenGameBuild = now; SaveSettings(); }
        if (warning.Note is not { } note) return false;
        ShowNote(note, Tone.Warn);
        return true;
    }

    /// <summary>The crash helper: the last log read down to "it looks like this mod".</summary>
    async Task OpenCrashHelperAsync()
    {
        if (_scan == null) return;
        var scan = _scan;
        UseWaitCursor = true;
        CrashReport report;
        try { report = await Task.Run(() => Crash.Check(scan.Install, scan.Mods)); }
        finally { UseWaitCursor = false; }
        _s.SeenCrashLog = CrashKey(report);
        SaveSettings();
        new CrashForm(report, _scan, () => OpenLog(watch: false, report.SuspectModId), id => { Activate(); SelectMod(id); }).Show(this);
    }

    /// <summary>Which log a crash note was about, so the same crash isn't pointed out twice.</summary>
    static string? CrashKey(CrashReport report) => report.LogPath == null ? null : report.LogPath + "|" + report.Written.Ticks;

    /// <summary>
    /// At start-up: when the last session ended badly and it hasn't been mentioned yet, say so once, and say whether
    /// it did. The helper itself is a click away in Tools; nothing is opened over the player's window.
    /// </summary>
    async Task<bool> NoteLastCrashAsync()
    {
        if (_scan == null) return false;
        var scan = _scan;
        try
        {
            // A long log takes a while to read and sort out, so it is done off the window's thread.
            var report = await Task.Run(() => Crash.Check(scan.Install, scan.Mods));
            if (!report.Crashed || CrashKey(report) is not { } key || key == _s.SeenCrashLog) return false;
            _s.SeenCrashLog = key;
            SaveSettings();
            var mod = report.SuspectModId is { } id ? scan.Mods.FirstOrDefault(m => m.Id == id)?.DisplayName : null;
            ShowNote($"The game's last session ended badly{(mod != null ? $", and most of the errors point at {mod}" : "")}. Tools > What went wrong last time has the details.", Tone.Warn);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return false;
    }

    // ------------------------------------------------------------ modlists

    void FillModlists()
    {
        _filling = true;
        try
        {
            _modlist.Items.Clear();
            _modlist.Items.Add(Modlist.VanillaName);
            foreach (var l in Store.All()) _modlist.Items.Add(l.Name);
            var pick = _modlist.Items.Cast<string>().FirstOrDefault(n => string.Equals(n, _s.Modlist, StringComparison.OrdinalIgnoreCase));
            if (pick != null) _modlist.SelectedItem = pick;
            else if (_modlist.Items.Count > 1) _modlist.SelectedIndex = 1;
        }
        finally { _filling = false; }
    }

    Modlist? PickedModlist() => _modlist.SelectedItem is string n ? Store.Get(n) : null;

    /// <summary>The picked profile when it is a saved one (not Vanilla), for the menu items that change or share it.</summary>
    Modlist? PickedSavedModlist() => PickedModlist() is { } l && !Modlist.IsVanilla(l.Name) ? l : null;

    /// <summary>The profile last switched to, whose Play settings Play uses.</summary>
    Modlist? CurrentProfile() => _s.Modlist is { } n ? Store.Get(n) : null;

    async Task SwitchModlistAsync(Modlist list)
    {
        if (_scan == null) return;
        if (!await TrySwitchAsync(list)) FillModlists();
    }

    async Task<bool> TrySwitchAsync(Modlist list)
    {
        if (_scan == null || StillWorking() || !CanChangeFiles()) return false;
        if (_dirty && !Confirm(this, $"Your ticks aren't saved to the game. Switch to \"{list.Name}\" anyway? They are lost (Ctrl+Z brings them back).")) return false;
        var (_, missing) = list.Match(_scan);
        if (missing.Count > 0 && !Confirm(this, $"{missing.Count} mod{(missing.Count == 1 ? " in this profile isn't" : "s in this profile aren't")} installed:\n\n{string.Join("\n", missing.Take(15).Select(e => "  " + (e.DisplayName ?? e.Name)))}{(missing.Count > 15 ? "\n  ..." : "")}\n\nSwitch anyway, with the rest?")) return false;
        _history.Push(_enabled);
        _enabled = list.EnabledIds(_scan);
        _dirty = true;
        if (await SaveToGameAsync())
        {
            var (eac, options) = list.PlaySettings(_s);
            var own = list.Eac != null || list.LaunchOptions != null ? $" Play uses its own settings: EAC {eac}{(options.Length > 0 ? ", " + options : "")}." : "";
            ShowNote($"Switched to \"{list.Name}\".{own}", Tone.Ok);
        }
        _s.Modlist = list.Name;
        SaveSettings();
        await ScanAsync();
        return true;
    }

    void SaveModlistAs()
    {
        if (_scan == null) return;
        var old = PickedSavedModlist();
        var name = Ask(this, "Save profile", "Name for a profile of the ticked mods:", old?.Name ?? "");
        if (string.IsNullOrWhiteSpace(name)) return;
        if (Modlist.IsVanilla(name)) { Error(this, $"\"{name}\" is the built-in profile with no mods; pick another name."); return; }
        var existing = Store.Get(name);
        if (existing != null && !Confirm(this, $"Replace the profile \"{name}\"?")) return;
        var list = Modlist.From(name, _scan.LoadOrder(_enabled));
        // Replacing a profile's mods keeps its Play settings.
        list.Eac = existing?.Eac;
        list.LaunchOptions = existing?.LaunchOptions;
        SaveModlist(list);
    }

    void SaveModlist(Modlist list)
    {
        try
        {
            Store.Save(list);
            _s.Modlist = list.Name;
            SaveSettings();
            FillModlists();
            ShowNote($"Saved the profile \"{list.Name}\" ({list.Mods.Count} mods).", Tone.Ok);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(this, "Couldn't save the profile: " + e.Message); }
    }

    ContextMenuStrip ModlistMenu()
    {
        var menu = new ContextMenuStrip();
        var picked = PickedSavedModlist();
        menu.Items.Add(new ToolStripMenuItem("Play settings for this profile...", null, (_, _) => EditProfilePlay(picked!)) { Enabled = picked != null });
        menu.Items.Add(new ToolStripMenuItem("Create a desktop shortcut that plays it...", null, (_, _) => CreateShortcut(PickedModlist()!)) { Enabled = PickedModlist() != null });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Import from a file...", null, (_, _) =>
        {
            using var d = new OpenFileDialog { Title = "Import a profile", Filter = "Profiles (*.json)|*.json|All files|*.*" };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            try { SaveModlist(Modlist.Parse(File.ReadAllText(d.FileName), Path.GetFileNameWithoutExtension(d.FileName))); }
            catch (Exception e) when (e is FormatException or IOException) { Error(this, e.Message); }
        });
        menu.Items.Add(new ToolStripMenuItem("Export to a file...", null, (_, _) =>
        {
            using var d = new SaveFileDialog { Title = "Export the profile", Filter = "Profiles (*.json)|*.json", FileName = Backups.Safe(picked!.Name) + ".json" };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            try { File.WriteAllText(d.FileName, picked.ToJson()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(this, e.Message); }
        }) { Enabled = picked != null });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Copy share code", null, (_, _) =>
        {
            Clipboard.SetText(picked!.ToShareCode());
            ShowNote($"Copied a share code for \"{picked.Name}\". Paste it in a chat; your friend uses More > Add from a share code.", Tone.Ok);
        }) { Enabled = picked != null });
        menu.Items.Add("Add from a share code...", null, (_, _) =>
        {
            var code = Ask(this, "Add a profile", $"Paste the share code ({Modlist.SharePrefix}...):", Clipboard.ContainsText() && Clipboard.GetText().StartsWith(Modlist.SharePrefix) ? Clipboard.GetText() : "");
            if (string.IsNullOrWhiteSpace(code)) return;
            try
            {
                var list = Modlist.FromShareCode(code);
                if (Ask(this, "Add a profile", "Name for it:", list.Name) is { Length: > 0 } name) { list.Name = name; SaveModlist(list); }
            }
            catch (FormatException e) { Error(this, e.Message); }
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Delete this profile...", null, (_, _) =>
        {
            if (!Confirm(this, $"Delete the profile \"{picked!.Name}\"? Mods aren't touched.")) return;
            Store.Delete(picked.Name);
            FillModlists();
        }) { Enabled = picked != null });
        return menu;
    }

    void EditProfilePlay(Modlist list)
    {
        using var f = new ProfilePlayForm(list);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        list.Eac = f.Eac;
        list.LaunchOptions = f.LaunchOptions;
        SaveModlist(list);
    }

    void CreateShortcut(Modlist list)
    {
        try
        {
            var lnk = Shortcut.CreateOnDesktop($"7DTD - {list.Name}", $"play \"{list.Name}\"", $"Switch to the profile {list.Name} and start 7 Days to Die");
            ShowNote($"Made a desktop shortcut: {lnk}. It switches to \"{list.Name}\" and starts the game.", Tone.Ok);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException) { Error(this, "Couldn't make the shortcut: " + e.Message); }
    }

    // ------------------------------------------------------------ tools

    ContextMenuStrip ToolsMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem("Find the broken mod for me...", null, async (_, _) => await BisectStartAsync()) { Enabled = _scan != null && _bisect == null });
        menu.Items.Add("Install a mod from a zip...", null, (_, _) => PickArchive());
        menu.Items.Add(new ToolStripMenuItem("Install a mod from a link...", null, async (_, _) => await AskLinkAsync()) { Enabled = _scan != null });
        menu.Items.Add(new ToolStripMenuItem("Check mods for updates on GitHub...", null, async (_, _) => await CheckModUpdatesAsync()) { Enabled = _scan != null });
        menu.Items.Add(new ToolStripMenuItem("Make an XML tweak mod...", null, (_, _) => OpenTweaks()) { Enabled = _scan != null });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Server sync...", null, async (_, _) => await OpenServerSync()) { Enabled = _scan != null });
        menu.Items.Add("Server panel and console...", null, (_, _) => OpenServerConsole());
        menu.Items.Add("Save the server's log to files...", null, (_, _) => OpenServerLog());
        menu.Items.Add(new ToolStripMenuItem("What went wrong last time?", null, async (_, _) => await OpenCrashHelperAsync()) { Enabled = _scan != null });
        menu.Items.Add(new ToolStripMenuItem("Export a client pack for players...", null, async (_, _) => await ExportClientPackAsync()) { Enabled = _scan != null });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Open the game's Mods folder", null, (_, _) => { Directory.CreateDirectory(_scan!.Install.GameMods); Ui.Open(this, _scan.Install.GameMods); }) { Enabled = _scan != null });
        menu.Items.Add(new ToolStripMenuItem("Open the AppData Mods folder", null, (_, _) => { Directory.CreateDirectory(_scan!.Install.UserMods); Ui.Open(this, _scan.Install.UserMods); }) { Enabled = _scan != null });
        menu.Items.Add("Open the mod backups", null, (_, _) => { Directory.CreateDirectory(AppSettings.BackupFolder); Ui.Open(this, AppSettings.BackupFolder); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Verify the game files in Steam", null, (_, _) => Ui.Open(this, "steam://validate/" + SevenDays.AppId));
        return menu;
    }

    /// <summary>Server sync and the client pack go by the mods on disk; unsaved ticks are saved first.</summary>
    async Task<bool> SavedForServerAsync()
    {
        if (!_dirty) return true;
        if (!Confirm(this, "Your ticks aren't saved to the game yet. Save them first? Server sync and the client pack use the enabled mods.")) return false;
        return await SaveToGameAsync();
    }

    async Task OpenServerSync()
    {
        if (_scan == null) return;
        if (_dirty) { if (!await SavedForServerAsync()) return; await ScanAsync(); }
        if (_scan == null) return;
        new ServerForm(_s, _scan, Side, SaveSettings).Show(this);
    }

    /// <summary>The server panel: status over telnet and the admin console. It needs no mod scan, so it always opens.</summary>
    void OpenServerConsole()
    {
        if (!Raise<ServerConsoleForm>()) new ServerConsoleForm(_s, SaveSettings, ServerConfig, StartServerQuietly, OpenServerLog).Show(this);
    }

    /// <summary>Saving the server's log to daily files. It needs no mod scan either.</summary>
    void OpenServerLog()
    {
        if (!Raise<ServerLogForm>()) new ServerLogForm(_s, SaveSettings, LocalServer).Show(this);
    }

    /// <summary>The dedicated server on this PC, or null.</summary>
    ServerInstall? LocalServer() =>
        DedicatedServer.Find(_steam, _s.ServerFolder, _scan?.Install ?? SevenDays.Detect(_steam, _s.GameFolder, _s.UserDataFolder));

    async Task OpenServerSyncFromHeader()
    {
        if (!HasGame() || Raise<ServerForm>()) return;
        await OpenServerSync();
    }

    void OpenSaves()
    {
        if (HasGame() && !Raise<SavesForm>()) new SavesForm(_scan!.Install).Show(this);
    }

    void OpenTweaks()
    {
        if (HasGame() && !Raise<TweakForm>()) new TweakForm(_scan!.Install, ScanAsync).Show(this);
    }

    async Task ExportClientPackAsync()
    {
        if (_scan == null) return;
        if (_dirty) { if (!await SavedForServerAsync()) return; await ScanAsync(); }
        if (_scan == null) return;
        var mods = ClientPack.ClientMods(_scan, Side);
        if (mods.Count == 0) { Info(this, "No enabled mod is for players (Client only, or Server + clients), so there is nothing to pack. The Side column says which are."); return; }
        var name = _s.Modlist is { } p && !Modlist.IsVanilla(p) ? p : "Server mods";
        using var d = new SaveFileDialog { Title = "Export a client pack", Filter = "Zip files (*.zip)|*.zip", FileName = Backups.Safe(name) + " - client pack.zip" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            UseWaitCursor = true;
            var count = await Task.Run(() => ClientPack.Create(mods, d.FileName, name));
            ShowNote($"Made a client pack of {count} mod{(count == 1 ? "" : "s")}: {d.FileName}. Players drop it on Survivor's Toolkit, or unzip it into their game folder.", Tone.Ok);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(this, "Couldn't make the client pack: " + e.Message); }
        finally { UseWaitCursor = false; }
    }

    async Task BisectStartAsync()
    {
        if (_scan == null || StillWorking() || !CanChangeFiles()) return;
        if (_dirty && !await SaveToGameAsync()) return;
        await ScanAsync();
        if (_scan == null) return;
        var suspects = _scan.LoadOrder().Where(m => !m.Locked).Select(m => m.Id).ToList();
        if (suspects.Count < 2) { Info(this, "Finding the broken mod needs at least two enabled mods."); return; }
        if (!Confirm(this, $"This finds which of your {suspects.Count} enabled mods causes a problem, in about {(int)Math.Ceiling(Math.Log2(suspects.Count))} rounds.\n\n" +
            "Each round turns on half of the suspects. Start the game, see whether the problem happens, close the game, then press Problem still there or Problem gone.\n\n" +
            "Your mods are put back the way they are now at the end, or when you press Stop.")) return;
        _bisect = new Bisect(EnabledOnDisk(), suspects);
        await BisectApplyAsync();
    }

    async Task BisectApplyAsync()
    {
        if (_scan == null || _bisect == null) return;
        var locked = _scan.Mods.Where(m => m.Locked).Select(m => m.Id);
        _enabled = _bisect.EnabledThisRound(locked);
        _dirty = true;
        if (!await SaveToGameAsync()) { _bisect = null; _bisectBar.Visible = false; await ScanAsync(); return; }
        await ScanAsync();
        _bisectText.Text = $"Finding the broken mod: round {_bisect.Round}, about {_bisect.RoundsLeft} to go. {_bisect.Testing.Count} of {_bisect.Suspects.Count} suspects are on. Play, check, close the game, then:";
        _bisectBar.Visible = true;
    }

    async Task BisectAnswerAsync(bool problemHappened)
    {
        if (_bisect == null || StillWorking()) return;
        if (!CanChangeFiles()) return;
        _bisect.Answer(problemHappened);
        if (_bisect.Done) await BisectStopAsync(_bisect.Culprit);
        else await BisectApplyAsync();
    }

    async Task BisectStopAsync(string? culprit)
    {
        if (_bisect == null || _scan == null || StillWorking() || !CanChangeFiles()) return;
        _enabled = _bisect.Original.ToHashSet();
        _bisect = null;
        _bisectBar.Visible = false;
        _dirty = true;
        await SaveToGameAsync();
        await ScanAsync();
        if (culprit != null && _scan?.ById(culprit) is { } m)
        {
            SelectMod(m.Id);
            ShowNote($"Found it: {m.DisplayName} ({m.FolderName}). Your mods are back the way they were; untick it and Save to game to leave it out.", Tone.Warn);
        }
        else ShowNote("Stopped. Your mods are back the way they were.", Tone.Normal);
    }
}
