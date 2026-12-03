import test from 'node:test';
import assert from 'node:assert/strict';
import {nearestSlot} from '../src/dragMotion.js';
import {moveBefore,groupApplications} from '../src/layout.mjs';
const cells=[{left:20,top:70,width:100,height:100},{left:130,top:70,width:100,height:100},{left:20,top:180,width:100,height:100}];
test('movement within the original cell keeps its slot; crossing cells changes it',()=>{assert.equal(nearestSlot(cells,65,110),0);assert.equal(nearestSlot(cells,90,150),0);assert.equal(nearestSlot(cells,175,110),1);assert.equal(nearestSlot(cells,65,220),2);});
test('slot geometry accounts for scrolling instead of chasing moving icons',()=>{assert.equal(nearestSlot(cells,65,120,100),2);assert.equal(nearestSlot(cells,175,500,0,true),1);});
test('moving to a distant grid slot shifts intermediate entries without removing any',()=>{assert.deepEqual(moveBefore(['a','b','c','d'],'a','c'),['b','c','a','d']);assert.deepEqual(moveBefore(['a','b','c','d'],'d','b'),['a','d','b','c']);});
test('grouping before an existing folder does not move the folder past its neighbour',()=>{const r=groupApplications([{id:'folder-1',name:'常用',items:['b']}],['a','folder-1','c'],'a','folder-1','unused');assert.deepEqual(r.appOrder,['folder-1','c']);assert.deepEqual(r.folders[0].items,['b','a']);});
