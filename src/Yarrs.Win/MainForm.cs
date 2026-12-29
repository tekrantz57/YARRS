using System.Globalization;
using System.Text;
using System.Text.Json;
using Yarrs.Core;
using Yarrs.Serial;
using Yarrs.Storage;

namespace Yarrs.Win;

internal sealed class MainForm : Form
{
    private readonly RegistrationStore _store;
    private readonly ComboBox _ports = DropDown("Serial port");
    private readonly Button _connect = new() { Text = "Connect", AutoSize = true };
    private readonly Button _disconnect = new() { Text = "Disconnect", AutoSize = true, Enabled = false };
    private readonly CheckBox _dtr = new() { Text = "Native USB DTR", AutoSize = true };
    private readonly CheckBox _autoReconnect = new() { Text = "Reconnect on startup", AutoSize = true, Checked = true };
    private readonly Label _readerStatus = Status("Reader disconnected — manual registration available");
    private readonly Label _scan = Status("Present a tag or select a racer manually.");
    private readonly TextBox _simulate = new() { Width = 180, AccessibleName = "Simulated RFID UID", PlaceholderText = "Example: 04A1B2C3" };
    private readonly TextBox _search = new() { Dock = DockStyle.Fill, AccessibleName = "Find racer by name or nickname", PlaceholderText = "Search name or nickname" };
    private readonly ListBox _racers = new() { Dock = DockStyle.Fill, AccessibleName = "Racers", FormattingEnabled = true, IntegralHeight = false };
    private readonly ComboBox _credentials = DropDown("RFID credential history");
    private readonly Label _credentialSummary = LabelFor("Credential history");
    private readonly ComboBox _events = DropDown("Race day event");
    private readonly ComboBox _classes = DropDown("Class");
    private readonly Label _racerDetails = Status("No racer selected.");
    private readonly Label _result = Status("Choose an event, class and racer to register.");
    private readonly Label _rosterCount = Status("No event selected.");
    private readonly DataGridView _roster = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false, AutoGenerateColumns = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        AccessibleName = "Registered racers roster"
    };
    private List<Racer> _allRacers = [];
    private CancellationTokenSource? _readerStop;
    private string? _lastUid;
    private bool _closing;
    private bool _modal;
    private readonly string _readerSettingsPath;
    private ReaderSettings _readerSettings;
    private sealed record ReaderSettings(string? LastPort = null, bool EnableDtr = false, bool AutoReconnect = true);

    public MainForm(RegistrationStore store)
    {
        _store = store;
        _readerSettingsPath = _store.DatabasePath + ".reader.json";
        _readerSettings = LoadReaderSettings();
        _autoReconnect.Checked = _readerSettings.AutoReconnect;
        _dtr.Checked = _readerSettings.EnableDtr;
        Text = "YARRS — Race registration";
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10);
        MinimumSize = new Size(900, 700);
        Size = new Size(1160, 850);
        StartPosition = FormStartPosition.CenterScreen;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(10), ColumnCount = 1, RowCount = 5 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 57));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 43));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        _ports.Width = 95;
        _connect.Click += async (_, _) => await ConnectReader();
        _disconnect.Click += (_, _) => _readerStop?.Cancel();
        var reader = Flow(LabelFor("Serial port"), _ports, ButtonFor("Refresh ports", RefreshPorts), _connect, _disconnect, _dtr, _autoReconnect,
            LabelFor("Simulate UID"), _simulate, ButtonFor("Scan", SimulateScan));
        root.Controls.Add(reader, 0, 0);
        var scanPanel = Vertical(_readerStatus, _scan);
        root.Controls.Add(scanPanel, 0, 1);

        var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 51));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 49));
        var racerBox = new GroupBox { Text = "Racers and RFID credentials", Dock = DockStyle.Fill, Padding = new Padding(8) };
        var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 7, ColumnCount = 1 };
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.Controls.Add(_search, 0, 0);
        left.Controls.Add(_racers, 0, 1);
        left.Controls.Add(Flow(ButtonFor("New racer", () => EditRacer(null)), ButtonFor("Edit selected", () => EditRacer(SelectedRacer()))), 0, 2);
        left.Controls.Add(_racerDetails, 0, 3);
        _credentials.Dock = DockStyle.Fill;
        _credentials.IntegralHeight = false;
        _credentials.DropDownHeight = 250;
        left.Controls.Add(_credentialSummary, 0, 4);
        left.Controls.Add(_credentials, 0, 5);
        left.Controls.Add(Flow(ButtonFor("Assign UID", () => Assign(false)), ButtonFor("Replace card", () => Assign(true)), ButtonFor("Revoke card", Revoke)), 0, 6);
        racerBox.Controls.Add(left);
        top.Controls.Add(racerBox, 0, 0);

        var registrationBox = new GroupBox { Text = "Race-day registration", Dock = DockStyle.Fill, Padding = new Padding(8) };
        _events.Dock = DockStyle.Top;
        _classes.Dock = DockStyle.Top;
        var register = Vertical(LabelFor("Race day"), SelectorRow(_events, ButtonFor("New event", AddEvent)),
            LabelFor("Class / discipline"), SelectorRow(_classes, ButtonFor("Add class", AddClass)),
            LabelFor("Selected racer"), _result, Flow(ButtonFor("Register racer", Register)));
        var registrationScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        registrationScroll.Controls.Add(register);
        registrationScroll.SizeChanged += (_, _) => _result.MaximumSize = new Size(Math.Max(100, registrationScroll.ClientSize.Width - 16), 0);
        registrationBox.Controls.Add(registrationScroll);
        top.Controls.Add(registrationBox, 1, 0);
        root.Controls.Add(top, 0, 2);

        var rosterBox = new GroupBox { Text = "Attendance roster", Dock = DockStyle.Fill, Padding = new Padding(8) };
        var rosterLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        rosterLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rosterLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rosterLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rosterLayout.Controls.Add(_rosterCount, 0, 0);
        _roster.Columns.Add(Column("Racer", nameof(RosterEntry.Name), 35));
        _roster.Columns.Add(Column("Nickname", nameof(RosterEntry.Nickname), 20));
        _roster.Columns.Add(Column("Class", nameof(RosterEntry.ClassName), 30));
        _roster.Columns.Add(Column("Discipline", nameof(RosterEntry.Discipline), 20));
        rosterLayout.Controls.Add(_roster, 0, 1);
        rosterLayout.Controls.Add(Flow(ButtonFor("Remove selected registration", RemoveRegistration), ButtonFor("Export roster CSV", ExportRoster), ButtonFor("Back up database", Backup)), 0, 2);
        rosterBox.Controls.Add(rosterLayout);
        root.Controls.Add(rosterBox, 0, 3);
        root.Controls.Add(Status("Database: " + _store.DatabasePath), 0, 4);

        _racers.Format += (_, e) => { if (e.ListItem is Racer r) e.Value = $"{r} [{r.Id.ToString("N")[..8]}]"; };
        _racers.SelectedIndexChanged += (_, _) => Run(RefreshCredentials);
        _search.TextChanged += (_, _) => FilterRacers();
        _events.SelectedIndexChanged += (_, _) => Run(() => RefreshClasses());
        _classes.SelectedIndexChanged += (_, _) => SetRegistrationSelection();
        FormClosing += (_, _) => { _closing = true; _readerStop?.Cancel(); };
        _autoReconnect.CheckedChanged += (_, _) =>
        {
            _readerSettings = _readerSettings with { AutoReconnect = _autoReconnect.Checked };
            SaveReaderSettings();
        };
        Shown += async (_, _) =>
        {
            Run(() => { RefreshRacers(); RefreshEvents(); RefreshPorts(); });
            if (_autoReconnect.Checked && _readerSettings.LastPort is { } last && _ports.Items.Contains(last))
            {
                _ports.SelectedItem = last;
                _dtr.Checked = _readerSettings.EnableDtr;
                await ConnectReader();
            }
        };
    }

    private static ComboBox DropDown(string name) => new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = name };
    private static Label LabelFor(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
    private static Label Status(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(3), MaximumSize = new Size(850, 0) };
    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var flow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, WrapContents = true };
        flow.Controls.AddRange(controls);
        return flow;
    }
    private static TableLayoutPanel Vertical(params Control[] controls)
    {
        var panel = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, ColumnCount = 1, RowCount = controls.Length };
        for (int i = 0; i < controls.Length; i++) { panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); panel.Controls.Add(controls[i], 0, i); }
        return panel;
    }
    private static TableLayoutPanel SelectorRow(ComboBox selector, Button action)
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        selector.Dock = DockStyle.Fill;
        panel.Controls.Add(selector, 0, 0);
        panel.Controls.Add(action, 1, 0);
        return panel;
    }
    private static DataGridViewTextBoxColumn Column(string title, string property, float weight) => new() { HeaderText = title, DataPropertyName = property, FillWeight = weight };
    private Button ButtonFor(string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true };
        button.Click += (_, _) => Run(action);
        return button;
    }
    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) { _result.Text = ex.Message; InModal(() => MessageBox.Show(this, ex.Message, "YARRS", MessageBoxButtons.OK, MessageBoxIcon.Warning)); }
    }
    private T InModal<T>(Func<T> action)
    {
        var wasModal = _modal;
        _modal = true;
        try { return action(); }
        finally { _modal = wasModal; }
    }
    private bool Confirm(string text) => InModal(() => MessageBox.Show(this, text, "Confirm", MessageBoxButtons.YesNo, MessageBoxIcon.Question)) == DialogResult.Yes;
    private Racer SelectedRacer() => _racers.SelectedItem as Racer ?? throw new InvalidOperationException("Select a racer first.");
    private RaceDay SelectedEvent() => _events.SelectedItem as RaceDay ?? throw new InvalidOperationException("Select or create an event first.");
    private EventClass SelectedClass() => _classes.SelectedItem as EventClass ?? throw new InvalidOperationException("Select or create a class first.");

    private void RefreshRacers(Guid? select = null)
    {
        select ??= (_racers.SelectedItem as Racer)?.Id;
        _allRacers = _store.Racers();
        FilterRacers(select);
    }
    private void FilterRacers(Guid? select = null)
    {
        select ??= (_racers.SelectedItem as Racer)?.Id;
        var query = _search.Text.Trim();
        _racers.BeginUpdate();
        try
        {
            _racers.Items.Clear();
            foreach (var racer in _allRacers.Where(r => r.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || r.Nickname.Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                var i = _racers.Items.Add(racer);
                if (racer.Id == select) _racers.SelectedIndex = i;
            }
        }
        finally { _racers.EndUpdate(); }
        RefreshCredentials();
    }
    private void RefreshCredentials()
    {
        Guid? previous = (_credentials.SelectedItem as Credential)?.Id;
        _credentials.Items.Clear();
        if (_racers.SelectedItem is Racer racer)
        {
            _racerDetails.Text = $"Selected: {racer} — ID {racer.Id.ToString("N")[..8]}";
            var cards = _store.Credentials(racer.Id);
            _credentialSummary.Text = $"Credential history ({cards.Count(c => c.RevokedUtc == null)} active, {cards.Count(c => c.RevokedUtc != null)} revoked)";
            _credentials.Items.AddRange(cards.Cast<object>().ToArray());
            int index = previous.HasValue ? cards.FindIndex(c => c.Id == previous.Value) : -1;
            if (index < 0) index = cards.FindIndex(c => c.RevokedUtc == null);
            if (index < 0 && cards.Count > 0) index = 0;
            _credentials.SelectedIndex = index;
        }
        else { _racerDetails.Text = "No racer selected."; _credentialSummary.Text = "Credential history"; }
        SetRegistrationSelection();
    }
    private void EditRacer(Racer? racer)
    {
        var values = Prompt(racer == null ? "New racer" : "Edit racer", ("Full name", racer?.Name ?? ""), ("Nickname (optional)", racer?.Nickname ?? ""), ("Contact (optional)", racer?.Contact ?? ""));
        if (values == null) return;
        var saved = _store.SaveRacer(racer?.Id, values[0], values[1], values[2]);
        _search.Clear();
        RefreshRacers(saved.Id);
        RefreshRoster();
    }
    private void Assign(bool replace)
    {
        var racer = SelectedRacer();
        var old = replace ? _credentials.SelectedItem as Credential ?? throw new InvalidOperationException("Select the active card to replace.") : null;
        if (old?.RevokedUtc != null) throw new InvalidOperationException("Select an active card.");
        var values = Prompt(replace ? $"Replace {old!.Uid} for {racer}" : $"Assign card to {racer}", ("New RFID UID", _lastUid ?? ""));
        if (values == null) return;
        _store.AssignCredential(racer.Id, values[0], old?.Id);
        _lastUid = null;
        _scan.Text = $"Credential assigned to {racer}.";
        RefreshCredentials();
    }
    private void Revoke()
    {
        var racer = SelectedRacer();
        var card = _credentials.SelectedItem as Credential ?? throw new InvalidOperationException("Select an active credential.");
        if (card.RevokedUtc != null) throw new InvalidOperationException("This credential is already revoked.");
        if (!Confirm($"Revoke {card.Uid} for {racer}? Racer ID and registration history will be preserved.")) return;
        _store.RevokeCredential(racer.Id, card.Id);
        RefreshCredentials();
    }
    private void RefreshEvents(Guid? select = null)
    {
        select ??= (_events.SelectedItem as RaceDay)?.Id;
        _events.Items.Clear();
        foreach (var day in _store.Events()) { int i = _events.Items.Add(day); if (day.Id == select) _events.SelectedIndex = i; }
        RefreshClasses();
    }
    private void RefreshClasses(Guid? select = null)
    {
        select ??= (_classes.SelectedItem as EventClass)?.Id;
        _classes.Items.Clear();
        if (_events.SelectedItem is RaceDay day)
            foreach (var item in _store.Classes(day.Id)) { int i = _classes.Items.Add(item); if (item.Id == select) _classes.SelectedIndex = i; }
        RefreshRoster();
        SetRegistrationSelection();
    }
    private void AddEvent()
    {
        var values = Prompt("Create race-day event", ("Event name", ""), ("Date (YYYY-MM-DD)", DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("Track name", ""));
        if (values == null) return;
        if (!DateOnly.TryParseExact(values[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) throw new ArgumentException("Enter a date as YYYY-MM-DD.");
        RefreshEvents(_store.CreateEvent(values[0], date, values[2]).Id);
    }
    private void AddClass()
    {
        var day = SelectedEvent();
        var values = Prompt("Add class", ("Class name", ""), ("Discipline (Drag or Circuit)", "Circuit"));
        if (values == null) return;
        var discipline = values[1].Trim().Equals("drag", StringComparison.OrdinalIgnoreCase) ? "Drag" : values[1].Trim().Equals("circuit", StringComparison.OrdinalIgnoreCase) ? "Circuit" : values[1];
        RefreshClasses(_store.CreateClass(day.Id, values[0], discipline).Id);
    }
    private void SetRegistrationSelection()
    {
        _result.Text = _racers.SelectedItem is Racer racer ? $"{racer} [{racer.Id.ToString("N")[..8]}]" : "No racer selected.";
    }
    private void Register()
    {
        var racer = SelectedRacer(); var day = SelectedEvent(); var item = SelectedClass();
        bool added = _store.Register(day.Id, item.Id, racer.Id);
        RefreshRoster();
        _result.Text = added ? $"Registered {racer} for {item}." : $"Already registered: {racer} for {item}.";
    }
    private void RefreshRoster()
    {
        var entries = _events.SelectedItem is RaceDay day ? _store.Roster(day.Id) : [];
        _roster.DataSource = entries;
        _rosterCount.Text = _events.SelectedItem == null ? "No event selected." : $"{entries.Select(r => r.RacerId).Distinct().Count()} racers; {entries.Count} class registrations";
        _roster.ClearSelection();
    }
    private void RemoveRegistration()
    {
        var day = SelectedEvent();
        var row = _roster.SelectedRows.Count > 0 ? _roster.SelectedRows[0].DataBoundItem as RosterEntry : null;
        if (row == null) throw new InvalidOperationException("Select a roster row first.");
        if (!Confirm($"Remove {row.Name} from {row.ClassName}?")) return;
        _store.Unregister(day.Id, row.ClassId, row.RacerId);
        RefreshRoster();
        _result.Text = "Registration removed.";
    }
    private void ExportRoster()
    {
        var day = SelectedEvent();
        using var dialog = new SaveFileDialog { Filter = "CSV files|*.csv", FileName = $"YARRS-roster-{day.Date}.csv", OverwritePrompt = true };
        if (InModal(() => dialog.ShowDialog(this)) != DialogResult.OK) return;
        File.WriteAllText(dialog.FileName, _store.RosterCsv(day), new UTF8Encoding(false));
        _result.Text = $"Roster exported: {dialog.FileName}";
    }
    private void Backup()
    {
        using var dialog = new SaveFileDialog { Filter = "SQLite database|*.sqlite", FileName = $"YARRS-backup-{DateTime.Now:yyyyMMdd-HHmmss}.sqlite" };
        if (InModal(() => dialog.ShowDialog(this)) != DialogResult.OK) return;
        _store.Backup(dialog.FileName);
        _result.Text = "Database backup saved.";
    }
    private void RefreshPorts()
    {
        var selected = _ports.SelectedItem as string;
        _ports.Items.Clear();
        _ports.Items.AddRange(SerialReader.Ports());
        if (selected != null && _ports.Items.Contains(selected)) _ports.SelectedItem = selected;
        else if (_readerSettings.LastPort is { } last && _ports.Items.Contains(last)) { _ports.SelectedItem = last; _dtr.Checked = _readerSettings.EnableDtr; }
        else if (_ports.Items.Count == 1) _ports.SelectedIndex = 0;
    }
    private ReaderSettings LoadReaderSettings()
    {
        try
        {
            return File.Exists(_readerSettingsPath)
                ? JsonSerializer.Deserialize<ReaderSettings>(File.ReadAllText(_readerSettingsPath)) ?? new()
                : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _readerStatus.Text = "Reader settings could not be read; select a serial port manually.";
            return new();
        }
    }
    private void SaveReaderSettings()
    {
        try
        {
            var temporary = _readerSettingsPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_readerSettings));
            File.Move(temporary, _readerSettingsPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _readerStatus.Text = "Reader settings could not be saved: " + ex.Message;
        }
    }
    private void RememberReader(string port, bool dtr, ReaderMessage message)
    {
        // A successful RFID scan or exact RC522 ready diagnostic proves the
        // port is a reader. Merely opening a COM port proves nothing.
        bool verified = message.Kind == ReaderMessageKind.Tag ||
            (message.Kind == ReaderMessageKind.Diagnostic && message.Value.StartsWith("INFO RC522_READY VERSION=0x", StringComparison.Ordinal));
        if (!verified || (_readerSettings.LastPort == port && _readerSettings.EnableDtr == dtr)) return;
        _readerSettings = _readerSettings with { LastPort = port, EnableDtr = dtr };
        SaveReaderSettings();
    }
    private async Task ConnectReader()
    {
        if (_readerStop != null) return;
        if (_ports.SelectedItem is not string port) { _readerStatus.Text = "Select a serial port first."; return; }
        bool dtr = _dtr.Checked;
        using var stop = new CancellationTokenSource();
        _readerStop = stop;
        _connect.Enabled = false; _disconnect.Enabled = true; _ports.Enabled = false; _dtr.Enabled = false;
        _readerStatus.Text = $"Opening {port}...";
        var messages = new Progress<ReaderMessage>(message =>
        {
            if (!_closing && _readerStop == stop && !stop.IsCancellationRequested)
                Run(() => { OnReaderMessage(message); RememberReader(port, dtr, message); });
        });
        var opened = new Progress<string>(status => { if (!_closing && _readerStop == stop && !stop.IsCancellationRequested) _readerStatus.Text = status; });
        try
        {
            await Task.Run(() => SerialReader.Listen(port, dtr, () => ((IProgress<string>)opened).Report($"Connected: {port}"), ((IProgress<ReaderMessage>)messages).Report, stop.Token));
            if (!_closing) _readerStatus.Text = "Reader disconnected — manual registration available";
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { if (!_closing) _readerStatus.Text = "Reader disconnected"; }
        catch (Exception ex) { if (!_closing) _readerStatus.Text = "Reader error: " + ex.Message; }
        finally
        {
            _readerStop = null;
            if (!_closing) { _connect.Enabled = true; _disconnect.Enabled = false; _ports.Enabled = true; _dtr.Enabled = true; }
        }
    }
    private void SimulateScan() => OnReaderMessage(ReaderProtocol.Parse("TAG " + _simulate.Text.Trim()));
    private void OnReaderMessage(ReaderMessage message)
    {
        if (message.Kind == ReaderMessageKind.Error) { _readerStatus.Text = "Reader error: " + message.Value; return; }
        if (message.Kind == ReaderMessageKind.Ready || message.Value.StartsWith("INFO RC522_READY", StringComparison.Ordinal)) { _readerStatus.Text = "Reader ready: " + message.Value; return; }
        if (message.Kind == ReaderMessageKind.Invalid) { _scan.Text = "Rejected: " + message.Value; return; }
        if (message.Kind != ReaderMessageKind.Tag) return;
        // A scan may arrive while a confirmation dialog is open. Never change
        // its intended racer/card; ask the operator to scan again afterward.
        if (_modal) return;
        _lastUid = message.Value;
        Racer? racer = _store.FindRacerByUid(message.Value);
        _search.Clear();
        if (racer != null)
        {
            RefreshRacers(racer.Id);
            _scan.Text = $"Welcome, {racer}! UID {message.Value}. Select a class and register.";
        }
        else
        {
            _racers.ClearSelected();
            _scan.Text = $"Unknown UID {message.Value}. Select or create a racer, then Assign UID or Replace card.";
        }
    }
    private string[]? Prompt(string title, params (string Label, string Initial)[] fields)
    {
        using var form = new Form { Text = title, AutoScaleMode = AutoScaleMode.Dpi, Font = Font, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        var grid = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Padding = new Padding(12), Dock = DockStyle.Fill };
        var boxes = new List<TextBox>();
        foreach (var field in fields)
        {
            grid.Controls.Add(LabelFor(field.Label));
            var box = new TextBox { Width = 360, Text = field.Initial, AccessibleName = field.Label };
            boxes.Add(box); grid.Controls.Add(box);
        }
        var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        grid.Controls.Add(Flow(ok, cancel));
        form.AcceptButton = ok; form.CancelButton = cancel; form.Controls.Add(grid);
        return InModal(() => form.ShowDialog(this)) == DialogResult.OK ? boxes.Select(x => x.Text).ToArray() : null;
    }
}
