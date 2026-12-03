import React, { useEffect, useState } from "react";
import {
  ArrowUndo20Regular,
  ArrowUpRight20Regular,
  Desktop24Regular,
  Add24Regular,
  Dismiss24Regular,
  ArrowUp20Regular,
  ArrowDown20Regular,
  Apps24Regular,
  TextFont24Regular,
} from "@fluentui/react-icons";
import { api, assetUrl, bridge, useApplications } from "./api.js";
import { builtins, ApplicationIcon, nameOf } from "./icons.jsx";
import { Wallpapers } from "./Wallpapers.jsx";
import { defaults, widgetKinds } from "./layout.mjs";
import { FluentSelect, FluentRange, FluentNumber, FluentColor } from "./FluentControls.jsx";

function NumberBox({ label, value, min, max, step, commit }) {
  return <FluentNumber aria-label={label + "数值"} value={value} min={min} max={max} step={step} commit={commit} />;
}
export function Console({ host }) {
  const { state, connected, pending, change, error, setError } = host,
    c = state.config,
    [tab, T] = useState(
      new URLSearchParams(location.search).get("section") === "wallpapers"
        ? "wallpapers"
        : "dock",
    ),
    [busy, B] = useState(""),
    [widgetId, W] = useState(c.widgets[0]?.id),
    [adding, A] = useState(false),
    catalog = useApplications(tab === "links");
  const embedded = new URLSearchParams(location.search).get("embedded") === "seein";
  useEffect(() => {
    if (!embedded || !window.chrome?.webview) return;
    const receive = (event) => {
      const data = event.data;
      if (data?.type !== "seein-wallpaper-host") return;
      if (["wallpapers", "dock", "clock", "widgets", "links"].includes(data.section)) T(data.section);
      if (data.palette) for (const [key, value] of Object.entries(data.palette)) document.documentElement.style.setProperty("--host-" + key, value);
      if (data.dark !== undefined) document.documentElement.dataset.hostTheme = data.dark ? "dark" : "light";
      if (data.action === "reset-layout") change(defaults);
    };
    window.chrome.webview.addEventListener("message", receive);
    window.chrome.webview.postMessage({ type: "seein-wallpaper-ready" });
    return () => window.chrome.webview.removeEventListener("message", receive);
  }, [embedded]);
  const selected = c.widgets.find((w) => w.id === widgetId) || c.widgets[0];
  async function act(name, body = {}) {
    B(name);
    setError("");
    try {
      return await api(name, body);
    } catch (e) {
      setError(e.message);
    } finally {
      B("");
    }
  }
  function range(
    label,
    name,
    min,
    max,
    step = 1,
    unit = "",
    value = c[name],
    commit = (v) =>
      change(name === "zoom" ? { zoom: v, hover: v > 1 } : { [name]: v }),
  ) {
    return (
      <label className="range-control">
        <span>{label}</span>
        <div>
          <NumberBox
            label={label}
            value={value}
            min={min}
            max={max}
            step={step}
            commit={commit}
          />
          <small>{unit}</small>
          <FluentRange
            aria-label={label}
            min={min}
            max={max}
            step={step}
            value={value}
            onChange={(e) => commit(Number(e.target.value))}
          />
        </div>
      </label>
    );
  }
  function toggle(label, name, note) {
    return (
      <label className="toggle-row">
        <span>
          {label}
          {note && <small>{note}</small>}
        </span>
        <input
          aria-label={label}
          type="checkbox"
          checked={c[name]}
          onChange={(e) =>
            change(
              name === "hover" && e.target.checked && c.zoom <= 1
                ? { hover: true, zoom: 1.18 }
                : { [name]: e.target.checked },
            )
          }
        />
      </label>
    );
  }
  function patchWidget(patch) {
    if (selected)
      change({
        widgets: c.widgets.map((w) =>
          w.id === selected.id ? { ...w, ...patch } : w,
        ),
      });
  }
  function add(kind) {
    if (c.widgets.length >= 16) {
      setError("最多16个小组件");
      return;
    }
    const item = {
      id: crypto.randomUUID(),
      kind,
      size: "small",
      style: "glass",
      x: 52,
      y: 45,
    };
    change({ widgets: [...c.widgets, item] });
    W(item.id);
    A(false);
  }
  function reorder(id, dir) {
    const items = [...c.items],
      i = items.indexOf(id);
    if (i < 0 || i + dir < 0 || i + dir >= items.length) return;
    [items[i], items[i + dir]] = [items[i + dir], items[i]];
    change({ items });
  }
  async function importFont() {
    const result = await act("font/import");
    if (result?.font) change({ clockFont: result.font.id });
  }
  async function importApp() {
    const result = await act("apps/import");
    if (result?.app) {
      await catalog.refresh();
      if (c.items.length < 18) change({ items: [...c.items, result.app.id] });
    }
  }
  const linkIds = [
    ...c.items,
    ...Object.keys(builtins).filter((id) => !c.items.includes(id)),
  ];
  return (
    <main
      className={
        "console-app " + (new URLSearchParams(location.search).get("embedded") === "seein" ? "console-embedded " : "") + (tab === "wallpapers" ? "console-wallpapers" : "")
      }
    >
      <header className="console-header">
        <div className="title-mark">
          <img src={assetUrl("assets/seein.ico")} alt="" />
          <div>
            <h1>壁纸设置</h1>
            <p>
              {tab === "wallpapers"
                ? "选择壁纸，在右侧调整并应用"
                : "桌面直接预览，调整立即生效"}
            </p>
          </div>
          <span className="preview-badge">独立预览</span>
        </div>
        <div className="header-actions">
          <button disabled={!!busy} onClick={() => act("restore")}>
            <ArrowUndo20Regular />
            恢复 Windows 壁纸
          </button>
          {tab !== "wallpapers" && (
            <button
              className="primary"
              disabled={!!busy}
              onClick={() => act("apply")}
            >
              <Desktop24Regular />
              {busy === "apply" ? "正在应用…" : "应用到桌面"}
            </button>
          )}
        </div>
      </header>
      <div className="console-body">
        <aside className="controls">
          {error && (
            <div className="error-banner" role="alert">
              {error}
              <button onClick={() => setError("")}>关闭</button>
            </div>
          )}
          <div className="tabs" role="tablist">
            {[
              ["wallpapers", "壁纸"],
              ["dock", "Dock"],
              ["clock", "时间"],
              ["widgets", "小组件"],
              ["links", "应用"],
            ].map(([id, label]) => (
              <button
                role="tab"
                aria-selected={id === tab}
                className={id === tab ? "active" : ""}
                key={id}
                onClick={() => T(id)}
              >
                {label}
              </button>
            ))}
          </div>
          <div className="control-scroll">
            {tab === "wallpapers" && <Wallpapers host={host} />}
            {tab === "dock" && (
              <>
                <h2>熟悉的 Dock，轻一点</h2>
                <p className="section-note">
                  保留图标自己的形状，不加额外底板。
                </p>
                <div className="presets">
                  {[
                    ["紧凑", 36, 1.12, 60],
                    ["轻盈", 40, 1.18, 76],
                    ["不放大", 40, 1, 76],
                  ].map(([label, size, zoom, radius]) => (
                    <button
                      key={label}
                      className={
                        c.size === size && c.zoom === zoom ? "chosen" : ""
                      }
                      onClick={() =>
                        change({ size, zoom, radius, hover: zoom > 1 })
                      }
                    >
                      {label}
                    </button>
                  ))}
                </div>
                <h3>大小与悬停</h3>
                {range("图标大小", "size", 24, 72, 1, "px")}
                {range("最大倍率", "zoom", 1, 1.6, 0.01, "×")}
                {range("影响半径", "radius", 20, 180, 1, "px")}
                {range("图标间距", "gap", 2, 32, 1, "px")}
                {toggle("悬停放大", "hover")}
                <h3>位置</h3>
                {range("横向位置", "x", 0, 100, 1, "%")}
                {range("距底部", "bottom", 16, 400, 1, "px")}
                <h3>外观</h3>
                {range("背景不透明度", "opacity", 0.15, 0.9, 0.01)}
                {range("背景模糊", "blur", 0, 32, 1, "px")}
                {toggle("显示悬停名称", "labels")}
                {toggle("自动隐藏", "autoHide", "鼠标触底浮出，移开后收起")}
              </>
            )}
            {tab === "clock" && (
              <>
                <h2>时间，回到原来的样子</h2>
                <p className="section-note">
                  独立时间模块，默认沿用原壁纸字体。
                </p>
                {toggle("显示时间", "clock")}
                <h3>字体与颜色</h3>
                <label className="field-label">
                  时间字体
                  <FluentSelect
                    aria-label="时间字体"
                    value={c.clockFont}
                    onChange={(e) => change({ clockFont: e.target.value })}
                  >
                    {state.assets.fonts.map((f) => (
                      <option key={f.id} value={f.id}>
                        {f.name}
                      </option>
                    ))}
                  </FluentSelect>
                </label>
                <button
                  className="wide-button"
                  disabled={!!busy}
                  onClick={importFont}
                >
                  <TextFont24Regular />
                  导入字体
                </button>
                <div className="font-note">
                  支持 TTF、OTF、WOFF、WOFF2；仅用于壁纸，不安装到系统。
                </div>
                {range("字体大小", "clockSize", 24, 180, 1, "px")}
                <label className="color-row">
                  <span>时间颜色</span>
                  <FluentColor
                    aria-label="时间颜色"
                    value={c.clockColor}
                    onChange={(e) => change({ clockColor: e.target.value })}
                  />
                  <span>{c.clockColor}</span>
                </label>
                <h3>位置与内容</h3>
                {range("时间横向位置", "clockX", 0, 100, 1, "%")}
                {range("时间纵向位置", "clockY", 0, 90, 1, "%")}
                {toggle("24 小时制", "clock24")}
                {toggle("显示秒", "clockSeconds")}
                {toggle("显示日期", "clockDate")}
              </>
            )}
            {tab === "widgets" && (
              <>
                <h2>小组件，各有各的位置</h2>
                <p className="section-note">
                  长按桌面添加和拖动，也可以在这里精调。
                </p>
                <button
                  className="wide-button primary"
                  onClick={() => A(!adding)}
                >
                  <Add24Regular />
                  添加小组件
                </button>
                {adding && (
                  <div className="component-picker">
                    {Object.entries(widgetKinds).map(([kind, info]) => (
                      <button key={kind} onClick={() => add(kind)}>
                        {info.name}
                      </button>
                    ))}
                  </div>
                )}
                <div className="widget-list">
                  {c.widgets.map((w) => (
                    <button
                      className={selected?.id === w.id ? "selected" : ""}
                      key={w.id}
                      onClick={() => W(w.id)}
                    >
                      <span
                        className="widget-type-dot"
                        style={{ background: widgetKinds[w.kind].accent }}
                      />
                      {widgetKinds[w.kind].name}
                      <small>{w.size === "medium" ? "中" : "小"}</small>
                    </button>
                  ))}
                </div>
                {selected ? (
                  <>
                    <h3>组件设置</h3>
                    <label className="field-label">
                      尺寸
                      <FluentSelect
                        aria-label="组件尺寸"
                        value={selected.size}
                        onChange={(e) => patchWidget({ size: e.target.value })}
                      >
                        <option value="small">小 · 方形</option>
                        <option value="medium">中 · 横向</option>
                      </FluentSelect>
                    </label>
                    <label className="field-label">
                      外观
                      <FluentSelect
                        aria-label="组件外观"
                        value={selected.style}
                        onChange={(e) => patchWidget({ style: e.target.value })}
                      >
                        <option value="glass">深色玻璃</option>
                        <option value="light">浅色玻璃</option>
                        <option value="clear">透明</option>
                      </FluentSelect>
                    </label>
                    {range(
                      "组件横向位置",
                      "widgetX",
                      0,
                      100,
                      1,
                      "%",
                      selected.x,
                      (v) => patchWidget({ x: v }),
                    )}
                    {range(
                      "组件纵向位置",
                      "widgetY",
                      0,
                      100,
                      1,
                      "%",
                      selected.y,
                      (v) => patchWidget({ y: v }),
                    )}
                    <button
                      className="wide-button danger"
                      onClick={() =>
                        change({
                          widgets: c.widgets.filter(
                            (w) => w.id !== selected.id,
                          ),
                        })
                      }
                    >
                      <Dismiss24Regular />
                      移除这个组件
                    </button>
                  </>
                ) : (
                  <div className="info-box">还没有小组件，点击上方添加。</div>
                )}
              </>
            )}
            {tab === "links" && (
              <>
                <h2>应用，按你的习惯排列</h2>
                <p className="section-note">
                  应用面板可自行添加、移除和排列入口。
                </p>
                <div className="app-actions">
                  <button
                    className="primary"
                    onClick={() => act("action", { id: "allapps" })}
                  >
                    <Apps24Regular />
                    全部应用
                  </button>
                  <button onClick={importApp} disabled={!!busy}>
                    <Add24Regular />
                    添加应用
                  </button>
                </div>
                <div className="link-list">
                  {linkIds.map((id) => (
                    <div className="link-row" key={id}>
                      <label>
                        <input
                          type="checkbox"
                          checked={c.items.includes(id)}
                          onChange={(e) => {
                            if (e.target.checked && c.items.length >= 18) {
                              setError("Dock 最多18个入口");
                              return;
                            }
                            change({
                              items: e.target.checked
                                ? [...c.items, id]
                                : c.items.filter((x) => x !== id),
                            });
                          }}
                        />
                        <span className="link-icon">
                          <ApplicationIcon
                            id={id}
                            overrides={state.assets.icons}
                          />
                        </span>
                        <span>
                          {nameOf(id, catalog.apps)}
                          <small>
                            {builtins[id]?.description || "本机应用"}
                          </small>
                        </span>
                      </label>
                      <button
                        aria-label={"更换图标 " + nameOf(id, catalog.apps)}
                        title="更换图标"
                        onClick={() => act("icon/import", { id })}
                      >
                        <Desktop24Regular />
                      </button>
                      <button
                        title={"前移" + nameOf(id, catalog.apps)}
                        disabled={
                          !c.items.includes(id) || c.items.indexOf(id) === 0
                        }
                        onClick={() => reorder(id, -1)}
                      >
                        <ArrowUp20Regular />
                      </button>
                      <button
                        title={"后移" + nameOf(id, catalog.apps)}
                        disabled={
                          !c.items.includes(id) ||
                          c.items.indexOf(id) === c.items.length - 1
                        }
                        onClick={() => reorder(id, 1)}
                      >
                        <ArrowDown20Regular />
                      </button>
                    </div>
                  ))}
                </div>
              </>
            )}
          </div>
          <footer className="control-footer">
            <span className={"connection " + (connected ? "online" : "")}>
              {connected
                ? pending
                  ? "正在同步…"
                  : "调整已同步"
                : "控制台未连接"}
            </span>
            <button className="text-button" onClick={() => change(defaults)}>
              重置布局
            </button>
          </footer>
        </aside>
      </div>
    </main>
  );
}
