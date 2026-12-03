import {test} from 'node:test';
import assert from 'node:assert/strict';
import {inkForLuminance,glassLuminance,LIGHT_INK,DARK_INK} from '../src/dockContrast.mjs';
test('dark and light backgrounds choose contrasting shared ink',()=>{
 assert.equal(inkForLuminance(0),LIGHT_INK);assert.equal(inkForLuminance(1),DARK_INK);
 assert.equal(inkForLuminance(glassLuminance(0,0,0,.1)),LIGHT_INK);
 assert.equal(inkForLuminance(glassLuminance(255,255,255,.1)),DARK_INK);
});
test('video brightness around crossover keeps its previous ink',()=>{
 let dark=DARK_INK,light=LIGHT_INK;
 for(const value of [.19,.22,.25,.20,.23]){dark=inkForLuminance(value,dark);light=inkForLuminance(value,light);assert.equal(dark,DARK_INK);assert.equal(light,LIGHT_INK);}
 assert.equal(inkForLuminance(.1,dark),LIGHT_INK);assert.equal(inkForLuminance(NaN,dark),dark);
});
