// A fixed input and prompt keep the comparison independent of the editor.
// Use the normal writing worker, one file at a time. No samples or results
// are persisted, and the writing and dictation settings are never modified.
const boltBench={job:null,results:[],status:''}
const boltAvailable=()=>['boltq3','bolt'].filter(labLocal)
const boltName=key=>key==='boltq3'?'E2B':'E4B'
function paintBoltLocal(){
  const box=$('boltLocal')
  if(!box)return
  const {job,results,status}=boltBench,available=boltAvailable()
  const button=box.querySelector('button')
  box.hidden=!available.length&&!job&&!results.length
  $('boltInstallHint').hidden=!box.hidden
  button.hidden=!available.length&&!job
  button.disabled=!!job?.cancel
  button.textContent=job?(job.cancel?'Stopping…':'Stop test'):results.length?'Test again':'Test this PC'
  $('boltStatus').textContent=job?boltName(job.keys[0])+' · '+(job.device?'Run '+(job.runs.length+1)+' of 3':'Warming up… First use can take a minute or more.'):
    status||('Test '+available.map(boltName).join(' and ')+' with the sample and the default Polish prompt.')
  $('boltMetric').textContent=results.length?'First includes any loading. Warm is the median of the next three rewrites.':
    'One warm-up and three timed rewrites per installed model.'
  $('boltTimes').replaceChildren(...results.map(r=>{
    const line=document.createElement('div')
    line.className='bolt-line'
    for(const value of ['Bolt '+boltName(r.key)+' · '+r.device,r.words+' words','First '+duration(r.first),'Warm '+duration(r.ms)]){
      const field=document.createElement('span')
      field.textContent=value
      line.append(field)
    }
    return line
  }))
}
function startBoltTest(){
  const keys=boltAvailable()
  if(!keys.length||!$('boltLocal'))return
  if(busy()||lab.capture||lab.pending||lab.saving||boltBench.job)return toast('Finish the current task first.')
  if(!data.speech.vc)return toast('Install the Microsoft Visual C++ runtime from Models first.')
  boltBench.results=[]
  boltBench.status=''
  boltBench.job={keys,device:'',runs:[],cancel:false}
  nextBoltTest()
}
function nextBoltTest(){
  const p=data.lab.original[1],key=boltBench.job.keys[0]
  paintBoltLocal()
  send('labTest',1,key,+p.guidance,p.instruction,p.example,p.answer,p.reminder,boltTests.sample)
}
function stopBoltTest(){
  const job=boltBench.job
  if(!job||job.cancel)return
  job.cancel=true
  send('cancelTest')
  paintBoltLocal()
}
function finishBoltTest(status){
  boltBench.job=null
  boltBench.status=status
  paintBoltLocal()
}
function boltReply(m){
  const job=boltBench.job
  if(job.cancel||!$('boltLocal'))return finishBoltTest('Test stopped.')
  if(m.labError||!m.labResult||!m.device||!Number.isFinite(m.rewriteMs)||!Number.isFinite(m.ms))
    return finishBoltTest(m.labError||'No timing was returned. Please try again.')
  if(!job.device){
    job.device=m.device
    job.first=m.ms // Includes loading and any first-use driver work.
  }else{
    if(m.device!==job.device||m.loadMs)return finishBoltTest('The model reloaded or changed devices. Run the test again.')
    job.runs.push({ms:m.rewriteMs,words:m.labResult.trim().split(/\s+/).length})
    if(job.runs.length===3){
      const median=job.runs.sort((a,b)=>a.ms-b.ms)[1]
      boltBench.results.push({key:job.keys.shift(),device:job.device,first:job.first,...median})
      if(!job.keys.length)return finishBoltTest('Finished. Your settings are unchanged.')
      job.device=''
      job.runs=[]
    }
  }
  nextBoltTest()
}
