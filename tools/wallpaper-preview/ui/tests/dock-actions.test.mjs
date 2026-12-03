import test from 'node:test';
import assert from 'node:assert/strict';
import {dockCommand,isPopupEntry} from '../src/dockModel.mjs';

test('popup controls always invoke their toggle even when native glass and content windows are enumerated',()=>{
  const paired=[{handle:'input',title:'文件'},{handle:'glass',title:'文件'}];
  for(const id of ['files','allapps','launcher','clipboard']){
    assert.equal(isPopupEntry(id),true);
    for(const windows of [[],paired.slice(0,1),paired])assert.equal(dockCommand(id,windows),'action');
  }
});
test('ordinary applications retain launch, single-window toggle and multi-window preview',()=>{
  assert.equal(dockCommand('steam',[]),'action');
  assert.equal(dockCommand('steam',[{handle:'1'}]),'toggle-window');
  assert.equal(dockCommand('steam',[{handle:'1'},{handle:'2'}]),'preview');
});
