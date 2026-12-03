import React, { useEffect, useMemo, useRef, useState } from "react";
import {
  Dismiss24Regular,
  Apps24Regular,
  Checkmark24Regular,
  Add24Regular,
} from "@fluentui/react-icons";
import { api, useApplications } from "./api.js";
import {
  useReflowMotion,
  nearestSlot,
  applicationDropZone,
  DRAG_HOLD_MS,
  passedDragSlop,
} from "./dragMotion.js";
import { ApplicationIcon } from "./icons.jsx";
import { PowerMenu } from "./PowerMenu.jsx";
import { InlineTray } from "./InlineTray.jsx";
import {
  insertBeside,
  orderApps,
  groupApplications,
  removeFromFolder,
} from "./layout.mjs";

export function Applications({ host }) {
  const { state, change } = host,
    catalog = useApplications(),
    [editing, E] = useState(false),
    [managing, M] = useState(false),
    [chosen, C] = useState([]),
    [order, O] = useState(null),
    [ghost, G] = useState(null),
    [error, R] = useState(""),
    [launching, L] = useState(""),
    gesture = useRef(null),
    suppress = useRef(false),
    grid = useRef(),
    [folderId, F] = useState(null),
    [dropTarget, Target] = useState(null),
    [placing, Place] = useState(null),
    [folderClosing, Closing] = useState(false),
    [context, Context] = useState(null),
    captureMotion = useReflowMotion(),
    landingTimer = useRef();
  useEffect(()=>{if(!catalog.loading)window.chrome?.webview?.postMessage({type:"seein-apps-ready"});},[catalog.loading]);
  const appearance = state.appearance || {
    dark: false,
    radius: 20,
    tint: 0.42,
    luminosity: 0.38,
    motionSpeed: 1,
    font: "Segoe UI Variable",
  };
  const selected = state.config.applications ?? catalog.selected ?? [];
  const folders = state.config.folders || [];
  const activeFolder = folders.find((f) => f.id === folderId);
  const rootEntries = useMemo(() => {
    const known = catalog.apps.filter((a) => selected.includes(a.id));
    const grouped = new Set(folders.flatMap((f) => f.items));
    const entries = [
      ...known.filter((a) => !grouped.has(a.id)),
      ...folders
        .map((f) => ({
          ...f,
          folder: true,
          items: f.items.filter((id) => known.some((a) => a.id === id)),
        }))
        .filter((f) => f.items.length),
    ];
    return orderApps(
      entries,
      (!folderId && order) ||
        (state.config.appOrder.length ? state.config.appOrder : selected),
    );
  }, [catalog.apps, selected, folders, order, state.config.appOrder, folderId]);
  const visible = activeFolder
    ? orderApps(
        catalog.apps.filter(
          (a) => selected.includes(a.id) && activeFolder.items.includes(a.id),
        ),
        order || activeFolder.items,
      )
    : rootEntries;
  function closeFolder() {
    Closing(true);
    setTimeout(() => {
      F(null);
      Closing(false);
      E(false);
    }, 120);
  }
  function save(patch) {
    O(null);
    change(patch);
  }
  function group(source, target, baseOrder) {
    const patch = groupApplications(
      folders,
      baseOrder || rootEntries.map((a) => a.id),
      source,
      target,
      "folder-" + crypto.randomUUID().replaceAll("-", ""),
    );
    save(patch);
    Place(null);
    Target(null);
  }
  function folderIcon(folder) {
    return (
      <span
        className="folder-cover"
        aria-label={folder.items.length + " 个应用"}
      >
        {folder.items
          .filter((id) => selected.includes(id))
          .slice(0, 4)
          .map((id) => (
            <ApplicationIcon key={id} id={id} overrides={state.assets.icons} />
          ))}
      </span>
    );
  }
  useEffect(() => {
    const key = (e) => {
        if (e.key === "Escape") {
          if (gesture.current?.active) {
            cancelDrag();
            E(false);
            return;
          }
          if (context) {
            Context(null);
            return;
          }
          if (managing) {
            M(false);
            return;
          }
          if (placing) {
            Place(null);
            return;
          }
          if (editing) {
            E(false);
            return;
          }
          if (folderId) {
            closeFolder();
            return;
          }
          api("apps/close", {}).catch(() => {});
        }
      },
      message = (e) => {
        if (e.data?.type === "reveal") {
          cancelDrag();
          E(false);
          M(false);
          F(null);
          Place(null);
        }
      };
    window.addEventListener("keydown", key);
    window.chrome?.webview?.addEventListener("message", message);
    return () => {
      window.removeEventListener("keydown", key);
      window.chrome?.webview?.removeEventListener("message", message);
    };
  }, [editing, managing, folderId, placing, context]);
  useEffect(
    () => () => {
      clearTimeout(gesture.current?.timer);
      clearTimeout(gesture.current?.edgeTimer);
      clearTimeout(landingTimer.current);
      cancelAnimationFrame(gesture.current?.frame);
    },
    [],
  );
  useEffect(() => {
    if (folderId && !activeFolder) {
      F(null);
      O(null);
      Closing(false);
    }
  }, [folderId, activeFolder]);
  function cancelDrag() {
    const g = gesture.current;
    clearTimeout(g?.timer);
    clearTimeout(g?.edgeTimer);
    cancelAnimationFrame(g?.frame);
    gesture.current = null;
    O(null);
    G(null);
    Target(null);
  }
  function previewOrder(g, next) {
    if (next.every((id, i) => id === g.current[i])) return;
    captureMotion(grid.current, g.id);
    g.current = [...next];
    O([...next]);
  }
  function applyEdge(g) {
    const pending = g.pending;
    if (!pending) return;
    clearTimeout(g.edgeTimer);
    g.pending = null;
    previewOrder(
      g,
      insertBeside(g.hoverOrder, g.id, pending.target, pending.side),
    );
  }
  function down(e, app) {
    if (e.button !== 0 || ghost?.landing) return;
    clearTimeout(landingTimer.current);
    const bounds = [...grid.current.children]
      .filter((n) => n.dataset.appId)
      .map((n) => {
        const r = n.getBoundingClientRect(),
          icon = n
            .querySelector(".original-icon,.folder-cover")
            .getBoundingClientRect();
        return {
          left: r.left,
          top: r.top,
          width: r.width,
          height: r.height,
          iconCenterY: icon.top - r.top + icon.height / 2,
          iconSize: icon.width,
        };
      });
    const icon = e.currentTarget
      .querySelector(".original-icon,.folder-cover")
      .getBoundingClientRect();
    const g = {
      id: app.id,
      app,
      x: e.clientX,
      y: e.clientY,
      node: e.currentTarget,
      pointer: e.pointerId,
      active: false,
      moved: false,
      current: visible.map((a) => a.id),
      startOrder: visible.map((a) => a.id),
      slot: visible.findIndex((a) => a.id === app.id),
      rects: bounds,
      scroll: grid.current.scrollTop,
      offsetX: e.clientX - (icon.left + icon.width / 2),
      offsetY: e.clientY - (icon.top + icon.height / 2),
      iconTop: icon.top - e.currentTarget.getBoundingClientRect().top,
      iconSize: icon.width,
    };
    gesture.current = g;
    suppress.current = false;
    const begin = () => {
      if (gesture.current !== g) return;
      g.active = true;
      suppress.current = true;
      Context(null);
      E(true);
      grid.current.setPointerCapture(e.pointerId);
      G({ ...app, x: g.x - g.offsetX, y: g.y - g.offsetY, size: g.iconSize });
    };
    g.timer = setTimeout(begin, DRAG_HOLD_MS);
  }
  function move(e) {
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
        G((old) => (old ? { ...old, ...g.last } : old));
      });
    const scrolled = grid.current.scrollTop - g.scroll;
    const point = g.last;
    const slot = nearestSlot(g.rects, point.x, point.y, scrolled);
    if (slot < 0) return;
    if (slot !== g.hoverSlot) {
      clearTimeout(g.edgeTimer);
      g.pending = null;
      g.target = null;
      Target(null);
      g.hoverSlot = slot;
      g.hoverTarget = g.current[slot];
      g.hoverOrder = [...g.current];
      g.intent = null;
    }
    const target = g.hoverTarget;
    if (!target || target === g.id) {
      clearTimeout(g.edgeTimer);
      g.pending = null;
      g.target = null;
      Target(null);
      return;
    }
    const zone = applicationDropZone(
      g.rects[slot],
      point.x,
      point.y,
      scrolled,
      !activeFolder && !g.app.folder,
    );
    if (zone === "merge") {
      clearTimeout(g.edgeTimer);
      g.pending = null;
      g.intent = zone;
      previewOrder(g, g.hoverOrder);
      g.target = target;
      Target(target);
    } else {
      g.target = null;
      Target(null);
      if (g.intent !== zone) {
        clearTimeout(g.edgeTimer);
        g.intent = zone;
        g.pending = { target, side: zone };
        // A brief edge dwell lets the pointer pass into the centre without the target fleeing.
        g.edgeTimer = setTimeout(() => {
          if (gesture.current === g) applyEdge(g);
        }, 110);
      }
    }
    const b = grid.current.getBoundingClientRect();
    if (e.clientY > b.bottom - 30) grid.current.scrollTop += 12;
    else if (e.clientY < b.top + 30) grid.current.scrollTop -= 12;
  }
  function up(e) {
    const g = gesture.current;
    if (!g) return;
    clearTimeout(g.timer);
    clearTimeout(g.edgeTimer);
    cancelAnimationFrame(g.frame);
    Target(null);
    if (!g.active) {
      gesture.current = null;
      return;
    }
    if (!g.moved) {
      gesture.current = null;
      G(null);
      return;
    }
    if (e?.type === "pointercancel") {
      gesture.current = null;
      O(null);
      G(null);
      return;
    }
    if (activeFolder) {
      const r = document
        .querySelector(".folder-dialog")
        ?.getBoundingClientRect();
      if (
        r &&
        (e.clientX < r.left ||
          e.clientX > r.right ||
          e.clientY < r.top ||
          e.clientY > r.bottom)
      ) {
        gesture.current = null;
        save({ folders: removeFromFolder(folders, folderId, g.id) });
        G(null);
        closeFolder();
        return;
      }
    }
    if (g.target && g.moved) {
      gesture.current = null;
      captureMotion(grid.current);
      group(g.id, g.target, g.hoverOrder);
      G(null);
      return;
    }
    applyEdge(g);
    gesture.current = null;
    const r = g.rects[g.current.indexOf(g.id)];
    const scrolled = grid.current.scrollTop - g.scroll;
    if (!activeFolder) save({ appOrder: g.current });
    else
      save({
        folders: folders.map((f) =>
          f.id === folderId ? { ...f, items: g.current } : f,
        ),
      });
    if (r) {
      G((old) => ({
        ...old,
        x: r.left + r.width / 2,
        y: r.top - scrolled + g.iconTop + g.iconSize / 2,
        landing: true,
      }));
      landingTimer.current = setTimeout(() => G(null), 180);
    } else G(null);
  }
  async function launch(id) {
    if (suppress.current) {
      suppress.current = false;
      return;
    }
    if (id.startsWith("folder-")) {
      F(folderId === id ? null : id);
      Closing(false);
      E(false);
      return;
    }
    L(id);
    R("");
    try {
      await api("apps/open", { id });
      await api("apps/close", {});
    } catch (e) {
      R(e.message);
    } finally {
      L("");
    }
  }
  function manage() {
    C([...selected]);
    M(true);
    E(false);
  }
  async function importApp() {
    try {
      const result = await api("apps/import", {});
      if (result.app) {
        await catalog.refresh();
        C((old) => [...new Set([...old, result.app.id])]);
      }
    } catch (e) {
      R(e.message);
    }
  }
  function option(app) {
    return (
      <label key={app.id} className="choose-app">
        <input
          type="checkbox"
          checked={chosen.includes(app.id)}
          onChange={(e) =>
            C(
              e.target.checked
                ? [...chosen, app.id]
                : chosen.filter((id) => id !== app.id),
            )
          }
        />
        <span className="chooser-icon">
          <ApplicationIcon id={app.id} overrides={state.assets.icons} />
        </span>
        <span>{app.name}</span>
      </label>
    );
  }
  function cells(apps) {
    return apps.map((app) => (
      <div
        className={
          "application-cell " +
          (ghost?.id === app.id ? "drag-source " : "") +
          (dropTarget === app.id ? "folder-drop-target" : "")
        }
        data-app-id={app.id}
        key={app.id}
        onPointerDown={(e) => down(e, app)}
        onContextMenu={(e) => {
          e.preventDefault();
          Context({ app, x: e.clientX, y: e.clientY });
        }}
        onPointerLeave={() => {
          if (gesture.current && !gesture.current.active)
            clearTimeout(gesture.current.timer);
        }}
      >
        <button
          className="application-launch"
          aria-label={(app.folder ? "打开文件夹 " : "启动 ") + app.name}
          onClick={() => launch(app.id)}
        >
          {app.folder || dropTarget === app.id ? (
            folderIcon(app.folder ? app : { ...app, items: [app.id] })
          ) : (
            <ApplicationIcon id={app.id} overrides={state.assets.icons} />
          )}
          <span>{launching === app.id ? "正在打开…" : app.name}</span>
        </button>
      </div>
    ));
  }
  return (
    <main
      className={
        "applications-screen pane-popup " +
        (appearance.dark ? "pane-dark" : "pane-light")
      }
      style={{
        "--pane-radius": appearance.radius + "px",
        "--pane-motion": appearance.motionSpeed,
        "--pane-tint": appearance.tint,
        "--pane-lum": appearance.luminosity,
        fontFamily: appearance.font,
      }}
    >
      <header
        className="application-header"
        inert={!!activeFolder}
        onPointerDown={(e) => {
          if (!e.target.closest("button")) api("apps/drag", {}).catch(() => {});
        }}
      >
        <div className="application-heading">
          <h1>全部应用</h1>
        </div>
        <div>
          <button onClick={manage}>
            <Add24Regular />
            添加应用
          </button>
          <PowerMenu onError={R} />
          <button
            className="app-close"
            aria-label="关闭应用面板"
            onClick={() => api("apps/close", {}).catch(() => {})}
          >
            <Dismiss24Regular />
          </button>
        </div>
      </header>
      <div
        inert={!!activeFolder}
        ref={activeFolder ? null : grid}
        className={"application-grid " + (editing ? "arranging" : "")}
        onPointerMove={move}
        onPointerUp={up}
        onPointerCancel={up}
      >
        {catalog.loading && !catalog.apps.length && (
          <div className="app-empty">正在读取应用…</div>
        )}
        {!catalog.loading && !rootEntries.length && (
          <div className="app-empty">
            还没有应用入口
            <button onClick={manage}>
              <Add24Regular />
              添加应用
            </button>
          </div>
        )}
        {cells(rootEntries)}
      </div>
      <InlineTray onError={R}/>
      {activeFolder && (
        <div
          className={
            "folder-overlay " + (folderClosing ? "folder-closing" : "")
          }
          onPointerDown={(e) => {
            if (e.target === e.currentTarget) closeFolder();
          }}
        >
          <section
            className="folder-dialog"
            role="dialog"
            aria-modal="true"
            aria-label={"文件夹 " + activeFolder.name}
          >
            <header>
              {editing ? (
                <input
                  aria-label="文件夹名称"
                  maxLength={30}
                  value={activeFolder.name}
                  onChange={(e) =>
                    change({
                      folders: folders.map((f) =>
                        f.id === folderId ? { ...f, name: e.target.value } : f,
                      ),
                    })
                  }
                />
              ) : (
                <h2>{activeFolder.name}</h2>
              )}
              <button
                aria-label={editing ? "完成文件夹排列" : "排列文件夹"}
                onClick={() => E(!editing)}
              >
                {editing ? <Checkmark24Regular /> : <Apps24Regular />}
              </button>
              <button aria-label="收起文件夹" onClick={closeFolder}>
                <Dismiss24Regular />
              </button>
            </header>
            <div
              ref={grid}
              className={
                "application-grid folder-grid " + (editing ? "arranging" : "")
              }
              data-count={visible.length}
              onPointerMove={move}
              onPointerUp={up}
              onPointerCancel={up}
            >
              {cells(visible)}
            </div>
            <footer>{visible.length} 个应用 · 点击空白处收起</footer>
          </section>
        </div>
      )}

      {ghost && (
        <div
          className={
            "drag-app-ghost " +
            (ghost.landing ? "drag-landing" : "drag-lift") +
            (dropTarget ? " drag-merge" : "")
          }
          style={{
            left: ghost.x,
            top: ghost.y,
            width: ghost.size,
            height: ghost.size,
          }}
        >
          {ghost.folder ? (
            folderIcon(ghost)
          ) : (
            <ApplicationIcon id={ghost.id} overrides={state.assets.icons} />
          )}
        </div>
      )}
      {(error||catalog.error)&&<div role="alert" className="app-feedback">{error||catalog.error}</div>}
      {context && (
        <div className="app-context-layer" onPointerDown={() => Context(null)}>
          <div
            role="menu"
            className="app-context-menu"
            style={{
              left: Math.min(context.x, innerWidth - 190),
              top: Math.min(context.y, innerHeight - 180),
            }}
            onPointerDown={(e) => e.stopPropagation()}
          >
            {context.app.folder ? (
              <button
                role="menuitem"
                onClick={() => {
                  const app = context.app;
                  save({
                    folders: folders.filter((f) => f.id !== app.id),
                    appOrder: rootEntries.flatMap((a) =>
                      a.id === app.id ? app.items : [a.id],
                    ),
                  });
                  Context(null);
                }}
              >
                解散文件夹
              </button>
            ) : (
              <>
                {activeFolder && (
                  <button
                    role="menuitem"
                    onClick={() => {
                      save({
                        folders: removeFromFolder(
                          folders,
                          folderId,
                          context.app.id,
                        ),
                      });
                      Context(null);
                    }}
                  >
                    移出文件夹
                  </button>
                )}
                <button
                  role="menuitem"
                  onClick={() => {
                    change({
                      applications: selected.filter(
                        (id) => id !== context.app.id,
                      ),
                    });
                    Context(null);
                  }}
                >
                  从面板移除
                </button>
                <button
                  role="menuitem"
                  onClick={() => {
                    const id = context.app.id,
                      items = state.config.items;
                    if (items.includes(id))
                      change({ items: items.filter((x) => x !== id) });
                    else if (items.length < 18)
                      change({ items: [...items, id] });
                    else R("Dock 最多放18个入口");
                    Context(null);
                  }}
                >
                  {state.config.items.includes(context.app.id)
                    ? "从 Dock 移除"
                    : "固定到 Dock"}
                </button>
              </>
            )}
          </div>
        </div>
      )}
      {managing && (
        <section
          className="application-manager"
          role="dialog"
          aria-label="管理应用入口"
        >
          <header>
            <div>
              <h2>添加应用</h2>
              <p>选择要显示的入口，移除不会卸载程序。</p>
            </div>
            <button aria-label="关闭添加应用" onClick={() => M(false)}>
              <Dismiss24Regular />
            </button>
          </header>
          <div className="application-options">
            <div className="recommended-options">
              {catalog.apps.filter((a) => a.recommended).map(option)}
            </div>
            <details>
              <summary>系统工具与其他入口</summary>
              <div>
                {catalog.apps.filter((a) => !a.recommended).map(option)}
              </div>
            </details>
          </div>
          <footer>
            <button onClick={importApp}>
              <Add24Regular />
              从文件添加
            </button>
            <span>已选 {chosen.length} 项</span>
            <button onClick={() => M(false)}>取消</button>
            <button
              className="primary"
              onClick={() => {
                change({ applications: chosen });
                M(false);
              }}
            >
              保存
            </button>
          </footer>
        </section>
      )}
    </main>
  );
}
