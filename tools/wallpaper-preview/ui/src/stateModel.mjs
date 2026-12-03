// Keep unchanged configuration/assets by reference so telemetry cannot restart
// Dock effects, trigger layout reads or refresh the application icon grid.
export function retainEqual(previous, next) {
  return previous != null && JSON.stringify(previous) === JSON.stringify(next) ? previous : next;
}
export function hostSnapshot(previous, next, config) {
  return {...next, config, assets:retainEqual(previous.assets,next.assets),appearance:retainEqual(previous.appearance,next.appearance),background:retainEqual(previous.background,next.background)};
}
