'use strict'
// 主窗口岛和桌面岛共用原生活动数据。这里只负责界面及浏览器预览时的本地计时。
const Dock=(()=>{
  let live={focus:null,track:null,mediaOn:false,work:null},tab='',open=false,message=null,secondary='',signature=''
  let dock,body,pill,panel,bubble,liquid,art,hover,leave,alarm,previewTick,deadline=0
  let fps=null,suspended=false,inside=false,keyboard=false,lastPage='system'
  const shellWidth=()=>Math.max(254,innerWidth-(innerWidth<=620?88:28))
  const clock=seconds=>(seconds>=3600?Math.floor(seconds/3600)+':':'')+pad(Math.floor(seconds/60)%60)+':'+pad(seconds%60)
  const wave=()=>'<span class="pulse-bars"><i></i><i></i><i></i><i></i><i></i></span>'
  const ring=(kind,inner='')=>`<span class="orb-ring ${kind}" data-ring="${kind}">${inner}</span>`
  const ctl=(action,icon,text,title,extra='')=>`<button type="button" data-isle="${action}" aria-label="${title||text}" title="${title||text}" ${extra}>${icon?ic(icon,18):''}${text||''}</button>`
  const spin=(mode)=>mode==='game'?'<b class="fps-tag">FPS</b>':mode==='timer'?ring('time',ic('timer',14)):mode==='music'?live.track?.playing?wave():ic('play',15):ic('files',17)
  const physics=[{x:116,v:0,d:18.5,f:15},{x:34,v:0,d:15.8,f:12.2},{x:0,v:0,d:15,f:14}]
  let loop=0,last=0,drag=null,progressTimer=0,artSource
  const verses=new WeakMap()
  function separate(w,b){
    const offset=24*b*b
    bubble.style.left=(w+offset-18.5)+'px'
    bubble.style.transform='scale('+Math.max(0,b)+')'
    bubble.style.setProperty('--emerge',Math.max(0,Math.min(1,(b-.38)*2)))
    liquid.style.left=(w-9)+'px'
    const bridge=liquid.firstElementChild
    if(b<=.03||b>=.925){bridge.removeAttribute('d');return}
    const end=9+offset,arch=Math.min(13,b*26),far=14.8*b
    const pinch=Math.min(arch,far,(.925-b)*31),neck=9+Math.max(0,(offset-18.5*b)*.5)
    const y=18.5
    bridge.setAttribute('d',`M0 ${y-arch} C5 ${y-arch} ${neck-4} ${y-pinch} ${neck} ${y-pinch}
      S${end-6} ${y-far} ${end} ${y-far} V${y+far}
      C${end-6} ${y+far} ${neck+4} ${y+pinch} ${neck} ${y+pinch} S5 ${y+arch} 0 ${y+arch}Z`)
  }
  function stepArt(w,h){
    if(!art.childElementCount)return
    const f=Math.max(0,Math.min(1,(h-37)/89))
    art.firstElementChild.style.transform='translate('+(7+38*f)+'px,'+(6.5+6.5*f)+'px) scale('+(1+14/24*f)+')'
    art.lastElementChild.style.transform='translate('+(w-32-11*f)+'px,'+(7.5+12.5*f)+'px)'
  }
  function step(now){
    const time=Math.min(.1,Math.max(.001,(now-last)/1000));last=now
    let moving=false
    const animate=Motion.enabled()
    for(const p of physics){
      if(!animate){p.x=p.goal;p.v=0;continue}
      const offset=p.x-p.goal,b=(p.v+p.d*offset)/p.f
      const cos=Math.cos(p.f*time),sin=Math.sin(p.f*time),next=offset*cos+b*sin
      const atten=Math.exp(-p.d*time)
      p.x=p.goal+atten*next
      p.v=atten*(p.f*(b*cos-offset*sin)-p.d*next)
      if(Math.abs(p.x-p.goal)>.025||Math.abs(p.v)>.4)moving=true
      else{p.x=p.goal;p.v=0}
    }
    const w=physics[0].x,h=physics[1].x,b=physics[2].x
    body.style.width=w+'px';body.style.height=h+'px'
    stepArt(w,h)
    body.style.borderRadius=Math.min(h/2,18+Math.max(0,h-34)*.158)+'px'
    dock.style.width=w+42*b+'px'
    if(!bubble.hidden)separate(w,b)
    if(b<=0&&!physics[2].goal)bubble.hidden=true
    loop=moving?requestAnimationFrame(step):0
  }
  function morph(w,h,satellite,reset=false){
    const targets=[w,h,satellite?1:0]
    physics.forEach((p,i)=>{p.goal=targets[i];if(reset){p.x=p.goal;p.v=0}})
    if(satellite)bubble.hidden=false
    body.style.setProperty('--final-width',w+'px')
    if(reset||!loop||!Motion.enabled()){
      cancelAnimationFrame(loop)
      last=performance.now()
      step(last+1)
    }
  }
  function cover(track){
    const src=track?.cover
    return src?.startsWith('data:image/jpeg;base64,')?`<img class="album" alt="" src="${esc(src)}">`:`<span class="album">${ic('music',21)}</span>`
  }
  const workName=w=>({scan:'统计目录',zip:'压缩文件',image:'图片转换'}[w.kind]||'文件任务')
  function mini(mode){
    if(mode==='notice')return `<span class="signal ${message.icon}">${ic(message.icon==='file'?'files':message.icon,21)}</span><span class="song"><b>${esc(message.title)}</b><small>${esc(message.detail)}</small></span>`
    if(mode==='game')return '<i class="fps-dot"></i><b data-read="fps"></b><small>FPS</small>'
    if(mode==='music')return live.track.lyric?verse(false):''
    if(mode==='focus')return ic('moon',17)+'<b>专注中</b>'
    if(mode==='work')return `${ic('files',17)}<b>${workName(live.work)}</b><span data-read="progress"></span>`
    if(mode==='timer')return `${ring('time',ic((live.clock||live.focus).paused?'pause':'timer',12))}<b data-read="clock"></b>`
    return ''
  }
  function controls(mode){
    const f=live.clock||live.focus,t=live.track,w=live.work
    const back=ctl('fold','up','','收起','class="bare"')
    if(mode==='game')return `<div class="fps-values">${back}<span><small>当前 FPS</small><b data-read="fps"></b></span><span><small>1% Low</small><b data-read="low"></b></span><span><small>慢帧</small><b data-read="stutters"></b></span></div><div class="isle-row">${ctl('frameStop','','停止采集')}${ctl('gamePage','','查看分析')}</div>`
    if(mode==='focus')return `<div class="isle-heading">${ic('moon',20)}<b>Windows 专注中</b>${back}</div>`
    if(mode==='timer'&&f?.systemTimer)return `<div class="running system-clock">${back}${ring('time',ic(f.paused?'pause':'timer',17))}<b data-read="clock"></b>${ctl('openClock','','系统时钟','打开 Windows 时钟')}</div>`
    if(mode==='timer'&&f)return `<div class="running ${f.left>=3600?'hours':''}">${back}${ring('time',ic(f.paused?'pause':'timer',17))}<b data-read="clock"></b>${ctl('toggle',f.paused?'play':'pause','',f.paused?'继续':'暂停','class="warm"')}${ctl('stop','stop','','结束计时')}</div>`
    if(mode==='music'&&t){
      return `<div class="track-view">${back}<span class="art-space"></span><div class="song"><b data-read="track"></b><small data-read="artist"></small></div><span class="bars-space"></span></div>
      ${t.lyric?verse(true):''}
      <input class="song-range" type="range" min="0" max="1000" step="1" aria-label="播放进度" title="${t.canSeek?'拖动调整播放进度':'播放器未开放进度跳转'}" ${t.canSeek?'':'disabled'}>
      <div class="transport"><small data-read="elapsed"></small>${ctl('prev','prev','','上一首',t.prev?'':'disabled')}${ctl('media',t.playing?'pause':'play','',t.playing?'暂停播放':'继续播放',t.canPlay?'':'disabled')}${ctl('next','next','','下一首',t.next?'':'disabled')}${ctl('lyrics','','词','歌词设置')}</div>`
    }
    if(mode==='work'&&w)return `<div class="isle-heading">${back}<b>${workName(w)}</b><span data-read="progress"></span></div><div class="seek ${w.total?'':'pending'}"><i></i></div>
      <div class="isle-row">${ctl('cancel','','取消')}${ctl(w.kind==='scan'?'disk':'files','','查看详情')}</div>`
    return ''
  }
  function verse(full){
    return '<span class="verse"><span class="line"><b></b></span>'+(full?'<small></small>':'')+'</span>'
  }
  const position=t=>t.position+(t.observedAt&&t.playing?Math.max(0,Date.now()-t.observedAt)/1000*(t.rate||1):0)
  function lyrics(visible,t){
    const target=visible.querySelector('.verse')
    if(!t?.lyric||!target)return
    const cue=t.lyric,line=target.firstElementChild,ink=line.firstElementChild,next=target.querySelector('small')
    const label=cue.text||'♪  ·  ·  ·'
    let state=verses.get(target)
    const enabled=Motion.enabled(),duration=Math.max(50,(cue.end-cue.start)*1000)
    const changed=!state||cue.start!==state.start||cue.end!==state.end||label!==state.label||state.enabled!==enabled
    if(changed){
      state?.effects.forEach(fx=>fx.cancel())
      state={start:cue.start,end:cue.end,label,enabled,effects:[]}
      verses.set(target,state)
      const lit=document.createElement('span')
      lit.className='lit';lit.dataset.text=label;lit.setAttribute('aria-hidden','true')
      ink.replaceChildren(label,lit)
      if(next)next.textContent=cue.next
      if(!enabled)return
      const overflow=Math.max(0,ink.offsetWidth-line.clientWidth)
      const options={duration,fill:'both',easing:'linear'}
      state.effects.push(lit.animate([{clipPath:'inset(0 100% 0 0)'},{clipPath:'inset(0 0% 0 0)'}],options))
      if(overflow)state.effects.push(ink.animate([0,.08,.92,1].map((p,i)=>({offset:p,transform:'translateX('+(i<2?0:-overflow)+'px)'})),options))
      Motion.enter(target,[{opacity:.28,transform:'translateY(6px)'},{opacity:1,transform:'translateY(0)'}],290)
    }
    if(next&&next.textContent!==cue.next)next.textContent=cue.next
    if(!enabled||state.track===t)return
    // 同一句保留现有动画，只在跳转、暂停或明显漂移时纠正位置。
    state.track=t
    const expected=Math.max(0,Math.min(duration,(position(t)-cue.start)*1000))
    for(const fx of state.effects){
      if(changed||!t.playing||Math.abs(fx.currentTime-expected)>80)fx.currentTime=expected
      if(fx.playbackRate!==(t.rate||1))fx.playbackRate=t.rate||1
      if(!t.playing)fx.pause()
      else if(fx.playState!=='running'&&expected<duration)fx.play()
    }
  }
  function updatePosition(slider){
    clearTimeout(progressTimer)
    const t=live.track
    if(!t||!slider||drag===slider||panel.hidden||dock.hidden||!panel.contains(slider))return
    const at=t.duration?Math.min(t.duration,position(t)):0
    const value=t.duration?Math.round(at/t.duration*1000):0
    if(slider.valueAsNumber!==value||!slider.hasAttribute('aria-valuetext')){
      slider.value=value;showPosition(slider)
    }
    const node=panel.querySelector('[data-read=elapsed]'),elapsed=t.duration?clock(Math.floor(at)):''
    if(node&&node.textContent!==elapsed)node.textContent=elapsed
    if(t.playing&&t.observedAt&&at<t.duration&&!document.hidden)
      progressTimer=setTimeout(()=>updatePosition(slider),Math.max(75,Math.min(240,t.duration/(t.rate||1))))
  }
  function readouts(){
    if(!dock)return
    const f=live.clock||live.focus,t=live.track,w=live.work
    const values={fps:fps?.current==null?'—':Math.round(fps.current),low:fps?.low==null?(fps?.count??0)+'/100':fps.low.toFixed(1),stutters:fps?.stutters,clock:f?clock(f.left):'',track:t?.title,
      artist:t?.artist||(t?.playing?'正在播放':'已暂停'),progress:w?.kind==='scan'?w.done.toLocaleString()+' 项':w?.total?Math.min(99,Math.floor(w.done*100/w.total))+'%':'准备中'}
    const hero=$('#focusLabel')
    const title=f?(f.paused?'已暂停 ':'计时 ')+clock(f.left):'计时器'
    if(hero&&hero.textContent!==title)hero.textContent=title
    const job=$('#jobStatus')
    if(job&&job.textContent!==values.progress)job.textContent=values.progress
    if(dock.hidden)return
    const visible=panel.hidden?pill:panel
    for(const node of visible.querySelectorAll('[data-read]')){
      if(node.dataset.read==='elapsed')continue
      const value=String(values[node.dataset.read]??'')
      if(node.textContent!==value)node.textContent=value
    }
    if(lastPage==='music')lyrics(visible,t)
    for(const r of dock.querySelectorAll('[data-ring=time]'))r.style.setProperty('--part',(f?f.left/f.total*100:0)+'%')
    const slider=visible.querySelector('.song-range')
    updatePosition(slider)
    const progress=visible.querySelector('.seek i')
    if(progress)progress.style.width=(w?.total?w.done/w.total*100:35)+'%'
  }
  function showPosition(slider){
    const value=slider.valueAsNumber/1000
    slider.style.setProperty('--played',(value*100)+'%')
    const elapsed=clock(Math.floor((live.track?.duration||0)*value))
    slider.setAttribute('aria-valuetext',elapsed)
    if(slider===drag){
      const node=panel.querySelector('[data-read=elapsed]')
      if(node.textContent!==elapsed)node.textContent=elapsed
    }
  }
  function releaseDrag(){
    drag=null
    if(!inside&&!keyboard&&!dock.hidden){
      clearTimeout(leave)
      leave=setTimeout(()=>{if(!inside&&!drag)setOpen(false)},320)
    }
  }
  // 保留正在显示的透明度与缩放，形状反向时内容依旧连续。
  function fadeOut(){
    const from=panel.hidden?pill:panel
    const appearance=getComputedStyle(from)
    const opacity=Number(appearance.opacity)
    if(opacity<.05)return
    const ghost=from.cloneNode(true)
    ghost.inert=true;ghost.setAttribute('aria-hidden','true')
    ghost.classList.add('ghost')
    for(const n of [ghost,...ghost.querySelectorAll('*')]){
      for(const a of ['id','data-act','data-isle','data-read','data-ring'])n.removeAttribute(a)
    }
    ghost.style.width=appearance.width;ghost.style.height=appearance.height
    ghost.style.opacity=opacity;ghost.style.scale=appearance.scale
    body.append(ghost)
    const fx=ghost.animate([{},{opacity:0,scale:'.89'}],{duration:132,easing:'ease-out',fill:'forwards'})
    fx.onfinish=fx.oncancel=()=>ghost.remove()
  }
  function sync(force=false){
    if(!dock)return
    if(dock.hidden){readouts();return}
    const f=live.clock||live.focus,w=live.work,t=live.track
    if((tab==='work'&&!w)||(tab==='game'&&!fps)||(tab==='timer'&&!f)||(tab==='music'&&!t))tab=''
    const primary=fps?'game':f?'timer':w?'work':t?'music':live.windowsFocus?'focus':'system'
    if(primary==='system'&&!tab)open=false
    pill.tabIndex=primary==='system'?-1:0
    pill.setAttribute('aria-label',primary==='system'?'灵动岛空闲':'展开当前活动')
    const mode=message?'notice':(open&&tab?tab:primary)
    const expanded=open&&!message
    const lastSecondary=secondary
    secondary=expanded?'':message?(primary==='system'?'':primary):fps&&f?'timer':(fps||f)&&w?'work':(f||fps||w)&&t?'music':''
    const stamp=[mode,expanded,expanded&&!!w,mode==='work'&&w?.kind,mode==='work'&&!!w?.total,
      mode==='timer'?[f?.paused,f?.systemTimer,f?.left>=3600].join():'',mode==='music'?[live.mediaOn,t?.token,t?.title,t?.playing,t?.canPlay,t?.canSeek,t?.prev,t?.next,!!t?.lyric].join():'',
      secondary==='music'&&!t?.playing?'pause':'',message?.title,message?.detail,Motion.enabled()].join('|')
    if(lastSecondary!==secondary&&signature===stamp&&!force){
      if(secondary)bubble.innerHTML=spin(secondary)
      morph(physics[0].goal,physics[1].goal,secondary)
    }
    if(mode==='music'&&signature===stamp&&!force&&artSource!==t.cover){
      artSource=t.cover
      art.firstElementChild?.remove()
      art.insertAdjacentHTML('afterbegin',cover(t))
      stepArt(physics[0].x,physics[1].x)
    }
    if(signature!==stamp||force){
      const old=signature
      signature=stamp
      lastPage=mode
      const target=expanded?panel:pill
      const sizes=expanded?{game:[300,114],focus:[220,68],timer:[284,86],music:t?.lyric?[334,186]:[316,126],work:[310,124]}:
        {game:[119,35],notice:[260,57],timer:[134,37],focus:[116,35],music:t?.lyric?[250,37]:[142,37],work:[174,38],system:[116,34]}
      const [desired,height]=sizes[mode],width=Math.min(desired,shellWidth())
      const animate=old&&Motion.enabled()&&!force
      if(drag)releaseDrag()
      if(animate)fadeOut()
      for(const node of [pill,panel])node.getAnimations().forEach(fx=>fx.cancel())
      target.dataset.mode=mode
      target.style.height=height+'px'
      const focused=keyboard&&dock.contains(document.activeElement)
      const previousFocus=document.activeElement?.dataset?.isle
      dock.dataset.face=mode;dock.classList.toggle('expanded',expanded)
      dock.classList.toggle('paused',mode==='music'&&!t?.playing)
      panel.hidden=!expanded;pill.hidden=expanded
      ;(expanded?pill:panel).replaceChildren()
      pill.setAttribute('aria-expanded',String(expanded))
      target.innerHTML=expanded?controls(mode):mini(mode)
      if(mode==='music'&&t){
        const start=!art.classList.contains('playing')
        if(!art.childElementCount||artSource!==t.cover)art.innerHTML=cover(t)+wave()
        artSource=t.cover
        art.classList.add('playing')
        if(!t.playing&&!expanded)art.lastElementChild.innerHTML=t.canPlay?ctl('media','play','','继续播放','class="resume"'):ic('play',16)
        else if(!art.lastElementChild.querySelector('i'))art.lastElementChild.outerHTML=wave()
        if(start&&animate)Motion.enter(art,[{opacity:0},{opacity:1}],235)
      }else if(art.childElementCount){
        art.classList.remove('playing')
        if(!animate)art.replaceChildren()
      }
      if(secondary)bubble.innerHTML=spin(secondary)
      morph(width,height,secondary,!old)
      if(animate)Motion.enter(target,[{opacity:0,scale:'.9'},{opacity:1,scale:'1'}],250,24)
      if(focused) (expanded?panel.querySelector('[data-isle="'+previousFocus+'"]')||panel.querySelector('button'):pill)?.focus({preventScroll:true})
    }
    readouts()
  }
  function setFloating(on){
    if(!dock||dock.hidden===on)return
    clearTimeout(hover);clearTimeout(leave);clearTimeout(alarm);clearTimeout(progressTimer)
    cancelAnimationFrame(loop);loop=0;drag=null
    inside=keyboard=suspended=open=false
    tab=signature='';message=null
    dock.getAnimations({subtree:true}).forEach(fx=>fx.cancel())
    body.querySelectorAll('.ghost').forEach(el=>el.remove())
    dock.hidden=on;panel.hidden=true;pill.hidden=false
    pill.setAttribute('aria-expanded','false')
    panel.replaceChildren();pill.replaceChildren();bubble.replaceChildren();art.replaceChildren();art.classList.remove('playing')
    sync(true)
    if(!on)Motion.enter(body,[{scale:'.78',opacity:0},{scale:'1',opacity:1}],260)
  }
  function setOpen(value,page=''){
    if(dock.hidden)return
    clearTimeout(hover);clearTimeout(leave)
    if(value){clearTimeout(alarm);message=null}
    open=value;tab=value?page:''
    sync()
  }
  function notify(data){
    if(dock.hidden)return
    clearTimeout(alarm);message=data
    $('#dockAnnounce').textContent=data.title+' '+data.detail
    sync()
    alarm=setTimeout(()=>{message=null;sync()},2000)
  }
  function activity(data){
    if(open&&!tab&&lastPage==='music'&&live.track?.playing&&data.track&&!data.track.playing)tab='music'
    live=data
    updateSong(data)
    const media=$('[data-act="mediaOn"]')
    if(media)media.setAttribute('aria-checked',String(data.mediaOn))
    sync()
  }
  function previewFocus(command){
    clearInterval(previewTick)
    let f=live.focus
    if(command==='stop'){activity({...live,focus:null});return}
    if(command==='toggle')f={...f,paused:!f.paused}
    else f={total:60*Number(command),left:60*Number(command),paused:false}
    activity({...live,focus:f})
    if(f.paused)return
    deadline=Date.now()+f.left*1000
    previewTick=setInterval(()=>{
      const left=Math.ceil((deadline-Date.now())/1000)
      if(left>0)activity({...live,focus:{...f,left}})
      else{previewFocus('stop');notify({icon:'timer',title:'计时结束',detail:'倒计时已结束。'})}
    },250)
  }
  async function act(key){
    if(key==='openClock'){await call('openClock');return}
    if(key==='lyrics'){setOpen(false);showLyrics();return}
    if(key==='gamePage'){navigate('game');return}
    if(key==='frameStop'){await call('frameStop');return}
    if(key==='secondary'){setOpen(true,secondary);return}
    if(key==='fold'){suspended=true;setOpen(false);if(keyboard)pill.focus({preventScroll:true});return}
    if(['files','performance','disk'].includes(key)){navigate(key);return}
    if(key==='cancel'){await call('cancel');return}
    if(['media','prev','next'].includes(key)){await call('media',key==='media'?'toggle':key);return}
    const cmd=key.replace('start','')
    if(!['toggle','stop'].includes(cmd)&&!(Number.isInteger(+cmd)&&+cmd>=1&&+cmd<=180))return
    if(native)await call('focus',cmd)
    else previewFocus(cmd)
  }
  function init(){
    dock=$('#dock');body=$('#dockBody');panel=$('#flyout');pill=$('#island');bubble=$('#bubble');liquid=$('#dock .liquid');art=$('#dock .playing-art')
    document.addEventListener('visibilitychange',()=>{if(!document.hidden)readouts()})
    art.addEventListener('transitionend',()=>{if(!art.classList.contains('playing'))art.replaceChildren()})
    dock.addEventListener('keydown',e=>{if(e.key!=='F8')keyboard=true})
    dock.addEventListener('pointerdown',e=>{
      keyboard=false
      if(e.target.matches('.song-range:enabled')){drag=e.target;clearTimeout(leave)}
    })
    panel.addEventListener('input',e=>{
      if(!e.target.matches('.song-range:enabled'))return
      drag=e.target;showPosition(drag)
    })
    panel.addEventListener('change',async e=>{
      if(e.target!==drag||!live.track)return
      const value=JSON.stringify({token:live.track.token,fraction:drag.valueAsNumber/1000})
      const active=drag
      try{await call('seek',value)}catch(err){report(err)}
      finally{if(active===drag){releaseDrag();readouts()}}
    })
    panel.addEventListener('pointercancel',()=>{releaseDrag();readouts()})
    panel.addEventListener('pointerup',e=>{
      if(drag===e.target)setTimeout(()=>{if(drag===e.target)releaseDrag()},1800)
    })
    dock.addEventListener('pointerenter',e=>{
      inside=true;keyboard=false;clearTimeout(leave)
      if(e.pointerType==='mouse'&&!open&&!message&&!suspended&&lastPage!=='system')
        hover=setTimeout(()=>{if(!bubble.matches(':hover')&&!art.querySelector('.resume:hover'))setOpen(true)},75)
    })
    dock.addEventListener('pointerleave',()=>{
      inside=false;suspended=false;clearTimeout(hover)
      leave=setTimeout(()=>{if(!inside&&!drag&&!(keyboard&&dock.contains(document.activeElement)))setOpen(false)},190)
    })
    dock.addEventListener('focusout',e=>{if(!dock.contains(e.relatedTarget)&&!inside&&e.relatedTarget)setOpen(false)})
    window.addEventListener('resize',()=>{if(open)sync(true)})
    sync(true)
  }
  return {init,game(value){if(value&&!fps)tab='';fps=value;sync()},setFloating,sync,readouts,act,notify,activity,setOpen,get state(){return live},get mediaOn(){return live.mediaOn},get opened(){return open}}
})()
