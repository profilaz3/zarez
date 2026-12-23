// The host owns downloads. The dashboard only holds the current choices.
// Opening this page, changing a selection, or refreshing never starts a transfer.
const setup={picks:{},queued:'',errors:{},pending:''}
const setupKind=key=>data.speech.models.some(m=>m.key===key)?'speech':'writer'
const setupModel=key=>data.speech.models.find(m=>m.key===key)||labModel(key)
const setupBoth=key=>data.lab.saved[1].model===key&&data.lab.saved[2].model===key
const speechOptions={
  speech8:['Original','Q8_0','The original 8-bit model. Recommended for most PCs.'],
  speech6:['Balanced','Q6_K','A smaller download with 6-bit weights.'],
  speech4:['Compact','Q4_K_M','The smallest speech download. Uses 4-bit weights.']
}
function setupShortage(m,queued=false){
  const {free,reserve,written}=data.speech
  if(free==null||m.installed)return 0
  const pending=queued?Math.max(0,setupModel(lab.download.key).bytes-(written||0)):0
  return Math.max(0,m.bytes+pending+(reserve||0)-free)
}
function setupInit(old){
  if(s.continuous&&!data.speech.models.some(m=>m.key===setup.picks.speech&&m.streaming))setup.picks.speech=data.speech.selected
  if(!old){
    setup.picks.speech=data.speech.selected||(data.speech.models.find(m=>!setupShortage(m))||data.speech.models[0]).key
    setup.picks.writer=data.lab.saved[s.writing===2?2:1].model
    return
  }
  // Learn about a model change made outside the editor without losing
  // any unsaved prompt edits or a different writer being tried there.
  for(const n of [1,2]){
    const key=old.lab.saved[n].model
    if(key!==data.lab.saved[n].model){
      if(lab.drafts[n].model===key)lab.drafts[n].model=data.lab.saved[n].model
      if(setup.picks.writer===key)setup.picks.writer=data.lab.saved[n].model
    }
  }
  if(!old.speech.selected&&data.speech.selected)setup.picks.speech=data.speech.selected
}
function setupName(m){
  return speechOptions[m.key]?'Cohere Transcribe 2 · '+speechOptions[m.key][0]:m.name
}
function setupInfo(m){
  if(!speechOptions[m.key]&&setupKind(m.key)==='speech')return m.streaming?'Streaming':'Standard'
  if(setupKind(m.key)==='speech')return speechOptions[m.key][1]+' · '+(m.key==='speech8'?'Recommended':m.key==='speech6'?'6-bit weights':'Smallest file')
  return ({boltq3:'Fast · Recommended',bolt:'Quality · 9/9 polish checks',bonsai4:'Compact',qwen4:'Alternative · Q4_K_M'})[m.key]||writerTests[m.key]?.org||m.repo.split('/')[0]
}
function setupCard(kind){
  const speech=kind==='speech',key=setup.picks[kind],m=setupModel(key)
  const ready=speech?data.speech.runtime:data.lab.runtime
  const selected=m.installed&&(speech?data.speech.selected===key:setupBoth(key))
  const active=lab.download?.key===key,waiting=setup.queued===key
  const canQueue=lab.download&&!setup.queued&&setupKind(lab.download.key)!==kind&&!m.installed
  const title=speech?'Speech to text':'Polish & summarize'
  const help=speech?'Turns your voice into text on this PC.':'Choose a model for Polish and Summarize.'
  const state=selected?'In use':active?'Downloading':waiting?'Queued':m.installed?'Installed':speech?'Required':'Optional'
  const text=m.installed?(speech?'Use for speech':'Use for both'):canQueue?'Download next':'Download'
  const label=m.installed?text:text+' · '+labSize(m.bytes)
  const action=m.installed?'setupUse':canQueue?'setupQueue':'setupGet'
  const shortage=active||waiting?0:setupShortage(m,canQueue)
  const disabled=!!shortage||!ready||!data.speech.vc||(!speech&&!data.lab.readable)||!!setup.pending||!!(lab.download&&!canQueue)
  const info=m.repo.split('/')[0]
  const error=setup.errors[key]
  return `<section class="model-card card ${kind}">
    <div class="model-heading"><i>${icon(speech?'audio-lines':'sparkles',23)}</i>
      <div><div class="model-title"><h2>${title}</h2><small class="model-status ${selected?'on':''}">${selected?icon('check',13):''}${state}</small></div>
      <p>${help}</p></div>
    </div>
    <div class="model-row">
      <button class="model-pick" data-action="setupPick:${kind}" aria-label="Choose ${speech?'speech model':'writer'}, ${esc(setupName(m))}" aria-haspopup="dialog" ${active||waiting?'disabled':''}>
        <span><b>${esc(setupName(m))}</b><small>${esc(setupInfo(m))} · ${labSize(m.bytes)}</small></span>${icon('chevrons-up-down',17)}
      </button>
      ${active||waiting?btn(waiting?'setupUnqueue':'setupCancel',waiting?'Remove from queue':'Cancel download','x','basic'):
        selected?(speech?btn('go:home','Open Dictation '+icon('arrow-right',16),'','primary'):btn('go:writing','Test a prompt','pen-line','basic')):
        `<button data-action="${action}:${key}" data-install="${+disabled}" class="primary" ${disabled?'disabled':''}>${icon(m.installed?'check':'arrow-down-to-line',16)}${label}</button>`}
    </div>
    ${active?`<div class="setup-progress"><progress id="setupBar" max="${m.bytes}" value="0" aria-label="Downloading ${esc(m.name)}"></progress><div><span id="setupCount"></span><b id="setupPercent"></b></div></div>`:''}
    ${waiting?'<p class="setup-next">Starts when the current download ends. You can close this window and leave the app in the tray.</p>':''}
    <div class="model-meta">
      <button class="details" data-action="setupInfo:${key}">${icon('info',14)}${esc(info)} · ${esc(m.license)}${icon('chevron-right',13)}</button>
      ${!speech&&selected?btn('writingOptions','After recording · '+esc(writingLabel())+icon('chevron-down',13),'','model-auto'):''}
    </div>
    ${!ready?'<p class="setup-error" role="alert">Some app files are missing. Run the installer again or extract the complete ZIP.</p>':''}
    ${!speech&&!data.lab.readable?'<p class="setup-error">Check WritingPrompts.tsv and restart before changing your saved writer.</p>':''}
    ${shortage?`<p class="setup-error" role="status">Choose a smaller file or free at least ${labSize(Math.ceil(shortage/1e7)*1e7)}${canQueue?' for both downloads':''}, then refresh.</p>`:''}
    ${error&&!shortage?`<p class="setup-error" role="alert">${esc(error)} ${btn('setupInfo:'+key,'File details','info','text-btn')}</p>`:''}
  </section>`
}
function modelsPage(){
  const ready=!!data.speech.selected
  const title=ready?'Models':'Set up dictation'
  const intro=s.continuous?'Streaming speech models for Continuous dictation.':ready?'Switch models or add another one. Your settings and prompts stay in place.':
    'Start with a speech model. You can add a writer now or anytime later.'
  return `<div id="modelsPage">
    ${head(title,`<div class="model-space">${data.speech.free!=null?`<span>${icon('hard-drive',15)}${labSize(data.speech.free)} free</span>`:''}${ib('setupRefresh','Refresh installed models','refresh-cw')}</div>`,intro)}
    ${!data.speech.vc?`<div class="lab-warning">This PC needs the Microsoft Visual C++ x64 runtime. Install it, then refresh this page.
       ${btn('setupVc','Download from Microsoft','external-link','text-btn')}</div>`:''}
    ${setupCard('speech')}
    ${s.continuous?'':setupCard('writer')}
    <footer>${icon('shield-check',17)}<p>Model downloads come from Hugging Face. After setup, dictation works offline. Your audio and text stay on this PC.</p></footer>
    <div class="setup-links">${btn('setupFolder','Open app folder','hard-drive','text-btn')}
      ${s.continuous?'':btn('labScores','Compare writers','chart-column','text-btn')}</div>
  </div>`
}
function setupPicker(kind){
  const speech=kind==='speech',selected=setup.picks[kind]
  const available=k=>labModel(k)?.installed||labModel(k)?.bytes<=1600000000
  const first=speech?data.speech.models.filter(m=>!s.continuous||m.streaming).map(m=>m.key):['bonsai4','mini2','qwen2'].filter(available)
  const other=speech?[]:modelOrder.filter(k=>!first.includes(k)&&available(k))
  const installed=other.filter(k=>labModel(k).installed)
  const rest=other.filter(k=>!labModel(k).installed).sort((a,b)=>labModel(a).bytes-labModel(b).bytes)
  const list=keys=>keys.map(k=>{
    const m=setupModel(k),active=k===selected
    const detail=speech?(speechOptions[k]?.[2]||setupInfo(m)):({
      boltq3:'Fast default for everyday messages.',
      bolt:'Larger NVIDIA model. Passed all 9 of our polishing checks.',
      bonsai4:'Smaller download for limited disk space.'
    })[k]||(writerTests[k]?.org||m.repo.split('/')[0])+' · '+m.license
    return `<button data-action="setupChoose:${k}" aria-pressed="${active}">
      <i>${active?icon('check',14):''}</i><span><b>${esc(setupName(m))}</b><small>${esc(detail)}</small></span>
      <span class="file-weight">${labSize(m.bytes)}<small>${m.installed?'Installed':setupShortage(m)?'Low space':speech?(speechOptions[k]?.[1]||''):''}</small></span>
    </button>`
  }).join('')
  popup('setupPicker',speech?'Choose a speech model':'Choose a writer',
    `<div class="setup-list ${kind}"><p>${speech?'Speech recognition runs on this PC.':'Select a model to see its download and license. You can keep separate choices for each mode in Writing.'}</p>
    ${list(first)}${list(installed)}
    ${rest.length?`<details ${rest.includes(selected)?'open':''}><summary>More writers by download size (${rest.length})</summary>${list(rest)}</details>`:''}</div>`)
}
function setupInfoDialog(m){
  const speech=setupKind(m.key)==='speech'
  const dest=speech?'the app folder beside CohereDictation.exe':'the Writing folder inside the app folder'
  const rows=[['Publisher',m.repo],['License',m.license],['Download',labSize(m.bytes)],['File',m.file],['SHA-256',m.sha]]
  popup('setupInfo',esc(m.name),`<div class="setup-details"><p>The app checks the size and SHA-256 before installing this file.</p>
    <dl>${rows.map(([name,value])=>`<div><dt>${name}</dt><dd>${esc(value)}</dd></div>`).join('')}</dl>
    <p>For a manual download, verify the checksum and save the file with this exact name in ${dest}. Then click Refresh on the Models page.</p>
    <div class="end">${btn('setupFolder','App folder','hard-drive','text-btn')}${btn('labLink:'+m.key,'Copy download link','copy','basic')}</div>
  </div>`)
}

function setupAction(action,arg){
  switch(action){
    case 'setupPick':return setupPicker(arg)
    case 'setupChoose':
      if(s.continuous&&!setupModel(arg)?.streaming)return
      setup.picks[setupKind(arg)]=arg
      dismiss();render()
      document.querySelector('[data-action="setupPick:'+setupKind(arg)+'"]')?.focus({preventScroll:true})
      return
    case 'setupInfo':return setupInfoDialog(setupModel(arg))
    case 'setupFolder':return send('modelsFolder')
    case 'setupVc':return send('vcRuntime')
    case 'setupRefresh':return send('refresh')
    case 'setupCancel':return send('cancelModel')
    case 'setupUnqueue':return send('unqueueModel')
    case 'setupGet':case 'setupUse':case 'setupQueue':
      if(setup.pending||busy()||(s.continuous&&!setupModel(arg)?.streaming))return
      setup.pending=arg
      delete setup.errors[arg]
      lab.installError=''
      setupProgress()
      send(({setupGet:'getAndUse',setupUse:'useModel',setupQueue:'queueModel'})[action],arg)
      return
  }
}
function setupProgress(){
  if(!$('modelsPage'))return
  for(const button of document.querySelectorAll('#modelsPage [data-install]'))
    button.disabled=button.dataset.install==='1'||!!setup.pending||busy()
  const bar=$('setupBar'),d=lab.download
  if(!bar||!d)return
  const total=setupModel(d.key).bytes
  bar.value=d.bytes
  $('setupCount').textContent=d.stopping?'Cancelling…':d.bytes===0?'Connecting to Hugging Face…':
    d.bytes===total?'Verifying file…':labSize(d.bytes)+' of '+labSize(total)
  $('setupPercent').textContent=Math.floor(d.bytes*100/total)+'%'
  const cancel=document.querySelector('[data-action="setupCancel"]')
  if(cancel)cancel.disabled=d.stopping
}
function setupStatus(m){
  const was=lab.download?.key,queued=setup.queued,pending=setup.pending
  setup.pending=''
  if('labDownload' in m){
    setup.queued=m.queued||''
    lab.download=m.labDownload?{key:m.labDownload,bytes:m.bytes,stopping:!!m.stopping}:null
    for(const k of [m.labDownload,m.queued])if(k){
      setup.picks[setupKind(k)]=k
      delete setup.errors[k]
    }
  }else{
    const key=m.modelKey||m.labInstalled||was||pending
    lab.download=null
    if(m.labInstalled){
      const model=setupModel(key)
      if(!model)return
      model.installed=1
      delete setup.errors[key]
      lab.installError=''
      if(m.selected)setup.picks[setupKind(key)]=key
      toast(m.selected?(setupKind(key)==='speech'?'Speech is ready. You can dictate now.':'Selected for Polish and Summarize.'):
        model.name+' installed. Select it in Writing to test it.')
      if(dialogType==='labModels')labModels()
      if(dialogType==='labScores'&&!boltBench.job)paintBoltLocal()
      updateLab()
    }else{
      const cancelled=m.labInstallError==='Download cancelled.'
      if(key&&!cancelled)setup.errors[key]=m.labInstallError
      lab.installError=cancelled?'':m.labInstallError
      if(cancelled||!['writing','models'].includes(page))toast(m.labInstallError)
    }
  }
  if(page==='models'&&(was!==lab.download?.key||queued!==setup.queued||pending||!('labDownload' in m)))render()
  else setupProgress()
  labDownloadView()
  runtime()
}
