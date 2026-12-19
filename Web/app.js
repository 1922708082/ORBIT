'use strict'
const $=sel=>document.querySelector(sel), $$=sel=>Array.from(document.querySelectorAll(sel))
const titles={home:'总览',performance:'性能中心',game:'游戏帧率',disk:'磁盘空间',files:'文件工坊',workspace:'工作空间',clipboard:'剪贴板',settings:'个性化'}
const metrics={cpu:'CPU',gpu:'GPU',ram:'内存',disk:'磁盘活动'}
const accents={
  iris:['星紫','#a39bff','#5744c7',0],mint:['薄荷','#57ddbc','#00755e',-62],
  rose:['蔷薇','#ff98c4','#ab2768',74],sky:['湖蓝','#73c7ff','#0064ae',-24]
}
const esc=x=>String(x??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]))
const pad=n=>String(n).padStart(2,'0')
const stamp=t=>new Date(t).toLocaleTimeString('zh-CN',{hour12:false})
function size(bytes){
  if(!Number.isFinite(bytes))return '—'
  let n=bytes,i=0
  while(n>=1024&&i<4){i++;n/=1024}
  return n.toFixed(i===0?0:i===4?2:1)+' '+['B','KB','MB','GB','TB'][i]
}
const pct=n=>n==null?'—':Math.round(n)+'%'
const read=(key,fallback)=>{try{return localStorage.getItem('orbit.'+key)||fallback}catch{return fallback}}
const persist=(key,value)=>{try{localStorage.setItem('orbit.'+key,value)}catch{}}
let prefs={autoGame:true,media:true,lyrics:true,online:true,desktop:false,readClock:true,folder:'',offset:0,include:[],exclude:[],closeAction:read('closeAction','ask')}
const S={page:'home',metric:'cpu',samples:[],captures:[],record:null,compare:null,position:null,drives:[],drive:0,scan:null,
  queue:[],image:{format:'jpg',edge:0,quality:88},layouts:[],clips:[],draft:'',floating:false,hotkey:false,task:'',result:null,
  theme:read('theme','dark'),accent:read('accent','iris'),motion:read('motion','on')==='on',compact:read('compact','no')==='yes'}
const fresh=()=>S.samples.at(-1)||{}
const selected=()=>S.captures.find(x=>x.at===S.record)
const baseline=()=>selected()&&S.captures.find(x=>x.at===S.compare&&x.at!==S.record)
const series=()=>S.page==='performance'&&selected()?selected().samples:S.samples
const current=()=>series()[S.position]||series().at(-1)||{}
let toastTimer
function toast(text){
  const el=$('#toast');el.textContent=text;el.hidden=false
  Motion.enter(el,[{opacity:0,translate:'0 20px',scale:'.93'},{opacity:1,translate:'0 0',scale:'1'}],360)
  clearTimeout(toastTimer);toastTimer=setTimeout(()=>el.hidden=true,3200)
}
const button=(name,label,icon,cls='',extra='')=>`<button class="btn ${cls}" data-act="${name}" ${extra}>${icon?ic(icon,17):''}${label}</button>`
const iconBtn=(name,label,icon,extra='')=>`<button class="icon" aria-label="${label}" title="${label}" data-act="${name}" ${extra}>${ic(icon,17)}</button>`
const navItem=k=>`<button data-page="${k}" class="navitem" title="${titles[k]}" aria-label="${titles[k]}"><i></i>${ic(k,20)}<span>${titles[k]}</span></button>`
const toggle=(act,on,label)=>`<button type="button" role="switch" aria-label="${label}" aria-checked="${!!on}" data-act="${act}" class="switch"><i></i></button>`
const empty=(icon,title,note)=>`<div class="empty"><span class="empty-icon ${icon}">${ic(icon,32)}</span><b>${title}</b><small>${note}</small></div>`
const pageHead=(title,note,actions='')=>`<div class="heading"><div><h1>${title}</h1><p>${note}</p></div><div class="actions">${actions}</div></div>`
function theme(){
  const el=document.documentElement
  if(!Object.hasOwn(accents,S.accent))S.accent='iris'
  if(S.theme!=='light')S.theme='dark'
  el.dataset.theme=S.theme;el.dataset.palette=S.accent
  const [name,night,day,hue]=accents[S.accent]
  el.style.setProperty('--tone',S.theme==='dark'?night:day)
  el.style.setProperty('--switch-color',day)
  el.style.setProperty('--sky-hue',hue+'deg')
  const label=$('#colorName')
  if(label)label.textContent=name
  $$('button[data-accent]').forEach(b=>{
    const active=b.dataset.accent===S.accent
    b.setAttribute('aria-pressed',String(active));b.innerHTML=active?ic('check',17):''
  })
  el.classList.toggle('still',!Motion.enabled())
  el.classList.toggle('compact',S.compact)
  $('#theme').innerHTML=ic(S.theme==='dark'?'sun':'moon')
}
function setTime(){
  const now=new Date()
  if($('#clock')){
    $('#clock').textContent=pad(now.getHours())+':'+pad(now.getMinutes())
    $('#date').textContent=now.getFullYear()+'年'+(now.getMonth()+1)+'月'+now.getDate()+'日　星期'+'日一二三四五六'[now.getDay()]
  }
}
function navigate(key){
  if(!Object.hasOwn(titles,key))return
  Dock.setOpen(false);S.page=key;S.position=null;S.record=S.compare=null
  if(key==='home'&&S.metric==='disk')S.metric='cpu'
  $('#pageTitle').textContent=titles[key]
  $$('.navitem').forEach(el=>el.setAttribute('aria-current',el.dataset.page===key?'page':'false'))
  $('#main').scrollTop=0
  paint()
}
function paint(){
  const main=$('#main')
  const render={home,performance:performancePage,game:Game.page,disk:diskPage,files:filePage,workspace:workspacePage,clipboard:clipPage,settings:settingsPage}[S.page]
  const pos=main.scrollTop
  main.innerHTML=render()
  updateQueueBadge()
  main.scrollTop=pos
  setTime()
  updateMetrics()
  if(S.page==='settings')updateSong(Dock.state)
  Motion.page()
  if(S.page==='game')Game.mount()
  if($('#chart')){
    const chart=$('#chart')
    chart.onpointermove=e=>inspect(e,chart)
    chart.onpointerleave=()=>{$('#graph-tip').hidden=true;chart.classList.remove('inspecting')}
    if(selected())chart.onclick=e=>{
      setPosition(nearest(e,chart))
      $('#graph-tip').hidden=true
    }
  }
}
const quickItems=[['files','文件工坊','图片转换与打包'],['workspace','工作空间','保存窗口布局'],['clipboard','剪贴板','收集常用文本'],['performance','性能快照','记录最近 60 秒']]
function home(){
  return `<div class="dashboard">
    <section class="hero">
      <div class="sky" aria-hidden="true"><div class="panorama"><img src="orbit-night.png" alt=""><img src="orbit-day.png" alt=""></div><div class="flare"></div></div><div class="starlight" aria-hidden="true"><i></i><i></i><i></i><i></i><i></i><i></i></div>
      <div class="clock-group"><time id="clock"></time><div id="date"></div></div>
      <div class="hero-tools"><div class="glass-pill">${ic('island',19)}<span>桌面灵动岛</span>${toggle('float',S.floating,'桌面灵动岛')}</div>
      <button class="glass-pill focus-quick" data-act="timer">${ic('timer',17)}<span id="focusLabel">计时器</span></button></div>
    </section>
    <div class="summary">
      ${chartPanel(false)}
      <section class="panel space">
        <div class="section-title"><span class="panel-symbol">${ic('disk',18)}</span><h2>磁盘空间</h2>${iconBtn('goDisk','查看磁盘空间','upRight')}</div>
        <div class="diskbox" id="diskbox">${driveRing()}</div>
      </section>
    </div>
    <section class="quick"><div class="section-title"><h2>快捷工具</h2></div>
      <div class="tiles">${quickItems.map(([page,label,sub])=>`<button class="tile" ${page==='performance'?'data-act="capture"':'data-page="'+page+'"'}>${tile(page)}<span><b>${label}</b><small>${sub}</small></span>${ic('right',15)}</button>`).join('')}</div>
    </section></div>`
}
function driveRing(){
  const d=S.drives[S.drive]
  if(!d)return empty('disk','暂无固定磁盘','请在磁盘空间中重新读取。')
  const used=d.total-d.free,percent=used/d.total*100
  return `<div class="dial" style="--fill:${percent.toFixed(3)}%;--angle:${percent*3.6-34}deg"><div><strong>${Math.round(percent)}<span>%</span></strong><small>已使用</small></div></div>
    <div class="disk-meta">
    <button class="drive-name" data-act="goDisk" title="查看磁盘详情">${ic('disk',17)} ${d.system?'系统盘':'本地磁盘'} (${esc(d.name)})</button>
    <div class="legend"><small><i></i>可用</small><b>${size(d.free)}</b></div>
    <div class="legend used"><small><i></i>总容量</small><b>${size(d.total)}</b></div>
    </div>`
}
function chartPanel(expanded){
  const keys=expanded?['cpu','gpu','ram','disk']:['cpu','gpu','ram']
  return `<section class="panel performance ${expanded?'large':''}">
    <div class="section-title"><span class="panel-symbol">${ic('performance',19)}</span><h2>${expanded?(selected()?'快照回放':'实时监测'):'系统性能'}</h2>
      <span class="live ${selected()?'saved':''}"><i></i>${selected()?'已保存':native?'实时':'演示'}</span>
      ${expanded?'<small id="recordTime"></small>':iconBtn('goPerf','打开性能中心','upRight')}</div>
    <div class="metrics">${keys.map(k=>`<button class="metric ${k}" data-metric="${k}" aria-pressed="${S.metric===k}"><small><i></i>${metrics[k]}</small><b data-stat="${k}">—</b></button>`).join('')}</div>
    <div class="chart" id="chart"><svg id="graph" width="100%" height="100%" role="img" aria-label="性能曲线"></svg><i class="hairline"></i><span id="graph-tip" hidden></span></div>
    <div class="axis"><span id="from"></span><span id="to"></span></div>
    ${expanded&&selected()?'<div class="play-controls"><input id="scrub" type="range" min="0" aria-label="逐秒回放" max="'+(series().length-1)+'" value="'+(S.position??series().length-1)+'">'+button('peak','定位峰值','performance','flat')+'</div>':''}
  </section>`
}
const lineColors={cpu:'var(--blue)',gpu:'var(--purple)',ram:'var(--green)',disk:'var(--orange)'}
function draw(){
  const graph=$('#graph')
  if(!graph)return
  const w=graph.clientWidth,h=graph.clientHeight
  if(w<5||h<10)return
  const list=series(),key=S.metric,col=lineColors[key],valid=list.filter(x=>x[key]!=null)
  const ms=list.length?list.at(-1).at-list[0].at:0
  const scale=Math.max(ms,1000), x=p=>5+(w-10)*(p.at-list[0].at)/scale, y=p=>5+(h-11)*(1-p[key]/100)
  let d=`<defs><linearGradient id="glow" x1="0" y1="0" x2="0" y2="1"><stop stop-color="${col}" stop-opacity=".34"/><stop offset="1" stop-color="${col}" stop-opacity=".015"/></linearGradient></defs>`
  for(let i=0;i<=4;i++)d+=`<path d="M0 ${5+(h-11)*i/4}h${w}" stroke="var(--grid)" stroke-dasharray="3 5"/>`
  if(valid.length){
    let previous=null,path='',start=0
    const finish=()=>{
      if(!previous)return
      d+=`<path d="${path}L${x(previous)} ${h}H${start}Z" fill="url(#glow)"/><path d="${path}" stroke="${col}" stroke-width="2.15" fill="none" stroke-linejoin="round" stroke-linecap="round"/>`
    }
    for(const p of list){
      if(p[key]==null){finish();previous=null;continue}
      if(!previous){start=x(p);path='M'+start+' '+y(p)}
      else{
        const a=x(previous),b=x(p),f=(b-a)*.38
        path+=`C${a+f} ${y(previous)} ${b-f} ${y(p)} ${b} ${y(p)}`
      }
      previous=p
    }
    finish()
    const here=current()
    if(here[key]!=null){
      if(selected())d+=`<path d="M${x(here)} 0V${h}" stroke="${col}" stroke-dasharray="3 4"/>`
      d+=`<circle cx="${x(here)}" cy="${y(here)}" r="6" fill="${col}" opacity=".17"/><circle cx="${x(here)}" cy="${y(here)}" r="3.5" fill="${col}" stroke="var(--panel)" stroke-width="1.5"/>`
    }
  }else{
    d+=`<text x="50%" y="54%" fill="var(--sub)" text-anchor="middle" font-size="12">${list.length>3?'此设备没有提供该指标':'正在读取性能计数器…'}</text>`
  }
  const reference=baseline()
  const avg=reference?mean(reference,key):null
  if(avg!=null){
    const level=y({[key]:avg})
    d+=`<path class="average-line" d="M0 ${level}h${w}" stroke="var(--sub)" opacity=".9" stroke-width="1.4" stroke-dasharray="5 5"/>`
  }
  graph.innerHTML=d
  Motion.chart()
  graph.setAttribute('aria-label',metrics[key]+' 使用率，纵轴 0 到 100%')
  $('#from').textContent=list.length?(selected()?stamp(list[0].at):Math.round(ms/1000)+' 秒前'):''
  $('#to').textContent=selected()?stamp(list.at(-1).at):'现在'
}
function nearest(e,el){
  const list=series(),start=list[0].at,end=list.at(-1).at
  const box=el.getBoundingClientRect(),spot=Math.max(0,Math.min(1,(e.clientX-box.left-5)/(box.width-10)))
  const at=start+spot*(end-start)
  return list.reduce((i,p,j)=>Math.abs(p.at-at)<Math.abs(list[i].at-at)?j:i,0)
}
function setPosition(index){
  S.position=index
  $('#scrub').value=index
  updateMetrics()
}
function inspect(e,el){
  const list=series()
  if(!list.length)return
  const box=el.getBoundingClientRect()
  const p=list[nearest(e,el)],tip=$('#graph-tip')
  el.classList.add('inspecting')
  el.style.setProperty('--cx',Math.max(4,Math.min(box.width-4,e.clientX-box.left))+'px')
  tip.hidden=false;tip.style.left=Math.max(60,Math.min(box.width-60,e.clientX-box.left))+'px'
  tip.textContent=stamp(p.at)+'  ·  '+pct(p[S.metric])
}
function updateMetrics(){
  Dock.readouts()
  $$('[data-stat]').forEach(el=>{
    const value=pct(current()[el.dataset.stat])
    if(el.textContent===value)return
    if(el.textContent!=='—'&&!selected())Motion.enter(el,[{opacity:.68,translate:'0 2px'},{opacity:1,translate:'0 0'}],235)
    el.textContent=value
  })
  if($('#recordTime'))$('#recordTime').textContent=current().at?stamp(current().at):''
  if($('#scrub'))$('#scrub').setAttribute('aria-valuetext',stamp(current().at)+'，'+metrics[S.metric]+' '+pct(current()[S.metric]))
  if($('#detail'))$('#detail').innerHTML=performanceDetails()
  draw()
}
function performanceDetails(){
  const values=series().map(p=>p[S.metric]).filter(n=>n!=null)
  const stats=[['当前读数',pct(current()[S.metric])],['区间平均',values.length?pct(values.reduce((a,b)=>a+b)/values.length):'—'],['区间峰值',values.length?pct(Math.max(...values)):'—']]
  return stats.map(([name,value])=>`<div><small>${name}</small><b>${value}</b></div>`).join('')
}
function mean(snapshot,key){
  const values=snapshot.samples.map(p=>p[key]).filter(Number.isFinite)
  return values.length?values.reduce((n,x)=>n+x,0)/values.length:null
}
const decimal=x=>x==null?'—':x.toFixed(1)+'%'
const snapshotPayload=()=>JSON.stringify([selected(),baseline()].filter(Boolean))
function compareTable(){
  const other=baseline()
  if(!other)return ''
  return `<div class="compare-block">
    <div class="compare-line"><small>区间平均</small><small>当前</small><small>基准</small><small>变化（百分点）</small></div>
    ${Object.keys(metrics).map(k=>{
      const a=mean(selected(),k),b=mean(other,k)
      const change=a==null||b==null?null:Math.round((a-b)*10)/10
      return `<div class="compare-line"><span><i style="background:${lineColors[k]}"></i>${metrics[k]}</span><b>${decimal(a)}</b><span>${decimal(b)}</span>
        <b class="${change>0?'increase':change<0?'decrease':''}">${change==null?'—':(change>0?'+':'')+change.toFixed(1)}</b></div>`
    }).join('')}
    <small>虚线表示基准快照的平均值。缺失读数不计入平均值。</small>
  </div>`
}
function compareTools(){
  if(!selected())return ''
  const others=S.captures.filter(s=>s.at!==S.record)
  return `<div class="snapshot-tools">
    ${button('live','返回实时监测','back','wide')}
    ${others.length?`<label>对比基准<select id="compare"><option value="">不对比</option>${others.map(s=>`<option value="${s.at}" ${S.compare===s.at?'selected':''}>${stamp(s.at)} · ${s.samples.length} 点</option>`).join('')}</select></label>`:'<small>再保存一份快照，即可对比。</small>'}
    ${button('report',baseline()?'导出两组 CSV':'导出 CSV','file','flat')}
  </div>`
}
function performancePage(){
  return `<div class="page">${pageHead('性能记录','每秒采样一次，保留最近 60 秒的系统负载。',button('capture','保存快照　F8','camera','primary'))}
    <div class="cols">
      <div class="stack">
        ${chartPanel(true)}
        <section class="panel"><div id="detail" class="p-stats"></div>
          ${compareTable()}
          <p class="hint" ${baseline()?'hidden':''}>${ic('info',16)}<span>${{cpu:'CPU 反映处理器整体占用。负载变化本身无法确认卡顿原因。',ram:'物理内存总量 '+size(fresh().totalRam)+'，读数为已用内存占比。',gpu:'GPU 显示最忙引擎的负载。部分驱动不提供此项读数。',disk:'磁盘活动反映所有物理磁盘的总体繁忙时间。'}[S.metric]}</span></p>
        </section>
      </div>
      <section class="panel snapshots"><div class="section-title"><h2>本次运行的快照</h2><small>${S.captures.length} / 20</small></div>
        ${compareTools()}
        ${S.captures.length?S.captures.map(s=>`<div class="listrow ${s.at===S.record?'selected':''}"><button class="snap" data-snap="${s.at}">${ic('clock')}<span><b>${stamp(s.at)}</b><small>${s.samples.length} 个采样点</small></span></button>${iconBtn('delSnap','移除快照','close','data-id="'+s.at+'"')}</div>`).join(''):empty('camera','暂无快照','按 F8 保存一段曲线。')}
      </section>
    </div></div>`
}
function scanDiff(sc){
  const d=sc.delta
  if(!d)return `<p class="hint">${ic('info',16)}${sc.skipped||sc.limited?'统计范围不完整，本次不比较变化。':sc.same?'上次统计不完整，再次分析可进行比较。':'再次分析同一文件夹可以查看占用变化。'}</p>`
  const change=n=>`<b class="${n>0?'increase':n<0?'decrease':''}">${n>0?'+':n<0?'−':''}${size(Math.abs(n))}</b>`
  return `<div class="diff-block">
    <div class="diff-title"><span>与 ${stamp(d.at)} 相比</span>${change(d.size)}<small>${d.files>0?'+':''}${d.files} 个文件</small></div>
    ${d.changes.map(row=>`<div class="diff-item"><span>${esc(row.name||'本层文件')}</span>${change(row.difference)}</div>`).join('')}
  </div>`
}
function diskPage(){
  const sc=S.scan,busy=['scan','rescan'].includes(S.task)
  return `<div class="page">${pageHead('本地磁盘','按卷查看空间，选择文件夹后统计文件大小。',iconBtn('refresh','刷新磁盘','refresh')+button(busy?'cancel':'scan',busy?'取消统计':'分析文件夹',busy?'close':'files','primary'))}
    <div class="volumes">${S.drives.map((d,i)=>`<button class="panel volume" data-volume="${i}" aria-pressed="${S.drive===i}"><b>${ic('disk')}${esc(d.title|| (d.system?'系统盘':'本地磁盘'))} (${esc(d.name)})</b><div class="track"><i style="width:${(1-d.free/d.total)*100}%"></i></div><small>${size(d.free)} 可用，共 ${size(d.total)}</small>${S.drive===i?'<span class="badge">首页显示</span>':''}</button>`).join('')}</div>
    <section class="panel"><div class="section-title"><h2>文件夹分析</h2>${busy?'<span id="jobStatus"></span>':sc?button('rescan','再次分析','refresh','flat'):''}<small>只读</small></div>
    ${busy?empty('refresh','正在统计所选文件夹','可以切换到其他页面。'):!sc?empty('files','选择一个文件夹开始','按一级目录汇总，不跟随链接或删除任何文件。'):`<div class="scanpath">${esc(sc.folder)}</div>
      <p>已统计 ${sc.files} 个文件，合计 ${size(sc.size)}，跳过 ${sc.skipped} 项。${sc.limited?'已达到 25 万项上限，当前为部分结果。':''}</p>
      ${scanDiff(sc)}
      ${sc.rows.map(r=>`<div class="scanrow"><span>${esc(r.name||'本层文件')}</span><div class="track"><i style="width:${r.size/(sc.size||1)*100}%"></i></div><b>${size(r.size)}</b></div>`).join('')}`}
    </section></div>`
}
function fileMark(name){
  const ext=/\.([A-Za-z0-9]{1,5})$/.exec(name)?.[1].toUpperCase()
  const color=({ZIP:'orange',RAR:'orange','7Z':'orange',JPG:'green',PNG:'green',SVG:'purple',MP4:'purple',MOV:'purple',PDF:'orange',TXT:'green'})[ext]||'blue'
  return `<span class="type-icon" style="--ink:var(--${color})">${ext||ic('file',17)}</span>`
}
function imageTools(){
  const count=S.queue.filter(f=>/\.(?:png|jpe?g|bmp)$/i.test(f.name)).length
  const {format,edge,quality}=S.image
  const busy=!!S.task
  const disabled=busy?'disabled':''
  return `<section class="panel image-tools">
    <div class="section-title">${ic('picture',20)}<h2>批量转换图片</h2><small>${count} 张可选</small></div>
    <div class="image-options">
      <label>输出格式<select id="outputFormat" ${disabled}><option value="jpg" ${format==='jpg'?'selected':''}>JPG</option><option value="png" ${format==='png'?'selected':''}>PNG</option></select></label>
      <label>最长边<select id="outputEdge" ${disabled}>${[0,1280,1920,2560,3840].map(n=>`<option value="${n}" ${edge===n?'selected':''}>${n?n+' px':'原尺寸'}</option>`).join('')}</select></label>
      ${format==='jpg'?`<label class="quality">质量 <b id="quality">${quality}%</b><input id="outputQuality" type="range" min="40" max="100" step="1" value="${quality}" ${disabled}></label>`:''}
      ${button('image','转换并另存','right',count?'primary':'',!count||busy?'disabled':'')}
    </div>
    <small>读取 JPG、PNG、BMP 静态图片，按比例缩小。${format==='jpg'?'透明区域转为白底。':'保留透明通道。'}其他文件会跳过。</small>
  </section>`
}
function fileResult(){
  const r=S.result
  if(!r)return ''
  if(!r.errors)return `<div class="success">${ic('check')} 已生成 ${esc(r.name)}　${size(r.size)}</div>`
  return `<div class="batch-result">
    <div class="success">${ic(r.count?'check':'info')}${r.canceled?'已停止 · ':''}已生成 ${r.count} 张图片 · ${size(r.size)}${r.ignored?' · 跳过 '+r.ignored+' 个其他文件':''}</div>
    ${r.folder?`<p>${esc(r.folder)}</p>`:''}
    ${r.errors.length?`<details><summary>${r.errors.length} 张未转换，查看原因</summary>${r.errors.map(e=>`<p>${esc(e)}</p>`).join('')}</details>`:''}
  </div>`
}
function filePage(){
  const busy=S.task==='zip'||S.task==='image'
  const cancel=S.task==='image'?'停止转换':'取消压缩'
  return `<div class="page">${pageHead('文件中转区','文件留在原位置，移出列表不会删除原件。',button('add','添加文件','plus','',S.task?'disabled':'')+button(busy?'cancel':'zip',busy?cancel:'打包为 ZIP',busy?'close':'zip','primary',!busy&&(!S.queue.length||S.task)?'disabled':''))}
    <button class="droparea ${S.queue.length?'has-files':''}" data-act="add" ${S.task?'disabled':''}><span class="paper-stack" aria-hidden="true"><i></i><i></i>${tile('files')}${ic('plus',17)}</span><b>拖放文件到这里，或点击选择</b><small>最多 500 个文件</small></button>
    ${busy?`<div class="success">${S.task==='image'?'正在转换图片':'正在打包'} <b id="jobStatus"></b>${S.task==='image'?'<small>停止后保留已完成的副本</small>':''}</div>`:fileResult()}
    ${imageTools()}
    <section class="panel">
      <div class="section-title"><h2>已添加 ${S.queue.length} 项</h2><small>${size(S.queue.reduce((sum,v)=>sum+v.size,0))}</small>${S.queue.length&&!busy?button('clear','清空列表','','flat'):''}</div>
      ${S.queue.map(f=>`<div class="listrow">${fileMark(f.name)}<b>${esc(f.name)}</b><small>${size(f.size)}</small>${busy?'':iconBtn('remove','移出列表','close','data-id="'+esc(f.id)+'"')}</div>`).join('')}
    </section></div>`
}
function layoutPreview(preview){
  if(!preview)return ''
  const {width,height,rects}=preview
  const r=Math.max(width,height)*.014
  return `<svg viewBox="0 0 ${width} ${height}" class="layout-map" role="img" aria-label="保存的窗口位置示意图">
    ${rects.map(([x,y,w,h],i)=>`<rect style="--index:${Math.min(i,7)}" x="${x}" y="${y}" width="${Math.max(w,0)}" height="${Math.max(h,0)}" rx="${r}" vector-effect="non-scaling-stroke"/>`).join('')}
  </svg>`
}
function workspacePage(){
  return `<div class="page">${pageHead('窗口布局','记录当前可见窗口的位置与大小。本次运行内可恢复仍打开的窗口。',button('saveLayout','保存当前布局','plus','primary'))}
    ${S.layouts.length?S.layouts.map((l,i)=>`<section class="panel layout">
      <div class="section-title"><h2>${stamp(l.at)} 的布局</h2><small>${l.count} 个窗口</small>${iconBtn('forgetLayout','移除这份布局','close','data-id="'+l.id+'"')}</div>
      <div class="layout-row">${layoutPreview(l.preview)}<div class="apps">${l.apps.map(name=>`<span>${ic('screen',16)}${esc(name)}</span>`).join('')}</div>
      ${button('restoreLayout','恢复位置','back','','data-id="'+l.id+'"')}</div></section>`).join(''):`<section class="panel">${empty('workspace','还没有保存过布局','打开需要的应用，再点「保存当前布局」。')}</section>`}
    <p class="hint">${ic('info',16)} 只保存进程身份和窗口位置，不截屏，不重新启动已关闭的应用。</p>
  </div>`
}
function clipPage(){
  return `<div class="page">${pageHead('文本收藏','只保留你主动添加的内容，退出 ORBIT 后清空。')}
    <section class="panel composer"><textarea id="draft" placeholder="输入或粘贴要收藏的文字…" aria-label="待收藏文本" maxlength="100000">${esc(S.draft)}</textarea>
      <div class="actions"><small id="chars">${S.draft.length.toLocaleString()} 字符</small>${button('paste','从剪贴板粘贴','clipboard')}${button('collect','添加到收藏','plus','primary')}</div>
    </section>
    <section class="panel"><div class="section-title"><h2>本次收藏</h2><small>${S.clips.length} / 50</small></div>
      ${S.clips.length?S.clips.map((v,i)=>`<div class="listrow snippet"><div><pre>${esc(v.text)}</pre><small>${stamp(v.at)}</small></div>${iconBtn('copy','复制到剪贴板','copy','data-i="'+i+'"')}${iconBtn('discard','移除收藏','close','data-i="'+i+'"')}</div>`).join(''):empty('clipboard','还没有收藏文本','不在后台监听剪贴板。')}
    </section></div>`
}
function showLyrics(){
  if(S.page!=='settings')navigate('settings')
  $('#musicOptions')?.scrollIntoView({block:'start',behavior:Motion.enabled()?'smooth':'auto'})
}
function updateSong(data){
  const t=data.track,label=$('#nowSong')
  if(!label)return
  label.textContent=!data.mediaOn?'自动识别已关闭':!t?'等待播放器开始播放':(t.player?t.player+' · ':'')+(t.playing?'正在播放　':'已暂停　')+t.title+(t.artist?' · '+t.artist:'')
  $('#lyricStatus').textContent=data.lyricStatus||(!prefs.lyrics?'同步歌词已关闭':'优先读取同名 LRC 文件')
  $('[data-act="lyricOpen"]').disabled=!t
  $('[data-act="lyricRetry"]').disabled=!t||!prefs.lyrics
}
function settingsPage(){
  const row=(name,note,ctrl)=>`<div class="setting"><span class="setting-icon">${ic(({'深色模式':'moon','强调色':'spark','动态效果':'performance','关闭主窗口时':'close','桌面灵动岛':'island','Windows 计时器':'timer','自动识别音乐':'music','同步歌词':'spark','联网匹配歌词':'cloud','本地歌词目录':'files','歌词校准':'clock','全局快捷键 F8':'camera'})[name])}</span><div><b>${name}</b><small>${note}</small></div>${ctrl}</div>`
  return `<div class="page">${pageHead('外观与交互','选择适合你的配色和桌面行为。')}
    <section class="panel">
      ${row('深色模式','关闭后切换到浅色外观。',toggle('theme',S.theme==='dark','深色模式'))}
      ${row('强调色','应用到主图、导航、开关和主要操作。','<div class="swatches"><span id="colorName">'+accents[S.accent][0]+'</span>'+Object.entries(accents).map(([key,[name,dark,light]])=>`<button aria-label="${name}" title="${name}" style="--night:${dark};--day:${light}" data-accent="${key}" aria-pressed="${key===S.accent}">${key===S.accent?ic('check',17):''}</button>`).join('')+'</div>')}
      ${row('动态效果','页面过渡、弹性伸缩、图表和星光。跟随系统的减少动画设置。',toggle('motion',S.motion,'动态效果'))}
    </section>
    <section class="panel">
      ${row('桌面灵动岛','关闭时只在主窗口显示。切到后台或缩到托盘不会自动开启悬浮。',toggle('float',prefs.desktop,'桌面灵动岛'))}
      ${row('关闭主窗口时','点击右上角 × 或按 Alt+F4 时执行。',`<select id="closeAction" aria-label="关闭主窗口时">${Object.entries({ask:'每次询问',tray:'最小化到托盘',exit:'退出应用'}).map(([id,name])=>`<option value="${id}" ${prefs.closeAction===id?'selected':''}>${name}</option>`).join('')}</select>`)}
      ${row('Windows 计时器','打开系统时钟的计时器页，运行中的倒计时会自动上岛。',toggle('readClock',prefs.readClock,'Windows 计时器'))}
      ${row('全局快捷键 F8','开启后，在其他应用里也能保存性能快照。退出后释放按键。',toggle('key',S.hotkey,'全局快捷键 F8'))}
    </section>
    <section class="panel" id="musicOptions">
      <div class="section-title"><h2>音乐与歌词</h2></div>
      <div class="music-status"><div><b id="nowSong"></b><small id="lyricStatus"></small></div><div class="actions">${iconBtn('lyricRetry','重新匹配歌词','refresh')}${button('lyricOpen','导入 LRC','file')}</div></div>
      ${row('自动识别音乐','读取 Windows 媒体会话，暂停后保留播放键。部分播放器需开启系统媒体控制。',toggle('mediaOn',prefs.media,'自动识别音乐'))}
      ${row('同步歌词','收起时显示当前句，展开后还能预览下一句。',toggle('lyricsOn',prefs.lyrics,'同步歌词'))}
      ${row('联网匹配歌词','优先本地歌词。需要时向 QQ 音乐、网易云、酷狗或 LRCLIB 查询歌名和歌手，酷狗还会接收时长。',toggle('onlineLyrics',prefs.online,'联网匹配歌词'))}
      ${row('本地歌词目录',esc(prefs.folder||'系统「音乐」目录及其 Lyrics 子目录')+'。支持「歌手 - 歌名.lrc」或「歌名.lrc」。','<div class="actions">'+(prefs.folder?iconBtn('lyricReset','恢复默认目录','back'):'')+button('lyricFolder','选择目录','files')+'</div>')}
      ${row('歌词校准','正值提前，负值延后。每次调整 0.2 秒。',`<div class="offset">${iconBtn('offset','延后 0.2 秒','min','data-id="-200"')}<button title="重置校准" data-act="offset" data-id="0">${prefs.offset>0?'+':''}${(prefs.offset/1000).toFixed(1)} s</button>${iconBtn('offset','提前 0.2 秒','plus','data-id="200"')}</div>`)}
    </section>
    <section id="updatePanel" class="panel">${UpdatePanel.content()}</section>
    <button class="license-link" data-act="license" ${native?'':'disabled'}>GPL-3.0　·　软件许可与第三方声明</button>
  </div>`
}
function capture(open){
  if(S.samples.length<2){if(native)call('snapAck','0').catch(report);else toast('请等待下一次采样。');return}
  const record={at:Date.now(),samples:[...S.samples]}
  S.captures.unshift(record);S.captures.length=Math.min(S.captures.length,20)
  if(open||S.page==='performance'){
    S.record=record.at;S.compare=null;S.position=null;S.page='performance'
    $('#pageTitle').textContent=titles.performance
    $$('.navitem').forEach(el=>el.setAttribute('aria-current',el.dataset.page==='performance'?'page':'false'))
    $('#main').scrollTop=0;paint()
  }
  if(native)call('snapAck',String(record.samples.length)).catch(report)
  else Dock.notify({icon:'check',title:'性能快照已保存',detail:record.samples.length+' 个采样点 · 可在性能中心回放'})
}
function addSample(s){
  if(!s||s.at<=(S.samples.at(-1)?.at||0))return
  S.samples.push(s)
  S.samples=S.samples.filter(x=>s.at-x.at<=60000).slice(-61)
  updateMetrics()
}
function onNative(kind,data){
  switch(kind){
    case 'confirmClose':confirmClose();break
    case 'updateProgress':UpdatePanel.progress(data);break
    case 'prefs':
      prefs=data;Game.configure()
      if(S.page==='settings'){const top=$('#main').scrollTop;paint();$('#main').scrollTop=top}
      break
    case 'gameSettings':Game.configure(data);break
    case 'showLyrics':showLyrics();break
    case 'frames':Game.update(data);break
    case 'activity':Dock.activity(data);break
    case 'feedback':Dock.notify(data);break
    case 'islandQueue':S.queue=data;S.result=null;if(S.page==='files')paint();else updateQueueBadge();break
    case 'sample':addSample(data);break
    case 'drives':{
      const was=S.drives[S.drive];S.drives=data;if(S.drive>=data.length)S.drive=0
      const disk=S.drives[S.drive]
      if($('#diskbox')&&(was?.name!==disk?.name||was?.total!==disk?.total||size(was?.free)!==size(disk?.free)))$('#diskbox').innerHTML=driveRing()
      break
    }
    case 'maximized':$('#max').innerHTML=ic(data?'restore':'max',16);break
    case 'notice':toast(data);break
    case 'floating':S.floating=!!data;Dock.setFloating(S.floating);$$('[data-act="float"]').forEach(btn=>btn.setAttribute('aria-checked',String(S.page==='settings'?prefs.desktop:data)));break
    case 'page':navigate(data);break
    case 'capture':capture(false);break
    case 'queue':S.queue=data;S.result=null;navigate('files');break
  }
}
async function job(op){
  if(S.task){toast('请先完成正在进行的任务。');return}
  S.task=op
  if(op==='zip'||op==='image')S.result=null
  paint()
  try{
    const result=await call(op,op==='image'?JSON.stringify(S.image):'')
    if(result){
      if(op==='scan'||op==='rescan')S.scan=result
      else S.result=result
    }
  }finally{S.task='';if(['files','disk'].includes(S.page))paint()}
}
function updateQueueBadge(){
  const files=$('nav [data-page="files"]')
  if(S.queue.length)files.dataset.count=S.queue.length
  else delete files.dataset.count
  const tile=$('.tiles [data-page="files"] small')
  if(tile)tile.textContent=S.queue.length?'已添加 '+S.queue.length+' 项':'打包与压缩'
}
async function action(el){
  const a=el.dataset.act,id=el.dataset.id
  if(a?.startsWith('frame')){await Game.action(a,id);return}
  if(el.dataset.isle){await Dock.act(el.dataset.isle);return}
  if(el.dataset.page){navigate(el.dataset.page);return}
  if(el.dataset.metric){
    S.metric=el.dataset.metric
    $$('[data-metric]').forEach(t=>t.setAttribute('aria-pressed',String(t===el)))
    updateMetrics();return
  }
  if(el.dataset.volume){S.drive=Number(el.dataset.volume);paint();return}
  if(el.dataset.accent){S.accent=el.dataset.accent;persist('accent',S.accent);theme();return}
  if(el.dataset.snap){S.record=Number(el.dataset.snap);if(S.record===S.compare)S.compare=null;S.position=null;paint();return}
  switch(a){
    case 'min':case 'max':await call(a);break
    case 'updateAction':await UpdatePanel.run();break
    case 'updateFolder':await call(a);break
    case 'license':$('#licenses pre').textContent=await call('license');$('#licenses').showModal();break
    case 'close':
      if(native)await call('requestClose')
      else if(prefs.closeAction==='ask')confirmClose()
      else previewClose(prefs.closeAction)
      break
    case 'cancelClose':$('#closePicker').close();break
    case 'tray':case 'quit':{
      const remember=$('#rememberClose').checked
      $('#closePicker').close()
      if(native)await call(a==='quit'?'close':'tray',remember?'remember':'')
      else previewClose(a==='quit'?'exit':'tray',remember)
      break
    }
    case 'goDisk':navigate('disk');break
    case 'goPerf':navigate('performance');break
    case 'island':Dock.setOpen(true);break
    case 'timer':
      if(!Dock.state.focus&&!Dock.state.clock){$('#timerPicker').showModal();$('#timerMinutes').select()}
      else if($('#dock').hidden)await call('desktopTimer')
      else Dock.setOpen(true,'timer')
      break
    case 'dismissTimer':$('#timerPicker').close();break
    case 'preset':$('#timerMinutes').value=id;$('#timerMinutes').focus();break
    case 'mediaOn':case 'lyricsOn':case 'onlineLyrics':case 'readClock':
      await call(a,el.getAttribute('aria-checked')==='true'?'off':'on');break
    case 'lyricFolder':case 'lyricReset':case 'lyricRetry':case 'lyricOpen':await call(a);break
    case 'offset':await call('lyricOffset',String(+id?prefs.offset+Number(id):0));break
    case 'float':
      if(el.disabled)return
      el.disabled=true
      try{await call('float',el.getAttribute('aria-checked')==='true'?'off':'on')}
      finally{el.disabled=false}
      break
    case 'key':S.hotkey=await call('key',S.hotkey?'off':'on');paint();break
    case 'collapse':S.compact=!S.compact;persist('compact',S.compact?'yes':'no');theme();break
    case 'motion':S.motion=!S.motion;persist('motion',S.motion?'on':'off');Motion.configure();el.setAttribute('aria-checked',String(S.motion));break
    case 'theme':Motion.toggleTheme(el,()=>{
      S.theme=S.theme==='dark'?'light':'dark';persist('theme',S.theme);theme()
      document.querySelector('.setting [data-act="theme"]')?.setAttribute('aria-checked',String(S.theme==='dark'))
    });break
    case 'capture':Dock.setOpen(false);capture(true);break
    case 'peak':{
      const list=series()
      let index=-1
      list.forEach((s,i)=>{if(s[S.metric]!=null&&(index<0||s[S.metric]>list[index][S.metric]))index=i})
      if(index<0)toast('当前指标没有可用读数。')
      else setPosition(index)
      break
    }
    case 'report':
      if(selected())await call('report',snapshotPayload())
      break
    case 'live':S.position=null;S.record=S.compare=null;paint();break
    case 'delSnap':
      S.captures=S.captures.filter(s=>s.at!==Number(id))
      if(S.record===Number(id)){S.record=S.compare=null;S.position=null}
      if(S.compare===Number(id))S.compare=null
      paint();break
    case 'refresh':onNative('drives',await call('drives'));paint();toast('磁盘空间已更新。');break
    case 'scan':case 'rescan':case 'zip':case 'image':await job(a);break
    case 'cancel':await call('cancel');break
    case 'add':Dock.setOpen(false);onNative('queue',await call('pick'));break
    case 'remove':case 'clear':S.queue=await call(a,id);S.result=null;paint();break
    case 'saveLayout':S.layouts=await call('captureLayout');paint();break
    case 'forgetLayout':S.layouts=await call(a,id);paint();break
    case 'restoreLayout':{
      const {count,total}=await call(a,id)
      toast('已请求恢复 '+count+' / '+total+' 个窗口。');break
    }
    case 'paste':{
      const text=await call('paste')
      if(!text){toast('系统剪贴板中没有文本。');break}
      if(text.length>100000){toast('请粘贴不超过十万个字符的文本。');break}
      S.draft=text;$('#draft').value=text;$('#draft').focus();$('#chars').textContent=text.length.toLocaleString()+' 字符';break
    }
    case 'collect':
      if(!S.draft.trim()){toast('请输入要收藏的文本。');break}
      S.clips.unshift({text:S.draft,at:Date.now()});S.clips=S.clips.slice(0,50);S.draft='';paint();break
    case 'discard':S.clips.splice(+el.dataset.i,1);paint();break
    case 'copy':await call('copy',S.clips[+el.dataset.i].text);toast('已复制到系统剪贴板。');break
  }
}
function report(err){toast(err.message||String(err))}
function handleFiles(input){
  if(!input?.length)return
  const files=[...input]
  call('drop','',files).then(data=>{
    if(data.length===S.queue.length)toast('没有新增文件，请拖入未添加的普通文件。')
    onNative('queue',data)
  }).catch(report)
}
function previewClose(action,remember=false){
  if(remember){prefs.closeAction=action;persist('closeAction',action);onNative('prefs',prefs)}
  toast(action==='tray'?'预览模式 · 最小化到托盘':'预览模式 · 退出应用')
}
function confirmClose(){
  if($('#closePicker').open)return
  Dock.setOpen(false)
  $('#timerPicker').close()
  $('#rememberClose').checked=false
  $('#closePicker').showModal()
}
function listen(){
  $('#timerForm').addEventListener('submit',e=>{
    e.preventDefault()
    const minutes=$('#timerMinutes').valueAsNumber
    if(!Number.isInteger(minutes)||minutes<1||minutes>180)return
    $('#timerPicker').close()
    Dock.act('start'+minutes).catch(report)
  })
  document.addEventListener('click',e=>{
    if(!e.target.closest('#dock')&&Dock.opened)Dock.setOpen(false)
    const btn=e.target.closest('button')
    if(btn)action(btn).catch(report)
  })
  document.addEventListener('change',e=>{
    if(e.target.id==='closeAction'){
      const action=e.target.value
      if(native)call('closeAction',action).catch(err=>{e.target.value=prefs.closeAction;report(err)})
      else{prefs.closeAction=action;persist('closeAction',action)}
    }
    if(e.target.id==='compare'){S.compare=Number(e.target.value)||null;paint();$('#compare').focus({preventScroll:true})}
    if(e.target.id==='outputFormat'){S.image.format=e.target.value;paint();$('#outputFormat').focus({preventScroll:true})}
    if(e.target.id==='outputEdge')S.image.edge=Number(e.target.value)
  })
  document.addEventListener('input',e=>{
    if(e.target.id==='outputQuality'){S.image.quality=e.target.valueAsNumber;$('#quality').textContent=S.image.quality+'%'}
    if(e.target.id==='draft'){S.draft=e.target.value;$('#chars').textContent=S.draft.length.toLocaleString()+' 字符'}
    if(e.target.id==='scrub'){S.position=e.target.valueAsNumber;updateMetrics()}
  })
  document.addEventListener('keydown',e=>{
    if(e.key==='Escape'&&Dock.opened)Dock.setOpen(false)
    if(e.key==='F8'&&!S.hotkey&&!e.repeat&&!$('dialog[open]')){e.preventDefault();capture(false)}
  })
  const overlay=$('#drag-overlay')
  window.addEventListener('dragover',e=>{
    e.preventDefault()
    if(e.dataTransfer.types.includes('Files')){e.dataTransfer.dropEffect='copy';overlay.hidden=false}
  })
  window.addEventListener('dragleave',e=>{if(!e.relatedTarget)overlay.hidden=true})
  window.addEventListener('drop',e=>{e.preventDefault();overlay.hidden=true;handleFiles(e.dataTransfer.files)})
  $('#webFiles').onchange=e=>{handleFiles(e.target.files);e.target.value=''}
  new ResizeObserver(()=>draw()).observe($('#main'))
}
async function init(){
  document.body.dataset.mode=native?'native':'preview'
  $$('[data-icon]').forEach(el=>{el.innerHTML=ic(el.dataset.icon,el.closest('.window-controls')?16:el.closest('#dock')?14:el.classList.contains('dropicon')?40:19)})
  $('#nav').innerHTML=['home','performance','game','disk'].map(navItem).join('')+'<div class="navline"></div>'+['files','workspace','clipboard'].map(navItem).join('')
  $('#options').innerHTML=navItem('settings')
  theme();Dock.init();Motion.init();listen()
  const start=await call('init')
  S.version=start.version
  S.drives=start.drives;S.queue=start.queue;S.layouts=start.layouts;onNative('floating',!!start.floating);S.hotkey=!!start.hotkey
  if(start.prefs)prefs=start.prefs
  if(start.gameSettings)Game.configure(start.gameSettings)
  if(start.frames)Game.update(start.frames)
  if(start.activity)Dock.activity(start.activity)
  S.drive=Math.max(0,S.drives.findIndex(d=>d.system))
  $('#device').innerHTML=`<div class="device-icon">${ic('screen',19)}</div><div><b>${esc(start.device)}</b><small>${esc(start.system)}</small></div>`
  if(!native){
    const now=Date.now()
    S.samples=Array.from({length:61},(_,i)=>demoSample(now+(i-60)*1000))
    setInterval(()=>addSample(demoSample(Date.now())),1000)
  }else addSample(start.sample)
  navigate('home')
  setInterval(setTime,1000)
}
init().catch(report)
