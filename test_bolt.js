// Exercise the model runner against a deterministic worker and tiny DOM.
// The interactive suite separately checks the rendered dialog and host.
const assert=require('node:assert/strict')
const fs=require('node:fs')
const path=require("node:path")
const vm=require('node:vm')
const element=()=>({children:[],append(n){this.children.push(n)},replaceChildren(...items){this.children=items}})
const button=element()
const fields={boltInstallHint:element(),boltLocal:{querySelector:()=>button},boltTimes:element(),boltStatus:element(),boltMetric:element()}
const present=new Set()
const sent=[]
const prompt={guidance:true,instruction:'Stock prompt',example:'Before',answer:'After',reminder:'Final'}
const context={
  document:{createElement:element},$:k=>fields[k],labLocal:key=>present.has(key),
  lab:{sample:'Keep this private',drafts:[null,{instruction:'A custom prompt'}]},
  data:{speech:{vc:1},lab:{original:[null,prompt]}},
  send:(...a)=>sent.push(a),duration:n=>n+' ms',busy:()=>false,toast:assert.fail
}
vm.createContext(context)
for(const file of ['studio/writer-tests.js','studio/bolt.js'])
  vm.runInContext(fs.readFileSync(path.join(__dirname,file),'utf8'),context)
const {startBoltTest,stopBoltTest,boltReply,paintBoltLocal}=context
const reply=(rewriteMs,loadMs=0,device='GPU')=>boltReply({labResult:'Test message',device,loadMs,rewriteMs,ms:loadMs+rewriteMs})
paintBoltLocal()
assert(fields.boltLocal.hidden)
startBoltTest()
assert.equal(sent.length,0)
present.add('boltq3')
present.add('bolt')
startBoltTest()
for(const key of ['boltq3','bolt']){
  for(const ms of [8500,960,2300,500]){
    assert.deepEqual(sent[sent.length-1].slice(0,8),['labTest',1,key,1,'Stock prompt','Before','After','Final'])
    assert.equal(sent[sent.length-1][8].split(/\s+/).length,105)
    reply(ms,ms===8500?3000:0)
  }
}
assert.equal(sent.length,8)
assert.equal(fields.boltTimes.children.length,2)
assert.equal(fields.boltTimes.children[0].children[2].textContent,'First 11500 ms')
assert.equal(fields.boltTimes.children[0].children[3].textContent,'Warm 960 ms')
assert.equal(fields.boltTimes.children[1].children[0].textContent,'Bolt E4B · GPU')
assert.equal(context.lab.sample,'Keep this private')
assert.equal(context.lab.drafts[1].instruction,'A custom prompt')
present.delete('boltq3')
startBoltTest()
reply(900,500)
reply(1800,600,'CPU')
assert.equal(fields.boltTimes.children.length,0)
assert.match(fields.boltStatus.textContent,/changed devices/)
startBoltTest()
assert.equal(sent[sent.length-1][2],'bolt')
stopBoltTest()
stopBoltTest()
assert.deepEqual(sent.pop(),['cancelTest'])
const n=sent.length
reply(12)
assert.equal(sent.length,n)
assert.match(fields.boltStatus.textContent,/stopped/)
startBoltTest()
boltReply({labError:'Example failure'})
assert.equal(fields.boltStatus.textContent,'Example failure')
console.log('Bolt warm-up, timing, prompt isolation, interruption and failure handling passed.')
