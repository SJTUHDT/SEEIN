import React, { useEffect, useRef, useState } from 'react';
import { LockClosed24Regular, WeatherMoon24Regular, Power24Regular, ArrowCounterclockwise24Regular } from '@fluentui/react-icons';
import { api } from './api.js';

const actions=[['lock','锁定',LockClosed24Regular],['sleep','睡眠',WeatherMoon24Regular],['shutdown','关机',Power24Regular],['restart','重启',ArrowCounterclockwise24Regular]];
export function PowerMenu({onError}) {
  const [open,Open]=useState(false),[busy,Busy]=useState(false),root=useRef(),button=useRef();
  useEffect(()=>{
    if(!open)return;
    const close=e=>{if(!root.current?.contains(e.target))Open(false);};
    const key=e=>{
      if(e.key==='Escape'){e.preventDefault();e.stopImmediatePropagation();Open(false);button.current?.focus();}
      if(['ArrowDown','ArrowUp','Home','End'].includes(e.key)){
        e.preventDefault();const items=[...root.current.querySelectorAll('[role=menuitem]')],i=items.indexOf(document.activeElement);
        items[e.key==='Home'?0:e.key==='End'?items.length-1:(i+(e.key==='ArrowUp'?-1:1)+items.length)%items.length]?.focus();
      }
    };
    const reset=()=>Open(false),message=e=>{if(e.data?.type==='reveal')Open(false);};
    document.addEventListener('pointerdown',close);window.addEventListener('keydown',key,true);window.addEventListener('blur',reset);window.chrome?.webview?.addEventListener('message',message);
    return()=>{document.removeEventListener('pointerdown',close);window.removeEventListener('keydown',key,true);window.removeEventListener('blur',reset);window.chrome?.webview?.removeEventListener('message',message);};
  },[open]);
  async function execute(action){if(busy)return;Busy(true);Open(false);try{await api('apps/power',{action});}catch(e){onError(e.message);}finally{Busy(false);}}
  return <span className="power-menu-host" ref={root} onPointerDown={e=>e.stopPropagation()}>
    <button ref={button} aria-label="电源" title="电源" aria-haspopup="menu" aria-expanded={open} disabled={busy} onClick={()=>Open(!open)} onKeyDown={e=>{if(e.key==='ArrowDown'){e.preventDefault();Open(true);requestAnimationFrame(()=>root.current?.querySelector('[role=menuitem]')?.focus());}}}><Power24Regular /></button>
    {open&&<div className="fluent-popup power-menu" role="menu" aria-label="电源操作">{actions.map(([id,label,Icon])=><button key={id} role="menuitem" onClick={()=>execute(id)}><Icon />{label}</button>)}</div>}
  </span>;
}
