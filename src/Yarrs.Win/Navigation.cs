using System.Drawing.Drawing2D;

namespace Yarrs.Win;

internal sealed partial class MainForm
{
    private static readonly Color Navy=Color.FromArgb(15,33,55);
    private static readonly Color Blue=Color.FromArgb(21,82,172);
    private static readonly Color Ice=Color.FromArgb(239,244,250);
    private readonly Label _heading=new() { AutoSize=true, ForeColor=Navy, Margin=new Padding(2,0,0,4) };
    private readonly Panel _rail=new() { Dock=DockStyle.Left, BackColor=Navy };
    private readonly ToolTip _tips=new();
    private bool _compact;
    private readonly List<Button> _links=[];

    private static Button Primary(Button button)
    {
        button.BackColor=Blue;
        button.ForeColor=Color.White;
        button.FlatAppearance.BorderColor=Blue;
        button.FlatAppearance.MouseOverBackColor=Navy;
        return button;
    }

    private static TableLayoutPanel Columns(int percent,Control left,Control right)
    {
        var grid=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=2,RowCount=1, Margin=Padding.Empty };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,percent));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100-percent));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        grid.Controls.Add(left,0,0);
        grid.Controls.Add(right,1,0);
        return grid;
    }

    private static void Style(Control parent)
    {
        foreach(Control item in parent.Controls)
        {
            if(item is DataGridView grid)
            {
                grid.BorderStyle=BorderStyle.None;
                grid.BackgroundColor=Color.White;
                grid.EnableHeadersVisualStyles=false;
                grid.ColumnHeadersDefaultCellStyle.BackColor=Navy;
                grid.ColumnHeadersDefaultCellStyle.ForeColor=Color.White;
                grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize;
                grid.DefaultCellStyle.Padding=new Padding(3,4,3,4);
                grid.GridColor=Color.FromArgb(211,222,235);
                grid.AlternatingRowsDefaultCellStyle.BackColor=Ice;
                grid.DefaultCellStyle.SelectionBackColor=Blue;
                grid.DefaultCellStyle.SelectionForeColor=Color.White;
            }
            else if (item is ListBox list) list.BorderStyle=BorderStyle.FixedSingle;
            else if (item.HasChildren) Style(item);
        }
    }

    private void BuildNavigation()
    {
        BackColor=Ice;
        ForeColor=Navy;
        _heading.Font=new Font(Font.FontFamily,16,FontStyle.Bold);
        _readerStatus.Font=new Font(Font.FontFamily,9,FontStyle.Bold);
        _scan.Font=new Font(Font.FontFamily,9);
        _readerStatus.ForeColor=Blue;
        var footer=Columns(60,_scan,_readerStatus);
        footer.AutoSize=true;
        footer.RowStyles[0].SizeType=SizeType.AutoSize;
        footer.BackColor=Color.White;
        _tabs.Appearance=TabAppearance.FlatButtons;
        _tabs.SizeMode=TabSizeMode.Fixed;
        _tabs.ItemSize=new Size(0,1);
        _tabs.Multiline=true;
        _tabs.TabStop=false;
        var lockButton=Primary(ButtonFor("Return to self-service",LockStation));
        var root=StackRows(1,Flow(_heading,lockButton),_tabs,footer);
        _admin=root;
        Controls.Add(root);
        Controls.Add(_rail);
        var brand=new Panel { Dock=DockStyle.Top, Height=76 };
        brand.Paint+=(_,e)=>
        {
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using var paint=new SolidBrush(Color.FromArgb(70,218,219));
            for(int i=0;i<3;i++)
            {
                int x=10+i*12;
                g.FillPolygon(i==2?Brushes.White:paint,new Point[]{new(x,49),new(x+10,23),new(x+19,23),new(x+9,49)});
            }
            if(!_compact)
            {
                using var mark=new Font("Segoe UI",20,FontStyle.Bold|FontStyle.Italic);
                g.DrawString("YARRS",mark,Brushes.White,58,14);
            }
        };
        var toggle=new Button { FlatStyle=FlatStyle.Flat };
        toggle.Click+=(_,_)=>SetCompact(!_compact);
        toggle.Dock=DockStyle.Top;
        toggle.AutoSize=false;
        toggle.Height=42;
        toggle.AccessibleName="Expand or collapse navigation";
        toggle.BackColor=Navy;
        toggle.ForeColor=Color.White;
        toggle.FlatAppearance.BorderSize=0;
        toggle.FlatAppearance.MouseOverBackColor=Blue;
        _rail.Controls.Add(toggle);
        _rail.Controls.Add(brand);
        var links=new Panel { Dock=DockStyle.Fill, Padding=new Padding(5,12,5,12) };
        _rail.Controls.Add(links);
        links.BringToFront();
        foreach(TabPage page in _tabs.TabPages)
        {
            page.BackColor=Color.White;
            var b=ButtonFor(page.Text,()=>_tabs.SelectedTab=page);
            b.Dock=page==_tabs.TabPages[_tabs.TabCount-1]?DockStyle.Bottom:DockStyle.Top;
            b.AutoSize=false;
            b.Height=58;
            b.AccessibleName=page.Text;
            b.FlatAppearance.BorderSize=0;
            b.FlatAppearance.MouseOverBackColor=Blue;
            b.ForeColor=Color.White;
            _tips.SetToolTip(b,page.Text);
            _links.Add(b);
            links.Controls.Add(b);
            b.BringToFront();
        }
        _tabs.SelectedIndexChanged+=(_,_)=>UpdateNavigation();
        void SetCompact(bool compact)
        {
            _compact=compact;
            _rail.Width=compact?64:Math.Max(230,TextRenderer.MeasureText("Results and statistics",Font).Width+70);
            toggle.Text=compact?">>":"<<   Collapse menu";
            brand.Invalidate();
            UpdateNavigation();
        }
        SetCompact(false);
        Resize+=(_,_)=>{ if (ClientSize.Width<1100 && !_compact) SetCompact(true); };
        Shown+=(_,_)=>{if(ClientSize.Width<1100) SetCompact(true);};
        FormClosed+=(_,_)=>{ _tips.Dispose(); _activeFont.Dispose(); };
        Style(_tabs);
    }

    private void UpdateNavigation()
    {
        _heading.Text=_tabs.SelectedTab?.Text;
        for(int i=0;i<_links.Count;i++)
        {
            var b=_links[i];
            bool active=i==_tabs.SelectedIndex;
            b.TextAlign=_compact?ContentAlignment.MiddleCenter:ContentAlignment.MiddleLeft;
            string number=(i+1).ToString("00");
            string label=b.AccessibleName=="Results and statistics"?"Results + stats":b.AccessibleName!;
            b.Text=_compact ? (active?">":"")+number : (active?"> ":"  ")+number+"   "+label;
            b.BackColor=active?Blue:Navy;
            b.AccessibleDescription=active?"Current section":"Open section";
            b.Font=active?_activeFont:Font;
        }
    }
    private readonly Font _activeFont=new("Segoe UI",10,FontStyle.Bold);
}