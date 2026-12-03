import React from "react";
import { useFonts, useHost, useRenderReport } from "./api.js";
import { Wallpaper } from "./Wallpaper.jsx";
import { Console } from "./Console.jsx";
import { Applications } from "./Applications.jsx";
export function App() {
  const host = useHost();
  useFonts(host.state.assets.fonts);
  useRenderReport(host.state, host.connected);
  const view = new URLSearchParams(location.search).get("view");
  return view === "console" ? (
    <Console host={host} />
  ) : view === "apps" ? (
    <Applications host={host} />
  ) : (
    <Wallpaper host={host} overlay={view === "overlay" || view === "dock"} part={view === "overlay" ? "widgets" : view === "dock" ? "dock" : view === "background" ? "background" : "all"} />
  );
}
