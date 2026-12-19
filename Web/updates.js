'use strict'
const UpdatePanel=(()=>{
  let phase='idle',message='',offer=null,bytes=0,canCancel=false
  const mb=n=>(n/1048576).toFixed(1)+' MB'
  function content(){
    const busy=['checking','fetching','installing'].includes(phase)
    const label=({checking:'正在检查…',fetching:'取消下载',available:'下载更新',installing:'正在更新…',ready:'重启更新'})[phase]||'检查更新'
    const disabled=(!native||busy&&!canCancel)?'disabled':''
    const bar=phase==='fetching'?'<progress max="100" value="'+bytes+'" aria-label="更新下载进度"></progress>':''
    return `<div class="section-title"><h2>软件更新</h2><small>ORBIT　${esc(S.version||'浏览器预览')}　·　Windows x64</small></div>
    <div class="update-info"><div><b>${esc(offer?'新版本 '+offer.version:'稳定版')}</b>
    <small id="updateStatus" aria-live="polite">${esc(message||'手动检查三个发布源，下载后验证签名和文件完整性。')}</small>
    ${offer?'<small>'+esc(offer.notes)+'</small>':''}</div>
    <div class="actions">${phase==='ready'?button('updateFolder','打开目录','files'):''}${button('updateAction',label,'','primary',disabled)}</div></div>${bar}`
  }
  function paintPanel(){const panel=$('#updatePanel');if(panel)panel.innerHTML=content()}
  function progress(data){
    if(phase!=='fetching')return
    bytes=Math.round(100*data.received/data.total)
    message=(data.connections===1?'单连接':'4 路并行')+' · '+data.source+' · '+mb(data.received)+' / '+mb(data.total)
    const status=$('#updateStatus'),bar=$('#updatePanel progress')
    if(status)status.textContent=message
    if(bar)bar.value=bytes
  }
  async function run(){
    if(phase==='fetching'){canCancel=false;paintPanel();await call('updateCancel');return}
    if(['checking','installing'].includes(phase))return
    const last=phase
    try{
      if(last==='ready'){
        phase='installing';message='正在复核更新文件…';paintPanel()
        await call('updateInstall')
      }else if(last==='available'){
        phase='fetching';bytes=0;canCancel=true;message='正在连接下载源…';paintPanel()
        await call('updateDownload')
        phase='ready';message='文件已校验。重启前请保存本次会话的记录。'
      }else{
        phase='checking';message='正在核对三个发布源…';paintPanel()
        const data=await call('updateCheck')
        offer=data.newer?data:null
        phase=offer?'available':'idle'
        message=offer?mb(offer.size)+' · 支持 4 路并行下载':'已是最新版本'
      }
    }catch(e){
      phase=last;message=e.message
    }finally{canCancel=false;paintPanel()}
  }
  return {content,progress,run}
})()
