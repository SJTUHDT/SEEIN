// UI-only QA server: all layout writes stay in memory; application launches are blocked.
// Pass the independent preview's project directory, never an installation directory.
import {createServer} from 'node:http';
import {readFile} from 'node:fs/promises';
import {resolve,sep,extname} from 'node:path';
const root=resolve(process.argv[2]);
const bridge=JSON.parse((await readFile(resolve(root,'bridge-config.js'),'utf8')).split('=')[1].replace(/;\s*$/,''));
const original=await (await fetch(bridge.origin+'api/state?token='+bridge.token)).json();
const catalog=await (await fetch(bridge.origin+'api/apps?token='+bridge.token)).json();
const tray=await (await fetch(bridge.origin+'api/apps/tray?token='+bridge.token)).json();
// Read the real host palette for a dark-mode fixture without changing user settings.
const dark=process.argv.includes('--dark');
let themeStyle='';
if(dark){
  original.appearance={...original.appearance,dark:true};
  const theme=await readFile(new URL('../../../../src/Seein.Tray/Styles/Theme.Dark.xaml',import.meta.url),'utf8');
  const colors=Object.fromEntries([...theme.matchAll(/<SolidColorBrush x:Key="([^"]+)" Color="(#[A-Fa-f0-9]+)"/g)].map(m=>[m[1],m[2].length===9?'#'+m[2].slice(3)+m[2].slice(1,3):m[2]]));
  const keys={window:'WindowBrush',panel:'PanelBrush','panel-alt':'PanelAltBrush',text:'TextBrush',muted:'MutedTextBrush',stroke:'CardStrokeBrush','control-stroke':'ControlStrokeBrush',button:'ButtonBrush',hover:'HoverBrush',selected:'AccentSoftBrush',accent:'AccentFillBrush','accent-text':'AccentTextBrush'};
  themeStyle='<style>:root{'+Object.entries(keys).map(([key,name])=>'--host-'+key+':'+colors[name]+';').join('')+'}</style>';
}
let origin;
const dockFixture=process.argv.includes('--dock-fixture');
const fixtureApp=catalog.apps.find(app=>app.name==='记事本')||catalog.apps.find(app=>!original.config.items.includes(app.id));
const fixtureTasks=[{id:'seein',windows:[{handle:'101',pid:1,title:'SEEIN 示例窗口一',active:true,minimized:false},{handle:'102',pid:1,title:'SEEIN 示例窗口二',active:false,minimized:true}]},{id:'steam',windows:[{handle:'103',pid:2,title:'Steam 示例窗口',active:false,minimized:false}]},{id:fixtureApp.id,name:fixtureApp.name,windows:[{handle:'104',pid:3,title:'未固定的示例窗口',active:false,minimized:false}]}];
const dockRequests=[];
const motionReports=[];
const powerRequests=[];
const trayRequests=[];
const launchFrames=[];
fixtureTasks.push({id:'files',windows:[{handle:'201',pid:9,title:'文件',active:true,minimized:false},{handle:'202',pid:9,title:'文件背景',active:false,minimized:false}]});
const server=createServer(async(req,res)=>{
  try{
    const url=new URL(req.url,origin);res.setHeader('Content-Type','application/json');
    if(url.pathname==='/bridge-config.js'){res.setHeader('Content-Type','text/javascript');res.end('window.__SEEIN_BRIDGE__='+JSON.stringify({origin,token:'qa'})+';');return;}
    if(url.pathname==='/api/config'&&req.method==='POST'){let body='';for await(const chunk of req)body+=chunk;original.config=JSON.parse(body);res.end(JSON.stringify(original));return;}
    if(url.pathname==='/api/state'){res.end(JSON.stringify(original));return;}
    if(url.pathname==='/api/apps'){res.end(JSON.stringify({...catalog,selected:original.config.applications}));return;}
    if(url.pathname==='/api/apps/power'){let body='';for await(const chunk of req)body+=chunk;powerRequests.push(JSON.parse(body));res.end('{"ok":true}');return;}
    if(url.pathname==='/api/apps/tray'){if(req.method==='GET'){res.end(JSON.stringify(tray));return;}let body='';for await(const chunk of req)body+=chunk;trayRequests.push({at:Date.now(),...JSON.parse(body)});res.end('{"ok":true}');return;}
    if(url.pathname==='/api/diagnostics/fixture-luminance'){let body='';for await(const chunk of req)body+=chunk;original.dockLuminance=JSON.parse(body).value;res.end('{"ok":true}');return;}
    if(url.pathname==='/api/diagnostics/fixture-tray'){res.end(JSON.stringify({requests:trayRequests}));return;}
    if(url.pathname==='/api/diagnostics/fixture-power'){res.end(JSON.stringify({requests:powerRequests}));return;}
    if(url.pathname==='/api/diagnostics/fixture-launch-frame'){let body='';for await(const chunk of req)body+=chunk;launchFrames.push(JSON.parse(body));res.end('{"ok":true}');return;}
    if(url.pathname==='/api/diagnostics/fixture-launch'){res.end(JSON.stringify({frames:launchFrames}));return;}
    if(url.pathname==='/api/dock/windows'&&dockFixture){res.end(JSON.stringify({items:fixtureTasks}));return;}
    if(url.pathname==='/api/dock/activate'&&dockFixture){res.end('{"ok":true}');return;}
    if(url.pathname==='/api/dock/preview'&&dockFixture){let body='';for await(const chunk of req)body+=chunk;dockRequests.push(JSON.parse(body));res.end('{"native":true,"shown":true}');return;}
    if(url.pathname==='/api/action'&&dockFixture){let body='';for await(const chunk of req)body+=chunk;dockRequests.push({path:'action',...JSON.parse(body)});res.end('{"ok":true}');return;}
    if(url.pathname==='/api/diagnostics/fixture-dock'&&dockFixture){res.end(JSON.stringify({requests:dockRequests}));return;}
    if(url.pathname==='/api/diagnostics/fixture-motion'&&dockFixture){res.end(JSON.stringify({reports:motionReports}));return;}
    if(url.pathname==='/api/diagnostics/client'&&dockFixture){let body='';for await(const chunk of req)body+=chunk;const record=JSON.parse(body);if(record.client==='dock-presence'){motionReports.push(record);if(motionReports.length>12)motionReports.shift();}res.end('{"ok":true}');return;}
    if(url.pathname==='/api/diagnostics/fixture-running'&&dockFixture){let body='';for await(const chunk of req)body+=chunk;const state=JSON.parse(body);fixtureTasks.find(t=>t.id===fixtureApp.id).windows=state.visible?[{handle:'104',pid:3,title:'未固定的示例窗口',active:false,minimized:false}]:[];res.end('{"ok":true}');return;}
    if(url.pathname==='/api/apps/open'){res.statusCode=409;res.end(JSON.stringify({error:'隔离检查不启动外部应用'}));return;}
    if(url.pathname==='/api/wallpapers/select'&&req.method==='POST'){let body='';for await(const chunk of req)body+=chunk;const selection=JSON.parse(body);original.config.wallpaperId=selection.id;original.background={...original.background,id:selection.id,options:selection.options};res.end(JSON.stringify(original));return;}
    if(req.method==='POST'){res.end('{"ok":true}');return;}
    if(url.pathname.startsWith('/api/')){url.searchParams.set('token',bridge.token);const r=await fetch(bridge.origin+url.pathname.slice(1)+url.search);res.setHeader('Content-Type',r.headers.get('content-type')||'image/png');res.end(Buffer.from(await r.arrayBuffer()));return;}
    const file=resolve(root,'.'+decodeURIComponent(url.pathname==='/'?'/index.html':url.pathname));if(!file.startsWith(root+sep))throw Error('Invalid path');
    const types={'.html':'text/html','.js':'text/javascript','.css':'text/css','.png':'image/png','.jpg':'image/jpeg','.ico':'image/x-icon'};res.setHeader('Content-Type',types[extname(file)]||'application/octet-stream');let data=await readFile(file);
    if(extname(file)==='.html'){
      data=data.toString('utf8');if(dark)data=data.replace('</head>',themeStyle+'</head>').replace('<html lang="zh-CN">','<html lang="zh-CN" data-host-theme="dark">');
      if(dockFixture)data=data.replace('</body>',`<script>
        const listeners=new Set();window.chrome=window.chrome||{};window.chrome.webview={addEventListener:(type,fn)=>listeners.add(fn),removeEventListener:(type,fn)=>listeners.delete(fn),postMessage:message=>{if(message.type==='dock-launch-frame')fetch('/api/diagnostics/fixture-launch-frame',{method:'POST',body:JSON.stringify({...message,at:performance.now(),iconPresent:!!document.querySelector('[data-dock-id="${fixtureApp.id}"]')})});}};
        window.qaLaunch=()=>{for(const fn of listeners)fn({data:{type:'dock-launching',id:'${fixtureApp.id}',name:'启动时序夹具',nonce:'fixture-'+Date.now()}});};
      </script><aside style="position:fixed;left:12px;top:70px;z-index:9999;background:white;padding:8px"><button onclick="window.qaLaunch()">开始启动夹具</button><button onclick="fetch('/api/diagnostics/fixture-running',{method:'POST',body:JSON.stringify({visible:true})}).then(()=>{for(const fn of listeners)fn({data:{type:'dock-windows-changed'}});})">添加运行窗口夹具</button><button onclick="fetch('/api/diagnostics/fixture-running',{method:'POST',body:JSON.stringify({visible:false})}).then(()=>{for(const fn of listeners)fn({data:{type:'dock-windows-changed'}});})">关闭运行窗口夹具</button></aside></body>`);
    }res.end(data);
  }catch(e){res.statusCode=500;res.end(JSON.stringify({error:e.message}));}
});
server.listen(0,'127.0.0.1',()=>{origin='http://127.0.0.1:'+server.address().port+'/';console.log(origin);});
setTimeout(()=>server.close(()=>process.exit()),15*60*1000).unref();
