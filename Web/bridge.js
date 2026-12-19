'use strict'
const native=window.chrome?.webview, pending=new Map()
let serial=0
function call(op,value='',files){
  if(!native)return preview(op,value,files)
  return new Promise((resolve,reject)=>{
    const id=++serial
    pending.set(id,{resolve,reject})
    try{
      if(files)native.postMessageWithAdditionalObjects({id,op},[...files])
      else native.postMessage({id,op,value})
    }catch(err){pending.delete(id);reject(err)}
  })
}
native?.addEventListener('message',({data:m})=>{
  if(m.kind){onNative(m.kind,m.data);return}
  const p=pending.get(m.id)
  if(!p)return
  pending.delete(m.id)
  if(m.error)p.reject(new Error(m.error))
  else p.resolve(m.data)
})

// 在普通浏览器打开时使用独立的界面演示数据。桌面程序不使用这些值。
const GB=1024**3
const mockVolumes=[{name:'C:',total:476.15*GB,free:174.2*GB,title:'系统盘',system:true},{name:'D:',total:931.5*GB,free:612*GB,title:'资料',system:false}]
function demoSample(at){
  const t=at/1000
  return {at,cpu:Math.max(2,Math.round(23+9*Math.sin(t*.42)+7*Math.sin(t*1.8)+20*Math.max(0,Math.cos(t*.64))**6)),gpu:Math.round(14+11*Math.cos(t*.5)),ram:Math.round(42+1.4*Math.sin(t*.3)),disk:Math.round(15+10*Math.sin(t*.4)),totalRam:32*GB}
}
const webQueue=new Map()
async function preview(op,val,files){
  if(op==='init')return {device:'ORBIT',system:'浏览器预览',drives:mockVolumes,queue:[],layouts:[]}
  if(op==='drives')return mockVolumes
  if(op==='copy'){await navigator.clipboard.writeText(val);return true}
  if(op==='paste')return navigator.clipboard.readText()
  if(op==='pick'){document.querySelector('#webFiles').click();return [...webQueue.values()]}
  if(op==='drop'){
    for(const file of files){
      const id=String(++serial)
      webQueue.set(id,{id,name:file.name,size:file.size})
    }
    return [...webQueue.values()]
  }
  if(op==='remove'||op==='clear'){
    if(op==='clear')webQueue.clear()
    else webQueue.delete(val)
    return [...webQueue.values()]
  }
  throw new Error('此操作需要在 Windows 版 ORBIT 中使用。')
}
