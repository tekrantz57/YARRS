using Yarrs.Core;
using Yarrs.Storage;

namespace Yarrs.Win;

internal sealed partial class MainForm
{
    private readonly DeskSession _desk = new();
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Padding = new Point(16, 9) };
    private readonly CheckedListBox _choices = new() { Dock = DockStyle.Fill, CheckOnClick = true, AccessibleName = "Classes to enter", IntegralHeight = false };
    private readonly Label _welcome = Status("Scan a card or select a racer.");
    private readonly Label _classPrompt = LabelFor("Check classes to enter");
    private readonly Label _raceTitle = Status("");
    private readonly CheckBox _quick = new() { Text = "Register on scan", AutoSize = true };

    private TabPage _people = null!, _setup = null!, _signIn = null!;
    private CredentialKey? _lookup;
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 1000 };
    private long _heartbeat;
    private Action<CredentialKey>? _captureCard;

    private readonly ComboBox _manual = DropDown("Manual racer selection");

    private static TableLayoutPanel StackRows(int stretch, params Control[] items)
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = items.Length, Padding = new Padding(8) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        for(int i=0;i<items.Length;i++)
        {
            grid.RowStyles.Add(i == stretch ? new RowStyle(SizeType.Percent,100) : new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(items[i],0,i);
        }
        return grid;
    }
    private TabPage Page(string title, Control body, TabControl? parent = null)
    {
        var page = new TabPage(title) { Padding = new Padding(8), AutoScroll = true, UseVisualStyleBackColor = true };
        page.Controls.Add(body);
        (parent ?? _tabs).TabPages.Add(page); return page;
    }
    private void BuildDesk()
    {
        _pickCars=ButtonFor("Choose cars (optional)",PickCars);
        _choices.ItemCheck+=(_,e)=>
        {
            if(e.NewValue!=CheckState.Checked || _enteredCars.Count==0) return;
            var item=(EventClass)_choices.Items[e.Index];
            if(_enteredCars.Any(car=>car.Discipline!=item.Discipline))
            {
                SetCars([]);
                _result.Text="Discipline changed. Car selection cleared. Choose cars for one discipline at a time.";
            }
        };
        _welcome.Font = new Font(Font.FontFamily, 16, FontStyle.Bold);
        _manual.Dock=DockStyle.Top;
        _manual.FormattingEnabled = true;
        _manual.Format += (_,e) => { if (e.ListItem is Racer r) e.Value = DisplayRacer(r); };
        _manual.SelectionChangeCommitted += (_,_) => Run(() =>
        {
            if (_manual.SelectedItem is Racer r) { _quick.Checked=false; Choose(r); }
        });
        var submit = Primary(ButtonFor("&Register",Register));
        submit.Font = new Font(Font,FontStyle.Bold);
        submit.Padding = new Padding(8,3,8,3);
        _people = Page("Racer registration",BuildPeople());
        _credentials.Dock = DockStyle.Top;
        _credentials.IntegralHeight=false;
        _credentials.DropDownHeight=250;
        BuildSetup();
        _roster.BackgroundColor=SystemColors.Window;
        _roster.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
        _roster.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.DisplayedCells;
        _roster.Columns.Add(Column("Racer",nameof(RosterEntry.Name),35));
        _roster.Columns.Add(Column("Class",nameof(RosterEntry.ClassName),28));
        _roster.Columns.Add(Column("Cars",nameof(RosterEntry.Cars),37));
        _roster.CellFormatting+=(_,e)=>
        {
            if(e.RowIndex<0 || _roster.Rows[e.RowIndex].DataBoundItem is not RosterEntry row) return;
            if(e.ColumnIndex==0 && row.Nickname.Length>0) e.Value=$"{row.Name} ({row.Nickname})";
            if(e.ColumnIndex==1) e.Value=$"{row.ClassName} ({row.Discipline})";
        };
        var sheet = StackRows(1,_rosterCount,_roster,Flow(ButtonFor("Withdraw selected",RemoveRegistration),
            ButtonFor("Edit race day",()=>
            {
                if (_roster.SelectedRows.Count==0 || _roster.SelectedRows[0].DataBoundItem is not RosterEntry row)
                    throw new InvalidOperationException("Select a roster row first.");
                DirectorVisit(_allRacers.Single(r=>r.Id==row.RacerId));
            }),ButtonFor("Event CSV",()=>ExportRoster()),ButtonFor("Drag cars CSV",()=>ExportRoster(true))));
        var actions=Flow(submit,ButtonFor("&Cancel",Finish));
        var allRaces=ButtonFor("All races",()=>DirectorVisit(_manual.SelectedItem as Racer ?? throw new InvalidOperationException("Choose a racer.")));
        var entry = StackRows(3,LabelFor("Manual racer selection"),SelectorRow(_manual,allRaces),
            _classPrompt,_choices,_quick,_pickCars,actions);
        var columns = Columns(40,entry,sheet);
        _rosterCount.Font=new Font(Font,FontStyle.Bold);
        _raceTitle.Font = new Font(Font,FontStyle.Bold);
        _result.Font = new Font(Font,FontStyle.Bold);
        _signIn = Page("Race registration",StackRows(2,
            Flow(_raceTitle, ButtonFor("Change event / classes",()=>_tabs.SelectedTab=_setup)),
            _welcome,columns,_result));
        _quick.CheckedChanged += (_,_) => Run(() =>
        {
            if (_quick.Checked && (_choices.CheckedItems.Count!=1 || _desk.RacerId!=null || _enteredCars.Count!=0))
            {
                _quick.Checked=false;
                throw new InvalidOperationException("Finish the current entry and check exactly one class first.");
            }
            _choices.Enabled=_pickCars.Visible=actions.Visible=!_quick.Checked;
            _quick.Text=_quick.Checked ? "Register on scan is ON" : "Register on scan (one class)";
            if (_desk.RacerId==null) _welcome.Text=_quick.Checked ? "Scan a card to sign in." : "Scan a card or select a racer.";

            _result.Text="";
            RefreshRoster();
        });
        _quick.Text="Register on scan (one class)";
        BuildResults();
        _ports.Width=100;
        _connect.Click += async (_,_) => await ConnectReader();
        _disconnect.Click += (_,_) => { _manualDisconnect=true; _readerStop?.Cancel(); };
        Page("Settings",Vertical(LabelFor("RFID reader"),Flow(_ports,ButtonFor("Refresh ports",RefreshPorts),_connect,_disconnect),
            Flow(_dtr,_autoReconnect), LabelFor("Bench diagnostics"),Flow(_simulate,ButtonFor("Simulate scan",SimulateScan)),
            ButtonFor("Change PIN / lock time",()=>PinDialog(true)),Status("Database: "+_store.DatabasePath),Flow(ButtonFor("Back up database",Backup))));
        _tabs.SelectedIndexChanged += (_,_) =>
        {
            _quick.Checked=false;
            if (_tabs.SelectedTab!=_people) { _lookup=null; ClearPending(); }
            if (_tabs.SelectedTab!=_signIn && _desk.RacerId.HasValue) Finish();
            _scan.Text=_tabs.SelectedTab==_people ? "Scan a card to look up its owner or assign a new card."
                    : _tabs.SelectedTab==_signIn ? "Ready for race registration."
                    : "Card scans are paused on this page.";
        };
        BuildNavigation();
        // Select after the tab control has a handle so the sidebar and heading get the change event.
        Load+=(_,_)=>_tabs.SelectedTab=_setup;
        _clock.Tick += (_,_) =>
        {
            StationTick();
            _ = RetryReader();
            if (_heartbeat != 0 && Environment.TickCount64-_heartbeat>15000)
            {
                _readerStatus.Text="Reader heartbeat overdue. Check USB or reconnect.";
                _heartbeat=0;
                if (_autoReconnect.Checked) _readerStop?.Cancel();
                ClearPending();
            }
        };
        _clock.Start();
        FormClosed += (_,_) => _clock.Dispose();
    }
    private static string DisplayRacer(Racer racer) => $"{racer} [{racer.Id.ToString("N")[..8]}]";
    private void ClearPending() { _desk.Invalidate(); }
    private void Choose(Racer racer)
    {
        if (_desk.RacerId is Guid current && current!=racer.Id)
        {
            _manual.SelectedItem=_allRacers.Find(r=>r.Id==current);
            throw new InvalidOperationException("Finish or cancel the current registration first.");
        }
        _desk.Select(racer.Id);
        _manual.SelectedItem=racer;
        _welcome.Text="Welcome, "+DisplayRacer(racer);
        _result.Text="Select classes and confirm registration.";
        _tabs.SelectedTab=_signIn;
    }
    private void Finish()
    {
        _desk.Finish();
        _manual.SelectedIndex=-1;
        SetCars([]);
        if (!_quick.Checked) for(int i=0;i<_choices.Items.Count;i++) _choices.SetItemChecked(i,_choices.Items.Count==1);
        _welcome.Text=_quick.Checked ? "Scan a card to sign in." : "Scan a card or select a racer.";
        _result.Text="";
        _scan.Text="Ready for the next racer.";
    }
    private void Register()
    {
        var racer=_allRacers.Find(r=>r.Id==_desk.RacerId) ?? throw new InvalidOperationException("Scan or choose a racer first.");
        var day=SelectedEvent();
        var classes=_choices.CheckedItems.Cast<EventClass>().Select(c=>c.Id).ToArray();
        bool closed=_store.Schedule(day.Date).Any(s=>classes.Contains(s.ClassId) && s.Status=="Closed");
        if (closed && (_quick.Checked || !Confirm("Override closed registration for the selected classes?")))
        {
            _quick.Checked=false;
            _result.Text="Registration closed. Use manual entry for an override.";
            return;
        }
        var (added,newEntries)=_store.RegisterCars(day.Id,classes,racer.Id,_enteredCars.Select(c=>c.Id),closed);
        string cars=_enteredCars.Count==0 ? "" : $" {newEntries} new car entries.";
        Finish();
        RefreshRoster();
        _result.Text=classes.Length==1
            ? $"{racer} — {(added==1 ? "Registered" : "Already registered")} for {_choices.Items.Cast<EventClass>().Single(c=>c.Id==classes[0])}.{cars}"
            : $"{racer} — {added} new, {classes.Length-added} already registered.{cars}";
    }
    private void HandleScan(CredentialKey key)
    {
        if (!_director) { StationScan(key); return; }
        if (_directorSheet) return;
        _activity=Environment.TickCount64;
        if (_captureCard != null) { _captureCard(key); return; }
        _desk.Invalidate();
        if (_modal) { _scan.Text="Scan ignored during editing. Try again."; return; }
        if (_tabs.SelectedTab!=_signIn && _tabs.SelectedTab!=_people)
        {
            _scan.Text="Scan ignored. Open Racer registration or Race registration to scan.";
            return;
        }
        _lookup=null;
        var racer=_store.FindRacer(key);
        if (_tabs.SelectedTab==_people && racer!=null)
        {
            _lookup=key;
            _search.Clear();
            RefreshRacers(racer.Id);
            _scan.Text=$"{racer} found. No race entry added.";
            return;
        }
        if (!_desk.Scan(key,racer?.Id,Environment.TickCount64))
        {
            _scan.Text="Another credential scanned. Finish or cancel the current registration, then scan again.";
            return;
        }
        _search.Clear();
        if (racer==null)
        {
            if (!key.IsRfid)
            {
                ClearPending();
                _racers.ClearSelected();
                _scan.Text=$"Unknown {key.Kind} credential. Enroll through its provider or choose a racer manually.";
                return;
            }
            ClearPending();
            _racers.ClearSelected();
            _tabs.SelectedTab=_people;
            EditRacer(null, key);
            return;
        }
        RefreshRacers(racer.Id);
        Choose(racer);
        _scan.Text=$"{key} recognized.";
        if (_quick.Checked) Register();
    }
}

