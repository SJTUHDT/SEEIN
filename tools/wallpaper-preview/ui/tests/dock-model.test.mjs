import test from 'node:test';
import assert from 'node:assert/strict';
import {dockOrder,pinnedOrder} from '../src/dockModel.mjs';
test('pinned apps lead, running apps follow and utility anchors stay at the right',()=>{
  assert.deepEqual(dockOrder(['trash','steam','downloads','files'],['editor','steam','browser','editor']),['steam','files','editor','browser','downloads','trash']);
});
test('unpinning a running app moves it into the running group until its last window closes',()=>{
  assert.deepEqual(dockOrder(['files','downloads','trash'],['steam','browser']),['files','steam','browser','downloads','trash']);
  assert.deepEqual(dockOrder(['files','downloads','trash'],['browser']),['files','browser','downloads','trash']);
});
test('dragging cannot accidentally save temporary running apps as pinned',()=>{
  assert.deepEqual(pinnedOrder(['browser','files','editor','downloads','trash'],['files','browser','trash','downloads']),['browser','files','downloads','trash']);
});
test('missing anchors are not re-added and empty pinned lists still show running apps',()=>{
  assert.deepEqual(dockOrder([],['editor','browser']),['editor','browser']);
  assert.deepEqual(pinnedOrder(['editor'],[]),[]);
});
