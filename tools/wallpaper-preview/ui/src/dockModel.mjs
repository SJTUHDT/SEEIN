const anchors = ["downloads", "trash"];
export function dockOrder(pinned, running) {
  const fixed = [...new Set(pinned)];
  return [...fixed.filter(id => !anchors.includes(id)), ...new Set(running.filter(id => !fixed.includes(id))), ...anchors.filter(id => fixed.includes(id))];
}
export function pinnedOrder(display, pinned) {
  const saved = [...new Set([...display.filter(id => pinned.includes(id)), ...pinned])];
  return dockOrder(saved, []);
}
export const isPopupEntry = id => ["files", "allapps", "launcher", "clipboard"].includes(id);
export function dockCommand(id, windows = []) {
  if (isPopupEntry(id) || !windows.length) return "action";
  return windows.length === 1 ? "toggle-window" : "preview";
}
