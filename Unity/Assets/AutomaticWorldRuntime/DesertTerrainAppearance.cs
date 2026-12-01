using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;

namespace EarthUnscripted.NewbridgePrototype
{
    public sealed partial class NewbridgeWorld
    {
        // Visual proxies, not additional IGBP source classes or physical surfaces.
        // No location names, latitude bands, invented elevation or grip changes.
        internal static bool IsDryMaterial(int code)=>code==6||code==7||code==10||code==16||code==18||code==19||code==20;
        internal static int ApproximateDryClass(int cover,float slope,float relief,float curvature,float patch,bool dryGrass)
        {
            if(cover==15)return 15;
            if(cover==6||cover==7)return cover;
            if(cover==10)return dryGrass?10:0;
            if(cover!=16)return 0;
            if(!float.IsFinite(slope)||!float.IsFinite(relief)||!float.IsFinite(curvature))return 18;
            if(slope>.34f||curvature>2.8f)return 19;
            if(slope>.14f&&curvature>.9f)return 20;
            if(relief>1.2f&&curvature<2.8f)return 16;
            return patch>.55f?16:18;
        }
        readonly Dictionary<Vector2Int,int> dryClassCache=new Dictionary<Vector2Int,int>();
        int dryClassStamp=-1;
        int ApproximateGroundClassAt(float x,float z)
        {
            if(!float.IsFinite(x)||!float.IsFinite(z))return 0;
            int stamp=landCoverRevision+farPatchRevision*13+areas.Count*7919;
            if(stamp!=dryClassStamp){dryClassCache.Clear();dryClassStamp=stamp;}
            var key=new Vector2Int(Mathf.FloorToInt(x/ChunkSize),Mathf.FloorToInt(z/ChunkSize));
            if(dryClassCache.TryGetValue(key,out int code))return code;
            float px=(key.x+.5f)*ChunkSize,pz=(key.y+.5f)*ChunkSize;
            int cover=LandCoverAt(landCoverPatch,px,pz);code=GroundMaterialClass(cover);
            if(cover==10)
            {
                bool dry=false;
                for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++)
                {int neighbour=LandCoverAt(landCoverPatch,px+dx*512,pz+dz*512);dry|=neighbour==16||neighbour==7;}
                code=ApproximateDryClass(cover,0,0,0,0,dry);
            }
            else if(cover==16)
            {
                bool Sample(float sx,float sz,out float y)
                {
                    var area=AreaAt(sx,sz);
                    if(area!=null){y=StructuralRawHeight(area,sx,sz);return float.IsFinite(y);}
                    if(farPatch!=null&&sx>=farPatch.minX&&sz>=farPatch.minZ&&sx<=farPatch.minX+(farPatch.nx-1)*farPatch.step&&sz<=farPatch.minZ+(farPatch.nz-1)*farPatch.step)
                    {y=CoarseHeight(sx,sz);return float.IsFinite(y);}
                    y=0;return false;
                }
                if(Sample(px,pz,out float c)&&Sample(px-32,pz,out float w)&&Sample(px+32,pz,out float e)&&Sample(px,pz-32,out float s)&&Sample(px,pz+32,out float n))
                {
                    float slope=new Vector2((e-w)/64,(n-s)/64).magnitude;
                    float relief=Mathf.Max(c,w,e,s,n)-Mathf.Min(c,w,e,s,n),curvature=Mathf.Abs(c-(w+e+s+n)*.25f);
                    code=ApproximateDryClass(cover,slope,relief,curvature,Mathf.PerlinNoise(px/223+812.31f,pz/223+319.17f),false);
                }
                else code=18; // Known barren, unavailable morphology: neutral bare soil, never guessed dunes.
            }
            if(dryClassCache.Count>100000)dryClassCache.Clear();dryClassCache[key]=code;return code;
        }
        readonly Dictionary<int,Material> dryMaterials=new Dictionary<int,Material>();
        readonly List<Texture2D> dryTextures=new List<Texture2D>();
        Shader dryShader;Material dryLeaves,dryTwigs,dryStone;
        static float TileNoise(float x,float y)=>.5f+.22f*Mathf.Sin(x*6.283185f+Mathf.Sin(y*12.56637f))+.17f*Mathf.Sin(y*18.84956f+Mathf.Sin(x*12.56637f));
        static Texture2D DryTexture(int code,bool normal)
        {
            const int side=128;var texture=new Texture2D(side,side,TextureFormat.RGBA32,true,normal){name="Approximate dry ground "+code+(normal?" normals":" colour"),wrapMode=TextureWrapMode.Repeat};
            var colour=new Color[side*side];var heights=new float[side*side];
            for(int z=0;z<side;z++)for(int x=0;x<side;x++)
            {
                float u=(float)x/side,v=(float)z/side,n=TileNoise(u,v),grain=TileNoise(u*29,v*31);float cellX=u*9,cellZ=v*9,best=10,second=10,seed=0;
                for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++)
                {int ix=Mathf.FloorToInt(cellX)+dx,iz=Mathf.FloorToInt(cellZ)+dz;float h=DetailRandom((ix%9+9)%9,(iz%9+9)%9,7),j=DetailRandom((ix%9+9)%9,(iz%9+9)%9,11);float d=Vector2.Distance(new Vector2(cellX,cellZ),new Vector2(ix+.15f+h*.7f,iz+.15f+j*.7f));if(d<best){second=best;best=d;seed=h;}else if(d<second)second=d;}
                float crack=Mathf.SmoothStep(0,1,Mathf.Clamp01((second-best)*12));float ripple=Mathf.Sin(6.283185f*(v*22+Mathf.Sin(u*6.283185f)*.6f));
                Color baseColour=code==16?new Color(.76f,.64f,.43f):code==18?new Color(.61f,.51f,.38f):code==19?new Color(.47f,.43f,.36f):code==20?new Color(.57f,.52f,.43f):code==6?new Color(.43f,.43f,.28f):new Color(.59f,.53f,.36f);
                float shade=code==16?.90f+grain*.08f+ripple*.04f:code==18?.79f+n*.22f+grain*.05f+crack*.09f:.67f+seed*.28f+grain*.12f+crack*.1f;
                if(code==6||code==7||code==10){shade=.8f+n*.25f+grain*.1f;if(n>.64f)baseColour=code==10?new Color(.65f,.58f,.35f):new Color(.43f,.46f,.29f);}
                colour[z*side+x]=baseColour*shade;heights[z*side+x]=code==16?ripple*.12f+grain*.06f:code==18?crack*.04f+grain*.04f:code==6||code==7||code==10?n*.015f+grain*.035f:crack*.2f+seed*.2f+grain*.08f;
            }
            if(normal)for(int z=0;z<side;z++)for(int x=0;x<side;x++)
            {float dx=heights[z*side+(x+1)%side]-heights[z*side+(x+side-1)%side],dz=heights[((z+1)%side)*side+x]-heights[((z+side-1)%side)*side+x];var n=new Vector3(-dx*3,-dz*3,1).normalized;colour[z*side+x]=new Color(1,n.y*.5f+.5f,n.z*.5f+.5f,n.x*.5f+.5f);}
            texture.SetPixels(colour);texture.Apply(true);return texture;
        }
        void ApplyDryGroundStyle(Shader shader)
        {dryShader=shader;foreach(var pair in dryMaterials)StyleDryMaterial(pair.Value,pair.Key);}
        void StyleDryMaterial(Material material,int code)
        {
            if(dryShader)EarthUnscripted.GameGraphics.SetShader(material,dryShader);
            material.SetColor("_BaseColor",Color.white);material.SetVector("_TileSize",new Vector4(code==16?3:6,code==16?3:6,0,0));material.SetFloat("_Smoothness",.025f);material.SetFloat("_NormalStrength",code==16?.45f:.7f);
        }
        Material DryGroundMaterial(int code)
        {
            if(dryMaterials.TryGetValue(code,out var found))return found;
            var material=Material("Approximate ground "+DryClassName(code),Color.white);var albedo=DryTexture(code,false);var normal=DryTexture(code,true);dryTextures.Add(albedo);dryTextures.Add(normal);material.SetTexture("_BaseMap",albedo);material.SetTexture("_BumpMap",normal);StyleDryMaterial(material,code);dryMaterials[code]=material;return material;
        }
        internal static string DryClassName(int code)=>code==6?"dense shrubland":code==7?"open scrub":code==10?"dry grassland":code==16?"sand / rolling barren":code==18?"hard ground":code==19?"rocky barren slopes":code==20?"stony gravel":code==15?"permanent snow / ice":"default / unknown";
        public string GroundAppearanceDescriptionAt(Vector3 point)=>DryClassName(GroundAppearanceClassAt(point))+" (source land cover + approximate relief proxy; visual only)";
        static float DetailRandom(int x,int z,int salt)
        {unchecked{uint h=(uint)x*1597334677u^(uint)z*3812015801u^(uint)salt*2798796415u;h^=h>>16;h*=2246822519u;h^=h>>13;return (h&0xffffff)/16777216f;}}
        sealed class DryDetail {public GameObject root,source;public ulong support;public int coverRevision;}
        readonly Dictionary<Vector2Int,DryDetail> dryDetails=new Dictionary<Vector2Int,DryDetail>();
        public int DryDetailPlants{get;private set;}public int DryDetailStones{get;private set;}
        internal static bool DryDetailTransportClear(Vector3 p,IEnumerable<Feature> features)
        {
            foreach(var f in features)
            {
                if(f.points==null)continue;float clearance=Mathf.Max(1,f.width*.5f)+3;
                for(int i=1;i<f.points.Length;i++)
                {var a=new Vector2(f.points[i-1].x,f.points[i-1].z);var b=new Vector2(f.points[i].x,f.points[i].z);var delta=b-a;float t=delta.sqrMagnitude>0?Mathf.Clamp01(Vector2.Dot(new Vector2(p.x,p.z)-a,delta)/delta.sqrMagnitude):0;if((new Vector2(p.x,p.z)-a-delta*t).sqrMagnitude<clearance*clearance)return false;}
            }
            return true;
        }
        bool ClearDryDetail(Vector3 p,Vector2Int key,Map source)
        {
            if(SceneryIsSea(p.x,p.z)||source==null)return false;
            if(!spatialByMap.TryGetValue(source,out var spatial))return false;
            // A visual approximation may never occupy a mapped carriageway,
            // rail, watercourse or building, including elevated footprints.
            for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++)
            {
                var nearby=key+new Vector2Int(dx,dz);
                if(spatial.features.TryGetValue(nearby,out var features)&&!DryDetailTransportClear(p,features))return false;
                if(spatial.buildings.TryGetValue(nearby,out var buildings))foreach(var building in buildings)
                {var points=building.points;if(points==null||points.Length==0)continue;if(p.x>=points.Min(v=>v.x)-2&&p.x<=points.Max(v=>v.x)+2&&p.z>=points.Min(v=>v.z)-2&&p.z<=points.Max(v=>v.z)+2)return false;}
            }
            if(source.waterAreas!=null)foreach(var waterArea in source.waterAreas)
                if(waterArea.outline!=null&&InCoastRing(p,waterArea.outline)&&!(waterArea.holes??Array.Empty<CoastRing>()).Any(h=>InCoastRing(p,h.points)))return false;
            return true;
        }
        static void DetailLump(Batch batch,Vector3 p,float radius,float height,float angle)
        {
            const int sides=5;var top=p+Vector3.up*height;var mid=p+Vector3.up*height*.4f;
            for(int i=0;i<sides;i++)
            {float a=angle+i*Mathf.PI*2/sides,b=angle+(i+1)*Mathf.PI*2/sides;var u=mid+new Vector3(Mathf.Cos(a)*radius,0,Mathf.Sin(a)*radius);var v=mid+new Vector3(Mathf.Cos(b)*radius,0,Mathf.Sin(b)*radius);batch.Triangle(p,u,v);batch.Triangle(u,top,v);}
        }
        IEnumerator DryGroundDetailLoop()
        {
            dryLeaves=Material("Approximate scrub sage leaves",new Color(.34f,.39f,.22f));dryTwigs=Material("Approximate dry stems",new Color(.48f,.39f,.24f));dryStone=Material("Approximate scattered desert stones",new Color(.43f,.39f,.32f));
            while(embedded)
            {
                var clock=Stopwatch.StartNew();var centre=ChunkKey(observer);
                foreach(var pair in dryDetails.ToArray())
                    if(!chunks.TryGetValue(pair.Key,out var source)||!source||source!=pair.Value.source||Mathf.Abs(pair.Key.x-centre.x)>4||Mathf.Abs(pair.Key.y-centre.y)>4||pair.Value.coverRevision!=landCoverRevision||PublishedScenerySupportStamp((pair.Key.x+.5f)*ChunkSize,(pair.Key.y+.5f)*ChunkSize)!=pair.Value.support)
                    {if(pair.Value.root)DestroyChunk(pair.Value.root);dryDetails.Remove(pair.Key);}
                for(int dz=-4;dz<=4;dz++)for(int dx=-4;dx<=4;dx++)
                {
                    var key=centre+new Vector2Int(dx,dz);if(dryDetails.ContainsKey(key)||!PublishedPhysicalTerrain(key,out var ground))continue;
                    float x=(key.x+.5f)*ChunkSize,z=(key.y+.5f)*ChunkSize;int code=ApproximateGroundClassAt(x,z);if(!IsDryMaterial(code))continue;
                    var source=AreaAt(x,z);if(source==null)continue;var stamp=PublishedScenerySupportStamp(x,z);if(stamp==0)continue;
                    var terrainRoot=chunks[key];var root=new GameObject("Approximate dry terrain detail");root.SetActive(false);root.transform.SetParent(terrainRoot.transform,false);
                    var leaves=new Batch("Dry scrub leaves",dryLeaves,false);var stems=new Batch("Dry grass and stems",dryTwigs,false);var stones=new Batch("Small approximate stones",dryStone,false);
                    int plants=0,rocks=0;int attempts=code==6?72:code==7?36:code==10?48:code==19||code==20?24:code==18?8:0;
                    for(int i=0;i<attempts;i++)
                    {
                        float px=key.x*ChunkSize+DetailRandom(key.x,key.y,i*3+1)*ChunkSize,pz=key.y*ChunkSize+DetailRandom(key.x,key.y,i*3+2)*ChunkSize;
                        if(!ground.Raycast(new Ray(new Vector3(px,10000,pz),Vector3.down),out var hit,24000)||hit.normal.y<.65f||!ClearDryDetail(hit.point,key,source))continue;
                        float random=DetailRandom(key.x,key.y,i*3+3),angle=random*Mathf.PI*2;
                        if(code==6||code==7)
                        {float h=.28f+random*.62f;float radius=.25f+random*.42f;for(int lobe=0;lobe<3;lobe++){float a=angle+lobe*Mathf.PI*2/3;var offset=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a))*radius*.42f;DetailLump(leaves,hit.point+offset,radius*.72f,h*(lobe==0?1:.72f),a);}DetailLump(stems,hit.point,.04f,h*.65f,angle);plants++;}
                        else if(code==10)
                        {for(int blade=0;blade<3;blade++){float a=angle+blade*Mathf.PI/3;var side=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a))*.13f;stems.Triangle(hit.point-side,hit.point+Vector3.up*(.25f+random*.3f),hit.point+side);stems.Triangle(hit.point+side,hit.point+Vector3.up*(.25f+random*.3f),hit.point-side);}plants++;}
                        else{DetailLump(stones,hit.point,.09f+random*.26f,.07f+random*.26f,angle);rocks++;}
                        if(clock.Elapsed.TotalMilliseconds>2){yield return null;clock.Restart();}
                    }
                    foreach(var batch in new[]{leaves,stems,stones})yield return batch.PublishSliced(root.transform,new ChunkTiming(),false,(stage,ms)=>RecordGenerationSlice("Dry detail "+stage,ms));
                    if(!root||!chunks.TryGetValue(key,out var live)||!live||live!=terrainRoot||PublishedScenerySupportStamp(x,z)!=stamp){if(root)DestroyChunk(root);continue;}
                    root.SetActive(true);dryDetails[key]=new DryDetail{root=root,source=live,support=stamp,coverRevision=landCoverRevision};DryDetailPlants+=plants;DryDetailStones+=rocks;
                    if(clock.Elapsed.TotalMilliseconds>2){yield return null;clock.Restart();}
                }
                yield return new WaitForSecondsRealtime(1);
            }
        }
        void DisposeDryGround()
        {foreach(var detail in dryDetails.Values)if(detail.root)DestroyChunk(detail.root);dryDetails.Clear();foreach(var value in dryMaterials.Values)if(value)Destroy(value);foreach(var texture in dryTextures)if(texture)Destroy(texture);foreach(var value in new[]{dryLeaves,dryTwigs,dryStone})if(value)Destroy(value);}
    }
}
