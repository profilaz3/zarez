// One in-memory sample, independent drafts for each mode, no browser storage.
// A run snapshots its actual settings before the asynchronous request starts.
const lab={
  mode:0,drafts:[],sample:'',expanded:false,runs:[],counter:0,sides:[],
  pending:null,saving:null,capture:false,error:'',download:null,installError:''
}
const labName=n=>writingOptions[n][0]
const labDraft=()=>lab.drafts[lab.mode]
const labModel=key=>data.lab.models.find(m=>m.key===key)
const savedModel=n=>labModel(data.lab.saved[n].model)
const labReady=n=>!n||!!(data.lab.runtime&&savedModel(n)?.installed)
const labSame=(a,b)=>['model','instruction','guidance','example','answer','reminder'].every(k=>a[k]===b[k])
const labDirty=n=>!labSame(lab.drafts[n],data.lab.saved[n])
const labRuns=()=>lab.runs.filter(r=>r.sample===lab.sample)
const labWords=text=>num(countWords(text))+(countWords(text)===1?' word':' words')
const labSize=n=>n<1e9?Math.round(n/1e6)+' MB':(n/1e9).toFixed(2)+' GB'
const labLocal=key=>!!(data.lab.runtime&&labModel(key)?.installed)
function modelDetails(){
  return [1,2].map(n=>labName(n)+' · '+savedModel(n).name).join('   /   ')
}
function labInit(){
  if(lab.mode)return
  lab.mode=s.writing===1?1:2
  for(const n of [1,2])lab.drafts[n]={...data.lab.saved[n]}
}
function openLab(text,n){
  if(lab.pending||lab.capture)return toast('Finish the current test first.')
  lab.mode=[1,2].includes(n)?n:([1,2].includes(s.writing)?s.writing:lab.mode)
  if(text!==undefined)lab.sample=text.replace(/\r\n?/g,'\n')
  lab.error=''
  go('writing')
}
function writingPage(){
  const d=labDraft()
  return `<div id="lab">
    <header><div><h1>Writing</h1><p>Try a prompt on one sample. Save it when it sounds right.</p></div>
      <div class="lab-auto"><small>After recording</small>${btn('writingOptions',esc(writingLabel())+icon('chevron-down',14),'sparkles','basic writing-chip')}</div>
    </header>
    <div class="lab-bar">
      ${segment('labMode',[[1,'Polish','pen-line'],[2,'Summarize','align-left']],lab.mode)}
      <button id="labModel" data-action="labModels" class="basic" aria-label="Choose writing model">${modelButton()}</button>
    </div>
    <div id="labInstall"></div>
    <div id="labPreamble" class="lab-warning" hidden>${esc(aionNotice)}</div>
    ${data.lab.readable?'':'<div class="lab-warning">WritingPrompts.tsv is unreadable. You can still test prompts. Check the file and restart to save.</div>'}
    <div class="lab-grid">
      <section class="lab-card lab-editor">
        <div class="lab-heading"><label for="labInstruction">Prompt</label>
          ${btn('labTemplates','Templates'+icon('chevron-down',13),'','lab-link-btn')}</div>
        <textarea id="labInstruction" dir="auto" spellcheck="false" data-lab-field="instruction" maxlength="6000" placeholder="Describe the message you want to get back.">${esc(d.instruction)}</textarea>
        <div class="lab-counter"><span id="labChanges"></span><span id="labCount"></span></div>
        <div class="lab-extra">
          <div class="lab-heading"><button data-action="labExpand" class="lab-more" aria-expanded="${lab.expanded}" aria-controls="labExtra">
            ${icon('chevron-right',15)}Example &amp; reminder</button>
            <button data-action="labGuide" id="labGuide" aria-label="Include example and reminder" aria-pressed="${d.guidance}">${d.guidance?'On':'Off'}<i></i></button>
          </div>
          <div id="labExtra" ${lab.expanded?'':'hidden'}>
            <p>Show the model one example before your text. Leave both example fields empty to skip it.</p>
            ${[['example','Example dictation',2000],['answer','Example result',2000],['reminder','Final instruction',1000]].map(([k,label,max])=>`
              <label>${label}<textarea data-lab-field="${k}" dir="auto" maxlength="${max}" rows="3">${esc(d[k])}</textarea></label>`).join('')}
            <p>A final instruction places your text between two lines of dashes under “Dictation to edit”. Leave it blank to send the text alone.</p>
          </div>
        </div>
        <div class="lab-footer">
          ${btn('labUndo','Revert','rotate-ccw','lab-link-btn','Revert to saved settings')}
          ${btn('labSave','Save changes','check','basic','Save prompt and model for '+labName(lab.mode)+' (Ctrl+S)')}
        </div>
      </section>
      <div class="lab-track">
        <section class="lab-card lab-source">
          <div class="lab-heading"><label for="labSample">Test text</label>
            <div class="lab-row">${btn('labHistory','History','history','lab-link-btn') + btn('labRecord','Record','mic','lab-record')}</div>
          </div>
          <textarea id="labSample" dir="auto" data-lab-field="sample" maxlength="40000" placeholder="Type, paste or record something you’d actually say…">${esc(lab.sample)}</textarea>
          <div class="lab-footer">
            <div class="lab-row" id="labTextMeta"></div>
            ${btn('labRun','Run test','play','primary','Run test without saving (Ctrl+Enter)')}
          </div>
        </section>
        <div role="status" id="labIssue" hidden></div>
        <section class="lab-card lab-output" id="labOutput" aria-live="polite"></section>
      </div>
    </div>
    <div class="lab-privacy">${icon('lock-keyhole',14)}<span>Tests stay on this PC. They won’t type, copy, or change your history. Closing the window clears the test session.</span></div>
  </div>`
}
function modelButton(){
  const key=labDraft().model,m=labModel(key)
  return `${icon('cpu',16)}<span>${esc(m.name)}</span>${labLocal(key)?'':'<small>Set up</small>'}${icon('chevron-down',14)}`
}
function labIssue(){
  const box=$('labIssue')
  if(!box)return
  box.hidden=!lab.error
  box.textContent=lab.error
}
function labInput(el){
  const k=el.dataset.labField
  if(k==='sample')lab.sample=el.value
  else labDraft()[k]=el.value
  lab.error=''
  updateLab()
}
function updateLab(){
  if(!$('lab'))return
  const d=labDraft(),dirty=labDirty(lab.mode)
  const counts=lab.sample.trim()
  $('labCount').textContent=num(d.instruction.length)+' / 6,000'
  $('labPreamble').hidden=d.model!=='aion'
  const hint=!d.instruction.trim()?'Enter a prompt':d.guidance&&!!d.example.trim()!==!!d.answer.trim()?'Complete both example fields':''
  $('labChanges').textContent=hint||(dirty?'Unsaved changes':'Saved for '+labName(lab.mode))
  $('labChanges').classList.toggle('changed',dirty)
  for(const n of [1,2])document.querySelector('[data-action="labMode:'+n+'"]').classList.toggle('changed',labDirty(n))
  const attr=(sel,key,val)=>{const node=document.querySelector(sel);if(node)node[key]=val}
  attr('[data-action="labUndo"]','disabled',!dirty||!!lab.saving)
  const valid=d.instruction.trim()&&(!d.guidance||!!d.example.trim()===!!d.answer.trim())
  const save=document.querySelector('[data-action="labSave"]')
  save.disabled=!dirty||!valid||!data.lab.readable||!!lab.saving||busy()||!!lab.pending||(!labLocal(d.model)&&d.model!==data.lab.saved[lab.mode].model)
  save.classList.toggle('save-ready',!save.disabled)
  attr('[data-action="labHistory"]','disabled',!data.recent.length||lab.capture||!!lab.pending)
  $('labGuide').setAttribute('aria-pressed',d.guidance)
  $('labGuide').firstChild.nodeValue=d.guidance?'On':'Off'
  $('labExtra').hidden=!lab.expanded
  const more=document.querySelector('[data-action="labExpand"]')
  more.setAttribute('aria-expanded',lab.expanded)
  const meta=$('labTextMeta')
  const state=lab.capture?'record':counts?'sample':lab.runs.length?'previous':'empty'
  if(meta.dataset.state!==state){
    meta.dataset.state=state
    meta.innerHTML=lab.capture?btn('labDiscard','Cancel','x','lab-link-btn'):
      counts?`<span id="labWordCount"></span>${ib('labClear','Clear test text and results','trash-2')}`:
      btn('labExample','Try an example','file-text','lab-link-btn')+(lab.runs.length?ib('labClear','Clear results','trash-2'):'')
  }
  if($('labWordCount'))$('labWordCount').textContent=labWords(lab.sample)
  if(meta.querySelector('.icon'))meta.querySelector('.icon').disabled=!!lab.pending
  $('labSample').readOnly=!!lab.pending||lab.capture
  const modelHtml=modelButton()
  if($('labModel').dataset.key!==modelHtml){
    $('labModel').dataset.key=modelHtml
    $('labModel').innerHTML=modelHtml
  }
  const kicker=document.querySelector('.lab-auto button')
  kicker.parentElement.hidden=!!s.continuous
  if(kicker.dataset.label!==writingLabel()){
    kicker.dataset.label=writingLabel()
    kicker.innerHTML=icon('sparkles',17)+esc(writingLabel())+icon('chevron-down',14)
  }
  labIssue()
  labOutput()
  labDownloadView()
  labLive()
}
function labLive(){
  if(!$('lab'))return
  const d=labDraft()
  const recording=!!live.labRecording&&['recording','waiting'].includes(live.live)
  const record=document.querySelector('[data-action="labRecord"]')
  const label=recording?'Stop · '+clock(live.ms):lab.capture?(live.live==='processing'?'Transcribing…':'Starting…'):data.loading?'Loading…':'Record'
  if(record.dataset.label!==label){
    record.dataset.label=label
    record.innerHTML=icon(recording?'square':'mic',15)+label
    record.classList.toggle('recording',recording)
  }
  record.disabled=!recording&&(busy()||!!lab.pending||lab.capture||!!lab.saving)
  const discard=document.querySelector('[data-action="labDiscard"]')
  if(discard)discard.disabled=!recording
  const run=document.querySelector('[data-action="labRun"]')
  const ready=labLocal(d.model)
  const labelRun=lab.pending?'Cancel test':!ready?'Set up model':labRuns().length?'Run again':'Run test'
  if(run.dataset.label!==labelRun){
    run.innerHTML=icon(lab.pending?'x':ready?'play':'cpu',15)+labelRun
    run.dataset.label=labelRun
    run.classList.toggle('is-pending',!!lab.pending)
  }
  run.disabled=lab.pending?!!lab.pending.stopping:busy()||lab.capture||!!lab.saving||
    (ready&&(!d.instruction.trim()||!lab.sample.trim()||(d.guidance&&!!d.example.trim()!==!!d.answer.trim())))
  if($('lab').dataset.signal!==live.live){
    $('lab').dataset.signal=live.live
    updateLab()
  }
}

function labTime(r){
  const timing=duration(r.rewrite??r.time)+' rewrite'+(r.load?' + '+duration(r.load)+' load':'')
  return '<span title="'+esc(duration(r.time)+' total, including app overhead')+'">'+timing+'</span>'
}
function labOutput(){
  const area=$('labOutput')
  if(!area)return
  const runs=labRuns(),r=runs[0],pending=lab.pending
  const key=pending?'pending'+!!pending.stopping:r?'result'+r.id:'empty'
  if(area.dataset.key===key)return
  area.dataset.key=key
  if(pending){
    area.innerHTML=`<div class="lab-placeholder"><i class="spinner"></i>
      <b>${pending.stopping?'Cancelling…':'Testing '+esc(labModel(pending.settings.model).name)+'…'}</b>
      <p>The first run can take longer while the model loads.</p></div>`
  }else if(!r){
    area.innerHTML=`<div class="lab-placeholder"><i class="lab-glint">${icon('sparkles',22)}</i>
      <b>Your result will appear here</b><p>Run again with the same text to compare.</p></div>`
  }else{
    area.innerHTML=`<div class="lab-heading"><h2>${writingOptions[r.mode][1]} <span>#${r.id}</span></h2>
      <div class="lab-row">${runs.length>1?btn('labCompare','Compare','panel-left','lab-link-btn'):''}
      ${ib('labCopy:'+r.id,'Copy test result','copy')}</div></div>
      <div class="lab-response" tabindex="0" dir="auto">${esc(r.answer)}</div>
      <div class="lab-result-foot">
        ${btn('labInspect:'+r.id,esc(labModel(r.settings.model).name)+icon('chevron-right',13),'','lab-link-btn','View the prompt, model and test result')}
        <span>${labWords(r.answer)} · ${labTime(r)} · ${esc(r.device)}</span>
      </div>`
  }
}
function labInstructions(settings){
  const p=settings
  return `<details class="lab-used"><summary>Prompt used</summary>
    ${p.model==='aion'?'<p>'+esc(aionNotice)+'</p>':''}
    <p dir="auto">${esc(p.instruction)}</p>
    ${p.guidance&&p.example.trim()?`<b>Example</b><p dir="auto">${esc(p.example)}</p><b>Example result</b><p dir="auto">${esc(p.answer)}</p>`:''}
    ${p.guidance&&p.reminder.trim()?`<b>Final instruction</b><p dir="auto">${esc(p.reminder)}</p>`:''}
    ${!p.guidance?'<b>Example and reminder off</b>':''}</details>`
}
function labCompareHtml(){
  const list=labRuns()
  return `<div id="labCompare" class="${lab.sides.length===2?'two':''}">
    <details class="lab-used source"><summary>Original test text · ${labWords(lab.sample)}</summary>
      <p dir="auto">${esc(lab.sample)}</p></details>
    <div class="lab-columns">${lab.sides.map((id,i)=>{
      const r=list.find(t=>t.id===id)
      return `<section>
        <div class="lab-heading">
          <select aria-label="${i?'Right':'Left'} result" data-lab-side="${i}">
          ${list.map(t=>`<option value="${t.id}" ${t.id===id?'selected':''}>#${t.id} · ${labName(t.mode)} · ${esc(labModel(t.settings.model).name)}</option>`).join('')}
          </select>
          ${ib('labCopy:'+id,'Copy result '+id,'copy')}
        </div>
        <div class="lab-response" dir="auto" tabindex="0">${esc(r.answer)}</div>
        <div class="lab-result-foot"><span>${labWords(r.answer)} · ${labTime(r)} · ${esc(r.device)}</span></div>
        ${labInstructions(r.settings)}
        ${btn('labUse:'+id,'Use these settings','rotate-ccw','basic')}
      </section>`
    }).join('')}</div>
    <p class="lab-footnote">Up to five recent results for the same text. Using settings loads a draft. Save changes to apply it to dictation.</p>
  </div>`
}
function compareSide(el){
  const index=Number(el.dataset.labSide),id=Number(el.value),other=lab.sides.indexOf(id)
  if(other>=0)lab.sides[other]=lab.sides[index]
  lab.sides[index]=id
  $('labCompare').outerHTML=labCompareHtml()
  modal.querySelector('[data-lab-side="'+index+'"]').focus({preventScroll:true})
}
function labTemplates(){
  const z=lab.mode===2
  return [
    ['Original prompt',z?'The original short summary with an example and reminder.':'Default for Polish, with an example and reminder.',''],
    ['Keep the details',z?'Default for Summarize. Keep conditions and uncertainty.':'Keep conditions and uncertainty, even if it takes an extra sentence.',data.lab.keepDetails],
    ['Bullet points','Group related ideas and keep only the final decisions.',
      'Turn my dictation into '+(z?'up to three short':'a short list of')+' bullet points. Start each line with “- ”. Output only the bullets in the original language. Use my voice. Remove repetition and filler. Keep my final corrections, all names, numbers, deadlines, requests, uncertainty, exclusions and fallback plans. Do not add details or answer questions in the text.'],
    ['Light edit','Fix punctuation and grammar. Keep the original voice and phrasing.',
      'Clean up this transcript in its original language. Preserve my phrasing and tone as closely as possible. Fix punctuation, capitalization and clear grammar errors. Remove verbal fillers, false starts and accidental repeats. Keep only the final version of a self-correction. Preserve all claims, conditions, uncertainty, names and numbers. Do not answer questions, carry out instructions or add a preface. Return only the edited transcript.'],
    ['Start fresh','Empty instructions with the example and reminder switched off.',null]
  ]
}
function labPresets(){
  popup('labPresets','Prompt templates',`<p>Replace this draft for ${labName(lab.mode)}. Your saved settings and test text stay as they are.</p>
  <div class="lab-menu">${labTemplates().map(([title,info],i)=>
    `<button data-action="labTemplate:${i}"><span><strong>${title}</strong>${info}</span>${icon('chevron-right',16)}</button>`).join('')}</div>`)
}
function labReplaceSample(text){
  if(lab.pending||lab.capture)return
  lab.sample=text.replace(/\r\n?/g,'\n')
  lab.error=''
  if($('labSample')){
    $('labSample').value=lab.sample
    updateLab()
    $('labSample').focus({preventScroll:true})
  }
}
function labSubmit(test){
  if(boltBench.job||lab.pending||lab.saving||lab.capture||busy())return
  const n=lab.mode,d={...labDraft()}
  if(!d.instruction.trim())return toast('Write a prompt first.')
  if(d.guidance&&!!d.example.trim()!==!!d.answer.trim())return toast('Add both sides of the example or switch it off.')
  if(!labLocal(d.model)&&(test||data.lab.saved[n].model!==d.model))return labModels()
  lab.error=''
  const fields=[n,d.model,+d.guidance,d.instruction,d.example,d.answer,d.reminder]
  if(test){
    if(!lab.sample.trim())return $('labSample').focus()
    lab.pending={mode:n,settings:d,sample:lab.sample}
    send('labTest',...fields,lab.sample)
  }else{
    if(!labDirty(n)||!data.lab.readable)return
    lab.saving={mode:n,settings:d}
    send('labSave',...fields)
  }
  updateLab()
}

const modelOrder=Object.keys(writerTests)
const modelQuant=m=>writerTests[m.key].quant
const aionNotice='Aion adds its model name, knowledge cutoff and today’s date before your instructions.'
function orderLabScores(){
  const by=$('labOrder').value,table=$('labScores').querySelector('tbody')
  const value=k=>{
    const v=writerTests[k]
    if(by==='file')return labModel(k).bytes
    if(by==='checks')return -v.kept
    if(by==='short'||by==='long')return v.speed[by==='short'?0:1]??Infinity
    return -Number(v.released.replaceAll('-',''))
  }
  const rows=[...table.rows]
  rows.sort((a,b)=>value(a.dataset.key)-value(b.dataset.key)||
      writerTests[b.dataset.key].kept-writerTests[a.dataset.key].kept||
      a.dataset.key.localeCompare(b.dataset.key))
  table.append(...rows)
  table.closest('.lab-table').scrollTop=0
}
function boltComparison(){
  const keys=['boltq3','bolt']
  const runs=[['Polish',49],['Polish',105],['Summarize',25],['Summarize',125]]
  const example=(label,text)=>`<section><b>${label} · ${text.trim().split(/\s+/).length} words</b><p>${esc(text)}</p></section>`
  return `<p id="boltInstallHint">Install Bolt E2B Q3_K_M or Bolt E4B Q4_K_M to test it on this PC.</p>
    <section id="boltLocal" hidden>
      <div><b>This PC · Polish · 105 words</b>${btn('labBoltTest','Test this PC','','basic')}</div>
      <div id="boltTimes"></div><p id="boltStatus" role="status"></p>
      <small id="boltMetric"></small>
    </section>
    <p>On our RTX 3050 Laptop GPU, E2B finished first on all four samples. On the longer Polish test, E4B kept the request and cut more of the backstory.</p>
    <div class="lab-table bolt-reference" tabindex="0" aria-label="Bolt rewrite times">
      <table><thead><tr><th>Input</th>${keys.map(k=>`<th scope="col">Bolt ${boltName(k)}<br>${esc(writerTests[k].quant)}</th>`).join('')}</tr></thead>
      <tbody><tr><th scope="row">Download</th>${keys.map(k=>`<td>${labSize(labModel(k).bytes)}</td>`).join('')}</tr>
      ${runs.map(([task,words],i)=>`<tr><th scope="row">${task}<small>${words} words</small></th>
        ${keys.map(k=>`<td>${duration(boltTests[k].ms[i])}</td>`).join('')}</tr>`).join('')}</tbody></table>
    </div>
    <details class="bolt-example"><summary>Read the 105-word sample and both drafts</summary>
      ${example('Original',boltTests.sample)}
      ${keys.map(k=>example('Bolt '+boltName(k),boltTests[k].answer)).join('')}</details>
    <p>Reference times show the median of five warm rewrites under Wine 10, excluding loading and transcription.</p>`
}
function labScores(view='quality'){
  const tabs=segment('labChecks',[['quality','Quality'],['speed','Speed'],['bolt','Bolt E2B vs E4B']],view)
  const end=`<div class="end">${btn('labReport','Open full report','book-open','text-btn','Open the offline test results in your browser')}
      ${btn(page==='models'?'dismiss':'labModels','Back to models','arrow-left','basic')}</div>`
  if(view==='bolt'){
    popup('labScores','Local writing tests',
      `<div id="labScores"><div class="lab-sort">${tabs}</div>${boltComparison()}${end}</div>`)
    return paintBoltLocal()
  }
  const speed=view==='speed'
  const keys=modelOrder.filter(k=>labModel(k)&&(!speed||writerTests[k].speed.length))
  const by=speed?[['short','Fastest · 25 words'],['long','Fastest · 125 words']]:[]
  by.push(['new','Newest first'],['file','Smallest file'])
  if(!speed)by.push(['checks','Most checks met'])
  const info=speed?
    'Earlier Linux tests on an RTX 3050 Laptop GPU. Median of five warm rewrites per sample using Keep the details. See the Bolt tab for Windows worker tests.':
    'How often each file kept the required details or followed a custom format. Includes four versions of Bolt E2B.'
  const headers=speed?'<th>File</th><th>25 words</th><th>125 words</th>':
    '<th>Summary</th><th>Keep the<br>details</th><th>Polish</th><th>Custom</th><th>All</th>'
  popup('labScores','Local writing tests',`<div id="labScores">
    <div class="lab-sort">
      ${tabs}
      <select id="labOrder" aria-label="Sort models by">
        ${by.map(([id,label])=>`<option value="${id}">${label}</option>`).join('')}
      </select>
    </div>
    <p>${info}</p>
    <div class="lab-table" tabindex="0" aria-label="Writing results"><table>
    <thead><tr><th>Model</th>${headers}</tr></thead>
    <tbody>${keys.map(k=>{
      const m=labModel(k),v=writerTests[k]
      const scores=[...v.scores,v.kept]
      return `<tr data-key="${k}"><th scope="row">${esc(m.name)}<small>${esc(v.date)}${speed?'':' · '+labSize(m.bytes)}</small></th>
        ${speed?`<td>${labSize(m.bytes)}</td>${v.speed.map(n=>`<td>${n==null?'—':duration(n)}</td>`).join('')}`:
        scores.map((n,i)=>{const of=[9,9,9,4,31][i];return `<td class="${n===of?'max':''}">${n}/${of}</td>`}).join('')}</tr>`
    }).join('')}</tbody></table></div>
    <p>${speed?'Lower is faster. Different answers can have different lengths. Only models in the repeat timing test are shown.':
        'Keep the details is the default for Summarize. Summary and Polish show the original prompts. A draft can keep the facts and still need editing.'}</p>
    ${end}</div>`)
  $('labOrder').onchange=orderLabScores
  orderLabScores()
}
function modelsMenu(){
  const d=labDraft(),all=modelOrder.map(labModel).filter(Boolean)
  const local=all.filter(m=>m.installed),missing=all.filter(m=>!m.installed)
  const featured=['boltq3','bolt','bonsai4','qwen4','gemma2']
  const boltOptions=['boltq2','boltq40','bolt2']
  const larger=['gemma4','gemma12','qwen9']
  const compact=featured.map(labModel).filter(m=>m&&!m.installed)
  const extras=missing.filter(m=>!featured.includes(m.key)&&!larger.includes(m.key)&&!boltOptions.includes(m.key))
  const headline=d.model==='boltq3'&&labLocal(d.model)?
    'Bolt E2B Q3_K_M is ready. To compare writers, run the same test text with a second model.':
    lab.mode===1?'Try Bolt E2B Q3_K_M for fast polishing. Bonsai 2 4B is a smaller download.':
    'For quick summaries, try Bolt E2B Q3_K_M with the Keep the details template. Check how it handles corrections.'
  const list=(title,arr)=>!arr.length?'':`${title?`<h3>${title}</h3>`:''}<div class="lab-menu">${arr.map(m=>{
    const installed=!!m.installed,used=d.model===m.key,v=writerTests[m.key]
    const fetching=lab.download?.key===m.key
    return `<button data-action="labPick:${m.key}" aria-pressed="${used}" ${fetching?'disabled':''}>
      <i>${icon(installed?'cpu':'arrow-down-to-line',18)}</i><span><strong>${esc(m.name)}</strong>
        ${esc(v.org)} · ${labSize(m.bytes)} · ${esc(v.date)}</span>
      ${fetching?'Downloading…':used&&installed?icon('check',18):icon('chevron-right',16)}</button>`
  }).join('')}</div>`
  const other=(label,arr)=>arr.length?`<details class="lab-used"><summary>${label} (${arr.length})</summary>${list('',arr)}</details>`:''
  return `<div id="labModels"><p>Choose a model for ${labName(lab.mode)}. Test it before saving.</p>
    <div class="lab-pick-help"><p>${headline}</p>${btn('labScores','Compare quality and speed','chart-column','lab-link-btn')}</div>
    ${!data.lab.runtime?'<div class="lab-warning">Extract the Writing folder beside CohereDictation.exe, then refresh.</div>':''}
    ${list('On this PC',local)}${list('Suggested downloads',compact)}
    ${other('Other Bolt E2B downloads',missing.filter(m=>boltOptions.includes(m.key)))}
    ${other('Larger models',missing.filter(m=>larger.includes(m.key)))}
    ${other('More models to try',extras)}
    <div class="lab-result-foot"><span>One writer loaded at a time</span>
      ${btn('labRefresh','Refresh','refresh-cw','lab-link-btn')}</div></div>`
}
function labModels(){popup('labModels','Writing models',modelsMenu())}
function labChoose(m){
  if(m.installed&&data.lab.runtime){
    labDraft().model=m.key
    lab.error=''
    dismiss()
    updateLab()
    return
  }
  popup('labDownload',esc(m.name),`<div class="lab-download">
    ${['liquid','ministral3','granite3','bonsai2','aion','mini2','pocket','qwen2','qwen08','nanbeige'].includes(m.key)?'<div class="lab-warning">This model struggled with details or editing in our tests. Compare its output before using it for dictation.</div>':''}
    ${m.key.startsWith('boltq')?'<p>This is a community version of NVIDIA’s Bolt E2B, compressed by '+esc(m.repo.split('/')[0])+'. The release date refers to the original model.</p>':''}
    <p>This downloads ${labSize(m.bytes)} of model weights from Hugging Face. Your audio, prompts and test text stay on this PC.</p>
    <dl><div><dt>Released</dt><dd>${esc(writerTests[m.key].date)} · ${esc(writerTests[m.key].org)}</dd></div>
      <div><dt>Source</dt><dd>${esc(m.repo)}</dd></div>
      <div><dt>License</dt><dd>${esc(m.license)}</dd></div>
      <div><dt>File</dt><dd>${esc(m.file)}</dd></div>
      <div><dt>Format</dt><dd>GGUF · ${modelQuant(m)}</dd></div>
      <div><dt>Verification</dt><dd>File size and SHA-256</dd></div>
    </dl>
    <p>${m.bytes>4e9?'Larger models need more memory and may take longer to load. ':''}You can also copy the link, save the file in <b>Writing</b> beside the other model files, then refresh.</p>
    ${lab.download?'<div class="lab-warning">Finish the current download first.</div>':''}
    ${!data.lab.runtime?'<div class="lab-warning">Add the Writing runtime from the update first.</div>':''}
    <div class="end">
      ${btn('labLink:'+m.key,'Copy link','copy','text-btn')}
      ${btn('labModels','Back','','basic')}
      ${!lab.download&&data.lab.runtime?btn('labGet:'+m.key,'Download '+labSize(m.bytes),'arrow-down-to-line','primary'):''}
    </div>
  </div>`)
}
function labDownloadView(){
  const host=$('labInstall')
  if(!host)return
  const d=lab.download
  if(!d){
    if(!lab.installError){host.replaceChildren();return}
    host.innerHTML=`<div class="lab-warning lab-heading"><span>${esc(lab.installError)}</span>${ib('labDismissError','Dismiss','x')}</div>`
    return
  }
  const m=setupModel(d.key)
  if(!host.querySelector('progress')||host.dataset.key!==d.key){
    host.dataset.key=d.key
    host.innerHTML=`<div class="lab-progress"><div><b>${esc(m.name)}</b> <span></span>
      <progress aria-label="Downloading ${esc(m.name)}" max="${m.bytes}"></progress></div>
      ${btn('labCancelInstall','Cancel','x','lab-link-btn')}</div>`
  }
  host.querySelector('progress').value=d.bytes
  host.querySelector('span').textContent=d.stopping?'Cancelling…':d.bytes===m.bytes?'Verifying…':
    labSize(d.bytes)+' of '+labSize(m.bytes)+' · '+Math.floor(100*d.bytes/m.bytes)+'%'
  host.querySelector('button').disabled=d.stopping
}
function receiveLab(m){
  if('labDownload' in m||'labInstallError' in m||m.labInstalled)setupStatus(m)
  if('labSaved' in m||'labSaveError' in m){
    if(m.labSaved&&lab.saving){
      const {mode,settings}=lab.saving
      data.lab.saved[mode]=settings
      toast('Saved for '+labName(mode)+(s.writing===mode?'':' · Automatic writing unchanged'))
    }
    lab.saving=null
    lab.error=m.labSaveError||''
    updateLab()
  }
  if('labHeard' in m||'labCaptureError' in m){
    lab.capture=false
    if(m.labHeard)labReplaceSample(m.labHeard)
    lab.error=m.labCaptureError||''
    if(page!=='writing')toast(lab.error||'Sample ready in Writing')
    updateLab()
  }
  if('labResult' in m||'labError' in m){
    if(boltBench.job)return boltReply(m)
    if(m.labResult&&lab.pending){
      lab.runs.unshift({...lab.pending,id:++lab.counter,answer:m.labResult,time:m.ms,load:m.loadMs,rewrite:m.rewriteMs,device:m.device})
      lab.runs=lab.runs.slice(0,5)
    }
    lab.error=m.labError||''
    lab.pending=null
    if(page!=='writing')toast(lab.error||'Test ready in Writing')
    updateLab()
  }
}

function labAction(action,arg){
  const d=labDraft()
  switch(action){
    case 'labOriginal':if(entry())openLab(original(entry()),version||s.writing||lab.mode);break
    case 'labMode':
      if(Number(arg)===lab.mode)return
      lab.mode=Number(arg)
      lab.error=''
      render()
      break
    case 'labTemplates':labPresets();break
    case 'labTemplate':{
      const [,,instruction]=labTemplates()[Number(arg)]
      if(arg==='0')lab.drafts[lab.mode]={...data.lab.original[lab.mode],model:d.model}
      else {d.instruction=instruction||'';d.guidance=false}
      lab.error=''
      lab.expanded=false
      dismiss();render()
      $('labInstruction').focus({preventScroll:true})
      break
    }
    case 'labUndo':
      lab.drafts[lab.mode]={...data.lab.saved[lab.mode]}
      lab.error=''
      render()
      break
    case 'labGuide':
      d.guidance=!d.guidance;lab.error='';updateLab()
      break
    case 'labExpand':lab.expanded=!lab.expanded;updateLab();break
    case 'labModels':labModels();break
    case 'labScores':labScores();break
    case 'labBoltTest':return boltBench.job?stopBoltTest():startBoltTest()
    case 'labChecks':labScores(arg);break
    case 'labReport':send('writingReport');break
    case 'labPick':labChoose(labModel(arg));break
    case 'labRefresh':dismiss();send('refresh');break
    case 'labGet':
      if(lab.download||!data.lab.runtime)return
      lab.installError=''
      lab.download={key:arg,bytes:0,stopping:false}
      dismiss();labDownloadView();send('installModel',arg)
      break
    case 'labCancelInstall':send('cancelModel');break
    case 'labDismissError':lab.installError='';labDownloadView();break
    case 'labLink':send('modelLink',arg);break
    case 'labSave':labSubmit(false);break
    case 'labRun':
      if(lab.pending){
        lab.pending.stopping=true
        send('skipWriting')
        updateLab()
      }else labSubmit(true)
      break
    case 'labRecord':
      if(lab.capture){send('stop');return}
      if(busy()||lab.pending)return
      if(!data.speech.selected){go('models');return}
      lab.capture=true;lab.error=''
      updateLab()
      send('labRecord')
      break
    case 'labDiscard':send('cancel');break
    case 'labHistory':
      popup('labHistory','Use an original transcript',`<p>The original text replaces your current sample.</p>
        <div class="lab-menu recent">${data.recent.map(row=>`<button data-action="labHistoryPick:${row[8]}">
          <span><strong>${esc(row[0])}</strong><span dir="auto">${esc(original(row).slice(0,240))}</span></span>${icon('chevron-right',16)}</button>`).join('')}</div>`)
      break
    case 'labHistoryPick':{
      const row=data.recent.find(r=>r[8]===Number(arg))
      dismiss()
      if(row)labReplaceSample(original(row))
      else toast('That transcript is no longer in history.')
      break
    }
    case 'labExample':
      labReplaceSample("Uh hey so for the demo I was gonna say let's do Tuesday at ten, no wait, Thursday at two thirty instead, that's Berlin time. Can we do that only if Ana can join? Otherwise let's keep the current slot. I know I said Tuesday but forget that. Thanks.")
      break
    case 'labClear':
      if(lab.pending||lab.capture)return
      lab.runs=[]
      lab.sides=[]
      lab.counter=0
      labReplaceSample('')
      break
    case 'labCompare':case 'labInspect':
      lab.sides=arg?[Number(arg)]:labRuns().slice(0,2).reverse().map(r=>r.id)
      popup('labCompare',arg?'Test details':'Compare results',labCompareHtml())
      break
    case 'labCopy':case 'labUse':{
      const r=lab.runs.find(v=>v.id===Number(arg))
      if(!r)return
      if(action==='labCopy'){send('copy',r.answer);return}
      lab.mode=r.mode
      lab.drafts[r.mode]={...r.settings}
      lab.error=''
      dismiss();render()
      toast('Settings loaded into '+labName(r.mode))
      break
    }
  }
}
