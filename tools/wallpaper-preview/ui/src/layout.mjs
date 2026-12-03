export const widgetKinds = {
  cpu: {
    name: "处理器",
    subtitle: "CPU 使用率",
    unit: "%",
    key: "cpu.total.load",
    temp: "cpu.package.temp",
    accent: "#a6d1ff",
  },
  gpu: {
    name: "显卡",
    subtitle: "GPU 使用率",
    unit: "%",
    key: "gpu.core.load",
    temp: "gpu.core.temp",
    accent: "#c1b2ff",
  },
  memory: {
    name: "内存",
    subtitle: "内存使用率",
    unit: "%",
    key: "memory.load",
    accent: "#a9dfce",
  },
  power: {
    name: "整机功率",
    subtitle: "实时功率",
    unit: "W",
    accent: "#ffe0a4",
  },
  energy: {
    name: "今日耗电",
    subtitle: "用电统计",
    unit: "kWh",
    accent: "#ffe0a4",
  },
  network: {
    name: "网络",
    subtitle: "实时上下行",
    unit: "MB/s",
    accent: "#99d7ee",
  },
};
export const defaults = {
  size: 40,
  zoom: 1.18,
  radius: 76,
  gap: 9,
  x: 50,
  bottom: 80,
  opacity: 0.6,
  blur: 20,
  hover: true,
  autoHide: true,
  labels: true,
  clock: true,
  clockX: 50,
  clockY: 12,
  clockSize: 68,
  clockFont: "segoe",
  clockColor: "#FFFFFF",
  clock24: false,
  clockSeconds: false,
  clockDate: false,
  applications: null,
  appOrder: [],
  folders: [],
  dockRevision: 1,
  dockRevealRevision: 1,
  wallpaperId: "default",
  items: [
    "allapps",
    "seein",
    "files",
    "pdf",
    "browser",
    "steam",
    "downloads",
    "trash",
  ],
  widgets: [
    { id: "cpu", kind: "cpu", size: "small", style: "glass", x: 12, y: 32 },
    { id: "gpu", kind: "gpu", size: "small", style: "glass", x: 12, y: 58 },
    {
      id: "memory",
      kind: "memory",
      size: "small",
      style: "glass",
      x: 28,
      y: 32,
    },
    {
      id: "energy",
      kind: "energy",
      size: "small",
      style: "glass",
      x: 28,
      y: 58,
    },
  ],
};
export function dockScale(distance, radius, zoom) {
  return (
    1 +
    (zoom - 1) *
      (distance >= radius
        ? 0
        : (1 + Math.cos((Math.PI * Math.max(0, distance)) / radius)) / 2)
  );
}
export function dockLeft(width, total, percent) {
  return Math.max(
    12,
    Math.min(
      Math.max(12, width - total - 12),
      (width * percent) / 100 - total / 2,
    ),
  );
}
export function moveBefore(order, id, target) {
  if (id === target || !order.includes(id) || !order.includes(target))
    return order;
  const targetIndex = order.indexOf(target),
    next = order.filter((x) => x !== id);
  next.splice(targetIndex, 0, id);
  return next;
}
export function orderApps(apps, order) {
  const known = new Map(apps.map((a) => [a.id, a]));
  return [
    ...[...new Set(order)]
      .filter((id) => known.has(id))
      .map((id) => {
        const a = known.get(id);
        known.delete(id);
        return a;
      }),
    ...known.values(),
  ];
}
// Folder membership changes only this preview's launcher layout.
export function groupApplications(folders, order, source, target, newId) {
  if (source === target || source.startsWith("folder-"))
    return { folders, appOrder: order };
  const cleaned = folders.map((f) => ({
    ...f,
    items: f.items.filter((id) => id !== source),
  }));
  const existing = cleaned.find((f) => f.id === target);
  const folder = existing
    ? { ...existing, items: [...existing.items, source] }
    : { id: newId, name: "文件夹", items: [target, source] };
  const next = cleaned.filter(
    (f) => f.id !== folder.id && f.items.length && !f.items.includes(target),
  );
  next.push(folder);
  const at = order
    .slice(0, order.indexOf(target))
    .filter((id) => id !== source && id !== folder.id).length;
  const result = order.filter(
    (id) => id !== source && id !== target && id !== folder.id,
  );
  result.splice(Math.max(0, Math.min(at, result.length)), 0, folder.id);
  return { folders: next, appOrder: result };
}
export function removeFromFolder(folders, folderId, appId) {
  return folders
    .map((f) =>
      f.id === folderId
        ? { ...f, items: f.items.filter((id) => id !== appId) }
        : f,
    )
    .filter((f) => f.items.length);
}
export function normalizeFolders(folders, appOrder, selected = null) {
  const enabled = selected == null ? null : new Set(selected),
    seen = new Set();
  const cleaned = folders.map((f) => ({
    ...f,
    items: f.items.filter(
      (id) =>
        (!enabled || enabled.has(id)) && !seen.has(id) && (seen.add(id), true),
    ),
  }));
  const byId = new Map(cleaned.map((f) => [f.id, f]));
  const order = appOrder.flatMap((id) => {
    const folder = byId.get(id);
    return folder
      ? folder.items.length < 2
        ? folder.items
        : [id]
      : id.startsWith("folder-")
        ? []
        : [id];
  });
  return {
    folders: cleaned.filter((f) => f.items.length >= 2),
    appOrder: [...new Set(order)],
  };
}
export function insertBeside(order, source, target, side) {
  if (source === target || !order.includes(source) || !order.includes(target))
    return order;
  const result = order.filter((id) => id !== source),
    at = result.indexOf(target) + (side === "after" ? 1 : 0);
  result.splice(at, 0, source);
  return result;
}
export function positionWithin(
  x,
  y,
  width,
  height,
  viewportWidth,
  viewportHeight,
) {
  return {
    x: Math.max(
      width / 2 + 12,
      Math.min(viewportWidth - width / 2 - 12, (viewportWidth * x) / 100),
    ),
    y: Math.max(
      height / 2 + 12,
      Math.min(viewportHeight - height / 2 - 12, (viewportHeight * y) / 100),
    ),
  };
}
export function clockText(date, use24, seconds) {
  let h = date.getHours();
  if (!use24) h = h % 12 || 12;
  return (
    String(h).padStart(2, "0") +
    ":" +
    String(date.getMinutes()).padStart(2, "0") +
    (seconds ? ":" + String(date.getSeconds()).padStart(2, "0") : "")
  );
}
