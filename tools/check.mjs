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
assert.ok(cases.length>=64);
for(let i=1;i<=64;i++)assert.ok(cases.some(c=>c.id==='G'+String(i).padStart(2,'0')),'missing baseline case '+i);
for(const item of cases){
  assert.equal(item.counts.length,3,item.id);
  let clock=-1;
  for(const event of item.events){assert.ok(event[0]>=clock,item.id);clock=event[0];}
}
assert.equal(defaults.holdMs,rules.defaults.holdMs);
assert.equal(defaults.recheckMs,rules.interaction.enterRecheckMs);
assert.equal(defaults.cooldownMs,rules.interaction.cooldownMs);
assert.equal(defaults.doubleEnabled,rules.defaults.doubleEnter);
assert.deepEqual(rules.interaction.doubleEnterComposition,{active:'block',unknown:'allowIfOtherwiseEligible'});
const unknown=cases.find(c=>c.id==='G50');
assert.equal(unknown.initial.unknownComposition,true);
assert.deepEqual(unknown.counts,[0,0,1]);
for(const id of ['G35','G46','G48','G49','G60'])assert.deepEqual(cases.find(c=>c.id===id).counts,[0,0,0],id);
assert.equal(rules.interaction.sendOnRelease,false);
assert.equal(rules.interaction.restoreMiddleAfterHold,false);
assert.equal(rules.interaction.voiceLimitMs,null);
assert.equal(rules.capture.replaceChangedClipboard,false);
assert.equal(rules.defaults.launchAtLogin,false);
const includes=(source,needle)=>assert.ok(source.includes(needle),'Baseline drift: '+needle);
includes(config,'Holds={'+rules.holdChoicesMs.join(',')+'}');
includes(config,'Buttons={'+rules.allowedButtons.join(',')+'}');
includes(config,'Hold='+defaults.holdMs+',Button='+rules.defaults.mouseButton);
includes(engine,'dispatchAt=t+'+defaults.recheckMs);
includes(engine,'coolUntil=t+'+defaults.cooldownMs);
includes(engine,'tailUntil=t+'+rules.interaction.tailGuardMs);
// Compare each native scheduler against the shared limits, in its own units.
for(const [field,name,key] of [['quiet','QuietMs','quietMs'],['elapsed','MinAfterUpMs','minAfterUpMs'],['elapsed','SettleTimeoutMs','settleTimeoutMs']]){
  includes(engine,field+'>='+name);
  assert.match(engine,new RegExp('\\b'+name+'\\s*=\\s*'+rules.capture[key]+'\\b'));
}
const ico='Assets\\VoiceButton.ico';
includes(text('apps/windows/build.ps1'),'/win32icon:$root\\'+ico);
includes(text('apps/windows/VoiceButton.csproj'),'<ApplicationIcon>'+ico+'</ApplicationIcon>');
const generator=text('apps/windows/Assets/MakeIcon.ps1');
for(const input of ['tokens.json','$art.asset','$svg.svg.rect']) includes(generator,input);
// Pin the reproducible Windows export recorded in docs/archive/windows/MacParity-021.md.
assert.equal(createHash('sha256').update(readFileSync(file('apps/windows/Assets/VoiceButton.ico'))).digest('hex'),
  'e3233ff8c8ba1456a5d822f655efc5a28120e0751d8ecbb8e5af3550c18051ec','Windows ICO changed; verify the export');
includes(text('apps/windows/build.ps1'),'$shared\\tests\\GestureVectors.json');
let cursor=menu.indexOf('void Rebuild()');
const menuEnd=menu.indexOf('void Help()',cursor);
assert.ok(cursor>=0 && menuEnd>cursor);
for(const label of target.menu){
  const next=menu.indexOf('"'+label.replace('访达','资源管理器'), cursor);
  assert.ok(next>cursor && next<menuEnd,'Windows menu label/order: '+label);cursor=next;
}
for(const label of ['右侧修饰键使用扫描码','本机诊断与练习…','重置按键状态']) includes(menu,label);
const winSettings=cs('VoiceSettings'), winAccess=cs('Permissions');
for(const s of target.settings) includes(winSettings,s.replace('右 Option','右 Alt'));
includes(cs('Routing'),'Modes={'+target.modes.map(s=>JSON.stringify(s)).join(',')+'}');
for(const s of ['鼠标监听','焦点与组字','可用','不可用','查看诊断','重新检测','关闭']) includes(winAccess,s);
includes(winAccess,'i*'+target.layout.permissions.rowHeight);
for(const s of ui.diagnostics)includes(diag,s);
for(const s of ['松开后自动复制到剪贴板','等待输入法提交文字…','手动复制','Esc 取消','剪贴板已变化'])includes(capture,s);
for(const [component,view] of [[diag,ui.layout.diagnostics],[capture,target.layout.capture],
  [winSettings,target.layout.settings],[winAccess,target.layout.permissions]]){
  includes(component,'Look.Form(this,'+view.width+','+view.height+',');
  if(view.editor)includes(component,view.editor.join(','));
}
// The archived palette belongs to the immutable 1.0.0 release, not the active desktop theme.
assert.deepEqual(ui.palette,{
  ink:'#1C2E38',secondary:'#4C606E',accent:'#047869',surface:'#F5F8FA',
  positive:'#DEF4EE',border:'#C3D3DA',button:'#FFFFFF'
},'Windows 1.0.0 palette drift');
const surfaces=cs('Surfaces'), popup=cs('TrayMenu');
const menuRoles={Bg:'Paper',Ink:'Ink',Soft:'Muted',Line:'Line',Hover:'Hover',Accent:'Accent'};
for(const role of ['Bg','Ink','Soft','Field','Line','Hover','Pressed','Accent','OnAccent']){
  const pair=target.windowsTheme[role];
  assert.equal(pair.length,2,role);
  const levels=pair.map(hex=>{
    assert.match(hex,/^#([A-F0-9]{2})\1\1$/,role+' must use a neutral gray');
    return parseInt(hex.slice(1,3),16);
  });
  includes(diag,role+'=Tone('+levels.join(',')+',');
  if(menuRoles[role])includes(popup,menuRoles[role]+'=Tone('+levels.join(',')+')');
}
includes(menu,'new TrayMenu(Look.Dark)');
includes(diag,'f.BackColor=Bg');
includes(diag,'Surface.Corners(f)');
includes(surfaces,'caption=ColorTranslator.ToWin32(c.BackColor)');
includes(surfaces,'DwmSetWindowAttribute(c.Handle,35,ref caption,4)');
includes(surfaces,'edit.BackColor=Look.Field');
includes(winSettings,'save.BackColor=Look.Accent');
console.log('OK: Windows 1.0.0 palette, current light/dark surfaces, menu and title bar.');
const tray=cs('StatusArt');
includes(tray,'Frames='+JSON.stringify(target.status.frames).replaceAll('[','{').replaceAll(']','}'));
includes(tray,'FrameMs='+target.status.frameMs+';');
for(const s of ['Color.Black','Color.White','Interval=StatusArt.FrameMs','speaking?frame:paused?-2:attention?-3:-1',
  'animate=StatusArt.Animate','if(!speaking||!animate)frame=0','pulse.Enabled=speaking&&animate']) includes(tray,s);
console.log('OK: '+cases.length+' shared cases, Windows ICO, tray, menu, settings, permissions, capture, diagnostics and gesture defaults.');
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
const captureLimits=main.match(/struct CaptureWait\s*\{([^}]*)/s)?.[1] ?? '';
for(const [name,key] of [['quiet','quietMs'],['minAfterUp','minAfterUpMs'],['timeout','settleTimeoutMs']]){
  const value=captureLimits.match(new RegExp('\\b'+name+'\\s*=\\s*([0-9.]+)'))?.[1];
  assert.equal(Number(value)*1000,rules.capture[key],'macOS capture '+name);
}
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
if(process.argv.includes('--release')){
  const version = text('apps/macos/Info.plist').match(/<key>CFBundleShortVersionString<\/key>\s*<string>(\d+\.\d+\.\d+)<\/string>/)?.[1];
  assert.ok(version,'Missing macOS release version');
  includes(main,'object(forInfoDictionaryKey: "CFBundleShortVersionString")');
  includes(menu,`const string Version="${version}"`);
  for(const field of ['AssemblyVersion','AssemblyFileVersion']) includes(menu,`${field}(VoiceButton.Program.Version + ".0")`);
  includes(menu,'AssemblyInformationalVersion(VoiceButton.Program.Version)');
  includes(text('apps/windows/VoiceButton.csproj'),`<Version>${version}</Version>`);
  includes(text('apps/windows/app.manifest'),`<assemblyIdentity version="${version}.0"`);
  const readme=text('README.md');
  for(const [platform,asset] of [['windows','VoiceButton.exe'],['macos',`VoiceButton-macOS-${version}-arm64.zip`]]){
    const base=`releases/${platform}/${version}/`;
    assert.ok(readdirSync(file(base)).includes(asset),`Missing ${base}${asset}`);
    includes(readme,`/releases/download/v${version}/${asset})`);
  }
  console.log(`OK: ${version} Windows and macOS version metadata, archives and README downloads.`);
}
console.log('Not covered: native UI, real hardware and microphone. See docs/parity.md.');
