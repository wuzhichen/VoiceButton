// Expand the checked-in examples into independent millisecond boundary trials.
// The same generated input runs in both native test adapters, without OS input.
import {mkdirSync, readFileSync, writeFileSync} from 'node:fs';

const root=new URL('../',import.meta.url);
const read=name=>JSON.parse(readFileSync(new URL(name,root),'utf8'));
const suite=read('shared/tests/GestureVectors.json');
const {motionTolerance}=read('shared/behavior.json').interaction;
const {holdMs,doubleMs,recheckMs,cooldownMs,field,device}=suite.defaults;
const start=suite.cases.length;
const none=[0,0,0], voice=[1,1,0], enter=[0,0,1];
function add(name,time,events,counts){
  suite.cases.push({id:'sweep-'+name+'-'+time,name,events,counts});
}

const clicks=[[0,'D'],[55,'U'],[125,'D'],[190,'U']];
for(let offset=0;offset<recheckMs;offset++){
  const t=190+offset;
  const interrupt=(name,events,counts=none)=>add(name,offset,[...clicks,...events],counts);
  interrupt('detached',[[t,'detach',device]]);
  interrupt('other-detached',[[t,'detach','B']],enter);
  interrupt('moved',[[t,'move',50]]);
  interrupt('small-move',[[t,'move',5]],enter);
  interrupt('lost-focus',[[t,'focus','editor-B']]);
  interrupt('pause',[[t,'pause']]);
  interrupt('focus-return',[[t,'focus','editor-B'],[t,'focus',field]]);
  interrupt('move-return',[[t,'move',motionTolerance+1],[t,'move',-motionTolerance-1]]);
  interrupt('third-tap',[[t,'D'],[t+30,'U']]);
  interrupt('sleep-wake',[[t,'sleep'],[t,'wake']]);
  interrupt('third-hold',[[t,'D'],[t+300,'U']],voice);
  interrupt('other-input',[[t,'interrupt']]);
  for (const state of ['selection','composition']) interrupt(state,[[t,state,true]]);
}
// Check both endpoints of the pair, including a transient departure between taps.
for(let t=56;t<125;t++){
  const gap=(name,events,counts=none)=>add(name,t,[...clicks.slice(0,2),...events,...clicks.slice(2)],counts);
  gap('interrupted-gap',[[t,'interrupt']]);
  gap('move-gap',[[t,'move',motionTolerance+1],[t,'move',-motionTolerance-1]]);
  gap('small-move-gap',[[t,'move',motionTolerance]],enter);
}
for(const startAt of [1,37,100,282,661,997,1024,12345]){
  for(const delta of [-1,0,1]){
    const t=startAt+doubleMs+delta;
    const two=[[startAt,'D'],[startAt+55,'U'],[t,'D']];
    for(const duration of [55,holdMs-1,holdMs,holdMs+1]){
      add('offset-'+startAt+'-'+duration,delta,[...two,[t+duration,'U']],
          duration>=holdMs ? voice : delta<=0 ? enter : none);
    }
    const again=startAt+190+cooldownMs+delta;
    add('cooldown-'+startAt,delta,[...clicks.map(([ms,action])=>[ms+startAt,action]),
        [again,'D'],[again+55,'U'],[again+125,'D'],[again+190,'U']],delta<0 ? enter : [0,0,2]);
  }
}
for(let t=0;t<holdMs+60;t++){
  for(const dx of [motionTolerance,motionTolerance+1,30]){
    add('drag-'+dx,t,[[0,'D'],[t,'move',dx],[t,'move',-dx],[holdMs+160,'U']],
        t>=holdMs || dx<=motionTolerance ? voice : none);
  }
  add('other-detached-during-press',t,[[0,'D'],[t,'detach','B'],[holdMs+160,'U']],voice);
}
for(let t=1;t<doubleMs;t++){
  add('hold',t,[[0,'D'],[t,'U']],t>=holdMs ? voice : none);
}
for(let t=100;t<=doubleMs+150;t++){
  add('double',t,[[0,'D'],[55,'U'],[t,'D'],[t+55,'U']],t<=doubleMs ? enter : none);
}
// Missing composition information alone must not change any other decision.
// A positive composition signal always wins, including at the final recheck.
for(const original of suite.cases.slice()){
  if(original.initial?.unknownComposition)continue;
  suite.cases.push({...original,id:'unknown-'+original.id,
    initial:{...original.initial,unknownComposition:true}});
}
mkdirSync(new URL('build/',root),{recursive:true});
writeFileSync(new URL('build/GestureSweep.json',root),JSON.stringify(suite)+'\n');
console.log('build/GestureSweep.json: %d baseline + %d generated = %d cases',
            start,suite.cases.length-start,suite.cases.length);
