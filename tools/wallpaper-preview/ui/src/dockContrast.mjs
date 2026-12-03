export const LIGHT_INK='#f1f5fb', DARK_INK='#24344a';
export function inkForLuminance(luminance, previous=LIGHT_INK) {
  if(!Number.isFinite(luminance))return previous;
  // Hysteresis avoids flickering near the crossover in a moving background.
  if(previous===DARK_INK)return luminance<.18?LIGHT_INK:DARK_INK;
  return luminance>.26?DARK_INK:LIGHT_INK;
}
export function glassLuminance(r,g,b,opacity) {
  const linear=c=>{const s=c/255;return s<=.04045?s/12.92:((s+.055)/1.055)**2.4;};
  const a=Math.max(0,Math.min(1,opacity));
  return .2126*linear(r*(1-a)+244*a)+.7152*linear(g*(1-a)+247*a)+.0722*linear(b*(1-a)+254*a);
}
