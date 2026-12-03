import React, { useLayoutEffect, useRef } from "react";
import {
  FolderSearch24Regular,
  BinRecycle24Regular,
  Globe24Regular,
  Apps24Regular,
  ArrowDownload24Regular,
} from "@fluentui/react-icons";
import { assetUrl, bridge } from "./api.js";
export const builtins = {
  allapps: {
    name: "全部应用",
    description: "应用启动面板",
    icon: Apps24Regular,
  },
  seein: {
    name: "SEEIN",
    description: "打开主窗口",
    image: "assets/seein.ico",
  },
  files: {
    name: "文件搜索",
    description: "SeeEverything",
    icon: FolderSearch24Regular,
  },
  downloads: {
    name: "下载",
    description: "打开系统下载文件夹",
    icon: ArrowDownload24Regular,
  },
  trash: {
    name: "废纸篓",
    description: "打开Windows回收站",
    icon: BinRecycle24Regular,
  },
  pdf: {
    name: "SeePDF",
    description: "选择并打开文档",
    image: "assets/pdf.ico",
  },
  browser: { name: "浏览器", description: "默认浏览器", icon: Globe24Regular },
  steam: { name: "Steam", description: "游戏库", image: "assets/steam.png" },
};
export function iconUrl(id, overrides = {}) {
  if (overrides[id]) return assetUrl(overrides[id]);
  if (builtins[id]?.image)
    return bridge
      ? bridge.origin + "api/icons/display?token=" + bridge.token + "&id=" + id
      : assetUrl(builtins[id].image);
  if (id.startsWith("app-") && bridge)
    return bridge.origin + "api/apps/icon?token=" + bridge.token + "&id=" + id;
  return null;
}
export function AppIcon({ id, overrides, eager }) {
  const url = iconUrl(id, overrides),
    Icon = builtins[id]?.icon || Apps24Regular;
  return url ? (
    <img
      src={url}
      loading={eager ? "eager" : "lazy"}
      alt=""
      draggable="false"
      onLoad={(e)=>{e.currentTarget.nextElementSibling?.classList.add('hidden');}}
      onError={(e) => {
        e.currentTarget.style.visibility = "hidden";
        e.currentTarget.nextElementSibling?.classList.remove("hidden");
      }}
    />
  ) : (
    <Icon />
  );
}
export function ApplicationIcon({ id, overrides, eager }) {
  const ref = useRef();
  useLayoutEffect(() => {
    const svg = ref.current?.querySelector("svg:not(.icon-fallback)");
    if (!svg) return;
    const box = svg.getBBox();
    if (box.width > 0 && box.height > 0) {
      const pad = Math.max(box.width, box.height) * 0.04;
      svg.setAttribute(
        "viewBox",
        [
          box.x - pad,
          box.y - pad,
          box.width + 2 * pad,
          box.height + 2 * pad,
        ].join(" "),
      );
    }
  }, [id, overrides?.[id]]);
  return (
    <span ref={ref} className="original-icon">
      <AppIcon key={iconUrl(id, overrides)} id={id} overrides={overrides} eager={eager} />
      <Apps24Regular className={"icon-fallback "+(eager&&iconUrl(id,overrides)?"":"hidden")} />
    </span>
  );
}
export function nameOf(id, apps) {
  return builtins[id]?.name || apps.find((a) => a.id === id)?.name || "应用";
}
