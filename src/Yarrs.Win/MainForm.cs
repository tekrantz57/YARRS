using System.Globalization;
using System.Text;
using System.Text.Json;
using Yarrs.Core;
using Yarrs.Serial;
using Yarrs.Storage;

namespace Yarrs.Win;

internal sealed partial class MainForm : Form
{
    private readonly RegistrationStore _store;
    private readonly ComboBox _ports = DropDown("Serial port");
    private readonly Button _connect = new() { Text = "Connect", AutoSize = true };
    private readonly Button _disconnect = new() { Text = "Disconnect", AutoSize = true, Enabled = false };
    private readonly CheckBox _dtr = new() { Text = "Native USB DTR", AutoSize = true };
    private readonly CheckBox _autoReconnect = new() { Text = "Reconnect on startup and USB loss", AutoSize = true, Checked = true };
    private readonly Label _readerStatus = Status("Reader disconnected — manual registration available");
    private readonly Label _scan = Status("Choose an event or create one to begin.");
    private readonly TextBox _simulate = new() { Width = 180, AccessibleName = "Simulated RFID UID", PlaceholderText = "Example: 04A1B2C3" };
    private readonly TextBox _search = new() { Dock = DockStyle.Fill, AccessibleName = "Find racer by name or nickname", PlaceholderText = "Search name or nickname" };
    private readonly ListBox _racers = new() { Dock = DockStyle.Fill, AccessibleName = "Racers", FormattingEnabled = true, IntegralHeight = false };
    private readonly ComboBox _credentials = DropDown("Credential history");
    private readonly Label _credentialSummary = LabelFor("Credential history");
    private readonly ComboBox _events = DropDown("Race day event");
    private readonly ListBox _classes = new() { Dock=DockStyle.Fill, IntegralHeight=false, AccessibleName="Event classes" };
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
        Size = new Size(1280, 850);
        StartPosition = FormStartPosition.CenterScreen;

        BuildDesk();
        BuildStation();
        _racers.Format += (_, e) => { if (e.ListItem is Racer r) e.Value = $"{r} [{r.Id.ToString("N")[..8]}]"; };
        _racers.SelectedIndexChanged += (_, _) => Run(RefreshCredentials);
        _search.TextChanged += (_, _) => FilterRacers();
        _events.SelectedIndexChanged += (_, _) => Run(() => RefreshClasses());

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
    private static void Secondary(Button button)
    {
        button.BackColor = Color.White;
        button.ForeColor = Navy;
        button.FlatAppearance.BorderColor = Color.FromArgb(170,188,208);
        button.FlatAppearance.MouseOverBackColor = Ice;
    }
    private Button ButtonFor(string text, Action action)
    {
        var button = new Button { Text=text, AutoSize=true, FlatStyle=FlatStyle.Flat,
            Padding=new Padding(5,2,5,2), Cursor=Cursors.Hand };
        Secondary(button);
        button.Click += (_, _) => Run(action);
        return button;
    }
    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) { ClearPending(); _result.Text = ex.Message; InModal(() => MessageBox.Show(this, ex.Message, "YARRS", MessageBoxButtons.OK, MessageBoxIcon.Warning)); }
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
        _manual.Items.Clear();
        _manual.Items.AddRange(_allRacers.Cast<object>().ToArray());
        _manual.SelectedItem=_allRacers.Find(r=>r.Id==_desk.RacerId);
        if (_manual.SelectedItem is Racer current) _welcome.Text="Welcome, "+DisplayRacer(current);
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
        RefreshGarage();
        _credentials.Items.Clear();
        if (_racers.SelectedItem is Racer racer)
        {
            _racerDetails.Text = $"Selected: {racer} — ID {racer.Id.ToString("N")[..8]}";
            var cards = _store.Credentials(racer.Id);
            _credentialSummary.Text = $"Credential history ({cards.Count(c => c.RevokedUtc == null)} active, {cards.Count(c => c.RevokedUtc != null)} revoked)";
            _credentials.Items.AddRange(cards.Cast<object>().ToArray());
            int index = cards.FindIndex(c=>c.Key==(_lookup ?? _desk.ScannedCredential) && c.RevokedUtc==null);
            if (index<0 && previous.HasValue) index=cards.FindIndex(c=>c.Id==previous && c.RevokedUtc==null);
            if (index < 0) index = cards.FindIndex(c => c.RevokedUtc == null);
            if (index < 0 && cards.Count > 0) index = 0;
            _credentials.SelectedIndex = index;
        }
        else { _racerDetails.Text = "No racer selected."; _credentialSummary.Text = "Credential history"; }

    }
    private void Revoke()
    {
        var racer = SelectedRacer();
        var card = _credentials.SelectedItem as Credential ?? throw new InvalidOperationException("Select an active credential.");
        if (card.RevokedUtc != null) throw new InvalidOperationException("This credential is already revoked.");
        if (!Confirm($"Revoke {card.Label} for {racer}? Racer ID and registration history will be preserved.")) return;
        ClearPending();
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
        _quick.Checked=false;
        if (_desk.RacerId.HasValue) Finish();
        _classes.Items.Clear();
        _choices.Items.Clear();
        if (_events.SelectedItem is RaceDay day)
        {
            _states=_store.Schedule(day.Date).ToDictionary(s=>s.ClassId,s=>s.Status);
            foreach (var item in _store.Classes(day.Id)) { _choices.Items.Add(item); int i = _classes.Items.Add(item); if (item.Id == select) _classes.SelectedIndex = i; }
        }
        if (_choices.Items.Count==1) _choices.SetItemChecked(0,true);
        _choices.Visible=_classPrompt.Visible=_choices.Items.Count!=1;
        _raceTitle.Text=(_events.SelectedItem?.ToString() ?? "Choose an event in Race setup.") +
            (_choices.Items.Count==1 ? $" / {_choices.Items[0]}" : "");
        _result.Text=_choices.Items.Count==0 ? "Choose an event and add classes in Race setup." : "";
        RefreshRoster();
    }
    private void RefreshRoster()
    {
        var entries = _events.SelectedItem is RaceDay day ? _store.Roster(day.Id) : [];
        var active = _quick.Checked ? _choices.CheckedItems.Cast<EventClass>().Single() : null;
        if (active!=null) entries=entries.Where(row=>row.ClassId==active.Id).ToList();
        _roster.Columns[1].Visible=active==null;
        _roster.DataSource = entries;
        _rosterCount.Text = _events.SelectedItem == null ? "No event selected." : $"{entries.Select(r => r.RacerId).Distinct().Count()} racers; {entries.Count} class registrations";
        if (active!=null) _rosterCount.Text=$"{active} — {entries.Count} signed in";
        _roster.ClearSelection();
    }
    private void RemoveRegistration()
    {
        var day = SelectedEvent();
        var row = _roster.SelectedRows.Count > 0 ? _roster.SelectedRows[0].DataBoundItem as RosterEntry : null;
        if (row == null) throw new InvalidOperationException("Select a roster row first.");
        var slot=_store.Schedule(day.Date).Single(s=>s.ClassId==row.ClassId);
        if (slot.Status=="Completed") throw new InvalidOperationException("Completed races are final.");
        if (!Confirm($"Withdraw {row.Name} from {row.ClassName} ({slot.Status}) and remove car entries?")) return;
        _store.Unregister(day.Id, row.ClassId, row.RacerId);
        RefreshRoster();
        _scan.Text = "Racer withdrawn.";
    }
    private void ExportRoster(bool dragOnly=false)
    {
        var day = SelectedEvent();
        using var dialog = new SaveFileDialog { Filter = "CSV files|*.csv", FileName = dragOnly ? $"YARRS-drag-{day.Date}.csv" : $"YARRS-roster-{day.Date}.csv", OverwritePrompt = true };
        if (InModal(() => dialog.ShowDialog(this)) != DialogResult.OK) return;
        if (dragOnly) _store.ExportDragEntries(day,dialog.FileName); else _store.ExportRoster(day,dialog.FileName);
        _scan.Text = $"Roster exported: {dialog.FileName}";
    }
    private void Backup()
    {
        using var dialog = new SaveFileDialog { Filter = "SQLite database|*.sqlite", FileName = $"YARRS-backup-{DateTime.Now:yyyyMMdd-HHmmss}.sqlite" };
        if (InModal(() => dialog.ShowDialog(this)) != DialogResult.OK) return;
        _store.Backup(dialog.FileName);
        _scan.Text = "Database backup saved.";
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
            (message.Kind == ReaderMessageKind.Diagnostic && (message.Value.StartsWith("INFO RC522_READY VERSION=0x", StringComparison.Ordinal) || message.Value=="INFO STATUS FW=PiBeam-SIM READY"));
        if (!verified || (_readerSettings.LastPort == port && _readerSettings.EnableDtr == dtr)) return;
        _readerSettings = _readerSettings with { LastPort = port, EnableDtr = dtr };
        SaveReaderSettings();
    }
    private bool _manualDisconnect;
    private long _retryAt;
    private async Task RetryReader()
    {
        if (_closing || _manualDisconnect || !_autoReconnect.Checked || _readerStop!=null ||
            _readerSettings.LastPort is not string last || Environment.TickCount64<_retryAt) return;
        _retryAt=Environment.TickCount64+4000;
        try
        {
            if (!SerialReader.Ports().Contains(last)) return;
            RefreshPorts();
            _ports.SelectedItem=last;
            _dtr.Checked=_readerSettings.EnableDtr;
            await ConnectReader();
        }
        catch (Exception) { _readerStatus.Text="Reader unavailable. Retrying..."; }
    }
    private async Task ConnectReader()
    {
        if (_readerStop != null) return;
        if (_ports.SelectedItem is not string port) { _readerStatus.Text = "Select a serial port first."; return; }
        bool dtr = _dtr.Checked;
        _manualDisconnect=false;
        using var stop = new CancellationTokenSource();
        _heartbeat=0;
        _readerStop = stop;
        _connect.Enabled = false; _disconnect.Enabled = true; _ports.Enabled = false; _dtr.Enabled = false;
        _readerStatus.Text = $"Opening {port}...";
        var messages = new Progress<ReaderMessage>(message =>
        {
            if (!_closing && _readerStop == stop && !stop.IsCancellationRequested)
                Run(() => { OnReaderMessage(message); RememberReader(port, dtr, message); });
        });
        var opened = new Progress<string>(status =>
        {
            if (_closing || _readerStop != stop || stop.IsCancellationRequested) return;
            _readerStatus.Text = status;
            if (port == _readerSettings.LastPort) _heartbeat=Environment.TickCount64;
        });
        try
        {
            await Task.Run(() => SerialReader.Listen(port, dtr, () => ((IProgress<string>)opened).Report($"Connected: {port}"), ((IProgress<ReaderMessage>)messages).Report, stop.Token));
            if (!_closing) _readerStatus.Text = "Reader disconnected — manual registration available";
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { if (!_closing) _readerStatus.Text = "Reader disconnected"; }
        catch (Exception ex) { if (!_closing) _readerStatus.Text = "Reader error: " + ex.Message; }
        finally
        {
            _heartbeat=0;
            ClearPending();
            _readerStop = null;
            if (!_closing && !_director && _visitor!=null) ResetStation("Reader disconnected. Scan again after reconnecting.");
            if (!_closing) { _connect.Enabled = true; _disconnect.Enabled = false; _ports.Enabled = true; _dtr.Enabled = true; }
        }
    }
    private void SimulateScan()
    {
        _tabs.SelectedTab=_signIn;
        OnReaderMessage(ReaderProtocol.Parse("TAG " + _simulate.Text.Trim()));
    }
    private void OnReaderMessage(ReaderMessage message)
    {
        if (message.Kind is ReaderMessageKind.Error or ReaderMessageKind.Invalid)
        {
            ClearPending();
            _readerStatus.Text="Reader error: "+message.Value;
            return;
        }
        if (message.Kind==ReaderMessageKind.Diagnostic && message.Value.StartsWith("INFO STATUS FW=",StringComparison.Ordinal))
        {
            _heartbeat=Environment.TickCount64;
            _readerStatus.Text=message.Value[5..];
            return;
        }
        if (message.Kind==ReaderMessageKind.Ready || message.Value.StartsWith("INFO RC522_READY",StringComparison.Ordinal))
        {
            ClearPending();
            _readerStatus.Text="Reader: "+message.Value;
            return;
        }
        if (message.Kind!=ReaderMessageKind.Tag) return;

        if (_readerStatus.Text.StartsWith("Reader error:",StringComparison.Ordinal))
            _readerStatus.Text=_readerStop==null ? "Reader disconnected - manual registration available" : $"Reader connected on {_ports.SelectedItem}";
        HandleScan(CredentialKey.Rfid(message.Value));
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
        if (InModal(() => form.ShowDialog(this)) == DialogResult.OK) return boxes.Select(x => x.Text).ToArray();
        ClearPending();
        return null;
    }
}
