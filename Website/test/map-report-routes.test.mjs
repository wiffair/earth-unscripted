import test from 'node:test';
import assert from 'node:assert/strict';
import {reportFetch} from '../src/map-report-routes.mjs';
test('report route is read-only and never forwards submitted files',async()=>{
 let calls=0;
 const env={ASSETS:{fetch:async()=>{calls++;return new Response('page');}}};
 const result=await reportFetch(new Request('https://earthunscripted.com/report-map',{method:'POST',body:'private report'}),env);
 assert.equal(result.status,405);assert.equal(calls,0);
});
test('scoped page and asset routes cannot replace release or account paths',async()=>{
 const paths=[];
 const env={ASSETS:{fetch:async request=>{paths.push(new URL(request.url).pathname);return new Response('page');}}};
 for(const path of ['/report-map','/report-map/','/report-map/assets/map-report.012345678abc.mjs']){
   const result=await reportFetch(new Request('https://earthunscripted.com'+path+'?unused=value'),env);
   assert.equal(result.status,200);assert.equal(result.headers.get('Referrer-Policy'),'no-referrer');
   assert.match(result.headers.get('Content-Security-Policy'),/connect-src 'none'/);
 }
 assert.deepEqual(paths,['/report-map/index.html','/report-map/index.html','/report-map/assets/map-report.012345678abc.mjs']);
 for(const path of ['/download','/healthz','/report-map-other','/report-map/assets/private.json']){
   assert.equal((await reportFetch(new Request('https://earthunscripted.com'+path),env)).status,404);
 }
 assert.equal(paths.length,3);
});
