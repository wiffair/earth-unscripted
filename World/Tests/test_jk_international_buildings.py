"""Offline real-source and failure fixtures; no networking or production caches.
Coordinator owns execution. Run from World: python -m unittest discover -s Tests -p test_jk_international_buildings.py
"""
import copy,hashlib,json,pathlib,sys,tempfile,unittest,urllib.parse
from dataclasses import replace
from unittest.mock import patch
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parents[1]/'Source'))
import international_buildings as bag
from region_frame import RegionFrame
from shapely.geometry import Polygon
from WorldData.catalogue import Catalogue

FIXTURES=pathlib.Path(__file__).parent/'Fixtures/JKInternational'
def fixture(name):return json.loads((FIXTURES/name).read_text())
def receipt(url,data):
 b=bag._encode(data);return dict(url=url,sha256=hashlib.sha256(b).hexdigest(),bytes=len(b))
def page(rows,next_url=None):
 return dict(type='FeatureCollection',features=rows,numberReturned=len(rows),links=[] if next_url is None else [dict(rel='next',href=next_url)])
def feature(identity='0363100012165291',status='Pand in gebruik',x=4.8953):
 return dict(type='Feature',id='fixture-'+identity,properties=dict(identificatie=identity,status=status),geometry=dict(type='Polygon',coordinates=[[[x,52.3703],[x+.0001,52.3703],[x+.0001,52.3704],[x,52.3704],[x,52.3703]]]))
def osm(row,identity=1,**tags):
 p=row['geometry']['coordinates'];return dict(type='way',id=identity,tags=dict(building='yes',**tags),geometry=[dict(lon=x,lat=y) for x,y in p[0]],_holes=[[dict(lon=x,lat=y) for x,y in r] for r in p[1:]])

class InternationalBuildingContracts(unittest.TestCase):
 def frame(self,country='NL'):
  return replace(RegionFrame.legacy_map('jk-nl','fixture',52.3705,4.8955,0,28992,'netherlands','right'),country_code=country)
 def prefer(self,rows,combined=None,load_override=None,frame=None):
  def load(url):
   if load_override:return load_override(url)
   d=fixture('pdok-landing.json') if url==bag.BASE+'?f=json' else fixture('pdok-pand-collection.json') if url==bag.COLLECTION+'?f=json' else page(rows)
   return d,receipt(url,d)
  with tempfile.TemporaryDirectory(prefix='jk-nl-unit-') as root:
   return bag.prefer(combined or dict(elements=[]),frame or self.frame(),(-100,-100,100,100),root,loader=load)
 def test_live_capture_hashes_and_polygons(self):
  ledger=fixture('receipts.json')
  for name,value in ledger.items():
   b=(FIXTURES/name).read_bytes();self.assertEqual(hashlib.sha256(b).hexdigest(),value['sha256']);self.assertEqual(len(b),value['bytes'])
  data=fixture('pdok-pand-window.json');self.assertEqual(data['numberReturned'],25);self.assertFalse(any(l.get('rel')=='next' for l in data['links']))
  for f in data['features']:
   _,status,parts=bag._polygons(f,[0]);self.assertIn(status,bag.PRESENT|bag.ABSENT);self.assertTrue(parts or status not in bag.PRESENT)
  result,receipts=self.prefer(data['features']);self.assertEqual(result['internationalBuildingSource']['status'],'selected');self.assertEqual(len(result['elements']),23);self.assertEqual(result['internationalBuildingSource']['conflictingOfficialFeaturesSkipped'],2);self.assertTrue(all('height' not in p['tags'] for p in result['elements']));self.assertTrue(all(r['release']==fixture('pdok-pand-collection.json')['updated'] for r in receipts))
 def test_official_overlap_retains_ambiguous_osm_without_losing_unrelated_source(self):
  a=feature();b=feature(identity='0363100012165292');third=feature(identity='0363100012165293',x=4.8963);old=osm(a)
  result,_=self.prefer([a,b,third],dict(elements=[old]))
  self.assertEqual(result['internationalBuildingSource']['status'],'selected');self.assertEqual(result['internationalBuildingSource']['conflictingOfficialFeaturesSkipped'],2)
  self.assertIs(result['elements'][0],old);self.assertEqual(len(result['elements']),2);self.assertIn('0363100012165293',result['elements'][1]['id'])
 def test_current_statuses_and_no_proposals_or_demolition(self):
  for state in bag.PRESENT:
   self.assertEqual(len(self.prefer([feature(status=state)])[0]['elements']),1)
  for state in bag.ABSENT|{'future unknown status'}:
   old=osm(feature());result,_=self.prefer([feature(status=state)],dict(elements=[old]));self.assertIs(result['elements'][0],old);self.assertEqual(len(result['elements']),1)
 def test_hole_and_multipart_survive_without_clipping(self):
  f=feature();hole=[[4.89532,52.37032],[4.89532,52.37038],[4.89538,52.37038],[4.89538,52.37032],[4.89532,52.37032]];f['geometry']['coordinates'].append(hole)
  f['geometry']={'type':'MultiPolygon','coordinates':[f['geometry']['coordinates'],feature(x=4.8956)['geometry']['coordinates']]}
  result,_=self.prefer([f]);self.assertEqual(len(result['elements']),2);self.assertEqual(len(result['elements'][0]['_holes']),1)
  self.assertEqual(result['elements'][0]['_holes'][0],[dict(lon=x,lat=y) for x,y in hole]);self.assertEqual(result['elements'][1]['id'],'pdok-bag/0363100012165291/1')
 def test_disconnected_whole_part_outside_query_survives(self):
  f=feature();far=feature(x=4.91)['geometry']['coordinates']
  f['geometry']={'type':'MultiPolygon','coordinates':[f['geometry']['coordinates'],far]}
  result,_=self.prefer([f]);self.assertEqual(result['internationalBuildingSource']['status'],'selected');self.assertEqual(len(result['elements']),2)
  self.assertEqual(result['elements'][1]['geometry'],[dict(lon=x,lat=y) for x,y in far[0]])
  # A feature entirely unrelated to the query still fails closed.
  result,_=self.prefer([feature(x=4.91)]);self.assertEqual(result['internationalBuildingSource']['status'],'fallback');self.assertIn('outside requested',result['internationalBuildingSource']['reason'])
 def test_osm_element_building_and_vertex_limits_preserve_input(self):
  old=osm(feature());second=osm(feature(x=4.8956),2);combined=dict(elements=[old,second])
  for limit,value,reason in [('MAX_OSM_ELEMENTS',1,'element budget'),('MAX_OSM_BUILDINGS',1,'building budget'),('MAX_OSM_POINTS',4,'vertex budget'),('MAX_OSM_OBJECT_POINTS',4,'vertex budget')]:
   with patch.object(bag,limit,value):result,_=self.prefer([feature()],combined)
   self.assertEqual(result['elements'],[old,second]);self.assertEqual(result['internationalBuildingSource']['status'],'fallback');self.assertIn(reason,result['internationalBuildingSource']['reason'])
 def test_raw_relation_member_budget_precedes_geos_work(self):
  old=dict(type='relation',id=7,tags=dict(building='yes'),members=[dict(type='way',geometry=[]) for _ in range(3)])
  with patch.object(bag,'MAX_OSM_RELATION_MEMBERS',2),patch.object(bag,'_osm_polygon',side_effect=AssertionError('must not construct polygon')) as construct:
   result,_=self.prefer([feature()],dict(elements=[old]))
  self.assertEqual(result['elements'],[old]);self.assertIn('relation-member budget',result['internationalBuildingSource']['reason']);construct.assert_not_called()
 def test_osm_deadline_after_polygon_retains_whole_original_input(self):
  old=osm(feature());clock=[0.0];actual=bag._osm_polygon
  def delayed(item):polygon=actual(item);clock[0]=bag.MAX_SECONDS+1;return polygon
  with patch.object(bag.time,'monotonic',side_effect=lambda:clock[0]),patch.object(bag,'_osm_polygon',side_effect=delayed):result,_=self.prefer([feature()],dict(elements=[old]))
  self.assertEqual(result['elements'],[old]);self.assertEqual(result['internationalBuildingSource']['status'],'fallback');self.assertIn('OSM comparison deadline',result['internationalBuildingSource']['reason'])
 def test_projection_deadline_does_not_start_next_expensive_transform(self):
  with patch.object(bag,'shape_transform',side_effect=AssertionError('transform must not begin after deadline')) as transform:
   with self.assertRaises(bag.Unavailable):bag._project_shapes([Polygon([(0,0),(1,0),(1,1),(0,0)])],lambda x,y:(x,y),-1)
  transform.assert_not_called()
 def test_strong_match_enriches_only_matching_building_and_preserves_road(self):
  f=feature();old=osm(f,height='9',**{'roof:shape':'flat'});road=dict(type='way',id=8,tags=dict(highway='service'),geometry=old['geometry']);unmatched=osm(feature(x=4.896),2)
  combined=dict(elements=[road,old,unmatched]);snapshot=copy.deepcopy(combined);result,_=self.prefer([f],combined)
  self.assertEqual(combined,snapshot);self.assertIs(result['elements'][0],road);self.assertIs(result['elements'][1],unmatched);self.assertEqual(result['elements'][2]['tags']['height'],'9');self.assertEqual(result['internationalBuildingSource']['strongMatchesReplaced'],1)
 def test_private_overlap_and_ambiguous_groups_retained(self):
  f=feature();old=osm(f);old['private']=True
  result,_=self.prefer([f],dict(elements=[old]));self.assertEqual(result['elements'],[old])
  old=osm(f);second=osm(f,2);result,_=self.prefer([f],dict(elements=[old,second]));self.assertEqual(result['elements'],[old,second])
 def test_low_overlap_keeps_whole_osm_not_two_solids(self):
  old=osm(feature(x=4.89535));result,_=self.prefer([feature()],dict(elements=[old]));self.assertEqual(result['elements'],[old]);self.assertEqual(result['internationalBuildingSource']['ambiguousGroupsRetained'],1)
 def test_nonbuilding_and_empty_area_not_erased(self):
  old=osm(feature());road=dict(type='way',id=9,tags=dict(highway='residential'));result,_=self.prefer([],dict(elements=[old,road]));self.assertEqual(result['elements'],[old,road])
 def test_country_is_explicit_and_no_other_provider_touched(self):
  combined=dict(elements=[osm(feature())]);result,receipts=self.prefer([feature()],combined,frame=self.frame('GB'));self.assertIs(result,combined);self.assertEqual(receipts,[])
 def test_partial_page_failure_keeps_complete_osm(self):
  old=osm(feature())
  def load(url):
   if url==bag.BASE+'?f=json':d=fixture('pdok-landing.json')
   elif url==bag.COLLECTION+'?f=json':d=fixture('pdok-pand-collection.json')
   else:
    q=urllib.parse.parse_qs(urllib.parse.urlsplit(url).query)
    if 'cursor' in q:raise OSError('fixture interrupted second page')
    d=page([feature()],url+'&cursor=next')
   return d,receipt(url,d)
  result,_=self.prefer([],dict(elements=[old]),load);self.assertEqual(result['elements'],[old]);self.assertEqual(result['internationalBuildingSource']['status'],'fallback')
 def test_unsafe_pagination_never_loaded(self):
  bounds=(4.895,52.37,4.896,52.371);first=bag.ITEMS+'?'+urllib.parse.urlencode(dict(f='json',bbox=','.join(map(str,bounds)),limit=bag.PAGE_LIMIT));calls=[]
  def load(url):calls.append(url);d=page([feature()],'https://example.com/private');return d,receipt(url,d)
  with self.assertRaises(bag.Unavailable):bag.collect_pages(first,bounds,load)
  self.assertEqual(calls,[first])
 def test_url_allowlist_duplicate_queries_and_axis(self):
  b=(4.895,52.37,4.896,52.371);url=bag.ITEMS+'?'+urllib.parse.urlencode(dict(f='json',bbox=','.join(map(str,b)),limit=bag.PAGE_LIMIT))
  self.assertTrue(bag._allowed(url,b));self.assertFalse(bag._allowed(url+'&f=json',b));self.assertFalse(bag._allowed(url.replace('https:','http:'),b));self.assertFalse(bag._allowed(url.replace('api.pdok.nl','api.pdok.nl.example.com'),b));self.assertFalse(bag._allowed(url+'&crs=EPSG:28992',b));self.assertFalse(bag._allowed(url,(52.37,4.895,52.371,4.896)))
 def test_complete_pagination_and_repeated_identity(self):
  b=(4.895,52.37,4.896,52.371);first=bag.ITEMS+'?'+urllib.parse.urlencode(dict(f='json',bbox=','.join(map(str,b)),limit=bag.PAGE_LIMIT));second=first+'&cursor=two'
  def loader(url):d=page([feature()] if url==first else [feature('0363100012165292',x=4.8956)],second if url==first else None);return d,receipt(url,d)
  rows,receipts,count=bag.collect_pages(first,b,loader);self.assertEqual((len(rows),len(receipts),count),(2,2,2))
  def repeated(url):d=page([feature()],second if url==first else None);return d,receipt(url,d)
  with self.assertRaises(bag.Unavailable):bag.collect_pages(first,b,repeated)
 def test_geometry_axis_closure_dimensions_and_nan(self):
  for mutation in ('axis','open','3d','nan'):
   f=feature();ring=f['geometry']['coordinates'][0]
   if mutation=='axis':f['geometry']['coordinates']=[[[y,x] for x,y in ring]]
   elif mutation=='open':ring.pop()
   elif mutation=='3d':f['geometry']['coordinates']=[[[x,y,10] for x,y in ring]]
   else:ring[1][0]=float('nan')
   with self.assertRaises(bag.Unavailable):bag._polygons(f,[0])
 def test_licence_or_crs_change_falls_back(self):
  def load(url):
   d=fixture('pdok-landing.json') if url==bag.BASE+'?f=json' else fixture('pdok-pand-collection.json');d=copy.deepcopy(d)
   if url==bag.BASE+'?f=json':d['links']=[l for l in d['links'] if l.get('rel')!='license']
   return d,receipt(url,d)
  old=osm(feature());result,_=self.prefer([],dict(elements=[old]),load);self.assertEqual(result['elements'],[old]);self.assertEqual(result['internationalBuildingSource']['status'],'fallback')
 def test_cache_digest_symlink_and_budget(self):
  with tempfile.TemporaryDirectory(prefix='jk-nl-cache-') as rootname:
   root=bag._root(rootname);data=bag._encode(page([feature()]));r=receipt('fixture',page([feature()]));path=root/'objects'/(r['sha256']+'.json');bag._atomic(path,data);self.assertEqual(bag._read_object(root,r)['numberReturned'],1);path.write_bytes(b'changed')
   with self.assertRaises(bag.Unavailable):bag._read_object(root,r)
   path.unlink();target=root/'target';target.write_bytes(data);path.symlink_to(target)
   with self.assertRaises(bag.Unavailable):bag._read_object(root,r)
   with patch.object(bag,'MAX_CACHE',1):
    with self.assertRaises(bag.Unavailable):bag._budget(root,2)
 def test_actual_cold_and_warm_source_objects(self):
  from email.message import Message
  calls=[]
  class Response:
   status=200
   def __init__(self,url):
    self.url=url;self.headers=Message();self.headers['Content-Type']='application/json'
    d=fixture('pdok-landing.json') if url==bag.BASE+'?f=json' else fixture('pdok-pand-collection.json') if url==bag.COLLECTION+'?f=json' else page([feature()])
    self.data=bag._encode(d);self.offset=0
   def __enter__(self):return self
   def __exit__(self,*args):pass
   def geturl(self):return self.url
   def read(self,size):b=self.data[self.offset:self.offset+size];self.offset+=len(b);return b
  class Opener:
   def open(self,request,timeout):calls.append(request.full_url);return Response(request.full_url)
  with tempfile.TemporaryDirectory(prefix='jk-nl-warm-') as root,patch.object(bag.urllib.request,'build_opener',return_value=Opener()):
   first,first_receipts=bag.prefer(dict(elements=[]),self.frame(),(-100,-100,100,100),root)
   self.assertEqual(first['internationalBuildingSource']['status'],'selected');self.assertEqual(len(calls),3)
   second,second_receipts=bag.prefer(dict(elements=[]),self.frame(),(-100,-100,100,100),root)
   self.assertEqual(second['elements'],first['elements']);self.assertEqual(len(calls),3);self.assertTrue(all(r['cacheHit'] for r in second_receipts));self.assertEqual(second['internationalBuildingSource']['cacheHits'],3)
   digest=first_receipts[-1]['sha256'];path=pathlib.Path(root)/'PDOKBAG/objects'/(digest+'.json');path.write_bytes(b'tampered')
   failed,_=bag.prefer(dict(elements=[osm(feature())]),self.frame(),(-100,-100,100,100),root)
   self.assertEqual(failed['internationalBuildingSource']['status'],'fallback');self.assertEqual(failed['elements'][0]['id'],1)
 def test_json_duplicate_nonfinite_and_retry(self):
  for value in (b'{"a":1,"a":2}',b'{"a":NaN}'):
   with self.assertRaises(bag.Unavailable):bag._json(value)
  for status,age in [('fallback',300),('selected',bag.TTL)]:
   m=dict(internationalBuildingSource=dict(status=status),createdUTC=100);self.assertFalse(bag.retry_due(m,100+age-1));self.assertTrue(bag.retry_due(m,100+age))
 def test_catalogue_footprint_country_capability(self):
  c=Catalogue();nl=c.resolve(4.895,52.37,'NL','buildings');self.assertEqual(nl[0]['provider']['id'],'buildings.nl.bag');gb=c.resolve(-3,52,'GB','buildings');self.assertFalse(any(r['provider']['id']=='buildings.nl.bag' for r in gb));self.assertFalse(any(r['provider']['id']=='buildings.nl.bag' for r in c.resolve(4.895,52.37,'NL','roads')))

if __name__=='__main__':unittest.main()
