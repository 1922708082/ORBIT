"""真实动画开关和活动切换检查。只在离线页面里使用计时和临时样本。"""
from pathlib import Path
from playwright.sync_api import sync_playwright
base=Path(__file__).resolve().parents[1]
out=base/"artifacts"/"motion"
out.mkdir(exist_ok=True,parents=True)
with sync_playwright() as w:
    b=w.chromium.launch(channel="msedge",headless=True)
    page=b.new_page(offline=True,viewport={"width":1280,"height":820},reduced_motion="no-preference")
    page.set_default_timeout(3500)
    errors=[]
    page.on("pageerror",lambda e:errors.append(str(e)))
    page.goto((base/"Web/index.html").as_uri())
    page.locator('.hero').wait_for()
    def visible(s):return page.locator(s+':visible').first
    def click(s):visible(s).click()
    def ctrl(k):click('[data-isle="'+k+'"]')
    def wait(ms=650):page.wait_for_timeout(ms)
    def shot(name):
        page.screenshot(path=str(out/(name+'.png')))
        assert not errors,errors
    def width():return page.locator('#dockBody').bounding_box()['width']
    wait(1000)
    assert width()==116
    assert page.locator('.panorama').evaluate("(e)=>getComputedStyle(e).animationName")=='glide'
    page.mouse.move(970,165)
    assert page.locator('.hero').evaluate("(e)=>e.style.getPropertyValue('--hx')")!=''
    page.evaluate("document.querySelector('[data-act=close]').click()")
    wait(340)
    assert visible('#closePicker').is_visible()
    assert visible('#closePicker [data-act=tray]').inner_text()=='最小化到托盘'
    shot('close-tray')
    assert not page.locator('#rememberClose').is_checked()
    page.locator('#rememberClose').check()
    page.keyboard.press('Escape')
    assert page.locator('#closePicker').is_hidden()
    for action,value in [('tray','tray'),('quit','exit')]:
        page.evaluate("document.querySelector('[data-act=close]').click()")
        assert not page.locator('#rememberClose').is_checked()
        page.locator('#rememberClose').check()
        click('#closePicker [data-act='+action+']')
        page.evaluate("document.querySelector('[data-act=close]').click()")
        assert page.locator('#closePicker').is_hidden()
        click('aside [data-page=settings]')
        assert page.locator('#closeAction').input_value()==value
        page.locator('#closeAction').select_option('ask')
        click('aside [data-page=home]')
    page.mouse.move(742,35)
    wait(450)
    assert width()==116 and page.locator('#island').inner_html()==''
    click('[data-act="timer"]')
    click('[data-act="preset"][data-id="25"]')
    click('#timerStart')
    wait()
    assert abs(width()-134)<1
    page.mouse.move(742,35)
    for _ in range(40):
        if width()>185: break
        wait(12)
    mid=width()
    wait()
    print("胶囊宽度",134,mid,width())
    assert 185<mid<290 and abs(width()-284)<1
    shot("expanded")
    shot("timer")
    ctrl("toggle")
    time=visible('[data-read="clock"]').inner_text()
    wait(1100)
    assert visible('[data-read="clock"]').inner_text()==time
    ctrl('toggle')
    page.mouse.move(80,50)
    wait(990)
    assert abs(width()-134)<1
    page.keyboard.press("F8")
    wait()
    shot("split")
    assert visible('#bubble').is_visible()
    page.keyboard.press("F8")
    page.locator('#bubble').wait_for(state="hidden",timeout=3200)
    assert not visible('#bubble').count()
    click('[data-act="timer"]')
    wait()
    ctrl('stop')
    wait(460)
    assert page.locator('#island').inner_html()=='' and page.locator('#flyout').is_hidden()
    shot('idle')
    page.keyboard.press("Escape")
    wait()
    page.mouse.move(40,250)
    for i in range(3):
        page.mouse.move(738,33);wait(260);page.mouse.move(40,240);wait(340)
    wait()
    print("中途反向后的宽度",width())
    assert abs(width()-116)<1
    page.evaluate("""()=>Dock.activity({focus:null,work:null,mediaOn:true,track:{title:'播放样例',artist:'ORBIT',playing:true,canPlay:true,duration:95,position:23}})""")
    wait()
    assert abs(width()-142)<1
    page.evaluate("()=>Dock.setOpen(true)")
    wait()
    assert page.locator('.playing-art .album').bounding_box()['width']>37
    shot('track')
    page.evaluate("""()=>{Dock.setOpen(false);Dock.activity({focus:null,work:null,mediaOn:true,track:{title:'暮色航行',artist:'ORBIT · 测试曲目',playing:true,canPlay:true,prev:true,next:true,duration:223,position:87,observedAt:Date.now(),lyric:{text:'在星环的背面等日出',next:'把夜色折成一张地图',start:85,end:90}}})}""")
    wait()
    assert abs(width()-250)<1
    def sung():
        return visible('.verse b').evaluate("(el)=>el.querySelector('.lit').getAnimations()[0].effect.getComputedTiming().progress*100")
    before=sung()
    page.evaluate("""()=>{
        const ink=document.querySelector('#island .lit')
        window.sweep=ink.getAnimations()[0]
        const {track}=Dock.state
        for(let i=0;i<50;i++){
            const t=Date.now()
            Dock.activity({...Dock.state,track:{...track,observedAt:t,position:track.position+(t-track.observedAt)/1000}})
        }
    }""")
    wait(310)
    assert page.evaluate("sweep===document.querySelector('#island .lit').getAnimations()[0]")
    assert sung()>before
    shot('singing')
    page.evaluate("Dock.setOpen(true)")
    wait()
    assert abs(width()-334)<1
    assert visible('.verse small').inner_text()=='把夜色折成一张地图'
    shot('lyrics')
    page.evaluate("Dock.activity({...Dock.state,track:{...Dock.state.track,playing:false,token:8,canSeek:true}})")
    wait()
    before=sung()
    wait(250)
    assert abs(sung()-before)<.01
    page.evaluate("""()=>{window.oldCall=call;window.changed=[];call=async (op,value)=>{if(op==='seek')changed.push(JSON.parse(value));else return oldCall(op,value)}}""")
    rail=visible('.song-range').bounding_box()
    page.mouse.move(rail['x']+rail['width']*.2,rail['y']+rail['height']/2)
    page.mouse.down()
    page.mouse.move(rail['x']+rail['width']*.7,rail['y']+rail['height']/2,steps=12)
    page.evaluate("Dock.readouts()")
    assert visible('[data-read=elapsed]').inner_text().startswith('02:')
    shot('music-drag')
    page.mouse.up()
    wait(130)
    sent=page.evaluate("changed")
    assert len(sent)==1 and sent[0]['token']==8 and abs(sent[0]['fraction']-.7)<.025,sent
    page.evaluate("()=>{call=oldCall}")
    page.evaluate("Dock.activity({...Dock.state,track:{...Dock.state.track,position:85,lyric:{text:'<新曲>',next:'',start:85,end:90}}})")
    assert visible('.verse b').inner_text()=='<新曲>' and sung()<1
    page.evaluate("Dock.setOpen(false)")
    wait()
    assert abs(width()-250)<1 and visible('.playing-art svg').is_visible()
    page.mouse.move(20,300)
    page.evaluate("Dock.activity({...Dock.state,clock:{left:714,total:720,paused:false,systemTimer:true}})")
    wait()
    assert visible('#island [data-read=clock]').inner_text()=='11:54'
    page.evaluate("Dock.setOpen(true)")
    wait()
    assert visible('[data-isle=openClock]').is_visible() and not visible('[data-isle=stop]').count()
    page.evaluate("()=>{Dock.setOpen(false);Dock.activity({...Dock.state,clock:null})}")
    wait()
    assert abs(width()-250)<1
    page.evaluate("Dock.activity({...Dock.state,track:null,windowsFocus:true})")
    wait()
    assert '专注中' in visible('#island').inner_text()
    page.evaluate("""()=>{Dock.setOpen(false);Dock.activity({focus:{left:219,total:300,paused:false},work:null,mediaOn:true,track:{title:'播放样例',playing:true,canPlay:true}})}""")
    wait()
    assert page.locator('#bubble').is_visible()
    shot('dual')
    page.evaluate('()=>Dock.act("secondary")')
    wait()
    assert page.locator('[data-isle=media]').is_visible()
    page.evaluate("""()=>{Dock.setOpen(false);onNative('floating',true);Dock.notify({icon:'timer',title:'计时',detail:'测试'})}""")
    wait(290)
    assert not page.locator('#dock').is_visible()
    page.evaluate("""()=>{onNative('floating',false);Dock.activity({focus:null,work:null,mediaOn:false,track:null})}""")
    wait()
    assert abs(width()-116)<1 and page.locator('.ghost').count()==0
    click('aside [data-page="files"]')
    print("页面过渡数量",page.locator('#main').evaluate('(e)=>e.getAnimations({subtree:true}).length'))
    assert page.locator('#main').evaluate('(e)=>e.getAnimations({subtree:true}).length')>0
    click('aside [data-page="settings"]')
    wait(650)
    click('#theme')
    wait(720)
    assert page.locator('html').get_attribute('data-theme')=='light'
    shot('light')
    click('[data-act="motion"]')
    assert page.locator('html').evaluate('(e)=>e.classList.contains("still")')
    click('#island')
    assert abs(width()-116)<1 and not visible('#flyout').count()
    page.evaluate("Dock.activity({...Dock.state,focus:{left:60,total:60,paused:false}})")
    click('#island')
    assert abs(width()-284)<1
    page.keyboard.press("Escape")
    assert abs(width()-134)<1
    page.evaluate("Dock.activity({...Dock.state,focus:null})")
    assert abs(width()-116)<1
    print('灵动岛、双活动、专注暂停和主题过渡测试完成。异常',errors)
    assert not errors
    b.close()
