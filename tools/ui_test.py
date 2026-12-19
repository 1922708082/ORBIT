"""离线检查 WebView 共用界面，不访问网络或系统剪贴板。"""
from pathlib import Path
from playwright.sync_api import sync_playwright

base=Path(__file__).resolve().parents[1]
out=base/"artifacts"
out.mkdir(exist_ok=True)
with sync_playwright() as w:
    browser = w.chromium.launch(channel="msedge",headless=True)
    page=browser.new_page(offline=True,viewport={"width":1280,"height":820},reduced_motion="reduce")
    errors=[]
    page.on("pageerror",lambda e: errors.append(str(e)))
    page.set_default_timeout(3000)
    page.goto((base/"Web/index.html").as_uri())
    page.locator(".hero").wait_for()
    def check(name,width,height):
        page.set_viewport_size({"width":width,"height":height})
        page.wait_for_timeout(180)
        info=page.locator('main').evaluate("(e)=>[e.clientWidth, e.scrollWidth,e.clientHeight,e.scrollHeight]")
        print(name, info)
        page.screenshot(path=str(out/(name+'.png')))
        assert info[1]<=info[0]+1
    def click(sel):
        page.locator(sel+":visible").first.click()
    def nav(key):
        click('aside [data-page="'+key+'"]')
    def act(key):
        click('[data-act="'+key+'"]')
    check('main',1280,820)
    check('mini',813,596)
    check('laptop',1110,687)
    check('big',1600,900)
    act('theme')
    check('light',1280,820)
    act('theme')
    act('island')
    assert page.locator('.flyout').is_hidden() and page.locator('#island').inner_html()==''
    page.evaluate("""()=>{onNative('prefs',{...prefs,desktop:true});onNative('floating',true);Dock.notify({icon:'check',title:'已完成',detail:'后台任务'})}""")
    assert page.locator('#dock').is_hidden()
    nav('settings')
    assert page.locator('[data-act="float"]').get_attribute('aria-checked')=='true'
    nav('home')
    page.evaluate("()=>onNative('floating',false)")
    assert page.locator('#island').inner_html()=='' and page.locator('.flyout').is_hidden()
    act('island')
    page.keyboard.press("Escape")
    click('[data-metric="gpu"]')
    act("capture")
    page.locator('#scrub').press("Home")
    assert page.locator('#scrub').input_value()=="0"
    act('peak')
    assert page.locator('[data-stat="gpu"]').inner_text()==page.locator('#detail b').last.inner_text()
    page.locator('#chart').click(position={"x":12,"y":30})
    assert int(page.locator('#scrub').input_value())<3
    act('peak')
    check("playback",1240,810)
    act('live')
    page.keyboard.press('F8')
    assert page.locator('[data-snap]').count()==2
    page.select_option('#compare',index=1)
    assert page.locator('.compare-line').count()==5
    assert page.locator('#graph .average-line').count()==1
    assert '两组' in page.locator('[data-act=report]').inner_text()
    check('compare',1280,850)
    page.locator('[data-act=delSnap]').last.click()
    assert page.locator('.compare-line').count()==0
    assert '导出 CSV' in page.locator('[data-act=report]').inner_text()
    assert page.locator('[data-snap]').count()==1
    nav('disk')
    click('[data-volume="1"]')
    page.evaluate("""()=>{S.scan={folder:'样例目录',files:4,size:2048,skipped:0,rows:[{name:'文件',size:2048}],
        delta:{at:Date.now(),files:-1,size:-1024,changes:[{name:'<变化>',difference:-1024}]}};paint()}""")
    assert '−1.0 KB' in page.locator('.diff-block').inner_text()
    assert '<变化>' in page.locator('.diff-item').inner_text()
    nav('home')
    assert 'D:' in page.locator('.drive-name').inner_text()
    nav('files')
    page.locator('#webFiles').set_input_files([str(base/'Web/orbit.ico'),str(base/'Web/index.html')])
    assert page.locator('#main .listrow').count()==2
    assert page.locator('.type-icon').first.inner_text()=='ICO'
    check("files",1180,735)
    act('remove')
    assert page.locator('#main .listrow').count()==1
    assert page.locator('[data-act=image]').is_disabled()
    page.locator('#webFiles').set_input_files([str(base/'Web/orbit.png')])
    assert not page.locator('[data-act=image]').is_disabled()
    page.select_option('#outputEdge','1920')
    page.locator('#outputQuality').press('Home')
    assert page.locator('#quality').inner_text()=='40%'
    page.select_option('#outputFormat','png')
    assert not page.locator('#outputQuality').count()
    assert page.locator('#outputEdge').input_value()=='1920'
    check("image-tools",1180,735)
    nav('clipboard')
    page.fill('#draft','<test> & 普通文字')
    assert page.locator('#chars').inner_text()=='13 字符'
    act('collect')
    assert page.locator('.snippet pre').inner_text()=='<test> & 普通文字'
    act('discard')
    nav('settings')
    click('[data-accent="mint"]')
    act('motion')
    act('collapse')
    check("settings",1030,710)
    nav('workspace')
    assert page.locator('h1').inner_text()=='窗口布局'
    page.evaluate("""()=>{S.layouts=[{at:Date.now(),count:3,id:'test',apps:['项目文件','编辑器','文档'],
        preview:{width:1920,height:1080,rects:[[25,30,580,1010],[630,30,1250,1010],[360,190,840,680]]}}];paint()}""")
    assert page.locator('.layout-map rect').count()==3
    check("workspace",1100,720)
    for key in ['home','disk','files','performance','clipboard','settings','workspace']:
        nav(key)
        page.set_viewport_size({"width":780,"height":555})
        page.wait_for_timeout(60)
        assert page.locator('main').evaluate("(e)=>e.scrollWidth<=e.clientWidth+2"),key
    print('脚本异常',errors)
    assert not errors
    browser.close()
