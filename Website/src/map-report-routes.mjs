/** @param {Request} request @param {{ASSETS: {fetch(request:Request):Promise<Response>}}} env */
export async function reportFetch(request,env){
  const url=new URL(request.url);
  if(request.method!=='GET'&&request.method!=='HEAD')return new Response('Method not allowed',{status:405,headers:{Allow:'GET, HEAD'}});
  if(url.pathname==='/report-map/healthz')return Response.json({status:'ok',feature:'map-reports',format:'EarthUnscriptedMapIssueReport1'});
  const page=url.pathname==='/report-map'||url.pathname==='/report-map/';
  const asset=/^\/report-map\/assets\/(?:site\.[a-f0-9]{12}\.(?:css|js)|favicon\.[a-f0-9]{12}\.svg|map-report\.[a-f0-9]{12}\.mjs)$/.test(url.pathname);
  if(!page&&!asset)return new Response('Not found',{status:404});
  if(page)url.pathname='/report-map/index.html';
  url.search='';
  const response=await env.ASSETS.fetch(new Request(url,request));
  const headers=new Headers(response.headers);
  headers.set('X-Content-Type-Options','nosniff');
  headers.set('Referrer-Policy','no-referrer');
  headers.set('Content-Security-Policy',"default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'none'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'none'");
  // No report content enters this worker: files are read locally in the browser.
  headers.set('Cache-Control',page?'no-cache':'public, max-age=31536000, immutable');
  return new Response(request.method==='HEAD'?null:response.body,{status:response.status,headers});
}
