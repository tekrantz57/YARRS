using System.Reflection;
using Yarrs.Core;
using Yarrs.Storage;

internal static class DeskTests
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        var path = Path.Combine(Path.GetTempPath(), $"desk-{Guid.NewGuid():N}.sqlite");
        try { Exercise(new RegistrationStore(path)); }
        finally { File.Delete(path); }
    }

    private static void Exercise(RegistrationStore store)
    {
        var a = store.SaveRacer(null, "Alex", "", "");
        var b = store.SaveRacer(null, "Blair", "", "");
        store.AssignCredential(a.Id, "01020304");
        store.AssignCredential(a.Id, "05060708");
        store.AssignCredential(b.Id, "11121314");
        var day = store.CreateEvent("Sample", DateOnly.FromDateTime(DateTime.Today), "Track");
        store.CreateClass(day.Id, "GT", "Circuit");
        var type = Assembly.Load("Yarrs.Win").GetType("Yarrs.Win.MainForm")!;
        using var form = (Form)Activator.CreateInstance(type, store)!;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        T Field<T>(string name) => (T)type.GetField(name, flags)!.GetValue(form)!;
        void Call(string name, params object?[] args) => type.GetMethod(name, flags)!.Invoke(form, args);
        void Input(string line) => Call("OnReaderMessage", ReaderProtocol.Parse(line));

        void VerifySetup(Form window)
        {
            T Read<T>(string name) => (T)type.GetField(name, flags)!.GetValue(window)!;
            var pages=Read<TabControl>("_tabs");
            var setup=Read<TabPage>("_setup");
            var heading=Read<Label>("_heading");
            var menu=Read<List<Button>>("_links");
            void CheckPage(TabPage expected)
            {
                Application.DoEvents();
                if (pages.SelectedTab!=expected || !expected.Visible || heading.Text!=expected.Text ||
                    !menu[pages.TabPages.IndexOf(expected)].Text.StartsWith(">"))
                    throw new Exception($"Expected {expected.Text} at {window.Width}px. Selected {pages.SelectedTab?.Text}, visible {expected.Visible}, heading '{heading.Text}'.");
            }
            CheckPage(setup);
            var people=Read<TabPage>("_people");
            menu[pages.TabPages.IndexOf(people)].PerformClick();
            CheckPage(people);
            menu[pages.TabPages.IndexOf(setup)].PerformClick();
            CheckPage(setup);
        }
        using (var wide=(Form)Activator.CreateInstance(type,store)!)
        {
            wide.Opacity=0;
            wide.ShowInTaskbar=false;
            wide.Show();
            VerifySetup(wide);
            wide.Close();
        }
        form.Size=form.MinimumSize;
        form.Opacity = 0;
        form.ShowInTaskbar = false;
        form.Show();
        VerifySetup(form);
        Application.DoEvents();
        Call("RefreshEvents", day.Id);
        var tabs = Field<TabControl>("_tabs");
        if (tabs.SelectedTab!=Field<TabPage>("_setup")) throw new Exception("Expected setup on startup");
        tabs.SelectedTab=Field<TabPage>("_signIn");
        Input("TAG 05060708");
        if (Field<ComboBox>("_credentials").SelectedItem is not Credential { Key.Identifier: "05060708" })
            throw new Exception("Wrong credential selected");
        Input("TAG 11121314");
        Field<CheckedListBox>("_choices").SetItemChecked(0, true);
        Call("Register");
        if (store.Roster(day.Id).Single().RacerId != a.Id) throw new Exception("Registration interrupted");
        Input("TAG FFFFFFFF");
        if (tabs.SelectedTab!=Field<TabPage>("_people") || Field<CredentialKey?>("_pendingCard")?.Identifier!="FFFFFFFF")
            throw new Exception("Unknown card did not reach racer registration");
        Input("TAG bad");
        if (Field<CredentialKey?>("_pendingCard") != null) throw new Exception("Stale UID");
        var external = new CredentialKey("test", "desk", "05060708");
        Call("HandleScan", external);
        if (Field<DeskSession>("_desk").Pending(Environment.TickCount64) != null)
            throw new Exception("Unknown external credential offered for card assignment");
        store.AssignCredential(b.Id, external);
        Call("HandleScan", external);
        if (Field<ComboBox>("_credentials").SelectedItem is not Credential selected || selected.Key != external || selected.RacerId != b.Id)
            throw new Exception("External credential resolved as RFID");
        if (Field<DeskSession>("_desk").RacerId!=null || store.Roster(day.Id).Count!=1)
            throw new Exception("Lookup started registration");
        tabs.SelectedTab=Field<TabPage>("_signIn");
        var quick=Field<CheckBox>("_quick");
        quick.Checked=true;
        Input("TAG 11121314");
        Input("TAG 11121314");
        Input("TAG 05060708");
        if (store.Roster(day.Id).Count!=2 || !quick.Checked || Field<DeskSession>("_desk").RacerId!=null ||
            Field<DataGridView>("_roster").Rows.Count!=2) throw new Exception("Quick sign-in failed");
        tabs.SelectedTab=Field<TabPage>("_setup");
        Input("TAG 05060708");
        if (quick.Checked || tabs.SelectedTab!=Field<TabPage>("_setup")) throw new Exception("Scan interrupted setup");
        var bracket=store.CreateClass(day.Id,"Bracket","Drag");
        Call("RefreshClasses", (object?)null);
        tabs.SelectedTab=Field<TabPage>("_signIn");
        var choices=Field<CheckedListBox>("_choices");
        if (choices.CheckedItems.Count!=0) throw new Exception("Unexpected class selected");
        choices.SetItemChecked(choices.Items.IndexOf(bracket),true);
        quick.Checked=true;
        Input("TAG 05060708");
        Application.DoEvents();
        if (Field<DataGridView>("_roster").Rows.Count!=1 || store.Roster(day.Id).Count!=3)
            throw new Exception("Single-class roster failed");
        if (choices.Height<choices.ItemHeight*2 || Field<DataGridView>("_roster").Height<100)
            throw new Exception($"Desk too small at minimum size: {choices.Height}");
        Input("TAG ABCDEF12");
        if (quick.Checked || tabs.SelectedTab!=Field<TabPage>("_people")) throw new Exception("Unknown card left quick mode active");
        tabs.SelectedTab=Field<TabPage>("_signIn");
        for (int i=0;i<choices.Items.Count;i++) choices.SetItemChecked(i,true);
        Application.DoEvents();
        if (choices.Height<choices.ItemHeight*2) throw new Exception($"Manual desk too small: {choices.Height}");
        Input("TAG 11121314");
        Call("Register");
        if (store.Roster(day.Id).Count!=4) throw new Exception("Multi-class sign-in failed");
        var first=store.SaveCar(a.Id,null,"Blue Camaro","Drag","bracket",1250);
        var second=store.SaveCar(a.Id,null,"A Mustang","Drag","Heads-up",null);
        store.SaveCar(a.Id,null,"Porsche","Circuit","Bracket",null);
        var retired=store.SaveCar(a.Id,null,"Old Coupe","Drag","Bracket",null);
        store.SetCarRetired(a.Id,retired.Id,true);
        tabs.SelectedTab=Field<TabPage>("_people");
        Input("TAG 05060708");
        var garage=Field<ListBox>("_garage");
        if(garage.Items.Count!=3) throw new Exception("Retired car visible by default");
        Field<CheckBox>("_showRetired").Checked=true;
        garage.SelectedIndex=garage.Items.Count-1;
        if(garage.SelectedItem is not GarageCar archived || archived.Id!=retired.Id || !archived.ToString().Contains("[Retired]"))
            throw new Exception("Retired car not marked");
        tabs.SelectedTab=Field<TabPage>("_signIn");
        choices.SetItemChecked(choices.Items.IndexOf(bracket),true);
        Input("TAG 05060708");
        using (var timer=new System.Windows.Forms.Timer { Interval=80 })
        {
            timer.Tick+=(_,_)=>
            {
                timer.Stop();
                var picker=Application.OpenForms.Cast<Form>().Single(f=>f!=form && f.Text.EndsWith("Choose cars"));
                var list=picker.Controls[0].Controls.OfType<CheckedListBox>().Single();
                for(int i=0;i<list.Items.Count;i++) list.SetItemChecked(i,true);
                picker.DialogResult=DialogResult.OK;
            };
            timer.Start();
            Call("PickCars");
        }
        if (!Field<List<GarageCar>>("_enteredCars").SequenceEqual(new[]{first,second}))
            throw new Exception("Picker lost a checked car");
        int circuitIndex=choices.Items.Cast<EventClass>().ToList().FindIndex(c=>c.Discipline=="Circuit");
        choices.SetItemChecked(circuitIndex,true);
        if(Field<List<GarageCar>>("_enteredCars").Count!=0) throw new Exception("Stale cars after discipline change");
        choices.SetItemChecked(circuitIndex,false);
        Call("SetCars",(object)new[]{first,second});
        Call("Register");
        if(!store.Cars(day.Id,bracket.Id,a.Id).Contains("Mustang") || Field<List<GarageCar>>("_enteredCars").Count!=0)
            throw new Exception("Garage registration failed");
        if(!Field<bool>("_compact")) throw new Exception("Small window needs compact navigation");
        form.Size=new Size(1280,850);
        Field<Panel>("_rail").Controls.OfType<Button>().Single().PerformClick();
        if(Field<bool>("_compact")) throw new Exception("Navigation did not expand");
        foreach (TabPage page in tabs.TabPages)
        {
            Field<List<Button>>("_links")[tabs.TabPages.IndexOf(page)].PerformClick();
            if (tabs.SelectedTab!=page) throw new Exception(page.Text);
            Application.DoEvents();
            if(page==Field<TabPage>("_people")) Input("TAG 05060708");
            Application.DoEvents();
            if (Environment.GetEnvironmentVariable("YARRS_DESK_PREVIEWS")=="1")
            using(var image=new Bitmap(form.Width,form.Height))
            {
                form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));
                Directory.CreateDirectory("artifacts");
                image.Save($"artifacts/desk{tabs.SelectedIndex}.png");
            }
            if (page.Controls[0] is TabControl results)
            {
                results.SelectedIndex=1;
                Application.DoEvents();
                if (Field<DataGridView>("_report").DataSource==null) throw new Exception("Statistics not loaded");
            }
            if (page.Controls.Count == 0) throw new Exception($"Empty {page.Text} tab");
        }
        form.Close();
        Console.WriteLine("Desk startup, lookup, scan isolation, one-scan and multi-class registration, roster, layout and statistics checks passed.");
    }
}
