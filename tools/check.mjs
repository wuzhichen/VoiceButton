// Fast consistency checks. No platform build, network access, external packages or UI input.
import {readFileSync, readdirSync} from 'node:fs';
import {createHash} from 'node:crypto';
import assert from 'node:assert/strict';
const file = name => new URL('../'+name,import.meta.url);
const text = name => readFileSync(file(name),'utf8');
const read = name => JSON.parse(text(name));
const target=read('shared/design/tokens.json');
const ui=read('shared/design/windows-1.0.0.json'), rules=read('shared/behavior.json');
const {cases,defaults}=read('shared/tests/GestureVectors.json');
const cs=name=>text('apps/windows/App/'+name+'.cs');
const menu=cs('Program'), diag=cs('Diagnostics'), capture=cs('Capture'), engine=cs('Gesture'), config=cs('Settings');
assert.equal(rules.product,ui.appName);
assert.equal(cases.length,new Set(cases.map(c=>c.id)).size,'duplicate test id');
assert.ok(cases.length>=20);
for(const item of cases){
  assert.equal(item.counts.length,3,item.id);
  let clock=-1;
  for(const event of item.events){assert.ok(event[0]>=clock,item.id);clock=event[0];}
}
assert.equal(defaults.holdMs,rules.defaults.holdMs);
assert.equal(defaults.recheckMs,rules.interaction.enterRecheckMs);
assert.equal(defaults.cooldownMs,rules.interaction.cooldownMs);
assert.equal(defaults.doubleEnabled,rules.defaults.doubleEnter);
assert.equal(rules.interaction.sendOnRelease,false);
assert.equal(rules.interaction.restoreMiddleAfterHold,false);
assert.equal(rules.interaction.voiceLimitMs,null);
assert.equal(rules.defaults.launchAtLogin,false);
const includes=(source,needle)=>assert.ok(source.includes(needle),'Baseline drift: '+needle);
includes(config,'Holds={'+rules.holdChoicesMs.join(',')+'}');
includes(config,'Buttons={'+rules.allowedButtons.join(',')+'}');
includes(config,'Hold='+defaults.holdMs+',Button='+rules.defaults.mouseButton);
includes(engine,'dispatchAt=t+'+defaults.recheckMs);
includes(engine,'coolUntil=t+'+defaults.cooldownMs);
includes(engine,'tailUntil=t+'+rules.interaction.tailGuardMs);
includes(engine,'quiet>='+rules.capture.quietMs);
includes(engine,'elapsed>='+rules.capture.minAfterUpMs);
includes(engine,'elapsed>='+rules.capture.settleTimeoutMs);
includes(text('apps/windows/build.ps1'),'$shared\\design\\VoiceButton.ico');
includes(text('apps/windows/build.ps1'),'$shared\\tests\\GestureVectors.json');
let cursor=menu.indexOf('void Rebuild()');
for(const [id,label] of ui.menu){
  if(id==='status'||id==='lastAction')continue;
  const next=menu.indexOf('"'+label, cursor);
  assert.ok(next>cursor,'menu label/order: '+id);cursor=next;
}
for(const s of ui.diagnostics)includes(diag,s);
for(const s of ui.capture)includes(capture,s);
for(const [component,view] of [[diag,ui.layout.diagnostics],[capture,ui.layout.capture]]){
  includes(component,'Look.Form(this,'+view.width+','+view.height+',');
  includes(component,view.editor.join(','));
}
for(const [name,value] of Object.entries(ui.palette)){
  if(name==='button'){includes(diag,'Color.White');continue;}
  const rgb=value.substring(1).match(/../g).map(v=>parseInt(v,16));
  includes(diag,'FromArgb('+rgb.join(',')+')');
}
for(const state of ['paused','speaking']){
  const rgb=ui.icon[state].substring(1).match(/../g).map(v=>parseInt(v,16));
  includes(menu,'FromArgb('+rgb.join(',')+')');
}
console.log('OK: '+cases.length+' shared cases, Windows menu/labels/layout/colors, gesture defaults.');
// The current product design and the frozen Windows implementation are distinct.
const swift = name => text('apps/macos/'+name+'.swift');
const main = swift('main'), settings = swift('VoiceSettings'), access = swift('Permissions'), art = swift('IconArt');
assert.equal(target.appName,rules.product);
const svg = text('shared/design/'+target.icon.asset);
assert.equal(svg,text('apps/macos/VoiceButton-Icon.svg'),'Mac SVG and product master differ');
for(const color of [target.icon.background,target.icon.ink,target.icon.wave]) includes(svg,color.toLowerCase());
includes(svg,'viewBox="0 0 '+target.icon.canvas+' '+target.icon.canvas+'"');
includes(art,'['+target.icon.halfHeights.join(',')+'].enumerated()');
includes(art,JSON.stringify(target.status.frames));
includes(main,'timeInterval:'+target.status.frameMs/1000+',');
includes(main,'accessibilityDisplayShouldReduceMotion');
for(const [source,view] of [[settings,target.layout.settings],[access,target.layout.permissions],[main,target.layout.capture]]){
  includes(source,'width:'+view.width+',height:'+view.height+')');
}
includes(settings,'place(scroll,'+target.layout.settings.editor.join(',')+')');
const [x,y,w,h]=target.layout.capture.editor;
includes(main,'x:'+x+',y:'+(target.layout.capture.height-y-h)+',width:'+w+',height:'+h);
for(const label of target.settings) includes(settings,label);
for(const label of target.permissions) includes(access,label);
includes(swift('VoiceKeys'),JSON.stringify(target.modes));
let offset=main.indexOf('func menuNeedsUpdate');
assert.ok(offset>=0);
for(const label of target.menu){
  const next=main.indexOf('"'+label,offset);
  assert.ok(next>offset,'macOS menu order: '+label);offset=next;
}
includes(main,'"hold":'+defaults.holdMs+',"trigger":'+rules.defaults.mouseButton);
includes(main,'testing ? '+defaults.doubleMs/1000+' :');
includes(main,'blockedUntil=released+'+defaults.cooldownMs/1000);
includes(main,'deadline:.now()+'+defaults.recheckMs/1000+')');
console.log('OK: '+target.baseline+' reference icon, status frames, settings, permissions, menu, gesture defaults.');
for(const platform of ['windows','macos']){
  const folder='releases/'+platform+'/';
  for(const entry of readdirSync(file(folder),{withFileTypes:true})){
    if(!entry.isDirectory())continue;
    const base=folder+entry.name+'/';
    const hashes=new Set();
    for(const line of text(base+'SHA256SUMS').trim().split(/\r?\n/)){
      const record=/^([a-f0-9]{64})\s+\*?([^\\/:]+)$/i.exec(line);
      assert.ok(record,'bad SHA256SUMS: '+base);
      const [,sha,name]=record;
      assert.ok(name!=='.'&&name!=='..'&&!hashes.has(name));hashes.add(name);
      assert.equal(createHash('sha256').update(readFileSync(file(base+encodeURIComponent(name)))).digest('hex'),sha.toLowerCase(),base+name);
      console.log('OK: '+base+name);
    }
    for(const name of readdirSync(file(base)))if(/\.(exe|zip|dmg)$/i.test(name))assert.ok(hashes.has(name),'Missing checksum: '+base+name);
  }
}
console.log('Not covered: native macOS UI, real hardware and microphone. See docs/parity.md.');
