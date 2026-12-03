import test from 'node:test';
import assert from 'node:assert/strict';
import {hostSnapshot,retainEqual} from '../src/stateModel.mjs';
test('sensor refresh retains Dock configuration, assets, appearance and wallpaper references',()=>{
  const previous={config:{items:['files'],widgets:[]},assets:{fonts:[],icons:{}},appearance:{dark:false},background:{id:'a'},metrics:{watts:40}};
  const next=structuredClone(previous);next.metrics.watts=50;
  const config=retainEqual(previous.config,next.config);const merged=hostSnapshot(previous,next,config);
  for(const key of ['config','assets','appearance','background'])assert.equal(merged[key],previous[key]);
  assert.equal(merged.metrics.watts,50);
});
test('real edits and theme switches replace only changed values',()=>{
  const previous={assets:{fonts:[],icons:{}},appearance:{dark:false},background:{id:'a'}};
  const next=structuredClone(previous);next.appearance.dark=true;next.assets.icons.files='custom.png';
  const merged=hostSnapshot(previous,next,{items:['files']});
  assert.notEqual(merged.assets,previous.assets);assert.notEqual(merged.appearance,previous.appearance);assert.equal(merged.background,previous.background);
});
