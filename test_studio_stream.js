// Keep the optional WebView front end aligned with the Windows recorder.
const assert = require('node:assert/strict')
const fs = require('node:fs')
const path = require('node:path')
const vm = require('node:vm')
const field = { addEventListener() {} }
const c = vm.createContext({
  document: { addEventListener() {}, getElementById: () => field },
  window: {}, icons: {}, matchMedia: () => ({ matches: true })
})
const evaluate = text => vm.runInContext(text, c)
const scripts = ['app', 'writer-tests', 'writing', 'bolt', 'models']
evaluate(scripts.map(name => fs.readFileSync(path.join(__dirname, 'studio', name+'.js'), 'utf8')).join('\n'))
const model = (key, streaming) => ({
  key, name: key, streaming, repo:'sample/test', license:'Test', bytes:1000, installed:1
})
c.state = {
  stats: [], recent: [], writingPack:1,
  speech: { runtime:1, vc:1, selected:'speech-en', models:[
    model('speech8',0), model('speech-en',1), model('speech-multi',1), model('speech-realtime',1),
  ] },
  lab: { runtime:1, readable:1, models:[model('bonsai4',0),model('sotto',0)],
    saved:[null,{model:'bonsai4'},{model:'bonsai4'},{model:'sotto'}] }
}
evaluate("data=state; s={continuous:0,writing:3}; labInit(); setupInit(null); popup=(t,h,body)=>picked=body; let picked")
const output = () => evaluate("tab='Output'; settings()")
const advanced = () => evaluate("tab='Model'; settings()")
const picker = () => evaluate("setupPicker('speech'); picked")
for(const enabled of [0,1,0]) {
  c.enabled = enabled
  evaluate("s.continuous=enabled; setupInit(data)")
  for(const html of [c.home(), output(), c.modelsPage()])
    assert.equal(html.includes('data-action="writingOptions"'),!enabled)
  assert.equal(c.modelsPage().includes('setupPick:writer'),!enabled)
  assert.equal(advanced().includes('Writing models'),!enabled)
  const html = picker()
  assert.equal(html.includes('setupChoose:speech8'),!enabled)
  for(const key of ['speech-en','speech-multi','speech-realtime'])
    assert.ok(html.includes('setupChoose:'+key))
}
console.log('WebView Continuous controls and streaming model selection passed.')
