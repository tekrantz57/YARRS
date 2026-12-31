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
            if (Read<bool>("_director") || !Read<Panel>("_public").Visible || Read<Panel>("_rail").Visible)
                throw new Exception("Director controls exposed on startup");
            bool first=store.DirectorMinutes()==0;
            if (!first && (bool)type.GetMethod("EnterDirector",flags)!.Invoke(window,["1234"])!)
                throw new Exception("Wrong PIN accepted");
            string? failure=null;
            window.BeginInvoke(() =>
            {
                var prompt=Application.OpenForms.Cast<Form>().Single(f=>f.Modal);
                var fields=prompt.Controls[0].Controls.OfType<TextBox>().ToArray();
                if (fields.Length!=(first ? 2 : 1) || fields.Any(t=>!t.UseSystemPasswordChar))
                    failure="Unexpected PIN fields";
                foreach (var input in fields) input.Text="193847";
                ((Button)prompt.AcceptButton!).PerformClick();
                if (prompt.DialogResult!=DialogResult.OK) { failure="PIN dialog: "+prompt.Controls[0].Controls.OfType<Label>().Last().Text; prompt.Close(); }
            });
            Read<Button>("_unlock").PerformClick();
            if (failure!=null || !Read<bool>("_director")) throw new Exception(failure ?? "PIN check failed");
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
            var racers = Read<ListBox>("_racers");
            var edit = racers.Parent!.Controls.OfType<FlowLayoutPanel>().Single()
                .Controls.OfType<Button>().Single(button => button.Text == "Edit racer");
            racers.ClearSelected();
            if (edit.Enabled || edit.BackColor != Color.Gainsboro) throw new Exception("Edit should be inactive");
            racers.SelectedIndex = 0;
            if (!edit.Enabled || !edit.Font.Bold || edit.ForeColor != Color.White || edit.BackColor == Color.Gainsboro)
                throw new Exception("Edit should be highlighted");
            racers.ClearSelected();
            if (edit.Enabled || edit.BackColor != Color.Gainsboro) throw new Exception("Edit stayed active");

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
        void Editor(Action open, Action<Form, ListBox> test)
        {
            Exception? failure = null;
            bool ran = false;
            form.BeginInvoke(() =>
            {
                var editor = Application.OpenForms.Cast<Form>().Single(f => f.Modal);
                try
                {
                    ran = true;
                    var cards = editor.Controls[0].Controls.OfType<ListBox>().Single();
                    test(editor, cards);
                }
                catch (Exception ex) { failure = ex; }
                finally { if (editor.Visible) editor.Close(); }
            });
            open();
            if (!ran || failure != null) throw new Exception("Racer editor failed", failure);
            if (Field<Action<CredentialKey>?>("_captureCard") != null) throw new Exception("Editor still capturing");
        }
        Editor(() => Input("TAG FFFFFFFF"), (editor, cards) =>
        {
            if (tabs.SelectedTab!=Field<TabPage>("_people") || !cards.Items[0]!.ToString()!.Contains("FFFFFFFF"))
                throw new Exception("Unknown scan missing from editor");
            Input("TAG bad");
            Input("TAG BEEF0001");
            ((Button)editor.CancelButton!).PerformClick();
        });
        if (store.FindRacerByUid("FFFFFFFF") != null || store.FindRacerByUid("BEEF0001") != null)
            throw new Exception("Cancellation saved a card");
        Editor(() => Call("EditRacer", a, null), (editor, cards) =>
        {
            Input("TAG BEEF0001");
            Input("TAG BEEF0001");
            Input("TAG 11121314");
            if (cards.Items.Count != 3 || !editor.Controls[0].Controls.OfType<Label>().Any(l => l.Text.Contains("Blair")))
                throw new Exception("Duplicate or conflicting scan");
            ((Button)editor.AcceptButton!).PerformClick();
        });
        if (store.FindRacerByUid("BEEF0001")?.Id != a.Id) throw new Exception("Edit scan lost");
        Editor(() => Call("EditRacer", null, null), (editor, cards) =>
        {
            var fields = editor.Controls[0].Controls.OfType<TextBox>().ToArray();
            if (fields[1].AccessibleName != "Nickname (optional)" || fields[2].AccessibleName != "Contact (optional)")
                throw new Exception("Optional labels missing");
            fields[0].Text = "Casey";
            Input("TAG BEEF0002");
            Input("TAG BEEF0003");
            ((Button)editor.AcceptButton!).PerformClick();
        });
        var casey = store.FindRacerByUid("BEEF0002") ?? throw new Exception("Missing new racer");
        if (casey.Name != "Casey" || store.FindRacerByUid("BEEF0003") != casey) throw new Exception("Multi-card save failed");
        foreach (bool saveChanges in new[] { false, true })
        {
            Editor(() => Call("EditRacer", casey, null), (editor, cards) =>
            {
                cards.SelectedIndex = cards.Items.Cast<string>().ToList().FindIndex(x => x.Contains("BEEF0002"));
                var actions = editor.Controls[0].Controls.OfType<FlowLayoutPanel>().SelectMany(f => f.Controls.OfType<Button>());
                actions.Single(x => x.Text == "Revoke").PerformClick();
                Input("TAG CAFE0001");
                ((Button)(saveChanges ? editor.AcceptButton! : editor.CancelButton!)).PerformClick();
            });
            if (store.FindRacerByUid("BEEF0002") != (saveChanges ? null : casey) ||
                store.FindRacerByUid("CAFE0001") != (saveChanges ? casey : null))
                throw new Exception("Card replacement did not follow Save/Cancel");
        }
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
        Editor(() => Input("TAG ABCDEF12"), (editor, cards) =>
        {
            var owner = editor.Controls[0].Controls.OfType<ComboBox>().Single();
            owner.SelectedIndex = 1;
            ((Button)editor.AcceptButton!).PerformClick();
        });
        if (store.FindRacerByUid("ABCDEF12")?.Id != a.Id || store.Roster(day.Id).Count != 3)
            throw new Exception("Existing owner selection or race isolation failed");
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
        Call("LockStation");
        var lobby=Field<Panel>("_public");
        var actions=Field<FlowLayoutPanel>("_publicActions");
        void Press(string text) => actions.Controls.OfType<Button>().Single(b=>b.Text==text).PerformClick();
        void Preview(string file)
        {
            Application.DoEvents();
            if (Environment.GetEnvironmentVariable("YARRS_DESK_PREVIEWS")!="1") return;
            using var image=new Bitmap(form.Width,form.Height);
            form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));
            image.Save("artifacts/"+file+".png");
        }
        Preview("lobby");
        Input("TAG DDDDDDDD");
        if (Field<Racer?>("_visitor")!=null || !Field<Label>("_notice").Text.Contains("director"))
            throw new Exception("Unknown public card was not blocked");
        Input("TAG 05060708");
        Preview("visit");
        Input("TAG 11121314");
        if (Field<Racer>("_visitor").Id!=a.Id) throw new Exception("Session hijacked");
        Press("Withdraw all remaining");
        Press("Back");
        Press("Cancel");
        if (store.Roster(day.Id).Count!=4) throw new Exception("Cancelled withdrawal changed roster");
        Input("TAG 05060708");
        Press("Withdraw all remaining");
        Press("Confirm changes");
        if (store.Roster(day.Id).Count!=2 || Field<Racer?>("_visitor")!=null) throw new Exception("Withdrawal failed");
        Input("TAG 05060708");
        Press("Select all open");
        Press("Save changes");
        if (store.Roster(day.Id).Count!=4) throw new Exception("Group registration failed");
        Input("TAG 05060708");
        type.GetField("_activity",flags)!.SetValue(form,Environment.TickCount64-46000);
        Call("StationTick");
        if (Field<Racer?>("_visitor")!=null || !lobby.Visible) throw new Exception("Racer timeout failed");
        var solo=store.CreateEvent("Solo",DateOnly.FromDateTime(DateTime.Today.AddDays(1)),"A");
        store.CreateClass(solo.Id,"GT","Circuit");
        type.GetField("_date",flags)!.SetValue(form,solo.Date);
        Call("ResetStation","");
        Input("TAG 05060708");
        if (store.Roster(solo.Id).Count!=1 || Field<Racer?>("_visitor")!=null) throw new Exception("Single auto registration failed");
        Input("TAG 05060708");
        Press("Withdraw");
        Press("Confirm changes");
        if (store.Roster(solo.Id).Count!=0) throw new Exception("Single withdrawal failed");
        Call("EnterDirector","193847");
        Call("RefreshEvents",solo.Id);
        Call("DirectorVisit",b);
        var manualCheck=Field<Panel>("_sheet").Controls[0].Controls.OfType<CheckBox>().Single();
        manualCheck.Checked=true;
        Press("Save changes");
        if (store.Roster(solo.Id).Single().RacerId!=b.Id) throw new Exception("Director manual entry failed");
        Call("DirectorVisit",b);
        Press("Withdraw");
        Press("Confirm changes");
        if (store.Roster(solo.Id).Count!=0) throw new Exception("Director withdrawal failed");
        type.GetField("_activity",flags)!.SetValue(form,Environment.TickCount64-301000);
        Call("StationTick");
        if (Field<bool>("_director") || !lobby.Visible || tabs.Visible) throw new Exception("Director did not lock");
        Call("StartStaffed");
        if (Field<bool>("_staffed")) throw new Exception("Public station entered staff mode");
        Call("EnterDirector","193847");
        Call("RefreshEvents",solo.Id);
        Call("StartStaffed");
        if (!Field<bool>("_staffed") || Field<bool>("_director") || tabs.Visible || Field<Panel>("_rail").Visible)
            throw new Exception("Staff access boundary failed");
        Preview("staffed");
        Input("TAG FFFFFFFF");
        if (Field<Racer?>("_visitor")!=null || !Field<Label>("_notice").Text.Contains("director"))
            throw new Exception("Staff cannot enroll fobs");
        Input("TAG 05060708");
        if (Field<Racer>("_visitor").Id!=a.Id || store.Roster(solo.Id).Count!=0)
            throw new Exception("Staff scan must wait for confirmation");
        Press("Register");
        if (store.Roster(solo.Id).Single().RacerId!=a.Id) throw new Exception("Staff registration failed");
        var staffNames=actions.Controls.OfType<ComboBox>().Single();
        staffNames.SelectedItem=a;
        Press("Open racer");
        Press("Withdraw");
        Press("Confirm changes");
        if (store.Roster(solo.Id).Count!=0) throw new Exception("Staff withdrawal failed");
        var walkIn=store.SaveRacer(null,"Sam Walk-in","","");
        Call("ResetStation","");
        actions.Controls.OfType<ComboBox>().Single().SelectedItem=walkIn;
        Press("Open racer");
        Press("Register");
        if (store.Roster(solo.Id).Single().RacerId!=walkIn.Id) throw new Exception("Staff entry without fob failed");
        Input("TAG 05060708");
        type.GetField("_activity",flags)!.SetValue(form,Environment.TickCount64-301000);
        Call("StationTick");
        if (!Field<bool>("_staffed") || Field<Racer?>("_visitor")!=null) throw new Exception("Staff timeout failed");
        Press("Return to self-service");
        if (Field<bool>("_staffed") || actions.Controls.Count!=0 || tabs.Visible) throw new Exception("Staff controls left on public screen");
        form.Close();
        Console.WriteLine("Staffed registration, PIN setup, automatic lock, self-service, withdrawals, racer editor, card changes, desk startup, lookup, scan isolation, one-scan and multi-class registration, roster, layout and statistics checks passed.");
    }
}
