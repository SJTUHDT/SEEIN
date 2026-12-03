import test from "node:test";
import assert from "node:assert/strict";
import { dockScale, dockLeft } from "../src/layout.mjs";
test("magnification never exceeds the selected cap and decays continuously", () => {
  for (const radius of [20, 76, 180])
    for (const zoom of [1, 1.18, 1.6]) {
      let previous = Infinity;
      for (let d = 0; d <= radius * 2; d += 0.25) {
        const scale = dockScale(d, radius, zoom);
        assert.ok(scale >= 1 && scale <= zoom + 1e-10);
        assert.ok(scale <= previous + 1e-10);
        previous = scale;
      }
      assert.equal(dockScale(0, radius, zoom), zoom);
      assert.equal(dockScale(radius, radius, zoom), 1);
    }
});
test("horizontal positioning stays inside the desktop and supports both sides", () => {
  for (const viewport of [980, 1280, 2560])
    for (const total of [24, 407, 768])
      for (const x of [0, 15, 50, 90, 100]) {
        const left = dockLeft(viewport, total, x);
        assert.ok(left >= 12);
        assert.ok(left + total <= viewport - 12);
      }
  assert.ok(dockLeft(1280, 407, 25) < dockLeft(1280, 407, 75));
});
