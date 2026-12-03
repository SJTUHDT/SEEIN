import { useCallback, useEffect, useRef, useState } from "react";
import { retainEqual, hostSnapshot } from "./stateModel.mjs";
import { defaults, normalizeFolders } from "./layout.mjs";
function normalizeConfig(config) {
  const next = { ...defaults, ...config };
  return {
    ...next,
    ...normalizeFolders(next.folders, next.appOrder, next.applications),
  };
}
export const bridge = window.__SEEIN_BRIDGE__;
export function assetUrl(path) {
  return (bridge?.origin || "./") + path;
}
export async function api(path, body) {
  if (!bridge) throw Error("预览控制台尚未连接");
  const response = await fetch(
    bridge.origin +
      "api/" +
      path +
      (path.includes("?") ? "&" : "?") +
      "token=" +
      bridge.token,
    body === undefined
      ? {}
      : {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify(body),
        },
  );
  if (!response.ok) {
    let error;
    try {
      error = (await response.json()).error;
    } catch {}
    throw Error(error || "操作失败，请重试");
  }
  return response.json();
}
export function useHost() {
  const [state, S] = useState({
    config: normalizeConfig(bridge?.initial?.config || defaults),
    background: bridge?.initial?.background,
    metrics: { connected: false, values: {} },
    assets: bridge?.initial?.assets || { fonts: [], icons: {} },
    applied: false,
  });
  const [connected, C] = useState(false),
    [error, E] = useState(""),
    [pending, P] = useState(false),
    current = useRef(normalizeConfig(bridge?.initial?.config || defaults)),
    revision = useRef(0),
    timer = useRef(),
    saving = useRef(false),
    alive = useRef(true);
  useEffect(() => {
    alive.current = true;
    let running = false;
    const poll = async () => {
      if (running || document.hidden) return;
      running = true;
      try {
        const data = await api("state");
        if (alive.current) {
          if (!saving.current) current.current = retainEqual(current.current,normalizeConfig(data.config));
          S(previous=>hostSnapshot(previous,data,current.current));
          C(true);
        }
      } catch {
        if (alive.current) C(false);
      } finally {
        running = false;
      }
    };
    poll();
    const t = setInterval(poll, new URLSearchParams(location.search).get('view')==='apps'?3000:900);
    document.addEventListener('visibilitychange',poll);
    return () => {
      alive.current = false;
      clearInterval(t);
      document.removeEventListener('visibilitychange',poll);
      clearTimeout(timer.current);
    };
  }, []);
  const change = useCallback(function change(patch) {
    const next = normalizeConfig({ ...current.current, ...patch });
    current.current = next;
    S((s) => ({ ...s, config: next }));
    saving.current = true;
    P(true);
    const stamp = ++revision.current;
    clearTimeout(timer.current);
    timer.current = setTimeout(async () => {
      try {
        const data = await api("config", next);
        if (alive.current && stamp === revision.current) {
          current.current = normalizeConfig(data.config);
          S(previous=>hostSnapshot(previous,data,current.current));
          saving.current = false;
          P(false);
          E("");
        }
      } catch (e) {
        if (alive.current) {
          E(e.message);
          saving.current = false;
          P(false);
        }
      }
    }, 140);
  }, []);
  return { state, connected, error, setError: E, pending, change };
}
export function useApplications(enabled = true) {
  const [apps, A] = useState([]),
    [selected, Selection] = useState(null),
    [loading, L] = useState(false),
    [error, E] = useState("");
  async function refresh(force = false) {
    L(true);
    E("");
    try {
      const data = await api("apps" + (force ? "?refresh=1" : ""));
      A(data.apps);
      Selection(data.selected);
    } catch (e) {
      E(e.message);
    } finally {
      L(false);
    }
  }
  useEffect(() => {
    if (enabled) refresh();
  }, [enabled]);
  return { apps, selected, loading, error, refresh };
}
export function useFonts(fonts) {
  const key = fonts.map((f) => f.id).join("|");
  useEffect(() => {
    if (!key) return;
    let link = document.getElementById("see-runtime-fonts");
    if (!link) {
      link = document.createElement("link");
      link.id = "see-runtime-fonts";
      link.rel = "stylesheet";
      document.head.appendChild(link);
    }
    const href =
      (location.protocol === "file:"
        ? "./runtime-fonts.css"
        : assetUrl("runtime-fonts.css")) +
      "?v=" +
      encodeURIComponent(key);
    if (link.getAttribute("href") !== href) link.setAttribute("href", href);
  }, [key]);
}
const clientId = crypto.randomUUID();
export function useRenderReport(state, connected) {
  const c = state.config;
  useEffect(() => {
    if (!connected) return;
    let cancelled = false;
    const timer = setTimeout(async () => {
      try {
        const element = document.querySelector(".desktop-clock");
        if (!element) return;
        const style = getComputedStyle(element);
        await document.fonts.load(
          `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`,
          "0123456789",
        );
        const canvas = document.createElement("canvas");
        canvas.width = 600;
        canvas.height = 120;
        const context = canvas.getContext("2d");
        const fingerprint = (font) => {
          context.clearRect(0, 0, 600, 120);
          context.font = font;
          context.fillText("0123456789", 5, 90);
          let hash = 2166136261;
          for (const value of context.getImageData(0, 0, 600, 120).data)
            hash = Math.imul(hash ^ value, 16777619);
          return {
            width: context.measureText("0123456789").width,
            hash: hash >>> 0,
          };
        };
        const selected = fingerprint(
            `${style.fontWeight} 68px ${style.fontFamily}`,
          ),
          fallback = fingerprint("400 68px sans-serif");
        if (!cancelled)
          await api("diagnostics/client", {
            client: clientId,
            kind: "font",
            protocol: location.protocol,
            surface:
              location.protocol === "file:"
                ? "wallpaper-engine"
                : new URLSearchParams(location.search).get("embedded")
                  ? "console-preview"
                  : "browser",
            font: c.clockFont,
            family: style.fontFamily,
            weight: style.fontWeight,
            faces: [...document.fonts].map((f) => ({
              family: f.family,
              status: f.status,
              weight: f.weight,
            })),
            selected,
            fallback,
            distinct: selected.hash !== fallback.hash,
            at: new Date().toISOString(),
          });
      } catch (error) {
        if (!cancelled)
          api("diagnostics/client", {
            client: clientId,
            kind: "font",
            protocol: location.protocol,
            error: error.message,
          }).catch(() => {});
      }
    }, 900);
    return () => {
      cancelled = true;
      clearTimeout(timer);
    };
  }, [connected, c.clockFont, c.clockSize, state.assets.fonts.length]);
}
