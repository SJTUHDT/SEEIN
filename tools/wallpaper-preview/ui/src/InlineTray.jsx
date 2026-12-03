import React,{useEffect,useState,useRef} from 'react';
import {api,bridge} from './api.js';

export function InlineTray({onError}) {
  const [icons,Icons]=useState([]),[error,Error]=useState(''),timer=useRef();
  useEffect(()=>{
    let alive=true,running=false,again=false;
    async function read(){
      if(document.hidden)return;
      if(running){again=true;return;}running=true;
      try{const result=await api('apps/tray');if(alive){Icons(old=>JSON.stringify(old)===JSON.stringify(result.items)?old:result.items||[]);Error(result.error||'');}}
      catch(e){if(alive)Error(e.message);}finally{running=false;if(again&&alive){again=false;schedule();}}
    }
    function schedule(){clearTimeout(timer.current);timer.current=setTimeout(read,120);}
    const message=e=>{if(['tray-changed','reveal'].includes(e.data?.type))schedule();if(e.data?.type==='tray-action-error')onError(e.data.message);};
    window.chrome?.webview?.addEventListener('message',message);
    document.addEventListener('visibilitychange',schedule);read();
    return()=>{alive=false;clearTimeout(timer.current);document.removeEventListener('visibilitychange',schedule);window.chrome?.webview?.removeEventListener('message',message);};
  },[]);
  async function invoke(event,icon,action){
    event.preventDefault();const r=event.currentTarget.getBoundingClientRect();
    const request={id:icon.id,action,anchor:{x:r.x,y:r.y,width:r.width,height:r.height,viewWidth:innerWidth,viewHeight:innerHeight}};
    if(window.chrome?.webview){window.chrome.webview.postMessage({type:'tray-action',...request});return;}
    try{await api('apps/tray',request);}
    catch(e){onError(e.message);}
  }
  return <section className="inline-tray" aria-label="系统托盘">
    <span className="inline-tray-label">托盘</span>
    <div className="inline-tray-icons">
      {icons.map(icon=><button key={icon.id} title={icon.name} aria-label={icon.name} onClick={e=>invoke(e,icon,'click')} onDoubleClick={e=>invoke(e,icon,'double')} onContextMenu={e=>invoke(e,icon,'context')}><img src={`${bridge.origin}api/apps/tray-image?token=${bridge.token}&id=${icon.image}`} alt="" draggable="false"/></button>)}
      {!icons.length&&<span className="inline-tray-status">{error||'正在读取托盘图标…'}</span>}
    </div>
  </section>;
}
