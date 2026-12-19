'use strict'
const Motion=(()=>{
  const reduced=matchMedia('(prefers-reduced-motion: reduce)')
  const enabled=()=>S.motion&&!reduced.matches
  const ease='cubic-bezier(.17,.84,.23,1)'
  let currentPage='',lastMetric='',oldIndicator=0,themeFx
  function enter(node,frames,duration,delay=0){
    if(node&&enabled())node.animate(frames,{duration,delay,easing:ease,fill:'backwards'})
  }
  function page(){
    if(currentPage===S.page)return
    const direction=Math.sign(Object.keys(titles).indexOf(S.page)-Object.keys(titles).indexOf(currentPage))||1
    currentPage=S.page
    const items=$$('#main .dashboard>.hero,#main .summary>.panel,#main .quick h2,#main .tile,#main .page>:not(.cols),#main .cols .panel')
    items.slice(0,12).forEach((el,i)=>{
      const offset=direction*(i>2?18:13)
      enter(el,[{opacity:.08,transform:`translateY(${offset}px) scale(.98)`},{opacity:1,transform:'translateY(0) scale(1)'}],440,Math.min(i,6)*37)
    })
    enter($('#pageTitle'),[{opacity:.1,transform:'translateY(6px)'},{opacity:1,transform:'translateY(0)'}],310)
    const hero=$('.hero')
    if(hero){
      hero.addEventListener('pointermove',e=>{
        if(!enabled())return
        const r=hero.getBoundingClientRect()
        hero.style.setProperty('--hx',((e.clientX-r.left)/r.width-.5)*-16+'px')
        hero.style.setProperty('--hy',((e.clientY-r.top)/r.height-.5)*-9+'px')
      })
      hero.addEventListener('pointerleave',()=>{hero.style.removeProperty('--hx');hero.style.removeProperty('--hy')})
    }
    const nav=$('.navitem[aria-current=page]')
    if(nav){
      const y=nav.getBoundingClientRect().top
      if(oldIndicator)enter(nav.querySelector('i'),[{transform:'translateY('+(oldIndicator-y)+'px) scaleY(.6)'},{transform:'translateY(0) scaleY(1)'}],390)
      oldIndicator=y
    }
  }
  function chart(){
    const id=S.page+S.metric+S.record
    if(lastMetric===id)return
    lastMetric=id
    const el=$('#graph')
    enter(el,[{clipPath:'inset(-8px 99% -8px -8px)',opacity:.3},{clipPath:'inset(-8px -8px -8px -8px)',opacity:1}],540)
  }
  function toggleTheme(button,change){
    if(!enabled()||!document.startViewTransition){change();return}
    themeFx?.skipTransition()
    const source=button.getBoundingClientRect()
    const x=source.left+source.width/2,y=source.top+source.height/2
    const radius=Math.hypot(Math.max(x,innerWidth-x),Math.max(y,innerHeight-y))
    const transition=document.startViewTransition(change)
    themeFx=transition
    transition.ready.then(()=>{
      document.documentElement.animate({clipPath:[`circle(0px at ${x}px ${y}px)`,`circle(${radius}px at ${x}px ${y}px)`]},
        {duration:530,easing:'cubic-bezier(.37,0,.13,1)',pseudoElement:'::view-transition-new(root)'})
    }).catch(()=>{})
  }
  function configure(){
    document.documentElement.classList.toggle('still',!enabled())
    if(native)call('motion',enabled()?'on':'off').catch(report)
    if(!enabled())document.getAnimations().forEach(fx=>fx.cancel())
    Dock.sync(true)
  }
  function init(){
    reduced.addEventListener('change',configure)
    configure()
    document.addEventListener('pointermove',e=>{
      if(!enabled())return
      const el=e.target.closest('.tile,.navitem,.volume')
      if(!el)return
      const box=el.getBoundingClientRect()
      el.style.setProperty('--mx',(e.clientX-box.left)+'px')
      el.style.setProperty('--my',(e.clientY-box.top)+'px')
    },{passive:true})
  }
  return {init,enabled,page,chart,enter,toggleTheme,configure}
})()
