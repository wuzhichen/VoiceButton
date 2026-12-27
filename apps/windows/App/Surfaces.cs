using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VoiceButton {
internal static class Surface {
    [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)]static extern int SetWindowTheme(IntPtr hwnd,string app,string id);
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    public static void Corners(Control c){
        if(SystemInformation.HighContrast)return;
        if(c is Form){
            int dark=Look.Dark?1:0,caption=ColorTranslator.ToWin32(c.BackColor),text=ColorTranslator.ToWin32(c.ForeColor);
            // Windows 11 accepts explicit caption and text colors. Earlier versions retain native chrome.
            DwmSetWindowAttribute(c.Handle,20,ref dark,4);
            DwmSetWindowAttribute(c.Handle,35,ref caption,4);
            DwmSetWindowAttribute(c.Handle,36,ref text,4);
        }
        int round=2;
        DwmSetWindowAttribute(c.Handle,33,ref round,4);
    }
    public static void Paint(Graphics g,Control c,Color fill,Color line,bool focus){
        using(var background=new SolidBrush(c.Parent==null?Look.Bg:c.Parent.BackColor))g.FillRectangle(background,c.ClientRectangle);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float unit=c.DeviceDpi/96f,d=16*unit;
        float l=unit,r=c.Width-l-1,b=c.Height-l-1;
        if(r-l<d||b-l<d)return;
        using(var path=new GraphicsPath())using(var brush=new SolidBrush(fill))
        using(var pen=new Pen(focus?Look.Accent:line,unit*(focus?1.6f:1))){
            path.AddArc(l,l,d,d,180,90);path.AddArc(r-d,l,d,d,270,90);
            path.AddArc(r-d,b-d,d,d,0,90);path.AddArc(l,b-d,d,d,90,90);
            path.CloseFigure();g.FillPath(brush,path);g.DrawPath(pen,path);
        }
    }
    public static Color Line{get{return Look.Line;}}
    public static void Editor(Control owner,LocalEdit edit){
        if(SystemInformation.HighContrast){owner.Controls.Add(edit);return;}
        if(Look.Dark)edit.HandleCreated+=(o,e)=>SetWindowTheme(edit.Handle,"DarkMode_Explorer",null);
        var frame=new EditorFrame{Bounds=edit.Bounds,Padding=new Padding(10,7,7,7),TabIndex=edit.TabIndex};
        edit.BorderStyle=BorderStyle.None;edit.Dock=DockStyle.Fill;edit.BackColor=Look.Field;edit.ForeColor=Look.Ink;
        frame.Controls.Add(edit);owner.Controls.Add(frame);
        edit.GotFocus+=(o,e)=>frame.Invalidate();edit.LostFocus+=(o,e)=>frame.Invalidate();
        frame.MouseDown+=(o,e)=>edit.Focus();
    }
    sealed class EditorFrame:Panel {
        public EditorFrame(){DoubleBuffered=true;}
        protected override void OnPaint(PaintEventArgs e){PaintFrame(e.Graphics);}
        void PaintFrame(Graphics g){Surface.Paint(g,this,Look.Field,Line,ContainsFocus);}
    }
}
internal sealed class SoftButton:Button {
    bool over,down;
    public SoftButton(){DoubleBuffered=true;}
    protected override void OnMouseEnter(EventArgs e){over=true;base.OnMouseEnter(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){over=false;base.OnMouseLeave(e);Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){down=true;base.OnMouseDown(e);Invalidate();}
    protected override void OnMouseCaptureChanged(EventArgs e){down=false;base.OnMouseCaptureChanged(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        if(SystemInformation.HighContrast){base.OnPaint(e);return;}
        bool primary=BackColor==Look.Accent;
        Color fill=!Enabled?Look.Bg:primary?(down?Look.Gray(Look.Dark,76,194):over?Look.Gray(Look.Dark,56,220):BackColor):
            down?Look.Pressed:over?Look.Hover:BackColor;
        Surface.Paint(e.Graphics,this,fill,primary&&Enabled?fill:Surface.Line,Focused&&ShowFocusCues);
        TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Enabled?ForeColor:Look.Soft,
            TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        if(Focused&&ShowFocusCues&&primary)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(ClientRectangle,-6,-5),ForeColor,fill);
    }
}
internal sealed class SoftCombo:ComboBox {
    public SoftCombo(){
        DropDownStyle=ComboBoxStyle.DropDownList;
        if(!SystemInformation.HighContrast){
            BackColor=Look.Field;ForeColor=Look.Ink;
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            DrawMode=DrawMode.OwnerDrawFixed;
            SelectedIndexChanged+=(o,e)=>Invalidate();DropDownClosed+=(o,e)=>Invalidate();
            GotFocus+=(o,e)=>Invalidate();LostFocus+=(o,e)=>Invalidate();
        }
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);if(DrawMode==DrawMode.OwnerDrawFixed)ItemHeight=Font.Height+Math.Max(5,Font.Height/2);}
    protected override void WndProc(ref Message m){
        if((m.Msg==0x317||m.Msg==0x318)&&m.WParam!=IntPtr.Zero&&GetStyle(ControlStyles.UserPaint)){
            using(var g=Graphics.FromHdc(m.WParam))using(var args=new PaintEventArgs(g,ClientRectangle))OnPaint(args);
            return;
        }
        base.WndProc(ref m);
    }
    protected override void OnDrawItem(DrawItemEventArgs e){
        if(e.Index<0)return;
        bool selected=(e.State&DrawItemState.Selected)!=0;
        using(var brush=new SolidBrush(selected?Look.Accent:Look.Field))e.Graphics.FillRectangle(brush,e.Bounds);
        var r=Rectangle.Inflate(e.Bounds,-8,0);
        TextRenderer.DrawText(e.Graphics,GetItemText(Items[e.Index]),Font,r,selected?Look.OnAccent:Look.Ink,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
    }
    protected override void OnPaint(PaintEventArgs e){
        if(SystemInformation.HighContrast){base.OnPaint(e);return;}
        Surface.Paint(e.Graphics,this,Enabled?Look.Field:Look.Bg,Surface.Line,Focused);
        int pad=(int)(10*DeviceDpi/96f),x=Width-2*pad,y=Height/2;
        Color ink=Enabled?Look.Ink:Look.Soft;
        TextRenderer.DrawText(e.Graphics,GetItemText(SelectedItem),Font,new Rectangle(pad,0,Width-4*pad,Height),ink,
            TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        using(var pen=new Pen(ink,1.5f*DeviceDpi/96f))e.Graphics.DrawLines(pen,new[]{new Point(x-pad/2,y-pad/5),new Point(x,y+pad/4),new Point(x+pad/2,y-pad/5)});
    }
}
}