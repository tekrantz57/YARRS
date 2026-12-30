using Yarrs.Storage;
using System.Data;

namespace Yarrs.Win;

internal sealed partial class MainForm
{
    private readonly ComboBox _reportType=DropDown("Report");
    private readonly ComboBox _reportRacer=DropDown("Filter by racer");
    private readonly DataGridView _report=new() { Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,
        AllowUserToDeleteRows=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.DisplayedCells,AccessibleName="Report rows" };
    private void BuildResults()
    {
        var views=new TabControl { Dock=DockStyle.Fill, Padding=new Point(12,6) };
        var current=Status("");
        var results=Page("Results and statistics",views);
        var source=new TextBox { Width=240, Text="Local track", AccessibleName="Source installation" };
        var preview=Status("Choose the matching class and preview a race archive.");
        var target=DropDown("Import class");
        target.Dock=DockStyle.Top;
        var official=new CheckBox { AutoSize=true, Text="I verified this is a real race. Include in official statistics." };
        var grid=new DataGridView { Dock=DockStyle.Fill, AllowUserToAddRows=false, AllowUserToDeleteRows=false,
            AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill, AccessibleName="Review each racer match" };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="Archive name",ReadOnly=true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="Match",ReadOnly=true });
        var choices=new DataGridViewComboBoxColumn { HeaderText="Confirm YARRS racer",FillWeight=160 };
        grid.Columns.Add(choices);
        Archive? archive=null;
        var ids=new Dictionary<string,Guid>();
        void RefreshTarget()
        {
            current.Text=_events.SelectedItem?.ToString() ?? "Select an event in Race setup to import results.";
            target.Items.Clear();
            if(_events.SelectedItem is RaceDay day)
                target.Items.AddRange(_store.Classes(day.Id).Cast<object>().ToArray());
        }
        _events.SelectedIndexChanged+=(_,_)=>Run(RefreshTarget);
        void RefreshView()
        {
            if (_tabs.SelectedTab!=results) return;
            if (views.SelectedIndex==1) RefreshReports();
            else RefreshTarget();
        }
        void LoadFile()
        {
            using var dialog=new OpenFileDialog {Filter="Race archives|*.json;*.csv"};
            if(InModal(()=>dialog.ShowDialog(this))!=DialogResult.OK)return;
            archive=null;
            grid.Rows.Clear(); choices.Items.Clear();ids.Clear();official.Checked=false;
            preview.Text="No valid preview loaded.";
            var a=Archive.Read(dialog.FileName,source.Text);
            string status=_store.ImportStatus(a);
            string origin=a.Simulated?"Simulated / mixed":a.UnknownSource?"Origin unverified":"Controller";
            preview.Text=$"{status} | {a.Title} | {a.Format} | {a.Stamp} | {origin} | {a.Scores.Count} rows";
            official.Enabled=!a.Simulated;
            if(status!="New")return;
            foreach(var r in _allRacers)
            {
                string label=$"{r} [{r.Id}]";
                choices.Items.Add(label);
                ids[label]=r.Id;
            }
            foreach(string alias in a.Names)
            {
                var prior=_store.PriorMapping(a.Source,alias);
                var matches=_allRacers.Where(r=>r.Name.Equals(alias,StringComparison.OrdinalIgnoreCase) || r.Nickname.Equals(alias,StringComparison.OrdinalIgnoreCase)).ToList();
                string hint=prior.HasValue?"Previous mapping":matches.Count switch {0=>"Unknown",1=>"Name suggestion",_=>"Ambiguous"};
                Guid? candidate=prior ?? (matches.Count==1?matches[0].Id:null);
                grid.Rows.Add(alias,hint,ids.FirstOrDefault(kv=>kv.Value==candidate).Key);
            }
            archive=a;
        }
        source.TextChanged+=(_,_)=>{archive=null;grid.Rows.Clear();preview.Text="Source changed. Preview the file again.";};
        void Save()
        {
            if(archive==null || target.SelectedItem is not EventClass item || item.EventId!=SelectedEvent().Id)
                throw new InvalidOperationException("Preview a new archive and choose a matching class.");
            grid.EndEdit();
            var map=new Dictionary<string,Guid>();
            foreach(DataGridViewRow row in grid.Rows)
            {
                if(row.Cells[2].Value is not string label || !ids.TryGetValue(label,out var id))
                    throw new InvalidOperationException("Match every row. Create missing racers in Racer registration and preview again.");
                map.Add((string)row.Cells[0].Value!,id);
            }
            if(!Confirm($"Import {archive.Title} for {SelectedEvent()} / {item}?\nVerify all {map.Count} racer identities. Official statistics: {(official.Checked?"included":"excluded")}."))return;
            preview.Text=_store.Import(archive,item.Id,map,official.Checked)?"Imported. View the race in Statistics.":"Already imported.";
            archive=null;grid.Rows.Clear();official.Checked=false;
        }
        Page("Import race data",StackRows(4,Flow(current,ButtonFor("Change event",()=>_tabs.SelectedTab=_setup)),Flow(LabelFor("Source installation"),source,ButtonFor("Preview JSON / CSV",LoadFile)),target,preview,grid,
            Flow(official,ButtonFor("Import reviewed race",Save))),views);
        _reportType.Width=180;_reportRacer.Width=300;
        _reportType.Items.AddRange(["Race history","Personal bests","Attendance"]);
        _reportType.SelectedIndex=0;
        _reportType.SelectionChangeCommitted+=(_,_)=>Run(ShowReport);
        _reportRacer.SelectionChangeCommitted+=(_,_)=>Run(ShowReport);
        Page("Statistics",StackRows(1,Flow(_reportType,_reportRacer,ButtonFor("Refresh",RefreshReports),ButtonFor("Export CSV",SaveReport)),_report),views);
        _tabs.SelectedIndexChanged+=(_,_)=>Run(RefreshView);
        views.SelectedIndexChanged+=(_,_)=>Run(RefreshView);
    }
    private void RefreshReports()
    {
        var previous=_reportRacer.SelectedItem;
        _reportRacer.Items.Clear();_reportRacer.Items.Add("All racers");
        _reportRacer.Items.AddRange(_allRacers.Cast<object>().ToArray());
        _reportRacer.SelectedIndex=previous==null?0:Math.Max(0,_reportRacer.Items.IndexOf(previous));
        ShowReport();
    }
    private void ShowReport()=>_report.DataSource=_store.Report(_reportType.SelectedItem!.ToString()!,(_reportRacer.SelectedItem as Racer)?.Id);
    private void SaveReport()
    {
        using var dialog=new SaveFileDialog { Filter="CSV files|*.csv",FileName="YARRS-report.csv" };
        if(InModal(()=>dialog.ShowDialog(this))==DialogResult.OK) _store.ExportReport((DataTable)_report.DataSource!,dialog.FileName);
    }
}
