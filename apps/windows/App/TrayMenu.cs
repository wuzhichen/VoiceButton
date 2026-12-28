using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VoiceButton {
// Keep native menu navigation, accelerator handling and accessibility. Paint only the surface.
internal sealed class TrayMenu : ToolStripProfessionalRenderer, IDisposable {
    readonly bool dark;
    public readonly Color Paper,Ink,Muted,Accent,Line,Hover;
    internal readonly Pen LinePen;
    internal readonly SolidBrush PaperBrush,MutedBrush,AccentBrush,LineBrush,HoverBrush;
    internal readonly Font TitleFont,SmallFont,IconFont;
    bool disposed;
    public TrayMenu(bool night){
        dark=night;
        Paper=Tone(243,32);Ink=Tone(27,245);
        Muted=Tone(87,190);Accent=Tone(36,240);
        Line=Tone(207,78);Hover=Tone(231,58);
        LinePen=new Pen(Line);
        PaperBrush=new SolidBrush(Paper);MutedBrush=new SolidBrush(Muted);
        AccentBrush=new SolidBrush(Accent);LineBrush=new SolidBrush(Line);HoverBrush=new SolidBrush(Hover);
        TitleFont=new Font("Microsoft YaHei UI",11.5f,FontStyle.Bold);
        SmallFont=new Font("Microsoft YaHei UI",9f);
        IconFont=new Font("Segoe MDL2 Assets",10f);
        RoundedEdges=false;
    }
    public void Dispose(){
        if(disposed)return;disposed=true;
        LinePen.Dispose();PaperBrush.Dispose();MutedBrush.Dispose();AccentBrush.Dispose();LineBrush.Dispose();HoverBrush.Dispose();
        TitleFont.Dispose();SmallFont.Dispose();IconFont.Dispose();
    }
    internal bool Ready{get{return !disposed;}}
    Color Tone(int light,int night){return Look.Gray(dark,light,night);}
    public void Apply(ToolStripDropDownMenu menu){
        menu.Opened-=RoundPopup;menu.Opened+=RoundPopup;
        menu.ShowImageMargin=false;menu.ShowCheckMargin=SystemInformation.HighContrast;
        menu.Renderer=SystemInformation.HighContrast?(ToolStripRenderer)new ToolStripSystemRenderer():this;
        menu.BackColor=SystemInformation.HighContrast?SystemColors.Menu:Paper;
        var scale=Math.Max(menu.DeviceDpi/96f,menu.Font.GetHeight()/menu.Font.GetHeight(96f));
        menu.MinimumSize=SystemInformation.HighContrast?Size.Empty:new Size((int)((menu is ContextMenuStrip?292:178)*scale)+2,0);
        menu.Padding=new Padding(1,5,1,5);
    }
    static void ReplaceRegion(Control menu,Region next){
        var old=menu.Region;
        menu.Region=next;
        if(old!=null)old.Dispose();
    }
    static void RoundPopup(object sender,EventArgs e){
        var menu=(ToolStripDropDownMenu)sender;
        if(SystemInformation.HighContrast){ReplaceRegion(menu,null);return;}
        Surface.Corners(menu);
        int d=(int)(18*menu.Font.GetHeight()/menu.Font.GetHeight(96f));
        int w=menu.Width,h=menu.Height;
        if(w<d||h<d)return;
        using(var path=new GraphicsPath()){
            path.AddArc(0,0,d,d,180,90);path.AddArc(w-d,0,d,d,270,90);
            path.AddArc(w-d,h-d,d,d,0,90);path.AddArc(0,h-d,d,d,90,90);
            path.CloseFigure();ReplaceRegion(menu,new Region(path));
        }
    }
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(Paper);}
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
        if(!disposed)e.Graphics.DrawRectangle(LinePen,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
    }
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){
        if(disposed)return;
        int y=e.Item.Height/2,x=(int)(e.Item.Font.GetHeight()*0.8);
        e.Graphics.DrawLine(LinePen,x,y,e.Item.Width-x,y);
    }
    public static void Round(Graphics g,Color color,Rectangle rect,int radius){
        using(var brush=new SolidBrush(color))Round(g,brush,rect,radius);
    }
    internal static void Round(Graphics g,Brush brush,Rectangle rect,int radius){
        int d=radius*2;
        using(var path=new GraphicsPath()){
            path.AddArc(rect.Left,rect.Top,d,d,180,90);path.AddArc(rect.Right-d,rect.Top,d,d,270,90);
            path.AddArc(rect.Right-d,rect.Bottom-d,d,d,0,90);path.AddArc(rect.Left,rect.Bottom-d,d,d,90,90);
            path.CloseFigure();g.FillPath(brush,path);
        }
    }
}
internal sealed class TrayRow:ToolStripMenuItem {
    readonly string glyph,detail;
    readonly bool toggle,child;
    public string State,Recent,Route;
    public bool Healthy;
    public TrayRow(string title,string symbol="",string value="",bool isToggle=false,bool nested=false):base(title){
        glyph=symbol;detail=value;toggle=isToggle;child=nested;
        if(value.Length>0)AccessibleName=title+" "+value;
    }
    // Framework 4.8 may report 96 for a tray popup even with 144-DPI fonts.
    float Scale {get{return Math.Max(Owner==null?1:Owner.DeviceDpi/96f,Font.GetHeight()/Font.GetHeight(96f));}}
    public override Size GetPreferredSize(Size limit){
        if(SystemInformation.HighContrast)return base.GetPreferredSize(limit);
        float scale=Scale;
        return new Size((int)((child?178:292)*scale),(int)((State==null?30:76)*scale));
    }
    static void Draw(Graphics g,string text,Font font,Color color,int x,int y,int w,int h,bool right=false){
        TextRenderer.DrawText(g,text,font,new Rectangle(x,y,w,h),color,
            TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|
            TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|(right?TextFormatFlags.Right:TextFormatFlags.Left));
    }
    protected override void OnPaint(PaintEventArgs e){
        var theme=Owner.Renderer as TrayMenu;
        if(theme==null||!theme.Ready){base.OnPaint(e);return;}
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        float scale=Scale;
        Func<int,int> p=n=>(int)Math.Round(n*scale);
        int w=Width,h=Height,edge=p(16),left=p(40);
        if(State!=null){
            Draw(g,"VoiceButton",theme.TitleFont,theme.Ink,edge,p(5),p(115),p(24));
            int name=TextRenderer.MeasureText(g,"VoiceButton",theme.TitleFont,Size.Empty,TextFormatFlags.NoPadding).Width;
            Draw(g,Program.Version,theme.SmallFont,theme.Muted,edge+name+p(7),p(7),p(55),p(22));
            Color status=Healthy?theme.Accent:theme.Muted;
            int sw=TextRenderer.MeasureText(g,State,theme.SmallFont,Size.Empty,TextFormatFlags.NoPadding).Width;
            g.FillEllipse(Healthy?theme.AccentBrush:theme.MutedBrush,w-edge-sw-p(13),p(14),p(7),p(7));
            Draw(g,State,theme.SmallFont,status,w-edge-sw-p(2),p(5),sw+p(2),p(24),true);
            Draw(g,Recent,theme.SmallFont,theme.Muted,edge,p(29),w-2*edge,p(20));
            Draw(g,Route,theme.SmallFont,theme.Accent,edge,p(49),w-2*edge,p(21));
            return;
        }
        if(Enabled&&(Selected||Pressed))TrayMenu.Round(g,theme.HoverBrush,new Rectangle(p(6),1,w-p(12),h-2),p(6));
        Draw(g,child&&Checked?"\uE73E":glyph,theme.IconFont,child?theme.Accent:theme.Muted,edge,0,p(21),h);
        if(HasDropDownItems)Draw(g,"\uE76C",theme.IconFont,theme.Muted,w-edge-p(16),0,p(16),h,true);
        int end=w-edge;
        if(toggle){
            int x=end-p(30),y=(h-p(16))/2;
            TrayMenu.Round(g,Checked?theme.AccentBrush:theme.LineBrush,new Rectangle(x,y,p(30),p(16)),p(8));
            g.FillEllipse(theme.PaperBrush,x+p(Checked?16:2),y+p(2),p(12),p(12));
            end=x-p(6);
        }else if(detail.Length>0){
            end-=HasDropDownItems?p(20):0;
            int dw=TextRenderer.MeasureText(g,detail,theme.SmallFont,Size.Empty,TextFormatFlags.NoPadding).Width+p(4);
            Draw(g,detail,theme.SmallFont,theme.Muted,end-dw,0,dw,h,true);end-=dw+p(6);
        }
        Draw(g,Text,Enabled?Font:theme.SmallFont,Enabled?theme.Ink:theme.Muted,left,0,end-left,h);
    }
}
}