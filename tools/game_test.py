"""离线回归，所有帧率输入均为受控样本；不连接游戏或枚举其他进程。"""
from pathlib import Path
from playwright.sync_api import sync_playwright

base = Path(__file__).resolve().parents[1]
out = base / 'artifacts' / 'themes'
out.mkdir(exist_ok=True, parents=True)
fixture = dict(target="轨道演练 · 测试样本", source="DXGI", running=True, fresh=True,
               count=3600, pauses=1, lost=0, seconds=60, current=81.5, average=75, low=48,
               p99=19, threshold=33.33, stutters=2, peaks=[12, 10, 11, 55, 16, 11, 40, 16],
               rates=[74, 76, 82, 64, 70, 78, 66, 80], note="测试数据",
               spikes=[dict(second=24.1, ms=55, segment=3, signal="测试触发", detail="<测试文字>"),
                       dict(second=48, ms=40, segment=6, signal="CPU", detail="第二处")])
with sync_playwright() as w:
    b = w.chromium.launch(channel='msedge', headless=True)
    p = b.new_page(offline=True, viewport={'width':1280,'height':820}, reduced_motion='reduce')
    p.set_default_timeout(4000)
    errors = []
    p.on("pageerror", lambda ex: errors.append(str(ex)))
    p.goto((base/'Web/index.html').as_uri())
    def nav(name):
        p.locator(f'aside [data-page="{name}"]').click()
    def rect(selector):
        return p.locator(selector).bounding_box()
    def shot(name):
        p.screenshot(path=str(out / (name+'.png')))
    def color(selector, prop):
        return p.locator(selector).first.evaluate('(el,p)=>getComputedStyle(el)[p]',prop)
    p.locator('.hero').wait_for()
    assert p.locator('.panorama img').evaluate_all('(els)=>els.every(el=>el.naturalWidth>=2000)')
    assert color('.panorama','animationName')=='none'
    for theme in ['dark','light']:
        if theme=='light':p.locator('#theme').click()
        hues=set()
        switches=set()
        for accent in ['iris','mint','rose','sky']:
            nav('settings')
            p.locator(f'[data-accent="{accent}"]').click()
            assert p.locator('button[data-accent][aria-pressed=true]').count()==1
            assert p.locator('html').get_attribute('data-palette')==accent
            switches.add(color('[data-act="motion"]','backgroundColor'))
            if accent=='mint':shot('settings-'+theme)
            nav('home')
            assert color('.panorama img:nth-child('+('1' if theme=='dark' else '2')+')','opacity')=='1'
            hues.add(color('.panorama img','filter'))
            assert p.locator('.hero').evaluate('(el)=>el.getAnimations({subtree:true}).length')==0
            shot(theme+'-'+accent)
        assert len(hues)==len(switches)==4,(hues,switches)
    p.reload()
    p.locator('.hero').wait_for()
    assert p.locator('html').get_attribute('data-theme')=='light'
    assert p.locator('html').get_attribute('data-palette')=='sky'
    nav('game')
    assert p.locator('[data-act="frameStart"]').is_disabled()
    assert not p.locator('.frame-stats').count()
    shot('empty')
    p.evaluate("report=>onNative('frames',report)",fixture)
    assert p.locator('#island [data-read="fps"]').inner_text()=='82'
    assert p.locator('.spike').count()==2 and '<测试文字>' in p.locator('.spike').first.inner_text()
    p.locator('[data-id=fps]').click()
    assert p.locator('.frame-plot svg').get_attribute('aria-label')=='帧率走势'
    p.locator('.spike').first.click()
    assert p.locator('#frameCursor').is_visible()
    assert '24.10 s' in p.locator('#frameCursor').inner_text() and '55.00 ms' in p.locator('#frameCursor').inner_text()
    assert p.locator('.frame-plot svg').get_attribute('aria-label')=='帧时间走势'
    p.locator('#island').click()
    assert p.locator('[data-read=low]').inner_text()=='48.0'
    p.evaluate("report=>onNative('frames',report)",dict(fixture,count=67,low=None))
    assert p.locator('[data-read=low]').inner_text()=='67/100'
    assert '还需要 33 个有效间隔' in p.locator('.frame-details').inner_text()
    p.evaluate("report=>onNative('frames',report)",dict(fixture,low=48.26))
    assert p.locator('[data-read=low]').inner_text()=='48.3'
    p.keyboard.press('Escape')
    for x,y in [(1280,820),(780,555),(1100,655),(1920,1080)]:
        p.set_viewport_size({'width':x,'height':y})
        p.wait_for_timeout(100)
        assert p.locator('main').evaluate('(e)=>e.scrollWidth<=e.clientWidth+1')
        assert p.locator('nav').evaluate('(e)=>e.scrollHeight<=e.clientHeight+1')
        shot('game-'+str(x))
    p.evaluate("report=>onNative('frames',report)",dict(fixture,running=False))
    assert p.locator('#island').inner_html()=='' and p.locator('#flyout').is_hidden()
    assert not errors,errors
    print('深浅主题 × 四种强调色、记忆、减少动画、逐帧曲线、慢帧定位、岛和窗口布局均通过。')
    b.close()
