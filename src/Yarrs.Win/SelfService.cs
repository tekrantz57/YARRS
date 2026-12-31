using Yarrs.Core;
using Yarrs.Storage;

namespace Yarrs.Win;

internal sealed partial class MainForm : IMessageFilter
{
    private readonly Panel _public = new() { Dock=DockStyle.Fill, BackColor=Ice, Padding=new Padding(22) };
    private readonly Label _greeting = Status("");
    private readonly Label _dayLabel = LabelFor("");
    private readonly Label _publicReader = LabelFor("");
    private readonly Label _notice = Status("");
    private readonly Panel _sheet = new() { Dock=DockStyle.Fill, AutoScroll=true, BackColor=Color.White };
    private readonly FlowLayoutPanel _publicActions = Flow();
    private readonly Button _unlock = new() { AutoSize=true, Text="Race Director" };
    private Control _admin = null!;
    private bool _staffed;
    private bool _director, _directorSheet, _confirming, _needsPin;
    private int _minutes;
    private long _activity, _dismissAt;
    private string _date = DateTime.Today.ToString("yyyy-MM-dd");
    private Racer? _visitor;
    private CredentialKey? _fob;
    private readonly List<(RaceSlot Slot, CheckBox Check, ComboBox Cars)> _rows = [];
    private readonly List<EntryChange> _pendingChanges = [];

    private void BuildStation()
    {
        _minutes = _store.DirectorMinutes();
        _needsPin = _minutes == 0;
        _unlock.Click += (_,_) => Run(() => PinDialog(false));
        _greeting.Font = new Font(Font.FontFamily, 21, FontStyle.Bold);
        _dayLabel.Font = new Font(Font.FontFamily, 13, FontStyle.Bold);
        _notice.Font = new Font(Font.FontFamily, 12, FontStyle.Bold);
        _notice.ForeColor = Blue;
        _publicReader.ForeColor = Navy;
        _readerStatus.TextChanged += (_,_) => _publicReader.Text = _readerStatus.Text;
        _publicReader.Text = _readerStatus.Text;
        var header = new Label { AutoSize=true, Text="YARRS   /   RACE REGISTRATION", ForeColor=Blue,
            Font=new Font(Font,FontStyle.Bold), Padding=new Padding(3,2,3,8) };
        var footer = new TableLayoutPanel { Dock=DockStyle.Fill, AutoSize=true, ColumnCount=2, RowCount=1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(_publicReader);
        footer.Controls.Add(_unlock);
        _public.Controls.Add(StackRows(3, header, _greeting, _dayLabel, _sheet, _notice, _publicActions, footer));
        Controls.Add(_public);
        _public.BringToFront();
        _admin.Visible = _rail.Visible = false;
        Application.AddMessageFilter(this);
        FormClosed += (_,_) => Application.RemoveMessageFilter(this);
        ResetStation();
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg is 0x100 or 0x201 or 0x204 or 0x20A or 0x246)
            _activity = Environment.TickCount64;
        return false;
    }

    private void StationTick()
    {
        long now = Environment.TickCount64;
        if (_director && now-_activity >= _minutes*60000L)
        {
            foreach (var form in Application.OpenForms.Cast<Form>().Where(f => f.Modal).Reverse().ToArray())
                form.DialogResult = DialogResult.Cancel;
            LockStation();
        }
        else if (_staffed && _visitor==null && _dismissAt>0 && now>=_dismissAt)
        {
            _dismissAt=0;
            _notice.Text="For a new racer or replacement fob, ask the race director.";
        }
        else if (!_director && ((_visitor != null && now-_activity >= 45000) || (_dismissAt>0 && now>=_dismissAt)))
            ResetStation();
    }

    private void StartStaffed()
    {
        if (!_director || _directorSheet) return;
        var day=SelectedEvent();
        if (_store.Schedule(day.Date).Count==0) throw new InvalidOperationException("Add at least one class first.");
        _date=day.Date;
        LockStation();
        _staffed=true;
        ResetStation();
    }

    private void StaffControls()
    {
        var names=DropDown("Find an existing racer");
        names.Width=310;
        names.AutoCompleteSource=AutoCompleteSource.ListItems;
        names.AutoCompleteMode=AutoCompleteMode.SuggestAppend;
        names.FormattingEnabled=true;
        names.Format+=(_,e)=> { if (e.ListItem is Racer racer) e.Value=DisplayRacer(racer); };
        names.Items.AddRange(_store.Racers().ToArray());
        names.SelectedIndex=-1;
        var open=Primary(ButtonFor("Open racer",()=>
        {
            if (!_staffed || _visitor!=null || names.SelectedItem is not Racer racer) return;
            BeginVisit(racer,null,_store.Schedule(_date,racer.Id));
        }));
        open.Enabled=false;
        names.SelectedIndexChanged+=(_,_)=>open.Enabled=names.SelectedItem is Racer;
        _publicActions.Controls.AddRange([names,open,ButtonFor("Return to self-service",LockStation)]);
    }

    private void LockStation()
    {
        _staffed=false;
        _director = false;
        _directorSheet = false;
        _quick.Checked = false;
        Finish();
        _search.Clear();
        _racers.ClearSelected();
        _captureCard = null;
        _admin.Visible = _rail.Visible = false;
        _public.Visible = true;
        _public.BringToFront();
        ResetStation();
        _unlock.Focus();
    }

    private bool EnterDirector(string pin)
    {
        if (!_store.Unlock(pin)) return false;
        _minutes = _store.DirectorMinutes();
        _staffed=false;
        _director = true;
        _activity = Environment.TickCount64;
        _visitor = null;
        _fob = null;
        _public.Visible = false;
        _admin.Visible = _rail.Visible = true;
        _tabs.SelectedTab = _setup;
        UpdateNavigation();
        RefreshRacers();
        RefreshEvents((_events.SelectedItem as RaceDay)?.Id ?? _store.Events().FirstOrDefault(e=>e.Date==_date)?.Id);
        _scan.Text = "Race Director unlocked. Return to self-service before leaving.";
        return true;
    }

    private void PinDialog(bool change)
    {
        if (_visitor != null) ResetStation();
        _minutes = _store.DirectorMinutes();
        _needsPin = _minutes == 0;
        bool setup = _needsPin;
        using var form = new Form { Text=setup ? "Set up Race Director" : "Race Director", Font=Font,
            FormBorderStyle=FormBorderStyle.FixedDialog, StartPosition=FormStartPosition.CenterParent,
            MinimizeBox=false, MaximizeBox=false, AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink };
        TextBox Secret(string label) => new() { UseSystemPasswordChar=true, Width=340, MaxLength=12, AccessibleName=label };
        var current = Secret("Director PIN");
        var next = Secret("New PIN");
        var repeat = Secret("Confirm PIN");
        var timeout = new NumericUpDown { Minimum=1, Maximum=60, Value=setup ? 5 : _minutes };
        var error = Status("");
        error.MaximumSize = new Size(340,0);
        error.ForeColor = Color.Firebrick;
        var fields = new List<Control>();
        if (!setup) fields.AddRange([LabelFor("Director PIN"),current]);
        if (setup || change) fields.AddRange([LabelFor("New shared PIN (4 to 12 digits)"),next,
            LabelFor("Confirm PIN"),repeat,LabelFor("Lock after inactivity (minutes)"),timeout]);
        var submit = Primary(ButtonFor(change ? "Save" : setup ? "Set PIN and unlock" : "Unlock", () =>
        {
            try
            {
                if (setup || change)
                {
                    if (next.Text!=repeat.Text) throw new ArgumentException("The PINs do not match.");
                    _store.SetPin(next.Text,(int)timeout.Value,change ? current.Text : null);
                    _needsPin = false;
                    _minutes = (int)timeout.Value;
                }
                if (!change && !EnterDirector(setup ? next.Text : current.Text))
                    throw new InvalidOperationException("Incorrect PIN.");
                form.DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { error.Text=ex.Message; current.Clear(); current.Focus(); }
        }));
        var cancel = ButtonFor("Cancel",()=>form.DialogResult=DialogResult.Cancel);
        fields.AddRange([error,Flow(submit,cancel)]);
        form.AcceptButton=submit;
        form.CancelButton=cancel;
        var stack=Vertical(fields.ToArray());
        stack.Padding=new Padding(16);
        stack.Dock=DockStyle.None;
        form.Controls.Add(stack);
        using var timeoutTimer = new System.Windows.Forms.Timer { Interval=1000 };
        timeoutTimer.Tick += (_,_) => { if (Environment.TickCount64-_activity>=45000) form.DialogResult=DialogResult.Cancel; };
        _activity=Environment.TickCount64;
        timeoutTimer.Start();
        InModal(()=>form.ShowDialog(this));
    }

    private void ResetStation(string message="")
    {
        _sheet.Enabled=true;
        _visitor=null;
        _fob=null;
        _confirming=false;
        _pendingChanges.Clear();
        _dismissAt=message.Length>0 ? Environment.TickCount64+6000 : 0;
        _greeting.Text=_needsPin ? "Set up the Race Director PIN" : "Scan your card or fob";
        if (_staffed) _greeting.Text="Scan a fob or choose a racer below";
        _unlock.Text=_needsPin ? "Set director PIN" : "Race Director";
        _notice.Text=_needsPin ? "Have the director set a shared PIN before opening registration." :
            message.Length>0 ? message : _staffed ? "For a new racer or replacement fob, ask the race director." : "No fob? Please see the race director.";
        RenderSheet(_store.Schedule(_date));
    }

    private void StationScan(CredentialKey key)
    {
        if (_modal || _needsPin || _directorSheet) return;
        if (_visitor!=null)
        {
            _notice.Text="Finish or cancel this sign-up before another scan.";
            return;
        }
        var racer=_store.FindRacer(key);
        if (racer==null) { ResetStation("Unknown fob. Please see the race director."); return; }
        var races=_store.Schedule(_date,racer.Id);
        if (!_staffed && races.Count==1 && !races[0].Entered && races[0].Status=="Open")
        {
            var race=races[0];
            _store.ChangeEntries(racer.Id,[new(race.EventId,race.ClassId,true)],false,key);
            ResetStation($"{racer.Name} registered for {race.Class}. Scan again to add a car or withdraw.");
            return;
        }
        if (!races.Any(s=>s.Status=="Open")) { ResetStation("No races are open. Please see the race director."); return; }
        BeginVisit(racer,key,races);
    }

    private void BeginVisit(Racer racer, CredentialKey? key, List<RaceSlot> races)
    {
        _activity=Environment.TickCount64;
        _dismissAt=0;
        _visitor=racer;
        _fob=key;
        _confirming=false;
        _greeting.Text=_staffed ? DisplayRacer(racer) : $"Welcome, {racer.Name}";
        _notice.Text=races.Any(r=>r.Entered) ? "Already registered for the checked races. Uncheck a race to withdraw." :
            "Check the races you want to enter, then save.";
        RenderSheet(races);
    }

    private static void ClearChildren(Control parent)
    {
        while (parent.Controls.Count>0) parent.Controls[0].Dispose();
    }

    private void RenderSheet(List<RaceSlot> races)
    {
        _dayLabel.Text=_staffed ? $"Staffed registration   /   {_date}" : $"Race day   /   {_date}";
        _unlock.Visible=_visitor==null;
        _rows.Clear();
        ClearChildren(_sheet);
        var grid = new TableLayoutPanel { Dock=DockStyle.Top, AutoSize=true, ColumnCount=5,
            Padding=new Padding(8), BackColor=Color.White, GrowStyle=TableLayoutPanelGrowStyle.AddRows };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,46));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        void Cell(string value, bool heading=false)
        {
            var label=LabelFor(value);
            label.Dock=DockStyle.Fill;
            label.TextAlign=ContentAlignment.MiddleLeft;
            if (!heading) label.MaximumSize=new Size(520,0);
            label.Padding=new Padding(5,7,5,7);
            label.UseMnemonic=false;
            if (heading) { label.ForeColor=Blue; label.Font=_activeFont; label.BackColor=Ice; }
            grid.Controls.Add(label);
        }
        Cell("#",true); Cell("Class / track / event",true); Cell("Status",true); Cell("Registered",true);
        Cell(_visitor==null ? "" : "Add car (optional)",true);
        var garage=_visitor==null ? [] : _store.Garage(_visitor.Id);
        foreach (var race in races)
        {
            var check = new CheckBox { AutoSize=true, Checked=race.Entered, AccessibleName=race.Label,
                Anchor=AnchorStyles.None, Enabled=race.Status=="Open" || _directorSheet &&
                    (race.Status=="Closed" || race.Status=="In progress" && race.Entered) };
            if (_staffed && races.Count==1 && check.Enabled && !race.Entered) check.Checked=true;
            if (_visitor!=null) grid.Controls.Add(check);
            else { check.Dispose(); Cell((grid.Controls.Count/5).ToString()); }
            var cars = _visitor==null || !race.Entered ? "" : _store.Cars(race.EventId,race.ClassId,_visitor.Id);
            Cell($"{race.Class} ({race.Discipline})   /   {race.Track} · {race.Layout}\n{race.Event}" +
                (cars.Length==0 ? "" : $"   /   {cars}"));
            Cell(race.Status);
            Cell(race.Count.ToString());
            if (_visitor==null) { Cell(""); continue; }
            var pick=DropDown("Add car for "+race.Label);
            pick.Width=168;
            pick.Anchor=AnchorStyles.Left;
            pick.Items.Add("No additional car");
            foreach (var car in garage.Where(c=>c.Discipline==race.Discipline)) pick.Items.Add(car);
            pick.SelectedIndex=0;
            pick.Enabled=check.Enabled && race.Status!="In progress" && pick.Items.Count>1 && check.Checked;
            check.CheckedChanged+=(_,_)=>pick.Enabled=check.Checked && check.Enabled && race.Status!="In progress" && pick.Items.Count>1;
            grid.Controls.Add(pick);
            _rows.Add((race,check,pick));
        }
        if (_visitor==null) grid.ColumnStyles[4]=new ColumnStyle(SizeType.Absolute,0);
        if (races.Count==0) { Cell(""); Cell("No races scheduled for this date."); }
        _sheet.Controls.Add(grid);
        RenderActions();
    }

    private void RenderActions()
    {
        ClearChildren(_publicActions);
        if (_visitor==null)
        {
            if (_staffed) StaffControls();
            return;
        }
        if (_confirming)
        {
            _publicActions.Controls.Add(Primary(ButtonFor("Confirm changes",ApplyVisit)));
            _publicActions.Controls.Add(ButtonFor("Back",()=> { _confirming=false; _sheet.Enabled=true; _notice.Text="Review your selections."; RenderActions(); }));
        }
        else
        {
            if (_rows.Count>1) _publicActions.Controls.Add(ButtonFor("Select all open",()=>
            {
                foreach (var row in _rows.Where(r=>r.Slot.Status=="Open")) row.Check.Checked=true;
            }));
            if (_rows.Any(r=>r.Slot.Entered && r.Check.Enabled && r.Slot.Status!="In progress"))
                _publicActions.Controls.Add(ButtonFor(_rows.Count==1 ? "Withdraw" : "Withdraw all remaining",()=>
                {
                    foreach (var row in _rows.Where(r=>r.Check.Enabled && r.Slot.Status!="In progress")) row.Check.Checked=false;
                    ReviewVisit();
                }));
            bool single=_staffed && _rows.Count==1 && !_rows[0].Slot.Entered && _rows[0].Check.Enabled;
            if (single) _notice.Text="Review the race and click Register. A scan alone does not enter this racer.";
            _publicActions.Controls.Add(Primary(ButtonFor(single ? "Register" : "Save changes",ReviewVisit)));
        }
        _publicActions.Controls.Add(ButtonFor("Cancel",()=>EndVisit("No changes made.")));
    }

    private void ReviewVisit()
    {
        _pendingChanges.Clear();
        var warnings=new List<string>();
        foreach (var (slot,check,cars) in _rows)
        {
            var carId = check.Checked ? (cars.SelectedItem as GarageCar)?.Id : null;
            if (!check.Enabled || check.Checked==slot.Entered && carId==null) continue;
            _pendingChanges.Add(new(slot.EventId,slot.ClassId,check.Checked,carId));
            if (!check.Checked || slot.Status!="Open")
                warnings.Add((check.Checked ? "Override" : "Withdraw from")+" "+slot.Label);
        }
        if (_pendingChanges.Count==0) { EndVisit("No changes made."); return; }
        if (warnings.Count==0) { ApplyVisit(); return; }
        _confirming=true;
        _sheet.Enabled=false;
        _notice.Text=(warnings.Count>3 ? $"Confirm changes to {warnings.Count} races" : string.Join(" / ",warnings))+
            (_pendingChanges.Any(c=>!c.Enter) ? "? Withdrawal also removes car entries." : "?");
        RenderActions();
    }

    private void ApplyVisit()
    {
        if (_visitor==null || _directorSheet && !_director) return;
        var mode=_directorSheet ? RegistrationMode.Director :
            _staffed ? RegistrationMode.Staffed : RegistrationMode.SelfService;
        _store.ChangeEntries(_visitor.Id,_pendingChanges,mode,_fob);
        EndVisit($"Saved changes for {_visitor.Name}.");
    }

    private void EndVisit(string message)
    {
        _sheet.Enabled=true;
        if (_directorSheet)
        {
            _directorSheet=false;
            _public.Visible=false;
            _admin.Visible=_rail.Visible=true;
            Finish();
            RefreshRoster();
            _result.Text=message;
        }
        ResetStation(message);
    }

    private void DirectorVisit(Racer racer)
    {
        if (!_director) return;
        var day=SelectedEvent();
        _date=day.Date;
        _directorSheet=true;
        _admin.Visible=_rail.Visible=false;
        _public.Visible=true;
        BeginVisit(racer,null,_store.Schedule(_date,racer.Id));
    }
}
