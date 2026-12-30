using System.Drawing.Drawing2D;
using System.ComponentModel;

namespace QuietMixer;

internal sealed class DownloadBar : Control
{
    private int value;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get=>value;
        set
        {
            this.value=Math.Clamp(value,0,100);
            AccessibleDescription=this.value+" percent";
            Invalidate();
        }
    }
    public DownloadBar()
    {
        DoubleBuffered=true;
        AccessibleRole=AccessibleRole.ProgressBar;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Theme.Edge);
        using var fill=new SolidBrush(Theme.Accent);
        e.Graphics.FillRectangle(fill,0,0,Width*value/100,Height);
    }
}

internal sealed class WaveMark : Control
{
    public WaveMark() { SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); BackColor=Theme.Bg; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
        using var p=new Pen(Theme.Accent,2) { StartCap=LineCap.Round, EndCap=LineCap.Round };
        int[] heights=[8,16,22,13,7];
        for(int i=0;i<heights.Length;i++)
            g.DrawLine(p,3+i*5,(Height-heights[i])/2,3+i*5,(Height+heights[i])/2);
    }
}

internal sealed class StudioButton : Button
{
    private bool hover;
    public StudioButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
    protected override void OnMouseEnter(EventArgs e) { hover=true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover=false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Theme.Bg);
        var r=new Rectangle(1,1,Width-3,Height-3);
        using var path=Shape.Round(r,5);
        using var fill=new SolidBrush(hover && BackColor==Theme.Card ? Theme.Active : BackColor);
        using var border=new Pen(BackColor==Theme.Accent ? Theme.Accent : Theme.Edge);
        g.FillPath(fill,path); g.DrawPath(border,path);
        TextRenderer.DrawText(g,Text,Font,r,Enabled?ForeColor:Theme.Muted,TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(r,-4,-4));
    }
}

internal sealed class ConsoleSlider : Control
{
    private int min, max=100, val;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Vertical { get; set; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Minimum { get=>min; set { min=value; Value=Math.Max(val,min); Invalidate(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Maximum { get=>max; set { max=value; Value=Math.Min(val,max); Invalidate(); } }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get=>val;
        set { int v=Math.Clamp(value,min,max); if(v==val) return; val=v; Invalidate(); ValueChanged?.Invoke(this,EventArgs.Empty); }
    }
    public event EventHandler? ValueChanged;
    public ConsoleSlider()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        TabStop=true; Cursor=Cursors.Hand; AccessibleRole=AccessibleRole.Slider;
    }
    private int TrackLength => (Vertical ? Height : Width)-18;
    private int Position => 9+(int)Math.Round(TrackLength*(val-min)/(double)Math.Max(1,max-min));
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        if(Vertical){g.TranslateTransform(0,Height);g.RotateTransform(-90);}
        int width=Vertical?Height:Width;
        int y=(Vertical?Width:Height)/2, x=Position;
        using var track=new Pen(Theme.Edge,4) { StartCap=LineCap.Round, EndCap=LineCap.Round };
        using var fill=new Pen(Enabled?Theme.Accent:Theme.Muted,4) { StartCap=LineCap.Round, EndCap=LineCap.Round };
        g.DrawLine(track,9,y,width-9,y);
        int origin=min<0?width/2:9;
        if(x!=origin) g.DrawLine(fill,origin,y,x,y);
        if(min<0) {using var center=new Pen(Theme.Muted); g.DrawLine(center,origin,y-5,origin,y+5);}
        using var knob=new SolidBrush(Enabled?Theme.Text:Theme.Muted);
        using var rim=new Pen(Enabled?Theme.Accent:Theme.Edge,2);
        g.FillEllipse(knob,x-6,y-6,12,12); g.DrawEllipse(rim,x-6,y-6,12,12);
        g.ResetTransform();
        if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-1,-1));
    }
    private void MoveTo(Point point)
    {
        int position=Vertical?Height-point.Y:point.X;
        Value=min+(int)Math.Round(Math.Clamp((position-9)/(double)Math.Max(1,TrackLength),0,1)*(max-min));
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e); if(e.Button!=MouseButtons.Left) return;
        Focus(); Capture=true; MoveTo(e.Location);
    }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if(Capture) MoveTo(e.Location); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Capture=false; }
    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        int next=e.KeyCode switch
        {
            Keys.Left or Keys.Down => val-1, Keys.Right or Keys.Up => val+1,
            Keys.Home=>min, Keys.End=>max, Keys.PageDown=>val-Math.Max(1,(max-min)/10),
            Keys.PageUp=>val+Math.Max(1,(max-min)/10), _=>val
        };
        if(next!=val) { Value=next; e.Handled=true; }
        base.OnKeyDown(e);
    }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
}

internal sealed class StudioCombo : ComboBox
{
    public StudioCombo() { DrawMode=DrawMode.OwnerDrawFixed; ItemHeight=26; FlatStyle=FlatStyle.Flat; }
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if(e.Index<0 || e.Index>=Items.Count) return;
        bool selected=(e.State & DrawItemState.Selected)!=0;
        using var b=new SolidBrush(selected?Theme.Active:Theme.Bg);
        e.Graphics.FillRectangle(b,e.Bounds);
        TextRenderer.DrawText(e.Graphics,GetItemText(Items[e.Index]),Font,
            Rectangle.Inflate(e.Bounds,-8,0),Theme.Text,TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if(m.Msg!=0x000F || !IsHandleCreated || DropDownStyle!=ComboBoxStyle.DropDownList) return;
        using var g=Graphics.FromHwnd(Handle);
        using var b=new SolidBrush(Theme.Bg); g.FillRectangle(b,ClientRectangle);
        using var pen=new Pen(Focused?Theme.Accent:Theme.Edge);
        g.DrawRectangle(pen,0,0,Width-1,Height-1);
        TextRenderer.DrawText(g,Text,Font,new Rectangle(9,0,Width-38,Height),Theme.Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        using var arrow=new Pen(Theme.Muted,1.5f);
        int x=Width-17,y=Height/2-2;
        g.DrawLines(arrow,new Point[]{new(x-4,y),new(x,y+4),new(x+4,y)});
    }
}

