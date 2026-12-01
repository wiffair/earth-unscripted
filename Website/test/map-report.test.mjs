import test from 'node:test';
import assert from 'node:assert/strict';
import { reportBody, issueUrl } from '../public/assets/map-report.mjs';

const report = () => ({format:'EarthUnscriptedMapIssueReport1',gameVersion:'0.24.1-beta.33f',workerRecipe:'a'.repeat(64),world:{latitude:47.36,longitude:8.54},issues:[{code:'pedestrian-lift-floor-unresolved',nodeId:'123',wayId:'456',approachLevel:'0;1',servedLevels:'-1;0;1',areaX:0,areaZ:-1}]});

test('review retains multi-label landings without claiming a real-world lift failure', () => {
  const body=reportBody(JSON.stringify(report()));
  assert.match(body,/Approach labels: 0;1/);assert.match(body,/real-world condition unknown/);
  const url=new URL(issueUrl(body));assert.equal(url.origin,'https://github.com');
  assert.equal(url.pathname,'/wiffair/earth-unscripted/issues/new');assert.equal(url.searchParams.get('body'),body);
});
test('unknown private data and malicious source labels never enter a submitted preview', () => {
  const data=report();data.password='PRIVATE_SECRET';data.logs='/home/example/driver-learning.json';
  data.issues[0].endpoint='https://example.invalid/?token=PRIVATE_SECRET';data.issues[0].approachLevel='@someone\n[link](https://evil.invalid)';
  const body=reportBody(JSON.stringify(data));assert.doesNotMatch(body,/PRIVATE_SECRET|driver-learning|@someone|evil.invalid/);
});
test('wrong report types, invalid coordinates and oversized imports are rejected locally', () => {
  assert.throws(()=>reportBody('{"format":"diagnostics"}'));
  const data=report();data.world.latitude=999;assert.throws(()=>reportBody(JSON.stringify(data)));
  assert.throws(()=>reportBody(' '.repeat(2*1024*1024+1)));
});
test('large valid issue sets produce a bounded review URL and keep closure semantics', () => {
  const data=report();data.issues=Array.from({length:128},()=>({code:'car-park-physical-fit',sourceIds:Array.from({length:256},(_,i)=>'1'.repeat(20)+i)}));
  const body=reportBody(JSON.stringify(data));assert.ok(body.length<7000);assert.match(body,/car-park section closed/);assert.match(body,/omitted/);assert.doesNotThrow(()=>issueUrl(body));
});

test('blocked public roads are reportable without exporting unknown diagnostics', () => {
 const data=report();data.issues=[{code:'road-physical-fit',sourceIds:['201009262','80377817'],areaX:-1,areaZ:-1,certificate:{secret:'PRIVATE_SECRET'}}];
 const body=reportBody(JSON.stringify(data));assert.match(body,/road section temporarily closed/);assert.match(body,/201009262, 80377817/);assert.match(body,/real-world condition unknown/);assert.doesNotMatch(body,/PRIVATE_SECRET/);assert.match(new URL(issueUrl(body)).searchParams.get('title'),/road/);
});


test('repeated lift rows cannot hide a road closure behind the eight-item preview limit', () => {
 const data=report();data.issues=Array.from({length:16},(_,i)=>({...data.issues[0],areaX:i}));
 data.issues.push({code:'road-physical-fit',sourceIds:['201009262'],areaX:-1,areaZ:-1});
 const body=reportBody(JSON.stringify(data));assert.match(body,/1\. road-physical-fit/);assert.match(body,/201009262/);
 assert.equal((body.match(/pedestrian-lift-floor-unresolved/g)||[]).length,1);assert.match(body,/Duplicate or additional/);
});
test('private underground access closures can be reported and never imply a real-world closure', () => {
 const data=report();data.issues=[{code:'private-underground-access-physical-fit',sourceIds:['123456']}];
 const body=reportBody(JSON.stringify(data));assert.match(body,/private underground access closed in the game/);assert.match(body,/123456/);assert.match(body,/real-world condition unknown/);
});
