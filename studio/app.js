const $ = id => document.getElementById(id)
const bridge = window.chrome?.webview
const esc = s => String(s??'').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]))
const send = (...args) => bridge?.postMessage(args.map(x=>String(x).replaceAll('\x1f',' ')).join('\x1f'))
const icon = (name,size=18) => `<svg width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.85" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${icons[name]}</svg>`
const btn = (action,label,symbol,cls='',title='') => `<button type="button" class="${cls}" data-action="${action}" ${title?`title="${esc(title)}" aria-label="${esc(title)}"`:''}>${symbol?icon(symbol,17):''}${label}</button>`
const ib = (action,label,symbol) => btn(action,'',symbol,'icon',label)
const pad = n=>String(n).padStart(2,'0')
const clock = ms => `${pad(Math.floor(ms/60000))}:${pad(Math.floor(ms/1000)%60)}`
const num = n => n.toLocaleString('en-US')
const duration = ms => ms<1000 ? ms+' ms' : (ms/1000).toFixed(2)+' s'
const sections = [
  ['home','Dictate','mic'],['history','History','history'],['writing','Writing','sparkles'],['book','Dictionary','book-open'],
  ['commands','Voice commands','command'],['stats','Statistics','chart-no-axes-column'],
  ['mic','Microphone','headphones'],['models','Models','hard-drive'],['settings','Settings','settings']
]
const logo = `<svg viewBox="0 0 38 36" width="35" height="34" fill="none" aria-hidden="true">
<defs><linearGradient id="brand" x1="0" y1="0" x2="1" y2=".65"><stop stop-color="#2dd4bf"/><stop offset=".48" stop-color="#0aadac"/><stop offset="1" stop-color="#6965e6"/></linearGradient></defs>
<path d="M3 15v6M11 8v20M19 3v30M27 10v16M35 15v6" stroke="url(#brand)" stroke-width="5" stroke-linecap="round"/></svg>`
let data, s, page='home', tab='General', query='', dialogType='', draft, confirmFn
let live={live:'idle',ms:0,level:0}, pendingTeach=false, toastTimer, testTimer, partial=''
const modal=$('modal')
const busy=()=>!['idle','testing'].includes(live.live)
function toast(text){
  const bar=$('toast')
  ;(modal.open?modal:document.body).append(bar)
  bar.textContent=text
  bar.classList.add('visible')
  clearTimeout(toastTimer)
  toastTimer=setTimeout(()=>bar.classList.remove('visible'),2600)
}
function sidebar(){
  $('rail').innerHTML=`<button class="brand" data-action="go:home" aria-label="Cohere Dictation">${logo}<span>Cohere</span></button>
    <nav aria-label="Main navigation">${sections.map(([key,title,id],i)=>`${key==='mic'?'<hr>':''}
      <button data-action="go:${key}" title="${title}" aria-label="${title}" ${page===key?'aria-current="page"':''}>${icon(id,19)}<span>${title}</span>${key==='history'&&data.recent.length?`<small>${data.recent.length}</small>`:''}</button>`).join('')}
    </nav>
    <div class="foot">
      <button class="engine" data-action="engine" title="Model and memory settings">
        <i>${icon('cpu',19)}</i><span>Transcribe 2<small id="runtime"></small></span>${icon('chevron-right',15)}
      </button>
      <button class="hide" data-action="close" title="Close to tray">${icon('arrow-down-to-line',16)}<span>Close to tray</span></button>
    </div>`
}
function runtime(){
  if(!$('runtime'))return
  const label=lab.download?'Downloading · '+Math.floor(100*lab.download.bytes/setupModel(lab.download.key).bytes)+'%':!data.speech.selected?'Set up speech':data.loading?'Loading model':live.live==='writing'?'Writing…':data.ready?(data.cpu?'CPU':'GPU')+' · Ready':data.writer?'Writing · '+data.writer:'On device · Asleep'
  if($('runtime').textContent!==label)$('runtime').textContent=label
}
function head(name,extras='',subtitle=''){
  return `<header><div><h1>${name}</h1>${subtitle?`<p>${subtitle}</p>`:''}</div><div class="actions">${extras}</div></header>`
}
function segment(key,values,active){
  return `<div class="segment" role="group" aria-label="${key}">${values.map(([value,label,id,title])=>
    `<button data-action="${key}:${value}" aria-pressed="${value===active}" title="${title||label}">${id?icon(id,16):''}${label}</button>`).join('')}</div>`
}
function combo(key,label,values,id=''){
  return `<label class="combo ${key}">${id?icon(id,16):''}<select aria-label="${label}" data-setting="${key}">${values.map(([val,name])=>
    `<option value="${esc(val)}" ${val===s[key]?'selected':''}>${esc(name)}</option>`).join('')}</select>${icon('chevron-down',14)}</label>`
}
function toggle(key,label){
  return `<button role="switch" aria-label="${esc(label)}" aria-checked="${!!s[key]}" class="switch" data-action="toggle:${key}"><i></i></button>`
}
const empty = (id,title,hint)=>`<div class="empty"><i>${icon(id,21)}</i><div><b>${title}</b><p>${hint}</p></div></div>`
const search = label=>`<label class="search">${icon('search',17)}<input type="search" id="query" placeholder="${label}" aria-label="${label}" value="${esc(query)}"></label>`
function recent(home=false){
  if(!data.recent.length)return empty('message-square-quote','No dictations yet','Your recordings will appear here as text, ready to copy.')
  const rows=data.recent.slice(0,home?3:undefined).map(([time,text],i)=>{
    const versions=data.recent[i].slice(1,5)
    if(!home && !versions.some(v=>v?.toLowerCase().includes(query.toLowerCase())))return ''
    const type=data.recent[i][5]
    return `<div class="recent">
      <button data-action="result:${i}"><time>${esc(time)}</time><span class="clip">${s.previews?esc(text):`Dictation ${i+1} · ${num(text.length)} characters`}</span></button>
      ${type?`<span class="draft-label">${writingOptions[type]?.[1]||'Cleaned up'}</span>`:''}
      ${data.writingPack?ib('result:'+i,'Polish or summarize','sparkles'):''}
      ${ib('copy:'+i,'Copy dictation','copy')}</div>`
  }).join('')
  return rows||empty('search','No matches','Try a different word or phrase.')
}
function metrics(){
  const r=data.stats
  const total=i=>r.reduce((v,row)=>v+row[i],0)
  const delays=r.map(x=>x[7]).sort((a,b)=>a-b), mid=delays.length>>1
  const median=delays.length%2?delays[mid]:Math.floor((delays[mid]+delays[mid-1])/2)
  const values=[
    ['Words dictated',num(total(2)),'','type','teal','Words across the latest 100 recordings'],
    ['Speaking speed',total(4)?num(Math.round(total(2)*60000/total(4))):'—', 'wpm','audio-lines','iris','Words per minute including pauses'],
    ['Median delay',r.length?(median<1000?median:(median/1000).toFixed(2)):'—',r.length&&median>=1000?'s':'ms','timer','apricot','Time from stopping to delivering text']
  ]
  return `<div class="metrics">${values.map(([label,n,unit,id,color,title])=>`<button class="card metric ${color}" title="${title}" data-action="go:stats"><i>${icon(id,20)}</i><span>${label}<strong>${n} <small>${unit}</small></strong></span></button>`).join('')}</div>`
}
function home(){
  const mode=segment('mode',[[0,'Standard','mic','Transcribe when you stop'],[1,'Continuous','audio-lines','Stream words as you speak']],s.continuous)
  return head('Dictation',mode)+`
  <section class="hero" id="hero">
    <div class="stage">
      <div class="status"><span id="stateText" role="status"></span><span>${icon('lock-keyhole',13)} On device</span></div>
      <canvas aria-hidden="true" id="waves"></canvas>
      <button id="record" data-action="capture"><span id="primaryIcon"></span></button>
      <button class="call" id="call" data-action="capture"></button>
      <div id="hint"></div>
    </div>
    <div class="tools">
      ${btn('go:mic',`<span class="clip">${s.mic?esc(s.micName):'Auto microphone'}</span>${icon('chevrons-up-down',14)}`,'mic','device',s.mic?s.micName:'Choose microphone')}
      <div>${s.continuous?'':btn('writingOptions',writingLabel()+icon('chevron-down',14),'sparkles','writing-chip'+(s.writing&&data.writingPack?' enabled':''))}
      ${combo('clean','Text style',[[1,'Clean'],[0,'Verbatim']],'spell-check')}
      ${combo('automatic','Language',[[0,'English'],[1,'Auto-detect']],'languages')}</div>
    </div>
  </section>
  <section id="partial" class="card" hidden><h2>Live transcript</h2><p id="phrase"></p></section>
  ${metrics()}
  <div class="section-title"><h2>Recent dictations</h2>${btn('go:history','View all '+icon('arrow-right',15),null,'text-btn')}</div>
  <section class="card">${recent(true)}</section>`
}
function historyPage(){
  return head('History',btn('clear','Clear history','trash-2','basic'),'Up to '+s.limit+' recent '+(s.limit===1?'dictation':'dictations')+' in memory. Quitting clears this list.')+
    `<div class="toolbar">${search('Search dictations')}${combo('limit','History size',[1,5,10,20].map(n=>[n,'Keep last '+n]))}</div>
    <section class="card" id="list">${recent()}</section>`
}

function entries(){
  const rows=data.book.map(([heard,written,shortcut],i)=>
    (heard+' '+written).toLowerCase().includes(query.toLowerCase())?
    `<button class="entry" data-action="edit:${i}"><span class="clip">${esc(heard)}</span>${icon('arrow-right',16)}<strong class="clip">${esc(written)}</strong><small class="tag ${shortcut?'purple':''}">${shortcut?'Shortcut':'Correction'}</small>${icon('pencil-line',16)}</button>`:'').join('')
  if(!data.book.length)return empty('book-open','Your personal dictionary','Add a name or phrase, or turn a short spoken cue into a longer message.')
  return rows||empty('search','No matches','Try a different spelling.')
}
function book(){
  return head('Dictionary',btn('new','Add entry','plus','primary'),'Save preferred spellings and spoken shortcuts.')+
    `${!data.writable?'<p class="warning">The dictionary cannot be saved in this folder. Check the file permissions.</p>':''}
    <div class="toolbar">${search('Search dictionary')}<div class="actions">Apply dictionary ${toggle('dictionary','Apply dictionary')}</div></div>
    <div class="card" id="list">${entries()}</div>`
}
const phrases=[
  ['Structure',[
    ['New paragraph','Leave a blank line and continue.'],
    ['New line','Insert a single line break.'],
    ['Period','End with a full stop.'],['Comma','Insert a comma.'],
    ['Question mark','End with a question mark.'],['Exclamation mark','End with an exclamation mark.']]],
  ['Edit by voice',[
    ['Scratch that','Remove the last sentence. You can also say “Delete last sentence”.'],
    ['Replace Monday with Tuesday','Change the last matching word or phrase. Use your own words.'],
    ['Capitalize last word','Make the initial letter uppercase.'],
    ['Uppercase last word','Make the word all caps.'],['Lowercase last word','Make the word lowercase.'],
    ['Delete last word','Remove one word.'],['Undo edit','Reverse the latest voice edit while the result is still present.'],
    ['Undo dictation','Remove the entire dictation.']]],
  ['History and control',[
    ['Paste last','Insert the latest completed dictation from history.'],
    ['Stop listening','Finish a Continuous recording.']]]
]
function commandsList(){
  return phrases.map(([title,rows])=>{
    const items=rows.filter(row=>row.join(' ').toLowerCase().includes(query.toLowerCase())).map(([say,does])=>
      `<div class="phrase"><b>“${say}”</b><p>${does}</p></div>`).join('')
    return items?`<h2>${title}</h2><section class="card">${items}</section>`:''
  }).join('')||empty('search','No commands found','Try searching for “delete” or “line”.')
}
function commands(){
  return head('Voice commands',`English commands ${toggle('commands','English commands')}`)+
    `<section class="info">${icon('audio-lines',22)}<div><b>Say each command on its own</b><p>Pause before and after it in Continuous mode. In Standard mode, record it separately. For edits, keep the cursor at the end of the text in a field that supports reading it back.</p></div></section>
    <div class="toolbar">${search('Find a command or action')}</div>
    <div id="list" class="groups">${commandsList()}</div>`
}
function dateTime(d,t){
  const date=new Date(Math.floor(d/10000),Math.floor(d/100)%100-1,d%100)
  const time=String(t).padStart(6,'0')
  return date.toLocaleDateString('en-US',{month:'short',day:'numeric'})+' · '+time.slice(0,2)+':'+time.slice(2,4)+':'+time.slice(4)
}
const speed=(a,b)=>b?(a/b).toFixed(1)+'×':'—'
const wpm=(n,ms)=>ms?num(Math.round(n*60000/ms))+' wpm':'—'
function stats(){
  const r=data.stats
  let body=head('Statistics',btn('reset','Reset stats','rotate-ccw','basic'),'Based on your last 100 completed dictations.')+
    (!data.saved?'<p class="warning">Statistics could not be saved to disk.</p>':'')+metrics()
  if(!r.length)return body+`<section class="card">${empty('chart-column','No timings yet','Complete a dictation to see processing time and delivery speed.')}</section>`
  const samples=r.slice(0,30).reverse(), max=Math.max(...samples.map(x=>x[7]),1)
  const p95=r.map(x=>x[7]).sort((a,b)=>a-b)[Math.ceil(.95*r.length)-1]
  return body+`<section class="card chart"><div class="section-title"><h2>Finish delay</h2><b>95th percentile · ${duration(p95)}</b></div>
    <p>From stopping to text delivery, including cold starts. Latest ${samples.length}, newest on the right.</p>
    <div class="bars">${samples.map(([d,t,,,,,,delay],i)=>{
      const label=dateTime(d,t)+' · '+duration(delay)
      return `<button title="${label}" aria-label="${label}" data-action="details:${samples.length-1-i}"><i style="height:${Math.max(5,delay/max*100)}%"></i></button>`
    }).join('')}</div></section>
    <h2>Recording details</h2>
    <div class="card table"><div class="tr labels"><span>Recorded</span><span>Length</span><span>Words</span><span>Processing</span><span>Delay</span></div>
    ${r.map(([d,t,n,,ms,,proc,delay],i)=>`<button class="tr" data-action="details:${i}"><span>${dateTime(d,t)}</span><span>${clock(ms)}</span><span>${num(n)}</span><span>${duration(proc)}</span><span>${duration(delay)}</span>${icon('chevron-right',16)}</button>`).join('')}</div>`
}
function details(index){
  const [d,t,n,chars,ms,audio,proc,delay,load,parts,continuous,cpu,writingMs,mode,output]=data.stats[index]
  const fields=[
    ['Recording length',duration(ms)],['Word count',num(n)],['Characters',num(chars)],['Speaking speed',wpm(n,ms)],
    ['Audio processed',duration(audio)],['Phrases',num(parts)],['Model startup',load?duration(load):'Warm'],
    ['Processing time',duration(proc)],['Processing rate',wpm(n,proc)],['Audio speed',speed(audio,proc)],
    ...(writingMs?[[mode===2?'Summarizing':mode===1?'Polishing':'Writing skipped',duration(writingMs)],['Output words',num(output)]]:[]),
    ['Finish delay',duration(delay)],['Start to output',duration(ms+delay)]
  ]
  popup('details','Recording details',`<p>${dateTime(d,t)} · ${continuous?'Continuous':'Standard'} · ${cpu?'CPU':'Vulkan'}</p>
    <dl>${fields.map(([key,val])=>`<div><dt>${key}</dt><dd>${val}</dd></div>`).join('')}</dl>
    <p>Word count and pace use the original transcript. Finish delay includes any automatic rewriting after you stop.</p>`)
}
function mic(){
  const choices=[['','Auto microphone','Follow the Windows default and switch to another available input if needed.'],
    ...data.inputs.map(([id,name,standard])=>[id,name,standard?'Windows default':'Use only this microphone'])]
  if(s.mic && !choices.some(([id])=>id===s.mic)) choices.push([s.mic,s.micName,'Disconnected'])
  return head('Microphone',btn('refresh','Refresh','refresh-cw','basic'),'Select an input for dictation and dictionary recordings.')+
  `<section class="card meter"><div class="section-title"><h2>Input level</h2>${btn('test','Test microphone','mic','primary')}</div>
    <div id="level">${'<i></i>'.repeat(48)}</div><p id="testHint"></p></section>
    <h2>Audio input</h2><section class="card">${choices.map(([id,name,sub])=>`<button class="choice" data-action="input" data-id="${esc(id)}" aria-pressed="${s.mic===id}">
      <i>${icon(id?'mic':'refresh-cw',20)}</i><div><b>${esc(name)}</b><p>${esc(sub)}</p></div><em></em></button>`).join('')}</section>`
}
// The picker reserves only the first recognized input while it is focused.
// Windows reports a logical button. A headset and a keyboard may share it.
let selectedButton, finishOnly=0
function shortcutHint(hint,target){
  const key=label=>`<kbd>${esc(label)}</kbd>`
  const start=data.buttons.find(b=>!b[2]), stop=data.buttons.find(b=>b[2])
  let text=s.leftAlt?`${hint} ${key('Left Alt')} ${target}`:'Choose a dictation button'
  if(start)text=`Tap ${key(start[1])}`+(s.leftAlt?` or ${s.gesture===2&&!s.continuous?'hold ':''}${key('Left Alt')}`:' '+target)
  else if(s.leftAlt&&stop)text=`${hint} ${key('Left Alt')} · ${key(stop[1])} to finish`
  return btn('go:buttons',text,null,'button-hint','Change dictation buttons')
}
const buttonIcon=id=>id>8192?'gamepad':(id&255)>=173&&(id&255)<=179?'headphones':(id&255)<=6?'mouse-pointer-2':'keyboard'
function buttonSettings(){
  const added=data.buttons.map(([id,name,finish])=>`
    <div class="pref binding">
      <i>${icon(buttonIcon(id),19)}</i>
      <div><b>${esc(name)}</b><p>${finish?'Finish only':'Start and stop'}</p></div>
      ${btn('button:'+id,'Test & edit','settings-2','basic','Test or edit '+name)}
    </div>`).join('')
  const mic=s.mic?s.micName:'Auto microphone'
  const gesture=['Tap or hold','Tap to toggle','Hold to talk'][s.gesture]
  return `<div class="section-title buttons-heading"><h2>Dictation buttons</h2>
      ${btn('button:0','Choose button','plus','primary')}</div>
    <section class="card bindings">
      <div class="pref binding">
        <i>${icon('keyboard',19)}</i>
        <div><b>Left Alt</b><p>${s.leftAlt?(s.continuous?'Tap to toggle in Continuous mode':gesture+' in Standard mode'):'Uses normal Windows behavior'}</p></div>
        ${toggle('leftAlt','Left Alt')}
      </div>
      ${added}
      ${!added?`<button class="add-binding" data-action="button:0">${icon('headphones',19)}<span>Connect a Bluetooth remote, headphones or a keyboard, then press the button you want to use.</span>${icon('chevron-right',16)}</button>`:''}
    </section>
    <h2>Away from your desk</h2>
    <section class="card">
      <div class="pref binding">
        <i>${icon('mic',19)}</i>
        <div><b>Microphone</b><p>${esc(mic)}</p></div>
        ${btn('go:mic','Select & test','audio-lines','basic')}
      </div>
      <div class="pref binding">
        <i>${icon('volume-2',19)}</i>
        <div><b>Recording sounds</b><p>With a custom button, rising tones mean start and falling tones mean stop.</p></div>
        ${toggle('sounds','Recording sounds')}
      </div>
    </section>
    <div class="info remote-tip">${icon('headset',20)}<div><b>Using headphones?</b>
      <p>Pair them in Windows and select their microphone here. Use Play / Pause to start and stop, or choose Finish only to keep music controls available between dictations.</p>
      ${s.commands?'<p>In Continuous mode you can also say “Stop listening” on its own.</p>':''}
    </div></div>`
}
function chooseButton(id){
  if(busy())return toast('Finish recording before choosing a button.')
  if(dialogType!=='button')popup('button',id?'Test & edit button':'Choose a button','<div id="picker"></div>')
  selectedButton=null
  $('picker').innerHTML='<p role="status">Connecting to Windows…</p>'
  send('buttonListen',id)
}
function showChoice(b){
  if(dialogType!=='button')return
  if(selectedButton?.id===b.id && b.id){
    selectedButton=b
    buttonCheck()
    return
  }
  selectedButton=b
  finishOnly=b.finish
  $('picker').innerHTML=b.id?`
    <div class="button-signal">
      <i>${icon(buttonIcon(b.id),25)}</i>
      <strong>${esc(b.label)}</strong>
      <span id="checked" role="status"></span>
    </div>
    <div class="section-title"><b>Action</b>${!b.known?btn('button:0','Choose another','rotate-ccw','text-btn'):''}</div>
    <div id="buttonMode"></div><p id="buttonEffect"></p>
    <div id="buttonMic">
      <div><b>Headset check</b>
      <p id="buttonTest" aria-live="polite">Try your button with the mic on for up to 10 seconds. Audio is discarded.</p>
      <div id="buttonLevel" role="meter" aria-label="Microphone input level" aria-valuemin="0" aria-valuemax="100" aria-valuenow="0">${'<i></i>'.repeat(28)}</div></div>
      ${btn('buttonMic','Test with mic','mic','basic')}
    </div>
    <div class="end">
      ${b.known?btn('releaseButton','Remove','trash-2','danger text-btn'):''}
      ${btn('dismiss','Cancel','','basic')}
      ${btn('saveButton',b.known?'Done':'Save button','check','primary')}
    </div>`:`
    <div class="button-signal scanning">
      <i>${icon('radio',26)}</i><strong>Press a button now</strong>
      <span role="status">Waiting for input · Microphone off</span>
    </div>
    <p class="picker-help">Try Play / Pause on your headphones, a Bluetooth remote, a keyboard shortcut, a controller button or a middle or side mouse button.</p>
    <p class="picker-help">Left Alt has its own switch. Press <kbd>Esc</kbd> to cancel.</p>
    ${b.media?'':'<p class="picker-help">Windows media controls are unavailable. Remotes that send keyboard events still work.</p>'}
    <div class="end">${btn('button:179','Use Play / Pause','headphones','text-btn')}${btn('dismiss','Cancel','','basic')}</div>`
  if(b.id){buttonCheck();setButtonMode(b.finish)}
}
function buttonCheck(){
  const {count}=selectedButton
  const label=count>1?`Detected ${count} presses`:count?'Detected · Press again to test':'Press the button to test'
  $('checked').textContent=label+' · Mic off'
  if(count&&!reduced.matches)$('checked').parentNode.querySelector('i').animate(
    [{transform:'scale(.84)'},{transform:'scale(1.1)'},{transform:'none'}],{duration:260})
}
function showButtonTest(){
  const box=$('buttonMic')
  if(!box)return
  const testing=live.live==='testing'
  if(testing){
    $('checked').textContent=`Mic on · Press your button · ${live.remaining}s`
    const message=`Speak into ${live.input}, then press your button.`
    if($('buttonTest').textContent!==message)$('buttonTest').textContent=message
    const bars=$('buttonLevel')
    const strength=Math.min(1,Math.sqrt(live.level/32768)*1.15)
    bars.setAttribute('aria-valuenow',Math.round(strength*100))
    Array.from(bars.children).forEach((bar,i)=>bar.classList.toggle('on',i<Math.round(strength*bars.childElementCount)))
  }
  if(testing===box.classList.contains('testing'))return
  box.classList.toggle('testing',testing)
  box.querySelector('button').innerHTML=testing?'Stop test':icon('mic',17)+'Test with mic'
  if(!testing){
    $('buttonTest').textContent='Microphone off. Test audio discarded.'
    buttonCheck()
  }
}
function setButtonMode(n){
  finishOnly=n
  const id=selectedButton.id
  $('buttonMode').innerHTML=segment('buttonMode',[[0,'Start and stop','mic'],[1,'Finish only','square']],n)
  let note=n?'Press once to finish a recording. When idle, the button works normally.':
    'Press once to start, then again to finish. This replaces the usual action on every device sending this button.'
  if(id>8192)note=(n?'Press once to finish a recording.':'Press once to start, then again to finish.')+
    ' This applies to the same button number on all controllers. Games can still receive the press.'
  if(id>=176&&id<=179)note+=n?' Windows may show Dictation as a media player while recording.':
    ' Automatic playback from headphones can also trigger dictation.'
  if(!n && id<256 && id>7 && id<112)note+=' A shortcut with Ctrl or Shift can keep the key available for typing.'
  $('buttonEffect').textContent=note
}
function pickerEnded(reason){
  if(dialogType!=='button')return
  if(reason==='focus'){dismiss();toast('Button setup closed when you switched windows.');return}
  selectedButton=null
  $('picker').innerHTML=`<div class="button-signal"><i>${icon('headphones',25)}</i>
    <strong>No button detected</strong><span>Microphone off</span></div>
    <p class="picker-help">Check the Windows Bluetooth connection and pause other media apps. Try Play / Pause or a keyboard-style remote. Some call, mute and touch controls stay on the headset.</p>
    <div class="end">${btn('dismiss','Cancel','','basic')}${btn('button:0','Try again','rotate-ccw','primary')}</div>`
}

function settings(){
  const row=(name,help,control)=>`<div class="pref"><div><b>${name}</b><p>${help}</p></div>${control}</div>`
  const sw=(key,name,hint)=>row(name,hint,toggle(key,name))
  const select=(key,name,hint,vals)=>row(name,hint,combo(key,name,vals))
  const group=(name,content)=>`<h2>${name}</h2><section class="card">${content}</section>`
  const tabs=['General','Buttons','Recording','Output','Model']
  const panels={
    General:()=>group('Windows',
      sw('startup','Start with Windows','Launch in the tray. The model loads on your first dictation.')+
      sw('paused','Pause dictation','Temporarily disable dictation buttons and the microphone control.')+
      sw('sounds','Recording sounds','Play a sound when recording starts or stops.'))+
      group('History',
      select('limit','Keep recent dictations','Held in memory until you quit. Lower limits remove older entries.',[1,5,10,20].map(n=>[n,'Last '+n]))+
      sw('previews','Show text previews','Show transcript snippets in history and the tray menu.'))+
      `<div class="end">${btn('quit','Quit Cohere','power','basic danger')}</div>`,
    Buttons:buttonSettings,
    Recording:()=>group('Left Alt',
      select('gesture','Standard mode','Continuous mode always uses tap to toggle.',[[0,'Tap or hold'],[1,'Tap to toggle'],[2,'Hold to talk']]))+
      group('Recording indicator',
      select('size','Size','The floating indicator follows your dictation.',[[0,'Small'],[1,'Medium'],[2,'Large']])+
      select('top','Position','Place it near the edge of the active screen.',[[0,'Bottom'],[1,'Top']])+
      row('Preview indicator','See how it looks without opening the microphone.',btn('preview','Preview','play','basic'))),
    Output:()=>(s.continuous?'':group('Writing',
      row('After recording',data.writingPack?
        'Optional. Original transcripts stay in History. With writing on, text appears after you stop.':
        'Add the optional writing pack to polish or summarize on this PC.',
        btn('writingOptions',writingLabel()+icon('chevron-down',14),'sparkles','basic writing-chip'))+
      row('Prompts and models','Test the same sample and compare drafts before you save.',btn('go:writing','Open writing','pen-line','basic'))))+
      group('Text delivery',
      sw('clipboard','Clipboard only','Copy dictated text instead of typing into the active field.')+
      sw('spacing','Smart spacing','Add a space between dictations when the caret position can be verified.')+
      select('clean','Text style','Remove fillers or keep the spoken wording before any rewriting.',[[1,'Clean'],[0,'Verbatim']])+
      select('automatic','Language','Choose English or let Cohere detect the language.',[[0,'English'],[1,'Auto-detect']]))+
      group('Local editing',
      sw('commands','Voice commands','Recognize spoken English commands and edits.')+
      sw('dictionary','Personal dictionary','Apply your corrections and shortcuts to new text.')),
    Model:()=>group('Models',
      row('Speech model',data.speech.selected?esc(setupModel(data.speech.selected).name)+' · '+(data.cpu?'CPU': 'Vulkan GPU'):'Download a speech model to start.',btn('go:models','Manage models','hard-drive','basic'))+
      row('Device',esc(data.ready?data.device:'Device details appear after the first recording.'),icon('cpu',20))+
      (s.continuous?'':row('Writing models',esc(modelDetails()),btn('go:writing','Manage','pen-line','basic')))+
      select('idle','Release models after','Free model memory automatically after inactivity.',[[5,'5 minutes'],[10,'10 minutes'],[30,'30 minutes'],[60,'1 hour'],[120,'2 hours'],[0,'Never']])+
      row('Release models now','Each model reloads the next time you use it.',btn('sleep','Release','moon','basic')))+
      `<div class="info">${icon('shield-check',20)}<p>Audio stays on this PC. The app stores preferences, dictionary entries and timing statistics locally. Quitting clears transcript history.</p></div>${btn('notices','Third-party notices','file-text','text-btn')}`
  }
  return head('Settings')+segment('tab',tabs.map(t=>[t,t]),tab)+`<div class="groups prefs">${panels[tab]()}</div>`
}

function dismiss(){
  if(dialogType==='labScores')stopBoltTest()
  if(dialogType==='button'){selectedButton=null;send('buttonClose')}
  if(dialogType==='rule' && ['learning','waiting'].includes(live.live))send('cancel')
  clearTimeout(testTimer)
  if(modal.contains($('toast')))document.body.append($('toast'))
  if(modal.open)modal.close()
  modal.innerHTML=''
  dialogType=''
}
function popup(type,title,body){
  dismiss()
  dialogType=type
  modal.setAttribute('aria-label',title)
  modal.innerHTML=`<header><h2>${title}</h2>${ib('dismiss','Close','x')}</header>${body}`
  modal.showModal()
}
function confirmAction(title,hint,action,label){
  confirmFn=action
  popup('confirm',title,`<p>${hint}</p><div class="end">${btn('dismiss','Cancel','','basic')}${btn('confirm',label,'','remove')}</div>`)
}
const writingOptions=[
  ['Writing off','Original','Keep your transcript. You can still rewrite individual messages in History.','file-text'],
  ['Polish','Polished','Turn a ramble into a clear message in your own voice. Keep the details.','sparkles'],
  ['Summarize','Summary','Lead with the main point in a few sentences. Keep key requests and next steps.','align-left']
]
const writingLabel=()=>s.writing===3?'Clean up':writingOptions[labReady(s.writing)?s.writing:0][0]
const writingVerb=()=>live.writing===2?'Summarizing':'Polishing'
function writingSettings(){
  const active=labReady(s.writing)?s.writing:0
  const options=writingOptions.map(([name,,detail,symbol],n)=>`
    <button class="writing-option" data-action="autoWrite:${n}" aria-pressed="${active===n}" ${n&&!labReady(n)?'disabled':''}>
      <i>${icon(symbol,19)}</i><span><strong>${name}</strong>${detail}${n?`<small>${esc(savedModel(n).name)}${labReady(n)?'':' · Set up model'}</small>`:''}</span>
      <i>${active===n?icon('check',15):''}</i>
    </button>`).join('')
  return `<div id="writingChoices">
    <p>Choose what you get after each recording.</p>
    <div class="writing-options">${options}</div>
    ${data.writingPack?`<div class="writing-note">${icon('lock-keyhole',16)}
      <p>Standard mode rewrites text on this PC after you stop. Check important details against the original in History.</p></div>`:
      `<div class="pack-note"><b>Set up a local model</b><p>Choose a writer to polish or summarize your dictations.</p>
      ${btn('go:models','Choose a writer','hard-drive','basic')}</div>`}
    ${page==='writing'?'':btn('go:writing','Edit prompts and test models','pen-line','basic lab-link')}
  </div>`
}
let resultId=0,version=0
const entry=()=>data.recent.find(row=>row[8]===resultId)
const original=row=>row[2]||row[1]
const versionText=(row,n)=>n?row[n+2]:original(row)
const countWords=text=>(text.match(/\S+/gu)||[]).length
function resultBody(){
  const row=entry()
  if(!row)return ''
  const generating=live.live==='writing'&&live.writingId===resultId
  const text=versionText(row,version)||original(row)
  const words=countWords(text), before=countWords(original(row))
  const info=(version&&before!==words?num(before)+' → ':'')+num(words)+(words===1?' word':' words')
  const tabs=writingOptions.map(([action,name,,symbol],n)=>{
    const ready=!!versionText(row,n)
    const pending=generating&&live.writing===n
    const label=pending?writingVerb()+'…':ready?name:action
    return `<button aria-pressed="${version===n}" data-action="variant:${n}"
      title="${ready?'View '+name:action+' the original on this PC'}" ${!ready&&busy()?'disabled':''}>
      ${pending?'<i class="spinner"></i>':icon(symbol,16)}${label}</button>`
  }).join('')
  return `<div id="versions">
    <div class="segment" role="group" aria-label="Message versions">${tabs}</div>
    <div id="resultText" tabindex="0" class="transcript" dir="auto">${esc(text)}</div>
    <div class="draft-meta" role="status"><span>${info}</span>
      ${generating?btn('skipWriting','Cancel writing','x','text-btn'):
        version?`<span>${icon('timer',14)}${duration(row[version+5])} · On device</span>`:
        !data.writingPack?btn('go:writing','Set up writing','pen-line','text-btn'):
        `<span>${icon('lock-keyhole',13)}On device</span>`}
    </div>
    <div class="end">
      ${btn('teach','Teach correction','book-open','basic')}
      ${btn('labOriginal','Test in Writing','sparkles','basic')}
      ${btn('copyResult','Copy '+['original','message','summary'][version],'copy','primary')}
    </div>
  </div>`
}
function openResult(i){
  const row=data.recent[i]
  if(!row)return
  resultId=row[8]
  version=row[5]||0
  popup('result','Dictation · '+esc(row[0]),resultBody())
}
function updateResult(){
  if(dialogType!=='result')return
  if(!entry()){dismiss();return}
  const node=$('versions')
  const key=modal.contains(document.activeElement)?document.activeElement.dataset.action:null
  node.outerHTML=resultBody()
  if(key)Array.from(modal.querySelectorAll('button')).find(el=>el.dataset.action===key&&!el.disabled)?.focus({preventScroll:true})
}
function chooseVersion(n){
  const row=entry()
  if(!row)return dismiss()
  if(versionText(row,n)){version=n;updateResult();return}
  if(!labReady(n))return openLab(original(row),n)
  if(!busy())send('write',resultId,n)
}
function rule(index='',text=''){
  const [heard,written,shortcut]=data.book[index]||['','',0]
  draft={index,shortcut}
  popup('rule',index===''?'Add dictionary entry':'Edit dictionary entry',`
    <div id="ruleMode"></div><p id="ruleInfo"></p>
    <div class="section-title"><label for="heard">What Cohere heard</label>${btn('learn','Record phrase','mic','text-btn')}</div>
    <input type="text" placeholder="get hub" id="heard" maxlength="160" value="${esc(heard)}" autocomplete="off" spellcheck="false">
    <label for="written">Write instead</label>
    <textarea placeholder="GitHub" id="written" maxlength="2048" rows="2" spellcheck="false">${esc(written)}</textarea>
    <details ${text?'open':''}><summary>Test and correct</summary>
      <div class="section-title"><label for="sample">Test phrase</label>${btn('selection','Use selection','text-cursor','text-btn')}</div>
      <textarea id="sample" rows="2" placeholder="Select the words you want to correct" maxlength="64000">${esc(text)}</textarea>
      <div class="section-title"><b>Preview</b>${ib('copyPreview','Copy result','copy')}</div>
      <div id="example" class="transcript"></div>
    </details>
    <p id="error" role="alert"></p>
    <div class="end">${index!==''?btn('delete','Delete','trash-2','danger text-btn'):''}${btn('dismiss','Cancel','','basic')}${btn('save','Save entry','check','primary')}</div>`)
  setShortcut(shortcut)
  $('heard').focus()
  showLive()
}
function setShortcut(n){
  draft.shortcut=n
  $('ruleMode').innerHTML=segment('kind',[[0,'Correction'],[1,'Shortcut']],n)
  $('ruleInfo').textContent=n?'Say this phrase on its own to insert a longer message.':'Fix a name or phrase wherever it appears in a sentence.'
  testPhrase()
}
function editFields(){
  return [draft.index,$('heard').value.trim(),$('written').value.trim().replace(/\n/g,'\r\n'),draft.shortcut]
}
function testPhrase(){
  clearTimeout(testTimer)
  $('error').textContent=''
  testTimer=setTimeout(()=>{if(dialogType==='rule')send('try',...editFields(),$('sample').value)},180)
}
function saveEntry(){
  clearTimeout(testTimer)
  if(busy())return toast('Finish recording first.')
  if(!$('heard').value.trim()||!$('written').value.trim()){
    $('error').textContent='Enter both the spoken phrase and what to write.'
    return
  }
  send('saveRule',...editFields())
}
const pages={home,history:historyPage,book,commands,stats,mic,settings,writing:writingPage,models:modelsPage}
function go(dest){
  if(dest==='buttons'){tab='Buttons';dest='settings'}
  if(dest==='teach'){pendingTeach=true;dest='book'}
  if(!Object.hasOwn(pages,dest))return
  if(dest==='home'&&data&&!data.speech.selected)dest='models'
  if(page==='mic'&&live.live==='testing')send('cancel')
  if(modal.open)dismiss()
  page=dest; query=''
  if(!data)return
  render(true)
  if(page==='mic'||page==='models')send('refresh')
}
function render(reset=false,keepEditor=false){
  if(keepEditor&&page==='writing'&&!reset&&$('lab')){
    sidebar()
    updateLab()
    showLive()
    return
  }
  const scroll=$('scroll'), pos=reset?0:scroll.scrollTop
  const active=document.activeElement
  const focused=active?.id==='query'
  const at=focused?active.selectionStart:0
  sidebar()
  $('content').innerHTML=pages[page]()
  if(reset)$('content').animate([{opacity:.45,transform:'translateY(4px)'},{opacity:1,transform:'none'}],{duration:reduced.matches?0:180,easing:'ease-out'})
  if(page==='home')startWave()
  scroll.scrollTop=pos
  if(focused && $('query')){$('query').focus();$('query').setSelectionRange(at,at)}
  showLive()
  if(pendingTeach){pendingTeach=false;rule('',data.recent[0]?.[1]||'')}
}
function showLive(){
  if(!data||!$('content').firstElementChild)return
  runtime()
  if(page==='writing')labLive()
  if(page==='models')setupProgress()
  showButtonTest()
  const state=live.live
  const writing=state==='writing'
  const waiting=state==='waiting', transcribing=state==='processing'||writing
  const recording=busy()&&!transcribing
  const hint=s.continuous||s.gesture===1?'Tap':s.gesture===2?'Hold':'Tap or hold'
  const target=s.clipboard?'to copy a dictation':'in any text field'
  if(state==='idle')partial=''
  showPartial()
  const hero=$('hero')
  if(hero){
    const name=writing?'writing':s.paused?'paused':busy()?state:'idle'
    const canStop=recording&&!s.paused
    if(hero.dataset.state!==name){
      hero.dataset.state=name
      $('stateText').textContent=writing?'Writing':s.paused?'Paused':waiting?'Reconnecting':transcribing?'Processing':recording?'Listening':'Ready'
      $('primaryIcon').innerHTML=transcribing?'<i class="spinner"></i>':icon(s.paused?'play':recording?'square':'mic',recording?30:37)
      $('call').textContent=writing?writingVerb()+'…':s.paused?'Resume dictation':transcribing?'Transcribing…':recording?'Stop recording':'Click to record'
      $('record').setAttribute('aria-label',$('call').textContent)
      $('call').disabled=$('record').disabled=transcribing
      $('hint').innerHTML=writing?btn('skipWriting',(live.writingId||live.labTest)?'Cancel writing':'Skip and keep original','x','cancel'):s.paused?'Dictation buttons are paused':transcribing?'Finishing your dictation':canStop?
        `<time id="clock"></time>${btn('cancel','Cancel','x','cancel')}`:
        shortcutHint(hint,target)
    }
    if($('clock'))$('clock').textContent=clock(live.ms)
  }
  if($('level')){
    const testing=state==='testing'
    const el=document.querySelector('[data-action=test]')
    if(el.dataset.state!==state){
      el.dataset.state=state
      el.innerHTML=testing?'Stop test':icon('mic',16)+'Test microphone'
      el.disabled=busy()
    }
    $('testHint').textContent=testing?live.input+' · '+live.remaining+' seconds left':
        recording?live.input:'Speak for up to 10 seconds. Test audio is discarded.'
    const level=(testing||recording)?Math.sqrt(live.level/32768)*55:0
    Array.from($('level').children).forEach((bar,i)=>bar.classList.toggle('on',i<level))
  }
  if($('content').firstElementChild?.dataset.live!==state){
    $('content').firstElementChild.dataset.live=state
    for(const el of document.querySelectorAll('select[data-setting], [role=switch], [data-action^="mode:"], [data-action=input], [data-action=preview], [data-action=writingOptions], [data-action=reset], [data-action=clear], [data-action^="button:"]'))el.disabled=busy()
  }
  const learn=document.querySelector('[data-action=learn]')
  if(learn){
    learn.disabled=busy()&&!['waiting','learning'].includes(state)
    learn.textContent=state==='learning'||waiting?'Stop · '+clock(live.ms):transcribing?'Transcribing…':'Record phrase'
  }
  const sleep=document.querySelector('[data-action=sleep]')
  if(sleep)sleep.disabled=(!data.ready&&!data.writer)||busy()
  // Keep the stop control available if the user navigates during dictation.
  let stop=$('floating')
  if((recording||writing)&&page!=='home'&&!modal.open&&!(page==='writing'&&(live.labTest||live.labRecording))){
    if(!stop){
      stop=document.createElement('button')
      stop.id='floating';stop.dataset.action='capture'
      document.body.append(stop)
    }
    stop.dataset.action=writing?'skipWriting':'capture'
    stop.textContent=writing?((live.writingId||live.labTest)?'Cancel writing':'Skip and keep original'):'■  Stop recording  '+clock(live.ms)
  } else stop?.remove()
}
function showPartial(){
  if(!$('partial'))return
  $('partial').hidden=!partial
  const p=$('phrase')
  if(p.textContent!==partial){p.textContent=partial;p.scrollTop=p.scrollHeight}
}
function receive(m){
  if('partial' in m){partial=m.partial+(m.tentative||''); showPartial()}
  if(m.page)go(m.page)
  if(m.state){
    const old=data
    data=m.state;s=data.settings
    labInit()
    setupInit(old)
    if(page==='home'&&!data.speech.selected)page='models'
    // Repeated device and tray status updates must not restart the live canvas.
    if(!old||pendingTeach||JSON.stringify(old)!==JSON.stringify(data)){
      if(s.continuous && ['writing','setupPicker'].includes(dialogType) && !old?.settings.continuous)dismiss()
      render(!old,true)
      if(dialogType==='writing'&&(data.writingPack!==old?.writingPack||JSON.stringify(data.lab)!==JSON.stringify(old?.lab)))$('writingChoices').outerHTML=writingSettings()
      if(dialogType==='result'&&JSON.stringify(old?.recent)!==JSON.stringify(data.recent))updateResult()
    }
    else for(const el of document.querySelectorAll('select[data-setting]'))el.value=s[el.dataset.setting]
  }
  if(m.draft){
    const [id,which]=m.draft.split('/').map(Number)
    if(dialogType==='result'&&id===resultId)version=which
  }
  if(m.live){
    const changed=live.live!==m.live
    live=m;showLive()
    if(changed)updateResult()
  }
  receiveLab(m)
  if(m.toast)toast(m.toast)
  if(m.button)showChoice(m.button)
  if(m.buttonTest&&$('buttonTest'))$('buttonTest').textContent=m.buttonTest
  if(m.buttonEnd)pickerEnded(m.buttonEnd)
  if(m.buttonSaved){dismiss();toast(m.buttonSaved)}
  if(m.savedRule){dismiss();toast(m.savedRule)}
  if(dialogType==='rule'){
    if(m.heard){$('heard').value=m.heard;testPhrase();$('written').focus()}
    if(m.ruleWarning||m.ruleError)$('error').textContent=m.ruleWarning||m.ruleError
    if('sample' in m)$('example').textContent=m.sample
  }
}
document.addEventListener('click',e=>{
  const el=e.target.closest('[data-action]')
  if(!el)return
  const [action,arg]=el.dataset.action.split(':')
  if(action.startsWith('lab'))return labAction(action,arg)
  if(action.startsWith('setup'))return setupAction(action,arg)
  switch(action){
    case 'go': go(arg);break
    case 'button': chooseButton(Number(arg));break
    case 'buttonMic': send('buttonMic');break
    case 'buttonMode': setButtonMode(Number(arg));break
    case 'saveButton': if(selectedButton?.id)send('buttonSave',selectedButton.id,finishOnly);break
    case 'releaseButton': if(selectedButton?.known)send('buttonRemove',selectedButton.id);break
    case 'notices': popup('notices','Third-party notices',$('notices').innerHTML);break
    case 'engine': if(!data.speech.selected||lab.download)go('models');else{tab='Model';go('settings')}break
    case 'tab': tab=arg;render(true);break
    case 'mode':
      if(+arg && !setupModel(data.speech.selected)?.streaming){
        go('models');toast('Choose Parakeet Unified, Parakeet Multitalker or Voxtral Realtime for Continuous dictation.')
      } else send('setting','continuous',arg)
      break
    case 'toggle': send('setting',arg,+!s[arg]);break
    case 'input': send('setting','mic',el.dataset.id);break
    case 'capture': if(!busy()&&!data.speech.selected)go('models');else s.paused?send('setting','paused',0):send(busy()?'stop':'record');break
    case 'learn': send(busy()?'stop':'learn');break
    case 'clear': confirmAction('Clear history?','This removes all recent transcripts from memory. Timing statistics will be kept.',()=>send('clearHistory'),'Clear history');break
    case 'reset': confirmAction('Reset statistics?','All saved recording timings and word counts will be removed.',()=>send('resetStats'),'Reset stats');break
    case 'quit': confirmAction('Quit dictation?','Dictation buttons will stop working and recent dictations will be cleared.',()=>send('quit'),'Quit');break
    case 'confirm': dismiss();confirmFn();break
    case 'dismiss': dismiss();break
    case 'writingOptions': if(!s.continuous&&!busy())popup('writing','Writing',writingSettings());break
    case 'autoWrite': if(!s.continuous&&!busy()){dismiss();send('setting','writing',arg)}break
    case 'checkWriting': case 'skipWriting': send(action);break
    case 'variant': chooseVersion(Number(arg));break
    case 'result': openResult(arg);break
    case 'details': details(arg);break
    case 'copy': send('copy',data.recent[arg][1]);break
    case 'copyResult': if(entry())send('copy',versionText(entry(),version)||original(entry()));break
    case 'copyPreview': if($('example').textContent)send('copy',$('example').textContent);break
    case 'teach': if(entry())rule('',original(entry()));break
    case 'new': rule();break
    case 'edit': rule(arg);break
    case 'kind': setShortcut(Number(arg));break
    case 'save': saveEntry();break
    case 'delete': confirmAction('Delete this entry?','This change affects future dictations.',()=>send('deleteRule',draft.index),'Delete entry');break
    case 'selection': {
      const t=$('sample'),selection=t.value.slice(t.selectionStart,t.selectionEnd).trim()
      if(!selection||selection.length>160||selection.includes('\n'))return toast('Select a short phrase in the test text.')
      $('heard').value=selection
      $('written').focus()
      testPhrase()
      break
    }
    case 'cancel': case 'test': case 'refresh': case 'sleep': case 'preview': case 'close': send(action);break
  }
})
document.addEventListener('change',e=>{
  if(e.target.dataset.labSide)return compareSide(e.target)
  const key=e.target.dataset.setting
  if(!key)return
  const val=e.target.value
  if(key==='limit' && Number(val)<data.recent.length){
    e.target.value=s.limit
    confirmAction('Shorten history?','Only the latest '+val+' will remain. Older entries will be cleared.',()=>send('setting',key,val),'Change limit')
  } else send('setting',key,val)
})
document.addEventListener('input',e=>{
  if(e.target.dataset.labField)return labInput(e.target)
  if(e.target.id==='query'){
    query=e.target.value
    $('list').innerHTML=({book:entries,history:recent,commands:commandsList})[page]()
  }
  if(['heard','written','sample'].includes(e.target.id))testPhrase()
})
modal.addEventListener('cancel',e=>{
  e.preventDefault()
  if(boltBench.job)stopBoltTest()
  else if(live.live==='writing')send('skipWriting')
  else dismiss()
})
document.addEventListener('keydown',e=>{
  if(page==='writing'&&!modal.open&&e.ctrlKey&&(e.key==='Enter'||e.key.toLowerCase()==='s')){
    e.preventDefault()
    if(!e.repeat)labAction(e.key==='Enter'?'labRun':'labSave')
    return
  }
  if(e.ctrlKey&&e.key.toLowerCase()==='s'&&dialogType==='rule'){e.preventDefault();saveEntry()}
  if(e.key==='Escape'&&live.live==='testing')send('cancel')
  if(e.key==='Escape'&&live.live==='writing'&&!modal.open)send('skipWriting')
})

// The ribbon is decorative when idle. During capture its height follows
// input peaks, with a fast attack and a short release.
const reduced=matchMedia('(prefers-reduced-motion: reduce)')
function startWave(){
  const canvas=$('waves'),ctx=canvas.getContext('2d')
  let last=-1000, energy=0, old='', width=0
  function frame(now){
    if(!canvas.isConnected)return
    const on=live.live==='recording'||live.live==='learning'
    const w=canvas.clientWidth,h=canvas.clientHeight
    const signal=on?Math.min(1,1.7*Math.sqrt(live.level/32768)):0
    const fps=on?32:16
    if(!document.hidden&&w&&h&&(now-last>=1000/fps||old!==live.live||width!==w)&&
       (!reduced.matches||old!==live.live||width!==w||Math.abs(signal-energy)>.1)){
      const ratio=Math.min(2,devicePixelRatio||1)
      if(canvas.width!==Math.round(w*ratio)||canvas.height!==Math.round(h*ratio)){
        canvas.width=Math.round(w*ratio);canvas.height=Math.round(h*ratio)
      }
      width=w; old=live.live; last=now
      energy+=(signal-energy)*(signal>energy?.58:.2)
      const t=reduced.matches?0:now*.00053
      ctx.setTransform(ratio,0,0,ratio,0,0)
      ctx.clearRect(0,0,w,h)
      const grad=ctx.createLinearGradient(0,0,w,0)
      const palette=on?['#fdbe63','#ff787d','#fa5374','#b98afc','#9a8bff']:
        ['#51d9bb','#00bca9','#2ebdd3','#8385fe','#aaa2fa']
      palette.forEach((c,i)=>grad.addColorStop(i/4,c))
      ctx.strokeStyle=grad
      ctx.lineWidth=.92
      const amp=(on?.025+energy*1.04:live.live==='waiting'?.08:.86)*h*.32
      const points=140
      for(let k=0;k<32;k++){
        const a=k/31
        ctx.beginPath()
        ctx.globalAlpha=.18+.31*Math.pow(Math.abs(2*a-1),2)
        for(let j=0;j<=points;j++){
          const x=j/points
          const u=2*x-1
          const side=Math.abs(u)
          const phase=side*8.9-1.15+a*2.6+(u>0?.95:0)+.16*Math.sin(t*1.6+x*7+a)
          const envelope=.16+.92*Math.exp(-Math.pow((side-.54)/.31,2))
          const y=Math.sin(phase)*(.68+.29*Math.cos(4*a+side*4))+
                  Math.sin(side*5.7+a*4.1+(u>0?1.6:0)+.3*Math.sin(t+x*8))*.43+
                  .32*Math.sin(side*12-a*2+t*.42)
          const z=amp*envelope*y*(u>0?-1:1)
          // Gently compress loud peaks so the curve never meets the canvas edge.
          const cap=h*(.44-.11*Math.max(0,side-.48)*1.9)
          ctx.lineTo(x*w,h*.5+z/Math.pow(1+Math.pow(z/cap,6),1/6))
        }
        ctx.stroke()
      }
    }
    requestAnimationFrame(frame)
  }
  requestAnimationFrame(frame)
}
if(bridge){
  bridge.addEventListener('message',({data})=>receive(data))
  send('init')
}else{
  $('content').textContent='Open CohereDictation.exe to connect to the local recorder.'
}
