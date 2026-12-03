import React, { useEffect, useId, useLayoutEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { ChevronDown16Regular } from "@fluentui/react-icons";

// Match Controls.xaml: 32px fields, 4px corners, 20px thumbs and 6px popup frames.
function usePopup(open, close, anchor, panel, width) {
  const [position, setPosition] = useState({ left: 0, top: 0, width: 160 });
  useLayoutEffect(() => {
    if (!open || !anchor.current) return;
    const rect = anchor.current.getBoundingClientRect();
    const w = Math.min(width || Math.max(140, rect.width), innerWidth - 16);
    const available = Math.max(96, innerHeight - 16);
    const height = Math.min(panel.current?.scrollHeight || 240, 320, available);
    setPosition({ left: Math.max(8, Math.min(rect.left, innerWidth - w - 8)), top: rect.bottom + height + 4 <= innerHeight - 8 ? rect.bottom + 4 : Math.max(8, rect.top - height - 4), width: w, maxHeight: available });
  }, [open, width]);
  useEffect(() => {
    if (!open) return;
    const outside = (e) => { if (!anchor.current?.contains(e.target) && !panel.current?.contains(e.target)) close(); };
    const key = (e) => { if (e.key === "Escape") { e.preventDefault(); close(); anchor.current?.focus(); } };
    const scroll = (e) => { if (!panel.current?.contains(e.target)) close(); };
    document.addEventListener("pointerdown", outside, true);
    document.addEventListener("keydown", key);
    window.addEventListener("resize", close);
    document.addEventListener("scroll", scroll, true);
    return () => { document.removeEventListener("pointerdown", outside, true); document.removeEventListener("keydown", key); window.removeEventListener("resize", close); document.removeEventListener("scroll", scroll, true); };
  }, [open]);
  return position;
}

export function FluentSelect({ children, value, onChange, disabled, ...props }) {
  const options = React.Children.toArray(children).filter(React.isValidElement).map(child => ({ value: String(child.props.value), label: child.props.children, disabled: child.props.disabled }));
  const index = options.findIndex(o => o.value === String(value));
  const [open, setOpen] = useState(false), [active, setActive] = useState(Math.max(0, index));
  const anchor = useRef(), panel = useRef(), id = useId();
  const position = usePopup(open, () => setOpen(false), anchor, panel);
  useEffect(() => { if (open) panel.current?.querySelector('[data-active="true"]')?.scrollIntoView({ block: "nearest" }); }, [active, open]);
  function select(i) { if (!options[i] || options[i].disabled) return; onChange?.({ target: { value: options[i].value } }); setOpen(false); anchor.current?.focus(); }
  function key(e) {
    if (["ArrowDown", "ArrowUp", "Home", "End"].includes(e.key)) {
      e.preventDefault(); setOpen(true);
      const direction = e.key === "ArrowUp" ? -1 : 1;
      let next = e.key === "Home" ? 0 : e.key === "End" ? options.length - 1 : Math.max(0, Math.min(options.length - 1, (open ? active : index) + direction));
      while (options[next]?.disabled && next >= 0 && next < options.length) next += direction;
      if (options[next]) setActive(next);
    } else if (e.key === "Enter" || e.key === " ") { e.preventDefault(); if (open) select(active); else { setActive(Math.max(index, 0)); setOpen(true); } }
    else if (e.key === "Tab") setOpen(false);
    else if (e.key.length === 1 && !e.ctrlKey && !e.altKey && !e.metaKey) { const found = options.findIndex(o => !o.disabled && String(o.label).toLocaleLowerCase().startsWith(e.key.toLocaleLowerCase())); if (found >= 0) { e.preventDefault(); setActive(found); setOpen(true); } }
  }
  return <>
    <button {...props} ref={anchor} type="button" className="fluent-select" role="combobox" aria-haspopup="listbox" aria-expanded={open} aria-controls={open ? id : undefined} aria-activedescendant={open ? id + "-" + active : undefined} disabled={disabled} onKeyDown={key} onClick={() => { setActive(Math.max(index, 0)); setOpen(!open); }}>
      <span>{options[index]?.label || "请选择"}</span><ChevronDown16Regular />
    </button>
    {open && createPortal(<div ref={panel} className="fluent-popup fluent-select-list" role="listbox" id={id} aria-label={props["aria-label"]} style={position}>
      {options.map((option, i) => <div role="option" id={id + "-" + i} key={option.value} aria-selected={i === index} aria-disabled={option.disabled || undefined} data-active={i === active} onPointerMove={() => { if (!option.disabled) setActive(i); }} onPointerDown={e => e.preventDefault()} onClick={() => select(i)}>{option.label}</div>)}
    </div>, document.body)}
  </>;
}

export function FluentRange({ value, min = 0, max = 100, step = 1, ...props }) {
  const progress = Math.max(0, Math.min(100, ((value - min) / (max - min || 1)) * 100));
  return <input {...props} className="fluent-range" type="range" min={min} max={max} step={step} value={value} style={{ "--range-progress": progress + "%" }} />;
}

export function FluentNumber({ value, min = 0, max = 100, step = 1, commit, ...props }) {
  const [draft, setDraft] = useState(String(value)), focused = useRef(false);
  useEffect(() => { if (!focused.current) setDraft(String(value)); }, [value]);
  function apply(raw) {
    const n = raw.trim() === "" ? NaN : Number(raw);
    const next = Number.isFinite(n) ? Math.max(min, Math.min(max, n)) : value;
    setDraft(String(next)); if (next !== value) commit(next);
  }
  return <input {...props} className="fluent-number" type="text" inputMode="decimal" role="spinbutton" aria-valuemin={min} aria-valuemax={max} aria-valuenow={value} value={draft} onFocus={() => { focused.current = true; }} onChange={e => setDraft(e.target.value)} onBlur={() => { focused.current = false; apply(draft); }} onKeyDown={e => {
    if (e.key === "Enter") e.currentTarget.blur();
    else if (e.key === "Escape") { e.preventDefault(); setDraft(String(value)); }
    else if (e.key === "ArrowUp" || e.key === "ArrowDown") { e.preventDefault(); const n = Number(draft); apply(String(Number(((Number.isFinite(n) ? n : value) + (e.key === "ArrowUp" ? step : -step)).toFixed(6)))); }
  }} />;
}

export function FluentColor({ value, onChange, ...props }) {
  const [open, setOpen] = useState(false), [hex, setHex] = useState(value);
  const anchor = useRef(), panel = useRef();
  const position = usePopup(open, () => setOpen(false), anchor, panel, 264);
  useEffect(() => setHex(value), [value]);
  const rgb = [1, 3, 5].map(i => parseInt(value.slice(i, i + 2), 16) || 0);
  const change = (color) => onChange({ target: { value: color } });
  function commitHex() { const next = "#" + hex.replace(/^#/, ""); if (/^#[0-9a-f]{6}$/i.test(next)) change(next.toUpperCase()); else setHex(value); }
  return <>
    <button {...props} ref={anchor} type="button" className="fluent-color" aria-haspopup="dialog" aria-expanded={open} onClick={() => setOpen(!open)}><span style={{ background: value }} /><span className="fluent-color-value">{value}</span></button>
    {open && createPortal(<div ref={panel} role="dialog" aria-label={props["aria-label"] + "设置"} className="fluent-popup fluent-color-panel" style={position}>
      <div className="fluent-swatches">{["#FFFFFF", "#000000", "#E74856", "#F7630C", "#FFB900", "#16A34A", "#0078D4", "#8764B8"].map(color => <button type="button" key={color} aria-label={color} onClick={() => change(color)} style={{ background: color }} />)}</div>
      {rgb.map((component, i) => <label className="fluent-color-channel" key={i}><span>{["R", "G", "B"][i]}</span><FluentRange aria-label={props["aria-label"] + [" 红", " 绿", " 蓝"][i]} max={255} value={component} onChange={e => change("#" + rgb.map((c, j) => (i === j ? Number(e.target.value) : c).toString(16).padStart(2, "0")).join("").toUpperCase())} /><span>{component}</span></label>)}
      <label className="fluent-color-hex">HEX<input aria-label={props["aria-label"] + " HEX"} value={hex} maxLength={7} onChange={e => setHex(e.target.value)} onBlur={commitHex} onKeyDown={e => { if (e.key === "Enter") commitHex(); }} /></label>
    </div>, document.body)}
  </>;
}
