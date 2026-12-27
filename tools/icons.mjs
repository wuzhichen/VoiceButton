// Node 18+. Windows 1.0.0 artwork and SVG references only. Never overwrite the shared macOS reference.
import {readFileSync, writeFileSync} from 'node:fs';
const file=name=>new URL('../shared/design/'+name,import.meta.url);
const {icon:I}=JSON.parse(readFileSync(file('windows-1.0.0.json'),'utf8'));
const verify=process.argv.includes('--check');
function out(name,bytes){
  const next=Buffer.from(bytes);
  if(verify){
    const saved=readFileSync(file(name));
    if(!saved.equals(next))throw Error(name+' is out of sync; run node tools/icons.mjs');
  }else writeFileSync(file(name),next);
  console.log(verify?'OK':'Wrote', name, next.length);
}
const cache=new Map();
function raster(n){
  if(cache.has(n))return cache.get(n);
  const px=Buffer.alloc(n*n*4),d=I.canvas;
  for(let y=0;y<n;y++)for(let x=0;x<n;x++){
    let a=0,c=[0,0,0];
    for(let u=0;u<4;u++)for(let v=0;v<4;v++){
      const X=(x+(u+0.5)/4)/n*d,Y=(y+(v+0.5)/4)/n*d;
      if(Math.hypot(Math.max(Math.abs(X-I.center)-I.flatExtent,0),Math.max(Math.abs(Y-I.center)-I.flatExtent,0))>I.cornerRadius)continue;
      const wave=I.barCenters.some((cx,j)=>Math.hypot(X-cx,Math.max(0,Math.abs(Y-I.center)-I.halfHeights[j]+I.capInset))<I.radius);
      for(let k=0;k<3;k++)c[k]+=wave?I.ink[k]:Math.round(I.gradientBottom[k]+(d-Y)*(I.gradientTop[k]-I.gradientBottom[k])/d);
      a++;
    }
    const o=4*(y*n+x);
    for(let k=0;k<3;k++)px[o+k]=a?Math.round(c[k]/a):0;
    px[o+3]=Math.round(255*a/16);
  }
  cache.set(n,px);return px;
}
function ico(sizes){
  const hdr=Buffer.alloc(6+16*sizes.length),chunks=[];let offset=hdr.length;
  hdr.writeUInt16LE(1,2);hdr.writeUInt16LE(sizes.length,4);
  for(const [i,n] of sizes.entries()){
    const rgba=raster(n),part=Buffer.alloc(40+n*n*4+4*Math.ceil(n/32)*n),p=6+i*16;
    hdr[p]=hdr[p+1]=n;hdr.writeUInt16LE(1,p+4);hdr.writeUInt16LE(32,p+6);
    hdr.writeUInt32LE(part.length,p+8);hdr.writeUInt32LE(offset,p+12);offset+=part.length;
    [40,n,2*n].forEach((v,j)=>part.writeUInt32LE(v,j*4));
    part.writeUInt16LE(1,12);part.writeUInt16LE(32,14);part.writeUInt32LE(n*n*4,20);
    for(let y=0;y<n;y++)for(let x=0;x<n;x++){
      const o=40+4*((n-y-1)*n+x),k=4*(y*n+x);
      part[o]=rgba[k+2];part[o+1]=rgba[k+1];part[o+2]=rgba[k];part[o+3]=rgba[k+3];
    }
    chunks.push(part);
  }
  return Buffer.concat([hdr,...chunks]);
}
function svg(content){return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32" width="128" height="128">\n${content}\n</svg>\n`;}
const hex=rgb=>'#'+rgb.map(v=>Math.round(v).toString(16).padStart(2,'0')).join('');
const bars=I.barCenters.map((x,j)=>`M${x} ${I.center-I.halfHeights[j]+I.capInset}V${I.center+I.halfHeights[j]-I.capInset}`).join(' ');
const margin=Number((I.center-I.cornerRadius-I.flatExtent).toFixed(4));
const size=I.canvas-2*margin;
out('windows-1.0.0.svg',svg(`  <defs><linearGradient id="a" x2="0" y2="1"><stop stop-color="${hex(I.gradientTop)}"/><stop offset="1" stop-color="${hex(I.gradientBottom)}"/></linearGradient></defs>
  <rect x="${margin}" y="${margin}" width="${size}" height="${size}" rx="${I.cornerRadius}" fill="url(#a)"/>
  <path d="${bars}" stroke="${hex(I.ink)}" stroke-width="${I.radius*2}" stroke-linecap="round"/>`));
out('paused.svg',svg(`  <circle cx="16" cy="16" r="15" fill="${I.paused}"/><path d="M12 9v14M20 9v14" stroke="white" stroke-width="4"/>`));
out('speaking.svg',svg(`  <circle cx="16" cy="16" r="15" fill="${I.speaking}"/><circle cx="16" cy="16" r="7" fill="white"/>`));
out('VoiceButton.ico',ico([16,20,24,32,40,48,64,128]));
