using Yarrs.Storage;

namespace Yarrs.Win;

internal sealed partial class MainForm
{
    private void BuildSetup()
    {
        var state = DropDown("Race status");
        state.Width=145;
        state.Items.AddRange(["Open","Closed","In progress","Completed"]);
        _classes.FormattingEnabled=true;
        _classes.Format+=(_,e)=>
        {
            if (e.ListItem is EventClass c) e.Value=$"{c}    /    {_states.GetValueOrDefault(c.Id,"Open")}";
        };
        _classes.SelectedIndexChanged+=(_,_)=>state.SelectedItem=
            _classes.SelectedItem is EventClass c ? _states.GetValueOrDefault(c.Id,"Open") : null;
        var apply=ButtonFor("Set status",()=>
        {
            var item=SelectedClass();
            if (state.SelectedItem is not string status) throw new InvalidOperationException("Choose a status.");
            if (status=="Completed" && !Confirm($"Complete {item}? Registrations for this race will be permanent.")) return;
            _store.SetStatus(item.Id,status);
            RefreshClasses(item.Id);
        });
        var useDay=Primary(ButtonFor("Open day in self-service",()=>
        {
            var day=SelectedEvent();
            if (_store.Schedule(day.Date).Count==0) throw new InvalidOperationException("Add at least one class first.");
            _date=day.Date;
            LockStation();
        }));
        _setup=Page("Race setup",StackRows(4,LabelFor("Race day, track and configuration"),
            SelectorRow(_events,Primary(ButtonFor("New event",()=>EventDialog(null)))),
            Flow(ButtonFor("Copy event",()=>EventDialog(SelectedEvent())),ButtonFor("Manage classes",ManageClasses)),
            LabelFor("Classes for this event"),_classes,
            Flow(ButtonFor("Add classes",()=>EventDialog(SelectedEvent(),true)),
                ButtonFor("Remove unused",()=>
                {
                    var item=SelectedClass();
                    if (!Confirm($"Remove {item} from this event?")) return;
                    _store.RemoveUnusedClass(item.Id);
                    RefreshClasses();
                }),state,apply),
            Flow(ButtonFor("Open race registration",()=>
            {
                SelectedEvent();
                if (_choices.Items.Count==0) throw new InvalidOperationException("Add a class first.");
                _tabs.SelectedTab=_signIn;
            }),Primary(ButtonFor("Staffed registration",StartStaffed)),useDay),
            LabelFor("Staffed registration and self-service include all events on the selected date.")));
    }

    private Dictionary<Guid,string> _states = [];

    private Form SetupDialog(string title) => new()
    {
        Text=title, Font=Font, StartPosition=FormStartPosition.CenterParent, ShowInTaskbar=false,
        MinimumSize=new Size(550,475), Size=new Size(660,650)
    };

    private void EventDialog(RaceDay? source, bool addOnly=false)
    {
        using var form=SetupDialog(addOnly ? "Add classes" : source==null ? "New event" : "Copy event");
        var events=_store.Events();
        var name=new TextBox { Dock=DockStyle.Fill, Text=source?.Name ?? "", AccessibleName="Event name" };
        var date=new DateTimePicker { Format=DateTimePickerFormat.Short, AccessibleName="Race date" };
        var track=new ComboBox { Width=250, AccessibleName="Track" };
        var layout=new ComboBox { Width=220, AccessibleName="Configuration" };
        track.Items.AddRange(events.Select(e=>e.Track).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        track.TextChanged+=(_,_) =>
        {
            layout.Items.Clear();
            layout.Items.AddRange(events.Where(e=>e.Track.Equals(track.Text,StringComparison.OrdinalIgnoreCase))
                .Select(e=>e.Configuration).Append("Standard").Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
            layout.Text=layout.Items[0]!.ToString();
        };
        track.Text=source?.Track ?? "";
        layout.Text=source?.Configuration ?? "Standard";
        var choices=new CheckedListBox { Dock=DockStyle.Fill, IntegralHeight=false, CheckOnClick=true, AccessibleName="Class library" };
        List<EventClass> prior=source==null ? [] : _store.Classes(source.Id);
        void LoadLibrary(bool copy)
        {
            var marked=choices.CheckedItems.Cast<LibraryClass>().Select(c=>c.Id).ToHashSet();
            choices.Items.Clear();
            foreach (var entry in _store.Library().Where(c=>!c.Retired))
            {
                bool used=prior.Any(c=>c.Name.Equals(entry.Name,StringComparison.OrdinalIgnoreCase) && c.Discipline==entry.Discipline);
                if (!(addOnly && used)) choices.Items.Add(entry,marked.Contains(entry.Id) || copy && used);
            }
        }
        LoadLibrary(true);
        var manage=ButtonFor("Manage classes",()=> { ManageClasses(); LoadLibrary(false); });
        void Save(bool signIn)
        {
            var ids=choices.CheckedItems.Cast<LibraryClass>().Select(c=>c.Id).ToArray();
            if (ids.Length==0) throw new ArgumentException("Check at least one class. Use Manage classes to create one.");
            if (addOnly) _store.AddClasses(source!.Id,ids);
            var day=addOnly ? source! : _store.CreateEvent(name.Text,DateOnly.FromDateTime(date.Value),track.Text,layout.Text,ids);
            RefreshEvents(day.Id);
            form.DialogResult=DialogResult.OK;
            if (signIn) _tabs.SelectedTab=_signIn;
        }
        var buttons=Flow(Primary(ButtonFor("Save",()=>Save(false))),
            ButtonFor("Save and open registration",()=>Save(true)),ButtonFor("Cancel",()=>form.DialogResult=DialogResult.Cancel));
        var header=addOnly ? (Control)LabelFor(source!.ToString()) : Vertical(LabelFor("Event name"),name,
            Flow(LabelFor("Race date"),date),LabelFor("Track and configuration (choose or type)"),Flow(track,layout));
        form.Controls.Add(StackRows(2,header,Flow(LabelFor("Classes for this event"),manage),choices,buttons));
        InModal(()=>form.ShowDialog(this));
    }

    private void ManageClasses()
    {
        using var form=SetupDialog("Manage classes");
        var list=new ListBox { Dock=DockStyle.Fill, IntegralHeight=false, AccessibleName="Saved classes" };
        var name=new TextBox { Width=240, AccessibleName="Class name",PlaceholderText="Class name" };
        var kind=DropDown("Discipline");
        kind.Items.AddRange(["Circuit","Drag"]);
        kind.SelectedIndex=0;
        LibraryClass Selected() => list.SelectedItem as LibraryClass ?? throw new ArgumentException("Select a class first.");
        void Reload()
        {
            list.Items.Clear();
            list.Items.AddRange(_store.Library().Cast<object>().ToArray());
            name.Clear();
            RefreshClasses();
        }
        list.SelectedIndexChanged+=(_,_) =>
        {
            if (list.SelectedItem is LibraryClass c) { name.Text=c.Name; kind.SelectedItem=c.Discipline; }
        };
        void Manage(string action)
        {
            var entry=Selected();
            if (!Confirm($"{action} {entry}?")) return;
            _store.ManageCategory(entry.Id,action);
            Reload();
        }
        var add=Primary(ButtonFor("Add",()=> { _store.SaveCategory(null,name.Text,(string)kind.SelectedItem!); Reload(); }));
        var rename=ButtonFor("Correct name",()=>
        {
            var entry=Selected();
            if (!Confirm($"Correct {entry.Name} to {name.Text} across all events and results?")) return;
            _store.SaveCategory(entry.Id,name.Text,entry.Discipline);
            Reload();
        });
        Reload();
        form.Controls.Add(StackRows(1,LabelFor("Type a new class or select one to correct its name."),list,
            Flow(name,kind,add,rename),Flow(ButtonFor("Retire",()=>Manage("Retire")),ButtonFor("Restore",()=>Manage("Restore")),
            ButtonFor("Delete",()=>Manage("Delete")),ButtonFor("Done",()=>form.DialogResult=DialogResult.OK))));
        InModal(()=>form.ShowDialog(this));
    }
}
