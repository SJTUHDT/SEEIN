import {useEffect,useState} from 'react';
import {glassLuminance,inkForLuminance,LIGHT_INK} from './dockContrast.mjs';
export function useDockInk(source,nativeLuminance,opacity,filter) {
  const [fallback,F]=useState(null),[ink,S]=useState(LIGHT_INK);
  useEffect(()=>{
    let active=true;const image=new Image();
    image.onload=()=>{if(!active)return;try{const canvas=document.createElement('canvas');canvas.width=16;canvas.height=4;const ctx=canvas.getContext('2d',{willReadFrequently:true});ctx.filter=filter||'none';ctx.drawImage(image,0,image.height*.7,image.width,image.height*.3,0,0,16,4);const data=ctx.getImageData(0,0,16,4).data;let r=0,g=0,b=0;for(let i=0;i<data.length;i+=4){r+=data[i];g+=data[i+1];b+=data[i+2];}F(glassLuminance(r/64,g/64,b/64,opacity));}catch{}};
    image.src=source;return()=>{active=false;image.onload=null;};
  },[source,opacity,filter]);
  useEffect(()=>{const value=Number.isFinite(nativeLuminance)?nativeLuminance:fallback;S(previous=>inkForLuminance(value,previous));},[nativeLuminance,fallback]);
  return ink;
}
