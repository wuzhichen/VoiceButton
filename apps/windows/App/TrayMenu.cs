using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VoiceButton {
// Keep native menu navigation, accelerator handling and accessibility. Paint only the surface.
internal sealed class TrayMenu : ToolStripProfessionalRenderer {
    readonly bool dark;
    public readonly Color Paper,Ink,Muted,Accent,Line,Hover;
    public TrayMenu(bool night){
        dark=night;
        Paper=Tone(0xFCFDFD,0x222627);Ink=Tone(0x151B1D,0xF8FAF9);
        Muted=Tone(0x546168,0xB8C4C6);Accent=Tone(0x007866,0x52DDC6);
        Line=Tone(0xDFE6E5,0x404849);Hover=Tone(0xE5F5F1,0x304541);
        RoundedEdges=false;
    }
    Color Tone(int light,int night){return Color.FromArgb((dark?night:light)|unchecked((int)0xff000000));}
    public void Apply(ToolStripDropDownMenu menu){
        menu.Opened-=RoundPopup;menu.Opened+=RoundPopup;
        menu.ShowImageMargin=false;menu.ShowCheckMargin=SystemInformation.HighContrast;
        menu.Renderer=SystemInformation.HighContrast?(ToolStripRenderer)new ToolStripSystemRenderer():this;
        menu.BackColor=SystemInformation.HighContrast?SystemColors.Menu:Paper;
        var scale=Math.Max(menu.DeviceDpi/96f,menu.Font.GetHeight()/menu.Font.GetHeight(96f));
        menu.MinimumSize=SystemInformation.HighContrast?Size.Empty:new Size((int)((menu is ContextMenuStrip?292:178)*scale)+2,0);
        menu.Padding=new Padding(1,5,1,5);
    }
    static void RoundPopup(object sender,EventArgs e){
        var menu=(ToolStripDropDownMenu)sender;
        if(SystemInformation.HighContrast){menu.Region=null;return;}
        Surface.Corners(menu);
        int d=(int)(18*menu.Font.GetHeight()/menu.Font.GetHeight(96f));
        int w=menu.Width,h=menu.Height;
        if(w<d||h<d)return;
        using(var path=new GraphicsPath()){
            path.AddArc(0,0,d,d,180,90);path.AddArc(w-d,0,d,d,270,90);
            path.AddArc(w-d,h-d,d,d,0,90);path.AddArc(0,h-d,d,d,90,90);
            path.CloseFigure();menu.Region=new Region(path);
        }
    }
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(Paper);}
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
        using(var p=new Pen(Line))e.Graphics.DrawRectangle(p,0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1);
    }
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){
        int y=e.Item.Height/2,x=(int)(e.Item.Font.GetHeight()*0.8);
        using(var p=new Pen(Line))e.Graphics.DrawLine(p,x,y,e.Item.Width-x,y);
    }
    public static void Round(Graphics g,Color color,Rectangle rect,int radius){
        int d=radius*2;
        using(var path=new GraphicsPath())using(var brush=new SolidBrush(color)){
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
        if(theme==null){base.OnPaint(e);return;}
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        float scale=Scale;
        Func<int,int> p=n=>(int)Math.Round(n*scale);
        int w=Width,h=Height,edge=p(16),left=p(40);
        if(State!=null){
            using(var title=new Font(Font.FontFamily,11.5f,FontStyle.Bold))
            using(var small=new Font(Font.FontFamily,9f)){
                Draw(g,"VoiceButton",title,theme.Ink,edge,p(5),p(115),p(24));
                int name=TextRenderer.MeasureText(g,"VoiceButton",title,Size.Empty,TextFormatFlags.NoPadding).Width;
                Draw(g,Program.Version,small,theme.Muted,edge+name+p(7),p(7),p(55),p(22));
                Color status=Healthy?theme.Accent:theme.Muted;
                int sw=TextRenderer.MeasureText(g,State,small,Size.Empty,TextFormatFlags.NoPadding).Width;
                using(var b=new SolidBrush(status))g.FillEllipse(b,w-edge-sw-p(13),p(14),p(7),p(7));
                Draw(g,State,small,status,w-edge-sw-p(2),p(5),sw+p(2),p(24),true);
                Draw(g,Recent,small,theme.Muted,edge,p(29),w-2*edge,p(20));
                Draw(g,Route,small,theme.Accent,edge,p(49),w-2*edge,p(21));
            }
            return;
        }
        if(Selected||Pressed)TrayMenu.Round(g,theme.Hover,new Rectangle(p(6),1,w-p(12),h-2),p(6));
        using(var icons=new Font("Segoe MDL2 Assets",10f)){
            Draw(g,child&&Checked?"\uE73E":glyph,icons,child?theme.Accent:theme.Muted,edge,0,p(21),h);
            if(HasDropDownItems)Draw(g,"\uE76C",icons,theme.Muted,w-edge-p(16),0,p(16),h,true);
        }
        int end=w-edge;
        if(toggle){
            int x=end-p(30),y=(h-p(16))/2;
            TrayMenu.Round(g,Checked?theme.Accent:theme.Muted,new Rectangle(x,y,p(30),p(16)),p(8));
            using(var brush=new SolidBrush(theme.Paper))g.FillEllipse(brush,x+p(Checked?16:2),y+p(2),p(12),p(12));
            end=x-p(6);
        }else if(detail.Length>0){
            end-=HasDropDownItems?p(20):0;
            using(var small=new Font(Font.FontFamily,9f)){
                int dw=TextRenderer.MeasureText(g,detail,small,Size.Empty,TextFormatFlags.NoPadding).Width+p(4);
                Draw(g,detail,small,theme.Muted,end-dw,0,dw,h,true);end-=dw+p(6);
            }
        }
        Draw(g,Text,Font,theme.Ink,left,0,end-left,h);
    }
}
}