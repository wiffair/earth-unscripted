const codes = new Set(['pedestrian-lift-floor-unresolved', 'car-park-physical-fit', 'road-physical-fit', 'private-underground-access-physical-fit']);
const text = (value, length = 128) => typeof value === 'string' ? value.slice(0, length) : '';
const id = value => typeof value === 'string' && /^\d{1,24}$/.test(value) ? value : '';
const floor = value => typeof value === 'string' && /^[\p{L}\p{N}+.,; _-]{0,64}$/u.test(value) ? value : '(unrecognised labels; retained in local source)';

/** Read only the map-report schema. Never include unknown fields or raw logs. */
export function reportBody(raw) {
  if (typeof raw !== 'string' || new TextEncoder().encode(raw).length > 2 * 1024 * 1024)
    throw new Error('Choose a map issue JSON file smaller than 2 MB.');
  const data = JSON.parse(raw);
  if (data?.format !== 'EarthUnscriptedMapIssueReport1' || !Array.isArray(data.issues) || data.issues.length > 512)
    throw new Error('This is not a map issue report. Export map issues from Help & About.');
  const latitude = data.world?.latitude, longitude = data.world?.longitude;
  if (!Number.isFinite(latitude) || !Number.isFinite(longitude) || Math.abs(latitude) > 90 || Math.abs(longitude) > 180)
    throw new Error('The report has invalid map coordinates.');
  const version = typeof data.gameVersion === 'string' && /^[a-zA-Z0-9.+_-]{1,64}$/.test(data.gameVersion) ? data.gameVersion : 'unknown';
  const lines = ['Map issue report', '', `Game: ${version}`,
    `Worker recipe: ${/^[a-f0-9]{64}$/.test(data.workerRecipe) ? data.workerRecipe : 'unknown'}`,
    `Game-map origin (WGS84): ${latitude.toFixed(7)}, ${longitude.toFixed(7)}`, ''];
  // Overlapping streamed areas repeat the same source connections. Keep a
  // bounded preview useful by showing unavailable roads before optional lifts,
  // and counting a source connection once. The original file retains all rows.
  const priority = new Map(['road-physical-fit', 'private-underground-access-physical-fit', 'car-park-physical-fit', 'pedestrian-lift-floor-unresolved'].map((code, index) => [code, index]));
  const seen = new Set();
  const issues = data.issues.filter(issue => codes.has(issue?.code)).filter(issue => {
    const ids = [...new Set((Array.isArray(issue.sourceIds) ? issue.sourceIds.slice(0, 256) : []).map(id).filter(Boolean))].sort();
    if (!id(issue.nodeId) && !id(issue.wayId) && !ids.length) return true;
    const key = JSON.stringify([issue.code, id(issue.nodeId), id(issue.wayId), ids, floor(issue.approachLevel), floor(issue.servedLevels)]);
    if (seen.has(key)) return false;
    seen.add(key); return true;
  }).sort((a, b) => priority.get(a.code) - priority.get(b.code));
  let count = 0;
  for (const issue of issues) {
    if (count === 8) break;
    count++;
    const ids = [...new Set([id(issue.wayId), ...(Array.isArray(issue.sourceIds) ? issue.sourceIds.slice(0, 256).map(id) : [])].filter(Boolean))];
    lines.push(`${count}. ${issue.code}`, `   Result: ${issue.code === 'pedestrian-lift-floor-unresolved' ? 'Lift connection unavailable in the game; real-world condition unknown' : issue.code === 'road-physical-fit' ? 'Affected road section temporarily closed in the game; surviving roads retained; real-world condition unknown' : issue.code === 'private-underground-access-physical-fit' ? 'Affected private underground access closed in the game; surviving roads retained; real-world condition unknown' : 'Affected car-park section closed; remaining geometry kept where valid'}`);
    if (id(issue.nodeId)) lines.push(`   OSM node: ${id(issue.nodeId)}`);
    if (ids.length) lines.push(`   OSM ways: ${ids.slice(0, 10).join(', ')}${ids.length > 10 ? ' (additional IDs in local report)' : ''}`);
    if (Number.isInteger(issue.areaX) && Number.isInteger(issue.areaZ)) lines.push(`   Streamed area: ${issue.areaX}, ${issue.areaZ}`);
    if (issue.code === 'pedestrian-lift-floor-unresolved') lines.push(`   Approach labels: ${floor(issue.approachLevel)}`, `   Lift labels: ${floor(issue.servedLevels)}`);
    lines.push('');
  }
  if (!count) throw new Error('No recognised contained map issues are present in this file.');
  if (data.issues.length > count) lines.push('Duplicate or additional entries are omitted from this preview. Road closures are shown first. Keep the original local file for further investigation.', '');
  lines.push('What I observed:', '', 'Expected behaviour:', 'The rest of the map should remain usable while affected sections are unavailable.');
  return lines.join('\n');
}

export function issueUrl(body) {
  if (typeof body !== 'string' || body.length > 7000) throw new Error('Report preview is too large.');
  const url = new URL('https://github.com/wiffair/earth-unscripted/issues/new');
  url.searchParams.set('title', 'Map issue: unavailable road, lift or car-park section');
  url.searchParams.set('body', body);
  return url.href;
}

if (typeof document !== 'undefined') {
  const file = document.querySelector('#map-report-file'), preview = document.querySelector('#map-report-preview');
  const consent = document.querySelector('#map-report-consent'), open = document.querySelector('#map-report-open'), status = document.querySelector('#map-report-status');
  const pasted = document.querySelector('#map-report-paste'), review = document.querySelector('#map-report-review');
  let body = '', selection = 0;
  const update = () => { open.disabled = !body || !consent.checked; };
  const reset = () => { selection++; body = ''; preview.value = ''; consent.checked = false; update(); };
  const show = raw => {
    try {
      const result = reportBody(raw); issueUrl(result);
      body = result; preview.value = result;
      status.textContent = 'Ready to review. Nothing has been uploaded.';
    } catch (error) { status.textContent = error instanceof SyntaxError ? 'This report is not valid JSON.' : error.message; }
    update();
  };
  consent.addEventListener('change', update);
  pasted.addEventListener('input', () => { reset(); status.textContent = 'Review the pasted report before continuing.'; });
  review.addEventListener('click', () => { reset(); file.value = ''; show(pasted.value); });
  file.addEventListener('change', async () => {
    reset(); const current = selection;
    const selected = file.files?.[0]; if (!selected) return;
    try {
      if (selected.size > 2 * 1024 * 1024) throw new Error('Choose a map issue JSON file smaller than 2 MB.');
      const raw = await selected.text();
      if (current === selection) show(raw);
    } catch (error) { if (current === selection) status.textContent = error.message; }
    update();
  });
  open.addEventListener('click', () => { if (body && consent.checked) window.open(issueUrl(body), '_blank', 'noopener,noreferrer'); });
}
