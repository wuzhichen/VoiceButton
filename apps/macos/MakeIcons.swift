import Cocoa
import ImageIO
@main struct MakeIcons {
    static func render(_ w:Int,_ h:Int,_ file:String,_ draw:(CGContext)->Void){
        let c=CGContext(data:nil,width:w,height:h,bitsPerComponent:8,bytesPerRow:0,space:CGColorSpace(name:CGColorSpace.sRGB)!,bitmapInfo:CGImageAlphaInfo.premultipliedLast.rawValue)!
        c.translateBy(x:0,y:CGFloat(h));c.scaleBy(x:1,y:-1);draw(c)
        let out=CGImageDestinationCreateWithURL(URL(fileURLWithPath:file) as CFURL,"public.png" as CFString,1,nil)!
        CGImageDestinationAddImage(out,c.makeImage()!,nil);precondition(CGImageDestinationFinalize(out))
    }
    static func main(){
        for size in [16,32,128,256,512] {for scale in [1,2]{
            let px=size*scale, suffix=scale==2 ? "@2x" : ""
            render(px,px,"build/VoiceButton.iconset/icon_\(size)x\(size)\(suffix).png"){ c in
                let inset=CGFloat((Double(px)*0.09765625).rounded()),s=(CGFloat(px)-2*inset)/128
                c.translateBy(x:inset,y:inset);c.scaleBy(x:s,y:s);IconArt.tile(c)
            }
        }}
        func chunk(_ tag:String,_ payload:Data)->Data {
            var n=UInt32(payload.count+8).bigEndian
            return Data(tag.utf8)+withUnsafeBytes(of:&n){Data($0)}+payload
        }
        let types=["icp4","ic11","icp5","ic12","ic07","ic13","ic08","ic14","ic09","ic10"]
        var entries=Data(),i=0
        for size in [16,32,128,256,512] {for scale in [1,2]{
            let suffix=scale==2 ? "@2x" : ""
            let bytes=try! Data(contentsOf:URL(fileURLWithPath:"build/VoiceButton.iconset/icon_\(size)x\(size)\(suffix).png"))
            entries.append(chunk(types[i],bytes));i+=1
        }}
        let icns=chunk("icns",entries)
        try! icns.write(to:URL(fileURLWithPath:"build/VoiceButton.icns"))
        guard let icons=CGImageSourceCreateWithData(icns as CFData,nil) else {fatalError("ICNS decoding failed")}
        let sizes=(0..<CGImageSourceGetCount(icons)).compactMap{CGImageSourceCreateImageAtIndex(icons,$0,nil)?.width}
        print("Decoded icon sizes:",sizes);precondition(sizes.contains(1024))
        render(680,240,"build/IconPreview.png"){c in
            c.setFillColor(red:0.92,green:0.94,blue:0.95,alpha:1);c.fill(CGRect(x:0,y:0,width:680,height:240))
            c.saveGState();c.translateBy(x:24,y:24);c.scaleBy(x:1.5,y:1.5);IconArt.tile(c);c.restoreGState()
            for (i,mode) in [-1,0,-2].enumerated(){c.saveGState();c.translateBy(x:296+CGFloat(i)*132,y:86);c.scaleBy(x:3.4,y:3.4);IconArt.glyph(c,mode);c.restoreGState()}
        }
    }
}
