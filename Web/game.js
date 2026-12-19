'use strict'
// 页面只接收本地原生采样的统计和分段数据。无样本时不显示估算帧率。
const Game=(()=>{
  let data=null,targets=[],known=false,picking=false,selection='',pending=false,error='',mode='ms',hover=null
  let settings={automatic:false,reason:'',history:[]}
  const fmt=(n,digits=1)=>Number.isFinite(n)?n.toFixed(digits):'—'
  const live=()=>!!data?.running
  const tip=()=>error||settings.reason||data?.note||''
  const hint=()=>tip()?`<p class="frame-note ${error?'frame-error':''}" role="status">${ic('info',16)}${esc(tip())}</p>`:''
  function actions(){
    const busy=pending?'disabled':''
    return button('frameOpen','导入 CSV','files','',live()||pending?'disabled':'')+
      (data?.count?button('frameSave','导出逐帧','file','',busy):'')
  }
  let ruleOpen=false
  function automation(){
    const rules=[...prefs.include.map(n=>[n,'识别']),...prefs.exclude.map(n=>[n,'忽略'])]
    return `<div class="auto-game"><div><b>自动识别游戏</b><small>${settings.automatic?'已识别游戏，退出后恢复灵动岛':prefs.autoGame?'进入游戏后自动采集，退出后恢复灵动岛':'只在手动开始时采集帧率'}</small></div>
      ${toggle('frameAuto',prefs.autoGame,'自动识别游戏')}</div>
      ${settings.history?.length&&!live()?`<div class="frame-history"><span>最近记录</span><select id="history" aria-label="切换历史帧记录"><option value="">选择本次运行中的记录</option>${settings.history.map(r=>`<option value="${esc(r.id)}">${esc(r.time)}　${esc(r.target)}　·　${fmt(r.average,0)} FPS　·　1% Low ${fmt(r.low)}</option>`).join('')}</select></div>`:''}
      <details class="game-rules" ${ruleOpen?'open':''}><summary>识别规则${rules.length?' · '+rules.length:''}</summary>
        <small>匹配前台游戏的进程名、窗口类型和常见安装目录。选中上方进程，即可按名称添加例外。</small>
        <div class="rule-actions">${button('frameAllow','记为游戏','plus','',live()||selection?'':'disabled')}${button('frameDeny','忽略此程序','close','',live()||selection?'':'disabled')}</div>
        ${rules.map(([name,type])=>`<div class="game-rule"><span>${type}　${esc(name)}.exe</span>${iconBtn('frameReset','移除规则','close','data-id="'+esc(name)+'"')}</div>`).join('')}
      </details>`
  }
  function controls(){
    const stop=live(),disabled=stop||pending||picking?'disabled':''
    const options=targets.map(t=>`<option value="${esc(t.key)}" ${selection===t.key?'selected':''}>${esc(t.name)}　·　${t.pid}</option>`).join('')
    return `<div class="frame-chooser">
      <span class="frame-icon">${ic('game',23)}</span>
      ${stop?`<b class="frame-playing">${esc(data.target)}</b>`:
      `<select id="frameTarget" aria-label="游戏进程" ${disabled}><option value="">${!native?'请使用 Windows 客户端':picking?'正在读取窗口…':known&&!targets.length?'请先打开游戏，再刷新列表':'选择正在运行的游戏'}</option>${options}</select>
      ${iconBtn('frameTargets','刷新窗口列表','refresh',disabled)}`}
      ${button(stop?'frameStop':'frameStart',stop?'停止采集':'开始采集',stop?'stop':'play',stop?'stop-frame':'primary',pending||(!stop&&(picking||!selection))?'disabled':'')}
      </div><div id="frameHint">${hint()}</div>${automation()}`
  }
  function head(){
    const label=data?.source==='CSV'?'导入记录':live()?data.fresh?'采集中':'等待画面':'已停止'
    return `<div class="section-title frame-title"><span class="live ${live()&&data.fresh?'':'saved'}"><i></i>${label}</span>
      <h2 title="${esc(data.target)}">${esc(data.target)}</h2><small>${esc(data.source)} · ${fmt(data.seconds)} 秒 · ${data.count.toLocaleString()} 个间隔</small></div>`
  }
  function result(){
    if(!data?.count)return `<section class="panel frame-welcome">
      ${empty(live()?'refresh':'game',live()?'等待有效帧':prefs.autoGame?'等待游戏启动':'开始一次游戏测试',live()?'收到连续两次成功提交后开始计算。':prefs.autoGame?'切到游戏即可自动采集。若未识别，可在上方手动选择进程。':'选择进程手动采集，或导入 PresentMon 的逐帧 CSV。')}
      <div class="frame-guide"><div>${ic('performance')}<b>观察流畅度</b><small>保留最近 60 秒的帧率、1% Low 和帧时间。</small></div>
        <div>${ic('island')}<b>在游戏中查看</b><small>开启桌面灵动岛后，进入游戏会显示 FPS。建议使用无边框窗口。</small></div></div></section>`
    const items=[...(live()?[['当前 FPS',fmt(data.current,0),'']]:[]),['平均帧率',fmt(data.average),'FPS'],['1% Low',data.count<100?data.count+'/100':fmt(data.low),data.count<100?'':'FPS'],['P99 帧时间',fmt(data.p99),'ms'],['慢帧',data.stutters,'帧']]
    const chart=mode==='ms'
    return `<section class="panel frame-panel">
      ${head()}
      <div class="frame-stats">${items.map(([label,n,u])=>`<div><small>${label}</small><strong>${n}</strong>${n!=='—'&&u?`<span>${u}</span>`:''}</div>`).join('')}</div>
      <div class="frame-key"><b>${chart?'分段最高帧时间':'分段平均帧率'}</b>
        ${chart?`<small><i></i>慢帧 ≥ ${fmt(data.threshold,2)} ms</small>`:''}
        <div class="frame-modes">${['ms','fps'].map(k=>`<button data-act="frameMode" data-id="${k}" aria-pressed="${mode===k}">${k==='ms'?'帧时间':'FPS'}</button>`).join('')}</div></div>
      <div class="frame-plot">${plot()}<div id="frameCursor" hidden><b></b></div></div>
      <div class="axis frame-axis"><span>0 秒</span><span>${fmt(data.seconds/2)} 秒</span><span>${fmt(data.seconds)} 秒</span></div>
      </section>
      <section class="panel frame-details"><div class="section-title"><h2>慢帧分析</h2><small>${data.spikes.length?'耗时最高的 '+data.spikes.length+' 帧':'未发现超过阈值的帧'}</small></div>
      ${data.spikes.map((s,i)=>`<button class="spike" data-act="frameJump" data-id="${i}" title="在曲线上定位">
      <span>+${fmt(s.second,2)} s</span><strong>${fmt(s.ms,1)} ms</strong><span><b>${esc(s.signal)}</b><small>${esc(s.detail)}</small></span>${ic('upRight',15)}</button>`).join('')}
      <p class="hint">${ic('info',16)}<span>${data.pauses?'已排除 '+data.pauses+' 次超过 2 秒的中断。':''}慢帧阈值取 33.33 ms 和中位帧时间两倍中的较大值。${data.count<100?'1% Low 还需要 '+(100-data.count)+' 个有效间隔。':'1% Low 按最慢 1% 帧的平均耗时折算，边界帧按比例计入。'}${data.source==='CSV'?'':'统计最近 60 秒内游戏进程的提交帧，不含小黄鸭进程的插帧。'}</span></p></section>`
  }
  function plot(){
    const times=mode==='ms',values=times?data.peaks:data.rates
    const max=Math.max(...values,times?data.threshold:1)
    const top=Math.max(10,Math.ceil(max*1.12/10)*10)
    const step=800/values.length
    const y=v=>140-(v/top)*134
    let line='',fill='',last='',points=''
    const finish=()=>{if(last)fill+=' L'+last+' 140Z ';last=''}
    values.forEach((v,i)=>{
      if(!v){finish();return}
      const x=(i+.5)*step,pt=x+' '+y(v)
      line+=(last?'L':'M')+pt
      fill+=(last?'L':'M'+x+' 140 L')+pt
      last=x
      if((times&&v>=data.threshold)||(!times&&data.peaks[i]>=data.threshold)||values.length===1)
        points+=`<path d="M${x} 140 V${y(v)}" stroke="var(--orange)" opacity=".45" stroke-dasharray="3 4" vector-effect="non-scaling-stroke"/><circle cx="${x}" cy="${y(v)}" r="3" fill="var(--orange)"/>`
    })
    finish()
    return `<div class="frame-scale"><small>${top}</small><small>${top/2}</small><small>0</small></div>
      <svg viewBox="0 0 800 145" preserveAspectRatio="none" aria-label="${times?'帧时间':'帧率'}走势" role="img">
      <defs><linearGradient id="frameFill" x2="0" y2="1"><stop stop-color="var(--tone)" stop-opacity=".36"/><stop offset="1" stop-color="var(--tone)" stop-opacity=".04"/></linearGradient></defs>
      ${[6,73,140].map(y=>`<path d="M0 ${y}H800" stroke="var(--grid)" stroke-dasharray="3 4"/>`).join('')}
      ${times?`<path d="M0 ${y(data.threshold)}H800" stroke="var(--orange)" opacity=".82" stroke-dasharray="5 5"/>`:''}
      <path d="${fill}" fill="url(#frameFill)"/><path d="${line}" stroke="var(--accent)" stroke-width="2" vector-effect="non-scaling-stroke" stroke-linejoin="round" fill="none"/>${points}</svg>`
  }
  function cursor(frac,spike=null){
    const el=$('#frameCursor')
    if(!el||!data?.count)return
    hover=frac
    if(frac==null){el.hidden=true;return}
    const n=data.peaks.length,i=Math.min(n-1,Math.max(0,Math.floor(frac*n))),pos=(i+.5)/n
    el.hidden=false;el.style.left=(pos*100)+'%'
    el.classList.toggle('flip',pos>.62)
    el.firstElementChild.textContent=spike?fmt(spike.second,2)+' s　'+fmt(spike.ms,2)+' ms':
      fmt(pos*data.seconds,2)+' s　'+(data.peaks[i]?fmt(data.peaks[i])+' ms · '+fmt(data.rates[i],0)+' FPS':'无记录')
  }
  function attach(){
    const box=$('.frame-plot')
    if(box){
      box.onpointermove=e=>{const r=box.getBoundingClientRect();cursor((e.clientX-r.left)/r.width)}
      box.onpointerleave=()=>cursor(null)
      cursor(hover)
    }
    const select=$('#frameTarget')
    if(select)select.onchange=()=>{
      selection=select.value
      for(const key of ['frameStart','frameAllow','frameDeny'])$('[data-act='+key+']').disabled=!selection
    }
    const details=$('.game-rules')
    if(details)details.ontoggle=()=>{ruleOpen=details.open}
    const history=$('#history')
    if(history)history.onchange=()=>{if(history.value)action('frameHistory',history.value)}
  }
  function paintControls(){
    if(!$('#gameControls'))return
    $('#gameControls').innerHTML=controls()
    $('.game-page .heading .actions').innerHTML=actions()
    attach()
  }
  function paintResult(){
    if(!$('#gameResult'))return
    $('#gameResult').innerHTML=result()
    $('#frameHint').innerHTML=hint()
    attach()
  }
  function update(value){
    const changed=live()!==value.running||!!data?.count!==!!value.count
    if(changed||!value.running)hover=null
    data=value;error=''
    if(changed)paintControls()
    Dock.game(data.running&&(!settings.automatic||data.count)?data:null)
    document.querySelector('nav [data-page=game]')?.classList.toggle('tracking',live())
    paintResult()
  }
  async function list(){
    if(!native||picking||live())return
    picking=true;error='';paintControls()
    try{
      const previous=targets.find(t=>t.key===selection)
      targets=await call('frameTargets');known=true
      selection=targets.find(t=>previous&&t.pid===previous.pid&&t.name===previous.name)?.key||''
    }catch(e){error=e.message}
    finally{picking=false;paintControls()}
  }
  async function action(key,id){
    if(key==='frameTargets'){await list();return}
    if(key==='frameMode'){mode=id;paintResult();return}
    if(key==='frameJump'){
      mode='ms';paintResult()
      const frame=data.spikes[Number(id)]
      if(!frame)return
      cursor((frame.segment+.5)/data.peaks.length,frame)
      $('.frame-plot')?.scrollIntoView({block:'nearest',behavior:Motion.enabled()?'smooth':'auto'})
      return
    }
    if(pending)return
    pending=true;error='';paintControls()
    try{
      const value=key==='frameAuto'?(prefs.autoGame?'off':'on'):
        key==='frameHistory'||key==='frameReset'?id:
        ['frameStart','frameAllow','frameDeny'].includes(key)?(live()?'active':selection):''
      await call(key,value)
    }
    catch(e){error=e.message}
    finally{pending=false;paintControls()}
  }
  function page(){
    return `<div class="page game-page">${pageHead('游戏帧率','统计 DXGI 和 Direct3D 9 的提交帧率。屏幕实际显示帧率可能不同。',actions())}
      <div id="gameControls" class="panel">${controls()}</div><div id="gameResult" class="stack">${result()}</div></div>`
  }
  function mount(){hover=null;attach();if(!live())list()}
  function configure(value){
    if(value)settings=value
    if($('#gameControls')){paintControls();paintResult()}
  }
  return {page,mount,action,update,configure}
})()
