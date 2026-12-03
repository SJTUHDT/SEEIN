import {useDockInk} from "./useDockInk.js";
import React, { memo, useEffect, useLayoutEffect, useRef, useState } from "react";
import {
  Add24Regular,
  Dismiss24Regular,
  Checkmark24Regular,
  Desktop24Regular,
  Flash24Regular,
  Globe24Regular,
  Apps24Regular,
  PinOff24Regular,
  Pin24Regular,
} from "@fluentui/react-icons";
import { api, assetUrl, useApplications } from "./api.js";
import {
  useReflowMotion,
  nearestSlot,
  DRAG_HOLD_MS,
  passedDragSlop,
} from "./dragMotion.js";
import { wallpaperAsset } from "./Wallpapers.jsx";
import { ApplicationIcon, nameOf } from "./icons.jsx";
import { dockOrder, pinnedOrder, isPopupEntry, dockCommand } from "./dockModel.mjs";
import {
  clockText,
  dockLeft,
  dockScale,
  positionWithin,
  widgetKinds,
  moveBefore,
} from "./layout.mjs";

export function WidgetContent({ widget, metrics, connected }) {
  const info = widgetKinds[widget.kind],
    live = connected && metrics.connected,
    values = metrics.values || {};
  const read = (k) =>
    live && typeof values[k] === "number" ? values[k] : null;
  let value = read(info.key),
    caption = info.subtitle,
    unit = info.unit;
  if (widget.kind === "power") value = live ? metrics.watts : null;
  if (widget.kind === "energy")
    value = live && metrics.todayWh != null ? metrics.todayWh / 1000 : null;
  if (widget.kind === "network")
    value =
      read("network.down.bps") != null
        ? read("network.down.bps") / 1048576
        : null;
  const text =
    value == null
      ? "—"
      : widget.kind === "energy"
        ? value.toFixed(3)
        : widget.kind === "network"
          ? value.toFixed(2)
          : Math.round(value);
  const Icon =
    widget.kind === "network"
      ? Globe24Regular
      : ["energy", "power"].includes(widget.kind)
        ? Flash24Regular
        : Desktop24Regular;
  return (
    <>
      <div className="widget-heading">
        <Icon />
        <span>{info.name}</span>
        <i className={live ? "sensor-dot online" : "sensor-dot"} />
      </div>
      <div className="widget-number">
        {text}
        <small>{unit}</small>
      </div>
      <div className="widget-caption">
        {widget.kind === "network"
          ? `上传 ${read("network.up.bps") == null ? "—" : (read("network.up.bps") / 1048576).toFixed(2)} MB/s`
          : info.temp
            ? `${read(info.temp) == null ? "—" : Math.round(read(info.temp))} °C · ${caption}`
            : caption}
      </div>
      {info.key && widget.kind !== "network" && (
        <div className="widget-meter">
          <i
            style={{
              width: `${Math.max(0, Math.min(100, value ?? 0))}%`,
              background: info.accent,
            }}
          />
        </div>
      )}
      {widget.size === "medium" && (
        <div className="widget-detail">
          {live ? "由 SEEIN 实时更新" : "等待 SEEIN 监控连接"}
        </div>
      )}
    </>
  );
}

const Dock = memo(function Dock({ config, assets, notify, change, appearance }) {
  const nativeEdge = new URLSearchParams(location.search).get("view") === "dock";
  const catalog = useApplications(
      config.items.some((id) => id.startsWith("app-")),
    ),
    ref = useRef(),
    nodes = useRef([]),
    mouse = useRef(null),
    raf = useRef(0),
    scales = useRef([]),
    cfg = useRef(config),
    [viewport, V] = useState(innerWidth),
    [near, N] = useState(false),
    [edgeVisible, EdgeVisible] = useState(false),
    [sliding, Sliding] = useState(false),
    gesture = useRef(null),
    suppress = useRef(false),
    [arranging, A] = useState(false),
    [draftItems, DI] = useState(null),
    [dockGhost, DG] = useState(null),
    [context, Context] = useState(null),
    [tasks, Tasks] = useState({}),
    [taskNames, TaskNames] = useState({}),
    [pendingLaunches, PendingLaunches] = useState({}),
    pendingLaunchRef = useRef({}),
    launchAcknowledged = useRef(new Set()),
    [taskExits, TaskExits] = useState([]),
    taskSnapshot = useRef(),
    presenceAnimations = useRef([]),
    presenceFrame = useRef(0),
    presenceEpoch = useRef(0),
    exitTimer = useRef(),
    [previewOpen, PreviewOpen] = useState(false),
    hoverTimer = useRef(),
    hoverId = useRef(null),
    taskAnimations = useRef(new Map()),
    motionRef = useRef(),
    captureMotion = useReflowMotion(),
    landingTimer = useRef();
  const items = draftItems || dockOrder(config.items, [...new Set([...Object.keys(tasks).filter(id=>tasks[id].length>0),...Object.keys(pendingLaunches)])]);
  const label = id => taskNames[id] || pendingLaunches[id]?.name || nameOf(id, catalog.apps);
  const exposed = !config.autoHide || (nativeEdge ? edgeVisible : near) || !!context || previewOpen || arranging;
  useLayoutEffect(()=>{Sliding(true);const timer=setTimeout(()=>Sliding(false),280);return()=>clearTimeout(timer);},[exposed]);
  useEffect(()=>{const listener=e=>{if(e.data?.type==="dock-edge-state")EdgeVisible(!!e.data.visible);};window.chrome?.webview?.addEventListener("message",listener);return()=>window.chrome?.webview?.removeEventListener("message",listener);},[]);
  const snapshotTasks=()=>{
    if(!ref.current)return;
    taskSnapshot.current={dock:ref.current.getBoundingClientRect(),nodes:new Map([...ref.current.querySelectorAll('[data-dock-id]')].map(e=>{const r=e.getBoundingClientRect();return[e.dataset.dockId,{x:r.x,y:r.y,width:r.width,height:r.height,opacity:+getComputedStyle(e).opacity}]}))};
  };
  useLayoutEffect(()=>{
    const previous=taskSnapshot.current;if(!previous||!ref.current)return;taskSnapshot.current=null;
    const next=new Map([...ref.current.querySelectorAll('[data-dock-id]')].map(e=>[e.dataset.dockId,e]));
    if(previous.nodes.size===next.size&&[...previous.nodes.keys()].every(id=>next.has(id)))return;
    const reduced=matchMedia('(prefers-reduced-motion: reduce)').matches;
    const epoch=++presenceEpoch.current;
    presenceAnimations.current.forEach(a=>a.cancel());
    for(const node of next.values())node.style.opacity='';
    const now=ref.current.getBoundingClientRect();
    const nextRects=new Map([...next].map(([id,node])=>[id,node.getBoundingClientRect()]));
    const removed=[...previous.nodes].filter(([id])=>!next.has(id));
    clearTimeout(exitTimer.current);TaskExits(reduced?[]:removed.map(([id,r])=>({id,x:r.x,y:r.y,width:r.width,height:r.height,opacity:r.opacity})));
    cancelAnimationFrame(presenceFrame.current);presenceFrame.current=0;
    if(reduced)return;
    const timing={duration:240,easing:'cubic-bezier(.22,.8,.2,1)'};
    const animations=[ref.current.animate([{left:previous.dock.x+'px',width:previous.dock.width+'px'},{left:now.x+'px',width:now.width+'px'}],timing)];
    for(const [id,node] of next){
      const old=previous.nodes.get(id),r=nextRects.get(id);
      if(!old){
        // Animate immediately, never hold a new entry invisible while decoding its icon.
        animations.push(node.animate([{opacity:0,scale:.65,translate:'0 8px'},{opacity:1,scale:1,translate:'0 0'}],timing));
      }
      else{const dx=(old.x-previous.dock.x)-(r.x-now.x),dy=(old.y-previous.dock.y)-(r.y-now.y),scale=old.width/r.width;if(Math.abs(dx)+Math.abs(dy)>.5||old.opacity<.999||Math.abs(scale-1)>.01)animations.push(node.animate([{translate:`${dx}px ${dy}px`,opacity:old.opacity,scale},{translate:'0 0',opacity:1,scale:1}],timing));}
    }
    presenceAnimations.current=animations;
    cancelAnimationFrame(presenceFrame.current);
    const until=performance.now()+260;
    const samples=[],entered=[...next.keys()].filter(id=>!previous.nodes.has(id));
    const notifyFrame=()=>{const box=ref.current.getBoundingClientRect(),enterNode=next.get(entered[0]),exitNode=document.querySelector('.dock-task-exit');samples.push({x:box.x,width:box.width,enterOpacity:enterNode?+getComputedStyle(enterNode).opacity:null,exitOpacity:exitNode?+getComputedStyle(exitNode).opacity:null});window.dispatchEvent(new Event('seein-dock-motion'));if(performance.now()<until)presenceFrame.current=requestAnimationFrame(notifyFrame);else{presenceFrame.current=0;api('dock/layout',{entries:[...ref.current.querySelectorAll('[data-dock-id]')].map(e=>({id:e.dataset.dockId,anchor:anchorOf(e)}))}).catch(()=>{});api('diagnostics/client',{client:'dock-presence',entered,removed:removed.map(([id])=>id),samples}).catch(()=>{});}};
    presenceFrame.current=requestAnimationFrame(notifyFrame);
    exitTimer.current=setTimeout(()=>TaskExits([]),240);
  });
  useEffect(()=>()=>{clearTimeout(exitTimer.current);cancelAnimationFrame(presenceFrame.current);presenceAnimations.current.forEach(a=>a.cancel());},[]);
  useLayoutEffect(()=>{
    const waiting=Object.values(pendingLaunches).filter(p=>p.nonce&&!launchAcknowledged.current.has(p.nonce));
    if(!waiting.length)return;
    let second;const frame=requestAnimationFrame(()=>{second=requestAnimationFrame(()=>{for(const p of waiting){launchAcknowledged.current.add(p.nonce);window.chrome?.webview?.postMessage({type:'dock-launch-frame',nonce:p.nonce});}if(launchAcknowledged.current.size>100)launchAcknowledged.current=new Set(waiting.map(p=>p.nonce));});});
    return()=>{cancelAnimationFrame(frame);cancelAnimationFrame(second);};
  },[pendingLaunches]);
  const anchorOf = element => {const r=element.getBoundingClientRect();return {x:r.x,y:r.y,width:r.width,height:r.height,viewWidth:innerWidth,viewHeight:innerHeight};};
  const hidePreview = () => {clearTimeout(hoverTimer.current);hoverId.current=null;PreviewOpen(false);api("dock/preview",{show:false}).catch(()=>{});};
  async function showPreview(id,element,explicit=false){
    if(isPopupEntry(id)||!tasks[id]?.length||gesture.current?.active)return;
    try{await api("dock/preview",{show:true,id,anchor:anchorOf(element),explicit});}catch(error){if(explicit)notify(error.message);}
  }
  function hover(id,element){clearTimeout(hoverTimer.current);hoverId.current=id;if(!tasks[id]?.length||gesture.current)return;showPreview(id,element);}
  function taskMotion(id,kind){
    if(matchMedia("(prefers-reduced-motion: reduce)").matches)return;
    const visual=nodes.current[items.indexOf(id)]?.firstElementChild;if(!visual)return;
    taskAnimations.current.get(id)?.cancel();
    const launch=kind==="launch";
    const motion=visual.animate(launch?[{translate:"0 0"},{translate:"0 -11px",offset:.3},{translate:"0 0",offset:.58},{translate:"0 -4px",offset:.78},{translate:"0 0"}]:[{translate:"0 0",scale:1},{translate:kind==="minimize"?"0 4px":"0 -4px",scale:.92,offset:.4},{translate:"0 0",scale:1}],{duration:launch?520:230,easing:"cubic-bezier(.22,.7,.25,1)"});
    taskAnimations.current.set(id,motion);motion.onfinish=()=>taskAnimations.current.delete(id);
  }
  motionRef.current=taskMotion;
  useEffect(()=>{
    const reset=()=>{const g=gesture.current;if(g){clearTimeout(g.timer);cancelAnimationFrame(g.frame);if(ref.current?.hasPointerCapture(g.pointer))ref.current.releasePointerCapture(g.pointer);if(g.id==="allapps")api("apps/dock-release",{}).catch(()=>{});}gesture.current=null;suppress.current=false;clearTimeout(landingTimer.current);A(false);DI(null);DG(null);Context(null);mouse.current=null;N(false);hidePreview();wake();};
    const listener=e=>{if(e.data?.type==="desktop-input-reset")reset();if(e.data?.type==="dock-preview-state")PreviewOpen(!!e.data.visible);if(e.data?.type==="dock-window-command"&&e.data.action==="activate")motionRef.current?.(e.data.id,"restore");if(e.data?.type==="dock-window-error")notify(e.data.message);};
    window.chrome?.webview?.addEventListener("message",listener);
    const dismiss=()=>hidePreview();window.addEventListener("resize",dismiss);window.addEventListener("blur",reset);
    return()=>{clearTimeout(hoverTimer.current);for(const motion of taskAnimations.current.values())motion.cancel();window.chrome?.webview?.removeEventListener("message",listener);window.removeEventListener("resize",dismiss);window.removeEventListener("blur",reset);};
  },[]);
  useEffect(() => {
    let alive=true,busy=false,again=false,signature='';const expiry=new Map();
    const removePending=id=>{if(!pendingLaunchRef.current[id])return;snapshotTasks();const next={...pendingLaunchRef.current};delete next[id];pendingLaunchRef.current=next;PendingLaunches(next);clearTimeout(expiry.get(id));expiry.delete(id);};
    const poll=async()=>{if(busy){again=true;return;}if(document.hidden)return;busy=true;try{const data=await api("dock/windows");if(alive){const key=JSON.stringify(data.items);const tasks=Object.fromEntries(data.items.map(item=>[item.id,item.windows]));if(key!==signature){signature=key;snapshotTasks();Tasks(tasks);TaskNames(Object.fromEntries(data.items.filter(item=>item.name).map(item=>[item.id,item.name])));}for(const id of Object.keys(pendingLaunchRef.current))if(tasks[id]?.length||pendingLaunchRef.current[id].until<Date.now())removePending(id);}}catch{}finally{busy=false;if(again&&alive){again=false;poll();}}};
    const message=e=>{const data=e.data;if(data?.type==='dock-windows-changed')poll();if(data?.type==='dock-launch-failed')removePending(data.id);if(data?.type==='dock-launching'){snapshotTasks();const next={...pendingLaunchRef.current,[data.id]:{...data,until:Date.now()+15000}};pendingLaunchRef.current=next;PendingLaunches(next);clearTimeout(expiry.get(data.id));expiry.set(data.id,setTimeout(()=>removePending(data.id),15000));}};
    poll();const timer=setInterval(poll,5000);document.addEventListener("visibilitychange",poll);window.chrome?.webview?.addEventListener('message',message);
    return()=>{alive=false;clearInterval(timer);for(const timer of expiry.values())clearTimeout(timer);document.removeEventListener("visibilitychange",poll);window.chrome?.webview?.removeEventListener('message',message);};
  }, [config.items.join("|")]);
  useEffect(() => {
    if (!context) return;
    const close = (e) => { if (e.key === "Escape") Context(null); };
    const blur = () => Context(null);
    window.addEventListener("keydown", close);
    window.addEventListener("blur", blur);
    return () => { window.removeEventListener("keydown", close); window.removeEventListener("blur", blur); };
  }, [context]);
  const size = Math.min(
    config.size,
    Math.max(
      16,
      (viewport - 64 - Math.max(0, items.length - 1) * config.gap) /
        Math.max(1, items.length),
    ),
  );
  useEffect(()=>{const frame=requestAnimationFrame(()=>{if(ref.current)api("dock/layout",{entries:[...ref.current.querySelectorAll("[data-dock-id]")].map(element=>({id:element.dataset.dockId,anchor:anchorOf(element)}))}).catch(()=>{});});return()=>cancelAnimationFrame(frame);},[items.join("|"),viewport,size,config.gap,config.bottom,config.x]);
  cfg.current = { ...config, items, size };
  const total =
      items.length * size + Math.max(0, items.length - 1) * config.gap + 24,
    left = dockLeft(viewport, total, config.x);
  function animate() {
    const c = cfg.current,
      b = ref.current?.getBoundingClientRect();
    let more = false;
    nodes.current.forEach((el, i) => {
      if (!el || !b) return;
      const distance = mouse.current
        ? Math.hypot(
            mouse.current.x - (b.left + 12 + c.size / 2 + i * (c.size + c.gap)),
            mouse.current.y - (b.bottom - 12 - c.size / 2),
          )
        : Infinity;
      const target =
          c.hover && !gesture.current?.active
            ? dockScale(distance, c.radius, c.zoom)
            : 1,
        now = scales.current[i] ?? 1,
        next =
          Math.abs(target - now) < 0.001 ? target : now + (target - now) * 0.24;
      more ||= Math.abs(next - target) > 0.001;
      scales.current[i] = next;
      const transform=`scale(${next})`;if(el.style.transform!==transform)el.style.transform=transform;
    });
    raf.current = more ? requestAnimationFrame(animate) : 0;
    if (!more && mouse.current && Math.max(...scales.current) > 1.01) {
      api("diagnostics/client", {
        client: "dock-" + location.protocol,
        kind: "dock",
        protocol: location.protocol,
        maximum: Math.max(...scales.current),
        configuredZoom: c.zoom,
        at: new Date().toISOString(),
      }).catch(() => {});
    }
  }
  function wake() {
    if (!raf.current) raf.current = requestAnimationFrame(animate);
  }
  useEffect(() => {
    wake();
  }, [config, viewport, draftItems,items.join('|')]);
  useEffect(() => {
    const move = (e) => {
        mouse.current = { x: e.clientX, y: e.clientY };
        const b = ref.current?.getBoundingClientRect();
        N(
          !!b &&
            e.clientX > b.left - 55 &&
            e.clientX < b.right + 55 &&
            e.clientY > b.top - 65,
        );
        wake();
      },
      out = (e) => {
        if (e.relatedTarget) return;
        mouse.current = null;
        N(false);
        wake();
      },
      resize = () => V(innerWidth);
    window.addEventListener("pointermove", move, { passive: true });
    window.addEventListener("pointerout", out);
    window.addEventListener("resize", resize);
    return () => {
      window.removeEventListener("pointermove", move);
      window.removeEventListener("pointerout", out);
      window.removeEventListener("resize", resize);
      cancelAnimationFrame(raf.current);
      clearTimeout(gesture.current?.timer);
      clearTimeout(landingTimer.current);
      cancelAnimationFrame(gesture.current?.frame);
    };
  }, []);
  function down(e, id) {
    if (e.button !== 0 || dockGhost?.landing) return;
    Context(null);
    hidePreview();
    if(!config.items.includes(id)||id==="downloads"||id==="trash")return;
    const r = e.currentTarget.getBoundingClientRect();
    const g = {
      id,
      x: e.clientX,
      y: e.clientY,
      node: e.currentTarget,
      pointer: e.pointerId,
      active: false,
      moved: false,
      current: [...items],
      start: [...items],
      slot: items.indexOf(id),
      movableCount: config.items.filter(item=>item!=="downloads"&&item!=="trash").length,
      rects: [...ref.current.children].map((n) => n.getBoundingClientRect()),
      offsetX: e.clientX - (r.left + r.width / 2),
      offsetY: e.clientY - (r.top + r.height / 2),
    };
    gesture.current = g;
    suppress.current = false;
    if (id === "allapps") api("apps/dock-press", {}).catch(() => {});
    g.timer = setTimeout(() => {
      if (gesture.current !== g) return;
      g.active = true;
      suppress.current = true;
      A(true);
      ref.current.setPointerCapture(g.pointer);
      DG({ id, x: r.left + r.width / 2, y: r.top + r.height / 2 });
      wake();
    }, DRAG_HOLD_MS);
  }
  function drag(e) {
    const g = gesture.current;
    if (!g) return;
    if (!g.active) {
      if (passedDragSlop(g, e.clientX, e.clientY)) {
        clearTimeout(g.timer);
        suppress.current = true;
      }
      return;
    }
    g.moved ||= passedDragSlop(g, e.clientX, e.clientY);
    if (!g.moved) return;
    g.last = { x: e.clientX - g.offsetX, y: e.clientY - g.offsetY };
    if (!g.frame)
      g.frame = requestAnimationFrame(() => {
        g.frame = 0;
        DG((old) => (old ? { ...old, ...g.last } : old));
      });
    const slot = Math.min(g.movableCount-1,nearestSlot(g.rects, e.clientX, e.clientY, 0, true));
    if (slot >= 0 && slot !== g.slot) {
      g.slot = slot;
      captureMotion(ref.current, g.id);
      g.current = moveBefore(g.current, g.id, g.current[slot]);
      DI([...g.current]);
    }
  }
  function up(e) {
    const g = gesture.current;
    if (!g) return;
    if (g.id === "allapps") api("apps/dock-release", {}).catch(() => {});
    clearTimeout(g.timer);
    cancelAnimationFrame(g.frame);
    gesture.current = null;
    A(false);
    wake();
    if (!g.active) return;
    if (!g.moved) {
      DI(null);
      DG(null);
      return;
    }
    if (e?.type === "pointercancel") {
      DI(null);
      DG(null);
      return;
    }
    change({ items: pinnedOrder(g.current,config.items) });
    const r = g.rects[g.current.indexOf(g.id)];
    DG((old) => ({
      ...old,
      x: r.left + r.width / 2,
      y: r.top + r.height / 2,
      landing: true,
    }));
    landingTimer.current = setTimeout(() => {
      DG(null);
      DI(null);
    }, 180);
  }
  async function activate(id, window, toggle=false) {
    hidePreview();taskMotion(id,toggle&&window.active?"minimize":"restore");
    try { const element=ref.current?.querySelector(`[data-dock-id="${id}"]`);await api("dock/activate",{id,handle:window.handle,toggle,anchor:element?anchorOf(element):undefined}); }
    catch(error){notify(error.message);}
    Context(null);
  }
  async function togglePin(id) {
    if(config.items.includes(id))change({items:config.items.filter(item=>item!==id)});
    else try {await api("dock/pin",{id});change({items:pinnedOrder([...config.items,id],[...config.items,id])});}catch(error){notify(error.message);}
    Context(null);
  }
  if (!items.length) return null;
  return (
    <>
      {!nativeEdge && config.autoHide && <div
        className="dock-reveal"
        style={{ left:0, width:"100%", height:2 }}
        onPointerEnter={() => N(true)}
      />}
      <nav
        ref={ref}
        className={
          "dock " +
          (arranging ? "dock-arranging " : "") +
          (!exposed ? "dock-hidden " : "") + (sliding ? "dock-sliding" : "")
        }
        data-auto-hide={config.autoHide}
        data-dock-hold={!!context || previewOpen || arranging}
        aria-label="桌面快捷入口"
        onPointerMove={drag}
        onPointerUp={up}
        onPointerCancel={up}
        style={{
          left,
          bottom: config.bottom,
          "--dock-bottom": `${config.bottom}px`,
          gap: config.gap,
          background: `rgba(244,247,254,${config.opacity})`,
          backdropFilter: `blur(${config.blur}px)`,
        }}
      >
        {items.map((id, i) => (
          <button
            className={
              "dock-button " + (dockGhost?.id === id ? "dock-drag-source " : "") + (tasks[id]?.some(w=>w.active) ? "dock-window-active" : "")
            }
            data-dock-id={id}
            onPointerEnter={e=>hover(id,e.currentTarget)}
            onFocus={e=>hover(id,e.currentTarget)}
            onPointerDown={(e) => down(e, id)}
            onContextMenu={(e) => {
              e.preventDefault(); e.stopPropagation();
              hidePreview();
              clearTimeout(gesture.current?.timer);
              const box = e.currentTarget.getBoundingClientRect();
              Context({ id, x: e.clientX || box.left, y: e.clientY || box.top });
            }}
            onPointerLeave={() => {
              clearTimeout(hoverTimer.current);hoverId.current=null;
              api("dock/preview",{show:false,pendingOnly:true}).catch(()=>{});
              if (gesture.current && !gesture.current.active)
                clearTimeout(gesture.current.timer);
            }}
            key={id}
            style={{ width: size, height: size }}
            aria-label={label(id)}
            onClick={async (event) => {
              clearTimeout(hoverTimer.current);
              if (suppress.current) {
                suppress.current = false;
                return;
              }
              const windows=tasks[id]||[];
              const command=dockCommand(id,windows);
              if(command==="toggle-window"){await activate(id,windows[0],true);return;}
              if(command==="preview"){await showPreview(id,event.currentTarget,true);return;}
              try {
                hidePreview();if(!isPopupEntry(id))taskMotion(id,"launch");
                await api("action", { id });
              } catch (e) {
                notify(e.message);
              }
            }}
          >
            {config.labels && !tasks[id]?.length && (
              <span className="dock-label">{label(id)}</span>
            )}
            <span ref={(el) => (nodes.current[i] = el)} className="app-tile">
              <ApplicationIcon id={id} overrides={assets.icons} eager />
            </span>
            {!!tasks[id]?.length && <span className={"dock-running-indicator " + (tasks[id].some(w=>w.active)?"active":"")} role="img" aria-label={(tasks[id].some(w=>w.active)?"当前活动，":"")+tasks[id].length+" 个窗口已打开"} title={tasks[id].length+" 个窗口已打开"} />}
          </button>
        ))}
      </nav>
      {context && (
        <div className={"dock-context-layer " + (appearance?.dark ? "pane-dark" : "")} onPointerDown={() => Context(null)} onContextMenu={e => { e.preventDefault(); Context(null); }}>
          <div role="menu" aria-label={label(context.id)} className="fluent-popup dock-context-menu" style={{ left: Math.max(8, Math.min(context.x, innerWidth - 264)), top: Math.max(8, Math.min(context.y, innerHeight - Math.min(360,42+(tasks[context.id]?.length||0)*36))), maxHeight:Math.min(360,innerHeight-16) }} onPointerDown={e => e.stopPropagation()}>
            {(tasks[context.id]||[]).map((window,i)=><button type="button" role="menuitem" key={window.handle} title={window.title} onClick={()=>activate(context.id,window)} autoFocus={i===0}><span className={"dock-window-state "+(window.active?"active":"")} /><span className="dock-window-title">{window.title}</span></button>)}
            {!!tasks[context.id]?.length && <div className="dock-menu-separator" />}
            <button type="button" role="menuitem" autoFocus={!tasks[context.id]?.length} onClick={() => togglePin(context.id)}>{config.items.includes(context.id)?<PinOff24Regular />:<Pin24Regular />}{config.items.includes(context.id)?"取消固定到 Dock":"固定到 Dock"}</button>
          </div>
        </div>
      )}
      {dockGhost && (
        <div
          className={
            "dock-ghost " + (dockGhost.landing ? "drag-landing" : "drag-lift")
          }
          style={{
            left: dockGhost.x,
            top: dockGhost.y,
            width: size,
            height: size,
          }}
        >
          <ApplicationIcon id={dockGhost.id} overrides={assets.icons} />
        </div>
      )}
      {taskExits.map(item=><div key={item.id} className="dock-task-exit" aria-hidden="true" style={{left:item.x,top:item.y,width:item.width,height:item.height,'--exit-opacity':item.opacity}}><span className="app-tile"><ApplicationIcon id={item.id} overrides={assets.icons}/></span></div>)}
    </>
  );
});

export function Wallpaper({ host, overlay=false, part="all" }) {
  const { state, change, connected } = host,
    c = state.config,
    [now, S] = useState(new Date()),
    [edit, E] = useState(false),
    [gallery, G] = useState(false),
    [message, M] = useState(""),
    [viewport, V] = useState({ w: innerWidth, h: innerHeight }),
    [draft, D] = useState(null),
    gesture = useRef(null),
    latest = useRef(c);
  latest.current = c;
  useEffect(()=>{
    if(!c.clock || part==="dock" || part==="background")return;
    let timer;const tick=()=>{S(new Date());timer=setTimeout(tick,c.clockSeconds?1000:60000-Date.now()%60000+5);};
    tick();return()=>clearTimeout(timer);
  },[c.clock,c.clockSeconds,part]);
  useEffect(() => {
    const resize = () => V({ w: innerWidth, h: innerHeight }),
      key = (e) => {
        if (e.key === "Escape") {
          G(false);
          E(false);
        }
      };
    window.addEventListener("resize", resize);
    window.addEventListener("keydown", key);
    return () => {
      window.removeEventListener("resize", resize);
      window.removeEventListener("keydown", key);
      clearTimeout(gesture.current?.timer);
    };
  }, []);
  useEffect(() => {
    if (message) {
      const t = setTimeout(() => M(""), 4500);
      return () => clearTimeout(t);
    }
  }, [message]);
  function start(e, id) {
    if (e.button !== 0 || e.target.closest("button,input,select")) return;
    const rect = e.currentTarget.getBoundingClientRect(),
      g = {
        id,
        node: e.currentTarget,
        pointer: e.pointerId,
        startX: e.clientX,
        startY: e.clientY,
        offsetX: e.clientX - (rect.left + rect.width / 2),
        offsetY: e.clientY - (rect.top + rect.height / 2),
        active: edit && !!id,
      };
    gesture.current = g;
    if (g.active) g.node.setPointerCapture(e.pointerId);
    else
      g.timer = setTimeout(() => {
        E(true);
        if (id) {
          g.active = true;
          g.node.setPointerCapture(e.pointerId);
        }
      }, 500);
  }
  function move(e) {
    const g = gesture.current;
    if (!g) return;
    if (!g.active) {
      if (Math.hypot(e.clientX - g.startX, e.clientY - g.startY) > 7)
        clearTimeout(g.timer);
      return;
    }
    const x = Math.max(
        0,
        Math.min(100, ((e.clientX - g.offsetX) / viewport.w) * 100),
      ),
      y = Math.max(
        0,
        Math.min(100, ((e.clientY - g.offsetY) / viewport.h) * 100),
      );
    g.position = { x, y };
    D({ id: g.id, x, y });
  }
  function end() {
    const g = gesture.current;
    if (!g) return;
    clearTimeout(g.timer);
    if (g.active && g.position) {
      if (g.id === "clock")
        change({ clockX: g.position.x, clockY: g.position.y });
      else
        change({
          widgets: latest.current.widgets.map((w) =>
            w.id === g.id ? { ...w, ...g.position } : w,
          ),
        });
    }
    gesture.current = null;
    D(null);
  }
  function add(kind, size = "small") {
    const count = c.widgets.length;
    if (count >= 16) {
      M("最多可以放置16个小组件");
      return;
    }
    change({
      widgets: [
        ...c.widgets,
        {
          id: crypto.randomUUID(),
          kind,
          size,
          style: "glass",
          x: 50 + (count % 2) * 16,
          y: 42 + Math.floor((count % 4) / 2) * 24,
        },
      ],
    });
    G(false);
    E(true);
  }
  const clockFont =
    state.assets.fonts.find((f) => f.id === c.clockFont)?.family ||
    "SeeClock-reference-clock";
  const background = state.background || { id: "default", kind: "image" },
    native = overlay || ["scene", "web", "video"].includes(background.kind);
  const o = background.options || {};
  const imageFilter = [
    o.colorEnabled
      ? `brightness(${(o.brightness ?? 50) / 50}) contrast(${(o.contrast ?? 50) / 50}) saturate(${(o.saturation ?? 50) / 50}) hue-rotate(${((o.hue ?? 50) - 50) * 3.6}deg)`
      : "",
    {
      grayscale: "grayscale(1)",
      warm: "sepia(.3) saturate(1.1)",
      cool: "sepia(.15) hue-rotate(165deg)",
    }[o.filter] || "",
  ]
    .filter(Boolean)
    .join(" ");
  const ink=useDockInk(background.id==="default"?assetUrl("assets/background.jpg"):wallpaperAsset(background.id,"preview"),state.dockLuminance,c.opacity,imageFilter);
  return (
    <main
      className={
        "wallpaper " +
        (edit ? "editing " : "") +
        (native ? "wallpaper-native" : "")
      }
      style={{
        backgroundColor: native ? "transparent" : o.schemeColor || "#000000",
        "--dock-ink":ink,
      }}
      onPointerDown={(e) => {
        if (e.target === e.currentTarget) start(e, null);
      }}
      onPointerMove={move}
      onPointerUp={end}
      onPointerCancel={end}
    >
      {background.kind === "image" && !overlay && (
        <div
          className="wallpaper-image"
          style={{
            backgroundImage: `url("${background.startup ? assetUrl("assets/startup.jpg") : background.id === "default" ? assetUrl("assets/background.jpg") : wallpaperAsset(background.id, "media")}")`,
            backgroundSize: ["cover", "auto", "100% 100%", "contain"][
              o.alignment || 0
            ],
            transform: o.flip ? "scaleX(-1)" : undefined,
            filter: imageFilter || undefined,
          }}
        />
      )}
      {part!=="dock" && part!=="background" && c.clock && (
        <div
          className="desktop-clock"
          aria-label="时间模块"
          style={{
            left: `${draft?.id === "clock" ? draft.x : c.clockX}%`,
            top: `${draft?.id === "clock" ? draft.y : c.clockY}%`,
            fontFamily: `"${clockFont}",sans-serif`,
            fontSize: c.clockSize,
            fontWeight: c.clockFont === "reference-clock" ? 800 : 400,
            color: c.clockColor,
          }}
          onPointerDown={(e) => start(e, "clock")}
        >
          <div>{clockText(now, c.clock24, c.clockSeconds)}</div>
          {c.clockDate && (
            <small>
              {now.toLocaleDateString("zh-CN", {
                month: "long",
                day: "numeric",
                weekday: "long",
              })}
            </small>
          )}
          {edit && <span className="clock-edit-label">拖动时间模块</span>}
        </div>
      )}
      {part!=="dock" && part!=="background" && c.widgets.map((w) => {
        const item = draft?.id === w.id ? { ...w, x: draft.x, y: draft.y } : w,
          width = w.size === "medium" ? 320 : 152,
          pos = positionWithin(
            item.x,
            item.y,
            width,
            152,
            viewport.w,
            viewport.h,
          );
        return (
          <section
            key={w.id}
            aria-label={widgetKinds[w.kind].name + "小组件"}
            className={`desktop-widget widget-${w.size} widget-${w.style}`}
            style={{
              left: pos.x,
              top: pos.y,
              "--accent": widgetKinds[w.kind].accent,
            }}
            onPointerDown={(e) => start(e, w.id)}
          >
            {edit && (
              <button
                className="remove-widget"
                aria-label={"移除" + widgetKinds[w.kind].name}
                onClick={() =>
                  change({ widgets: c.widgets.filter((a) => a.id !== w.id) })
                }
              >
                <Dismiss24Regular />
              </button>
            )}
            <WidgetContent
              widget={w}
              metrics={state.metrics}
              connected={connected}
            />
          </section>
        );
      })}
      {edit && (
        <div className="desktop-edit-bar">
          <button onClick={() => G(!gallery)}>
            <Add24Regular />
            添加小组件
          </button>
          <span>拖动组件调整位置</span>
          <button
            onClick={() => {
              E(false);
              G(false);
            }}
          >
            <Checkmark24Regular />
            完成
          </button>
        </div>
      )}
      {gallery && (
        <div className="widget-gallery">
          <header>
            <h2>添加小组件</h2>
            <button aria-label="关闭组件选择" onClick={() => G(false)}>
              <Dismiss24Regular />
            </button>
          </header>
          <div>
            {Object.entries(widgetKinds).map(([kind, info]) => (
              <button key={kind} onClick={() => add(kind)}>
                <span className="mini-widget">
                  <WidgetContent
                    widget={{ kind, size: "small" }}
                    metrics={state.metrics}
                    connected={connected}
                  />
                </span>
                <span>{info.name}</span>
              </button>
            ))}
          </div>
        </div>
      )}
      {part!=="dock" && part!=="background" && !edit && (
        <button
          className="desktop-edit-entry"
          aria-label="编辑桌面小组件"
          title="添加或调整桌面小组件"
          onClick={() => E(true)}
        >
          <Add24Regular />
        </button>
      )}
      {part!=="widgets" && part!=="background" && <Dock config={c} assets={state.assets} notify={M} change={change} appearance={state.appearance} />}
      {message && (
        <div className="wallpaper-toast" role="alert">
          {message}
        </div>
      )}
    </main>
  );
}
