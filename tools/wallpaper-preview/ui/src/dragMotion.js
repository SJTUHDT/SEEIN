import { useLayoutEffect, useRef } from "react";

export const DRAG_HOLD_MS = 400;
export const DRAG_SLOP_PX = 5;
export function passedDragSlop(start, x, y) {
  return Math.hypot(x - start.x, y - start.y) > DRAG_SLOP_PX;
}

// Capture the visible positions before a reorder, including any in-flight motion.
// Animate from those positions to the newly committed slots, without layout thrash.
export function useReflowMotion() {
  const pending = useRef(null);
  function capture(container, source) {
    if (!container) return;
    pending.current = {
      container,
      source,
      rects: new Map(
        [...container.children]
          .filter((e) => e.dataset.appId || e.dataset.dockId)
          .map((e) => [
            e.dataset.appId || e.dataset.dockId,
            e.getBoundingClientRect(),
          ]),
      ),
    };
  }
  useLayoutEffect(() => {
    const p = pending.current;
    if (!p) return;
    pending.current = null;
    const reduced = matchMedia("(prefers-reduced-motion: reduce)").matches;
    for (const e of p.container.children) {
      const id = e.dataset.appId || e.dataset.dockId,
        old = p.rects.get(id);
      e.getAnimations().forEach((a) => a.cancel());
      if (!old || id === p.source) continue;
      const now = e.getBoundingClientRect(),
        dx = old.left - now.left,
        dy = old.top - now.top;
      if (!reduced && (Math.abs(dx) > 0.5 || Math.abs(dy) > 0.5))
        e.animate(
          [
            { translate: `${dx}px ${dy}px` },
            { translate: "0 0" },
          ],
          { duration: 230, easing: "cubic-bezier(.22,.8,.2,1)" },
        );
    }
  });
  return capture;
}

export function nearestSlot(rects, x, y, scroll = 0, horizontal = false) {
  let index = -1,
    best = Infinity;
  rects.forEach((r, i) => {
    const dx = x - (r.left + r.width / 2),
      dy = horizontal ? 0 : y - (r.top + r.height / 2 - scroll),
      distance = dx * dx + dy * dy;
    if (distance < best) {
      best = distance;
      index = i;
    }
  });
  return index;
}
// The central 46% of a tile is reserved for grouping. Side strips insert before/after.
// Measure from the dragged icon's centre so grabbing its edge does not alter intent.
export function applicationDropZone(rect, x, y, scroll = 0, canMerge = true) {
  const cx = rect.left + rect.width / 2,
    cy = rect.top - scroll + (rect.iconCenterY ?? 37);
  const rx = Math.min(32, rect.width * 0.23),
    ry = Math.min(29, (rect.iconSize ?? 57) * 0.48);
  if (canMerge && Math.abs(x - cx) <= rx && Math.abs(y - cy) <= ry)
    return "merge";
  return x < cx ? "before" : "after";
}
