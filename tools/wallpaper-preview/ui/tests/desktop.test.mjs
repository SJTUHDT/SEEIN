import test from 'node:test';
import assert from 'node:assert/strict';
import {moveBefore,orderApps,positionWithin,clockText} from '../src/layout.mjs';
test('dragging to either side changes slot without losing applications',()=>{const original=['a','b','c','d'];assert.deepEqual(moveBefore(original,'a','b'),['b','a','c','d']);assert.deepEqual(moveBefore(original,'d','a'),['d','a','b','c']);assert.deepEqual(original,['a','b','c','d']);});
test('saved app order handles removed, added and duplicate entries',()=>{const apps=[{id:'a'},{id:'b'},{id:'new'}];assert.deepEqual(orderApps(apps,['b','removed','b','a']).map(a=>a.id),['b','a','new']);});
test('independent widgets stay fully inside the viewport',()=>{for(const width of [152,320])for(const x of [-20,0,50,100,120])for(const y of [-20,0,50,100,120]){const p=positionWithin(x,y,width,152,980,620);assert.ok(p.x-width/2>=12);assert.ok(p.x+width/2<=968);assert.ok(p.y-76>=12);assert.ok(p.y+76<=608);}});
test('clock handles midnight/noon, hour mode and optional seconds',()=>{assert.equal(clockText(new Date(2026,0,1,0,7,3),false,false),'12:07');assert.equal(clockText(new Date(2026,0,1,12,7,3),false,true),'12:07:03');assert.equal(clockText(new Date(2026,0,1,23,7,3),true,true),'23:07:03');});
