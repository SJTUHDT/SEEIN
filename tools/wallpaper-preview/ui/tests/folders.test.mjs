import test from 'node:test';
import assert from 'node:assert/strict';
import {groupApplications,removeFromFolder} from '../src/layout.mjs';
test('dragging an app onto another creates a folder and preserves every entry',()=>{
 const result=groupApplications([],['a','b','c','d'],'d','b','folder-1');
 assert.deepEqual(result.folders,[{id:'folder-1',name:'文件夹',items:['b','d']}]);
 assert.deepEqual(result.appOrder,['a','folder-1','c']);
});
test('adding to an existing folder preserves its first four and appends in order',()=>{
 const folder={id:'folder-1',name:'常用',items:['a','b','c','d']};
 const r=groupApplications([folder],['folder-1','e'],'e','folder-1','unused');
 assert.deepEqual(r.folders[0].items,['a','b','c','d','e']);
 assert.deepEqual(r.folders[0].items.slice(0,4),['a','b','c','d']);
 assert.deepEqual(r.appOrder,['folder-1']); assert.deepEqual(folder.items,['a','b','c','d']);
});
test('moving an app out preserves other folders and removes an empty folder',()=>{
 const folders=[{id:'f',items:['a','b']},{id:'g',items:['c']}];
 assert.deepEqual(removeFromFolder(folders,'f','a')[0].items,['b']);
 assert.deepEqual(removeFromFolder(folders,'g','c'),[{id:'f',items:['a','b']}]);
});
test('folders cannot be nested or dropped onto themselves',()=>{
 const f=[{id:'folder-1',items:['a','b']}], order=['folder-1','c'];
 assert.deepEqual(groupApplications(f,order,'folder-1','c','new'),{folders:f,appOrder:order});
 assert.deepEqual(groupApplications(f,order,'c','c','new'),{folders:f,appOrder:order});
});
