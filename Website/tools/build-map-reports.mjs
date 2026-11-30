// Publish only the reporting path. Never regenerate or deploy the release feed.
import { readFile, writeFile, mkdir, rm } from 'node:fs/promises';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
const root=fileURLToPath(new URL('../',import.meta.url));
const out=root+'dist-map-reports';
await rm(out,{recursive:true,force:true});
await mkdir(out+'/report-map/assets',{recursive:true});
const values={PAGE_TITLE:'Report a map issue',DESCRIPTION:'Review and report unavailable lifts and car-park sections in Earth Unscripted.',PATH:'/report-map',PRELOAD:'',PAGE_CLASS:'page-document',NAVIGATION:'<a href="/game">The game</a><a href="/download">Download</a><a href="/project">The project</a>',CONTENT:await readFile(root+'templates/report-map.html','utf8'),YEAR:String(new Date().getUTCFullYear()),EXTRA_SCRIPT:'<script type="module" src="/report-map/assets/map-report.mjs"></script>'};
let html=(await readFile(root+'templates/layout.html','utf8')).replace(/\{\{(\w+)\}\}/g,(_,key)=>{if(!(key in values))throw Error('Unknown template field '+key);return values[key];});
// Artwork remains served by the main site. Scope only the assets this page owns.
for(const name of ['site.css','site.js','favicon.svg','map-report.mjs']){
  html=html.replaceAll('"/assets/'+name+'"','"/report-map/assets/'+name+'"');
  const data=await readFile(root+'public/assets/'+name);
  const digest=createHash('sha256').update(data).digest('hex').slice(0,12);
  const dot=name.lastIndexOf('.'), versioned=name.slice(0,dot)+'.'+digest+name.slice(dot);
  html=html.replaceAll('/report-map/assets/'+name,'/report-map/assets/'+versioned);
  await writeFile(out+'/report-map/assets/'+versioned,data);
}
await writeFile(out+'/report-map/index.html',html);
console.log('Built isolated /report-map page; no release metadata included.');
