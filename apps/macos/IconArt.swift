import Cocoa

enum IconArt {
    static let frames:[[CGFloat]] = [[3,9,3],[5,8,2],[7,5,3],[5,4,6],[3,6,7],[2,8,5],[3,9,3],[4,7,5],[5,5,7],[3,7,5]]
    static func path(_ c:CGContext,_ rect:CGRect,_ r:CGFloat){c.addPath(CGPath(roundedRect:rect,cornerWidth:r,cornerHeight:r,transform:nil))}
    static func bar(_ c:CGContext,_ x:CGFloat,_ top:CGFloat,_ bottom:CGFloat){c.move(to:CGPoint(x:x,y:top));c.addLine(to:CGPoint(x:x,y:bottom));c.strokePath()}
    // Same paths as VoiceButton-Icon.svg, in top-left coordinates.
    static func tile(_ c:CGContext){
        c.setFillColor(red:248/255,green:250/255,blue:249/255,alpha:1);path(c,CGRect(x:0,y:0,width:128,height:128),30);c.fillPath()
        c.setStrokeColor(red:21/255,green:27/255,blue:29/255,alpha:1);c.setLineWidth(7);path(c,CGRect(x:31,y:17,width:66,height:94),33);c.strokePath()
        c.setLineWidth(6);bar(c,64,18,30)
        c.setStrokeColor(red:18/255,green:191/255,blue:166/255,alpha:1);c.setLineWidth(6.5);c.setLineCap(.round)
        for (i,h) in [3,10,18,10,3].enumerated(){bar(c,44+10*CGFloat(i),52-CGFloat(h),52+CGFloat(h))}
    }
    static func glyph(_ c:CGContext,_ mode:Int){
        c.setStrokeColor(gray:0,alpha:1);c.setFillColor(gray:0,alpha:1);c.setLineWidth(1.8);c.setLineCap(.round)
        path(c,CGRect(x:3.6,y:1.5,width:12.8,height:17),6.4);c.strokePath()
        switch mode {
        case -1: path(c,CGRect(x:8.8,y:4,width:2.4,height:6),1.2);c.fillPath()
        case -2: c.setLineWidth(2);bar(c,8,7,13);bar(c,12,7,13)
        case -3: c.setLineWidth(2);bar(c,10,5.7,10);c.fillEllipse(in:CGRect(x:8.9,y:12.5,width:2.2,height:2.2))
        default:for (i,h) in frames[mode%frames.count].enumerated(){bar(c,7+3*CGFloat(i),9.5-h/2,9.5+h/2)}
        }
    }
    static func status(_ n:Int)->NSImage {
        let image=NSImage(size:NSSize(width:20,height:20),flipped:true){ _ in
            guard let c=NSGraphicsContext.current?.cgContext else{return false}
            c.saveGState();glyph(c,n);c.restoreGState();return true
        };image.isTemplate=true;return image
    }
}
