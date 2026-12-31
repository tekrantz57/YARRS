using Yarrs.Storage;

namespace Yarrs.Win;

internal sealed partial class MainForm
{
    private readonly ListBox _garage=new() { Dock=DockStyle.Fill,IntegralHeight=false,AccessibleName="Racer's garage",HorizontalScrollbar=true };
    private readonly List<GarageCar> _enteredCars=[];
    private Button _pickCars=null!;
    private readonly CheckBox _showRetired=new() { Text="Show retired", AutoSize=true, Anchor=AnchorStyles.Left };

    private Control BuildPeople()
    {
        var create = ButtonFor("New racer", () => EditRacer(null));
        var editRacer = ButtonFor("Edit racer", () => EditRacer(SelectedRacer()));
        editRacer.Font = new Font(Font, FontStyle.Bold);
        void UpdateRacerActions()
        {
            bool selected = _racers.SelectedItem is Racer;
            editRacer.Enabled = selected;
            if (selected)
            {
                Primary(editRacer);
                Secondary(create);
            }
            else
            {
                Primary(create);
                editRacer.BackColor = Color.Gainsboro;
                editRacer.ForeColor = SystemColors.GrayText;
                editRacer.FlatAppearance.BorderColor = Color.Silver;
            }
        }
        _racers.SelectedIndexChanged += (_, _) => UpdateRacerActions();
        UpdateRacerActions();
        var directory=StackRows(2,Flow(create,editRacer),_search,_racers,
            Primary(ButtonFor("Use for race registration",()=>Choose(SelectedRacer()))));
        var title=LabelFor("Garage");
        title.Font=new Font(Font.FontFamily,14,FontStyle.Bold);
        _racerDetails.Font=new Font(Font,FontStyle.Bold);
        var edit=ButtonFor("Edit car",()=>EditCar(_garage.SelectedItem as GarageCar));
        var retire=ButtonFor("Retire car",ChangeCarStatus);
        edit.Enabled=retire.Enabled=false;
        _garage.SelectedIndexChanged+=(_,_)=>
        {
            var selected=_garage.SelectedItem as GarageCar;
            edit.Enabled=selected is { RetiredUtc:null };
            retire.Enabled=selected!=null;
            retire.Text=selected?.RetiredUtc==null ? "Retire car" : "Restore car";
        };
        _showRetired.CheckedChanged+=(_,_)=>Run(()=>RefreshGarage((_garage.SelectedItem as GarageCar)?.Id));
        var details=StackRows(5,_racerDetails,_credentialSummary,_credentials,
            Flow(ButtonFor("Manage cards",()=>EditRacer(SelectedRacer())),ButtonFor("Revoke",Revoke)),
            Flow(title,_showRetired),_garage,Flow(Primary(ButtonFor("Add car",()=>EditCar(null))),edit,retire));
        return Columns(38,directory,details);
    }

    private void RefreshGarage(Guid? select=null)
    {
        _garage.ClearSelected();
        _garage.Items.Clear();
        if (_racers.SelectedItem is not Racer racer) return;
        foreach(var car in _store.Garage(racer.Id,_showRetired.Checked))
        {
            int i=_garage.Items.Add(car);
            if(car.Id==select) _garage.SelectedIndex=i;
        }
    }

    private void ChangeCarStatus()
    {
        var racer=SelectedRacer();
        if(_garage.SelectedItem is not GarageCar car) return;
        bool retire=car.RetiredUtc==null;
        string question=retire
            ? $"Retire {car.Name} for {racer}? Existing entries stay on the roster. The car will be hidden from new registrations."
            : $"Restore {car.Name} for {racer} so it can enter races again?";
        if(!Confirm(question)) return;
        _store.SetCarRetired(racer.Id,car.Id,retire);
        RefreshGarage(car.Id);
        _scan.Text=retire ? $"{car.Name} retired. Select Show retired to restore it." : $"{car.Name} restored.";
    }

    private void EditCar(GarageCar? old)
    {
        var racer=SelectedRacer();
        var car=CarDialog(racer,old);
        if(car!=null) RefreshGarage(car.Id);
    }

    private GarageCar? CarDialog(Racer racer,GarageCar? old,string? requiredDiscipline=null)
    {
        using var form=new Form { Text=$"{racer} - {(old==null?"Add car":"Edit car")}",Font=Font,
            FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterParent,
            ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink };
        TextBox Field(string label,string? value) => new() { Width=420,Text=value??"",AccessibleName=label };
        var name=Field("Car name or number",old?.Name);
        var preferred=Field("Preferred class",old?.PreferredClass);
        var dial=Field("Default dial-in in seconds",old?.Dial);
        var discipline=DropDown("Discipline");
        discipline.Width=420;
        discipline.Items.AddRange(["Drag","Circuit"]);
        discipline.Enabled=requiredDiscipline==null;
        var dialLabel=LabelFor("Default dial-in (optional, 0.100 to 60.000 seconds)");
        void ShowDial() => dial.Visible=dialLabel.Visible=discipline.SelectedItem as string=="Drag";
        discipline.SelectedIndexChanged+=(_,_)=>ShowDial();
        discipline.SelectedItem=requiredDiscipline??old?.Discipline;
        ShowDial();
        GarageCar? saved=null;
        var save=Primary(ButtonFor("Save car",()=>
        {
            var kind=discipline.SelectedItem as string ?? throw new ArgumentException("Choose Drag or Circuit.");
            if(kind=="Circuit" && old?.DefaultDialMs!=null && !Confirm("Saving as Circuit removes the saved default dial-in. Continue?")) return;
            saved=_store.SaveCar(racer.Id,old?.Id,name.Text,kind,preferred.Text,kind=="Drag"?GarageCar.ParseDial(dial.Text):null);
            form.DialogResult=DialogResult.OK;
        }));
        var cancel=ButtonFor("Cancel",()=>form.DialogResult=DialogResult.Cancel);
        form.AcceptButton=save;
        form.CancelButton=cancel;
        var fields=Vertical(LabelFor("Car name or number"),name,LabelFor("Discipline"),discipline,
            LabelFor("Preferred class (optional)"),preferred,dialLabel,dial,Flow(save,cancel));
        fields.Padding=new Padding(14);
        fields.Dock=DockStyle.None;
        form.Controls.Add(fields);
        return InModal(()=>form.ShowDialog(this))==DialogResult.OK?saved:null;
    }
    private void SetCars(IEnumerable<GarageCar> cars)
    {
        _enteredCars.Clear();
        _enteredCars.AddRange(cars);
        _pickCars.Text=_enteredCars.Count==0?"Choose cars (optional)":$"Cars selected ({_enteredCars.Count})";
    }

    private void PickCars()
    {
        var racer=_manual.SelectedItem as Racer ?? throw new InvalidOperationException("Scan or select a racer first.");
        var classes=_choices.CheckedItems.Cast<EventClass>().ToArray();
        if(classes.Length==0) throw new InvalidOperationException("Check a race class before choosing cars.");
        string discipline=classes[0].Discipline;
        if(classes.Any(c=>c.Discipline!=discipline))
            throw new InvalidOperationException("Choose cars for one discipline at a time. Register Drag and Circuit cars separately.");
        using var dialog=new Form { Text=$"{racer} - Choose cars", Font=Font, Size=new Size(570,430),
            MinimumSize=new Size(460,340), StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false };
        var cars=new CheckedListBox { Dock=DockStyle.Fill,CheckOnClick=true,IntegralHeight=false,
            HorizontalScrollbar=true, AccessibleName="Cars to enter" };
        void LoadCars(IEnumerable<Guid> selected)
        {
            var ids=selected.ToHashSet();
            cars.Items.Clear();
            var eligible=_store.Garage(racer.Id).Where(car=>car.Discipline==discipline)
                .OrderByDescending(car=>classes.Any(c=>c.Name.Equals(car.PreferredClass,StringComparison.OrdinalIgnoreCase)));
            foreach(var car in eligible) cars.Items.Add(car,ids.Contains(car.Id));
        }
        LoadCars(_enteredCars.Select(c=>c.Id));
        var add=ButtonFor("Add car",()=>
        {
            var car=CarDialog(racer,null,discipline);
            if(car!=null) { LoadCars(cars.CheckedItems.Cast<GarageCar>().Select(c=>c.Id).Append(car.Id)); RefreshGarage(car.Id); }
        });
        var use=Primary(ButtonFor("Use checked cars",()=>dialog.DialogResult=DialogResult.OK));
        var cancel=ButtonFor("Cancel",()=>dialog.DialogResult=DialogResult.Cancel);
        dialog.CancelButton=cancel;
        dialog.Controls.Add(StackRows(2,LabelFor($"{discipline} cars   /   Preferred class matches first"),
            Status("Cars enter all checked classes. Classify older cars in Racer registration."),
            cars,Flow(add,use,cancel)));
        if(InModal(()=>dialog.ShowDialog(this))==DialogResult.OK)
            SetCars(cars.CheckedItems.Cast<GarageCar>());
    }
}