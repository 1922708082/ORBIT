"""离线录制 ORBIT 的实际前端。演示数据只来自生成器，不采集真实桌面。"""
import xml.etree.ElementTree as ET
from pathlib import Path
from playwright.sync_api import sync_playwright

base=Path(__file__).resolve().parents[1]
dst=base/'artifacts/film/ui'
dst.mkdir(exist_ok=True,parents=True)
with sync_playwright() as pw:
    browser=pw.chromium.launch(channel='msedge',headless=True)
    p=browser.new_page(offline=True,viewport={'width':1280,'height':820},device_scale_factor=3,reduced_motion='reduce')
    p.set_default_timeout(4500)
    errors=[]
    p.on('pageerror',lambda e:errors.append(str(e)))
    p.clock.set_fixed_time('2026-12-19T12:26:00Z')
    p.goto((base/'Web/index.html').as_uri())
    p.locator('.hero').wait_for()
    def go(page):p.evaluate('key=>navigate(key)',page)
    def shot(name,selector=None):
        p.evaluate("()=>{document.querySelector('#toast').hidden=true;document.activeElement?.blur()}")
        p.wait_for_timeout(100)
        if selector:p.locator(selector).first.screenshot(path=str(dst/(name+'.png')))
        else:p.screenshot(path=str(dst/(name+'.png')))
        assert not errors,errors
    version=ET.parse(base/'Orbit.csproj').findtext('PropertyGroup/Version')
    p.evaluate("version=>{S.version=version;S.samples=Array.from({length:61},(_,i)=>demoSample(Date.now()-(60-i)*1000));paint()}",version)
    shot('home')
    shot('overview','.summary')
    p.evaluate("()=>{S.theme='light';theme()}")
    shot('day')
    p.evaluate("()=>{S.theme='dark';theme()}")
    go('performance')
    p.locator('[data-metric=gpu]').click()
    shot('performance')
    p.evaluate("()=>{capture(false);S.samples=S.samples.map(x=>({...x,at:x.at+60000,gpu:Math.min(99,Math.round(x.gpu*2.1))}));S.captures[0].at-=60000;capture(false);Dock.setOpen(true);Dock.setOpen(false)}")
    p.select_option('#compare',index=1)
    shot('compare')
    go('game')
    sample={'target':'星环航程 · 测试样本','source':'CSV','fresh':True,'running':False,'pauses':0,'lost':0,'current':None,'count':2400,
        'seconds':30.4,'average':79.0,'low':39.6,'threshold':33.33,'stutters':5,'p99':15,'note':'自建帧时间样本'}
    import math
    sample['peaks']=[round(14+math.sin(i*.29)+math.cos(i*.97),2) for i in range(155)]
    sample['rates']=[round(1200/(n+1),2) for n in sample['peaks']]
    sample['spikes']=[]
    for idx,v in [(119,94),(37,74),(139,59),(14,51),(92,43)]:
        sample['peaks'][idx]=v
        sample['rates'][idx]-=22
        sample['spikes'].append(dict(second=round(idx*30.4/155,2),ms=v,segment=idx,signal='GPU 忙碌时间较长' if idx==119 else '原因未确定',
            detail='记录中的 GPU 忙碌时间为 90.0 ms。可降低渲染分辨率再对比。' if idx==119 else '可对比相同场景的第二次运行，观察是否只在首次加载时出现。'))
    p.evaluate("x=>onNative('frames',x)",sample)
    shot('game')
    shot('chart','.frame-panel')
    p.locator('.spike').first.click()
    shot('spike','.frame-panel')
    shot('detail','.frame-details')
    go('files')
    p.locator('#webFiles').set_input_files([str(base/'Web'/name) for name in ['orbit-night.png','orbit-day.png','orbit.png','mark.png']])
    p.select_option('#outputEdge','1920')
    shot('files')
    go('disk')
    p.evaluate("""()=>{S.scan={folder:'作品集',files:128,size:2244521500,skipped:0,rows:[{name:'动画',size:1155488250},{name:'图像',size:830238552},{name:'音频',size:258794698}],
      delta:{at:Date.now(),files:12,size:238127564,changes:[{name:'动画',difference:201213100},{name:'图像',difference:36914464}]}};paint()}""")
    shot('disk')
    go('settings')
    shot('settings')
    p.select_option('#closeAction','tray')
    shot('close-settings')
    p.select_option('#closeAction','ask')
    p.evaluate("document.querySelector('#updatePanel').scrollIntoView()")
    shot('updates')
    p.evaluate("()=>{Dock.activity({mediaOn:true,track:{player:'ORBIT',title:'暮色航行',artist:'ORBIT',playing:true,position:87,duration:223},lyricStatus:'本次导入的 LRC'});showLyrics()}")
    shot('music-settings')
    p.evaluate("()=>{Dock.activity({mediaOn:true,track:null});navigate('home');confirmClose()}")
    shot('close')
    p.keyboard.press('Escape')
    p.evaluate("document.querySelector('[data-act=timer]').click()")
    shot('timer-picker')
    p.keyboard.press('Escape')
    p.evaluate("()=>onNative('floating',true)")
    shot('detached')
    browser.close()
    print('离线界面素材',len(list(dst.glob('*.png'))),'张')

